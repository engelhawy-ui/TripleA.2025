using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مسار الضرائب: أكواد مؤرخة بنسب مدخلة صراحة
    /// (النسب هنا قيم اختبار اعتباطية مدخلة في الكتالوج، ليست
    /// نسبًا قانونية)، حساب قيمة مضافة وخصم منبع، وتقرير فترة.
    /// لا نسبة افتراضية في أي مسار: غياب نسخة سارية رفض صريح.
    /// </summary>
    public class Plan4TaxTests
    {
        private static DateOnly D(int year, int month, int day) =>
            new(year, month, day);

        private static TaxCodeCatalog Catalog() => new(new[]
        {
            new DatedTaxCode(
                "VAT-A", "قيمة مضافة أ", Plan4TaxKind.Vat, 7.5m,
                D(2026, 1, 1), D(2026, 6, 30), "مرجع إدخال اختباري"),
            new DatedTaxCode(
                "VAT-A", "قيمة مضافة أ", Plan4TaxKind.Vat, 12.25m,
                D(2026, 7, 1)),
            new DatedTaxCode(
                "VAT-ZERO", "قيمة مضافة صفرية مدخلة", Plan4TaxKind.Vat,
                0m, D(2026, 1, 1)),
            new DatedTaxCode(
                "WHT-A", "خصم منبع أ", Plan4TaxKind.Withholding, 2.5m,
                D(2026, 1, 1))
        });

        // ---------- الأكواد المؤرخة ----------

        [Fact]
        public void Resolve_RateChange_BoundariesInclusiveAndOpenEnded()
        {
            var catalog = Catalog();
            Assert.True(catalog.IsValid, string.Join(";", catalog.Errors));

            Assert.Equal(7.5m,
                catalog.Resolve("VAT-A", D(2026, 1, 1)).TaxCode!.RatePercent);
            Assert.Equal(7.5m,
                catalog.Resolve("vat-a", D(2026, 6, 30)).TaxCode!.RatePercent);
            Assert.Equal(12.25m,
                catalog.Resolve("VAT-A", D(2026, 7, 1)).TaxCode!.RatePercent);
            // نسخة مفتوحة النهاية تبقى سارية بعد سنوات.
            Assert.Equal(12.25m,
                catalog.Resolve("VAT-A", D(2028, 5, 1)).TaxCode!.RatePercent);
        }

        [Fact]
        public void Resolve_BeforeFirstVersion_FailsWithoutInventedRate()
        {
            var catalog = Catalog();

            var before = catalog.Resolve("VAT-A", D(2025, 12, 31));
            Assert.False(before.Success);
            Assert.Equal("code-not-effective", before.ErrorCode);
            Assert.Null(before.TaxCode);

            Assert.Equal("code-unknown",
                catalog.Resolve("NOPE", D(2026, 3, 1)).ErrorCode);
            Assert.Equal("code-empty",
                catalog.Resolve("  ", D(2026, 3, 1)).ErrorCode);
        }

        [Fact]
        public void Resolve_GapBetweenVersions_Fails()
        {
            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode("G", "كود بفجوة", Plan4TaxKind.Vat, 5m,
                    D(2026, 1, 1), D(2026, 1, 31)),
                new DatedTaxCode("G", "كود بفجوة", Plan4TaxKind.Vat, 6m,
                    D(2026, 3, 1))
            });
            Assert.True(catalog.IsValid, string.Join(";", catalog.Errors));

            var inGap = catalog.Resolve("G", D(2026, 2, 15));
            Assert.False(inGap.Success);
            Assert.Equal("code-not-effective", inGap.ErrorCode);
        }

        [Fact]
        public void Catalog_OverlappingVersions_Invalid()
        {
            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode("X", "س", Plan4TaxKind.Vat, 5m,
                    D(2026, 1, 1), D(2026, 6, 30)),
                new DatedTaxCode("x", "س", Plan4TaxKind.Vat, 6m,
                    D(2026, 6, 30))
            });

            Assert.False(catalog.IsValid);
            Assert.Contains(catalog.Errors, e => e.Contains("متداخلتان"));
            Assert.Equal("catalog-invalid",
                catalog.Resolve("X", D(2026, 3, 1)).ErrorCode);
        }

        [Fact]
        public void Catalog_InvalidDefinitions_CollectedInArabic()
        {
            var kindChange = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode("K", "ك", Plan4TaxKind.Vat, 5m,
                    D(2026, 1, 1), D(2026, 6, 30)),
                new DatedTaxCode("K", "ك", Plan4TaxKind.Withholding, 5m,
                    D(2026, 7, 1))
            });
            Assert.Contains(kindChange.Errors, e => e.Contains("تغيّر نوعه"));

            var bad = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode("B1", "", Plan4TaxKind.Vat, 101m,
                    D(2026, 1, 1)),
                new DatedTaxCode("B2", "ب", Plan4TaxKind.Vat, -1m,
                    D(2026, 6, 1), D(2026, 1, 1)),
                new DatedTaxCode(" ", "ب", Plan4TaxKind.Vat, 5m,
                    D(2026, 1, 1))
            });
            Assert.False(bad.IsValid);
            Assert.Contains(bad.Errors, e => e.Contains("الاسم فارغ"));
            Assert.Contains(bad.Errors, e => e.Contains("خارج المدى"));
            Assert.Contains(bad.Errors, e => e.Contains("قبل تاريخ بدئه"));
            Assert.Contains(bad.Errors, e => e.Contains("رمز فارغ"));
        }

        // ---------- حساب القيمة المضافة ----------

        [Fact]
        public void VatExclusive_UsesRateEffectiveOnDate()
        {
            var catalog = Catalog();

            var first = Plan4TaxCalculator.CalculateVatExclusive(
                catalog, "VAT-A", D(2026, 3, 1), 1000m);
            Assert.True(first.Success, first.ErrorMessage);
            Assert.Equal(7.5m, first.Value!.RatePercent);
            Assert.Equal(75m, first.Value.TaxAmount);
            Assert.Equal(1075m, first.Value.GrossAmount);
            Assert.False(first.Value.BaseWasInclusive);

            var second = Plan4TaxCalculator.CalculateVatExclusive(
                catalog, "VAT-A", D(2026, 8, 1), 1000m);
            Assert.Equal(12.25m, second.Value!.RatePercent);
            Assert.Equal(122.50m, second.Value.TaxAmount);
            Assert.Equal(1122.50m, second.Value.GrossAmount);
        }

        [Fact]
        public void VatExclusive_ExplicitZeroRate_IsZeroNotAssumed()
        {
            var result = Plan4TaxCalculator.CalculateVatExclusive(
                Catalog(), "VAT-ZERO", D(2026, 3, 1), 500m);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(0m, result.Value!.RatePercent);
            Assert.Equal(0m, result.Value.TaxAmount);
            Assert.Equal(500m, result.Value.GrossAmount);
        }

        [Fact]
        public void VatExclusive_RoundingHalfAwayFromZero_BothSigns()
        {
            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode("R", "تقريب", Plan4TaxKind.Vat, 10m,
                    D(2026, 1, 1))
            });

            var positive = Plan4TaxCalculator.CalculateVatExclusive(
                catalog, "R", D(2026, 2, 1), 10.05m);
            Assert.Equal(1.01m, positive.Value!.TaxAmount);
            Assert.Equal(11.06m, positive.Value.GrossAmount);

            var credit = Plan4TaxCalculator.CalculateVatExclusive(
                catalog, "R", D(2026, 2, 1), -10.05m);
            Assert.Equal(-1.01m, credit.Value!.TaxAmount);
            Assert.Equal(-11.06m, credit.Value.GrossAmount);
        }

        [Fact]
        public void VatInclusive_ExtractsBaseAndTaxSummingToGross()
        {
            var catalog = Catalog();

            var exact = Plan4TaxCalculator.CalculateVatInclusive(
                catalog, "VAT-A", D(2026, 3, 1), 1075m);
            Assert.True(exact.Success, exact.ErrorMessage);
            Assert.Equal(1000m, exact.Value!.BaseAmount);
            Assert.Equal(75m, exact.Value.TaxAmount);
            Assert.True(exact.Value.BaseWasInclusive);

            var awkward = Plan4TaxCalculator.CalculateVatInclusive(
                catalog, "VAT-A", D(2026, 3, 1), 100m);
            Assert.Equal(93.02m, awkward.Value!.BaseAmount);
            Assert.Equal(6.98m, awkward.Value.TaxAmount);
            Assert.Equal(100m,
                awkward.Value.BaseAmount + awkward.Value.TaxAmount);
        }

        // ---------- حساب خصم المنبع والمستند ----------

        [Fact]
        public void Withholding_CalculatesWithheldAndNet_BothSigns()
        {
            var catalog = Catalog();

            var result = Plan4TaxCalculator.CalculateWithholding(
                catalog, "WHT-A", D(2026, 3, 1), 4000m);
            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(2.5m, result.Value!.RatePercent);
            Assert.Equal(100m, result.Value.WithheldAmount);
            Assert.Equal(3900m, result.Value.NetAmount);

            var correction = Plan4TaxCalculator.CalculateWithholding(
                catalog, "WHT-A", D(2026, 3, 1), -4000m);
            Assert.Equal(-100m, correction.Value!.WithheldAmount);
            Assert.Equal(-3900m, correction.Value.NetAmount);
        }

        [Fact]
        public void Calculator_KindMismatch_Rejected()
        {
            var catalog = Catalog();

            Assert.Equal("code-kind-mismatch",
                Plan4TaxCalculator.CalculateWithholding(
                    catalog, "VAT-A", D(2026, 3, 1), 100m).ErrorCode);
            Assert.Equal("code-kind-mismatch",
                Plan4TaxCalculator.CalculateVatExclusive(
                    catalog, "WHT-A", D(2026, 3, 1), 100m).ErrorCode);
            Assert.Equal("code-not-effective",
                Plan4TaxCalculator.CalculateVatExclusive(
                    catalog, "VAT-A", D(2025, 1, 1), 100m).ErrorCode);
        }

        [Fact]
        public void Document_VatPlusWithholding_ExplicitWithholdingBase()
        {
            // أساس الخصم (800) مختلف عمدًا عن أساس القيمة
            // المضافة (1000): لا قاعدة مفترضة لأساس الخصم.
            var result = Plan4TaxCalculator.CalculateDocument(
                Catalog(), D(2026, 3, 1),
                vatCode: "VAT-A", vatBaseAmount: 1000m,
                withholdingCode: "WHT-A", withholdingBaseAmount: 800m);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(75m, result.Value!.Vat!.TaxAmount);
            Assert.Equal(20m, result.Value.Withholding!.WithheldAmount);
            Assert.Equal(1075m, result.Value.AmountBeforeWithholding);
            Assert.Equal(1055m, result.Value.NetPayable);
        }

        [Fact]
        public void Document_SingleSide_AndValidation()
        {
            var catalog = Catalog();

            var withholdingOnly = Plan4TaxCalculator.CalculateDocument(
                catalog, D(2026, 3, 1),
                withholdingCode: "WHT-A", withholdingBaseAmount: 4000m);
            Assert.True(withholdingOnly.Success,
                withholdingOnly.ErrorMessage);
            Assert.Null(withholdingOnly.Value!.Vat);
            Assert.Equal(3900m, withholdingOnly.Value.NetPayable);

            var vatOnly = Plan4TaxCalculator.CalculateDocument(
                catalog, D(2026, 3, 1),
                vatCode: "VAT-A", vatBaseAmount: 1000m);
            Assert.Null(vatOnly.Value!.Withholding);
            Assert.Equal(1075m, vatOnly.Value.NetPayable);

            Assert.Equal("document-empty",
                Plan4TaxCalculator.CalculateDocument(
                    catalog, D(2026, 3, 1)).ErrorCode);
            Assert.Equal("vat-base-mismatch",
                Plan4TaxCalculator.CalculateDocument(
                    catalog, D(2026, 3, 1), vatCode: "VAT-A").ErrorCode);
            Assert.Equal("withholding-base-mismatch",
                Plan4TaxCalculator.CalculateDocument(
                    catalog, D(2026, 3, 1),
                    withholdingBaseAmount: 100m).ErrorCode);
        }

        // ---------- تقرير الفترة ----------

        [Fact]
        public void PeriodReport_TotalsGroupsAndExcludedOutside()
        {
            var entries = new List<TaxPeriodEntry>
            {
                new("out-2", D(2026, 8, 1), TaxEntryDirection.VatOutput,
                    "VAT-A", 10000m),
                new("out-1", D(2026, 2, 1), TaxEntryDirection.VatOutput,
                    "VAT-A", 10000m),
                new("in-1", D(2026, 2, 15), TaxEntryDirection.VatInput,
                    "VAT-A", 4000m),
                new("in-2", D(2026, 2, 20), TaxEntryDirection.VatInput,
                    "VAT-A", 2000m, InputVatRecoverable: false),
                new("w-1", D(2026, 3, 1), TaxEntryDirection.Withholding,
                    "WHT-A", 8000m),
                // خارج الفترة وكوده غير سارٍ حينها: يُستبعد فقط.
                new("old", D(2025, 12, 31), TaxEntryDirection.VatOutput,
                    "VAT-A", 9999m)
            };

            var report = Plan4TaxPeriodReportBuilder.Build(
                Catalog(), entries, D(2026, 1, 1), D(2026, 12, 31));

            Assert.True(report.IsValid, string.Join(";", report.Errors));
            Assert.Equal(5, report.IncludedCount);
            Assert.Equal(1, report.ExcludedOutsidePeriodCount);

            Assert.Equal(20000m, report.VatOutputBase);
            Assert.Equal(1975m, report.VatOutputTax);
            Assert.Equal(6000m, report.VatInputBase);
            Assert.Equal(300m, report.VatInputTaxRecoverable);
            Assert.Equal(150m, report.VatInputTaxNonRecoverable);
            Assert.Equal(1675m, report.NetVat);
            Assert.Equal(1675m, report.VatPayable);
            Assert.Equal(0m, report.VatCreditCarriedForward);
            Assert.Equal(8000m, report.WithholdingBase);
            Assert.Equal(200m, report.WithholdingTotal);

            // تغيّر النسبة داخل الفترة: مجموعتا مخرجات منفصلتان،
            // والمدخلات منقسمة بقابلية الخصم.
            var outputGroups = report.Groups
                .Where(g => g.Direction == TaxEntryDirection.VatOutput)
                .ToList();
            Assert.Equal(2, outputGroups.Count);
            Assert.Equal(7.5m, outputGroups[0].RatePercent);
            Assert.Equal(750m, outputGroups[0].TaxTotal);
            Assert.Equal(12.25m, outputGroups[1].RatePercent);
            Assert.Equal(1225m, outputGroups[1].TaxTotal);
            Assert.Equal(5, report.Groups.Count);

            // الأسطر مرتبة بالتاريخ وبلقطة سريان النسبة.
            Assert.Equal("out-1", report.Lines[0].EntryId);
            Assert.Equal(D(2026, 1, 1), report.Lines[0].EffectiveFrom);
            Assert.Equal(D(2026, 6, 30), report.Lines[0].EffectiveTo);
            var withholdingLine = report.Lines
                .Single(l => l.EntryId == "w-1");
            Assert.Equal(7800m, withholdingLine.AmountAfterTax);
        }

        [Fact]
        public void PeriodReport_CreditNoteAndNegativeNet_CarriedForward()
        {
            var entries = new List<TaxPeriodEntry>
            {
                new("out", D(2026, 1, 10), TaxEntryDirection.VatOutput,
                    "VAT-A", 1000m),
                new("credit", D(2026, 1, 20), TaxEntryDirection.VatOutput,
                    "VAT-A", -200m),
                new("in", D(2026, 1, 25), TaxEntryDirection.VatInput,
                    "VAT-A", 4000m)
            };

            var report = Plan4TaxPeriodReportBuilder.Build(
                Catalog(), entries, D(2026, 1, 1), D(2026, 1, 31));

            Assert.True(report.IsValid, string.Join(";", report.Errors));
            Assert.Equal(800m, report.VatOutputBase);
            Assert.Equal(60m, report.VatOutputTax);
            Assert.Equal(-240m, report.NetVat);
            Assert.Equal(0m, report.VatPayable);
            Assert.Equal(240m, report.VatCreditCarriedForward);
        }

        [Fact]
        public void PeriodReport_InvalidEntries_StopWholeReport()
        {
            var catalog = Catalog();

            var unknown = Plan4TaxPeriodReportBuilder.Build(
                catalog,
                new List<TaxPeriodEntry>
                {
                    new("a", D(2026, 2, 1), TaxEntryDirection.VatOutput,
                        "VAT-A", 1000m),
                    new("b", D(2026, 2, 2), TaxEntryDirection.VatOutput,
                        "MISSING", 1000m)
                },
                D(2026, 1, 1), D(2026, 12, 31));
            Assert.False(unknown.IsValid);
            Assert.Empty(unknown.Lines);
            Assert.Equal(0m, unknown.NetVat);
            Assert.Contains(unknown.Errors, e => e.Contains("MISSING"));

            var duplicate = Plan4TaxPeriodReportBuilder.Build(
                catalog,
                new List<TaxPeriodEntry>
                {
                    new("a", D(2026, 2, 1), TaxEntryDirection.VatOutput,
                        "VAT-A", 1000m),
                    new("a", D(2026, 2, 2), TaxEntryDirection.VatOutput,
                        "VAT-A", 1000m)
                },
                D(2026, 1, 1), D(2026, 12, 31));
            Assert.Contains(duplicate.Errors, e => e.Contains("مكررة"));

            var wrongKind = Plan4TaxPeriodReportBuilder.Build(
                catalog,
                new List<TaxPeriodEntry>
                {
                    new("w", D(2026, 2, 1), TaxEntryDirection.Withholding,
                        "VAT-A", 1000m)
                },
                D(2026, 1, 1), D(2026, 12, 31));
            Assert.False(wrongKind.IsValid);

            var nonRecoverableOutput = Plan4TaxPeriodReportBuilder.Build(
                catalog,
                new List<TaxPeriodEntry>
                {
                    new("o", D(2026, 2, 1), TaxEntryDirection.VatOutput,
                        "VAT-A", 1000m, InputVatRecoverable: false)
                },
                D(2026, 1, 1), D(2026, 12, 31));
            Assert.Contains(nonRecoverableOutput.Errors,
                e => e.Contains("مدخلات"));

            var badPeriod = Plan4TaxPeriodReportBuilder.Build(
                catalog, new List<TaxPeriodEntry>(),
                D(2026, 12, 31), D(2026, 1, 1));
            Assert.False(badPeriod.IsValid);
        }

        [Fact]
        public void PeriodReport_EmptyPeriod_ValidZeros()
        {
            var report = Plan4TaxPeriodReportBuilder.Build(
                Catalog(), new List<TaxPeriodEntry>(),
                D(2026, 1, 1), D(2026, 1, 31));

            Assert.True(report.IsValid, string.Join(";", report.Errors));
            Assert.Equal(0, report.IncludedCount);
            Assert.Equal(0m, report.NetVat);
            Assert.Equal(0m, report.WithholdingTotal);
            Assert.Empty(report.Groups);
        }
    }
}
