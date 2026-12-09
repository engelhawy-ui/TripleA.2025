// SupplierOrContractor.cs
using System;
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew
{
    public class SupplierOrContractor
    {
        [Key]
        public int ID { get; set; }

        [Required(ErrorMessage = "الاسم مطلوب")]
        [StringLength(255, MinimumLength = 3, ErrorMessage = "الاسم يجب أن يكون بين 3 و 255 حرف")]
        public string Name { get; set; } = string.Empty; // اسم المورد/المقاول/الصنايعي

        [Required(ErrorMessage = "الفئة مطلوبة")]
        [StringLength(50, MinimumLength = 2, ErrorMessage = "الفئة يجب أن تكون بين 2 و 50 حرف")]
        public string Type { get; set; } = string.Empty; // الفئة (مثال: مورد، مقاول، صنايعي)

        [Phone(ErrorMessage = "رقم الهاتف غير صحيح")]
        [StringLength(20, ErrorMessage = "رقم الهاتف يجب أن لا يتجاوز 20 حرف")]
        public string? PhoneNumber { get; set; } // رقم الهاتف

        [StringLength(500, ErrorMessage = "العنوان يجب أن لا يتجاوز 500 حرف")]
        public string? Address { get; set; } // العنوان

        [EmailAddress(ErrorMessage = "البريد الإلكتروني غير صحيح")]
        [StringLength(255, ErrorMessage = "البريد الإلكتروني يجب أن لا يتجاوز 255 حرف")]
        public string? Email { get; set; } // البريد الإلكتروني

        [StringLength(50, ErrorMessage = "الرقم الضريبي يجب أن لا يتجاوز 50 حرف")]
        public string? TaxNumber { get; set; } // الرقم الضريبي

        [StringLength(500, ErrorMessage = "تفاصيل الحساب البنكي يجب أن لا تتجاوز 500 حرف")]
        public string? BankDetails { get; set; } // تفاصيل الحساب البنكي (اختياري)

        [StringLength(1000, ErrorMessage = "الملاحظات يجب أن لا تتجاوز 1000 حرف")]
        public string? Notes { get; set; } // ملاحظات إضافية

        public DateTime CreatedDate { get; set; } = DateTime.Now; // تاريخ إنشاء السجل
        public DateTime LastModifiedDate { get; set; } = DateTime.Now; // تاريخ آخر تعديل
    }
}
