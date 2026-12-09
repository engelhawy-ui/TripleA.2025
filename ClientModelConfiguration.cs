// ClientModelConfiguration.cs
using System;
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew
{
    public class ClientModelConfiguration
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(100)]
        public string ModelName { get; set; } = string.Empty; // اسم النموذج (مثال: نموذج أ، نموذج ب)

        // القيم الافتراضية للمساحات والأعداد
        public decimal DefaultGroundFloorArea { get; set; } // مساحة الدور الأرضي الافتراضية
        public decimal DefaultRepeatedFloorArea { get; set; } // مساحة الدور المتكرر الافتراضية
        public decimal DefaultMezzanineArea { get; set; } // مساحة الميزانين الافتراضية
        public decimal DefaultBasementArea { get; set; } // مساحة البدروم الافتراضية
        public decimal DefaultRoofRoomsArea { get; set; } // مساحة غرف السطح الافتراضية
        public decimal DefaultWaterTankArea { get; set; } // مساحة خزان المياه الافتراضية (إذا كانت تحسب بالمساحة)
        public decimal DefaultFenceLength { get; set; } // طول السور الافتراضي

        // **الجديد: خاصية لتحديد ما إذا كان يوجد دور ميزانين في هذا النموذج**
        public bool HasMezzanineFloor { get; set; }

        public DateTime LastUpdated { get; set; } = DateTime.Now; // تاريخ آخر تحديث
    }
}
