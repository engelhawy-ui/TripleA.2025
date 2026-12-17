using System;
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew.Models
{
    /// <summary>مدينة تسعير تراخيص مرنة يديرها المستخدم من الإعدادات.</summary>
    public class LicenseCity
    {
        [Key] public int Id { get; set; }
        [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public DateTime LastUpdated { get; set; } = DateTime.Now;
    }

    /// <summary>نشاط مبنى مرن (سكني/صناعي/تجاري...) يديره المستخدم.</summary>
    public class LicenseActivity
    {
        [Key] public int Id { get; set; }
        [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public DateTime LastUpdated { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// لقطة حساب تكلفة ترخيص لحظة إخراج القالب: أسماء المدينة
    /// والنشاط والنموذج والبنود وأسعارها وإجماليها كما استُخدمت
    /// فعلًا، فلا يغيّر تعديل الأسعار لاحقًا حسابًا قديمًا.
    /// </summary>
    public class LicenseCostCalculationSnapshot
    {
        [Key] public int Id { get; set; }
        public int? ClientId { get; set; }
        [MaxLength(50)] public string ClientCode { get; set; } = string.Empty;
        [MaxLength(150)] public string OwnerName { get; set; } = string.Empty;
        [MaxLength(100)] public string CityName { get; set; } = string.Empty;
        [MaxLength(100)] public string ActivityName { get; set; } = string.Empty;
        [MaxLength(50)] public string ModelName { get; set; } = string.Empty;
        public decimal TotalCost { get; set; }
        /// <summary>بنود الحساب JSON: الاسم والكمية وسعر الوحدة والإجمالي.</summary>
        public string LinesJson { get; set; } = "[]";
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncId { get; set; } = Guid.NewGuid().ToString();
    }
}
