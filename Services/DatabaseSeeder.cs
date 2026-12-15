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
                // فشل تدقيق الحسابات الافتراضية يوقف بدء التشغيل
                // صراحة (App يلتقطه في بوابة تهيئة القاعدة): المتابعة
                // الصامتة كانت تترك حسابات بكلمات مرور معروفة مفعَّلة
                // جلسة كاملة بلا أي تنبيه.
                throw new InvalidOperationException(
                    "فشل تدقيق الحسابات الافتراضية وتوقف بدء التشغيل حتى لا تبقى " +
                    "حسابات بكلمات مرور معروفة مفعَّلة دون فحص:\n" + ex.Message, ex);
            }
        }
    }
}
