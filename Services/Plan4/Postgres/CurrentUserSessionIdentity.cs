using System;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// جسر جلسة سطح المكتب إلى سياق RLS (نقطة 5): يقرأ
    /// المستخدم المسجل الحالي لحظة فتح كل اتصال PostgreSQL
    /// فيمرّر هويته للمعترض، فتُضبط app.user_id/app.user_role/
    /// app.association_id وtriplea.actor/device_id من جلسة
    /// البرنامج الفعلية لا من قيمة ثابتة وقت إنشاء السياق.
    /// تسجيل الخروج يعيد الهوية فارغة في الاتصال التالي،
    /// فلا يرث اتصال مجمّع هوية مستخدم سابق.
    ///
    /// قبل تسجيل الدخول (بدء/ترحيل/بذر/بحث حساب الدخول)
    /// لا هوية: هذا آمن اليوم لأن سكربت RLS لم يُطبّق على
    /// أي سيرفر، وset_config بقيم فارغة لا يغيّر سلوكًا.
    /// تطبيق RLS قبل حلّ مسار ما قبل الدخول (دالة مصادقة
    /// SECURITY DEFINER أو ما يعادلها، وترحيل/بذر بحساب
    /// migrator) يغلق الدخول نفسه بصفر صفوف — ترتيب التطبيق
    /// الآمن وبواباته في
    /// docs/CLAUDE-FIX-5-SERVER-SECURITY.md، ولا يُقدَّم
    /// سكربت RLS على هذا التوصيل أبدًا.
    ///
    /// حدّ صريح: القيم إعلان من جهاز عميل PostgreSQL
    /// مباشر؛ الإغلاق الجذري وسيط API وحده عميل القاعدة
    /// يضبطها من رمز مصادقة (الوثيقة نفسها).
    /// </summary>
    public static class CurrentUserSessionIdentity
    {
        /// <summary>
        /// هوية الجلسة الحالية أو null (لا هوية). لا يرمي
        /// أبدًا: مزوّد هوية يرمي داخل فتح الاتصال يغلق
        /// البرنامج كله، بينما null تفشل مغلقة بعد RLS
        /// وبلا أثر قبلها. معرّف الجهاز هو معرّف تدقيق
        /// الجهاز الثابت نفسه (DeviceAuditIdentity) حتى
        /// يطابق سياق القاعدة سجل تدقيق الجهاز.
        /// </summary>
        public static PostgresSessionIdentity? Current()
        {
            try
            {
                var user = CurrentUser.LoggedInUser;
                if (user == null)
                    return null;
                return PostgresSessionIdentityFactory.FromAppUser(
                    user.Id,
                    user.Role,
                    user.OwnersAssociationId,
                    user.IsActive,
                    SafeDeviceId());
            }
            catch (Exception)
            {
                // فشل قراءة الجلسة/الجهاز: لا هوية (فشل مغلق
                // بعد RLS) بدل انهيار كل فتح اتصال.
                return null;
            }
        }

        private static string? SafeDeviceId()
        {
            try
            {
                return DeviceAuditIdentity.DeviceId;
            }
            catch (Exception)
            {
                // المصنع يستبدل الفراغ باسم الجهاز؛ معرّف
                // جهاز وحده لا يمنع هوية مستخدم صالحة.
                return null;
            }
        }
    }
}
