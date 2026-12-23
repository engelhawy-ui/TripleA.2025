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

        // ربط صريح بعقد ترخيص (بند 18): وارد عميل حُصّل من أتعاب
        // عقد ترخيص بعينه، باقتراح عند الإدخال وتأكيد المستخدم فقط
        // — لا يُستنتج من اسم البند أو المبلغ. رقم ربط فقط بلا
        // مفتاح أجنبي (كنموذج ربط المهام) فحذف العقد لا يحذف
        // الحركة ولا يُمنع بسببها، وnull = غير مرتبط كما كان.
        public int? ProfessionalLicenseContractId { get; set; }

        // --- التغييرات الجديدة هنا ---
        public int? PurchaseInvoiceId { get; set; }
        [ForeignKey("PurchaseInvoiceId")]
        public PurchaseInvoice? PurchaseInvoice { get; set; }

        // مرآة أتعاب مصروف موقع (إصلاح اختبار قطعة 278): رقم ربط
        // فقط بلا مفتاح أجنبي كنموذج عقد الترخيص أعلاه، حتى لا
        // يمنع حذف المصروف ولا يُحذف تبعًا له؛ الخدمة تحذف
        // المرآة بنفسها قبل حذف المصروف، ودمج المزامنة يعيد
        // ترقيمه عبر SoftLinks. null = ليست مرآة مصروف موقع.
        public int? SiteProjectExpenseId { get; set; }

        // مرآة تسوية تقريب أتعاب عقد إشراف: رقم ربط فقط بلا
        // مفتاح أجنبي، وnull = ليست مرآة تسوية تقريب.
        public int? SupervisionContractId { get; set; }

        // مرآة أتعاب أمر تغيير معتمد (بند 7): رقم ربط فقط بلا
        // مفتاح أجنبي كنموذج مرآة مصروف الموقع، يصلحه دمج
        // المزامنة عبر SoftLinks. null = ليست مرآة أمر تغيير.
        public int? ChangeOrderId { get; set; }

        // حالة الدفع: Paid, Unpaid
        public string? PaymentStatus { get; set; }

        // حالة الأرشفة: true إذا كانت معملة مؤرشفة
        public bool IsArchived { get; set; } = false;

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}