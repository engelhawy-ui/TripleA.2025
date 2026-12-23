using System;
using System.Linq;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public enum FirstRunAdminResult
    {
        Created,
        /// <summary>توجد حسابات بالفعل؛ لا يُنشأ مدير أول فوقها ولا تُستبدل كلمات مرورها.</summary>
        AlreadyHasUsers,
        InvalidUsername,
        InvalidPasswordHash,
    }

    /// <summary>
    /// إنشاء حساب المدير الأول من شاشة أول تشغيل بالاسم الذي كتبه صاحب
    /// البرنامج فعلاً (كان الاسم يُتجاهل سابقاً ويبقى الحساب المزروع).
    /// لا يعمل إلا على قاعدة بلا أي مستخدمين حقيقيين، فلا يمكن
    /// استخدامه لاستبدال حساب قائم أو تجاوز كلمة مروره. قاعدة طازجة
    /// بعد الترحيلات تحمل حسابات مزروعة بكلمات مرور افتراضية معروفة،
    /// فيُجرى تدقيق الحسابات الافتراضية هنا قبل فحص الفراغ: إن كانت
    /// كل الحسابات افتراضية معروفة حُذفت (قاعدة DefaultAccountGuard
    /// نفسها التي يطبقها بدء التشغيل) وأُنشئ المدير المختار، وإن وُجد
    /// أي حساب حقيقي رُفض الإنشاء. بدون هذا كان إنشاء المدير الأول
    /// يفشل على كل قاعدة طازجة ما لم يتذكر المستدعي التدقيق قبله —
    /// وهو ما حدث فعلاً في مسار ملف أول تشغيل المؤقت عند بدء التشغيل.
    /// </summary>
    public static class FirstRunAdminService
    {
        public static FirstRunAdminResult ApplyFirstRunAdmin(
            AppDbContext context, string? username, string? passwordHash)
        {
            string name = UsernameRules.Normalize(username);
            if (!UsernameRules.IsValidNew(name))
            {
                return FirstRunAdminResult.InvalidUsername;
            }

            if (string.IsNullOrEmpty(passwordHash)
                || DefaultAccountGuard.IsKnownDefaultHash(passwordHash))
            {
                return FirstRunAdminResult.InvalidPasswordHash;
            }

            // بعد التحقق من الاسم والهاش فقط، حتى لا يمسّ إدخال
            // مرفوض أي حساب: تدقيق الافتراضيين قبل فحص الفراغ.
            DefaultAccountGuard.AuditAndSecure(context);

            if (context.Users.Any())
                return FirstRunAdminResult.AlreadyHasUsers;

            using var systemScope = PermissionService.BeginSystemSaveScope(
                "إنشاء مدير أول تشغيل");
            context.Users.Add(new User
            {
                Username = name,
                PasswordHash = passwordHash,
                Role = UserRole.Admin,
                IsActive = true,
                MustChangePassword = false,
            });
            context.SaveChanges();
            return FirstRunAdminResult.Created;
        }
    }
}
