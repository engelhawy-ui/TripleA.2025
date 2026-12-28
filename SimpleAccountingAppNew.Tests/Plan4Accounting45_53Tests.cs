using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Statements;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 45-53: تحويل مال آمن بتقرير فروق،
    /// نظافة نموذج، قواعد مؤرخة لكل مستند، دفتر ظلي
    /// وإقفال 3 شهور وهمية بفروق صفر، قوائم من GL، قطع
    /// افتتاحي، تفعيل رسمي بحراس، عملات وضرائب قيدًا.
    /// كل البيانات وهمية؛ لا بناء/تشغيل في مهمة الكتابة.
    /// </summary>
    public class Plan4Accounting45_53Tests
    {
        private static readonly DateOnly Jan1 = new(2026, 1, 1);
        private static GlChartOfAccounts Chart =>
            GlChartOfAccounts.DefaultProposedChart();
        private static readonly GlDimensions ClientProject =
            new(ProjectRef: "P-TEST", ClientRef: "C-TEST");
        private static readonly GlDimensions SupplierProject =
            new(ProjectRef: "P-TEST", SupplierRef: "S-TEST");
        private static readonly GlDimensions EmployeeOffice =
            new(EmployeeRef: "EMP-1", CostCenterRef: "المكتب");
        private static readonly GlDimensions AssociationFund =
            new(AssociationRef: "A-TEST", FundRef: "تشغيل");

        // ---------- 45: تحويل المال ----------

        [Fact]
        public void MoneyConversion_CleanValues_NoChange()
        {
            var report = MoneyConversionAudit.AnalyzeDecimals(
                "Transactions", "Amount", 2,
                new decimal?[] { 100.10m, 200.20m, null });
            Assert.Equal(
                MoneyConversionVerdict.CleanNoChange, report.Verdict);
            Assert.Equal(0m, report.Delta);
            Assert.Equal(1, report.RowsNull);
        }

        [Fact]
        public void MoneyConversion_SubScaleFractions_Explainable()
        {
            // كسور تمثيل REAL نموذجية دون القرش.
            var report = MoneyConversionAudit.AnalyzeDecimals(
                "TreasuryTransactions", "Amount", 2,
                new decimal?[] { 100.004m, 200.006m });
            Assert.Equal(2, report.SubScaleRows);
            Assert.Equal(
                MoneyConversionVerdict.ExplainableNeedsApproval,
                report.Verdict);
            Assert.True(Math.Abs(report.Delta)
                <= report.ExplainableBound);
        }

        [Fact]
        public void MoneyConversion_DoublePercent_AndNanRejected()
        {
            var ok = MoneyConversionAudit.AnalyzeDoubles(
                "ContractPayments", "OfficeFeePercentage", 4,
                new double?[] { 4.5, 2.25 });
            Assert.Equal(
                MoneyConversionVerdict.CleanNoChange, ok.Verdict);

            var bad = MoneyConversionAudit.AnalyzeDoubles(
                "ContractPayments", "OfficeFeePercentage", 4,
                new double?[] { double.NaN });
            Assert.Equal(
                MoneyConversionVerdict.Invalid, bad.Verdict);
        }

        [Fact]
        public void MoneyConversion_GatesBlockUntilComplete()
        {
            var report = MoneyConversionAudit.AnalyzeDecimals(
                "Transactions", "Amount", 2,
                new decimal?[] { 10.00m });
            var incomplete = new MoneyConversionGates(
                true, true, true, true, false, false, false);
            var (allowed, reasons) =
                MoneyConversionAudit.ConversionDecision(
                    new[] { report }, incomplete);
            Assert.False(allowed);
            Assert.Equal(3, reasons.Count);

            var complete = new MoneyConversionGates(
                true, true, true, true, true, true, true);
            Assert.True(MoneyConversionAudit.ConversionDecision(
                new[] { report }, complete).Allowed);
        }

        // ---------- 46: تواريخ وVersion وقيود ----------

        [Fact]
        public void ModelHygiene_ClassifiesDatesAndUniqueGaps()
        {
            var summary = ModelHygieneAudit.Summarize(new[]
            {
                new ModelPropertyDescriptor(
                    "T", "EntryDate", "DateOnly"),
                new ModelPropertyDescriptor(
                    "T", "CreatedAtUtc", "DateTime"),
                new ModelPropertyDescriptor(
                    "T", "DueDate", "DateTime"),
                new ModelPropertyDescriptor(
                    "T", "ContractEndDate", "string"),
                new ModelPropertyDescriptor(
                    "Clients", "ClientCode", "string"),
                new ModelPropertyDescriptor(
                    "Plan4GlJournalEntries", "EntryNumber",
                    "string", HasUniqueIndex: true),
                new ModelPropertyDescriptor(
                    "Plan4GlJournalEntries", "RowVersion",
                    "long", IsConcurrencyToken: true),
                // دعوة أولى/ثانية تتكرر مشروعًا: ليست فجوة.
                new ModelPropertyDescriptor(
                    "Plan4OwnersMeetings", "CallNumber", "int"),
                new ModelPropertyDescriptor(
                    "Plan4OwnersResolutions", "ResolutionNumber",
                    "int"),
            });
            Assert.Equal(1, summary.CalendarDates);
            Assert.Equal(1, summary.InstantsUtc);
            Assert.Equal(1, summary.AmbiguousDateTimes);
            Assert.Equal(1, summary.TextDates);
            Assert.Contains("Clients.ClientCode",
                summary.UniqueGapCandidates);
            Assert.DoesNotContain(
                "Plan4OwnersMeetings.CallNumber",
                summary.UniqueGapCandidates);
            Assert.Contains(
                "Plan4OwnersResolutions.ResolutionNumber",
                summary.UniqueGapCandidates);
            Assert.False(summary.IsClean);
        }

        [Fact]
        public void ModelHygiene_VersionGuardAndCairoDate()
        {
            Assert.True(ModelHygieneAudit.TryNextVersion(
                3, 3, out long next, out _));
            Assert.Equal(4, next);
            Assert.False(ModelHygieneAudit.TryNextVersion(
                4, 3, out _, out string? error));
            Assert.Contains("تعارض تزامن", error);

            // 22:30 UTC شتاءً = 00:30 اليوم التالي بالقاهرة.
            Assert.Equal(new DateOnly(2026, 1, 2),
                ModelHygieneAudit.CairoDateOf(
                    new DateTime(2026, 1, 1, 22, 30, 0,
                        DateTimeKind.Utc)));
        }

        // ---------- 47: قواعد مؤرخة لكل مستند ----------

        [Fact]
        public void ExtendedRules_PassThroughCustodyPayrollPartnersUnion()
        {
            var rules = ExtendedShadowPostingRules
                .DefaultProposed(Jan1);
            var docs = new[]
            {
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PassThroughReceipt,
                    "PT-1", Jan1, 2000m,
                    Dimensions: ClientProject),
                new ExtendedShadowDocument(
                    ExtendedShadowKind.CustodyIssue,
                    "CU-1", Jan1, 1000m,
                    Dimensions: EmployeeOffice),
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PayrollAccrual,
                    "PAY-1", Jan1, 5000m,
                    Dimensions: EmployeeOffice,
                    PayrollNet: 4500m, PayrollDeductions: 500m),
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PartnerDrawings,
                    "PD-1", Jan1, 800m,
                    Dimensions: new GlDimensions(
                        PartnerRef: "شريك-1")),
                new ExtendedShadowDocument(
                    ExtendedShadowKind.OwnersManagementFee,
                    "OMF-1", Jan1, 200m,
                    Dimensions: AssociationFund),
            };
            var (entries, errors) = rules.ConvertBatch(docs);
            Assert.Empty(errors);
            Assert.Equal(5, entries.Count);
            Assert.All(entries, e => Assert.True(e.IsBalanced));
            Assert.Contains(entries, e => e.Lines.Any(
                l => l.AccountCode == "2106" && l.Credit == 2000m));
            Assert.Contains(entries, e => e.Lines.Any(
                l => l.AccountCode == "4105" && l.Credit == 200m));
        }

        [Fact]
        public void ExtendedRules_DatedVersionsAndDuplicateRejected()
        {
            var rules = ExtendedShadowPostingRules.Create(Chart, new[]
            {
                new ExtendedShadowRule(
                    ExtendedShadowKind.PassThroughReceipt,
                    Jan1, "1101", "2106", new DateOnly(2026, 7, 1)),
                new ExtendedShadowRule(
                    ExtendedShadowKind.PassThroughReceipt,
                    new DateOnly(2026, 7, 1), "1102", "2106"),
            });
            var before = rules.Convert(new ExtendedShadowDocument(
                ExtendedShadowKind.PassThroughReceipt, "PT-A",
                new DateOnly(2026, 6, 30), 100m,
                Dimensions: ClientProject));
            var after = rules.Convert(new ExtendedShadowDocument(
                ExtendedShadowKind.PassThroughReceipt, "PT-B",
                new DateOnly(2026, 7, 1), 100m,
                Dimensions: ClientProject));
            Assert.True(before.Success);
            Assert.True(after.Success);
            Assert.Contains(before.Entry!.Lines,
                l => l.AccountCode == "1101" && l.Debit == 100m);
            Assert.Contains(after.Entry!.Lines,
                l => l.AccountCode == "1102" && l.Debit == 100m);

            var doc = new ExtendedShadowDocument(
                ExtendedShadowKind.PassThroughReceipt, "PT-A",
                Jan1, 100m, Dimensions: ClientProject);
            var (entries, errors) =
                rules.ConvertBatch(new[] { doc, doc });
            Assert.Single(entries);
            Assert.Single(errors);

            Assert.Throws<InvalidOperationException>(() =>
                ExtendedShadowPostingRules.Create(Chart, new[]
                {
                    new ExtendedShadowRule(
                        ExtendedShadowKind.CustodyIssue,
                        Jan1, "1104", "1101"),
                    new ExtendedShadowRule(
                        ExtendedShadowKind.CustodyIssue,
                        new DateOnly(2026, 2, 1), "1104", "1102"),
                }));
        }

        [Fact]
        public void ExtendedRules_PayrollImbalanceRejected()
        {
            var rules = ExtendedShadowPostingRules
                .DefaultProposed(Jan1);
            var result = rules.Convert(new ExtendedShadowDocument(
                ExtendedShadowKind.PayrollAccrual, "PAY-X",
                Jan1, 5000m, Dimensions: EmployeeOffice,
                PayrollNet: 4000m, PayrollDeductions: 500m));
            Assert.False(result.Success);
        }

        // ---------- 48/49/50: ظلي وإقفال وقوائم ----------

        private static ShadowLedgerRunner ThreeMonthRunner(
            out List<GlJournalEntry> january)
        {
            var chart = Chart;
            Assert.True(ShadowPostingBridge.TryCreate(
                chart, ShadowPostingBridge.DefaultRules(Jan1),
                out var bridge, out var bridgeErrors),
                string.Join("؛ ", bridgeErrors));
            var extended = ExtendedShadowPostingRules
                .DefaultProposed(Jan1);
            var runner = new ShadowLedgerRunner(chart);

            GlJournalEntry Bridge(ShadowOperationalMovement m)
            {
                Assert.True(bridge!.TryConvert(
                    m, out var entry, out var errors),
                    string.Join("؛ ", errors));
                return entry!;
            }
            GlJournalEntry Ext(ExtendedShadowDocument d)
            {
                var result = extended.Convert(d);
                Assert.True(result.Success,
                    string.Join("؛ ", result.Errors));
                return result.Entry!;
            }

            january = new List<GlJournalEntry>
            {
                Bridge(new ShadowOperationalMovement(
                    "FEE-1", new DateOnly(2026, 1, 5),
                    ShadowMovementKind.ClientFeeAccrual, 10000m,
                    ClientRef: "C-TEST", ProjectRef: "P-TEST")),
                Bridge(new ShadowOperationalMovement(
                    "REC-1", new DateOnly(2026, 1, 10),
                    ShadowMovementKind.ClientReceipt, 6000m,
                    ClientRef: "C-TEST", ProjectRef: "P-TEST")),
                Bridge(new ShadowOperationalMovement(
                    "SUP-1", new DateOnly(2026, 1, 12),
                    ShadowMovementKind.SupplierInvoice, 3000m,
                    SupplierRef: "S-TEST", ProjectRef: "P-TEST")),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.PassThroughReceipt, "PT-1",
                    new DateOnly(2026, 1, 15), 2000m,
                    Dimensions: ClientProject)),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.CustodyIssue, "CU-1",
                    new DateOnly(2026, 1, 16), 1000m,
                    Dimensions: EmployeeOffice)),
            };
            Assert.True(runner.Ingest(january).IsClean);

            var february = new[]
            {
                Bridge(new ShadowOperationalMovement(
                    "SUPPAY-1", new DateOnly(2026, 2, 3),
                    ShadowMovementKind.SupplierPayment, 3000m,
                    SupplierRef: "S-TEST", ProjectRef: "P-TEST")),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.PassThroughPayment, "PT-2",
                    new DateOnly(2026, 2, 5), 2000m,
                    Dimensions: ClientProject)),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.CustodySettlement, "CU-2",
                    new DateOnly(2026, 2, 8), 700m,
                    Dimensions: EmployeeOffice)),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.CustodyReturn, "CU-3",
                    new DateOnly(2026, 2, 9), 300m,
                    Dimensions: EmployeeOffice)),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.PayrollAccrual, "PAY-1",
                    new DateOnly(2026, 2, 28), 5000m,
                    Dimensions: EmployeeOffice,
                    PayrollNet: 4500m, PayrollDeductions: 500m)),
            };
            Assert.True(runner.Ingest(february).IsClean);

            var march = new[]
            {
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.PartnerContribution, "PC-1",
                    new DateOnly(2026, 3, 2), 10000m,
                    Dimensions: new GlDimensions(
                        PartnerRef: "شريك-1"))),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.PayrollPayment, "PAY-2",
                    new DateOnly(2026, 3, 5), 4500m,
                    Dimensions: EmployeeOffice)),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.OwnersUnionCharge, "OU-1",
                    new DateOnly(2026, 3, 10), 1200m,
                    Dimensions: AssociationFund)),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.OwnersUnionReceipt, "OU-2",
                    new DateOnly(2026, 3, 15), 1200m,
                    Dimensions: AssociationFund)),
                Ext(new ExtendedShadowDocument(
                    ExtendedShadowKind.OwnersManagementFee, "OU-3",
                    new DateOnly(2026, 3, 20), 200m,
                    Dimensions: AssociationFund)),
            };
            Assert.True(runner.Ingest(march).IsClean);
            return runner;
        }

        [Fact]
        public void Shadow_ThreeMonthsCloseZeroDifferences()
        {
            var runner = ThreeMonthRunner(out var january);

            // إعادة تشغيل يناير: لا ازدواج.
            var rerun = runner.Ingest(january);
            Assert.Equal(0, rerun.Posted);
            Assert.Equal(january.Count, rerun.SkippedIdentical);
            Assert.True(rerun.IsClean);
            Assert.Equal(0m, runner.SuspenseBalance());

            var jan = runner.CloseMonth(2026, 1,
                new Dictionary<string, decimal>
                {
                    ["1101"] = 7000m, ["1103"] = 4000m,
                    ["1104"] = 1000m, ["2101"] = -3000m,
                    ["2106"] = -2000m,
                });
            Assert.True(jan.IsClosed,
                string.Join("؛ ", jan.Blockers));
            Assert.All(jan.Lines,
                l => Assert.Equal(0m, l.Difference));

            var feb = runner.CloseMonth(2026, 2,
                new Dictionary<string, decimal>
                {
                    ["1101"] = 2300m, ["1103"] = 4000m,
                    ["2103"] = -4500m, ["2107"] = -500m,
                });
            Assert.True(feb.IsClosed,
                string.Join("؛ ", feb.Blockers));

            var mar = runner.CloseMonth(2026, 3,
                new Dictionary<string, decimal>
                {
                    ["1101"] = 7800m, ["1103"] = 4000m,
                    ["1111"] = 1200m, ["2105"] = -1000m,
                    ["2107"] = -500m, ["3104"] = -10000m,
                });
            Assert.True(mar.IsClosed,
                string.Join("؛ ", mar.Blockers));
            Assert.Equal(3, runner.Closes.Count);
            Assert.All(runner.Closes,
                c => Assert.False(string.IsNullOrEmpty(
                    c.Fingerprint)));
        }

        [Fact]
        public void Shadow_CloseBlockers_UnclassifiedDiffAndSequence()
        {
            var runner = ThreeMonthRunner(out _);
            var snapshot = new Dictionary<string, decimal>
            {
                ["1101"] = 7000m, ["1103"] = 4000m,
                ["1104"] = 1000m, ["2101"] = -3000m,
                ["2106"] = -2000m,
            };
            var unclassified = runner.CloseMonth(
                2026, 1, snapshot, unclassifiedDocuments: 2);
            Assert.False(unclassified.IsClosed);

            var wrong = new Dictionary<string, decimal>(snapshot)
            {
                ["1101"] = 6900m
            };
            var diff = runner.CloseMonth(2026, 1, wrong);
            Assert.False(diff.IsClosed);
            Assert.Contains(diff.Blockers,
                b => b.Contains("1101"));

            // فرق مفسَّر موقّع بمبلغه تمامًا يمر.
            var explained = runner.CloseMonth(2026, 1, wrong,
                explained: new[]
                {
                    new ExplainedDifference(
                        "1101", 100m,
                        "إيداع بالطريق موثق", "محاسب المكتب")
                });
            Assert.True(explained.IsClosed,
                string.Join("؛ ", explained.Blockers));

            // قفز مارس قبل فبراير مرفوض تسلسليًا.
            var jump = runner.CloseMonth(2026, 3,
                new Dictionary<string, decimal>());
            Assert.False(jump.IsClosed);
            Assert.Contains(jump.Blockers,
                b => b.Contains("خارج التسلسل"));
        }

        [Fact]
        public void Statements_FromGlAlone_MatchOperationalTotals()
        {
            var runner = ThreeMonthRunner(out _);
            var package = GlStatementAdapter.BuildPackageFromGl(
                runner.Chart, runner.Entries,
                new StatementPeriod(
                    new DateTime(2026, 1, 1),
                    new DateTime(2026, 3, 31)));
            Assert.True(package.IsReconciled);
            Assert.True(package.TrialBalance.IsBalanced);
            Assert.True(package.FinancialPosition.IsBalanced);
            Assert.Equal(10200m,
                package.IncomeStatement.TotalRevenue);
            Assert.Equal(3000m,
                package.IncomeStatement.TotalProjectCost);
            Assert.Equal(5700m,
                package.IncomeStatement.TotalOperatingExpense);
            Assert.Equal(4500m,
                package.IncomeStatement.NetProfit);

            var project = runner.ProjectProfitability(
                Jan1, new DateOnly(2026, 3, 31));
            var p = Assert.Single(project);
            Assert.Equal(10000m, p.Revenue);
            Assert.Equal(7000m, p.GrossProfit);

            var clients = runner.ControlBalances(
                "1103", new DateOnly(2026, 1, 31));
            var client = Assert.Single(clients);
            Assert.Equal("C-TEST", client.PartyRef);
            Assert.Equal(4000m, client.SignedBalance);
        }

        // ---------- 51: قطع افتتاحي ----------

        [Fact]
        public void OpeningCutover_BalancedSuspenseZeroAndGates()
        {
            var gates = new OpeningCutoverGates(
                true, true, true, "الباشمهندس", true);
            var balances = new[]
            {
                new OpeningBalanceLine(
                    "1101", 5000m, "محضر جرد خزينة وهمي"),
                new OpeningBalanceLine(
                    "1103", 4000m, "كشف عميل وهمي",
                    ClientProject),
                new OpeningBalanceLine(
                    "2101", -3000m, "كشف مورد وهمي",
                    SupplierProject),
            };
            // فرق 6000 لصالح المدين: توازن معتمد -6000.
            var result = OpeningCutover.Build(
                Chart, Jan1, balances, gates,
                approvedRetainedPlug: -6000m);
            Assert.True(result.Success,
                string.Join("؛ ", result.Errors));
            Assert.Equal(0m, result.SuspenseAfter);
            Assert.All(result.Entries,
                e => Assert.True(e.IsBalanced));

            var runner = new ShadowLedgerRunner(Chart);
            Assert.True(runner.Ingest(result.Entries).IsClean);
            Assert.Equal(0m, runner.SuspenseBalance());
            // إعادة التنفيذ Idempotent.
            var again = runner.Ingest(result.Entries);
            Assert.Equal(0, again.Posted);

            // بلا مبلغ توازن معتمد: رفض لا ابتلاع.
            var refused = OpeningCutover.Build(
                Chart, Jan1, balances, gates);
            Assert.False(refused.Success);

            // بوابة ناقصة: رفض.
            var ungated = OpeningCutover.Build(
                Chart, Jan1, balances,
                new OpeningCutoverGates(
                    false, true, true, "الباشمهندس", true),
                approvedRetainedPlug: -6000m);
            Assert.False(ungated.Success);
            Assert.Contains(ungated.Errors,
                e => e.Contains("الخزينة السالبة"));
        }

        // ---------- 52: تفعيل رسمي ----------

        [Fact]
        public void Official_GaplessMakerApproverPeriodGuards()
        {
            Assert.True(OfficialActivationGate
                .TryNextGaplessNumber(
                    new[] { 1, 2, 3 }, out int next, out _));
            Assert.Equal(4, next);
            Assert.False(OfficialActivationGate
                .TryNextGaplessNumber(
                    new[] { 1, 3 }, out _, out string? gap));
            Assert.Contains("فجوة", gap);

            var activation = new OfficialActivationGates(
                3, true, true, true, true, true, true,
                "الباشمهندس");
            Assert.True(activation.CanActivate);

            var draft = GlJournalEntry.CreateManual(
                "OFF-1", Jan1, "قيد رسمي وهمي",
                new[]
                {
                    GlJournalLine.DebitLine("1101", 100m),
                    GlJournalLine.CreditLine("4104", 100m),
                });
            var ok = OfficialActivationGate.EvaluatePosting(
                Chart, activation,
                new OfficialPostingRequest(
                    draft, "محاسب-1", "مدير-1", true,
                    new[] { 1, 2 }));
            Assert.True(ok.Allowed,
                string.Join("؛ ", ok.Errors));
            Assert.Equal(3, ok.AssignedNumber);

            var samePerson = OfficialActivationGate.EvaluatePosting(
                Chart, activation,
                new OfficialPostingRequest(
                    draft, "محاسب-1", "محاسب-1", true,
                    new[] { 1, 2 }));
            Assert.False(samePerson.Allowed);

            var closedPeriod = OfficialActivationGate
                .EvaluatePosting(Chart, activation,
                    new OfficialPostingRequest(
                        draft, "محاسب-1", "مدير-1", false,
                        new[] { 1, 2 }));
            Assert.False(closedPeriod.Allowed);

            var notActivated = OfficialActivationGate
                .EvaluatePosting(Chart,
                    new OfficialActivationGates(
                        1, true, true, true, false, false,
                        true, null),
                    new OfficialPostingRequest(
                        draft, "محاسب-1", "مدير-1", true,
                        new[] { 1, 2 }));
            Assert.False(notActivated.Allowed);
        }

        // ---------- 53: عملات وضرائب ----------

        [Fact]
        public void Fx_RealizedGainLossAndRevaluation()
        {
            var gain = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-USD-1", Jan1, "USD",
                    1000m, 48.00m, 50.00m, "1103",
                    ClientProject);
            Assert.True(gain.Success,
                string.Join("؛ ", gain.Errors));
            Assert.Equal(2000m, gain.DifferenceEgp);
            Assert.Contains(gain.Entry!.Lines,
                l => l.AccountCode == "4106" && l.Credit == 2000m);

            var loss = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-USD-2", Jan1, "USD",
                    1000m, 50.00m, 48.50m, "1102");
            Assert.True(loss.Success,
                string.Join("؛ ", loss.Errors));
            Assert.Equal(-1500m, loss.DifferenceEgp);
            Assert.Contains(loss.Entry!.Lines,
                l => l.AccountCode == "5111" && l.Debit == 1500m);

            var reval = ForeignCurrencyTaxPosting
                .MonthEndRevaluation(
                    Chart, "BANK-USD", new DateOnly(2026, 1, 31),
                    "USD", 2000m, 96000m, 49.00m, "1102");
            Assert.True(reval.Success,
                string.Join("؛ ", reval.Errors));
            Assert.Equal(2000m, reval.DifferenceEgp);

            var zero = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-USD-3", Jan1, "USD",
                    100m, 48m, 48m, "1102");
            Assert.Null(zero.Entry);
            Assert.Empty(zero.Errors);
        }

        [Fact]
        public void Tax_DatedCodesPostToGl_ExpiredRejected()
        {
            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode(
                    "VAT-STD", "قيمة مضافة قياسية وهمية",
                    Plan4TaxKind.Vat, 10m, Jan1,
                    new DateOnly(2026, 12, 31),
                    "نسبة اختبار وهمية لا قانونية"),
                new DatedTaxCode(
                    "WHT-PROF", "خصم منبع مهن وهمي",
                    Plan4TaxKind.Withholding, 5m, Jan1),
            });

            var output = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "VAT-STD", "FEE-9",
                new DateOnly(2026, 3, 1), 10000m,
                TaxPostingDirection.VatOutput, "1101");
            Assert.True(output.Success,
                string.Join("؛ ", output.Errors));
            Assert.Equal(1000m, output.TaxAmount);
            Assert.Contains(output.Entry!.Lines,
                l => l.AccountCode == "2109" && l.Credit == 1000m);

            var input = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "VAT-STD", "PUR-9",
                new DateOnly(2026, 3, 2), 4000m,
                TaxPostingDirection.VatInput, "1101");
            Assert.True(input.Success,
                string.Join("؛ ", input.Errors));
            Assert.Contains(input.Entry!.Lines,
                l => l.AccountCode == "1112" && l.Debit == 400m);

            var withholding = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "WHT-PROF", "FEE-10",
                new DateOnly(2026, 3, 3), 10000m,
                TaxPostingDirection.Withholding, "1101");
            Assert.True(withholding.Success,
                string.Join("؛ ", withholding.Errors));
            Assert.Contains(withholding.Entry!.Lines,
                l => l.AccountCode == "2110" && l.Credit == 500m);

            var expired = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "VAT-STD", "FEE-11",
                new DateOnly(2027, 2, 1), 10000m,
                TaxPostingDirection.VatOutput, "1101");
            Assert.False(expired.Success);
        }

        [Fact]
        public void Chart_HasPassThroughSuspenseFxTaxAccounts()
        {
            foreach (string code in new[]
                     { "2106", "3107", "4106", "5111",
                       "1112", "2109", "2110" })
            {
                var account = Chart.Find(code);
                Assert.NotNull(account);
                Assert.True(account!.IsPostable);
            }
        }
    }
}
