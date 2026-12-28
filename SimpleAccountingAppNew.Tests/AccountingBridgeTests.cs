using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.AccountingBridge;
using SimpleAccountingAppNew.Services.DoubleEntry;
using SimpleAccountingAppNew.Services.AccountingPeriod;
using SimpleAccountingAppNew.Services.PlatformReliability;
using SimpleAccountingAppNew.Services.InventoryAndPartners;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// ربط المحاسبة نحو 9: دفتر ظلّي يعيد إنتاج رصيد الخزينة
    /// الرسمي حرفيًا بلا تغيير رقم، بوابة إقفال (مطابقة+فترة+
    /// اعتماد)، جسر مخزن→قيد، وخطة decimal خزينة آمنة ببوابات.
    /// بيانات اصطناعية فقط — لا قاعدة ولا بيانات حية ولا بناء.
    /// </summary>
    public class AccountingBridgeTests
    {
        private static readonly ChartOfAccounts Chart = BridgeChart.Create();
        private static readonly DateTime Jan15 = new(2026, 1, 15);
        private static readonly DateTime Jan31 = new(2026, 1, 31);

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

        private static List<TreasuryTransaction> MappedScenario() => new()
        {
            Move(1, TransactionType.CustomerPayment, 30_000m, "عميل", "كاش"),
            Move(2, TransactionType.PaySupplier, 8_000m, "حساب بنكي", "مورد"),
            Move(3, TransactionType.OfficeExpense, 1_500m, "كاش", "مصروف"),
            Move(4, TransactionType.Transfer, 5_000m, "كاش", "محفظة"),
            Move(5, TransactionType.Transfer, 2_000m, "كاش", "عهدة إسلام"),
            Move(6, TransactionType.Expense, 700m, "عهدة إسلام", "رسوم"),
            Move(7, TransactionType.SupervisionFeeAccrual, 4_500m,
                "عميل", "كاش"),
        };

        [Fact]
        public void ShadowLedger_ReproducesOfficialTreasuryBalanceExactly()
        {
            var movements = MappedScenario();
            var mapping = ShadowJournalMapper.Map(
                movements, Chart, CounterpartMap.ProposedDefaults());

            Assert.Equal(6, mapping.DraftEntries.Count);
            Assert.Empty(mapping.Unmapped);
            Assert.Single(mapping.Skipped); // مرآة الاستحقاق
            Assert.All(mapping.DraftEntries,
                e => Assert.True(e.IsBalanced));

            var proof = ShadowReconciliationLogic.Reconcile(
                movements, Chart, mapping, Jan31);

            // رسمي: كاش 21,500 + بنك ‎-8,000 + محفظة 5,000 + عهد 1,300
            Assert.Equal(19_800m, proof.OfficialBalance);
            Assert.Equal(proof.OfficialBalance, proof.ShadowLedgerBalance);
            Assert.True(proof.IsExactMatch);
            Assert.True(proof.IsFullyExplained);
            Assert.Equal(0m, proof.CashDifference);
            Assert.Equal(0m, proof.BankDifference);
            Assert.Equal(0m, proof.WalletDifference);
            Assert.Equal(0m, proof.CustodyDifference);
            Assert.True(proof.TrialBalanceIsBalanced);
        }

        [Fact]
        public void UnmappedCounterpart_IsReportedNotInvented_AndDifferenceExplained()
        {
            var movements = MappedScenario();
            // وارد بلا مقابل مقرَّر في الخريطة المقترحة عمدًا.
            movements.Add(Move(8, TransactionType.Income, 10_000m,
                "عميل", "كاش"));

            var mapping = ShadowJournalMapper.Map(
                movements, Chart, CounterpartMap.ProposedDefaults());
            Assert.Single(mapping.Unmapped);
            Assert.Equal(8, mapping.Unmapped[0].TreasuryTransactionId);

            var proof = ShadowReconciliationLogic.Reconcile(
                movements, Chart, mapping, Jan31);
            Assert.False(proof.IsExactMatch);
            Assert.True(proof.IsFullyExplained);
            Assert.Equal(10_000m, proof.Difference);
            Assert.Equal(10_000m, proof.UnmappedOfficialDelta);
        }

        [Fact]
        public void SubPiastreAmount_IsFlaggedNeverRoundedSilently()
        {
            var movements = new List<TreasuryTransaction>
            {
                Move(1, TransactionType.CustomerPayment, 100.004m,
                    "عميل", "كاش"),
            };
            var mapping = ShadowJournalMapper.Map(
                movements, Chart, CounterpartMap.ProposedDefaults());
            Assert.Empty(mapping.DraftEntries);
            Assert.Single(mapping.Unmapped);
            Assert.Contains("REAL", mapping.Unmapped[0].ReasonArabic);
        }

        [Fact]
        public void NegativeAmount_ReversesSidesLikeOfficialBalance()
        {
            var movements = new List<TreasuryTransaction>
            {
                Move(1, TransactionType.Expense, -200m, "كاش", "مصروف"),
            };
            var mapping = ShadowJournalMapper.Map(
                movements, Chart, CounterpartMap.ProposedDefaults());
            var draft = Assert.Single(mapping.DraftEntries);
            Assert.Equal(BridgeChart.CashCode,
                draft.Lines.Single(l => l.Debit > 0m).AccountCode);

            var proof = ShadowReconciliationLogic.Reconcile(
                movements, Chart, mapping, Jan31);
            Assert.Equal(200m, proof.OfficialBalance);
            Assert.True(proof.IsExactMatch);
        }

        private static JournalEntry Posted(
            string id, DateTime date, params JournalLine[] lines)
        {
            var draft = new JournalEntry(id, date, "قيد اختبار", lines);
            Assert.True(JournalEntryLogic.TryPost(
                draft, Chart, out var posted, out var errors),
                string.Join("؛ ", errors));
            return posted!;
        }

        [Fact]
        public void PostingGate_BlocksSelfApprovalAndClosedPeriod()
        {
            var draft = new JournalEntry("J1", Jan15, "مصروف", new[]
            {
                JournalLine.DebitLine("5107", 500m),
                JournalLine.CreditLine(BridgeChart.CashCode, 500m),
            });

            var self = JournalPostingGate.Evaluate(
                draft, Chart, AccountingPeriodState.Open,
                creatorId: "acc1", approverId: "acc1",
                approverRole: UserRole.Admin);
            Assert.Contains(self, e => e.Contains("لا يعتمدها بنفسه"));

            var closed = JournalPostingGate.Evaluate(
                draft, Chart, AccountingPeriodState.Closed,
                creatorId: "acc1", approverId: "mgr1",
                approverRole: UserRole.Manager);
            Assert.Contains(closed, e => e.Contains("مقفلة نهائيًا"));

            var ok = JournalPostingGate.Evaluate(
                draft, Chart, AccountingPeriodState.Open,
                creatorId: "acc1", approverId: "mgr1",
                approverRole: UserRole.Manager);
            Assert.Empty(ok);
        }

        private static (List<JournalEntry> Posted,
            List<TreasuryTransaction> Movements) CloseScenario()
        {
            var posted = new List<JournalEntry>
            {
                Posted("E1", new DateTime(2026, 1, 10),
                    JournalLine.DebitLine(BridgeChart.ClientsCode, 50_000m),
                    JournalLine.CreditLine("4101", 50_000m)),
                Posted("E2", Jan15,
                    JournalLine.DebitLine(BridgeChart.CashCode, 30_000m),
                    JournalLine.CreditLine(BridgeChart.ClientsCode, 30_000m)),
            };
            var movements = new List<TreasuryTransaction>
            {
                Move(1, TransactionType.CustomerPayment, 30_000m,
                    "عميل", "كاش"),
            };
            return (posted, movements);
        }

        [Fact]
        public void CloseGate_AllowsCleanPeriod_AndDraftsClosingEntryOnly()
        {
            var (posted, movements) = CloseScenario();
            var result = AccountingCloseGate.Evaluate(
                new CloseGateInput(
                    new PeriodKey(2026, 1),
                    AccountingPeriodState.SoftClosed,
                    AccountingPeriodState.Closed,
                    TreasuryCountedBalance: 30_000m,
                    BankStatementBalance: 0m,
                    ClientSubledgerTotal: 20_000m,
                    SupplierSubledgerTotal: 0m),
                Chart, movements, posted,
                Array.Empty<JournalEntry>(), "CLOSE-2026-01");

            Assert.True(result.Reconciliation.CanClose);
            Assert.True(result.Decision.Allowed);
            Assert.NotNull(result.ClosingEntryDraft);
            Assert.Equal(JournalEntryStatus.Draft,
                result.ClosingEntryDraft!.Status);
            Assert.True(result.ClosingEntryDraft.IsBalanced);
        }

        [Fact]
        public void CloseGate_BlocksUnpostedDraftAndSubledgerDifference()
        {
            var (posted, movements) = CloseScenario();
            var draftInPeriod = new JournalEntry(
                "D1", Jan15, "مسودة", new[]
                {
                    JournalLine.DebitLine("5107", 100m),
                    JournalLine.CreditLine(BridgeChart.CashCode, 100m),
                });

            var result = AccountingCloseGate.Evaluate(
                new CloseGateInput(
                    new PeriodKey(2026, 1),
                    AccountingPeriodState.SoftClosed,
                    AccountingPeriodState.Closed,
                    TreasuryCountedBalance: 30_000m,
                    BankStatementBalance: 0m,
                    ClientSubledgerTotal: 19_000m, // فرق 1,000 عن الرقابي
                    SupplierSubledgerTotal: 0m),
                Chart, movements, posted,
                new[] { draftInPeriod }, "CLOSE-2026-01");

            Assert.False(result.Reconciliation.CanClose);
            Assert.False(result.Decision.Allowed);
            Assert.Null(result.ClosingEntryDraft);
            Assert.True(result.Reconciliation.FailedBlockerCount >= 2);
        }

        [Fact]
        public void WarehouseBridge_ReceiptIssueTransferAndControl()
        {
            var receipt = WarehouseLogic.Apply(
                StockPosition.Empty,
                new StockMovementInput(
                    StockMovementKind.Receipt, 100m, 10m));
            Assert.True(receipt.IsValid);
            var receiptDraft = WarehouseJournalBridge.BuildDraft(
                "W1", Jan15, "وارد مواد", StockMovementKind.Receipt,
                receipt, Chart, BridgeChart.SuppliersCode);
            Assert.True(receiptDraft.HasEntry);
            Assert.Equal(BridgeChart.InventoryCode, receiptDraft.DraftEntry!
                .Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal(1_000m, receiptDraft.DraftEntry.TotalDebit);

            var issue = WarehouseLogic.Apply(
                receipt.Position,
                new StockMovementInput(StockMovementKind.Issue, 40m));
            var issueDraft = WarehouseJournalBridge.BuildDraft(
                "W2", Jan15, "صرف لموقع", StockMovementKind.Issue,
                issue, Chart, "5104", projectRef: "قطعة 141");
            Assert.True(issueDraft.HasEntry);
            Assert.Equal(400m, issueDraft.DraftEntry!.TotalDebit);
            Assert.Equal(BridgeChart.InventoryCode, issueDraft.DraftEntry
                .Lines.Single(l => l.Credit > 0m).AccountCode);

            // تحويل داخلي: لا قيد، والقيمة الإجمالية ثابتة.
            var (src, dst) = WarehouseLogic.Transfer(
                issue.Position, StockPosition.Empty, 10m);
            var transfer = WarehouseJournalBridge.BuildDraft(
                "W3", Jan15, "تحويل", StockMovementKind.TransferOut,
                src, Chart, counterpartCode: null);
            Assert.False(transfer.HasEntry);
            Assert.True(transfer.IsValid);
            Assert.Equal(600m, WarehouseLogic.TotalValue(
                new[] { src.Position, dst.Position }));

            // مقابل غير مقرَّر: خطأ صريح لا تخمين.
            var noCounterpart = WarehouseJournalBridge.BuildDraft(
                "W4", Jan15, "وارد", StockMovementKind.Receipt,
                receipt, Chart, counterpartCode: null);
            Assert.False(noCounterpart.IsValid);

            // رقابي المخزون: دفتر 1,000 − 400 = قيمة مخزن 600.
            var posted = new[]
            {
                Posted("W1P", Jan15,
                    JournalLine.DebitLine(BridgeChart.InventoryCode, 1_000m),
                    JournalLine.CreditLine(BridgeChart.SuppliersCode, 1_000m)),
                Posted("W2P", Jan15,
                    JournalLine.DebitLine("5104", 400m),
                    JournalLine.CreditLine(BridgeChart.InventoryCode, 400m)),
            };
            Assert.Equal(0m,
                WarehouseJournalBridge.InventoryControlDifference(
                    new[] { issue.Position }, Chart, posted, Jan31));
        }

        [Fact]
        public void TreasuryDecimalPlan_ExactExplainedBlockedAndGates()
        {
            var finding = TreasuryDecimalMigrationPlan
                .CurrentStorageFinding();
            Assert.Equal(MoneyColumnStorageVerdict.DecimalStoredAsReal,
                finding.Verdict);
            Assert.True(finding.NeedsMigration);

            var exact = TreasuryDecimalMigrationPlan.Analyze(new[]
            {
                new TreasuryAmountSample("كاش", 100.50m),
                new TreasuryAmountSample("محفظة", -20.25m),
            });
            Assert.Equal(TreasuryDecimalVerdict.ExactNoChange, exact.Verdict);
            Assert.Equal(0m, exact.TotalDelta);

            var drift = TreasuryDecimalMigrationPlan.Analyze(new[]
            {
                new TreasuryAmountSample("كاش", 100.004m),
                new TreasuryAmountSample("كاش", 50.005m),
            });
            Assert.Equal(TreasuryDecimalVerdict.ExplainedRoundingDelta,
                drift.Verdict);
            Assert.Equal(2, drift.SubPiastreRowCount);
            Assert.True(Math.Abs(drift.TotalDelta)
                <= drift.ExplainedDeltaBound);

            var blocked = TreasuryDecimalMigrationPlan.Analyze(
                new[] { new TreasuryAmountSample("كاش", 10m) },
                invalidRowCount: 3);
            Assert.Equal(TreasuryDecimalVerdict.Blocked, blocked.Verdict);

            var allGates = new TreasuryDecimalGates(
                true, true, true, true, true, true);
            Assert.True(TreasuryDecimalMigrationPlan
                .Evaluate(exact, allGates).Allowed);
            Assert.False(TreasuryDecimalMigrationPlan
                .Evaluate(blocked, allGates).Allowed);

            var missingGate = TreasuryDecimalMigrationPlan.Evaluate(
                exact, allGates with { BothDevicesOnSameVersion = false });
            Assert.False(missingGate.Allowed);
            Assert.Contains(missingGate.BlockersArabic,
                b => b.Contains("الجهازان"));
            Assert.NotEmpty(missingGate.OrderedStepsArabic);
        }
    }
}
