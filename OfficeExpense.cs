using System;
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew
{
    public class OfficeExpense
    {
        [Key] // هذا يجعل ID مفتاحًا أساسيًا في قاعدة البيانات
        public int ID { get; set; }

        [Required] // هذا يجعل الحقل إلزاميًا
        public string Description { get; set; } = string.Empty; // وصف المصروف (مثال: راتب، إيجار، فاتورة كهرباء)

        [Required]
        public decimal Amount { get; set; } // مبلغ المصروف

        [Required]
        public DateTime Date { get; set; } = DateTime.Today; // تاريخ المصروف، قيمة افتراضية هي تاريخ اليوم

        public string? Notes { get; set; } // ملاحظات إضافية (يمكن أن تكون فارغة)

        [Required]
        public string Category { get; set; } = string.Empty; // الفئة (مثال: رواتب، إيجار، فواتير، لوازم مكتبية، أخرى)

        [Required]
        public string PaymentMethod { get; set; } = string.Empty; // طريقة الدفع (مثال: كاش، فيزا، محفظة، عهدة)

        public string? Receiver { get; set; } // **الخاصية الجديدة للمستلم**

        [Required]
        public string ExpenseType { get; set; } = "مكتب"; // نوع المصروف (مكتب، شخصي) - قيمة افتراضية مكتب

        // حقول المزامنة (فنية فقط - لا تؤثر على التواريخ التجارية)
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}
