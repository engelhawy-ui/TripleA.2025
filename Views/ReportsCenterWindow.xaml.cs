// ReportsCenterWindow.xaml.cs
// [W5 — Phase 3, plan §C.1 + audit §6.3]
// One entry point («مركز التقارير») listing every report surface in four
// sections: مالي / خزينة / عملاء وموردين / مواقع ومشاريع.
// The hub only OPENS the existing windows — it changes no computation and
// no print pipeline (audit R2/R5/P-3). Opening follows the same pattern as
// SidebarControl: BeginWindowTransition → Show new window → Close current.
// TreasuryReportsPage keeps its extra roles (deposit entry + history hub,
// audit R1) and stays reachable from TreasuryPage exactly as before.
using System;
using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.SiteManagement;

namespace SimpleAccountingAppNew.Views
{
    public partial class ReportsCenterWindowContent : ReportsAdminContentBase
    {
        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home, null, () => new HomePage());
        }

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        public ReportsCenterWindowContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            SetUnsavedChangesTitle("مركز التقارير");
            GuardWindowPermissionOnLoad(AppPermission.ViewReports);
            RefreshSectionVisibility();
        }

        // ظهور الأقسام الحساسة يُعاد حسابه عند كل تفعيل: تبديل
        // الدور أو المستخدم لا يترك قسم تدقيق/سيولة ظاهرًا لمن
        // فقد صلاحيته، ولا يخفيه عمن اكتسبها.
        public override void RefreshOnActivate() =>
            RefreshSectionVisibility();

        private void RefreshSectionVisibility()
        {
            // قسم التدقيق سطح جديد حساس: للمسؤول والمدير فقط، ولا
            // يغيّر ظهوره أو غيابه أي صلاحية تصدير/طباعة قائمة.
            AuditSection.Visibility =
                ExportAuditWindow.CanViewAuditLog(CurrentUser.LoggedInUser?.Role)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            // سيولة المكتب: لا شاشة أصلًا لمن لا صلاحية مالية له
            // (شرط سند 2070) — والخدمة ترفض أيضًا لا الإخفاء وحده.
            CashFlowSection.Visibility =
                CashFlowForecastService.CanView(CurrentUser.LoggedInUser?.Role)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        // انتقال داخلي بطلب مسار أولًا: مستضافًا مع مشترك يتنقل
        // الـShell بالمسار ولا تُبنى النافذة الكلاسيكية أصلًا؛ بلا
        // مشترك يبقى الفتح الكلاسيكي كما كان (بلا Owner عمدًا:
        // المركز يغلق نفسه بعد إظهار الهدف، وحالة النافذة تُورث
        // عبر WindowStateService).
        private void OpenRoute(string routeKey, Func<Window> classicWindow)
        {
            NavigateToRoute(routeKey, null, classicWindow);
        }

        // مالي
        private void AdvancedReports_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.AdvancedReports, () => new AdvancedReportsWindow());
        }

        private void CustomReport_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.CustomReport, () => new CustomReportWindow());
        }

        // خزينة
        private void TreasuryReports_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.TreasuryReports, () => new TreasuryReportsPage());
        }

        private void TreasuryHistory_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.TreasuryHistory, () => new TreasuryHistoryWindow());
        }

        // عملاء وموردين
        private void ClientsSummary_Click(object sender, RoutedEventArgs e)
        {
            // ClientsSummaryPage lives in the root namespace.
            OpenRoute(ShellRoutes.ClientBalances, () => new SimpleAccountingAppNew.ClientsSummaryPage());
        }

        private void SupplierStatement_Click(object sender, RoutedEventArgs e)
        {
            // Exact existing class name (audit R4: never rename this page/class).
            OpenRoute(ShellRoutes.SupplierStatement, () => new SimpleAccountingAppNew.SupplierAccountStatementPage());
        }

        // مواقع ومشاريع
        private void SiteReports_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.SiteReports, () => new SiteReportsWindow());
        }

        // سيولة
        private void CashFlow_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.CashFlowForecast, () => new CashFlowForecastWindow());
        }

        // تدقيق
        private void ExportAudit_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.ExportAudit, () => new ExportAuditWindow());
        }

        private void AuditTrail_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.AuditTrail, () => new AuditTrailWindow());
        }
    }
}
