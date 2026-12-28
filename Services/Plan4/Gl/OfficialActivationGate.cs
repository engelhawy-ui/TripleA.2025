
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهمة 52: بوابة تفعيل GL رسميًا وحراس
    /// الترحيل الرسمي. التفعيل قرار لا زر: لا يمر إلا
    /// بشهور ظلية مقفلة متتالية بفروق صفرية/مفسرة موقّعة،
    /// وقطع افتتاحي موقّع وسيطه صفر، ودليل حسابات معتمد،
    /// وقرارات محاسبة موقّعة (مهمة 3)، ومراجعة سند، ونسخة
    /// احتياطية مجربة. حتى تكتمل يبقى كل شيء ظليًا.
    ///
    /// حراس كل ترحيل رسمي:
    /// - الترقيم بلا فجوات عند الترحيل لا عند المسودة:
    ///   الرقم التالي = آخر مرحّل + 1 داخل السنة، وأي
    ///   فجوة/تكرار في المرحّل يوقف الترحيل الجديد.
    /// - صانع القيد ≠ معتمده (فصل واجبات)، والفترة مفتوحة
    ///   بتاريخ القيد، والقيد مسودة صالحة متوازنة.
    /// - المرحّل لا يُعدَّل ولا يُحذف وتصحيحه عكس مرتبط
    ///   لا يُعكس: يفرضها GlLedger وGlRepository قائمًا،
    ///   وهنا حارس القرار قبل الوصول إليهما.
    /// </summary>
    public sealed record OfficialActivationGates(
        int ShadowMonthsClosedConsecutive,
        bool ShadowDifferencesZeroOrExplainedSigned,
        bool OpeningCutoverSignedSuspenseZero,
        bool ChartApproved,
        bool AccountingDecisionsSigned,
        bool SanadReviewed,
        bool BackupRestoreTested,
        string? ApprovedBy)
    {
        public const int MinimumShadowMonths = 2;

        /// <summary>
        /// الحالة الافتراضية: كل البوابات مغلقة ولا اعتماد،
        /// فأي آلية ترحيل رسمي تبدأ معطّلة حتى قرار صريح
        /// ببوابات مكتملة موقّعة.
        /// </summary>
        public static OfficialActivationGates Disabled { get; } =
            new(0, false, false, false, false, false, false, null);

        public IReadOnlyList<string> Missing
        {
            get
            {
                var missing = new List<string>();
                if (ShadowMonthsClosedConsecutive
                    < MinimumShadowMonths)
                    missing.Add(
                        $"إقفال ظلي متتالٍ {MinimumShadowMonths} " +
                        "شهرين على الأقل (الحالي " +
                        ShadowMonthsClosedConsecutive + ")");
                if (!ShadowDifferencesZeroOrExplainedSigned)
                    missing.Add(
                        "فروق ظلية صفرية أو مفسرة موقّعة لكل " +
                        "حساب رقابي وخزينة");
                if (!OpeningCutoverSignedSuspenseZero)
                    missing.Add(
                        "قطع افتتاحي موقّع وسيطه صفر (مهمة 51)");
                if (!ChartApproved)
                    missing.Add("اعتماد دليل الحسابات النهائي");
                if (!AccountingDecisionsSigned)
                    missing.Add(
                        "توقيع قرارات المحاسبة (مهمة 3: رسمية/" +
                        "استحقاق/تمريري/أصيل-وكيل/سنة وإقفال)");
                if (!SanadReviewed)
                    missing.Add("مراجعة سند قبل التفعيل");
                if (!BackupRestoreTested)
                    missing.Add("نسخة احتياطية مجربة الاستعادة");
                if (string.IsNullOrWhiteSpace(ApprovedBy))
                    missing.Add("اعتماد الباشمهندس بالتفعيل");
                return missing;
            }
        }

        public bool CanActivate => Missing.Count == 0;
    }

    /// <summary>طلب ترحيل رسمي واحد بحارسه الكامل.</summary>
    public sealed record OfficialPostingRequest(
        GlJournalEntry Draft,
        string MakerRef,
        string ApproverRef,
        bool PeriodOpen,
        IEnumerable<int> PostedNumbersInYear);

    public sealed record OfficialPostingDecision(
        bool Allowed,
        int? AssignedNumber,
        IReadOnlyList<string> Errors);

    public static class OfficialActivationGate
    {
        /// <summary>
        /// الرقم التالي بلا فجوات: المرحّل داخل السنة يجب
        /// أن يكون 1..N متصلًا بلا تكرار؛ فجوة تعني قيدًا
        /// مفقودًا/محذوفًا فيوقف الترقيم حتى يُفسَّر.
        /// </summary>
        public static bool TryNextGaplessNumber(
            IEnumerable<int> postedNumbersInYear,
            out int next, out string? error)
        {
            next = 1;
            error = null;
            var numbers = (postedNumbersInYear
                ?? Enumerable.Empty<int>()).ToList();
            if (numbers.Any(n => n <= 0))
            {
                error = "رقم قيد مرحّل غير موجب في السنة.";
                return false;
            }
            var sorted = numbers.OrderBy(n => n).ToList();
            for (int i = 0; i < sorted.Count; i++)
            {
                if (sorted[i] != i + 1)
                {
                    error =
                        "فجوة/تكرار في ترقيم القيود المرحّلة عند " +
                        (i + 1) + " (الموجود " + sorted[i]
                        + ")؛ لا ترحيل رسمي جديد حتى تُفسَّر.";
                    return false;
                }
            }
            next = sorted.Count + 1;
            return true;
        }

        /// <summary>حكم ترحيل رسمي واحد: كل الحراس معًا.</summary>
        public static OfficialPostingDecision EvaluatePosting(
            GlChartOfAccounts chart,
            OfficialActivationGates activation,
            OfficialPostingRequest request)
        {
            var errors = new List<string>();
            if (activation is null || !activation.CanActivate)
                errors.Add(
                    "GL غير مفعّل رسميًا؛ بوابات ناقصة: "
                    + (activation is null
                        ? "غير مصرّحة"
                        : string.Join("؛ ", activation.Missing))
                    + ".");
            if (request is null || request.Draft is null)
            {
                errors.Add("لا قيد للترحيل الرسمي.");
                return new OfficialPostingDecision(
                    false, null, errors);
            }
            if (request.Draft.Status != GlEntryStatus.Draft)
                errors.Add("القيد ليس مسودة؛ المرحّل لا يُرحَّل ثانية.");
            if (request.Draft.IsReversal)
                errors.Add(
                    "قيد عكسي لا يُرحَّل من الخارج؛ العكس يولّده " +
                    "الدفتر مرتبطًا بأصله ولا يُعكس.");
            if (string.IsNullOrWhiteSpace(request.MakerRef)
                || string.IsNullOrWhiteSpace(request.ApproverRef))
                errors.Add("صانع القيد ومعتمده يجب أن يُصرَّح بهما.");
            else if (string.Equals(
                    request.MakerRef.Trim(),
                    request.ApproverRef.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                errors.Add(
                    "صانع القيد هو معتمده؛ فصل الواجبات يمنع " +
                    "الترحيل الرسمي.");
            if (!request.PeriodOpen)
                errors.Add(
                    "فترة القيد مقفلة؛ حارس الفترة يمنع الكتابة " +
                    "فيها ولو كان القيد صحيحًا.");
            if (chart is null)
                errors.Add("شجرة الحسابات غير موجودة.");
            else
                errors.AddRange(request.Draft.Validate(chart));

            int? assigned = null;
            if (TryNextGaplessNumber(
                    request.PostedNumbersInYear,
                    out int next, out string? numberError))
                assigned = next;
            else
                errors.Add(numberError!);

            return new OfficialPostingDecision(
                errors.Count == 0,
                errors.Count == 0 ? assigned : null,
                errors);
        }
    }
}
