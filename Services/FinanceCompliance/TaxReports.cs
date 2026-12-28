
namespace SimpleAccountingAppNew.Services.FinanceCompliance
{
    /// <summary>اتجاه ضريبة القيمة المضافة: مخرجات بيع أو مدخلات شراء.</summary>
    public enum VatDirection
    {
        /// <summary>مخرجات: ضريبة محصلة على المبيعات/الخدمات.</summary>
        Output,
        /// <summary>مدخلات: ضريبة مدفوعة على المشتريات/المصروفات.</summary>
        Input
    }

    /// <summary>معاملة السطر ضريبيًا. النسبة نفسها مدخل دائمًا.</summary>
    public enum VatTreatment
    {
        /// <summary>خاضع بالنسبة المسجلة على السطر.</summary>
        Standard,
        /// <summary>خاضع بسعر صفر: أساسه ظاهر وضريبته صفر.</summary>
        ZeroRated,
        /// <summary>معفى: خارج الأساس الخاضع ويظهر منفصلًا.</summary>
        Exempt
    }

    /// <summary>
    /// سطر قيمة مضافة بلقطة نسبته. الأساس السالب إشعار دائن/
    /// مرتجع يخفض اتجاهه. TaxAmount إن غابت تُحسب من الأساس
    /// والنسبة مقرّبة للقرش على مستوى السطر، وإن حضرت تُقبل
    /// كما في المستند بشرط ألا تخالف المحسوب بأكثر من قرش.
    /// IsRecoverable للمدخلات فقط: غير القابلة للخصم تظهر
    /// منفصلة ولا تخفض الصافي.
    /// </summary>
    public sealed record VatEntry(
        string Id,
        DateOnly Date,
        VatDirection Direction,
        decimal TaxableBase,
        decimal RatePercent,
        decimal? TaxAmount = null,
        VatTreatment Treatment = VatTreatment.Standard,
        bool IsRecoverable = true,
        string? CounterpartyName = null,
        string? Reference = null);

    /// <summary>تجميع قيمة مضافة باتجاه ونسبة ومعاملة.</summary>
    public sealed record VatRateBreakdown(
        VatDirection Direction,
        decimal RatePercent,
        VatTreatment Treatment,
        int EntryCount,
        decimal BaseTotal,
        decimal TaxTotal);

    /// <summary>
    /// تقرير قيمة مضافة لفترة: مخرجات ومدخلات وصافٍ.
    /// NetVat = ضريبة المخرجات − المدخلات القابلة للخصم؛
    /// الموجب مستحق الدفع والسالب رصيد مرحّل، ولا يظهران معًا.
    /// </summary>
    public sealed record VatReport(
        FinanceComplianceValidation Validation,
        TaxPeriodRange Period,
        decimal OutputBase,
        decimal OutputVat,
        decimal InputBase,
        decimal InputVatRecoverable,
        decimal InputVatNonRecoverable,
        decimal NetVat,
        decimal VatPayable,
        decimal CreditCarriedForward,
        decimal ExemptOutputBase,
        decimal ExemptInputBase,
        decimal ZeroRatedOutputBase,
        decimal ZeroRatedInputBase,
        IReadOnlyList<VatRateBreakdown> Breakdown,
        int IncludedCount,
        int ExcludedOutsidePeriodCount)
    {
        public bool IsValid => Validation.IsValid;
    }

    /// <summary>
    /// سطر خصم وإضافة (خصم من المنبع) لنموذج 41 بلقطة نسبته.
    /// الأساس والمخصوم السالبان تصحيح/إلغاء بنفس الإشارة.
    /// WithheldAmount إن غابت تُحسب مقرّبة للقرش على السطر.
    /// </summary>
    public sealed record WithholdingEntry(
        string Id,
        DateOnly Date,
        string SupplierId,
        string SupplierName,
        string? SupplierTaxId,
        decimal BaseAmount,
        decimal RatePercent,
        decimal? WithheldAmount = null,
        string? Category = null,
        string? Reference = null);

    /// <summary>تجميع نموذج 41 بمورد ونسبة، بفئاته الظاهرة.</summary>
    public sealed record WithholdingSupplierRateGroup(
        string SupplierId,
        string SupplierName,
        string? SupplierTaxId,
        decimal RatePercent,
        int EntryCount,
        decimal BaseTotal,
        decimal WithheldTotal,
        DateOnly FirstDate,
        DateOnly LastDate,
        IReadOnlyList<string> Categories);

    /// <summary>تقرير نموذج 41 لفترة بمجاميعه وتحذيراته.</summary>
    public sealed record WithholdingForm41Report(
        FinanceComplianceValidation Validation,
        IReadOnlyList<string> Warnings,
        TaxPeriodRange Period,
        IReadOnlyList<WithholdingSupplierRateGroup> Groups,
        decimal GrandBase,
        decimal GrandWithheld,
        int IncludedCount,
        int ExcludedOutsidePeriodCount)
    {
        public bool IsValid => Validation.IsValid;
    }

    /// <summary>
    /// تقارير ضرائب نقية: تجميع فقط من أسطر بلقطات نسبها،
    /// بلا افتراض نسبة قانونية وبلا مواعيد تقديم وبلا صيغة
    /// ملف رسمية — تلك قرارات/مراجع خارجية عند الربط.
    /// خطأ تحقق واحد يوقف التقرير كله (أصفار + أسباب عربية)
    /// حتى لا يُقدَّم رقم ناقص على أنه نهائي.
    /// </summary>
    public static class TaxReportLogic
    {
        public static VatReport BuildVatReport(
            IReadOnlyList<VatEntry> entries, TaxPeriodRange period)
        {
            var errors = new List<string>();
            if (!period.IsValid)
                errors.Add($"فترة التقرير غير صالحة: {period.Label}.");
            if (entries.GroupBy(e => e.Id, StringComparer.Ordinal)
                       .Any(g => g.Count() > 1))
                errors.Add("معرفات أسطر القيمة المضافة مكررة.");

            var included = entries.Where(e => period.Contains(e.Date)).ToList();
            foreach (var entry in included)
            {
                string label = $"سطر القيمة المضافة {entry.Id}";
                if (entry.RatePercent is < 0m or > 100m)
                    errors.Add($"{label}: النسبة خارج المدى 0–100%.");
                if (entry.Treatment != VatTreatment.Standard
                    && entry.RatePercent != 0m)
                    errors.Add(
                        $"{label}: المعفى/سعر الصفر نسبته صفر بالضرورة.");
                if (entry.Direction == VatDirection.Output
                    && !entry.IsRecoverable)
                    errors.Add(
                        $"{label}: عدم قابلية الخصم تخص المدخلات لا المخرجات.");
                if (entry.TaxAmount.HasValue)
                {
                    decimal computed = ComputedVat(entry);
                    if (Math.Abs(entry.TaxAmount.Value - computed) > 0.01m)
                        errors.Add(
                            $"{label}: الضريبة المسجلة تخالف المحسوب من " +
                            "الأساس والنسبة بأكثر من قرش.");
                    if (entry.TaxAmount.Value != 0m
                        && Math.Sign(entry.TaxAmount.Value)
                           != Math.Sign(entry.TaxableBase))
                        errors.Add(
                            $"{label}: إشارة الضريبة تخالف إشارة الأساس.");
                }
            }

            if (errors.Count > 0)
            {
                return new VatReport(
                    FinanceComplianceValidation.From(errors), period,
                    0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m,
                    Array.Empty<VatRateBreakdown>(), 0,
                    entries.Count - included.Count);
            }

            decimal TaxOf(VatEntry e) =>
                e.Treatment == VatTreatment.Exempt
                    ? 0m
                    : FinanceComplianceMoney.Round2(e.TaxAmount ?? ComputedVat(e));

            decimal SumBase(VatDirection d, VatTreatment t) =>
                FinanceComplianceMoney.Round2(included
                    .Where(e => e.Direction == d && e.Treatment == t)
                    .Sum(e => e.TaxableBase));

            decimal outputVat = FinanceComplianceMoney.Round2(included
                .Where(e => e.Direction == VatDirection.Output)
                .Sum(TaxOf));
            decimal inputRecoverable = FinanceComplianceMoney.Round2(included
                .Where(e => e.Direction == VatDirection.Input
                            && e.IsRecoverable)
                .Sum(TaxOf));
            decimal inputNonRecoverable = FinanceComplianceMoney.Round2(included
                .Where(e => e.Direction == VatDirection.Input
                            && !e.IsRecoverable)
                .Sum(TaxOf));
            decimal net = FinanceComplianceMoney.Round2(outputVat - inputRecoverable);

            var breakdown = included
                .GroupBy(e => (e.Direction, e.RatePercent, e.Treatment))
                .Select(g => new VatRateBreakdown(
                    g.Key.Direction, g.Key.RatePercent, g.Key.Treatment,
                    g.Count(),
                    FinanceComplianceMoney.Round2(g.Sum(e => e.TaxableBase)),
                    FinanceComplianceMoney.Round2(g.Sum(TaxOf))))
                .OrderBy(b => b.Direction)
                .ThenBy(b => b.RatePercent)
                .ThenBy(b => b.Treatment)
                .ToList();

            return new VatReport(
                FinanceComplianceValidation.Ok(), period,
                FinanceComplianceMoney.Round2(
                    SumBase(VatDirection.Output, VatTreatment.Standard)
                    + SumBase(VatDirection.Output, VatTreatment.ZeroRated)),
                outputVat,
                FinanceComplianceMoney.Round2(
                    SumBase(VatDirection.Input, VatTreatment.Standard)
                    + SumBase(VatDirection.Input, VatTreatment.ZeroRated)),
                inputRecoverable, inputNonRecoverable,
                net,
                net > 0m ? net : 0m,
                net < 0m ? -net : 0m,
                SumBase(VatDirection.Output, VatTreatment.Exempt),
                SumBase(VatDirection.Input, VatTreatment.Exempt),
                SumBase(VatDirection.Output, VatTreatment.ZeroRated),
                SumBase(VatDirection.Input, VatTreatment.ZeroRated),
                breakdown, included.Count,
                entries.Count - included.Count);
        }

        private static decimal ComputedVat(VatEntry entry) =>
            entry.Treatment == VatTreatment.Exempt
                ? 0m
                : FinanceComplianceMoney.Round2(
                    entry.TaxableBase * entry.RatePercent / 100m);

        public static WithholdingForm41Report BuildForm41Report(
            IReadOnlyList<WithholdingEntry> entries, TaxPeriodRange period)
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            if (!period.IsValid)
                errors.Add($"فترة التقرير غير صالحة: {period.Label}.");
            if (entries.GroupBy(e => e.Id, StringComparer.Ordinal)
                       .Any(g => g.Count() > 1))
                errors.Add("معرفات أسطر الخصم والإضافة مكررة.");

            var included = entries.Where(e => period.Contains(e.Date)).ToList();
            foreach (var entry in included)
            {
                string label = $"سطر الخصم والإضافة {entry.Id}";
                if (string.IsNullOrWhiteSpace(entry.SupplierId)
                    || string.IsNullOrWhiteSpace(entry.SupplierName))
                    errors.Add($"{label}: المورد (معرف واسم) مطلوب لنموذج 41.");
                if (entry.RatePercent is < 0m or > 100m)
                    errors.Add($"{label}: النسبة خارج المدى 0–100%.");
                if (entry.WithheldAmount.HasValue)
                {
                    decimal computed = FinanceComplianceMoney.Round2(
                        entry.BaseAmount * entry.RatePercent / 100m);
                    if (Math.Abs(entry.WithheldAmount.Value - computed) > 0.01m)
                        errors.Add(
                            $"{label}: المخصوم المسجل يخالف المحسوب من " +
                            "الأساس والنسبة بأكثر من قرش.");
                    if (Math.Abs(entry.WithheldAmount.Value)
                        > Math.Abs(entry.BaseAmount))
                        errors.Add($"{label}: المخصوم أكبر من الأساس.");
                    if (entry.WithheldAmount.Value != 0m
                        && Math.Sign(entry.WithheldAmount.Value)
                           != Math.Sign(entry.BaseAmount))
                        errors.Add(
                            $"{label}: إشارة المخصوم تخالف إشارة الأساس.");
                }
            }

            if (errors.Count > 0)
            {
                return new WithholdingForm41Report(
                    FinanceComplianceValidation.From(errors), warnings, period,
                    Array.Empty<WithholdingSupplierRateGroup>(), 0m, 0m, 0,
                    entries.Count - included.Count);
            }

            decimal WithheldOf(WithholdingEntry e) =>
                FinanceComplianceMoney.Round2(e.WithheldAmount
                    ?? e.BaseAmount * e.RatePercent / 100m);

            // اسم/رقم ضريبي مختلف لنفس المورد: تحذير لا إيقاف،
            // والحسم حتمي بأقدم سطر (تاريخ ثم معرف).
            foreach (var supplier in included
                         .GroupBy(e => e.SupplierId, StringComparer.Ordinal))
            {
                if (supplier.Select(e => e.SupplierName.Trim())
                        .Distinct(StringComparer.Ordinal).Count() > 1)
                    warnings.Add(
                        $"المورد {supplier.Key} له أكثر من اسم في الفترة — " +
                        "وحّد الاسم قبل تقديم نموذج 41.");
                if (supplier.Select(e => e.SupplierTaxId?.Trim())
                        .Where(t => !string.IsNullOrEmpty(t))
                        .Distinct(StringComparer.Ordinal).Count() > 1)
                    warnings.Add(
                        $"المورد {supplier.Key} له أكثر من رقم ضريبي في الفترة — " +
                        "تحقق قبل تقديم نموذج 41.");
            }

            var groups = included
                .GroupBy(e => (e.SupplierId, e.RatePercent))
                .Select(g =>
                {
                    var ordered = g.OrderBy(e => e.Date)
                        .ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
                    return new WithholdingSupplierRateGroup(
                        g.Key.SupplierId,
                        ordered[0].SupplierName.Trim(),
                        ordered.Select(e => e.SupplierTaxId?.Trim())
                            .FirstOrDefault(t => !string.IsNullOrEmpty(t)),
                        g.Key.RatePercent,
                        ordered.Count,
                        FinanceComplianceMoney.Round2(ordered.Sum(e => e.BaseAmount)),
                        FinanceComplianceMoney.Round2(ordered.Sum(WithheldOf)),
                        ordered[0].Date,
                        ordered[^1].Date,
                        ordered.Select(e => e.Category?.Trim())
                            .Where(c => !string.IsNullOrEmpty(c))
                            .Select(c => c!)
                            .Distinct(StringComparer.Ordinal)
                            .OrderBy(c => c, StringComparer.Ordinal)
                            .ToList());
                })
                .OrderBy(g => g.SupplierName, StringComparer.Ordinal)
                .ThenBy(g => g.SupplierId, StringComparer.Ordinal)
                .ThenBy(g => g.RatePercent)
                .ToList();

            return new WithholdingForm41Report(
                FinanceComplianceValidation.Ok(), warnings, period, groups,
                FinanceComplianceMoney.Round2(groups.Sum(g => g.BaseTotal)),
                FinanceComplianceMoney.Round2(groups.Sum(g => g.WithheldTotal)),
                included.Count, entries.Count - included.Count);
        }
    }
}
