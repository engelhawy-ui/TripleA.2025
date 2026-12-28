
namespace SimpleAccountingAppNew.Services.SiteOperations
{
    /// <summary>
    /// حقول إيصال مستخرجة كما سلّمها أي مصدر استخراج خارجي لاحقًا.
    /// لا محرك OCR هنا إطلاقًا: تحقق ومراجعة بشرية على حقول جاهزة فقط،
    /// وصورة المصدر بمرجع ملف فقط. الثقة كسر 0..1 إن توفرت.
    /// </summary>
    public sealed record ReceiptOcrExtraction(
        string? VendorName,
        string? ReceiptNumber,
        DateOnly? ReceiptDate,
        decimal? Subtotal,
        decimal? VatAmount,
        decimal? TotalAmount,
        string? Currency,
        string? TaxNumber,
        double? Confidence,
        string? SourceImageRef);

    /// <summary>مشكلة حقل واحد: مانعة تمنع الاعتماد كما هو، وغير المانعة تستدعي المراجعة.</summary>
    public sealed record ReceiptFieldIssue(string Field, string MessageAr, bool IsBlocking);

    /// <summary>
    /// نتيجة فحص الاستخراج: هل يحتاج مراجعة بشرية، وهل يصلح للاعتماد
    /// كما هو دون تصحيح. الاعتماد النهائي دائمًا بقرار بشري مسجل.
    /// </summary>
    public sealed record ReceiptReviewAssessment(
        bool NeedsHumanReview,
        bool CanApproveAsExtracted,
        IReadOnlyList<ReceiptFieldIssue> Issues);

    /// <summary>خيارات تحقق الإيصال، قابلة للضبط من الربط لاحقًا.</summary>
    public sealed record ReceiptOcrOptions(
        double MinConfidenceForAutoReady = 0.90,
        decimal TotalsTolerance = 0.02m,
        int MaxReceiptAgeYears = 2)
    {
        public static ReceiptOcrOptions Default => new();
    }

    /// <summary>قرار المراجع البشري على استخراج إيصال.</summary>
    public enum ReceiptReviewDecision
    {
        Pending,
        ApprovedAsExtracted,    // معتمد كما استُخرج
        ApprovedWithCorrections,// معتمد بعد تصحيح حقول
        Rejected                // مرفوض بسبب مكتوب
    }

    /// <summary>مراجعة بشرية مسجلة: مراجع وتاريخ وقرار وحقول مصححة عند اللزوم.</summary>
    public sealed record ReceiptHumanReview(
        ReceiptReviewDecision Decision,
        string Reviewer,
        DateOnly ReviewedOn,
        ReceiptOcrExtraction? Corrected = null,
        string? Note = null);

    /// <summary>
    /// منطق مراجعة OCR الإيصالات النقي: سلامة الحقول المستخرجة،
    /// تطابق الإجمالي مع الصافي والضريبة، ثقة منخفضة تستدعي مراجعة،
    /// وقرار بشري لا يتجاوز المشاكل المانعة. بلا محرك وبلا ترحيل.
    /// </summary>
    public static class ReceiptOcrReviewLogic
    {
         /// <summary>فحص حقول مستخرجة مقابل تاريخ اليوم؛ لا يعدّل شيئًا ولا يرحّل شيئًا.</summary>
        public static ReceiptReviewAssessment Assess(
            ReceiptOcrExtraction ext, DateOnly today, ReceiptOcrOptions? options = null)
        {
            options ??= ReceiptOcrOptions.Default;
            var issues = new List<ReceiptFieldIssue>();
            void Block(string field, string msg) => issues.Add(new(field, msg, true));
            void Warn(string field, string msg) => issues.Add(new(field, msg, false));

            if (SiteText.IsBlank(ext.VendorName))
                Block("VendorName", "اسم المورد/البائع غير مستخرج.");
            if (SiteText.IsBlank(ext.ReceiptNumber))
                Warn("ReceiptNumber", "رقم الإيصال غير مستخرج؛ يصعب منع التكرار.");
            if (SiteText.IsBlank(ext.SourceImageRef))
                Block("SourceImageRef", "مرجع صورة الإيصال مطلوب للمراجعة والأرشفة.");
            else if (ext.SourceImageRef!.Trim().StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                Block("SourceImageRef", "صورة الإيصال بمرجع ملف فقط، لا محتوى مضمّنًا.");

            if (ext.ReceiptDate is null)
                Block("ReceiptDate", "تاريخ الإيصال غير مستخرج.");
            else if (ext.ReceiptDate.Value > today)
                Block("ReceiptDate", "تاريخ الإيصال في المستقبل؛ غالبًا خطأ استخراج.");
            else if (ext.ReceiptDate.Value < today.AddYears(-Math.Max(0, options.MaxReceiptAgeYears)))
                Warn("ReceiptDate", "تاريخ الإيصال قديم؛ تأكد أنه ليس إيصالًا سابقًا مكررًا.");

            if (ext.TotalAmount is null)
                Block("TotalAmount", "إجمالي الإيصال غير مستخرج.");
            else if (ext.TotalAmount.Value <= 0)
                Block("TotalAmount", "إجمالي الإيصال يجب أن يكون موجبًا.");
            if (ext.Subtotal is < 0)
                Block("Subtotal", "الصافي قبل الضريبة لا يكون سالبًا.");
            if (ext.VatAmount is < 0)
                Block("VatAmount", "قيمة الضريبة لا تكون سالبة.");

            if (ext.Subtotal is not null && ext.VatAmount is not null && ext.TotalAmount is not null)
            {
                decimal expected = ext.Subtotal.Value + ext.VatAmount.Value;
                if (Math.Abs(expected - ext.TotalAmount.Value) > options.TotalsTolerance)
                    Block("TotalAmount",
                        $"الإجمالي لا يساوي الصافي + الضريبة (المتوقع {expected:0.00}).");
                if (ext.Subtotal.Value > 0 && ext.VatAmount.Value > ext.Subtotal.Value * 0.30m)
                    Warn("VatAmount", "الضريبة أعلى من 30% من الصافي؛ راجع الاستخراج.");
            }
            else if (ext.TotalAmount is not null && (ext.Subtotal is null || ext.VatAmount is null))
                Warn("VatAmount", "الصافي أو الضريبة غير مستخرج؛ الإجمالي وحده لا يكفي للتحقق.");

            if (SiteText.IsBlank(ext.Currency))
                Warn("Currency", "العملة غير مستخرجة؛ تأكد أنها الجنيه قبل الاعتماد.");
            else if (ext.Currency!.Trim().Length != 3 ||
                     !ext.Currency.Trim().All(char.IsLetter))
                Warn("Currency", "رمز العملة المستخرج غير مألوف؛ راجعه.");

            if (!SiteText.IsBlank(ext.TaxNumber) && !IsPlausibleEgyptianTaxNumber(ext.TaxNumber!))
                Warn("TaxNumber", "الرقم الضريبي المستخرج ليس 9 أرقام؛ راجعه إن كان موردًا مصريًا.");

            if (ext.Confidence is null)
                Warn("Confidence", "لا توجد درجة ثقة استخراج؛ المراجعة البشرية لازمة.");
            else if (ext.Confidence.Value is < 0 or > 1)
                Block("Confidence", "درجة ثقة الاستخراج يجب أن تكون بين صفر وواحد.");
            else if (ext.Confidence.Value < options.MinConfidenceForAutoReady)
                Warn("Confidence", "ثقة الاستخراج منخفضة؛ راجع كل حقل مقابل الصورة.");

            bool hasBlocking = issues.Any(i => i.IsBlocking);
            return new ReceiptReviewAssessment(
                NeedsHumanReview: issues.Count > 0,
                CanApproveAsExtracted: !hasBlocking,
                Issues: issues);
        }

        /// <summary>رقم ضريبي مصري معقول الشكل: 9 أرقام بعد إزالة الشرطات والمسافات.</summary>
        public static bool IsPlausibleEgyptianTaxNumber(string taxNumber)
        {
            string digits = new(taxNumber.Where(c => c is not ('-' or ' ')).ToArray());
            return digits.Length == 9 && digits.All(char.IsDigit);
        }

        /// <summary>
        /// قبول قرار المراجع: اعتماد كما استُخرج ممنوع مع مشكلة مانعة،
        /// واعتماد بتصحيح يحتاج حقولًا مصححة سليمة من الموانع،
        /// ورفض بسبب مكتوب، ومراجع وتاريخ غير مستقبلي دائمًا.
        /// </summary>
        public static SiteDecision CanApplyReview(
            ReceiptOcrExtraction ext, ReceiptHumanReview review,
            DateOnly today, ReceiptOcrOptions? options = null)
        {
            var reasons = new List<string>();
            if (SiteText.IsBlank(review.Reviewer)) reasons.Add("المراجع البشري مطلوب.");
            if (review.ReviewedOn > today) reasons.Add("تاريخ المراجعة لا يكون في المستقبل.");

            switch (review.Decision)
            {
                case ReceiptReviewDecision.Pending:
                    reasons.Add("لم يُتخذ قرار مراجعة بعد.");
                    break;
                case ReceiptReviewDecision.ApprovedAsExtracted:
                    var assessment = Assess(ext, today, options);
                    if (!assessment.CanApproveAsExtracted)
                        reasons.Add("توجد مشاكل مانعة في الاستخراج؛ صحّح الحقول أو ارفض الإيصال.");
                    break;
                case ReceiptReviewDecision.ApprovedWithCorrections:
                    if (review.Corrected is null)
                        reasons.Add("الاعتماد بعد تصحيح يحتاج الحقول المصححة نفسها.");
                    else if (!Assess(review.Corrected, today, options).CanApproveAsExtracted)
                        reasons.Add("الحقول المصححة ما زالت بها مشاكل مانعة.");
                    break;
                case ReceiptReviewDecision.Rejected:
                    if (SiteText.IsBlank(review.Note))
                        reasons.Add("رفض الإيصال يحتاج سببًا مكتوبًا.");
                    break;
            }
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>
        /// الحقول الفعالة بعد قرار مقبول: المصححة عند التصحيح، الأصلية
        /// عند الاعتماد كما هي، وnull عند الرفض أو الانتظار. لا ترحيل هنا.
        /// </summary>
        public static ReceiptOcrExtraction? EffectiveExtraction(
            ReceiptOcrExtraction ext, ReceiptHumanReview review) => review.Decision switch
        {
            ReceiptReviewDecision.ApprovedAsExtracted => ext,
            ReceiptReviewDecision.ApprovedWithCorrections => review.Corrected,
            _ => null
        };

        /// <summary>
        /// اشتباه تكرار: نفس المورد (بعد توحيد المسافات والحالة) ورقم
        /// الإيصال والتاريخ والإجمالي. تنبيه للمراجع، لا حذف تلقائي.
        /// </summary>
        public static bool IsLikelyDuplicate(ReceiptOcrExtraction a, ReceiptOcrExtraction b)
        {
            if (SiteText.IsBlank(a.ReceiptNumber) || SiteText.IsBlank(b.ReceiptNumber))
                return false;
            return SiteText.SamePerson(NormalizeVendor(a.VendorName), NormalizeVendor(b.VendorName))
                   && string.Equals(SiteText.Clean(a.ReceiptNumber),
                        SiteText.Clean(b.ReceiptNumber), StringComparison.OrdinalIgnoreCase)
                   && a.ReceiptDate is not null && a.ReceiptDate == b.ReceiptDate
                   && a.TotalAmount is not null && a.TotalAmount == b.TotalAmount;
        }

        private static string NormalizeVendor(string? vendor) =>
            string.Join(' ', SiteText.Clean(vendor)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
