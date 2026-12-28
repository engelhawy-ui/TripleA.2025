using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Contracts;

namespace SimpleAccountingAppNew.Services.Composition
{
    /// <summary>
    /// محوّل منفذ التسجيل فوق سجل البرنامج المدوّر الواحد:
    /// نفس وجهة وتنسيق واجهات RotatingLogService الثابتة
    /// حرفيًا، بلا ملف ثانٍ وبلا إدخال/إخراج عند البناء
    /// (المسار يُحسم عند أول كتابة كما هو قائم).
    /// </summary>
    public sealed class RotatingAppLogger : IAppLogger
    {
        public void Info(string source, string message)
            => RotatingLogService.WriteInfo(source, message);

        public void Warning(string source, string message)
            => RotatingLogService.WriteWarning(source, message);

        public void Error(string source, string message,
            Exception? exception = null)
            => RotatingLogService.WriteError(source, message, exception);
    }

    /// <summary>
    /// محوّل عقد الصلاحية فوق المصفوفة الواحدة القائمة
    /// وجلسة سطح المكتب: قراءة فقط، بلا حوارات عرض وبلا
    /// مصفوفة ثانية. فصل المصفوفة النقية عن الجلسة والعرض
    /// خطوة ما قبل مضيف الويب الموثقة، لا هذه الموجة.
    /// </summary>
    public sealed class PermissionChecker : IPermissionChecker
    {
        public bool Can(UserRole? role, AppPermission permission)
            => PermissionService.Can(role, permission);

        public UserRole? CurrentRole => PermissionService.CurrentRole;

        public bool CanCurrentUser(AppPermission permission)
            => PermissionService.CanCurrentUser(permission);

        public bool IsDeniedForLoggedInUser(AppPermission permission)
            => PermissionService.IsDeniedForLoggedInUser(permission);
    }
}
