
namespace SimpleAccountingAppNew.Services.InventoryAndPartners
{
    /// <summary>نوع ضريبة/خصم على حركة. النسبة لا تُفترض هنا أبدًا.</summary>
    public enum MovementTaxKind
    {
        Vat = 0,         // قيمة مضافة
        Withholding = 1, // خصم من المنبع
        StampDuty = 2,   // دمغة
        Other = 3
    }

    /// <summary>اتجاه أثر السطر على المستحق الدفع.</summary>
    public enum TaxLineDirection
    {
        AddedToPayable = 0,     // يُضاف فوق الأساس (قيمة مضافة على فاتورة شراء)
        DeductedFromPayable = 1,// يُخصم من المستحق (خصم من المنبع)
        Informational = 2       // يُسجَّل للبيان ولا يحرك المستحق
    }

    /// <summary>
    /// سطر ضريبة على حركة واحدة بلقطة نسبته لحظة الحركة:
    /// تغيير النسبة لاحقًا لا يعيد حساب حركات قديمة. الأساس
    /// الخاص بالسطر اختياري؛ غيابه يعني أساس الحركة.
    /// </summary>
    public sealed record TaxLineInput(
        MovementTaxKind Kind,
        decimal RatePercent,
        TaxLineDirection Direction,
        decimal? BaseAmount = null,
        string? Label = null);

    /// <summary>سطر محسوب: أساسه ونسبته ومبلغه بقرشين.</summary>
    public sealed record TaxLineResult(
        MovementTaxKind Kind,
        decimal RatePercent,
        TaxLineDirection Direction,
        decimal BaseAmount,
        decimal TaxAmount,
        string? Label);

    /// <summary>
    /// حركة محسوبة الضريبة: الأساس قبل الضريبة، الإجمالي بعد
    /// المضاف، والصافي المستحق بعد المخصوم. المعادلة دائمًا:
    /// الصافي + المخصوم − المضاف = الأساس.
    /// </summary>
    public sealed record MovementTaxResult(
        SharedValidation Validation,
        decimal BaseAmount,
        IReadOnlyList<TaxLineResult> Lines,
        decimal AddedTotal,
        decimal DeductedTotal,
        decimal GrossAmount,
        decimal NetPayable)
    {
        public bool IsValid => Validation.IsValid;
    }

    /// <summary>
    /// منطق ضريبة بالحركة النقي (موجة 3): كل حركة تحمل أسطر
    /// ضرائبها بلقطة النسبة والأساس، فتتجمع الفترة للإقرار من
    /// الحركات نفسها لا من إعادة حساب بأثر رجعي. النسب مدخلات
    /// صريحة من المستدعي/الإعدادات — هذا المنطق لا يقرر نسبة
    /// قانونية ولا يفترضها. لا قاعدة ولا واجهة.
    /// </summary>
    public static class MovementTaxLogic
    {
        /// <summary>حساب أسطر ضريبة حركة على أساسها قبل الضريبة.</summary>
        public static MovementTaxResult Compute(
            decimal baseAmount, IReadOnlyList<TaxLineInput> lines)
        {
            var errors = new List<string>();
            if (baseAmount < 0m)
                errors.Add("أساس الحركة لا يكون سالبًا — الاتجاه من نوع الحركة لا إشارة الأساس.");
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].RatePercent < 0m || lines[i].RatePercent > 100m)
                    errors.Add($"نسبة ضريبة السطر {i + 1} خارج المدى 0–100%.");
                if (lines[i].BaseAmount is < 0m)
                    errors.Add($"أساس ضريبة السطر {i + 1} سالب.");
            }
            if (errors.Count > 0)
            {
                return new MovementTaxResult(
                    SharedValidation.From(errors), baseAmount,
                    Array.Empty<TaxLineResult>(), 0m, 0m, baseAmount, baseAmount);
            }

            var results = lines.Select(line =>
            {
                decimal lineBase = SharedMoney.Round2(line.BaseAmount ?? baseAmount);
                decimal tax = SharedMoney.Round2(
                    lineBase * line.RatePercent / 100m);
                return new TaxLineResult(
                    line.Kind, line.RatePercent, line.Direction,
                    lineBase, tax, line.Label);
            }).ToList();

            decimal added = results
                .Where(l => l.Direction == TaxLineDirection.AddedToPayable)
                .Sum(l => l.TaxAmount);
            decimal deducted = results
                .Where(l => l.Direction == TaxLineDirection.DeductedFromPayable)
                .Sum(l => l.TaxAmount);
            decimal gross = SharedMoney.Round2(baseAmount + added);
            decimal net = SharedMoney.Round2(gross - deducted);
            return new MovementTaxResult(
                SharedValidation.Ok(), SharedMoney.Round2(baseAmount),
                results, added, deducted, gross, net);
        }

        /// <summary>
        /// فصل ضريبة من مبلغ شامل لها (سعر معلن شامل القيمة
        /// المضافة): الصافي مقرّب والضريبة هي الباقي، فيساوي
        /// مجموعهما الشامل تمامًا بلا كسر قرش.
        /// </summary>
        public static (decimal NetAmount, decimal TaxAmount)
            ExtractFromInclusive(decimal grossAmount, decimal ratePercent)
        {
            if (grossAmount <= 0m || ratePercent <= 0m)
                return (SharedMoney.Round2(grossAmount), 0m);
            decimal net = SharedMoney.Round2(
                grossAmount / (1m + ratePercent / 100m));
            return (net, SharedMoney.Round2(grossAmount - net));
        }

        /// <summary>
        /// ملخص فترة للإقرار/المراجعة: لكل نوع ضريبة عدد أسطره
        /// ومجموع أساسها ومبلغها، من لقطات الحركات كما حُسبت.
        /// الأسطر البيانية تُجمع وحدها ولا تلوث المجاميع المؤثرة.
        /// </summary>
        public static IReadOnlyList<(
            MovementTaxKind Kind,
            TaxLineDirection Direction,
            int LineCount,
            decimal BaseTotal,
            decimal TaxTotal)>
            PeriodSummary(IEnumerable<MovementTaxResult> movements) =>
            movements
                .Where(m => m.IsValid)
                .SelectMany(m => m.Lines)
                .GroupBy(l => (l.Kind, l.Direction))
                .OrderBy(g => g.Key.Kind)
                .ThenBy(g => g.Key.Direction)
                .Select(g => (
                    g.Key.Kind,
                    g.Key.Direction,
                    g.Count(),
                    SharedMoney.Round2(g.Sum(l => l.BaseAmount)),
                    SharedMoney.Round2(g.Sum(l => l.TaxAmount))))
                .ToList();
    }
}
