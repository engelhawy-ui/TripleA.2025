// LicenseCostItem.cs
using System;
using System.ComponentModel.DataAnnotations;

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

        public DateTime LastUpdated { get; set; } = DateTime.Now; // تاريخ آخر تحديث
    }
}
