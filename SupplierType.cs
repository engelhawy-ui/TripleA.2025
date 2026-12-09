// SupplierType.cs
using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew
{
    // تعريف أنواع الموردين/المقاولين/الصنايعية
    public enum SupplierType
    {
        [Display(Name = "مورد")]
        Supplier,   // مورد (يورد خامات أو بضائع)

        [Display(Name = "مقاول")]
        Contractor, // مقاول (يقوم بأعمال مقاولات)

        [Display(Name = "عامل")]
        Craftsman   // صنايعي (يقدم خدمات يدوية أو فنية)
    }
}
