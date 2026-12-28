using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public enum ContractType
    {
        LandLicenseContract = 1,  // عقد ترخيص قطعة أرض
        SupervisionContract = 2   // عقد إشراف على التنفيذ
    }

    public enum SupervisionFeeType
    {
        FixedAmount = 1,  // مبلغ ثابت على كل بند
        Percentage = 2    // نسبة مئوية من تكلفة البند
    }

    public class NewContract
    {
        [Key]
        public int ID { get; set; }

        [Required]
        public ContractType ContractType { get; set; }

        // البيانات الأساسية المشتركة
        public int ClientId { get; set; }
        [ForeignKey("ClientId")]
        public Client? Client { get; set; }

        public int EngineerId { get; set; }
        [ForeignKey("EngineerId")]
        public Engineer? Engineer { get; set; }

        public DateTime ContractDate { get; set; } = DateTime.Today;
        public string? ContractNumber { get; set; }

        // تاريخ انتهاء العقد
        public DateTime? EndDate { get; set; }

        // بيانات المكتب الهندسي
        public string? OfficeAddress { get; set; }
        public string? TaxCardNumber { get; set; }

        // الإجماليات
        public decimal TotalCost { get; set; }
        public decimal TotalFees { get; set; }
        public decimal GrandTotal { get; set; }

        // ملاحظات
        public string? Notes { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime LastModifiedDate { get; set; } = DateTime.Now;

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();

        // العلاقات
        public virtual LandLicenseContract? LandLicenseContract { get; set; }
        public virtual SupervisionContract? SupervisionContract { get; set; }
    }

    // بند الإشراف
    public class SupervisionItem
    {
        [Key]
        public int ID { get; set; }

        [Required]
        public int SupervisionContractId { get; set; }
        [ForeignKey("SupervisionContractId")]
        public SupervisionContract? SupervisionContract { get; set; }

        [Required]
        [MaxLength(200)]
        public string ItemName { get; set; } = string.Empty;

        // التكلفة المتوقعة للبند (من حسابات العميل)
        public decimal ExpectedCost { get; set; }

        // نوع حساب الاتعاب
        [Required]
        public SupervisionFeeType FeeType { get; set; }

        // مبلغ الاتعاب الثابت (إذا كان من النوع الثابت)
        public decimal FixedFeeAmount { get; set; }

        // نسبة الاتعاب (إذا كان من النوع المئوي). نقطة
        // Claude 9: decimal مضبوط لا double (SQLite ‏TEXT
        // كامل الدقة، PostgreSQL ‏numeric(18,6)).
        public decimal FeePercentage { get; set; }

        // الاتعاب المحسوبة
        public decimal CalculatedFee { get; set; }

        // الترتيب
        public int Order { get; set; }
    }
}
