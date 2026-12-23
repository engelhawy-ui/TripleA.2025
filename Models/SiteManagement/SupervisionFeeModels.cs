using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    /// <summary>
    /// نوع عقد الإشراف من حيث طريقة احتساب الأتعاب.
    /// Unspecified = عقد قديم قبل التحديث (يُستنتج نوعه من FeesType النصي).
    /// </summary>
    public enum SupervisionContractKind
    {
        Unspecified = 0,
        Percentage = 1,   // نسبة مئوية من إجمالي مصروفات المشروع
        FixedAmount = 2,  // مبلغ ثابت يُقسَّم على المراحل
        Service = 3       // عقد خدمة: أتعاب منفصلة عن مبالغ تُدفع نيابةً عن العميل
    }

    /// <summary>تصنيف مصروف المشروع/الخدمة — إلزامي عند الإدخال.</summary>
    public enum SiteExpenseKind
    {
        ProjectCost = 0,  // تكلفة مشروع حقيقية
        PassThrough = 1   // رسوم/مشتريات نيابةً عن العميل — مبلغها قابل للاسترداد،
                          // وتستحق أتعاب بندها إن أُسندت لبند أتعاب (فرش مثلًا)
    }

    /// <summary>من دفع المصروف فعليًا.</summary>
    public enum SiteExpensePaidBy
    {
        Office = 0,       // المكتب (ومع PassThrough يكون المبلغ قابلًا للاسترداد من العميل)
        ClientDirect = 1  // العميل بنفسه (خامات اشتراها بنفسه) — يدخل أساس النسبة أيضًا
    }

    /// <summary>مصدر صف سجل استحقاق أتعاب الإشراف.</summary>
    public enum SupervisionAccrualSource
    {
        ExpensePercentage = 1, // من مصروف (عقد نسبة)
        StageProgress = 2,     // من تقدم مرحلة (عقد مبلغ ثابت)
        ManualAdjustment = 3,  // تسوية يدوية موثّقة
        Reversal = 4,          // عكس/تصحيح
        PurchaseInvoicePercentage = 5, // نسبة من فاتورة شراء دفعها العميل مباشرة
        RoundingAdjustment = 6, // تسوية تقريب: ضبط إجمالي مجموعة (عقد×بند×نسبة) على النسبة من إجمالي الأساس
        ChangeOrder = 7 // أتعاب أمر تغيير معتمد أكّدها المستخدم صراحة لكل أمر (بند 7) — SourceId = ChangeOrders.Id
    }

    /// <summary>
    /// نوع بند أتعاب داخل عقد نسبة: عقد واحد قد يحمل بندين بنسبتين
    /// مختلفتين (تشطيب ٪ وفرش ومشتريات ٪) وبنودًا إضافية عند الحاجة.
    /// Legacy = البند الواحد الذي صار إليه كل عقد قائم عند الترحيل
    /// بنفس نسبته، حتى لا تتغير أي أرقام قائمة.
    /// </summary>
    public enum SupervisionFeeItemKind
    {
        Legacy = 0,     // بند العقد القائم قبل بنود الأتعاب
        Finishing = 1,  // تشطيب — الافتراضي لمصروفات الموقع
        Furnishing = 2, // فرش ومشتريات — الافتراضي لفواتير الشراء
        Custom = 3      // بند إضافي يسميه المستخدم
    }

    /// <summary>
    /// بند أتعاب داخل عقد إشراف بنسبة. كل مصروف موقع أو فاتورة شراء
    /// يختار بند أتعابه مرة واحدة (FeeItemId عليه) فيستحق نسبة بنده
    /// أيًا كان الدافع. التعطيل (IsActive=false) يمنع الإسناد الجديد
    /// ولا يمس استحقاقات قائمة؛ البند لا يُحذف أبدًا إن ارتبط به شيء.
    /// أساس نسبة الفرش: إجمالي الفاتورة كما هو مسجل (قرار افتراضي
    /// موثّق في الواجهة حتى يحسمه المستخدم).
    /// </summary>
    [Table("SupervisionFeeItems")]
    public class SupervisionFeeItem
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int SupervisionContractId { get; set; }
        [ForeignKey("SupervisionContractId")]
        public virtual ProfessionalSupervisionContract? SupervisionContract { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [Required]
        public SupervisionFeeItemKind Kind { get; set; } = SupervisionFeeItemKind.Custom;

        /// <summary>نسبة البند الحالية؛ تسري على الإسنادات الجديدة فقط (التجميد عند أول استحقاق).</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal Percentage { get; set; }

        public bool IsActive { get; set; } = true;

        public int SortOrder { get; set; }

        /// <summary>نص أساس النسبة الظاهر للمستخدم (لبند الفرش: إجمالي الفاتورة كما هو مسجل).</summary>
        [MaxLength(300)]
        public string? BasisNote { get; set; }

        [NotMapped]
        public string DisplayName => Id == 0 ? Name : $"{Name} — {Percentage:0.####}%";

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>تخصيص دفعة عميل عند ربطها بعقد إشراف.</summary>
    public enum SupervisionCollectionAllocation
    {
        Fees = 0,                  // مقابل أتعاب الإشراف المستحقة
        PassThroughRecoverable = 1 // استرداد مبالغ دفعها المكتب نيابةً عن العميل
    }

    /// <summary>
    /// مصروف مشروع موقع أو مصروف عقد خدمة.
    /// كل مصروف مشروع مرتبط بمرحلة (Leaf) — قرار المستخدم.
    /// مصروفات عقود الخدمة ترتبط بعقد الترخيص/الخدمة بدلًا من المشروع.
    /// </summary>
    [Table("SiteProjectExpenses")]
    public class SiteProjectExpense
    {
        [Key]
        public int Id { get; set; }

        public int? SiteProjectId { get; set; }
        [ForeignKey("SiteProjectId")]
        public virtual SiteProject? SiteProject { get; set; }

        public int? StageId { get; set; }
        [ForeignKey("StageId")]
        public virtual SiteProjectStage? Stage { get; set; }

        public int? LicenseContractId { get; set; }
        [ForeignKey("LicenseContractId")]
        public virtual ProfessionalLicenseContract? LicenseContract { get; set; }

        [Required]
        public DateTime Date { get; set; } = DateTime.Today;

        [Required]
        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(100)]
        public string Category { get; set; } = string.Empty; // خامات / مصنعيات / حراسة / رسوم حكومية / طباعة / مشتريات / أخرى

        [Required]
        public SiteExpenseKind ExpenseKind { get; set; } = SiteExpenseKind.ProjectCost;

        /// <summary>
        /// بند الأتعاب المختار لهذا المصروف مرة واحدة؛ null = لا أتعاب
        /// عليه (السلوك التاريخي لمصروفات النيابة والفواتير القديمة).
        /// افتراضيًا مصروفات الموقع الجديدة على بند التشطيب.
        /// </summary>
        public int? FeeItemId { get; set; }
        [ForeignKey("FeeItemId")]
        public virtual SupervisionFeeItem? FeeItem { get; set; }

        /// <summary>
        /// قصد صريح من المستخدم: «بدون بند أتعاب» — يمنع الإسناد
        /// التلقائي لبند التشطيب عند إنشاء مصروف جديد، فلا يستحق
        /// المصروف أتعابًا. يميّز الاختيار الصريح عن FeeItemId
        /// الفارغ غير المحدد (مسارات قديمة/برمجية تأخذ الافتراضي).
        /// لا يُحفظ في القاعدة: أثره الدائم هو FeeItemId=null مع
        /// IncludeInFeeBase=false.
        /// </summary>
        [NotMapped]
        public bool ExplicitlyNoFeeItem { get; set; }

        /// <summary>هل يدخل في أساس أتعاب بنده؟ الاستبعاد اليدوي يصفّر الاستحقاق.</summary>
        public bool IncludeInFeeBase { get; set; } = true;

        [Required]
        public SiteExpensePaidBy PaidBy { get; set; } = SiteExpensePaidBy.Office;

        [Required]
        public decimal Amount { get; set; }

        [MaxLength(50)]
        public string PaymentMethod { get; set; } = string.Empty; // كاش/بنك/محفظة…

        [MaxLength(1000)]
        public string? Notes { get; set; }

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// سجل استحقاق أتعاب الإشراف — Append-only: لا تُعدَّل صفوفه ولا تُحذف أبدًا،
    /// وأي تصحيح يتم بصف جديد بمبلغ معاكس (Delta). المستحق = SUM(Amount).
    /// هذا التصميم آمن مع دمج المزامنة ثلاثي الاتجاه (إدراجات فقط).
    /// </summary>
    [Table("SupervisionFeeAccruals")]
    public class SupervisionFeeAccrual
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int SupervisionContractId { get; set; }
        [ForeignKey("SupervisionContractId")]
        public virtual ProfessionalSupervisionContract? SupervisionContract { get; set; }

        /// <summary>
        /// مشروع الموقع إن ارتبط الاستحقاق بمشروع. أصبح اختياريًا لأن فاتورة
        /// شراء العميل المباشرة قد ترتبط بعقد نسبة دون مشروع موقع محدد.
        /// </summary>
        public int? SiteProjectId { get; set; }
        [ForeignKey("SiteProjectId")]
        public virtual SiteProject? SiteProject { get; set; }

        public int? StageId { get; set; }
        [ForeignKey("StageId")]
        public virtual SiteProjectStage? Stage { get; set; }

        /// <summary>بند الأتعاب الذي استحق هذا الصف نسبته (null لعقود المبلغ الثابت/الخدمة).</summary>
        public int? FeeItemId { get; set; }
        [ForeignKey("FeeItemId")]
        public virtual SupervisionFeeItem? FeeItem { get; set; }

        [Required]
        public SupervisionAccrualSource SourceType { get; set; }

        /// <summary>معرّف المصدر: Id المصروف أو المرحلة أو فاتورة الشراء بحسب SourceType.</summary>
        public int? SourceId { get; set; }

        /// <summary>موقّع: موجب = استحقاق، سالب = عكس/تصحيح.</summary>
        [Required]
        public decimal Amount { get; set; }

        /// <summary>أساس الحساب لحظة الحدث (مبلغ المصروف أو نصيب المرحلة) — للتدقيق.</summary>
        public decimal? BasisAmount { get; set; }

        /// <summary>النسبة المطبّقة لحظة الحدث — تُثبّت أثر تغيير الشروط لاحقًا.</summary>
        public decimal? AppliedPercentage { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        [MaxLength(100)]
        public string? CreatedByUser { get; set; }

        [MaxLength(500)]
        public string? Note { get; set; }

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// ربط دفعة عميل قائمة (Transaction) بعقد إشراف، مع توزيعها بين الأتعاب
    /// والمبالغ المستردة. لا يُعدَّل جدول Transactions نفسه إطلاقًا.
    /// </summary>
    [Table("SupervisionFeeCollections")]
    public class SupervisionFeeCollection
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int SupervisionContractId { get; set; }
        [ForeignKey("SupervisionContractId")]
        public virtual ProfessionalSupervisionContract? SupervisionContract { get; set; }

        [Required]
        public int TransactionId { get; set; }
        [ForeignKey("TransactionId")]
        public virtual Transaction? Transaction { get; set; }

        [Required]
        public SupervisionCollectionAllocation AllocatedTo { get; set; } = SupervisionCollectionAllocation.Fees;

        /// <summary>بند الأتعاب الذي خُصّص له التحصيل إن حُدّد (لكشف مفصّل بالبندين).</summary>
        public int? FeeItemId { get; set; }
        [ForeignKey("FeeItemId")]
        public virtual SupervisionFeeItem? FeeItem { get; set; }

        [Required]
        public decimal Amount { get; set; }

        // حقول المزامنة (فنية فقط)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// تاريخ شروط أتعاب عقد الإشراف: عند إنشاء العقد يُكتب الصف الأول، وأي تعديل
    /// لاحق يكتب صفًا جديدًا ولا يمس الاستحقاقات السابقة (التطبيق للأمام فقط).
    /// </summary>
    [Table("SupervisionFeeTermsHistory")]
    public class SupervisionFeeTermsHistory
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int SupervisionContractId { get; set; }
        [ForeignKey("SupervisionContractId")]
        public virtual ProfessionalSupervisionContract? SupervisionContract { get; set; }

        [MaxLength(50)]
        public string FeesType { get; set; } = string.Empty;

        /// <summary>نوع العقد (غير محدد/نسبة/مبلغ ثابت/خدمة) وقت هذا التغيير — حتى تُرصد تغييرات النوع وحده.</summary>
        public SupervisionContractKind ContractKind { get; set; } = SupervisionContractKind.Unspecified;

        public decimal FeesPercentage { get; set; }

        /// <summary>بند الأتعاب الذي يخصه هذا الصف إن كان تغيير نسبة بند بعينه.</summary>
        public int? FeeItemId { get; set; }
        [ForeignKey("FeeItemId")]
        public virtual SupervisionFeeItem? FeeItem { get; set; }

        public decimal? TotalFees { get; set; }

        [Required]
        public DateTime EffectiveFrom { get; set; } = DateTime.Now;

        [MaxLength(100)]
        public string? ChangedByUser { get; set; }

        [MaxLength(500)]
        public string? Note { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }
}
