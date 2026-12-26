using System;
using System.Threading.Tasks;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// استضافة محتوى صفحات الحسابات (W5) داخل Shell أو داخل
    /// الـwrapper الكلاسيكي، دون عقد مشترك جديد: إخفاء chrome
    /// المكرر (قائمة جانبية/رئيسية/خروج) في وضع الاستضافة فقط،
    /// وربط أحداث نافذة الاستضافة مرة واحدة عند التحميل، وحارس
    /// مغادرة يستخدم الحارس المركزي كلاسيكيًا وحوارًا عربيًا
    /// بنفس خيارات الحفظ/التجاهل داخل Shell حتى يعمّم W1
    /// DirtyTracking/UnsavedChangesGuard على FrameworkElement.
    /// </summary>
    internal static class AccountsShellHosting
    {
        public static void ApplyChrome(
            FrameworkElement root, bool hostedInShell, params string[] names)
        {
            foreach (string name in names)
            {
                if (root.FindName(name) is UIElement element)
                    element.Visibility = hostedInShell
                        ? Visibility.Collapsed
                        : Visibility.Visible;
            }
        }

        /// <summary>
        /// تنفيذ ربط نافذة الاستضافة مرة واحدة عند أول Loaded:
        /// في الوضع الكلاسيكي تُسجَّل أحداث الإغلاق/الحارس على
        /// نافذة الـwrapper كما كانت على نافذة الصفحة، وفي وضع
        /// Shell يُربط تتبع الاتساخ فقط (حتى لا يستولي محتوى
        /// واحد على حارس إغلاق Shell كلها).
        /// </summary>
        public static void OnHostWindowLoaded(
            FrameworkElement element,
            Func<bool> isHostedInShell,
            Action<Window> classic,
            Action<Window>? hosted = null)
        {
            bool done = false;
            element.Loaded += (_, _) =>
            {
                if (done)
                    return;
                done = true;
                if (Window.GetWindow(element) is not Window host)
                    return;
                if (isHostedInShell())
                    hosted?.Invoke(host);
                else
                    classic(host);
            };
        }

        public static async Task<bool> ConfirmLeaveAsync(
            FrameworkElement element,
            bool hostedInShell,
            IUnsavedChangesSource? source)
        {
            if (source == null || !source.HasUnsavedChanges)
                return true;
            if (!hostedInShell)
                return await UnsavedChangesGuard.ConfirmLeaveAsync(
                    Window.GetWindow(element));

            Window? owner = Window.GetWindow(element);
            if (SafeConfirm.Ask(
                    owner,
                    $"توجد تغييرات غير محفوظة في {source.UnsavedChangesTitle}. " +
                    "حفظها قبل المغادرة؟",
                    "تغييرات غير محفوظة",
                    yesText: "حفظ والمغادرة",
                    noText: "لا، خيارات أخرى"))
                return await source.SaveUnsavedChangesAsync();

            if (SafeConfirm.Ask(
                    owner,
                    $"تجاهل التغييرات غير المحفوظة في {source.UnsavedChangesTitle} " +
                    "والمغادرة؟",
                    "تغييرات غير محفوظة",
                    yesText: "تجاهل والمغادرة",
                    noText: "البقاء هنا"))
            {
                source.DiscardUnsavedChanges();
                return true;
            }
            return false;
        }
    }
}
