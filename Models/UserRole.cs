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
        Viewer,

        // خطة 4 مهمة 60: عضو مجلس اتحاد ملاك — قراءة قسم
        // اتحاده المرتبط وحده (User.OwnersAssociationId)،
        // بلا أي صلاحية مكتب عامة. قيمة مضافة آخرًا فلا
        // تنزاح قيم الأدوار القائمة المحفوظة.
        [Display(Name = "عضو مجلس اتحاد")]
        BoardMember
    }
}
