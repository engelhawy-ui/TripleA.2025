// LicenseCostItem.cs
using System;
using System.ComponentModel.DataAnnotations;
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
        public DateTime EffectiveFrom { get; set; } = new DateTime(2024, 1, 1);
        public bool IsActive { get; set; } = true;

        public DateTime LastUpdated { get; set; } = DateTime.Now; // تاريخ آخر تحديث
    }
}
