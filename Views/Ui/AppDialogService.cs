using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.Ui
{
    /// <summary>
    /// خدمة الحوارات الموحدة (معمارية كاتب 4): نقطة واحدة لعرض
    /// الرسائل والتأكيدات بدل نداء MessageBox المباشر من
    /// كل شاشة/خدمة. التبني تدريجي مقصودًا: الاستدعاءات القائمة
    /// (مئات) لا تُلمس دفعة واحدة، وكل مسار يُنقل يبقى بنفس
    /// النص والعنوان والزر والأيقونة والمالك والنتيجة الافتراضية
    /// حتى لا يتغير سلوك يراه المستخدم أثناء النقل.
    ///
    /// الواجهة الدنيا قصدًا: Show العام (مخرج لكل تركيبات
    /// MessageBox القائمة: YesNoCancel/الافتراضي/الخيارات) و
    /// ConfirmSafe للحذف والخطر. الاختصارات Info/Warning/Error/
    /// Success/ConfirmYesNo امتدادات فوق Show حتى يبقى أي تنفيذ
    /// بديل (اختبار/ثيم مستقبلي) ملزمًا بسلوكين فقط.
    ///
    /// الحدّ: هذه خدمة طبقة واجهة (Views/Ui) للشاشات والكود
    /// الخلفي للنوافذ. الخدمات الخلفية/المجدولة لا تناديها
    /// (لا تعرف WPF) بل منفذ IUserNotifier في
    /// Services/Contracts كما في مجدول النسخ — لا ازدواج:
    /// ذاك إشعار بلا نتيجة، وهذا حوار تفاعلي بنتيجة ومالك.
    ///
    /// خيط الواجهة: كـMessageBox نفسه، يُستدعى من خيط الواجهة؛
    /// فلا ترحيل خيوط صامت هنا.
    /// </summary>
    public interface IDialogService
    {
        /// <summary>
        /// عرض عام مطابق لدلالة نداء MessageBox المباشر: مالك null يعني
        /// بلا مالك تمامًا كما قبل النقل (لا اختيار نافذة نشطة
        /// صامت يغير التمركز/الوسائط).
        /// </summary>
        MessageBoxResult Show(
            Window? owner,
            string message,
            string title,
            MessageBoxButton button = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.None,
            MessageBoxResult defaultResult = MessageBoxResult.None,
            MessageBoxOptions options = MessageBoxOptions.None);

        /// <summary>
        /// تأكيد الخطر/الحذف: يفوض SafeConfirm القائم (Enter و
        /// Escape وX كلها «لا»، أزرار عربية) ولا يعيد اختراعه.
        /// </summary>
        bool ConfirmSafe(
            Window? owner,
            string message,
            string title = "تأكيد",
            string yesText = "نعم، تنفيذ",
            string noText = "لا، إلغاء");
    }

    /// <summary>اختصارات فوق <see cref="IDialogService.Show"/>.</summary>
    public static class DialogServiceExtensions
    {
        public static MessageBoxResult Info(
            this IDialogService dialogs, Window? owner,
            string message, string title)
            => dialogs.Show(owner, message, title,
                MessageBoxButton.OK, MessageBoxImage.Information);

        public static MessageBoxResult Info(
            this IDialogService dialogs, string message, string title)
            => dialogs.Info(null, message, title);

        /// <summary>نجاح: نفس أيقونة Information المستخدمة قائمًا.</summary>
        public static MessageBoxResult Success(
            this IDialogService dialogs, Window? owner,
            string message, string title)
            => dialogs.Info(owner, message, title);

        public static MessageBoxResult Success(
            this IDialogService dialogs, string message, string title)
            => dialogs.Info(null, message, title);

        public static MessageBoxResult Warning(
            this IDialogService dialogs, Window? owner,
            string message, string title)
            => dialogs.Show(owner, message, title,
                MessageBoxButton.OK, MessageBoxImage.Warning);

        public static MessageBoxResult Warning(
            this IDialogService dialogs, string message, string title)
            => dialogs.Warning(null, message, title);

        public static MessageBoxResult Error(
            this IDialogService dialogs, Window? owner,
            string message, string title)
            => dialogs.Show(owner, message, title,
                MessageBoxButton.OK, MessageBoxImage.Error);

        public static MessageBoxResult Error(
            this IDialogService dialogs, string message, string title)
            => dialogs.Error(null, message, title);

        /// <summary>
        /// YesNo القديم كما هو (Enter = الافتراضي الممرر، وأصله
        /// Yes) للنقل الحرفي فقط. أي حذف/خطر جديد أو منقول
        /// يستخدم ConfirmSafe لا هذا.
        /// </summary>
        public static bool ConfirmYesNo(
            this IDialogService dialogs, Window? owner,
            string message, string title,
            MessageBoxResult defaultResult = MessageBoxResult.Yes)
            => dialogs.Show(owner, message, title,
                    MessageBoxButton.YesNo, MessageBoxImage.Question,
                    defaultResult)
                == MessageBoxResult.Yes;

        public static bool ConfirmYesNo(
            this IDialogService dialogs, string message, string title,
            MessageBoxResult defaultResult = MessageBoxResult.Yes)
            => dialogs.ConfirmYesNo(null, message, title, defaultResult);
    }

    /// <summary>
    /// التنفيذ الإنتاجي الوحيد الذي ينادي نداء MessageBox المباشر: فرعا
    /// المالك/بلا مالك مطابقان حرفيًا لما كان في ArabicError،
    /// فالنقل إليه لا يغير تمركزًا ولا وسائط ولا نتيجة.
    /// </summary>
    public sealed class WpfDialogService : IDialogService
    {
        public MessageBoxResult Show(
            Window? owner,
            string message,
            string title,
            MessageBoxButton button = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.None,
            MessageBoxResult defaultResult = MessageBoxResult.None,
            MessageBoxOptions options = MessageBoxOptions.None)
        {
            if (owner != null)
                return MessageBox.Show(owner, message, title,
                    button, image, defaultResult, options);
            return MessageBox.Show(message, title,
                button, image, defaultResult, options);
        }

        public bool ConfirmSafe(
            Window? owner,
            string message,
            string title = "تأكيد",
            string yesText = "نعم، تنفيذ",
            string noText = "لا، إلغاء")
            => SafeConfirm.Ask(owner, message, title, yesText, noText);
    }

    /// <summary>
    /// واجهة ساكنة للكود القائم بلا حقن تبعيات (لا حاوية DI في
    /// البرنامج اليوم): الشاشات المنقولة تنادي AppDialogs.*
    /// فيُستبدل التنفيذ من مكان واحد لاحقًا (ثيم/اختبار/بوابة
    /// ويب) دون لمسها. كود جديد قابل للحقن يفضّل IDialogService
    /// مباشرة. تعيين Current لجذر التركيب/الاختبارات فقط،
    /// ويُعاد الأصل بعد الاختبار.
    /// </summary>
    public static class AppDialogs
    {
        private static volatile IDialogService _current =
            new WpfDialogService();

        public static IDialogService Current
        {
            get => _current;
            set => _current = value
                ?? throw new ArgumentNullException(nameof(value));
        }

        public static MessageBoxResult Show(
            Window? owner, string message, string title,
            MessageBoxButton button = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.None,
            MessageBoxResult defaultResult = MessageBoxResult.None,
            MessageBoxOptions options = MessageBoxOptions.None)
            => Current.Show(owner, message, title,
                button, image, defaultResult, options);

        public static MessageBoxResult Show(
            string message, string title,
            MessageBoxButton button = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.None,
            MessageBoxResult defaultResult = MessageBoxResult.None,
            MessageBoxOptions options = MessageBoxOptions.None)
            => Current.Show(null, message, title,
                button, image, defaultResult, options);

        public static MessageBoxResult Info(
            Window? owner, string message, string title)
            => Current.Info(owner, message, title);

        public static MessageBoxResult Info(
            string message, string title)
            => Current.Info(message, title);

        public static MessageBoxResult Success(
            Window? owner, string message, string title)
            => Current.Success(owner, message, title);

        public static MessageBoxResult Success(
            string message, string title)
            => Current.Success(message, title);

        public static MessageBoxResult Warning(
            Window? owner, string message, string title)
            => Current.Warning(owner, message, title);

        public static MessageBoxResult Warning(
            string message, string title)
            => Current.Warning(message, title);

        public static MessageBoxResult Error(
            Window? owner, string message, string title)
            => Current.Error(owner, message, title);

        public static MessageBoxResult Error(
            string message, string title)
            => Current.Error(message, title);

        public static bool ConfirmYesNo(
            Window? owner, string message, string title,
            MessageBoxResult defaultResult = MessageBoxResult.Yes)
            => Current.ConfirmYesNo(owner, message, title, defaultResult);

        public static bool ConfirmYesNo(
            string message, string title,
            MessageBoxResult defaultResult = MessageBoxResult.Yes)
            => Current.ConfirmYesNo(message, title, defaultResult);

        public static bool ConfirmSafe(
            Window? owner, string message, string title = "تأكيد",
            string yesText = "نعم، تنفيذ", string noText = "لا، إلغاء")
            => Current.ConfirmSafe(owner, message, title, yesText, noText);

        public static bool ConfirmSafe(
            string message, string title = "تأكيد",
            string yesText = "نعم، تنفيذ", string noText = "لا، إلغاء")
            => Current.ConfirmSafe(null, message, title, yesText, noText);
    }
}
