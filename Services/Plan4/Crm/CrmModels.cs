
namespace SimpleAccountingAppNew.Services.Plan4.Crm
{
    /// <summary>مراحل فرصة البيع في CRM الخفيف (خطة 4، مسار 4/20).</summary>
    public enum CrmStage
    {
        /// <summary>فرصة جديدة لم تُقيَّم بعد.</summary>
        New,
        /// <summary>مؤهلة: احتياج وقدرة مبدئية مؤكدة.</summary>
        Qualified,
        /// <summary>عرض سعر قيد الإعداد أو مُرسل.</summary>
        Proposal,
        /// <summary>تفاوض على السعر أو الشروط.</summary>
        Negotiation,
        /// <summary>مكسب: أُغلقت لصالح المكتب.</summary>
        Won,
        /// <summary>خسارة: أُغلقت دون تعاقد.</summary>
        Lost
    }

    /// <summary>حالة متابعة الفرصة بالنسبة لليوم.</summary>
    public enum CrmFollowUpState
    {
        /// <summary>مغلقة (مكسب أو خسارة) فلا متابعة.</summary>
        Closed,
        /// <summary>مفتوحة بلا تاريخ متابعة محدد.</summary>
        NotScheduled,
        /// <summary>المتابعة متأخرة عن موعدها.</summary>
        Overdue,
        /// <summary>المتابعة مستحقة اليوم.</summary>
        DueToday,
        /// <summary>المتابعة قادمة في موعدها.</summary>
        Upcoming
    }

    /// <summary>مصدر احتمال الإغلاق المستخدم في القيمة المرجحة.</summary>
    public enum CrmProbabilitySource
    {
        /// <summary>أدخله المستخدم يدويًا لهذه الفرصة.</summary>
        Manual,
        /// <summary>افتراضي المرحلة، لعدم إدخال احتمال يدوي.</summary>
        StageDefault,
        /// <summary>مرحلة مغلقة: المكسب 100 والخسارة صفر دائمًا.</summary>
        ClosedStage
    }

    /// <summary>حالة عرض السعر المرتبط بفرصة.</summary>
    public enum CrmOfferStatus
    {
        Draft,
        Sent,
        Accepted,
        Rejected,
        Expired,
        Converted
    }

    /// <summary>
    /// فرصة بيع (بيانات فقط، بلا قاعدة ولا واجهة ولا حفظ).
    /// القيمة التقديرية والاحتمال اختياريان عمدًا: القيمة الفارغة
    /// تعني «غير معروفة بعد» فلا تُعامل صفرًا، والاحتمال الفارغ
    /// يعني استخدام افتراضي المرحلة مع إظهار مصدره.
    /// </summary>
    public sealed record CrmOpportunity(
        string Id,
        string ClientName,
        string Title,
        CrmStage Stage,
        decimal? EstimatedValue = null,
        decimal? ProbabilityPercent = null,
        string? Currency = null,
        DateOnly? ExpectedCloseDate = null,
        DateOnly? NextFollowUpDate = null,
        DateOnly? LastActivityDate = null,
        string? OwnerName = null,
        string? Source = null,
        string? Notes = null);

    /// <summary>مهمة متابعة واحدة مرتبطة بفرصة.</summary>
    public sealed record CrmFollowUp(
        string Id,
        string OpportunityId,
        string Title,
        DateOnly DueDate,
        DateOnly? CompletedDate = null,
        string? OwnerName = null)
    {
        public bool IsCompleted => CompletedDate is not null;

        public bool IsOverdueOn(DateOnly today) =>
            !IsCompleted && DueDate < today;

        /// <summary>أيام التأخر، وصفر إن لم تكن متأخرة.</summary>
        public int OverdueDaysOn(DateOnly today) =>
            IsOverdueOn(today) ? today.DayNumber - DueDate.DayNumber : 0;
    }

    /// <summary>ملخص مرحلة واحدة داخل خط الفرص.</summary>
    public sealed record CrmStageSummary(
        CrmStage Stage,
        int Count,
        decimal KnownValue,
        int UnknownValueCount,
        decimal WeightedKnownValue);

    /// <summary>
    /// ملخص خط الفرص في يوم معين. المجاميع على القيم المعروفة فقط،
    /// وعدد الفرص مجهولة القيمة ظاهر بجانبها حتى لا يبدو المجموع
    /// كاملًا وهو ناقص. نسبة المكسب فارغة إن لم تُغلق أي فرصة.
    /// </summary>
    public sealed record CrmPipelineSummary(
        int OpenCount,
        int WonCount,
        int LostCount,
        decimal OpenKnownValue,
        int OpenUnknownValueCount,
        decimal WeightedOpenKnownValue,
        decimal WonKnownValue,
        decimal? WinRatePercent,
        IReadOnlyList<CrmOpportunity> OverdueFollowUps,
        IReadOnlyList<CrmStageSummary> ByStage);

    /// <summary>
    /// بند عرض سعر. الكمية وسعر الوحدة اختياريان: الفراغ يعني
    /// «غير مُدخل» فلا يُستبدل بصفر أو بواحد عند التحويل لعقد.
    /// </summary>
    public sealed record CrmOfferLine(
        string Description,
        decimal? Quantity = null,
        string? Unit = null,
        decimal? UnitPrice = null);

    /// <summary>
    /// عرض سعر مرتبط بفرصة (بيانات فقط). الخصم والضريبة اختياريان:
    /// الفراغ يعني «غير محدد» وليس صفرًا، فمن أراد «لا خصم» أو
    /// «لا ضريبة» يُدخل صفرًا صريحًا. العملة تُنسخ كما هي ولا
    /// تُفترض عملة افتراضية.
    /// </summary>
    public sealed record CrmOffer(
        string Id,
        string? Number,
        string? ClientName,
        CrmOfferStatus Status,
        IReadOnlyList<CrmOfferLine> Lines,
        string? OpportunityId = null,
        string? Currency = null,
        DateOnly? IssueDate = null,
        DateOnly? ValidUntil = null,
        decimal? DiscountPercent = null,
        decimal? DiscountAmount = null,
        decimal? TaxPercent = null,
        string? Terms = null);

    /// <summary>بند عقد منسوخ من بند العرض كما هو، وإجماليه إن أمكن حسابه.</summary>
    public sealed record CrmContractLine(
        string Description,
        decimal? Quantity,
        string? Unit,
        decimal? UnitPrice,
        decimal? LineTotal);

    /// <summary>
    /// بيانات عقد جاهزة للإنشاء من عرض مقبول (بيانات فقط، بلا حفظ
    /// ولا ترقيم ولا تاريخ يُخترع): كل رقم منسوخ من العرض أو محسوب
    /// منه حسابًا ظاهرًا، وما نقص من العرض يبقى فارغًا هنا ويُذكر
    /// في قائمة النواقص بنتيجة التحويل.
    /// </summary>
    public sealed record CrmContractDraft(
        string? ContractNumber,
        string? ClientName,
        string SourceOfferId,
        string? SourceOfferNumber,
        string? OpportunityId,
        DateOnly? StartDate,
        string? Currency,
        IReadOnlyList<CrmContractLine> Lines,
        decimal? Subtotal,
        decimal? DiscountTotal,
        decimal? NetAmount,
        decimal? TaxAmount,
        decimal? TotalAmount,
        string? Terms);

    /// <summary>
    /// نتيجة تحويل عرض إلى بيانات عقد: مسودة منسوخة إن جاز التحويل،
    /// ونواقص يجب إدخالها قبل إنشاء عقد كامل، وأسباب مانعة إن لم
    /// يجز التحويل أصلًا (عندها المسودة فارغة).
    /// </summary>
    public sealed record CrmOfferConversionResult(
        bool IsComplete,
        CrmContractDraft? Draft,
        IReadOnlyList<string> MissingFields,
        IReadOnlyList<string> Reasons);
}
