using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public sealed record HomeDestination(
        string Key,
        string Title,
        string Group,
        AppPermission Permission,
        bool Advanced,
        string Keywords);

    /// <summary>
    /// كتالوج وجهات الرئيسية المركزي: التجميع والبحث والأولوية
    /// بيانات قابلة للاختبار، والصلاحية تُفحص دائمًا عبر
    /// PermissionService وحده. الإخفاء هنا تنظيمي لا أمني.
    /// </summary>
    public static class HomeNavigationCatalog
    {
        public const string DailyGroup = "الشغل اليومي";
        public const string SitesGroup = "المواقع والعقود";
        public const string ReportsGroup = "التقارير والمتابعة";
        public const string AdminGroup = "الإدارة والأدوات";

        public static readonly IReadOnlyList<HomeDestination> All = new[]
        {
            new HomeDestination("TransactionsButton", "حسابات العميل", DailyGroup,
                AppPermission.ViewFinancialRecords, false,
                "عملاء عميل كشف رصيد مدفوعات مستحقات معاملات"),
            new HomeDestination("ClientsButton", "إدارة العملاء", DailyGroup,
                AppPermission.ViewFinancialRecords, false,
                "عملاء عميل جديد بيانات عميل قطع ملفات"),
            new HomeDestination("SuppliersButton", "إدارة الموردين", DailyGroup,
                AppPermission.ViewFinancialRecords, false,
                "موردين مقاولين مقاول شونة مورد جديد"),
            new HomeDestination("PurchaseInvoicesButton", "فواتير المشتريات", DailyGroup,
                AppPermission.ViewFinancialRecords, false,
                "فواتير فاتورة شراء خامات"),
            new HomeDestination("SupplierPaymentsButton", "مدفوعات الموردين", DailyGroup,
                AppPermission.ViewFinancialRecords, false,
                "موردين سداد دفع مورد"),
            new HomeDestination("TreasuryButton", "الخزينة", DailyGroup,
                AppPermission.ViewFinancialRecords, false,
                "كاش بنك محفظة عهدة"),
            new HomeDestination("OfficeExpensesButton", "مصروفات المكتب", DailyGroup,
                AppPermission.Create, false,
                "مصروف نثريات"),
            new HomeDestination("TodoListButton", "قائمة المهام", DailyGroup,
                AppPermission.View, false,
                "تذكير شغل اليوم مهام"),
            new HomeDestination("NotificationsMenuButton", "الإشعارات", DailyGroup,
                AppPermission.View, false,
                "تنبيه"),

            new HomeDestination("SiteManagementButton", "متابعة المواقع", SitesGroup,
                AppPermission.Create, false,
                "مشاريع مواقع مشروع قطعة مراحل صور تسليم أوامر تغيير ملاحظات"),
            new HomeDestination("ContractsButton", "العقود المهنية", SitesGroup,
                AppPermission.ViewFinancialRecords, false,
                "عقود تراخيص ترخيص إشراف اتفاق عقد"),
            new HomeDestination("WorkflowButton", "متابعة المعاملات", SitesGroup,
                AppPermission.ViewFinancialRecords, false,
                "معاملات تراخيص رخصة جهاز سير عمل ترخيص"),
            new HomeDestination("MaterialPricesButton", "أسعار الخامات والتسعير", SitesGroup,
                AppPermission.ManageSettings, false,
                "حديد أسمنت تسعير تكلفة خامات"),
            new HomeDestination("AutoCADImportButton", "استيراد من AutoCAD", SitesGroup,
                AppPermission.Create, true,
                "كاد كميات DWG DXF"),

            new HomeDestination("DashboardButton", "لوحة صباح المكتب", ReportsGroup,
                AppPermission.ViewReports, false,
                "حالة تنبيهات اليوم لوحة"),
            new HomeDestination("ClientsSummaryButton", "ملخص أرصدة العملاء", ReportsGroup,
                AppPermission.ViewReports, false,
                "عملاء أرصدة ديون مستحقات"),
            new HomeDestination("SupplierAccountStatementButton", "كشف حساب الموردين", ReportsGroup,
                AppPermission.ViewReports, false,
                "موردين رصيد مورد مستحق مورد كشف"),
            new HomeDestination("ReportsButton", "التقارير", ReportsGroup,
                AppPermission.ViewReports, false,
                "تدفق نقدي تحليل كشف تقارير"),
            new HomeDestination("AIChatButton", "المساعد الذكي", ReportsGroup,
                AppPermission.ViewFinancialRecords, true,
                "ذكاء سؤال مساعد"),

            new HomeDestination("ManageEmployeesButton", "إدارة الموظفين", AdminGroup,
                AppPermission.ViewEmployeeAttachments, false,
                "رواتب عهد مرفقات موظفين"),
            new HomeDestination("PartnersButton", "الشركاء وتوزيع الأرباح", AdminGroup,
                AppPermission.ManagePartners, true,
                "شركاء أرباح مسحوبات شركاء"),
            new HomeDestination("SettingsButton", "الإعدادات", AdminGroup,
                AppPermission.ManageSettings, true,
                "قوالب مزامنة بيانات المكتب إعدادات"),
            new HomeDestination("BackupButton", "النسخ الاحتياطي", AdminGroup,
                AppPermission.Backup, true,
                "باك أب استرجاع نسخة"),
            new HomeDestination("UserManagementSection", "إدارة المستخدمين", AdminGroup,
                AppPermission.ManageUsers, true,
                "صلاحيات أدوار مستخدمين"),
        };

        public static HomeDestination? Find(string? key) =>
            All.FirstOrDefault(d => string.Equals(
                d.Key, key, StringComparison.Ordinal));

        /// <summary>فحص الصلاحية المركزي الوحيد لوجهة رئيسية.</summary>
        public static bool CanAccess(UserRole? role, string? key)
        {
            var destination = Find(key);
            return destination != null
                   && PermissionService.Can(role, destination.Permission);
        }

        public static string DeniedReason(UserRole? role, string? key)
        {
            var destination = Find(key);
            return destination == null
                ? "هذه الوجهة غير متاحة بدورك الحالي. إن احتجتها فاطلبها من المسؤول أو المدير."
                : PermissionService.DeniedMessage(role, destination.Permission);
        }

        /// <summary>
        /// بحث أولًا في العنوان والمرادفات، ثم فلترة بالصلاحية.
        /// المتقدم يظهر في البحث دائمًا حتى لو كان مطويًا.
        /// </summary>
        public static IReadOnlyList<HomeDestination> Search(
            UserRole? role, string? query, bool showAdvanced)
        {
            string normalized = ArabicTextNormalizer.Normalize(query, ArabicNormalizeOptions.Search | ArabicNormalizeOptions.StripDefiniteArticle);
            IEnumerable<HomeDestination> searched = All;
            if (normalized.Length > 0)
            {
                string[] terms = normalized.Split(
                    ' ', StringSplitOptions.RemoveEmptyEntries);
                searched = searched.Where(d =>
                {
                    string haystack = ArabicTextNormalizer.Normalize(
                        $"{d.Title} {d.Group} {d.Keywords}",
                        ArabicNormalizeOptions.Search | ArabicNormalizeOptions.StripDefiniteArticle);
                    return terms.All(t => haystack.Contains(
                        t, StringComparison.Ordinal));
                });
            }
            else if (!showAdvanced)
            {
                searched = searched.Where(d => !d.Advanced);
            }

            return searched
                .Where(d => PermissionService.Can(role, d.Permission))
                .OrderBy(d => RolePriority(role, d.Key))
                .ThenBy(d => GroupOrder(d.Group))
                .ThenBy(d => d.Title, StringComparer.Ordinal)
                .ToList();
        }

        public static int GroupOrder(string group) => group switch
        {
            DailyGroup => 0,
            SitesGroup => 1,
            ReportsGroup => 2,
            _ => 3
        };

        private static int RolePriority(UserRole? role, string key)
        {
            string[] preferred = role switch
            {
                UserRole.Accountant => new[]
                {
                    "TransactionsButton", "TreasuryButton",
                    "PurchaseInvoicesButton", "SupplierPaymentsButton",
                    "ClientsSummaryButton", "ReportsButton"
                },
                UserRole.Employee => new[]
                {
                    "SiteManagementButton", "TodoListButton",
                    "NotificationsMenuButton", "OfficeExpensesButton"
                },
                UserRole.Viewer => new[]
                {
                    "DashboardButton", "ClientsSummaryButton",
                    "ReportsButton", "SupplierAccountStatementButton"
                },
                _ => new[]
                {
                    "TransactionsButton", "SiteManagementButton",
                    "DashboardButton", "ContractsButton",
                    "TreasuryButton", "ReportsButton"
                }
            };
            int index = Array.IndexOf(preferred, key);
            return index >= 0 ? index : 100;
        }
    }
}
