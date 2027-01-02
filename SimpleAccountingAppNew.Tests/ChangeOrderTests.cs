using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 7 — أوامر التغيير واعتماد العميل: منطق نقي وخدمة
    /// وهجرة ودمج جهازين، كلها على بيانات اصطناعية ومسارات
    /// مؤقتة فقط. لا قاعدة حية ولا ملف مكتب حقيقي.
    /// </summary>
    public class ChangeOrderTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-change-orders-" + Guid.NewGuid().ToString("N"));

        public ChangeOrderTests() => Directory.CreateDirectory(_dir);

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

        private static readonly ChangeOrderActor Admin =
            new(1, "admin", UserRole.Admin);
        private static readonly ChangeOrderActor Manager =
            new(2, "manager", UserRole.Manager);
        private static readonly ChangeOrderActor Employee =
            new(3, "employee", UserRole.Employee);
        private static readonly ChangeOrderActor Viewer =
            new(4, "viewer", UserRole.Viewer);

        private static readonly byte[] Png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

        private sealed record Seed(
            int ClientId, int ProjectId, int StageId,
            int ContractId, int SnagNoteId);

        private static Seed SeedProject(
            AppDbContext context, decimal feePercentage = 4.5m)
        {
            // Explicit system actor: seeding must not depend on a
            // LoggedInUser another parallel test happened to set.
            using var seedScope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار أوامر التغيير");
            var client = new Client
            {
                ClientCode = "C-701", OwnerName = "عميل تجريبي",
                PieceNumber = "701", PhoneNumber = "01000000000"
            };
            context.Clients.Add(client);
            var type = new SiteProjectType { TypeName = "سكني" };
            context.SiteProjectTypes.Add(type);
            var engineer = new Engineer { Name = "مهندس تجريبي" };
            context.Engineers.Add(engineer);
            context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "P-701", ProjectName = "مشروع تجريبي",
                ClientId = client.ID, SiteAddress = "عنوان تجريبي",
                ProjectTypeId = type.Id
            };
            context.SiteProjects.Add(project);
            context.SaveChanges();
            var stage = new SiteProjectStage
            {
                ProjectId = project.Id, StageName = "الخرسانات",
                SortOrder = 1, Status = "قيد التنفيذ",
                PlannedStartDate = new DateTime(2026, 12, 1),
                PlannedEndDate = new DateTime(2026, 12, 31),
                PlannedDurationDays = 31,
                EstimatedBudget = 1_000_000m
            };
            context.SiteProjectStages.Add(stage);
            var contract = new ProfessionalSupervisionContract
            {
                ClientId = client.ID,
                EngineerId = engineer.Id,
                ContractNumber = "SUP-701",
                ContractKind = SupervisionContractKind.Percentage,
                FeesType = "نسبة مئوية",
                FeesPercentage = feePercentage,
                ContractDate = new DateTime(2026, 1, 1)
            };
            context.ProfessionalSupervisionContracts.Add(contract);
            context.SaveChanges();
            project.SupervisionContractId = contract.ID;
            var note = new SiteNote
            {
                ProjectId = project.Id, StageId = stage.Id,
                Title = "طلب عميل إضافي", Details = "تفاصيل",
                Status = "مفتوحة", IsSnag = true,
                SnagState = SnagStates.NotDefect, SnagNumber = 1,
                SnagKind = SnagKinds.Defect,
                SnagSeverity = SnagSeverities.Minor
            };
            context.SiteNotes.Add(note);
            context.SaveChanges();
            return new Seed(client.ID, project.Id, stage.Id,
                contract.ID, note.Id);
        }

        private static ChangeOrderInput Input(
            Seed seed, string title = "إضافة غرفة تخزين") => new()
        {
            ProjectId = seed.ProjectId,
            StageId = seed.StageId,
            Title = title,
            Description = "تنفيذ غرفة تخزين إضافية بالدور الأرضي",
            ReasonCategory = ChangeOrderReasons.ClientRequest,
            DurationEffectDays = 5,
            ProposalExpiresAt = DateTime.Today.AddDays(14),
            Payer = ChangeOrderPayers.ClientDirect,
            DrawingReference = "A-101 Rev C",
            TermsText = "التنفيذ بعد الاعتماد فقط",
            FeeKind = ChangeOrderFeeKinds.Percentage,
            FeePercentage = 4.5m,
            Lines = new List<ChangeOrderLineInput>
            {
                new()
                {
                    Description = "مباني طوب", LineKind = ChangeOrderLogic.Addition,
                    Unit = "م3", Quantity = 10m, UnitPrice = 5000m,
                    PriceSource = "عرض مقاول 2026-12-20"
                },
                new()
                {
                    Description = "خصم تشطيب ملغي", LineKind = ChangeOrderLogic.Deduction,
                    Unit = "مقاولة", Quantity = 1m, UnitPrice = 5000m,
                    PriceSource = "اتفاق العميل"
                }
            }
        };

        private static async Task<int> IssuedOrder(
            AppDbContext context, Seed seed,
            ChangeOrderActor? creator = null,
            ChangeOrderActor? issuer = null,
            Action<ChangeOrderInput>? mutate = null)
        {
            var input = Input(seed);
            mutate?.Invoke(input);
            var created = await Svc(context).CreateDraftAsync(
                input, creator ?? Admin);
            await Svc(context).IssueAsync(
                created.Id, issuer ?? Manager, "مكتب تجريبي");
            return created.Id;
        }

        private sealed class ApprovalArgs
        {
            public string SignerName = "عميل تجريبي";
            public string SignerCapacity = "المالك";
            public string Method =
                ChangeOrderApprovalMethods.DeviceSignature;
            public byte[]? EvidenceBytes = Png;
            public string? EvidenceFileName = "signature.png";
            public bool ExceptionalSelfApproval;
            public string? ExceptionalReason;
        }

        private static ApprovalArgs Approval(
            byte[]? evidence = null, string fileName = "signature.png") =>
            new()
            {
                EvidenceBytes = evidence ?? Png,
                EvidenceFileName = fileName
            };

        private static ChangeOrderService Svc(AppDbContext context) =>
            new(context);

        private static Task<ChangeOrderEvent> Approve(
            AppDbContext context, int id, ApprovalArgs args,
            ChangeOrderActor actor, string office = "مكتب تجريبي") =>
            Svc(context).ApproveAsync(
                id, args.SignerName, args.SignerCapacity, args.Method,
                args.EvidenceBytes, args.EvidenceFileName, actor,
                args.ExceptionalSelfApproval, args.ExceptionalReason,
                office);

        // ---------- منطق نقي ----------

        [Fact]
        public void Logic_Totals_SignedRoundedAndFeeKinds()
        {
            var lines = new[]
            {
                new ChangeOrderLine
                {
                    LineKind = ChangeOrderLogic.Addition,
                    Quantity = 3m, UnitPrice = 33.335m
                },
                new ChangeOrderLine
                {
                    LineKind = ChangeOrderLogic.Deduction,
                    Quantity = 1m, UnitPrice = 10m
                }
            };
            var totals = ChangeOrderLogic.Totals(lines);
            Assert.Equal(100.01m, totals.Additions);
            Assert.Equal(10m, totals.Deductions);
            Assert.Equal(90.01m, totals.Net);

            Assert.Equal(4500m, ChangeOrderLogic.FeeAmount(
                ChangeOrderFeeKinds.Percentage, 4.5m, null, 100_000m));
            Assert.Equal(-4500m, ChangeOrderLogic.FeeAmount(
                ChangeOrderFeeKinds.Percentage, 4.5m, null, -100_000m));
            Assert.Equal(7000m, ChangeOrderLogic.FeeAmount(
                ChangeOrderFeeKinds.FixedAmount, null, 7000m, 100_000m));
            Assert.Equal(0m, ChangeOrderLogic.FeeAmount(
                ChangeOrderFeeKinds.None, null, null, 100_000m));
            Assert.Null(ChangeOrderLogic.FeeAmount(
                ChangeOrderFeeKinds.Undecided, null, null, 100_000m));
        }

        [Fact]
        public void Logic_Transitions_AndExpiry()
        {
            Assert.True(ChangeOrderLogic.IsTransitionAllowed(
                ChangeOrderStates.Draft, ChangeOrderStates.Proposed));
            Assert.True(ChangeOrderLogic.IsTransitionAllowed(
                ChangeOrderStates.Proposed, ChangeOrderStates.Approved));
            Assert.False(ChangeOrderLogic.IsTransitionAllowed(
                ChangeOrderStates.Draft, ChangeOrderStates.Approved));
            Assert.False(ChangeOrderLogic.IsTransitionAllowed(
                ChangeOrderStates.Approved, ChangeOrderStates.Cancelled));
            Assert.False(ChangeOrderLogic.IsTransitionAllowed(
                ChangeOrderStates.ExecutedClosed, ChangeOrderStates.Proposed));
            var today = new DateTime(2026, 12, 24);
            Assert.False(ChangeOrderLogic.IsProposalExpired(
                ChangeOrderStates.Proposed, today, today));
            Assert.True(ChangeOrderLogic.IsProposalExpired(
                ChangeOrderStates.Proposed, today.AddDays(-1), today));
            Assert.False(ChangeOrderLogic.IsProposalExpired(
                ChangeOrderStates.Proposed, null, today));
        }

        [Fact]
        public void Logic_Derive_TwoApprovalsConflictFirstGoverns()
        {
            var events = new[]
            {
                Ev(ChangeOrderEventTypes.Issued,
                    ChangeOrderStates.Draft, ChangeOrderStates.Proposed,
                    new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc)),
                Ev(ChangeOrderEventTypes.Approved,
                    ChangeOrderStates.Proposed, ChangeOrderStates.Approved,
                    new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc)),
                Ev(ChangeOrderEventTypes.Approved,
                    ChangeOrderStates.Proposed, ChangeOrderStates.Approved,
                    new DateTime(2026, 12, 24, 10, 5, 0, DateTimeKind.Utc)),
                Ev(ChangeOrderEventTypes.ExecutedClosed,
                    ChangeOrderStates.Approved,
                    ChangeOrderStates.ExecutedClosed,
                    new DateTime(2026, 12, 25, 9, 0, 0, DateTimeKind.Utc))
            };
            var derived = ChangeOrderLogic.Derive(
                events, ChangeOrderStates.Proposed);
            Assert.Equal(ChangeOrderStates.ExecutedClosed, derived.State);
            Assert.True(derived.HasConflictingApprovals);
            Assert.Equal(events[1].Id, derived.ApprovalEvent!.Id);
        }

        private static ChangeOrderEvent Ev(
            string type, string from, string to, DateTime at) => new()
        {
            Id = Guid.NewGuid().ToString("D"),
            EventType = type, FromState = from, ToState = to,
            OccurredAtUtc = at
        };

        [Fact]
        public void Logic_ContentHash_ChangesWithOneDigit()
        {
            var order = new ChangeOrder
            {
                ProjectId = 1, Number = 1, Title = "أمر",
                Description = "وصف", ReasonCategory =
                    ChangeOrderReasons.ClientRequest,
                Payer = ChangeOrderPayers.ClientDirect,
                DurationEffectDays = 0,
                FeeKind = ChangeOrderFeeKinds.None
            };
            var lines = new[]
            {
                new ChangeOrderLine
                {
                    Description = "بند", LineKind =
                        ChangeOrderLogic.Addition, Unit = "م3",
                    Quantity = 1m, UnitPrice = 100m,
                    PriceSource = "عرض"
                }
            };
            string first = ChangeOrderLogic.ContentHash(order, lines);
            lines[0].UnitPrice = 101m;
            Assert.NotEqual(first,
                ChangeOrderLogic.ContentHash(order, lines));
        }

        [Fact]
        public void SharedHelpers_DisplayNumbersAndSelfApproval()
        {
            var rows = new[]
            {
                (Id: 1, Number: (int?)1, At: new DateTime(2026, 1, 1)),
                (Id: 2, Number: (int?)1, At: new DateTime(2026, 1, 2)),
                (Id: 3, Number: (int?)2, At: new DateTime(2026, 1, 3))
            };
            var display = DisplayNumbers.For(rows,
                r => r.Id, r => r.Number, r => r.At, "CO");
            Assert.Equal("CO-001", display[1].Display);
            Assert.Equal("CO-001/2", display[2].Display);
            Assert.True(display[2].Duplicate);
            Assert.Equal("CO-002", display[3].Display);

            Assert.True(SelfApprovalGuard.IsSelfApproval(7, 7));
            // حالة 3: ذات بلا علم/سبب = رفض
            Assert.Throws<InvalidOperationException>(() =>
                SelfApprovalGuard.Resolve(7, 7, false, null, false,
                    "اعتماد ذات ممنوع", "يوجد معتمد آخر",
                    m => new InvalidOperationException(m)));
            Assert.Throws<InvalidOperationException>(() =>
                SelfApprovalGuard.Resolve(7, 7, true, "  ", false,
                    "اعتماد ذات ممنوع", "يوجد معتمد آخر",
                    m => new InvalidOperationException(m)));
            // حالة 2: ذات بلا معتمد آخر + علم + سبب = استثناء
            Assert.True(SelfApprovalGuard.Resolve(
                7, 7, true, "لا يوجد بديل اليوم", false,
                "اعتماد ذات", "يوجد معتمد آخر",
                m => new InvalidOperationException(m)));
            // حالة 1: ذات مع معتمد آخر = رفض حتى بالعلم والسبب،
            // وبرسالة تذكر وجود المعتمد الآخر
            var otherEx = Assert.Throws<InvalidOperationException>(() =>
                SelfApprovalGuard.Resolve(
                    7, 7, true, "سبب مكتوب", true,
                    "اعتماد ذات ممنوع", "يوجد معتمد آخر نشط",
                    m => new InvalidOperationException(m)));
            Assert.Contains("معتمد آخر", otherEx.Message);
            // غير الذات لا يتأثر بوجود معتمد آخر
            Assert.False(SelfApprovalGuard.Resolve(
                8, 7, false, null, true, "اعتماد ذات",
                "يوجد معتمد آخر",
                m => new InvalidOperationException(m)));
        }

        [Fact]
        public void Permission_ApproveChangeOrders_AdminManagerOnly()
        {
            Assert.True(PermissionService.Can(
                UserRole.Admin, AppPermission.ApproveChangeOrders));
            Assert.True(PermissionService.Can(
                UserRole.Manager, AppPermission.ApproveChangeOrders));
            Assert.False(PermissionService.Can(
                UserRole.Employee, AppPermission.ApproveChangeOrders));
            Assert.False(PermissionService.Can(
                UserRole.Viewer, AppPermission.ApproveChangeOrders));
        }

        // ---------- خدمة: دورة الحياة ----------

        [Fact]
        public async Task Service_CreateFromSnag_LinksNoteAndSuggestsFee()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var input = Input(seed);
            input.SourceSnagNoteId = seed.SnagNoteId;
            input.FeeKind = ChangeOrderFeeKinds.Undecided;
            input.FeePercentage = null;
            int id = (await Svc(context).CreateDraftAsync(input, Employee)).Id;
            var order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            Assert.Equal(1, order.Number);
            Assert.Equal(4.5m, order.FeeSuggestedPercentage);
            Assert.Null(order.FeePercentage);
            var note = await context.SiteNotes.AsNoTracking()
                .SingleAsync(n => n.Id == seed.SnagNoteId);
            Assert.Equal(id, note.ChangeOrderId);
            // لا استحقاق من مجرد اقتراح نسبة
            Assert.Empty(await context.SupervisionFeeAccruals.ToListAsync());
        }

        [Fact]
        public async Task Service_Issue_RequiresCompleteExplicitDecisions()
        {
            using var context = NewContext();
            var seed = SeedProject(context);

            async Task AssertIssueRefused(
                Action<ChangeOrderInput> mutate)
            {
                var input = Input(seed);
                mutate(input);
                int id = (await Svc(context).CreateDraftAsync(
                    input, Admin)).Id;
                await Assert.ThrowsAsync<ChangeOrderException>(() =>
                    Svc(context).IssueAsync(id, Manager));
                var order = await context.ChangeOrders.AsNoTracking()
                    .SingleAsync(o => o.Id == id);
                Assert.Equal(ChangeOrderStates.Draft, order.State);
            }

            await AssertIssueRefused(i => i.Lines.Clear());
            await AssertIssueRefused(i => i.Lines[0].PriceSource = "");
            await AssertIssueRefused(i => i.DurationEffectDays = null);
            await AssertIssueRefused(i =>
            {
                i.FeeKind = ChangeOrderFeeKinds.Undecided;
                i.FeePercentage = null;
            });
            await AssertIssueRefused(i =>
                i.ProposalExpiresAt = DateTime.Today.AddDays(-1));
            // موظف لا يصدر مقترحًا للاعتماد
            int okId = (await Svc(context).CreateDraftAsync(
                Input(seed), Admin)).Id;
            await Assert.ThrowsAsync<PermissionDeniedException>(() =>
                Svc(context).IssueAsync(okId, Employee));
        }

        [Fact]
        public async Task Service_Issue_FreezesProposalPdfAndHash()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var issue = await context.ChangeOrderEvents.AsNoTracking()
                .SingleAsync(e => e.ChangeOrderId == id
                    && e.EventType == ChangeOrderEventTypes.Issued);
            Assert.NotNull(issue.DocumentPdfBytes);
            Assert.Equal(
                Convert.ToHexString(SHA256.HashData(
                    issue.DocumentPdfBytes!)).ToLowerInvariant(),
                issue.DocumentPdfHash);
            Assert.NotNull(issue.ContentHash);
            string path = await Svc(context).ExportPdfAsync(
                id, Path.Combine(_dir, "proposal.pdf"), Manager,
                "مكتب تجريبي");
            Assert.Equal(issue.DocumentPdfBytes,
                await File.ReadAllBytesAsync(path));
            // المصدر مجمّد ضد التعديل
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).EditDraftAsync(
                    id, Input(seed, "عنوان آخر"), Admin));
        }

        [Fact]
        public async Task Service_Approve_WithoutEvidence_RefusedNoTrace()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            int eventsBefore = await context.ChangeOrderEvents
                .CountAsync(e => e.ChangeOrderId == id);
            var approval = Approval();
            approval.EvidenceBytes = null;
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, id, approval, Admin, "مكتب تجريبي"));
            Assert.Equal(eventsBefore, await context.ChangeOrderEvents
                .CountAsync(e => e.ChangeOrderId == id));
            var order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            Assert.Equal(ChangeOrderStates.Proposed, order.State);
            Assert.Empty(await Svc(context).ApprovedNetByStageAsync(seed.ProjectId));
        }

        [Fact]
        public async Task Service_Approve_Gates_RoleExpirySignerSelf()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);

            await Assert.ThrowsAsync<PermissionDeniedException>(() =>
                Approve(context, id, Approval(), Employee, "مكتب"));
            await Assert.ThrowsAsync<PermissionDeniedException>(() =>
                Approve(context, id, Approval(), Viewer, "مكتب"));
            var noSigner = Approval();
            noSigner.SignerName = " ";
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, id, noSigner, Admin, "مكتب"));
            var remote = Approval();
            remote.Method = "اعتماد عن بُعد";
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, id, remote, Admin, "مكتب"));
            // المنشئ Admin والمصدر Manager: اعتماد Admin ذاتي
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, id, Approval(), Admin, "مكتب"));

            // مقترح منتهي الصلاحية: يُبنى بإصدار ثم تقديم التاريخ
            // في الصف (محاكاة مرور الوقت) ولا اعتماد بعده
            int expiredId = await IssuedOrder(context, seed);
            var expired = await context.ChangeOrders
                .SingleAsync(o => o.Id == expiredId);
            expired.ProposalExpiresAt = DateTime.Today.AddDays(-1);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var otherAdmin = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, expiredId, Approval(), otherAdmin, "مكتب"));
        }

        [Fact]
        public async Task Service_Approve_DeviceAndScan_FreezesDocumentNoMoney()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int deviceId = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, deviceId, Approval(), approver, "مكتب تجريبي");
            var order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == deviceId);
            Assert.Equal(ChangeOrderStates.Approved, order.State);
            Assert.Equal("عميل تجريبي", order.SignerName);
            Assert.False(order.ApprovalWasExceptional);
            var approvalEvent = await context.ChangeOrderEvents
                .AsNoTracking().SingleAsync(e =>
                    e.ChangeOrderId == deviceId
                    && e.EventType == ChangeOrderEventTypes.Approved);
            Assert.NotNull(approvalEvent.EvidenceBytes);
            Assert.NotNull(approvalEvent.DocumentPdfBytes);
            Assert.Equal(order.ApprovedContentHash,
                approvalEvent.ContentHash);
            // لا مال تلقائي من الاعتماد وحده
            Assert.Empty(await context.SupervisionFeeAccruals.ToListAsync());
            Assert.Empty(await context.Transactions.ToListAsync());
            // التصدير من المجمّد حرفيًا
            string path = await Svc(context).ExportPdfAsync(
                deviceId, Path.Combine(_dir, "approved.pdf"), Manager,
                "مكتب آخر");
            Assert.Equal(approvalEvent.DocumentPdfBytes,
                await File.ReadAllBytesAsync(path));

            // مسح ورقي PDF
            int scanId = await IssuedOrder(context, seed);
            var scan = Approval(
                System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 تجريبي"),
                "signed.pdf");
            scan.Method = ChangeOrderApprovalMethods.PaperScan;
            await Approve(context, scanId, scan, approver, "مكتب تجريبي");
            Assert.Equal(ChangeOrderStates.Approved,
                (await context.ChangeOrders.AsNoTracking()
                    .SingleAsync(o => o.Id == scanId)).State);
        }

        [Fact]
        public async Task Service_Approve_ExceptionalSelf_MarkedEverywhere()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            // المنشئ والمصدر والمعتمد نفس الشخص
            int id = await IssuedOrder(context, seed, Admin, Admin);
            var approval = Approval();
            approval.ExceptionalSelfApproval = true;
            approval.ExceptionalReason = "لا يوجد مدير آخر اليوم";
            await Approve(context, id, approval, Admin, "مكتب تجريبي");
            var order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            Assert.True(order.ApprovalWasExceptional);
            var list = await Svc(context).ListAsync(seed.ProjectId);
            Assert.Contains("استثنائي",
                list.Single(i => i.Order.Id == id).SummaryLine);
            // الطباعة من المجمّد حرفيًا لا إعادة توليد حية
            var approvalEvent = await context.ChangeOrderEvents
                .AsNoTracking().SingleAsync(e =>
                    e.ChangeOrderId == id
                    && e.EventType == ChangeOrderEventTypes.Approved);
            byte[] printable = await Svc(context)
                .GetPrintablePdfAsync(id, Manager, "مكتب تجريبي");
            Assert.Equal(approvalEvent.DocumentPdfBytes, printable);
            Assert.NotNull(approvalEvent.EvidenceHash);
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).BuildPrintDocumentAsync(
                    id, Manager, "مكتب تجريبي"));
        }

        // ---------- حارس الاعتماد الذاتي: الحالات الثلاث ----------
        // بذرة مستخدمين حقيقية في جدول Users: الفاعل مسؤول
        // نشط، والمعتمد الآخر مدير نشط أو معطَّل بحسب الحالة.

        private static (ChangeOrderActor Self, ChangeOrderActor Other)
            SeedApproverUsers(AppDbContext context, bool otherActive)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر مستخدمي حارس الاعتماد الذاتي بند 7");
            var self = new User
            {
                Username = "self7", PasswordHash = "x",
                Role = UserRole.Admin, IsActive = true
            };
            var other = new User
            {
                Username = "other7", PasswordHash = "x",
                Role = UserRole.Manager, IsActive = otherActive
            };
            context.Users.AddRange(self, other);
            context.SaveChanges();
            return (new ChangeOrderActor(
                        self.Id, self.Username, UserRole.Admin),
                    new ChangeOrderActor(
                        other.Id, other.Username, UserRole.Manager));
        }

        [Fact]
        public async Task Service_Approve_SelfWithActiveOtherApprover_RejectedDespiteFlagAndReason()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var (self, other) = SeedApproverUsers(context,
                otherActive: true);
            int id = await IssuedOrder(context, seed, self, self);
            var approval = Approval();
            approval.ExceptionalSelfApproval = true;
            approval.ExceptionalReason = "سبب مكتوب رغم وجود بديل";
            var ex = await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, id, approval, self, "مكتب تجريبي"));
            Assert.Contains("يوجد مسؤول أو مدير آخر", ex.Message);
            Assert.Contains("معتمد آخر", ex.Message);
            // لا حالة ولا حدث اعتماد من المحاولة المرفوضة
            var order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            Assert.Equal(ChangeOrderStates.Proposed, order.State);
            Assert.False(order.ApprovalWasExceptional);
            Assert.Empty(await context.ChangeOrderEvents.AsNoTracking()
                .Where(e => e.ChangeOrderId == id
                    && e.EventType == ChangeOrderEventTypes.Approved)
                .ToListAsync());
            // والمعتمد الآخر نفسه يعتمد طبيعيًا بلا استثناء
            await Approve(context, id, Approval(), other, "مكتب تجريبي");
            order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            Assert.Equal(ChangeOrderStates.Approved, order.State);
            Assert.False(order.ApprovalWasExceptional);
        }

        [Fact]
        public async Task Service_Approve_SelfWithOnlyInactiveOtherApprover_ExceptionalWithReasonDocumented()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var (self, _) = SeedApproverUsers(context,
                otherActive: false);
            int id = await IssuedOrder(context, seed, self, self);
            var approval = Approval();
            approval.ExceptionalSelfApproval = true;
            approval.ExceptionalReason =
                "المدير الآخر حسابه معطَّل ولا معتمد نشط غيري";
            await Approve(context, id, approval, self, "مكتب تجريبي");
            var order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            Assert.Equal(ChangeOrderStates.Approved, order.State);
            Assert.True(order.ApprovalWasExceptional);
            var approvalEvent = await context.ChangeOrderEvents
                .AsNoTracking().SingleAsync(e =>
                    e.ChangeOrderId == id
                    && e.EventType == ChangeOrderEventTypes.Approved);
            Assert.True(approvalEvent.IsExceptionalApproval);
            Assert.Contains("استثنائي", approvalEvent.Reason);
            Assert.Contains("معطَّل", approvalEvent.Reason);
        }

        [Fact]
        public async Task Service_Approve_SelfWithoutOtherApprover_NoReasonOrNoFlag_Rejected()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var (self, _) = SeedApproverUsers(context,
                otherActive: false);
            int id = await IssuedOrder(context, seed, self, self);
            // بلا علم وبلا سبب
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, id, Approval(), self, "مكتب تجريبي"));
            // علم بلا سبب مكتوب
            var flagOnly = Approval();
            flagOnly.ExceptionalSelfApproval = true;
            flagOnly.ExceptionalReason = "  ";
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, id, flagOnly, self, "مكتب تجريبي"));
            // سبب بلا علم استثناء
            var reasonOnly = Approval();
            reasonOnly.ExceptionalReason = "سبب بلا علم";
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Approve(context, id, reasonOnly, self, "مكتب تجريبي"));
            var order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            Assert.Equal(ChangeOrderStates.Proposed, order.State);
            Assert.Empty(await context.ChangeOrderEvents.AsNoTracking()
                .Where(e => e.ChangeOrderId == id
                    && e.EventType == ChangeOrderEventTypes.Approved)
                .ToListAsync());
        }

        private static string Flatten(ReportDocument document)
        {
            var sb = new System.Text.StringBuilder();
            void Walk(ReportSection section)
            {
                sb.AppendLine(section.Title);
                switch (section)
                {
                    case SummarySection summary:
                        foreach (var metric in summary.Metrics)
                            sb.AppendLine(
                                $"{metric.Label}: {metric.Value.FormatForDisplay()}");
                        break;
                    case TableSection table:
                        foreach (var column in table.Columns)
                            sb.AppendLine(column.Title);
                        foreach (var row in table.Rows)
                            foreach (var cell in row.Cells)
                                sb.AppendLine(cell.FormatForDisplay());
                        if (table.Rows.Count == 0)
                            sb.AppendLine(table.EmptyText);
                        break;
                    case TextSection text:
                        foreach (var paragraph in text.Paragraphs)
                            sb.AppendLine(paragraph);
                        break;
                    case ImageSection image:
                        sb.AppendLine(image.Caption);
                        sb.AppendLine(image.EmptyText);
                        break;
                    case GroupSection group:
                        sb.AppendLine(group.Subtitle);
                        foreach (var child in group.Children)
                            Walk(child);
                        break;
                }
            }
            foreach (var section in document.Sections)
                Walk(section);
            return sb.ToString();
        }

        [Fact]
        public async Task Service_RejectCancelWithdrawReissue_NewNumber()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            await Svc(context).WithdrawToDraftAsync(
                id, Manager, "مراجعة سعر");
            await Svc(context).IssueAsync(id, Manager);
            await Svc(context).RejectAsync(
                id, Manager, "السعر مرتفع");
            int reissued = (await Svc(context).ReissueAsync(
                id, Manager)).Id;
            var old = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            var fresh = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == reissued);
            Assert.Equal(ChangeOrderStates.Superseded, old.State);
            Assert.Equal(ChangeOrderStates.Draft, fresh.State);
            Assert.Equal(old.Number + 1, fresh.Number);
            Assert.Equal(id, fresh.ReplacesChangeOrderId);
            Assert.Null(fresh.ProposalExpiresAt);
            Assert.Equal(2, await context.ChangeOrderLines
                .CountAsync(l => l.ChangeOrderId == reissued));

            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).CancelAsync(reissued, Manager, " "));
            await Svc(context).CancelAsync(
                reissued, Manager, "ألغاه العميل");
            Assert.Equal(ChangeOrderStates.Cancelled,
                (await context.ChangeOrders.AsNoTracking()
                    .SingleAsync(o => o.Id == reissued)).State);
        }

        [Fact]
        public async Task Service_ConfirmFee_AccrualMirrorOnceWhoWhen()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, id, Approval(), approver, "مكتب");
            Assert.Empty(await context.SupervisionFeeAccruals.ToListAsync());

            await Svc(context).ConfirmFeeAsync(id, Manager);
            var accrual = await context.SupervisionFeeAccruals
                .AsNoTracking().SingleAsync();
            Assert.Equal(SupervisionAccrualSource.ChangeOrder,
                accrual.SourceType);
            Assert.Equal(id, accrual.SourceId);
            // صافي 45,000 × 4.5% = 2,025
            Assert.Equal(2025m, accrual.Amount);
            Assert.Equal(45000m, accrual.BasisAmount);
            var mirror = await context.Transactions.AsNoTracking()
                .SingleAsync();
            Assert.Equal(id, mirror.ChangeOrderId);
            Assert.Equal(2025m, mirror.Amount);
            var confirmEvent = await context.ChangeOrderEvents
                .AsNoTracking().SingleAsync(e =>
                    e.ChangeOrderId == id
                    && e.EventType == ChangeOrderEventTypes.FeeAccrualConfirmed);
            Assert.Equal(accrual.Id, confirmEvent.FeeAccrualId);
            Assert.Equal(2025m, confirmEvent.FeeAmount);
            Assert.Equal(Manager.UserKey, confirmEvent.ActorUserKey);
            var order = await context.ChangeOrders.AsNoTracking()
                .SingleAsync(o => o.Id == id);
            Assert.Equal(Manager.Username,
                order.FeeConfirmedByUsername);
            Assert.NotNull(order.FeeConfirmedAtUtc);
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).ConfirmFeeAsync(id, Manager));
        }

        [Fact]
        public async Task Service_ConfirmFee_NoFeeAndNoContract()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            int noFeeId = await IssuedOrder(context, seed,
                mutate: i =>
                {
                    i.FeeKind = ChangeOrderFeeKinds.None;
                    i.FeePercentage = null;
                });
            await Approve(context, noFeeId, Approval(), approver, "مكتب");
            await Svc(context).ConfirmFeeAsync(noFeeId, Manager);
            Assert.Empty(await context.SupervisionFeeAccruals.ToListAsync());

            // مشروع بلا عقد إشراف مرتبط: تأكيد أتعاب مرفوض
            var project = await context.SiteProjects
                .SingleAsync(p => p.Id == seed.ProjectId);
            project.SupervisionContractId = null;
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            int id = await IssuedOrder(context, seed);
            await Approve(context, id, Approval(), approver, "مكتب");
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).ConfirmFeeAsync(id, Manager));
        }

        [Fact]
        public async Task Service_AdjustStageDates_ExplicitOnceOnly()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, id, Approval(), approver, "مكتب");
            // الاعتماد وحده لم يحرّك التواريخ
            var stage = await context.SiteProjectStages.AsNoTracking()
                .SingleAsync(s => s.Id == seed.StageId);
            Assert.Equal(new DateTime(2026, 12, 31),
                stage.PlannedEndDate);
            await Svc(context).AdjustStageDatesAsync(id, Manager);
            stage = await context.SiteProjectStages.AsNoTracking()
                .SingleAsync(s => s.Id == seed.StageId);
            Assert.Equal(new DateTime(2027, 1, 5), stage.PlannedEndDate);
            Assert.Equal(36, stage.PlannedDurationDays);
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).AdjustStageDatesAsync(id, Manager));
        }

        [Fact]
        public async Task Service_CloseExecuted_RequiresReference()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, id, Approval(), approver, "مكتب");
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).CloseExecutedAsync(id, " ", Manager));
            await Svc(context).CloseExecutedAsync(
                id, "محضر تنفيذ 12", Manager);
            Assert.Equal(ChangeOrderStates.ExecutedClosed,
                (await context.ChangeOrders.AsNoTracking()
                    .SingleAsync(o => o.Id == id)).State);
        }

        // ---------- تقرير العميل والتقديري والتنبيهات ----------

        [Fact]
        public async Task ClientReport_OnlyChosenApproved_NoSignature()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            int shownId = await IssuedOrder(context, seed,
                mutate: i => i.Title = "أمر ظاهر للعميل");
            await Approve(context, shownId, Approval(), approver, "مكتب");
            await Svc(context).SetClientReportVisibilityAsync(
                shownId, true, Manager);
            int hiddenId = await IssuedOrder(context, seed,
                mutate: i => i.Title = "أمر غير مختار");
            await Approve(context, hiddenId, Approval(), approver, "مكتب");
            int proposedId = await IssuedOrder(context, seed,
                mutate: i => i.Title = "أمر مقترح فقط");
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).SetClientReportVisibilityAsync(
                    proposedId, true, Manager));

            var document = new SiteReportService(context).BuildReport(
                seed.ProjectId, SiteReportKind.Client,
                new SiteReportOptions
                {
                    IncludeAttachments = false,
                    IncludeNotes = true,
                    IncludeDailyLogs = false,
                    IncludeFinancial = true
                });
            string text = Flatten(document);
            Assert.Contains("أوامر تغيير معتمدة", text);
            Assert.Contains("أمر ظاهر للعميل", text);
            Assert.DoesNotContain("أمر غير مختار", text);
            Assert.DoesNotContain("أمر مقترح فقط", text);
            Assert.DoesNotContain("تغييرات وأوامر تغيير", text);
            // توقيع العميل لا يظهر أبدًا في تقرير العميل
            Assert.DoesNotContain("signature.png", text);
        }

        [Fact]
        public async Task Budget_AdjustedFromApprovedOnly()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int proposedId = await IssuedOrder(context, seed);
            Assert.Empty(await Svc(context).ApprovedNetByStageAsync(seed.ProjectId));
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, proposedId, Approval(), approver, "مكتب");
            var byStage = await Svc(context).ApprovedNetByStageAsync(seed.ProjectId);
            Assert.Equal(45000m, byStage[seed.StageId]);

            var stages = await context.SiteProjectStages.AsNoTracking()
                .Where(s => s.ProjectId == seed.ProjectId).ToListAsync();
            var summary = StageBudgetLogic.Build(
                stages, new List<SiteProjectExpense>(), byStage);
            var row = summary.Rows.Single();
            Assert.Equal(1_000_000m, row.EstimatedBudget);
            Assert.Equal(45000m, row.ApprovedChangeOrdersNet);
            Assert.Equal(1_045_000m, row.AdjustedEstimatedBudget);
        }

        [Fact]
        public void Alerts_PendingExpiringAndConflict()
        {
            var today = new DateTime(2026, 12, 24);
            var alerts = SmartAlertsBuilder.Build(
                new List<ClientBalanceInput>(),
                new List<SupervisionReceivableInput>(),
                new List<ContractExpiryInput>(),
                new List<LicenseWorkflowInput>(),
                changeOrders: new[]
                {
                    new ChangeOrderAlertInput(
                        1, "مشروع", 1, "مقترح",
                        ChangeOrderStates.Proposed, 45000m,
                        today.AddDays(-3), today.AddDays(2), false),
                    new ChangeOrderAlertInput(
                        1, "مشروع", 2, "منتهي",
                        ChangeOrderStates.Proposed, 1000m,
                        today.AddDays(-20), today.AddDays(-1), false),
                    new ChangeOrderAlertInput(
                        1, "مشروع", 3, "متعارض",
                        ChangeOrderStates.Approved, 2000m,
                        today.AddDays(-1), null, true),
                    new ChangeOrderAlertInput(
                        1, "مشروع", 4, "معتمد هادئ",
                        ChangeOrderStates.Approved, 2000m,
                        today.AddDays(-1), null, false)
                },
                today: today);
            var mine = alerts
                .Where(a => a.Kind == SmartAlertKind.ChangeOrderPending)
                .ToList();
            Assert.Equal(3, mine.Count);
            Assert.Contains(mine, a =>
                a.Priority == NotificationPriority.Critical);
        }

        // ---------- إلحاق وتدقيق وسلامة ----------

        [Fact]
        public async Task AppendOnly_EventCannotEditOrDelete()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var ev = await context.ChangeOrderEvents
                .FirstAsync(e => e.ChangeOrderId == id);
            ev.Reason = "عبث";
            await Assert.ThrowsAnyAsync<Exception>(() =>
                context.SaveChangesAsync());
            context.ChangeTracker.Clear();
            var ev2 = await context.ChangeOrderEvents
                .FirstAsync(e => e.ChangeOrderId == id);
            context.ChangeOrderEvents.Remove(ev2);
            await Assert.ThrowsAnyAsync<Exception>(() =>
                context.SaveChangesAsync());
        }

        [Fact]
        public async Task Audit_CapturesOrderLinesEventsNoBinary()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, id, Approval(), approver, "مكتب");
            var entries = await context.AuditEntries.AsNoTracking()
                .Where(e => e.EntityType.StartsWith("ChangeOrder"))
                .ToListAsync();
            Assert.Contains(entries, e => e.EntityType == "ChangeOrder");
            Assert.Contains(entries,
                e => e.EntityType == "ChangeOrderLine");
            Assert.Contains(entries,
                e => e.EntityType == "ChangeOrderEvent");
            Assert.DoesNotContain(entries, e =>
                (e.ChangesJson ?? "").Contains("iVBOR"));
        }

        [Fact]
        public async Task Integrity_TamperedContentDetected()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, id, Approval(), approver, "مكتب");
            Assert.Empty(await Svc(context).VerifyIntegrityAsync(id));
            // عبث مباشر في بند بعد الاعتماد
            await context.Database.ExecuteSqlRawAsync(
                "UPDATE ChangeOrderLines SET UnitPrice = '9999' " +
                "WHERE ChangeOrderId = {0}", id);
            context.ChangeTracker.Clear();
            var problems = await Svc(context)
                .VerifyIntegrityAsync(id);
            Assert.NotEmpty(problems);
        }

        [Fact]
        public async Task Print_ApprovedFromFrozen_TamperRefused()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            // مقترح: طباعة من مجمّد الإصدار
            var issued = await context.ChangeOrderEvents
                .AsNoTracking().SingleAsync(e =>
                    e.ChangeOrderId == id
                    && e.EventType == ChangeOrderEventTypes.Issued);
            Assert.Equal(issued.DocumentPdfBytes,
                await Svc(context).GetPrintablePdfAsync(
                    id, Manager, "مكتب"));
            await Approve(context, id, Approval(), approver, "مكتب");
            var approved = await context.ChangeOrderEvents
                .AsNoTracking().SingleAsync(e =>
                    e.ChangeOrderId == id
                    && e.EventType == ChangeOrderEventTypes.Approved);
            Assert.Equal(approved.DocumentPdfBytes,
                await Svc(context).GetPrintablePdfAsync(
                    id, Manager, "مكتب"));
            // عبث بمحتوى حي بعد الاعتماد: الطباعة ترفض
            await context.Database.ExecuteSqlRawAsync(
                "UPDATE ChangeOrderLines SET UnitPrice = '9999' " +
                "WHERE ChangeOrderId = {0}", id);
            context.ChangeTracker.Clear();
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).GetPrintablePdfAsync(
                    id, Manager, "مكتب"));
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).ExportExcelAsync(
                    id, Path.Combine(_dir, "tampered.xlsx"),
                    Manager, "مكتب"));
        }

        [Fact]
        public async Task ConfirmFee_ServiceContractRefused()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            var contract = await context
                .ProfessionalSupervisionContracts
                .SingleAsync(c => c.ID == seed.ContractId);
            contract.ContractKind = SupervisionContractKind.Service;
            contract.TotalFees = 50000m;
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            int id = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, id, Approval(), approver, "مكتب");
            await Assert.ThrowsAsync<ChangeOrderException>(() =>
                Svc(context).ConfirmFeeAsync(id, Manager));
            Assert.Empty(await context.SupervisionFeeAccruals
                .ToListAsync());
        }

        [Fact]
        public async Task DuplicateFee_TwoDevices_FirstGovernsWarning()
        {
            using var context = NewContext();
            var seed = SeedProject(context);
            int id = await IssuedOrder(context, seed);
            var approver = new ChangeOrderActor(
                9, "admin2", UserRole.Admin);
            await Approve(context, id, Approval(), approver, "مكتب");
            await Svc(context).ConfirmFeeAsync(id, Manager);
            // محاكاة جهاز ثانٍ أكّد قبل المزامنة: استحقاق
            // ومرآة وحدث تأكيد ثانٍ يصلون بالدمج
            var first = await context.SupervisionFeeAccruals
                .AsNoTracking().SingleAsync();
            context.SupervisionFeeAccruals.Add(
                new SupervisionFeeAccrual
                {
                    SupervisionContractId = seed.ContractId,
                    SiteProjectId = seed.ProjectId,
                    StageId = seed.StageId,
                    SourceType = SupervisionAccrualSource.ChangeOrder,
                    SourceId = id,
                    Amount = first.Amount,
                    BasisAmount = first.BasisAmount,
                    CreatedAt = first.CreatedAt.AddMinutes(5),
                    CreatedByUser = "manager2"
                });
            context.ChangeOrderEvents.Add(new ChangeOrderEvent
            {
                ChangeOrderId = id,
                ProjectId = seed.ProjectId,
                EventType =
                    ChangeOrderEventTypes.FeeAccrualConfirmed,
                FromState = ChangeOrderStates.Approved,
                ToState = ChangeOrderStates.Approved,
                OccurredAtUtc = DateTime.UtcNow.AddMinutes(5),
                ActorUsername = "manager2",
                FeeAmount = first.Amount
            });
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            // الحساب: الأول زمنيًا يحكم وحده بلا ازدواج
            var summary = await new SupervisionFeeService(context)
                .GetContractFeeSummaryAsync(seed.ContractId);
            Assert.Equal(first.Amount, summary.AccruedFees);
            // مرآة مكررة من الجهاز الثاني: رصيد العميل يحسب
            // واحدة فقط عبر دالة التصفية المشتركة
            var firstMirror = await context.Transactions
                .AsNoTracking().SingleAsync(
                    t => t.ChangeOrderId == id);
            context.Transactions.Add(new Transaction
            {
                ClientId = firstMirror.ClientId,
                Type = firstMirror.Type,
                Amount = firstMirror.Amount,
                Date = firstMirror.Date.AddMinutes(5),
                Item = firstMirror.Item,
                PaymentCode = firstMirror.PaymentCode + "-2",
                ChangeOrderId = id,
                SupervisionContractId =
                    firstMirror.SupervisionContractId
            });
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var client = await context.Clients
                .Include(c => c.Transactions)
                .SingleAsync(c => c.ID == seed.ClientId);
            Assert.Equal(-first.Amount, client.Balance);
            // كشف العميل المطبوع وواتساب: المكرر لا يُحسب
            var snapshot = new ClientStatementSnapshot(
                client, client.Transactions.ToList(),
                DateTime.Now, "مكتب تجريبي");
            var totals = ClientStatementReportBuilder.Totals(snapshot);
            Assert.Equal(first.Amount, totals.SupervisionFees);
            Assert.Equal(-first.Amount, totals.Remaining);
            Assert.Contains("مكرر — لا يُحسب",
                ClientStatementReportBuilder
                    .BuildWhatsAppMessage(snapshot));
            // استعلام مستحقات الذكاء SQL: لا رقم مضاعف
            var connection = (SqliteConnection)context.Database
                .GetDbConnection();
            if (connection.State != System.Data.ConnectionState.Open)
                connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = GeminiAIService.ClientReceivablesSql;
                using var reader = command.ExecuteReader();
                Assert.True(reader.Read());
                Assert.Equal(1, reader.GetInt32(0));
                Assert.Equal((double)first.Amount, reader.GetDouble(1));
            }
            var stageAccrued = await new SupervisionFeeService(context)
                .GetStageAccruedAsync(seed.StageId);
            Assert.Equal(first.Amount, stageAccrued);
            // التحذير ظاهر في قائمة الأوامر
            var list = await Svc(context).ListAsync(seed.ProjectId);
            var item = list.Single(i => i.Order.Id == id);
            Assert.True(item.HasDuplicateFeeConfirmation);
            Assert.Contains("تأكيدا أتعاب", item.SummaryLine);
        }

        // ---------- هجرة قاعدة مكتب تجريبية ----------

        [Fact]
        public async Task Migration_OfficeTrialDb_UpgradesPreservingData()
        {
            // نسخة قاعدة بشكل ما قبل بند 7 (تجريبية مولّدة هنا،
            // ليست نسخة مكتب حية): بيانات قائمة + مرجع حر قديم
            string path = Path.Combine(_dir, "office-trial.db");
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={path};Pooling=False").Options;
            using (var context = new AppDbContext(options))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate("20261223230000_AddSnagHandoverNotes");
                context.Database.ExecuteSqlRaw(@"
INSERT INTO Clients
    (ID, ClientCode, OwnerName, GroundFloor, HasWaterTank,
     HasMezzanineFloor, UpdatedAtUtc, SyncId)
VALUES (1, 'C-TRIAL', 'عميل تجريبي', 1, 0, 0,
        '2026-01-01', 'trial-client-1');
INSERT OR IGNORE INTO SiteProjectTypes (Id, TypeName, IsActive, SortOrder)
VALUES (1, 'سكني', 1, 0);
INSERT INTO SiteProjects
    (Id, ProjectCode, ProjectName, ClientId, SiteAddress,
     ProjectTypeId, Status, ProgressPercentage, CreatedAt, IsArchived)
VALUES (1, 'P-TRIAL', 'مشروع تجريبي', 1, 'عنوان', 1,
        'قيد التنفيذ', '0', '2026-01-01', 0);
INSERT INTO SiteNotes
    (Id, ProjectId, Title, Details, Status, Priority, Category,
     CreatedAt, IsClientVisible, IsSnag, SnagState,
     ChangeOrderReference, RequiredRepair)
VALUES (1, 1, 'بند تسليم', 'تفاصيل', 'مفتوحة', 'متوسطة', 'عام',
        '2026-12-01', 0, 1, 'ليس عيبًا — عمل إضافي',
        'CO-OLD-7', 'إصلاح مطلوب');");
                migrator.Migrate();
                Assert.Empty(await context.Database
                    .GetPendingMigrationsAsync());
                Assert.False(context.Database.HasPendingModelChanges());
                var tables = context.Database.SqlQueryRaw<string>(
                    "SELECT name FROM sqlite_master WHERE type='table'")
                    .ToList();
                Assert.Contains("ChangeOrders", tables);
                Assert.Contains("ChangeOrderLines", tables);
                Assert.Contains("ChangeOrderEvents", tables);
                var noteColumns = context.Database.SqlQueryRaw<string>(
                    "SELECT name FROM pragma_table_info('SiteNotes')")
                    .ToList();
                Assert.Contains("ChangeOrderId", noteColumns);
                Assert.DoesNotContain("ChangeOrderReference",
                    noteColumns);
                // نص المرجع القديم محفوظ في حدث تعديل حقول
                // إلحاقي دائم، وحقل الإصلاح المطلوب كما هو
                var note = await context.SiteNotes.AsNoTracking()
                    .SingleAsync();
                Assert.Equal("إصلاح مطلوب", note.RequiredRepair);
                var legacyEvent = await context.SiteNoteEvents
                    .AsNoTracking().SingleAsync();
                Assert.Equal(SiteNoteEventTypes.FieldsEdited,
                    legacyEvent.EventType);
                Assert.Contains("CO-OLD-7", legacyEvent.Reason);
                Assert.Null(note.ChangeOrderId);
                // لا قيد فريد على رقم الأمر
                var indexes = context.Database.SqlQueryRaw<string>(
                    "SELECT name || ':' || \"unique\" FROM " +
                    "pragma_index_list('ChangeOrders')").ToList();
                Assert.DoesNotContain(indexes,
                    i => i.EndsWith(":1"));
            }
        }

        // ---------- دمج جهازين ----------

        private string RawChangeOrderDb(
            string name, Action<SqliteConnection> seed)
        {
            string path = Path.Combine(_dir, name);
            using var con = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE ChangeOrders (
                    Id INTEGER PRIMARY KEY, ProjectId INTEGER,
                    Number INTEGER, Title TEXT, State TEXT,
                    SourceSnagNoteId INTEGER,
                    DrawingAttachmentId INTEGER,
                    ReplacesChangeOrderId INTEGER,
                    IssuedByUserKey INTEGER,
                    ApprovalRecordedByUserKey INTEGER,
                    FeeConfirmedByUserKey INTEGER);
                CREATE TABLE ChangeOrderEvents (
                    Id TEXT PRIMARY KEY, ChangeOrderId INTEGER,
                    ProjectId INTEGER, EventType TEXT,
                    ToState TEXT, OccurredAtUtc TEXT,
                    FeeAccrualId INTEGER,
                    EvidenceBytes BLOB, DocumentPdfBytes BLOB);
                CREATE TABLE SiteNotes (
                    Id INTEGER PRIMARY KEY, ProjectId INTEGER,
                    Title TEXT, ChangeOrderId INTEGER);
                CREATE TABLE Transactions (
                    ID INTEGER PRIMARY KEY, ChangeOrderId INTEGER,
                    Amount TEXT);";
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

        private static List<string> Query(
            string path, string sql)
        {
            using var con = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            var rows = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var cells = new List<string>();
                for (int i = 0; i < reader.FieldCount; i++)
                    cells.Add(reader.IsDBNull(i)
                        ? "NULL" : reader.GetValue(i).ToString()!);
                rows.Add(string.Join("|", cells));
            }
            return rows;
        }

        [Fact]
        public void Merge_TwoDevicesSameNumber_BothSurviveSuffix()
        {
            string basePath = RawChangeOrderDb("co-base.db", _ => { });
            string localPath = RawChangeOrderDb("co-local.db", con =>
                Exec(con, "INSERT INTO ChangeOrders VALUES " +
                    "(1, 1, 1, 'أمر جهاز أول', 'مقترح بانتظار الاعتماد', " +
                    "NULL, NULL, NULL, 2, NULL, NULL);"));
            string cloudPath = RawChangeOrderDb("co-cloud.db", con =>
                Exec(con, "INSERT INTO ChangeOrders VALUES " +
                    "(1, 1, 1, 'أمر جهاز ثانٍ', 'مقترح بانتظار الاعتماد', " +
                    "NULL, NULL, NULL, 2, NULL, NULL);"));
            string output = Path.Combine(_dir, "co-merged.db");
            var result = new ThreeWayMergeService().Merge(
                basePath, localPath, cloudPath, output);
            Assert.True(result.IntegrityOk);
            var rows = Query(output,
                "SELECT Number, Title FROM ChangeOrders ORDER BY Title");
            Assert.Equal(2, rows.Count);
            Assert.All(rows, r => Assert.StartsWith("1|", r));
            // لاحقة العرض من المساعد المشترك لا رفض مزامنة
            var display = DisplayNumbers.For(
                rows.Select((r, i) => (Id: i + 1, Number: (int?)1,
                    At: new DateTime(2026, 1, 1).AddDays(i))).ToList(),
                r => r.Id, r => r.Number, r => r.At, "CO");
            Assert.Equal("CO-001/2", display[2].Display);
        }

        [Fact]
        public void Merge_TwoApprovalsSameProposal_UnionConflictVisible()
        {
            string order =
                "INSERT INTO ChangeOrders VALUES " +
                "(1, 1, 1, 'أمر', 'مقترح بانتظار الاعتماد', " +
                "NULL, NULL, NULL, 2, NULL, NULL);";
            string issued =
                "INSERT INTO ChangeOrderEvents VALUES " +
                "('cccccccc-0000-0000-0000-000000000001', 1, 1, " +
                "'Issued', 'مقترح بانتظار الاعتماد', " +
                "'2026-12-24 09:00:00', NULL, NULL, X'25504446');";
            string basePath = RawChangeOrderDb("ap-base.db", con =>
            {
                Exec(con, order);
                Exec(con, issued);
            });
            string localPath = RawChangeOrderDb("ap-local.db", con =>
            {
                Exec(con, order);
                Exec(con, issued);
                Exec(con,
                    "INSERT INTO ChangeOrderEvents VALUES " +
                    "('cccccccc-0000-0000-0000-000000000002', 1, 1, " +
                    "'Approved', 'معتمد', '2026-12-24 10:00:00', " +
                    "NULL, X'89504E47', X'25504446');");
            });
            string cloudPath = RawChangeOrderDb("ap-cloud.db", con =>
            {
                Exec(con, order);
                Exec(con, issued);
                Exec(con,
                    "INSERT INTO ChangeOrderEvents VALUES " +
                    "('cccccccc-0000-0000-0000-000000000003', 1, 1, " +
                    "'Approved', 'معتمد', '2026-12-24 10:05:00', " +
                    "NULL, X'89504E47', X'25504446');");
            });
            string output = Path.Combine(_dir, "ap-merged.db");
            var result = new ThreeWayMergeService().Merge(
                basePath, localPath, cloudPath, output);
            Assert.True(result.IntegrityOk);
            var events = Query(output,
                "SELECT EventType FROM ChangeOrderEvents " +
                "ORDER BY OccurredAtUtc");
            Assert.Equal(3, events.Count);
            var derived = ChangeOrderLogic.Derive(
                new[]
                {
                    Ev(ChangeOrderEventTypes.Issued,
                        ChangeOrderStates.Draft,
                        ChangeOrderStates.Proposed,
                        new DateTime(2026, 12, 24, 9, 0, 0,
                            DateTimeKind.Utc)),
                    Ev(ChangeOrderEventTypes.Approved,
                        ChangeOrderStates.Proposed,
                        ChangeOrderStates.Approved,
                        new DateTime(2026, 12, 24, 10, 0, 0,
                            DateTimeKind.Utc)),
                    Ev(ChangeOrderEventTypes.Approved,
                        ChangeOrderStates.Proposed,
                        ChangeOrderStates.Approved,
                        new DateTime(2026, 12, 24, 10, 5, 0,
                            DateTimeKind.Utc))
                }, ChangeOrderStates.Proposed);
            Assert.True(derived.HasConflictingApprovals);
        }

        [Fact]
        public void RecoveryExport_IncludesChangeOrderEvents()
        {
            string localPath = RawChangeOrderDb("rc-local.db", con =>
                Exec(con,
                    "INSERT INTO ChangeOrderEvents VALUES " +
                    "('dddddddd-0000-0000-0000-000000000001', 1, 1, " +
                    "'Approved', 'معتمد', '2026-12-24 10:00:00', " +
                    "NULL, X'89504E47', X'25504446');"));
            string cloudPath = RawChangeOrderDb("rc-cloud.db", _ => { });
            string exportPath = Path.Combine(_dir, "recovery.json");
            var counts = SnagRecoveryExport.WriteRecoveryFile(
                localPath, cloudPath, exportPath);
            Assert.Equal(1, counts.ChangeOrderEvents);
            string json = File.ReadAllText(exportPath);
            Assert.Contains("ChangeOrderEvents", json);
            Assert.Contains("dddddddd", json);
        }
    }
}
