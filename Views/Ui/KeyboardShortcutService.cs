// KeyboardShortcutService.cs
// اختصارات لوحة المفاتيح المركزية (بند 10): تُلحق بكل نافذة عند
// تحميلها (من WindowStateService.OnWindowLoaded الذي يستدعيه App
// لكل نافذة)، فلا تتكرر المعالجات في كل شاشة.
//
//   Ctrl+K  بحث شامل من أي نافذة   F1  المساعدة (داخل Shell)
//   Ctrl+S  حفظ   Ctrl+N  جديد   Ctrl+F  بحث الشاشة   Ctrl+P  طباعة
//   Ctrl+Shift+حرف ليس اختصارنا (لا يُسرق من النظام/الشاشة)،
//   وShift+Enter لا يحفظ.
//           (حيث توجد وظيفة مقابلة: النافذة تنفّذ IKeyboardShortcutHost)
//   Enter   حفظ في حوارات الإضافة/التعديل (EnterSavesForm)
//   Esc     إلغاء/إغلاق الحوار أو الخروج من وضع التحرير
//
// حمايات مقصودة: Enter داخل TextBox متعدد الأسطر يبقى سطرًا جديدًا،
// وEnter على زر يفعّل الزر نفسه، وEnter/Esc داخل ComboBox مفتوحة
// أو DataGrid يبقيان لسلوكهما الأصلي (اعتماد/إغلاق القائمة، اعتماد
// الخلية)، وخانات البحث القابلة للتحرير لا تُكسر.
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.Shell;

// طبقة الواجهة (Views/Ui): محوّل WPF نقي — نُقل من Services/
// في موجة حدود الطبقات 2026-12-26. فضاء الاسم باقٍ كما هو
// مؤقتًا حتى لا تنكسر نقاط النداء؛ الحدّ بالمجلد لا بالاسم
// (docs/ARCHITECTURE-LAYERS.md).
namespace SimpleAccountingAppNew.Services
{
    /// <summary>مفاتيح الاختصارات بلغة منطق نقي قابل للاختبار.</summary>
    public enum ShortcutKey
    {
        Other,
        Enter,
        Escape,
        S,
        N,
        F,
        P,
        K,
        F1
    }

    /// <summary>الإجراء الذي يقرره المنطق النقي لضغطة مفتاح.</summary>
    public enum ShortcutAction
    {
        None,
        Save,
        New,
        FocusSearch,
        Print,
        GlobalSearch,
        Cancel,
        Help
    }

    /// <summary>سياق التركيز الحالي الذي يؤثر في قرار الاختصار.</summary>
    public readonly record struct ShortcutContext(
        bool IsMultilineTextBox,
        bool IsButtonFocused,
        bool IsComboBoxFocused,
        bool IsDataGridFocused,
        bool EnterSavesForm,
        bool IsDialog);

    /// <summary>منطق نقي بلا WPF: ضغطة + سياق ← إجراء.</summary>
    public static class KeyboardShortcutLogic
    {
        public static ShortcutAction Resolve(
            ShortcutKey key, bool ctrl, bool alt, ShortcutContext context)
            => Resolve(key, ctrl, alt, shift: false, context);

        public static ShortcutAction Resolve(
            ShortcutKey key, bool ctrl, bool alt, bool shift,
            ShortcutContext context)
        {
            // Alt مع أي اختصار ليس لنا (قوائم/نظام)
            if (alt)
                return ShortcutAction.None;

            if (key == ShortcutKey.F1 && !ctrl && !shift)
                return ShortcutAction.Help;

            // Ctrl+Shift+S/N/F/P/K تركيبات أخرى مقصودة
            // (حفظ باسم/نافذة خاصة…) لا اختصاراتنا الصريحة
            if (ctrl && shift)
                return ShortcutAction.None;

            if (ctrl)
            {
                return key switch
                {
                    ShortcutKey.K => ShortcutAction.GlobalSearch,
                    ShortcutKey.S => ShortcutAction.Save,
                    ShortcutKey.N => ShortcutAction.New,
                    ShortcutKey.F => ShortcutAction.FocusSearch,
                    ShortcutKey.P => ShortcutAction.Print,
                    _ => ShortcutAction.None
                };
            }

            return key switch
            {
                // Enter: حفظ الحوار فقط، ولا يُسرق من نص متعدد الأسطر
                // ولا من زر مركّز ولا من ComboBox/DataGrid
                ShortcutKey.Enter when !shift &&
                                       context.EnterSavesForm &&
                                       !context.IsMultilineTextBox &&
                                       !context.IsButtonFocused &&
                                       !context.IsComboBoxFocused &&
                                       !context.IsDataGridFocused
                    => ShortcutAction.Save,

                // Esc: إلغاء/إغلاق، إلا داخل ComboBox/DataGrid حيث
                // معناه الأصلي إغلاق القائمة/إلغاء تحرير الخلية
                ShortcutKey.Escape when !context.IsComboBoxFocused &&
                                        !context.IsDataGridFocused
                    => ShortcutAction.Cancel,

                _ => ShortcutAction.None
            };
        }
    }

    /// <summary>
    /// عقد النافذة التي لديها وظائف مقابلة للاختصارات. كل دالة تعيد
    /// true فقط إن نُفّذ الإجراء فعلًا (وإلا يمر المفتاح لسلوكه
    /// الأصلي). التنفيذ يستدعي مسارات الأزرار القائمة نفسها بفحوص
    /// صلاحياتها وحالات تفعيلها، فلا يفتح الاختصار بابًا خلفيًا.
    /// </summary>
    public interface IKeyboardShortcutHost
    {
        bool TrySaveShortcut();
        bool TryNewShortcut() => false;
        bool TryFocusSearchShortcut() => false;
        bool TryPrintShortcut() => false;
        bool TryCancelShortcut() => false;

        /// <summary>حوار إضافة/تعديل: Enter يحفظ.</summary>
        bool EnterSavesForm => false;

        /// <summary>تركيز أول حقل إدخال عند فتح النافذة.</summary>
        bool FocusFirstFieldOnOpen => true;
    }

    /// <summary>إلحاق الاختصارات بكل نافذة مرة واحدة وتنفيذها مركزيًا.</summary>
    public static class KeyboardShortcutService
    {
        private static readonly ConditionalWeakTable<Window, object> Attached = new();

        /// <summary>
        /// يُستدعى عند Loaded كل نافذة. التكرار بلا أثر. ترتيب التبويب
        /// يبقى ترتيب الشجرة البصرية الطبيعي (لا TabIndex مفروض) وهو
        /// المعقول في شاشات RTL القائمة؛ نكتفي بتركيز أول حقل.
        /// </summary>
        public static void Attach(Window window)
        {
            if (Attached.TryGetValue(window, out _))
                return;
            Attached.Add(window, new object());

            window.PreviewKeyDown += OnPreviewKeyDown;

            if (window is IKeyboardShortcutHost { FocusFirstFieldOnOpen: true })
            {
                // بعد استقرار التخطيط، ودون سرقة تركيز ضبطته النافذة نفسها
                window.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Input,
                    new Action(() =>
                    {
                        if (Keyboard.FocusedElement is null or Window)
                            FocusFirstInput(window);
                    }));
            }
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not Window window || e.Handled)
                return;

            ShortcutKey key = e.Key switch
            {
                Key.Enter => ShortcutKey.Enter,
                Key.Escape => ShortcutKey.Escape,
                Key.S => ShortcutKey.S,
                Key.N => ShortcutKey.N,
                Key.F => ShortcutKey.F,
                Key.P => ShortcutKey.P,
                Key.K => ShortcutKey.K,
                Key.F1 => ShortcutKey.F1,
                _ => ShortcutKey.Other
            };
            if (key == ShortcutKey.Other)
                return;

            // داخل Shell مضيف الاختصارات هو المحتوى المستضاف
            // الحالي لا نافذة الهيكل
            var host = window as IKeyboardShortcutHost
                ?? (window as ShellWindow)?.CurrentShortcutHost;
            ShortcutAction action = KeyboardShortcutLogic.Resolve(
                key,
                ctrl: (Keyboard.Modifiers & ModifierKeys.Control) != 0,
                alt: (Keyboard.Modifiers & ModifierKeys.Alt) != 0,
                shift: (Keyboard.Modifiers & ModifierKeys.Shift) != 0,
                BuildContext(window, host));

            bool handled = action switch
            {
                ShortcutAction.GlobalSearch => OpenGlobalSearch(window),
                ShortcutAction.Save => host?.TrySaveShortcut() ?? false,
                ShortcutAction.New => host?.TryNewShortcut() ?? false,
                ShortcutAction.FocusSearch =>
                    (host?.TryFocusSearchShortcut() ?? false) ||
                    FocusSearchBox(window),
                ShortcutAction.Print => host?.TryPrintShortcut() ?? false,
                ShortcutAction.Cancel =>
                    (host?.TryCancelShortcut() ?? false) ||
                    CloseDialog(window),
                ShortcutAction.Help => OpenHelp(window),
                _ => false
            };

            if (handled)
                e.Handled = true;
        }

        private static ShortcutContext BuildContext(
            Window window, IKeyboardShortcutHost? host)
        {
            DependencyObject? focused = Keyboard.FocusedElement as DependencyObject;
            return new ShortcutContext(
                IsMultilineTextBox: FindAncestor<TextBox>(focused) is { AcceptsReturn: true },
                IsButtonFocused: FindAncestor<Button>(focused) != null,
                IsComboBoxFocused: FindAncestor<ComboBox>(focused) != null,
                IsDataGridFocused: FindAncestor<DataGrid>(focused) != null,
                EnterSavesForm: host?.EnterSavesForm ?? false,
                IsDialog: window.Owner != null);
        }

        /// <summary>Ctrl+K: بحث شامل من كل النوافذ؛ نافذة واحدة فقط.</summary>
        private static bool OpenGlobalSearch(Window owner)
        {
            if (owner is GlobalSearchWindow)
                return true; // نحن فيها أصلًا

            // داخل Shell البحث وجهة سجل ترفع نتيجتها للهيكل
            if (owner is ShellWindow shell)
            {
                _ = shell.NavigateRouteAsync(ShellRoutes.GlobalSearch);
                return true;
            }

            if (Application.Current != null)
            {
                foreach (Window open in Application.Current.Windows)
                {
                    if (open is GlobalSearchWindow existing)
                    {
                        existing.Activate();
                        return true;
                    }
                }
            }

            new GlobalSearchWindow { Owner = owner }.ShowDialog();
            return true;
        }

        /// <summary>
        /// F1: مساعدة Shell كوجهة. خارج Shell (حوار مملوك)
        /// لا نفتح نافذة موازية فوق حوار مالي — يبقى F1
        /// لسلوكه الأصلي بدل سرقة التركيز من الإدخال.
        /// </summary>
        private static bool OpenHelp(Window window)
        {
            if (window is not ShellWindow shell)
                return false;
            _ = shell.NavigateRouteAsync(ShellRoutes.Help);
            return true;
        }

        /// <summary>Esc الافتراضي: إغلاق الحوار المملوك (الحارس يعترض إن لزم).</summary>
        private static bool CloseDialog(Window window)
        {
            if (window.Owner == null)
                return false; // صفحة رئيسية: Esc يبقى لسلوكها القائم
            window.Close();
            return true;
        }

        /// <summary>Ctrl+F العام: تركيز خانة بحث الشاشة إن وُجدت بالاسم.</summary>
        internal static bool FocusSearchBox(Window window)
        {
            TextBox? search = FindDescendant<TextBox>(window,
                box => DirtyTracking.IsSearchBox(box.Name) &&
                       box.IsVisible && box.IsEnabled);
            if (search == null)
                return false;
            search.Focus();
            search.SelectAll();
            return true;
        }

        /// <summary>تركيز أول حقل إدخال مرئي مفعّل بترتيب الشجرة البصرية.</summary>
        internal static bool FocusFirstInput(DependencyObject root)
        {
            FrameworkElement? input = FindDescendant<FrameworkElement>(root, element =>
                element is TextBox or ComboBox or DatePicker or PasswordBox &&
                element.IsVisible && element.IsEnabled && element.Focusable &&
                element is not TextBox { IsReadOnly: true } &&
                !DirtyTracking.IsSearchBox(element.Name));
            if (input == null)
                return false;
            input.Focus();
            if (input is TextBox textBox)
                textBox.SelectAll();
            return true;
        }

        private static T? FindAncestor<T>(DependencyObject? element)
            where T : DependencyObject
        {
            while (element != null)
            {
                if (element is T match)
                    return match;
                element = VisualTreeHelper.GetParent(element) ??
                          LogicalTreeHelper.GetParent(element);
            }
            return null;
        }

        private static T? FindDescendant<T>(
            DependencyObject root, Func<T, bool> predicate)
            where T : DependencyObject
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is T match && predicate(match))
                    return match;
                T? nested = FindDescendant(child, predicate);
                if (nested != null)
                    return nested;
            }
            return null;
        }
    }
}
