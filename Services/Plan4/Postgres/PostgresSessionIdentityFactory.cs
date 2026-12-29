using System;
using System.Threading;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.Plan4.Postgres
{
    /// <summary>
    /// بناء هوية جلسة RLS (نقطة 5) من بيانات مستخدم التطبيق
    /// المسجل، بقواعد فشل مغلق واحدة يستعملها مسار سطح
    /// المكتب (CurrentUserSessionIdentity) ووسيط API لاحقًا
    /// (من claims رمز المصادقة) حتى لا تنحرف القواعد بينهما.
    ///
    /// غياب الهوية أو فسادها يعيد null لا استثناء: المعترض
    /// يكتب قيمًا فارغة صراحة، فقبل تطبيق سكربت RLS على
    /// السيرفر لا ينغلق أي عمل قائم، وبعد تطبيقه ترى
    /// السياسات «لا هوية» فتعطي صفر صفوف (فشل مغلق) بدل
    /// انهيار فتح كل اتصال. الاستثناء هنا كان سيحوّل حسابًا
    /// واحدًا ناقص الربط إلى إغلاق البرنامج كله عليه.
    ///
    /// حدّ صريح: هذه الهوية إعلان من العميل ما دام الجهاز
    /// عميل PostgreSQL مباشرًا؛ لا تصبح موثوقة إلا حين
    /// يضبطها وسيط API وحده من رمز مصادقة موقّع ولا يملك
    /// الجهاز سرّ قاعدة أصلًا
    /// (docs/CLAUDE-FIX-5-SERVER-SECURITY.md).
    /// </summary>
    public static class PostgresSessionIdentityFactory
    {
        /// <summary>
        /// هوية جلسة من مستخدم مسجل، أو null (لا هوية) عند:
        /// غياب المستخدم/دوره، معرّف غير موجب، حساب معطَّل،
        /// دور خارج تعداد UserRole، أو عضو مجلس بلا اتحاد
        /// مرتبط موجب. الاتحاد يمرّ لعضو المجلس وحده؛ ربط
        /// قديم على دور مكتبي لا يُعلن في سياق الجلسة.
        /// معرّف الجهاز الفارغ يُستبدل باسم الجهاز ثم ثابت
        /// صريح، فلا يفشل فتح اتصال بسبب معرّف جهاز وحده.
        /// </summary>
        public static PostgresSessionIdentity? FromAppUser(
            int? userId,
            UserRole? role,
            int? ownersAssociationId,
            bool isActive,
            string? deviceId)
        {
            if (userId is not > 0 || role is null || !isActive)
                return null;
            if (!Enum.IsDefined(role.Value))
                return null;

            long? associationId = null;
            if (role.Value == UserRole.BoardMember)
            {
                if (ownersAssociationId is not > 0)
                    return null;
                associationId = ownersAssociationId.Value;
            }

            var identity = new PostgresSessionIdentity(
                userId.Value,
                role.Value.ToString(),
                associationId,
                NormalizeDeviceId(deviceId));
            // تحقق أخير بنفس قواعد المعترض: أي انحراف مستقبلي
            // بين التعداد وأدوار RLS المعروفة يفشل مغلقًا
            // (لا هوية) لا باستثناء عند فتح الاتصال.
            try
            {
                identity.Validate();
            }
            catch (ArgumentException)
            {
                return null;
            }
            return identity;
        }

        private static string NormalizeDeviceId(string? deviceId)
        {
            if (!string.IsNullOrWhiteSpace(deviceId))
                return deviceId.Trim();
            var machine = Environment.MachineName;
            return string.IsNullOrWhiteSpace(machine)
                ? "unknown-device"
                : machine.Trim();
        }
    }

    /// <summary>
    /// هوية جلسة الطلب الحالي داخل وسيط API: AsyncLocal
    /// تُضبط مرة واحدة بعد التحقق من رمز المصادقة وتسري
    /// على كل DbContext يُنشأ أثناء الطلب، فلا يحتاج كل
    /// مستودع تمرير الهوية يدويًا ولا تتسرب هوية طلب لطلب
    /// آخر متزامن. غيابها = لا هوية (قيم فارغة، فشل مغلق
    /// بعد RLS).
    ///
    /// هيكل الوسيط القائم اليوم (PortalHost) يربط المعترض
    /// بهذا المزوّد في خيارات Npgsql، لكن ضبط النطاق لكل
    /// طلب بعد المصادقة خطوة تالية موثقة: فاعلو البوابة
    /// (عميل/عضو اتحاد) ليسوا أدوار تطبيق مكتبية، وسياسات
    /// RLS الحالية لا تعرفهم بعد — لا يُخترع لهم دور مكتبي
    /// هنا. انظر docs/CLAUDE-FIX-5-SERVER-SECURITY.md.
    /// </summary>
    public static class PostgresSessionAmbient
    {
        private static readonly AsyncLocal<PostgresSessionIdentity?>
            CurrentIdentity = new();

        public static PostgresSessionIdentity? Current =>
            CurrentIdentity.Value;

        /// <summary>
        /// مزوّد ثابت للمعترض: مرجع دالة واحد حتى تبقى
        /// خيارات DbContext مستقرة ولا تتكاثر مزوّدات خدمة
        /// EF الداخلية مع كل سياق.
        /// </summary>
        public static Func<PostgresSessionIdentity?> Provider =>
            static () => CurrentIdentity.Value;

        /// <summary>
        /// بدء نطاق هوية طلب؛ التخلص يعيد الهوية السابقة
        /// (تداخل آمن) حتى لا تعيش هوية بعد انتهاء الطلب.
        /// هوية فاسدة تُرفض هنا صراحة: الوسيط يبنيها من
        /// رمز متحقق منه، ففسادها خطأ برمجي يُعلن لا يُخفى.
        /// </summary>
        public static IDisposable Begin(
            PostgresSessionIdentity identity)
        {
            ArgumentNullException.ThrowIfNull(identity);
            identity.Validate();
            var previous = CurrentIdentity.Value;
            CurrentIdentity.Value = identity;
            return new Scope(previous);
        }

        private sealed class Scope : IDisposable
        {
            private readonly PostgresSessionIdentity? _previous;
            private bool _disposed;

            public Scope(PostgresSessionIdentity? previous) =>
                _previous = previous;

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                CurrentIdentity.Value = _previous;
            }
        }
    }
}
