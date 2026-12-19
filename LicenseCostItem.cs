// LicenseCostItem.cs
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew
{
    public class LicenseCostItem
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(255)]
        public string ItemName { get; set; } = string.Empty; // البيان (مثال: طول السور، مسطح البدروم)

        [Required]
        public decimal UnitPrice { get; set; } // التكلفة / سعر الوحدة (مثال: سعر المتر، تكلفة ثابتة)

        // تسعير مرن: كل صف سعر بند في مدينة ونشاط محددين،
        // يسري من تاريخه حتى يأتي صف أحدث لنفس التركيبة.
        public int? LicenseCityId { get; set; }
        public LicenseCity? LicenseCity { get; set; }
        public int? LicenseActivityId { get; set; }
        public LicenseActivity? LicenseActivity { get; set; }
        // العمودان في قاعدة البيانات الحية قابلان لـNULL (أُضيفا
        // لاحقًا بلا قيد NOT NULL فعلي)، وتوجد صفوف قديمة/خارجية
        // قيمتاهما NULL مع مدينة/نشاط NULL. إعلانهما غير قابلين
        // لـNULL هنا جعل EF يقرأ EffectiveFrom (العمود رقم 1 في
        // استعلام التحميل) بـGetString دون فحص IsDBNull فينهار
        // فتح «إدارة العملاء» بـInvalidOperationException:
        // The data is NULL at ordinal 1 (v02.18.16). لذلك النوعان
        // قابلان لـNULL كما في القاعدة، وNULL تعني الافتراضي الذي
        // قصدته هجرة التسعير المرن: سارٍ من 2024-01-01 وفعّال،
        // عبر الخاصيتين المحسوبتين أدناه — بلا تعديل بيانات أحد.
        public DateTime? EffectiveFrom { get; set; } = DefaultEffectiveFrom;
        public bool? IsActive { get; set; } = true;

        public static readonly DateTime DefaultEffectiveFrom =
            new DateTime(2024, 1, 1);

        /// <summary>تاريخ السريان الفعلي: NULL = الافتراضي 2024-01-01.</summary>
        [NotMapped]
        public DateTime EffectiveFromOrDefault =>
            EffectiveFrom ?? DefaultEffectiveFrom;

        /// <summary>حالة التفعيل الفعلية: NULL = فعّال كافتراضي الهجرة.</summary>
        [NotMapped]
        public bool IsActiveOrDefault => IsActive ?? true;

        public DateTime LastUpdated { get; set; } = DateTime.Now; // تاريخ آخر تحديث
    }
}
