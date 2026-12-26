// ReportsCenterWindow.xaml.cs
// [W5 — Phase 3, plan §C.1 + audit §6.3]
// One entry point («مركز التقارير») listing every report surface in four
// sections: مالي / خزينة / عملاء وموردين / مواقع ومشاريع.
// The hub only requests hosted Shell routes — it changes no computation
// and no print pipeline (audit R2/R5/P-3).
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
            NavigateToRoute(ShellRoutes.Home);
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
                ExportAuditWindowContent.CanViewAuditLog(CurrentUser.LoggedInUser?.Role)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            // سيولة المكتب: لا شاشة أصلًا لمن لا صلاحية مالية له
            // (شرط سند 2070) — والخدمة ترفض أيضًا لا الإخفاء وحده.
            CashFlowSection.Visibility =
                CashFlowForecastService.CanView(CurrentUser.LoggedInUser?.Role)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        // انتقال داخلي بمسار Shell مستضافًا دائمًا.
        private void OpenRoute(string routeKey) =>
            NavigateToRoute(routeKey);

        // مالي
        private void AdvancedReports_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.AdvancedReports);
        }

        private void CustomReport_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.CustomReport);
        }

        // خزينة
        private void TreasuryReports_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.TreasuryReports);
        }

        private void TreasuryHistory_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.TreasuryHistory);
        }

        // عملاء وموردين
        private void ClientsSummary_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.ClientBalances);
        }

        private void SupplierStatement_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.SupplierStatement);
        }

        // مواقع ومشاريع
        private void SiteReports_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.SiteReports);
        }

        // سيولة
        private void CashFlow_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.CashFlowForecast);
        }

        // تدقيق
        private void ExportAudit_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.ExportAudit);
        }

        private void AuditTrail_Click(object sender, RoutedEventArgs e)
        {
            OpenRoute(ShellRoutes.AuditTrail);
        }
    }
}
