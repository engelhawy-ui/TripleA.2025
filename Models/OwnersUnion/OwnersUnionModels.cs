using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.OwnersUnion
{
    /// <summary>
    /// اتحاد الملاك — وحدة مستقلة تمامًا (مسار E، 2026-12-26):
    /// جداولها الخاصة فقط، ولا تلمس حسابات العملاء ولا الخزينة
    /// ولا المعاملات القائمة بأي قيد أو مرآة. تصلح لحالتين معًا:
    /// بيع وحدات اتحاد ملاك (وحدة بسعر وحالة بيع ومالك/مشترٍ)
    /// وإدارة الاتحاد كخدمة (مطالبات دورية موزعة على الوحدات
    /// بأساس مساحة×معامل أو ثابت، وأقساط بميعاد ومسدد لكل وحدة).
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

        public static readonly string[] Bases =
            { BasisAreaCoefficient, BasisFixed };
        public static readonly string[] UnitStatuses =
            { UnitAvailable, UnitReserved, UnitSold, UnitOwned };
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

        /// <summary>المالك الحالي أو المشتري عند البيع.</summary>
        [MaxLength(200)]
        public string? OwnerName { get; set; }

        [MaxLength(50)]
        public string? OwnerPhone { get; set; }

        /// <summary>سعر بيع الوحدة إن كانت للبيع (اختياري).</summary>
        [Column(TypeName = "decimal(18, 2)")]
        public decimal? SalePrice { get; set; }

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } =
            OwnersUnionConstants.UnitOwned;

        /// <summary>
        /// تشارك في مطالبات الاتحاد؟ وحدة متاحة للبيع لم تُسلَّم
        /// قد تُستثنى بقرار صريح، والافتراضي مشاركة.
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

        [MaxLength(36)]
        public string? SyncId { get; set; }

        public virtual OwnersChargeLine ChargeLine { get; set; } = null!;
    }
}
