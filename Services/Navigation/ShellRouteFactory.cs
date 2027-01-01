// ShellRouteFactory.cs — إنشاء محتوى/نوافذ/حوارات المسارات (W1-wire).
//
// المصنع وحده يعرف أنواع محتوى الكتّاب وعقودهم؛ السجل وخدمة
// التنقل والهيكل لا يعرفانها. كل وجهة حوّلها كاتبها (W2–W6)
// تُستضاف هنا بمحتواها الحقيقي ومعاملات رابطها العميق ونيّتها،
// بعقد صريح مكتوب النوع في ShellHostedContent — لا انعكاس.
// كل وجهة مستضافة بمحتواها الحقيقي أو حوار مركز.
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.Settings;
using SimpleAccountingAppNew.Views.OwnersUnion;
using SimpleAccountingAppNew.Views.ServiceProviders;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;
using SimpleAccountingAppNew.Views.Accounting;
using SimpleAccountingAppNew.Views.ProfessionalDrafts;
using SimpleAccountingAppNew.Views.Plan4;
using SimpleAccountingAppNew.Views.Ui;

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
                ShellRoutes.Notifications =>
                    Notifications(new NotificationsPage()),
                ShellRoutes.Todo => Todo(),
                ShellRoutes.Contracts => Contracts(
                    new ProfessionalContractsPage(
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
                ShellRoutes.MaterialPrices => ReportsAdminPage(
                    new MaterialPricesPage(),
                    page => page.IsShellHosted = true),
                ShellRoutes.ManageEngineers => ReportsAdminPage(
                    new ManageEngineersPage(),
                    page => page.IsShellHosted = true),
                ShellRoutes.ManageLicenseCosts => ReportsAdminPage(
                    new ManageLicenseCostsPage(),
                    page => page.IsShellHosted = true),
                ShellRoutes.ManageClientModels => ReportsAdminPage(
                    new ManageClientModelsPage(),
                    page => page.IsShellHosted = true),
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
                ShellRoutes.OwnersUnion => OwnersUnion(parameters),
                ShellRoutes.ServiceProvider => ServiceProvider(),

                // W6 — التقارير والإدارة والإعدادات
                ShellRoutes.ReportsCenter =>
                    ReportsAdmin(new ReportsCenterWindowContent()),
                ShellRoutes.AdvancedReports =>
                    ReportsAdmin(new AdvancedReportsWindowContent()),
                ShellRoutes.CustomReport =>
                    ReportsAdmin(new CustomReportWindowContent()),
                ShellRoutes.TreasuryReports =>
                    ReportsAdmin(new TreasuryReportsPageContent()),
                ShellRoutes.CashFlowForecast =>
                    ReportsAdmin(new CashFlowForecastWindowContent()),
                ShellRoutes.ExportAudit =>
                    ReportsAdmin(new ExportAuditWindowContent()),
                ShellRoutes.AuditTrail =>
                    ReportsAdmin(new AuditTrailWindowContent()),
                ShellRoutes.ShadowLedger =>
                    ReportsAdmin(new ShadowLedgerContent()),
                ShellRoutes.ProfessionalDrafts =>
                    ReportsAdmin(new ProfessionalDraftsContent()),
                ShellRoutes.Dashboard =>
                    ReportsAdmin(new DashboardPageContent()),
                ShellRoutes.Employees => Employees(parameters),
                ShellRoutes.DocumentExpiries => ReportsAdmin(
                    new DocumentExpiriesContent(
                        parameters.GetInt(ShellParameterKeys.DocumentId))),
                ShellRoutes.SupplierQuotes => ReportsAdmin(
                    new SupplierQuotesContent(
                        parameters.GetInt(ShellParameterKeys.QuoteRequestId))),
                ShellRoutes.Users =>
                    ReportsAdmin(new UserManagementPageContent()),
                ShellRoutes.Backup =>
                    ReportsAdmin(new BackupRestoreWindowContent(
                        scrollToCloudSync: parameters.GetString(
                            ShellParameterKeys.Section) == "cloudSync")),
                ShellRoutes.Settings => Settings(parameters),
                ShellRoutes.Companies => Wrap(new CompaniesPage()),
                ShellRoutes.AiChat => ReportsAdminPage(
                    new AIChatPage(),
                    page => page.IsShellHosted = true),
                ShellRoutes.ManageTemplatePlaceholders =>
                    ReportsAdminPage(
                        new ManageTemplatePlaceholdersPage(),
                        page => page.IsShellHosted = true),
                // خطة 4 — كل قسم بشريط طباعة/تصدير موحد
                // (نقطة 11) يلتقط جداوله المعروضة؛ اتحاد
                // الملاك شاشته الموحدة بتبويبيها وشريطيها،
                // ومساره القديم رابط عميق لتبويب الحوكمة.
                ShellRoutes.Plan4Gl => Plan4Section(
                    new GlContent(), ShellRoutes.Plan4Gl),
                ShellRoutes.Plan4OwnersUnion => OwnersUnionUnified(
                    parameters, openGovernanceTab: true),
                ShellRoutes.Plan4Crm => Plan4Section(
                    new CrmContent(), ShellRoutes.Plan4Crm),
                ShellRoutes.Plan4Compliance => Plan4Section(
                    new ComplianceContent(),
                    ShellRoutes.Plan4Compliance),
                ShellRoutes.Plan4HrPartners => Plan4Section(
                    new HrPartnersContent(), ShellRoutes.Plan4HrPartners),
                ShellRoutes.Plan4SiteControl => Plan4Section(
                    new SiteControlContent(), ShellRoutes.Plan4SiteControl),
                ShellRoutes.Plan4FinanceControl => Plan4Section(
                    new FinanceControlContent(),
                    ShellRoutes.Plan4FinanceControl),
                ShellRoutes.Plan4Modules => Plan4Section(
                    new ModulesContent(), ShellRoutes.Plan4Modules),
                ShellRoutes.Plan4Postgres => Plan4Section(
                    new PostgresContent(), ShellRoutes.Plan4Postgres),
                // نقطتا Claude 1+8: فترات فعلية واعتمادات تجاوز
                ShellRoutes.AccountingPeriods =>
                    ReportsAdmin(new AccountingPeriodsContent()),
                ShellRoutes.OverrunApprovals =>
                    ReportsAdmin(new OverrunApprovalsContent()),
                _ => throw new InvalidOperationException(
                    $"المسار {route.Key} ليس محتوى مستضافًا.")
            };

        /// <summary>
        /// تغليف محتوى جاهز (من اعتراض التنقل القائم) بعقده
        /// الصريح نفسه، فلا نسخة ثانية
        /// بلا معاملات ولا انعكاس لقراءتها.
        /// </summary>
        public static ShellHostedContent? WrapExistingContent(
            FrameworkElement element) => element switch
        {
            HomeContentControl home => Home(home),
            NotificationsPage page => Notifications(page),
            TodoPage todo => Todo(todo),
            ProfessionalContractsPage contracts => Contracts(contracts),
            ClientsPageContent clients => Clients(clients),
            ClientsSummaryPageContent balances => ClientBalances(balances),
            ExcelFilesPageContent files => ReportsAdmin(files),
            MaterialPricesPage page => ReportsAdminPage(
                page, p => p.IsShellHosted = true),
            ManageEngineersPage page => ReportsAdminPage(
                page, p => p.IsShellHosted = true),
            ManageLicenseCostsPage page => ReportsAdminPage(
                page, p => p.IsShellHosted = true),
            ManageClientModelsPage page => ReportsAdminPage(
                page, p => p.IsShellHosted = true),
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
            OwnersUnionContent owners => OwnersUnion(owners),
            OwnersUnionSectionContent ownersSection =>
                OwnersUnionGovernance(ownersSection),
            OwnersUnionUnifiedContent ownersUnified =>
                OwnersUnionUnified(ownersUnified),
            ServiceProviderContent provider => ServiceProvider(provider),
            DashboardPageContent dashboard => ReportsAdmin(dashboard),
            ReportsCenterWindowContent center => ReportsAdmin(center),
            AdvancedReportsWindowContent advanced => ReportsAdmin(advanced),
            CustomReportWindowContent custom => ReportsAdmin(custom),
            TreasuryReportsPageContent treasuryReports =>
                ReportsAdmin(treasuryReports),
            CashFlowForecastWindowContent cashFlow =>
                ReportsAdmin(cashFlow),
            ExportAuditWindowContent exportAudit =>
                ReportsAdmin(exportAudit),
            AuditTrailWindowContent auditTrail =>
                ReportsAdmin(auditTrail),
            ShadowLedgerContent shadowLedger =>
                ReportsAdmin(shadowLedger),
            AccountingPeriodsContent periods =>
                ReportsAdmin(periods),
            OverrunApprovalsContent overrunApprovals =>
                ReportsAdmin(overrunApprovals),
            ProfessionalDraftsContent professionalDrafts =>
                ReportsAdmin(professionalDrafts),
            HelpWindowContent help => ReportsAdmin(help),
            AboutWindowContent about => ReportsAdmin(about),
            AISettingsWindowContent aiSettings =>
                ReportsAdmin(aiSettings),
            MergeConflictsWindowContent conflicts =>
                ReportsAdmin(conflicts),
            EmployeesPageContent employees => Employees(employees),
            DocumentExpiriesContent documents => ReportsAdmin(documents),
            SupplierQuotesContent quotes => ReportsAdmin(quotes),
            UserManagementPageContent users => ReportsAdmin(users),
            BackupRestoreWindowContent backup => ReportsAdmin(backup),
            SettingsPage settings => Settings(settings),
            CompaniesPage companies => Wrap(companies),
            AIChatPage ai => ReportsAdminPage(
                ai, page => page.IsShellHosted = true),
            ManageTemplatePlaceholdersPage placeholders =>
                ReportsAdminPage(
                    placeholders, page => page.IsShellHosted = true),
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
                OwnersUnionContent => ShellRoutes.OwnersUnion,
                OwnersUnionSectionContent => ShellRoutes.Plan4OwnersUnion,
                OwnersUnionUnifiedContent => ShellRoutes.OwnersUnion,
                ServiceProviderContent => ShellRoutes.ServiceProvider,
                DashboardPageContent => ShellRoutes.Dashboard,
                ReportsCenterWindowContent => ShellRoutes.ReportsCenter,
                AdvancedReportsWindowContent => ShellRoutes.AdvancedReports,
                CustomReportWindowContent => ShellRoutes.CustomReport,
                TreasuryReportsPageContent => ShellRoutes.TreasuryReports,
                CashFlowForecastWindowContent =>
                    ShellRoutes.CashFlowForecast,
                ExportAuditWindowContent => ShellRoutes.ExportAudit,
                AuditTrailWindowContent => ShellRoutes.AuditTrail,
                ShadowLedgerContent => ShellRoutes.ShadowLedger,
                AccountingPeriodsContent =>
                    ShellRoutes.AccountingPeriods,
                OverrunApprovalsContent =>
                    ShellRoutes.OverrunApprovals,
                ProfessionalDraftsContent => ShellRoutes.ProfessionalDrafts,
                HelpWindowContent => ShellRoutes.Help,
                AboutWindowContent => ShellRoutes.About,
                AISettingsWindowContent => ShellRoutes.AiSettings,
                MergeConflictsWindowContent =>
                    ShellRoutes.MergeConflicts,
                EmployeesPageContent => ShellRoutes.Employees,
                DocumentExpiriesContent => ShellRoutes.DocumentExpiries,
                SupplierQuotesContent => ShellRoutes.SupplierQuotes,
                UserManagementPageContent => ShellRoutes.Users,
                BackupRestoreWindowContent => ShellRoutes.Backup,
                SettingsPage => ShellRoutes.Settings,
                CompaniesPage => ShellRoutes.Companies,
                AIChatPage => ShellRoutes.AiChat,
                ManageTemplatePlaceholdersPage =>
                    ShellRoutes.ManageTemplatePlaceholders,
                _ => null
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
                ShellRoutes.MergeConflicts => AppProfile.IsTrial
                    ? new MergeConflictsWindow(
                        GoogleDriveSyncService.GetLiveDatabasePath())
                        { Owner = owner }
                    : throw new InvalidOperationException(
                        "تعارضات مزامنة SQLite غير متاحة إنتاجيًا؛ "
                        + "PostgreSQL على السيرفر المُدار هي القاعدة الأساسية."),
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
        //
        // عقد واحد لكل محتوى بعقد دورة حياة رسمي
        // (IShellPageLifecycle): OnShellRefresh بالمعاملات عند
        // التفعيل وتغير المعامل و«أنت هنا» بنية/قسم،
        // وOnShellDispose عند الإزالة النهائية فقط، ومصدر
        // الاتساخ الكامل (حفظ/تجاهل/بقاء) حيث وُجد — لا
        // hasUnsavedChanges وحده يخفي الحفظ عن الحارس.

        private static ShellHostedContent Home(HomeContentControl home) =>
            new(home, refresh: () => home.RefreshAsync());

        private static ShellHostedContent Wrap(FrameworkElement element) =>
            new(element);

        // الإشعارات: تحديث بالمعاملات حتى يصل رابط نواة
        // اليوم العميق (notificationId) للصفحة نفسها.
        private static ShellHostedContent Notifications(
            NotificationsPage page) =>
            new(page,
                refresh: () => page.RefreshAsync(),
                refreshWithParameters: parameters =>
                    page.RefreshAsync(parameters));

        /// <summary>
        /// تغليف محتوى بعقد دورة الحياة الرسمي: تحديث
        /// بالمعاملات وتنظيف نهائي ومصدر اتساخ كامل اختياري.
        /// </summary>
        private static ShellHostedContent Lifecycle(
            FrameworkElement element,
            IShellPageLifecycle lifecycle,
            IUnsavedChangesSource? dirtySource = null) =>
            new(element,
                cleanup: lifecycle.OnShellDispose,
                dirtySource: dirtySource,
                refreshWithParameters: parameters =>
                {
                    lifecycle.OnShellRefresh(parameters);
                    return Task.CompletedTask;
                });

        private static ShellHostedContent Todo(TodoPage? existing = null)
        {
            TodoPage todo = existing ?? new TodoPage();
            todo.SetHostedInShell(true);
            return Lifecycle(todo, todo, todo);
        }

        private static ShellHostedContent Contracts(
            ProfessionalContractsPage page) =>
            Lifecycle(page, page);

        private static ShellHostedContent Clients(
            NavigationParameters parameters) =>
            Clients(new ClientsPageContent(
                parameters.GetInt(ShellParameterKeys.ClientId),
                parameters.GetString(ShellParameterKeys.Intent)
                    == ShellIntents.Add));

        // cleanup المصنع ينادي OnShellDispose نفسه (إلغاء
        // التحميل وفك تتبع الاتساخ)، لا ترك النسخة بلا تنظيف
        private static ShellHostedContent Clients(ClientsPageContent content) =>
            Lifecycle(content, content, content);

        private static ShellHostedContent ClientBalances(
            NavigationParameters parameters) =>
            ClientBalances(new ClientsSummaryPageContent(
                parameters.GetInt(ShellParameterKeys.ClientId)));

        // OnShellDispose يشمل OnHostLeaving داخله؛ استدعاؤه
        // وحده يمنع بقاء تحميل/اشتراكات بعد الإزالة النهائية
        private static ShellHostedContent ClientBalances(
            ClientsSummaryPageContent content) =>
            Lifecycle(content, content);

        private static ShellHostedContent Sites(
            SiteManagementContent? existing = null)
        {
            SiteManagementContent content =
                existing ?? new SiteManagementContent();
            content.SetHostedInShell(true);
            return Lifecycle(content, content, content);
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
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent SiteTemplates(
            SiteTemplatesContent? existing = null)
        {
            SiteTemplatesContent content =
                existing ?? new SiteTemplatesContent();
            content.SetHostedInShell(true);
            return Lifecycle(content, content, content);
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
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent Workflow(
            WorkflowDashboardContent? existing = null)
        {
            WorkflowDashboardContent content =
                existing ?? new WorkflowDashboardContent();
            content.SetHostedInShell(true);
            return Lifecycle(content, content, content);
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
            return Lifecycle(content, content, content);
        }

        // W5: IsHostedInShell قبل العرض، وOnShellRefresh
        // بالمعاملات (clientId/intent...) عند التفعيل وتغير
        // المعامل، وOnShellDispose عند الإزالة، والحارس من
        // المصدر الكامل — النيات يطبقها المحتوى نفسه بمساره
        // وصلاحيته، فلا تركيز/نقر زر بالاسم من المصنع.
        private static ShellHostedContent ClientAccounts(
            NavigationParameters parameters) =>
            ClientAccounts(new AccountsContent(
                parameters.GetInt(ShellParameterKeys.ClientId)));

        private static ShellHostedContent ClientAccounts(
            AccountsContent content)
        {
            content.IsHostedInShell = true;
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent Treasury(
            TreasuryPage? existing = null)
        {
            TreasuryPage page = existing ?? new TreasuryPage();
            page.IsHostedInShell = true;
            return Lifecycle(page, page, page);
        }

        private static ShellHostedContent Suppliers(
            NavigationParameters parameters) =>
            Suppliers(new SuppliersContent(
                parameters.GetInt(ShellParameterKeys.SupplierId)));

        private static ShellHostedContent Suppliers(SuppliersContent content)
        {
            content.IsHostedInShell = true;
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent PurchaseInvoices(
            NavigationParameters parameters) =>
            PurchaseInvoices(new PurchaseInvoicesContent(
                parameters.GetInt(ShellParameterKeys.ClientId),
                clientDirect: false,
                preselectedInvoiceId:
                    parameters.GetInt(ShellParameterKeys.InvoiceId)));

        private static ShellHostedContent PurchaseInvoices(
            PurchaseInvoicesContent content)
        {
            content.IsHostedInShell = true;
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent SupplierPayments(
            NavigationParameters parameters) =>
            SupplierPayments(new SupplierPaymentsContent());

        private static ShellHostedContent SupplierPayments(
            SupplierPaymentsContent content)
        {
            content.IsHostedInShell = true;
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent SupplierStatement(
            SupplierAccountStatementContent? existing = null)
        {
            SupplierAccountStatementContent content =
                existing ?? new SupplierAccountStatementContent();
            content.IsHostedInShell = true;
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent OfficeExpenses(
            NavigationParameters parameters) =>
            OfficeExpenses(new OfficeAccountsContent(
                parameters.GetInt(ShellParameterKeys.ExpenseId)));

        private static ShellHostedContent OfficeExpenses(
            OfficeAccountsContent content)
        {
            content.IsHostedInShell = true;
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent TreasuryHistory(
            TreasuryHistoryContent? existing = null)
        {
            TreasuryHistoryContent content =
                existing ?? new TreasuryHistoryContent();
            content.IsHostedInShell = true;
            return Lifecycle(content, content, content);
        }

        private static ShellHostedContent Partners(
            NavigationParameters parameters) =>
            Partners(new PartnersContent(
                parameters.GetInt(ShellParameterKeys.ProjectId)));

        private static ShellHostedContent Partners(PartnersContent content)
        {
            content.IsHostedInShell = true;
            return Lifecycle(content, content, content);
        }

        // نقطة 11: مدخلا اتحاد الملاك وجهة واحدة موحدة
        // بمنتقي مشترك وتبويبين؛ owners-union يفتح التشغيل
        // والمال، وplan4-owners-union (رابط عميق مخفي)
        // يفتح الصناديق والحوكمة على نفس الشاشة والاتحاد.
        private static ShellHostedContent OwnersUnion(
            NavigationParameters parameters) =>
            OwnersUnionUnified(parameters, openGovernanceTab: false);

        private static ShellHostedContent OwnersUnionUnified(
            NavigationParameters parameters,
            bool openGovernanceTab)
        {
            int? associationId =
                parameters.GetInt(ShellParameterKeys.AssociationId);
            var content = new OwnersUnionUnifiedContent(
                openGovernanceTab, associationId);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(associationId),
                cleanup: content.DisposeContent);
        }

        private static ShellHostedContent OwnersUnion(
            OwnersUnionContent existing)
        {
            var content = new OwnersUnionUnifiedContent(
                existingOperations: existing);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(),
                cleanup: content.DisposeContent);
        }

        private static ShellHostedContent OwnersUnionGovernance(
            OwnersUnionSectionContent existing)
        {
            var content = new OwnersUnionUnifiedContent(
                openGovernanceTab: true,
                existingGovernance: existing);
            return new ShellHostedContent(content,
                refresh: () => content.RefreshAsync(),
                cleanup: content.DisposeContent);
        }

        private static ShellHostedContent OwnersUnionUnified(
            OwnersUnionUnifiedContent existing) =>
            new(existing,
                refresh: () => existing.RefreshAsync(),
                cleanup: existing.DisposeContent);

        /// <summary>قسم خطة 4 بشريط طباعة/تصديره الموحد.</summary>
        private static ShellHostedContent Plan4Section(
            FrameworkElement content, string routeKey) =>
            Wrap(SectionReportToolbar.Wrap(content, routeKey));

        private static ShellHostedContent ServiceProvider() =>
            ServiceProvider(new ServiceProviderContent());

        private static ShellHostedContent ServiceProvider(
            ServiceProviderContent existing)
        {
            return new ShellHostedContent(existing,
                refresh: () => existing.RefreshAsync(),
                cleanup: existing.DisposeContent);
        }

        // W6 (عقد docs/shell-w6-wire-contract.md §4):
        // IsShellHosted قبل العرض، OnShellRefresh بالمعاملات
        // عند التفعيل وتغير المعامل و«أنت هنا» بنية/قسم،
        // OnShellDispose عند الإزالة النهائية فقط، وdirtySource
        // هو المحتوى/الصفحة نفسه حتى يعرض الحارس
        // حفظ/تجاهل/بقاء لا تجاهل/بقاء فقط.
        private static ShellHostedContent ReportsAdmin(
            ReportsAdminContentBase content)
        {
            content.IsShellHosted = true;
            return Lifecycle(content, content, content);
        }

        /// <summary>
        /// صفحة W6 (إعدادات وفرعياتها وAIChat وعناصر
        /// القوالب): نفس عقد محتوى W6 حرفيًا — dirtySource
        /// وOnShellDispose وOnShellRefresh بالمعاملات.
        /// </summary>
        private static ShellHostedContent ReportsAdminPage<T>(
            T page, Action<T> markHosted)
            where T : Page, IShellPageLifecycle, IShellDirtySource
        {
            markHosted(page);
            return Lifecycle(page, page, page);
        }

        private static ShellHostedContent Employees(
            NavigationParameters parameters) =>
            Employees(new EmployeesPageContent(
                parameters.GetInt(ShellParameterKeys.EmployeeId)));

        private static ShellHostedContent Employees(
            EmployeesPageContent content) => ReportsAdmin(content);

        private static ShellHostedContent Settings(
            NavigationParameters parameters) =>
            Settings(new SettingsPage());

        private static ShellHostedContent Settings(SettingsPage page) =>
            ReportsAdminPage(page, p => p.IsShellHosted = true);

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
