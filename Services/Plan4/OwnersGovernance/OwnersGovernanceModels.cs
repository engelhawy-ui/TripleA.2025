
namespace SimpleAccountingAppNew.Services.Plan4.OwnersGovernance
{
    /// <summary>
    /// حوكمة اتحاد الملاك (خطة 4 — مسار 16/20): اجتماعات ونصاب
    /// وتوكيلات وقرارات وصيانة وقائية وأوامر شغل.
    ///
    /// طبقة منطق نقية BCL فقط: بلا قاعدة بيانات ولا واجهة ولا
    /// اعتماد على نماذج الاتحاد القائمة — المدخلات لقطات صريحة
    /// (معرّفات وحدات/اتحاد كما هي في النظام) يجهّزها المستدعي
    /// عند الربط، فلا تُلمس أي بيانات حقيقية هنا.
    ///
    /// تنبيه منهجي: لا نسبة نصاب ولا أغلبية «قانونية» مفترضة في
    /// هذا الكود. كل النسب والحدود (نصاب الدعوة الأولى/الثانية،
    /// مهلة الإخطار، سقف التوكيلات للحامل، عتبة القرار) تأتي من
    /// لائحة الاتحاد نفسه عبر كائنات القواعد، والقيم الجاهزة
    /// (Presets) أمثلة ضبط لا فتوى قانونية.
    /// </summary>
    public sealed class OwnersGovernanceException : InvalidOperationException
    {
        public OwnersGovernanceException(string message) : base(message) { }
    }

    // ===================== الأعضاء والاجتماعات =====================

    /// <summary>نوع اجتماع الجمعية/الاتحاد.</summary>
    public enum OwnersMeetingKind
    {
        /// <summary>اجتماع عادي دوري.</summary>
        Ordinary,
        /// <summary>اجتماع غير عادي (موضوعات جوهرية بحسب اللائحة).</summary>
        Extraordinary
    }

    /// <summary>حالة الاجتماع عبر دورة حياته.</summary>
    public enum OwnersMeetingStatus
    {
        Draft,
        /// <summary>أُرسل الإخطار/الدعوة للأعضاء.</summary>
        NoticeSent,
        /// <summary>انعقد فعلًا.</summary>
        Held,
        /// <summary>أُجّل لموعد آخر (يُحتفظ بالأصل للسجل).</summary>
        Postponed,
        Cancelled
    }

    /// <summary>أساس احتساب النصاب.</summary>
    public enum QuorumBasis
    {
        /// <summary>بعدّ الوحدات الممثَّلة.</summary>
        Units,
        /// <summary>بوزن التصويت (حصة/مساحة×معامل كما يجهّزه المستدعي).</summary>
        VotingWeight,
        /// <summary>بالاثنين معًا: لا يكتمل النصاب إلا بتحقق الشرطين.</summary>
        UnitsAndWeight
    }

    /// <summary>طريقة تمثيل الوحدة في الاجتماع.</summary>
    public enum AttendanceMode
    {
        InPerson,
        ByProxy,
        /// <summary>حضور عن بُعد إن أجازته اللائحة (يضبطه المستدعي).</summary>
        Remote
    }

    /// <summary>
    /// لقطة عضو/وحدة لأغراض الحوكمة: الوزن التصويتي كما تحسبه
    /// لائحة الاتحاد (حصة شائعة أو مساحة×معامل)، وأهلية التصويت
    /// قرارٌ صريح من المستدعي (مثلًا متأخرات تمنع بحسب اللائحة)
    /// مع سببه — الكود لا يخترع سبب حرمان.
    /// </summary>
    public sealed record GovernanceMember(
        int UnitId,
        string UnitCode,
        string? OwnerName,
        decimal VotingWeight,
        bool IsEligibleToVote = true,
        string? IneligibilityReason = null);

    /// <summary>
    /// قواعد نصاب اتحاد بعينه من لائحته: نسبة الدعوة الأولى،
    /// ونسبة الدعوة الثانية إن اختلفت (null = نفس الأولى)،
    /// وأساس الاحتساب، وأدنى مهلة إخطار بالأيام، وسقف عدد
    /// التوكيلات التي يحملها شخص واحد (0 = بلا سقف)، وهل
    /// يُحتسب غير المؤهل للتصويت ضمن إجمالي النصاب أم يُستبعد
    /// من المقام أصلًا.
    /// </summary>
    public sealed record QuorumRule(
        decimal FirstCallFraction,
        decimal? SecondCallFraction,
        QuorumBasis Basis,
        int MinimumNoticeDays,
        int MaxProxiesPerHolder,
        bool CountIneligibleInQuorumBase)
    {
        /// <summary>مثال ضبط شائع: أغلبية الوحدات أولًا، وربعها ثانيًا.</summary>
        public static QuorumRule MajorityThenQuarter(int noticeDays = 15,
            int maxProxiesPerHolder = 0) => new(
                0.5m, 0.25m, QuorumBasis.Units,
                noticeDays, maxProxiesPerHolder,
                CountIneligibleInQuorumBase: true);

        public decimal FractionForCall(int callNumber) =>
            callNumber >= 2 && SecondCallFraction.HasValue
                ? SecondCallFraction.Value
                : FirstCallFraction;
    }

    /// <summary>اجتماع اتحاد واحد كما يُخطَّط ويُعقد ويُوثَّق.</summary>
    public sealed record OwnersMeeting(
        int Id,
        int AssociationId,
        string Title,
        OwnersMeetingKind Kind,
        int CallNumber,
        DateTime ScheduledAt,
        DateOnly? NoticeSentOn,
        IReadOnlyList<string> AgendaItems,
        OwnersMeetingStatus Status,
        string? ChairName = null,
        string? SecretaryName = null,
        string? Location = null,
        DateTime? HeldAt = null);

    /// <summary>
    /// توكيل من وحدة (الموكِّل) لشخص حامل. الحامل قد يكون مالك
    /// وحدة أخرى أو غير مالك، لذا هويته مفتاح نصي حر
    /// (HolderKey) مع اسم للعرض، وHolderUnitId اختياري إن كان
    /// مالكًا. التوكيل إما عام بصلاحية زمنية، أو مقيّد باجتماع
    /// بعينه (MeetingId) — والمقيّد لا يعمل في غيره.
    /// </summary>
    public sealed record OwnersProxyGrant(
        int Id,
        int GrantorUnitId,
        string HolderKey,
        string HolderName,
        int? HolderUnitId,
        DateOnly IssuedOn,
        DateOnly ValidFrom,
        DateOnly? ValidTo,
        int? MeetingId,
        DateOnly? RevokedOn = null,
        string? DocumentReference = null);

    /// <summary>سطر حضور/تمثيل واحد لوحدة في اجتماع.</summary>
    public sealed record AttendanceEntry(
        int UnitId,
        AttendanceMode Mode,
        int? ProxyId = null);

    /// <summary>مشكلة تحقق واحدة: كود ثابت للبرمجة ونص عربي للعرض.</summary>
    public sealed record GovernanceIssue(string Code, string Message,
        int? UnitId = null);

    /// <summary>
    /// نتيجة احتساب النصاب: الممثَّل والمطلوب على الأساسين،
    /// وهل اكتمل، والعجز إن وُجد، وسطور الحضور المرفوضة
    /// بأسبابها (لا تُحتسب ولا تختفي صامتة).
    /// </summary>
    public sealed record QuorumResult(
        bool IsQuorumMet,
        int TotalUnitsInBase,
        int RepresentedUnits,
        int RequiredUnits,
        decimal TotalWeightInBase,
        decimal RepresentedWeight,
        decimal RequiredWeight,
        decimal AppliedFraction,
        IReadOnlyList<int> RepresentedUnitIds,
        IReadOnlyList<GovernanceIssue> InvalidAttendances,
        IReadOnlyList<GovernanceIssue> Warnings)
    {
        public int UnitShortfall =>
            Math.Max(0, RequiredUnits - RepresentedUnits);
        public decimal WeightShortfall =>
            Math.Max(0m, RequiredWeight - RepresentedWeight);
    }

    // ===================== القرارات والتصويت =====================

    /// <summary>اختيار صوت واحد.</summary>
    public enum BallotChoice { For, Against, Abstain }

    /// <summary>مقام نسبة إقرار القرار.</summary>
    public enum ResolutionDenominator
    {
        /// <summary>من الأصوات الصحيحة المُدلى بها دون الممتنعين.</summary>
        VotesCastExcludingAbstain,
        /// <summary>من كل الممثَّلين في الاجتماع (الممتنع في المقام).</summary>
        Represented,
        /// <summary>من كل المؤهلين في الاتحاد حضروا أم غابوا.</summary>
        AllEligible
    }

    /// <summary>مقارنة العتبة: أكبر قطعًا أم على الأقل.</summary>
    public enum ThresholdComparison
    {
        /// <summary>أكبر من النسبة قطعًا (الأغلبية البسيطة: أكثر من النصف).</summary>
        StrictlyGreater,
        /// <summary>النسبة فأكثر (الثلثان مثلًا).</summary>
        AtLeast
    }

    /// <summary>حالة قرار عبر دورة حياته.</summary>
    public enum OwnersResolutionStatus
    {
        Draft,
        Proposed,
        Adopted,
        Rejected,
        Deferred,
        Cancelled
    }

    /// <summary>
    /// قاعدة إقرار قرار: نسبة ومقام ومقارنة، وهل الاحتساب
    /// بالوزن التصويتي أم بعدّ الوحدات. أمثلة الضبط الجاهزة
    /// لا تغني عن لائحة الاتحاد.
    /// </summary>
    public sealed record ResolutionRule(
        decimal RequiredFraction,
        ResolutionDenominator Denominator,
        ThresholdComparison Comparison,
        bool ByVotingWeight)
    {
        /// <summary>أغلبية بسيطة: أكثر من نصف الأصوات المُدلى بها.</summary>
        public static ResolutionRule SimpleMajority(bool byWeight = false) =>
            new(0.5m, ResolutionDenominator.VotesCastExcludingAbstain,
                ThresholdComparison.StrictlyGreater, byWeight);

        /// <summary>أغلبية موصوفة: ثلثا الممثَّلين على الأقل.</summary>
        public static ResolutionRule TwoThirdsOfRepresented(
            bool byWeight = false) =>
            new(2m / 3m, ResolutionDenominator.Represented,
                ThresholdComparison.AtLeast, byWeight);

        /// <summary>إجماع الممثَّلين.</summary>
        public static ResolutionRule UnanimousOfRepresented(
            bool byWeight = false) =>
            new(1m, ResolutionDenominator.Represented,
                ThresholdComparison.AtLeast, byWeight);
    }

    /// <summary>قرار مطروح على اجتماع.</summary>
    public sealed record OwnersResolution(
        int Id,
        int MeetingId,
        string Title,
        string Text,
        ResolutionRule Rule,
        OwnersResolutionStatus Status,
        DateOnly? EffectiveOn = null,
        string? Notes = null);

    /// <summary>صوت وحدة واحدة على قرار (بشخصها أو بتوكيلها).</summary>
    public sealed record OwnersBallot(
        int UnitId,
        BallotChoice Choice,
        int? ProxyId = null);

    /// <summary>محصلة التصويت على قرار واحد.</summary>
    public enum ResolutionOutcome
    {
        Adopted,
        Rejected,
        /// <summary>لا قرار صحيح لعدم اكتمال النصاب.</summary>
        InvalidNoQuorum,
        /// <summary>لا أصوات صحيحة أصلًا فلا حسم.</summary>
        NoValidVotes
    }

    /// <summary>
    /// نتيجة فرز قرار: العدّ والوزن لكل اختيار، والمقام
    /// المستعمل ونسبة التأييد منه، والأصوات المرفوضة بأسبابها.
    /// </summary>
    public sealed record ResolutionTally(
        ResolutionOutcome Outcome,
        int ForUnits, int AgainstUnits, int AbstainUnits,
        decimal ForWeight, decimal AgainstWeight, decimal AbstainWeight,
        decimal DenominatorValue,
        decimal ForShareOfDenominator,
        IReadOnlyList<GovernanceIssue> InvalidBallots)
    {
        public int ValidBallots => ForUnits + AgainstUnits + AbstainUnits;
    }

    // ===================== الصيانة الوقائية =====================

    /// <summary>وحدة دورية خطة الصيانة.</summary>
    public enum MaintenanceFrequencyUnit { Days, Weeks, Months, Years }

    /// <summary>كيف يُحسب الاستحقاق التالي بعد تنفيذ.</summary>
    public enum MaintenanceReschedulePolicy
    {
        /// <summary>
        /// جدول ثابت من تاريخ الإرساء: التنفيذ المبكر/المتأخر
        /// لا يزيح المواعيد التالية (فحص أسانسير شهري مثلًا).
        /// </summary>
        FixedSchedule,
        /// <summary>من تاريخ التنفيذ الفعلي الأخير.</summary>
        FromCompletion
    }

    /// <summary>حالة استحقاق صيانة في لحظة فحص.</summary>
    public enum MaintenanceDueStatus
    {
        Inactive,
        Upcoming,
        /// <summary>داخل مهلة التنبيه المسبق.</summary>
        DueSoon,
        DueToday,
        /// <summary>فات الموعد لكن داخل فترة السماح.</summary>
        InGracePeriod,
        Overdue
    }

    /// <summary>
    /// خطة صيانة وقائية لأصل/مرفق مشترك (أسانسير، مضخات،
    /// خزانات، مولد...): دورية وتاريخ إرساء وفترة سماح وتكلفة
    /// تقديرية ومسؤول وقائمة فحص إلزامية عند التنفيذ.
    /// </summary>
    public sealed record PreventiveMaintenancePlan(
        int Id,
        int AssociationId,
        string AssetName,
        string TaskTitle,
        MaintenanceFrequencyUnit FrequencyUnit,
        int IntervalCount,
        DateOnly AnchorDate,
        MaintenanceReschedulePolicy Policy,
        int GraceDays,
        int LeadAlertDays,
        decimal? EstimatedCost,
        string? ResponsibleName,
        bool IsActive,
        DateOnly? LastCompletedOn = null,
        IReadOnlyList<string>? ChecklistItems = null);

    /// <summary>استحقاق واحد محسوب من خطة، بحالته في تاريخ الفحص.</summary>
    public sealed record MaintenanceOccurrence(
        int PlanId,
        DateOnly DueOn,
        MaintenanceDueStatus Status,
        int DaysUntilDue,
        int DaysOverdue);

    /// <summary>تنفيذ صيانة مسجل: تاريخ وتكلفة فعلية وبنود منجزة.</summary>
    public sealed record MaintenanceCompletion(
        int PlanId,
        DateOnly CompletedOn,
        decimal? ActualCost,
        string? PerformedBy,
        IReadOnlyList<string> CompletedChecklistItems,
        string? Notes = null);

    // ===================== أوامر الشغل =====================

    /// <summary>منشأ أمر الشغل.</summary>
    public enum WorkOrderSource
    {
        Manual,
        PreventiveMaintenance,
        /// <summary>تنفيذًا لقرار جمعية معتمد.</summary>
        Resolution,
        Emergency,
        ResidentRequest
    }

    /// <summary>أولوية أمر الشغل.</summary>
    public enum WorkOrderPriority { Low, Normal, High, Urgent }

    /// <summary>حالة أمر الشغل عبر دورة حياته.</summary>
    public enum WorkOrderStatus
    {
        New,
        Assigned,
        InProgress,
        OnHold,
        Completed,
        /// <summary>تم التحقق من التنفيذ (غير المنفِّذ إن اشترطت السياسة).</summary>
        Verified,
        Closed,
        Cancelled
    }

    /// <summary>
    /// أمر شغل واحد لاتحاد: منشأه وأولويته ومسنده وموعد
    /// استحقاقه وتكلفتاه التقديرية والفعلية وبيانات إتمامه
    /// والتحقق منه. الفلوس decimal دائمًا.
    /// </summary>
    public sealed record OwnersWorkOrder(
        int Id,
        int AssociationId,
        string Title,
        string? Description,
        WorkOrderSource Source,
        int? SourceReferenceId,
        WorkOrderPriority Priority,
        WorkOrderStatus Status,
        DateTime CreatedAt,
        DateTime? DueAt,
        string? AssignedTo,
        decimal? EstimatedCost,
        decimal? ActualCost,
        DateTime? CompletedAt,
        string? CompletedBy,
        string? CompletionNote,
        string? VerifiedBy);

    /// <summary>
    /// سياسة مدد الاستجابة/الإنجاز بالساعات لكل أولوية، وهل
    /// يُشترط أن يتحقق من الإتمام شخص غير المنفِّذ، وهل
    /// التكلفة الفعلية إلزامية قبل الإتمام.
    /// </summary>
    public sealed record WorkOrderSlaPolicy(
        int LowHours, int NormalHours, int HighHours, int UrgentHours,
        bool RequireDifferentVerifier,
        bool RequireActualCostOnCompletion)
    {
        public static WorkOrderSlaPolicy Default => new(
            LowHours: 24 * 14, NormalHours: 24 * 7,
            HighHours: 48, UrgentHours: 8,
            RequireDifferentVerifier: true,
            RequireActualCostOnCompletion: false);

        public int HoursFor(WorkOrderPriority priority) => priority switch
        {
            WorkOrderPriority.Low => LowHours,
            WorkOrderPriority.Normal => NormalHours,
            WorkOrderPriority.High => HighHours,
            WorkOrderPriority.Urgent => UrgentHours,
            _ => NormalHours
        };
    }

    /// <summary>نتيجة فحص انتقال حالة أمر شغل.</summary>
    public sealed record WorkOrderTransitionCheck(
        bool Allowed,
        IReadOnlyList<GovernanceIssue> Issues);

    /// <summary>ملخص أوامر شغل اتحاد في لحظة فحص.</summary>
    public sealed record WorkOrderSummary(
        int TotalCount,
        int OpenCount,
        int OverdueOpenCount,
        int UrgentOpenCount,
        int CompletedOrBeyondCount,
        int CancelledCount,
        decimal EstimatedCostOfCompleted,
        decimal ActualCostOfCompleted,
        IReadOnlyDictionary<WorkOrderStatus, int> CountByStatus,
        IReadOnlyList<OwnersWorkOrder> OverdueSorted);

    /// <summary>
    /// لوحة حوكمة اتحاد في تاريخ فحص: اجتماعات قادمة، قرارات
    /// معلقة، صيانة مستحقة/متأخرة، وأوامر شغل مفتوحة متأخرة —
    /// كلها مشتقة من السجلات المُمرَّرة، بلا أرقام مخترعة.
    /// </summary>
    public sealed record OwnersGovernanceDashboard(
        DateOnly AsOf,
        int UpcomingMeetingsCount,
        OwnersMeeting? NextMeeting,
        int PendingResolutionsCount,
        int AdoptedResolutionsCount,
        IReadOnlyList<MaintenanceOccurrence> DueOrOverdueMaintenance,
        WorkOrderSummary WorkOrders);
}
