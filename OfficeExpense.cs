using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew
{
    public class OfficeExpense : IReversibleFinancialEntry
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

        /// <summary>
        /// النوع كما يُعرض ويُصنَّف: «مكتب»/«شخصي» كما هما،
        /// وأي قيمة أخرى (فارغة أو قديمة غير مدرجة) «غير محدد
        /// النوع» مع إبقاء قيمتها الأصلية ظاهرة إن وُجدت — لا
        /// تُبتلع في مكتب/شخصي ولا تُغيَّر في البيانات.
        /// </summary>
        [NotMapped]
        public string DisplayExpenseType => ClassifyExpenseType(ExpenseType);

        /// <summary>تصنيف نوع مصروف للعرض بلا مساس بالقيمة المخزّنة.</summary>
        public static string ClassifyExpenseType(string? expenseType)
        {
            var trimmed = expenseType?.Trim();
            return trimmed switch
            {
                "مكتب" => "مكتب",
                "شخصي" => "شخصي",
                null or "" => "غير محدد النوع",
                _ => $"غير محدد النوع ({trimmed})"
            };
        }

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
