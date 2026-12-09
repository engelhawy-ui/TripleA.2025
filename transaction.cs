// Transaction.cs
using SimpleAccountingAppNew.Models;
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew
{
    public class Transaction
    {
        [Key]
        public int ID { get; set; }

        [Required]
        [MaxLength(50)]
        public string PaymentCode { get; set; } = string.Empty;

        public string Item { get; set; } = string.Empty;

        [Required]
        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        [Required]
        public DateTime Date { get; set; }

        public string? Notes { get; set; }

        // تم تغيير النوع ليصبح TransactionType
        [Required]
        public TransactionType Type { get; set; }

        public string FromAccount { get; set; } = string.Empty;
        public string ToAccount { get; set; } = string.Empty;
        public string Operation { get; set; } = string.Empty;

        public int? EmployeeId { get; set; }
        [ForeignKey("EmployeeId")]
        public Employee? Employee { get; set; }

        public int? ClientId { get; set; }
        [ForeignKey("ClientId")]
        public Client? Client { get; set; }

        // --- التغييرات الجديدة هنا ---
        public int? PurchaseInvoiceId { get; set; }
        [ForeignKey("PurchaseInvoiceId")]
        public PurchaseInvoice? PurchaseInvoice { get; set; }

        // حالة الدفع: Paid, Unpaid
        public string? PaymentStatus { get; set; }

        // حالة الأرشفة: true إذا كانت معملة مؤرشفة
        public bool IsArchived { get; set; } = false;

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}