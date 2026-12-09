using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public static class DatabaseSeeder
    {
        public static void SeedDefaultUsers(AppDbContext context)
        {
            try
            {
                // fix6 (🔴-1): المستخدمون الافتراضيون يُزرعون عبر HasData في الترحيلات (AppDbContext.cs)
                // DatabaseSeeder لم يعد يُنشئهم لتجنب الازدواجية والهاشات غير المتطابقة.
                // الهاشات الصحيحة موجودة في:
                // - AppDbContext.cs HasData
                // - Migrations/20250813085150_InitialCreate.cs
                // - Migrations/AppDbContextModelSnapshot.cs
                //
                // RepairIdentitySeededUsers محفوظ للترقية فقط (إصلاح قواعد بيانات قديمة بها هاشات Identity).

                // fix6 (🔴-1): إصلاح الحسابات المزروعة بالترحيلات بهاشات Identity
                // لا يقبلها المدقق (انظر RepairIdentitySeededUsers).
                RepairIdentitySeededUsers(context);

                // تم إزالة زرع العملاء والمهندسين الوهميين لأنهم:
                // - يعودون بعد مسح الجداول
                // - يتسربون إلى السحابة بالمزامنة
                // - يجب إزالتهم فقط، لا إضافتهم

                context.SaveChanges();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"خطأ في إنشاء البيانات الافتراضية: {ex.Message}");
            }
        }
        // fix6 (🔴-1): الهاشات الموثقة للحسابات المزروعة بالترحيلات.
        // تُستخدم عند إصلاح قواعد بيانات قديمة بها هاشات Identity.
        public static readonly string DefaultAccountantHash = "v2:600000:PSXfGm5bJtbCO0sbAAZm6g==:btIWwdXgAzZnooU3bJp67/Y+9Xk5vpGoqYpdeTzFHA0=";
        public static readonly string DefaultViewerHash = "v2:600000:6LpI3RntUf1zgLU+92o9mA==:1UVSqjJtlzWJItGUqIUi3RlcOJXh+z7/zGNwk9+c9fE=";

        private static readonly (string Username, string PasswordHash)[] IdentitySeedDefaults =
        {
            ("admin", "v2:600000:xuD04OsD5xLZr89CNAp4Uw==:3D8K+RLAODa4u669iY6YOd47vxhGX0AI+PXvQlhh4Vg="),
            ("accountant", "v2:600000:PSXfGm5bJtbCO0sbAAZm6g==:btIWwdXgAzZnooU3bJp67/Y+9Xk5vpGoqYpdeTzFHA0="),
            ("viewer", "v2:600000:6LpI3RntUf1zgLU+92o9mA==:1UVSqjJtlzWJItGUqIUi3RlcOJXh+z7/zGNwk9+c9fE="),
        };

        // بادئة هاشات ASP.NET Core Identity v3 — صيغة لا يقبلها المدقق المخصص أبداً.
        private const string IdentityV3HeaderPrefix = "AQAAAAEAACcQAAAAE";

        /// <summary>
        /// أي حساب من الثلاثة ما زال بهاش Identity (قاعدة أُنشئت بالترحيلات القديمة)
        /// يُعاد تعيينه للهاش الموثق بصيغة v2، ويُفرض تغييره
        /// عند أول دخول. لا يمس أي هاش بصيغة v2 أو بالتنسيق القديم.
        /// </summary>
        private static void RepairIdentitySeededUsers(AppDbContext context)
        {
            bool changed = false;
            foreach (var (username, passwordHash) in IdentitySeedDefaults)
            {
                var user = context.Users.FirstOrDefault(u => u.Username == username);
                if (user == null || string.IsNullOrEmpty(user.PasswordHash)) continue;
                if (!user.PasswordHash.StartsWith(IdentityV3HeaderPrefix, StringComparison.Ordinal)) continue;
                user.PasswordHash = passwordHash;
                changed = true;
            }
            if (changed)
            {
                context.SaveChanges();
            }
        }

    }
}
