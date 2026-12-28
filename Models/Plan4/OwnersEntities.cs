using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Models.Plan4
{
    /// <summary>
    /// خطة 4 — موجة 3 (حفظ اتحاد الملاك): كيانات EF لصناديق
    /// الاتحاد ومطالباته وإيصالاته واجتماعاته وصيانته، مطابقة
    /// حرفيًا لجداول الاتحاد في خطة الحفظ
    /// (Services/Plan4/Persistence/Plan4PersistencePlan):
    /// نفس أسماء الجداول والأعمدة والأطوال وأنواع الفلوس.
    ///
    /// حدود هذه الموجة صريحة:
    /// - لا DbSet في AppDbContext هنا، ولا Migration، ولا أي
    ///   ربط ببيانات حية. التوصيل خطوة لاحقة منفصلة تستدعي
    ///   Plan4OwnersModelConfiguration.Configure داخل
    ///   OnModelCreating ثم تولّد ترحيلًا إضافيًا.
    /// - طبقة Models لا تعتمد على Services (حارس حدود قائم)،
    ///   لذا التعدادات هنا نسخ بقيم منطق الاتحاد والحوكمة
    ///   نفسها تمامًا، والمستودع يحوّل بينها بالصبّ المباشر.
    /// - ما هو مشتق لا يُخزَّن: رصيد الصندوق الجاري، مخصص
    ///   المطالبة ومتبقيها وحالتها، الدفع المقدم المتبقي،
    ///   واستحقاق الصيانة التالي — كلها تُحسب من الصفوف.
    /// - CompanyId على جذر الاتحاد فقط؛ الأبناء يرثون النطاق
    ///   من آبائهم. مفتاحه الخارجي لجدول الشركات مؤجل حتى
    ///   يُؤكَّد اسم الجدول الفعلي قبل أي ترحيل.
    /// الفلوس decimal(18,2) دائمًا، وكسور النصاب decimal(9,6)،
    /// والوزن التصويتي decimal(18,3). لا double في أي عمود.
    /// التخزين (مهمة 45): [Precision] فقط بلا TypeName —
    /// TEXT مضبوط في SQLite (decimal(p,s) المعلن ألفته
    /// NUMERIC فيُخزن REAL فعليًا) وnumeric(p,s) في
    /// PostgreSQL من وجه الدقة نفسه.
    /// </summary>

    // ===================== تعدادات بقيم منطق الاتحاد =====================

    /// <summary>صندوق الاتحاد: تشغيل/احتياطي/وديعة (قيم OwnersFundKind).</summary>
    public enum Plan4OwnersFundKind
    {
        Operating = 1,
        Reserve = 2,
        Deposit = 3
    }

    /// <summary>حالة الإيصال (قيم OwnersReceiptStatus).</summary>
    public enum Plan4OwnersReceiptStatus
    {
        Posted = 0,
        Reversed = 1
    }

    /// <summary>مصدر تخصيص لمطالبة (قيم OwnersAllocationSource).</summary>
    public enum Plan4OwnersAllocationSource
    {
        ReceiptCash = 0,
        Advance = 1
    }

    /// <summary>نوع الاجتماع (قيم OwnersMeetingKind).</summary>
    public enum Plan4OwnersMeetingKind
    {
        Ordinary = 0,
        Extraordinary = 1
    }

    /// <summary>حالة الاجتماع (قيم OwnersMeetingStatus).</summary>
    public enum Plan4OwnersMeetingStatus
    {
        Draft = 0,
        NoticeSent = 1,
        Held = 2,
        Postponed = 3,
        Cancelled = 4
    }

    /// <summary>أساس النصاب (قيم QuorumBasis).</summary>
    public enum Plan4OwnersQuorumBasis
    {
        Units = 0,
        VotingWeight = 1,
        UnitsAndWeight = 2
    }

    /// <summary>طريقة التمثيل (قيم AttendanceMode؛ ByProxy = 1).</summary>
    public enum Plan4OwnersAttendanceMode
    {
        InPerson = 0,
        ByProxy = 1,
        Remote = 2
    }

    /// <summary>اختيار الصوت (قيم BallotChoice).</summary>
    public enum Plan4OwnersBallotChoice
    {
        For = 0,
        Against = 1,
        Abstain = 2
    }

    /// <summary>مقام نسبة القرار (قيم ResolutionDenominator).</summary>
    public enum Plan4OwnersResolutionDenominator
    {
        VotesCastExcludingAbstain = 0,
        Represented = 1,
        AllEligible = 2
    }

    /// <summary>مقارنة عتبة القرار (قيم ThresholdComparison).</summary>
    public enum Plan4OwnersThresholdComparison
    {
        StrictlyGreater = 0,
        AtLeast = 1
    }

    /// <summary>حالة القرار (قيم OwnersResolutionStatus).</summary>
    public enum Plan4OwnersResolutionStatus
    {
        Draft = 0,
        Proposed = 1,
        Adopted = 2,
        Rejected = 3,
        Deferred = 4,
        Cancelled = 5
    }

    /// <summary>وحدة دورية الصيانة (قيم MaintenanceFrequencyUnit).</summary>
    public enum Plan4OwnersMaintenanceFrequencyUnit
    {
        Days = 0,
        Weeks = 1,
        Months = 2,
        Years = 3
    }

    /// <summary>سياسة إعادة الجدولة (قيم MaintenanceReschedulePolicy).</summary>
    public enum Plan4OwnersMaintenanceReschedulePolicy
    {
        FixedSchedule = 0,
        FromCompletion = 1
    }

    /// <summary>منشأ أمر الشغل (قيم WorkOrderSource).</summary>
    public enum Plan4OwnersWorkOrderSource
    {
        Manual = 0,
        PreventiveMaintenance = 1,
        Resolution = 2,
        Emergency = 3,
        ResidentRequest = 4
    }

    /// <summary>أولوية أمر الشغل (قيم WorkOrderPriority).</summary>
    public enum Plan4OwnersWorkOrderPriority
    {
        Low = 0,
        Normal = 1,
        High = 2,
        Urgent = 3
    }

    /// <summary>حالة أمر الشغل (قيم WorkOrderStatus).</summary>
    public enum Plan4OwnersWorkOrderStatus
    {
        New = 0,
        Assigned = 1,
        InProgress = 2,
        OnHold = 3,
        Completed = 4,
        Verified = 5,
        Closed = 6,
        Cancelled = 7
    }

    // ===================== قواعد مشتركة =====================

    /// <summary>
    /// كيان قابل للتحديث: مفتاح كبير، توكن تزامن متفائل يزيد
    /// عند كل تحديث (يفرضه المستودع)، وختمَا إنشاء وتحديث UTC.
    /// </summary>
    public abstract class Plan4OwnersEntity
    {
        [Key]
        public long Id { get; set; }

        public long RowVersion { get; set; }

        public DateTime CreatedAtUtc { get; set; }

        public DateTime UpdatedAtUtc { get; set; }
    }

    /// <summary>صف تاريخ مالي يُضاف ولا يُعدَّل: ختم إنشاء فقط.</summary>
    public abstract class Plan4OwnersAppendOnlyEntity
    {
        [Key]
        public long Id { get; set; }

        public DateTime CreatedAtUtc { get; set; }
    }

    // ===================== الجذر والوحدات والصناديق =====================

    /// <summary>
    /// اتحاد ملاك واحد ببادئة إيصالاته وأول رقم ترحيل دفتر
    /// ورقي. AssociationKey هو مفتاح الاتحاد النصي في منطق
    /// الصناديق، فريد داخل الشركة.
    /// </summary>
    [Table("Plan4OwnersAssociations")]
    public class Plan4OwnersAssociation : Plan4OwnersEntity
    {
        /// <summary>نطاق الشركة؛ مفتاح خارجي مؤجل (انظر رأس الملف).</summary>
        public long CompanyId { get; set; }

        [Required]
        [MaxLength(64)]
        public string AssociationKey { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required]
        [MaxLength(12)]
        public string ReceiptPrefix { get; set; } = string.Empty;

        public int FirstReceiptSequence { get; set; } = 1;

        public bool IsActive { get; set; } = true;
    }

    /// <summary>
    /// وحدة داخل اتحاد: كودها فريد داخل الاتحاد، ووزنها
    /// التصويتي وأهليتها كما يقررها المستدعي من اللائحة —
    /// الحرمان بلا سبب مكتوب مرفوض بقيد فحص.
    /// </summary>
    [Table("Plan4OwnersUnits")]
    public class Plan4OwnersUnit : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(64)]
        public string UnitCode { get; set; } = string.Empty;

        [MaxLength(200)]
        public string? UnitLabel { get; set; }

        [MaxLength(200)]
        public string? OwnerName { get; set; }

        [Precision(18, 3)]
        public decimal VotingWeight { get; set; }

        public bool IsEligibleToVote { get; set; } = true;

        [MaxLength(500)]
        public string? IneligibilityReason { get; set; }

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }
    }

    /// <summary>
    /// صندوق واحد من الثلاثة برصيده الافتتاحي الصريح فقط؛
    /// الرصيد الجاري مشتق من الإيصالات والمصروفات والتحويلات
    /// والردود، لا عمود مخزن يتناقض معها. الاحتياطي والوديعة
    /// مقيّدان: افتتاحي سالب لهما مرفوض بقيد فحص.
    /// </summary>
    [Table("Plan4OwnersFunds")]
    public class Plan4OwnersFund : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal OpeningBalance { get; set; }

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }
    }

    // ===================== المطالبات والإيصالات =====================

    /// <summary>
    /// مطالبة على وحدة داخل صندوق بعينه. ClaimId هو معرّف
    /// المطالبة النصي في منطق الصناديق، فريد داخل الاتحاد.
    /// المخصص والمتبقي والحالة مشتقة من التخصيصات القائمة؛
    /// الإلغاء بسبب مكتوب والصف يبقى ظاهرًا خارج الحساب.
    /// </summary>
    [Table("Plan4OwnersClaims")]
    public class Plan4OwnersClaim : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(64)]
        public string ClaimId { get; set; } = string.Empty;

        public long UnitId { get; set; }

        public Plan4OwnersFundKind FundKind { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public DateOnly DueDate { get; set; }

        public DateOnly IssuedDate { get; set; }

        public bool IsCancelled { get; set; }

        [MaxLength(500)]
        public string? CancelReason { get; set; }

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }

        [ForeignKey(nameof(UnitId))]
        public virtual Plan4OwnersUnit? Unit { get; set; }
    }

    /// <summary>
    /// إيصال تحصيل مرقّم سنويًا: الرقم فريد ولا يُعاد استخدامه
    /// بعد العكس أبدًا، ومفتاح عدم التكرار فريد مفلتر، وباقي
    /// الإيصال دفع مقدم محفوظ لوحدته وصندوقه (الأصلي وما
    /// طُبّق منه وما رُدّ؛ المتبقي مشتق). العكس برقم مستقل
    /// وتاريخ وسبب، وكلها إلزامية معًا أو غائبة معًا.
    /// </summary>
    [Table("Plan4OwnersReceipts")]
    public class Plan4OwnersReceipt : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(64)]
        public string Number { get; set; } = string.Empty;

        public int Sequence { get; set; }

        public int ReceiptYear { get; set; }

        public long UnitId { get; set; }

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public DateOnly ReceiptDate { get; set; }

        [MaxLength(64)]
        public string? Method { get; set; }

        [MaxLength(128)]
        public string? Reference { get; set; }

        public Plan4OwnersFundKind AdvanceFundKind { get; set; }

        [Precision(18, 2)]
        public decimal AdvanceOriginalAmount { get; set; }

        [Precision(18, 2)]
        public decimal AdvanceAppliedAmount { get; set; }

        [Precision(18, 2)]
        public decimal AdvanceRefundedAmount { get; set; }

        public Plan4OwnersReceiptStatus Status { get; set; }

        [MaxLength(64)]
        public string? ReversalNumber { get; set; }

        public DateOnly? ReversalDate { get; set; }

        [MaxLength(500)]
        public string? ReversalReason { get; set; }

        [MaxLength(128)]
        public string? IdempotencyKey { get; set; }

        /// <summary>الدفع المقدم المتبقي — مشتق، لا عمود.</summary>
        [NotMapped]
        public decimal AdvanceRemaining =>
            Status == Plan4OwnersReceiptStatus.Reversed
                ? 0m
                : AdvanceOriginalAmount - AdvanceAppliedAmount
                    - AdvanceRefundedAmount;

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }

        [ForeignKey(nameof(UnitId))]
        public virtual Plan4OwnersUnit? Unit { get; set; }

        public virtual ICollection<Plan4OwnersReceiptAllocation>
            Allocations { get; set; } =
            new List<Plan4OwnersReceiptAllocation>();
    }

    /// <summary>
    /// تخصيص مبلغ من إيصال لمطالبة بعينها: نقد الإيصال مباشرة
    /// أو دفعه المقدم لاحقًا، وكلاهما مربوط بالإيصال الأصلي
    /// فيعكسه عكسُه (IsReversed) ويبقى الصف للتدقيق.
    /// </summary>
    [Table("Plan4OwnersReceiptAllocations")]
    public class Plan4OwnersReceiptAllocation
    {
        [Key]
        public long Id { get; set; }

        public long ReceiptId { get; set; }

        /// <summary>المفتاح البديل لصف المطالبة (لا ClaimId النصي).</summary>
        public long ClaimId { get; set; }

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public Plan4OwnersAllocationSource Source { get; set; }

        public DateOnly AllocationDate { get; set; }

        public bool IsReversed { get; set; }

        [ForeignKey(nameof(ReceiptId))]
        public virtual Plan4OwnersReceipt? Receipt { get; set; }

        [ForeignKey(nameof(ClaimId))]
        public virtual Plan4OwnersClaim? Claim { get; set; }
    }

    // ===================== حركات الصناديق =====================

    /// <summary>مصروف من صندوق بعينه؛ الوديعة لا تُصرف مصروفًا أبدًا.</summary>
    [Table("Plan4OwnersFundExpenses")]
    public class Plan4OwnersFundExpense : Plan4OwnersAppendOnlyEntity
    {
        public long AssociationId { get; set; }

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public DateOnly ExpenseDate { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        [MaxLength(128)]
        public string? Reference { get; set; }

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }
    }

    /// <summary>
    /// تحويل بين صندوقين بسبب مكتوب إلزامي؛ الوديعة لا تخرج
    /// تحويلًا أبدًا، ولا تحويل من صندوق لنفسه.
    /// </summary>
    [Table("Plan4OwnersFundTransfers")]
    public class Plan4OwnersFundTransfer : Plan4OwnersAppendOnlyEntity
    {
        public long AssociationId { get; set; }

        public Plan4OwnersFundKind FromFundKind { get; set; }

        public Plan4OwnersFundKind ToFundKind { get; set; }

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public DateOnly TransferDate { get; set; }

        [Required]
        [MaxLength(500)]
        public string Reason { get; set; } = string.Empty;

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }
    }

    /// <summary>
    /// رد دفع مقدم (أو وديعة) لصاحبه من صندوقه بسبب مكتوب؛
    /// حصة كل إيصال مصدر في صفوف المصادر التابعة.
    /// </summary>
    [Table("Plan4OwnersAdvanceRefunds")]
    public class Plan4OwnersAdvanceRefund : Plan4OwnersAppendOnlyEntity
    {
        public long AssociationId { get; set; }

        public long UnitId { get; set; }

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public DateOnly RefundDate { get; set; }

        [Required]
        [MaxLength(500)]
        public string Reason { get; set; } = string.Empty;

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }

        [ForeignKey(nameof(UnitId))]
        public virtual Plan4OwnersUnit? Unit { get; set; }

        public virtual ICollection<Plan4OwnersAdvanceRefundSource>
            Sources { get; set; } =
            new List<Plan4OwnersAdvanceRefundSource>();
    }

    /// <summary>حصة إيصال مصدر واحد في رد دفع مقدم (للتدقيق والعكس).</summary>
    [Table("Plan4OwnersAdvanceRefundSources")]
    public class Plan4OwnersAdvanceRefundSource
    {
        public long RefundId { get; set; }

        public long ReceiptId { get; set; }

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        [ForeignKey(nameof(RefundId))]
        public virtual Plan4OwnersAdvanceRefund? Refund { get; set; }

        [ForeignKey(nameof(ReceiptId))]
        public virtual Plan4OwnersReceipt? Receipt { get; set; }
    }

    // ===================== الاجتماعات والحوكمة =====================

    /// <summary>
    /// قواعد نصاب الاتحاد من لائحته مؤرخة بسريانها؛ لا نسبة
    /// «قانونية» مفترضة في الكود. الاجتماع يشير للقاعدة
    /// المطبقة عليه فيبقى حسابه قابلًا لإعادة التحقق.
    /// </summary>
    [Table("Plan4OwnersQuorumRules")]
    public class Plan4OwnersQuorumRule : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Precision(9, 6)]
        public decimal FirstCallFraction { get; set; }

        [Precision(9, 6)]
        public decimal? SecondCallFraction { get; set; }

        public Plan4OwnersQuorumBasis Basis { get; set; }

        public int MinimumNoticeDays { get; set; }

        /// <summary>سقف توكيلات الحامل الواحد (0 = بلا سقف).</summary>
        public int MaxProxiesPerHolder { get; set; }

        public bool CountIneligibleInQuorumBase { get; set; }

        public DateOnly EffectiveFrom { get; set; }

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }
    }

    /// <summary>
    /// اجتماع جمعية بدعوته وحالته وقاعدة نصابه؛ بنود جدول
    /// أعماله وحضوره وقراراته في جداول تابعة مرتبة/مفهرسة.
    /// </summary>
    [Table("Plan4OwnersMeetings")]
    public class Plan4OwnersMeeting : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public long? QuorumRuleId { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        public Plan4OwnersMeetingKind Kind { get; set; }

        public int CallNumber { get; set; } = 1;

        public DateTime ScheduledAtUtc { get; set; }

        public DateOnly? NoticeSentOn { get; set; }

        public Plan4OwnersMeetingStatus Status { get; set; }

        [MaxLength(200)]
        public string? ChairName { get; set; }

        [MaxLength(200)]
        public string? SecretaryName { get; set; }

        [MaxLength(300)]
        public string? Location { get; set; }

        public DateTime? HeldAtUtc { get; set; }

        /// <summary>نص محضر الاجتماع المنعقد (مهمة 59).</summary>
        [MaxLength(8000)]
        public string? MinutesText { get; set; }

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }

        [ForeignKey(nameof(QuorumRuleId))]
        public virtual Plan4OwnersQuorumRule? QuorumRule { get; set; }

        public virtual ICollection<Plan4OwnersMeetingAgendaItem>
            AgendaItems { get; set; } =
            new List<Plan4OwnersMeetingAgendaItem>();

        public virtual ICollection<Plan4OwnersMeetingAttendance>
            Attendances { get; set; } =
            new List<Plan4OwnersMeetingAttendance>();

        public virtual ICollection<Plan4OwnersResolution>
            Resolutions { get; set; } =
            new List<Plan4OwnersResolution>();
    }

    /// <summary>بند جدول أعمال مرتب كما أُخطر به الأعضاء.</summary>
    [Table("Plan4OwnersMeetingAgendaItems")]
    public class Plan4OwnersMeetingAgendaItem
    {
        public long MeetingId { get; set; }

        public int SortOrder { get; set; }

        [Required]
        [MaxLength(1000)]
        public string ItemText { get; set; } = string.Empty;

        [ForeignKey(nameof(MeetingId))]
        public virtual Plan4OwnersMeeting? Meeting { get; set; }
    }

    /// <summary>
    /// توكيل من وحدة لحامل (قد لا يكون مالكًا، لذا HolderKey
    /// مفتاح نصي حر وHolderUnitId اختياري): عام بصلاحية
    /// زمنية أو مقيّد باجتماع بعينه، بإلغاء مؤرخ لا حذف.
    /// </summary>
    [Table("Plan4OwnersProxyGrants")]
    public class Plan4OwnersProxyGrant : Plan4OwnersEntity
    {
        public long GrantorUnitId { get; set; }

        [Required]
        [MaxLength(128)]
        public string HolderKey { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string HolderName { get; set; } = string.Empty;

        public long? HolderUnitId { get; set; }

        public DateOnly IssuedOn { get; set; }

        public DateOnly ValidFrom { get; set; }

        public DateOnly? ValidTo { get; set; }

        public long? MeetingId { get; set; }

        public DateOnly? RevokedOn { get; set; }

        [MaxLength(256)]
        public string? DocumentReference { get; set; }

        [ForeignKey(nameof(GrantorUnitId))]
        public virtual Plan4OwnersUnit? GrantorUnit { get; set; }

        [ForeignKey(nameof(HolderUnitId))]
        public virtual Plan4OwnersUnit? HolderUnit { get; set; }

        [ForeignKey(nameof(MeetingId))]
        public virtual Plan4OwnersMeeting? Meeting { get; set; }
    }

    /// <summary>
    /// حضور/تمثيل وحدة في اجتماع؛ وحدة واحدة سطر واحد
    /// (مفتاح مركب)، والتوكيل إلزامي لطريقة ByProxy وحدها.
    /// </summary>
    [Table("Plan4OwnersMeetingAttendances")]
    public class Plan4OwnersMeetingAttendance
    {
        public long MeetingId { get; set; }

        public long UnitId { get; set; }

        public Plan4OwnersAttendanceMode Mode { get; set; }

        public long? ProxyId { get; set; }

        [ForeignKey(nameof(MeetingId))]
        public virtual Plan4OwnersMeeting? Meeting { get; set; }

        [ForeignKey(nameof(UnitId))]
        public virtual Plan4OwnersUnit? Unit { get; set; }

        [ForeignKey(nameof(ProxyId))]
        public virtual Plan4OwnersProxyGrant? Proxy { get; set; }
    }

    /// <summary>
    /// قرار مطروح على اجتماع بقاعدة إقراره مسطحة كما طُرحت
    /// (نسبة ومقام ومقارنة ووزن)، فلا تتغير نتيجته بتغير
    /// لائحة لاحقة. الفرز نفسه منطق حوكمة لا عمود مخزن.
    /// </summary>
    [Table("Plan4OwnersResolutions")]
    public class Plan4OwnersResolution : Plan4OwnersEntity
    {
        public long MeetingId { get; set; }

        /// <summary>
        /// رقم القرار التسلسلي داخل الاتحاد (مهمة 59)؛
        /// يخصصه قسم الاتحاد عند الإنشاء ولا يُعاد استعماله.
        /// صفر = قرار قديم قبل الترقيم.
        /// </summary>
        public int ResolutionNumber { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        [Required]
        public string ResolutionText { get; set; } = string.Empty;

        [Precision(9, 6)]
        public decimal RequiredFraction { get; set; }

        public Plan4OwnersResolutionDenominator Denominator { get; set; }

        public Plan4OwnersThresholdComparison Comparison { get; set; }

        public bool ByVotingWeight { get; set; }

        public Plan4OwnersResolutionStatus Status { get; set; }

        public DateOnly? EffectiveOn { get; set; }

        public string? Notes { get; set; }

        [ForeignKey(nameof(MeetingId))]
        public virtual Plan4OwnersMeeting? Meeting { get; set; }

        public virtual ICollection<Plan4OwnersResolutionBallot>
            Ballots { get; set; } =
            new List<Plan4OwnersResolutionBallot>();
    }

    /// <summary>صوت وحدة على قرار؛ وحدة واحدة صوت واحد (مفتاح مركب).</summary>
    [Table("Plan4OwnersResolutionBallots")]
    public class Plan4OwnersResolutionBallot
    {
        public long ResolutionId { get; set; }

        public long UnitId { get; set; }

        public Plan4OwnersBallotChoice Choice { get; set; }

        public long? ProxyId { get; set; }

        [ForeignKey(nameof(ResolutionId))]
        public virtual Plan4OwnersResolution? Resolution { get; set; }

        [ForeignKey(nameof(UnitId))]
        public virtual Plan4OwnersUnit? Unit { get; set; }

        [ForeignKey(nameof(ProxyId))]
        public virtual Plan4OwnersProxyGrant? Proxy { get; set; }
    }

    // ===================== الصيانة وأوامر الشغل =====================

    /// <summary>
    /// خطة صيانة وقائية لأصل مشترك (أسانسير/مضخات/خزانات):
    /// دورية وإرساء وسماح وتنبيه وتكلفة تقديرية ومسؤول وقائمة
    /// فحص تابعة. الاستحقاق التالي وحالته مشتقان لا مخزنان.
    /// </summary>
    [Table("Plan4OwnersMaintenancePlans")]
    public class Plan4OwnersMaintenancePlan : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        /// <summary>
        /// الأصل المشترك المسجل (مهمة 59) إن أُنشئت الخطة
        /// منه؛ AssetName يبقى لقطة الاسم وقت الإنشاء.
        /// </summary>
        public long? AssetId { get; set; }

        [Required]
        [MaxLength(200)]
        public string AssetName { get; set; } = string.Empty;

        [Required]
        [MaxLength(300)]
        public string TaskTitle { get; set; } = string.Empty;

        public Plan4OwnersMaintenanceFrequencyUnit FrequencyUnit { get; set; }

        public int IntervalCount { get; set; } = 1;

        public DateOnly AnchorDate { get; set; }

        public Plan4OwnersMaintenanceReschedulePolicy Policy { get; set; }

        public int GraceDays { get; set; }

        public int LeadAlertDays { get; set; }

        [Precision(18, 2)]
        public decimal? EstimatedCost { get; set; }

        [MaxLength(200)]
        public string? ResponsibleName { get; set; }

        public bool IsActive { get; set; } = true;

        public DateOnly? LastCompletedOn { get; set; }

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }

        public virtual ICollection<Plan4OwnersMaintenanceChecklistItem>
            ChecklistItems { get; set; } =
            new List<Plan4OwnersMaintenanceChecklistItem>();

        public virtual ICollection<Plan4OwnersMaintenanceCompletion>
            Completions { get; set; } =
            new List<Plan4OwnersMaintenanceCompletion>();
    }

    /// <summary>بند قائمة فحص خطة صيانة مرتب، وإلزاميته صريحة.</summary>
    [Table("Plan4OwnersMaintenanceChecklistItems")]
    public class Plan4OwnersMaintenanceChecklistItem
    {
        [Key]
        public long Id { get; set; }

        public long PlanId { get; set; }

        public int SortOrder { get; set; }

        [Required]
        [MaxLength(500)]
        public string ItemText { get; set; } = string.Empty;

        public bool IsRequired { get; set; } = true;

        [ForeignKey(nameof(PlanId))]
        public virtual Plan4OwnersMaintenancePlan? Plan { get; set; }
    }

    /// <summary>تنفيذ صيانة مسجل بتاريخه وتكلفته الفعلية ومنفذه.</summary>
    [Table("Plan4OwnersMaintenanceCompletions")]
    public class Plan4OwnersMaintenanceCompletion
        : Plan4OwnersAppendOnlyEntity
    {
        public long PlanId { get; set; }

        public DateOnly CompletedOn { get; set; }

        [Precision(18, 2)]
        public decimal? ActualCost { get; set; }

        [MaxLength(200)]
        public string? PerformedBy { get; set; }

        public string? Notes { get; set; }

        [ForeignKey(nameof(PlanId))]
        public virtual Plan4OwnersMaintenancePlan? Plan { get; set; }

        public virtual ICollection<Plan4OwnersMaintenanceCompletionItem>
            Items { get; set; } =
            new List<Plan4OwnersMaintenanceCompletionItem>();
    }

    /// <summary>حالة بند قائمة فحص في تنفيذ بعينه (مفتاح مركب).</summary>
    [Table("Plan4OwnersMaintenanceCompletionItems")]
    public class Plan4OwnersMaintenanceCompletionItem
    {
        public long CompletionId { get; set; }

        public long ChecklistItemId { get; set; }

        public bool IsCompleted { get; set; }

        [ForeignKey(nameof(CompletionId))]
        public virtual Plan4OwnersMaintenanceCompletion? Completion
        { get; set; }

        [ForeignKey(nameof(ChecklistItemId))]
        public virtual Plan4OwnersMaintenanceChecklistItem? ChecklistItem
        { get; set; }
    }

    /// <summary>
    /// أمر شغل اتحاد بمنشئه وأولويته وإسناده وتكلفتيه وإتمامه
    /// والتحقق منه. SourceReferenceId مرجع متعدد الأشكال
    /// (خطة صيانة/قرار) بلا مفتاح خارجي عمدًا كما في الخطة.
    /// </summary>
    [Table("Plan4OwnersWorkOrders")]
    public class Plan4OwnersWorkOrder
    {
        [Key]
        public long Id { get; set; }

        public long AssociationId { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        public string? Description { get; set; }

        public Plan4OwnersWorkOrderSource Source { get; set; }

        public long? SourceReferenceId { get; set; }

        public Plan4OwnersWorkOrderPriority Priority { get; set; }

        public Plan4OwnersWorkOrderStatus Status { get; set; }

        public DateTime CreatedAtUtc { get; set; }

        public DateTime? DueAtUtc { get; set; }

        [MaxLength(200)]
        public string? AssignedTo { get; set; }

        [Precision(18, 2)]
        public decimal? EstimatedCost { get; set; }

        [Precision(18, 2)]
        public decimal? ActualCost { get; set; }

        public DateTime? CompletedAtUtc { get; set; }

        [MaxLength(200)]
        public string? CompletedBy { get; set; }

        public string? CompletionNote { get; set; }

        [MaxLength(200)]
        public string? VerifiedBy { get; set; }

        public long RowVersion { get; set; }

        public DateTime UpdatedAtUtc { get; set; }

        [ForeignKey(nameof(AssociationId))]
        public virtual Plan4OwnersAssociation? Association { get; set; }
    }

    // ===================== مهمتا 57/58: تحصيل وميزانية وإقفال =====================
    // كيانات إضافية فقط (Migration 20261228020000): سياسة إنذار
    // وتصعيد وتقسيط متأخرات (57)، وميزانية وموردون وعقود
    // وفواتير واعتمادات وحساب بنكي وسطور كشف وإقفال شهري (58).
    // لا علاقات تنقّل هنا عمدًا: مفاتيح خارجية عددية تُفرض
    // سلامتها في خدمة القسم، فتبقى التهيئة في هذا الملف
    // (Plan4OwnersCollectionBudgetModelConfiguration) بلا لمس
    // مستودع الحفظ القائم. الفلوس decimal(18,2) دائمًا.

    /// <summary>نوع سطر الميزانية: إيراد متوقع أو مصروف مخطط.</summary>
    public enum Plan4OwnersBudgetLineKind
    {
        Income = 0,
        Expense = 1
    }

    /// <summary>حالة الميزانية السنوية للاتحاد.</summary>
    public enum Plan4OwnersBudgetStatus
    {
        Draft = 0,
        Approved = 1,
        Closed = 2
    }

    /// <summary>حالة عقد مورد/خدمة للاتحاد.</summary>
    public enum Plan4OwnersVendorContractStatus
    {
        Draft = 0,
        Active = 1,
        Ended = 2,
        Cancelled = 3
    }

    /// <summary>
    /// حالة فاتورة مورد: مستلمة ثم معتمدة ثم مسددة، أو مرفوضة
    /// بسبب. السداد قبل الاعتماد مرفوض في الخدمة والمنطق.
    /// </summary>
    public enum Plan4OwnersVendorInvoiceStatus
    {
        Received = 0,
        Approved = 1,
        Paid = 2,
        Rejected = 3
    }

    /// <summary>حالة سطر كشف البنك في المطابقة.</summary>
    public enum Plan4OwnersBankLineStatus
    {
        Unmatched = 0,
        Matched = 1,
        Ignored = 2
    }

    /// <summary>حالة إقفال شهر الاتحاد.</summary>
    public enum Plan4OwnersPeriodCloseStatus
    {
        Closed = 0,
        Reopened = 1
    }

    /// <summary>حالة خطة تقسيط متأخرات وحدة.</summary>
    public enum Plan4OwnersInstallmentPlanStatus
    {
        Active = 0,
        Completed = 1,
        Cancelled = 2
    }

    /// <summary>
    /// سياسة تحصيل الاتحاد كما قررها مجلسه/لائحته: أيام سماح
    /// وإنذار أول وثانٍ وتصعيد وإحالة، وغرامة تأخير اختيارية
    /// بنسبة وسقف. لا قيم افتراضية مفترضة في الكود — غياب
    /// السياسة يعني «لا سياسة محفوظة» لا أرقامًا مخترعة،
    /// والغرامة إن حُسبت عرضٌ لا قيد تلقائي على الوحدة.
    /// </summary>
    [Table("Plan4OwnersCollectionPolicies")]
    public class Plan4OwnersCollectionPolicy : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public DateOnly EffectiveFrom { get; set; }

        public int GraceDays { get; set; }

        public int FirstReminderDays { get; set; }

        public int? SecondReminderDays { get; set; }

        public int? EscalationDays { get; set; }

        public int? LegalReferralDays { get; set; }

        [Precision(9, 4)]
        public decimal? LateFeePercent { get; set; }

        [Precision(18, 2)]
        public decimal? LateFeeCapAmount { get; set; }

        /// <summary>
        /// حد اعتماد الصرف للمدير داخل الاتحاد (مهمة 60)؛
        /// ما فوقه للمسؤول وحده. فارغ = لا حد مضبوط بعد
        /// بقرار الاتحاد، فلا قيمة مفترضة في الكود.
        /// </summary>
        [Precision(18, 2)]
        public decimal? ApprovalLimitAmount { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// اتفاق تقسيط متأخرات وحدة: إجمالي عند الاتفاق وعدد
    /// أقساط وأول استحقاق وفاصل شهري وسماح. الجدول نفسه
    /// مشتق حتميًا (القسط الأخير يمتص كسور التقريب)،
    /// والمسدد يقارَن بتخصيصات الإيصالات بعد بدء الاتفاق —
    /// لا سطور أقساط مخزنة تتناقض مع الإيصالات.
    /// </summary>
    [Table("Plan4OwnersInstallmentPlans")]
    public class Plan4OwnersInstallmentPlan : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        /// <summary>وحدة Plan4 (مرآة وحدة الاتحاد القائمة).</summary>
        public long UnitId { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        [Precision(18, 2)]
        public decimal TotalAmount { get; set; }

        public int InstallmentCount { get; set; }

        public DateOnly FirstDueDate { get; set; }

        public int IntervalMonths { get; set; } = 1;

        public int GraceDays { get; set; }

        public Plan4OwnersInstallmentPlanStatus Status { get; set; }

        [MaxLength(500)]
        public string? CancelReason { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>ميزانية سنة واحدة لاتحاد، فريدة بسنتها.</summary>
    [Table("Plan4OwnersBudgets")]
    public class Plan4OwnersBudget : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public int Year { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        public Plan4OwnersBudgetStatus Status { get; set; }

        [MaxLength(200)]
        public string? ApprovedBy { get; set; }

        public DateOnly? ApprovedOn { get; set; }

        /// <summary>مرجع قرار الجمعية/المجلس المعتمد للميزانية.</summary>
        [MaxLength(200)]
        public string? ResolutionReference { get; set; }
    }

    /// <summary>
    /// سطر ميزانية: بند وصندوق ومبلغ مخطط للسنة. الفعلي
    /// مشتق من مصروفات الاتحاد القائمة وتحصيلاته ببندها،
    /// لا عمود فعلي مخزن ينحرف.
    /// </summary>
    [Table("Plan4OwnersBudgetLines")]
    public class Plan4OwnersBudgetLine : Plan4OwnersEntity
    {
        public long BudgetId { get; set; }

        public long AssociationId { get; set; }

        public Plan4OwnersBudgetLineKind Kind { get; set; }

        [Required]
        [MaxLength(100)]
        public string Category { get; set; } = string.Empty;

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal PlannedAmount { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }
    }

    /// <summary>مورد/مقدم خدمة للاتحاد (نظافة، أسانسير، حراسة...).</summary>
    [Table("Plan4OwnersVendors")]
    public class Plan4OwnersVendor : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? Phone { get; set; }

        [MaxLength(50)]
        public string? TaxId { get; set; }

        public bool IsActive { get; set; } = true;

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>عقد مورد بسقف إجمالي وفترة وبند وصندوق.</summary>
    [Table("Plan4OwnersVendorContracts")]
    public class Plan4OwnersVendorContract : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public long VendorId { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Category { get; set; } = string.Empty;

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal TotalAmount { get; set; }

        public DateOnly StartDate { get; set; }

        public DateOnly? EndDate { get; set; }

        public Plan4OwnersVendorContractStatus Status { get; set; }

        [MaxLength(200)]
        public string? Reference { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// فاتورة مورد برقمها عند موردها (فريدة داخل الاتحاد
    /// والمورد)، بدورة اعتماد صريحة: من سجّل ومن اعتمد
    /// ومتى، والسداد بمرجعه بعد الاعتماد فقط، والرفض بسبب.
    /// </summary>
    [Table("Plan4OwnersVendorInvoices")]
    public class Plan4OwnersVendorInvoice : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public long VendorId { get; set; }

        public long? ContractId { get; set; }

        [Required]
        [MaxLength(100)]
        public string InvoiceNumber { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Category { get; set; } = string.Empty;

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        public DateOnly InvoiceDate { get; set; }

        public DateOnly DueDate { get; set; }

        public Plan4OwnersVendorInvoiceStatus Status { get; set; }

        [MaxLength(200)]
        public string? RecordedBy { get; set; }

        [MaxLength(200)]
        public string? ApprovedBy { get; set; }

        public DateOnly? ApprovedOn { get; set; }

        public DateOnly? PaidOn { get; set; }

        [MaxLength(200)]
        public string? PaymentReference { get; set; }

        [MaxLength(500)]
        public string? RejectReason { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }
    }

    /// <summary>
    /// حساب بنكي/نقدي للاتحاد برصيد افتتاحي صريح وتاريخه،
    /// مربوط بصندوقه. الرصيد الجاري مشتق من سطور الكشف
    /// والمطابقة، لا عمود مخزن.
    /// </summary>
    [Table("Plan4OwnersBankAccounts")]
    public class Plan4OwnersBankAccount : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(200)]
        public string? BankName { get; set; }

        [MaxLength(100)]
        public string? AccountReference { get; set; }

        public Plan4OwnersFundKind FundKind { get; set; }

        [Precision(18, 2)]
        public decimal OpeningBalance { get; set; }

        public DateOnly OpeningDate { get; set; }

        public bool IsActive { get; set; } = true;
    }

    /// <summary>
    /// سطر كشف بنك كما ورد (مبلغ موقّع: وارد موجب وصادر
    /// سالب)، وحالة مطابقته ومرجع الحركة الدفترية المطابَقة.
    /// التجاهل بسبب مكتوب في ملاحظة المطابقة، لا حذف.
    /// </summary>
    [Table("Plan4OwnersBankStatementLines")]
    public class Plan4OwnersBankStatementLine : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public long BankAccountId { get; set; }

        public DateOnly LineDate { get; set; }

        [Required]
        [MaxLength(300)]
        public string Description { get; set; } = string.Empty;

        [Precision(18, 2)]
        public decimal Amount { get; set; }

        [MaxLength(200)]
        public string? Reference { get; set; }

        public Plan4OwnersBankLineStatus Status { get; set; }

        /// <summary>نوع الحركة الدفترية المطابَقة (إيصال/مصروف...).</summary>
        [MaxLength(50)]
        public string? MatchedKind { get; set; }

        [MaxLength(200)]
        public string? MatchedReference { get; set; }

        [MaxLength(500)]
        public string? MatchNote { get; set; }
    }

    /// <summary>
    /// إقفال شهر اتحاد بلقطة أرقامه وبصمتها وقت الإقفال:
    /// مطالب ومحصّل ومصروفات ورصيد صناديق ومتأخرات، ومن
    /// أقفل ومتى، وتجاوز قائمة الفحص إن وُجد بسببه، وإعادة
    /// الفتح بسبب ومن. شهر مقفل يرفض حركات مؤرخة فيه من
    /// قسم الاتحاد حتى يُعاد فتحه صراحة.
    /// </summary>
    [Table("Plan4OwnersPeriodCloses")]
    public class Plan4OwnersPeriodClose : Plan4OwnersEntity
    {
        public long AssociationId { get; set; }

        public int Year { get; set; }

        public int Month { get; set; }

        public Plan4OwnersPeriodCloseStatus Status { get; set; }

        [MaxLength(200)]
        public string? ClosedBy { get; set; }

        public DateTime? ClosedAtUtc { get; set; }

        [MaxLength(200)]
        public string? ReopenedBy { get; set; }

        [MaxLength(500)]
        public string? ReopenReason { get; set; }

        public DateTime? ReopenedAtUtc { get; set; }

        /// <summary>سبب تجاوز بنود قائمة فحص غير مستوفاة عند الإقفال.</summary>
        [MaxLength(500)]
        public string? OverrideReason { get; set; }

        public string? SnapshotText { get; set; }

        [MaxLength(128)]
        public string? SnapshotHash { get; set; }

        [Precision(18, 2)]
        public decimal TotalCharged { get; set; }

        [Precision(18, 2)]
        public decimal TotalCollected { get; set; }

        [Precision(18, 2)]
        public decimal TotalExpenses { get; set; }

        [Precision(18, 2)]
        public decimal FundBalance { get; set; }

        [Precision(18, 2)]
        public decimal TotalArrears { get; set; }
    }

    /// <summary>
    /// تهيئة كيانات مهمتي 57/58 وحدها: فهارس فريدة وقيود
    /// فحص، بلا مفاتيح خارجية تنقّلية (انظر رأس القسم).
    /// يستدعيها AppDbContext بعد تهيئة الاتحاد القائمة.
    /// </summary>
    public static class Plan4OwnersCollectionBudgetModelConfiguration
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            if (modelBuilder == null)
                throw new ArgumentNullException(nameof(modelBuilder));

            modelBuilder.Entity<Plan4OwnersCollectionPolicy>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.EffectiveFrom })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersCollectionPolicies_Association_From");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersCollectionPolicies_Days",
                    "\"GraceDays\" >= 0 AND \"FirstReminderDays\" >= \"GraceDays\" " +
                    "AND (\"SecondReminderDays\" IS NULL OR " +
                    "\"SecondReminderDays\" >= \"FirstReminderDays\") " +
                    "AND (\"EscalationDays\" IS NULL OR " +
                    "(\"SecondReminderDays\" IS NOT NULL AND " +
                    "\"EscalationDays\" >= \"SecondReminderDays\")) " +
                    "AND (\"LegalReferralDays\" IS NULL OR " +
                    "(\"EscalationDays\" IS NOT NULL AND " +
                    "\"LegalReferralDays\" >= \"EscalationDays\"))");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersCollectionPolicies_LateFee",
                    "(\"LateFeePercent\" IS NULL OR " +
                    "(CAST(\"LateFeePercent\" AS NUMERIC) >= 0 AND CAST(\"LateFeePercent\" AS NUMERIC) <= 100)) " +
                    "AND (\"LateFeeCapAmount\" IS NULL OR " +
                    "CAST(\"LateFeeCapAmount\" AS NUMERIC) >= 0)");
            });

            modelBuilder.Entity<Plan4OwnersInstallmentPlan>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.UnitId, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4OwnersInstallmentPlans_Association_Unit");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersInstallmentPlans_Amounts",
                    "CAST(\"TotalAmount\" AS NUMERIC) > 0 AND \"InstallmentCount\" >= 1 " +
                    "AND \"IntervalMonths\" >= 1 AND \"GraceDays\" >= 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersInstallmentPlans_CancelReason",
                    "\"Status\" <> 2 OR \"CancelReason\" IS NOT NULL");
            });

            modelBuilder.Entity<Plan4OwnersBudget>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.Year })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersBudgets_Association_Year");
                e.HasCheckConstraint("CK_Plan4OwnersBudgets_Year",
                    "\"Year\" >= 2000 AND \"Year\" <= 2100");
                e.HasCheckConstraint("CK_Plan4OwnersBudgets_Approval",
                    "\"Status\" = 0 OR (\"ApprovedBy\" IS NOT NULL AND " +
                    "\"ApprovedOn\" IS NOT NULL)");
            });

            modelBuilder.Entity<Plan4OwnersBudgetLine>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new
                        { x.BudgetId, x.Kind, x.Category, x.FundKind })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersBudgetLines_Budget_Kind_Category_Fund");
                e.HasIndex(x => new { x.AssociationId, x.Category })
                    .HasDatabaseName(
                        "IX_Plan4OwnersBudgetLines_Association_Category");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersBudgetLines_Planned",
                    "CAST(\"PlannedAmount\" AS NUMERIC) >= 0");
            });

            modelBuilder.Entity<Plan4OwnersVendor>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.Name })
                    .HasDatabaseName(
                        "IX_Plan4OwnersVendors_Association_Name");
            });

            modelBuilder.Entity<Plan4OwnersVendorContract>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.VendorId, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4OwnersVendorContracts_Association_Vendor");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersVendorContracts_Amount",
                    "CAST(\"TotalAmount\" AS NUMERIC) > 0 AND (\"EndDate\" IS NULL OR " +
                    "\"EndDate\" >= \"StartDate\")");
            });

            modelBuilder.Entity<Plan4OwnersVendorInvoice>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new
                        { x.AssociationId, x.VendorId, x.InvoiceNumber })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersVendorInvoices_Association_Vendor_Number");
                e.HasIndex(x => new { x.AssociationId, x.Status, x.DueDate })
                    .HasDatabaseName(
                        "IX_Plan4OwnersVendorInvoices_Association_Status_Due");
                e.HasIndex(x => x.ContractId)
                    .HasDatabaseName(
                        "IX_Plan4OwnersVendorInvoices_Contract");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersVendorInvoices_Amount", "CAST(\"Amount\" AS NUMERIC) > 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersVendorInvoices_Lifecycle",
                    "(\"Status\" = 0 AND \"ApprovedBy\" IS NULL AND " +
                    "\"PaidOn\" IS NULL) OR " +
                    "(\"Status\" = 1 AND \"ApprovedBy\" IS NOT NULL AND " +
                    "\"ApprovedOn\" IS NOT NULL AND \"PaidOn\" IS NULL) OR " +
                    "(\"Status\" = 2 AND \"ApprovedBy\" IS NOT NULL AND " +
                    "\"ApprovedOn\" IS NOT NULL AND \"PaidOn\" IS NOT NULL) OR " +
                    "(\"Status\" = 3 AND \"RejectReason\" IS NOT NULL)");
            });

            modelBuilder.Entity<Plan4OwnersBankAccount>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.IsActive })
                    .HasDatabaseName(
                        "IX_Plan4OwnersBankAccounts_Association_Active");
            });

            modelBuilder.Entity<Plan4OwnersBankStatementLine>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.BankAccountId, x.LineDate, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4OwnersBankStatementLines_Account_Date");
                e.HasIndex(x => new { x.AssociationId, x.Status })
                    .HasDatabaseName(
                        "IX_Plan4OwnersBankStatementLines_Association_Status");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersBankStatementLines_Amount",
                    "CAST(\"Amount\" AS NUMERIC) <> 0");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersBankStatementLines_Match",
                    "\"Status\" <> 1 OR \"MatchedReference\" IS NOT NULL");
            });

            modelBuilder.Entity<Plan4OwnersPeriodClose>(e =>
            {
                e.Property(x => x.RowVersion).IsConcurrencyToken();
                e.HasIndex(x => new { x.AssociationId, x.Year, x.Month })
                    .IsUnique()
                    .HasDatabaseName(
                        "UX_Plan4OwnersPeriodCloses_Association_Year_Month");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersPeriodCloses_Period",
                    "\"Year\" >= 2000 AND \"Year\" <= 2100 AND " +
                    "\"Month\" >= 1 AND \"Month\" <= 12");
                e.HasCheckConstraint(
                    "CK_Plan4OwnersPeriodCloses_Lifecycle",
                    "(\"Status\" = 0 AND \"ClosedAtUtc\" IS NOT NULL) OR " +
                    "(\"Status\" = 1 AND \"ReopenedAtUtc\" IS NOT NULL AND " +
                    "\"ReopenReason\" IS NOT NULL)");
            });
        }
    }

}
