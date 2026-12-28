using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.OwnersUnion
{
    /// <summary>
    /// اتحاد الملاك — وحدة مستقلة تمامًا (مسار E، 2026-12-26،
    /// وعمّقها فرع ci/owners-service بقرار الباشمهندس: المكتب
    /// يدير الاتحاد كخدمة مستمرة لا بيع وحدات فقط): جداولها
    /// الخاصة فقط، ولا تلمس حسابات العملاء ولا الخزينة ولا
    /// المعاملات القائمة بأي قيد أو مرآة. الإدارة المستمرة:
    /// وحدات وملاك، خطط رسوم دورية تولّد مطالبات/أقساطًا
    /// بمواعيدها بأساس مساحة×معامل أو ثابت، مسدد ومتأخرات لكل
    /// وحدة، مصروفات الاتحاد نفسه، رصيد صندوقه (محصّل مسجل
    /// ناقص مصروفات مسجلة — لا مبلغ مخترع)، بيان فترة مطبوع،
    /// وتنبيهات استحقاق حية. بيع الوحدات (حالة وسعر ومالك/
    /// مشترٍ) يبقى كما هو داخل نفس الوحدة.
    /// الفلوس decimal(18,2) من أول يوم — لا double في وحدة جديدة.
    /// </summary>
    public static class OwnersUnionConstants
    {
        // أساس توزيع المطالبة على الوحدات
        public const string BasisAreaCoefficient = "مساحة×معامل";
        public const string BasisFixed = "ثابت لكل وحدة";

        // حالة الوحدة (بيع/إدارة)
        public const string UnitAvailable = "متاحة للبيع";
        public const string UnitReserved = "محجوزة";
        public const string UnitSold = "مباعة";
        public const string UnitOwned = "ملك قائم";

        // حالة المطالبة/القسط
        public const string ChargeIssued = "صادرة";
        public const string ChargeCancelled = "ملغاة";

        // دورية خطة الرسوم المستمرة (إدارة الاتحاد كخدمة)
        public const string FrequencyMonthly = "شهري";
        public const string FrequencyQuarterly = "ربع سنوي";
        public const string FrequencySemiAnnual = "نصف سنوي";
        public const string FrequencyAnnual = "سنوي";

        // حالة مصروف الاتحاد: مسجل يدخل رصيد الصندوق، وملغي
        // بسبب مكتوب يبقى ظاهرًا ولا يدخل أي حساب
        public const string ExpenseRecorded = "مسجل";
        public const string ExpenseCancelled = "ملغي";

        // بنود مصروفات مقترحة للعرض فقط — الحقل نص حر بقرار
        // المكتب، والقائمة لا تفرض بندًا ولا مبلغًا
        public static readonly string[] ExpenseCategories =
        {
            "صيانة عامة", "أسانسير", "نظافة", "حراسة/بواب",
            "كهرباء مشتركة", "مياه مشتركة", "إصلاحات", "أخرى"
        };

        public static readonly string[] Bases =
            { BasisAreaCoefficient, BasisFixed };
        public static readonly string[] UnitStatuses =
            { UnitAvailable, UnitReserved, UnitSold, UnitOwned };
        public static readonly string[] Frequencies =
        {
            FrequencyMonthly, FrequencyQuarterly,
            FrequencySemiAnnual, FrequencyAnnual
        };
    }

    /// <summary>اتحاد ملاك واحد (عمارة/مشروع وحدات).</summary>
    [Table("OwnersAssociations")]
    public class OwnersAssociation
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(300)]
        public string? Address { get; set; }

        [MaxLength(100)]
        public string? City { get; set; }

        /// <summary>الأساس الافتراضي لتوزيع مطالبات هذا الاتحاد.</summary>
        [Required]
        [MaxLength(50)]
        public string DefaultBasis { get; set; } =
            OwnersUnionConstants.BasisAreaCoefficient;

        [MaxLength(1000)]
        public string? Notes { get; set; }

        public bool IsActive { get; set; } = true;

        /// <summary>هوية مزامنة ثابتة عبر الأجهزة (GUID نصي).</summary>
        [MaxLength(36)]
        public string? SyncId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        public virtual ICollection<OwnersUnit> Units { get; set; } =
            new List<OwnersUnit>();
        public virtual ICollection<OwnersCharge> Charges { get; set; } =
            new List<OwnersCharge>();
        public virtual ICollection<OwnersFeePlan> FeePlans { get; set; } =
            new List<OwnersFeePlan>();
        public virtual ICollection<OwnersExpense> Expenses { get; set; } =
            new List<OwnersExpense>();
    }

    /// <summary>وحدة داخل الاتحاد (شقة/محل) بمساحتها ومعاملها ومالكها.</summary>
    [Table("OwnersUnits")]
    public class OwnersUnit
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int AssociationId { get; set; }

        /// <summary>رقم/كود الوحدة كما يعرفه الاتحاد (شقة 12، محل أ...).</summary>
        [Required]
        [MaxLength(50)]
        public string UnitCode { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? Floor { get; set; }

        /// <summary>المساحة بالمتر المربع — أساس التوزيع النسبي.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal AreaSqm { get; set; }

        /// <summary>
        /// معامل التوزيع (1 = كامل، 0.5 = نصف نصيب...). الوزن في
        /// التوزيع = المساحة × المعامل، ويُلتقط لقطةً في سطر
        /// المطالبة عند إصدارها فلا يتغير الماضي بتعديل لاحق.
        /// </summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal Coefficient { get; set; } = 1m;

        /// <summary>
        /// الاسم بحسب الحالة: لا اسم للمتاحة للبيع، الحاجز
        /// للمحجوزة، المشتري للمباعة، المالك للملك القائم —
        /// والخدمة تفرضه قبل الحفظ (OwnersUnionLogic).
        /// </summary>
        [MaxLength(200)]
        public string? OwnerName { get; set; }

        [MaxLength(50)]
        public string? OwnerPhone { get; set; }

        /// <summary>
        /// السعر بحسب الحالة: سعر عرض اختياري للمتاحة، متفق
        /// عليه اختياري للمحجوزة، سعر بيع مطلوب للمباعة، ولا
        /// سعر للملك القائم — والخدمة تفرضه قبل الحفظ.
        /// </summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal? SalePrice { get; set; }

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } =
            OwnersUnionConstants.UnitOwned;

        /// <summary>
        /// تشارك في مطالبات الاتحاد؟ اختيار صريح للمستخدم
        /// تحفظه الخدمة كما هو ولا تقلبه بتغيير الحالة.
        /// افتراضي الوحدة الجديدة بحسب حالتها (المتاحة للبيع
        /// لا تشارك، وغيرها يشارك) تضعه الشاشة من قاعدة
        /// الحالة؛ قيمة النموذج الافتراضية هنا للملك القائم
        /// وهي الحالة الافتراضية للوحدة.
        /// </summary>
        public bool ParticipatesInCharges { get; set; } = true;

        [MaxLength(1000)]
        public string? Notes { get; set; }

        [MaxLength(36)]
        public string? SyncId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        public virtual OwnersAssociation Association { get; set; } = null!;
        public virtual ICollection<OwnersChargeLine> ChargeLines { get; set; } =
            new List<OwnersChargeLine>();

        /// <summary>وزن التوزيع الحالي (مساحة × معامل).</summary>
        [NotMapped]
        public decimal DistributionWeight => AreaSqm * Coefficient;
    }

    /// <summary>
    /// مطالبة/قسط صادر على الاتحاد كله (صيانة شهر، دفعة أسانسير،
    /// قسط بيع جماعي...) يُوزَّع على الوحدات المشاركة وقت الإصدار
    /// ويُجمَّد توزيعه في الأسطر — تعديل وحدة بعدها لا يغيّره.
    /// </summary>
    [Table("OwnersCharges")]
    public class OwnersCharge
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int AssociationId { get; set; }

        /// <summary>
        /// خطة الرسوم الدورية التي ولّدت هذه المطالبة إن وُجدت
        /// (null = مطالبة يدوية لمرة واحدة). مع تاريخ الاستحقاق
        /// قيد فريد يمنع توليد فترة الخطة نفسها مرتين ولو من
        /// جهازين أو بضغطتين.
        /// </summary>
        public int? FeePlanId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        /// <summary>وصف الفترة كما يُطبع (يناير 2027، الربع الأول...).</summary>
        [MaxLength(100)]
        public string? PeriodLabel { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal TotalAmount { get; set; }

        /// <summary>أساس التوزيع المستخدم فعلًا (لقطة عند الإصدار).</summary>
        [Required]
        [MaxLength(50)]
        public string Basis { get; set; } =
            OwnersUnionConstants.BasisAreaCoefficient;

        /// <summary>ميعاد استحقاق القسط/المطالبة.</summary>
        public DateTime DueDate { get; set; }

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } =
            OwnersUnionConstants.ChargeIssued;

        [MaxLength(100)]
        public string? IssuedByUser { get; set; }

        public DateTime IssuedAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(500)]
        public string? CancelReason { get; set; }

        public DateTime? CancelledAtUtc { get; set; }

        [MaxLength(36)]
        public string? SyncId { get; set; }

        public virtual OwnersAssociation Association { get; set; } = null!;
        public virtual OwnersFeePlan? FeePlan { get; set; }
        public virtual ICollection<OwnersChargeLine> Lines { get; set; } =
            new List<OwnersChargeLine>();
    }

    /// <summary>نصيب وحدة واحدة من مطالبة — لقطة مجمدة عند الإصدار.</summary>
    [Table("OwnersChargeLines")]
    public class OwnersChargeLine
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ChargeId { get; set; }

        [Required]
        public int UnitId { get; set; }

        /// <summary>لقطة وزن الوحدة وقت الإصدار (مساحة×معامل أو 1).</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal WeightSnapshot { get; set; }

        /// <summary>لقطة مساحة الوحدة وقت الإصدار (للعرض/البيان).</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal AreaSnapshot { get; set; }

        /// <summary>نصيب الوحدة بالجنيه — مجموع الأسطر = إجمالي المطالبة تمامًا.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        public virtual OwnersCharge Charge { get; set; } = null!;
        public virtual OwnersUnit Unit { get; set; } = null!;
        public virtual ICollection<OwnersPayment> Payments { get; set; } =
            new List<OwnersPayment>();
    }

    /// <summary>سداد وحدة (كلي أو جزئي) على سطر مطالبة بعينه.</summary>
    [Table("OwnersPayments")]
    public class OwnersPayment
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ChargeLineId { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        public DateTime PaidAt { get; set; } = DateTime.Today;

        /// <summary>طريقة السداد (نقدي/تحويل/محفظة/شيك...).</summary>
        [MaxLength(50)]
        public string? Method { get; set; }

        [MaxLength(100)]
        public string? Reference { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }

        [MaxLength(100)]
        public string? RecordedByUser { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// خطة 4 مهمة 57 (الموجة الثانية): عكس سداد قائم
        /// (PAY-…) بلا حذف — الصف يبقى للتدقيق بسبب ووقت
        /// وصاحب، ويخرج من كل مجموع/متبقٍ/صندوق عبر
        /// <see cref="EffectiveAmount"/> وحراس الاستعلام.
        /// العكس نهائي لا يُلغى ولا يُكرر (الخدمة ترفض).
        /// </summary>
        public bool IsReversed { get; set; }

        [MaxLength(500)]
        public string? ReversalReason { get; set; }

        public DateTime? ReversedAtUtc { get; set; }

        [MaxLength(100)]
        public string? ReversedByUser { get; set; }

        /// <summary>المبلغ الداخل في الحساب: المعكوس صفر.</summary>
        [NotMapped]
        public decimal EffectiveAmount =>
            IsReversed ? 0m : Amount;

        [MaxLength(36)]
        public string? SyncId { get; set; }

        public virtual OwnersChargeLine ChargeLine { get; set; } = null!;
    }

    /// <summary>
    /// خطة رسوم دورية لإدارة الاتحاد كخدمة مستمرة (صيانة شهرية،
    /// أتعاب إدارة، دفعة احتياطي...): مبلغ إجمالي لكل فترة
    /// يوزَّع عند توليد مطالبة الفترة على الوحدات المشاركة وقتها
    /// بأساس الخطة ويُجمَّد في الأسطر كأي مطالبة. التوليد صريح
    /// بضغطة «إصدار المستحق» لا صامت في الخلفية، وكل فترة
    /// مولَّدة مرة واحدة فقط (قيد فريد خطة+استحقاق).
    /// مواعيد الفترات مشتقة دائمًا من أول استحقاق وعدد الفترات
    /// المولَّدة — لا تاريخ «تالٍ» مخزّن ينحرف عن أصله.
    /// </summary>
    [Table("OwnersFeePlans")]
    public class OwnersFeePlan
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int AssociationId { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        /// <summary>إجمالي رسوم الفترة الواحدة قبل التوزيع.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal AmountPerPeriod { get; set; }

        /// <summary>أساس توزيع كل فترة تولّدها الخطة.</summary>
        [Required]
        [MaxLength(50)]
        public string Basis { get; set; } =
            OwnersUnionConstants.BasisAreaCoefficient;

        /// <summary>شهري/ربع سنوي/نصف سنوي/سنوي.</summary>
        [Required]
        [MaxLength(50)]
        public string Frequency { get; set; } =
            OwnersUnionConstants.FrequencyMonthly;

        /// <summary>ميعاد استحقاق أول فترة (مرساة كل المواعيد).</summary>
        public DateTime FirstDueDate { get; set; }

        /// <summary>
        /// عدد الفترات المولَّدة فعلًا. الاستحقاق التالي =
        /// FirstDueDate + GeneratedCount × مدة الدورية، فيبقى
        /// يوم الشهر ثابتًا (31 يناير ثم آخر فبراير ثم 31 مارس)
        /// بلا انحراف تراكمي. لا يُعدَّل يدويًا من الشاشة.
        /// </summary>
        public int GeneratedCount { get; set; }

        /// <summary>خطة موقوفة لا تولّد فترات جديدة؛ ماضيها باقٍ.</summary>
        public bool IsActive { get; set; } = true;

        [MaxLength(1000)]
        public string? Notes { get; set; }

        [MaxLength(36)]
        public string? SyncId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        public virtual OwnersAssociation Association { get; set; } = null!;
        public virtual ICollection<OwnersCharge> Charges { get; set; } =
            new List<OwnersCharge>();
    }

    /// <summary>
    /// مصروف من صندوق الاتحاد نفسه (صيانة/أسانسير/نظافة...) —
    /// سجل الاتحاد المستقل: لا مصروف مكتب ولا حركة خزينة ولا
    /// قيد عميل. رصيد صندوق الاتحاد = سدادات الوحدات المسجلة
    /// ناقص مصروفاته المسجلة، وكلاهما مدخل صريح بلا اختراع.
    /// الإلغاء بسبب مكتوب والصف يبقى ظاهرًا خارج الحساب.
    /// </summary>
    [Table("OwnersExpenses")]
    public class OwnersExpense
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int AssociationId { get; set; }

        /// <summary>بند المصروف (نص حر؛ قائمة مقترحة للعرض).</summary>
        [Required]
        [MaxLength(100)]
        public string Category { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        /// <summary>تاريخ صرف المصروف فعلًا (لا مستقبلي).</summary>
        public DateTime ExpenseDate { get; set; } = DateTime.Today;

        /// <summary>طريقة الصرف (نقدي/تحويل/محفظة/شيك...).</summary>
        [MaxLength(50)]
        public string? Method { get; set; }

        /// <summary>مرجع فاتورة/إيصال إن وُجد.</summary>
        [MaxLength(100)]
        public string? Reference { get; set; }

        [MaxLength(500)]
        public string? Notes { get; set; }

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } =
            OwnersUnionConstants.ExpenseRecorded;

        [MaxLength(500)]
        public string? CancelReason { get; set; }

        public DateTime? CancelledAtUtc { get; set; }

        [MaxLength(100)]
        public string? RecordedByUser { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [MaxLength(36)]
        public string? SyncId { get; set; }

        public virtual OwnersAssociation Association { get; set; } = null!;
    }
}
