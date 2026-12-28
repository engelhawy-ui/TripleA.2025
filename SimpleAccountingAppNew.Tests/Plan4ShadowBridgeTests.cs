using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 3: جسر الترحيل الظلي — تحويل حركات تشغيلية
    /// (عميل/مورد/خزينة/مصروف/مستخلص) إلى قيود ظلية مسودة
    /// متوازنة بقواعد مؤرخة، بلا تغيير أي رقم قائم وبلا ترحيل
    /// فعلي أو قاعدة بيانات.
    /// </summary>
    public class Plan4ShadowBridgeTests
    {
        private static readonly DateOnly Jan10 = new(2026, 1, 10);
        private static readonly DateOnly Jul1 = new(2026, 7, 1);

        private static ShadowPostingBridge NewBridge(
            IEnumerable<ShadowPostingRule>? rules = null)
        {
            Assert.True(ShadowPostingBridge.TryCreate(
                GlChartOfAccounts.DefaultProposedChart(),
                rules ?? ShadowPostingBridge.DefaultRules(new DateOnly(2026, 1, 1)),
                out var bridge, out var errors), string.Join("؛ ", errors));
            return bridge!;
        }

        private static GlJournalEntry ConvertOk(
            ShadowPostingBridge bridge, ShadowOperationalMovement movement)
        {
            Assert.True(bridge.TryConvert(movement, out var entry, out var errors),
                string.Join("؛ ", errors));
            Assert.Equal(GlEntryStatus.Draft, entry!.Status);
            Assert.True(entry.IsBalanced);
            Assert.Equal(movement.Date, entry.Date);
            Assert.Equal("SH-" + movement.SourceRef, entry.Id);
            return entry;
        }

        private static ShadowOperationalMovement Client(
            string sourceRef, ShadowMovementKind kind, decimal amount,
            ShadowCashChannel channel = ShadowCashChannel.Cash) =>
            new(sourceRef, Jan10, kind, amount,
                ClientRef: "C-09", ProjectRef: "قطعة 141", Channel: channel);

        private static ShadowOperationalMovement Supplier(
            string sourceRef, ShadowMovementKind kind, decimal amount,
            ShadowCashChannel channel = ShadowCashChannel.Cash) =>
            new(sourceRef, Jan10, kind, amount,
                SupplierRef: "SUP-1", ProjectRef: "قطعة 141",
                ContractRef: "CON-1", Channel: channel);

        // ---------- العميل ----------

        [Fact]
        public void ClientFeeAccrual_DebitsCustomersControl_CreditsRevenue()
        {
            var entry = ConvertOk(NewBridge(),
                Client("LIC-1", ShadowMovementKind.ClientFeeAccrual, 50_000m));
            Assert.Equal(GlEntrySource.Subledger, entry.Source);
            Assert.Equal(GlSubledgerModule.Customers, entry.SourceModule);
            Assert.Equal("LIC-1", entry.SourceDocumentRef);
            var debit = entry.Lines.Single(l => l.Debit > 0m);
            var credit = entry.Lines.Single(l => l.Credit > 0m);
            Assert.Equal("1103", debit.AccountCode);
            Assert.Equal("4101", credit.AccountCode);
            Assert.Equal("C-09", debit.EffectiveDimensions.ClientRef);
            Assert.Equal("قطعة 141", credit.EffectiveDimensions.ProjectRef);
        }

        [Fact]
        public void ClientReceipt_BankChannel_DebitsBank_CreditsCustomersControl()
        {
            var entry = ConvertOk(NewBridge(),
                Client("RCPT-1", ShadowMovementKind.ClientReceipt, 20_000.25m,
                    ShadowCashChannel.Bank));
            Assert.Equal("1102", entry.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("1103", entry.Lines.Single(l => l.Credit > 0m).AccountCode);
            Assert.Equal(20_000.25m, entry.TotalDebit);
        }

        [Fact]
        public void ClientAdvance_CreditsAdvancesLiability_NotCustomersControl()
        {
            var entry = ConvertOk(NewBridge(),
                Client("ADV-1", ShadowMovementKind.ClientAdvance, 15_000m));
            Assert.Equal(GlEntrySource.Manual, entry.Source);
            Assert.Equal("1101", entry.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("2102", entry.Lines.Single(l => l.Credit > 0m).AccountCode);
        }

        // ---------- المورد والمستخلص ----------

        [Fact]
        public void SupplierInvoice_AndPayment_MirrorThroughSuppliersControl()
        {
            var bridge = NewBridge();
            var invoice = ConvertOk(bridge,
                Supplier("PI-1", ShadowMovementKind.SupplierInvoice, 80_000m));
            Assert.Equal(GlSubledgerModule.Suppliers, invoice.SourceModule);
            Assert.Equal("5104", invoice.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("2101", invoice.Lines.Single(l => l.Credit > 0m).AccountCode);

            var payment = ConvertOk(bridge,
                Supplier("PAY-1", ShadowMovementKind.SupplierPayment, 30_000m,
                    ShadowCashChannel.Bank));
            Assert.Equal("2101", payment.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("1102", payment.Lines.Single(l => l.Credit > 0m).AccountCode);
            Assert.Equal("SUP-1",
                payment.Lines[0].EffectiveDimensions.SupplierRef);
        }

        [Fact]
        public void ContractorExtract_GrossCost_NetRetentionAndDeductionsSplit()
        {
            var movement = Supplier("EXT-1",
                ShadowMovementKind.ContractorExtract, 100_000m) with
            {
                RetentionAmount = 5_000m,
                DeductionAmount = 1_500m,
                NetPayable = 93_500m,
            };
            var entry = ConvertOk(NewBridge(), movement);

            Assert.Equal(100_000m, entry.TotalDebit);
            Assert.Equal(100_000m, entry.TotalCredit);
            Assert.Equal("5104", entry.Lines.Single(l => l.Debit > 0m).AccountCode);
            var credits = entry.Lines.Where(l => l.Credit > 0m).ToList();
            Assert.Equal(3, credits.Count);
            Assert.Contains(credits, l => l.AccountCode == "2101" &&
                l.Credit == 93_500m && l.Memo!.Contains("صافي"));
            Assert.Contains(credits, l => l.AccountCode == "2101" &&
                l.Credit == 5_000m && l.Memo!.Contains("محتجز"));
            Assert.Contains(credits, l => l.AccountCode == "2104" &&
                l.Credit == 1_500m);
            Assert.All(entry.Lines, l =>
                Assert.Equal("CON-1", l.EffectiveDimensions.ContractRef));
        }

        [Fact]
        public void ContractorExtract_FullyWithheld_NoZeroLine_StillBalanced()
        {
            var movement = Supplier("EXT-2",
                ShadowMovementKind.ContractorExtract, 10_000m) with
            {
                RetentionAmount = 10_000m,
                NetPayable = 0m,
            };
            var entry = ConvertOk(NewBridge(), movement);
            Assert.Equal(2, entry.Lines.Count);
            Assert.All(entry.Lines, l => Assert.True(l.Debit + l.Credit > 0m));
        }

        [Fact]
        public void ContractorExtract_NetMismatchOrOverWithheld_Rejected()
        {
            var bridge = NewBridge();
            var mismatch = Supplier("EXT-3",
                ShadowMovementKind.ContractorExtract, 100_000m) with
            {
                RetentionAmount = 5_000m,
                NetPayable = 94_000m,
            };
            Assert.False(bridge.TryConvert(mismatch, out _, out var errors));
            Assert.Contains(errors, e => e.Contains("لا تسوية صامتة"));

            var over = Supplier("EXT-4",
                ShadowMovementKind.ContractorExtract, 10_000m) with
            {
                RetentionAmount = 9_000m,
                DeductionAmount = 2_000m,
            };
            Assert.False(bridge.TryConvert(over, out _, out var overErrors));
            Assert.Contains(overErrors, e => e.Contains("أكبر من إجمالي"));
        }

        // ---------- الخزينة والمصروف ----------

        [Fact]
        public void TreasuryReceiptPaymentAndTransfer_UseChannelAccounts()
        {
            var bridge = NewBridge();
            var receipt = ConvertOk(bridge, new ShadowOperationalMovement(
                "TR-1", Jan10, ShadowMovementKind.TreasuryReceipt, 7_500m,
                CounterAccountCode: "4104"));
            Assert.Equal("1101", receipt.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("4104", receipt.Lines.Single(l => l.Credit > 0m).AccountCode);

            var payment = ConvertOk(bridge, new ShadowOperationalMovement(
                "TR-2", Jan10, ShadowMovementKind.TreasuryPayment, 2_000m,
                CostCenterRef: "المكتب", CounterAccountCode: "5103",
                Channel: ShadowCashChannel.Bank));
            Assert.Equal("5103", payment.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("1102", payment.Lines.Single(l => l.Credit > 0m).AccountCode);

            var transfer = ConvertOk(bridge, new ShadowOperationalMovement(
                "TR-3", Jan10, ShadowMovementKind.TreasuryTransfer, 25_000m,
                Channel: ShadowCashChannel.Cash,
                DestinationChannel: ShadowCashChannel.Bank));
            Assert.Equal("1102", transfer.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("1101", transfer.Lines.Single(l => l.Credit > 0m).AccountCode);
        }

        [Fact]
        public void Treasury_WithoutCounterOrSameChannelTransfer_Rejected()
        {
            var bridge = NewBridge();
            Assert.False(bridge.TryConvert(new ShadowOperationalMovement(
                "TR-4", Jan10, ShadowMovementKind.TreasuryReceipt, 100m),
                out _, out var noCounter));
            Assert.Contains(noCounter, e => e.Contains("حسابًا مقابلًا"));

            Assert.False(bridge.TryConvert(new ShadowOperationalMovement(
                "TR-5", Jan10, ShadowMovementKind.TreasuryTransfer, 100m,
                Channel: ShadowCashChannel.Cash,
                DestinationChannel: ShadowCashChannel.Cash),
                out _, out var sameChannel));
            Assert.Contains(sameChannel, e => e.Contains("نفسها"));
        }

        [Fact]
        public void ExpensePayment_DefaultAndCounterOverride()
        {
            var bridge = NewBridge();
            var byDefault = ConvertOk(bridge, new ShadowOperationalMovement(
                "EXP-1", Jan10, ShadowMovementKind.ExpensePayment, 1_200m,
                CostCenterRef: "المكتب"));
            Assert.Equal("5107",
                byDefault.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("1101",
                byDefault.Lines.Single(l => l.Credit > 0m).AccountCode);

            var rent = ConvertOk(bridge, new ShadowOperationalMovement(
                "EXP-2", Jan10, ShadowMovementKind.ExpensePayment, 6_100m,
                CostCenterRef: "المكتب", CounterAccountCode: "5102",
                Channel: ShadowCashChannel.Bank));
            Assert.Equal("5102", rent.Lines.Single(l => l.Debit > 0m).AccountCode);
            Assert.Equal("1102", rent.Lines.Single(l => l.Credit > 0m).AccountCode);
        }

        // ---------- القواعد المؤرخة ----------

        [Fact]
        public void DatedRules_MovementDateSelectsVersion_PastNotRewritten()
        {
            var rules = ShadowPostingBridge
                .DefaultRules(new DateOnly(2026, 1, 1))
                .Select(r => r.Kind == ShadowMovementKind.ExpensePayment
                    ? r with { EffectiveTo = Jul1 }
                    : r)
                .Append(new ShadowPostingRule(
                    ShadowMovementKind.ExpensePayment, Jul1, "5103", "1101"))
                .ToList();
            var bridge = NewBridge(rules);

            var before = ConvertOk(bridge, new ShadowOperationalMovement(
                "EXP-OLD", Jul1.AddDays(-1), ShadowMovementKind.ExpensePayment,
                100m, CostCenterRef: "المكتب"));
            Assert.Equal("5107",
                before.Lines.Single(l => l.Debit > 0m).AccountCode);

            var after = ConvertOk(bridge, new ShadowOperationalMovement(
                "EXP-NEW", Jul1, ShadowMovementKind.ExpensePayment,
                100m, CostCenterRef: "المكتب"));
            Assert.Equal("5103",
                after.Lines.Single(l => l.Debit > 0m).AccountCode);
        }

        [Fact]
        public void DatedRules_BeforeAnyRule_RejectedWithDate()
        {
            var bridge = NewBridge();
            Assert.False(bridge.TryConvert(new ShadowOperationalMovement(
                "EXP-EARLY", new DateOnly(2025, 12, 31),
                ShadowMovementKind.ExpensePayment, 100m,
                CostCenterRef: "المكتب"), out _, out var errors));
            Assert.Contains(errors, e => e.Contains("لا توجد قاعدة ترحيل سارية"));
        }

        [Fact]
        public void RuleValidation_OverlapWrongControlAndUnknownAccount_Rejected()
        {
            var chart = GlChartOfAccounts.DefaultProposedChart();

            var overlapping = ShadowPostingBridge
                .DefaultRules(new DateOnly(2026, 1, 1))
                .Append(new ShadowPostingRule(
                    ShadowMovementKind.ExpensePayment,
                    new DateOnly(2026, 6, 1), "5103", "1101"))
                .ToList();
            Assert.False(ShadowPostingBridge.TryCreate(
                chart, overlapping, out _, out var overlapErrors));
            Assert.Contains(overlapErrors, e => e.Contains("متداخلتان"));

            // تحصيل عميل يمس رقابي الموردين: توجيه خاطئ مرفوض عند الإنشاء.
            var wrongControl = ShadowPostingBridge
                .DefaultRules(new DateOnly(2026, 1, 1))
                .Select(r => r.Kind == ShadowMovementKind.ClientReceipt
                    ? r with { CreditAccountCode = "2101" }
                    : r)
                .ToList();
            Assert.False(ShadowPostingBridge.TryCreate(
                chart, wrongControl, out _, out var controlErrors));
            Assert.Contains(controlErrors, e => e.Contains("الرقابي لدفتر العملاء"));

            var unknown = ShadowPostingBridge
                .DefaultRules(new DateOnly(2026, 1, 1))
                .Select(r => r.Kind == ShadowMovementKind.ExpensePayment
                    ? r with { DebitAccountCode = "9999" }
                    : r)
                .ToList();
            Assert.False(ShadowPostingBridge.TryCreate(
                chart, unknown, out _, out var unknownErrors));
            Assert.Contains(unknownErrors, e => e.Contains("غير موجود"));
        }

        // ---------- سلامة الأرقام القائمة ----------

        [Fact]
        public void BadAmountsMissingDimensionsAndControlCounter_Rejected()
        {
            var bridge = NewBridge();

            Assert.False(bridge.TryConvert(
                Client("BAD-1", ShadowMovementKind.ClientReceipt, 100.001m),
                out _, out var scale));
            Assert.Contains(scale, e => e.Contains("منزلتين"));

            Assert.False(bridge.TryConvert(
                Client("BAD-2", ShadowMovementKind.ClientReceipt, -100m),
                out _, out var negative));
            Assert.Contains(negative, e => e.Contains("موجبًا"));

            Assert.False(bridge.TryConvert(new ShadowOperationalMovement(
                "BAD-3", Jan10, ShadowMovementKind.ClientReceipt, 100m,
                ProjectRef: "قطعة 141"), out _, out var noClient));
            Assert.Contains(noClient, e => e.Contains("العميل"));

            // حساب مقابل رقابي ممنوع: حركته من دفتره وحده.
            Assert.False(bridge.TryConvert(
                Supplier("BAD-4", ShadowMovementKind.SupplierInvoice, 100m)
                    with { CounterAccountCode = "1103" },
                out _, out var controlCounter));
            Assert.Contains(controlCounter, e => e.Contains("رقابي"));

            // مكونات مستخلص على نوع آخر مرفوضة.
            Assert.False(bridge.TryConvert(
                Client("BAD-5", ShadowMovementKind.ClientReceipt, 100m)
                    with { RetentionAmount = 10m },
                out _, out var stray));
            Assert.Contains(stray, e => e.Contains("مكونات مستخلص فقط"));
        }

        [Fact]
        public void Batch_DuplicateSourceRefRejected_OthersConvert_MovementUnchanged()
        {
            var bridge = NewBridge();
            var fee = Client("LIC-9", ShadowMovementKind.ClientFeeAccrual, 40_000m);
            var receipt = Client("RCPT-9", ShadowMovementKind.ClientReceipt, 40_000m);
            var result = bridge.ConvertBatch(new[] { fee, receipt, receipt });

            Assert.False(result.AllConverted);
            Assert.Equal(2, result.Entries.Count);
            Assert.Contains("RCPT-9", result.ErrorsBySourceRef.Keys);
            Assert.Contains(result.ErrorsBySourceRef["RCPT-9"],
                e => e.Contains("مكرر"));
            // الحركة المصدر كما هي: المبلغ والمرجع لم يتغيرا.
            Assert.Equal(40_000m, fee.Amount);
            Assert.Equal("LIC-9", fee.SourceRef);
        }

        [Fact]
        public void ShadowEntries_PostIntoLedger_TrialBalanceZero_ControlsMatch()
        {
            var bridge = NewBridge();
            var movements = new[]
            {
                Client("LIC-10", ShadowMovementKind.ClientFeeAccrual, 50_000m),
                Client("RCPT-10", ShadowMovementKind.ClientReceipt, 20_000m),
                Supplier("EXT-10", ShadowMovementKind.ContractorExtract,
                    100_000m) with { RetentionAmount = 5_000m },
                Supplier("PAY-10", ShadowMovementKind.SupplierPayment, 60_000m),
                new ShadowOperationalMovement("EXP-10", Jan10,
                    ShadowMovementKind.ExpensePayment, 1_200m,
                    CostCenterRef: "المكتب"),
            };
            var result = bridge.ConvertBatch(movements);
            Assert.True(result.AllConverted,
                string.Join("؛ ", result.ErrorsBySourceRef
                    .SelectMany(kv => kv.Value)));

            var ledger = new GlLedger(GlChartOfAccounts.DefaultProposedChart());
            foreach (var draft in result.Entries)
                Assert.True(ledger.TryPost(draft, out _, out var errors),
                    string.Join("؛ ", errors));

            Assert.Equal(0m, ledger.TrialBalance().Values.Sum());
            // رقابي العملاء = أتعاب مستحقة − محصّل، كما في التشغيل.
            Assert.Equal(30_000m, ledger.SignedBalance("1103"));
            // رقابي الموردين دائن بصافي المستخلص ومحتجه ناقص السداد.
            Assert.Equal(-40_000m, ledger.SignedBalance("2101"));
            Assert.Equal(100_000m, ledger.SignedBalance("5104"));
        }
    }
}
