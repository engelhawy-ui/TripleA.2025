using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public class SupplierPayment : IReversibleFinancialEntry
    {
        [Key]
        public int ID { get; set; }

        [Required]
        public int SupplierOrContractorId { get; set; }
        [ForeignKey("SupplierOrContractorId")]
        public SupplierOrContractor? SupplierOrContractor { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        [Required]
        public DateTime PaymentDate { get; set; } = DateTime.Today;

        [Required]
        [MaxLength(50)]
        public string PaymentMethod { get; set; } = string.Empty;

        public int? PurchaseInvoiceId { get; set; }
        [ForeignKey("PurchaseInvoiceId")]
        public PurchaseInvoice? PurchaseInvoice { get; set; }

        public string? Notes { get; set; }

        public int? CustomerId { get; set; }
        [ForeignKey("CustomerId")]
        public Client? Client { get; set; }

        public int? EmployeeId { get; set; }
        [ForeignKey("EmployeeId")]
        public Employee? Employee { get; set; }

        [Required]
        [MaxLength(50)]
        public string TransactionNumber { get; set; } = string.Empty;

        // Contract-related fields
        public int? ContractId { get; set; }
        [ForeignKey("ContractId")]
        public NewContract? Contract { get; set; }

        public int? SupervisionItemId { get; set; }
        [ForeignKey("SupervisionItemId")]
        public SupervisionItem? SupervisionItem { get; set; }

        // نقطة Claude 9: decimal مضبوط لا double
        // (SQLite ‏TEXT، PostgreSQL ‏numeric(18,6)).
        public decimal OfficeFeePercentage { get; set; }
        public decimal OfficeFeeAmount { get; set; }
        public bool DeductedFromClient { get; set; } = false;

        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime LastModifiedDate { get; set; } = DateTime.Now;

        // نقطة Claude 4 (مرحلة أولى): توكن تزامن متفائل.
        // يزيد مركزيًا عند كل تعديل (RowVersionBump)، وشرطه
        // في WHERE يجعل آخر حفظ متزامن يُرفض بدل أن يمسح
        // حفظًا سابقًا صامتًا على قاعدة مشتركة. الصفوف
        // القائمة تبدأ 0 من الترحيل بلا إعادة كتابة.
        public long RowVersion { get; set; }


        // --- العكس بدل الحذف (نقطة Claude 2) ---
        // صف مقابل مرتبط بمبلغ سالب بتاريخ يوم العكس؛
        // انظر IReversibleFinancialEntry. فارغة = غير معكوسة.
        public int? ReversalOfId { get; set; }
        public int? ReversedById { get; set; }
        [MaxLength(1000)]
        public string? ReversalReason { get; set; }
        public DateTime? ReversedAtUtc { get; set; }
        [MaxLength(200)]
        public string? ReversedByUsername { get; set; }

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}