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
using SimpleAccountingAppNew.Views.SiteManagement;

namespace SimpleAccountingAppNew.Views
{
    public partial class ReportsCenterWindowContent : ReportsAdminContentBase
    {
        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (HostWindow is { } hostWindow) SimpleAccountingAppNew.Views.ReportNavigation.GoHome(hostWindow);
        }

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        public ReportsCenterWindowContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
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

        private void OpenWindow(Window window)
        {
            // No Owner on purpose: the hub closes itself right after
            // showing the target (same open/close pattern as
            // SidebarControl), and a WPF owner closing would close the
            // owned window with it. Window state (maximized/size/place)
            // is inherited from the hub via WindowStateService.
            NavigateToWindow(window);
        }

        // مالي
        private void AdvancedReports_Click(object sender, RoutedEventArgs e)
        {
            OpenWindow(new AdvancedReportsWindow());
        }

        private void CustomReport_Click(object sender, RoutedEventArgs e)
        {
            OpenWindow(new CustomReportWindow());
        }

        // خزينة
        private void TreasuryReports_Click(object sender, RoutedEventArgs e)
        {
            OpenWindow(new TreasuryReportsPage());
        }

        private void TreasuryHistory_Click(object sender, RoutedEventArgs e)
        {
            OpenWindow(new TreasuryHistoryWindow());
        }

        // عملاء وموردين
        private void ClientsSummary_Click(object sender, RoutedEventArgs e)
        {
            // ClientsSummaryPage lives in the root namespace.
            OpenWindow(new SimpleAccountingAppNew.ClientsSummaryPage());
        }

        private void SupplierStatement_Click(object sender, RoutedEventArgs e)
        {
            // Exact existing class name (audit R4: never rename this page/class).
            OpenWindow(new SimpleAccountingAppNew.SupplierAccountStatementPage());
        }

        // مواقع ومشاريع
        private void SiteReports_Click(object sender, RoutedEventArgs e)
        {
            OpenWindow(new SiteReportsWindow());
        }

        // سيولة
        private void CashFlow_Click(object sender, RoutedEventArgs e)
        {
            OpenWindow(new CashFlowForecastWindow());
        }

        // تدقيق
        private void ExportAudit_Click(object sender, RoutedEventArgs e)
        {
            OpenWindow(new ExportAuditWindow());
        }

        private void AuditTrail_Click(object sender, RoutedEventArgs e)
        {
            OpenWindow(new AuditTrailWindow());
        }
    }
}
