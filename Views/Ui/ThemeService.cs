using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

// طبقة الواجهة (Views/Ui): محوّل WPF نقي — نُقل من Services/
// في موجة حدود الطبقات 2026-12-26. فضاء الاسم باقٍ كما هو
// مؤقتًا حتى لا تنكسر نقاط النداء؛ الحدّ بالمجلد لا بالاسم
// (docs/ARCHITECTURE-LAYERS.md).
namespace SimpleAccountingAppNew.Services
{
    public enum AppThemeMode { Light, Dark, System }

    /// <summary>
    /// الوضع الفاتح/الداكن: يبدّل ألوان فرش الموارد المشتركة نفسها
    /// فتتحدث Shell والصفحات المستضافة والحوارات فورًا دون إعادة بناء.
    /// اختيار المستخدم محفوظ في ملف صغير داخل ملف تعريف البرنامج.
    /// </summary>
    public static class ThemeService
    {
        private static string PreferencePath =>
            AppProfile.RoamingPath("SimpleAccountingAppNew", "theme.txt");

        public static AppThemeMode Mode { get; private set; } = AppThemeMode.System;
        public static bool IsDark { get; private set; }
        public static event EventHandler? ThemeChanged;

        public static AppThemeMode Parse(string? text) => text?.Trim().ToLowerInvariant() switch
        {
            "dark" => AppThemeMode.Dark,
            "light" => AppThemeMode.Light,
            _ => AppThemeMode.System,
        };

        public static bool ResolveDark(AppThemeMode mode, bool systemDark) => mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => systemDark,
        };

        public static bool SystemPrefersDark()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }

        private static bool _systemWatchAttached;

        public static void LoadAndApply()
        {
            try
            {
                if (File.Exists(PreferencePath))
                    Mode = Parse(File.ReadAllText(PreferencePath));
            }
            catch { Mode = AppThemeMode.System; }
            WatchSystemTheme();
            Apply();
        }

        /// <summary>
        /// وضع «النظام» يتبع ويندوز حيًا: تبديل فاتح/داكن
        /// في إعدادات ويندوز أثناء عمل البرنامج كان لا يظهر
        /// إلا بعد إعادة التشغيل. اشتراك واحد فقط، وإعادة
        /// التطبيق على خيط الواجهة وفي وضع النظام وحده —
        /// اختيار صريح (فاتح/داكن) لا يدهسه النظام.
        /// </summary>
        private static void WatchSystemTheme()
        {
            if (_systemWatchAttached)
                return;
            _systemWatchAttached = true;
            try
            {
                SystemEvents.UserPreferenceChanged += (_, e) =>
                {
                    if (!ShouldReapplyOnSystemChange(Mode, e.Category))
                        return;
                    Application.Current?.Dispatcher.BeginInvoke(
                        new Action(Apply));
                };
            }
            catch { /* بلا مراقبة يبقى التطبيق عند الإقلاع */ }
        }

        internal static bool ShouldReapplyOnSystemChange(
            AppThemeMode mode, UserPreferenceCategory category) =>
            mode == AppThemeMode.System
            && category is UserPreferenceCategory.General
                or UserPreferenceCategory.VisualStyle
                or UserPreferenceCategory.Color;

        public static void SetMode(AppThemeMode mode)
        {
            Mode = mode;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)!);
                File.WriteAllText(PreferencePath, mode.ToString().ToLowerInvariant());
            }
            catch { /* الحفظ فشل: يبقى الاختيار لهذه الجلسة */ }
            Apply();
        }

        public static void Toggle() =>
            SetMode(IsDark ? AppThemeMode.Light : AppThemeMode.Dark);

        // السبب الجذري لعطل 3.1.6 (زرار الداكن/الفاتح لا
        // يعمل): فرشاة SolidColorBrush ذات لون صلب داخل قاموس
        // موارد التطبيق يختمها WPF عند التحميل (Seal يجمّد
        // الـFreezable)، والكود القديم كان يتخطى المتجمدة
        // بصمت بشرط !IsFrozen فلا يتغير أي لون في الـShell.
        // الإصلاح شقان: فرش ShellStyles لونها DynamicResource
        // فلا تتجمد أصلًا وتُبدَّل في مكانها، وأي فرشاة متجمدة
        // باقية (مفاتيح App/CommonStyles القديمة ونسخ الصفحات
        // المحلية) تُستبدل في قاموسها بفرشاة «حية» واحدة
        // لكل مفتاح لونها مربوط بحامل قابل للتغيير (الربط
        // يجعل CanFreeze=false فلا تُختم عند إدخالها القاموس)،
        // وتُحدَّث القيم المحلية في الشجرة التي تحمل النسخة
        // المتجمدة نفسها إلى الحية، فتتبع التبديل بعدها.
        private sealed class ThemeColorHolder : INotifyPropertyChanged
        {
            private Color _value;
            public Color Value
            {
                get => _value;
                set
                {
                    if (_value == value)
                        return;
                    _value = value;
                    PropertyChanged?.Invoke(this,
                        new PropertyChangedEventArgs(nameof(Value)));
                }
            }
            public event PropertyChangedEventHandler? PropertyChanged;
        }

        private static readonly Dictionary<string,
            (SolidColorBrush Brush, ThemeColorHolder Holder)>
            LiveBrushes = new();

        private static SolidColorBrush LiveBrush(string key, Color color)
        {
            if (LiveBrushes.TryGetValue(key, out var live))
            {
                live.Holder.Value = color;
                return live.Brush;
            }
            var holder = new ThemeColorHolder { Value = color };
            var brush = new SolidColorBrush(color);
            BindingOperations.SetBinding(brush,
                SolidColorBrush.ColorProperty,
                new Binding(nameof(ThemeColorHolder.Value))
                {
                    Source = holder,
                    Mode = BindingMode.OneWay,
                });
            LiveBrushes[key] = (brush, holder);
            return brush;
        }

        public static void Apply()
        {
            IsDark = ResolveDark(Mode, SystemPrefersDark());
            // تباين ويندوز العالي يسبق اختيارنا: لوحته من ألوان
            // النظام نفسها، وإلا دهسنا إعداد إتاحة المستخدم.
            var palette = SystemParameters.HighContrast
                ? BuildHighContrastPalette(
                    Hex(SystemColors.WindowColor),
                    Hex(SystemColors.WindowTextColor),
                    Hex(SystemColors.HighlightColor),
                    Hex(SystemColors.HighlightTextColor),
                    Hex(SystemColors.GrayTextColor))
                : IsDark ? DarkPalette : LightPalette;
            // كل نسخ الفرشاة بالمفتاح نفسه، لا أول نسخة فقط:
            // صفحات كثيرة تدمج CommonStyles محليًا فلكل صفحة
            // نسخها الخاصة من PrimaryBrush/SurfaceBrush…، وتبديل
            // نسخة App وحدها كان يترك تلك الصفحات فاتحة في
            // الداكن. نمشي موارد التطبيق وكل نافذة مفتوحة
            // وشجرتها البصرية (موارد كل عنصر ومدمجاتها).
            var seen = new HashSet<ResourceDictionary>();
            var replaced = new Dictionary<SolidColorBrush, SolidColorBrush>(
                ReferenceEqualityComparer.Instance);
            if (Application.Current?.Resources is { } resources)
                ApplyToDictionary(resources, resources,
                    palette, seen, replaced);
            if (Application.Current != null)
            {
                foreach (Window window in Application.Current.Windows)
                    ApplyToElement(window, palette, seen, replaced);
            }
            ApplySystemColorBrushes(palette);
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        // قوالب WPF الافتراضية (جدول/قائمة/قائمة منسدلة/
        // تقويم/شريط تمرير وعلامة DatePicker المائية) تقرأ
        // فرش SystemColors لا رموزنا؛ تجاوزها في موارد
        // التطبيق (معرّفة في ShellStyles) وتبديل لونها هنا
        // من اللوحة نفسها يجعلها تتبع الثيم الواحد بدل ألوان
        // ويندوز الفاتحة الثابتة في الداكن. في التباين العالي
        // اللوحة نفسها مشتقة من ألوان النظام فلا دهس لإعداد
        // الإتاحة.
        private static readonly (ResourceKey Key, string Token)[]
            SystemBrushTokens =
            {
                (SystemColors.WindowBrushKey, "UiSurfaceBrush"),
                (SystemColors.WindowTextBrushKey, "UiTextBrush"),
                (SystemColors.ControlBrushKey, "UiSurfaceAltBrush"),
                (SystemColors.ControlTextBrushKey, "UiTextBrush"),
                (SystemColors.ControlDarkBrushKey, "UiBorderStrongBrush"),
                (SystemColors.ControlDarkDarkBrushKey, "UiBorderStrongBrush"),
                (SystemColors.ControlLightBrushKey, "UiBorderBrush"),
                (SystemColors.ControlLightLightBrushKey, "UiSurfaceBrush"),
                (SystemColors.HighlightBrushKey, "UiSelectedBrush"),
                (SystemColors.HighlightTextBrushKey, "UiOnColorBrush"),
                (SystemColors.InactiveSelectionHighlightBrushKey,
                    "UiInactiveSelectionBrush"),
                (SystemColors.InactiveSelectionHighlightTextBrushKey,
                    "UiTextBrush"),
                (SystemColors.GrayTextBrushKey, "UiPlaceholderBrush"),
                (SystemColors.MenuBrushKey, "UiSurfaceBrush"),
                (SystemColors.MenuTextBrushKey, "UiTextBrush"),
                (SystemColors.MenuHighlightBrushKey, "UiHoverBrush"),
                (SystemColors.InfoBrushKey, "UiInfoSoftBrush"),
                (SystemColors.InfoTextBrushKey, "UiTextBrush"),
                (SystemColors.ActiveBorderBrushKey, "UiBorderStrongBrush"),
                (SystemColors.InactiveBorderBrushKey, "UiBorderBrush"),
                (SystemColors.ScrollBarBrushKey, "UiSurfaceAltBrush"),
                (SystemColors.AppWorkspaceBrushKey,
                    "UiContentBackgroundBrush"),
                (SystemColors.DesktopBrushKey, "UiContentBackgroundBrush"),
                (SystemColors.ActiveCaptionBrushKey, "UiHeaderBrush"),
                (SystemColors.ActiveCaptionTextBrushKey,
                    "UiHeaderTextBrush"),
                (SystemColors.InactiveCaptionBrushKey, "UiSurfaceAltBrush"),
                (SystemColors.InactiveCaptionTextBrushKey,
                    "UiTextSecondaryBrush"),
                (SystemColors.GradientActiveCaptionBrushKey, "UiHeaderBrush"),
                (SystemColors.GradientInactiveCaptionBrushKey,
                    "UiSurfaceAltBrush"),
                (SystemColors.HotTrackBrushKey, "UiPrimaryTextBrush"),
            };

        private static void ApplySystemColorBrushes(
            IReadOnlyDictionary<string, string> palette)
        {
            if (Application.Current?.Resources is not { } resources)
                return;
            foreach (var (key, token) in SystemBrushTokens)
            {
                if (!palette.TryGetValue(token, out string? hex))
                    continue;
                var color = ParseColor(hex);
                if (resources[key] is SolidColorBrush brush)
                {
                    if (!brush.IsFrozen)
                        brush.Color = color;
                    else
                        resources[key] =
                            LiveBrush("SystemColor:" + token, color);
                }
                else
                    resources[key] =
                        LiveBrush("SystemColor:" + token, color);
            }
        }

        private static void ApplyToElement(
            DependencyObject node,
            IReadOnlyDictionary<string, string> palette,
            HashSet<ResourceDictionary> seen,
            Dictionary<SolidColorBrush, SolidColorBrush> replaced)
        {
            if (node is FrameworkElement element)
            {
                if (element.Resources.Count
                    + element.Resources.MergedDictionaries.Count > 0)
                    ApplyToDictionary(element.Resources,
                        element.Resources, palette, seen, replaced);
                SwapFrozenLocalValues(element, replaced);
            }
            int children = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < children; i++)
                ApplyToElement(VisualTreeHelper.GetChild(node, i),
                    palette, seen, replaced);
        }

        // قيمة محلية أخذت الفرشاة المتجمدة بـStaticResource
        // عند التحميل: استبدال مدخل القاموس وحده لا يصلها،
        // فننقلها إلى الفرشاة الحية نفسها. قيم الأنماط لا
        // تُلمس هنا حتى لا تنكسر محفزات المرور/الضغط.
        private static void SwapFrozenLocalValues(
            FrameworkElement element,
            Dictionary<SolidColorBrush, SolidColorBrush> replaced)
        {
            if (replaced.Count == 0)
                return;
            var swaps = new List<(DependencyProperty Property,
                SolidColorBrush Brush)>();
            LocalValueEnumerator local =
                element.GetLocalValueEnumerator();
            while (local.MoveNext())
            {
                LocalValueEntry entry = local.Current;
                if (!entry.Property.ReadOnly
                    && entry.Value is SolidColorBrush brush
                    && replaced.TryGetValue(brush, out var live))
                    swaps.Add((entry.Property, live));
            }
            foreach (var (property, brush) in swaps)
            {
                try { element.SetValue(property, brush); }
                catch { /* خاصية ترفض: تبقى على لونها الحالي */ }
            }
        }

        private static void ApplyToDictionary(
            ResourceDictionary dict,
            ResourceDictionary fallback,
            IReadOnlyDictionary<string, string> palette,
            HashSet<ResourceDictionary> seen,
            Dictionary<SolidColorBrush, SolidColorBrush> replaced)
        {
            if (!seen.Add(dict))
                return;
            foreach (var (key, hex) in palette)
            {
                // رموز *Color المرافقة: فرش SystemColors في
                // ShellStyles لونها DynamicResource على
                // UiSurfaceBrushColor وأخواتها، وتبديل الفرشاة
                // وحدها كان يترك اللون فاتحًا فتطلع القوائم
                // المنسدلة فاتحة في الداكن بنص فاتح لا يُقرأ.
                string colorKey = key + "Color";
                if (dict.Contains(colorKey)
                    && dict[colorKey] is Color)
                {
                    try { dict[colorKey] = ParseColor(hex); }
                    catch
                    {
                        try { fallback[colorKey] = ParseColor(hex); }
                        catch { }
                    }
                }
                if (!dict.Contains(key)
                    || dict[key] is not SolidColorBrush brush)
                    continue;
                var color = ParseColor(hex);
                if (LiveBrushes.TryGetValue(key, out var live)
                    && ReferenceEquals(brush, live.Brush))
                {
                    live.Holder.Value = color;
                    continue;
                }
                if (!brush.IsFrozen)
                {
                    brush.Color = color;
                    continue;
                }
                // متجمدة: لا تُبدَّل في مكانها أبدًا، فتُستبدل
                // بالحية في قاموسها؛ وإن كان القاموس مدمجًا
                // للقراءة فقط فالتجاوز في قاموس الأب (يسبق
                // المدمج في البحث) يحقق النتيجة نفسها.
                SolidColorBrush liveBrush = LiveBrush(key, color);
                replaced[brush] = liveBrush;
                try { dict[key] = liveBrush; }
                catch
                {
                    try { fallback[key] = liveBrush; }
                    catch { /* قاموس مغلق: تبقى النسخة الحالية */ }
                }
            }
            foreach (var merged in dict.MergedDictionaries)
                ApplyToDictionary(merged, dict,
                    palette, seen, replaced);
        }

        private static Color ParseColor(string hex) =>
            (Color)ColorConverter.ConvertFromString(hex);

        private static string Hex(Color c) =>
            $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        /// <summary>
        /// لوحة التباين العالي: كل مفتاح معروف يُسند لدور نظامي
        /// (نافذة/نصها/تمييز/نص التمييز/رمادي معطّل) فلا يبقى
        /// لون هوية فوق إعداد إتاحة ويندوز.
        /// </summary>
        internal static IReadOnlyDictionary<string, string>
            BuildHighContrastPalette(string window, string windowText,
                string highlight, string highlightText, string grayText)
        {
            var palette = new Dictionary<string, string>();
            foreach (string key in LightPalette.Keys)
            {
                palette[key] =
                    // معطّل ونص إرشادي: رمادي النظام نفسه
                    key.Contains("Disabled")
                        || key.Contains("Placeholder") ? grayText
                    // نص فوق لون صلب/ترويسة: نص التمييز،
                    // ونصوص الحالة فوق الترويسة نص النافذة
                    // (الترويسة نفسها سطح نافذة في هذا الوضع)
                    : key.Contains("OnColor")
                        || key.Contains("OnPrimary") ? highlightText
                    : key.Contains("OnHeader")
                        || key.Contains("HeaderText")
                        || key.Contains("SidebarText") ? windowText
                    // تحديد وتركيز وأزرار صلبة: لون التمييز
                    : key.Contains("Focus")
                        || key.Contains("Button")
                        || key is "UiSelectedBrush" or "UiPrimaryBrush"
                            or "UiPrimaryHoverBrush"
                            or "UiPrimaryPressedBrush"
                            or "UiSuccessBrush" or "UiDangerBrush"
                            or "UiWarningBrush" or "UiPurpleBrush"
                            or "UiTealBrush" or "ShellPrimaryBrush"
                            or "ShellPrimaryHoverBrush"
                            or "ShellPrimaryPressedBrush"
                            or "ShellNavyActiveBrush" or "PrimaryBrush"
                            or "PrimaryDarkBrush" or "AccentColor"
                            or "AccentBrush" or "InfoBrush"
? highlight
                    // أسطح وخلفيات ناعمة وتحديد غير نشط: النافذة
                    : key.Contains("Background")
                        || key.Contains("Surface")
                        || key.Contains("Soft")
                        || key.Contains("Hover")
                        || key.Contains("Input")
                        || key.Contains("Content")
                        || key.Contains("InactiveSelection")
                        || key.Contains("Card")
                        || key.Contains("HeaderBrush")
                        || key.Contains("Navy") ? window
                    // نصوص وحدود وحالات نصية: نص النافذة
                    : windowText;
            }
            return palette;
        }

        private static bool _reapplyQueued;

        /// <summary>
        /// صفحة/حوار جديد دمج قاموس أنماط محليًا (CommonStyles)
        /// بعد تبديل الثيم: فرشاته وُلدت فاتحة. يُستدعى مركزيًا
        /// عند تحميل أي عنصر له موارد مدمجة، ويُجمَّع في إعادة
        /// تطبيق واحدة مؤجلة حتى لا نمشي الشجرة لكل عنصر.
        /// </summary>
        public static void ScheduleReapplyForNewContent()
        {
            if (_reapplyQueued || Application.Current == null)
                return;
            _reapplyQueued = true;
            Application.Current.Dispatcher.BeginInvoke(
                DispatcherPriority.Background, new Action(() =>
                {
                    _reapplyQueued = false;
                    Apply();
                }));
        }

        /// <summary>
        /// فرشاة رمز دلالي من موارد التطبيق للحوارات المنشأة
        /// برمجيًا — نفس النسخة التي يبدّلها الثيم، فلا لون
        /// صلب في الكود. غياب المفتاح خطأ برمجي يظهر فورًا.
        /// </summary>
        public static SolidColorBrush Brush(string key) =>
            Application.Current?.TryFindResource(key) as SolidColorBrush
            ?? throw new InvalidOperationException(
                $"رمز الثيم غير موجود: {key}");

        // قاعدة الباشمهندس 2026-12-27: خلفية داكنة = أي نص أبيض،
        // ووضع فاتح = أي نص أسود (عدا نص فوق خلفية ملونة/ترويسة
        // داكنة فهو أبيض في الوضعين).
        // المفاتيح: رموز Ui* الدلالية + Shell* + مفاتيح App/CommonStyles
        // القديمة وأسماء فرش محلية في صفحات بعينها — كلها تُبدَّل معًا
        // فلا تبقى جزيرة فاتحة في الداكن. تباين نص خلايا الجداول ≥ 7:1 على كل خلفياتها
        // (سطح/بديل/مرور/تحديد/تحديد غير نشط)، وبقية النصوص
        // ≥ 4.5:1، والحدود المعرّفة لعنصر والتركيز ≥ 3:1،
        // والنص الإرشادي ≥ 4.5:1 — محسوبة في تقرير الموجة.
        // هوية واحدة: Ui* وShell* والمفاتيح القديمة قيمها متطابقة
        // دلاليًا (محتوى/سطح/نص/حد) فلا تبدو الرئيسية برنامجًا
        // والداخلية برنامجًا آخر؛ الكحلي للترويسة والشريط الجانبي
        // فقط، لا خلفية صفحة/بطاقة/حقل/صف جدول. نصوص الحالة فوق
        // الكحلي لها رموز Ui*OnHeaderBrush الفاتحة في الوضعين.
        public static readonly IReadOnlyDictionary<string, string> DarkPalette =
            new Dictionary<string, string>
            {
                ["UiSurfaceBrush"] = "#16222F",
                ["UiSurfaceAltBrush"] = "#1B2A3C",
                ["UiContentBackgroundBrush"] = "#0E1622",
                ["UiMutedBackgroundBrush"] = "#1E2E42",
                ["UiInputBackgroundBrush"] = "#101C2A",
                ["UiHoverBrush"] = "#1D3552",
                ["UiSelectedBrush"] = "#1D6FD1",
                ["UiSelectedSoftBrush"] = "#1D3552",
                ["UiTextBrush"] = "#FFFFFF",
                ["UiTextSecondaryBrush"] = "#FFFFFF",
                ["UiTextMutedBrush"] = "#FFFFFF",
                ["UiBorderBrush"] = "#2A3A4D",
                ["UiBorderStrongBrush"] = "#7E97B0",
                ["UiHeaderBrush"] = "#0B1D31",
                ["UiHeaderTextBrush"] = "#FFFFFF",
                ["UiOnColorBrush"] = "#FFFFFF",
                ["UiPrimaryBrush"] = "#1D6FD1",
                ["UiPrimaryHoverBrush"] = "#2470C4",
                ["UiPrimaryPressedBrush"] = "#1D6FD1",
                ["UiPrimaryTextBrush"] = "#FFFFFF",
                ["UiInfoSoftBrush"] = "#17324F",
                ["UiSuccessBrush"] = "#1E8449",
                ["UiSuccessTextBrush"] = "#FFFFFF",
                ["UiSuccessSoftBrush"] = "#123527",
                ["UiDangerBrush"] = "#C0392B",
                ["UiDangerTextBrush"] = "#FFFFFF",
                ["UiDangerSoftBrush"] = "#3A1E22",
                ["UiWarningBrush"] = "#935F0A",
                ["UiWarningTextBrush"] = "#FFFFFF",
                ["UiWarningSoftBrush"] = "#3A2E14",
                ["UiPurpleBrush"] = "#7D3C98",
                ["UiPurpleTextBrush"] = "#FFFFFF",
                ["UiPurpleSoftBrush"] = "#2C1E3A",
                ["UiTealBrush"] = "#117A65",
                ["UiTealTextBrush"] = "#FFFFFF",
                ["UiTealSoftBrush"] = "#12332E",
                ["UiNeutralButtonBrush"] = "#43576E",
                ["UiDisabledTextBrush"] = "#FFFFFF",
                ["UiFocusBrush"] = "#6FB1F2",
                ["UiShadowBrush"] = "#000000",
                ["UiPlaceholderBrush"] = "#FFFFFF",
                ["UiInactiveSelectionBrush"] = "#26374D",
                ["UiNeutralButtonHoverBrush"] = "#52687F",
                ["UiDangerHoverBrush"] = "#A93226",
                ["UiSuccessHoverBrush"] = "#196F3D",
                ["UiWarningHoverBrush"] = "#7A4E08",
                ["UiPurpleHoverBrush"] = "#652E7E",
                ["UiTealHoverBrush"] = "#0B5748",
                ["UiPrimaryOnHeaderBrush"] = "#FFFFFF",
                ["UiSuccessOnHeaderBrush"] = "#FFFFFF",
                ["UiWarningOnHeaderBrush"] = "#FFFFFF",
                ["UiDangerOnHeaderBrush"] = "#FFFFFF",
                ["ShellContentBackgroundBrush"] = "#0E1622",
                ["ShellSurfaceBrush"] = "#16222F",
                ["ShellBorderBrush"] = "#2A3A4D",
                ["ShellTextBrush"] = "#FFFFFF",
                ["ShellTextSecondaryBrush"] = "#FFFFFF",
                ["ShellPrimarySoftBrush"] = "#17324F",
                ["ShellAttentionSoftBrush"] = "#3A2E14",
                ["ShellNavyBrush"] = "#081A2E",
                ["ShellNavyDeepBrush"] = "#051221",
                ["ShellNavyHoverBrush"] = "#102C4A",
                ["ShellNavyActiveBrush"] = "#1D6FD1",
                ["ShellSidebarTextBrush"] = "#FFFFFF",
                ["ShellSidebarMutedBrush"] = "#FFFFFF",
                ["ShellPrimaryBrush"] = "#1D6FD1",
                ["ShellPrimaryHoverBrush"] = "#2470C4",
                ["ShellPrimaryPressedBrush"] = "#1D6FD1",
                ["ShellAttentionBrush"] = "#FFFFFF",
                ["ShellDangerBrush"] = "#FFFFFF",
                ["ShellSuccessBrush"] = "#FFFFFF",
                ["ShellFocusBrush"] = "#6FB1F2",
                ["LightGrayBackground"] = "#1B2A3C",
                ["PrimaryBackgroundColor"] = "#0E1622",
                ["SecondaryBackgroundColor"] = "#16222F",
                ["DarkTextColor"] = "#FFFFFF",
                ["LightTextColor"] = "#FFFFFF",
                ["BorderColor"] = "#2A3A4D",
                ["AccentColor"] = "#1D6FD1",
                ["ButtonHoverColor"] = "#2470C4",
                ["ButtonPressColor"] = "#1D6FD1",
                ["SecondaryButtonColor"] = "#43576E",
                ["SecondaryButtonHoverColor"] = "#52687F",
                ["DangerButtonColor"] = "#C0392B",
                ["DangerButtonHoverColor"] = "#A93226",
                ["SuccessButtonColor"] = "#1E8449",
                ["SuccessButtonHoverColor"] = "#196F3D",
                ["PrimaryBrush"] = "#1D6FD1",
                ["PrimaryDarkBrush"] = "#0A4FB4",
                ["PrimaryLightBrush"] = "#1D3552",
                ["AccentBrush"] = "#7D3C98",
                ["BackgroundBrush"] = "#0E1622",
                ["SurfaceBrush"] = "#16222F",
                ["OnPrimaryBrush"] = "#FFFFFF",
                ["OnSurfaceBrush"] = "#FFFFFF",
                ["TextSecondaryBrush"] = "#FFFFFF",
                ["SuccessBrush"] = "#1E8449",
                ["WarningBrush"] = "#935F0A",
                ["ErrorBrush"] = "#C0392B",
                ["InfoBrush"] = "#1D6FD1",
                ["BorderColorBrush"] = "#2A3A4D",
                ["ButtonHoverColorBrush"] = "#2470C4",
                ["ButtonPressColorBrush"] = "#1D6FD1",
                ["SuccessButtonColorBrush"] = "#1E8449",
                ["SuccessButtonHoverColorBrush"] = "#196F3D",
                ["SecondaryButtonColorBrush"] = "#43576E",
                ["SecondaryButtonHoverColorBrush"] = "#52687F",
                ["DangerButtonColorBrush"] = "#C0392B",
                ["DangerButtonHoverColorBrush"] = "#A93226",
            };

        public static readonly IReadOnlyDictionary<string, string> LightPalette =
            new Dictionary<string, string>
            {
                ["UiSurfaceBrush"] = "#FFFFFF",
                ["UiSurfaceAltBrush"] = "#EEF3F9",
                ["UiContentBackgroundBrush"] = "#F4F7FB",
                ["UiMutedBackgroundBrush"] = "#E3EBF4",
                ["UiInputBackgroundBrush"] = "#FFFFFF",
                ["UiHoverBrush"] = "#E8F1FC",
                ["UiSelectedBrush"] = "#0A4A94",
                ["UiSelectedSoftBrush"] = "#D6EAF8",
                ["UiTextBrush"] = "#000000",
                ["UiTextSecondaryBrush"] = "#000000",
                ["UiTextMutedBrush"] = "#000000",
                ["UiBorderBrush"] = "#DCE5F0",
                ["UiBorderStrongBrush"] = "#5F7A94",
                ["UiHeaderBrush"] = "#0A2540",
                ["UiHeaderTextBrush"] = "#FFFFFF",
                ["UiOnColorBrush"] = "#FFFFFF",
                ["UiPrimaryBrush"] = "#0B5ED7",
                ["UiPrimaryHoverBrush"] = "#0A4FB4",
                ["UiPrimaryPressedBrush"] = "#08428F",
                ["UiPrimaryTextBrush"] = "#000000",
                ["UiInfoSoftBrush"] = "#E8F1FC",
                ["UiSuccessBrush"] = "#1E8449",
                ["UiSuccessTextBrush"] = "#000000",
                ["UiSuccessSoftBrush"] = "#EAFAF1",
                ["UiDangerBrush"] = "#C0392B",
                ["UiDangerTextBrush"] = "#000000",
                ["UiDangerSoftBrush"] = "#FDEDEC",
                ["UiWarningBrush"] = "#935F0A",
                ["UiWarningTextBrush"] = "#000000",
                ["UiWarningSoftBrush"] = "#FEF9E7",
                ["UiPurpleBrush"] = "#7D3C98",
                ["UiPurpleTextBrush"] = "#000000",
                ["UiPurpleSoftBrush"] = "#F4ECF7",
                ["UiTealBrush"] = "#117A65",
                ["UiTealTextBrush"] = "#000000",
                ["UiTealSoftBrush"] = "#E8F8F5",
                ["UiNeutralButtonBrush"] = "#52687F",
                ["UiDisabledTextBrush"] = "#000000",
                ["UiFocusBrush"] = "#0B5ED7",
                ["UiShadowBrush"] = "#10233B",
                ["UiPlaceholderBrush"] = "#000000",
                ["UiInactiveSelectionBrush"] = "#D9E2EC",
                ["UiNeutralButtonHoverBrush"] = "#354A5F",
                ["UiDangerHoverBrush"] = "#A93226",
                ["UiSuccessHoverBrush"] = "#196F3D",
                ["UiWarningHoverBrush"] = "#7A4E08",
                ["UiPurpleHoverBrush"] = "#652E7E",
                ["UiTealHoverBrush"] = "#0B5748",
                ["UiPrimaryOnHeaderBrush"] = "#FFFFFF",
                ["UiSuccessOnHeaderBrush"] = "#FFFFFF",
                ["UiWarningOnHeaderBrush"] = "#FFFFFF",
                ["UiDangerOnHeaderBrush"] = "#FFFFFF",
                ["ShellContentBackgroundBrush"] = "#F4F7FB",
                ["ShellSurfaceBrush"] = "#FFFFFF",
                ["ShellBorderBrush"] = "#DCE5F0",
                ["ShellTextBrush"] = "#000000",
                ["ShellTextSecondaryBrush"] = "#000000",
                ["ShellPrimarySoftBrush"] = "#E8F1FC",
                ["ShellAttentionSoftBrush"] = "#FDF3DC",
                ["ShellNavyBrush"] = "#FFFFFF",
                ["ShellNavyDeepBrush"] = "#FFFFFF",
                ["ShellNavyHoverBrush"] = "#E8F1FC",
                ["ShellNavyActiveBrush"] = "#0B5ED7",
                ["ShellSidebarTextBrush"] = "#000000",
                ["ShellSidebarMutedBrush"] = "#000000",
                ["ShellPrimaryBrush"] = "#0B5ED7",
                ["ShellPrimaryHoverBrush"] = "#0A4FB4",
                ["ShellPrimaryPressedBrush"] = "#08428F",
                ["ShellAttentionBrush"] = "#000000",
                ["ShellDangerBrush"] = "#000000",
                ["ShellSuccessBrush"] = "#000000",
                ["ShellFocusBrush"] = "#0B5ED7",
                ["LightGrayBackground"] = "#EEF3F9",
                ["PrimaryBackgroundColor"] = "#F4F7FB",
                ["SecondaryBackgroundColor"] = "#FFFFFF",
                ["DarkTextColor"] = "#000000",
                ["LightTextColor"] = "#000000",
                ["BorderColor"] = "#DCE5F0",
                ["AccentColor"] = "#0B5ED7",
                ["ButtonHoverColor"] = "#0A4FB4",
                ["ButtonPressColor"] = "#08428F",
                ["SecondaryButtonColor"] = "#52687F",
                ["SecondaryButtonHoverColor"] = "#354A5F",
                ["DangerButtonColor"] = "#C0392B",
                ["DangerButtonHoverColor"] = "#A93226",
                ["SuccessButtonColor"] = "#1E8449",
                ["SuccessButtonHoverColor"] = "#196F3D",
                ["PrimaryBrush"] = "#0B5ED7",
                ["PrimaryDarkBrush"] = "#08428F",
                ["PrimaryLightBrush"] = "#D6EAF8",
                ["AccentBrush"] = "#7D3C98",
                ["BackgroundBrush"] = "#F4F7FB",
                ["SurfaceBrush"] = "#FFFFFF",
                ["OnPrimaryBrush"] = "#FFFFFF",
                ["OnSurfaceBrush"] = "#000000",
                ["TextSecondaryBrush"] = "#000000",
                ["SuccessBrush"] = "#1E8449",
                ["WarningBrush"] = "#935F0A",
                ["ErrorBrush"] = "#C0392B",
                ["InfoBrush"] = "#0B5ED7",
                ["BorderColorBrush"] = "#DCE5F0",
                ["ButtonHoverColorBrush"] = "#0A4FB4",
                ["ButtonPressColorBrush"] = "#08428F",
                ["SuccessButtonColorBrush"] = "#1E8449",
                ["SuccessButtonHoverColorBrush"] = "#196F3D",
                ["SecondaryButtonColorBrush"] = "#52687F",
                ["SecondaryButtonHoverColorBrush"] = "#354A5F",
                ["DangerButtonColorBrush"] = "#C0392B",
                ["DangerButtonHoverColorBrush"] = "#A93226",
            };
    }
}
