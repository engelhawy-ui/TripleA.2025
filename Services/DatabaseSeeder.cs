using System;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// لم يعد هذا الصنف يزرع أي حسابات: قاعدة جديدة تبدأ بلا مستخدمين،
    /// وحساب المدير الأول يُنشأ من شاشة أول تشغيل بالاسم وكلمة المرور
    /// اللذين يختارهما صاحب البرنامج. الاسم محفوظ لتوافق المستدعين
    /// القائمين، والعمل الفعلي هو تدقيق الحسابات الافتراضية القديمة
    /// وإبطالها بأمان (انظر DefaultAccountGuard).
    /// </summary>
    public static class DatabaseSeeder
    {
        public static DefaultAccountAuditResult SeedDefaultUsers(AppDbContext context)
        {
            try
            {
                return DefaultAccountGuard.AuditAndSecure(context);
            }
            catch (Exception ex)
            {
                // فشل التدقيق لا يجب أن يمنع بدء التشغيل، لكنه يُسجَّل
                // ويُعاد في التشغيل التالي.
                Console.WriteLine($"Default account audit failed: {ex.Message}");
                return new DefaultAccountAuditResult();
            }
        }
    }
}
