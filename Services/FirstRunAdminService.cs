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
    /// استخدامه لاستبدال حساب قائم أو تجاوز كلمة مروره. قاعدة جديدة
    /// بعد الترحيلات تبدأ بلا مستخدمين أصلًا (أُزيل زرع InitialCreate
    /// وحُيّدت سلسلة ترحيلات إعادة تعيين كلمات المرور، 2026-12-26)،
    /// فلا اعتماد على كلمة مرور ثابتة في أي ترحيل. يبقى تدقيق
    /// الحسابات الافتراضية هنا قبل فحص الفراغ لقواعد قديمة طبّقت
    /// السلسلة تاريخيًا وما زالت حساباتها كلها افتراضية معروفة:
    /// تُحذف (قاعدة DefaultAccountGuard نفسها التي يطبقها بدء
    /// التشغيل) ويُنشأ المدير المختار، وإن وُجد أي حساب حقيقي
    /// رُفض الإنشاء.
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
