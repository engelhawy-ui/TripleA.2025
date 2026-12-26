// ShellWindow.xaml.cs — هيكل الـShell الواحد بعد الدخول (W1).
//
// الشريط والقوائم والترويسة تستهلك ShellRouteRegistry وحده،
// والتنقل عبر ShellNavigationService بحارسَي الصلاحية
// والتغييرات، والمحتوى المستضاف/النوافذ القديمة عبر المصنع
// والمحوّل. لا بيانات وهمية: المستخدم والدور من الجلسة،
// والإصدار من version.json، وشارتا الإشعارات والتعارضات من
// خدمتيهما القائمتين، وغياب أي مصدر يخفي شارته لا يخترع رقمًا.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views.Shell
{
    public partial class ShellWindow : Window
    {
        /// <summary>نسخة الـShell الوحيدة المفتوحة إن وُجدت.</summary>
        public static ShellWindow? Current { get; private set; }

        private readonly LegacyWindowAdapter _adapter = new();
        private readonly ShellNavigationService _navigation;
        private bool _closingApproved;
        private bool _navigating;
        private bool _closed;
        private int _badgeSequence;
        private CancellationTokenSource? _badgeCancellation;

        // عدد شارة نهائي تزوده الرئيسية المستضافة (W2): تنبيهات
        // حية قابلة للتنفيذ + مخزّن غير مقروء ظاهر. غيابه يعني
        // قراءة المخزّن وحده احتياطًا قبل دمج W2.
        private int? _hostedHomeBadgeCount;

        // نافذة قديمة جاهزة من تنقل قائم (بارامتراتها داخلها)
        // تُستهلك في التفعيل التالي بدل إنشاء نسخة بلا بارامترات
        private Window? _pendingLegacyInstance;
        private string? _pendingLegacyRouteKey;

        /// <summary>
        /// فتح الـShell أو تركيز القائم: لا Shell مكرر أبدًا.
        /// </summary>
        public static ShellWindow ShowOrFocus()
        {
            if (Current != null)
            {
                if (Current.WindowState == WindowState.Minimized)
                    Current.WindowState = WindowState.Normal;
                Current.Activate();
                return Current;
            }
            var shell = new ShellWindow();
            shell.Show();
            return shell;
        }

        public ShellWindow()
        {
            InitializeComponent();
            Current = this;

            _navigation = new ShellNavigationService(
                route => ShellRouteRegistry.CanAccess(
                    PermissionService.CurrentRole, route),
                route => ShellRouteRegistry.DeniedReason(
                    PermissionService.CurrentRole, route),
                () => _adapter.ConfirmLeaveAsync(
                    this, _navigation?.CurrentContent),
                ActivateAsync,
                DisposeContent);
            _navigation.Navigated += OnNavigated;
            _adapter.LegacyWindowClosed += OnLegacyWindowClosed;
            Sidebar.RouteRequested += key =>
                _ = NavigateRouteAsync(key);

            // إعادة توجيه التنقل القائم (شريط قديم/رئيسية/بحث
            // شامل/تقارير) داخل الـShell بدل نوافذ موازية
            WindowStateService.ShellNavigationInterceptor =
                TryInterceptLegacyNavigation;

            BuildTopMenu();
            RefreshUserAndVersion();
            _ = RefreshHeaderBadgesAsync();
            Loaded += async (_, _) =>
                await NavigateRouteAsync(ShellRoutes.Home);
            Activated += (_, _) => _ = RefreshHeaderBadgesAsync();
            Closing += OnShellClosing;
            Closed += (_, _) =>
            {
                _closed = true;
                _badgeCancellation?.Cancel();
                if (Current == this)
                    Current = null;
                if (WindowStateService.ShellNavigationInterceptor
                    == TryInterceptLegacyNavigation)
                    WindowStateService.ShellNavigationInterceptor = null;
            };
            PreviewKeyDown += OnShellPreviewKeyDown;
        }

        // ---------- التنقل ----------

        /// <summary>
        /// نقطة دخول كل وجهة: مستضافة/قديمة عبر خدمة التنقل،
        /// وحوار/إجراء مباشرة بلا دخول التاريخ.
        /// </summary>
        public async Task<NavigationResult> NavigateRouteAsync(
            string routeKey,
            NavigationParameters? parameters = null)
        {
            ShellRoute? route = ShellRouteRegistry.Find(routeKey);
            if (route == null)
            {
                ShowArabicMessage(
                    "هذه الوجهة غير متاحة في البرنامج.", "تنقل");
                return new NavigationResult(
                    NavigationOutcome.UnknownRoute, null);
            }

            if (!ShellRouteRegistry.CanAccess(
                    PermissionService.CurrentRole, route))
            {
                ShowArabicMessage(
                    ShellRouteRegistry.DeniedReason(
                        PermissionService.CurrentRole, route),
                    "صلاحية غير كافية");
                return new NavigationResult(
                    NavigationOutcome.PermissionDenied, route);
            }

            if (route.Kind == ShellRouteKind.Dialog)
            {
                OpenDialog(route);
                return new NavigationResult(
                    NavigationOutcome.Navigated, route);
            }
            if (route.Kind == ShellRouteKind.Action)
            {
                await RunActionAsync(route);
                return new NavigationResult(
                    NavigationOutcome.Navigated, route);
            }

            if (_navigating)
                return new NavigationResult(
                    NavigationOutcome.Failed, route,
                    "تنقل آخر جارٍ الآن.");
            _navigating = true;
            try
            {
                NavigationResult result = await _navigation.NavigateAsync(
                    routeKey, parameters);
                ReportNavigationFailure(result);
                return result;
            }
            finally
            {
                _navigating = false;
                _pendingLegacyInstance = null;
                _pendingLegacyRouteKey = null;
            }
        }

        private void ReportNavigationFailure(NavigationResult result)
        {
            if (result.Succeeded
                || result.Outcome
                    == NavigationOutcome.CancelledByUnsavedGuard)
                return;
            if (!string.IsNullOrWhiteSpace(result.ArabicReason))
                ShowArabicMessage(result.ArabicReason!, "تنقل");
        }

        private Task<object?> ActivateAsync(
            ShellRoute route,
            NavigationParameters parameters,
            object? cached)
        {
            if (route.Kind == ShellRouteKind.LegacyWindow)
            {
                Window window;
                if (_pendingLegacyInstance != null
                    && _pendingLegacyRouteKey == route.Key)
                {
                    window = _pendingLegacyInstance;
                }
                else if (cached is Window cachedWindow
                         && cachedWindow.IsVisible)
                {
                    window = cachedWindow;
                }
                else
                {
                    window = ShellRouteFactory.CreateLegacyWindow(
                        route, parameters);
                }
                Window shown = _adapter.ShowLegacyWindow(route, window);
                // النافذة القديمة تحمل عنوان وجهتها بنفسها؛
                // عنوان الـShell لا يكرره حتى لا يلتبسا.
                // ويختفي الـShell خلفها حتى لا يغطيها مكبَّرًا
                // ولا يلتبس على المستخدم نافذتان رئيسيتان
                Title = "TRIPLE.A" + AppProfile.WindowSuffix;
                Hide();
                return Task.FromResult<object?>(shown);
            }

            // مستضاف: إغلاق أي نافذة قديمة مفتوحة (حُسم حارسها)
            _adapter.CloseOpenWindow();

            object token = cached
                ?? ShellRouteFactory.CreateHostedContent(
                    route, parameters, HomeChromeActions());
            FrameworkElement content = token switch
            {
                HostedLegacyContent hosted => hosted.Content,
                FrameworkElement element => element,
                _ => throw new InvalidOperationException(
                    "محتوى مستضاف غير صالح.")
            };
            LegacyWindowAdapter.SuppressInnerSidebar(content);
            if (route.GroupKey == ShellGroups.Settings
                && route.Key != ShellRoutes.Settings)
            {
                LegacyWindowAdapter.WireSettingsBackButton(
                    content,
                    () => _ = NavigateRouteAsync(ShellRoutes.Settings));
            }

            if (content is IShellPageLifecycle lifecycle)
            {
                if (cached == null)
                    lifecycle.OnShellInitialize(parameters);
                else
                    lifecycle.OnShellRefresh(parameters);
            }

            // Page لا تُستضاف إلا داخل Frame أو Window؛
            // باقي المحتوى كما هو
            if (content is Page page)
            {
                if (page.Parent is Frame previous)
                    previous.Content = null;
                ContentHost.Content = new Frame
                {
                    Content = page,
                    NavigationUIVisibility =
                        System.Windows.Navigation
                            .NavigationUIVisibility.Hidden
                };
            }
            else
            {
                ContentHost.Content = content;
            }
            if (!IsVisible)
                Show();
            Title = ShellTitle(route);
            Activate();
            return Task.FromResult<object?>(token);
        }

        // لاحقة النسخة التجريبية كما في عناوين النوافذ القائمة
        private static string ShellTitle(ShellRoute route) =>
            (route.Key == ShellRoutes.Home
                ? "TRIPLE.A — الصفحة الرئيسية"
                : $"TRIPLE.A — {route.Title}")
            + AppProfile.WindowSuffix;

        private void DisposeContent(ShellRoute route, object? content)
        {
            if (content is FrameworkElement element
                && element is IShellPageLifecycle lifecycle)
                lifecycle.OnShellDispose();
            if (content is HostedLegacyContent hosted)
                SafeWindowOps.TryClose(hosted.SourceWindow);
        }

        private void OnNavigated(
            ShellRoute route, NavigationParameters parameters, bool alreadyThere)
        {
            Sidebar.SetActiveRoute(route.Key);
            BackButton.IsEnabled = _navigation.CanGoBack;
            ForwardButton.IsEnabled = _navigation.CanGoForward;
            BackButton.ToolTip = _navigation.CanGoBack
                ? "رجوع للصفحة السابقة"
                : "لا توجد صفحة سابقة";
            ForwardButton.ToolTip = _navigation.CanGoForward
                ? "تقدم للصفحة التالية"
                : "لا توجد صفحة تالية";
            if (alreadyThere)
                _adapter.FocusIfOpen(route.Key);
            _ = RefreshHeaderBadgesAsync();
        }

        private void OnLegacyWindowClosed(string routeKey)
        {
            // إغلاق يدوي لنافذة قديمة: نسيان نسختها والعودة
            // للرئيسية بدل ترك الـShell على وجهة ميتة
            bool wasCurrent = _navigation.Current?.Key == routeKey;
            _navigation.ForgetContent(routeKey);
            if (!IsVisible)
                Show();
            if (wasCurrent && Current == this)
                _ = NavigateRouteAsync(ShellRoutes.Home);
            Activate();
        }

        // ---------- اعتراض التنقل القائم ----------

        /// <summary>
        /// تنقل قائم من شريط قديم أو الرئيسية أو البحث الشامل
        /// إلى نافذة رئيسية: يُعاد توجيهه لوجهته في الـShell
        /// بنسخته الجاهزة وبارامتراتها، فلا نافذة موازية ولا
        /// Shell مكرر. ما لا يعرفه السجل يبقى بسلوكه القائم.
        /// </summary>
        private bool TryInterceptLegacyNavigation(
            Window? current, Window destination)
        {
            if (destination is ShellWindow)
                return false;

            bool fromShellWorld = current == null
                || ReferenceEquals(current, this)
                || ReferenceEquals(current, _adapter.OpenWindow)
                || (_navigation.CurrentContent is HostedLegacyContent hosted
                    && ReferenceEquals(current, hosted.SourceWindow))
                || current is GlobalSearchWindow
                || current is HelpWindow;
            if (!fromShellWorld)
                return false;

            if (destination is LoginPage login)
            {
                // الخروج حُسم وتأكد في مصدره ومُسح المستخدم؛
                // هنا إغلاق عالم الـShell وإظهار الدخول فقط
                _closingApproved = true;
                _adapter.CloseOpenWindow();
                WindowStateService.CaptureAndPersist(this);
                login.Show();
                Close();
                return true;
            }

            ShellRoute? route = ShellRouteRegistry.ByLegacyWindowType(
                destination.GetType().FullName);
            if (route == null && destination.Content is FrameworkElement inner)
            {
                route = RouteForHostedContentType(inner.GetType().Name);
            }
            if (route == null)
                return false;

            if (route.Kind == ShellRouteKind.LegacyWindow)
            {
                _pendingLegacyInstance = destination;
                _pendingLegacyRouteKey = route.Key;
                _ = NavigateRouteAsync(route.Key);
            }
            else if (route.Key == ShellRoutes.Contracts
                     && destination is ProfessionalContractsWindow contracts)
            {
                _ = NavigateRouteAsync(
                    route.Key, ContractParameters(contracts));
            }
            else
            {
                _ = NavigateRouteAsync(route.Key);
            }
            return true;
        }

        // محتوى مستضاف داخل نافذة حاملة عامة في التنقل القائم
        private static ShellRoute? RouteForHostedContentType(string typeName) =>
            typeName switch
            {
                "TodoPage" => ShellRouteRegistry.Find(ShellRoutes.Todo),
                "SettingsPage" => ShellRouteRegistry.Find(ShellRoutes.Settings),
                "MaterialPricesPage" =>
                    ShellRouteRegistry.Find(ShellRoutes.MaterialPrices),
                "AIChatPage" => ShellRouteRegistry.Find(ShellRoutes.AiChat),
                "AutoCADImportPage" =>
                    ShellRouteRegistry.Find(ShellRoutes.AutoCadImport),
                "NotificationsPage" =>
                    ShellRouteRegistry.Find(ShellRoutes.Notifications),
                "TreasuryPage" => ShellRouteRegistry.Find(ShellRoutes.Treasury),
                "ProfessionalContractsPage" =>
                    ShellRouteRegistry.Find(ShellRoutes.Contracts),
                "ManageEngineersPage" =>
                    ShellRouteRegistry.Find(ShellRoutes.ManageEngineers),
                "ManageLicenseCostsPage" =>
                    ShellRouteRegistry.Find(ShellRoutes.ManageLicenseCosts),
                "ManageClientModelsPage" =>
                    ShellRouteRegistry.Find(ShellRoutes.ManageClientModels),
                "ManageTemplatePlaceholdersPage" =>
                    ShellRouteRegistry.Find(
                        ShellRoutes.ManageTemplatePlaceholders),
                _ => null
            };

        // بارامترات عقد محددة سلفًا داخل غلافه القديم؛ تُقرأ
        // انعكاسيًا مؤقتًا حتى يحوّل W3 العقود، فلا يضيع تحديد
        // نتيجة البحث الشامل عند إعادة التوجيه
        private static NavigationParameters ContractParameters(
            ProfessionalContractsWindow window)
        {
            try
            {
                var type = typeof(ProfessionalContractsWindow);
                object? id = type.GetField(
                    "_preselectedContractId",
                    BindingFlags.NonPublic | BindingFlags.Instance)
                    ?.GetValue(window);
                object? source = type.GetField(
                    "_preselectedContractSource",
                    BindingFlags.NonPublic | BindingFlags.Instance)
                    ?.GetValue(window);
                if (id is int contractId)
                {
                    var parameters = NavigationParameters.Of(
                        ShellParameterKeys.ContractId, contractId);
                    if (source != null)
                    {
                        parameters = parameters.With(
                            ShellParameterKeys.ContractSource,
                            source.ToString()!);
                    }
                    return parameters;
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellContractParameters");
            }
            return NavigationParameters.Empty;
        }

        // ---------- الحوارات والإجراءات ----------

        private void OpenDialog(ShellRoute route)
        {
            // حوار واحد من نوعه: إعادة الطلب تركز القائم
            foreach (Window open in Application.Current.Windows)
            {
                if (open.Owner == this
                    && open.GetType().Name == DialogTypeName(route.Key)
                    && open.IsVisible)
                {
                    open.Activate();
                    return;
                }
            }
            Activate();
            Window dialog = ShellRouteFactory.CreateDialog(
                route, this, OpenHelpScreen);
            dialog.ShowDialog();
            _ = RefreshHeaderBadgesAsync();
        }

        private static string DialogTypeName(string routeKey) => routeKey switch
        {
            ShellRoutes.GlobalSearch => nameof(GlobalSearchWindow),
            ShellRoutes.Help => nameof(HelpWindow),
            ShellRoutes.About => nameof(AboutWindow),
            ShellRoutes.MergeConflicts => nameof(MergeConflictsWindow),
            ShellRoutes.AiSettings => "AISettingsWindow",
            _ => string.Empty
        };

        private void OpenHelpScreen(string legacyHomeKey)
        {
            ShellRoute? route =
                ShellRouteRegistry.ByLegacyHomeKey(legacyHomeKey);
            if (route == null)
            {
                ShowArabicMessage(
                    "تعذر فتح هذه الشاشة من المساعدة.", "المساعدة");
                return;
            }
            _ = NavigateRouteAsync(route.Key);
        }

        private async Task RunActionAsync(ShellRoute route)
        {
            switch (route.Key)
            {
                case ShellRoutes.Logout:
                    await LogoutAsync();
                    break;
                case ShellRoutes.Exit:
                    await ExitAsync();
                    break;
                case ShellRoutes.Contact:
                    ContactOffice();
                    break;
                case ShellRoutes.UpdateCheck:
                    await CheckForUpdatesAsync();
                    break;
                case ShellRoutes.TrialCopy:
                    OpenTrialCopy();
                    break;
            }
        }

        private async Task LogoutAsync()
        {
            if (!SafeConfirm.Ask(this,
                    "هل أنت متأكد أنك تريد تسجيل الخروج؟",
                    "تأكيد تسجيل الخروج",
                    yesText: "نعم، تسجيل الخروج", noText: "لا، البقاء"))
                return;
            if (!await _adapter.ConfirmLeaveAsync(
                    this, _navigation.CurrentContent))
                return;

            DeviceAudit.TryRecord(
                DeviceAuditCategory.Login,
                "Logout", "سجّل المستخدم الخروج");
            CurrentUser.LoggedInUser = null;
            _closingApproved = true;
            _adapter.CloseOpenWindow();
            WindowStateService.CaptureAndPersist(this);
            new LoginPage().Show();
            Close();
        }

        private async Task ExitAsync()
        {
            if (!await _adapter.ConfirmLeaveAsync(
                    this, _navigation.CurrentContent))
                return;
            if (SafeConfirm.Ask(this,
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                _closingApproved = true;
                App.ShutdownApplication();
            }
        }

        private void ContactOffice()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "mailto:eng.elhawy@gmail.com",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellContact");
                ShowArabicMessage(
                    "تعذّر فتح برنامج البريد. راسلنا على eng.elhawy@gmail.com",
                    "التواصل والإبلاغ");
            }
        }

        private async Task CheckForUpdatesAsync()
        {
            if (AppProfile.IsTrial)
            {
                ShowArabicMessage(
                    "فحص التحديثات غير متاح في النسخة التجريبية.",
                    "التحديثات");
                return;
            }
            var updateService = new UpdateService();
            try
            {
                var release = await updateService.CheckForUpdatesAsync();
                if (release == null)
                {
                    ShowArabicMessage(
                        "البرنامج محدث بالفعل إلى أحدث إصدار.",
                        "لا توجد تحديثات");
                    return;
                }
                if (!SafeConfirm.Ask(this,
                        $"يوجد إصدار جديد متاح: {release.TagName}\n\nهل تريد تحديث البرنامج الآن؟",
                        "تحديث متاح"))
                    return;

                var progressWindow = new UpdateProgressWindow { Owner = this };
                progressWindow.SetVersion(release.TagName);
                progressWindow.Show();
                bool success = await updateService.DownloadAndInstallUpdateAsync(
                    release,
                    (progress, downloaded, total, status) =>
                        progressWindow.UpdateProgress(
                            progress, downloaded, total, status));
                progressWindow.Close();
                if (success)
                {
                    _closingApproved = true;
                    Application.Current.Shutdown();
                }
                else if (string.IsNullOrEmpty(updateService.LastError))
                {
                    ShowArabicMessage(
                        "فشل تنزيل التحديث. يرجى المحاولة مرة أخرى.",
                        "التحديثات");
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellUpdateCheck");
                ArabicError.Show(this, "فحص التحديثات", ex, "التحديثات");
            }
        }

        private void OpenTrialCopy()
        {
            try
            {
                if (!AppProfile.IsTrial)
                {
                    TrialModeService.LaunchTrial();
                    ShowArabicMessage(
                        $"فتحت النسخة التجريبية المعزولة. الدخول: {TrialModeService.TrialUsername} / {TrialModeService.TrialPassword}",
                        "النسخة التجريبية");
                    return;
                }
                string? typed = Microsoft.VisualBasic.Interaction.InputBox(
                    "اكتب: مسح التجريبي\nسيُعاد تسمية مجلد التجربة ثم حذفه وإنشاء بيانات وهمية جديدة. بيانات المكتب لا تتأثر.",
                    "تصفير النسخة التجريبية", "");
                if (typed?.Trim() != "مسح التجريبي")
                    return;
                TrialModeService.LaunchTrial(reset: true);
                _closingApproved = true;
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellTrialCopy");
                ArabicError.Show(this, "فتح النسخة التجريبية", ex,
                    "النسخة التجريبية");
            }
        }

        // أزرار ترويسة الرئيسية المستخرجة تُعاد أسلاكها لهذه
        // الإجراءات بمالك الـShell الحقيقي (حتى تحويل W2)
        private IReadOnlyDictionary<string, Action> HomeChromeActions() =>
            new Dictionary<string, Action>
            {
                ["HomeGlobalSearchButton"] = () =>
                    _ = NavigateRouteAsync(ShellRoutes.GlobalSearch),
                ["HomeHelpButton"] = () =>
                    _ = NavigateRouteAsync(ShellRoutes.Help),
                ["AboutButton"] = () =>
                    _ = NavigateRouteAsync(ShellRoutes.About),
                ["UpdateButton"] = () =>
                    _ = NavigateRouteAsync(ShellRoutes.UpdateCheck),
                ["TrialModeButton"] = OpenTrialCopy,
                ["TrialSnapshotButton"] = TrialSnapshot,
            };

        private void TrialSnapshot()
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ManageSettings, this))
                return;
            if (!SafeConfirm.Ask(this,
                    "ستُنسخ لقطة من قاعدة المكتب إلى النسخة التجريبية فقط، ولن تعود أي بيانات منها للمكتب. اللقطة ليست حية. متابعة؟",
                    "لقطة للتجريبي", yesText: "نعم، انسخ اللقطة",
                    noText: "لا"))
                return;
            try
            {
                var snapshot = TrialModeService.ImportRealSnapshotToTrial(
                    DataMigration.GetDatabasePath());
                TrialModeService.LaunchTrial();
                MessageBox.Show(
                    $"استُوردت لقطة بيانات المكتب. دخول التجريبي: {TrialModeService.TrialUsername} / {snapshot.Password}\nممنوع مشاركة لقطات منها.",
                    "لقطة للتجريبي", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "لقطة للتجريبي",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ---------- القائمة العلوية والترويسة ----------

        private void BuildTopMenu()
        {
            TopMenu.Items.Add(MakeMenu("البرنامج", new object[]
            {
                MenuRoute(ShellRoutes.About),
                MenuVersion(),
                MenuRoute(ShellRoutes.UpdateCheck),
                MenuRoute(ShellRoutes.TrialCopy),
                MenuSeparator(),
                MenuRoute(ShellRoutes.Logout),
                MenuRoute(ShellRoutes.Exit),
            }));
            TopMenu.Items.Add(MakeMenu("عرض", new object[]
            {
                MenuRoute(ShellRoutes.Home),
                MenuAction("رجوع", () => _ = GoBackAsync(),
                    () => _navigation.CanGoBack),
                MenuAction("تقدم", () => _ = GoForwardAsync(),
                    () => _navigation.CanGoForward),
                MenuAction("طي القائمة الجانبية أو توسيعها",
                    () => Sidebar.SetCollapsed(!Sidebar.IsCollapsed)),
                MenuSeparator(),
                MenuRoute(ShellRoutes.Notifications),
                MenuRoute(ShellRoutes.Todo),
                MenuRoute(ShellRoutes.Dashboard),
            }));
            TopMenu.Items.Add(MakeMenu("أدوات", new object[]
            {
                MenuRoute(ShellRoutes.GlobalSearch, "بحث شامل (Ctrl+K)"),
                MenuQuickAdd(),
                MenuSeparator(),
                MenuRoute(ShellRoutes.MergeConflicts),
                MenuRoute(ShellRoutes.Backup),
                MenuRoute(ShellRoutes.AiChat),
                MenuRoute(ShellRoutes.AutoCadImport),
            }));
            TopMenu.Items.Add(MakeMenu("مساعدة", new object[]
            {
                MenuRoute(ShellRoutes.Help),
                MenuRoute(ShellRoutes.Contact),
                MenuRoute(ShellRoutes.About),
            }));
        }

        private MenuItem MakeMenu(string header, IEnumerable<object> items)
        {
            var menu = new MenuItem
            {
                Header = header,
                Style = (Style)FindResource("ShellTopMenuItemStyle")
            };
            AutomationProperties.SetName(menu, header);
            foreach (object item in items)
                menu.Items.Add(item);
            return menu;
        }

        private MenuItem MenuRoute(string routeKey, string? titleOverride = null)
        {
            ShellRoute route = ShellRouteRegistry.Find(routeKey)!;
            bool allowed = ShellRouteRegistry.CanAccess(
                PermissionService.CurrentRole, route);
            var item = new MenuItem
            {
                Header = titleOverride ?? route.Title,
                IsEnabled = allowed,
                ToolTip = allowed
                    ? route.Title
                    : ShellRouteRegistry.DeniedReason(
                        PermissionService.CurrentRole, route)
            };
            ToolTipService.SetShowOnDisabled(item, true);
            AutomationProperties.SetAutomationId(
                item, "ShellMenu_" + route.Key);
            AutomationProperties.SetName(item, route.Title);
            item.Click += (_, _) => _ = NavigateRouteAsync(route.Key);
            return item;
        }

        private MenuItem MenuAction(
            string title, Action action, Func<bool>? enabled = null)
        {
            var item = new MenuItem
            {
                Header = title,
                IsEnabled = enabled?.Invoke() ?? true,
                ToolTip = title
            };
            ToolTipService.SetShowOnDisabled(item, true);
            AutomationProperties.SetName(item, title);
            item.Click += (_, _) => action();
            return item;
        }

        private MenuItem MenuVersion()
        {
            var item = new MenuItem
            {
                Header = $"الإصدار الحالي: {CurrentVersionText()}",
                ToolTip = "حول البرنامج"
            };
            AutomationProperties.SetName(item, "الإصدار الحالي");
            item.Click += (_, _) =>
                _ = NavigateRouteAsync(ShellRoutes.About);
            return item;
        }

        private MenuItem MenuQuickAdd()
        {
            var menu = new MenuItem { Header = "إضافة سريعة" };
            AutomationProperties.SetName(menu, "إضافة سريعة");
            foreach (MenuItem item in QuickAddItems())
                menu.Items.Add(item);
            menu.IsEnabled = menu.Items.Count > 0;
            if (!menu.IsEnabled)
            {
                menu.ToolTip =
                    "لا إجراءات سريعة متاحة بدورك الحالي.";
                ToolTipService.SetShowOnDisabled(menu, true);
            }
            return menu;
        }

        private static Separator MenuSeparator() => new();

        private IEnumerable<MenuItem> QuickAddItems()
        {
            foreach (var (title, routeKey, intent) in QuickAddDefinitions())
            {
                ShellRoute route = ShellRouteRegistry.Find(routeKey)!;
                if (!ShellRouteRegistry.CanAccess(
                        PermissionService.CurrentRole, route))
                    continue;
                var item = new MenuItem { Header = title, ToolTip = title };
                AutomationProperties.SetAutomationId(
                    item, "ShellQuickAdd_" + route.Key);
                AutomationProperties.SetName(item, title);
                item.Click += (_, _) => _ = NavigateRouteAsync(
                    route.Key,
                    intent == null
                        ? null
                        : NavigationParameters.Of(
                            ShellParameterKeys.Intent, intent));
                yield return item;
            }
        }

        // إجراءات الصورة السريعة، كلها وجهات سجل مؤهلة
        internal static IEnumerable<(string Title, string RouteKey, string? Intent)>
            QuickAddDefinitions() => new[]
            {
                ("إضافة عميل", ShellRoutes.Clients, ShellIntents.Add),
                ("تسجيل دفعة", ShellRoutes.ClientAccounts, ShellIntents.AddPayment),
                ("فاتورة شراء", ShellRoutes.PurchaseInvoices, ShellIntents.Add),
                ("متابعة موقع", ShellRoutes.Sites, null),
            };

        private void RefreshUserAndVersion()
        {
            User? user = CurrentUser.LoggedInUser;
            Sidebar.SetUser(
                user?.Username ?? "غير مسجل الدخول",
                PermissionService.RoleDisplayName(user?.Role),
                $"TRIPLE.A {CurrentVersionText()}");
        }

        /// <summary>الإصدار من version.json كما تعرضه الرئيسية.</summary>
        internal static string CurrentVersionText()
        {
            try
            {
                string path = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "version.json");
                if (File.Exists(path))
                {
                    using var document = System.Text.Json.JsonDocument.Parse(
                        File.ReadAllText(path));
                    if (document.RootElement.TryGetProperty(
                            "Version", out var version)
                        && version.GetString() is { Length: > 0 } text)
                        return text;
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellVersion");
            }
            Version? assemblyVersion =
                Assembly.GetExecutingAssembly().GetName().Version;
            return assemblyVersion == null
                ? string.Empty
                : $"v{assemblyVersion.Major:00}.{assemblyVersion.Minor:00}.{assemblyVersion.Build:00}";
        }

        /// <summary>
        /// عقد شارة الإشعارات مع الرئيسية المستضافة (W2): تستدعيه
        /// الرئيسية عند تفعيلها وكل تحديث بيانات بعددها النهائي
        /// (تنبيهات حية قابلة للتنفيذ + مخزّن غير مقروء ظاهر)،
        /// فيُعرض كما هو ولا تطغى عليه قراءة المخزّن الاحتياطية.
        /// تمرير null يعيد الاحتياط. آمن من أي خيط، وبلا أثر
        /// بعد إغلاق الـShell.
        /// </summary>
        public void SetHostedHomeNotificationCount(int? totalCount)
        {
            if (_closed)
                return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(
                    () => SetHostedHomeNotificationCount(totalCount));
                return;
            }
            _hostedHomeBadgeCount = totalCount;
            if (totalCount.HasValue)
                ApplyNotificationBadge(totalCount.Value);
            else
                _ = RefreshHeaderBadgesAsync();
        }

        /// <summary>طلب تحديث الشارات من أي مستضيف (W2 وغيره).</summary>
        public Task RefreshNotificationBadgeAsync() =>
            RefreshHeaderBadgesAsync();

        private void ApplyNotificationBadge(int count)
        {
            NotificationBadge.Visibility = count > 0
                ? Visibility.Visible : Visibility.Collapsed;
            NotificationBadgeText.Text = count.ToString();
            NotificationsButton.ToolTip = count > 0
                ? $"الإشعارات ({count} غير مقروء)"
                : "الإشعارات";
        }

        /// <summary>
        /// تحديث شارتَي الترويسة دون قراءة قاعدة أو ملفات مزامنة
        /// على خيط الواجهة: القراءة في الخلفية، وحارس تسلسل
        /// وإلغاء يمنعان نتيجة قديمة أو تحديثًا بعد الإغلاق.
        /// فشل القراءة يخفي الشارة ولا يخترع رقمًا.
        /// </summary>
        private async Task RefreshHeaderBadgesAsync()
        {
            if (_closed)
                return;

            bool hasQuickAdd = QuickAddItems().Any();
            QuickAddButton.IsEnabled = hasQuickAdd;
            QuickAddButton.ToolTip = hasQuickAdd
                ? "إضافة عميل أو تسجيل دفعة أو فاتورة شراء أو متابعة موقع"
                : "لا إجراءات سريعة متاحة بدورك الحالي.";
            ToolTipService.SetShowOnDisabled(QuickAddButton, true);

            // تعارضات المزامنة للمدير وحده كشارة الرئيسية القائمة
            bool canSync = PermissionService.CanCurrentUser(
                AppPermission.ManageSettings);
            SyncConflictsButton.Visibility = canSync
                ? Visibility.Visible : Visibility.Collapsed;

            int sequence = Interlocked.Increment(ref _badgeSequence);
            _badgeCancellation?.Cancel();
            var cancellation = new CancellationTokenSource();
            _badgeCancellation = cancellation;
            CancellationToken token = cancellation.Token;
            int? hostedCount = _hostedHomeBadgeCount;

            int? conflicts = null;
            int? unread = hostedCount;
            try
            {
                (conflicts, unread) = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    int? conflictCount = canSync
                        ? GoogleDriveSyncService
                            .CountUnresolvedMergeConflicts()
                        : null;
                    int? unreadCount = hostedCount;
                    if (unreadCount == null)
                    {
                        using var context = new AppDbContext();
                        unreadCount = new NotificationService(context)
                            .GetUnreadCount();
                    }
                    return (conflictCount, unreadCount);
                }, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellHeaderBadges");
                conflicts = null;
                unread = hostedCount;
            }

            // نتيجة أقدم من طلب أحدث أو بعد الإغلاق: تُهمل
            if (_closed || sequence != Volatile.Read(ref _badgeSequence))
                return;

            if (canSync)
            {
                SyncBadge.Visibility = conflicts is > 0
                    ? Visibility.Visible : Visibility.Collapsed;
                SyncBadgeText.Text = conflicts?.ToString() ?? string.Empty;
                SyncConflictsButton.ToolTip = conflicts is > 0
                    ? $"يوجد {conflicts} تعارض مزامنة يحتاج اختيارك"
                    : "لا تعارضات مزامنة الآن؛ يفتح إعدادات المزامنة";
            }

            if (unread.HasValue)
                ApplyNotificationBadge(unread.Value);
            else
                NotificationBadge.Visibility = Visibility.Collapsed;
        }

        // ---------- أحداث الترويسة ولوحة المفاتيح ----------

        private async Task GoBackAsync()
        {
            NavigationResult result = await _navigation.GoBackAsync();
            ReportNavigationFailure(result);
        }

        private async Task GoForwardAsync()
        {
            NavigationResult result = await _navigation.GoForwardAsync();
            ReportNavigationFailure(result);
        }

        private void BackButton_Click(object sender, RoutedEventArgs e) =>
            _ = GoBackAsync();

        private void ForwardButton_Click(object sender, RoutedEventArgs e) =>
            _ = GoForwardAsync();

        private void SearchButton_Click(object sender, RoutedEventArgs e) =>
            _ = NavigateRouteAsync(ShellRoutes.GlobalSearch);

        private void ContactButton_Click(object sender, RoutedEventArgs e) =>
            _ = NavigateRouteAsync(ShellRoutes.Contact);

        private void NotificationsButton_Click(
            object sender, RoutedEventArgs e) =>
            _ = NavigateRouteAsync(ShellRoutes.Notifications);

        private async void SyncConflictsButton_Click(
            object sender, RoutedEventArgs e)
        {
            int conflicts = 0;
            try
            {
                conflicts = await Task.Run(
                    GoogleDriveSyncService.CountUnresolvedMergeConflicts);
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellSyncConflicts");
            }
            if (conflicts > 0)
            {
                _ = NavigateRouteAsync(ShellRoutes.MergeConflicts);
            }
            else
            {
                _ = NavigateRouteAsync(
                    ShellRoutes.Settings,
                    NavigationParameters.Of(
                        ShellParameterKeys.Section, "cloudSync"));
            }
        }

        private void QuickAddButton_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu
            {
                FlowDirection = FlowDirection.RightToLeft,
                PlacementTarget = QuickAddButton
            };
            foreach (MenuItem item in QuickAddItems())
                menu.Items.Add(item);
            if (menu.Items.Count == 0)
            {
                ShowArabicMessage(
                    "لا إجراءات سريعة متاحة بدورك الحالي.",
                    "إضافة سريعة");
                return;
            }
            menu.IsOpen = true;
        }

        private void OnShellPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Ctrl+K مركزي قائم (KeyboardShortcutService)؛ هنا
            // رجوع/تقدم وEsc فقط، دون كسر اختصارات الصفحات
            if (e.Key == Key.Left
                && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                _ = GoForwardAsync();
                e.Handled = true;
            }
            else if (e.Key == Key.Right
                     && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                _ = GoBackAsync();
                e.Handled = true;
            }
            // Esc يبقى للصفحة/الحوار المركز (إلغاء تحرير أو
            // إغلاق) كما في الاختصارات المركزية القائمة،
            // والرجوع بـAlt+→ أو زر الرجوع
        }

        private async void OnShellClosing(
            object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closingApproved)
                return;
            // إغلاق الـShell بزر النافذة يمر بحارس التغييرات
            // فقط، كإغلاق الرئيسية القائمة تمامًا بلا تأكيد
            // إضافي؛ تأكيد الخروج يبقى لإجراء القائمة الصريح
            e.Cancel = true;
            if (!await _adapter.ConfirmLeaveAsync(
                    this, _navigation.CurrentContent))
                return;
            _closingApproved = true;
            _adapter.CloseOpenWindow();
            WindowStateService.CaptureAndPersist(this);
            App.ShutdownApplication();
        }

        private void ShowArabicMessage(string message, string title) =>
            MessageBox.Show(this, message, title,
                MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
