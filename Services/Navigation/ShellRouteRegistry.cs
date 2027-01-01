// ShellRouteRegistry.cs — سجل وجهات الـShell المركزي الوحيد (W1).
//
// الجرد الفعلي من الكود عند الأساس eb01351:
// - وجهات الشريط الجانبي بصلاحياتها، وكتالوج الرئيسية
//   (HomeNavigationCatalog) ممثل هنا بمفاتيح بطاقاته
//   وصلاحياته نفسها، واختبار يمنع أي تباعد بينهما.
// - صفحات الإعدادات الفرعية ومركز التقارير الفرعية: وجهات
//   مسجلة بلا ظهور في الشريط (بحث/رابط عميق/مساعدة).
// - الحوارات المركزة (نماذج إضافة/تعديل، معاينة طباعة، منتقي
//   ملفات، تفاصيل موقع/معاملة، تكاليف استرشادية...) ليست
//   وجهات Shell: تبقى حوارات تفتحها صفحاتها كما هي.
//
// الصلاحيات هنا مطابقة لمصفوفة الشريط/الرئيسية القائمة تمامًا؛
// أي تغيير صلاحية قرار منفصل لا يحدث داخل تحويل الـShell.
// فوق صلاحية الدور شرط مديول الوجهة مفعّلًا لمكتب الـShell
// الحالي (ModuleShellGate، خطة 4 مهمة 34): تعطيل مديول
// لمكتب يرفض وجهاته هنا فيسري على كل مستهلكي التنقّل.
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Modules;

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
        public const string ShadowLedger = "shadow-ledger";
        public const string ProfessionalDrafts = "professional-drafts";
        public const string Employees = "employees";
        public const string DocumentExpiries = "document-expiries";
        public const string SupplierQuotes = "supplier-quotes";
        public const string Partners = "partners";
        public const string OwnersUnion = "owners-union";
        public const string ServiceProvider = "service-provider";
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
        public const string Companies = "companies";
        public const string About = "about";
        public const string UpdateCheck = "update-check";
        public const string TrialCopy = "trial-copy";
        public const string Contact = "contact";
        public const string SiteProject = "site-project";
        public const string SiteTemplates = "site-templates";
        public const string WorkflowDetails = "workflow-details";
        public const string Logout = "logout";
        public const string Exit = "exit";
        // خطة 4
        public const string Plan4Gl = "plan4-gl";
        public const string Plan4OwnersUnion = "plan4-owners-union";
        public const string Plan4Crm = "plan4-crm";
        public const string Plan4Compliance = "plan4-compliance";
        public const string Plan4HrPartners = "plan4-hr-partners";
        public const string Plan4SiteControl = "plan4-site-control";
        public const string Plan4FinanceControl = "plan4-finance-control";
        public const string Plan4Modules = "plan4-modules";
        public const string Plan4Postgres = "plan4-postgres";
        // نقطتا Claude 1+8: فترات فعلية واعتمادات تجاوز
        public const string AccountingPeriods = "accounting-periods";
        public const string OverrunApprovals = "overrun-approvals";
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
        public const string Plan4 = "plan4";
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
            new ShellRouteGroup(ShellGroups.Plan4, "خطة 4", "🧭", 7, false),
        };

        private static ShellRoute Route(
            string key, string title, string group, string icon,
            AppPermission permission, ShellRouteKind kind,
            string keywords, int order,
            bool sidebar = true, bool quick = false, bool pin = false,
            ShellReusePolicy reuse = ShellReusePolicy.Recreate,
            AppPermission? additional = null,
            string? homeKey = null) =>
            new(key, title, group, icon, permission, kind, keywords, order,
                sidebar, quick, pin, reuse, additional, homeKey);

        public static readonly IReadOnlyList<ShellRoute> All = new[]
        {
            // ---------- الرئيسية والمتابعة اليومية ----------
            // الرئيسية هي HomeContentControl مستضافًا مباشرة.
            Route(ShellRoutes.Home, "الرئيسية", ShellGroups.Home, "🏠",
                AppPermission.View, ShellRouteKind.Hosted,
                "رئيسية لوحة اليوم ملخص مكتب", 0,
                reuse: ShellReusePolicy.Reuse),
            Route(ShellRoutes.Notifications, "الإشعارات", ShellGroups.Home, "🔔",
                AppPermission.View, ShellRouteKind.Hosted,
                "تنبيه إشعارات متابعة", 1, sidebar: false,
                homeKey: "NotificationsMenuButton"),
            Route(ShellRoutes.GlobalSearch, "بحث شامل", ShellGroups.Home, "🔍",
                AppPermission.View, ShellRouteKind.Dialog,
                "بحث عميل مشروع ترخيص مورد فاتورة", 2, sidebar: false),
            Route(ShellRoutes.Help, "المساعدة", ShellGroups.Home, "؟",
                AppPermission.View, ShellRouteKind.Dialog,
                "مساعدة شرح دليل شاشات", 3, sidebar: false),

            // ---------- العملاء ----------
            Route(ShellRoutes.ClientAccounts, "حسابات العملاء", ShellGroups.Clients, "👥",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "عملاء عميل كشف رصيد مدفوعات مستحقات معاملات دفعة", 0,
                quick: true, pin: true,
                homeKey: "TransactionsButton"),
            Route(ShellRoutes.Clients, "إدارة العملاء", ShellGroups.Clients, "🗂",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "عملاء عميل جديد بيانات عميل قطع ملفات إضافة عميل", 1,
                quick: true, pin: true,
                homeKey: "ClientsButton"),
            Route(ShellRoutes.ClientBalances, "ملخص أرصدة العملاء", ShellGroups.Clients, "📊",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "عملاء أرصدة ديون مستحقات", 2,
                homeKey: "ClientsSummaryButton"),
            Route(ShellRoutes.Contracts, "العقود المهنية", ShellGroups.Clients, "📜",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "عقود تراخيص ترخيص إشراف اتفاق عقد", 3,
                homeKey: "ContractsButton"),
            Route(ShellRoutes.Workflow, "متابعة المعاملات", ShellGroups.Clients, "🔄",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "معاملات تراخيص رخصة جهاز سير عمل ترخيص", 4,
                homeKey: "WorkflowButton"),
            Route(ShellRoutes.ClientExcelFiles, "ملفات Excel للعميل", ShellGroups.Clients, "📁",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "ملفات اكسل عميل قوالب", 5, sidebar: false),

            // ---------- المواقع ----------
            Route(ShellRoutes.Sites, "متابعة المواقع", ShellGroups.Sites, "🏗",
                AppPermission.Create, ShellRouteKind.Hosted,
                "مشاريع مواقع مشروع قطعة مراحل صور تسليم أوامر تغيير ملاحظات موقع", 0,
                quick: true, pin: true,
                homeKey: "SiteManagementButton"),
            Route(ShellRoutes.Todo, "قائمة المهام", ShellGroups.Sites, "✅",
                AppPermission.View, ShellRouteKind.Hosted,
                "تذكير شغل اليوم مهام", 1, pin: true,
                homeKey: "TodoListButton"),
            Route(ShellRoutes.AutoCadImport, "استيراد AutoCAD", ShellGroups.Sites, "📐",
                AppPermission.Create, ShellRouteKind.Hosted,
                "كاد كميات DWG DXF أوتوكاد", 2,
                homeKey: "AutoCADImportButton"),

            // تفاصيل/قوالب المواقع والمعاملات: وجهات مستضافة
            // بلا ظهور في الشريط، تُفتح برابط عميق (projectId/
            // workflowId) وبنفس صلاحية بوابة قسمها القائمة.
            Route(ShellRoutes.SiteProject, "تفاصيل مشروع الموقع", ShellGroups.Sites, "🏗",
                AppPermission.Create, ShellRouteKind.Hosted,
                "موقع مشروع تفاصيل مراحل صور يوميات", 3, sidebar: false),
            Route(ShellRoutes.SiteTemplates, "قوالب مراحل المواقع", ShellGroups.Sites, "🧩",
                AppPermission.Create, ShellRouteKind.Hosted,
                "قوالب مراحل مواقع قالب", 4, sidebar: false),
            Route(ShellRoutes.WorkflowDetails, "تفاصيل المعاملة", ShellGroups.Clients, "🔄",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "معاملة ترخيص تفاصيل خطوات رخصة", 6, sidebar: false),

            // ---------- الحسابات ----------
            // مدفوعات الموردين ظاهرة في الشريط بقرار تجربة
            // 2026-12-26؛ كشف حساب المورد وحده مسجل للبحث
            // والرابط العميق والمساعدة بلا ظهور في الشريط
            Route(ShellRoutes.Treasury, "الخزينة", ShellGroups.Accounts, "💰",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "كاش بنك محفظة عهدة خزينة بنوك", 0, pin: true,
                homeKey: "TreasuryButton"),
            Route(ShellRoutes.Suppliers, "الموردون والمقاولون", ShellGroups.Accounts, "🏢",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "موردين مقاولين مقاول شونة مورد جديد إدارة الموردين", 1,
                homeKey: "SuppliersButton"),
            // مقدم خدمة: نوع طرف مستقل (لا موظف/شريك/عميل/
            // مقاول/مورد) بخدمات مسندة وأجر ومدفوع ومتبقي
            // وكشف حساب وربط عميل/عقد للمتابعة فقط. قسم
            // ظاهر في الشريط مباشرة بجانب الموردين والمقاولين
            // حتى يُرى معهم لا مدفونًا آخر مجموعة الحسابات.
            Route(ShellRoutes.ServiceProvider, "مقدم خدمة", ShellGroups.Accounts, "🧑‍💼",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "مقدم خدمة مقدمي خدمات مسندة أجر مدفوع متبقي كشف حساب", 2),
            Route(ShellRoutes.PurchaseInvoices, "فواتير الشراء", ShellGroups.Accounts, "🧾",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "فواتير فاتورة شراء خامات مشتريات", 3,
                quick: true, pin: true,
                homeKey: "PurchaseInvoicesButton"),
            Route(ShellRoutes.SupplierPayments, "مدفوعات الموردين", ShellGroups.Accounts, "💳",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "موردين سداد دفع مورد مدفوعات", 4,
                homeKey: "SupplierPaymentsButton"),
            Route(ShellRoutes.SupplierStatement, "كشف حساب المورد", ShellGroups.Accounts, "📋",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "موردين رصيد مورد مستحق مورد كشف", 5, sidebar: false,
                homeKey: "SupplierAccountStatementButton"),
            Route(ShellRoutes.OfficeExpenses, "مصروفات المكتب", ShellGroups.Accounts, "🏠",
                AppPermission.Create, ShellRouteKind.Hosted,
                "مصروف نثريات مصروفات مكتب", 6,
                homeKey: "OfficeExpensesButton"),
            // اتحاد الملاك وحدة مستقلة (مسار E): وحدات وأقساط
            // ومسدد وبيان، بلا لمس حسابات العملاء أو الخزينة
            Route(ShellRoutes.OwnersUnion, "اتحاد الملاك", ShellGroups.Accounts, "🏢",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "اتحاد ملاك وحدات شقق أقساط صيانة عمارة بيع وحدة صناديق حوكمة إيصالات اجتماعات أعمار", 7),
            // عروض الموردين (بند 13): مسجلة للبحث والرابط
            // العميق وزر صفحة الموردين، بلا ظهور في الشريط؛
            // أسعارها بصلاحية السجلات المالية.
            Route(ShellRoutes.SupplierQuotes, "عروض الموردين", ShellGroups.Accounts, "⚖",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "عروض موردين مقارنة أسعار عرض مورد اعتماد", 8,
                sidebar: false),

            // ---------- التقارير ----------
            Route(ShellRoutes.ReportsCenter, "مركز التقارير", ShellGroups.Reports, "📈",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تدفق نقدي تحليل كشف تقارير مركز", 0,
                homeKey: "ReportsButton"),
            Route(ShellRoutes.Dashboard, "لوحة المعلومات", ShellGroups.Reports, "📊",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "حالة تنبيهات اليوم لوحة معلومات صباح المكتب", 1,
                homeKey: "DashboardButton"),
            Route(ShellRoutes.AdvancedReports, "التقارير المتقدمة", ShellGroups.Reports, "📊",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تقارير متقدمة تحليل", 2, sidebar: false),
            Route(ShellRoutes.CustomReport, "تقرير مخصص", ShellGroups.Reports, "🧩",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تقرير مخصص قوالب تقارير", 3, sidebar: false),
            Route(ShellRoutes.TreasuryReports, "تقارير الخزينة", ShellGroups.Reports, "💰",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تقارير خزينة إيداع سحب تحويل", 4, sidebar: false),
            Route(ShellRoutes.TreasuryHistory, "سجل حركات الخزينة", ShellGroups.Reports, "🕘",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "سجل خزينة حركات تاريخ", 5, sidebar: false),
            // السيولة صلاحيتان معًا كما في CashFlowForecastService.CanView
            Route(ShellRoutes.CashFlowForecast, "التدفق النقدي المتوقع", ShellGroups.Reports, "🌊",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تدفق نقدي سيولة توقع دفعات", 6, sidebar: false,
                additional: AppPermission.ViewFinancialRecords),
            Route(ShellRoutes.SiteReports, "تقارير المواقع", ShellGroups.Reports, "🏗",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "تقارير مواقع مشاريع", 7, sidebar: false),
            Route(ShellRoutes.ExportAudit, "سجل تدقيق التصدير والطباعة", ShellGroups.Reports, "🧾",
                AppPermission.ViewExportAudit, ShellRouteKind.Hosted,
                "تدقيق تصدير طباعة سجل", 8, sidebar: false),
            Route(ShellRoutes.AuditTrail, "سجل التدقيق", ShellGroups.Reports, "🕵",
                AppPermission.ViewExportAudit, ShellRouteKind.Hosted,
                "تدقيق سجل تغييرات", 9, sidebar: false),
            // الدفتر الظلّي والإقفال قراءة فقط: بحث/رابط عميق
            // بلا ظهور في الشريط حتى لا تتغير الصورة المعتمدة،
            // وبصلاحيتي التقارير والسجلات المالية معًا.
            Route(ShellRoutes.ShadowLedger, "الدفتر الظلّي والإقفال", ShellGroups.Reports, "📒",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "دفتر ظلي قيد مزدوج ميزان مراجعة إقفال مطابقة خزينة حسابات عامة", 10, sidebar: false,
                additional: AppPermission.ViewFinancialRecords),
            // مركز الأسس المهنية قراءة/مسودة فقط: بحث/رابط عميق
            // بلا شريط، وبصلاحيتي التقارير والسجلات المالية.
            Route(ShellRoutes.ProfessionalDrafts, "الأسس المهنية — قراءة ومسودات", ShellGroups.Reports, "🧪",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "مطابقة بنك ضرائب قيمة مضافة نموذج 41 فاتورة إلكترونية ETA CRM فرص مخزن رواتب إجازات HR RFI طلب معلومات مسودة", 11, sidebar: false,
                additional: AppPermission.ViewFinancialRecords),

            // ---------- الإدارة ----------
            Route(ShellRoutes.Employees, "إدارة الموظفين", ShellGroups.Admin, "👔",
                AppPermission.ViewEmployeeAttachments, ShellRouteKind.Hosted,
                "رواتب عهد مرفقات موظفين", 0,
                homeKey: "ManageEmployeesButton"),
            Route(ShellRoutes.Partners, "الشركاء وتوزيع الأرباح", ShellGroups.Admin, "🤝",
                AppPermission.ManagePartners, ShellRouteKind.Hosted,
                "شركاء أرباح مسحوبات", 1,
                homeKey: "PartnersButton"),
            Route(ShellRoutes.Users, "إدارة المستخدمين", ShellGroups.Admin, "👤",
                AppPermission.ManageUsers, ShellRouteKind.Hosted,
                "صلاحيات أدوار مستخدمين حسابات", 2,
                homeKey: "UserManagementSection"),
            Route(ShellRoutes.Backup, "النسخ الاحتياطي", ShellGroups.Admin, "💾",
                AppPermission.Backup, ShellRouteKind.Hosted,
                "باك أب استرجاع نسخة احتياطي", 3,
                homeKey: "BackupButton"),
            Route(ShellRoutes.AiChat, "المساعد الذكي", ShellGroups.Admin, "🤖",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "ذكاء سؤال مساعد", 4,
                homeKey: "AIChatButton"),
            // مستندات الانتهاء (بند 11): بصلاحية العرض،
            // ومستندات الموظفين داخلها بصلاحية مرفقاتهم.
            Route(ShellRoutes.DocumentExpiries, "المستندات والانتهاءات", ShellGroups.Admin, "🪪",
                AppPermission.View, ShellRouteKind.Hosted,
                "مستندات انتهاء رخصة مكتب بطاقة ضريبية سجل تجاري نقابة سجل هندسي بطاقة موظف تجديد", 5),

            // ---------- الإعدادات ----------
            Route(ShellRoutes.Settings, "الإعدادات", ShellGroups.Settings, "⚙",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "قوالب مزامنة بيانات المكتب إعدادات", 0,
                homeKey: "SettingsButton"),
            Route(ShellRoutes.MaterialPrices, "أسعار الخامات والتسعير", ShellGroups.Settings, "🧱",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "حديد أسمنت تسعير تكلفة خامات أسعار", 1,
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
                "تعارضات مزامنة دمج سحابة", 7, sidebar: false),
            // الشركات (مهمة 40): صفحة كاملة كانت يتيمة بلا مسار؛
            // نواة إعدادات بصلاحية إدارتها، بحث/رابط عميق بلا
            // شريط حتى لا تتغير الصورة المعتمدة، والوصول الظاهر
            // من قسم «الشركات والمكاتب» في الإعدادات.
            Route(ShellRoutes.Companies, "الشركات والمكاتب", ShellGroups.Settings, "🏢",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "شركات مكاتب شركة تبديل مكتب متعدد", 8, sidebar: false),


            // ---------- خطة 4 ----------
            Route(ShellRoutes.Plan4Gl, "المحاسبة العامة GL", ShellGroups.Plan4, "📒",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "قيد مزدوج شجرة حسابات دفتر أستاذ ميزان مراجعة قوائم إقفال", 0,
                additional: AppPermission.ViewFinancialRecords),
            // نقطة 11: مدخل مرئي واحد «اتحاد الملاك» في
            // الحسابات بمنتقي مشترك وتبويبين؛ هذا المسار
            // يبقى مسجلًا رابطًا عميقًا مخفيًا من الشريط
            // يفتح الشاشة الموحدة على تبويب الصناديق
            // والحوكمة، فلا تنكسر روابط/بحث قديم ولا
            // صلاحية عضو المجلس.
            Route(ShellRoutes.Plan4OwnersUnion, "اتحاد الملاك — الصناديق والحوكمة", ShellGroups.Plan4, "🏢",
                AppPermission.ViewFinancialRecords, ShellRouteKind.Hosted,
                "اتحاد ملاك صناديق إيصالات اجتماعات صيانة أعمار", 1,
                sidebar: false),
            Route(ShellRoutes.Plan4Crm, "CRM وعميل 360", ShellGroups.Plan4, "🎯",
                AppPermission.View, ShellRouteKind.Hosted,
                "فرص عروض متابعة عميل 360", 2),
            Route(ShellRoutes.Plan4Compliance, "الامتثال ETA والضرائب", ShellGroups.Plan4, "🧾",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "فاتورة إلكترونية ETA ضرائب قيمة مضافة خصم منبع", 3,
                additional: AppPermission.ViewFinancialRecords),
            Route(ShellRoutes.Plan4HrPartners, "الموارد البشرية والشركاء", ShellGroups.Plan4, "👔",
                AppPermission.ManageEmployees, ShellRouteKind.Hosted,
                "رواتب إجازات ساعات شركاء توزيع", 4),
            Route(ShellRoutes.Plan4SiteControl, "ضبط الموقع والرسومات", ShellGroups.Plan4, "🏗",
                AppPermission.View, ShellRouteKind.Hosted,
                "RFI punch رسومات تراخيص معاملات", 5),
            Route(ShellRoutes.Plan4FinanceControl, "الرقابة المالية والتسوية", ShellGroups.Plan4, "⚖",
                AppPermission.ViewReports, ShellRouteKind.Hosted,
                "التزامات أعمار احتجاز تسوية بنك خزينة عهد", 6,
                additional: AppPermission.ViewFinancialRecords),
            Route(ShellRoutes.Plan4Modules, "المديولات والطرف الموحد", ShellGroups.Plan4, "🧩",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "مديولات طرف موحد صحة كود", 7),
            Route(ShellRoutes.Plan4Postgres, "PostgreSQL والترحيل", ShellGroups.Plan4, "🗄",
                AppPermission.ManageSettings, ShellRouteKind.Hosted,
                "بوستجريس قاعدة بيانات ترحيل مطابقة", 8),
            // إدارة الفترات الفعلية (نقطة Claude 1): إقفال
            // مبدئي/نهائي وإعادة فتح بسبب ومعتمِد آخر،
            // بصلاحية الإقفال نفسها (مسؤول/مدير).
            Route(ShellRoutes.AccountingPeriods, "إدارة الفترات المحاسبية", ShellGroups.Plan4, "🗓",
                AppPermission.CloseAccountingPeriod, ShellRouteKind.Hosted,
                "فترات فترة محاسبية إقفال قفل شهر إعادة فتح مطابقة", 9),
            // اعتمادات تجاوز الرصيد وحدودها (نقطة Claude 8):
            // جدول الاعتمادات المستقل وضبط الحد السالب
            // الصلب، بصلاحية اعتماد التجاوز نفسها.
            Route(ShellRoutes.OverrunApprovals, "اعتمادات تجاوز الرصيد وحدودها", ShellGroups.Plan4, "⚖",
                AppPermission.ApproveBalanceOverrun, ShellRouteKind.Hosted,
                "تجاوز رصيد اعتماد حد سالب صلب عهدة خزينة", 10),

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

        /// <summary>
        /// هل للدور فتح الوجهة في مكتب الـShell الحالي؟ شرطان
        /// معًا: صلاحية الدور (PermissionService) ومديول
        /// الوجهة مفعّل لهذا المكتب (ModuleShellGate، مهمة
        /// 34). مجهولة أو بلا دور = لا (فشل مغلق). كل
        /// مستهلكي التنقّل (شريط/قائمة/بحث/رابط عميق/
        /// بطاقات رئيسية) يمرّون من هنا فالتعطيل يسري عليهم
        /// جميعًا بلا قوائم موازية.
        /// </summary>
        public static bool CanAccess(UserRole? role, ShellRoute? route) =>
            CanAccess(role, route, ModuleShellGate.CurrentOfficeId);

        /// <summary>فحص وجهة لمكتب بعينه (اختبار وعزل مكاتب).</summary>
        public static bool CanAccess(
            UserRole? role, ShellRoute? route, string officeId) =>
            route != null
            && ModuleShellGate.IsRouteEnabled(officeId, route.Key)
            && (PermissionService.Can(role, route.Permission)
                // مهمة 60 موجة ثانية: عضو المجلس يفتح
                // وجهتي الاتحاد وحدهما بصلاحية المجلس
                // المقيدة، بلا سجلات مالية عامة؛ نطاق
                // اتحاده المرتبط تفرضه الخدمة والشاشة.
                || (role == UserRole.BoardMember
                    && (route.Key == ShellRoutes.OwnersUnion
                        || route.Key == ShellRoutes.Plan4OwnersUnion)
                    && PermissionService.Can(role,
                        AppPermission.ViewOwnersUnionBoard)))
            && (route.AdditionalPermission == null
                || PermissionService.Can(role, route.AdditionalPermission.Value));

        public static bool CanAccess(UserRole? role, string? key) =>
            CanAccess(role, Find(key));

        public static bool CanAccess(
            UserRole? role, string? key, string officeId) =>
            CanAccess(role, Find(key), officeId);

        /// <summary>سبب الرفض العربي الجاهز للعرض والتلميح.</summary>
        public static string DeniedReason(UserRole? role, ShellRoute? route) =>
            DeniedReason(role, route, ModuleShellGate.CurrentOfficeId);

        /// <summary>سبب رفض وجهة لمكتب بعينه: مديول ثم صلاحية.</summary>
        public static string DeniedReason(
            UserRole? role, ShellRoute? route, string officeId)
        {
            if (route == null)
                return "هذه الوجهة غير متاحة بدورك الحالي. إن احتجتها فاطلبها من المسؤول أو المدير.";
            if (!ModuleShellGate.IsRouteEnabled(officeId, route.Key))
                return ModuleShellGate.DeniedReason(officeId, route.Key);
            if (!CanAccess(role, route, officeId)
                && !PermissionService.Can(role, route.Permission))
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
            UserRole? role, string? query) =>
            Search(role, query, ModuleShellGate.CurrentOfficeId);

        /// <summary>بحث وجهات مكتب بعينه: معطّل المديول لا يظهر.</summary>
        public static IReadOnlyList<ShellRoute> Search(
            UserRole? role, string? query, string officeId)
        {
            string[] terms = SearchFilterLogic.TermsOf(query);
            IEnumerable<ShellRoute> searched = All.Where(r =>
                r.Kind == ShellRouteKind.Hosted);
            if (terms.Length > 0)
            {
                searched = searched.Where(r =>
                    SearchFilterLogic.MatchesAllTerms(
                        $"{r.Title} {FindGroup(r.GroupKey)?.Title} {r.Keywords}",
                        terms));
            }
            return searched
                .Where(r => CanAccess(role, r, officeId))
                .OrderBy(r => FindGroup(r.GroupKey)?.Order ?? 99)
                .ThenBy(r => r.Order)
                .ToList();
        }

        /// <summary>وجهة مفتاح بطاقة الرئيسية/المساعدة إن وُجدت.</summary>
        public static ShellRoute? ByHomeKey(string? homeKey) =>
            homeKey == null
                ? null
                : All.FirstOrDefault(r => r.HomeKey == homeKey);
    }
}
