// PurchaseInvoice.cs
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SimpleAccountingAppNew.Models.SiteManagement;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>من يتحمل سداد فاتورة الشراء للمورد.</summary>
    public enum PurchaseInvoicePayer
    {
        /// <summary>المكتب يدفع للمورد؛ السلوك التاريخي الكامل (تكلفة ومديونية/خزينة مكتب).</summary>
        Office = 0,

        /// <summary>العميل دفع للمورد مباشرة؛ لا خزينة مكتب ولا مديونية مورد على المكتب.</summary>
        ClientDirectPaid = 1,

        /// <summary>العميل سيدفع للمورد مباشرة؛ غير مسددة، لكنها ليست مديونية على المكتب.</summary>
        ClientDirectPayable = 2
    }

    public class PurchaseInvoice : INotifyPropertyChanged
    {
        [Key]
        public int ID { get; set; }

        [Required]
        [MaxLength(100)]
        public string InvoiceNumber { get; set; } = string.Empty;

        [Required]
        public DateTime InvoiceDate { get; set; } = DateTime.Today;

        [Required]
        public int SupplierOrContractorId { get; set; }

        [ForeignKey("SupplierOrContractorId")]
        public SupplierOrContractor? SupplierOrContractor { get; set; }

        public int? ClientId { get; set; }

        [ForeignKey("ClientId")]
        public Client? Client { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 2)")]
        public decimal TotalAmount { get; set; }

        /// <summary>
        /// علامة سداد تاريخية/يدوية محفوظة في قاعدة البيانات (لا تُحذف).
        /// تُبقيها صفحة دفعات الموردين ومسار الحفظ مشتقة من الدفعات
        /// المرتبطة، لكن عرض «مدفوعة» في قائمة المشتريات لا يعتمد عليها
        /// بعد الآن؛ العرض من <see cref="IsPaidComputed"/> المحسوبة.
        /// </summary>
        public bool IsPaid { get; set; } = false;

        /// <summary>
        /// «مدفوعة» المحسوبة للعرض فقط (لا تُخزن): تُضبط عند تحميل قائمة
        /// المشتريات من مجموع دفعات الموردين المرتبطة بالفاتورة
        /// (مجموع الدفعات &gt;= الإجمالي والإجمالي &gt; 0)، أو إن كان
        /// العميل دفع للمورد مباشرة (ClientDirectPaid) فهي مسددة بتعريف
        /// حالتها ولو لم تُعتمد بعد — الاعتماد يخص استحقاق الأتعاب لا
        /// وقوع الدفع. انظر PurchaseInvoicePageLogic.ComputeIsPaid.
        /// </summary>
        [NotMapped]
        public bool IsPaidComputed { get; set; }

        /// <summary>
        /// دافع الفاتورة. الافتراضي Office لحفظ سلوك كل الفواتير القديمة كما هو؛
        /// حالتا ClientDirect تعنيان أن قيمة المشتريات تكلفة موثقة على مشروع العميل،
        /// ولا تدخل خزينة المكتب ولا تُنشئ مديونية مورد عليه.
        /// </summary>
        public PurchaseInvoicePayer Payer { get; set; } = PurchaseInvoicePayer.Office;

        /// <summary>
        /// تم استلام المشتريات واعتماد الفاتورة. الافتراضي true لحفظ الفواتير
        /// القديمة؛ وفي الدفع المباشر لا يستحق أتعاب النسبة إلا بعد الاعتماد.
        /// </summary>
        public bool IsApproved { get; set; } = true;

        /// <summary>
        /// تاريخ الاعتماد. لا خانة له في الشاشة بعد الآن: تاريخ الفاتورة
        /// هو تاريخ الاعتماد، وعند كل حفظ من صفحة المشتريات يُضبط
        /// ApprovedAt = InvoiceDate إن كانت معتمدة وnull إن لم تكن
        /// (PurchaseInvoicePageLogic.NormalizeApprovedAt)، فيسري تاريخ
        /// الفاتورة على مرآة الأتعاب (ApprovedAt ?? InvoiceDate) دائمًا.
        /// الفواتير القديمة بقيمة مختلفة لا تُمسّ حتى تُحفظ من الصفحة؛
        /// وعندئذ يتغير تاريخ المرآة فقط لا مبلغ الأتعاب المستحقة.
        /// </summary>
        public DateTime? ApprovedAt { get; set; }

        /// <summary>عقد الإشراف بنسبة الذي تُحتسب أتعابه من هذه الفاتورة عند الدفع المباشر.</summary>
        public int? SupervisionContractId { get; set; }

        [ForeignKey("SupervisionContractId")]
        public ProfessionalSupervisionContract? SupervisionContract { get; set; }

        /// <summary>
        /// بند الأتعاب المختار لهذه الفاتورة مرة واحدة (افتراضيًا بند
        /// الفرش والمشتريات)؛ null = لا أتعاب عليها (فواتير المكتب
        /// القديمة كما هي). إن أُسندت لبند استحقت نسبته أيًا كان
        /// الدافع: شراء المكتب نيابة عن العميل = استرداد الإجمالي +
        /// أتعاب البند، ودفع العميل مباشرة = أتعاب فقط. أساس نسبة
        /// الفرش: إجمالي الفاتورة كما هو مسجل.
        /// </summary>
        public int? FeeItemId { get; set; }

        [ForeignKey("FeeItemId")]
        public SupervisionFeeItem? FeeItem { get; set; }

        /// <summary>مشروع الموقع المرتبط بالفاتورة إن وُجد (اختياري).</summary>
        public int? SiteProjectId { get; set; }

        [ForeignKey("SiteProjectId")]
        public SiteProject? SiteProject { get; set; }

        /// <summary>
        /// نسبة الإشراف المجمّدة لهذه الفاتورة عند أول استحقاق؛ تغيير نسبة
        /// العقد لاحقًا يسري على الفواتير الجديدة ولا يعيد تسعير هذه الفاتورة.
        /// </summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal? AppliedFeePercentage { get; set; }

        [NotMapped]
        public bool IsClientDirect => Payer != PurchaseInvoicePayer.Office;

        [NotMapped]
        public string PayerDisplay => Payer switch
        {
            PurchaseInvoicePayer.ClientDirectPaid => "العميل دفع مباشرة",
            PurchaseInvoicePayer.ClientDirectPayable => "العميل سيدفع مباشرة",
            _ => "المكتب"
        };

        // خاصية محسوبة للمبلغ المتبقي (لا يتم تخزينها في قاعدة البيانات)
        [NotMapped]
        public decimal RemainingAmount { get; set; }

        // خاصية محسوبة لتحديد ما إذا كانت الفاتورة متأخرة (أكثر من 30 يوم)
        [NotMapped]
        public bool IsDelayed { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime LastModifiedDate { get; set; } = DateTime.Now;

        // ** خصائص المرفقات المحدثة **
        public string? AttachmentFilename { get; set; }
        public byte[]? AttachmentData { get; set; } // لتخزين بيانات الملف كبايت
        public string? AttachmentType { get; set; } // لتخزين نوع الملف (مثل "Image" أو "PDF")

        // خاصية التنقل لبنود الفاتورة
        public ICollection<PurchaseInvoiceItem> Items { get; set; } = new List<PurchaseInvoiceItem>();

        // ... (منطق INotifyPropertyChanged)
        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        // نقطة Claude 4 (مرحلة أولى): توكن تزامن متفائل.
        // يزيد مركزيًا عند كل تعديل (RowVersionBump)، وشرطه
        // في WHERE يجعل آخر حفظ متزامن يُرفض بدل أن يمسح
        // حفظًا سابقًا صامتًا على قاعدة مشتركة. الصفوف
        // القائمة تبدأ 0 من الترحيل بلا إعادة كتابة.
        public long RowVersion { get; set; }

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}