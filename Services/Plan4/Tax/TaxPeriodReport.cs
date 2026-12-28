
namespace SimpleAccountingAppNew.Services.Plan4.Tax
{
    /// <summary>اتجاه سطر التقرير: مخرجات أو مدخلات أو خصم منبع.</summary>
    public enum TaxEntryDirection
    {
        VatOutput = 0,
        VatInput = 1,
        Withholding = 2
    }

    /// <summary>
    /// سطر حركة ضريبية لفترة: يشير إلى كود مؤرخ، وتُحلّ نسبته
    /// من نسخة الكود السارية في تاريخ السطر نفسه — لا نسبة على
    /// السطر ولا نسبة افتراضية. الأساس غير شامل القيمة المضافة
    /// لأسطرها، وهو أساس الخصم الصريح لأسطر خصم المنبع. الأساس
    /// السالب إشعار دائن/تصحيح يخفض اتجاهه.
    /// <see cref="InputVatRecoverable"/> للمدخلات فقط: غير
    /// القابلة للخصم تظهر منفصلة ولا تخفض صافي القيمة المضافة.
    /// </summary>
    public sealed record TaxPeriodEntry(
        string Id,
        DateOnly Date,
        TaxEntryDirection Direction,
        string TaxCode,
        decimal BaseAmount,
        bool InputVatRecoverable = true,
        string? CounterpartyName = null,
        string? Reference = null);

    /// <summary>
    /// سطر تقرير محلول بلقطة الكود والنسبة وفترة سريانها.
    /// AmountAfterTax: الشامل لأسطر القيمة المضافة، والصافي
    /// بعد الخصم لأسطر خصم المنبع.
    /// </summary>
    public sealed record TaxPeriodLine(
        string EntryId,
        DateOnly Date,
        TaxEntryDirection Direction,
        string Code,
        string CodeName,
        decimal RatePercent,
        DateOnly EffectiveFrom,
        DateOnly? EffectiveTo,
        decimal BaseAmount,
        decimal TaxAmount,
        decimal AmountAfterTax,
        bool InputVatRecoverable,
        string? CounterpartyName,
        string? Reference);

    /// <summary>
    /// تجميع فترة باتجاه وكود ونسخة سريان واحدة: تغيّر النسبة
    /// داخل الفترة يظهر مجموعتين منفصلتين لا متوسطًا مخترعًا.
    /// </summary>
    public sealed record TaxPeriodGroup(
        TaxEntryDirection Direction,
        string Code,
        string CodeName,
        decimal RatePercent,
        DateOnly EffectiveFrom,
        DateOnly? EffectiveTo,
        bool InputVatRecoverable,
        int EntryCount,
        decimal BaseTotal,
        decimal TaxTotal);

    /// <summary>
    /// تقرير فترة ضريبي موحّد. NetVat = ضريبة المخرجات −
    /// المدخلات القابلة للخصم؛ الموجب مستحق والسالب رصيد
    /// مرحّل ولا يظهران معًا. خصم المنبع مجمّع منفصلًا ولا
    /// يختلط بصافي القيمة المضافة. أي خطأ تحقق يوقف التقرير
    /// كله بأصفار وأسباب عربية حتى لا يُقدَّم رقم ناقص نهائيًا.
    /// </summary>
    public sealed record TaxPeriodReport(
        IReadOnlyList<string> Errors,
        DateOnly From,
        DateOnly To,
        IReadOnlyList<TaxPeriodLine> Lines,
        IReadOnlyList<TaxPeriodGroup> Groups,
        decimal VatOutputBase,
        decimal VatOutputTax,
        decimal VatInputBase,
        decimal VatInputTaxRecoverable,
        decimal VatInputTaxNonRecoverable,
        decimal NetVat,
        decimal VatPayable,
        decimal VatCreditCarriedForward,
        decimal WithholdingBase,
        decimal WithholdingTotal,
        int IncludedCount,
        int ExcludedOutsidePeriodCount)
    {
        public bool IsValid => Errors.Count == 0;
    }

    /// <summary>
    /// بناء تقرير الفترة من كتالوج أكواد مؤرخة وأسطر حركات.
    /// الأسطر خارج الفترة تُستبعد وتُعدّ دون حلّ أكوادها، فلا
    /// يكسر كود منتهٍ خارج الفترة تقريرًا سليمًا داخلها.
    /// </summary>
    public static class Plan4TaxPeriodReportBuilder
    {
        public static TaxPeriodReport Build(
            TaxCodeCatalog catalog,
            IReadOnlyList<TaxPeriodEntry> entries,
            DateOnly from, DateOnly to)
        {
            var errors = new List<string>();
            if (catalog == null)
                errors.Add("كتالوج الأكواد الضريبية غير موجود.");
            else if (!catalog.IsValid)
                errors.AddRange(catalog.Errors);
            if (entries == null)
                errors.Add("أسطر الحركات الضريبية غير موجودة.");
            if (from > to)
                errors.Add(
                    $"فترة التقرير غير صالحة: من {from:yyyy-MM-dd} "
                    + $"إلى {to:yyyy-MM-dd}.");

            if (entries != null && entries.Any(e => e == null))
                errors.Add("يوجد سطر حركة ضريبية فارغ.");

            var all = (entries ?? Array.Empty<TaxPeriodEntry>())
                .Where(e => e != null)
                .ToList();
            var included = all
                .Where(e => e.Date >= from && e.Date <= to)
                .ToList();
            int excluded = all.Count - included.Count;

            if (all.Any(e => string.IsNullOrWhiteSpace(e.Id)))
                errors.Add("يوجد سطر حركة ضريبية بلا معرف.");
            if (all.Where(e => !string.IsNullOrWhiteSpace(e.Id))
                   .GroupBy(e => e.Id.Trim(), StringComparer.Ordinal)
                   .Any(g => g.Count() > 1))
                errors.Add("معرفات أسطر الحركات الضريبية مكررة.");

            var lines = new List<TaxPeriodLine>();
            if (errors.Count == 0)
            {
                foreach (var entry in included
                             .OrderBy(e => e.Date)
                             .ThenBy(e => e.Id.Trim(),
                                 StringComparer.Ordinal))
                {
                    string label = $"السطر {entry.Id.Trim()}";
                    if (entry.Direction != TaxEntryDirection.VatInput
                        && !entry.InputVatRecoverable)
                    {
                        errors.Add(
                            $"{label}: عدم قابلية الخصم تخص مدخلات "
                            + "القيمة المضافة فقط.");
                        continue;
                    }

                    var expectedKind =
                        entry.Direction == TaxEntryDirection.Withholding
                            ? Plan4TaxKind.Withholding
                            : Plan4TaxKind.Vat;
                    var resolved = catalog!.Resolve(
                        entry.TaxCode, entry.Date, expectedKind);
                    if (!resolved.Success)
                    {
                        errors.Add($"{label}: {resolved.ErrorMessage}");
                        continue;
                    }

                    var taxCode = resolved.TaxCode!;
                    decimal baseAmount =
                        Plan4TaxMoney.Round2(entry.BaseAmount);
                    decimal tax = Plan4TaxMoney.Round2(
                        baseAmount * taxCode.RatePercent / 100m);
                    decimal afterTax =
                        entry.Direction == TaxEntryDirection.Withholding
                            ? Plan4TaxMoney.Round2(baseAmount - tax)
                            : Plan4TaxMoney.Round2(baseAmount + tax);

                    lines.Add(new TaxPeriodLine(
                        entry.Id.Trim(), entry.Date, entry.Direction,
                        taxCode.Code, taxCode.Name, taxCode.RatePercent,
                        taxCode.EffectiveFrom, taxCode.EffectiveTo,
                        baseAmount, tax, afterTax,
                        entry.InputVatRecoverable,
                        string.IsNullOrWhiteSpace(entry.CounterpartyName)
                            ? null
                            : entry.CounterpartyName.Trim(),
                        string.IsNullOrWhiteSpace(entry.Reference)
                            ? null
                            : entry.Reference.Trim()));
                }
            }

            if (errors.Count > 0)
            {
                return new TaxPeriodReport(
                    errors, from, to,
                    Array.Empty<TaxPeriodLine>(),
                    Array.Empty<TaxPeriodGroup>(),
                    0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m,
                    0, excluded);
            }

            decimal SumBase(Func<TaxPeriodLine, bool> filter) =>
                Plan4TaxMoney.Round2(
                    lines.Where(filter).Sum(l => l.BaseAmount));
            decimal SumTax(Func<TaxPeriodLine, bool> filter) =>
                Plan4TaxMoney.Round2(
                    lines.Where(filter).Sum(l => l.TaxAmount));

            decimal outputTax = SumTax(
                l => l.Direction == TaxEntryDirection.VatOutput);
            decimal inputRecoverable = SumTax(
                l => l.Direction == TaxEntryDirection.VatInput
                     && l.InputVatRecoverable);
            decimal inputNonRecoverable = SumTax(
                l => l.Direction == TaxEntryDirection.VatInput
                     && !l.InputVatRecoverable);
            decimal netVat =
                Plan4TaxMoney.Round2(outputTax - inputRecoverable);

            var groups = lines
                .GroupBy(l => (
                    l.Direction, l.Code, l.RatePercent,
                    l.EffectiveFrom, l.EffectiveTo,
                    l.InputVatRecoverable))
                .Select(g => new TaxPeriodGroup(
                    g.Key.Direction, g.Key.Code,
                    g.First().CodeName, g.Key.RatePercent,
                    g.Key.EffectiveFrom, g.Key.EffectiveTo,
                    g.Key.InputVatRecoverable,
                    g.Count(),
                    Plan4TaxMoney.Round2(g.Sum(l => l.BaseAmount)),
                    Plan4TaxMoney.Round2(g.Sum(l => l.TaxAmount))))
                .OrderBy(g => g.Direction)
                .ThenBy(g => g.Code, StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.EffectiveFrom)
                .ThenBy(g => g.RatePercent)
                .ToList();

            return new TaxPeriodReport(
                Array.Empty<string>(), from, to, lines, groups,
                SumBase(l => l.Direction == TaxEntryDirection.VatOutput),
                outputTax,
                SumBase(l => l.Direction == TaxEntryDirection.VatInput),
                inputRecoverable,
                inputNonRecoverable,
                netVat,
                netVat > 0m ? netVat : 0m,
                netVat < 0m ? -netVat : 0m,
                SumBase(l => l.Direction == TaxEntryDirection.Withholding),
                SumTax(l => l.Direction == TaxEntryDirection.Withholding),
                lines.Count, excluded);
        }
    }
}
