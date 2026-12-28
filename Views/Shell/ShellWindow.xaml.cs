// ShellWindow.xaml.cs — هيكل الـShell الواحد بعد الدخول (W1).
//
// الشريط والقوائم والترويسة تستهلك ShellRouteRegistry وحده،
// والتنقل عبر ShellNavigationService بحارسَي الصلاحية
// والتغييرات، والمحتوى المستضاف عبر المصنع وحارس المغادرة. لا بيانات وهمية: المستخدم والدور من الجلسة،
// والإصدار من AppVersion (مصدره csproj)، وشارتا الإشعارات والتعارضات من
// خدمتيهما القائمتين، وغياب أي مصدر يخفي شارته لا يخترع رقمًا.
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Reports;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew.Views.Shell
{
    public partial class ShellWindow : Window
    {
        /// <summary>نسخة الـShell الوحيدة المفتوحة إن وُجدت.</summary>
        public static ShellWindow? Current { get; private set; }

        private readonly ShellLeaveGuard _leaveGuard = new();

        private readonly ShellNavigationService _navigation;

        private MenuItem? _syncConflictsMenuItem;

        private MenuItem? _themeMenuItem;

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
        private ShellHostedContent? _pendingHostedContent;

        private string? _pendingRouteKey;

        /// <summary>
        /// فتح الـShell أو تركيز القائم: لا Shell مكرر أبدًا.
        /// </summary>
         /// <summary>
        /// نقطة التنقل المركزية الوحيدة من أي محتوى/حوار إلى
        /// وجهة Shell مستضافة بمعاملاتها: الـShell القائم إن
        /// وُجد (بحارسَي الصلاحية والتغييرات)، وإلا Shell جديد
        /// يبدأ على الوجهة نفسها لا على الرئيسية ثم يقفز.
        /// </summary>
        public static void GoToRoute(
            string routeKey,
            NavigationParameters? parameters = null)
        {
            if (Current != null)
            {
                Current.Activate();
                _ = Current.NavigateRouteAsync(routeKey, parameters);
                return;
            }
            new ShellWindow(routeKey, parameters).Show();
        }

        /// <summary>العودة للرئيسية المستضافة من أي مكان.</summary>
        public static void GoHome() => GoToRoute(ShellRoutes.Home);

        public ShellWindow(
            string? initialRouteKey = null,
            NavigationParameters? initialParameters = null)
        {
            InitializeComponent();

            _navigation = new ShellNavigationService(
                route => ShellRouteRegistry.CanAccess(
                    PermissionService.CurrentRole, route),
                route => ShellRouteRegistry.DeniedReason(
                    PermissionService.CurrentRole, route),
                () => _leaveGuard.ConfirmLeaveAsync(
                    this, _navigation?.CurrentContent,
                    _navigation?.Current?.Title),
                ActivateAsync,
                DisposeContent);
            _navigation.Navigated += OnNavigated;
            Sidebar.RouteRequested += key =>
                _ = NavigateRouteAsync(key);

            // إعادة توجيه التنقل القائم (خروج/محتوى جاهز) داخل
            // الـShell بدل نوافذ موازية — يُسجَّل عند أول عرض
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
                await NavigateRouteAsync(
                    initialRouteKey ?? ShellRoutes.Home,
                    initialParameters);
            Activated += (_, _) => _ = RefreshHeaderBadgesAsync();
            Closing += OnShellClosing;
            Closed += (_, _) =>
            {
                ThemeService.ThemeChanged -= OnThemeChangedForMenu;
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

            // خطة 4 مهمة 37 (موجة ثانية): سطح تقرير تبويبي
            // لا يفتح صفحة منفصلة بعد الدمج — يتحول لمركز
            // التقارير على تبويبه بمعاملاته العميقة نفسها،
            // بعد فحص صلاحية السطح الأصلي ومديوله فالرفض
            // يبقى بسبب السطح لا بسبب المركز. الباقي في
            // الشريط (مركز/لوحة/أرصدة/مدفوعات) يفتح مساره
            // كما في الصورة المعتمدة.
            var resolved = ReportSurfaceCatalog.ResolveNavigation(
                routeKey, parameters);
            if (!string.Equals(resolved.RouteKey, routeKey,
                    StringComparison.Ordinal))
            {
                ShellRoute? surface =
                    ShellRouteRegistry.Find(routeKey);
                if (surface == null
                    || !ShellRouteRegistry.CanAccess(
                        PermissionService.CurrentRole, surface))
                {
                    ShowArabicMessage(
                        ShellRouteRegistry.DeniedReason(
                            PermissionService.CurrentRole, surface),
                        "صلاحية غير كافية");
                    return new NavigationResult(
                        NavigationOutcome.PermissionDenied, surface);
                }
                routeKey = resolved.RouteKey;
                parameters = resolved.Parameters;
            }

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
                _pendingHostedContent = null;
                _pendingRouteKey = null;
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
            // بناء المحتوى الجديد كاملًا قبل أي استبدال: فشل
            // البناء لا يفقد الصفحة الحالية ولا يغلق نافذة باقية
            ShellHostedContent hosted =
                cached as ShellHostedContent
                ?? (_pendingHostedContent != null
                    && _pendingRouteKey == route.Key
                        ? _pendingHostedContent
                        : ShellRouteFactory.CreateHostedContent(
                            route, parameters));
            FrameworkElement content = hosted.Element;
            WireContentEvents(hosted);
            if (route.GroupKey == ShellGroups.Settings
                && route.Key != ShellRoutes.Settings)
            {
                ShellLeaveGuard.WireSettingsBackButton(
                    content,
                    () => _ = NavigateRouteAsync(ShellRoutes.Settings));
            }

            // Page لا تُستضاف إلا داخل Frame؛ باقي المحتوى كما هو.
            // فصل المحتوى عن أب سابق (حامل/إطار) قبل الإلحاق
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
    }
}
