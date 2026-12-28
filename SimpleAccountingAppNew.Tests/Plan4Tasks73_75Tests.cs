using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.GlLinks;
using SimpleAccountingAppNew.Services.Plan4.Hr;
using SimpleAccountingAppNew.Services.Plan4.Partners;
using SimpleAccountingAppNew.Services.Plan4.Statements;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 73/74/75: HR والشركاء وTimesheet
    /// مربوطة بـ GL قيودًا ظلية وقوائم لكل شريك وتكلفة
    /// مشروع. بيانات اصطناعية فقط، والأرقام المتوقعة
    /// محسوبة يدويًا في التعليقات لا من الكود.
    /// </summary>
    public class Plan4Tasks73_75Tests
    {
        private static readonly GlChartOfAccounts Chart =
            GlChartOfAccounts.DefaultProposedChart();

        private static DateOnly Jan(int day) => new(2026, 1, day);

        private static GlLedger PostAll(params GlJournalEntry[] entries)
        {
            var ledger = new GlLedger(Chart);
            foreach (var entry in entries)
            {
                Assert.True(
                    ledger.TryPost(entry, out _, out var errors),
                    string.Join("؛ ", errors));
            }
            return ledger;
        }

        private static decimal DebitOf(
            GlJournalEntry entry, string account) =>
            entry.Lines.Where(l => l.AccountCode == account)
                .Sum(l => l.Debit);

        private static decimal CreditOf(
            GlJournalEntry entry, string account) =>
            entry.Lines.Where(l => l.AccountCode == account)
                .Sum(l => l.Credit);

        // ---------- الدليل المقترح ----------

        [Fact]
        public void Chart_HasHrPartnerAndProjectLaborAccounts()
        {
            var deductions = Chart.Find("2107")!;
            Assert.True(deductions.IsControl);
            Assert.Equal(
                GlSubledgerModule.Payroll, deductions.ControlModule);
            Assert.True(deductions.RequiredDimensions
                .HasFlag(GlDimensionRequirement.Employee));

            var capital = Chart.Find("3104")!;
            var current = Chart.Find("3105")!;
            Assert.Equal(
                GlSubledgerModule.Partners, capital.ControlModule);
            Assert.Equal(
                GlSubledgerModule.Partners, current.ControlModule);
            Assert.True(capital.RequiredDimensions
                .HasFlag(GlDimensionRequirement.Partner));
            Assert.True(current.RequiredDimensions
                .HasFlag(GlDimensionRequirement.Partner));

            var labor = Chart.Find("5108")!;
            Assert.True(labor.RequiredDimensions
                .HasFlag(GlDimensionRequirement.Project));
            Assert.True(labor.RequiredDimensions
                .HasFlag(GlDimensionRequirement.Employee));
            Assert.Equal(
                StatementAccountCategory.ProjectCost,
                GlStatementAdapter.CategoryOf(labor));
        }

        // ---------- 73: HR ----------

        private static Payslip[] JanuaryPayslips() => new[]
        {
            // E1: أساسي 10000 + بدل 1000 = إجمالي 11000،
            // استقطاع 500 فيصير الصافي 10500، وتكلفة مكتب
            // 800 فتكلفة التوظيف 11800.
            PayrollLogic.Calculate(new PayrollInput(
                "E1", "موظف أول", "2026-01", 10000m,
                new[]
                {
                    PayrollLogic.Fixed(
                        "بدل", PayrollLineKind.Earning, 1000m),
                    PayrollLogic.Fixed(
                        "استقطاع مدخل", PayrollLineKind.Deduction, 500m),
                    PayrollLogic.Fixed(
                        "تكلفة مكتب مدخلة",
                        PayrollLineKind.EmployerCost, 800m)
                })),
            // E2: إجمالي 6000 واستقطاع 6000 فيصير الصافي صفرًا.
            PayrollLogic.Calculate(new PayrollInput(
                "E2", "موظف ثانٍ", "2026-01", 6000m,
                new[]
                {
                    PayrollLogic.Fixed(
                        "استقطاع مدخل", PayrollLineKind.Deduction, 6000m)
                }))
        };

        [Fact]
        public void PayrollAccrual_BalancesPerEmployeePayables()
        {
            var entry = HrGlShadow.PayrollAccrualEntry(
                Chart, "SH-PAY-2026-01", Jan(31), "2026-01",
                "المكتب", JanuaryPayslips());

            Assert.Equal(GlEntryStatus.Draft, entry.Status);
            Assert.Equal(GlSubledgerModule.Payroll, entry.SourceModule);
            Assert.True(entry.IsBalanced);
            // مدين الرواتب: 11000 + 800 + 6000 = 17800.
            Assert.Equal(17800m, DebitOf(entry, "5101"));
            Assert.Equal(10500m, CreditOf(entry, "2103"));
            Assert.Equal(6500m, CreditOf(entry, "2107"));
            Assert.Equal(800m, CreditOf(entry, "2108"));
            // لا سطر صافي صفري لموظف E2.
            Assert.DoesNotContain(entry.Lines, l =>
                l.AccountCode == "2103"
                && l.EffectiveDimensions.EmployeeRef == "E2");
        }

        [Fact]
        public void HrPaymentsAndCustody_ClearEmployeeBalances()
        {
            var accrual = HrGlShadow.PayrollAccrualEntry(
                Chart, "SH-PAY-2026-01", Jan(31), "2026-01",
                "المكتب", JanuaryPayslips());
            var ledger = PostAll(
                accrual,
                HrGlShadow.PayablePaymentEntry(
                    Chart, "SH-PAYNET-E1", Jan(31), "PAYNET-E1",
                    HrPayableKind.NetSalary, "E1", 10500m,
                    ShadowCashChannel.Bank),
                HrGlShadow.PayablePaymentEntry(
                    Chart, "SH-PAYDED-E1", Jan(31), "PAYDED-E1",
                    HrPayableKind.Deductions, "E1", 500m,
                    ShadowCashChannel.Cash),
                HrGlShadow.CustodyAdvanceEntry(
                    Chart, "SH-CUS-E1", Jan(10), "CUS-E1",
                    "E1", 2000m, ShadowCashChannel.Cash),
                HrGlShadow.CustodySettlementEntry(
                    Chart, "SH-CUSSET-E1", Jan(15), "CUSSET-E1",
                    "E1", 1200m, "5107",
                    new GlDimensions(CostCenterRef: "المكتب")),
                HrGlShadow.CustodyReturnEntry(
                    Chart, "SH-CUSRET-E1", Jan(20), "CUSRET-E1",
                    "E1", 800m, ShadowCashChannel.Cash));

            var balances = HrGlShadow.EmployeeBalances(ledger.Entries);
            var e1 = balances.Single(b => b.EmployeeId == "E1");
            Assert.Equal(0m, e1.NetSalaryPayable);
            Assert.Equal(0m, e1.DeductionsPayable);
            Assert.Equal(800m, e1.EmployerCostsPayable);
            Assert.Equal(0m, e1.CustodyDebit);
            var e2 = balances.Single(b => b.EmployeeId == "E2");
            Assert.Equal(6000m, e2.DeductionsPayable);
            Assert.Equal(0m, ledger.TrialBalance().Values.Sum());
        }

        [Fact]
        public void PayrollAccrual_RejectsNegativeNetDuplicateAndBrokenSlip()
        {
            var negative = PayrollLogic.Calculate(new PayrollInput(
                "E9", "موظف", "2026-01", 1000m,
                new[]
                {
                    PayrollLogic.Fixed(
                        "استقطاع", PayrollLineKind.Deduction, 1500m)
                }));
            Assert.Throws<ArgumentException>(() =>
                HrGlShadow.PayrollAccrualEntry(
                    Chart, "X1", Jan(31), "2026-01", "المكتب",
                    new[] { negative }));

            var slips = JanuaryPayslips();
            Assert.Throws<ArgumentException>(() =>
                HrGlShadow.PayrollAccrualEntry(
                    Chart, "X2", Jan(31), "2026-01", "المكتب",
                    new[] { slips[0], slips[0] }));
            Assert.Throws<ArgumentException>(() =>
                HrGlShadow.PayrollAccrualEntry(
                    Chart, "X3", Jan(31), "2026-02", "المكتب", slips));

            var broken = slips[0] with { NetPay = 1m };
            Assert.Throws<ArgumentException>(() =>
                HrGlShadow.PayrollAccrualEntry(
                    Chart, "X4", Jan(31), "2026-01", "المكتب",
                    new[] { broken }));
        }

        [Fact]
        public void CustodySettlement_RejectsControlCounter()
        {
            Assert.Throws<ArgumentException>(() =>
                HrGlShadow.CustodySettlementEntry(
                    Chart, "X5", Jan(15), "CUS-X", "E1", 100m,
                    "1103",
                    new GlDimensions(
                        ClientRef: "C-1", ProjectRef: "P-1")));
        }

        // ---------- 74: الشركاء ----------

        private static readonly Plan4Partner[] Partners =
        {
            new(1, "شريك أول"),
            new(2, "شريك ثانٍ")
        };

        private static readonly Plan4Period January =
            new(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));

        [Fact]
        public void PartnerStatements_FromGl_ReconcileWithPartnerLedger()
        {
            var movements = new[]
            {
                new Plan4CapitalMovement(
                    "cap-1", 1, Jan(5),
                    Plan4CapitalMovementKind.Contribution, 100000m),
                new Plan4CapitalMovement(
                    "cap-2", 2, Jan(5),
                    Plan4CapitalMovementKind.Contribution, 50000m),
                new Plan4CapitalMovement(
                    "cap-3", 1, Jan(20),
                    Plan4CapitalMovementKind.ReturnOfCapital, 10000m)
            };
            var currentEntries = new[]
            {
                new Plan4CurrentEntry(
                    "cur-1", 1, Jan(31),
                    Plan4CurrentEntryKind.ProfitShare, 3000m),
                new Plan4CurrentEntry(
                    "cur-2", 1, Jan(31),
                    Plan4CurrentEntryKind.LossShare, 400m),
                new Plan4CurrentEntry(
                    "cur-3", 1, Jan(31),
                    Plan4CurrentEntryKind.WorkCompensation, 1000m),
                new Plan4CurrentEntry(
                    "cur-4", 1, Jan(31),
                    Plan4CurrentEntryKind.InterestOnCapital, 500m),
                new Plan4CurrentEntry(
                    "cur-5", 1, Jan(25),
                    Plan4CurrentEntryKind.Drawings, 2000m),
                new Plan4CurrentEntry(
                    "cur-6", 1, Jan(26),
                    Plan4CurrentEntryKind.GoodsDrawn, 300m),
                new Plan4CurrentEntry(
                    "cur-7", 1, Jan(27),
                    Plan4CurrentEntryKind.Adjustment, 200m),
                new Plan4CurrentEntry(
                    "cur-8", 2, Jan(31),
                    Plan4CurrentEntryKind.ProfitShare, 1500m),
                new Plan4CurrentEntry(
                    "cur-9", 2, Jan(27),
                    Plan4CurrentEntryKind.Adjustment, -100m)
            };

            var glEntries = new List<GlJournalEntry>();
            foreach (var movement in movements)
                glEntries.Add(PartnerGlShadow.CapitalMovementEntry(
                    Chart, "SH-" + movement.Id, movement,
                    ShadowCashChannel.Bank));
            foreach (var current in currentEntries)
            {
                var counter = current.Kind switch
                {
                    Plan4CurrentEntryKind.GoodsDrawn => "1201",
                    Plan4CurrentEntryKind.Adjustment
                        when current.Amount > 0m => "4104",
                    Plan4CurrentEntryKind.Adjustment => "5107",
                    _ => null
                };
                glEntries.Add(PartnerGlShadow.CurrentEntry(
                    Chart, "SH-" + current.Id, current,
                    PartnerGlAppropriationMode.AppropriationFromProfit,
                    ShadowCashChannel.Cash, counter,
                    new GlDimensions(CostCenterRef: "المكتب")));
            }
            var ledger = PostAll(glEntries.ToArray());

            var glStatements = PartnerGlShadow.BuildStatements(
                January, Partners, ledger.Entries);
            var p1 = glStatements.Single(s => s.PartnerId == 1);
            // رأس مال: 100000 − 10000 = 90000. جارٍ: دائن
            // 3000+1000+500+200=4700 ومدين 400+2000+300=2700
            // فيقفل 2000.
            Assert.Equal(90000m, p1.ClosingCapital);
            Assert.Equal(2000m, p1.ClosingCurrent);
            Assert.Equal(2300m, p1.TotalDrawings);
            var p2 = glStatements.Single(s => s.PartnerId == 2);
            Assert.Equal(50000m, p2.ClosingCapital);
            Assert.Equal(1400m, p2.ClosingCurrent);

            var partnerStatements = Plan4PartnerLedger.BuildStatements(
                January, Partners, null, movements, currentEntries);
            foreach (var gl in glStatements)
            {
                var differences = PartnerGlShadow.Reconcile(
                    gl,
                    partnerStatements.Single(
                        s => s.PartnerId == gl.PartnerId));
                Assert.True(
                    differences.Count == 0,
                    string.Join("؛ ", differences));
            }
            Assert.Equal(0m, ledger.TrialBalance().Values.Sum());
        }

        [Fact]
        public void PartnerWorkCompensation_ModeChoosesDebitAccount()
        {
            var entry = new Plan4CurrentEntry(
                "work-1", 1, Jan(31),
                Plan4CurrentEntryKind.WorkCompensation, 1000m);
            var appropriation = PartnerGlShadow.CurrentEntry(
                Chart, "SH-WORK-A", entry,
                PartnerGlAppropriationMode.AppropriationFromProfit);
            Assert.Equal(1000m, DebitOf(appropriation, "3106"));
            Assert.Equal(0m, DebitOf(appropriation, "5109"));

            var expense = PartnerGlShadow.CurrentEntry(
                Chart, "SH-WORK-E", entry,
                PartnerGlAppropriationMode.OperatingExpense);
            Assert.Equal(1000m, DebitOf(expense, "5109"));
            Assert.Equal(1000m, CreditOf(expense, "3105"));
        }

        [Fact]
        public void PartnerGoodsAndAdjustment_RequireExplicitCounter()
        {
            Assert.Throws<ArgumentException>(() =>
                PartnerGlShadow.CurrentEntry(
                    Chart, "X6",
                    new Plan4CurrentEntry(
                        "g1", 1, Jan(26),
                        Plan4CurrentEntryKind.GoodsDrawn, 300m),
                    PartnerGlAppropriationMode.AppropriationFromProfit));
            Assert.Throws<ArgumentException>(() =>
                PartnerGlShadow.CurrentEntry(
                    Chart, "X7",
                    new Plan4CurrentEntry(
                        "a1", 1, Jan(27),
                        Plan4CurrentEntryKind.Adjustment, 200m),
                    PartnerGlAppropriationMode.AppropriationFromProfit));
            // مخزون رقابي لا يدخل قيد الشركاء.
            Assert.Throws<ArgumentException>(() =>
                PartnerGlShadow.CurrentEntry(
                    Chart, "X8",
                    new Plan4CurrentEntry(
                        "g2", 1, Jan(26),
                        Plan4CurrentEntryKind.GoodsDrawn, 300m),
                    PartnerGlAppropriationMode.AppropriationFromProfit,
                    counterAccountCode: "1106"));
        }

        [Fact]
        public void DistributionEntry_TimeWeightedProfitAndUndistributed()
        {
            // رأس مال افتتاحي 90000 مقابل 30000 طوال يناير:
            // وزن 3:1 فربح 12000 يوزع 9000 و3000.
            var openings = new[]
            {
                new Plan4OpeningBalances(1, 90000m, 0m),
                new Plan4OpeningBalances(2, 30000m, 0m)
            };
            var result = Plan4TimeWeightedDistribution.Distribute(
                12000m, January, Partners,
                Plan4ProfitWeightBasis.CapitalTimeWeighted,
                openings);
            var entry = PartnerGlShadow.DistributionEntry(
                Chart, "SH-DIST-2026-01", Jan(31),
                "DIST-2026-01", result);
            Assert.True(entry.IsBalanced);
            Assert.Equal(12000m, DebitOf(entry, "3106"));
            Assert.Equal(12000m, CreditOf(entry, "3105"));
            Assert.Equal(9000m, entry.Lines
                .Where(l => l.AccountCode == "3105"
                    && l.EffectiveDimensions.PartnerRef == "1")
                .Sum(l => l.Credit));
            Assert.Equal(3000m, entry.Lines
                .Where(l => l.AccountCode == "3105"
                    && l.EffectiveDimensions.PartnerRef == "2")
                .Sum(l => l.Credit));

            var undistributed = Plan4TimeWeightedDistribution
                .Distribute(
                    1000m, January, Partners,
                    Plan4ProfitWeightBasis.CapitalTimeWeighted);
            Assert.Throws<ArgumentException>(() =>
                PartnerGlShadow.DistributionEntry(
                    Chart, "X9", Jan(31), "DIST-X", undistributed));
        }

        [Fact]
        public void AppropriationEntry_ModesAndTotals()
        {
            // ربح قبل الاعتمادات 15000، مقابل عمل شريك أول
            // 3000، متبقٍ 12000 يوزع 9000 و3000 بوزن 3:1.
            var openings = new[]
            {
                new Plan4OpeningBalances(1, 90000m, 0m),
                new Plan4OpeningBalances(2, 30000m, 0m)
            };
            var result = Plan4TimeWeightedDistribution
                .DistributeWithAppropriations(
                    15000m, January, Partners,
                    Plan4ProfitWeightBasis.CapitalTimeWeighted,
                    openings,
                    workCompensationByPartner:
                        new Dictionary<int, decimal> { [1] = 3000m });

            var appropriation = PartnerGlShadow.AppropriationEntry(
                Chart, "SH-APPR-A", Jan(31), "APPR-2026-01",
                result,
                PartnerGlAppropriationMode.AppropriationFromProfit);
            Assert.Equal(15000m, DebitOf(appropriation, "3106"));
            Assert.Equal(15000m, CreditOf(appropriation, "3105"));

            var expense = PartnerGlShadow.AppropriationEntry(
                Chart, "SH-APPR-E", Jan(31), "APPR-2026-01",
                result, PartnerGlAppropriationMode.OperatingExpense);
            Assert.Equal(3000m, DebitOf(expense, "5109"));
            Assert.Equal(12000m, DebitOf(expense, "3106"));
            Assert.Equal(15000m, CreditOf(expense, "3105"));
        }

        [Fact]
        public void PartnerStatement_OpeningFromPrePeriodAndUnknownPartner()
        {
            var prePeriod = PartnerGlShadow.CapitalMovementEntry(
                Chart, "SH-CAP-PRE",
                new Plan4CapitalMovement(
                    "cap-pre", 1, new DateOnly(2025, 12, 15),
                    Plan4CapitalMovementKind.Contribution, 5000m),
                ShadowCashChannel.Bank);
            var ledger = PostAll(prePeriod);
            var statement = PartnerGlShadow.BuildStatements(
                January, Partners, ledger.Entries)
                .Single(s => s.PartnerId == 1);
            Assert.Equal(5000m, statement.OpeningCapital);
            Assert.Equal(5000m, statement.ClosingCapital);
            Assert.Empty(statement.Lines);

            var unknown = GlJournalEntry.CreateFromSubledger(
                "SH-UNKNOWN", Jan(10), "ظلي: شريك مجهول",
                GlSubledgerModule.Partners, "UNKNOWN-1",
                new[]
                {
                    GlJournalLine.DebitLine(
                        "3105", 100m,
                        new GlDimensions(PartnerRef: "99"),
                        "Drawings"),
                    GlJournalLine.CreditLine(
                        "1101", 100m,
                        new GlDimensions(PartnerRef: "99"),
                        "Drawings")
                });
            var withUnknown = PostAll(unknown);
            Assert.Throws<ArgumentException>(() =>
                PartnerGlShadow.BuildStatements(
                    January, Partners, withUnknown.Entries));
        }

        // ---------- 75: Timesheet ----------

        [Fact]
        public void TimesheetCost_ReclassifiesByHoursAndReportsGaps()
        {
            // E1 تكلفته 11800 وساعاته 160: مشروع أ 80 ساعة
            // = 5900، مشروع ب 40 = 2950، بلا مشروع 40 = 2950.
            // E3 تكلفته 3000 كلها داخلية. E2 بلا ساعات.
            var capacities = new[]
            {
                new EngineerCapacity("E1", "مهندس أول", 160m, 11800m),
                new EngineerCapacity("E2", "مهندس ثانٍ", 160m, 6000m),
                new EngineerCapacity("E3", "مهندس ثالث", 160m, 3000m)
            };
            var entries = new[]
            {
                new HrTimesheetEntry(
                    "T1", "E1", Jan(5), "A",
                    HrTimeCategory.Billable, 8m, 500m),
                new HrTimesheetEntry(
                    "T2", "E1", Jan(6), "A",
                    HrTimeCategory.Billable, 8m, 500m),
                // بقية ساعات أ مجمعة في أيام لا تتجاوز 24:
                new HrTimesheetEntry(
                    "T3", "E1", Jan(7), "A",
                    HrTimeCategory.Billable, 24m, 500m),
                new HrTimesheetEntry(
                    "T4", "E1", Jan(8), "A",
                    HrTimeCategory.Billable, 24m, 500m),
                new HrTimesheetEntry(
                    "T5", "E1", Jan(9), "A",
                    HrTimeCategory.Billable, 16m, 500m),
                new HrTimesheetEntry(
                    "T6", "E1", Jan(12), "B",
                    HrTimeCategory.ProjectNonBillable, 24m),
                new HrTimesheetEntry(
                    "T7", "E1", Jan(13), "B",
                    HrTimeCategory.ProjectNonBillable, 16m),
                new HrTimesheetEntry(
                    "T8", "E1", Jan(14), null,
                    HrTimeCategory.Internal, 24m),
                new HrTimesheetEntry(
                    "T9", "E1", Jan(15), null,
                    HrTimeCategory.Internal, 16m),
                new HrTimesheetEntry(
                    "T10", "E3", Jan(5), null,
                    HrTimeCategory.Internal, 24m),
                new HrTimesheetEntry(
                    "T11", "E3", Jan(6), null,
                    HrTimeCategory.Internal, 24m),
                new HrTimesheetEntry(
                    "T12", "E3", Jan(7), null,
                    HrTimeCategory.Internal, 24m),
                new HrTimesheetEntry(
                    "T13", "E3", Jan(8), null,
                    HrTimeCategory.Internal, 24m),
                new HrTimesheetEntry(
                    "T14", "E3", Jan(9), null,
                    HrTimeCategory.Internal, 4m)
            };

            var result = TimesheetProjectCostGl.BuildPeriodEntry(
                Chart, "SH-TS-2026-01", Jan(31), "2026-01",
                "المكتب", capacities, entries, Jan(1), Jan(31));

            Assert.NotNull(result.Entry);
            Assert.True(result.Entry!.IsBalanced);
            Assert.Equal(8850m, result.ProjectLaborCost);
            Assert.Equal(5950m, result.NoProjectCost);
            Assert.Equal(
                "E2", Assert.Single(result.UnallocatedEmployeeIds));
            Assert.Equal(8850m, DebitOf(result.Entry, "5108"));
            Assert.Equal(8850m, CreditOf(result.Entry, "5101"));

            // بلا استحقاق رواتب مرحّل: إعادة التصنيف مرفوضة
            // بالفحص؛ وبعده: مقبولة وتكلفة المشروع في GL.
            Assert.NotEmpty(
                TimesheetProjectCostGl.ValidateAgainstPayroll(
                    Array.Empty<GlJournalEntry>(), result.Entry));
            var accrual = HrGlShadow.PayrollAccrualEntry(
                Chart, "SH-PAY-2026-01", Jan(31), "2026-01",
                "المكتب", JanuaryPayslips());
            var ledger = PostAll(accrual);
            Assert.Empty(
                TimesheetProjectCostGl.ValidateAgainstPayroll(
                    ledger.Entries, result.Entry));
            Assert.True(ledger.TryPost(
                result.Entry, out _, out var errors),
                string.Join("؛ ", errors));

            var costs = TimesheetProjectCostGl.ProjectCosts(
                ledger.Entries);
            Assert.Equal(5900m,
                costs.Single(c => c.ProjectId == "A").TotalCost);
            Assert.Equal(2950m,
                costs.Single(c => c.ProjectId == "B").TotalCost);
            // إجمالي المصروف لم يتغير بإعادة التصنيف.
            Assert.Equal(17800m,
                ledger.SignedBalance("5101")
                + ledger.SignedBalance("5108"));

            // قائمة الدخل: عمالة المشروعات تكلفة مشروع،
            // والباقي في الرواتب مصروف تشغيلي.
            var package = GlStatementAdapter.BuildPackageFromGl(
                Chart, ledger.Entries,
                new StatementPeriod(
                    new DateTime(2026, 1, 1),
                    new DateTime(2026, 1, 31)));
            Assert.Equal(8850m, package.IncomeStatement.TotalProjectCost);
            Assert.Equal(
                8950m, package.IncomeStatement.TotalOperatingExpense);
            Assert.Equal(8850m, package.ProjectGross.TotalProjectCost);
        }

        [Fact]
        public void TimesheetCost_NoProjectHours_NoEntryButDeclared()
        {
            var capacities = new[]
            {
                new EngineerCapacity("E3", "مهندس", 160m, 3000m)
            };
            var entries = new[]
            {
                new HrTimesheetEntry(
                    "T1", "E3", Jan(5), null,
                    HrTimeCategory.Internal, 8m)
            };
            var result = TimesheetProjectCostGl.BuildPeriodEntry(
                Chart, "SH-TS-NONE", Jan(31), "2026-01",
                "المكتب", capacities, entries, Jan(1), Jan(31));
            Assert.Null(result.Entry);
            Assert.Equal(0m, result.ProjectLaborCost);
            Assert.Equal(3000m, result.NoProjectCost);
            Assert.Empty(result.UnallocatedEmployeeIds);
        }
    }
}
