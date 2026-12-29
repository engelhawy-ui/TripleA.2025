using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    public class ContractPayment
    {
        [Key]
        public int ID { get; set; }

        // العقد المرتبط بالمدفوع
        [Required]
        public int ContractId { get; set; }
        [ForeignKey("ContractId")]
        public NewContract? Contract { get; set; }

        // العميل
        public int ClientId { get; set; }
        [ForeignKey("ClientId")]
        public Client? Client { get; set; }

        // تاريخ الدفعة
        public DateTime PaymentDate { get; set; } = DateTime.Today;

        // نوع الجهة المستلمة للدفع
        public PaymentRecipientType RecipientType { get; set; }

        // اسم الجهة المستلمة (الشونة، المقاول، إلخ)
        [MaxLength(200)]
        public string? RecipientName { get; set; }

        // المبلغ المدفوع للجهة
        [Required]
        public decimal AmountPaid { get; set; }

        // العملة
        [MaxLength(10)]
        public string? Currency { get; set; } = "ج.م";

        // البند الذي تنتمي إليه الدفعة (الخرسانات، المباني، إلخ)
        public int? SupervisionItemId { get; set; }
        [ForeignKey("SupervisionItemId")]
        public SupervisionItem? SupervisionItem { get; set; }

        // نسبة أتعاب المكتب لهذا البند. نقطة Claude 9:
        // decimal مضبوط (SQLite ‏TEXT كامل الدقة،
        // PostgreSQL ‏numeric(18,6) باتفاقية النسب) لا double.
        public decimal OfficeFeePercentage { get; set; }

        // مبلغ أتعاب المكتب المحسوب
        public decimal OfficeFeeAmount { get; set; }

        // حالة خصم المبلغ من حساب العميل
        public bool DeductedFromClient { get; set; } = false;

        // ملاحظات
        [MaxLength(500)]
        public string? Notes { get; set; }

        // المعاملة المرتبطة (إن وجدت)
        public int? TransactionId { get; set; }
        [ForeignKey("TransactionId")]
        public Transaction? Transaction { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime LastModifiedDate { get; set; } = DateTime.Now;

        // خطة 4 مهمة 46 مرحلة ثانية: توكن تزامن متفائل
        // (RowVersionBump مركزيًا؛ شرطه في WHERE يرفض
        // حفظًا متزامنًا فوق حفظ سابق بدل مسحه صامتًا).
        // الصفوف القائمة تبدأ 0 من الترحيل الإضافي.
        public long RowVersion { get; set; }
    }

    public enum PaymentRecipientType
    {
        Contractor = 1,      // مقاول
        ConcreteSupplier = 2, // شونة خرسانة
        SteelSupplier = 3,   // مورد حديد
        MaterialSupplier = 4, // مورد مواد أخرى
        Labor = 5,          // عمال
        Other = 6           // أخرى
    }
}
