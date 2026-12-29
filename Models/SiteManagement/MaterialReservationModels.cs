using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models.SiteManagement
{
    /// <summary>من دفع قيمة حجز الخامة لدى المورد.</summary>
    public enum MaterialReservationPayer
    {
        ClientDirect = 0,   // العميل مباشرة: لا تدخل خزينة المكتب
        OfficeOnBehalf = 1  // المكتب نيابة عن العميل: مستحق حتى التنفيذ/التسوية
    }

    /// <summary>حركة كمية على حجز خامة. التنفيذ وحده ينشئ تكلفة وأتعابًا.</summary>
    public enum MaterialMovementType
    {
        Receipt = 0,          // من حجز المورد إلى مخزون الموقع
        Consumption = 1,      // من مخزون الموقع إلى مرحلة منفذة
        Waste = 2,            // هالك من مخزون الموقع، بلا أتعاب افتراضيًا
        ReturnToSupplier = 3, // من مخزون الموقع رجوعًا لرصيد الحجز
        CancelReservation = 4 // إلغاء كمية لم تستلم من الحجز
    }

    /// <summary>
    /// حجز كمية خامة لدى مورد لمشروع واحد. الحجز التزام كمية
    /// ورصيد مالي منفصلان: لا فاتورة ولا تكلفة ولا أتعاب عند إنشائه.
    /// سعر الوحدة يثبت لهذه الدفعة، وسعر استلام مختلف يوثق على
    /// حركة الاستلام ويستخدم عند التنفيذ إن وجد.
    /// </summary>
    [Table("MaterialReservations")]
    public class MaterialReservation
    {
        [Key] public int Id { get; set; }

        [Required] public int SiteProjectId { get; set; }
        [ForeignKey("SiteProjectId")]
        public virtual SiteProject? SiteProject { get; set; }

        [Required] public int SupplierId { get; set; }
        [ForeignKey("SupplierId")]
        public virtual SupplierOrContractor? Supplier { get; set; }

        [Required][MaxLength(150)]
        public string MaterialName { get; set; } = string.Empty;

        [Required][MaxLength(50)]
        public string Unit { get; set; } = string.Empty;

        [Required]
        [Column(TypeName = "decimal(18, 4)")]
        public decimal ReservedQuantity { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 4)")]
        public decimal UnitPrice { get; set; }

        /// <summary>بند الأتعاب الذي يستحق عند تنفيذ الخامة فقط.</summary>
        public int? FeeItemId { get; set; }
        [ForeignKey("FeeItemId")]
        public virtual SupervisionFeeItem? FeeItem { get; set; }

        [Required] public DateTime Date { get; set; } = DateTime.Today;
        [MaxLength(1000)] public string? Notes { get; set; }
        public bool IsClosed { get; set; }

        public virtual ICollection<MaterialReservationPayment> Payments { get; set; }
            = new List<MaterialReservationPayment>();
        public virtual ICollection<MaterialMovement> Movements { get; set; }
            = new List<MaterialMovement>();

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        [MaxLength(64)] public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }

    /// <summary>دفعة على حجز؛ رصيد الفلوس منفصل عن رصيد الكمية.</summary>
    [Table("MaterialReservationPayments")]
    public class MaterialReservationPayment
    {
        [Key] public int Id { get; set; }

        [Required] public int MaterialReservationId { get; set; }
        [ForeignKey("MaterialReservationId")]
        public virtual MaterialReservation? MaterialReservation { get; set; }

        [Required] public DateTime Date { get; set; } = DateTime.Today;
        [Required][Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }
        [Required] public MaterialReservationPayer Payer { get; set; }
        [MaxLength(50)] public string PaymentMethod { get; set; } = string.Empty;
        [MaxLength(1000)] public string? Notes { get; set; }

        /// <summary>مفتاح عملية العميل لمنع تكرار نفس الدفعة عند إعادة الإرسال.</summary>
        [MaxLength(100)] public string? ClientOperationId { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        [MaxLength(64)] public string SyncId { get; set; } = Guid.NewGuid().ToString();

        // خطة 4 مهمة 46 مرحلة ثانية: توكن تزامن متفائل
        // (RowVersionBump مركزيًا؛ شرطه في WHERE يرفض
        // حفظًا متزامنًا فوق حفظ سابق بدل مسحه صامتًا).
        // الصفوف القائمة تبدأ 0 من الترحيل الإضافي.
        public long RowVersion { get; set; }
    }

    /// <summary>
    /// حركة كمية واحدة. الاستلام ينقل من الحجز لمخزون الموقع،
    /// والتنفيذ ينقل من مخزون الموقع لمرحلة ويربط بمصروف موقع
    /// واحد يستحق أتعاب بنده. الهالك والمرتجع لا ينشئان أتعابًا.
    /// </summary>
    [Table("MaterialMovements")]
    public class MaterialMovement
    {
        [Key] public int Id { get; set; }

        [Required] public int MaterialReservationId { get; set; }
        [ForeignKey("MaterialReservationId")]
        public virtual MaterialReservation? MaterialReservation { get; set; }

        [Required] public MaterialMovementType Type { get; set; }
        [Required] public DateTime Date { get; set; } = DateTime.Today;

        [Required][Column(TypeName = "decimal(18, 4)")]
        public decimal Quantity { get; set; }

        /// <summary>سعر هذه الدفعة/الحركة؛ يرث سعر الحجز إن لم يوثق سعر استلام مختلف.</summary>
        [Required][Column(TypeName = "decimal(18, 4)")]
        public decimal UnitPrice { get; set; }

        public int? StageId { get; set; }
        [ForeignKey("StageId")]
        public virtual SiteProjectStage? Stage { get; set; }

        /// <summary>مصروف الموقع المنشأ عند التنفيذ فقط؛ رابط ناعم بلا حذف متسلسل.</summary>
        public int? SiteProjectExpenseId { get; set; }

        [MaxLength(1000)] public string? ReceiptPhotoPath { get; set; }
        [MaxLength(1000)] public string? Notes { get; set; }
        [MaxLength(100)] public string? ClientOperationId { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        [MaxLength(64)] public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}
