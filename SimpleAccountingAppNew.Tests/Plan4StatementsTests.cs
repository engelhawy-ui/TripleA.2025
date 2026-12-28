using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Statements;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مسار 10/20: ميزان مراجعة وقوائم (دخل، مركز مالي،
    /// مجمل مشروع) وتحقق توازن، من قيود DTO فقط. أرقام السيناريو
    /// محسوبة يدويًا في التعليقات. بلا قاعدة بيانات ولا بيانات حقيقية.
    /// </summary>
    public class Plan4StatementsTests
    {
        private static readonly DateTime Jan31 = new(2026, 1, 31);
        private static readonly StatementPeriod January =
            new(new DateTime(2026, 1, 1), Jan31);

        private static StatementLineDto Dr(
            string code, string name, StatementAccountCategory category,
            decimal amount, string? projectId = null,
            string? projectName = null) =>
            StatementLineDto.DebitLine(
                code, name, category, amount, projectId, projectName);

        private static StatementLineDto Cr(
            string code, string name, StatementAccountCategory category,
            decimal amount, string? projectId = null,
            string? projectName = null) =>
            StatementLineDto.CreditLine(
                code, name, category, amount, projectId, projectName);

        private static StatementEntryDto Entry(
            string id, int day, params StatementLineDto[] lines) =>
            new(id, new DateTime(2026, 1, day), lines);

        /// <summary>
        /// سيناريو يناير: إيرادات 72,000 (مشروع أ 50,000 + مشروع ب
        /// 20,000 + غير مخصص 2,000)، تكاليف مشروعات 55,500
        /// (30,000 + 25,000 + 500 غير مخصص) فالمجمل 16,500،
        /// مصروفات تشغيلية 6,000 (إيجار 5,000 + إهلاك 1,000)
        /// فالصافي 10,500. الخزينة 86,500، العملاء 50,000،
        /// مجمع الإهلاك −1,000 فالأصول 135,500 = موردون 25,000
        /// + رأس مال 100,000 + نتيجة 10,500.
        /// </summary>
        private static List<StatementEntryDto> Scenario() => new()
        {
            Entry("E1", 1,
                Dr("1101", "الخزينة", StatementAccountCategory.Asset, 100_000m),
                Cr("3101", "رأس المال", StatementAccountCategory.Equity, 100_000m)),
            Entry("E2", 10,
                Dr("1103", "العملاء", StatementAccountCategory.Asset, 50_000m),
                Cr("4101", "إيرادات أتعاب", StatementAccountCategory.Revenue,
                    50_000m, "P-1", "مشروع أ")),
            Entry("E3", 12,
                Dr("6101", "تكلفة مشروع مباشرة",
                    StatementAccountCategory.ProjectCost, 30_000m, "P-1", "مشروع أ"),
                Cr("1101", "الخزينة", StatementAccountCategory.Asset, 30_000m)),
            Entry("E4", 15,
                Dr("1101", "الخزينة", StatementAccountCategory.Asset, 20_000m),
                Cr("4102", "إيرادات إشراف", StatementAccountCategory.Revenue,
                    20_000m, "P-2", "مشروع ب")),
            Entry("E5", 16,
                Dr("6102", "تكلفة مشروع مباشرة",
                    StatementAccountCategory.ProjectCost, 25_000m, "P-2", "مشروع ب"),
                Cr("2101", "الموردون", StatementAccountCategory.Liability, 25_000m)),
            Entry("E6", 20,
                Dr("7101", "إيجار المكتب",
                    StatementAccountCategory.OperatingExpense, 5_000m),
                Cr("1101", "الخزينة", StatementAccountCategory.Asset, 5_000m)),
            Entry("E7", 21,
                Dr("1101", "الخزينة", StatementAccountCategory.Asset, 2_000m),
                Cr("4103", "إيرادات أخرى", StatementAccountCategory.Revenue, 2_000m)),
            Entry("E8", 22,
                Dr("6103", "تكلفة مشروع مباشرة",
                    StatementAccountCategory.ProjectCost, 500m),
                Cr("1101", "الخزينة", StatementAccountCategory.Asset, 500m)),
            Entry("E9", 31,
                Dr("7102", "مصروف الإهلاك",
                    StatementAccountCategory.OperatingExpense, 1_000m),
                Cr("1202", "مجمع الإهلاك", StatementAccountCategory.Asset, 1_000m)),
            // مسودة غير متوازنة — تُستبعد وتُعدّ فقط
            new StatementEntryDto("E10", new DateTime(2026, 1, 25),
                new[]
                {
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 999m),
                    Cr("4101", "إيرادات أتعاب",
                        StatementAccountCategory.Revenue, 1m),
                },
                StatementEntryStatus.Draft),
            // قيد فبراير — خارج فترة يناير
            new StatementEntryDto("E11", new DateTime(2026, 2, 1),
                new[]
                {
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 7_000m),
                    Cr("4101", "إيرادات أتعاب",
                        StatementAccountCategory.Revenue, 7_000m, "P-1", "مشروع أ"),
                }),
        };

        // ---------- ميزان المراجعة ----------

        [Fact]
        public void TrialBalance_Balances_ExcludingDraftAndLaterEntries()
        {
            var trial = StatementBuilder.BuildTrialBalance(Scenario(), Jan31);

            Assert.True(trial.IsBalanced);
            Assert.Equal(198_000m, trial.TotalDebitBalances);
            Assert.Equal(198_000m, trial.TotalCreditBalances);
            Assert.Equal(233_500m, trial.TotalDebitMovement);
            Assert.Equal(233_500m, trial.TotalCreditMovement);
            Assert.Equal(13, trial.Rows.Count);
            Assert.Equal(9, trial.Verification.CheckedEntryCount);
            Assert.Equal(1, trial.Verification.ExcludedDraftCount);
            Assert.True(trial.Verification.IsValid);

            var cash = trial.Rows.Single(r => r.AccountCode == "1101");
            Assert.Equal(86_500m, cash.DebitBalance);
            Assert.Equal(0m, cash.CreditBalance);

            // الحساب المقابل يظهر في عمود الدائن كما هو
            var depreciation = trial.Rows.Single(r => r.AccountCode == "1202");
            Assert.Equal(1_000m, depreciation.CreditBalance);
            Assert.Equal(0m, depreciation.DebitBalance);
        }

        [Fact]
        public void TrialBalance_ZeroNetAccountWithMovement_StillShown()
        {
            var entries = new[]
            {
                Entry("Z1", 2,
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 500m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 500m)),
                Entry("Z2", 3,
                    Dr("3101", "رأس المال", StatementAccountCategory.Equity, 500m),
                    Cr("1101", "الخزينة", StatementAccountCategory.Asset, 500m)),
            };

            var trial = StatementBuilder.BuildTrialBalance(entries, Jan31);

            Assert.Equal(2, trial.Rows.Count);
            Assert.All(trial.Rows, r =>
            {
                Assert.Equal(0m, r.DebitBalance);
                Assert.Equal(0m, r.CreditBalance);
                Assert.Equal(500m, r.DebitMovement);
                Assert.Equal(500m, r.CreditMovement);
            });
            Assert.True(trial.IsBalanced);
        }

        // ---------- قائمة الدخل ----------

        [Fact]
        public void IncomeStatement_GrossThenOperatingThenNet()
        {
            var income = StatementBuilder.BuildIncomeStatement(
                Scenario(), January);

            Assert.Equal(72_000m, income.TotalRevenue);
            Assert.Equal(55_500m, income.TotalProjectCost);
            Assert.Equal(16_500m, income.GrossProfit);
            Assert.Equal(6_000m, income.TotalOperatingExpense);
            Assert.Equal(10_500m, income.NetProfit);
            Assert.True(income.IsProfit);
            Assert.Equal(3, income.RevenueLines.Count);
            Assert.Equal(3, income.ProjectCostLines.Count);
            Assert.Equal(2, income.OperatingExpenseLines.Count);
            Assert.True(income.Verification.IsValid);
        }

        [Fact]
        public void IncomeStatement_PeriodFilter_FebruarySeparate()
        {
            var february = new StatementPeriod(
                new DateTime(2026, 2, 1), new DateTime(2026, 2, 28));
            var income = StatementBuilder.BuildIncomeStatement(
                Scenario(), february);

            Assert.Equal(7_000m, income.TotalRevenue);
            Assert.Equal(7_000m, income.GrossProfit);
            Assert.Equal(7_000m, income.NetProfit);
            Assert.Equal(1, income.Verification.CheckedEntryCount);
        }

        [Fact]
        public void IncomeStatement_ContraRevenue_ShowsNegative()
        {
            var entries = new[]
            {
                Entry("R1", 5,
                    Dr("4101", "إيرادات أتعاب",
                        StatementAccountCategory.Revenue, 2_000m, "P-1", "مشروع أ"),
                    Cr("1103", "العملاء", StatementAccountCategory.Asset, 2_000m)),
            };

            var income = StatementBuilder.BuildIncomeStatement(entries, January);

            Assert.Equal(-2_000m, income.TotalRevenue);
            Assert.Equal(-2_000m, income.GrossProfit);
            Assert.Null(income.GrossMarginRatio);
            Assert.False(income.IsProfit);
        }

        // ---------- المركز المالي ----------

        [Fact]
        public void FinancialPosition_BalancesWithUnclosedResult()
        {
            var position = StatementBuilder.BuildFinancialPosition(
                Scenario(), Jan31);

            Assert.Equal(135_500m, position.TotalAssets);
            Assert.Equal(25_000m, position.TotalLiabilities);
            Assert.Equal(100_000m, position.TotalEquity);
            Assert.Equal(10_500m, position.UnclosedPeriodResult);
            Assert.Equal(135_500m, position.TotalLiabilitiesEquityAndResult);
            Assert.Equal(0m, position.Difference);
            Assert.True(position.IsBalanced);

            // مجمع الإهلاك يخصم من الأصول بإشارته
            var contra = position.AssetLines.Single(l => l.AccountCode == "1202");
            Assert.Equal(-1_000m, contra.Amount);
        }

        [Fact]
        public void ClosingEntry_MovesResultToEquity_IncomeUnaffected()
        {
            var entries = Scenario();
            entries.Add(new StatementEntryDto(
                "C1", Jan31,
                new[]
                {
                    Dr("4101", "إيرادات أتعاب",
                        StatementAccountCategory.Revenue, 50_000m),
                    Dr("4102", "إيرادات إشراف",
                        StatementAccountCategory.Revenue, 20_000m),
                    Dr("4103", "إيرادات أخرى",
                        StatementAccountCategory.Revenue, 2_000m),
                    Cr("6101", "تكلفة مشروع مباشرة",
                        StatementAccountCategory.ProjectCost, 30_000m),
                    Cr("6102", "تكلفة مشروع مباشرة",
                        StatementAccountCategory.ProjectCost, 25_000m),
                    Cr("6103", "تكلفة مشروع مباشرة",
                        StatementAccountCategory.ProjectCost, 500m),
                    Cr("7101", "إيجار المكتب",
                        StatementAccountCategory.OperatingExpense, 5_000m),
                    Cr("7102", "مصروف الإهلاك",
                        StatementAccountCategory.OperatingExpense, 1_000m),
                    Cr("3102", "أرباح مرحّلة",
                        StatementAccountCategory.Equity, 10_500m),
                },
                IsClosing: true));

            var position = StatementBuilder.BuildFinancialPosition(
                entries, Jan31);
            Assert.Equal(0m, position.UnclosedPeriodResult);
            Assert.Equal(110_500m, position.TotalEquity);
            Assert.True(position.IsBalanced);

            // قائمة الدخل لا يُصفّرها قيد الإقفال
            var income = StatementBuilder.BuildIncomeStatement(
                entries, January);
            Assert.Equal(72_000m, income.TotalRevenue);
            Assert.Equal(10_500m, income.NetProfit);
            Assert.Equal(1, income.Verification.ExcludedClosingCount);

            // الميزان بعد الإقفال: أرصدة الدخل صفرية الحركة ظاهرة
            var trial = StatementBuilder.BuildTrialBalance(entries, Jan31);
            Assert.Equal(136_500m, trial.TotalDebitBalances);
            Assert.Equal(136_500m, trial.TotalCreditBalances);
            Assert.True(trial.IsBalanced);
        }

        // ---------- مجمل المشروعات ----------

        [Fact]
        public void ProjectGross_PerProject_UnallocatedExplicit()
        {
            var gross = StatementBuilder.BuildProjectGross(
                Scenario(), January);

            Assert.Equal(2, gross.Projects.Count);

            var a = gross.Projects.Single(p => p.ProjectId == "P-1");
            Assert.Equal("مشروع أ", a.ProjectName);
            Assert.Equal(50_000m, a.Revenue);
            Assert.Equal(30_000m, a.ProjectCost);
            Assert.Equal(20_000m, a.GrossProfit);
            Assert.Equal(0.4m, a.GrossMarginRatio);
            Assert.Equal(2, a.Lines.Count);

            var b = gross.Projects.Single(p => p.ProjectId == "P-2");
            Assert.Equal(-5_000m, b.GrossProfit);
            Assert.Equal(-0.25m, b.GrossMarginRatio);

            Assert.Equal(2_000m, gross.UnallocatedRevenue);
            Assert.Equal(500m, gross.UnallocatedProjectCost);
            Assert.Equal(1_500m, gross.UnallocatedGrossProfit);

            // الإجمالي يطابق مجمل قائمة الدخل
            Assert.Equal(72_000m, gross.TotalRevenue);
            Assert.Equal(55_500m, gross.TotalProjectCost);
            Assert.Equal(16_500m, gross.TotalGrossProfit);
        }

        [Fact]
        public void ProjectGross_CostOnlyProject_NullMargin()
        {
            var entries = new[]
            {
                Entry("K1", 6,
                    Dr("6101", "تكلفة مشروع مباشرة",
                        StatementAccountCategory.ProjectCost, 300m, "P-9"),
                    Cr("1101", "الخزينة", StatementAccountCategory.Asset, 300m)),
            };

            var gross = StatementBuilder.BuildProjectGross(entries, January);
            var project = Assert.Single(gross.Projects);

            Assert.Equal(0m, project.Revenue);
            Assert.Equal(-300m, project.GrossProfit);
            Assert.Null(project.GrossMarginRatio);
            Assert.Null(project.ProjectName);
            Assert.Equal(0m, gross.UnallocatedProjectCost);
        }

        // ---------- التحقق من التوازن ----------

        [Fact]
        public void Verify_UnbalancedEntry_DifferenceShownNotHidden()
        {
            var entries = new[]
            {
                Entry("U1", 3,
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 1_000m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 900m)),
            };

            var verification = StatementBalanceVerifier.VerifyBalance(entries);

            Assert.False(verification.IsBalanced);
            Assert.False(verification.IsValid);
            Assert.Equal(100m, verification.Difference);
            var unbalanced = Assert.Single(verification.UnbalancedEntries);
            Assert.Equal("U1", unbalanced.EntryId);
            Assert.Equal(100m, unbalanced.Difference);
            Assert.Contains(verification.Issues,
                i => i.Kind == StatementIssueKind.UnbalancedEntry);

            // القوائم تُبنى بفرقها ظاهرًا ولا تُقدَّم كمتوازنة
            var trial = StatementBuilder.BuildTrialBalance(entries, Jan31);
            Assert.False(trial.IsBalanced);
            Assert.Equal(100m, trial.Difference);
            var position = StatementBuilder.BuildFinancialPosition(
                entries, Jan31);
            Assert.False(position.IsBalanced);
            Assert.Equal(100m, position.Difference);
        }

        [Fact]
        public void Verify_OffsettingUnbalancedEntries_StillNotBalanced()
        {
            var entries = new[]
            {
                Entry("U1", 3,
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 1_000m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 900m)),
                Entry("U2", 4,
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 900m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 1_000m)),
            };

            var verification = StatementBalanceVerifier.VerifyBalance(entries);

            Assert.Equal(0m, verification.Difference);
            Assert.Equal(2, verification.UnbalancedEntries.Count);
            Assert.False(verification.IsBalanced);
        }

        [Fact]
        public void Verify_InvalidLines_AllFlaggedNoRounding()
        {
            var entries = new[]
            {
                Entry("V1", 3,
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 100.001m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 100.001m)),
                new StatementEntryDto("V2", new DateTime(2026, 1, 4),
                    new[]
                    {
                        new StatementLineDto("1101", "الخزينة",
                            StatementAccountCategory.Asset, 10m, 10m),
                        new StatementLineDto("3101", "رأس المال",
                            StatementAccountCategory.Equity, 0m, 0m),
                        new StatementLineDto("4101", "إيرادات أتعاب",
                            StatementAccountCategory.Revenue, -5m, 0m),
                    }),
            };

            var verification = StatementBalanceVerifier.VerifyBalance(entries);
            var kinds = verification.Issues.Select(i => i.Kind).ToList();

            Assert.Contains(StatementIssueKind.TooManyDecimals, kinds);
            Assert.Contains(StatementIssueKind.BothSidesAmount, kinds);
            Assert.Contains(StatementIssueKind.ZeroAmount, kinds);
            Assert.Contains(StatementIssueKind.NegativeAmount, kinds);
            Assert.False(verification.IsValid);
        }

        [Fact]
        public void Verify_DuplicateIdAndAccountConflict_Flagged()
        {
            var entries = new[]
            {
                Entry("D1", 3,
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 100m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 100m)),
                Entry("D1", 4,
                    Dr("1101", "الخزينة", StatementAccountCategory.Liability, 50m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 50m)),
            };

            var verification = StatementBalanceVerifier.VerifyBalance(entries);
            var kinds = verification.Issues.Select(i => i.Kind).ToList();

            Assert.Contains(StatementIssueKind.DuplicateEntryId, kinds);
            Assert.Contains(
                StatementIssueKind.AccountDefinitionConflict, kinds);
            Assert.False(verification.IsValid);
        }

        [Fact]
        public void Verify_NullEntryAndLine_ReportedNotThrown()
        {
            var entries = new List<StatementEntryDto>
            {
                null!,
                new StatementEntryDto("N1", new DateTime(2026, 1, 5),
                    new StatementLineDto[]
                    {
                        Dr("1101", "الخزينة",
                            StatementAccountCategory.Asset, 100m),
                        null!,
                        Cr("3101", "رأس المال",
                            StatementAccountCategory.Equity, 100m),
                    }),
            };

            var verification = StatementBalanceVerifier.VerifyBalance(entries);
            var kinds = verification.Issues.Select(i => i.Kind).ToList();

            Assert.Contains(StatementIssueKind.NullEntry, kinds);
            Assert.Contains(StatementIssueKind.NullLine, kinds);
            Assert.False(verification.IsValid);
        }

        [Fact]
        public void ReversedEntry_CountsWithItsReversal()
        {
            var entries = new[]
            {
                Entry("X1", 3,
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 100m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 100m)),
                new StatementEntryDto("X2", new DateTime(2026, 1, 4),
                    new[]
                    {
                        Dr("3101", "رأس المال",
                            StatementAccountCategory.Equity, 100m),
                        Cr("1101", "الخزينة",
                            StatementAccountCategory.Asset, 100m),
                    },
                    StatementEntryStatus.Reversed),
            };

            var verification = StatementBalanceVerifier.VerifyBalance(entries);

            Assert.Equal(2, verification.CheckedEntryCount);
            Assert.Equal(0, verification.ExcludedDraftCount);
            Assert.True(verification.IsValid);
        }

        // ---------- الحزمة وحالات حدّية ----------

        [Fact]
        public void Package_AllStatementsReconcile()
        {
            var package = StatementBuilder.BuildPackage(Scenario(), January);

            Assert.True(package.Verification.IsValid);
            Assert.Equal(4, package.Reconciliation.Count);
            Assert.All(package.Reconciliation,
                check => Assert.True(check.IsPassed, check.NameAr));
            Assert.True(package.IsReconciled);
            Assert.Equal(package.IncomeStatement.GrossProfit,
                package.ProjectGross.TotalGrossProfit);
        }

        [Fact]
        public void Package_UnbalancedEntries_NotReconciled()
        {
            var entries = new[]
            {
                Entry("U1", 3,
                    Dr("1101", "الخزينة", StatementAccountCategory.Asset, 1_000m),
                    Cr("3101", "رأس المال", StatementAccountCategory.Equity, 900m)),
            };

            var package = StatementBuilder.BuildPackage(entries, January);

            Assert.False(package.IsReconciled);
            Assert.Contains(package.Reconciliation, c => !c.IsPassed);
        }

        [Fact]
        public void EmptyEntries_ZeroStatementsBalanced()
        {
            var package = StatementBuilder.BuildPackage(
                Array.Empty<StatementEntryDto>(), January);

            Assert.Empty(package.TrialBalance.Rows);
            Assert.Equal(0m, package.IncomeStatement.NetProfit);
            Assert.Null(package.IncomeStatement.GrossMarginRatio);
            Assert.Equal(0m, package.FinancialPosition.TotalAssets);
            Assert.Empty(package.ProjectGross.Projects);
            Assert.True(package.IsReconciled);
        }

        [Fact]
        public void InvalidInputs_Throw()
        {
            Assert.Throws<ArgumentException>(() =>
                new StatementPeriod(Jan31, new DateTime(2026, 1, 1)));
            Assert.Throws<ArgumentNullException>(() =>
                StatementBuilder.BuildTrialBalance(null!, Jan31));
            Assert.Throws<ArgumentNullException>(() =>
                StatementBalanceVerifier.VerifyBalance(null!));
            Assert.Throws<ArgumentNullException>(() =>
                StatementBuilder.BuildIncomeStatement(Scenario(), null!));
        }
    }
}
