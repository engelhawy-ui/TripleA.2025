using System.Collections.Generic;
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

        /// <summary>
        /// مصفوفة وجهات الشريط الجانبي الوحيدة: كل زر وجهة وصلاحيته
        /// من PermissionService المركزية، بنفس توزيع الصفحة الرئيسية
        /// (HomePage) تمامًا حتى لا يفتح الشريط ما تخفيه الرئيسية:
        /// السجلات المالية (حسابات/عقود/موردون/فواتير/مدفوعات/خزينة/
        /// إدارة عملاء/مساعد ذكي) بـViewFinancialRecords فلا يراها
        /// العارض ولا الموظف — وبذلك لا يحرّر الموظف الخزينة من هنا —
        /// والملخصات والتقارير وكشف المورد ولوحة المعلومات
        /// بـViewReports، والتشغيلي (مصروفات مكتب/مواقع/AutoCAD)
        /// بـCreate، والحساس (موظفون/شركاء/نسخ/مستخدمون/إعدادات)
        /// بصلاحياته المستقلة، والرئيسية والإشعارات والمهام والبحث
        /// الشامل بـView (البحث نفسه يفلتر أنواعه والمصروفات
        /// الشخصية حسب الدور داخل GlobalSearchService). مصروفات
        /// المكتب للموظف تشغيلية، لكن المصروفات الشخصية محجوبة عنه
        /// داخل صفحتها نفسها (OfficeAccountsForm) لمن لا يملك
        /// ViewFinancialRecords. تسجيل الخروج والطيّ بلا صلاحية:
        /// الخروج حق دائمًا حتى بلا جلسة.
        /// الإخفاء وحده ليس حماية: حراس الضغط يعيدون الفحص من هذه
        /// المصفوفة نفسها، والزر المحجوب معطّل ومخفي وسببه العربي
        /// في تلميحه ورسالة الحارس.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, AppPermission>
            DestinationPermissions = new Dictionary<string, AppPermission>
            {
                ["HomeSidebarButton"] = AppPermission.View,
                ["DashboardSidebarButton"] = AppPermission.ViewReports,
                ["NotificationsSidebarButton"] = AppPermission.View,
                ["TodoSidebarButton"] = AppPermission.View,
                ["GlobalSearchSidebarButton"] = AppPermission.View,
                ["ClientsSidebarButton"] = AppPermission.ViewFinancialRecords,
                ["ManageClientsSidebarButton"] = AppPermission.ViewFinancialRecords,
                ["ClientBalancesSidebarButton"] = AppPermission.ViewReports,
                ["ContractsSidebarButton"] = AppPermission.ViewFinancialRecords,
                ["WorkflowSidebarButton"] = AppPermission.ViewFinancialRecords,
                ["SiteManagementSidebarButton"] = AppPermission.Create,
                ["SuppliersSidebarButton"] = AppPermission.ViewFinancialRecords,
                ["PurchaseInvoicesSidebarButton"] = AppPermission.ViewFinancialRecords,
                ["SupplierPaymentsSidebarButton"] = AppPermission.ViewFinancialRecords,
                ["SupplierStatementSidebarButton"] = AppPermission.ViewReports,
                ["TreasurySidebarButton"] = AppPermission.ViewFinancialRecords,
                ["OfficeExpensesSidebarButton"] = AppPermission.Create,
                // المحاسب يصل لصفحة الموظفين لمرفقاتهم فقط، والمدير
                // يملك الصلاحيتين معًا، فهذه الصلاحية وحدها هي
                // المعادل الدقيق لشرط الرئيسية (إدارة أو مرفقات).
                ["EmployeesSidebarButton"] = AppPermission.ViewEmployeeAttachments,
                ["PartnersSidebarButton"] = AppPermission.ManagePartners,
                ["ReportsSidebarButton"] = AppPermission.ViewReports,
                ["BackupSidebarButton"] = AppPermission.Backup,
                ["UsersSidebarButton"] = AppPermission.ManageUsers,
                ["SettingsSidebarButton"] = AppPermission.ManageSettings,
                ["AiSidebarButton"] = AppPermission.ViewFinancialRecords,
                ["AutoCadSidebarButton"] = AppPermission.Create,
            };

        /// <summary>هل للدور فتح هذه الوجهة؟ وجهة غير معروفة = لا (فشل مغلق).</summary>
        internal static bool CanAccessDestination(UserRole? role, string destination)
            => DestinationPermissions.TryGetValue(destination, out var permission)
               && PermissionService.Can(role, permission);

        /// <summary>سبب الرفض العربي الجاهز للعرض لهذه الوجهة والدور.</summary>
        internal static string DeniedReason(UserRole? role, string destination)
            => DestinationPermissions.TryGetValue(destination, out var permission)
                ? PermissionService.DeniedMessage(role, permission)
                : "هذه الوجهة غير متاحة بدورك الحالي. إن احتجتها فاطلبها من المسؤول أو المدير.";

        public SidebarControl()
        {
            InitializeComponent();
            ApplyRoleVisibility();
            // Ctrl+K للبحث الشامل مركزي الآن في KeyboardShortcutService
            // (بند 10) ويعمل من كل النوافذ، لا من حاملة الجانبية فقط.
        }

        /// <summary>
        /// إخفاء وتعطيل كل وجهة لا يملكها الدور الحالي، مع سبب
        /// الرفض العربي في تلميح الزر (يظهر رغم التعطيل بفضل
        /// ToolTipService.ShowOnDisabled في النمط). التلميح الوصفي
        /// الأصلي للوجهات المسموحة يبقى كما هو في XAML.
        /// </summary>
        private void ApplyRoleVisibility()
        {
            var role = PermissionService.CurrentRole;
            foreach (var (button, destination) in DestinationButtons())
            {
                bool allowed = CanAccessDestination(role, destination);
                button.Visibility = allowed
                    ? Visibility.Visible : Visibility.Collapsed;
                button.IsEnabled = allowed;
                if (!allowed)
                    button.ToolTip = DeniedReason(role, destination);
            }

            // عنوان قسم بلا وجهة ظاهرة واحدة يختفي مع قسمه، حتى
            // لا يرى العارض مثلًا عنوان «المالية والإدارة» فارغًا
            bool AnyVisible(params string[] destinations) =>
                destinations.Any(d => CanAccessDestination(role, d));
            ClientsSectionHeader.Visibility = AnyVisible(
                nameof(ClientsSidebarButton), nameof(ManageClientsSidebarButton),
                nameof(ClientBalancesSidebarButton), nameof(ContractsSidebarButton),
                nameof(WorkflowSidebarButton), nameof(SiteManagementSidebarButton))
                ? Visibility.Visible : Visibility.Collapsed;
            SuppliersSectionHeader.Visibility = AnyVisible(
                nameof(SuppliersSidebarButton), nameof(PurchaseInvoicesSidebarButton),
                nameof(SupplierPaymentsSidebarButton), nameof(SupplierStatementSidebarButton))
                ? Visibility.Visible : Visibility.Collapsed;
            FinanceSectionHeader.Visibility = AnyVisible(
                nameof(TreasurySidebarButton), nameof(OfficeExpensesSidebarButton),
                nameof(EmployeesSidebarButton), nameof(PartnersSidebarButton))
                ? Visibility.Visible : Visibility.Collapsed;
            SystemSectionHeader.Visibility = AnyVisible(
                nameof(ReportsSidebarButton), nameof(BackupSidebarButton),
                nameof(UsersSidebarButton), nameof(SettingsSidebarButton),
                nameof(AiSidebarButton), nameof(AutoCadSidebarButton))
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private IEnumerable<(Button Button, string Destination)> DestinationButtons()
        {
            yield return (HomeSidebarButton, nameof(HomeSidebarButton));
            yield return (DashboardSidebarButton, nameof(DashboardSidebarButton));
            yield return (NotificationsSidebarButton, nameof(NotificationsSidebarButton));
            yield return (TodoSidebarButton, nameof(TodoSidebarButton));
            yield return (GlobalSearchSidebarButton, nameof(GlobalSearchSidebarButton));
            yield return (ClientsSidebarButton, nameof(ClientsSidebarButton));
            yield return (ManageClientsSidebarButton, nameof(ManageClientsSidebarButton));
            yield return (ClientBalancesSidebarButton, nameof(ClientBalancesSidebarButton));
            yield return (ContractsSidebarButton, nameof(ContractsSidebarButton));
            yield return (WorkflowSidebarButton, nameof(WorkflowSidebarButton));
            yield return (SiteManagementSidebarButton, nameof(SiteManagementSidebarButton));
            yield return (SuppliersSidebarButton, nameof(SuppliersSidebarButton));
            yield return (PurchaseInvoicesSidebarButton, nameof(PurchaseInvoicesSidebarButton));
            yield return (SupplierPaymentsSidebarButton, nameof(SupplierPaymentsSidebarButton));
            yield return (SupplierStatementSidebarButton, nameof(SupplierStatementSidebarButton));
            yield return (TreasurySidebarButton, nameof(TreasurySidebarButton));
            yield return (OfficeExpensesSidebarButton, nameof(OfficeExpensesSidebarButton));
            yield return (EmployeesSidebarButton, nameof(EmployeesSidebarButton));
            yield return (PartnersSidebarButton, nameof(PartnersSidebarButton));
            yield return (ReportsSidebarButton, nameof(ReportsSidebarButton));
            yield return (BackupSidebarButton, nameof(BackupSidebarButton));
            yield return (UsersSidebarButton, nameof(UsersSidebarButton));
            yield return (SettingsSidebarButton, nameof(SettingsSidebarButton));
            yield return (AiSidebarButton, nameof(AiSidebarButton));
            yield return (AutoCadSidebarButton, nameof(AutoCadSidebarButton));
        }

        /// <summary>
        /// حارس ضغط موحد: يعيد فحص صلاحية الوجهة من المصفوفة عند
        /// كل ضغطة (حتى لو ظهر الزر بطريق آخر أو تبدلت الجلسة)،
        /// ويعرض سبب الرفض العربي ويوقف الفتح إن لم تُملك.
        /// </summary>
        private bool RequireDestination(string destination)
        {
            if (CanAccessDestination(PermissionService.CurrentRole, destination))
                return true;
            var message = DeniedReason(PermissionService.CurrentRole, destination);
            var owner = Window.GetWindow(this);
            if (owner != null)
                MessageBox.Show(owner, message, "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show(message, "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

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
            if (!RequireDestination(nameof(DashboardSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new DashboardPage());
        }

        private void Notifications_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(NotificationsSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new NotificationsWindow());
        }

        private void Todo_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(TodoSidebarButton))) return;
            NavigateToHostedPage("قائمة المهام", new TodoPage());
        }

        private void ManageClients_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(ManageClientsSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new ClientsPage());
        }

        private void SiteManagement_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(SiteManagementSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new SiteManagementPage());
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(SettingsSidebarButton))) return;
            NavigateToHostedPage("الإعدادات", new SettingsPage());
        }

        private void AiChat_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(AiSidebarButton))) return;
            NavigateToHostedPage("المساعد الذكي", new AIChatPage());
        }

        private void AutoCadImport_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(AutoCadSidebarButton))) return;
            NavigateToHostedPage("استيراد من AutoCAD", new AutoCADImportPage());
        }

        private void GlobalSearch_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(GlobalSearchSidebarButton))) return;
            OpenGlobalSearch();
        }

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
            if (!RequireDestination(nameof(HomeSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new HomePage());
        }

        private void Clients_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(ClientsSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new AccountsForm());
        }

        private void ClientBalances_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(ClientBalancesSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new ClientsSummaryPage());
        }

        private void Contracts_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(ContractsSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new ProfessionalContractsWindow());
        }

        private void Workflow_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(WorkflowSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new WorkflowDashboard());
        }

        private void Suppliers_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(SuppliersSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new SuppliersPage());
        }

        private void PurchaseInvoices_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(PurchaseInvoicesSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new PurchaseInvoicesPage());
        }

        private void SupplierPayments_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(SupplierPaymentsSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new SupplierPaymentsPage());
        }

        private void SupplierStatement_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(SupplierStatementSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new SupplierAccountStatementPage());
        }

        private void Treasury_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(TreasurySidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new TreasuryWindow());
        }

        private void OfficeExpenses_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(OfficeExpensesSidebarButton))) return;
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
            if (!RequireDestination(nameof(EmployeesSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new EmployeesPage());
        }

        private void Partners_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(PartnersSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new PartnersPage());
        }

        private void Reports_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(ReportsSidebarButton))) return;
            // مدخل التقارير يفتح مركز التقارير الموحّد، ومنه تُفتح
            // التقارير المتقدمة كأول مدخل داخل المركز.
            WindowStateService.Navigate(Window.GetWindow(this), new ReportsCenterWindow());
        }

        private void Backup_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(BackupSidebarButton))) return;
            WindowStateService.Navigate(Window.GetWindow(this), new BackupRestoreWindow());
        }

        private void Users_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireDestination(nameof(UsersSidebarButton))) return;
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
