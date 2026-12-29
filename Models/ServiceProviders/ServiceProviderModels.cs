using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.ServiceProviders
{
    /// <summary>
    /// «مقدم خدمة» — نوع طرف مستقل تمامًا (2026-12-27): ليس
    /// موظفًا ولا شريكًا ولا عميلًا ولا مقاولًا ولا موردًا،
    /// وجداوله خاصة به فقط. تُسند إليه خدمة بأجر متفق عليه،
    /// وقد ترتبط الخدمة بعميل و/أو عقد قائمين ارتباط عرض
    /// ومتابعة فقط: لا قيد على حساب العميل، ولا حركة خزينة،
    /// ولا مرآة في أي حساب قائم — فلا يتغير أي رقم موجود
    /// بإضافة مقدم خدمة أو إسناد خدمة أو تسجيل مدفوع له هنا.
    /// إن أراد المكتب إثبات المدفوع محاسبيًا فذلك قيد مستقل
    /// بقراره في شاشاته القائمة، لا أثر تلقائي من هنا.
    /// الفلوس decimal(18,2) — لا double في وحدة جديدة.
    /// لا حذف نهائي: الإيقاف والملغي بسبب مكتوب يبقيان ظاهرين.
    /// </summary>
    public static class ServiceProviderConstants
    {
        // حالة الخدمة المسندة
        public const string AssignmentAssigned = "مسندة";
        public const string AssignmentInProgress = "جارية";
        public const string AssignmentDone = "منجزة";
        public const string AssignmentCancelled = "ملغاة";

        // حالة المدفوع المسجل
        public const string PaymentRecorded = "مسجل";
        public const string PaymentCancelled = "ملغي";

        public static readonly string[] AssignmentStatuses =
        {
            AssignmentAssigned, AssignmentInProgress,
            AssignmentDone, AssignmentCancelled
        };

        // طرق دفع مقترحة للعرض فقط — الحقل نص حر بقرار المكتب
        public static readonly string[] PaymentMethods =
        {
            "نقدي", "تحويل بنكي", "محفظة إلكترونية", "شيك", "أخرى"
        };
    }

    /// <summary>مقدم خدمة واحد (طرف مستقل ببياناته وحده).</summary>
    [Table("ServiceProviders")]
    public class ServiceProvider
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        /// <summary>مجال/تخصص الخدمة كما يسميه المكتب (نص حر).</summary>
        [MaxLength(150)]
        public string? Specialty { get; set; }

        [MaxLength(50)]
        public string? PhoneNumber { get; set; }

        [MaxLength(200)]
        public string? Email { get; set; }

        [MaxLength(300)]
        public string? Address { get; set; }

        [MaxLength(50)]
        public string? TaxNumber { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        /// <summary>موقوف لا يُسند إليه جديد، وتاريخه يبقى ظاهرًا.</summary>
        public bool IsActive { get; set; } = true;

        /// <summary>هوية مزامنة ثابتة عبر الأجهزة (GUID نصي).</summary>
        [MaxLength(36)]
        public string? SyncId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        public virtual ICollection<ServiceProviderAssignment> Assignments
            { get; set; } = new List<ServiceProviderAssignment>();
    }

    /// <summary>
    /// خدمة مسندة لمقدم خدمة بأجر متفق عليه، مرتبطة اختياريًا
    /// بعميل و/أو عقد. الربط للمتابعة والعرض فقط ولا يغيّر
    /// حساب العميل أو العقد بأي مبلغ.
    /// </summary>
    [Table("ServiceProviderAssignments")]
    public class ServiceProviderAssignment
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ServiceProviderId { get; set; }

        /// <summary>عنوان الخدمة المسندة.</summary>
        [Required]
        [MaxLength(250)]
        public string Title { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Description { get; set; }

        /// <summary>الأجر المتفق عليه للخدمة كلها.</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal AgreedFee { get; set; }

        public DateTime AssignedDate { get; set; } = DateTime.Today;
        public DateTime? DueDate { get; set; }

        [Required]
        [MaxLength(30)]
        public string Status { get; set; } =
            ServiceProviderConstants.AssignmentAssigned;

        /// <summary>سبب الإلغاء إن أُلغيت (إلزامي عند الإلغاء).</summary>
        [MaxLength(500)]
        public string? CancellationReason { get; set; }

        /// <summary>عميل مرتبط بالخدمة (اختياري، عرض ومتابعة).</summary>
        public int? ClientId { get; set; }

        /// <summary>عقد مرتبط بالخدمة (اختياري، عرض ومتابعة).</summary>
        public int? ContractId { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        [MaxLength(36)]
        public string? SyncId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        public virtual ServiceProvider ServiceProvider { get; set; } = null!;
        public virtual Client? Client { get; set; }
        public virtual NewContract? Contract { get; set; }
        public virtual ICollection<ServiceProviderPayment> Payments
            { get; set; } = new List<ServiceProviderPayment>();
    }

    /// <summary>
    /// مدفوع مسجل لمقدم خدمة عن خدمة مسندة بعينها. سجل متابعة
    /// داخل هذه الوحدة فقط: لا حركة خزينة ولا قيد عميل ينشأ
    /// منه تلقائيًا. الإلغاء بسبب مكتوب والصف يبقى ظاهرًا
    /// وخارج كل حساب.
    /// </summary>
    [Table("ServiceProviderPayments")]
    public class ServiceProviderPayment
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int AssignmentId { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        public DateTime PaidDate { get; set; } = DateTime.Today;

        [MaxLength(60)]
        public string? Method { get; set; }

        /// <summary>مرجع إيصال/تحويل كما هو مكتوب.</summary>
        [MaxLength(150)]
        public string? Reference { get; set; }

        [Required]
        [MaxLength(30)]
        public string Status { get; set; } =
            ServiceProviderConstants.PaymentRecorded;

        [MaxLength(500)]
        public string? CancellationReason { get; set; }

        [MaxLength(1000)]
        public string? Notes { get; set; }

        [MaxLength(36)]
        public string? SyncId { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAtUtc { get; set; }

        // خطة 4 مهمة 46 مرحلة ثانية: توكن تزامن متفائل
        // (RowVersionBump مركزيًا؛ شرطه في WHERE يرفض
        // حفظًا متزامنًا فوق حفظ سابق بدل مسحه صامتًا).
        // الصفوف القائمة تبدأ 0 من الترحيل الإضافي.
        public long RowVersion { get; set; }

        public virtual ServiceProviderAssignment Assignment { get; set; }
            = null!;
    }
}
