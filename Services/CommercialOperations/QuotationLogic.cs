
namespace SimpleAccountingAppNew.Services.CommercialOperations
{
    /// <summary>حالة عرض السعر.</summary>
    public enum QuotationStatus
    {
        /// <summary>مسودة لم تُرسل.</summary>
        Draft,
        /// <summary>مُرسل للعميل وبانتظار الرد.</summary>
        Sent,
        /// <summary>قبله العميل.</summary>
        Accepted,
        /// <summary>رفضه العميل.</summary>
        Rejected,
        /// <summary>انتهت صلاحيته دون قبول.</summary>
        Expired,
        /// <summary>حُوّل إلى عقد.</summary>
        Converted
    }

    /// <summary>بند عرض سعر: كمية وسعر وحدة وخصم بند اختياري.</summary>
    public sealed record QuotationLine(
        string Description,
        decimal Quantity,
        string Unit,
        decimal UnitPrice,
        decimal LineDiscountPercent = 0m)
    {
        /// <summary>إجمالي البند قبل خصم البند.</summary>
        public decimal GrossTotal =>
            CommercialMoney.Round(Quantity * UnitPrice);

        /// <summary>قيمة خصم البند.</summary>
        public decimal DiscountAmount =>
            CommercialMoney.PercentOf(GrossTotal, LineDiscountPercent);

        /// <summary>صافي البند بعد خصم البند.</summary>
        public decimal NetTotal => GrossTotal - DiscountAmount;
    }

    /// <summary>
    /// عرض سعر (بيانات فقط). الخصم العام نسبة ثم مبلغ ثابت،
    /// والضريبة على الصافي بعد كل الخصومات.
    /// </summary>
    public sealed record Quotation(
        string Id,
        string Number,
        string ClientName,
        DateOnly IssueDate,
        DateOnly ValidUntil,
        QuotationStatus Status,
        IReadOnlyList<QuotationLine> Lines,
        decimal DiscountPercent = 0m,
        decimal DiscountAmount = 0m,
        decimal TaxPercent = 0m,
        string? OpportunityId = null);

    /// <summary>إجماليات عرض السعر بعد الخصومات والضريبة.</summary>
    public sealed record QuotationTotals(
        decimal LinesGross,
        decimal LinesDiscount,
        decimal Subtotal,
        decimal GeneralDiscount,
        decimal TaxableAmount,
        decimal TaxAmount,
        decimal GrandTotal);

    /// <summary>بند عقد مُشتق من بند عرض السعر (بيانات فقط).</summary>
    public sealed record ContractDraftLine(
        string Description,
        decimal Quantity,
        string Unit,
        decimal UnitPrice,
        decimal LineTotal);

    /// <summary>
    /// بيانات عقد جاهزة للإنشاء من عرض مقبول: نسخة مجمدة من
    /// البنود والإجماليات، دون أي حفظ أو ترحيل هنا.
    /// </summary>
    public sealed record ContractDraftData(
        string ContractNumber,
        string ClientName,
        string SourceQuotationId,
        string SourceQuotationNumber,
        DateOnly StartDate,
        IReadOnlyList<ContractDraftLine> Lines,
        decimal NetAmount,
        decimal TaxAmount,
        decimal TotalAmount);

    /// <summary>نتيجة محاولة تحويل عرض السعر إلى بيانات عقد.</summary>
    public sealed record QuotationConversionResult(
        bool Success,
        ContractDraftData? Contract,
        IReadOnlyList<string> Reasons);

    /// <summary>
    /// منطق عروض الأسعار النقي: بنود وخصم بند وخصم عام وضريبة،
    /// صلاحية زمنية، وتحويل المقبول إلى بيانات عقد فقط.
    /// </summary>
    public static class QuotationLogic
    {
        public static string StatusLabel(QuotationStatus status) =>
            status switch
            {
                QuotationStatus.Draft => "مسودة",
                QuotationStatus.Sent => "مُرسل",
                QuotationStatus.Accepted => "مقبول",
                QuotationStatus.Rejected => "مرفوض",
                QuotationStatus.Expired => "منتهي الصلاحية",
                QuotationStatus.Converted => "محوّل إلى عقد",
                _ => "غير معروفة"
            };

        /// <summary>
        /// الحالة الفعلية في يوم معين: المسودة والمُرسل ينتهيان
        /// بانقضاء الصلاحية، أما المقبول والمحوّل والمرفوض فثابتة.
        /// </summary>
        public static QuotationStatus EffectiveStatus(
            Quotation quotation, DateOnly today) =>
            quotation.Status is QuotationStatus.Draft
                    or QuotationStatus.Sent
                && today > quotation.ValidUntil
                ? QuotationStatus.Expired
                : quotation.Status;

        public static bool IsValidOn(Quotation quotation, DateOnly day) =>
            day >= quotation.IssueDate && day <= quotation.ValidUntil;

        /// <summary>أيام متبقية على انتهاء الصلاحية، وسالبة إن انتهت.</summary>
        public static int DaysRemaining(
            Quotation quotation, DateOnly today) =>
            quotation.ValidUntil.DayNumber - today.DayNumber;

        /// <summary>
        /// الإجماليات: مجموع صافي البنود، ثم الخصم العام بالنسبة
        /// ثم بالمبلغ الثابت (لا يتجاوز المجموع)، ثم الضريبة على
        /// الباقي. كل خطوة مقرّبة لخانتين عشريتين.
        /// </summary>
        public static QuotationTotals Totals(Quotation quotation)
        {
            var gross = CommercialMoney.Round(
                quotation.Lines.Sum(l => l.GrossTotal));
            var linesDiscount = CommercialMoney.Round(
                quotation.Lines.Sum(l => l.DiscountAmount));
            var subtotal = gross - linesDiscount;
            var percentDiscount = CommercialMoney.PercentOf(
                subtotal, quotation.DiscountPercent);
            var fixedDiscount = Math.Min(
                Math.Max(quotation.DiscountAmount, 0m),
                subtotal - percentDiscount);
            var generalDiscount = percentDiscount + fixedDiscount;
            var taxable = subtotal - generalDiscount;
            var tax = CommercialMoney.PercentOf(
                taxable, quotation.TaxPercent);
            return new QuotationTotals(
                gross, linesDiscount, subtotal, generalDiscount,
                taxable, tax, taxable + tax);
        }

        /// <summary>أخطاء التحقق بالعربية، وفارغة إن كان العرض سليمًا.</summary>
        public static IReadOnlyList<string> Validate(Quotation quotation)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(quotation.Id))
                errors.Add("معرف عرض السعر مطلوب.");
            if (string.IsNullOrWhiteSpace(quotation.Number))
                errors.Add("رقم عرض السعر مطلوب.");
            if (string.IsNullOrWhiteSpace(quotation.ClientName))
                errors.Add("اسم العميل مطلوب.");
            if (quotation.ValidUntil < quotation.IssueDate)
                errors.Add("نهاية الصلاحية لا تسبق تاريخ الإصدار.");
            if (quotation.Lines.Count == 0)
                errors.Add("عرض السعر بلا بنود.");
            foreach (var line in quotation.Lines)
            {
                if (string.IsNullOrWhiteSpace(line.Description))
                    errors.Add("وصف كل بند مطلوب.");
                if (line.Quantity <= 0m)
                    errors.Add("كمية كل بند أكبر من صفر.");
                if (line.UnitPrice < 0m)
                    errors.Add("سعر الوحدة لا يكون سالبًا.");
                if (!CommercialMoney.IsPercent(line.LineDiscountPercent))
                    errors.Add("خصم البند بين صفر و100 بالمئة.");
            }
            if (!CommercialMoney.IsPercent(quotation.DiscountPercent))
                errors.Add("نسبة الخصم العام بين صفر و100 بالمئة.");
            if (quotation.DiscountAmount < 0m)
                errors.Add("مبلغ الخصم العام لا يكون سالبًا.");
            if (!CommercialMoney.IsPercent(quotation.TaxPercent))
                errors.Add("نسبة الضريبة بين صفر و100 بالمئة.");
            return errors;
        }

        /// <summary>أسباب تعذّر قبول العرض اليوم، وفارغة إن جاز قبوله.</summary>
        public static IReadOnlyList<string> AcceptBlockers(
            Quotation quotation, DateOnly today)
        {
            var reasons = new List<string>(Validate(quotation));
            var status = EffectiveStatus(quotation, today);
            if (status == QuotationStatus.Expired)
                reasons.Add("انتهت صلاحية عرض السعر.");
            else if (status != QuotationStatus.Sent)
                reasons.Add(
                    $"لا يُقبل عرض حالته «{StatusLabel(status)}».");
            return reasons;
        }

        /// <summary>
        /// تحويل عرض مقبول إلى بيانات عقد (بيانات فقط، بلا حفظ).
        /// يُرفض إن لم يكن مقبولًا أو كان به أخطاء تحقق أو بلا رقم عقد.
        /// </summary>
        public static QuotationConversionResult ConvertToContractData(
            Quotation quotation, string contractNumber,
            DateOnly startDate)
        {
            var reasons = new List<string>(Validate(quotation));
            if (string.IsNullOrWhiteSpace(contractNumber))
                reasons.Add("رقم العقد مطلوب للتحويل.");
            if (quotation.Status == QuotationStatus.Converted)
                reasons.Add("عرض السعر محوّل إلى عقد من قبل.");
            else if (quotation.Status != QuotationStatus.Accepted)
                reasons.Add(
                    "لا يُحوَّل إلى عقد إلا عرض مقبول، وحالته «"
                    + StatusLabel(quotation.Status) + "».");
            if (reasons.Count > 0)
                return new QuotationConversionResult(
                    false, null, reasons);

            var totals = Totals(quotation);
            var lines = quotation.Lines
                .Select(l => new ContractDraftLine(
                    l.Description, l.Quantity, l.Unit,
                    l.UnitPrice, l.NetTotal))
                .ToList();
            return new QuotationConversionResult(
                true,
                new ContractDraftData(
                    contractNumber.Trim(),
                    quotation.ClientName,
                    quotation.Id,
                    quotation.Number,
                    startDate,
                    lines,
                    totals.TaxableAmount,
                    totals.TaxAmount,
                    totals.GrandTotal),
                Array.Empty<string>());
        }
    }
}
