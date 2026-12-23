using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>اتجاه بند توقع نقدي.</summary>
    public enum CashFlowDirection
    {
        Inflow = 0,
        Outflow = 1
    }

    /// <summary>
    /// درجة يقين بند التوقع. الافتراضي عند توليد مرشح «متوقع»
    /// لا «مؤكد»: مستحق ثابت محاسبيًا بلا اتفاق دفع ليس مؤكدًا.
    /// </summary>
    public enum CashFlowCertainty
    {
        Confirmed = 0,
        Expected = 1,
        Possible = 2
    }

    /// <summary>
    /// بند طبقة تخطيط التدفق النقدي 30/60/90 (بند 9): تاريخ
    /// متوقع ويقين واستبعاد لبند مرشح من مصدر قائم، أو بند
    /// يدوي لا مصدر له (إيجار، راتب بتاريخ صرف يحدده المستخدم).
    ///
    /// لا يمس أي حساب قائم: لا قيود ولا دفعات ولا أرصدة —
    /// قراءة وتخطيط فقط. مبلغ البند المرشح لقطة وقت الضبط
    /// ويُقرأ حيًا من مصدره عند التوليد حيث أمكن؛ اليدوي ثابت
    /// حتى يعدّله المستخدم. تاريخ مقترح من البرنامج يُعلَّم
    /// <see cref="IsSuggestedDate"/> ويُعرض «مقترح غير مثبت»
    /// حتى يؤكده المستخدم — لا تاريخ مخترع يبدو مثبتًا
    /// (شرط سند 2070).
    ///
    /// يسافر بالدمج الثلاثي: البند غير اليدوي مفتاحه حتمي من
    /// نوع مصدره ومفتاحه فالجهازان يصنعان الصف نفسه والخلاف
    /// تعارض تاريخ/يقين لا رفض مزامنة (سند 2110)، وحارس مخطط
    /// المزامنة يمنع جهازًا أقدم من محو صفوفه.
    /// </summary>
    [Table("CashFlowPlanItems")]
    public class CashFlowPlanItem
    {
        [Key]
        [MaxLength(36)]
        public string Id { get; set; } = Guid.NewGuid().ToString();

        /// <summary>نوع المصدر: Manual/ClientReceivable/SupplierDue/...</summary>
        [Required]
        [MaxLength(50)]
        public string SourceKind { get; set; } = "Manual";

        /// <summary>معرف المصدر (عميل/مورد...) كنص، فارغ لليدوي.</summary>
        [MaxLength(100)]
        public string? SourceKey { get; set; }

        [Required]
        [MaxLength(300)]
        public string Title { get; set; } = string.Empty;

        public CashFlowDirection Direction { get; set; }

        /// <summary>المبلغ موجبًا دائمًا؛ الاتجاه في Direction.</summary>
        public decimal Amount { get; set; }

        /// <summary>التاريخ المتوقع؛ فارغ = غير مؤرخ يظهر بسطر مستقل.</summary>
        public DateTime? ExpectedDate { get; set; }

        /// <summary>التاريخ مقترح من البرنامج ولم يؤكده المستخدم بعد.</summary>
        public bool IsSuggestedDate { get; set; }

        /// <summary>أساس اقتراح التاريخ ظاهرًا للمستخدم.</summary>
        [MaxLength(300)]
        public string? SuggestionBasis { get; set; }

        public CashFlowCertainty Certainty { get; set; }
            = CashFlowCertainty.Expected;

        /// <summary>مستبعد من التوقع بسبب ظاهر، دون حذف مصدره.</summary>
        public bool IsExcluded { get; set; }

        [MaxLength(500)]
        public string? ExcludeReason { get; set; }

        /// <summary>تكرار كل N شهر للبنود اليدوية الدورية؛ فارغ = مرة واحدة.</summary>
        public int? RecurrenceMonths { get; set; }

        [MaxLength(100)]
        public string? CreatedByUsername { get; set; }

        /// <summary>
        /// تأكيد صريح من المستخدم للتاريخ المقترح كما هو،
        /// لا يُحفظ: بدونه لا تسقط علامة «مقترح» عند أي حفظ
        /// لم يغيّر التاريخ (ملحوظة سند 2111).
        /// </summary>
        [NotMapped]
        public bool ConfirmSuggestedDate { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
