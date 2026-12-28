
namespace SimpleAccountingAppNew.Services.Plan4.Tax
{
    /// <summary>نتيجة حساب ضريبي: قيمة أو رفض عربي بكود ثابت.</summary>
    public sealed class TaxCalculationResult<T> where T : class
    {
        private TaxCalculationResult(
            T? value, string? errorCode, string? errorMessage)
        {
            Value = value;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }

        public bool Success => Value != null;
        public T? Value { get; }
        public string? ErrorCode { get; }
        public string? ErrorMessage { get; }

        internal static TaxCalculationResult<T> Ok(T value) =>
            new(value, null, null);

        internal static TaxCalculationResult<T> Fail(
            string errorCode, string errorMessage) =>
            new(null, errorCode, errorMessage);
    }

    /// <summary>
    /// حساب قيمة مضافة واحد بلقطة الكود والنسبة السارية في تاريخ
    /// الحركة. الأساس السالب إشعار دائن/مرتجع بنفس الإشارة.
    /// </summary>
    public sealed record VatCalculation(
        string Code,
        string CodeName,
        DateOnly Date,
        decimal RatePercent,
        decimal BaseAmount,
        decimal TaxAmount,
        decimal GrossAmount,
        bool BaseWasInclusive);

    /// <summary>
    /// حساب خصم من المنبع واحد بلقطة الكود والنسبة السارية في
    /// تاريخ الحركة. الأساس السالب تصحيح/إلغاء بنفس الإشارة.
    /// </summary>
    public sealed record WithholdingCalculation(
        string Code,
        string CodeName,
        DateOnly Date,
        decimal RatePercent,
        decimal BaseAmount,
        decimal WithheldAmount,
        decimal NetAmount);

    /// <summary>
    /// حساب مستند قد يجمع قيمة مضافة وخصم منبع. أساس الخصم مدخل
    /// صريح مستقل عن أساس القيمة المضافة: هذه الوحدة لا تفترض
    /// قاعدة قانونية لأساس الخصم (قبل الضريبة أو بعدها)، بل
    /// المستدعي يحدده. الصافي المستحق =
    /// (أساس القيمة المضافة + ضريبتها، أو أساس الخصم وحده عند
    /// غياب القيمة المضافة) − المخصوم من المنبع.
    /// </summary>
    public sealed record TaxDocumentCalculation(
        DateOnly Date,
        VatCalculation? Vat,
        WithholdingCalculation? Withholding,
        decimal AmountBeforeWithholding,
        decimal NetPayable);

    /// <summary>
    /// حسابات ضريبية نقية فوق أكواد مؤرخة: كل نسبة تأتي من نسخة
    /// الكود السارية في تاريخ الحركة كما أُدخلت صراحة، ولا توجد
    /// نسبة افتراضية أو مخترعة في أي مسار. التقريب للقرش
    /// (خانتان، نصف بعيدًا عن الصفر) على مستوى الحساب الواحد،
    /// والأساس نفسه يُقرّب أولًا حتى تتسق المجاميع المعروضة.
    /// </summary>
    public static class Plan4TaxCalculator
    {
        /// <summary>قيمة مضافة على أساس غير شامل الضريبة.</summary>
        public static TaxCalculationResult<VatCalculation> CalculateVatExclusive(
            TaxCodeCatalog catalog, string code, DateOnly date,
            decimal baseAmount)
        {
            var resolved = Resolve(catalog, code, date, Plan4TaxKind.Vat);
            if (!resolved.Success)
                return TaxCalculationResult<VatCalculation>.Fail(
                    resolved.ErrorCode!, resolved.ErrorMessage!);

            var taxCode = resolved.TaxCode!;
            decimal baseRounded = Plan4TaxMoney.Round2(baseAmount);
            decimal tax = Plan4TaxMoney.Round2(
                baseRounded * taxCode.RatePercent / 100m);
            return TaxCalculationResult<VatCalculation>.Ok(new VatCalculation(
                taxCode.Code, taxCode.Name, date, taxCode.RatePercent,
                baseRounded, tax,
                Plan4TaxMoney.Round2(baseRounded + tax),
                BaseWasInclusive: false));
        }

        /// <summary>
        /// استخراج القيمة المضافة من مبلغ شامل: الأساس يُقرّب
        /// للقرش والضريبة هي الباقي، فيبقى الأساس + الضريبة =
        /// الشامل تمامًا بلا كسر قرش ضائع.
        /// </summary>
        public static TaxCalculationResult<VatCalculation> CalculateVatInclusive(
            TaxCodeCatalog catalog, string code, DateOnly date,
            decimal grossAmount)
        {
            var resolved = Resolve(catalog, code, date, Plan4TaxKind.Vat);
            if (!resolved.Success)
                return TaxCalculationResult<VatCalculation>.Fail(
                    resolved.ErrorCode!, resolved.ErrorMessage!);

            var taxCode = resolved.TaxCode!;
            decimal gross = Plan4TaxMoney.Round2(grossAmount);
            decimal baseAmount = Plan4TaxMoney.Round2(
                gross * 100m / (100m + taxCode.RatePercent));
            decimal tax = Plan4TaxMoney.Round2(gross - baseAmount);
            return TaxCalculationResult<VatCalculation>.Ok(new VatCalculation(
                taxCode.Code, taxCode.Name, date, taxCode.RatePercent,
                baseAmount, tax, gross,
                BaseWasInclusive: true));
        }

        /// <summary>خصم من المنبع على أساس مدخل صراحة.</summary>
        public static TaxCalculationResult<WithholdingCalculation>
            CalculateWithholding(
                TaxCodeCatalog catalog, string code, DateOnly date,
                decimal baseAmount)
        {
            var resolved = Resolve(
                catalog, code, date, Plan4TaxKind.Withholding);
            if (!resolved.Success)
                return TaxCalculationResult<WithholdingCalculation>.Fail(
                    resolved.ErrorCode!, resolved.ErrorMessage!);

            var taxCode = resolved.TaxCode!;
            decimal baseRounded = Plan4TaxMoney.Round2(baseAmount);
            decimal withheld = Plan4TaxMoney.Round2(
                baseRounded * taxCode.RatePercent / 100m);
            return TaxCalculationResult<WithholdingCalculation>.Ok(
                new WithholdingCalculation(
                    taxCode.Code, taxCode.Name, date, taxCode.RatePercent,
                    baseRounded, withheld,
                    Plan4TaxMoney.Round2(baseRounded - withheld)));
        }

        /// <summary>
        /// مستند بقيمة مضافة و/أو خصم منبع. كل كود حاضر يتطلب
        /// أساسه الصريح، وكل أساس حاضر يتطلب كوده؛ غياب الاثنين
        /// معًا رفض. أساس القيمة المضافة هنا غير شامل الضريبة.
        /// </summary>
        public static TaxCalculationResult<TaxDocumentCalculation>
            CalculateDocument(
                TaxCodeCatalog catalog, DateOnly date,
                string? vatCode = null, decimal? vatBaseAmount = null,
                string? withholdingCode = null,
                decimal? withholdingBaseAmount = null)
        {
            bool hasVat = !string.IsNullOrWhiteSpace(vatCode);
            bool hasWithholding =
                !string.IsNullOrWhiteSpace(withholdingCode);

            if (!hasVat && !hasWithholding)
                return FailDocument(
                    "document-empty",
                    "المستند بلا كود قيمة مضافة ولا كود خصم منبع.");
            if (hasVat != vatBaseAmount.HasValue)
                return FailDocument(
                    "vat-base-mismatch",
                    "كود القيمة المضافة وأساسها يُدخلان معًا أو يغيبان معًا.");
            if (hasWithholding != withholdingBaseAmount.HasValue)
                return FailDocument(
                    "withholding-base-mismatch",
                    "كود خصم المنبع وأساسه يُدخلان معًا أو يغيبان معًا.");

            VatCalculation? vat = null;
            if (hasVat)
            {
                var vatResult = CalculateVatExclusive(
                    catalog, vatCode!, date, vatBaseAmount!.Value);
                if (!vatResult.Success)
                    return FailDocument(
                        vatResult.ErrorCode!, vatResult.ErrorMessage!);
                vat = vatResult.Value;
            }

            WithholdingCalculation? withholding = null;
            if (hasWithholding)
            {
                var withholdingResult = CalculateWithholding(
                    catalog, withholdingCode!, date,
                    withholdingBaseAmount!.Value);
                if (!withholdingResult.Success)
                    return FailDocument(
                        withholdingResult.ErrorCode!,
                        withholdingResult.ErrorMessage!);
                withholding = withholdingResult.Value;
            }

            decimal beforeWithholding = vat != null
                ? vat.GrossAmount
                : withholding!.BaseAmount;
            decimal netPayable = Plan4TaxMoney.Round2(
                beforeWithholding - (withholding?.WithheldAmount ?? 0m));

            return TaxCalculationResult<TaxDocumentCalculation>.Ok(
                new TaxDocumentCalculation(
                    date, vat, withholding, beforeWithholding, netPayable));
        }

        private static TaxCalculationResult<TaxDocumentCalculation>
            FailDocument(string errorCode, string errorMessage) =>
            TaxCalculationResult<TaxDocumentCalculation>.Fail(
                errorCode, errorMessage);

        private static TaxCodeResolution Resolve(
            TaxCodeCatalog catalog, string code, DateOnly date,
            Plan4TaxKind expectedKind)
        {
            if (catalog == null)
                return TaxCodeResolution.Fail(
                    "catalog-missing", "كتالوج الأكواد الضريبية غير موجود.");
            return catalog.Resolve(code, date, expectedKind);
        }
    }
}
