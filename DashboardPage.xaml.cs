// DashboardPage.xaml.cs
// [W2 — Shell conversion] المحتوى المستضاف DashboardPageContent
// على قاعدة W6 (ReportsAdminContentBase): الغلاف الكلاسيكي
// DashboardPage نافذة رفيعة (DashboardPage.Wrapper.cs) بنفس
// المنشئ والعنوان والحجم، وداخل Shell يُخفى الكروم المكرر
// (الشريط الجانبي وزرا الرئيسية/الخروج) وتتحول الانتقالات
// الداخلية لطلبات مسار RouteRequested بلا بناء نافذة كلاسيكية.
// العقد الكامل للمدير العام: docs/shell-dashboard-contract.md.
//
// [بند 14] لوحة صباح المكتب: بطاقات حالة حقيقية (خزينة رسمية
// بتفصيلها، مستحقات عملاء، مستحق موردين، عهد مفتوحة، تراخيص
// متوقفة، عقود تنتهي) + التنبيهات الحية، من MorningBoardService
// بالتعريفات الموحدة — نفس أرقام بطاقات الرئيسية.
//
// حُذف من هذه الشاشة تكرار التحليل المطابق للتقارير المتقدمة
// (دخل/مصروفات/صافي/شهري/فئات/أعلى عملاء/أحدث معاملات ومنتقي
// الفترة ومقارنتها)؛ مدخله الواضح زر «التقارير المتقدمة والتحليل
// ← مركز التقارير». التصدير والطباعة باقيان لكنهما يعكسان
// البطاقات والتنبيهات الحالية (MorningBoardReportBuilder) من
// لقطة لحظة الضغط نفسها المعروضة على الشاشة.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew
{
    public partial class DashboardPageContent : ReportsAdminContentBase
    {
        private bool _exportOrPrintInProgress;

        public DashboardPageContent()
        {
            InitializeComponent();
            // كروم مكرر داخل Shell: شريطه وترويسته يغنيان عن
            // الشريط الجانبي وزرّي الرئيسية/الخروج؛ كلاسيكيًا
            // يظهر الكل كما كان حرفيًا.
            RegisterShellChrome(Sidebar, HomeButton, ExitButton);
            SetUnsavedChangesTitle("لوحة صباح المكتب");
            // بوابة فتح مطابقة لصلاحية وجهة dashboard في سجل
            // Shell المركزي (ViewReports) ولإخفاء الزرين القائم
            // في الرئيسية/الشريط: مستضافًا تُستبدل اللوحة برسالة
            // الرفض العربية ولا يُغلق Shell، وكلاسيكيًا تحذير
            // وإغلاق الغلاف. تُفحص عند كل Loaded فيُحترم تغير
            // الدور عند إعادة الاستضافة، ولا تُقرأ أرقام اللوحة
            // أصلًا لمن لا صلاحية له.
            GuardWindowPermissionOnLoad(AppPermission.ViewReports);
            if (CanOpenDashboard(PermissionService.CurrentRole))
                LoadBoard();
        }

        /// <summary>صلاحية فتح اللوحة: ViewReports كما في السجل.</summary>
        internal static bool CanOpenDashboard(UserRole? role) =>
            PermissionService.Can(role, AppPermission.ViewReports);

        /// <summary>
        /// تحديث عند تفعيل الوجهة داخل Shell: إعادة قراءة
        /// البطاقات والتنبيهات الآن (نفس LoadBoard وزر التحديث)،
        /// بلا أي اتساخ يُدهس — اللوحة للقراءة فقط.
        /// </summary>
        public override void RefreshOnActivate()
        {
            if (CanOpenDashboard(PermissionService.CurrentRole))
                LoadBoard();
        }

        /// <summary>
        /// اللوحة للقراءة فقط: لا إدخال ولا حفظ، فلا تغييرات
        /// غير محفوظة أبدًا وحارس المغادرة لا يسأل عنها.
        /// </summary>
        public override bool HasUnsavedChanges => false;

        /// <summary>
        /// تنظيف الإزالة النهائية (مرة واحدة عبر Cleanup القاعدة،
        /// ولا شيء عند Unloaded): لا اشتراكات ولا سياق مشترك
        /// يُصرَّف هنا — سياق كل لقطة يُفتح ويُغلق داخل
        /// CaptureAndApply — فيكفي تصفير علم الطباعة/التصدير.
        /// </summary>
        public override void OnHostClosing() =>
            _exportOrPrintInProgress = false;

        /// <summary>قراءة لقطة اللوحة الآن وعرضها — مصدر الشاشة والتصدير واحد.</summary>
        private MorningBoardSnapshot CaptureAndApply()
        {
            using var context = new AppDbContext();
            var board = MorningBoardService.Load(context, DateTime.Today);
            ApplyBoard(board);
            return board;
        }

        private void LoadBoard()
        {
            try
            {
                CaptureAndApply();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحميل لوحة صباح المكتب", ex);
            }
        }

        private void ApplyBoard(MorningBoardSnapshot board)
        {
            var t = board.Treasury;
            string Money(decimal v) => $"{v:N2} ج.م";

            BoardDateText.Text =
                $"حالة اليوم {board.Date:yyyy-MM-dd} — أرصدة قائمة لحظة الفتح، والنقر على بطاقة ينقل لشاشتها";
            TreasuryTotalText.Text = Money(t.Total);
            TreasuryDetailText.Text =
                $"كاش {Money(t.Cash)} • حساب بنكي {Money(t.Bank)} • محفظة {Money(t.Wallet)} • عهد {Money(t.Custody)}";
            ClientsTotalText.Text = Money(board.ClientReceivablesTotal);
            ClientsDetailText.Text = board.ClientReceivablesCount > 0
                ? $"{board.ClientReceivablesCount} عميل برصيد سالب بتعريف ملخص الأرصدة (يشمل أتعاب الإشراف المستحقة)"
                : "لا مستحقات على العملاء";
            SuppliersTotalText.Text = Money(board.SupplierDueTotal);
            SuppliersDetailText.Text = board.SupplierDueCount > 0
                ? $"{board.SupplierDueCount} مورد له رصيد مستحق (فواتير المكتب ناقص دفعاته)\n{board.DebtAgingText}"
                : "لا مستحق للموردين";
            CustodyTotalText.Text = Money(t.Custody);
            CustodyDetailText.Text = board.OpenCustodyCount > 0
                ? $"{board.CustodyCountText}\n{board.OldestCustodyText}"
                : "لا عهد مفتوحة";
            LicensesTotalText.Text = board.StalledLicensesCount.ToString();
            LicensesDetailText.Text = board.StalledLicensesCount > 0
                ? $"منها {board.UrgentStalledLicensesCount} عاجلة — بحدود التنبيهات الذكية"
                : "لا تراخيص واقفة";
            ContractsTotalText.Text = board.ExpiringContractsCount.ToString();
            ContractsDetailText.Text = board.ExpiringContractsCount > 0
                ? $"منتهية حديثًا {board.ExpiredContractsCount} • تنتهي خلال 30 يومًا {board.UpcomingContractsCount}"
                : "لا عقود تنتهي قريبًا";

            AlertsItemsControl.ItemsSource = board.Alerts;
            NoAlertsText.Visibility = board.Alerts.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// فتح العنصر المرتبط بالتنبيه الحي من اللوحة نفسها،
        /// بنفس وجهات وصلاحيات صفحة الإشعارات (بند 17): تفاصيل
        /// المشروع/المعاملة حوار فوق اللوحة ثم تحديثها، وباقي
        /// الوجهات صفحات تحل محل اللوحة.
        /// </summary>
        private void OpenAlertButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: SmartAlert alert } || alert.Target == null)
                return;
            var target = alert.Target;
            bool allowed = target.Kind == NotificationTargetKind.Employee
                ? PermissionService.CanCurrentUser(AppPermission.ManageEmployees)
                  || PermissionService.CanCurrentUser(AppPermission.ViewEmployeeAttachments)
                : PermissionService.CanCurrentUser(target.RequiredPermission);
            if (!allowed)
            {
                PermissionService.RequireOrWarn(
                    target.Kind == NotificationTargetKind.Employee
                        ? AppPermission.ManageEmployees
                        : target.RequiredPermission, HostWindow);
                return;
            }
            try
            {
                // مستضافًا مع مشترك RouteRequested: وجهة Shell
                // بمعاملاتها (تفاصيل مشروع/معاملة وجهتان مسجلتان
                // لا حواران فوق Shell) ولا تُبنى نافذة كلاسيكية.
                // بلا مشترك يبقى السلوك الكلاسيكي حرفيًا أدناه.
                if (RaiseRouteRequested(RouteRequestForAlert(target)))
                    return;
                switch (target.Kind)
                {
                    case NotificationTargetKind.SiteProject when target.Id.HasValue:
                        new SiteProjectDetailsWindow(target.Id.Value) { Owner = HostWindow }.ShowDialog();
                        LoadBoard();
                        return;
                    case NotificationTargetKind.LicenseWorkflow when target.Id.HasValue:
                        new WorkflowDetailsWindow(target.Id.Value) { Owner = HostWindow }.ShowDialog();
                        LoadBoard();
                        return;
                }
                Window destination = target.Kind switch
                {
                    NotificationTargetKind.Client => new AccountsForm(target.Id),
                    NotificationTargetKind.LicenseContract =>
                        new ProfessionalContractsWindow(target.Id, GlobalSearchContractSource.License),
                    NotificationTargetKind.SupervisionContract =>
                        new ProfessionalContractsWindow(target.Id, GlobalSearchContractSource.Supervision),
                    NotificationTargetKind.LegacyContract => new ProfessionalContractsWindow(),
                    NotificationTargetKind.Employee => new EmployeesPage(target.Id),
                    NotificationTargetKind.Supplier => new SuppliersPage(target.Id),
                    NotificationTargetKind.Treasury => new TreasuryWindow(),
                    NotificationTargetKind.WorkflowDashboard => new WorkflowDashboard(),
                    NotificationTargetKind.OwnersAssociation =>
                        Views.OwnersUnion.OwnersUnionContent
                            .CreateWindow(target.Id),
                    _ => new HomePage()
                };
                NavigateToWindow(destination);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح العنصر المرتبط بالتنبيه", ex);
            }
        }

        /// <summary>
        /// ترجمة وجهة تنبيه حي إلى مسار Shell ومعاملاته، بنفس
        /// وجهات الفتح الكلاسيكي أدناه: حسابات العميل بمعرفه،
        /// العقد بمعرفه ومصدره، الموظف/المورد بمعرفه، تفاصيل
        /// المشروع/المعاملة بوجهتيهما المسجلتين. مفاتيح
        /// المعاملات من ShellParameterKeys حصرًا.
        /// </summary>
        internal static HomeRouteRequest RouteRequestForAlert(
            NotificationTarget target)
        {
            string? id = target.Id?.ToString(CultureInfo.InvariantCulture);
            Dictionary<string, string>? Param(string name) =>
                id == null
                    ? null
                    : new Dictionary<string, string> { [name] = id };
            Dictionary<string, string>? ContractParam(string source) =>
                id == null
                    ? null
                    : new Dictionary<string, string>
                    {
                        [ShellParameterKeys.ContractId] = id,
                        [ShellParameterKeys.ContractSource] = source
                    };
            return target.Kind switch
            {
                NotificationTargetKind.Client => new(
                    ShellRoutes.ClientAccounts,
                    Param(ShellParameterKeys.ClientId)),
                NotificationTargetKind.LicenseContract => new(
                    ShellRoutes.Contracts, ContractParam("License")),
                NotificationTargetKind.SupervisionContract => new(
                    ShellRoutes.Contracts, ContractParam("Supervision")),
                NotificationTargetKind.LegacyContract => new(
                    ShellRoutes.Contracts),
                NotificationTargetKind.Employee => new(
                    ShellRoutes.Employees,
                    Param(ShellParameterKeys.EmployeeId)),
                NotificationTargetKind.Supplier => new(
                    ShellRoutes.Suppliers,
                    Param(ShellParameterKeys.SupplierId)),
                NotificationTargetKind.SiteProject => new(
                    ShellRoutes.SiteProject,
                    Param(ShellParameterKeys.ProjectId)),
                NotificationTargetKind.LicenseWorkflow => new(
                    ShellRoutes.WorkflowDetails,
                    Param(ShellParameterKeys.WorkflowId)),
                NotificationTargetKind.Treasury => new(
                    ShellRoutes.Treasury),
                NotificationTargetKind.WorkflowDashboard => new(
                    ShellRoutes.Workflow),
                NotificationTargetKind.OwnersAssociation => new(
                    ShellRoutes.OwnersUnion,
                    Param(ShellParameterKeys.AssociationId)),
                _ => new(ShellRoutes.Home)
            };
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e) => LoadBoard();

        private void ReportsCenterButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, HostWindow))
                return;
            NavigateToRoute(ShellRoutes.ReportsCenter, null,
                () => new Views.ReportsCenterWindow());
        }

        // ---------- نقر البطاقات: وجهة كل بطاقة شاشتها المختصة ----------

        private void TreasuryCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, HostWindow))
                return;
            NavigateToRoute(ShellRoutes.Treasury, null,
                () => new TreasuryWindow());
        }

        private void CustodyCard_Click(object sender, RoutedEventArgs e) =>
            TreasuryCard_Click(sender, e);

        private void ClientsCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, HostWindow))
                return;
            NavigateToRoute(ShellRoutes.ClientBalances, null,
                () => new ClientsSummaryPage());
        }

        private void SuppliersCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, HostWindow))
                return;
            NavigateToRoute(ShellRoutes.SupplierStatement, null,
                () => new SupplierAccountStatementPage());
        }

        private void LicensesCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, HostWindow))
                return;
            NavigateToRoute(ShellRoutes.Workflow, null,
                () => new WorkflowDashboard());
        }

        private void ContractsCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, HostWindow))
                return;
            // مستضافًا: وجهة العقود المسجلة نفسها. كلاسيكيًا كما
            // كان حرفيًا: الرئيسية ثم قسم العقود فيها.
            NavigateToRouteOrClassicAction(ShellRoutes.Contracts, null,
                () =>
                {
                    var home = new HomePage();
                    WindowStateService.Navigate(HostWindow, home);
                    home.NavigateToContracts();
                });
        }

        // ---------- طباعة/تصدير البطاقات من لقطة لحظة الضغط ----------

        private ReportDocument BuildBoardDocument()
        {
            var board = CaptureAndApply();
            return MorningBoardReportBuilder.Build(
                board,
                officeName: CompanyInfoService.CompanyName,
                logoPath: CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                issuedAt: DateTime.Now);
        }

        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            if (!PermissionService.RequireOrWarn(AppPermission.Print, HostWindow))
                return;
            _exportOrPrintInProgress = true;
            try
            {
                ReportPrintHelper.ShowPrintWindow(BuildBoardDocument(), HostWindow);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "طباعة اللوحة", ex, "خطأ في الطباعة");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            if (!PermissionService.RequireOrWarn(AppPermission.Export, HostWindow))
                return;
            _exportOrPrintInProgress = true;
            try
            {
                await new ExportService().ShowSaveDialogAndExportAsync(
                    BuildBoardDocument(), ExportService.TabularFormats, owner: HostWindow);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تصدير اللوحة", ex, "خطأ في التصدير");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home, null, () => new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                Application.Current.Shutdown();
            }
        }
    }
}
