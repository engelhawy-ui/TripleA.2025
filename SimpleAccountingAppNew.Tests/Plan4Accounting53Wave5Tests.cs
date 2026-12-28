using System;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمة 53 موجة 5: سد فجوات العملات/الضرائب
    /// داخل GL الظلي فوق موجات 1–3 بلا تكرارها: تسوية بعد
    /// إعادة تقييم غير معكوسة بلا حساب مزدوج (مطابقة
    /// إجمالي الربح/الخسارة مع فرق سعر الاعتراف)، تسويات
    /// جزئية وأسطر ضريبة متعددة على المستند نفسه بمرجع
    /// حدث مميز، إعادة تقييم بتاريخ إقفال شهر فعلي، كود
    /// عملة ISO، قيم enum غير معرّفة مرفوضة لا منقلبة
    /// صامتًا، فيض decimal خطأ معلن لا استثناء، حدود
    /// معرّف/وصف التخزين، وعكس العكس ممنوع. كل الأسعار
    /// والنسب وهمية مدخلة صراحة؛ لا بناء/تشغيل في مهمة
    /// الكتابة (لا بناء بالمهمة).
    /// </summary>
    public class Plan4Accounting53Wave5Tests
    {
        private static readonly DateOnly Jan31 = new(2026, 1, 31);
        private static readonly DateOnly Feb15 = new(2026, 2, 15);
        private static GlChartOfAccounts Chart =>
            GlChartOfAccounts.DefaultProposedChart();

        private static void Post(GlLedger ledger, GlJournalEntry entry)
        {
            Assert.True(
                ledger.TryPost(entry, out _, out var errors),
                string.Join("؛ ", errors));
        }

        [Fact]
        public void Fx_SettlementAfterRevaluation_NoDoubleCount()
        {
            // أصل: اعتراف 1000×48=48000، إقفال يناير 49
            // (+1000)، تسوية فبراير 50 مقابل دفتري 49000
            // (+1000). الإجمالي 2000 = (50-48)×1000 بالضبط؛
            // قياس التسوية بسعر الاعتراف كان سيعطي 3000.
            var reval = ForeignCurrencyTaxPosting
                .MonthEndRevaluation(
                    Chart, "BANK-USD-9", Jan31, "USD",
                    1_000m, 48_000m, 49m, "1102",
                    rateSourceRef: "سعر إقفال وهمي-1");
            Assert.True(reval.Success,
                string.Join("؛ ", reval.Errors));
            Assert.Equal(1_000m, reval.DifferenceEgp);
            Assert.Contains(
                "مصدر السعر: سعر إقفال وهمي-1",
                reval.Entry!.Description);

            var settled = ForeignCurrencyTaxPosting
                .RealizedDifferenceFromCarrying(
                    Chart, "BANK-USD-9", Feb15, "USD",
                    1_000m, 49_000m, 50m, "1102");
            Assert.True(settled.Success,
                string.Join("؛ ", settled.Errors));
            Assert.Equal(1_000m, settled.DifferenceEgp);
            Assert.Equal(
                2_000m,
                reval.DifferenceEgp + settled.DifferenceEgp);

            var ledger = new GlLedger(Chart);
            Post(ledger, reval.Entry!);
            Post(ledger, settled.Entry!);
            Assert.Equal(-2_000m, ledger.SignedBalance("4106"));
            Assert.Equal(2_000m, ledger.SignedBalance("1102"));
            Assert.Equal(
                0m, ledger.TrialBalance().Values.Sum());

            // التزام بالمرآة: ارتفاع السعر خسارة في الخطوتين.
            var dims = new GlDimensions(
                SupplierRef: "SUP-9", ProjectRef: "P-9");
            var liabReval = ForeignCurrencyTaxPosting
                .MonthEndRevaluation(
                    Chart, "SUP-USD-9", Jan31, "USD",
                    1_000m, 48_000m, 49m, "2101", dims,
                    side: FxMonetarySide.Liability);
            var liabSettled = ForeignCurrencyTaxPosting
                .RealizedDifferenceFromCarrying(
                    Chart, "SUP-USD-9", Feb15, "USD",
                    1_000m, 49_000m, 50m, "2101", dims,
                    side: FxMonetarySide.Liability);
            Assert.True(liabReval.Success,
                string.Join("؛ ", liabReval.Errors));
            Assert.True(liabSettled.Success,
                string.Join("؛ ", liabSettled.Errors));
            var liabLedger = new GlLedger(Chart);
            Post(liabLedger, liabReval.Entry!);
            Post(liabLedger, liabSettled.Entry!);
            Assert.Equal(2_000m, liabLedger.SignedBalance("5111"));
            Assert.Equal(-2_000m, liabLedger.SignedBalance("2101"));
            Assert.Equal(
                0m, liabLedger.TrialBalance().Values.Sum());
        }

        [Fact]
        public void Fx_PartialSettlements_OccurrenceRefsDistinct()
        {
            var first = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-USD-9", Feb15, "USD",
                    400m, 48m, 50m, "1102",
                    occurrenceRef: "P1");
            var second = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-USD-9", Feb15, "USD",
                    600m, 48m, 50m, "1102",
                    occurrenceRef: "P2");
            Assert.True(first.Success,
                string.Join("؛ ", first.Errors));
            Assert.True(second.Success,
                string.Join("؛ ", second.Errors));
            Assert.NotEqual(first.Entry!.Id, second.Entry!.Id);
            Assert.Equal(
                2_000m,
                first.DifferenceEgp + second.DifferenceEgp);

            var ledger = new GlLedger(Chart);
            Post(ledger, first.Entry!);
            Post(ledger, second.Entry!);
            Assert.Equal(-2_000m, ledger.SignedBalance("4106"));

            // بلا مرجع حدث يبقى المعرّف واحدًا قصدًا:
            // إعادة التشغيل نفسها لا ازدواج، والتسوية
            // الثانية المختلفة يجب أن تصرّح بمرجعها.
            var again = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-USD-9", Feb15, "USD",
                    400m, 48m, 50m, "1102");
            var again2 = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-USD-9", Feb15, "USD",
                    600m, 48m, 50m, "1102");
            Assert.Equal(again.Entry!.Id, again2.Entry!.Id);
        }

        [Fact]
        public void Fx_Guards_MonthEndIsoEnumOverflowLength()
        {
            // منتصف شهر ليس إقفالًا.
            var midMonth = ForeignCurrencyTaxPosting
                .MonthEndRevaluation(
                    Chart, "BANK-USD-9", Feb15, "USD",
                    1_000m, 48_000m, 49m, "1102");
            Assert.False(midMonth.Success);
            Assert.Null(midMonth.Entry);

            foreach (string bad in new[] { "US", "US1", "egp", "" })
            {
                var rejected = ForeignCurrencyTaxPosting
                    .RealizedDifference(
                        Chart, "INV-1", Feb15, bad,
                        100m, 48m, 50m, "1102");
                Assert.False(rejected.Success);
            }
            var normalized = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-1", Feb15, " usd ",
                    100m, 48m, 50m, "1102");
            Assert.True(normalized.Success,
                string.Join("؛ ", normalized.Errors));
            Assert.Contains("USD", normalized.Entry!.Description);

            var badSide = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-1", Feb15, "USD",
                    100m, 48m, 50m, "1102",
                    side: (FxMonetarySide)99);
            Assert.False(badSide.Success);

            var overflow = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "INV-1", Feb15, "USD",
                    decimal.MaxValue, 48m, 50m, "1102");
            Assert.False(overflow.Success);
            Assert.NotEmpty(overflow.Errors);

            var tooLong = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, new string('X', 80), Feb15, "USD",
                    100m, 48m, 50m, "1102");
            Assert.False(tooLong.Success);
            Assert.Null(tooLong.Entry);
        }

        [Fact]
        public void Tax_MultipleLines_OccurrenceDistinct_Audited()
        {
            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode(
                    "VAT-TEST", "قيمة مضافة وهمية",
                    Plan4TaxKind.Vat, 10m, new DateOnly(2026, 1, 1),
                    SourceReference: "نسبة اختبار لا قانونية")
            });
            var line1 = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "VAT-TEST", "FEE-9",
                Feb15, 10_000m, TaxPostingDirection.VatOutput,
                "1101", occurrenceRef: "L1");
            var line2 = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "VAT-TEST", "FEE-9",
                Feb15, 4_000m, TaxPostingDirection.VatOutput,
                "1101", occurrenceRef: "L2");
            Assert.True(line1.Success,
                string.Join("؛ ", line1.Errors));
            Assert.True(line2.Success,
                string.Join("؛ ", line2.Errors));
            Assert.NotEqual(line1.Entry!.Id, line2.Entry!.Id);
            Assert.Contains("وعاء 10000.00×10%",
                line1.Entry!.Description);

            var ledger = new GlLedger(Chart);
            Post(ledger, line1.Entry!);
            Post(ledger, line2.Entry!);
            // مطابقة GL: مستحق المخرجات = مجموع السطرين.
            Assert.Equal(-1_400m, ledger.SignedBalance("2109"));
            Assert.Equal(
                0m, ledger.TrialBalance().Values.Sum());

            var badDirection = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "VAT-TEST", "FEE-9",
                Feb15, 10_000m, (TaxPostingDirection)99, "1101");
            Assert.False(badDirection.Success);

            var overflow = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "VAT-TEST", "FEE-9",
                Feb15, decimal.MaxValue,
                TaxPostingDirection.VatOutput, "1101");
            Assert.False(overflow.Success);
            Assert.NotEmpty(overflow.Errors);
        }

        [Fact]
        public void FxReversal_OfReversalRefused_ShortId()
        {
            var reval = ForeignCurrencyTaxPosting
                .MonthEndRevaluation(
                    Chart, "USD-9", Jan31, "USD",
                    100m, 4_800m, 50m, "1101");
            Assert.True(reval.Success,
                string.Join("؛ ", reval.Errors));
            var reversal = CutoverActivationEvidenceBuilder
                .RevaluationReversalDraft(reval.Entry!);
            Assert.NotNull(reversal);
            Assert.Equal(
                "FX-REVAL-REV-USD-9-202601", reversal!.Id);
            Assert.Equal(new DateOnly(2026, 2, 1), reversal.Date);
            Assert.Empty(reversal.Validate(Chart));
            Assert.Null(CutoverActivationEvidenceBuilder
                .RevaluationReversalDraft(reversal));
        }
    }
}
