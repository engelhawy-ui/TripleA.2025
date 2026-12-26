// ShellRouteRegistry.cs — سجل وجهات الـShell المركزي الوحيد (W1).
//
// الجرد الفعلي من الكود عند الأساس eb01351:
// - الشريط الجانبي القائم: 27 وجهة بصلاحياتها (SidebarControl).
// - كتالوج الرئيسية القائم: 24 وجهة بمفاتيح بطاقاتها
//   (HomeNavigationCatalog، ملك W2) — كلها ممثلة هنا بمفتاحها
//   القديم وصلاحيتها نفسها، واختبار يمنع أي تباعد حتى يحذف
//   W2 الكتالوج ويستهلك هذا السجل مباشرة.
// - صفحات الإعدادات الفرعية ومركز التقارير الفرعية: وجهات
//   مسجلة بلا ظهور في الشريط (بحث/رابط عميق/مساعدة).
// - الحوارات المركزة (نماذج إضافة/تعديل، معاينة طباعة، منتقي
//   ملفات، تفاصيل موقع/معاملة، تكاليف استرشادية...) ليست
//   وجهات Shell: تبقى حوارات تفتحها صفحاتها كما هي.
//
// الصلاحيات هنا مطابقة لمصفوفة الشريط/الرئيسية القائمة تمامًا؛
// أي تغيير صلاحية قرار منفصل لا يحدث داخل تحويل الـShell.
using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Services.Navigation
{
    /// <summary>مفاتيح المسارات الثابتة (لا تتغير بعد اعتمادها).</summary>
    public static class ShellRoutes
    {
        public const string Home = "home";
        public const string Dashboard = "dashboard";
        public const string Notifications = "notifications";
        public const string Todo = "todo";
        public const string GlobalSearch = "global-search";
        public const string Help = "help";
        public const string ClientAccounts = "client-accounts";
        public const string Clients = "clients";
        public const string ClientBalances = "client-balances";
        public const string Contracts = "contracts";
        public const string Workflow = "workflow";
        public const string ClientExcelFiles = "client-excel-files";
        public const string Sites = "sites";
        public const string AutoCadImport = "autocad-import";
        public const string Treasury = "treasury";
        public const string Suppliers = "suppliers";
        public const string PurchaseInvoices = "purchase-invoices";
        public const string SupplierPayments = "supplier-payments";
        public const string SupplierStatement = "supplier-statement";
        public const string OfficeExpenses = "office-expenses";
        public const string ReportsCenter = "reports-center";
        public const string AdvancedReports = "advanced-reports";
        public const string CustomReport = "custom-report";
        public const string TreasuryReports = "treasury-reports";
        public const string TreasuryHistory = "treasury-history";
        public const string CashFlowForecast = "cashflow-forecast";
        public const string SiteReports = "site-reports";
        public const string ExportAudit = "export-audit";
        public const string AuditTrail = "audit-trail";
        public const string Employees = "employees";
        public const string DocumentExpiries = "document-expiries";
        public const string SupplierQuotes = "supplier-quotes";
        public const string Partners = "partners";
        public const string Users = "users";
        public const string Backup = "backup";
        public const string AiChat = "ai-chat";
        public const string Settings = "settings";
        public const string MaterialPrices = "material-prices";
        public const string ManageEngineers = "manage-engineers";
        public const string ManageLicenseCosts = "manage-license-costs";
        public const string ManageClientModels = "manage-client-models";
        public const string ManageTemplatePlaceholders = "manage-template-placeholders";
        public const string AiSettings = "ai-settings";
        public const string MergeConflicts = "merge-conflicts";
        public const string About = "about";
        public const string UpdateCheck = "update-check";
        public const string TrialCopy = "trial-copy";
        public const string Contact = "contact";
        public const string SiteProject = "site-project";
        public const string SiteTemplates = "site-templates";
        public const string WorkflowDetails = "workflow-details";
        public const string ClassicView = "classic-view";
        public const string Logout = "logout";
        public const string Exit = "exit";
    }

    /// <summary>مفاتيح مجموعات الشريط الجانبي كما في الصورة المعتمدة.</summary>
    public static class ShellGroups
    {
        public const string Home = "home";
        public const string Clients = "clients";
        public const string Sites = "sites";
        public const string Accounts = "accounts";
        public const string Reports = "reports";
        public const string Admin = "admin";
        public const string Settings = "settings";
    }

    /// <summary>
    /// السجل المركزي: مجموعات ووجهات وبحث وصلاحيات وجسور توافق.
    /// الإخفاء تنظيمي؛ الإنفاذ عند التنقل نفسه في خدمة التنقل،
    /// وحراس الصفحات القائمة باقية كما هي.
    /// </summary>
    public static class ShellRouteRegistry
    {
        public static readonly IReadOnlyList<ShellRouteGroup> Groups = new[]
        {
            new ShellRouteGroup(ShellGroups.Home, "الرئيسية", "🏠", 0, true),
            new ShellRouteGroup(ShellGroups.Clients, "العملاء", "👥", 1, false),
            new ShellRouteGroup(ShellGroups.Sites, "المواقع", "📍", 2, false),
            // الحسابات مفتوحة في الصورة المعتمدة افتراضيًا
            new ShellRouteGroup(ShellGroups.Accounts, "الحسابات", "🧮", 3, true),
            new ShellRouteGroup(ShellGroups.Reports, "التقارير", "📊", 4, false),
            new ShellRouteGroup(ShellGroups.Admin, "الإدارة", "🛠", 5, false),
            new ShellRouteGroup(ShellGroups.Settings, "الإعدادات", "⚙", 6, false),
        };

        private static ShellRoute Route(
            string key, string title, string group, string icon,
            AppPermission permission, ShellRouteKind kind,
            string keywords, int order,
            bool sidebar = true, bool quick = false, bool pin = false,
            ShellReusePolicy reuse = ShellReusePolicy.Recreate,
            AppPermission? additional = null,
            string? sidebarButton = null, string? homeKey = null,
            string? windowType = null, string? legacyReason = null) =>
            new(key, title, group, icon, permission, kind, keywords, order,
                sidebar, quick, pin, reuse, additional,
                sidebarButton, homeKey, windowType,
                LegacyReason: legacyReason);

        public static readonly IReadOnlyList<ShellRoute> All = new[]
        {
            // ---------- الرئيسية والمتابعة اليومية ----------
            // الرئيسية هي HomeContentControl الحقيقي (W2) مستضافًا
            // مباشرة؛ لا استخراج لمحتوى HomePage الكلاسيكية هنا.
            Route(ShellRoutes.Home, "الرئيسية", ShellGroups.Home, "🏠",
                AppPermission.View, ShellRouteKind.Hosted,
                "رئيسية لوحة اليوم ملخص مكتب", 0,
                reuse: ShellReusePolicy.Reuse,
                sidebarButton: "HomeSidebarButton",
                windowType: "SimpleAccountingAppNew.HomePage"),
            Route(ShellRoutes.Notifications, "الإشعارات", ShellGroups.Home, "🔔",
                AppPermission.View, ShellRouteKind.Hosted,
                "تنبيه إشعارات متابعة", 1, sidebar: false,
                sidebarButton: "NotificationsSidebarButton",
                homeKey: "NotificationsMenuButton",
                windowType: "SimpleAccountingAppNew.NotificationsWindow"),
            Route(ShellRoutes.GlobalSearch, "بحث شامل", ShellGroups.Home, "🔍",
                AppPermission.View, ShellRouteKind.Dialog,
                "بحث عميل مشروع ترخيص مورد فاتورة", 2, sidebar: false,
                sidebarButton: "GlobalSearchSidebarButton"),
            Route(ShellRoutes.Help, "المساعدة", ShellGroups.Home, "؟",
                AppPermission.View, ShellRouteKind.Dialog,
                "مساعدة شرح دليل شاشات", 3, sidebar: false,
                sidebarButton: "HelpSidebarButton"),

            // ---------- العملاء ----------
            Route(ShellRoutes.ClientAccounts, "حسابات العملاء", ShellGroups.Clients, "👥",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "عملاء عميل كشف رصيد مدفوعات مستحقات معاملات دفعة", 0,
                quick: true, pin: true,
                sidebarButton: "ClientsSidebarButton",
                homeKey: "TransactionsButton",
                windowType: "SimpleAccountingAppNew.AccountsForm"),
            Route(ShellRoutes.Clients, "إدارة العملاء", ShellGroups.Clients, "🗂",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "عملاء عميل جديد بيانات عميل قطع ملفات إضافة عميل", 1,
                quick: true, pin: true,
                sidebarButton: "ManageClientsSidebarButton",
                homeKey: "ClientsButton",
                windowType: "SimpleAccountingAppNew.ClientsPage"),
            Route(ShellRoutes.ClientBalances, "ملخص أرصدة العملاء", ShellGroups.Clients, "📊",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "عملاء أرصدة ديون مستحقات", 2,
                sidebarButton: "ClientBalancesSidebarButton",
                homeKey: "ClientsSummaryButton",
                windowType: "SimpleAccountingAppNew.ClientsSummaryPage"),
            Route(ShellRoutes.Contracts, "العقود المهنية", ShellGroups.Clients, "📜",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "عقود تراخيص ترخيص إشراف اتفاق عقد", 3,
                sidebarButton: "ContractsSidebarButton",
                homeKey: "ContractsButton",
                windowType: "SimpleAccountingAppNew.ProfessionalContractsWindow"),
            Route(ShellRoutes.Workflow, "متابعة المعاملات", ShellGroups.Clients, "🔄",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "معاملات تراخيص رخصة جهاز سير عمل ترخيص", 4,
                sidebarButton: "WorkflowSidebarButton",
                homeKey: "WorkflowButton",
                windowType: "SimpleAccountingAppNew.Views.Workflow.WorkflowDashboard"),
            Route(ShellRoutes.ClientExcelFiles, "ملفات Excel للعميل", ShellGroups.Clients, "📁",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "ملفات اكسل عميل قوالب", 5, sidebar: false,
                windowType: "SimpleAccountingAppNew.ExcelFilesPage"),

            // ---------- المواقع ----------
            Route(ShellRoutes.Sites, "متابعة المواقع", ShellGroups.Sites, "🏗",
                AppPermission.Create, ShellRouteKind.Hosted,
                "مشاريع مواقع مشروع قطعة مراحل صور تسليم أوامر تغيير ملاحظات موقع", 0,
                quick: true, pin: true,
                sidebarButton: "SiteManagementSidebarButton",
                homeKey: "SiteManagementButton",
                windowType: "SimpleAccountingAppNew.Views.SiteManagement.SiteManagementPage"),
            Route(ShellRoutes.Todo, "قائمة المهام", ShellGroups.Sites, "✅",
                AppPermission.View, ShellRouteKind.Hosted,
                "تذكير شغل اليوم مهام", 1, pin: true,
                sidebarButton: "TodoSidebarButton",
                homeKey: "TodoListButton"),
            Route(ShellRoutes.AutoCadImport, "استيراد AutoCAD", ShellGroups.Sites, "📐",
                AppPermission.Create, ShellRouteKind.Hosted,
                "كاد كميات DWG DXF أوتوكاد", 2,
                sidebarButton: "AutoCadSidebarButton",
                homeKey: "AutoCADImportButton"),

            // تفاصيل/قوالب المواقع والمعاملات: وجهات مستضافة
            // بلا ظهور في الشريط، تُفتح برابط عميق (projectId/
            // workflowId) وبنفس صلاحية بوابة قسمها القائمة.
            Route(ShellRoutes.SiteProject, "تفاصيل مشروع الموقع", ShellGroups.Sites, "🏗",
                AppPermission.Create, ShellRouteKind.Hosted,
                "موقع مشروع تفاصيل مراحل صور يوميات", 3, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.SiteManagement.SiteProjectDetailsWindow"),
            Route(ShellRoutes.SiteTemplates, "قوالب مراحل المواقع", ShellGroups.Sites, "🧩",
                AppPermission.Create, ShellRouteKind.Hosted,
                "قوالب مراحل مواقع قالب", 4, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.SiteManagement.SiteTemplatesWindow"),
            Route(ShellRoutes.WorkflowDetails, "تفاصيل المعاملة", ShellGroups.Clients, "🔄",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "معاملة ترخيص تفاصيل خطوات رخصة", 6, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.Workflow.WorkflowDetailsWindow"),

            // ---------- الحسابات (مفتوحة في الصورة بأربعة فقط) ----------
            // مدفوعات الموردين وكشف حساب المورد وجهتان مسجلتان
            // للبحث والرابط العميق والمساعدة، بلا ظهور في الشريط
            Route(ShellRoutes.Treasury, "الخزينة", ShellGroups.Accounts, "💰",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "كاش بنك محفظة عهدة خزينة بنوك", 0, pin: true,
                sidebarButton: "TreasurySidebarButton",
                homeKey: "TreasuryButton",
                windowType: "SimpleAccountingAppNew.TreasuryWindow"),
            Route(ShellRoutes.Suppliers, "الموردون والمقاولون", ShellGroups.Accounts, "🏢",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "موردين مقاولين مقاول شونة مورد جديد إدارة الموردين", 1,
                sidebarButton: "SuppliersSidebarButton",
                homeKey: "SuppliersButton",
                windowType: "SimpleAccountingAppNew.SuppliersPage"),
            Route(ShellRoutes.PurchaseInvoices, "فواتير الشراء", ShellGroups.Accounts, "🧾",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "فواتير فاتورة شراء خامات مشتريات", 2,
                quick: true, pin: true,
                sidebarButton: "PurchaseInvoicesSidebarButton",
                homeKey: "PurchaseInvoicesButton",
                windowType: "SimpleAccountingAppNew.PurchaseInvoicesPage"),
            Route(ShellRoutes.SupplierPayments, "مدفوعات الموردين", ShellGroups.Accounts, "💳",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "موردين سداد دفع مورد مدفوعات", 3, sidebar: false,
                sidebarButton: "SupplierPaymentsSidebarButton",
                homeKey: "SupplierPaymentsButton",
                windowType: "SimpleAccountingAppNew.SupplierPaymentsPage"),
            Route(ShellRoutes.SupplierStatement, "كشف حساب المورد", ShellGroups.Accounts, "📋",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "موردين رصيد مورد مستحق مورد كشف", 4, sidebar: false,
                sidebarButton: "SupplierStatementSidebarButton",
                homeKey: "SupplierAccountStatementButton",
                windowType: "SimpleAccountingAppNew.SupplierAccountStatementPage"),
            Route(ShellRoutes.OfficeExpenses, "مصروفات المكتب", ShellGroups.Accounts, "🏠",
                AppPermission.Create, ShellRouteKind.Hosted,
                "مصروف نثريات مصروفات مكتب", 5,
                sidebarButton: "OfficeExpensesSidebarButton",
                homeKey: "OfficeExpensesButton",
                windowType: "SimpleAccountingAppNew.OfficeAccountsForm"),
            // عروض الموردين (بند 13): مسجلة للبحث والرابط
            // العميق وزر صفحة الموردين، بلا ظهور في الشريط
            // حتى تبقى بنود الحسابات الأربعة كما في الصورة
            // المعتمدة؛ أسعارها بصلاحية السجلات المالية.
            Route(ShellRoutes.SupplierQuotes, "عروض الموردين", ShellGroups.Accounts, "⚖",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "عروض موردين مقارنة أسعار عرض مورد اعتماد", 6,
                sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.SupplierQuotesWindow"),

            // ---------- التقارير ----------
            Route(ShellRoutes.ReportsCenter, "مركز التقارير", ShellGroups.Reports, "📈",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تدفق نقدي تحليل كشف تقارير مركز", 0,
                sidebarButton: "ReportsSidebarButton",
                homeKey: "ReportsButton",
                windowType: "SimpleAccountingAppNew.Views.ReportsCenterWindow"),
            Route(ShellRoutes.Dashboard, "لوحة المعلومات", ShellGroups.Reports, "📊",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "حالة تنبيهات اليوم لوحة معلومات صباح المكتب", 1,
                sidebarButton: "DashboardSidebarButton",
                homeKey: "DashboardButton",
                windowType: "SimpleAccountingAppNew.DashboardPage"),
            Route(ShellRoutes.AdvancedReports, "التقارير المتقدمة", ShellGroups.Reports, "📊",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تقارير متقدمة تحليل", 2, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.AdvancedReportsWindow"),
            Route(ShellRoutes.CustomReport, "تقرير مخصص", ShellGroups.Reports, "🧩",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تقرير مخصص قوالب تقارير", 3, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.CustomReportWindow"),
            Route(ShellRoutes.TreasuryReports, "تقارير الخزينة", ShellGroups.Reports, "💰",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تقارير خزينة إيداع سحب تحويل", 4, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.TreasuryReportsPage"),
            Route(ShellRoutes.TreasuryHistory, "سجل حركات الخزينة", ShellGroups.Reports, "🕘",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "سجل خزينة حركات تاريخ", 5, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.TreasuryHistoryWindow"),
            // السيولة صلاحيتان معًا كما في CashFlowForecastService.CanView
            Route(ShellRoutes.CashFlowForecast, "التدفق النقدي المتوقع", ShellGroups.Reports, "🌊",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تدفق نقدي سيولة توقع دفعات", 6, sidebar: false,
                additional: AppPermission.ViewFinancialRecords,
                windowType: "SimpleAccountingAppNew.Views.CashFlowForecastWindow"),
            Route(ShellRoutes.SiteReports, "تقارير المواقع", ShellGroups.Reports, "🏗",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تقارير مواقع مشاريع", 7, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.SiteManagement.SiteReportsWindow"),
            Route(ShellRoutes.ExportAudit, "سجل تدقيق التصدير والطباعة", ShellGroups.Reports, "🧾",
                AppPermission.ViewExportAudit, ShellRouteKind.Hosted,
                "تدقيق تصدير طباعة سجل", 8, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.ExportAuditWindow"),
            Route(ShellRoutes.AuditTrail, "سجل التدقيق", ShellGroups.Reports, "🕵",
                AppPermission.ViewExportAudit, ShellRouteKind.Hosted,
                "تدقيق سجل تغييرات", 9, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.AuditTrailWindow"),

            // ---------- الإدارة ----------
            Route(ShellRoutes.Employees, "إدارة الموظفين", ShellGroups.Admin, "👔",
                AppPermission.ViewEmployeeAttachments, ShellRouteKind.Hosted,
                "رواتب عهد مرفقات موظفين", 0,
                sidebarButton: "EmployeesSidebarButton",
                homeKey: "ManageEmployeesButton",
                windowType: "SimpleAccountingAppNew.EmployeesPage"),
            Route(ShellRoutes.Partners, "الشركاء وتوزيع الأرباح", ShellGroups.Admin, "🤝",
                AppPermission.ManagePartners, ShellRouteKind.Hosted,
                "شركاء أرباح مسحوبات", 1,
                sidebarButton: "PartnersSidebarButton",
                homeKey: "PartnersButton",
                windowType: "SimpleAccountingAppNew.PartnersPage"),
            Route(ShellRoutes.Users, "إدارة المستخدمين", ShellGroups.Admin, "👤",
                AppPermission.ManageUsers, ShellRouteKind.Hosted,
                "صلاحيات أدوار مستخدمين حسابات", 2,
                sidebarButton: "UsersSidebarButton",
                homeKey: "UserManagementSection",
                windowType: "SimpleAccountingAppNew.UserManagementPage"),
            Route(ShellRoutes.Backup, "النسخ الاحتياطي", ShellGroups.Admin, "💾",
                AppPermission.Backup, ShellRouteKind.Hosted,
                "باك أب استرجاع نسخة احتياطي", 3,
                sidebarButton: "BackupSidebarButton",
                homeKey: "BackupButton",
                windowType: "SimpleAccountingAppNew.Views.BackupRestoreWindow"),
            Route(ShellRoutes.AiChat, "المساعد الذكي", ShellGroups.Admin, "🤖",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "ذكاء سؤال مساعد", 4,
                sidebarButton: "AiSidebarButton",
                homeKey: "AIChatButton"),
            // مستندات الانتهاء (بند 11): بصلاحية العرض،
            // ومستندات الموظفين داخلها بصلاحية مرفقاتهم.
            Route(ShellRoutes.DocumentExpiries, "المستندات والانتهاءات", ShellGroups.Admin, "🪪",
                AppPermission.View, ShellRouteKind.Hosted,
                "مستندات انتهاء رخصة مكتب بطاقة ضريبية سجل تجاري نقابة سجل هندسي بطاقة موظف تجديد", 5,
                windowType: "SimpleAccountingAppNew.Views.DocumentExpiriesWindow"),

            // ---------- الإعدادات ----------
            Route(ShellRoutes.Settings, "الإعدادات", ShellGroups.Settings, "⚙",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "قوالب مزامنة بيانات المكتب إعدادات", 0,
                sidebarButton: "SettingsSidebarButton",
                homeKey: "SettingsButton"),
            Route(ShellRoutes.MaterialPrices, "أسعار الخامات والتسعير", ShellGroups.Settings, "🧱",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "حديد أسمنت تسعير تكلفة خامات أسعار", 1,
                sidebarButton: "MaterialPricesSidebarButton",
                homeKey: "MaterialPricesButton"),
            Route(ShellRoutes.ManageEngineers, "إدارة المهندسين", ShellGroups.Settings, "👷",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "مهندسين مهندس قيد نقابة", 2),
            Route(ShellRoutes.ManageLicenseCosts, "تكاليف التراخيص", ShellGroups.Settings, "🧾",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "تكاليف تراخيص رسوم مدينة نشاط", 3),
            Route(ShellRoutes.ManageClientModels, "نماذج العملاء", ShellGroups.Settings, "🏘",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "نماذج عميل نموذج قطع", 4),
            Route(ShellRoutes.ManageTemplatePlaceholders, "عناصر القوالب", ShellGroups.Settings, "🧩",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "قوالب عناصر متغيرات وورد", 5),
            Route(ShellRoutes.AiSettings, "إعدادات المساعد الذكي", ShellGroups.Settings, "🤖",
                AppPermission.ManageSettings, ShellRouteKind.Dialog,
                "إعدادات ذكاء مفتاح مساعد", 6),
            Route(ShellRoutes.MergeConflicts, "تعارضات المزامنة", ShellGroups.Settings, "🔀",
                AppPermission.ManageSettings, ShellRouteKind.Dialog,
                "تعارضات مزامنة دمج سحابة", 7, sidebar: false,
                windowType: "SimpleAccountingAppNew.Views.MergeConflictsWindow"),

            // ---------- إجراءات القائمة العلوية ----------
            Route(ShellRoutes.About, "حول البرنامج", ShellGroups.Admin, "ℹ",
                AppPermission.View, ShellRouteKind.Dialog,
                "حول إصدار نسخة برنامج", 10, sidebar: false),
            Route(ShellRoutes.UpdateCheck, "فحص التحديثات", ShellGroups.Admin, "⬆",
                AppPermission.ManageSettings, ShellRouteKind.Action,
                "تحديث إصدار جديد", 11, sidebar: false),
            Route(ShellRoutes.TrialCopy, "النسخة التجريبية", ShellGroups.Admin, "🧪",
                AppPermission.ManageSettings, ShellRouteKind.Action,
                "تجريبية نسخة وهمية لقطة", 12, sidebar: false),
            Route(ShellRoutes.Contact, "التواصل والإبلاغ", ShellGroups.Admin, "✉",
                AppPermission.View, ShellRouteKind.Action,
                "تواصل إبلاغ مشكلة بريد دعم", 13, sidebar: false),
            Route(ShellRoutes.ClassicView, "الشكل الكلاسيكي", ShellGroups.Admin, "🗔",
                AppPermission.View, ShellRouteKind.Action,
                "كلاسيكي الشكل القديم رجوع", 13, sidebar: false),
            Route(ShellRoutes.Logout, "تسجيل الخروج", ShellGroups.Admin, "🚪",
                AppPermission.View, ShellRouteKind.Action,
                "خروج تسجيل", 14, sidebar: false),
            Route(ShellRoutes.Exit, "إغلاق البرنامج", ShellGroups.Admin, "⏻",
                AppPermission.View, ShellRouteKind.Action,
                "إغلاق خروج برنامج", 15, sidebar: false),
        };

        private static readonly IReadOnlyDictionary<string, ShellRoute> ByKey =
            All.ToDictionary(r => r.Key, StringComparer.Ordinal);

        public static ShellRoute? Find(string? key) =>
            key != null && ByKey.TryGetValue(key, out ShellRoute? route)
                ? route
                : null;

        public static ShellRouteGroup? FindGroup(string? key) =>
            Groups.FirstOrDefault(g =>
                string.Equals(g.Key, key, StringComparison.Ordinal));

        public static IReadOnlyList<ShellRoute> InGroup(string groupKey) =>
            All.Where(r => r.GroupKey == groupKey)
                .OrderBy(r => r.Order)
                .ToList();

        /// <summary>وجهات الشريط الجانبي الظاهرة لمجموعة، بترتيبها.</summary>
        public static IReadOnlyList<ShellRoute> SidebarRoutes(string groupKey) =>
            InGroup(groupKey).Where(r => r.ShowInSidebar).ToList();

        /// <summary>هل للدور فتح الوجهة؟ مجهولة أو بلا دور = لا (فشل مغلق).</summary>
        public static bool CanAccess(UserRole? role, ShellRoute? route) =>
            route != null
            && PermissionService.Can(role, route.Permission)
            && (route.AdditionalPermission == null
                || PermissionService.Can(role, route.AdditionalPermission.Value));

        public static bool CanAccess(UserRole? role, string? key) =>
            CanAccess(role, Find(key));

        /// <summary>سبب الرفض العربي الجاهز للعرض والتلميح.</summary>
        public static string DeniedReason(UserRole? role, ShellRoute? route)
        {
            if (route == null)
                return "هذه الوجهة غير متاحة بدورك الحالي. إن احتجتها فاطلبها من المسؤول أو المدير.";
            if (!PermissionService.Can(role, route.Permission))
                return PermissionService.DeniedMessage(role, route.Permission);
            if (route.AdditionalPermission != null
                && !PermissionService.Can(role, route.AdditionalPermission.Value))
                return PermissionService.DeniedMessage(
                    role, route.AdditionalPermission.Value);
            return string.Empty;
        }

        /// <summary>
        /// بحث الوجهات بالعنوان والمرادفات والمجموعة، مفلترًا
        /// بالصلاحية. يستهلكه بحث الـShell وW2 لاحقًا من مصدر واحد.
        /// </summary>
        public static IReadOnlyList<ShellRoute> Search(
            UserRole? role, string? query)
        {
            string normalized = ArabicTextNormalizer.Normalize(
                query,
                ArabicNormalizeOptions.Search
                | ArabicNormalizeOptions.StripDefiniteArticle);
            IEnumerable<ShellRoute> searched = All.Where(r =>
                r.Kind is ShellRouteKind.Hosted or ShellRouteKind.LegacyWindow);
            if (normalized.Length > 0)
            {
                string[] terms = normalized.Split(
                    ' ', StringSplitOptions.RemoveEmptyEntries);
                searched = searched.Where(r =>
                {
                    string haystack = ArabicTextNormalizer.Normalize(
                        $"{r.Title} {FindGroup(r.GroupKey)?.Title} {r.Keywords}",
                        ArabicNormalizeOptions.Search
                        | ArabicNormalizeOptions.StripDefiniteArticle);
                    return terms.All(t => haystack.Contains(
                        t, StringComparison.Ordinal));
                });
            }
            return searched
                .Where(r => CanAccess(role, r))
                .OrderBy(r => FindGroup(r.GroupKey)?.Order ?? 99)
                .ThenBy(r => r.Order)
                .ToList();
        }

        // ---------- جسور التوافق المؤقتة ----------

        /// <summary>وجهة زر الشريط الجانبي القديم إن وُجدت.</summary>
        public static ShellRoute? ByLegacySidebarButton(string? buttonName) =>
            buttonName == null
                ? null
                : All.FirstOrDefault(r => r.LegacySidebarButton == buttonName);

        /// <summary>وجهة مفتاح بطاقة الرئيسية/المساعدة القديم إن وُجدت.</summary>
        public static ShellRoute? ByLegacyHomeKey(string? homeKey) =>
            homeKey == null
                ? null
                : All.FirstOrDefault(r => r.LegacyHomeKey == homeKey);

        /// <summary>
        /// وجهة نوع نافذة رئيسية قديمة (لإعادة توجيه التنقل القائم
        /// داخل الـShell بدل فتح نافذة موازية).
        /// </summary>
        public static ShellRoute? ByLegacyWindowType(string? fullTypeName) =>
            fullTypeName == null
                ? null
                : All.FirstOrDefault(r => r.LegacyWindowTypeName == fullTypeName);

        /// <summary>
        /// مصفوفة صلاحيات أزرار الشريط القديم مشتقة من السجل،
        /// فلا قائمة صلاحيات موازية أثناء الانتقال.
        /// </summary>
        public static IReadOnlyDictionary<string, AppPermission>
            LegacySidebarPermissions() =>
            All.Where(r => r.LegacySidebarButton != null)
                .ToDictionary(
                    r => r.LegacySidebarButton!,
                    r => r.Permission,
                    StringComparer.Ordinal);
    }
}
