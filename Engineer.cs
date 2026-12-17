// Engineer.cs
using System;
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew
{
    public class Engineer
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(255)]
        public string Name { get; set; } = string.Empty; // اسم المهندس

        [MaxLength(255)]
        public string EngineeringRegistry { get; set; } = string.Empty; // السجل الهندسي

        [MaxLength(255)]
        public string SyndicateRegistration { get; set; } = string.Empty; // القيد النقابي

        [MaxLength(100)]
        public string? ConsultantNumber { get; set; } // رقم الاستشاري (لاستشاري التربة وغيره)

        [MaxLength(500)]
        public string? StampImagePath { get; set; } // مسار صورة الختم (يمكن أن يكون فارغاً)

        [MaxLength(500)]
        public string? SignatureImagePath { get; set; } // مسار صورة التوقيع (يمكن أن يكون فارغاً)

        [MaxLength(20)]
        public string? IDCardNumber { get; set; } // رقم البطاقة

        [MaxLength(500)]
        public string? Address { get; set; } // العنوان

        [MaxLength(255)]
        public string? CityAndGovernorate { get; set; } // المدينة والمحافظة

        public string? PhoneNumber { get; set; } // رقم الهاتف

        [MaxLength(255)]
        [EmailAddress]
        public string? Email { get; set; } // البريد الإلكتروني (أُضيف 2026-12-10)

        [MaxLength(20)]
        public string? TaxCardNumber { get; set; } // **الجديد: رقم البطاقة الضريبية للمهندس**

        [MaxLength(500)]
        public string? OfficeAddress { get; set; } // عنوان المكتب الهندسي
    }
}
