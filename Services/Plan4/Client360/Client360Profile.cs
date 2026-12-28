// Client360Profile.cs
// [خطة 4 — مسار 3/20] أشكال مخرجات ملف العميل 360 درجة:
// ملخصات مجمعة جاهزة للعرض، بلا منطق حسابي هنا (الحساب كله
// في Client360Aggregator). كل قائمة مرتّبة ترتيبًا حتميًا
// موثقًا عند منتجها، وكل مبلغ مقرب لخانتين عشريتين.

namespace SimpleAccountingAppNew.Services.Plan4.Client360
{
    /// <summary>خطورة تنبيه في ملف العميل.</summary>
    public enum Client360AlertSeverity
    {
        Info,
        Warning,
        Critical
    }

    /// <summary>نوع تنبيه في ملف العميل.</summary>
    public enum Client360AlertKind
    {
        OverdueDue,
        DueSoon,
        LicenseExpired,
        LicenseExpiringSoon,
        DocumentExpired,
        DocumentExpiringSoon,
        ProjectOverdue,
        InactiveClientWithOutstanding,
        ContractOverpaid
    }

    /// <summary>مستوى الانتباه العام لملف العميل.</summary>
    public enum Client360AttentionLevel
    {
        None,
        Info,
        Warning,
        Critical
    }

    /// <summary>نوع عيب بيانات رُصد أثناء التجميع ولم يُخفَ.</summary>
    public enum Client360DataIssueKind
    {
        NegativeAmount,
        EndBeforeStart,
        ExpiryBeforeIssue,
        ProgressOutOfRange,
        FutureActivity,
        MissingIdentifier,
        /// <summary>مراحل فوترة لا تتسق مع إجمالي عقدها أو مدفوعها.</summary>
        BillingPhaseMismatch
    }

    /// <summary>حالة مرحلة فوترة كما تُعرض، مشتقة في المجمّع لا عند المصدر.</summary>
    public enum Client360BillingPhaseStatus
    {
        /// <summary>مرحلة معلومة بلا مبلغ معروف (جدول سداد نصي).</summary>
        UnknownAmount,
        /// <summary>مبلغ معروف بلا موعد استحقاق مؤرخ.</summary>
        Unscheduled,
        /// <summary>استحقت محاسبيًا فعلًا وسدادها غير مخصص لها بيقين.</summary>
        Accrued,
        Scheduled,
        DueSoon,
        Overdue,
        PartiallyPaid,
        Paid
    }

    /// <summary>عدّ حسب مفتاح نصي (نوع نشاط مثلًا).</summary>
    public sealed record Client360CountByKind(string Kind, int Count);

    /// <summary>عدّ حسب حالة عقد.</summary>
    public sealed record Client360ContractStatusCount(
        Client360ContractStatus Status, int Count);

    /// <summary>عدّ حسب حالة ترخيص.</summary>
    public sealed record Client360LicenseStatusCount(
        Client360LicenseStatus Status, int Count);

    /// <summary>عدّ حسب حالة مشروع.</summary>
    public sealed record Client360ProjectStatusCount(
        Client360ProjectStatus Status, int Count);

    /// <summary>
    /// إجماليات العقود لعملة واحدة. العملة الفارغة تعني غير
    /// محددة عند المصدر، ولا تُدمج مع عملة معروفة أبدًا.
    /// </summary>
    public sealed record Client360ContractMoneySummary(
        string Currency,
        decimal TotalAmount,
        decimal PaidAmount,
        decimal OutstandingAmount,
        decimal OverpaidAmount,
        int ContractCount);

    /// <summary>
    /// أرصدة مستقلة لعملة واحدة باتجاه صريح: المستحق على
    /// العميل موجب، والرصيد لصالحه قيمة موجبة في حقلها،
    /// والصافي = المستحق ناقص لصالحه.
    /// </summary>
    public sealed record Client360BalanceSummary(
        string Currency,
        decimal ReceivableAmount,
        decimal CreditAmount,
        decimal NetAmount,
        int LineCount);

    /// <summary>
    /// الصافي العام لعملة واحدة: باقي العقود زائد صافي
    /// الأرصدة المستقلة. الموجب مستحق على العميل، والسالب
    /// لصالحه. يفترض أن الأرصدة المستقلة لا تكرر باقي العقود
    /// (عقد الإدخال الموثق في Client360BalanceDto).
    /// </summary>
    public sealed record Client360NetPositionSummary(
        string Currency,
        decimal ContractOutstandingAmount,
        decimal ContractOverpaidAmount,
        decimal IndependentNetAmount,
        decimal NetAmount);

    /// <summary>إجماليات المستحقات المجدولة لعملة واحدة.</summary>
    public sealed record Client360DueMoneySummary(
        string Currency,
        decimal OverdueAmount,
        decimal DueSoonAmount,
        decimal UpcomingAmount,
        decimal TotalOpenAmount);

    /// <summary>
    /// مرحلة فوترة كما تُعرض: باقيها إن عُرف مبلغها ومدفوعها
    /// معًا (وإلا فارغ = غير مؤكد لا صفر)، وحالتها الزمنية.
    /// </summary>
    public sealed record Client360BillingPhaseLine(
        Client360BillingPhaseDto Phase,
        decimal? RemainingAmount,
        Client360BillingPhaseStatus Status,
        bool IsOverdue,
        bool IsDueSoon);

    /// <summary>عقد كما يُعرض في الملف مع باقيه ومراحل فوترته المحسوبة.</summary>
    public sealed record Client360ContractLine(
        Client360ContractDto Contract,
        decimal OutstandingAmount,
        decimal OverpaidAmount,
        bool CountsTowardTotals)
    {
        /// <summary>مراحل فوترة العقد مرتّبة بتسلسلها ثم موعدها.</summary>
        public IReadOnlyList<Client360BillingPhaseLine> BillingPhases
        { get; init; } = Array.Empty<Client360BillingPhaseLine>();

        /// <summary>مجموع مبالغ المراحل المعروفة القيمة وحده.</summary>
        public decimal KnownBillingPhaseAmount { get; init; }

        /// <summary>مراحل بلا مبلغ معروف (لا تدخل أي مجموع).</summary>
        public int UnknownBillingPhaseCount { get; init; }

        /// <summary>مراحل مؤرخة فات موعدها وباقيها مؤكد غير مسدد.</summary>
        public int OverdueBillingPhaseCount { get; init; }
    }

    /// <summary>ترخيص كما يُعرض مع أيام متبقية لانتهائه.</summary>
    public sealed record Client360LicenseLine(
        Client360LicenseDto License,
        int? DaysToExpiry,
        bool IsExpired);

    /// <summary>مشروع كما يُعرض مع نسبته المطبَّعة وتأخره.</summary>
    public sealed record Client360ProjectLine(
        Client360ProjectDto Project,
        decimal? EffectiveProgressPercent,
        bool IsOverdue,
        int? DaysOverdue);

    /// <summary>مستند كما يُعرض مع أيام متبقية لانتهائه.</summary>
    public sealed record Client360DocumentLine(
        Client360DocumentDto Document,
        int? DaysToExpiry,
        bool IsExpired);

    /// <summary>
    /// مستحق مجدول كما يُعرض: باقيه، وأيام حتى استحقاقه
    /// (سالب = متأخر منذ كذا يوم)، وحالته الزمنية.
    /// </summary>
    public sealed record Client360DueLine(
        Client360DueItemDto DueItem,
        decimal RemainingAmount,
        int DaysToDue,
        bool IsOpen,
        bool IsOverdue,
        bool IsDueSoon);

    /// <summary>
    /// تنبيه واحد. DaysDelta سالب يعني فات الموعد منذ كذا
    /// يوم، وموجب يعني بعد كذا يوم، وnull بلا موعد مرتبط.
    /// </summary>
    public sealed record Client360Alert(
        Client360AlertKind Kind,
        Client360AlertSeverity Severity,
        string Title,
        string RelatedId,
        DateTime? Date,
        int? DaysDelta,
        decimal? Amount,
        string Currency);

    /// <summary>
    /// عيب بيانات رُصد ولم يُخفَ: التجميع يكمل بقيم مطبَّعة
    /// (سالب المبلغ يُعامل صفرًا في الإجماليات مثلًا) ويُظهر
    /// العيب هنا ليُصلح عند مصدره.
    /// </summary>
    public sealed record Client360DataIssue(
        Client360DataIssueKind Kind,
        string Section,
        string RelatedId,
        string Message);

    /// <summary>قسم العقود في ملف العميل.</summary>
    public sealed record Client360ContractsSection(
        int TotalCount,
        IReadOnlyList<Client360ContractStatusCount> CountsByStatus,
        IReadOnlyList<Client360ContractMoneySummary> MoneyByCurrency,
        IReadOnlyList<Client360ContractLine> Lines)
    {
        /// <summary>كل مراحل فوترة عقود الملف مجمّعة.</summary>
        public int BillingPhaseCount { get; init; }
    }

    /// <summary>قسم التراخيص في ملف العميل.</summary>
    public sealed record Client360LicensesSection(
        int TotalCount,
        IReadOnlyList<Client360LicenseStatusCount> CountsByStatus,
        int ExpiredCount,
        int ExpiringSoonCount,
        DateTime? NearestExpiryDate,
        IReadOnlyList<Client360LicenseLine> Lines);

    /// <summary>قسم المشروعات في ملف العميل.</summary>
    public sealed record Client360ProjectsSection(
        int TotalCount,
        IReadOnlyList<Client360ProjectStatusCount> CountsByStatus,
        int OverdueCount,
        decimal? AverageProgressPercent,
        int ProgressSampleCount,
        IReadOnlyList<Client360ProjectLine> Lines);

    /// <summary>قسم الأرصدة المستقلة والصافي العام.</summary>
    public sealed record Client360BalancesSection(
        int LineCount,
        IReadOnlyList<Client360BalanceSummary> ByCurrency,
        IReadOnlyList<Client360NetPositionSummary> NetPositionByCurrency);

    /// <summary>قسم الأنشطة: عدّ وحديث وآخر نشاط.</summary>
    public sealed record Client360ActivitiesSection(
        int TotalCount,
        DateTime? LastActivityAt,
        IReadOnlyList<Client360CountByKind> CountsByKind,
        IReadOnlyList<Client360ActivityDto> Recent);

    /// <summary>قسم المستندات في ملف العميل.</summary>
    public sealed record Client360DocumentsSection(
        int TotalCount,
        int ArchivedCount,
        int ExpiredCount,
        int ExpiringSoonCount,
        int NoExpiryDateCount,
        IReadOnlyList<Client360DocumentLine> Lines);

    /// <summary>قسم المستحقات المجدولة في ملف العميل.</summary>
    public sealed record Client360DuesSection(
        int TotalCount,
        int OpenCount,
        int OverdueCount,
        int DueSoonCount,
        DateTime? NextDueDate,
        IReadOnlyList<Client360DueMoneySummary> MoneyByCurrency,
        IReadOnlyList<Client360DueLine> Lines);

    /// <summary>ملف العميل 360 درجة كاملًا بعد التجميع.</summary>
    public sealed record Client360Profile(
        Client360ClientDto Client,
        DateTime AsOfDate,
        Client360AttentionLevel AttentionLevel,
        Client360ContractsSection Contracts,
        Client360LicensesSection Licenses,
        Client360ProjectsSection Projects,
        Client360BalancesSection Balances,
        Client360ActivitiesSection Activities,
        Client360DocumentsSection Documents,
        Client360DuesSection Dues,
        IReadOnlyList<Client360Alert> Alerts,
        IReadOnlyList<Client360DataIssue> DataIssues);
}
