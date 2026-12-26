// LegacyWindowAdapter.cs — محوّل توافق النوافذ القديمة (W1).
//
// لماذا لا تُستخرج محتويات النوافذ الرئيسية كلها داخل الـShell
// الآن؟ لأن كودها القائم يفترض نافذة حقيقية: 167 موضع
// MessageBox/SafeConfirm بمالك هو النافذة نفسها ومواضع
// Owner = this للحوارات، ومالك لم يُعرض قط يرمي استثناءً.
// الاستخراج الشامل كان سيكسر أزرارًا حقيقية بصمت. لذلك:
//
// - صفحة Page/UserControl قائمة: تُستضاف داخل الـShell كما هي.
// - نافذة رئيسية قديمة: تُفتح نافذة واحدة متعقَّبة بسلوكها
//   الكامل، والـShell باقٍ خلفها، وإغلاقها يعيد التركيز إليه.
//   لا نسخ مكررة أبدًا.
// - الرئيسية وحدها تُستخرج مؤقتًا لأنها محتوى الـShell الافتراضي
//   ولا شريط جانبي داخلها، ومواضع Owner = this فيها أربعة
//   أزرار ترويسة معروفة يعطّلها المحوّل بتلميح عربي يشير إلى
//   بديلها العامل في هيكل الـShell، حتى يحوّلها W2 أصلًا.
//
// مسار الإزالة: كل موجة تحوّل صفحاتها إلى UserControl وتقلب
// تصنيفها في السجل إلى Hosted وسطرها في المصنع؛ عند اكتمال
// التحويل يُحذف هذا الملف واستخراج الرئيسية معًا.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew.Services.Navigation
{
    /// <summary>
    /// محتوى رئيسية مستخرج مؤقتًا مع نافذته الأصلية اليتيمة،
    /// حتى يبقى حارس التغييرات والتنقل القائم قابلين للتتبع.
    /// </summary>
    public sealed record HostedLegacyContent(
        FrameworkElement Content,
        Window SourceWindow);

    public sealed class LegacyWindowAdapter
    {
        private Window? _openWindow;
        private string? _openRouteKey;

        /// <summary>النافذة القديمة المفتوحة حاليًا إن وُجدت.</summary>
        public Window? OpenWindow => _openWindow;
        public string? OpenRouteKey => _openRouteKey;

        /// <summary>يُستدعى عند إغلاق النافذة القديمة يدويًا.</summary>
        public event Action<string>? LegacyWindowClosed;

        /// <summary>
        /// إظهار نافذة قديمة واحدة: نفس الوجهة تُركَّز ولا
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

        /// <summary>تركيز النافذة القديمة المفتوحة إن كانت وجهتها.</summary>
        public bool FocusIfOpen(string routeKey)
        {
            if (_openWindow == null || _openRouteKey != routeKey
                || !_openWindow.IsVisible)
                return false;
            Focus(_openWindow);
            return true;
        }

        /// <summary>إغلاق النافذة القديمة المفتوحة (بعد حسم الحارس).</summary>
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
            // بقفل المقدمة فتبقى النافذة القديمة مخفية خلفه
            window.Topmost = true;
            window.Activate();
            window.Topmost = false;
            window.Focus();
        }

        /// <summary>
        /// حارس مغادرة الوجهة الحالية أيًّا كان شكلها: نافذة
        /// قديمة مفتوحة، أو محتوى مستضاف يعلن تغييراته، أو
        /// رئيسية مستخرجة مسجلة عند الحارس بنافذتها الأصلية.
        /// الحوار نفسه حوار الحارس المركزي القائم دائمًا.
        /// </summary>
        public async Task<bool> ConfirmLeaveAsync(
            Window shell, object? currentContent)
        {
            if (_openWindow != null)
                return await UnsavedChangesGuard.ConfirmLeaveAsync(_openWindow);

            if (currentContent is HostedLegacyContent hosted)
            {
                return await UnsavedChangesGuard.ConfirmLeaveAsync(
                    hosted.SourceWindow);
            }

            if (currentContent is IUnsavedChangesSource source
                && source.HasUnsavedChanges)
            {
                UnsavedChangesChoice choice =
                    UnsavedChangesGuard.ShowChoiceDialog(
                        shell, source.UnsavedChangesTitle);
                return choice switch
                {
                    UnsavedChangesChoice.Discard => Discard(source),
                    UnsavedChangesChoice.Save =>
                        UnsavedChangesLogic.AllowLeave(
                            choice,
                            await source.SaveUnsavedChangesAsync(),
                            source.HasUnsavedChanges),
                    _ => false
                };
            }

            return true;
        }

        private static bool Discard(IUnsavedChangesSource source)
        {
            source.DiscardUnsavedChanges();
            return UnsavedChangesLogic.AllowLeave(
                UnsavedChangesChoice.Discard,
                saveSucceeded: false,
                source.HasUnsavedChanges);
        }

        // ---------- استخراج الرئيسية المؤقت ----------

        // أزرار ترويسة الرئيسية التي تفترض نافذة حقيقية مالكة
        // للحوارات؛ بدائلها العاملة في هيكل الـShell (بحث Ctrl+K،
        // قائمة مساعدة، قائمة البرنامج) مذكورة في التلميح.
        private static readonly IReadOnlyDictionary<string, string>
            SuppressedHomeChrome = new Dictionary<string, string>
            {
                ["HomeGlobalSearchButton"] =
                    "البحث الشامل من شريط الـShell العلوي (Ctrl+K)",
                ["HomeHelpButton"] =
                    "المساعدة من قائمة «مساعدة» العلوية",
                ["AboutButton"] =
                    "حول البرنامج من قائمة «البرنامج» العلوية",
                ["UpdateButton"] =
                    "فحص التحديثات من قائمة «البرنامج» العلوية",
                ["TrialModeButton"] =
                    "النسخة التجريبية من قائمة «البرنامج» العلوية",
                ["TrialSnapshotButton"] =
                    "لقطة التجريبي من قائمة «البرنامج» العلوية",
            };

        /// <summary>
        /// استخراج محتوى الرئيسية القائمة لاستضافته مؤقتًا.
        /// التنقل من أزرارها يمر بـWindowStateService الذي
        /// يعيد توجيهه داخل الـShell، فلا نوافذ موازية.
        /// </summary>
        public static HostedLegacyContent ExtractHome(
            IReadOnlyDictionary<string, Action>? chromeActions = null)
        {
            var home = new HomePage();
            var content = (FrameworkElement)home.Content;
            home.Content = null;
            // أزرار الترويسة تُعاد أسلاكها لإجراءات الـShell
            // بمالكه الحقيقي بدل تعطيلها؛ ما تعذّرت إعادة سلكه
            // يُعطَّل بتلميحه العربي كما كان
            var remaining = new Dictionary<string, string>(
                SuppressedHomeChrome);
            if (chromeActions != null)
            {
                foreach (DependencyObject node in Descendants(content))
                {
                    if (node is Button button
                        && chromeActions.TryGetValue(
                            button.Name, out Action? action)
                        && TryRewireClick(button, action))
                    {
                        remaining.Remove(button.Name);
                    }
                }
            }
            SuppressNamedButtons(content, remaining);
            return new HostedLegacyContent(content, home);
        }

        // إزالة معالجات Click الأصلية (التي تفترض نافذة
        // الرئيسية مالكةً) وربط إجراء الـShell بدلًا منها.
        // انعكاس مؤقت موثق يُحذف مع المحوّل عند تحويل W2.
        private static bool TryRewireClick(Button button, Action action)
        {
            try
            {
                PropertyInfo? storeProperty = typeof(FrameworkElement)
                    .GetProperty("EventHandlersStore",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                object? store = storeProperty?.GetValue(button);
                MethodInfo? getHandlers = store?.GetType().GetMethod(
                    "GetRoutedEventHandlers",
                    BindingFlags.Instance | BindingFlags.Public
                        | BindingFlags.NonPublic);
                if (store == null || getHandlers == null)
                    return false;
                if (getHandlers.Invoke(store,
                        new object[] { ButtonBase.ClickEvent })
                    is not IEnumerable handlers)
                    return false;
                var originals = new List<Delegate>();
                foreach (object info in handlers)
                {
                    if (info.GetType().GetProperty("Handler")
                            ?.GetValue(info) is Delegate handler)
                        originals.Add(handler);
                }
                foreach (Delegate handler in originals)
                    button.RemoveHandler(ButtonBase.ClickEvent, handler);
                button.Click += (_, _) => action();
                return true;
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellHomeChromeRewire");
                return false;
            }
        }

        /// <summary>
        /// إخفاء الشريط الجانبي القديم داخل محتوى مستضاف حتى لا
        /// يظهر شريطان؛ الصفحات المحوَّلة تحذفه من XAML أصلًا
        /// فيصبح هذا بلا أثر ثم يُحذف مع المحوّل.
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
        /// يعتمد على إطار SettingsPage أو NavigationService؛
        /// مستضافًا مباشرة في الـShell لا أب له فيصمت. نربطه
        /// بمسار الإعدادات، ومعالجه الأصلي يبقى بلا أثر هنا.
        /// يُحذف مع المحوّل عند تحويل W6 لهذه الصفحات.
        /// </summary>
        public static void WireSettingsBackButton(
            DependencyObject root, Action goToSettings)
        {
            foreach (DependencyObject node in Descendants(root))
            {
                if (node is Button button
                    && button.Name == "BackToSettingsButton")
                {
                    button.Click += (_, _) => goToSettings();
                }
            }
        }

        private static void SuppressNamedButtons(
            DependencyObject root,
            IReadOnlyDictionary<string, string> reasons)
        {
            foreach (DependencyObject node in Descendants(root))
            {
                if (node is Button button
                    && reasons.TryGetValue(button.Name, out string? reason))
                {
                    button.IsEnabled = false;
                    button.ToolTip = reason;
                    ToolTipService.SetShowOnDisabled(button, true);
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
