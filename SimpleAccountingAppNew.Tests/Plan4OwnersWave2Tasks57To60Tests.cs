using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 57–60 الموجة الثانية:
    /// عكس سداد قائم PAY بلا حذف يعيد فتح المتبقي ومرآة
    /// Plan4، دور عضو مجلس مرتبط باتحاد واحد مقصور عليه
    /// قراءةً في الخدمة والوجهة، وقيد جسر الاتحاد الرسمي
    /// محكوم ببوابة تفعيل GL بلا تفعيل فعلي.
    /// قاعدة مؤقتة وبيانات اصطناعية فقط.
    /// </summary>
    public class Plan4OwnersWave2Tasks57To60Tests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-owners-wave2-"
                + Guid.NewGuid().ToString("N"));

        public Plan4OwnersWave2Tasks57To60Tests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            CurrentUser.LoggedInUser = null;
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext()
        {
            var options =
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(
                        "Data Source="
                        + Path.Combine(_dir, "test.db")
                        + ";Pooling=False")
                    .Options;
            var context = new AppDbContext(options);
            context.Database.Migrate();
            return context;
        }

        private sealed class Session : IDisposable
        {
            private readonly User? _previous;
            public Session(User user)
            {
                _previous = CurrentUser.LoggedInUser;
                CurrentUser.LoggedInUser = user;
            }
            public void Dispose() =>
                CurrentUser.LoggedInUser = _previous;
        }

        private static async Task<(
            OwnersUnionService Service, int AssociationId,
            int UnitId, int ChargeId, int LineId, int PaymentId)>
            SeedPaidAsync(AppDbContext context)
        {
            using var scope =
                PermissionService.BeginSystemSaveScope(
                    "بذر اختبار موجة ثانية اتحاد");
            var service = new OwnersUnionService(context);
            var association = await service.SaveAssociationAsync(
                new OwnersAssociation
                {
                    Name = "اتحاد موجة ثانية",
                    DefaultBasis =
                        OwnersUnionConstants.BasisFixed
                });
            var unit = await service.SaveUnitAsync(
                new OwnersUnit
                {
                    AssociationId = association.Id,
                    UnitCode = "101", AreaSqm = 100m,
                    Coefficient = 1m, OwnerName = "مالك",
                    Status = OwnersUnionConstants.UnitOwned
                });
            // تواريخ نسبية لليوم: تاريخ سداد ثابت شاخ مع
            // التقويم فصار مستقبليًا ورفضه الحارس
            var charge = await service.IssueChargeAsync(
                association.Id, "صيانة",
                DateTime.Today.ToString("yyyy-MM"), 1000m,
                OwnersUnionConstants.BasisFixed,
                DateTime.Today.AddDays(14));
            var lines = await service.ChargeLinesAsync(charge.Id);
            var payment = await service.RecordPaymentAsync(
                lines[0].LineId, 1000m,
                DateTime.Today.AddDays(-1), "نقدي", null, null);
            return (service, association.Id, unit.Id, charge.Id,
                lines[0].LineId, payment.Id);
        }

        // ---------- 57: عكس PAY ----------

        [Fact]
        public async Task ReversePayment_ReopensRemaining_NoDelete()
        {
            using var context = NewContext();
            var (service, associationId, _, chargeId, _, paymentId) =
                await SeedPaidAsync(context);
            var before = await service.ChargeLinesAsync(chargeId);
            Assert.Equal(0m, before[0].Remaining);

            await Assert.ThrowsAnyAsync<Exception>(() =>
                service.ReversePaymentAsync(paymentId, "  "));
            var reversed = await service.ReversePaymentAsync(
                paymentId, "سُجل على وحدة خطأ");
            Assert.True(reversed.IsReversed);
            Assert.Equal("سُجل على وحدة خطأ",
                reversed.ReversalReason);
            Assert.NotNull(reversed.ReversedAtUtc);
            // الصف باقٍ للتدقيق لا محذوف.
            Assert.Equal(1, await context.OwnersPayments
                .CountAsync());
            var after = await service.ChargeLinesAsync(chargeId);
            Assert.Equal(0m, after[0].Paid);
            Assert.Equal(1000m, after[0].Remaining);
            var summary = await service.SummaryAsync(
                associationId);
            Assert.Equal(0m, summary.TotalCollected);
            // لا عكس ثانٍ ولا إلغاء عكس.
            await Assert.ThrowsAnyAsync<Exception>(() =>
                service.ReversePaymentAsync(
                    paymentId, "ثانية"));
            // مطالبة سداداتها كلها معكوسة تقبل الإلغاء.
            await service.CancelChargeAsync(
                chargeId, "أُلغيت بعد عكس سدادها الوحيد");
        }

        [Fact]
        public async Task ReversePayment_ReopensMirrorClaim()
        {
            using var context = NewContext();
            var (service, associationId, unitId, _, lineId,
                paymentId) = await SeedPaidAsync(context);
            var plan4Association = new Plan4OwnersAssociation
            {
                CompanyId = 1,
                AssociationKey =
                    OwnersBoardAccess.Plan4KeyForExisting(
                        associationId),
                Name = "اتحاد موجة ثانية",
                ReceiptPrefix = "OU",
                FirstReceiptSequence = 1,
                IsActive = true
            };
            context.Plan4OwnersAssociations.Add(plan4Association);
            await context.SaveChangesAsync();
            var plan4Unit = new Plan4OwnersUnit
            {
                AssociationId = plan4Association.Id,
                UnitCode = "101", OwnerName = "مالك",
                VotingWeight = 100m
            };
            context.Plan4OwnersUnits.Add(plan4Unit);
            await context.SaveChangesAsync();
            var mirror = new Plan4OwnersClaim
            {
                AssociationId = plan4Association.Id,
                ClaimId = $"L{lineId}",
                UnitId = plan4Unit.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Title = "صيانة",
                Amount = 1000m,
                DueDate = DateOnly.FromDateTime(
                    DateTime.Today.AddDays(14)),
                IssuedDate = DateOnly.FromDateTime(
                    DateTime.Today.AddDays(-1)),
                IsCancelled = true,
                CancelReason =
                    "سُددت كليًا في جداول الاتحاد القائمة، " +
                    "فأُغلقت مرآتها في Plan4."
            };
            context.Plan4OwnersClaims.Add(mirror);
            await context.SaveChangesAsync();

            await service.ReversePaymentAsync(
                paymentId, "عكس لاختبار المرآة");
            var charges = await service.ListChargesAsync(
                associationId);
            var money = new OwnersSectionMoneyService(context);
            await money.SyncMirrorClaimsAsync(
                plan4Association.Id, charges,
                new Dictionary<int, long>
                {
                    [unitId] = plan4Unit.Id
                });
            var reopened = await context.Plan4OwnersClaims
                .AsNoTracking().SingleAsync();
            Assert.False(reopened.IsCancelled);
            Assert.Equal(1000m, reopened.Amount);
        }

        // ---------- 60: عضو المجلس ----------

        [Fact]
        public async Task BoardMember_ScopedToLinkedAssociation()
        {
            using var context = NewContext();
            var (service, associationId, _, _, _, paymentId) =
                await SeedPaidAsync(context);
            var other = await service.SaveAssociationAsync(
                new OwnersAssociation
                {
                    Name = "اتحاد آخر",
                    DefaultBasis =
                        OwnersUnionConstants.BasisFixed
                });
            var board = new User
            {
                Id = 77, Username = "board1",
                Role = UserRole.BoardMember,
                OwnersAssociationId = associationId
            };
            using (new Session(board))
            {
                var list = await service.ListAssociationsAsync();
                Assert.Single(list);
                Assert.Equal(associationId, list[0].Id);
                Assert.NotEmpty(await service.ListUnitsAsync(
                    associationId));
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    service.ListUnitsAsync(other.Id));
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    service.SummaryAsync(other.Id));
                // كتابة وعكس مرفوضان في الخدمة.
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    service.ReversePaymentAsync(
                        paymentId, "محاولة مجلس"));
                // قسم Plan4: عرض فقط.
                OwnersSectionAccess.Require(
                    OwnersSectionAction.View);
                Assert.ThrowsAny<Exception>(() =>
                    OwnersSectionAccess.Require(
                        OwnersSectionAction.Create));
                Assert.ThrowsAny<Exception>(() =>
                    OwnersSectionAccess.Require(
                        OwnersSectionAction.Approve));
            }
            // بلا ربط: لا اتحاد يظهر.
            board.OwnersAssociationId = null;
            using (new Session(board))
            {
                Assert.Empty(
                    await service.ListAssociationsAsync());
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    service.ListUnitsAsync(associationId));
            }
            // الوجهة: الاتحاد فقط، لا سجلات المكتب.
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.BoardMember, ShellRoutes.Plan4OwnersUnion));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.BoardMember, ShellRoutes.OwnersUnion));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.BoardMember, ShellRoutes.Treasury));
            Assert.False(PermissionService.Can(
                UserRole.BoardMember,
                AppPermission.ViewFinancialRecords));
            Assert.False(PermissionService.Can(
                UserRole.BoardMember, AppPermission.Create));
            // تحقق الربط عند الحفظ.
            Assert.NotNull(OwnersBoardAccess.ValidateUserLink(
                UserRole.BoardMember, null));
            Assert.Null(OwnersBoardAccess.ValidateUserLink(
                UserRole.BoardMember, associationId));
            Assert.NotNull(OwnersBoardAccess.ValidateUserLink(
                UserRole.Manager, associationId));
            Assert.Null(OwnersBoardAccess.ValidateUserLink(
                UserRole.Manager, null));
        }

        // ---------- 60: قيد رسمي وبوابة GL ----------

        [Fact]
        public void OfficialBridge_GatedByActivation_NoPosting()
        {
            using var context = NewContext();
            var governance =
                new OwnersSectionGovernanceShadowService(context);
            using var session = new Session(new User
            {
                Id = 1, Username = "admin",
                Role = UserRole.Admin
            });
            // بلا قرار تفعيل: مرفوض بأسباب البوابات.
            var blocked = governance
                .EvaluateOfficialManagementFeePosting(
                    5, OwnersFundKind.Operating, "2027-01",
                    new DateOnly(2027, 1, 31), 500m,
                    activation: null,
                    makerRef: "maker", approverRef: "approver",
                    periodOpen: true,
                    postedNumbersInYear: Array.Empty<int>());
            Assert.False(blocked.Allowed);
            Assert.Null(blocked.AssignedNumber);
            Assert.NotEmpty(blocked.Errors);
            // بوابات كاملة موقّعة: مسموح برقم تالٍ بلا
            // فجوات — قرار تقييم فقط، لا ترحيل يحدث هنا.
            var gates = new OfficialActivationGates(
                ShadowMonthsClosedConsecutive: 2,
                ShadowDifferencesZeroOrExplainedSigned: true,
                OpeningCutoverSignedSuspenseZero: true,
                ChartApproved: true,
                AccountingDecisionsSigned: true,
                SanadReviewed: true,
                BackupRestoreTested: true,
                ApprovedBy: "قرار تفعيل موقّع");
            var allowed = governance
                .EvaluateOfficialManagementFeePosting(
                    5, OwnersFundKind.Operating, "2027-01",
                    new DateOnly(2027, 1, 31), 500m,
                    gates, "maker", "approver", true,
                    new[] { 1, 2 });
            Assert.True(allowed.Allowed);
            Assert.Equal(3, allowed.AssignedNumber);
            // صانع = معتمد مرفوض ولو اكتملت البوابات.
            var selfApproved = governance
                .EvaluateOfficialManagementFeePosting(
                    5, OwnersFundKind.Operating, "2027-01",
                    new DateOnly(2027, 1, 31), 500m,
                    gates, "same", "same", true,
                    Array.Empty<int>());
            Assert.False(selfApproved.Allowed);
            // مسودة رسمية بلا بادئة ظلية وبأبعاد اتحاد×صندوق.
            var draft = OwnersShadowEntryBuilder
                .ManagementFeeBridgeOfficialDraft(
                    5, OwnersFundKind.Operating, "2027-01",
                    new DateOnly(2027, 1, 31), 500m);
            Assert.StartsWith("OWNERS-", draft.Id);
            Assert.DoesNotContain("SH-", draft.Id);
            Assert.All(draft.Lines, line =>
            {
                Assert.Equal("OWNERS-ASSOC-5",
                    line.EffectiveDimensions.AssociationRef);
                Assert.Equal("FUND-OPERATING",
                    line.EffectiveDimensions.FundRef);
            });
        }

        // ---------- ربط الواجهة ----------

        [Fact]
        public void Ui_WiresPayReversalBoardAndLink()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName,
                    "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string root = dir!.FullName;
            string part2 = File.ReadAllText(Path.Combine(root,
                "Views", "Plan4",
                "OwnersUnionSectionContent.Part2.cs"));
            Assert.Contains("ReversePaymentAsync", part2);
            Assert.Contains("IsBoardMember", part2);
            string xaml = File.ReadAllText(Path.Combine(root,
                "Views", "Plan4",
                "OwnersUnionSectionContent.xaml"));
            Assert.DoesNotContain(
                "بلا مسار عكس وحدها", xaml);
            string userXaml = File.ReadAllText(Path.Combine(
                root, "UserManagementPageContent.xaml"));
            Assert.Contains("OwnersAssociationComboBox",
                userXaml);
            string userCode = File.ReadAllText(Path.Combine(
                root, "UserManagementPage.xaml.cs"));
            Assert.Contains("ValidateUserLink", userCode);
            Assert.Contains("OwnersAssociationId", userCode);
        }
    }
}
