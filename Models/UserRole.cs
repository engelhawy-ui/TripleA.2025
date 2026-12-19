using System.ComponentModel.DataAnnotations;

namespace SimpleAccountingAppNew.Models
{
    // أسماء العرض العربية هي ما يراه المستخدم في إدارة
    // المستخدمين (جدولًا وقائمة) عبر EnumDisplayConverter،
    // مطابقة PermissionService.RoleDisplayName حرفيًا؛ القيم
    // الإنجليزية أسماء برمجية داخلية لا تُعرض خامًا أبدًا.
    public enum UserRole
    {
        [Display(Name = "المسؤول")]
        Admin,

        [Display(Name = "المدير")]
        Manager,

        [Display(Name = "المحاسب")]
        Accountant,

        [Display(Name = "الموظف")]
        Employee,

        [Display(Name = "المشاهد")]
        Viewer
    }
}
