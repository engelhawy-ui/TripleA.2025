// ShellRouteFactory.cs — إنشاء محتوى/نوافذ/حوارات المسارات (W1).
//
// المصنع وحده يعرف أنواع الصفحات القائمة؛ السجل وخدمة التنقل
// لا يعرفانها. عند تحويل صفحة في موجتها يتغير سطرها هنا
// وتصنيفها في السجل فقط، ولا يتغير أي مستهلك آخر.
// البارامترات غير المدعومة بعد في صفحة قائمة تُمرَّر حيث يوجد
// منشئ يقبلها فعلًا، ولا تُخترع سلوكيات جديدة هنا.
using System;
using System.Collections.Generic;
using System.Windows;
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
        /// محتوى مستضاف داخل الـShell: FrameworkElement عادة،
        /// أو HostedLegacyContent للرئيسية المستخرجة مؤقتًا عبر
        /// المحوّل حتى تحويل W2. باقي المستضافات Page/UserControl
        /// قائمة كما هي.
        /// </summary>
        public static object CreateHostedContent(
            ShellRoute route, NavigationParameters parameters,
            IReadOnlyDictionary<string, Action>? homeChromeActions = null) =>
            route.Key switch
            {
                ShellRoutes.Home => LegacyWindowAdapter.ExtractHome(
                    homeChromeActions),
                ShellRoutes.Notifications => new NotificationsPage(),
                ShellRoutes.Contracts => new ProfessionalContractsPage(
                    null,
                    parameters.GetInt(ShellParameterKeys.ContractId),
                    ParseContractSource(parameters)),
                ShellRoutes.Todo => new TodoPage(),
                ShellRoutes.AutoCadImport => new AutoCADImportPage(),
                ShellRoutes.Treasury => new TreasuryPage(),
                ShellRoutes.AiChat => new AIChatPage(),
                ShellRoutes.Settings => new SettingsPage(
                    scrollToCloudSync: parameters.GetString(
                        ShellParameterKeys.Section) == "cloudSync"),
                ShellRoutes.MaterialPrices => new MaterialPricesPage(),
                ShellRoutes.ManageEngineers => new ManageEngineersPage(),
                ShellRoutes.ManageLicenseCosts => new ManageLicenseCostsPage(),
                ShellRoutes.ManageClientModels => new ManageClientModelsPage(),
                ShellRoutes.ManageTemplatePlaceholders =>
                    new ManageTemplatePlaceholdersPage(),
                _ => throw new InvalidOperationException(
                    $"المسار {route.Key} ليس محتوى مستضافًا.")
            };

        /// <summary>
        /// نافذة رئيسية قديمة لم تُحوَّل بعد، ببارامترات رابطها
        /// العميق حيث يدعمها منشئها القائم.
        /// </summary>
        public static Window CreateLegacyWindow(
            ShellRoute route, NavigationParameters parameters) =>
            route.Key switch
            {
                ShellRoutes.ClientAccounts => new AccountsForm(
                    parameters.GetInt(ShellParameterKeys.ClientId)),
                ShellRoutes.Clients => new ClientsPage(),
                ShellRoutes.ClientBalances => new ClientsSummaryPage(),
                ShellRoutes.Workflow => new WorkflowDashboard(),
                ShellRoutes.ClientExcelFiles => new ExcelFilesPage(
                    parameters.GetInt(ShellParameterKeys.ClientId)
                    ?? throw new InvalidOperationException(
                        "ملفات Excel تحتاج عميلًا محددًا.")),
                ShellRoutes.Sites => new SiteManagementPage(),
                ShellRoutes.Suppliers => new SuppliersPage(
                    parameters.GetInt(ShellParameterKeys.SupplierId)),
                ShellRoutes.PurchaseInvoices => new PurchaseInvoicesPage(
                    preselectedInvoiceId:
                        parameters.GetInt(ShellParameterKeys.InvoiceId)),
                ShellRoutes.SupplierPayments => new SupplierPaymentsPage(),
                ShellRoutes.SupplierStatement =>
                    new SupplierAccountStatementPage(),
                ShellRoutes.OfficeExpenses => new OfficeAccountsForm(
                    parameters.GetInt(ShellParameterKeys.ExpenseId)),
                ShellRoutes.ReportsCenter => new ReportsCenterWindow(),
                ShellRoutes.Dashboard => new DashboardPage(),
                ShellRoutes.AdvancedReports => new AdvancedReportsWindow(),
                ShellRoutes.CustomReport => new CustomReportWindow(),
                ShellRoutes.TreasuryReports => new TreasuryReportsPage(),
                ShellRoutes.TreasuryHistory => new TreasuryHistoryWindow(),
                ShellRoutes.CashFlowForecast => new CashFlowForecastWindow(),
                ShellRoutes.SiteReports => new SiteReportsWindow(),
                ShellRoutes.ExportAudit => new ExportAuditWindow(),
                ShellRoutes.AuditTrail => new AuditTrailWindow(),
                ShellRoutes.Employees => new EmployeesPage(
                    parameters.GetInt(ShellParameterKeys.EmployeeId)),
                ShellRoutes.Partners => new PartnersPage(
                    parameters.GetInt(ShellParameterKeys.ProjectId)),
                ShellRoutes.Users => new UserManagementPage(),
                ShellRoutes.Backup => new BackupRestoreWindow(),
                _ => throw new InvalidOperationException(
                    $"المسار {route.Key} ليس نافذة قديمة.")
            };

        /// <summary>حوار مركز بمالك هو الـShell.</summary>
        public static Window CreateDialog(
            ShellRoute route, Window owner, Action<string> openHelpScreen) =>
            route.Key switch
            {
                ShellRoutes.GlobalSearch =>
                    new GlobalSearchWindow { Owner = owner },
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
