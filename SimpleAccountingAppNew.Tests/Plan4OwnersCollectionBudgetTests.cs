using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.OwnersGovernance;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمتا 57/58: إيصال مرقم وتوزيع ودفع مقدم
    /// وعكس فعلي وأعمار ونسبة تحصيل وسياسة إنذار وتقسيط
    /// (57)، وميزانية وفعلي/موازنة وموردون وعقود وفواتير
    /// واعتمادات ومطابقة بنكية وإقفال شهري وحزمة مجلس
    /// (58). منطق نقي + حفظ EF على قاعدة ذاكرة معزولة —
    /// لا بيانات حقيقية ولا نشر.
    /// </summary>
    public class Plan4OwnersCollectionBudgetTests
    {
        private sealed class TestDbContext : DbContext
        {
            public TestDbContext(
                DbContextOptions<TestDbContext> options)
                : base(options) { }

            public DbSet<OwnersAssociation> LegacyAssociations =>
                Set<OwnersAssociation>();
            public DbSet<OwnersUnit> LegacyUnits =>
                Set<OwnersUnit>();
            public DbSet<OwnersCharge> LegacyCharges =>
                Set<OwnersCharge>();
            public DbSet<OwnersChargeLine> LegacyLines =>
                Set<OwnersChargeLine>();
            public DbSet<OwnersPayment> LegacyPayments =>
                Set<OwnersPayment>();
            public DbSet<OwnersExpense> LegacyExpenses =>
                Set<OwnersExpense>();
            public DbSet<OwnersFeePlan> LegacyFeePlans =>
                Set<OwnersFeePlan>();

            protected override void OnModelCreating(
                ModelBuilder modelBuilder)
            {
                Plan4OwnersModelConfiguration.Configure(modelBuilder);
                Plan4OwnersCollectionBudgetModelConfiguration
                    .Configure(modelBuilder);
                // إصدار الإيصالات يحجز رقمه من تسلسلات
                // الترقيم داخل المعاملة نفسها
                modelBuilder.ConfigurePlan4NumberSequences();
                // كيانات Plan4 بلا DbSet صريح تُكتشف من
                // التهيئة نفسها؛ والجديدة كذلك.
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
            }
        }

        private static TestDbContext NewContext() =>
            new(new DbContextOptionsBuilder<TestDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private sealed record Seed(
            long Plan4AssociationId, long Plan4UnitId,
            int ExistingAssociationId, int ExistingUnitId);

        private static async Task<Seed> SeedAsync(
            TestDbContext context)
        {
            var legacyAssociation = new OwnersAssociation
            {
                Id = 1, Name = "اتحاد اختبار",
                DefaultBasis =
                    OwnersUnionConstants.BasisFixed
            };
            var legacyUnit = new OwnersUnit
            {
                Id = 10, AssociationId = 1, UnitCode = "101",
                AreaSqm = 100m, Coefficient = 1m,
                OwnerName = "مالك اختبار",
                Status = OwnersUnionConstants.UnitOwned,
                ParticipatesInCharges = true
            };
            context.LegacyAssociations.Add(legacyAssociation);
            context.LegacyUnits.Add(legacyUnit);
            var charge1 = new OwnersCharge
            {
                Id = 100, AssociationId = 1,
                Title = "صيانة يناير", TotalAmount = 1000m,
                Basis = OwnersUnionConstants.BasisFixed,
                DueDate = new DateTime(2026, 1, 10),
                Status = OwnersUnionConstants.ChargeIssued,
                IssuedAtUtc = new DateTime(2026, 1, 1)
            };
            var charge2 = new OwnersCharge
            {
                Id = 101, AssociationId = 1,
                Title = "صيانة فبراير", TotalAmount = 1000m,
                Basis = OwnersUnionConstants.BasisFixed,
                DueDate = new DateTime(2026, 2, 10),
                Status = OwnersUnionConstants.ChargeIssued,
                IssuedAtUtc = new DateTime(2026, 2, 1)
            };
            context.LegacyCharges.AddRange(charge1, charge2);
            context.LegacyLines.AddRange(
                new OwnersChargeLine
                {
                    Id = 1000, ChargeId = 100, UnitId = 10,
                    WeightSnapshot = 1m, AreaSnapshot = 100m,
                    Amount = 1000m
                },
                new OwnersChargeLine
                {
                    Id = 1001, ChargeId = 101, UnitId = 10,
                    WeightSnapshot = 1m, AreaSnapshot = 100m,
                    Amount = 1000m
                });
            await context.SaveChangesAsync();

            var repository = new OwnersRepository(context);
            var association = await repository.AddAssociationAsync(
                new Plan4OwnersAssociation
                {
                    CompanyId = 1,
                    AssociationKey = "existing-1",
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
                    OwnerName = "مالك اختبار",
                    VotingWeight = 100m,
                    IsEligibleToVote = true
                });
            foreach (var kind in new[]
                     {
                         OwnersFundKind.Operating,
                         OwnersFundKind.Reserve,
                         OwnersFundKind.Deposit
                     })
                await repository.AddFundAsync(new Plan4OwnersFund
                {
                    AssociationId = association.Id,
                    FundKind = (Plan4OwnersFundKind)kind,
                    OpeningBalance = 0m
                });
            await repository.SaveChangesAsync();
            return new Seed(association.Id, unit.Id, 1, 10);
        }

        private static async Task<List<OwnersCharge>>
            LegacyChargesAsync(TestDbContext context) =>
            await context.LegacyCharges
                .Include(c => c.Lines)
                .ThenInclude(l => l.Payments)
                .ToListAsync();

        private static async Task SyncAsync(
            TestDbContext context, Seed seed)
        {
            var money = new OwnersSectionMoneyService(context);
            await money.SyncMirrorClaimsAsync(
                seed.Plan4AssociationId,
                await LegacyChargesAsync(context),
                new Dictionary<int, long>
                {
                    [seed.ExistingUnitId] = seed.Plan4UnitId
                });
        }

        // ===================== منطق نقي 57 =====================

        [Fact]
        public void PolicyStagesFollowConfiguredThresholdsOnly()
        {
            var policy = new OwnersCollectionPolicy(
                GraceDays: 5, FirstReminderDays: 10,
                SecondReminderDays: 30, EscalationDays: 60,
                LegalReferralDays: 90, LateFeePercent: 2m,
                LateFeeCapAmount: 50m);
            Assert.Equal(OwnersCollectionStage.Current,
                OwnersCollectionPolicyLogic.StageFor(policy, 0));
            Assert.Equal(OwnersCollectionStage.WithinGrace,
                OwnersCollectionPolicyLogic.StageFor(policy, 5));
            Assert.Equal(
                OwnersCollectionStage.OverdueBeforeReminder,
                OwnersCollectionPolicyLogic.StageFor(policy, 7));
            Assert.Equal(OwnersCollectionStage.FirstReminder,
                OwnersCollectionPolicyLogic.StageFor(policy, 10));
            Assert.Equal(OwnersCollectionStage.SecondReminder,
                OwnersCollectionPolicyLogic.StageFor(policy, 45));
            Assert.Equal(OwnersCollectionStage.Escalated,
                OwnersCollectionPolicyLogic.StageFor(policy, 60));
            Assert.Equal(OwnersCollectionStage.LegalReferral,
                OwnersCollectionPolicyLogic.StageFor(policy, 120));
            // غرامة عرض بسقف، ولا غرامة داخل السماح.
            Assert.Equal(50m,
                OwnersCollectionPolicyLogic.IndicativeLateFee(
                    policy, 10000m, 40));
            Assert.Null(
                OwnersCollectionPolicyLogic.IndicativeLateFee(
                    policy, 10000m, 5));
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersCollectionPolicyLogic.Validate(
                    policy with { FirstReminderDays = 3 }));
        }

        [Fact]
        public void CollectionRateUndefinedWithoutCharges()
        {
            var empty = OwnersCollectionRateLogic.Build(0m, 0m);
            Assert.Null(empty.RatePercent);
            var rate = OwnersCollectionRateLogic.Build(2000m, 1500m);
            Assert.Equal(75m, rate.RatePercent);
            Assert.Equal(500m, rate.TotalRemaining);
        }

        [Fact]
        public void InstallmentScheduleSumsExactlyAndDetectsDefault()
        {
            var schedule = OwnersInstallmentLogic.Schedule(
                1000m, 3, new DateOnly(2026, 1, 31), 1);
            Assert.Equal(1000m, schedule.Sum(d => d.Amount));
            Assert.Equal(new DateOnly(2026, 2, 28),
                schedule[1].DueDate);
            Assert.Equal(new DateOnly(2026, 3, 31),
                schedule[2].DueDate);

            var behind = OwnersInstallmentLogic.Assess(
                1000m, 3, new DateOnly(2026, 1, 31), 1,
                graceDays: 5, paidSinceAgreement: 100m,
                asOf: new DateOnly(2026, 3, 10));
            Assert.True(behind.IsInDefault);
            Assert.True(behind.BehindSchedule > 0m);
            var done = OwnersInstallmentLogic.Assess(
                1000m, 3, new DateOnly(2026, 1, 31), 1,
                graceDays: 5, paidSinceAgreement: 1000m,
                asOf: new DateOnly(2026, 3, 10));
            Assert.True(done.IsCompleted);
            Assert.Null(done.NextDue);
        }

        // ===================== منطق نقي 58 =====================

        [Fact]
        public void BudgetVarianceFlagsOverAndUnbudgeted()
        {
            var variance = OwnersBudgetLogic.BuildVariance(2026,
                new[]
                {
                    new OwnersBudgetPlanLine(
                        OwnersBudgetLineKind.Expense, "نظافة",
                        OwnersFundKind.Operating, 1000m),
                    new OwnersBudgetPlanLine(
                        OwnersBudgetLineKind.Income,
                        OwnersSectionBudgetService.CollectionCategory,
                        OwnersFundKind.Operating, 5000m)
                },
                new[]
                {
                    new OwnersBudgetActualMovement(
                        OwnersBudgetLineKind.Expense, "نظافة",
                        OwnersFundKind.Operating, 1200m,
                        new DateOnly(2026, 3, 1)),
                    new OwnersBudgetActualMovement(
                        OwnersBudgetLineKind.Expense, "إصلاحات",
                        OwnersFundKind.Reserve, 300m,
                        new DateOnly(2026, 3, 2)),
                    new OwnersBudgetActualMovement(
                        OwnersBudgetLineKind.Income,
                        OwnersSectionBudgetService.CollectionCategory,
                        OwnersFundKind.Operating, 4000m,
                        new DateOnly(2026, 3, 3)),
                    // خارج السنة لا يدخل.
                    new OwnersBudgetActualMovement(
                        OwnersBudgetLineKind.Expense, "نظافة",
                        OwnersFundKind.Operating, 999m,
                        new DateOnly(2025, 12, 31))
                });
            var cleaning = variance.Lines.Single(
                l => l.Category == "نظافة");
            Assert.True(cleaning.IsOverBudget);
            Assert.Equal(120m, cleaning.ConsumedPercent);
            var repairs = variance.Lines.Single(
                l => l.Category == "إصلاحات");
            Assert.False(repairs.HasBudgetLine);
            Assert.Null(repairs.ConsumedPercent);
            Assert.Equal(4000m, variance.ActualIncome);
            Assert.Equal(1500m, variance.ActualExpense);
        }

        [Fact]
        public void VendorInvoiceLifecycleGuards()
        {
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersVendorInvoiceLogic.RequireCanPay(
                    OwnersVendorInvoiceStatus.Received, "REF-1"));
            OwnersVendorInvoiceLogic.RequireCanPay(
                OwnersVendorInvoiceStatus.Approved, "REF-1");
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersVendorInvoiceLogic.RequireCanReject(
                    OwnersVendorInvoiceStatus.Paid, "سبب"));
            decimal remaining =
                OwnersVendorInvoiceLogic.ContractRemaining(10000m,
                    new[]
                    {
                        (4000m, OwnersVendorInvoiceStatus.Paid),
                        (1000m, OwnersVendorInvoiceStatus.Rejected),
                        (2000m, OwnersVendorInvoiceStatus.Approved)
                    });
            Assert.Equal(4000m, remaining);
        }

        [Fact]
        public void BankReconciliationMatchesDeterministically()
        {
            var result = OwnersBankReconciliationLogic.Reconcile(
                openingBalance: 1000m,
                statementLines: new[]
                {
                    new OwnersBankStatementLineSnapshot(
                        1, new DateOnly(2026, 1, 12), "تحصيل",
                        1500m, "OU-2026-000001", false, false),
                    new OwnersBankStatementLineSnapshot(
                        2, new DateOnly(2026, 1, 20), "نظافة",
                        -400m, null, false, false),
                    new OwnersBankStatementLineSnapshot(
                        3, new DateOnly(2026, 1, 25), "مجهول",
                        -50m, null, false, false)
                },
                bookMovements: new[]
                {
                    new OwnersBookMovement(
                        "إيصال Plan4", "OU-2026-000001",
                        new DateOnly(2026, 1, 10), 1500m, "إيصال"),
                    new OwnersBookMovement(
                        "مصروف قائم", "EXP-7",
                        new DateOnly(2026, 1, 19), -400m, "نظافة")
                });
            Assert.Equal(2, result.Matches.Count);
            Assert.Single(result.UnmatchedStatementLines);
            Assert.Equal(-50m, result.Difference);
            Assert.False(result.IsFullyReconciled);
        }

        [Fact]
        public void CloseChecklistAndBoardPack()
        {
            var checklist = OwnersPeriodCloseLogic.BuildChecklist(
                2026, 1, bankDifference: 10m,
                unmatchedBankLines: 1,
                overdueUnapprovedInvoices: 2,
                budgetExists: true, budgetApproved: false);
            Assert.False(checklist.CanCloseWithoutOverride);
            Assert.Equal(3, checklist.Blockers.Count);

            string pack = OwnersBoardPackLogic.Build(
                new OwnersBoardPackInput(
                    "اتحاد اختبار", 2026, 1,
                    new DateOnly(2026, 1, 31),
                    new[]
                    {
                        new OwnersBoardPackFundLine(
                            "صندوق التشغيل", 5000m)
                    },
                    10000m, 7500m, 75m, 2000m, 300m,
                    new[]
                    {
                        new OwnersBoardPackArrearsLine(
                            "101", 2000m, 45, "إنذار ثانٍ")
                    },
                    Array.Empty<OwnersBoardPackBudgetLine>(),
                    2, 1500m, 1, 0m, 0,
                    "الشهر الحالي مفتوح — لم يُقفل بعد.",
                    1, 2, 3, 1));
            Assert.Contains("حزمة مجلس اتحاد الملاك", pack);
            Assert.Contains("نسبة التحصيل 75.00%", pack);
            Assert.Contains("لا ميزانية مسجلة", pack);
        }

        // ===================== حفظ 57 =====================

        [Fact]
        public async Task ReceiptAllocatesOldestFirstWithAdvance()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            await SyncAsync(context, seed);
            var money = new OwnersSectionMoneyService(context);

            var result = await money.IssueReceiptAsync(
                seed.Plan4AssociationId, seed.Plan4UnitId, 2500m,
                new DateOnly(2026, 2, 15),
                OwnersFundKind.Operating, "تحويل", null);
            Assert.Equal("OU-2026-000001", result.Receipt.Number);
            Assert.Equal(2, result.Allocations.Count);
            Assert.Equal(1000m, result.Allocations[0].Amount);
            Assert.Equal(1000m, result.Allocations[1].Amount);
            Assert.Equal(500m, result.AdvanceAmount);
            Assert.Equal(500m, await money.AdvanceHeldAsync(
                seed.Plan4AssociationId));
            Assert.Equal(2500m, await money.NetReceiptCashAsync(
                seed.Plan4AssociationId));

            // مرآة المطالبات: لا متبقٍ بعد الإيصال.
            var mirror = await money.ListMirrorClaimSnapshotsAsync(
                seed.Plan4AssociationId,
                new Dictionary<long, string>
                    { [seed.Plan4UnitId] = "U-10" },
                new Dictionary<long, string>
                    { [seed.Plan4UnitId] = "101" });
            Assert.All(mirror, c => Assert.Equal(0m, c.Remaining));
        }

        [Fact]
        public async Task ReverseReopensClaimsAndNumberNeverReused()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            await SyncAsync(context, seed);
            var money = new OwnersSectionMoneyService(context);
            var issued = await money.IssueReceiptAsync(
                seed.Plan4AssociationId, seed.Plan4UnitId, 1000m,
                new DateOnly(2026, 1, 15),
                OwnersFundKind.Operating, null, null);
            var reversed = await money.ReverseReceiptAsync(
                issued.Receipt.Id, new DateOnly(2026, 1, 16),
                "تحصيل خاطئ");
            Assert.Equal("OU-REV-2026-000001",
                reversed.ReversalNumber);
            var mirror = await money.ListMirrorClaimSnapshotsAsync(
                seed.Plan4AssociationId,
                new Dictionary<long, string>
                    { [seed.Plan4UnitId] = "U-10" },
                new Dictionary<long, string>());
            Assert.Equal(2000m, mirror.Sum(c => c.Remaining));

            var second = await money.IssueReceiptAsync(
                seed.Plan4AssociationId, seed.Plan4UnitId, 500m,
                new DateOnly(2026, 1, 17),
                OwnersFundKind.Operating, null, null);
            Assert.Equal("OU-2026-000002", second.Receipt.Number);
            Assert.Equal(500m, await money.NetReceiptCashAsync(
                seed.Plan4AssociationId));
        }

        [Fact]
        public async Task AdvanceAppliesAndRefunds()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            await SyncAsync(context, seed);
            var money = new OwnersSectionMoneyService(context);
            var issued = await money.IssueReceiptAsync(
                seed.Plan4AssociationId, seed.Plan4UnitId, 2500m,
                new DateOnly(2026, 2, 15),
                OwnersFundKind.Operating, null, null);
            // لا مطالبة مفتوحة: التطبيق يرفض بصوت عالٍ.
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => money.ApplyAdvanceAsync(
                    issued.Receipt.Id, new DateOnly(2026, 2, 16)));

            // مطالبة قائمة جديدة ثم مزامنة ثم تطبيق.
            context.LegacyCharges.Add(new OwnersCharge
            {
                Id = 102, AssociationId = 1, Title = "صيانة مارس",
                TotalAmount = 800m,
                Basis = OwnersUnionConstants.BasisFixed,
                DueDate = new DateTime(2026, 3, 10),
                Status = OwnersUnionConstants.ChargeIssued,
                IssuedAtUtc = new DateTime(2026, 3, 1)
            });
            context.LegacyLines.Add(new OwnersChargeLine
            {
                Id = 1002, ChargeId = 102, UnitId = 10,
                WeightSnapshot = 1m, AreaSnapshot = 100m,
                Amount = 800m
            });
            await context.SaveChangesAsync();
            await SyncAsync(context, seed);
            var (applied, title) = await money.ApplyAdvanceAsync(
                issued.Receipt.Id, new DateOnly(2026, 3, 2));
            Assert.Equal(500m, applied);
            Assert.Contains("مارس", title);
            Assert.Equal(0m, await money.AdvanceHeldAsync(
                seed.Plan4AssociationId));

            var second = await money.IssueReceiptAsync(
                seed.Plan4AssociationId, seed.Plan4UnitId, 1000m,
                new DateOnly(2026, 3, 5),
                OwnersFundKind.Operating, null, null);
            Assert.Equal(700m, second.AdvanceAmount);
            await money.RefundAdvanceAsync(
                second.Receipt.Id, 200m,
                new DateOnly(2026, 3, 6), "رد جزئي بطلب المالك");
            Assert.Equal(500m, await money.AdvanceHeldAsync(
                seed.Plan4AssociationId));
        }

        [Fact]
        public async Task PolicyAndInstallmentPersist()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            var money = new OwnersSectionMoneyService(context);
            await money.SavePolicyAsync(
                new Plan4OwnersCollectionPolicy
                {
                    AssociationId = seed.Plan4AssociationId,
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    GraceDays = 5, FirstReminderDays = 10,
                    SecondReminderDays = 30,
                    EscalationDays = 60
                });
            var current = await money.CurrentPolicyAsync(
                seed.Plan4AssociationId, new DateOnly(2026, 2, 1));
            Assert.NotNull(current);
            Assert.Equal(5, current!.GraceDays);

            var plan = await money.AddInstallmentPlanAsync(
                new Plan4OwnersInstallmentPlan
                {
                    AssociationId = seed.Plan4AssociationId,
                    UnitId = seed.Plan4UnitId,
                    Title = "تقسيط متأخرات",
                    TotalAmount = 2000m,
                    InstallmentCount = 4,
                    FirstDueDate = new DateOnly(2026, 3, 1),
                    IntervalMonths = 1, GraceDays = 5
                });
            Assert.True(plan.Id > 0);
            var plans = await money.ListInstallmentPlansAsync(
                seed.Plan4AssociationId);
            Assert.Single(plans);
        }

        // ===================== حفظ 58 =====================

        [Fact]
        public async Task BudgetVendorBankAndClosePersist()
        {
            using var context = NewContext();
            var seed = await SeedAsync(context);
            await SyncAsync(context, seed);
            var money = new OwnersSectionMoneyService(context);
            var budgetService =
                new OwnersSectionBudgetService(context);

            var budget = await budgetService.SaveBudgetAsync(
                seed.Plan4AssociationId, 2026, "ميزانية 2026");
            await budgetService.SaveBudgetLineAsync(
                budget.Id, OwnersBudgetLineKind.Expense, "نظافة",
                OwnersFundKind.Operating, 5000m, null);
            await budgetService.SaveBudgetLineAsync(
                budget.Id, OwnersBudgetLineKind.Income,
                OwnersSectionBudgetService.CollectionCategory,
                OwnersFundKind.Operating, 20000m, null);
            await budgetService.ApproveBudgetAsync(
                budget.Id, "مجلس الاتحاد",
                new DateOnly(2026, 1, 5), "قرار 1");

            var vendor = await budgetService.AddVendorAsync(
                new Plan4OwnersVendor
                {
                    AssociationId = seed.Plan4AssociationId,
                    Name = "شركة نظافة", IsActive = true
                });
            var contract = await budgetService
                .AddVendorContractAsync(
                    new Plan4OwnersVendorContract
                    {
                        AssociationId = seed.Plan4AssociationId,
                        VendorId = vendor.Id,
                        Title = "عقد نظافة",
                        Category = "نظافة",
                        FundKind = Plan4OwnersFundKind.Operating,
                        TotalAmount = 6000m,
                        StartDate = new DateOnly(2026, 1, 1),
                        Status =
                            Plan4OwnersVendorContractStatus.Active
                    });
            var invoice = await budgetService
                .AddVendorInvoiceAsync(
                    new Plan4OwnersVendorInvoice
                    {
                        AssociationId = seed.Plan4AssociationId,
                        VendorId = vendor.Id,
                        ContractId = contract.Id,
                        InvoiceNumber = "INV-1",
                        Category = "نظافة",
                        FundKind = Plan4OwnersFundKind.Operating,
                        Amount = 1000m,
                        InvoiceDate = new DateOnly(2026, 1, 20),
                        DueDate = new DateOnly(2026, 2, 5)
                    });
            // لا سداد قبل الاعتماد، ولا رقم مكرر للمورد.
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => budgetService.PayVendorInvoiceAsync(
                    invoice.Id, seed.ExistingAssociationId,
                    new DateOnly(2026, 1, 25), "PAY-REF", null));
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => budgetService.AddVendorInvoiceAsync(
                    new Plan4OwnersVendorInvoice
                    {
                        AssociationId = seed.Plan4AssociationId,
                        VendorId = vendor.Id,
                        InvoiceNumber = "INV-1",
                        Category = "نظافة",
                        FundKind = Plan4OwnersFundKind.Operating,
                        Amount = 500m,
                        InvoiceDate = new DateOnly(2026, 1, 21),
                        DueDate = new DateOnly(2026, 2, 6)
                    }));
            await budgetService.ApproveVendorInvoiceAsync(
                invoice.Id, "رئيس المجلس",
                new DateOnly(2026, 1, 26));
            var paid = await budgetService.PayVendorInvoiceAsync(
                invoice.Id, seed.ExistingAssociationId,
                new DateOnly(2026, 1, 28), "TRX-9", "تحويل");
            Assert.Equal(Plan4OwnersVendorInvoiceStatus.Paid,
                paid.Status);
            Assert.Single(await context.LegacyExpenses
                .Where(e => e.Reference == "TRX-9").ToListAsync());

            var variance = await budgetService.BudgetVarianceAsync(
                seed.Plan4AssociationId,
                seed.ExistingAssociationId, 2026);
            Assert.Equal(1000m, variance.ActualExpense);

            // بنك ومطابقة بسطر يطابق مصروف السداد.
            var account = await budgetService.AddBankAccountAsync(
                new Plan4OwnersBankAccount
                {
                    AssociationId = seed.Plan4AssociationId,
                    Name = "حساب الاتحاد",
                    FundKind = Plan4OwnersFundKind.Operating,
                    OpeningBalance = 10000m,
                    OpeningDate = new DateOnly(2026, 1, 1),
                    IsActive = true
                });
            await budgetService.AddBankStatementLineAsync(
                new Plan4OwnersBankStatementLine
                {
                    AssociationId = seed.Plan4AssociationId,
                    BankAccountId = account.Id,
                    LineDate = new DateOnly(2026, 1, 29),
                    Description = "سداد نظافة",
                    Amount = -1000m,
                    Reference = "TRX-9"
                });
            var reconciliation = await budgetService
                .ReconcileBankAccountAsync(
                    account.Id, seed.ExistingAssociationId);
            Assert.Single(reconciliation.Matches);
            var lines = await budgetService
                .ListBankStatementLinesAsync(account.Id);
            Assert.Equal(Plan4OwnersBankLineStatus.Matched,
                lines[0].Status);

            // إقفال يناير: فرق مطابقة قائم (دفتر بلا تحصيل
            // بنكي مقابل) فيحتاج سبب تجاوز، ثم يمنع إيصالًا
            // مؤرخًا في يناير، وإعادة الفتح تسمح به.
            var snapshot = new OwnersPeriodCloseSnapshotInput(
                2000m, 0m, 1000m, 9000m, 2000m, "لقطة اختبار");
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => budgetService.ClosePeriodAsync(
                    seed.Plan4AssociationId,
                    seed.ExistingAssociationId, 2026, 1,
                    "المحاسب", null, snapshot));
            var close = await budgetService.ClosePeriodAsync(
                seed.Plan4AssociationId,
                seed.ExistingAssociationId, 2026, 1,
                "المحاسب", "فرق مطابقة موثق للمتابعة", snapshot);
            Assert.Equal(Plan4OwnersPeriodCloseStatus.Closed,
                close.Status);
            Assert.False(string.IsNullOrEmpty(close.SnapshotHash));
            await Assert.ThrowsAsync<OwnersUnionFundException>(
                () => money.IssueReceiptAsync(
                    seed.Plan4AssociationId, seed.Plan4UnitId,
                    100m, new DateOnly(2026, 1, 15),
                    OwnersFundKind.Operating, null, null));
            await budgetService.ReopenPeriodAsync(
                seed.Plan4AssociationId, 2026, 1,
                "المحاسب", "تصحيح تحصيل يناير");
            var receipt = await money.IssueReceiptAsync(
                seed.Plan4AssociationId, seed.Plan4UnitId, 100m,
                new DateOnly(2026, 1, 15),
                OwnersFundKind.Operating, null, null);
            Assert.Equal("OU-2026-000001", receipt.Receipt.Number);
        }
    }
}
