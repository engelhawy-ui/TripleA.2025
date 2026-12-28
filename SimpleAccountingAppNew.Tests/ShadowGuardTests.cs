using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.AccountingBridge;
using SimpleAccountingAppNew.Services.DoubleEntry;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// موجة استمرار المحاسبة: مطابقة ظلّية لكل حساب وبتاريخ
    /// اللقطة، تقرير حراس قراءة فقط، وخطة decimal مربوطة
    /// بالشاشة ببوابات مغلقة. بيانات اصطناعية فقط — لا قاعدة
    /// حية، لا قيد رسمي، لا إقفال، لا ترحيل REAL فعلي.
    /// </summary>
    public class ShadowGuardTests
    {
        private static readonly ChartOfAccounts ChartForTests =
            BridgeChart.Create();
        private static readonly DateTime Jan15 = new(2026, 1, 15);
        private static readonly DateTime Jan31 = new(2026, 1, 31);
        private static readonly DateTime Feb10 = new(2026, 2, 10);

        private static TreasuryTransaction Move(
            int id, TransactionType type, decimal amount,
            string? from, string? to, DateTime? date = null) => new()
            {
                Id = id,
                Type = type,
                Amount = amount,
                FromAccount = from,
                ToAccount = to,
                Date = date ?? Jan15,
                Description = $"حركة {id}",
            };

        [Fact]
        public void PerAccountDifferences_CannotCancelIntoExplainedTotal()
        {
            // وارد كاش غير مربوط +10,000 وسحب بنك غير مربوط
            // ‎-10,000: الإجمالي صفر «مفسَّر» ظاهريًا، لكن كل
            // حساب على حدة يجب أن يُفسَّر بغير مربوطه هو.
            var movements = new List<TreasuryTransaction>
            {
                Move(1, TransactionType.Income, 10_000m, "خارجي", "كاش"),
                Move(2, TransactionType.Withdrawal, 10_000m,
                    "حساب بنكي", "خارجي"),
            };
            var mapping = ShadowJournalMapper.Map(
                movements, ChartForTests,
                CounterpartMap.ProposedDefaults());
            Assert.Equal(2, mapping.Unmapped.Count);

            var proof = ShadowReconciliationLogic.Reconcile(
                movements, ChartForTests, mapping, Jan31);

            Assert.Equal(0m, proof.Difference);
            Assert.Equal(10_000m, proof.CashDifference);
            Assert.Equal(-10_000m, proof.BankDifference);
            Assert.Equal(10_000m, proof.UnmappedCashDelta);
            Assert.Equal(-10_000m, proof.UnmappedBankDelta);
            Assert.True(proof.IsPerAccountFullyExplained);
            Assert.True(proof.IsFullyExplained);
            Assert.False(proof.IsExactMatch);
        }

        [Fact]
        public void FutureUnmapped_DoesNotExplainOlderSnapshot()
        {
            var movements = new List<TreasuryTransaction>
            {
                Move(1, TransactionType.CustomerPayment, 5_000m,
                    "عميل", "كاش"),
                // غير مربوط مستقبلي: لا يدخل لقطة يناير أصلًا.
                Move(2, TransactionType.Income, 7_000m,
                    "خارجي", "كاش", Feb10),
            };
            var mapping = ShadowJournalMapper.Map(
                movements, ChartForTests,
                CounterpartMap.ProposedDefaults());
            Assert.Single(mapping.Unmapped);

            var proof = ShadowReconciliationLogic.Reconcile(
                movements, ChartForTests, mapping, Jan31);

            Assert.Equal(5_000m, proof.OfficialBalance);
            Assert.Equal(0m, proof.UnmappedOfficialDelta);
            Assert.True(proof.IsExactMatch);
            Assert.True(proof.IsFullyExplained);
        }

        [Fact]
        public void NegativeAmount_MemoNamesActualDebitAccount()
        {
            var movements = new List<TreasuryTransaction>
            {
                Move(1, TransactionType.Expense, -200m, "كاش", "مصروف"),
            };
            var mapping = ShadowJournalMapper.Map(
                movements, ChartForTests,
                CounterpartMap.ProposedDefaults());
            var draft = Assert.Single(mapping.DraftEntries);
            var debit = draft.Lines.Single(l => l.Debit > 0m);
            Assert.Equal(BridgeChart.CashCode, debit.AccountCode);
            Assert.Equal("كاش", debit.Memo);
            var credit = draft.Lines.Single(l => l.Credit > 0m);
            Assert.Equal("مصروف", credit.Memo);
        }

        [Fact]
        public void GuardReport_ExactScenario_NoBlockers_DecimalGatesClosed()
        {
            var movements = new[]
            {
                Move(1, TransactionType.CustomerPayment, 30_000m,
                    "عميل", "كاش"),
                Move(2, TransactionType.Transfer, 2_000m,
                    "كاش", "عهدة إسلام"),
                Move(3, TransactionType.Expense, 700m,
                    "عهدة إسلام", "رسوم"),
            };
            var model = ShadowLedgerScreenLogic.Build(movements, Jan31);

            Assert.False(model.GuardReport.HasBlockers);
            Assert.Contains(model.GuardReport.Findings,
                f => f.Code == "EXACT-MATCH");
            Assert.Equal(TreasuryDecimalVerdict.ExactNoChange,
                model.GuardReport.DecimalAnalysis.Verdict);
            // التنفيذ غير مفتوح: بوابات سند/باشمهندس مغلقة.
            Assert.False(model.GuardReport.DecimalPlanDecision.Allowed);
            Assert.Contains(model.GuardReport.Findings,
                f => f.Code == "DECIMAL-GATES-CLOSED");
            var custody = Assert.Single(model.CustodyByPersonRows);
            Assert.Equal("عهدة إسلام", custody.Name);
            Assert.Contains("1,300.00", custody.BalanceText);
            // أصل الحركات لم يتغير.
            Assert.Equal(30_000m, movements[0].Amount);
        }

        [Fact]
        public void GuardReport_FlagsNegativeCustodyFutureAndSubPiastre()
        {
            var movements = new[]
            {
                Move(1, TransactionType.CustomerPayment, 1_000m,
                    "عميل", "كاش"),
                // صرف من عهدة بلا رصيد: عهدة سالبة معلنة.
                Move(2, TransactionType.Expense, 400m,
                    "عهدة إسلام", "رسوم"),
                // كسر دون القرش: غير مربوط + تحليل decimal.
                Move(3, TransactionType.CustomerPayment, 100.004m,
                    "عميل", "كاش"),
                Move(4, TransactionType.Income, 9_000m,
                    "خارجي", "كاش", Feb10),
            };
            var model = ShadowLedgerScreenLogic.Build(movements, Jan31);

            Assert.Equal(1, model.GuardReport.NegativeCustodyPersonCount);
            Assert.Equal(1, model.GuardReport.FutureMovementCount);
            Assert.Contains(model.GuardReport.Findings,
                f => f.Code == "NEGATIVE-CUSTODY"
                    && f.Severity == ShadowGuardSeverity.Warning);
            Assert.Contains(model.GuardReport.Findings,
                f => f.Code == "FUTURE-EXCLUDED");
            Assert.Contains(model.GuardReport.Findings,
                f => f.Code == "UNMAPPED"
                    && f.MessageArabic.Contains("REAL"));
            Assert.Equal(
                TreasuryDecimalVerdict.ExplainedRoundingDelta,
                model.GuardReport.DecimalAnalysis.Verdict);
            Assert.Equal(1,
                model.GuardReport.DecimalAnalysis.SubPiastreRowCount);
            Assert.False(model.GuardReport.DecimalPlanDecision.Allowed);
            // الفرق ما زال مفسَّرًا بالكامل رغم التنبيهات.
            Assert.True(model.Reconciliation.IsFullyExplained);
            Assert.Contains(model.CustodyByPersonRows,
                c => c.Note.Contains("سالبة"));
        }

        [Fact]
        public void GuardReport_DuplicateIdsAreBlocker()
        {
            var movements = new[]
            {
                Move(1, TransactionType.CustomerPayment, 1_000m,
                    "عميل", "كاش"),
                Move(1, TransactionType.CustomerPayment, 2_000m,
                    "عميل", "كاش"),
            };
            var model = ShadowLedgerScreenLogic.Build(movements, Jan31);
            Assert.True(model.GuardReport.HasBlockers);
            Assert.Contains(model.GuardReport.Findings,
                f => f.Code == "DUPLICATE-IDS"
                    && f.Severity == ShadowGuardSeverity.Blocker);
            Assert.Contains(model.ClosingBlockersArabic,
                b => b.Contains("حراس"));
        }

        [Fact]
        public void GuardLogicAndScreen_AreReadOnlyInSource()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            string root = dir!.FullName;
            string guard = File.ReadAllText(Path.Combine(root,
                "Services/AccountingBridge/ShadowGuardLogic.cs"));
            Assert.DoesNotContain("SaveChanges", guard);
            Assert.DoesNotContain("DbContext", guard);
            string screen = File.ReadAllText(Path.Combine(root,
                "Views/Accounting/ShadowLedgerContent.xaml.cs"));
            Assert.Contains("GuardsText", screen);
            Assert.Contains("AsNoTracking()", screen);
            Assert.DoesNotContain("SaveChanges", screen);
            string xaml = File.ReadAllText(Path.Combine(root,
                "Views/Accounting/ShadowLedgerContent.xaml"));
            Assert.Contains("تحقق وحراس وخطة decimal", xaml);
            Assert.DoesNotContain("Content=\"حفظ\"", xaml);
        }
    }
}
