// LegacyWindowAdapter.cs — محوّل النوافذ الباقية وحارس المغادرة (W1-wire).
//
// بعد ربط التكامل لم يبقَ LegacyWindow إلا أربع وجهات لم يسلّم
// كاتبها محتوى مستضافًا بعد (لوحة المعلومات W2، والتدفق النقدي
// وسجلّا التدقيق W6 — سبب كل واحدة في سجلها). تُفتح نافذة واحدة
// متعقَّبة بسلوكها الكامل، والـShell باقٍ خلفها، وإغلاقها يعيد
// التركيز إليه. لا نسخ مكررة أبدًا، ولا استخراج محتوى من نافذة
// يتيمة، ولا انعكاس لقراءة معاملات العقود.
//
// حارس المغادرة هنا واحد: يسأل عن المحتوى الحالي وحده بعقده
// الصريح (ShellHostedContent) أو النافذة الباقية المفتوحة إن
// كانت هي الحالية — لا مصدر قديم مسجل على نافذة الـShell،
// ولا سؤال مزدوج من تسجيلين.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew.Services.Navigation
{
    public sealed class LegacyWindowAdapter
    {
        private Window? _openWindow;
        private string? _openRouteKey;
        private bool _prompting;

        /// <summary>النافذة الباقية المفتوحة حاليًا إن وُجدت.</summary>
        public Window? OpenWindow => _openWindow;
        public string? OpenRouteKey => _openRouteKey;

        /// <summary>يُستدعى عند إغلاق النافذة الباقية يدويًا.</summary>
        public event Action<string>? LegacyWindowClosed;

        /// <summary>
        /// إظهار نافذة باقية واحدة: نفس الوجهة تُركَّز ولا
        /// تُكرَّر، ووجهة مختلفة تُغلق السابقة أولًا (حارس
        /// التغييرات حُسم قبل الوصول هنا في خدمة التنقل).
        /// بلا Owner عمدًا: إغلاق الـShell لا يجب أن يغلقها
        /// تبعًا، وإغلاقها لا يغلق الـShell.
        /// </summary>
        public Window ShowLegacyWindow(ShellRoute route, Window window)
        {
            if (_openWindow != null
                && _openRouteKey == route.Key
                && _openWindow.IsVisible)
            {
                Focus(_openWindow);
                return _openWindow;
            }

            CloseOpenWindow();

            _openWindow = window;
            _openRouteKey = route.Key;
            window.Closed += OnLegacyWindowClosed;
            window.Show();
            Focus(window);
            return window;
        }

        /// <summary>تركيز النافذة الباقية المفتوحة إن كانت وجهتها.</summary>
        public bool FocusIfOpen(string routeKey)
        {
            if (_openWindow == null || _openRouteKey != routeKey
                || !_openWindow.IsVisible)
                return false;
            Focus(_openWindow);
            return true;
        }

        /// <summary>إغلاق النافذة الباقية المفتوحة (بعد حسم الحارس).</summary>
        public void CloseOpenWindow()
        {
            if (_openWindow == null)
                return;
            Window closing = _openWindow;
            _openWindow = null;
            _openRouteKey = null;
            closing.Closed -= OnLegacyWindowClosed;
            SafeWindowOps.TryClose(closing);
        }

        private void OnLegacyWindowClosed(object? sender, EventArgs e)
        {
            string? routeKey = _openRouteKey;
            _openWindow = null;
            _openRouteKey = null;
            if (routeKey != null)
                LegacyWindowClosed?.Invoke(routeKey);
        }

        private static void Focus(Window window)
        {
            if (window.WindowState == WindowState.Minimized)
                window.WindowState = WindowState.Normal;
            // الـShell مكبَّر خلفها؛ Activate وحده قد يفشل
            // بقفل المقدمة فتبقى النافذة مخفية خلفه
            window.Topmost = true;
            window.Activate();
            window.Topmost = false;
            window.Focus();
        }

        /// <summary>
        /// حارس مغادرة الوجهة الحالية أيًّا كان شكلها، مرة
        /// واحدة فقط: محتوى مستضاف بعقده الصريح، أو النافذة
        /// الباقية إن كانت هي المعروضة الآن. محتوى سابق غادر
        /// لا يُسأل عنه أبدًا ولو بقي تسجيله القديم على نافذة
        /// ما — المصدر هو الحالي وحده.
        /// </summary>
        public async Task<bool> ConfirmLeaveAsync(
            Window shell, object? currentContent,
            string? currentTitle = null)
        {
            if (_prompting)
                return false;
            _prompting = true;
            try
            {
                if (currentContent is ShellHostedContent hosted)
                    return await ConfirmLeaveHostedAsync(
                        shell, hosted, currentTitle);

                if (currentContent is Window window
                    && ReferenceEquals(window, _openWindow))
                    return await UnsavedChangesGuard.ConfirmLeaveAsync(window);

                return true;
            }
            finally
            {
                _prompting = false;
            }
        }

        private static async Task<bool> ConfirmLeaveHostedAsync(
            Window shell, ShellHostedContent hosted,
            string? currentTitle)
        {
            if (!hosted.HasUnsavedChanges)
                return true;

            if (hosted.DirtySource is { } source)
            {
                // الحوار نفسه حوار الحارس المركزي القائم،
                // بمالك هو الـShell ومصدر هو المحتوى الحالي
                return await UnsavedChangesGuard.ConfirmLeaveAsync(
                    shell, source);
            }

            // اتساخ مكشوف بلا عقد حفظ/تجاهل (إعدادات/مستخدمون/
            // مسودة مساعد/فلاتر تقرير): سؤال تجاهل/بقاء صريح،
            // ولا ادعاء حفظ لا يملكه المحتوى.
            bool discard = SafeConfirm.Ask(
                shell,
                $"توجد تغييرات غير محفوظة في {currentTitle ?? hosted.UnsavedTitle}. " +
                "تجاهلها والمغادرة؟",
                "تغييرات غير محفوظة",
                yesText: "تجاهل والمغادرة",
                noText: "البقاء هنا");
            return discard;
        }

        /// <summary>
        /// إخفاء الشريط الجانبي القديم داخل محتوى مستضاف حتى لا
        /// يظهر شريطان؛ الصفحات المحوَّلة تخفيه بعقدها أصلًا
        /// فيصبح هذا شبكة أمان للصفحات القائمة فقط.
        /// </summary>
        public static void SuppressInnerSidebar(DependencyObject root)
        {
            foreach (DependencyObject node in Descendants(root))
            {
                if (node is SidebarControl sidebar)
                    sidebar.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>
        /// زر «رجوع للإعدادات» في صفحات الإعدادات الفرعية كان
        /// يعتمد على إطار SettingsPage؛ مستضافًا مباشرة في
        /// الـShell يُربط بمسار الإعدادات مرة واحدة فقط حتى لا
        /// يتكرر التنقل مع كل إعادة تفعيل.
        /// </summary>
        public static void WireSettingsBackButton(
            DependencyObject root, Action goToSettings)
        {
            foreach (DependencyObject node in Descendants(root))
            {
                if (node is Button button
                    && button.Name == "BackToSettingsButton"
                    && button.Tag as string != "ShellWired")
                {
                    button.Tag = "ShellWired";
                    button.Click += (_, _) => goToSettings();
                }
            }
        }

        private static IEnumerable<DependencyObject> Descendants(
            DependencyObject root)
        {
            yield return root;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is DependencyObject dependency)
                {
                    foreach (DependencyObject descendant in
                             Descendants(dependency))
                        yield return descendant;
                }
            }
        }
    }
}
