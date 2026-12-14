using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;
using SimpleAccountingAppNew;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew.Views
{
    public partial class SidebarControl : UserControl
    {
        private bool isExpanded = true;

        public SidebarControl()
        {
            InitializeComponent();
            ApplyRoleVisibility();
            // بحث شامل (بند 10): Ctrl+K من أي نافذة تحمل القائمة الجانبية
            Loaded += (_, _) =>
            {
                var host = Window.GetWindow(this);
                if (host != null)
                {
                    host.PreviewKeyDown -= Host_PreviewKeyDown;
                    host.PreviewKeyDown += Host_PreviewKeyDown;
                }
            };
        }

        /// <summary>
        /// وجهات الشريط حسب الدور عبر خدمة الصلاحيات المركزية:
        /// الوجهات التشغيلية عرض للجميع (يبقى العرض للعارض)،
        /// والحساسة (موظفون/نسخ/مستخدمون) تختفي عمّن لا يملكها،
        /// وحراس الضغط أدناه يعيدون الفحص فعليًا عند الفتح.
        /// </summary>
        private void ApplyRoleVisibility()
        {
            // المحاسب يصل لصفحة الموظفين لوضع المرفقات فقط
            EmployeesSidebarButton.Visibility =
                PermissionService.CanCurrentUser(AppPermission.ManageEmployees) ||
                PermissionService.CanCurrentUser(AppPermission.ViewEmployeeAttachments)
                    ? Visibility.Visible : Visibility.Collapsed;
            BackupSidebarButton.Visibility =
                PermissionService.CanCurrentUser(AppPermission.Backup)
                    ? Visibility.Visible : Visibility.Collapsed;
            UsersSidebarButton.Visibility =
                PermissionService.CanCurrentUser(AppPermission.ManageUsers)
                    ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Host_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                OpenGlobalSearch();
                e.Handled = true;
            }
        }

        private void GlobalSearch_Click(object sender, RoutedEventArgs e) => OpenGlobalSearch();

        private void OpenGlobalSearch()
        {
            var search = new GlobalSearchWindow { Owner = Window.GetWindow(this) };
            search.ShowDialog();
        }

        private void ToggleSidebarButton_Click(object sender, RoutedEventArgs e)
        {
            if (isExpanded)
            {
                SidebarBorder.Width = 60;
                isExpanded = false;
            }
            else
            {
                SidebarBorder.Width = 220;
                isExpanded = true;
            }
        }

        private void Home_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new HomePage());
        }

        private void Clients_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new AccountsForm());
        }

        private void ClientBalances_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new ClientsSummaryPage());
        }

        private void Contracts_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new ProfessionalContractsWindow());
        }

        private void Workflow_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new WorkflowDashboard());
        }

        private void Suppliers_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new SuppliersPage());
        }

        private void PurchaseInvoices_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new PurchaseInvoicesPage());
        }

        private void SupplierPayments_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new SupplierPaymentsPage());
        }

        private void SupplierStatement_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new SupplierAccountStatementPage());
        }

        private void Treasury_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new TreasuryWindow());
        }

        private void OfficeExpenses_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // فتح نافذة مصروفات المكتب بدون Owner وإغلاق القديمة،
                // مع توريث حالة النافذة الحالية
                WindowStateService.Navigate(Window.GetWindow(this), new OfficeAccountsForm());
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"حدث خطأ أثناء فتح مصروفات المكتب:\n{ex.Message}",
                    "خطأ",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error
                );
            }
        }

        private void Employees_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.CanCurrentUser(AppPermission.ManageEmployees) &&
                !PermissionService.RequireOrWarn(
                    AppPermission.ViewEmployeeAttachments, Window.GetWindow(this)))
                return;
            WindowStateService.Navigate(Window.GetWindow(this), new EmployeesPage());
        }

        private void Reports_Click(object sender, RoutedEventArgs e)
        {
            // [W5 — Phase 3] The sidebar reports entry now opens the unified
            // ReportsCenterWindow («مركز التقارير») instead of going straight
            // to AdvancedReportsWindow. AdvancedReportsWindow remains fully
            // reachable as the first entry inside the hub.
            WindowStateService.Navigate(Window.GetWindow(this), new ReportsCenterWindow());
        }

        private void Backup_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Backup,
                    Window.GetWindow(this)))
                return;
            WindowStateService.Navigate(Window.GetWindow(this), new BackupRestoreWindow());
        }

        private void Users_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageUsers,
                    Window.GetWindow(this)))
                return;
            WindowStateService.Navigate(Window.GetWindow(this), new UserManagementPage());
        }

        private void Logout_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد تسجيل الخروج؟", "تأكيد تسجيل الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                CurrentUser.LoggedInUser = null;
                // تُلتقط حالة النافذة وتُحفظ لما بعد الدخول التالي،
                // ولا تُفرض على شاشة الدخول ثابتة الحجم
                WindowStateService.Navigate(
                    Window.GetWindow(this), new LoginPage(), applyToDestination: false);
            }
        }
    }
}