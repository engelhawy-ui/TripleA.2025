// ShellRouteFactory.cs — إنشاء محتوى/نوافذ/حوارات المسارات (W1-wire).
//
// المصنع وحده يعرف أنواع محتوى الكتّاب وعقودهم؛ السجل وخدمة
// التنقل والهيكل لا يعرفانها. كل وجهة حوّلها كاتبها (W2–W6)
// تُستضاف هنا بمحتواها الحقيقي ومعاملات رابطها العميق ونيّتها،
// بعقد صريح مكتوب النوع في ShellHostedContent — لا انعكاس.
// الباقي LegacyWindow أربع وجهات فقط لم يسلّم كاتبها محتوى
// مستضافًا بعد، وسبب كل واحدة في سجلها (LegacyReason).
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.Settings;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew.Services.Navigation
{
    public static class ShellRouteFactory
    {
        /// <summary>
        /// محتوى مستضاف داخل الـShell بعقده الصريح. المعاملات
        /// والنيات تُمرَّر لمنشئات المحتوى القائمة نفسها؛ ما لا
        /// منشئ له (نية إضافة في الحسابات) يُنفَّذ بعد التحميل
        /// بمسار الصفحة القائم نفسه.
        /// </summary>
        public static ShellHostedContent CreateHostedContent(
            ShellRoute route, NavigationParameters parameters) =>
            route.Key switch
            {
                // الرئيسية الحقيقية (W2): أحداثها يربطها الهيكل
                ShellRoutes.Home => Home(new HomeContentControl()),
                ShellRoutes.Notifications => WrapPage(new NotificationsPage(),
                    page => page.RefreshAsync()),
                ShellRoutes.Todo => Todo(),
                ShellRoutes.Contracts => Wrap(new ProfessionalContractsPage(
                    parameters.GetInt(ShellParameterKeys.ContractId),
                    ParseContractSource(parameters),
                    parameters.GetInt(ShellParameterKeys.ClientId))),

                // W3 — العملاء
                ShellRoutes.Clients => Clients(parameters),
                ShellRoutes.ClientBalances => ClientBalances(parameters),
                ShellRoutes.ClientExcelFiles => ReportsAdmin(
                    new ExcelFilesPageContent(
                        parameters.GetInt(ShellParameterKeys.ClientId)
                        ?? throw new InvalidOperationException(
                            "ملفات Excel تحتاج عميلًا محددًا."))),
                ShellRoutes.MaterialPrices => Wrap(new MaterialPricesPage()),
                ShellRoutes.ManageEngineers => Wrap(new ManageEngineersPage()),
                ShellRoutes.ManageLicenseCosts =>
                    Wrap(new ManageLicenseCostsPage()),
                ShellRoutes.ManageClientModels =>
                    Wrap(new ManageClientModelsPage()),
                ShellRoutes.AutoCadImport => Wrap(new AutoCADImportPage()),

                // W4 — المواقع والمعاملات
                ShellRoutes.Sites => Sites(),
                ShellRoutes.SiteProject => SiteProject(parameters),
                ShellRoutes.SiteTemplates => SiteTemplates(),
                ShellRoutes.SiteReports => SiteReports(parameters),
                ShellRoutes.Workflow => Workflow(),
                ShellRoutes.WorkflowDetails => WorkflowDetails(parameters),

                // W5 — الحسابات
                ShellRoutes.ClientAccounts => ClientAccounts(parameters),
                ShellRoutes.Treasury => Treasury(),
                ShellRoutes.Suppliers => Suppliers(parameters),
                ShellRoutes.PurchaseInvoices => PurchaseInvoices(parameters),
                ShellRoutes.SupplierPayments => SupplierPayments(parameters),
                ShellRoutes.SupplierStatement => SupplierStatement(),
                ShellRoutes.OfficeExpenses => OfficeExpenses(parameters),
                ShellRoutes.TreasuryHistory => TreasuryHistory(),
                ShellRoutes.Partners => Partners(parameters),

                // W6 — التقارير والإدارة والإعدادات
                ShellRoutes.ReportsCenter =>
                    ReportsAdmin(new ReportsCenterWindowContent()),
                ShellRoutes.AdvancedReports =>
                    ReportsAdmin(new AdvancedReportsWindowContent()),
                ShellRoutes.CustomReport =>
                    ReportsAdmin(new CustomReportWindowContent()),
                ShellRoutes.TreasuryReports =>
                    ReportsAdmin(new TreasuryReportsPageContent()),
                ShellRoutes.Employees => Employees(parameters),
                ShellRoutes.Users =>
                    ReportsAdmin(new UserManagementPageContent()),
                ShellRoutes.Backup =>
                    ReportsAdmin(new BackupRestoreWindowContent()),
                ShellRoutes.Settings => Settings(parameters),
                ShellRoutes.AiChat => AiChat(),
                ShellRoutes.ManageTemplatePlaceholders =>
                    TemplatePlaceholders(),
                _ => throw new InvalidOperationException(
                    $"المسار {route.Key} ليس محتوى مستضافًا.")
            };

        /// <summary>
        /// تغليف محتوى جاهز (فُصل عن غلافه الكلاسيكي في اعتراض
        /// التنقل القائم) بعقده الصريح نفسه، فلا نسخة ثانية
        /// بلا معاملات ولا انعكاس لقراءتها.
        /// </summary>
        public static ShellHostedContent? WrapExistingContent(
            FrameworkElement element) => element switch
        {
            HomeContentControl home => Home(home),
            NotificationsPage page => WrapPage(page, p => p.RefreshAsync()),
            TodoPage todo => Todo(todo),
            ProfessionalContractsPage contracts => Wrap(contracts),
            ClientsPageContent clients => Clients(clients),
            ClientsSummaryPageContent balances => ClientBalances(balances),
            ExcelFilesPageContent files => ReportsAdmin(files),
            MaterialPricesPage page => Wrap(page),
            ManageEngineersPage page => Wrap(page),
            ManageLicenseCostsPage page => Wrap(page),
            ManageClientModelsPage page => Wrap(page),
            AutoCADImportPage page => Wrap(page),
            SiteManagementContent sites => Sites(sites),
            SiteProjectDetailsContent project => SiteProject(project),
            SiteTemplatesContent templates => SiteTemplates(templates),
            SiteReportsContent reports => SiteReports(reports),
            WorkflowDashboardContent workflow => Workflow(workflow),
            WorkflowDetailsContent details => WorkflowDetails(details),
            AccountsContent accounts => ClientAccounts(accounts),
            TreasuryPage treasury => Treasury(treasury),
            SuppliersContent suppliers => Suppliers(suppliers),
            PurchaseInvoicesContent invoices => PurchaseInvoices(invoices),
            SupplierPaymentsContent payments => SupplierPayments(payments),
            SupplierAccountStatementContent statement =>
                SupplierStatement(statement),
            OfficeAccountsContent expenses => OfficeExpenses(expenses),
            TreasuryHistoryContent history => TreasuryHistory(history),
            PartnersContent partners => Partners(partners),
            ReportsCenterWindowContent center => ReportsAdmin(center),
            AdvancedReportsWindowContent advanced => ReportsAdmin(advanced),
            CustomReportWindowContent custom => ReportsAdmin(custom),
            TreasuryReportsPageContent treasuryReports =>
                ReportsAdmin(treasuryReports),
            EmployeesPageContent employees => Employees(employees),
            UserManagementPageContent users => ReportsAdmin(users),
            BackupRestoreWindowContent backup => ReportsAdmin(backup),
            SettingsPage settings => Settings(settings),
            AIChatPage ai => AiChat(ai),
            ManageTemplatePlaceholdersPage placeholders =>
                TemplatePlaceholders(placeholders),
            _ => null
        };

        /// <summary>مسار المحتوى الجاهز من نوعه الصريح، أو null.</summary>
        public static string? RouteKeyForContent(FrameworkElement element) =>
            element switch
            {
                HomeContentControl => ShellRoutes.Home,
                NotificationsPage => ShellRoutes.Notifications,
                TodoPage => ShellRoutes.Todo,
                ProfessionalContractsPage => ShellRoutes.Contracts,
                ClientsPageContent => ShellRoutes.Clients,
                ClientsSummaryPageContent => ShellRoutes.ClientBalances,
                ExcelFilesPageContent => ShellRoutes.ClientExcelFiles,
                MaterialPricesPage => ShellRoutes.MaterialPrices,
                ManageEngineersPage => ShellRoutes.ManageEngineers,
                ManageLicenseCostsPage => ShellRoutes.ManageLicenseCosts,
                ManageClientModelsPage => ShellRoutes.ManageClientModels,
                AutoCADImportPage => ShellRoutes.AutoCadImport,
                SiteManagementContent => ShellRoutes.Sites,
                SiteProjectDetailsContent => ShellRoutes.SiteProject,
                SiteTemplatesContent => ShellRoutes.SiteTemplates,
                SiteReportsContent => ShellRoutes.SiteReports,
                WorkflowDashboardContent => ShellRoutes.Workflow,
                WorkflowDetailsContent => ShellRoutes.WorkflowDetails,
                AccountsContent => ShellRoutes.ClientAccounts,
                TreasuryPage => ShellRoutes.Treasury,
                SuppliersContent => ShellRoutes.Suppliers,
                PurchaseInvoicesContent => ShellRoutes.PurchaseInvoices,
                SupplierPaymentsContent => ShellRoutes.SupplierPayments,
                SupplierAccountStatementContent =>
                    ShellRoutes.SupplierStatement,
                OfficeAccountsContent => ShellRoutes.OfficeExpenses,
                TreasuryHistoryContent => ShellRoutes.TreasuryHistory,
                PartnersContent => ShellRoutes.Partners,
                ReportsCenterWindowContent => ShellRoutes.ReportsCenter,
                AdvancedReportsWindowContent => ShellRoutes.AdvancedReports,
                CustomReportWindowContent => ShellRoutes.CustomReport,
                TreasuryReportsPageContent => ShellRoutes.TreasuryReports,
                EmployeesPageContent => ShellRoutes.Employees,
                UserManagementPageContent => ShellRoutes.Users,
                BackupRestoreWindowContent => ShellRoutes.Backup,
                SettingsPage => ShellRoutes.Settings,
                AIChatPage => ShellRoutes.AiChat,
                ManageTemplatePlaceholdersPage =>
                    ShellRoutes.ManageTemplatePlaceholders,
                _ => null
            };

        /// <summary>
        /// النوافذ الأربع الباقية فقط (سبب كل واحدة في سجلها):
        /// لم يسلّم كاتبها محتوى مستضافًا بعد.
        /// </summary>
        public static Window CreateLegacyWindow(
            ShellRoute route, NavigationParameters parameters) =>
            route.Key switch
            {
                ShellRoutes.Dashboard => new DashboardPage(),
                ShellRoutes.CashFlowForecast => new CashFlowForecastWindow(),
                ShellRoutes.ExportAudit => new ExportAuditWindow(),
                ShellRoutes.AuditTrail => new AuditTrailWindow(),
                _ => throw new InvalidOperationException(
                    $"المسار {route.Key} ليس نافذة قديمة.")
            };

        /// <summary>
        /// حوار مركز بمالك هو الـShell. البحث الشامل يرفع وجهته
        /// بمعاملاتها إلى الهيكل بدل فتح نوافذ بنفسه.
        /// </summary>
        public static Window CreateDialog(
            ShellRoute route, Window owner,
            Action<string> openHelpScreen,
            Action<HomeRouteRequest>? onRouteRequested = null) =>
            route.Key switch
            {
                ShellRoutes.GlobalSearch => GlobalSearch(owner, onRouteRequested),
                ShellRoutes.Help =>
                    new HelpWindow(openHelpScreen) { Owner = owner },
                ShellRoutes.About =>
                    new AboutWindow { Owner = owner },
                ShellRoutes.AiSettings =>
                    new AISettingsWindow { Owner = owner },
                ShellRoutes.MergeConflicts => new MergeConflictsWindow(
                    GoogleDriveSyncService.GetLiveDatabasePath())
                    { Owner = owner },
                _ => throw new InvalidOperationException(
                    $"المسار {route.Key} ليس حوارًا.")
            };

        private static Window GlobalSearch(
            Window owner, Action<HomeRouteRequest>? onRouteRequested)
        {
            var window = new GlobalSearchWindow { Owner = owner };
            if (onRouteRequested != null)
                window.RouteRequested += (_, request) =>
                    onRouteRequested(request);
            return window;
        }

        // ---------- عقود الكتّاب الصريحة ----------

        private static ShellHostedContent Home(HomeContentControl home) =>
            new(home, refresh: () => home.RefreshAsync());

        private static ShellHostedContent Wrap(FrameworkElement element) =>
            new(element);

        private static ShellHostedContent WrapPage<T>(
            T page, Func<T, Task> refresh) where T : Page =>
            new(page, () => refresh(page));

        private static ShellHostedContent Todo(TodoPage? existing = null)
        {
            TodoPage todo = existing ?? new TodoPage();
            todo.SetHostedInShell(true);
            return new ShellHostedContent(todo,
                refresh: () => todo.RefreshAsync(),
                cleanup: todo.DisposeContent,
                dirtySource: todo);
        }

        private static ShellHostedContent Clients(
            NavigationParameters parameters) =>
            Clients(new ClientsPageContent(
                parameters.GetInt(ShellParameterKeys.ClientId),
                parameters.GetString(ShellParameterKeys.Intent)
                    == ShellIntents.Add));

        private static ShellHostedContent Clients(ClientsPageContent content) =>
            new(content, dirtySource: content);

        private static ShellHostedContent ClientBalances(
            NavigationParameters parameters) =>
            ClientBalances(new ClientsSummaryPageContent(
                parameters.GetInt(ShellParameterKeys.ClientId)));

        private static ShellHostedContent ClientBalances(
            ClientsSummaryPageContent content) =>
            new(content, cleanup: content.OnHostLeaving);

        private static ShellHostedContent Sites(
            SiteManagementContent? existing = null)
        {
            SiteManagementContent content =
                existing ?? new SiteManagementContent();
            content.SetHostedInShell(true);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(),
                cleanup: content.DisposeContent,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent SiteProject(
            NavigationParameters parameters) =>
            SiteProject(new SiteProjectDetailsContent(
                parameters.GetInt(ShellParameterKeys.ProjectId)
                ?? throw new InvalidOperationException(
                    "تفاصيل المشروع تحتاج مشروعًا محددًا.")));

        private static ShellHostedContent SiteProject(
            SiteProjectDetailsContent content)
        {
            content.SetHostedInShell(true);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(),
                cleanup: content.DisposeContent,
                dirtySource: content);
        }

        private static ShellHostedContent SiteTemplates(
            SiteTemplatesContent? existing = null)
        {
            SiteTemplatesContent content =
                existing ?? new SiteTemplatesContent();
            content.SetHostedInShell(true);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(),
                cleanup: content.DisposeContent,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent SiteReports(
            NavigationParameters parameters)
        {
            int? projectId =
                parameters.GetInt(ShellParameterKeys.ProjectId);
            return SiteReports(projectId.HasValue
                ? new SiteReportsContent(projectId.Value)
                : new SiteReportsContent());
        }

        private static ShellHostedContent SiteReports(
            SiteReportsContent content)
        {
            content.SetHostedInShell(true);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(),
                cleanup: content.DisposeContent,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent Workflow(
            WorkflowDashboardContent? existing = null)
        {
            WorkflowDashboardContent content =
                existing ?? new WorkflowDashboardContent();
            content.SetHostedInShell(true);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(),
                cleanup: content.DisposeContent,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent WorkflowDetails(
            NavigationParameters parameters) =>
            WorkflowDetails(new WorkflowDetailsContent(
                parameters.GetInt(ShellParameterKeys.WorkflowId)
                ?? throw new InvalidOperationException(
                    "تفاصيل المعاملة تحتاج معاملة محددة.")));

        private static ShellHostedContent WorkflowDetails(
            WorkflowDetailsContent content)
        {
            content.SetHostedInShell(true);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(),
                cleanup: content.DisposeContent,
                dirtySource: content);
        }

        // W5: IsHostedInShell قبل العرض، RefreshData عند
        // التفعيل، Cleanup عند الإزالة، والحارس من المصدر
        // الكامل حيث وُجد (موردون/فواتير/شركاء).
        private static ShellHostedContent ClientAccounts(
            NavigationParameters parameters)
        {
            var content = new AccountsContent(
                parameters.GetInt(ShellParameterKeys.ClientId));
            if (parameters.GetString(ShellParameterKeys.Intent)
                == ShellIntents.AddPayment)
            {
                // نية تسجيل دفعة: النموذج مضمّن في الصفحة
                // والعميل محدد سلفًا؛ التركيز على المبلغ عند
                // التحميل هو بدء الإدخال نفسه بلا مسار موازٍ.
                // بلا صلاحية إنشاء لا تركيز ولا إيحاء بإدخال.
                content.Loaded += (_, _) =>
                {
                    if (PermissionService.CanCurrentUser(
                            AppPermission.Create)
                        && content.FindName("AmountTextBox")
                            is TextBox amount)
                        amount.Focus();
                };
            }
            return ClientAccounts(content);
        }

        private static ShellHostedContent ClientAccounts(
            AccountsContent content)
        {
            content.IsHostedInShell = true;
            return new ShellHostedContent(content,
                refresh: () => { content.RefreshData(); return Task.CompletedTask; },
                cleanup: content.Cleanup,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent Treasury(
            TreasuryPage? existing = null)
        {
            TreasuryPage page = existing ?? new TreasuryPage();
            page.IsHostedInShell = true;
            return new ShellHostedContent(page,
                refresh: () => { page.RefreshData(); return Task.CompletedTask; },
                cleanup: page.Cleanup,
                hasUnsavedChanges: () => page.HasUnsavedChanges);
        }

        private static ShellHostedContent Suppliers(
            NavigationParameters parameters) =>
            Suppliers(new SuppliersContent(
                parameters.GetInt(ShellParameterKeys.SupplierId)));

        private static ShellHostedContent Suppliers(SuppliersContent content)
        {
            content.IsHostedInShell = true;
            return new ShellHostedContent(content,
                refresh: () => { content.RefreshData(); return Task.CompletedTask; },
                cleanup: content.Cleanup,
                dirtySource: content);
        }

        private static ShellHostedContent PurchaseInvoices(
            NavigationParameters parameters)
        {
            var content = new PurchaseInvoicesContent(
                parameters.GetInt(ShellParameterKeys.ClientId),
                clientDirect: false,
                preselectedInvoiceId:
                    parameters.GetInt(ShellParameterKeys.InvoiceId));
            if (parameters.GetString(ShellParameterKeys.Intent)
                == ShellIntents.Add)
            {
                // نية فاتورة جديدة بمسار زر الإضافة القائم نفسه
                // (TryNewShortcut) بعد التحميل، وبصلاحية إنشاء.
                content.Loaded += (_, _) =>
                {
                    if (PermissionService.CanCurrentUser(
                            AppPermission.Create))
                        content.TryNewShortcut();
                };
            }
            return PurchaseInvoices(content);
        }

        private static ShellHostedContent PurchaseInvoices(
            PurchaseInvoicesContent content)
        {
            content.IsHostedInShell = true;
            return new ShellHostedContent(content,
                refresh: () => { content.RefreshData(); return Task.CompletedTask; },
                cleanup: content.Cleanup,
                dirtySource: content);
        }

        private static ShellHostedContent SupplierPayments(
            NavigationParameters parameters)
        {
            var content = new SupplierPaymentsContent();
            if (parameters.GetString(ShellParameterKeys.Intent)
                == ShellIntents.Add)
            {
                // نية دفعة مورد جديدة: زر الإضافة القائم نفسه
                // (يفرض صلاحية Create ويبدأ النموذج) بعد التحميل.
                content.Loaded += (_, _) =>
                {
                    if (content.FindName("AddNewPaymentButton")
                        is Button add && add.IsEnabled)
                        add.RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                };
            }
            return SupplierPayments(content);
        }

        private static ShellHostedContent SupplierPayments(
            SupplierPaymentsContent content)
        {
            content.IsHostedInShell = true;
            return new ShellHostedContent(content,
                refresh: () => { content.RefreshData(); return Task.CompletedTask; },
                cleanup: content.Cleanup,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent SupplierStatement(
            SupplierAccountStatementContent? existing = null)
        {
            SupplierAccountStatementContent content =
                existing ?? new SupplierAccountStatementContent();
            content.IsHostedInShell = true;
            return new ShellHostedContent(content,
                refresh: () => { content.RefreshData(); return Task.CompletedTask; },
                cleanup: content.Cleanup,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent OfficeExpenses(
            NavigationParameters parameters) =>
            OfficeExpenses(new OfficeAccountsContent(
                parameters.GetInt(ShellParameterKeys.ExpenseId)));

        private static ShellHostedContent OfficeExpenses(
            OfficeAccountsContent content)
        {
            content.IsHostedInShell = true;
            return new ShellHostedContent(content,
                refresh: () => { content.RefreshData(); return Task.CompletedTask; },
                cleanup: content.Cleanup,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent TreasuryHistory(
            TreasuryHistoryContent? existing = null)
        {
            TreasuryHistoryContent content =
                existing ?? new TreasuryHistoryContent();
            content.IsHostedInShell = true;
            return new ShellHostedContent(content,
                refresh: () => { content.RefreshData(); return Task.CompletedTask; },
                cleanup: content.Cleanup,
                hasUnsavedChanges: () => content.HasUnsavedChanges);
        }

        private static ShellHostedContent Partners(
            NavigationParameters parameters) =>
            Partners(new PartnersContent(
                parameters.GetInt(ShellParameterKeys.ProjectId)));

        private static ShellHostedContent Partners(PartnersContent content)
        {
            content.IsHostedInShell = true;
            return new ShellHostedContent(content,
                refresh: () => { content.RefreshData(); return Task.CompletedTask; },
                cleanup: content.Cleanup,
                dirtySource: content);
        }

        // W6: IsShellHosted قبل العرض، RefreshOnActivate عند
        // التفعيل، OnHostClosing عند الإزالة النهائية، وحالة
        // الاتساخ المكشوفة لحارس المغادرة.
        private static ShellHostedContent ReportsAdmin(
            ReportsAdminContentBase content)
        {
            content.IsShellHosted = true;
            return new ShellHostedContent(content,
                refresh: () =>
                {
                    content.RefreshOnActivate();
                    return Task.CompletedTask;
                },
                cleanup: content.OnHostClosing,
                dirtySource: content as IUnsavedChangesSource,
                hasUnsavedChanges: () => content.HasUnsavedChanges,
                unsavedTitle: (content as IUnsavedChangesSource)
                    ?.UnsavedChangesTitle);
        }

        private static ShellHostedContent Employees(
            NavigationParameters parameters) =>
            Employees(new EmployeesPageContent(
                parameters.GetInt(ShellParameterKeys.EmployeeId)));

        private static ShellHostedContent Employees(
            EmployeesPageContent content) => ReportsAdmin(content);

        private static ShellHostedContent Settings(
            NavigationParameters parameters) =>
            Settings(new SettingsPage(
                scrollToCloudSync: parameters.GetString(
                    ShellParameterKeys.Section) == "cloudSync"));

        private static ShellHostedContent Settings(SettingsPage page)
        {
            page.IsShellHosted = true;
            return new ShellHostedContent(page,
                refresh: () =>
                {
                    page.RefreshOnActivate();
                    return Task.CompletedTask;
                },
                hasUnsavedChanges: () => page.HasUnsavedChanges,
                unsavedTitle: "الإعدادات");
        }

        private static ShellHostedContent AiChat(AIChatPage? existing = null)
        {
            AIChatPage page = existing ?? new AIChatPage();
            page.IsShellHosted = true;
            return new ShellHostedContent(page,
                refresh: () =>
                {
                    page.RefreshOnActivate();
                    return Task.CompletedTask;
                },
                hasUnsavedChanges: () => page.HasUnsavedChanges,
                unsavedTitle: "المساعد الذكي");
        }

        private static ShellHostedContent TemplatePlaceholders(
            ManageTemplatePlaceholdersPage? existing = null)
        {
            ManageTemplatePlaceholdersPage page =
                existing ?? new ManageTemplatePlaceholdersPage();
            page.IsShellHosted = true;
            return new ShellHostedContent(page,
                refresh: () =>
                {
                    page.RefreshOnActivate();
                    return Task.CompletedTask;
                },
                hasUnsavedChanges: () => page.HasUnsavedChanges,
                unsavedTitle: "عناصر القوالب");
        }

        private static GlobalSearchContractSource? ParseContractSource(
            NavigationParameters parameters) =>
            parameters.GetString(ShellParameterKeys.ContractSource) switch
            {
                "License" => GlobalSearchContractSource.License,
                "Supervision" => GlobalSearchContractSource.Supervision,
                "Legacy" => GlobalSearchContractSource.Legacy,
                _ => null
            };
    }
}
