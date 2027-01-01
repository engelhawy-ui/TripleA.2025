using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مسار E — بند 12 اليومية الصوتية + اتحاد الملاك: منطق نقي
    /// وخدمات وهجرة على قاعدة مؤقتة وبيانات اصطناعية فقط.
    /// </summary>
    public class Item12OwnersUnionTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-item12-owners-" + Guid.NewGuid().ToString("N"));

        public Item12OwnersUnionTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name = "test.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.Migrate();
            return context;
        }

        private static OwnersUnit Unit(int id, string code, decimal area,
            decimal coefficient = 1m, bool participates = true) => new()
            {
                Id = id, AssociationId = 1, UnitCode = code,
                AreaSqm = area, Coefficient = coefficient,
                ParticipatesInCharges = participates,
                Status = OwnersUnionConstants.UnitOwned
            };

        // ---------- توزيع اتحاد الملاك ----------
        [Fact]
        public void Distribute_AreaCoefficient_SumsExactlyToTotal()
        {
            var units = new[]
            {
                Unit(1, "1", 100m), Unit(2, "2", 100m, 0.5m),
                Unit(3, "3", 50m)
            };
            var shares = OwnersUnionLogic.Distribute(
                1000m, OwnersUnionConstants.BasisAreaCoefficient, units);
            Assert.Equal(1000m, shares.Sum(s => s.Amount));
            Assert.Equal(500m, shares[0].Amount);
            Assert.Equal(250m, shares[1].Amount);
            Assert.Equal(250m, shares[2].Amount);
        }

        [Fact]
        public void Distribute_FixedEqual_RoundingRemainderToLargest()
        {
            var units = new[]
            {
                Unit(1, "1", 200m), Unit(2, "2", 50m), Unit(3, "3", 50m)
            };
            var shares = OwnersUnionLogic.Distribute(
                100m, OwnersUnionConstants.BasisFixed, units);
            Assert.Equal(100m, shares.Sum(s => s.Amount));
            // 33.33×3 = 99.99 والقرش الباقي لأول أكبر وزن متساوٍ
            Assert.Equal(33.34m, shares[0].Amount);
        }

        [Fact]
        public void Distribute_ZeroAreaParticipating_ThrowsArabic()
        {
            var ex = Assert.Throws<OwnersUnionException>(() =>
                OwnersUnionLogic.Distribute(100m,
                    OwnersUnionConstants.BasisAreaCoefficient,
                    new[] { Unit(1, "9", 0m) }));
            Assert.Contains("9", ex.Message);
        }

        [Fact]
        public void Distribute_ExcludedUnitGetsNoShare()
        {
            var shares = OwnersUnionLogic.Distribute(100m,
                OwnersUnionConstants.BasisFixed,
                new[]
                {
                    Unit(1, "1", 100m),
                    Unit(2, "2", 100m, participates: false)
                });
            Assert.Single(shares);
            Assert.Equal(100m, shares[0].Amount);
        }

        // ---------- خدمة الاتحاد: إصدار وسداد وبيان ----------
        private async Task<(OwnersUnionService Service, int AssociationId)>
            SeedAssociationAsync(AppDbContext context)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار اتحاد الملاك");
            var service = new OwnersUnionService(context);
            var association = await service.SaveAssociationAsync(
                new OwnersAssociation
                {
                    Name = "اتحاد تجريبي", City = "العاشر من رمضان",
                    DefaultBasis =
                        OwnersUnionConstants.BasisAreaCoefficient
                });
            await service.SaveUnitAsync(new OwnersUnit
            {
                AssociationId = association.Id, UnitCode = "101",
                AreaSqm = 120m, Coefficient = 1m,
                OwnerName = "مالك أول",
                Status = OwnersUnionConstants.UnitSold,
                SalePrice = 1500000m
            });
            await service.SaveUnitAsync(new OwnersUnit
            {
                AssociationId = association.Id, UnitCode = "102",
                AreaSqm = 80m, Coefficient = 1m,
                OwnerName = "مالك ثانٍ",
                Status = OwnersUnionConstants.UnitOwned
            });
            return (service, association.Id);
        }

        [Fact]
        public async Task Owners_IssuePayStatement_IndependentTables()
        {
            using var context = NewContext();
            var (service, associationId) =
                await SeedAssociationAsync(context);
            int transactionsBefore = await context.Transactions.CountAsync();
            int treasuryBefore =
                await context.TreasuryTransactions.CountAsync();

            // تواريخ نسبية لليوم: سداد مستقبلي مرفوض قصدًا،
            // فتاريخ ثابت شاخ مع التقويم
            DateTime today = DateTime.Today;
            var charge = await service.IssueChargeAsync(
                associationId, "صيانة الشهر", "الشهر الحالي", 2000m,
                OwnersUnionConstants.BasisAreaCoefficient,
                today.AddDays(-5));
            var lines = await service.ChargeLinesAsync(
                charge.Id, today);
            Assert.Equal(2, lines.Count);
            Assert.Equal(1200m,
                lines.Single(l => l.UnitCode == "101").Amount);
            Assert.Equal(800m,
                lines.Single(l => l.UnitCode == "102").Amount);
            Assert.All(lines, l => Assert.Equal("متأخر", l.Status));

            var line101 = lines.Single(l => l.UnitCode == "101");
            await service.RecordPaymentAsync(line101.LineId, 1200m,
                today, "تحويل", "REF-1", null);
            // سداد فوق المتبقي مرفوض صراحة
            await Assert.ThrowsAsync<OwnersUnionException>(() =>
                service.RecordPaymentAsync(line101.LineId, 1m,
                    today, null, null, null));

            var statement = await service.StatementAsync(
                associationId, today.AddDays(-30),
                today, today);
            Assert.Equal(2000m, statement.ChargedInPeriod);
            Assert.Equal(1200m, statement.PaidInPeriod);
            Assert.Equal(800m, statement.TotalBalance);
            Assert.Equal(800m, statement.TotalOverdue);
            string text = OwnersUnionLogic.StatementText(statement);
            Assert.Contains("بيان اتحاد الملاك", text);
            Assert.Contains("101", text);

            // وحدة مستقلة: لا قيد عميل ولا حركة خزينة تولّدا
            Assert.Equal(transactionsBefore,
                await context.Transactions.CountAsync());
            Assert.Equal(treasuryBefore,
                await context.TreasuryTransactions.CountAsync());
        }

        [Fact]
        public async Task Owners_CancelChargeWithPayment_Refused()
        {
            using var context = NewContext();
            var (service, associationId) =
                await SeedAssociationAsync(context);
            var charge = await service.IssueChargeAsync(
                associationId, "قسط أسانسير", null, 1000m,
                OwnersUnionConstants.BasisFixed, DateTime.Today);
            var lines = await service.ChargeLinesAsync(charge.Id);
            await service.RecordPaymentAsync(lines[0].LineId, 100m,
                DateTime.Today, "نقدي", null, null);
            await Assert.ThrowsAsync<OwnersUnionException>(() =>
                service.CancelChargeAsync(charge.Id, "خطأ إصدار"));
        }

        [Fact]
        public void Owners_RouteRegisteredInAccountsSidebar()
        {
            var route = ShellRouteRegistry.Find(ShellRoutes.OwnersUnion);
            Assert.NotNull(route);
            Assert.Equal(ShellGroups.Accounts, route!.GroupKey);
            Assert.True(route.ShowInSidebar);
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Manager, route));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, route));
        }

        // ---------- بوابة التسجيلات الحقيقية ----------
        [Fact]
        public void Gate_NoEvaluationOrTooFewRecordings_Locked()
        {
            Assert.False(VoiceDailyLogLogic.GatePassed(null, out _));
            var few = new TranscriptionGateEvaluation(
                3, 0, 50, "small", "admin", DateTime.UtcNow, null);
            Assert.False(VoiceDailyLogLogic.GatePassed(few, out _));
        }

        [Fact]
        public void Gate_HighNumberErrorRate_Locked_GoodRate_Passes()
        {
            var bad = new TranscriptionGateEvaluation(
                8, 30, 100, "base", "admin", DateTime.UtcNow, null);
            Assert.False(VoiceDailyLogLogic.GatePassed(bad, out _));
            var good = new TranscriptionGateEvaluation(
                8, 5, 100, "small", "admin", DateTime.UtcNow, null);
            Assert.True(VoiceDailyLogLogic.GatePassed(good, out _));
        }

        [Fact]
        public async Task Transcribe_WithoutGate_RefusedBeforeEngine()
        {
            using var context = NewContext();
            string audio = Path.Combine(_dir, "site.wav");
            await File.WriteAllBytesAsync(audio, new byte[] { 1, 2, 3 });
            var service = new VoiceDailyLogService(context);
            var ex = await Assert.ThrowsAsync<VoiceDailyLogException>(
                () => service.TranscribeLocalAsync(audio));
            Assert.Contains("مقفل", ex.Message);
        }

        [Fact]
        public void Review_RawWithoutReviewedOrConfirmation_Blocked()
        {
            Assert.Throws<VoiceDailyLogException>(() =>
                VoiceDailyLogLogic.RequireReviewedBeforeSave(
                    "صبينا 25 متر", null, true));
            Assert.Throws<VoiceDailyLogException>(() =>
                VoiceDailyLogLogic.RequireReviewedBeforeSave(
                    "صبينا 25 متر", "صبينا 25 مترًا", false));
            VoiceDailyLogLogic.RequireReviewedBeforeSave(
                "صبينا 25 متر", "صبينا 25 مترًا", true);
            Assert.Equal(new[] { "25", "3.5" },
                VoiceDailyLogLogic.NumbersInTranscript(
                    "صبينا 25 متر وحديد 3.5 طن"));
        }

        // ---------- اعتماد اليومية والاحتفاظ بالصوت ----------
        private Task<(int ProjectId, int LogId)> SeedLogAsync(
            AppDbContext context, string recordedBy)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار يومية صوتية");
            var client = new Client
            {
                ClientCode = "C-1201", OwnerName = "عميل تجريبي",
                PhoneNumber = "01000000000"
            };
            context.Clients.Add(client);
            var type = new SiteProjectType { TypeName = "سكني" };
            context.SiteProjectTypes.Add(type);
            context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "P-1201", ProjectName = "مشروع تجريبي",
                ClientId = client.ID, SiteAddress = "عنوان تجريبي",
                ProjectTypeId = type.Id
            };
            context.SiteProjects.Add(project);
            context.SaveChanges();
            var log = new SiteDailyLog
            {
                ProjectId = project.Id, LogDate = DateTime.Today,
                RecordedByUser = recordedBy,
                WorksCompleted = "أعمال تجريبية",
                RawTranscript = "أعمال تجريبية 10 متر",
                ReviewedTranscript = "أعمال تجريبية 10 متر",
                ReviewedByUser = recordedBy,
                ReviewedAtUtc = DateTime.UtcNow,
                LogStatus = "مسودة"
            };
            context.SiteDailyLogs.Add(log);
            context.SaveChanges();
            return Task.FromResult((project.Id, log.Id));
        }

        private static void SeedUser(AppDbContext context, string username,
            UserRole role)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر مستخدم اختبار");
            context.Users.Add(new User
            {
                Username = username, PasswordHash = "x", Role = role,
                IsActive = true
            });
            context.SaveChanges();
        }

        [Fact]
        public async Task Approve_OtherApproverApproves_Sets90DayAudioExpiry()
        {
            using var context = NewContext();
            SeedUser(context, "admin1", UserRole.Admin);
            SeedUser(context, "manager1", UserRole.Manager);
            var (_, logId) = await SeedLogAsync(context, "admin1");
            var service = new VoiceDailyLogService(context);
            var approved = await service.ApproveAsync(logId,
                new DailyLogActor(null, "manager1", UserRole.Manager));
            Assert.Equal("معتمدة", approved.LogStatus);
            Assert.False(approved.IsSelfApproval);
            Assert.Equal(
                approved.ApprovedAtUtc!.Value.AddDays(90),
                approved.AudioDeleteAfterUtc);
        }

        [Fact]
        public async Task Approve_SelfWithOtherApprover_Refused()
        {
            using var context = NewContext();
            SeedUser(context, "admin1", UserRole.Admin);
            SeedUser(context, "manager1", UserRole.Manager);
            var (_, logId) = await SeedLogAsync(context, "admin1");
            var service = new VoiceDailyLogService(context);
            await Assert.ThrowsAsync<VoiceDailyLogException>(() =>
                service.ApproveAsync(logId,
                    new DailyLogActor(null, "admin1", UserRole.Admin),
                    "سبب ما"));
        }

        [Fact]
        public async Task Approve_SelfWithoutOtherApprover_NeedsReasonAndAudits()
        {
            using var context = NewContext();
            SeedUser(context, "admin1", UserRole.Admin);
            var (projectId, logId) = await SeedLogAsync(context, "admin1");
            var service = new VoiceDailyLogService(context);
            var actor = new DailyLogActor(null, "admin1", UserRole.Admin);
            await Assert.ThrowsAsync<VoiceDailyLogException>(() =>
                service.ApproveAsync(logId, actor));
            var approved = await service.ApproveAsync(
                logId, actor, "المدير في إجازة ولا معتمِد آخر");
            Assert.True(approved.IsSelfApproval);
            Assert.True(await context.SiteAuditLogs.AnyAsync(a =>
                a.ProjectId == projectId
                && a.EventType == "DailyLogSelfApproved"
                && a.Description.Contains("اعتماد ذاتي")));
        }

        [Fact]
        public async Task Audio_DeletedOnlyAfter90DaysFromApproval_PhotoKept()
        {
            using var context = NewContext();
            SeedUser(context, "manager1", UserRole.Manager);
            var (projectId, logId) = await SeedLogAsync(context, "employee1");
            string audioPath = Path.Combine(_dir, "log.wav");
            string photoPath = Path.Combine(_dir, "log.jpg");
            await File.WriteAllBytesAsync(audioPath, new byte[] { 1 });
            await File.WriteAllBytesAsync(photoPath, new byte[] { 2 });
            using (var scope = PermissionService.BeginSystemSaveScope(
                       "بذر مرفقات اختبار"))
            {
                context.SiteAttachments.AddRange(
                    new SiteAttachment
                    {
                        ProjectId = projectId, DailyLogId = logId,
                        FileName = "log.wav", FilePath = audioPath,
                        FileType = "audio"
                    },
                    new SiteAttachment
                    {
                        ProjectId = projectId, DailyLogId = logId,
                        FileName = "log.jpg", FilePath = photoPath,
                        FileType = "image"
                    });
                context.SaveChanges();
            }
            var service = new VoiceDailyLogService(context);
            var approved = await service.ApproveAsync(logId,
                new DailyLogActor(null, "manager1", UserRole.Manager));
            var approvedAt = approved.ApprovedAtUtc!.Value;

            // قبل 90 يومًا: لا حذف
            Assert.Equal(0, await service.DeleteExpiredAudioAsync(
                approvedAt.AddDays(89)));
            Assert.True(File.Exists(audioPath));
            // بعدها: الصوت وحده يُحذف والصورة والنص باقيان
            Assert.Equal(1, await service.DeleteExpiredAudioAsync(
                approvedAt.AddDays(91)));
            Assert.False(File.Exists(audioPath));
            Assert.True(File.Exists(photoPath));
            var log = await context.SiteDailyLogs.FindAsync(logId);
            Assert.NotNull(log!.AudioDeletedAtUtc);
            Assert.Equal("أعمال تجريبية 10 متر", log.ReviewedTranscript);
        }

        [Fact]
        public void AudioExtensions_AllowedForSiteAttachmentsOnly()
        {
            Assert.True(SiteAttachmentService.IsAllowedAttachment("a.m4a"));
            Assert.True(SiteAttachmentService.IsSafeToOpen("a.wav"));
            Assert.False(SiteAttachmentService.IsAllowedAttachment("a.exe"));
            Assert.False(VoiceDailyLogLogic.IsAudioFile("a.wav.exe"));
        }

        [Fact]
        public async Task Migration_CreatesOwnersTablesAndVoiceColumns()
        {
            using var context = NewContext();
            // Migrate نجح في NewContext؛ الجداول والأعمدة قابلة للاستعلام
            Assert.Equal(0, await context.OwnersAssociations.CountAsync());
            Assert.Equal(0, await context.OwnersUnits.CountAsync());
            Assert.Equal(0, await context.OwnersCharges.CountAsync());
            Assert.Equal(0, await context.SiteDailyLogs
                .CountAsync(l => l.RawTranscript != null));
            var migrations = context.Database.GetMigrations().ToList();
            Assert.Contains(migrations,
                m => m.Contains("Item12OwnersUnion"));
        }
    }
}
