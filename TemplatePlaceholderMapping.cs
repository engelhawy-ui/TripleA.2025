// TemplatePlaceholderMapping.cs
using System;
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// صف واحد في خريطة «عناصر القوالب» (v02.17.00): نص العنصر النائب
    /// كما يظهر في قالب Excel/Word (مثل [اسم المالك]) مقابل مفتاح حقل
    /// البرنامج الذي يحل محله عند التعبئة، أو قيمة ثابتة يكتبها
    /// المستخدم بنفسه حين يكون <see cref="FieldKey"/> هو مفتاح
    /// «نص ثابت» في الكتالوج. كتالوج الحقول ومنطق حساب قيمها في
    /// الكود بمفاتيح ثابتة (TemplatePlaceholderCatalog) — قاعدة
    /// البيانات تحفظ الربط فقط، فلا يمكن أن تحمل سرًا أو كودًا.
    /// </summary>
    public class TemplatePlaceholderMapping
    {
        [Key]
        public int Id { get; set; }

        /// <summary>نص العنصر كاملًا بقوسيه، مثل [اسم المالك]. فريد: كل نص يقابله صف واحد.</summary>
        [Required]
        [MaxLength(62)]
        public string PlaceholderText { get; set; } = string.Empty;

        /// <summary>مفتاح حقل الكتالوج الثابت (مثل client.ownerName) أو مفتاح النص الثابت.</summary>
        [Required]
        [MaxLength(80)]
        public string FieldKey { get; set; } = string.Empty;

        /// <summary>القيمة الحرفية عند اختيار «نص ثابت»؛ فارغة لغيره.</summary>
        [MaxLength(1000)]
        public string? ConstantValue { get; set; }

        /// <summary>المعطَّل لا يُستبدل عند التعبئة، وبقاؤه في القالب يوقف الإخراج كأي عنصر مجهول.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>صف افتراضي مزروع من البرنامج بصيغته الأصلية (للعرض واستعادة الافتراضية).</summary>
        public bool IsDefault { get; set; }

        public int SortOrder { get; set; }

        public DateTime LastUpdated { get; set; } = DateTime.Now;
    }
}

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// علامة حالة دائمة داخل قاعدة البيانات نفسها (مفتاح/قيمة):
    /// أولها علامة زرع «عناصر القوالب» حتى لا تُعاد زراعة
    /// الافتراضية بعد حذف المستخدم لها كلها قصدًا. تسافر مع
    /// ملف القاعدة في النسخ والمزامنة، وحذف صفوف العناصر لا
    /// يمسها.
    /// </summary>
    public class AppMetaEntry
    {
        [Key]
        [MaxLength(100)]
        public string Key { get; set; } = string.Empty;

        [MaxLength(500)]
        public string Value { get; set; } = string.Empty;

        public DateTime LastUpdated { get; set; } = DateTime.Now;
    }
}
