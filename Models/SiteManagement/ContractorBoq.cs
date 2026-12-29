using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    /// <summary>حالات اتفاق مقاول بجدول كميات.</summary>
    public static class ContractorAgreementStates
    {
        public const string Active = "نشط";
        public const string ClosedFinal = "مغلق بمستخلص ختامي";
        public static readonly string[] All = { Active, ClosedFinal };
    }

    /// <summary>
    /// مصدر سطر جدول الكميات. القيم نصوص في عمود
    /// SourceKind القائم (TEXT بحد 50) فلا Migration:
    /// «حصر CAD» مصدر مخصص لبنود مقايسة الحصر المحفوظة
    /// عبر CadBoqDraftLink، لا تُوسم «عقد/اتفاق أصلي»
    /// كذبًا، وأثرها الكامل (مفتاح دفتر الأسعار والرسم
    /// المضبوط) في PriceSource كما كان.
    /// </summary>
    public static class BoqLineSources
    {
        public const string Contract = "عقد/اتفاق أصلي";
        public const string ChangeOrder = "أمر تغيير معتمد";
        public const string Cad = "حصر CAD";
        public static readonly string[] All =
            { Contract, ChangeOrder, Cad };
    }

    /// <summary>حالات مستخلص أعمال بجدول كميات.</summary>
    public static class ProgressCertificateStates
    {
        public const string Draft = "مسودة";
        public const string Approved = "معتمد";
        public const string Reversed = "معكوس بإشعار دائن";
        public static readonly string[] All = { Draft, Approved, Reversed };
    }

    /// <summary>
    /// نوع مستند فاتورة المستخلص المستقلة (مراجعة سند
    /// 2026-12-26): فاتورة مستخلص ليست فاتورة شراء عادية،
    /// فلا تدخل تقارير المشتريات ولا الضريبة ولا أعمار
    /// المديونية؛ والعكس إشعار دائن مستقل لا تعديل ولا حذف.
    /// </summary>
    public static class CertificateInvoiceKinds
    {
        public const string CertificateInvoice = "فاتورة مستخلص";
        public const string CreditNote = "إشعار دائن";
        public static readonly string[] All =
            { CertificateInvoice, CreditNote };
    }

    /// <summary>أنواع أحداث سجل الاحتجاز الإلحاقي.</summary>
    public static class RetentionEventKinds
    {
        public const string Withheld = "احتجاز من مستخلص";
        public const string Released = "إفراج عن احتجاز";
        public const string WithholdingReversed = "عكس احتجاز بإشعار دائن";
        public static readonly string[] All =
            { Withheld, Released, WithholdingReversed };
    }

    /// <summary>
    /// أنواع تخصيص دفعة قائمة لاتفاق/مستخلص (ربط الدفعات):
    /// دفعة مستخلص تسدد صافيًا مستحقًا الآن (صافي معتمد +
    /// احتجاز مفرج)، ودفعة مقدمة تسدد الدفعة المتفق عليها
    /// نفسها — فصل النوعين يمنع خصم الدفعة المقدمة مرتين
    /// (استردادها مخصوم من صافي المستخلصات أصلًا). العكس
    /// تخصيص سالب بسبب لا تعديل ولا حذف.
    /// </summary>
    public static class CertificatePaymentAllocationKinds
    {
        public const string CertificatePayment = "دفعة مستخلص";
        public const string AdvancePayment = "دفعة مقدمة";
        public const string Reversal = "عكس تخصيص دفعة";
        public static readonly string[] All =
            { CertificatePayment, AdvancePayment, Reversal };
    }

    /// <summary>أنواع أحداث المستخلص الإلحاقية.</summary>
    public static class CertificateEventTypes
    {
        public const string Created = "Created";
        public const string DraftEdited = "DraftEdited";
        public const string Approved = "Approved";
        public const string SelfApproved = "SelfApproved";
        public const string ReversedByCreditNote = "ReversedByCreditNote";
        public const string RetentionReleased = "RetentionReleased";
        public const string PaymentAllocated = "PaymentAllocated";
        public const string PaymentAllocationReversed =
            "PaymentAllocationReversed";

        public static string DisplayName(string? type) => type switch
        {
            Created => "إنشاء المسودة",
            DraftEdited => "تعديل المسودة",
            Approved => "اعتماد المستخلص",
            SelfApproved => "اعتماد ذاتي",
            ReversedByCreditNote => "عكس بإشعار دائن",
            RetentionReleased => "إفراج عن احتجاز",
            PaymentAllocated => "ربط دفعة",
            PaymentAllocationReversed => "عكس ربط دفعة",
            _ => type ?? string.Empty
        };
    }

    /// <summary>
    /// اتفاق مقاول على مشروع موقع بجدول كميات (بند 8):
    /// مشروع + مقاول + مرحلة اختيارية، وشروط احتجاز ودفعة
    /// مقدمة صريحة من اتفاقه الفعلي (لا نسبة افتراضية
    /// موروثة؛ الصفر اختيار صريح)، وحقل الدافع القائم
    /// (مكتب/عميل مباشرة) بلا مفهوم جديد. الاتفاق نفسه
    /// ليس التزامًا ماليًا؛ الالتزام ينشأ مرة واحدة عند
    /// اعتماد مستخلص بفاتورته المستقلة.
    /// </summary>
    [Table("ContractorAgreements")]
    public class ContractorAgreement
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ProjectId { get; set; }

        public int? StageId { get; set; }

        [Required]
        public int SupplierOrContractorId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        /// <summary>من يدفع للمقاول — حقل الدافع القائم في مصروف الموقع.</summary>
        public SiteExpensePaidBy PaidBy { get; set; } =
            SiteExpensePaidBy.Office;

        /// <summary>نسبة الاحتجاز من قيمة الفترة الموجبة — صريحة، صفر = لا احتجاز.</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal RetentionPercentage { get; set; }

        /// <summary>سقف إجمالي الاحتجاز المحتجَز تراكميًا إن وُجد في الاتفاق.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal? RetentionCapAmount { get; set; }

        /// <summary>الدفعة المقدمة المتفق عليها — صفر صريح = لا دفعة.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal AdvanceAmount { get; set; }

        /// <summary>نسبة استرداد الدفعة من كل مستخلص — بسقف المتبقي منها.</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal AdvanceRecoveryPercentage { get; set; }

        [Required]
        [MaxLength(50)]
        public string State { get; set; } =
            ContractorAgreementStates.Active;

        [MaxLength(2000)]
        public string? TermsText { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public int? CreatedByUserKey { get; set; }

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        // خطة 4 مهمة 46 مرحلة ثانية: توكن تزامن متفائل
        // (RowVersionBump مركزيًا؛ شرطه في WHERE يرفض
        // حفظًا متزامنًا فوق حفظ سابق بدل مسحه صامتًا).
        // الصفوف القائمة تبدأ 0 من الترحيل الإضافي.
        public long RowVersion { get; set; }

        public virtual SiteProject Project { get; set; } = null!;
        public virtual SiteProjectStage? Stage { get; set; }
        public virtual ICollection<BoqLine> Lines { get; set; } =
            new List<BoqLine>();
    }

    /// <summary>
    /// سطر جدول كميات: كمية عقد وسعر وحدة متفق عليهما.
    /// بعد أول مستخلص معتمد يجمّد السطر القائم (لا تعديل
    /// سعر/كمية بأثر رجعي)؛ الزيادة بسطر جديد — من أمر
    /// تغيير معتمد إن كان مصدرها تغييرًا.
    /// </summary>
    [Table("BoqLines")]
    public class BoqLine
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int AgreementId { get; set; }

        public int SortOrder { get; set; }

        [MaxLength(50)]
        public string? Code { get; set; }

        [Required]
        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? Unit { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal ContractQuantity { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal UnitPrice { get; set; }

        [Required]
        [MaxLength(50)]
        public string SourceKind { get; set; } = BoqLineSources.Contract;

        /// <summary>أمر التغيير المعتمد مصدر السطر إن وُجد.</summary>
        public int? ChangeOrderId { get; set; }

        [MaxLength(300)]
        public string? PriceSource { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        public virtual ContractorAgreement Agreement { get; set; } = null!;
    }

    /// <summary>
    /// مستخلص أعمال بجدول كميات: قياس تراكمي، السابق مقفل
    /// من آخر معتمد غير معكوس بُنيت عليه المسودة
    /// (PreviousCertificateId حارس اعتماد متزامن)، وقيمة
    /// الفترة مشتقة. الاعتماد يجمّد اللقطات وينشئ فاتورة
    /// المستخلص المستقلة مرة واحدة بقيد فريد، والاحتجاز
    /// التزام منفصل بسجل إفراج لا خصم من قيمة الفاتورة:
    /// الفاتورة بقيمة الفترة الإجمالية دائمًا.
    /// </summary>
    [Table("ProgressCertificates")]
    public class ProgressCertificate
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int AgreementId { get; set; }

        /// <summary>رقم داخل الاتفاق لا يُعاد استعماله؛ التكرار بعد مزامنة بلاحقة عرض.</summary>
        public int Number { get; set; }

        /// <summary>آخر معتمد غير معكوس بُنيت عليه المسودة — الاعتماد يرفض إن تغيّر.</summary>
        public int? PreviousCertificateId { get; set; }

        public DateTime MeasurementDate { get; set; } = DateTime.Today;
        public DateTime? PeriodFrom { get; set; }
        public DateTime? PeriodTo { get; set; }

        /// <summary>مستخلص ختامي يغلق الاتفاق عند اعتماده.</summary>
        public bool IsFinal { get; set; }

        [Required]
        [MaxLength(50)]
        public string State { get; set; } =
            ProgressCertificateStates.Draft;

        /// <summary>قيمة أعمال الفترة الإجمالية قبل الاحتجاز والخصومات (موقّعة).</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal GrossPeriodAmount { get; set; }

        /// <summary>قيمة الأعمال التراكمية حتى هذا المستخلص.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal CumulativeGrossAmount { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal RetentionAmount { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal AdvanceRecoveryAmount { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal DeductionsAmount { get; set; }

        /// <summary>صافي مستحق الصرف الآن = إجمالي الفترة − احتجاز − استرداد دفعة − خصومات.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal NetPayableAmount { get; set; }

        [MaxLength(2000)]
        public string? Notes { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public int? CreatedByUserKey { get; set; }

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        public DateTime? ApprovedAtUtc { get; set; }
        public int? ApprovedByUserKey { get; set; }

        [MaxLength(100)]
        public string? ApprovedByUsername { get; set; }

        /// <summary>اعتماد ذاتي استثنائي عند غياب معتمِد آخر — يظهر «اعتماد ذاتي».</summary>
        public bool IsSelfApproval { get; set; }

        [MaxLength(2000)]
        public string? SelfApprovalReason { get; set; }

        public DateTime? ReversedAtUtc { get; set; }
        public int? ReversedByUserKey { get; set; }

        [MaxLength(100)]
        public string? ReversedByUsername { get; set; }

        [MaxLength(2000)]
        public string? ReversalReason { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        // خطة 4 مهمة 46 مرحلة ثانية: توكن تزامن متفائل
        // (RowVersionBump مركزيًا؛ شرطه في WHERE يرفض
        // حفظًا متزامنًا فوق حفظ سابق بدل مسحه صامتًا).
        // الصفوف القائمة تبدأ 0 من الترحيل الإضافي.
        public long RowVersion { get; set; }

        public virtual ContractorAgreement Agreement { get; set; } = null!;
        public virtual ICollection<CertificateLine> Lines { get; set; } =
            new List<CertificateLine>();
        public virtual ICollection<CertificateDeduction> Deductions
            { get; set; } = new List<CertificateDeduction>();
    }

    /// <summary>
    /// سطر مستخلص بلقطة مجمدة: بيان ووحدة وسعر وكمية عقد
    /// كما كانت وقت القياس، وسابق مقفل وتراكمي مدخل
    /// وفترة مشتقة — تعديل BOQ لاحق لا يعيد كتابة التاريخ.
    /// </summary>
    [Table("CertificateLines")]
    public class CertificateLine
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int CertificateId { get; set; }

        [Required]
        public int BoqLineId { get; set; }

        public int SortOrder { get; set; }

        [MaxLength(50)]
        public string? Code { get; set; }

        [Required]
        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? Unit { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal ContractQuantity { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal UnitPrice { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PreviousQuantity { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal CumulativeQuantity { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PeriodQuantity { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal PreviousAmount { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal CumulativeAmount { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal PeriodAmount { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        public virtual ProgressCertificate Certificate { get; set; } = null!;
    }

    /// <summary>خصم مفصل بسبب ومستند — لا خصم مقطوع بلا سبب.</summary>
    [Table("CertificateDeductions")]
    public class CertificateDeduction
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int CertificateId { get; set; }

        [Required]
        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        [MaxLength(300)]
        public string? DocumentReference { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        public virtual ProgressCertificate Certificate { get; set; } = null!;
    }

    /// <summary>
    /// فاتورة مستخلص مستقلة أو إشعارها الدائن — الالتزام
    /// المالي الواحد لاعتماد المستخلص، بجدول ونوع مستقلين
    /// عن فواتير الشراء فلا تلوث مشتريات/ضريبة/أعمار
    /// مديونية؛ وتدخل دفتر المورد بحركاتها الخاصة (إجمالي
    /// قبل الاحتجاز ناقص خصومات المعتمد، دافع المكتب فقط —
    /// FinancialSummaryService.CertificateLedgerMovements)
    /// بجانب ملخص الاتفاق/المقاول التفصيلي من خدمة البند.
    /// قيد فريد (مستخلص + نوع) يمنع الازدواج:
    /// اعتماد مكرر لا ينشئ فاتورة ثانية، وعكس مكرر لا
    /// ينشئ إشعارًا ثانيًا. السجل إلحاقي: لا تعديل ولا حذف.
    /// المبلغ موقّع: فاتورة بقيمة الفترة الإجمالية، وإشعار
    /// دائن بسالبها كاملًا.
    /// </summary>
    [Table("ContractorCertificateInvoices")]
    public class ContractorCertificateInvoice
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int CertificateId { get; set; }

        [Required]
        public int AgreementId { get; set; }

        [Required]
        public int ProjectId { get; set; }

        [Required]
        public int SupplierOrContractorId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Kind { get; set; } =
            CertificateInvoiceKinds.CertificateInvoice;

        [Required]
        [MaxLength(100)]
        public string DocumentNumber { get; set; } = string.Empty;

        public DateTime IssueDate { get; set; } = DateTime.Today;

        /// <summary>قيمة الفترة الإجمالية موقّعة — قبل الاحتجاز دائمًا.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal GrossAmount { get; set; }

        /// <summary>حقل الدافع القائم من الاتفاق وقت الإصدار (لقطة).</summary>
        public SiteExpensePaidBy PaidBy { get; set; } =
            SiteExpensePaidBy.Office;

        /// <summary>الفاتورة الأصلية التي يعكسها الإشعار الدائن.</summary>
        public int? OriginalInvoiceId { get; set; }

        [MaxLength(2000)]
        public string? Reason { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public int? CreatedByUserKey { get; set; }

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// حدث سجل احتجاز إلحاقي بمفتاح GUID: احتجاز من
    /// مستخلص معتمد، أو إفراج موثق، أو عكس احتجاز بإشعار
    /// دائن. المبلغ موقّع باتجاه رصيد المحتجَز الباقي:
    /// احتجاز موجب، وإفراج/عكس سالب. الاحتجاز جزء محتجَز
    /// من التزام الفاتورة الإجمالية لا التزام إضافي فوقها
    /// — سجله المنفصل يصنّف المستحق الآن والمحتجَز لاحقًا
    /// بلا عدّ مزدوج.
    /// </summary>
    [Table("RetentionEvents")]
    public class RetentionEvent
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public int AgreementId { get; set; }

        public int? CertificateId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Kind { get; set; } = RetentionEventKinds.Withheld;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(2000)]
        public string? Reason { get; set; }

        public int? ActorUserKey { get; set; }

        [MaxLength(100)]
        public string? ActorUsername { get; set; }

        [MaxLength(50)]
        public string? ActorRole { get; set; }
    }

    /// <summary>
    /// حدث مستخلص إلحاقي بمفتاح GUID يُدمج اتحادًا:
    /// إنشاء/تعديل مسودة/اعتماد/اعتماد ذاتي بسبب/عكس
    /// بإشعار دائن/إفراج احتجاز — قيد تدقيق البند نفسه
    /// بجانب سجل تدقيق البيانات العام (بند 6).
    /// </summary>
    [Table("CertificateEvents")]
    public class CertificateEvent
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public int CertificateId { get; set; }

        [Required]
        public int AgreementId { get; set; }

        [Required]
        [MaxLength(50)]
        public string EventType { get; set; } = string.Empty;

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

        public int? ActorUserKey { get; set; }

        [MaxLength(100)]
        public string? ActorUsername { get; set; }

        [MaxLength(50)]
        public string? ActorRole { get; set; }

        [MaxLength(2000)]
        public string? Reason { get; set; }

        public bool IsSelfApproval { get; set; }

        public virtual ProgressCertificate? Certificate { get; set; }
    }

    /// <summary>
    /// تخصيص دفعة مورد قائمة لاتفاق مقاول BOQ (ربط
    /// الدفعات، بند 8): تصنيف إلحاقي بمفتاح GUID لدفعة
    /// مسجلة أصلًا في مدفوعات الموردين بحركتها في الخزينة
    /// — لا مال جديد هنا ولا حركة خزينة ثانية ولا تغيير
    /// لدلالة رصيد المورد أو فواتير الشراء؛ التخصيص يجيب
    /// فقط «كم سُدد من مستحق هذا الاتفاق/المستخلص وبأي
    /// دفعة». المبلغ موقّع: تخصيص موجب وعكسه سالب بسبب
    /// مكتوب وبمرجع التخصيص الأصلي ونوعه، فلا تعديل ولا
    /// حذف. دفعة مرتبطة بفاتورة شراء لا تُخصَّص هنا حتى
    /// لا تُصنَّف النقدية نفسها مرتين.
    /// </summary>
    [Table("CertificatePaymentAllocations")]
    public class CertificatePaymentAllocation
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        [Required]
        public int AgreementId { get; set; }

        /// <summary>المستخلص المعتمد المسدد إن حُدد؛ فارغ = على الاتفاق (احتجاز مفرج مثلًا).</summary>
        public int? CertificateId { get; set; }

        /// <summary>دفعة المورد القائمة المصنَّفة — بلا تنقّل حتى لا يُحذف تبعًا.</summary>
        [Required]
        public int SupplierPaymentId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Kind { get; set; } =
            CertificatePaymentAllocationKinds.CertificatePayment;

        /// <summary>نوع التخصيص الأصلي عند العكس — به يُصنَّف السالب في الملخص.</summary>
        [MaxLength(50)]
        public string? ReversedKind { get; set; }

        /// <summary>التخصيص الأصلي الذي يعكسه هذا الصف إن كان عكسًا.</summary>
        [MaxLength(36)]
        public string? ReversesAllocationId { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(2000)]
        public string? Reason { get; set; }

        public int? ActorUserKey { get; set; }

        [MaxLength(100)]
        public string? ActorUsername { get; set; }

        [MaxLength(50)]
        public string? ActorRole { get; set; }
    }
}
