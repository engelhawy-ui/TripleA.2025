// ShellWindow.xaml.cs — هيكل الـShell الواحد بعد الدخول (W1).
//
// الشريط والقوائم والترويسة تستهلك ShellRouteRegistry وحده،
// والتنقل عبر ShellNavigationService بحارسَي الصلاحية
// والتغييرات، والمحتوى المستضاف/النوافذ القديمة عبر المصنع
// والمحوّل. لا بيانات وهمية: المستخدم والدور من الجلسة،
// والإصدار من AppVersion (مصدره csproj)، وشارتا الإشعارات والتعارضات من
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
using System.Windows.Media;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew.Views.Shell
{
    public partial class ShellWindow : Window
    {
        /// <summary>نسخة الـShell الوحيدة المفتوحة إن وُجدت.</summary>
        public static ShellWindow? Current { get; private set; }

        private readonly LegacyWindowAdapter _adapter = new();
        private readonly ShellNavigationService _navigation;
        private MenuItem? _backMenuItem;
        private MenuItem? _forwardMenuItem;
        private MenuItem? _syncConflictsMenuItem;
        private StackPanel? _notificationsPopupItems;
        private TextBlock? _notificationsPopupStatus;
        private bool _closingApproved;
        private bool _navigating;
        private bool _closed;
        private int _badgeSequence;
        private CancellationTokenSource? _badgeCancellation;

        // عدد شارة نهائي تزوده الرئيسية المستضافة (W2): تنبيهات
        // حية قابلة للتنفيذ + مخزّن غير مقروء ظاهر. غيابه يعني
        // قراءة المخزّن وحده احتياطًا قبل دمج W2.
        private int? _hostedHomeBadgeCount;

        // محتوى/نافذة جاهزة من تنقل قائم (بارامتراتها داخلها)
        // تُستهلك في التفعيل التالي بدل إنشاء نسخة بلا بارامترات
        private Window? _pendingLegacyInstance;
        private ShellHostedContent? _pendingHostedContent;
        private string? _pendingLegacyRouteKey;
        private readonly ShellClassicSwitch _classicSwitch = new();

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

            _navigation = new ShellNavigationService(
                route => ShellRouteRegistry.CanAccess(
                    PermissionService.CurrentRole, route),
                route => ShellRouteRegistry.DeniedReason(
                    PermissionService.CurrentRole, route),
                () => _adapter.ConfirmLeaveAsync(
                    this, _navigation?.CurrentContent,
                    _navigation?.Current?.Title),
                ActivateAsync,
                DisposeContent);
            _navigation.Navigated += OnNavigated;
            _adapter.LegacyWindowClosed += OnLegacyWindowClosed;
            Sidebar.RouteRequested += key =>
                _ = NavigateRouteAsync(key);

            // إعادة توجيه التنقل القائم داخل الـShell بدل نوافذ
            // موازية — يُسجَّل عند أول عرض فعلي فقط، فعودة من
            // الكلاسيكي ألغاها حارس التغييرات لا تترك Shell
            // مخفيًا يعترض تنقل الكلاسيكي
            Loaded += (_, _) =>
            {
                Current = this;
                WindowStateService.ShellNavigationInterceptor =
                    TryInterceptLegacyNavigation;
            };

            TrialBannerText.Visibility = AppProfile.IsTrial
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (AppProfile.IsTrial)
                TrialBannerText.Text = TrialModeService.BannerText;
            ThemeService.LoadAndApply();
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
            // رابط عميق لعنصر بعينه يفتح تفاصيله لا قائمته:
            // sites+projectId وworkflow+workflowId كما يرسلهما
            // البحث الشامل والرئيسية والإشعارات
            if (routeKey == ShellRoutes.Sites
                && parameters?.GetInt(ShellParameterKeys.ProjectId) != null)
                routeKey = ShellRoutes.SiteProject;
            else if (routeKey == ShellRoutes.Workflow
                && parameters?.GetInt(ShellParameterKeys.WorkflowId) != null)
                routeKey = ShellRoutes.WorkflowDetails;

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
                if (result.Outcome == NavigationOutcome.AlreadyThere)
                    await RefreshAlreadyThereAsync(route, parameters);
                ReportNavigationFailure(result);
                return result;
            }
            finally
            {
                _navigating = false;
                _pendingLegacyInstance = null;
                _pendingHostedContent = null;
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

        private async Task<object?> ActivateAsync(
            ShellRoute route,
            NavigationParameters parameters,
            object? cached)
        {
            if (route.Kind == ShellRouteKind.LegacyWindow)
            {
                // بناء النافذة الباقية قبل إخفاء الـShell: فشل
                // البناء يبقي الصفحة الحالية ظاهرة كما هي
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
                Title = "TRIPLE.A" + AppProfile.WindowSuffix;
                Hide();
                return shown;
            }

            // بناء المحتوى الجديد كاملًا قبل أي استبدال: فشل
            // البناء لا يفقد الصفحة الحالية ولا يغلق نافذة باقية
            ShellHostedContent hosted =
                cached as ShellHostedContent
                ?? (_pendingHostedContent != null
                    && _pendingLegacyRouteKey == route.Key
                        ? _pendingHostedContent
                        : ShellRouteFactory.CreateHostedContent(
                            route, parameters));
            FrameworkElement content = hosted.Element;
            WireContentEvents(hosted);
            LegacyWindowAdapter.SuppressInnerSidebar(content);
            if (route.GroupKey == ShellGroups.Settings
                && route.Key != ShellRoutes.Settings)
            {
                LegacyWindowAdapter.WireSettingsBackButton(
                    content,
                    () => _ = NavigateRouteAsync(ShellRoutes.Settings));
            }

            // Page لا تُستضاف إلا داخل Frame؛ باقي المحتوى كما هو.
            // فصل المحتوى عن أب سابق (غلاف كلاسيكي/إطار) قبل الإلحاق
            DetachFromParent(content);
            object host = content is Page page
                ? new Frame
                {
                    Content = page,
                    NavigationUIVisibility =
                        System.Windows.Navigation
                            .NavigationUIVisibility.Hidden
                }
                : content;

            // الاستبدال الآن فقط، بعد نجاح البناء كله
            _adapter.CloseOpenWindow();
            ContentHost.Content = host;
            if (!IsVisible)
                Show();
            Title = ShellTitle(route);
            Activate();

            // تحديث التفعيل بعد العرض: فشله لا يلغي تنقلًا نجح
            // ولا يخفي الصفحة؛ يُسجَّل ويُعرض سبب عربي بسيط
            try
            {
                await hosted.RefreshAsync(parameters);
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellContentRefresh:" + route.Key);
                ShowArabicMessage(
                    $"فتحت «{route.Title}» لكن تعذّر تحديث بياناتها. " +
                    "بياناتك لم تتغير — حاول التحديث من الصفحة نفسها.",
                    "تحديث الصفحة");
            }
            return hosted;
        }

        private static void DetachFromParent(FrameworkElement content)
        {
            switch (content.Parent)
            {
                case Frame frame:
                    frame.Content = null;
                    break;
                case ContentControl control:
                    control.Content = null;
                    break;
                case Panel panel:
                    panel.Children.Remove(content);
                    break;
                case Decorator decorator:
                    decorator.Child = null;
                    break;
            }
        }

        /// <summary>
        /// ربط أحداث المحتوى المستضاف بالهيكل مرة واحدة لكل
        /// نسخة: رئيسية W2 (وجهة/شارة)، وRouteRequested لكل
        /// محتوى W6 (عقد shell-w6-wire-contract §4.1) وW5،
        /// وRouteRequested بوسائط W4 لمحتوى المواقع/
        /// المعاملات/المهام مع ضبط Handled، إضافة لتنقل/
        /// إغلاق W6 ورجوع تفاصيل W4 — كلها بعقود صريحة
        /// مكتوبة النوع، ولا تنقل موازٍ من المحتوى نفسه ولا
        /// نافذة كلاسيكية تُبنى عند وجود مشترك.
        /// </summary>
        private void WireContentEvents(ShellHostedContent hosted)
        {
            if (hosted.EventsWired)
                return;
            hosted.EventsWired = true;
            switch (hosted.Element)
            {
                case HomeContentControl home:
                    home.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    home.NotificationBadgeChanged += (_, count) =>
                        SetHostedHomeNotificationCount(count);
                    break;

                // W6: محتوى التقارير/الإدارة المستخرج كله،
                // ومنه التدفق النقدي وسجلا التدقيق بعد قلبها
                case ReportsAdminContentBase reports:
                    reports.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    reports.WindowNavigationRequested +=
                        (_, window) => InterceptWindowNavigation(window);
                    reports.CloseRequested += (_, _) => _ = GoBackAsync();
                    break;

                // W6: صفحات الإعدادات وفرعياتها وAIChat
                // وعناصر القوالب وأسعار الخامات
                case SettingsPage settings:
                    WireW6PageEvents(
                        handler => settings.RouteRequested += handler,
                        handler =>
                            settings.WindowNavigationRequested += handler,
                        handler => settings.CloseRequested += handler);
                    break;
                case AIChatPage ai:
                    WireW6PageEvents(
                        handler => ai.RouteRequested += handler,
                        handler => ai.WindowNavigationRequested += handler,
                        handler => ai.CloseRequested += handler);
                    break;
                case ManageTemplatePlaceholdersPage placeholders:
                    WireW6PageEvents(
                        handler => placeholders.RouteRequested += handler,
                        handler => placeholders
                            .WindowNavigationRequested += handler,
                        handler => placeholders.CloseRequested += handler);
                    break;
                case MaterialPricesPage materialPrices:
                    WireW6PageEvents(
                        handler => materialPrices.RouteRequested += handler,
                        handler => materialPrices
                            .WindowNavigationRequested += handler,
                        handler => materialPrices.CloseRequested += handler);
                    break;
                case ManageEngineersPage engineers:
                    WireW6PageEvents(
                        handler => engineers.RouteRequested += handler,
                        handler => engineers
                            .WindowNavigationRequested += handler,
                        handler => engineers.CloseRequested += handler);
                    break;
                case ManageLicenseCostsPage licenseCosts:
                    WireW6PageEvents(
                        handler => licenseCosts.RouteRequested += handler,
                        handler => licenseCosts
                            .WindowNavigationRequested += handler,
                        handler => licenseCosts.CloseRequested += handler);
                    break;
                case ManageClientModelsPage clientModels:
                    WireW6PageEvents(
                        handler => clientModels.RouteRequested += handler,
                        handler => clientModels
                            .WindowNavigationRequested += handler,
                        handler => clientModels.CloseRequested += handler);
                    break;

                // W5: حسابات/خزينة/موردون/فواتير/مدفوعات/
                // كشف مورد/مصروفات/سجل خزينة/شركاء
                case AccountsContent accounts:
                    accounts.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;
                case TreasuryPage treasury:
                    treasury.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;
                case SuppliersContent suppliers:
                    suppliers.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;
                case PurchaseInvoicesContent invoices:
                    invoices.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;
                case SupplierPaymentsContent payments:
                    payments.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;
                case SupplierAccountStatementContent statement:
                    statement.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;
                case OfficeAccountsContent expenses:
                    expenses.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;
                case TreasuryHistoryContent history:
                    history.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;
                case PartnersContent partners:
                    partners.RouteRequested += (_, request) =>
                        _ = NavigateHomeRouteAsync(request);
                    break;

                // W4: مواقع/تفاصيل/قوالب/تقارير/معاملات/
                // تفاصيل/مهام — أسماء مساراتها موحدة مع السجل
                case SiteManagementContent sites:
                    sites.RouteRequested += OnW4RouteRequested;
                    break;
                case SiteProjectDetailsContent project:
                    project.RouteRequested += OnW4RouteRequested;
                    project.CloseRequested += (_, _) => _ = GoBackAsync();
                    break;
                case SiteTemplatesContent templates:
                    templates.RouteRequested += OnW4RouteRequested;
                    break;
                case SiteReportsContent siteReports:
                    siteReports.RouteRequested += OnW4RouteRequested;
                    break;
                case WorkflowDashboardContent workflow:
                    workflow.RouteRequested += OnW4RouteRequested;
                    break;
                case WorkflowDetailsContent details:
                    details.RouteRequested += OnW4RouteRequested;
                    details.CloseRequested += (_, _) => _ = GoBackAsync();
                    break;
                case TodoPage todo:
                    todo.RouteRequested += OnW4RouteRequested;
                    break;
            }
        }

        /// <summary>
        /// اشتراكات صفحة W6 الثلاثة بمسار واحد: طلب مسار
        /// لتنقل Shell، ونافذة كلاسيكية للاعتراض، وإغلاق
        /// للرجوع — فلا صفحة W6 بلا RouteRequested مشترك.
        /// </summary>
        private void WireW6PageEvents(
            Action<EventHandler<HomeRouteRequest>> subscribeRoute,
            Action<EventHandler<Window>> subscribeWindow,
            Action<EventHandler<bool?>> subscribeClose)
        {
            subscribeRoute((_, request) =>
                _ = NavigateHomeRouteAsync(request));
            subscribeWindow((_, window) =>
                InterceptWindowNavigation(window));
            subscribeClose((_, _) => _ = GoBackAsync());
        }

        /// <summary>
        /// طلب مسار W4: تولّي التنقل بضبط Handled فلا يعمل
        /// الاحتياطي الكلاسيكي (ShowDialog/نافذة موازية)،
        /// والمعاملات كما هي لمسار السجل الموحد الاسم.
        /// </summary>
        private void OnW4RouteRequested(
            object? sender, W4RouteRequestedEventArgs args)
        {
            args.Handled = true;
            _ = NavigateRouteAsync(
                args.RouteKey,
                new NavigationParameters(
                    new Dictionary<string, string>(args.Parameters)));
        }

        /// <summary>
        /// طلب وجهة من الرئيسية/البحث الشامل: مفتاح ومعاملات
        /// صريحة تترجم لتنقل Shell نفسه بصلاحياته وحراسه.
        /// </summary>
        public Task<NavigationResult> NavigateHomeRouteAsync(
            HomeRouteRequest request)
        {
            var parameters = request.Parameters == null
                ? NavigationParameters.Empty
                : new NavigationParameters(
                    new Dictionary<string, string>(request.Parameters));
            return NavigateRouteAsync(request.RouteKey, parameters);
        }

        /// <summary>
        /// «أنت هنا» بنية أو قسم (intent=add للموظفين،
        /// section=cloudSync لصفحة النسخ الاحتياطي...): OnShellRefresh
        /// بالمعاملات على النسخة الحالية نفسها فيطبّقها
        /// المحتوى بمساره وصلاحيته وبلا دهس تعديل، لا إعادة
        /// بناء ولا تجاهل صامت. محتوى بلا تحديث بالمعاملات
        /// يقع لتنفيذ النية القائم وحده — لا الاثنان معًا.
        /// </summary>
        private async Task RefreshAlreadyThereAsync(
            ShellRoute route, NavigationParameters? parameters)
        {
            bool hasIntentOrSection = parameters != null
                && (parameters.GetString(ShellParameterKeys.Intent) != null
                    || parameters.GetString(
                        ShellParameterKeys.Section) != null);
            if (!hasIntentOrSection
                || _navigation.CurrentContent
                    is not ShellHostedContent hosted)
                return;
            if (!hosted.HasParameterRefresh)
            {
                ExecuteIntentOnCurrent(route.Key, parameters);
                return;
            }
            try
            {
                await hosted.RefreshAsync(
                    parameters ?? NavigationParameters.Empty);
            }
            catch (Exception ex)
            {
                App.LogException(
                    ex, "ShellAlreadyThereRefresh:" + route.Key);
                ShowArabicMessage(
                    $"تعذّر تحديث «{route.Title}». بياناتك لم تتغير — " +
                    "حاول مرة أخرى من الصفحة نفسها.",
                    "تحديث الصفحة");
            }
        }

        /// <summary>
        /// احتياطي نية إضافة وأنت في الوجهة نفسها لمحتوى
        /// بلا OnShellRefresh بالمعاملات: تُنفَّذ على المحتوى
        /// الحالي بمساره القائم، لا إعادة بناء للصفحة.
        /// </summary>
        private void ExecuteIntentOnCurrent(
            string routeKey, NavigationParameters? parameters)
        {
            string? intent =
                parameters?.GetString(ShellParameterKeys.Intent);
            if (intent == null
                || _navigation.CurrentContent is not ShellHostedContent hosted
                || !PermissionService.CanCurrentUser(AppPermission.Create))
                return;
            switch (hosted.Element)
            {
                case ClientsPageContent clients
                    when intent == ShellIntents.Add:
                    clients.TryStartAddIntent();
                    break;
                case PurchaseInvoicesContent invoices
                    when intent == ShellIntents.Add:
                    invoices.TryNewShortcut();
                    break;
                case AccountsContent accounts
                    when intent == ShellIntents.AddPayment:
                    if (accounts.FindName("AmountTextBox")
                        is TextBox amount)
                        amount.Focus();
                    break;
                case SupplierPaymentsContent payments
                    when intent == ShellIntents.Add:
                    if (payments.FindName("AddNewPaymentButton")
                        is Button add && add.IsEnabled)
                        add.RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    break;
            }
        }

        /// <summary>
        /// مضيف اختصارات المحتوى الحالي (حفظ/جديد/بحث/طباعة/
        /// إلغاء) لخدمة الاختصارات المركزية داخل Shell.
        /// </summary>
        internal IKeyboardShortcutHost? CurrentShortcutHost =>
            (_navigation.CurrentContent as ShellHostedContent)?.Element
                as IKeyboardShortcutHost;

        private void InterceptWindowNavigation(Window window) =>
            TryInterceptLegacyNavigation(this, window);

        // لاحقة النسخة التجريبية كما في عناوين النوافذ القائمة
        private static string ShellTitle(ShellRoute route) =>
            (route.Key == ShellRoutes.Home
                ? "TRIPLE.A — الصفحة الرئيسية"
                : $"TRIPLE.A — {route.Title}")
            + AppProfile.WindowSuffix;

        private void DisposeContent(ShellRoute route, object? content)
        {
            // تنظيف المحتوى المغادر بعقده الصريح مرة واحدة؛
            // فشل التنظيف لا يلغي تنقلًا نجح أصلًا
            try
            {
                (content as ShellHostedContent)?.Cleanup();
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellContentCleanup:" + route.Key);
            }
        }

        private void OnNavigated(
            ShellRoute route, NavigationParameters parameters, bool alreadyThere)
        {
            Sidebar.SetActiveRoute(route.Key);
            BackButton.IsEnabled = _navigation.CanGoBack;
            ForwardButton.IsEnabled = _navigation.CanGoForward;
            if (_backMenuItem != null)
                _backMenuItem.IsEnabled = _navigation.CanGoBack;
            if (_forwardMenuItem != null)
                _forwardMenuItem.IsEnabled = _navigation.CanGoForward;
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
        /// تنقل قائم من محتوى مستضاف أو شريط قديم أو بحث شامل
        /// إلى وجهة رئيسية: يُعاد توجيهه لوجهته في الـShell
        /// بمحتوى غلافه الجاهز نفسه (معاملاته داخله) فلا نافذة
        /// موازية ولا نسخة ثانية بلا معاملات ولا انعكاس.
        /// ما لا يعرفه السجل يبقى بسلوكه القائم.
        /// </summary>
        private bool TryInterceptLegacyNavigation(
            Window? current, Window destination)
        {
            if (destination is ShellWindow)
                return false;

            bool fromShellWorld = current == null
                || ReferenceEquals(current, this)
                || ReferenceEquals(current, _adapter.OpenWindow)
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

            // الرئيسية الكلاسيكية من داخل Shell تعني وجهة
            // الرئيسية المستضافة، لا نافذة كلاسيكية موازية
            // (الشكل الكلاسيكي نفسه من قائمة «البرنامج» فقط)
            if (destination is HomePage)
            {
                _ = NavigateRouteAsync(ShellRoutes.Home);
                return true;
            }

            // محتوى جاهز داخل غلافه أو نافذة حاملة: يُستضاف
            // نفسه بمعاملاته ونيّته كما بُني. الحوارات المركزة
            // (مساعدة/حول/إعدادات مساعد/تعارضات) تبقى حوارات
            // بنافذتها نفسها: معاملاتها (dbPath/فتح شاشة
            // المساعدة) وحارسها داخلها، فلا اعتراض يبني
            // نسخة ثانية ويفقدها.
            FrameworkElement? ready = ReadyContentOf(destination);
            string? readyKey = ready == null
                ? null
                : ShellRouteFactory.RouteKeyForContent(ready);
            if (readyKey != null
                && ShellRouteRegistry.Find(readyKey)?.Kind
                    == ShellRouteKind.Dialog)
                return false;
            if (ready != null
                && readyKey != null
                && ShellRouteFactory.WrapExistingContent(ready)
                    is ShellHostedContent hosted)
            {
                _pendingHostedContent = hosted;
                _pendingLegacyRouteKey = readyKey;
                _ = NavigateRouteAsync(readyKey);
                return true;
            }

            ShellRoute? route = ShellRouteRegistry.ByLegacyWindowType(
                destination.GetType().FullName);
            if (route == null || route.Kind == ShellRouteKind.Dialog)
                return false;

            if (route.Kind == ShellRouteKind.LegacyWindow)
            {
                _pendingLegacyInstance = destination;
                _pendingLegacyRouteKey = route.Key;
            }
            // وجهات بلا محتوى جاهز مكشوف (عملاء/ملخص/عقود من
            // إشعار): تُبنى من المصنع بلا معاملات — نقاط
            // استدعائها القائمة بلا معاملات أصلًا، عدا تحديد
            // عقد من إشعار يحتاج عقدًا صريحًا من W3 (موثق في
            // تقرير الربط)؛ البحث والرئيسية يمررانه صراحة.
            _ = NavigateRouteAsync(route.Key);
            return true;
        }

        /// <summary>
        /// محتوى غلاف كلاسيكي الجاهز بمدخله الصريح المكتوب
        /// النوع لكل غلاف، أو محتوى نافذة حاملة عامة.
        /// </summary>
        private static FrameworkElement? ReadyContentOf(Window destination) =>
            destination switch
            {
                AccountsForm form => form.PageContent,
                SuppliersPage page => page.PageContent,
                PurchaseInvoicesPage page => page.PageContent,
                SupplierPaymentsPage page => page.PageContent,
                SupplierAccountStatementPage page => page.PageContent,
                OfficeAccountsForm form => form.PageContent,
                PartnersPage page => page.PageContent,
                TreasuryHistoryWindow window => window.PageContent,
                EmployeesPage page => page.HostedContent,
                UserManagementPage page => page.HostedContent,
                ExcelFilesPage page => page.HostedContent,
                DashboardPage page => page.HostedContent,
                ReportsCenterWindow window => window.HostedContent,
                AdvancedReportsWindow window => window.HostedContent,
                CustomReportWindow window => window.HostedContent,
                TreasuryReportsPage page => page.HostedContent,
                BackupRestoreWindow window => window.HostedContent,
                CashFlowForecastWindow window => window.HostedContent,
                ExportAuditWindow window => window.HostedContent,
                AuditTrailWindow window => window.HostedContent,
                HelpWindow window => window.HostedContent,
                AboutWindow window => window.HostedContent,
                Settings.AISettingsWindow window =>
                    window.HostedContent,
                MergeConflictsWindow window => window.HostedContent,
                SiteManagementPage page => page.ShellContent,
                SiteProjectDetailsWindow window => window.ShellContent,
                SiteTemplatesWindow window => window.ShellContent,
                SiteReportsWindow window => window.ShellContent,
                WorkflowDashboard window => window.ShellContent,
                WorkflowDetailsWindow window => window.ShellContent,
                _ => destination.Content as FrameworkElement
            };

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
                route, this, OpenHelpScreen,
                request => _ = NavigateHomeRouteAsync(request));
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
                case ShellRoutes.ClassicView:
                    await SwitchToClassicAsync();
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
                    this, _navigation.CurrentContent,
                    _navigation.Current?.Title))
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
                    this, _navigation.CurrentContent,
                    _navigation.Current?.Title))
                return;
            if (SafeConfirm.Ask(this,
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                _closingApproved = true;
                App.ShutdownApplication();
            }
        }

        /// <summary>
        /// البرنامج &gt; الشكل الكلاسيكي: جلسة وصلاحيات واحدة
        /// بلا تسجيل خروج، حارس تغييرات مرة واحدة، بناء
        /// الرئيسية الكلاسيكية قبل إغلاق الـShell، ولا نافذتان
        /// رئيسيتان معًا. العودة من زر الشريط الجانبي الكلاسيكي
        /// «الشكل الجديد» بالحارس نفسه، وتتكرر ذهابًا وعودة.
        /// </summary>
        private async Task SwitchToClassicAsync()
        {
            ShellSwitchResult result = await _classicSwitch.SwitchAsync(
                () => _adapter.ConfirmLeaveAsync(
                    this, _navigation.CurrentContent,
                    _navigation.Current?.Title),
                () =>
                {
                    try
                    {
                        return new HomePage();
                    }
                    catch (Exception ex)
                    {
                        App.LogException(ex, "ShellClassicBuild");
                        throw;
                    }
                },
                destination =>
                {
                    var home = (HomePage)destination;
                    WindowStateService.CaptureAndPersist(this);
                    _closingApproved = true;
                    _adapter.CloseOpenWindow();
                    home.Show();
                    Close();
                });
            if (result.Outcome == ShellSwitchOutcome.BuildFailed)
            {
                ShowArabicMessage(
                    "تعذّر فتح الشكل الكلاسيكي. بقيت في الشكل الجديد " +
                    "وبياناتك لم تتغير.",
                    "الشكل الكلاسيكي");
            }
        }

        /// <summary>
        /// عودة من نافذة كلاسيكية إلى الـShell: تنقل مركزي
        /// واحد بحارس تغييرات النافذة الكلاسيكية نفسه، يظهر
        /// الـShell ثم يغلق الكلاسيكية — لا نسختان معًا.
        /// </summary>
        public static void ReturnFromClassic(Window classicWindow)
        {
            if (Current != null)
            {
                Current.Activate();
                return;
            }
            WindowStateService.Navigate(
                classicWindow, new ShellWindow());
        }

        private void ContactOffice()
        {
            // نافذة فورية ببيانات المكتب من الإعدادات؛ لا فتح
            // لبرنامج البريد إلا عند ضغط زر الإبلاغ داخلها
            ContactOfficeDialog.Show(this);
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
                MenuRoute(ShellRoutes.ClassicView),
                MenuRoute(ShellRoutes.Logout),
                MenuRoute(ShellRoutes.Exit),
            }));
            TopMenu.Items.Add(MakeMenu("عرض", new object[]
            {
                MenuRoute(ShellRoutes.Home),
                _backMenuItem = MenuAction("رجوع",
                    () => _ = GoBackAsync(),
                    () => _navigation.CanGoBack),
                _forwardMenuItem = MenuAction("تقدم",
                    () => _ = GoForwardAsync(),
                    () => _navigation.CanGoForward),
                MenuAction("طي القائمة الجانبية أو توسيعها",
                    () => Sidebar.SetCollapsed(!Sidebar.IsCollapsed)),
                MenuSeparator(),
                MenuAction("☀️ الوضع الفاتح",
                    () => ThemeService.SetMode(AppThemeMode.Light)),
                MenuAction("🌙 الوضع الداكن",
                    () => ThemeService.SetMode(AppThemeMode.Dark)),
                MenuAction("🖥️ المظهر حسب النظام",
                    () => ThemeService.SetMode(AppThemeMode.System)),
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

            // تعارضات المزامنة بند علوي جنب «مساعدة» بقرار
            // الباشمهندس، لا زر في الترويسة تحتها. الإظهار
            // بصلاحية ManageSettings والعدد في نص البند،
            // ويُحدَّثان في RefreshHeaderBadgesAsync.
            _syncConflictsMenuItem = new MenuItem
            {
                Header = SyncConflictsMenuHeader(null),
                Style = (Style)FindResource("ShellTopMenuItemStyle"),
                Visibility = PermissionService.CanCurrentUser(
                        AppPermission.ManageSettings)
                    ? Visibility.Visible : Visibility.Collapsed,
                ToolTip = "لا تعارضات مزامنة الآن؛ يفتح إعدادات المزامنة"
            };
            AutomationProperties.SetAutomationId(
                _syncConflictsMenuItem, "ShellSyncConflicts");
            AutomationProperties.SetName(
                _syncConflictsMenuItem, "تعارضات المزامنة");
            _syncConflictsMenuItem.Click += SyncConflicts_Click;
            TopMenu.Items.Add(_syncConflictsMenuItem);

            var themeItem = new MenuItem
            {
                Header = ThemeService.IsDark ? "☀️ فاتح" : "🌙 داكن",
                Style = (Style)FindResource("ShellTopMenuItemStyle"),
                ToolTip = "تبديل الوضع الفاتح والداكن لراحة العين"
            };
            AutomationProperties.SetAutomationId(themeItem, "ShellThemeToggle");
            AutomationProperties.SetName(themeItem, "تبديل المظهر");
            themeItem.Click += (_, _) =>
            {
                ThemeService.Toggle();
                themeItem.Header = ThemeService.IsDark ? "☀️ فاتح" : "🌙 داكن";
            };
            TopMenu.Items.Add(themeItem);
        }

        internal static string SyncConflictsMenuHeader(int? conflicts) =>
            conflicts is > 0
                ? $"🔀 تعارضات المزامنة ({conflicts})"
                : "🔀 تعارضات المزامنة";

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
            // فلترة قبل العرض بصلاحية الإجراء وصلاحية وجهته
            // معًا (HomeRouteAccess.FilterPinned): دور يفتح
            // الوجهة بلا إنشاء لا يرى إجراء إضافة يُرفض عند
            // نقره، ودور ينشئ بلا فتح وجهة لا يراه أصلًا.
            foreach (HomeAction action in VisibleQuickAddActions(
                         PermissionService.CurrentRole))
            {
                ShellRoute route =
                    ShellRouteRegistry.Find(action.RouteKey)!;
                var item = new MenuItem
                {
                    Header = action.Title,
                    ToolTip = action.Title
                };
                AutomationProperties.SetAutomationId(
                    item, "ShellQuickAdd_" + route.Key);
                AutomationProperties.SetName(item, action.Title);
                string? intent = action.IntentParameter;
                item.Click += (_, _) => _ = NavigateRouteAsync(
                    route.Key,
                    intent == null
                        ? null
                        : NavigationParameters.Of(
                            ShellParameterKeys.Intent, intent));
                yield return item;
            }
        }

        /// <summary>
        /// إجراءات «إضافة سريعة» الظاهرة لدور: تعريفاتها
        /// بصلاحية إنشائها مفلترة بـFilterPinned قبل أي عرض
        /// (قائمة الترويسة وقائمة «أدوات» وحالة الزر).
        /// </summary>
        internal static IReadOnlyList<HomeAction> VisibleQuickAddActions(
            UserRole? role) =>
            HomeRouteAccess.FilterPinned(
                QuickAddDefinitions()
                    .Select(d => new HomeAction(
                        d.RouteKey, d.Title, string.Empty,
                        d.RouteKey, AppPermission.Create, d.Intent))
                    .ToList(),
                role);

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

        /// <summary>الإصدار من مصدره الواحد (csproj عبر AppVersion).</summary>
        internal static string CurrentVersionText() => AppVersion.Display;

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
            if (_syncConflictsMenuItem != null)
                _syncConflictsMenuItem.Visibility = canSync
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
                        // الشارة بعد فلترة صلاحية الدور: ما لا
                        // يملك فتحه لا يُعدّ له ولا يظهر عنوانه
                        unreadCount = new NotificationService(context)
                            .GetUnreadCountForRole(
                                PermissionService.CurrentRole);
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

            if (canSync && _syncConflictsMenuItem != null)
            {
                _syncConflictsMenuItem.Header =
                    SyncConflictsMenuHeader(conflicts);
                _syncConflictsMenuItem.ToolTip = conflicts is > 0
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


        private async void NotificationsButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (NotificationsPopup.IsOpen)
            {
                NotificationsPopup.IsOpen = false;
                return;
            }
            EnsureNotificationsPopupContent();
            _notificationsPopupItems!.Children.Clear();
            _notificationsPopupStatus!.Text = "جارٍ التحميل…";
            _notificationsPopupStatus!.Visibility = Visibility.Visible;
            NotificationsPopup.IsOpen = true;
            try
            {
                UserRole? role = PermissionService.CurrentRole;
                List<Notification> recent = await Task.Run(() =>
                {
                    using var context = new AppDbContext();
                    return new NotificationService(context)
                        .GetRecentForRole(role, 10);
                });
                if (!NotificationsPopup.IsOpen)
                    return;
                _notificationsPopupItems!.Children.Clear();
                if (recent.Count == 0)
                {
                    _notificationsPopupStatus!.Text =
                        "لا إشعارات بعد.";
                    return;
                }
                _notificationsPopupStatus!.Visibility =
                    Visibility.Collapsed;
                foreach (Notification notification in recent)
                    _notificationsPopupItems!.Children.Add(
                        NotificationPopupItem(notification));
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellNotificationsPopup");
                _notificationsPopupStatus!.Text =
                    "تعذّر تحميل الإشعارات الآن. جرّب «عرض كل الإشعارات».";
                _notificationsPopupStatus!.Visibility =
                    Visibility.Visible;
            }
        }

        private void EnsureNotificationsPopupContent()
        {
            if (NotificationsPopup.Child != null)
                return;
            _notificationsPopupStatus = new TextBlock
            {
                Text = "جارٍ التحميل…",
                Margin = new Thickness(16, 12, 16, 12),
                TextWrapping = TextWrapping.Wrap,
                Foreground =
                    (Brush)FindResource("ShellTextSecondaryBrush")
            };
            _notificationsPopupItems = new StackPanel();
            var viewAll = new Button
            {
                Content = "عرض كل الإشعارات",
                Style = (Style)FindResource(
                    "ShellNotificationFooterStyle")
            };
            AutomationProperties.SetAutomationId(
                viewAll, "ShellNotificationsViewAll");
            AutomationProperties.SetName(viewAll, "عرض كل الإشعارات");
            viewAll.Click += NotificationsViewAllButton_Click;
            var stack = new StackPanel();
            stack.Children.Add(new Border
            {
                BorderBrush =
                    (Brush)FindResource("ShellBorderBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(16, 14, 16, 10),
                Child = new TextBlock
                {
                    Text = "الإشعارات",
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    Foreground =
                        (Brush)FindResource("ShellTextBrush")
                }
            });
            stack.Children.Add(_notificationsPopupStatus);
            stack.Children.Add(new ScrollViewer
            {
                MaxHeight = 420,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
                Content = _notificationsPopupItems
            });
            stack.Children.Add(viewAll);
            NotificationsPopup.Child = new Border
            {
                Background =
                    (Brush)FindResource("ShellSurfaceBrush"),
                BorderBrush =
                    (Brush)FindResource("ShellBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(0),
                Effect = new System.Windows.Media.Effects
                    .DropShadowEffect
                {
                    BlurRadius = 18,
                    ShadowDepth = 4,
                    Opacity = 0.22,
                    Color = Color.FromRgb(0x10, 0x23, 0x3B)
                },
                Width = 380,
                FlowDirection = FlowDirection.RightToLeft,
                Child = stack
            };
        }

        private Button NotificationPopupItem(Notification notification)
        {
            var title = new TextBlock
            {
                Text = notification.Title,
                FontWeight = notification.IsRead
                    ? FontWeights.Normal : FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("ShellTextBrush")
            };
            var detail = new TextBlock
            {
                Text = notification.Message,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 42,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground =
                    (Brush)FindResource("ShellTextSecondaryBrush")
            };
            var time = new TextBlock
            {
                Text = notification.CreatedAt.ToString(
                    "yyyy/MM/dd HH:mm"),
                FontSize = 12,
                Foreground =
                    (Brush)FindResource("ShellTextSecondaryBrush")
            };
            var stack = new StackPanel();
            stack.Children.Add(title);
            if (!string.IsNullOrWhiteSpace(notification.Message))
                stack.Children.Add(detail);
            stack.Children.Add(time);
            var button = new Button
            {
                Content = stack,
                Style = (Style)FindResource(
                    "ShellNotificationRowStyle"),
                Background = notification.IsRead
                    ? Brushes.Transparent
                    : (Brush)FindResource("ShellPrimarySoftBrush"),
                ToolTip = notification.Title
            };
            AutomationProperties.SetName(button, notification.Title);
            int id = notification.Id;
            NotificationTarget? target =
                NotificationTarget.FromStored(notification);
            button.Click += async (_, _) =>
            {
                NotificationsPopup.IsOpen = false;
                try
                {
                    await Task.Run(() =>
                    {
                        using var context = new AppDbContext();
                        new NotificationService(context).MarkAsRead(id);
                    });
                }
                catch (Exception ex)
                {
                    App.LogException(ex, "ShellNotificationMarkRead");
                }
                _ = RefreshHeaderBadgesAsync();
                await OpenNotificationTargetAsync(target);
            };
            return button;
        }

        private async Task OpenNotificationTargetAsync(
            NotificationTarget? target)
        {
            if (target == null)
            {
                await NavigateRouteAsync(ShellRoutes.Notifications);
                return;
            }
            bool allowed =
                target.Kind == NotificationTargetKind.Employee
                    ? PermissionService.CanCurrentUser(
                            AppPermission.ManageEmployees)
                        || PermissionService.CanCurrentUser(
                            AppPermission.ViewEmployeeAttachments)
                    : PermissionService.CanCurrentUser(
                        target.RequiredPermission);
            if (!allowed)
            {
                PermissionService.RequireOrWarn(
                    target.Kind == NotificationTargetKind.Employee
                        ? AppPermission.ManageEmployees
                        : target.RequiredPermission, this);
                return;
            }
            (string route, NavigationParameters parameters) =
                target.Kind switch
                {
                    NotificationTargetKind.Client =>
                        (ShellRoutes.ClientAccounts,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.ClientId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    NotificationTargetKind.LicenseContract =>
                        (ShellRoutes.Contracts, ContractParameters(
                            target.Id, "License")),
                    NotificationTargetKind.SupervisionContract =>
                        (ShellRoutes.Contracts, ContractParameters(
                            target.Id, "Supervision")),
                    NotificationTargetKind.LegacyContract =>
                        (ShellRoutes.Contracts,
                            NavigationParameters.Empty),
                    NotificationTargetKind.Employee =>
                        (ShellRoutes.Employees,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.EmployeeId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    NotificationTargetKind.Supplier =>
                        (ShellRoutes.Suppliers,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.SupplierId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    NotificationTargetKind.Treasury =>
                        (ShellRoutes.Treasury,
                            NavigationParameters.Empty),
                    NotificationTargetKind.SiteProject =>
                        (ShellRoutes.SiteProject,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.ProjectId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    NotificationTargetKind.LicenseWorkflow =>
                        (ShellRoutes.WorkflowDetails,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.WorkflowId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    _ => (ShellRoutes.Workflow,
                        NavigationParameters.Empty)
                };
            await NavigateRouteAsync(route, parameters);
        }

        private static NavigationParameters ContractParameters(
            int? contractId, string source) =>
            contractId.HasValue
                ? NavigationParameters.Of(
                        ShellParameterKeys.ContractId, contractId.Value)
                    .With(ShellParameterKeys.ContractSource, source)
                : NavigationParameters.Empty;

        private void NotificationsViewAllButton_Click(
            object sender, RoutedEventArgs e)
        {
            NotificationsPopup.IsOpen = false;
            _ = NavigateRouteAsync(ShellRoutes.Notifications);
        }

        private async void SyncConflicts_Click(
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
                // المزامنة السحابية في صفحة النسخ الاحتياطي
                _ = NavigateRouteAsync(
                    ShellRoutes.Backup,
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
            else if (e.Key == Key.Escape && NotificationsPopup.IsOpen)
            {
                NotificationsPopup.IsOpen = false;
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
                    this, _navigation.CurrentContent,
                    _navigation.Current?.Title))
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
