// WindowStateService.cs
// توريث حالة النافذة الرئيسية عبر التنقل: كل صفحة في البرنامج نافذة
// مستقلة تُفتح وتُغلق مكان سابقتها، فبدون توريث صريح تسقط حالة
// التكبير والحجم والموضع مع كل انتقال وتعود الوجهة لحجم XAML الثابت
// في منتصف الشاشة.
//
// الإصلاح السابق (50d6d9f) اكتفى بتذكّر علم «مكبّرة» عبر StateChanged
// يُربط عند Loaded ويُطبَّق عند Loaded: لم يلتقط حجم/موضع الحالة
// العادية أصلًا، ولم يُحفظ عبر التشغيل، وكان يتلوث من أي حوار قابل
// لتغيير الحجم (يُكبِّر الحوارات، واستعادتها تصفّر العلم)، وHomePage
// كانت تفرض Normal في منشئها. هنا الالتقاط صريح من النافذة المغادرة
// لحظة التنقل، والتطبيق على الوجهة قبل Show، مع شبكة أمان عند Loaded
// للمسارات التي لم تمر بالمساعد، وحفظ في الإعدادات الموحدة عند
// التنقل/الإغلاق فقط (لا عند كل Resize).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>حالة نافذة رئيسية قابلة للتوريث (بلا تصغير: التصغير ليس وجهة تنقل).</summary>
    public enum WindowPlacementState
    {
        Normal,
        Maximized
    }

    /// <summary>حدود نافذة في إحداثيات الشاشة (DIP كما في WPF).</summary>
    public readonly record struct WindowBounds(double Left, double Top, double Width, double Height)
    {
        public bool IsValid =>
            double.IsFinite(Left) && double.IsFinite(Top) &&
            double.IsFinite(Width) && double.IsFinite(Height) &&
            Width > 0 && Height > 0;
    }

    /// <summary>
    /// لقطة موضع نافذة رئيسية: الحالة + حدود الاستعادة (الحجم/الموضع في
    /// الحالة العادية، حتى وهي مكبّرة، ليعود إليها فك التكبير).
    /// </summary>
    public readonly record struct WindowPlacement(
        WindowPlacementState State,
        WindowBounds? RestoreBounds)
    {
        public bool IsMaximized => State == WindowPlacementState.Maximized;
    }

    /// <summary>
    /// منطق نقي بلا WPF فعلي، قابل للاختبار مباشرة: الالتقاط، التقييد
    /// داخل الشاشة، قرار التوريث، والتحويل من/إلى قيم الإعدادات.
    /// </summary>
    public static class WindowPlacementLogic
    {
        /// <summary>
        /// بناء لقطة من حالة نافذة مغادرة. عند التكبير/التصغير الحدود
        /// الحالية ليست حدود الاستعادة، فتُستخدم RestoreBounds إن صلحت.
        /// </summary>
        public static WindowPlacement Capture(
            bool isMaximized,
            bool isMinimized,
            WindowBounds currentBounds,
            WindowBounds? restoreBounds)
        {
            WindowBounds? validRestore =
                restoreBounds is { IsValid: true } r ? r : null;

            if (isMaximized)
                return new WindowPlacement(WindowPlacementState.Maximized, validRestore);

            if (isMinimized)
            {
                // حدود المصغّرة قيم خارج الشاشة لا تصلح وجهة؛ الاستعادة أولًا
                return new WindowPlacement(
                    WindowPlacementState.Normal,
                    validRestore ?? (currentBounds.IsValid ? currentBounds : null));
            }

            return new WindowPlacement(
                WindowPlacementState.Normal,
                currentBounds.IsValid ? currentBounds : validRestore);
        }

        /// <summary>
        /// تقييد الحدود داخل منطقة الشاشة المتاحة مع احترام الحد الأدنى
        /// لحجم الوجهة: لا أكبر من الشاشة، ولا موضع يخرجها كلها/جزئيًا
        /// خارجها (مثل شاشة ثانية لم تعد موجودة).
        /// </summary>
        public static WindowBounds ClampToArea(
            WindowBounds bounds,
            WindowBounds area,
            double minWidth,
            double minHeight)
        {
            double width = Math.Max(bounds.Width, PositiveOrZero(minWidth));
            double height = Math.Max(bounds.Height, PositiveOrZero(minHeight));
            double left = bounds.Left;
            double top = bounds.Top;

            if (area.IsValid)
            {
                width = Math.Min(width, area.Width);
                height = Math.Min(height, area.Height);
                left = Math.Clamp(left, area.Left, area.Left + area.Width - width);
                top = Math.Clamp(top, area.Top, area.Top + area.Height - height);
            }

            return new WindowBounds(left, top, width, height);
        }

        /// <summary>
        /// هل ترث هذه النافذة حالة النافذة الرئيسية؟ الصفحات الرئيسية
        /// فقط، وبلا Owner (الحوار المملوك — حتى لو كان من نوع صفحة
        /// رئيسية كتقارير المواقع/التقرير المخصص — لا يُفرض عليه شيء)،
        /// وقابلة لتغيير الحجم (شاشة الدخول والرسائل NoResize خارجًا).
        /// </summary>
        public static bool ShouldInherit(
            bool isMainPageType, bool hasOwner, bool canResize) =>
            isMainPageType && !hasOwner && canResize;

        /// <summary>لقطة من قيم الإعدادات المحفوظة، أو null إن لم تُحفظ بعد/فسدت.</summary>
        public static WindowPlacement? FromSettings(
            bool saved, bool maximized,
            double left, double top, double width, double height)
        {
            if (!saved)
                return null;

            var bounds = new WindowBounds(left, top, width, height);
            return new WindowPlacement(
                maximized ? WindowPlacementState.Maximized : WindowPlacementState.Normal,
                bounds.IsValid ? bounds : null);
        }

        private static double PositiveOrZero(double value) =>
            double.IsFinite(value) && value > 0 ? value : 0;
    }

    /// <summary>
    /// خدمة توريث حالة النافذة الرئيسية: التقاط من المغادرة، تطبيق على
    /// الوجهة قبل إظهارها، حفظ آخر حالة في الإعدادات الموحدة، وشبكة
    /// أمان للمسارات التي تفتح صفحة رئيسية دون المرور بالمساعد.
    /// </summary>
    public static class WindowStateService
    {
        // أنواع الصفحات الرئيسية (نوافذ التنقل الكاملة) بالاسم الكامل.
        // الحوارات ونوافذ الاختيار/الرسائل ليست هنا عمدًا فلا يمسّها شيء.
        private static readonly HashSet<string> MainPageTypeNames = new()
        {
            "SimpleAccountingAppNew.HomePage",
            "SimpleAccountingAppNew.AccountsForm",
            "SimpleAccountingAppNew.ClientsSummaryPage",
            "SimpleAccountingAppNew.DashboardPage",
            "SimpleAccountingAppNew.ClientsPage",
            "SimpleAccountingAppNew.SuppliersPage",
            "SimpleAccountingAppNew.PurchaseInvoicesPage",
            "SimpleAccountingAppNew.SupplierPaymentsPage",
            "SimpleAccountingAppNew.SupplierAccountStatementPage",
            "SimpleAccountingAppNew.TreasuryWindow",
            "SimpleAccountingAppNew.OfficeAccountsForm",
            "SimpleAccountingAppNew.EmployeesPage",
            "SimpleAccountingAppNew.UserManagementPage",
            "SimpleAccountingAppNew.ExcelFilesPage",
            "SimpleAccountingAppNew.NotificationsWindow",
            "SimpleAccountingAppNew.ProfessionalContractsWindow",
            "SimpleAccountingAppNew.Views.ReportsCenterWindow",
            "SimpleAccountingAppNew.Views.AdvancedReportsWindow",
            "SimpleAccountingAppNew.Views.CustomReportWindow",
            "SimpleAccountingAppNew.Views.TreasuryReportsPage",
            "SimpleAccountingAppNew.Views.TreasuryHistoryWindow",
            "SimpleAccountingAppNew.Views.BackupRestoreWindow",
            "SimpleAccountingAppNew.Views.ExportAuditWindow",
            "SimpleAccountingAppNew.Views.Workflow.WorkflowDashboard",
            "SimpleAccountingAppNew.Views.SiteManagement.SiteManagementPage",
            "SimpleAccountingAppNew.Views.SiteManagement.SiteReportsWindow",
        };

        // النوافذ التي رُبط عليها حفظ الإغلاق، حتى لا يتكرر الربط
        private static readonly ConditionalWeakTable<Window, object> Tracked = new();

        private static WindowPlacement? _lastPlacement;
        private static WindowPlacement? _lastPersisted;

        /// <summary>آخر لقطة معروفة (من تنقل/إغلاق/إعدادات محفوظة).</summary>
        public static WindowPlacement? LastPlacement => _lastPlacement;

        public static bool IsMainPage(Window window) =>
            WindowPlacementLogic.ShouldInherit(
                MainPageTypeNames.Contains(window.GetType().FullName ?? string.Empty),
                window.Owner != null,
                window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip);

        /// <summary>
        /// استعادة آخر حالة محفوظة عند بدء التشغيل لتطبَّق على أول نافذة
        /// رئيسية. فشل قراءة الإعدادات لا يمنع التشغيل أبدًا.
        /// </summary>
        public static void RestorePersisted()
        {
            try
            {
                AppSettings settings = UnifiedSettingsStore.Load();
                WindowPlacement? placement = WindowPlacementLogic.FromSettings(
                    settings.MainWindowStateSaved,
                    settings.MainWindowMaximized,
                    settings.MainWindowLeft,
                    settings.MainWindowTop,
                    settings.MainWindowWidth,
                    settings.MainWindowHeight);
                if (placement != null)
                {
                    _lastPlacement = placement;
                    _lastPersisted = placement;
                }
            }
            catch
            {
                // إعدادات تالفة/غير مقروءة: نبدأ بحجم XAML الافتراضي
            }
        }

        /// <summary>التقاط لقطة نافذة قائمة (المغادرة عادة).</summary>
        public static WindowPlacement Capture(Window window)
        {
            var current = new WindowBounds(
                window.Left, window.Top, window.ActualWidth, window.ActualHeight);
            // قبل أول إظهار ActualWidth/Height صفر؛ Width/Height المعلنة أصلح
            if (!current.IsValid)
                current = new WindowBounds(window.Left, window.Top, window.Width, window.Height);

            Rect restore = window.RestoreBounds;
            WindowBounds? restoreBounds = restore.IsEmpty
                ? null
                : new WindowBounds(restore.Left, restore.Top, restore.Width, restore.Height);

            return WindowPlacementLogic.Capture(
                window.WindowState == WindowState.Maximized,
                window.WindowState == WindowState.Minimized,
                current,
                restoreBounds);
        }

        /// <summary>
        /// تطبيق لقطة على وجهة قبل Show: مكبّرة تبقى مكبّرة (مع حدود
        /// استعادة صالحة لفك التكبير)، والعادية بنفس الحجم/الموضع مقيدًا
        /// داخل الشاشات الحالية وحدود الوجهة الدنيا. وضع ملء الشاشة
        /// (F11) يعلو على الكل كما كان.
        /// </summary>
        public static void Apply(Window destination, WindowPlacement placement)
        {
            if (destination.ResizeMode is ResizeMode.NoResize or ResizeMode.CanMinimize)
                return; // شاشة دخول/حوار ثابت: لا يُفرض عليه شيء

            if (App.IsFullScreen)
            {
                destination.WindowStyle = WindowStyle.None;
                destination.WindowState = WindowState.Maximized;
                return;
            }

            // خروج من ملء شاشة سابق ترك الأسلوب بلا إطار (HomePage مثلًا)
            if (destination.WindowStyle == WindowStyle.None)
                destination.WindowStyle = WindowStyle.SingleBorderWindow;

            if (placement.RestoreBounds is { IsValid: true } bounds)
            {
                WindowBounds clamped = WindowPlacementLogic.ClampToArea(
                    bounds, ScreenArea(), destination.MinWidth, destination.MinHeight);
                destination.WindowStartupLocation = WindowStartupLocation.Manual;
                destination.Left = clamped.Left;
                destination.Top = clamped.Top;
                destination.Width = clamped.Width;
                destination.Height = clamped.Height;
            }

            destination.WindowState = placement.IsMaximized
                ? WindowState.Maximized
                : WindowState.Normal;
        }

        /// <summary>
        /// التنقل المركزي بين صفحتين رئيسيتين: التقاط من الحالية، حفظ،
        /// تطبيق على الوجهة قبل Show، ثم إغلاق الحالية.
        /// captureFromCurrent=false لأول نافذة بعد الدخول (شاشة الدخول
        /// ليست مصدر حالة؛ تُستخدم آخر لقطة/المحفوظة).
        /// applyToDestination=false للخروج لشاشة الدخول (تُلتقط الحالة
        /// وتُحفظ ولا تُفرض على شاشة الدخول).
        /// </summary>
        public static async System.Threading.Tasks.Task Navigate(
            Window? current,
            Window destination,
            bool closeCurrent = true,
            bool captureFromCurrent = true,
            bool applyToDestination = true)
        {
            // حارس التغييرات غير المحفوظة (بند 8): التنقل بالجانبية/
            // الرئيسية لا يغادر نموذجًا متسخًا إلا بعد حفظ/تجاهل،
            // و«بقاء» يلغي التنقل قبل إظهار الوجهة أصلًا.
            if (closeCurrent && current != null &&
                !ReferenceEquals(current, destination) &&
                !await UnsavedChangesGuard.ConfirmLeaveAsync(current))
                return;

            WindowPlacement? placement = null;
            if (captureFromCurrent && current != null && !ReferenceEquals(current, destination))
            {
                placement = Capture(current);
                Remember(placement.Value);
            }
            else
            {
                placement = _lastPlacement;
            }

            if (applyToDestination && placement != null)
                Apply(destination, placement.Value);
            TrackMainWindow(destination);

            App.BeginWindowTransition();
            try
            {
                destination.Show();
                if (closeCurrent && current != null && !ReferenceEquals(current, destination))
                    current.Close();
            }
            finally
            {
                App.EndWindowTransition();
            }
        }

        /// <summary>التقاط حالة نافذة وحفظها دون تنقل (خروج/إغلاق).</summary>
        public static void CaptureAndPersist(Window window) =>
            Remember(Capture(window));

        /// <summary>
        /// شبكة أمان تُستدعى من App عند Loaded كل نافذة: صفحة رئيسية
        /// فُتحت دون المساعد (زر رئيسية/رجوع قديم، بحث شامل، صفحة
        /// ثانوية) ترث من أي صفحة رئيسية أخرى ما تزال مفتوحة — المغادرة
        /// لم تُغلق بعد لأن النمط Show ثم Close — وإلا من آخر لقطة.
        /// الحوارات المملوكة وثابتة الحجم وغير الرئيسية لا يمسّها شيء.
        /// </summary>
        public static void OnWindowLoaded(Window window)
        {
            // اختصارات لوحة المفاتيح المركزية (بند 10) لكل النوافذ،
            // لا للصفحات الرئيسية فقط — Ctrl+K من كل النوافذ.
            KeyboardShortcutService.Attach(window);

            if (!IsMainPage(window))
                return;

            TrackMainWindow(window);

            Window? source = FindOpenMainWindow(except: window);
            if (source != null)
            {
                WindowPlacement placement = Capture(source);
                Remember(placement);
                Apply(window, placement);
            }
            else if (_lastPlacement != null)
            {
                Apply(window, _lastPlacement.Value);
            }
        }

        // حفظ عند الإغلاق: تكبير ثم خروج من البرنامج/تسجيل خروج يبقى
        // محفوظًا للتشغيل التالي حتى دون تنقل وسيط.
        private static void TrackMainWindow(Window window)
        {
            if (Tracked.TryGetValue(window, out _))
                return;
            Tracked.Add(window, new object());

            window.Closing += (_, _) =>
            {
                // حوار مملوك من نوع صفحة رئيسية لا يكتب فوق حالة الرئيسية
                if (window.Owner == null &&
                    window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)
                {
                    CaptureAndPersist(window);
                }
            };
        }

        private static Window? FindOpenMainWindow(Window except)
        {
            Window? fallback = null;
            if (Application.Current == null)
                return null;

            foreach (Window candidate in Application.Current.Windows)
            {
                if (ReferenceEquals(candidate, except) || !IsMainPage(candidate))
                    continue;
                if (candidate.IsActive)
                    return candidate;
                fallback ??= candidate;
            }

            return fallback;
        }

        private static void Remember(WindowPlacement placement)
        {
            _lastPlacement = placement;
            Persist(placement);
        }

        // كتابة عند التنقل/الإغلاق فقط، وفقط إن تغيرت فعلًا؛ تحميل
        // طازج قبل الكتابة حتى لا ندهس إعدادات غيّرها المستخدم للتو،
        // وأي فشل لا يكسر التنقل.
        private static void Persist(WindowPlacement placement)
        {
            if (_lastPersisted == placement)
                return;

            try
            {
                AppSettings settings = UnifiedSettingsStore.Load();
                settings.MainWindowStateSaved = true;
                settings.MainWindowMaximized = placement.IsMaximized;
                if (placement.RestoreBounds is { IsValid: true } bounds)
                {
                    settings.MainWindowLeft = bounds.Left;
                    settings.MainWindowTop = bounds.Top;
                    settings.MainWindowWidth = bounds.Width;
                    settings.MainWindowHeight = bounds.Height;
                }

                UnifiedSettingsStore.Save(settings);
                _lastPersisted = placement;
            }
            catch
            {
                // الحفظ تحسين لا شرط: التنقل يتم على أي حال
            }
        }

        // منطقة كل الشاشات مجتمعة: نافذة على شاشة ثانية تبقى عليها،
        // ونافذة خارج الشاشات كلها (شاشة فُصلت) تُسحب للداخل.
        private static WindowBounds ScreenArea()
        {
            var virtualScreen = new WindowBounds(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);
            if (virtualScreen.IsValid)
                return virtualScreen;

            Rect work = SystemParameters.WorkArea;
            return new WindowBounds(work.Left, work.Top, work.Width, work.Height);
        }
    }
}
