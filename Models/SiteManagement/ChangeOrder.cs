using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    /// <summary>حالات أمر التغيير — الحالة الحاكمة تُشتق من الأحداث.</summary>
    public static class ChangeOrderStates
    {
        public const string Draft = "مسودة";
        public const string Proposed = "مقترح بانتظار الاعتماد";
        public const string Approved = "معتمد";
        public const string Rejected = "مرفوض من العميل";
        public const string Cancelled = "ملغي";
        public const string Superseded = "مستبدل بإصدار جديد";
        public const string ExecutedClosed = "منفذ ومغلق";

        public static readonly string[] All =
            { Draft, Proposed, Approved, Rejected, Cancelled,
              Superseded, ExecutedClosed };

        /// <summary>حالة تدخل التقديري المعدل: المعتمد والمنفذ المغلق فقط.</summary>
        public static bool CountsInAdjustedEstimate(string? state) =>
            state is Approved or ExecutedClosed;
    }

    /// <summary>سبب التغيير من قائمة صريحة.</summary>
    public static class ChangeOrderReasons
    {
        public const string ClientRequest = "طلب عميل";
        public const string SiteCondition = "ظرف موقع";
        public const string DesignChange = "تعديل تصميم أو رسمة";
        public const string OfficialBody = "جهة رسمية";
        public const string Other = "أخرى";
        public static readonly string[] All =
            { ClientRequest, SiteCondition, DesignChange,
              OfficialBody, Other };
    }

    /// <summary>من يتحمل قيمة التغيير — يحدد مسار المال لاحقًا، لا مال الآن.</summary>
    public static class ChangeOrderPayers
    {
        public const string ClientDirect = "العميل مباشرة";
        public const string OfficeOnBehalf = "المكتب نيابة عن العميل";
        public const string ContractorWithinContract = "المقاول ضمن عقده";
        public static readonly string[] All =
            { ClientDirect, OfficeOnBehalf, ContractorWithinContract };
    }

    /// <summary>
    /// أثر أتعاب المكتب: مقترحة ظاهرة من عقد الإشراف إن وُجدت،
    /// ولا تثبت إلا بتأكيد صريح لكل أمر (قرار المستخدم)؛
    /// «لا أتعاب» اختيار صريح لا غياب قرار.
    /// </summary>
    public static class ChangeOrderFeeKinds
    {
        public const string Undecided = "لم يُحسم بعد";
        public const string None = "لا أتعاب";
        public const string Percentage = "نسبة من قيمة التغيير";
        public const string FixedAmount = "مبلغ ثابت";
        public static readonly string[] All =
            { Undecided, None, Percentage, FixedAmount };
    }

    /// <summary>طريقة اعتماد العميل الموثقة — لا اعتماد عن بُعد.</summary>
    public static class ChangeOrderApprovalMethods
    {
        public const string DeviceSignature = "توقيع على الجهاز بحضور العميل";
        public const string PaperScan = "توقيع ورقي ممسوح ضوئيًا";
        public static readonly string[] All =
            { DeviceSignature, PaperScan };
    }

    /// <summary>أنواع أحداث أمر التغيير الإلحاقية.</summary>
    public static class ChangeOrderEventTypes
    {
        public const string Created = "Created";
        public const string FieldsEdited = "FieldsEdited";
        public const string Issued = "Issued";
        public const string WithdrawnToDraft = "WithdrawnToDraft";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public const string Cancelled = "Cancelled";
        public const string Superseded = "Superseded";
        public const string ReissuedFrom = "ReissuedFrom";
        public const string ExecutedClosed = "ExecutedClosed";
        public const string FeeAccrualConfirmed = "FeeAccrualConfirmed";
        public const string StageDatesAdjusted = "StageDatesAdjusted";
        public const string ClientReportVisibilityChanged =
            "ClientReportVisibilityChanged";

        public static string DisplayName(string? type) => type switch
        {
            Created => "إنشاء المسودة",
            FieldsEdited => "تعديل بيانات المسودة",
            Issued => "إصدار المقترح للعميل",
            WithdrawnToDraft => "سحب المقترح لمسودة",
            Approved => "اعتماد العميل",
            Rejected => "رفض العميل",
            Cancelled => "إلغاء",
            Superseded => "استبدال بإصدار جديد",
            ReissuedFrom => "إعادة إصدار من أمر سابق",
            ExecutedClosed => "تنفيذ وإغلاق",
            FeeAccrualConfirmed => "تأكيد أتعاب وإنشاء استحقاق",
            StageDatesAdjusted => "تعديل تواريخ مرحلة باقتراح مؤكد",
            ClientReportVisibilityChanged => "تغيير الظهور في تقرير العميل",
            _ => type ?? string.Empty
        };
    }

    /// <summary>
    /// أمر تغيير على مشروع موقع (بند 7): يوثّق اتفاق العميل
    /// قبل التنفيذ — سعرًا ومدة وأتعابًا وتوقيعًا — وليس فاتورة
    /// ولا قيدًا ماليًا؛ المال يتحرك بمساراته القائمة، وتأكيد
    /// الأتعاب الصريح وحده ينشئ استحقاقًا. الاعتماد يجمّد
    /// النص: بعده لا تعديل، والتغيير اللاحق أمر جديد. الحالة
    /// الحاكمة مشتقة من أحداث GUID الإلحاقية، وعمود State
    /// ذاكرة عرض تُصالَح منها. رقم العرض بلا قيد فريد: جهازان
    /// رقّما معًا يظهران بلاحقة عرض (DisplayNumbers المشترك).
    /// </summary>
    [Table("ChangeOrders")]
    public class ChangeOrder
    {
        [Key]
        public int Id { get; set; }

        /// <summary>رقم داخل المشروع لا يُعاد استعماله؛ التكرار بعد مزامنة بلاحقة عرض.</summary>
        public int Number { get; set; }

        [Required]
        public int ProjectId { get; set; }

        public int? StageId { get; set; }

        /// <summary>بند تسليم «ليس عيبًا» مصدر هذا الأمر إن وُجد (بدل مرجع حر).</summary>
        public int? SourceSnagNoteId { get; set; }

        /// <summary>الأمر السابق الذي أُعيد إصدار هذا منه برقم جديد إن وُجد.</summary>
        public int? ReplacesChangeOrderId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [MaxLength(5000)]
        public string Description { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string ReasonCategory { get; set; } =
            ChangeOrderReasons.ClientRequest;

        [MaxLength(2000)]
        public string? ReasonDetails { get; set; }

        /// <summary>مرجع رسمة اختياري نصًا (لوحة وإصدار كما كُتبا).</summary>
        [MaxLength(300)]
        public string? DrawingReference { get; set; }

        /// <summary>مرفق رسمة اختياري من مرفقات المشروع — رابط بلا FK يصلحه الدمج.</summary>
        public int? DrawingAttachmentId { get; set; }

        [MaxLength(2000)]
        public string? TermsText { get; set; }

        [Required]
        [MaxLength(50)]
        public string Payer { get; set; } =
            ChangeOrderPayers.ClientDirect;

        /// <summary>أثر المدة بالأيام: فارغ = لم يُحسم، وصفر صريح = لا أثر.</summary>
        public int? DurationEffectDays { get; set; }

        [Required]
        [MaxLength(50)]
        public string FeeKind { get; set; } =
            ChangeOrderFeeKinds.Undecided;

        /// <summary>نسبة مقترحة ظاهرة من عقد الإشراف — اقتراح لا تثبيت.</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal? FeeSuggestedPercentage { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal? FeePercentage { get; set; }

        /// <summary>مبلغ أتعاب ثابت (موقّع: سالب عند أمر خصم إن اتُّفق).</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal? FeeFixedAmount { get; set; }

        /// <summary>صلاحية المقترح: بعدها لا اعتماد، وإعادة الإصدار برقم جديد.</summary>
        public DateTime? ProposalExpiresAt { get; set; }

        /// <summary>حالة ذاكرة مشتقة من الأحداث (ChangeOrderStates).</summary>
        [Required]
        [MaxLength(50)]
        public string State { get; set; } = ChangeOrderStates.Draft;

        /// <summary>ظهور المعتمد في تقرير العميل باختيار لكل أمر؛ التوقيع لا يظهر أبدًا.</summary>
        public bool ShowInClientReport { get; set; } = false;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public int? CreatedByUserKey { get; set; }

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        public DateTime? IssuedAtUtc { get; set; }
        public int? IssuedByUserKey { get; set; }

        [MaxLength(100)]
        public string? IssuedByUsername { get; set; }

        // لقطة الاعتماد (ذاكرة من حدث الاعتماد الحاكم)
        [MaxLength(200)]
        public string? SignerName { get; set; }

        [MaxLength(100)]
        public string? SignerCapacity { get; set; }

        [MaxLength(50)]
        public string? ApprovalMethod { get; set; }

        public DateTime? ApprovedAtUtc { get; set; }
        public int? ApprovalRecordedByUserKey { get; set; }

        [MaxLength(100)]
        public string? ApprovalRecordedByUsername { get; set; }

        /// <summary>اعتماد ذات استثنائي بسبب إلزامي — يُطبع «استثنائي».</summary>
        public bool ApprovalWasExceptional { get; set; } = false;

        /// <summary>بصمة محتوى النص المعتمد المجمّد SHA-256.</summary>
        [MaxLength(64)]
        public string? ApprovedContentHash { get; set; }

        // تأكيد الأتعاب الصريح (من/متى) — الاستحقاق نفسه في سجله
        public DateTime? FeeConfirmedAtUtc { get; set; }
        public int? FeeConfirmedByUserKey { get; set; }

        [MaxLength(100)]
        public string? FeeConfirmedByUsername { get; set; }

        [MaxLength(500)]
        public string? ExecutionReference { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        // خطة 4 مهمة 46 مرحلة ثانية: توكن تزامن متفائل
        // (RowVersionBump مركزيًا؛ شرطه في WHERE يرفض
        // حفظًا متزامنًا فوق حفظ سابق بدل مسحه صامتًا).
        // الصفوف القائمة تبدأ 0 من الترحيل الإضافي.
        public long RowVersion { get; set; }

        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage? Stage { get; set; }
        public virtual ICollection<ChangeOrderLine> Lines { get; set; } =
            new List<ChangeOrderLine>();
    }

    /// <summary>بند مسعّر في أمر تغيير: إضافة أو خصم، ومصدر سعره موثق.</summary>
    [Table("ChangeOrderLines")]
    public class ChangeOrderLine
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ChangeOrderId { get; set; }

        public int SortOrder { get; set; }

        [Required]
        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? Unit { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal Quantity { get; set; } = 1m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal UnitPrice { get; set; }

        /// <summary>إضافة / خصم.</summary>
        [Required]
        [MaxLength(20)]
        public string LineKind { get; set; } = "إضافة";

        /// <summary>مصدر السعر نصًا (سعر عقد/عرض مقاول/سوق بتاريخه).</summary>
        [MaxLength(300)]
        public string? PriceSource { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        public virtual ChangeOrder ChangeOrder { get; set; } = null!;
    }

    /// <summary>
    /// حدث أمر تغيير إلحاقي بمفتاح GUID يُدمج اتحادًا كأحداث
    /// بند التسليم: اعتمادان متزامنان من جهازين يبقيان ظاهرين
    /// تعارضًا صريحًا لا يُحسم صامتًا، والمستند المجمّد PDF
    /// ببصمته ودليل التوقيع ببصمته محفوظان في حدثهما فيسافران
    /// مع المزامنة ويُصدَّر المعتمد من مجمّده لا بإعادة توليد.
    /// </summary>
    [Table("ChangeOrderEvents")]
    public class ChangeOrderEvent
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public int ChangeOrderId { get; set; }

        [Required]
        public int ProjectId { get; set; }

        [Required]
        [MaxLength(50)]
        public string EventType { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? FromState { get; set; }

        [MaxLength(50)]
        public string? ToState { get; set; }

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

        public int? ActorUserKey { get; set; }

        [MaxLength(100)]
        public string? ActorUsername { get; set; }

        [MaxLength(50)]
        public string? ActorRole { get; set; }

        [MaxLength(2000)]
        public string? Reason { get; set; }

        public bool IsExceptionalApproval { get; set; } = false;

        // لقطة اعتماد العميل في حدثه
        [MaxLength(200)]
        public string? SignerName { get; set; }

        [MaxLength(100)]
        public string? SignerCapacity { get; set; }

        [MaxLength(50)]
        public string? ApprovalMethod { get; set; }

        /// <summary>دليل الاعتماد: صورة توقيع جهاز أو مسح ورقي، داخل القاعدة.</summary>
        public byte[]? EvidenceBytes { get; set; }

        [MaxLength(255)]
        public string? EvidenceFileName { get; set; }

        [MaxLength(64)]
        public string? EvidenceHash { get; set; }

        /// <summary>PDF الصادر/المعتمد المجمّد وقت الحدث.</summary>
        public byte[]? DocumentPdfBytes { get; set; }

        [MaxLength(64)]
        public string? DocumentPdfHash { get; set; }

        /// <summary>بصمة محتوى الأمر لحظة الإصدار/الاعتماد.</summary>
        [MaxLength(64)]
        public string? ContentHash { get; set; }

        /// <summary>استحقاق الأتعاب المنشأ بتأكيد صريح إن كان الحدث تأكيده.</summary>
        public int? FeeAccrualId { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal? FeeAmount { get; set; }

        [MaxLength(100)]
        public string? MachineName { get; set; }

        public virtual ChangeOrder ChangeOrder { get; set; } = null!;
    }
}
