using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;
using SimpleAccountingAppNew;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew.Views
{
    public partial class SidebarControl : UserControl
    {
        private bool isExpanded = true;

        public SidebarControl()
        {
            InitializeComponent();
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
            App.BeginWindowTransition();
            try
            {
                var window = Window.GetWindow(this);
                var homePage = new HomePage();
                homePage.Show();
                window?.Close();
            }
            finally { App.EndWindowTransition(); }
        }

        private void Clients_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var accountsForm = new AccountsForm();
            accountsForm.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void ClientBalances_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var clientsSummaryPage = new ClientsSummaryPage();
            clientsSummaryPage.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void Contracts_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var window = Window.GetWindow(this);
            var contractsWindow = new ProfessionalContractsWindow();
            contractsWindow.Show();
            window?.Close();
            App.EndWindowTransition();
        }

        private void Workflow_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var workflowDashboard = new WorkflowDashboard();
            workflowDashboard.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void Suppliers_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var suppliersPage = new SuppliersPage();
            suppliersPage.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void PurchaseInvoices_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var purchaseInvoicesPage = new PurchaseInvoicesPage();
            purchaseInvoicesPage.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void SupplierPayments_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var supplierPaymentsPage = new SupplierPaymentsPage();
            supplierPaymentsPage.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void SupplierStatement_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var supplierStatementPage = new SupplierAccountStatementPage();
            supplierStatementPage.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void Treasury_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var treasuryWindow = new TreasuryWindow();
            treasuryWindow.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void OfficeExpenses_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();

            try
            {
                // إنشاء نافذة مصروفات المكتب
                var officeAccountsForm = new OfficeAccountsForm();

                // فتح النافذة الجديدة بدون Owner
                officeAccountsForm.Show();

                // إغلاق النافذة القديمة
                CloseCurrentWindow();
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
            finally
            {
                App.EndWindowTransition();
            }
        }

        private void Employees_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var employeesPage = new EmployeesPage();
            employeesPage.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void Reports_Click(object sender, RoutedEventArgs e)
        {
            // [W5 — Phase 3] The sidebar reports entry now opens the unified
            // ReportsCenterWindow («مركز التقارير») instead of going straight
            // to AdvancedReportsWindow. AdvancedReportsWindow remains fully
            // reachable as the first entry inside the hub.
            App.BeginWindowTransition();
            var reportsCenterWindow = new ReportsCenterWindow();
            reportsCenterWindow.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void Backup_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var backupWindow = new BackupRestoreWindow();
            backupWindow.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void Users_Click(object sender, RoutedEventArgs e)
        {
            App.BeginWindowTransition();
            var userManagementPage = new UserManagementPage();
            userManagementPage.Show();
            CloseCurrentWindow();
            App.EndWindowTransition();
        }

        private void Logout_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد تسجيل الخروج؟", "تأكيد تسجيل الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                CurrentUser.LoggedInUser = null;
                App.BeginWindowTransition();
                try
                {
                    new LoginPage().Show();
                    CloseCurrentWindow();
                }
                finally { App.EndWindowTransition(); }
            }
        }

        private void CloseCurrentWindow()
        {
            var window = Window.GetWindow(this);
            window?.Close();
        }
    }
}