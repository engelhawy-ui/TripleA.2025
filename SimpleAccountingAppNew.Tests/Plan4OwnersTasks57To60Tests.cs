using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام اتحاد الملاك 57–60، الموجة المكملة:
    /// 59 توكيل وحضور وقرار مرقم تسلسليًا وتصويت ومحضر
    /// اجتماع ودورة أمر شغل محفوظة ومستعملة في القسم،
    /// و60 حد اعتماد صرف مضبوط بقرار الاتحاد يرفض اعتماد
    /// المدير فوقه ويسمح للمسؤول. حفظ EF على قاعدة ذاكرة
    /// معزولة — لا بيانات حقيقية ولا بناء في هذه الموجة.
    /// </summary>
    public class Plan4OwnersTasks57To60Tests
    {
        private sealed class TestDbContext : DbContext
        {
            public TestDbContext(
                DbContextOptions<TestDbContext> options)
                : base(options) { }

            protected override void OnModelCreating(
                ModelBuilder modelBuilder)
            {
                Plan4OwnersModelConfiguration.Configure(
                    modelBuilder);
                Plan4OwnersCollectionBudgetModelConfiguration
                    .Configure(modelBuilder);
                Plan4OwnersAssetsShadowModelConfiguration
                    .Configure(modelBuilder);
                modelBuilder.Entity<Plan4OwnersCollectionPolicy>();
                modelBuilder.Entity<Plan4OwnersInstallmentPlan>();
                modelBuilder.Entity<Plan4OwnersBudget>();
                modelBuilder.Entity<Plan4OwnersBudgetLine>();
                modelBuilder.Entity<Plan4OwnersVendor>();
                modelBuilder.Entity<Plan4OwnersVendorContract>();
                modelBuilder.Entity<Plan4OwnersVendorInvoice>();
                modelBuilder.Entity<Plan4OwnersBankAccount>();
                modelBuilder.Entity<Plan4OwnersBankStatementLine>();
                modelBuilder.Entity<Plan4OwnersPeriodClose>();
                modelBuilder.Entity<Plan4OwnersAsset>();
                modelBuilder
                    .Entity<Plan4OwnersManagementFeeBridge>();
            }
        }

        private static TestDbContext NewContext() =>
            new(new DbContextOptionsBuilder<TestDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private sealed class RestoreUser : IDisposable
        {
            private readonly User? _previous;
            public RestoreUser(UserRole? role)
            {
                _previous = CurrentUser.LoggedInUser;
                CurrentUser.LoggedInUser = role.HasValue
                    ? new User
                    {
                        Id = 98, Username = "test57",
                        Role = role.Value
                    }
                    : null;
            }
            public void Dispose() =>
                CurrentUser.LoggedInUser = _previous;
        }

        private static async Task<(long AssociationId, long UnitId)>
            SeedAsync(TestDbContext context)
        {
            var repository = new OwnersRepository(context);
            var association = await repository.AddAssociationAsync(
                new Plan4OwnersAssociation
                {
                    CompanyId = 1,
                    AssociationKey = "test-57-60",
                    Name = "اتحاد اختبار",
                    ReceiptPrefix = "OU",
                    FirstReceiptSequence = 1,
                    IsActive = true
                });
            await repository.SaveChangesAsync();
            var unit = await repository.AddUnitAsync(
                new Plan4OwnersUnit
                {
                    AssociationId = association.Id,
                    UnitCode = "101",
                    OwnerName = "مالك أول",
                    VotingWeight = 100m
                });
            await repository.SaveChangesAsync();
            return (association.Id, unit.Id);
        }

        // ---------- 59: توكيل وحضور وقرار ومحضر ----------

        [Fact]
        public async Task ProxyAttendanceResolutionBallotMinutes_Persist()
        {
            using var context = NewContext();
            var (associationId, unitId) = await SeedAsync(context);
            var service =
                new OwnersSectionGovernanceShadowService(context);
            var meeting = await service.CreateMeetingAsync(
                new Plan4OwnersMeeting
                {
                    AssociationId = associationId,
                    Title = "جمعية عمومية",
                    Kind = Plan4OwnersMeetingKind.Ordinary,
                    CallNumber = 1,
                    ScheduledAtUtc = new DateTime(
                        2027, 2, 1, 17, 0, 0, DateTimeKind.Utc),
                    NoticeSentOn = new DateOnly(2027, 1, 15),
                    Status = Plan4OwnersMeetingStatus.NoticeSent
                });
            var proxy = await service.AddProxyAsync(
                new Plan4OwnersProxyGrant
                {
                    GrantorUnitId = unitId,
                    HolderKey = "holder-1",
                    HolderName = "حامل التوكيل",
                    IssuedOn = new DateOnly(2027, 1, 20),
                    ValidFrom = new DateOnly(2027, 1, 20),
                    DocumentReference = "توكيل-1"
                });
            Assert.Single(await service.ListProxiesAsync(
                associationId));
            await service.RecordAttendanceAsync(
                new Plan4OwnersMeetingAttendance
                {
                    MeetingId = meeting.Id,
                    UnitId = unitId,
                    Mode = Plan4OwnersAttendanceMode.ByProxy,
                    ProxyId = proxy.Id
                });
            var first = await service.AddResolutionAsync(
                new Plan4OwnersResolution
                {
                    MeetingId = meeting.Id,
                    Title = "اعتماد الميزانية",
                    ResolutionText = "تُعتمد ميزانية السنة.",
                    RequiredFraction = 0.5m,
                    Denominator =
                        Plan4OwnersResolutionDenominator
                            .Represented,
                    Comparison =
                        Plan4OwnersThresholdComparison
                            .StrictlyGreater,
                    Status = Plan4OwnersResolutionStatus.Proposed
                });
            var second = await service.AddResolutionAsync(
                new Plan4OwnersResolution
                {
                    MeetingId = meeting.Id,
                    Title = "صيانة المصعد",
                    ResolutionText = "يُصان المصعد.",
                    RequiredFraction = 0.5m,
                    Denominator =
                        Plan4OwnersResolutionDenominator
                            .Represented,
                    Comparison =
                        Plan4OwnersThresholdComparison
                            .StrictlyGreater,
                    Status = Plan4OwnersResolutionStatus.Proposed
                });
            Assert.Equal(1, first.ResolutionNumber);
            Assert.Equal(2, second.ResolutionNumber);
            await service.RecordBallotAsync(
                new Plan4OwnersResolutionBallot
                {
                    ResolutionId = first.Id,
                    UnitId = unitId,
                    Choice = Plan4OwnersBallotChoice.For,
                    ProxyId = proxy.Id
                });
            var held = await service.RecordMinutesAsync(
                meeting.Id, "انعقد الاجتماع واعتُمدت الميزانية.",
                "رئيس الجلسة", "أمين السر",
                new DateTime(2027, 2, 1, 17, 30, 0,
                    DateTimeKind.Utc));
            Assert.Equal(Plan4OwnersMeetingStatus.Held,
                held.Status);
            Assert.Contains("اعتُمدت الميزانية",
                held.MinutesText);
            // حضور مكرر للوحدة نفسها مرفوض.
            await Assert.ThrowsAnyAsync<Exception>(() =>
                service.RecordAttendanceAsync(
                    new Plan4OwnersMeetingAttendance
                    {
                        MeetingId = meeting.Id,
                        UnitId = unitId,
                        Mode = Plan4OwnersAttendanceMode.InPerson
                    }));
        }

        // ---------- 59: دورة أمر الشغل ----------

        [Fact]
        public async Task WorkOrderLifecycle_TransitionsGuarded()
        {
            using var context = NewContext();
            var (associationId, _) = await SeedAsync(context);
            var repository = new OwnersRepository(context);
            var order = await repository.AddWorkOrderAsync(
                new Plan4OwnersWorkOrder
                {
                    AssociationId = associationId,
                    Title = "إصلاح بوابة",
                    Source = Plan4OwnersWorkOrderSource.Manual,
                    Priority = Plan4OwnersWorkOrderPriority.Normal,
                    Status = Plan4OwnersWorkOrderStatus.New
                });
            await repository.SaveChangesAsync();
            var service =
                new OwnersSectionGovernanceShadowService(context);
            // قفز من جديد إلى منجز ممنوع.
            await Assert.ThrowsAnyAsync<Exception>(() =>
                service.AdvanceWorkOrderAsync(order.Id,
                    Plan4OwnersWorkOrderStatus.Completed,
                    completedBy: "فني",
                    completionNote: "تم",
                    actualCost: 100m));
            await service.AdvanceWorkOrderAsync(order.Id,
                Plan4OwnersWorkOrderStatus.Assigned,
                assignedTo: "فني الصيانة");
            await service.AdvanceWorkOrderAsync(order.Id,
                Plan4OwnersWorkOrderStatus.InProgress,
                assignedTo: "فني الصيانة");
            var done = await service.AdvanceWorkOrderAsync(
                order.Id, Plan4OwnersWorkOrderStatus.Completed,
                completedBy: "فني الصيانة",
                completionNote: "استُبدل القفل",
                actualCost: 450.50m);
            Assert.Equal(450.50m, done.ActualCost);
            Assert.NotNull(done.CompletedAtUtc);
            // المحقق غير المنفذ.
            await Assert.ThrowsAnyAsync<Exception>(() =>
                service.AdvanceWorkOrderAsync(order.Id,
                    Plan4OwnersWorkOrderStatus.Verified,
                    verifiedBy: "فني الصيانة"));
            var verified = await service.AdvanceWorkOrderAsync(
                order.Id, Plan4OwnersWorkOrderStatus.Verified,
                verifiedBy: "عضو مجلس");
            Assert.Equal(Plan4OwnersWorkOrderStatus.Verified,
                verified.Status);
        }

        // ---------- 60: حد اعتماد الصرف ----------

        [Fact]
        public void ApprovalLimit_PureGuard()
        {
            // بلا حد مضبوط لا قيد مفترض.
            OwnersSectionAccess.RequireWithinApprovalLimit(
                999999m, null, UserRole.Manager);
            OwnersSectionAccess.RequireWithinApprovalLimit(
                1000m, 1000m, UserRole.Manager);
            OwnersSectionAccess.RequireWithinApprovalLimit(
                5000m, 1000m, UserRole.Admin);
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersSectionAccess.RequireWithinApprovalLimit(
                    1000.01m, 1000m, UserRole.Manager));
        }

        [Fact]
        public async Task VendorInvoiceApprove_OverLimit_ManagerRejected()
        {
            using var context = NewContext();
            var (associationId, _) = await SeedAsync(context);
            var money = new OwnersSectionMoneyService(context);
            await money.SavePolicyAsync(
                new Plan4OwnersCollectionPolicy
                {
                    AssociationId = associationId,
                    EffectiveFrom = new DateOnly(2027, 1, 1),
                    GraceDays = 5,
                    FirstReminderDays = 10,
                    ApprovalLimitAmount = 1000m
                });
            var budget = new OwnersSectionBudgetService(context);
            var vendor = await budget.AddVendorAsync(
                new Plan4OwnersVendor
                {
                    AssociationId = associationId,
                    Name = "مورد اختبار"
                });
            var invoice = await budget.AddVendorInvoiceAsync(
                new Plan4OwnersVendorInvoice
                {
                    AssociationId = associationId,
                    VendorId = vendor.Id,
                    InvoiceNumber = "INV-1",
                    Category = "صيانة",
                    FundKind = Plan4OwnersFundKind.Operating,
                    Amount = 2500m,
                    InvoiceDate = new DateOnly(2027, 1, 5),
                    DueDate = new DateOnly(2027, 1, 20)
                });
            using (new RestoreUser(UserRole.Manager))
            {
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    budget.ApproveVendorInvoiceAsync(invoice.Id,
                        "مدير", new DateOnly(2027, 1, 6)));
            }
            using (new RestoreUser(UserRole.Admin))
            {
                var approved =
                    await budget.ApproveVendorInvoiceAsync(
                        invoice.Id, "مسؤول",
                        new DateOnly(2027, 1, 6));
                Assert.Equal(
                    Plan4OwnersVendorInvoiceStatus.Approved,
                    approved.Status);
            }
        }

        // ---------- ربط الواجهة ----------

        [Fact]
        public void Section_WiresGovernanceAndLimitForms()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                    dir.FullName,
                    "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string root = dir!.FullName;
            string xaml = File.ReadAllText(Path.Combine(root,
                "Views", "Plan4",
                "OwnersUnionSectionContent.xaml"));
            // الصفحة موزعة partials (Part2/Part3).
            string code = File.ReadAllText(Path.Combine(root,
                    "Views", "Plan4",
                    "OwnersUnionSectionContent.xaml.cs"))
                + File.ReadAllText(Path.Combine(root,
                    "Views", "Plan4",
                    "OwnersUnionSectionContent.Part2.cs"))
                + File.ReadAllText(Path.Combine(root,
                    "Views", "Plan4",
                    "OwnersUnionSectionContent.Part3.cs"));
            foreach (string handler in new[]
            {
                "CreateProxyButton_Click",
                "RecordAttendanceButton_Click",
                "CreateResolutionButton_Click",
                "RecordBallotButton_Click",
                "RecordMinutesButton_Click",
                "AdvanceWorkOrderButton_Click"
            })
            {
                Assert.Contains($"Click=\"{handler}\"", xaml);
                Assert.Contains(handler, code);
            }
            Assert.Contains("PolicyApprovalLimitBox", xaml);
            Assert.Contains("ApprovalLimitAmount", code);
            Assert.Contains("AddResolutionAsync", code);
            Assert.Contains("RecordMinutesAsync", code);
            Assert.Contains("AdvanceWorkOrderAsync", code);
        }
    }
}
