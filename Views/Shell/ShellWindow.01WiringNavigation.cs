// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من ShellWindow.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.Shell
{
    partial class ShellWindow
    {
        /// <summary>
        /// ربط أحداث المحتوى المستضاف بالهيكل مرة واحدة لكل
        /// نسخة: رئيسية W2 (وجهة/شارة)، وRouteRequested لكل
        /// محتوى W6 (عقد shell-w6-wire-contract §4.1) وW5،
        /// وRouteRequested بوسائط W4 لمحتوى المواقع/
        /// المعاملات/المهام مع ضبط Handled، إضافة لتنقل/
        /// إغلاق W6 ورجوع تفاصيل W4 — كلها بعقود صريحة
        /// مكتوبة النوع، ولا تنقل موازٍ من المحتوى نفسه ولا
        /// نافذة رئيسية موازية تُبنى من المحتوى.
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
                    reports.CloseRequested += (_, _) => _ = GoBackAsync();
                    break;

                // W6: صفحات الإعدادات وفرعياتها وAIChat
                // وعناصر القوالب وأسعار الخامات
                case SettingsPage settings:
                    WireW6PageEvents(
                        handler => settings.RouteRequested += handler,
                        handler => settings.CloseRequested += handler);
                    break;
                case AIChatPage ai:
                    WireW6PageEvents(
                        handler => ai.RouteRequested += handler,
                        handler => ai.CloseRequested += handler);
                    break;
                case ManageTemplatePlaceholdersPage placeholders:
                    WireW6PageEvents(
                        handler => placeholders.RouteRequested += handler,
                        handler => placeholders.CloseRequested += handler);
                    break;
                case MaterialPricesPage materialPrices:
                    WireW6PageEvents(
                        handler => materialPrices.RouteRequested += handler,
                        handler => materialPrices.CloseRequested += handler);
                    break;
                case ManageEngineersPage engineers:
                    WireW6PageEvents(
                        handler => engineers.RouteRequested += handler,
                        handler => engineers.CloseRequested += handler);
                    break;
                case ManageLicenseCostsPage licenseCosts:
                    WireW6PageEvents(
                        handler => licenseCosts.RouteRequested += handler,
                        handler => licenseCosts.CloseRequested += handler);
                    break;
                case ManageClientModelsPage clientModels:
                    WireW6PageEvents(
                        handler => clientModels.RouteRequested += handler,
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
        /// اشتراكا صفحة W6 بمسار واحد: طلب مسار لتنقل Shell
        /// وإغلاق للرجوع — فلا صفحة بلا RouteRequested مشترك.
        /// </summary>
        private void WireW6PageEvents(
            Action<EventHandler<HomeRouteRequest>> subscribeRoute,
            Action<EventHandler<bool?>> subscribeClose)
        {
            subscribeRoute((_, request) =>
                _ = NavigateHomeRouteAsync(request));
            subscribeClose((_, _) => _ = GoBackAsync());
        }

        /// <summary>
        /// طلب مسار W4: تولّي التنقل بضبط Handled، والمعاملات
        /// كما هي لمسار السجل الموحد الاسم.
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
                        ShellParameterKeys.Section) != null
                    // رابط عميق وأنت في الوجهة نفسها: تبويب
                    // تقرير/مهمة/إشعار بعينه يُطبَّق على
                    // النسخة الحالية لا يُتجاهل صامتًا.
                    || parameters.GetString(
                        ShellParameterKeys.ReportTab) != null
                    || parameters.GetString(
                        ShellParameterKeys.TodoId) != null
                    || parameters.GetString(
                        ShellParameterKeys.NotificationId) != null);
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
            RefreshNavigationButtons();
            _ = RefreshHeaderBadgesAsync();
        }

        /// <summary>
        /// حالات أزرار شريط القائمة العلوية من تاريخ التنقل
        /// الفعلي وحده: خلف/أمام معطّلان عند طرفي التاريخ،
        /// وHome معطّل وأنت في الرئيسية. التلميح يشرح سبب
        /// التعطيل ويظهر رغم التعطيل.
        /// </summary>
        private void RefreshNavigationButtons()
        {
            BackButton.IsEnabled = _navigation.CanGoBack;
            ForwardButton.IsEnabled = _navigation.CanGoForward;
            bool atHome = _navigation.Current?.Key == ShellRoutes.Home;
            HomeButton.IsEnabled = !atHome;
            BackButton.ToolTip = _navigation.CanGoBack
                ? "خلف — الصفحة السابقة"
                : "لا توجد صفحة سابقة";
            ForwardButton.ToolTip = _navigation.CanGoForward
                ? "أمام — الصفحة التالية"
                : "لا توجد صفحة تالية";
            HomeButton.ToolTip = atHome
                ? "أنت في الصفحة الرئيسية"
                : "Home — الصفحة الرئيسية";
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
                || current is GlobalSearchWindow
                || current is HelpWindow;
            if (!fromShellWorld)
                return false;

            if (destination is LoginPage login)
            {
                // الخروج حُسم وتأكد في مصدره ومُسح المستخدم؛
                // هنا إغلاق عالم الـShell وإظهار الدخول فقط
                _closingApproved = true;
                WindowStateService.CaptureAndPersist(this);
                login.Show();
                Close();
                return true;
            }

            // محتوى جاهز داخل نافذة حاملة: يُستضاف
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
                _pendingRouteKey = readyKey;
                _ = NavigateRouteAsync(readyKey);
                return true;
            }

            return false;
        }

        /// <summary>
        /// محتوى نافذة حاملة الجاهز: حوارات مركزة بمدخلها
        /// الصريح، أو محتوى نافذة عامة كما هو.
        /// </summary>
        private static FrameworkElement? ReadyContentOf(Window destination) =>
            destination switch
            {
                HelpWindow window => window.HostedContent,
                AboutWindow window => window.HostedContent,
                Settings.AISettingsWindow window =>
                    window.HostedContent,
                MergeConflictsWindow window => window.HostedContent,
                _ => destination.Content as FrameworkElement
            };
    }
}
