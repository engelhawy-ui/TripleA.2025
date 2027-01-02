using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 10 ملاحظات التسليم بقيود سند 2123-2125 وقراري
    /// المستخدم: علامة منفصلة لا تصنيف، حالات في SnagState لا
    /// Status، أحداث GUID باتحاد والحالة مشتقة، صور محلية وتقرير
    /// PDF داخل القاعدة، واعتماد ذات استثنائي بسبب مطبوع.
    /// بيانات اصطناعية ومسارات مؤقتة فقط — لا بيانات حية.
    /// </summary>
    [Collection("Item6Audit")]
    public class SnagHandoverTests : IDisposable
    {
        private readonly string _dir;
        private readonly User? _previousUser;
        private readonly IAuditEventSink? _previousSink;

        private static readonly SnagActor Admin =
            new(1, "مسؤول تجريبي", UserRole.Admin);
        private static readonly SnagActor Manager =
            new(2, "مدير تجريبي", UserRole.Manager);
        private static readonly SnagActor Employee =
            new(3, "موظف تجريبي", UserRole.Employee);

        public SnagHandoverTests()
        {
            _dir = Path.Combine(Path.GetTempPath(),
                "triplea-item10-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _previousUser = CurrentUser.LoggedInUser;
            _previousSink = DeviceAudit.SinkOverride;
            DeviceAudit.SinkOverride = new DeviceAuditLog(
                Path.Combine(_dir, "device-audit.jsonl"));
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.AuditDirectoryEnvironmentVariable, _dir);
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable,
                "22222222-2222-2222-2222-222222222222");
            DeviceAuditIdentity.ResetCacheForTests();
            CurrentUser.LoggedInUser = new User
            {
                Id = 1, Username = "مسؤول تجريبي",
                Role = UserRole.Admin, PasswordHash = "x"
            };
            PermissionService.MarkSessionEstablished();
        }

        public void Dispose()
        {
            CurrentUser.LoggedInUser = _previousUser;
            DeviceAudit.SinkOverride = _previousSink;
            PermissionService.ResetSessionEstablishedForTests();
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.AuditDirectoryEnvironmentVariable, null);
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable, null);
            DeviceAuditIdentity.ResetCacheForTests();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name = "test.db") =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options);

        private (AppDbContext Context, int ProjectId) Seed(
            string name = "test.db")
        {
            var context = NewContext(name);
            context.Database.EnsureCreated();
            var client = new Client
            {
                ClientCode = "C-910", OwnerName = "عميل تجريبي",
                PieceNumber = "910", PhoneNumber = "01001234567"
            };
            context.Clients.Add(client);
            var type = new SiteProjectType { TypeName = "سكني" };
            context.SiteProjectTypes.Add(type);
            context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "P-910", ProjectName = "مشروع تجريبي",
                ClientId = client.ID, SiteAddress = "عنوان تجريبي",
                ProjectTypeId = type.Id
            };
            context.SiteProjects.Add(project);
            context.SaveChanges();
            return (context, project.Id);
        }

        private static SnagInput Input(
            int projectId, string title = "شرخ محارة",
            string severity = SnagSeverities.Major,
            bool clientVisible = true,
            string kind = SnagKinds.Defect) => new()
            {
                ProjectId = projectId,
                Title = title,
                Details = "وصف تجريبي",
                RequiredRepair = "إصلاح تجريبي",
                Location = "دور أرضي — صالة — حائط شمالي",
                Trade = "محارة ودهانات",
                Kind = kind,
                Severity = severity,
                RoundType = clientVisible
                    ? SnagRoundTypes.Client : SnagRoundTypes.Internal,
                RoundDate = DateTime.Today,
                AssignedTo = "مقاول تجريبي",
                DueDate = DateTime.Today.AddDays(3),
                IsClientVisible = clientVisible,
                VisibilityConfirmed = true
            };

        private SiteAttachment AddEvidence(
            AppDbContext context, SiteNote note, string role,
            string fileName = "after.jpg")
        {
            string path = Path.Combine(_dir,
                Guid.NewGuid().ToString("N") + "-" + fileName);
            // JPEG صغير صالح شكليًا للتضمين في PDF
            File.WriteAllBytes(path, Convert.FromBase64String(
                "/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAP//////////////////////////////////////////////////////////////////////////////////////2wBDAf//////////////////////////////////////////////////////////////////////////////////////wAARCAABAAEDASIAAhEBAxEB/8QAFAABAAAAAAAAAAAAAAAAAAAACf/EABQQAQAAAAAAAAAAAAAAAAAAAAD/xAAUAQEAAAAAAAAAAAAAAAAAAAAA/8QAFBEBAAAAAAAAAAAAAAAAAAAAAP/aAAwDAQACEQMRAD8AvwH/2Q=="));
            var attachment = new SiteAttachment
            {
                ProjectId = note.ProjectId,
                NoteId = note.Id,
                FileName = fileName,
                FilePath = path,
                SnagPhotoRole = role,
                ContentHash = SnagService.Sha256Hex(
                    File.ReadAllBytes(path)),
                ShowInClientReport = false,
                UploadedAt = DateTime.UtcNow
            };
            context.SiteAttachments.Add(attachment);
            context.SaveChanges();
            return attachment;
        }

        // ---------- منطق نقي وصلاحيات ----------

        [Fact]
        public void Logic_TransitionsEvidenceAndSelfApproval()
        {
            Assert.True(SnagLogic.IsTransitionAllowed(
                SnagStates.Open, SnagStates.InRepair));
            Assert.False(SnagLogic.IsTransitionAllowed(
                SnagStates.Open, SnagStates.ClosedApproved));
            Assert.True(SnagLogic.IsTransitionAllowed(
                SnagStates.ClosedApproved, SnagStates.Reopened));
            Assert.True(SnagLogic.EvidenceRequired(
                SnagKinds.Defect, SnagSeverities.Blocker));
            Assert.True(SnagLogic.EvidenceRequired(
                SnagKinds.Defect, SnagSeverities.Major));
            Assert.False(SnagLogic.EvidenceRequired(
                SnagKinds.Defect, SnagSeverities.Minor));
            // المستندي نوع مستقل: دليله مستند مهما كانت خطورته
            Assert.True(SnagLogic.EvidenceRequired(
                SnagKinds.Documentary, SnagSeverities.Minor));
            Assert.Equal(SnagAttachmentRoles.Document,
                SnagLogic.RequiredEvidenceRole(SnagKinds.Documentary));
            // منع اعتماد الذات بالمفتاح لا بالاسم
            Assert.True(SnagLogic.IsSelfApproval(5, 5));
            Assert.False(SnagLogic.IsSelfApproval(5, 6));
            Assert.False(SnagLogic.IsSelfApproval(null, 5));
            // مرآة Status ثلاث قيم فقط
            Assert.Equal("مغلقة",
                SnagLogic.GeneralStatusFor(SnagStates.ClosedApproved));
            Assert.Equal("قيد المعالجة",
                SnagLogic.GeneralStatusFor(SnagStates.AwaitingVerification));
            Assert.Equal("مفتوحة",
                SnagLogic.GeneralStatusFor(SnagStates.Deferred));
        }

        [Fact]
        public void Permission_ApproveSnagClosure_AdminManagerOnly()
        {
            Assert.True(PermissionService.Can(
                UserRole.Admin, AppPermission.ApproveSnagClosure));
            Assert.True(PermissionService.Can(
                UserRole.Manager, AppPermission.ApproveSnagClosure));
            Assert.False(PermissionService.Can(
                UserRole.Accountant, AppPermission.ApproveSnagClosure));
            Assert.False(PermissionService.Can(
                UserRole.Employee, AppPermission.ApproveSnagClosure));
            Assert.False(PermissionService.Can(
                UserRole.Viewer, AppPermission.ApproveSnagClosure));
        }

        [Fact]
        public void Derive_CloseThenReopenFromEvents_NotCache()
        {
            var t = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
            var events = new[]
            {
                new SiteNoteEvent
                {
                    EventType = SiteNoteEventTypes.Created,
                    ToState = SnagStates.Open, OccurredAtUtc = t
                },
                new SiteNoteEvent
                {
                    EventType = SiteNoteEventTypes.ClosureApproved,
                    FromState = SnagStates.AwaitingVerification,
                    ToState = SnagStates.ClosedApproved,
                    OccurredAtUtc = t.AddHours(1), ActorUserKey = 2
                },
                new SiteNoteEvent
                {
                    EventType = SiteNoteEventTypes.Reopened,
                    FromState = SnagStates.ClosedApproved,
                    ToState = SnagStates.Reopened,
                    OccurredAtUtc = t.AddHours(2), ActorUserKey = 3
                }
            };
            // ذاكرة عمود قديمة تقول مغلقة — الأحداث تحكم
            var derived = SnagLogic.Derive(events, SnagStates.ClosedApproved);
            Assert.Equal(SnagStates.Reopened, derived.State);
            Assert.Equal(1, derived.ReopenCount);
            Assert.Null(derived.ClosedAtUtc);
        }

        // ---------- خدمة: إنشاء وانتقالات ودليل ----------

        [Fact]
        public async Task Create_SeparateFlag_StatusAndCategoryUntouched()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(Input(projectId), Admin);
            Assert.True(note.IsSnag);
            Assert.Equal(1, note.SnagNumber);
            Assert.Equal(SnagStates.Open, note.SnagState);
            Assert.Equal("مفتوحة", note.Status);
            Assert.Equal(SiteNoteCategories.General, note.Category);
            var events = await service.EventsAsync(note.Id);
            Assert.Single(events);
            Assert.Equal(SiteNoteEventTypes.Created, events[0].EventType);
            Assert.False(string.IsNullOrWhiteSpace(events[0].Id));
        }

        [Fact]
        public async Task Create_VisibilityMustBeExplicit()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var input = Input(projectId);
            input.VisibilityConfirmed = false;
            await Assert.ThrowsAsync<SnagException>(
                () => service.CreateAsync(input, Admin));
        }

        [Fact]
        public async Task Major_RequiresAfterPhoto_ThenOtherApproverCloses()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(Input(projectId), Admin);
            await service.TransitionAsync(
                note.Id, SnagStates.InRepair, Employee);
            // بلا صورة بعد: طلب التحقق مرفوض لبند رئيسي
            await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(note.Id,
                    SnagStates.AwaitingVerification, Employee, "خلصت"));
            AddEvidence(context, note, SnagAttachmentRoles.After);
            await service.TransitionAsync(note.Id,
                SnagStates.AwaitingVerification, Employee, "خلصت");
            // موظف لا يعتمد إغلاقًا أصلًا
            await Assert.ThrowsAsync<PermissionDeniedException>(() =>
                service.TransitionAsync(note.Id,
                    SnagStates.ClosedApproved, Employee));
            // مدير غير من طلب التحقق يعتمد
            var ev = await service.TransitionAsync(note.Id,
                SnagStates.ClosedApproved, Manager, "تم التحقق");
            Assert.False(ev.IsExceptionalApproval);
            Assert.False(string.IsNullOrWhiteSpace(ev.EvidenceHash));
            var items = await service.ListAsync(projectId);
            Assert.Equal(SnagStates.ClosedApproved, items[0].Derived.State);
            Assert.Equal("مغلقة", items[0].Note.Status);
        }

        [Fact]
        public async Task SelfApproval_Blocked_ExceptionalWithReasonPrintedInAudit()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(
                Input(projectId, severity: SnagSeverities.Minor), Admin);
            await service.TransitionAsync(note.Id,
                SnagStates.AwaitingVerification, Admin,
                "إصلاح بسيط بتعليق موثق بلا صورة");
            // اعتماد ذات صامت مرفوض
            await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(note.Id,
                    SnagStates.ClosedApproved, Admin));
            // استثناء بلا سبب مرفوض أيضًا
            await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(note.Id,
                    SnagStates.ClosedApproved, Admin,
                    exceptionalApproval: true, exceptionalReason: "  "));
            var ev = await service.TransitionAsync(note.Id,
                SnagStates.ClosedApproved, Admin,
                exceptionalApproval: true,
                exceptionalReason: "مكتب شخص واحد ولا معتمِد آخر متاح");
            Assert.True(ev.IsExceptionalApproval);
            Assert.Contains("استثنائي", ev.Reason);
            // دخل سجل تدقيق بند 6
            var audit = context.AuditEntries.AsNoTracking()
                .Where(a => a.EntityType == nameof(SiteNoteEvent))
                .ToList();
            Assert.NotEmpty(audit);
            Assert.Contains(audit, a =>
                a.ChangesJson.Contains("IsExceptionalApproval")
                || a.Summary.Contains("استثنائي"));
        }

        // ---------- حارس الاعتماد الذاتي: الحالات الثلاث ----------
        // بذرة مستخدمين حقيقية في جدول Users: الفاعل مسؤول
        // نشط، والمعتمد الآخر مدير نشط أو معطَّل بحسب الحالة.

        private static (SnagActor Self, SnagActor Other)
            SeedApproverUsers(AppDbContext context, bool otherActive)
        {
            var self = new User
            {
                Username = "self10", PasswordHash = "x",
                Role = UserRole.Admin, IsActive = true
            };
            var other = new User
            {
                Username = "other10", PasswordHash = "x",
                Role = UserRole.Manager, IsActive = otherActive
            };
            context.Users.AddRange(self, other);
            context.SaveChanges();
            return (new SnagActor(self.Id, self.Username, UserRole.Admin),
                    new SnagActor(
                        other.Id, other.Username, UserRole.Manager));
        }

        private static async Task<int> AwaitingSelfVerification(
            SnagService service, int projectId, SnagActor self)
        {
            var note = await service.CreateAsync(
                Input(projectId, severity: SnagSeverities.Minor), self);
            await service.TransitionAsync(note.Id,
                SnagStates.AwaitingVerification, self,
                "إصلاح بسيط بتعليق موثق بلا صورة");
            return note.Id;
        }

        [Fact]
        public async Task SelfClosure_WithActiveOtherApprover_RejectedDespiteFlagAndReason()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var (self, other) = SeedApproverUsers(context,
                otherActive: true);
            var service = new SnagService(context);
            int noteId = await AwaitingSelfVerification(
                service, projectId, self);
            var ex = await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(noteId,
                    SnagStates.ClosedApproved, self,
                    exceptionalApproval: true,
                    exceptionalReason: "سبب مكتوب رغم وجود بديل"));
            Assert.Contains("يوجد مسؤول أو مدير آخر", ex.Message);
            Assert.Contains("معتمد آخر", ex.Message);
            // لا إغلاق ولا حدث اعتماد من المحاولة المرفوضة
            var items = await service.ListAsync(projectId);
            Assert.Equal(SnagStates.AwaitingVerification,
                items[0].Derived.State);
            Assert.DoesNotContain(await service.EventsAsync(noteId),
                e => e.EventType
                    == SiteNoteEventTypes.ClosureApproved);
            // والمعتمد الآخر نفسه يعتمد طبيعيًا بلا استثناء
            var ev = await service.TransitionAsync(noteId,
                SnagStates.ClosedApproved, other, "تم التحقق");
            Assert.False(ev.IsExceptionalApproval);
            items = await service.ListAsync(projectId);
            Assert.Equal(SnagStates.ClosedApproved,
                items[0].Derived.State);
        }

        [Fact]
        public async Task SelfClosure_WithOnlyInactiveOtherApprover_ExceptionalWithReasonDocumented()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var (self, _) = SeedApproverUsers(context,
                otherActive: false);
            var service = new SnagService(context);
            int noteId = await AwaitingSelfVerification(
                service, projectId, self);
            var ev = await service.TransitionAsync(noteId,
                SnagStates.ClosedApproved, self,
                exceptionalApproval: true,
                exceptionalReason:
                    "المدير الآخر حسابه معطَّل ولا معتمد نشط غيري");
            Assert.True(ev.IsExceptionalApproval);
            Assert.Contains("استثنائي", ev.Reason);
            Assert.Contains("معطَّل", ev.Reason);
            var note = await context.SiteNotes.AsNoTracking()
                .SingleAsync(n => n.Id == noteId);
            Assert.True(note.ClosureWasExceptional);
            // دخل سجل تدقيق بند 6 كما هو قائم
            var audit = context.AuditEntries.AsNoTracking()
                .Where(a => a.EntityType == nameof(SiteNoteEvent))
                .ToList();
            Assert.Contains(audit, a =>
                a.ChangesJson.Contains("IsExceptionalApproval")
                || a.Summary.Contains("استثنائي"));
        }

        [Fact]
        public async Task SelfClosure_WithoutOtherApprover_NoReasonOrNoFlag_Rejected()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var (self, _) = SeedApproverUsers(context,
                otherActive: false);
            var service = new SnagService(context);
            int noteId = await AwaitingSelfVerification(
                service, projectId, self);
            // بلا علم وبلا سبب
            await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(noteId,
                    SnagStates.ClosedApproved, self));
            // علم بلا سبب مكتوب
            await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(noteId,
                    SnagStates.ClosedApproved, self,
                    exceptionalApproval: true, exceptionalReason: "  "));
            // سبب بلا علم استثناء
            await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(noteId,
                    SnagStates.ClosedApproved, self,
                    exceptionalReason: "سبب بلا علم"));
            var items = await service.ListAsync(projectId);
            Assert.Equal(SnagStates.AwaitingVerification,
                items[0].Derived.State);
            Assert.DoesNotContain(await service.EventsAsync(noteId),
                e => e.EventType
                    == SiteNoteEventTypes.ClosureApproved);
        }

        [Fact]
        public async Task Documentary_RequiresDocumentEvidence()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(Input(projectId,
                title: "رسومات كما نُفذ", severity: SnagSeverities.Minor,
                kind: SnagKinds.Documentary), Admin);
            await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(note.Id,
                    SnagStates.AwaitingVerification, Employee, "جاهز"));
            AddEvidence(context, note, SnagAttachmentRoles.Document,
                "as-built.pdf");
            await service.TransitionAsync(note.Id,
                SnagStates.AwaitingVerification, Employee, "استُلم");
            await service.TransitionAsync(note.Id,
                SnagStates.ClosedApproved, Manager);
            var items = await service.ListAsync(projectId);
            Assert.Equal(SnagStates.ClosedApproved, items[0].Derived.State);
        }

        [Fact]
        public async Task DeferNotDefectReopen_RequireReasons_HistoryKept()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(
                Input(projectId, severity: SnagSeverities.Minor), Admin);
            await Assert.ThrowsAsync<SnagException>(() =>
                service.TransitionAsync(note.Id, SnagStates.Deferred,
                    Admin, deferredUntil: DateTime.Today.AddDays(10)));
            await service.TransitionAsync(note.Id, SnagStates.Deferred,
                Admin, "اتفاق مع العميل على التأجيل",
                deferredUntil: DateTime.Today.AddDays(10));
            await service.TransitionAsync(note.Id,
                SnagStates.AwaitingVerification, Employee, "نُفذ");
            await service.TransitionAsync(note.Id,
                SnagStates.ClosedApproved, Manager);
            await service.TransitionAsync(note.Id, SnagStates.Reopened,
                Employee, "رجع العيب بعد أسبوع");
            var events = await service.EventsAsync(note.Id);
            Assert.Equal(5, events.Count); // إنشاء+تأجيل+تحقق+إغلاق+فتح
            Assert.Contains(events, e =>
                e.EventType == SiteNoteEventTypes.ClosureApproved);
            var items = await service.ListAsync(projectId);
            Assert.Equal(SnagStates.Reopened, items[0].Derived.State);
            Assert.Equal(1, items[0].Derived.ReopenCount);
            Assert.Equal("مفتوحة", items[0].Note.Status);
        }

        [Fact]
        public async Task VisibilityChange_ToInternalRequiresReason_Evented()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(Input(projectId), Admin);
            await Assert.ThrowsAsync<SnagException>(() =>
                service.ChangeVisibilityAsync(note.Id, false, Admin, null));
            await service.ChangeVisibilityAsync(
                note.Id, false, Admin, "تبين أنه داخلي بالخطأ");
            var clientItems = await service.ListClientVisibleAsync(projectId);
            Assert.Empty(clientItems);
            var events = await service.EventsAsync(note.Id);
            Assert.Contains(events, e =>
                e.EventType == SiteNoteEventTypes.VisibilityChanged);
        }

        [Fact]
        public async Task AppendOnly_EventModifyOrDeleteRefused()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(Input(projectId), Admin);
            var ev = context.SiteNoteEvents.First();
            ev.Reason = "عبث";
            Assert.Throws<InvalidOperationException>(
                () => context.SaveChanges());
            context.ChangeTracker.Clear();
            var ev2 = context.SiteNoteEvents.First();
            context.SiteNoteEvents.Remove(ev2);
            Assert.Throws<InvalidOperationException>(
                () => context.SaveChanges());
        }

        // ---------- تقرير محفوظ وتسرب داخلي ومانع ----------

        [Fact]
        public async Task ClientReport_ExcludesInternal_StoredPdfAndSnapshot()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var visible = await service.CreateAsync(
                Input(projectId, title: "عيب ظاهر للعميل"), Admin);
            AddEvidence(context, visible, SnagAttachmentRoles.Before,
                "before.jpg");
            await service.CreateAsync(Input(projectId,
                title: "عيب داخلي سري", clientVisible: false), Admin);

            var report = await service.GenerateReportAsync(
                projectId, forClient: true, roundType: null,
                includePhotos: true, blockerOverrideReason: null, Admin);
            Assert.Equal(1, report.ItemCount);
            Assert.True(report.PdfBytes.Length > 1000);
            Assert.Equal("%PDF",
                System.Text.Encoding.ASCII.GetString(report.PdfBytes, 0, 4));
            Assert.Contains("عيب ظاهر للعميل", report.SnapshotJson);
            Assert.DoesNotContain("عيب داخلي سري", report.SnapshotJson);
            // محفوظ داخل القاعدة فعلًا
            var stored = context.SnagReports.AsNoTracking().Single();
            Assert.Equal(report.Id, stored.Id);
            // تصديره يطابق بصمته
            string outPath = Path.Combine(_dir, "out.pdf");
            await service.ExportReportToFileAsync(report.Id, outPath, Admin);
            Assert.Equal(report.PdfBytes, File.ReadAllBytes(outPath));
            // مسح توقيع العميل يُحفظ داخل القاعدة مربوطًا به
            string scan = Path.Combine(_dir, "signed.pdf");
            File.WriteAllBytes(scan, report.PdfBytes);
            var signature = await service.AttachSignedScanAsync(
                report.Id, scan, Admin);
            Assert.Equal(report.Id, signature.ReportId);
            Assert.NotEmpty(context.SnagReportSignatures.AsNoTracking());
        }

        [Fact]
        public async Task ClientReport_BlockerOpen_OverrideReasonDocumented()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            await service.CreateAsync(Input(projectId,
                title: "مانع تسليم", severity: SnagSeverities.Blocker),
                Admin);
            await Assert.ThrowsAsync<SnagBlockerOverrideRequiredException>(
                () => service.GenerateReportAsync(projectId, true, null,
                    true, null, Admin));
            var report = await service.GenerateReportAsync(
                projectId, true, null, true,
                "اتفاق مكتوب مع العميل على الاستلام مع بقاء البند",
                Admin);
            Assert.Equal(1, report.BlockerOpenCount);
            Assert.Contains("اتفاق مكتوب", report.BlockerOverrideReason);
            // التجاوز دخل التدقيق مع التقرير
            Assert.Contains(context.AuditEntries.AsNoTracking().ToList(),
                a => a.EntityType == nameof(SnagReport));
            var (blockers, warning) =
                await service.BlockerCheckAsync(projectId);
            Assert.Equal(1, blockers);
            Assert.Contains("مانع", warning);
        }

        [Fact]
        public async Task ReportSnapshot_VisibilityAtGenerationSurvivesLaterChange()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(
                Input(projectId, title: "كان ظاهرًا وقت الطباعة"), Admin);
            var report = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            await service.ChangeVisibilityAsync(
                note.Id, false, Admin, "قرار لاحق");
            var stored = context.SnagReports.AsNoTracking()
                .Single(r => r.Id == report.Id);
            Assert.Contains("كان ظاهرًا وقت الطباعة", stored.SnapshotJson);
            Assert.Contains("\"IsClientVisible\":true", stored.SnapshotJson);
        }

        // ---------- لوحة صباح ----------

        [Fact]
        public void MorningAlert_BlockerAndOverdueOnly()
        {
            var today = new DateTime(2026, 12, 23);
            var alerts = SmartAlertsBuilder.Build(
                Array.Empty<ClientBalanceInput>(),
                Array.Empty<SupervisionReceivableInput>(),
                Array.Empty<ContractExpiryInput>(),
                Array.Empty<LicenseWorkflowInput>(),
                today,
                snags: new[]
                {
                    new SnagAlertInput(1, "مشروع", 1, "مانع",
                        "صالة", SnagSeverities.Blocker,
                        SnagStates.Open, today.AddDays(5), "مقاول"),
                    new SnagAlertInput(1, "مشروع", 2, "متأخر",
                        "مطبخ", SnagSeverities.Minor,
                        SnagStates.InRepair, today.AddDays(-2), "مقاول"),
                    new SnagAlertInput(1, "مشروع", 3, "بسيط في موعده",
                        "حمام", SnagSeverities.Minor,
                        SnagStates.Open, today.AddDays(5), "مقاول"),
                    new SnagAlertInput(1, "مشروع", 4, "مانع مغلق",
                        "صالة", SnagSeverities.Blocker,
                        SnagStates.ClosedApproved, today.AddDays(-5),
                        "مقاول")
                });
            var snagAlerts = alerts
                .Where(a => a.Kind == SmartAlertKind.Snag).ToList();
            Assert.Equal(2, snagAlerts.Count);
            Assert.Contains(snagAlerts,
                a => a.Priority == NotificationPriority.Critical);
        }

        // ---------- هجرة ----------

        [Fact]
        public void Migration_Applies_OldNoteStaysGeneral()
        {
            using var context = NewContext("migrated.db");
            context.Database.Migrate();
            var migrations = context.Database.GetAppliedMigrations().ToList();
            Assert.Contains(migrations,
                m => m.EndsWith("AddSnagHandoverNotes"));
            // ملاحظة عامة بعد الهجرة بلا أي تصنيف تسليم تخميني
            var client = new Client
            {
                ClientCode = "C-911", OwnerName = "عميل",
                PieceNumber = "911", PhoneNumber = "01001234567"
            };
            context.Clients.Add(client);
            var type = new SiteProjectType { TypeName = "سكني" };
            context.SiteProjectTypes.Add(type);
            context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "P-911", ProjectName = "مشروع",
                ClientId = client.ID, SiteAddress = "عنوان",
                ProjectTypeId = type.Id
            };
            context.SiteProjects.Add(project);
            context.SaveChanges();
            var note = new SiteNote
            {
                ProjectId = project.Id, Title = "ملاحظة عامة قديمة",
                Details = "تفاصيل", Status = "مفتوحة"
            };
            context.SiteNotes.Add(note);
            context.SaveChanges();
            Assert.False(note.IsSnag);
            Assert.Null(note.SnagState);
        }

        // ---------- دمج اتحاد الأحداث ----------

        private string RawDb(string name, Action<SqliteConnection> seed)
        {
            string path = Path.Combine(_dir, name);
            using var con = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE SiteNotes (
                    Id INTEGER PRIMARY KEY, ProjectId INTEGER,
                    Title TEXT, Status TEXT, IsSnag INTEGER,
                    SnagState TEXT, SnagNumber INTEGER);
                CREATE TABLE SiteNoteEvents (
                    Id TEXT PRIMARY KEY, NoteId INTEGER,
                    ProjectId INTEGER, EventType TEXT,
                    FromState TEXT, ToState TEXT,
                    OccurredAtUtc TEXT, ActorUserKey INTEGER,
                    Reason TEXT, IsExceptionalApproval INTEGER);
                CREATE TABLE SnagReports (
                    Id TEXT PRIMARY KEY, ProjectId INTEGER,
                    Audience TEXT, PdfBytes BLOB, PdfSha256 TEXT);";
            cmd.ExecuteNonQuery();
            seed(con);
            return path;
        }

        private static void Exec(SqliteConnection con, string sql)
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        [Fact]
        public void Merge_EventsUnion_CloseAndReopenBothSurvive()
        {
            string noteRow =
                "INSERT INTO SiteNotes VALUES " +
                "(1, 1, 'بند', 'قيد المعالجة', 1, 'بانتظار التحقق', 1);";
            string created =
                "INSERT INTO SiteNoteEvents VALUES " +
                "('aaaaaaaa-0000-0000-0000-000000000001', 1, 1, " +
                "'Created', NULL, 'مفتوحة', '2026-12-23 09:00:00', 1, '', 0);";
            string basePath = RawDb("base.db", con =>
            {
                Exec(con, noteRow);
                Exec(con, created);
            });
            // جهاز أغلق، وجهاز آخر أعاد الفتح بعده زمنيًا
            string localPath = RawDb("local.db", con =>
            {
                Exec(con, noteRow);
                Exec(con, created);
                Exec(con,
                    "INSERT INTO SiteNoteEvents VALUES " +
                    "('aaaaaaaa-0000-0000-0000-000000000002', 1, 1, " +
                    "'ClosureApproved', 'بانتظار التحقق', 'مغلقة معتمدة', " +
                    "'2026-12-23 10:00:00', 2, '', 0);");
                Exec(con,
                    "INSERT INTO SnagReports VALUES " +
                    "('bbbbbbbb-0000-0000-0000-000000000001', 1, 'عميل', " +
                    "X'25504446', 'abc');");
            });
            string cloudPath = RawDb("cloud.db", con =>
            {
                Exec(con, noteRow);
                Exec(con, created);
                Exec(con,
                    "INSERT INTO SiteNoteEvents VALUES " +
                    "('aaaaaaaa-0000-0000-0000-000000000003', 1, 1, " +
                    "'Reopened', 'مغلقة معتمدة', 'أُعيد فتحها', " +
                    "'2026-12-23 11:00:00', 3, 'رجع العيب', 0);");
            });
            string output = Path.Combine(_dir, "merged.db");
            var result = new ThreeWayMergeService().Merge(
                basePath, localPath, cloudPath, output);
            Assert.True(result.IntegrityOk);

            using var con = new SqliteConnection(
                $"Data Source={output};Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText =
                "SELECT EventType, ToState, OccurredAtUtc, Id " +
                "FROM SiteNoteEvents ORDER BY OccurredAtUtc";
            var events = new List<SiteNoteEvent>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                    events.Add(new SiteNoteEvent
                    {
                        Id = reader.GetString(3),
                        EventType = reader.GetString(0),
                        ToState = reader.GetString(1),
                        OccurredAtUtc = DateTime.Parse(reader.GetString(2))
                    });
            }
            Assert.Equal(3, events.Count);
            // الحالة مشتقة من الاتحاد: إعادة الفتح الأحدث تحكم
            // ولا يرتد البند لحالة الأصل بدمج حقول
            Assert.Equal(SnagStates.Reopened,
                SnagLogic.Derive(events, SnagStates.AwaitingVerification)
                    .State);
            using var cmd2 = con.CreateCommand();
            cmd2.CommandText = "SELECT COUNT(*) FROM SnagReports";
            Assert.Equal(1L, Convert.ToInt64(cmd2.ExecuteScalar()));
        }

        [Fact]
        public void Merge_SameEventGuidDifferentContent_Refused()
        {
            string noteRow =
                "INSERT INTO SiteNotes VALUES " +
                "(1, 1, 'بند', 'مفتوحة', 1, 'مفتوحة', 1);";
            string EventRow(string reason) =>
                "INSERT INTO SiteNoteEvents VALUES " +
                "('aaaaaaaa-0000-0000-0000-000000000009', 1, 1, " +
                $"'Created', NULL, 'مفتوحة', '2026-12-23 09:00:00', 1, '{reason}', 0);";
            string basePath = RawDb("base2.db", con =>
            {
                Exec(con, noteRow);
                Exec(con, EventRow("أصل"));
            });
            string localPath = RawDb("local2.db", con =>
            {
                Exec(con, noteRow);
                Exec(con, EventRow("عُدّل محليًا"));
            });
            string cloudPath = RawDb("cloud2.db", con =>
            {
                Exec(con, noteRow);
                Exec(con, EventRow("أصل"));
            });
            Assert.Throws<MergeRefusedException>(() =>
                new ThreeWayMergeService().Merge(basePath, localPath,
                    cloudPath, Path.Combine(_dir, "merged2.db")));
        }
        // ---------- إصلاحات مراجعة سند البعدية 2138-2139 ----------

        private static byte[] NoisePng(int width, int height)
        {
            var random = new Random(42);
            int stride = width * 4;
            var pixels = new byte[stride * height];
            random.NextBytes(pixels);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(
                width, height, 96, 96,
                System.Windows.Media.PixelFormats.Bgra32, null,
                pixels, stride);
            var encoder =
                new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(
                System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }

        [Fact]
        public void ReportImage_CappedAt60Kb_ReportCappedAt5Mb()
        {
            byte[] noise = NoisePng(1200, 900);
            Assert.True(noise.Length > SnagService.MaxReportImageBytes);
            byte[]? capped = SnagService.CapReportImageBytes(noise);
            Assert.NotNull(capped);
            Assert.True(capped!.Length <= SnagService.MaxReportImageBytes);
            Assert.Throws<SnagException>(() => SnagService.EnsureReportSize(
                new byte[SnagService.MaxReportPdfBytes + 1]));
            SnagService.EnsureReportSize(
                new byte[SnagService.MaxReportPdfBytes]);
        }

        [Fact]
        public async Task Report_SameSnapshotSameRound_ReturnsExisting()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            await service.CreateAsync(Input(projectId), Admin);
            var first = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            var second = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            Assert.Equal(first.Id, second.Id);
            Assert.Single(context.SnagReports.AsNoTracking().ToList());
            // تغيير حقيقي في اللقطة يولّد تقريرًا جديدًا
            await service.CreateAsync(
                Input(projectId, title: "بند إضافي"), Admin);
            var third = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            Assert.NotEqual(first.Id, third.Id);
        }

        [Fact]
        public async Task DuplicateNumber_DisplaySuffixAndInternalMark()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var first = await service.CreateAsync(Input(projectId), Admin);
            var second = await service.CreateAsync(
                Input(projectId, title: "بند جهاز آخر"), Admin);
            // محاكاة رصد جهازين معًا قبل المزامنة: الرقم نفسه
            second.SnagNumber = first.SnagNumber;
            await context.SaveChangesAsync();
            var items = await service.ListAsync(projectId);
            Assert.Equal(2, items.Count);
            Assert.All(items, i => Assert.True(i.IsDuplicateNumber));
            Assert.Equal(
                new[] { "S-001", "S-001/2" },
                items.Select(i => i.NumberText).OrderBy(x => x).ToArray());
            Assert.All(items, i =>
                Assert.Contains("رقم مكرر بعد المزامنة", i.SummaryLine));
            var report = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            Assert.Contains("S-001/2", report.SnapshotJson);
        }

        [Fact]
        public async Task SignedScan_ImageDownscaledTo1600()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            await service.CreateAsync(Input(projectId), Admin);
            var report = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            string scanPath = Path.Combine(_dir, "scan.png");
            await File.WriteAllBytesAsync(scanPath, NoisePng(3200, 2400));
            var signature = await service.AttachSignedScanAsync(
                report.Id, scanPath, Admin);
            var image = new System.Windows.Media.Imaging.BitmapImage();
            using (var stream = new MemoryStream(signature.FileBytes))
            {
                image.BeginInit();
                image.CacheOption =
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
            }
            Assert.True(Math.Max(image.PixelWidth, image.PixelHeight)
                        <= 1600);
            Assert.EndsWith(".jpg", signature.FileName);
        }

        [Fact]
        public async Task RecoveryExport_LocalOnlyRowsCountedAndWritten()
        {
            var (local, projectId) = Seed("local-rec.db");
            using var _l = local;
            var service = new SnagService(local);
            var note = await service.CreateAsync(Input(projectId), Admin);
            var report = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            string localPath = Path.Combine(_dir, "local-rec.db");

            var (cloud, _) = Seed("cloud-rec.db");
            using var _c = cloud;
            string cloudPath = Path.Combine(_dir, "cloud-rec.db");
            cloud.Dispose();
            local.Dispose();

            var counts = SnagRecoveryExport.Compare(localPath, cloudPath);
            Assert.Equal(1, counts.Events);
            Assert.Equal(1, counts.Reports);
            Assert.Equal(0, counts.Signatures);

            string outPath = Path.Combine(_dir, "recovery.json");
            var written = SnagRecoveryExport.WriteRecoveryFile(
                localPath, cloudPath, outPath);
            Assert.Equal(counts, written);
            string json = await File.ReadAllTextAsync(outPath);
            Assert.Contains(report.Id, json);
            Assert.Contains("لا استيراد تلقائي", json);
            // بلا غائب: لا ملف جديد
            string nonePath = Path.Combine(_dir, "recovery-none.json");
            var none = SnagRecoveryExport.WriteRecoveryFile(
                cloudPath, cloudPath, nonePath);
            Assert.Equal(0, none.Total);
            Assert.False(File.Exists(nonePath));
            _ = note;
        }

        [Fact]
        public async Task Report_AttachmentAddedAfterGeneration_NewReport()
        {
            var (context, projectId) = Seed();
            using var _ = context;
            var service = new SnagService(context);
            var note = await service.CreateAsync(Input(projectId), Admin);
            var first = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            Assert.Contains("\"AttachmentCount\":0", first.SnapshotJson);
            AddEvidence(context, note, SnagAttachmentRoles.After);
            var second = await service.GenerateReportAsync(
                projectId, true, null, false, null, Admin);
            Assert.NotEqual(first.Id, second.Id);
            Assert.Contains("\"AttachmentCount\":1", second.SnapshotJson);
            Assert.Contains("\"ContentHash\"", second.SnapshotJson);
        }

        [Fact]
        public async Task RecoveryExport_OverCap_SummaryWithoutBase64()
        {
            var (local, projectId) = Seed("local-big.db");
            using var _l = local;
            local.SnagReports.Add(new SnagReport
            {
                ProjectId = projectId,
                Audience = "عميل",
                GeneratedAtUtc = DateTime.UtcNow,
                FileName = "big.pdf",
                PdfBytes = new byte[8 * 1024 * 1024],
                PdfSha256 = "x",
                SnapshotJson = "{}"
            });
            await local.SaveChangesAsync();
            string localPath = Path.Combine(_dir, "local-big.db");
            var (cloud, _) = Seed("cloud-big.db");
            string cloudPath = Path.Combine(_dir, "cloud-big.db");
            cloud.Dispose();
            local.Dispose();

            string outPath = Path.Combine(_dir, "recovery-big.json");
            var counts = SnagRecoveryExport.WriteRecoveryFile(
                localPath, cloudPath, outPath);
            Assert.Equal(1, counts.Reports);
            string json = await File.ReadAllTextAsync(outPath);
            Assert.Contains("\"SummaryOnly\": true", json);
            Assert.Contains("المحتوى الكامل في نسخة الأمان", json);
            Assert.True(new FileInfo(outPath).Length
                        < SnagRecoveryExport.MaxRecoveryFileBytes);
        }

    }
}
