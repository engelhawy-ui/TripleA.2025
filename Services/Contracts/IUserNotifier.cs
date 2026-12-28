// IUserNotifier.cs
// منفذ إشعار المستخدم (طبقة العقود): الخدمات الخلفية
// (مجدول النسخ، مجدول الإشعارات) تطلب إظهار تنبيه دون أن
// تعرف WPF ولا MessageBox ولا نوافذ. المضيف يسجّل تنفيذه
// مرة واحدة عند بدء التشغيل: WPF اليوم
// (Views/Ui/WpfUserNotifier)، وبوابة الويب لاحقًا تنفيذها
// الخاص (دفع/بريد/داخل الصفحة) دون لمس الخدمات.
// الحدود الكاملة: docs/ARCHITECTURE-LAYERS.md.

namespace SimpleAccountingAppNew.Services.Contracts
{
    /// <summary>
    /// إشعار مستخدم بلا واجهة: عنوان ونص جاهزان فقط.
    /// التنفيذ يقرر الشكل (حوار/منبثقة/دفع) وخيط العرض.
    /// </summary>
    public interface IUserNotifier
    {
        /// <summary>تنبيه مهم يستحق مقاطعة المستخدم (حوار تحذير).</summary>
        void Warning(string title, string message);

        /// <summary>إشعار عابر لا يقاطع العمل (منبثقة/Toast).</summary>
        void Toast(string title, string message);
    }

    /// <summary>
    /// نقطة التسجيل الواحدة لمنفذ الإشعار. الخدمات الثابتة
    /// والمجدولة لا تُبنى بحقن تبعية اليوم، فهذا هو الحدّ
    /// العملي: تسجيل صريح واحد في بدء تشغيل المضيف قبل بدء
    /// أي مجدول، وبلا تسجيل تُسقَط الإشعارات بصمت (لا انهيار
    /// خدمة خلفية لأن واجهة غير حاضرة — اختبارات/فحص دخان).
    /// اختبار معمارية يثبت أن App يسجّل قبل تشغيل المجدولين.
    /// </summary>
    public static class UserNotifier
    {
        private static readonly object Gate = new();
        private static IUserNotifier? _current;

        public static bool IsRegistered
        {
            get { lock (Gate) return _current != null; }
        }

        public static void Register(IUserNotifier notifier)
        {
            ArgumentNullException.ThrowIfNull(notifier);
            lock (Gate) _current = notifier;
        }

        /// <summary>للاختبارات فقط: إعادة الحالة لما قبل التسجيل.</summary>
        public static void ResetForTests()
        {
            lock (Gate) _current = null;
        }

        public static void Warning(string title, string message)
            => Current()?.Warning(title, message);

        public static void Toast(string title, string message)
            => Current()?.Toast(title, message);

        private static IUserNotifier? Current()
        {
            lock (Gate) return _current;
        }
    }
}
