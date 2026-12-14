using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;
using SimpleAccountingAppNew;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.SiteManagement;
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
            // Ctrl+K للبحث الشامل مركزي الآن في KeyboardShortcutService
            // (بند 10) ويعمل من كل النوافذ، لا من حاملة الجانبية فقط.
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

            // الوجهات المكمّلة (بند 15) بنفس توزيع صلاحيات
            // الرئيسية: لوحة المعلومات للتقارير، إدارة العملاء
            // والمساعد الذكي للسجلات المالية، المواقع وAutoCAD
            // لمن يملك الإضافة، الإعدادات للإدارة فقط. الإشعارات
            // والمهام عرض للجميع. حراس الضغط يعيدون الفحص.
            DashboardSidebarButton.Visibility = VisibleIf(AppPermission.ViewReports);
            ManageClientsSidebarButton.Visibility = VisibleIf(AppPermission.ViewFinancialRecords);
            AiSidebarButton.Visibility = VisibleIf(AppPermission.ViewFinancialRecords);
            SiteManagementSidebarButton.Visibility = VisibleIf(AppPermission.Create);
            AutoCadSidebarButton.Visibility = VisibleIf(AppPermission.Create);
            SettingsSidebarButton.Visibility = VisibleIf(AppPermission.ManageSettings);
            // الشركاء وتوزيع الأرباح للمدير وحده (Admin/Manager)
            PartnersSidebarButton.Visibility = PartnersPage.IsManager
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private static Visibility VisibleIf(AppPermission permission) =>
            PermissionService.CanCurrentUser(permission)
                ? Visibility.Visible : Visibility.Collapsed;

        private bool Require(AppPermission permission) =>
            PermissionService.RequireOrWarn(permission, Window.GetWindow(this));

        // نافذة حاملة لصفحة (مهام/مساعد/إعدادات/AutoCAD) بنفس
        // نمط الرئيسية، وحجمها يُسقَّف على الشاشة مركزيًا.
        private void NavigateToHostedPage(string title, Page page)
        {
            var host = new Window
            {
                Title = title,
                Content = page,
                Width = 1200,
                Height = 800,
                MinWidth = 800,
                MinHeight = 600,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize,
                FlowDirection = FlowDirection.RightToLeft
            };
            WindowStateService.Navigate(Window.GetWindow(this), host);
        }

        private void Dashboard_Click(object sender, RoutedEventArgs e)
        {
            if (!Require(AppPermission.ViewReports)) return;
            WindowStateService.Navigate(Window.GetWindow(this), new DashboardPage());
        }

        private void Notifications_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(Window.GetWindow(this), new NotificationsWindow());
        }

        private void Todo_Click(object sender, RoutedEventArgs e)
        {
            NavigateToHostedPage("قائمة المهام", new TodoPage());
        }

        private void ManageClients_Click(object sender, RoutedEventArgs e)
        {
            if (!Require(AppPermission.ViewFinancialRecords)) return;
            WindowStateService.Navigate(Window.GetWindow(this), new ClientsPage());
        }

        private void SiteManagement_Click(object sender, RoutedEventArgs e)
        {
            if (!Require(AppPermission.Create)) return;
            WindowStateService.Navigate(Window.GetWindow(this), new SiteManagementPage());
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            if (!Require(AppPermission.ManageSettings)) return;
            NavigateToHostedPage("الإعدادات", new SettingsPage());
        }

        private void AiChat_Click(object sender, RoutedEventArgs e)
        {
            if (!Require(AppPermission.ViewFinancialRecords)) return;
            NavigateToHostedPage("المساعد الذكي", new AIChatPage());
        }

        private void AutoCadImport_Click(object sender, RoutedEventArgs e)
        {
            if (!Require(AppPermission.Create)) return;
            NavigateToHostedPage("استيراد من AutoCAD", new AutoCADImportPage());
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
                ArabicError.Show(Window.GetWindow(this), "فتح مصروفات المكتب", ex);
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

        private void Partners_Click(object sender, RoutedEventArgs e)
        {
            if (!PartnersPage.RequireManager(Window.GetWindow(this)))
                return;
            WindowStateService.Navigate(Window.GetWindow(this), new PartnersPage());
        }

        private void Reports_Click(object sender, RoutedEventArgs e)
        {
            // مدخل التقارير يفتح مركز التقارير الموحّد، ومنه تُفتح
            // التقارير المتقدمة كأول مدخل داخل المركز.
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
            if (SafeConfirm.Ask(Window.GetWindow(this),
                    "هل أنت متأكد أنك تريد تسجيل الخروج؟", "تأكيد تسجيل الخروج",
                    yesText: "نعم، تسجيل الخروج", noText: "لا، البقاء"))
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