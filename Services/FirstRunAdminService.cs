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
    /// لا يعمل إلا على قاعدة بلا أي مستخدمين، فلا يمكن استخدامه
    /// لاستبدال حساب قائم أو تجاوز كلمة مروره.
    /// </summary>
    public static class FirstRunAdminService
    {
        public static FirstRunAdminResult ApplyFirstRunAdmin(
            AppDbContext context, string? username, string? passwordHash)
        {
            var name = username?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length < 3 || name.Length > 50
                || name.Any(char.IsWhiteSpace))
            {
                return FirstRunAdminResult.InvalidUsername;
            }

            if (string.IsNullOrEmpty(passwordHash)
                || DefaultAccountGuard.IsKnownDefaultHash(passwordHash))
            {
                return FirstRunAdminResult.InvalidPasswordHash;
            }

            if (context.Users.Any())
                return FirstRunAdminResult.AlreadyHasUsers;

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
