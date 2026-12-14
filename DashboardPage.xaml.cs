// DashboardPage.xaml.cs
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
using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Workflow;

namespace SimpleAccountingAppNew
{
    public partial class DashboardPage : Window
    {
        private bool _exportOrPrintInProgress;

        public DashboardPage()
        {
            InitializeComponent();
            LoadBoard();
        }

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
                MessageBox.Show($"خطأ في تحميل لوحة صباح المكتب: {ex.Message}",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                ? $"{board.OpenCustodyCount} عهدة مفتوحة لدى أفراد — داخلة في رصيد الخزينة لا فوقه\n{board.OldestCustodyText}"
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

        private void RefreshButton_Click(object sender, RoutedEventArgs e) => LoadBoard();

        private void ReportsCenterButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, this))
                return;
            WindowStateService.Navigate(this, new Views.ReportsCenterWindow());
        }

        // ---------- نقر البطاقات: وجهة كل بطاقة شاشتها المختصة ----------

        private void TreasuryCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, this))
                return;
            WindowStateService.Navigate(this, new TreasuryWindow());
        }

        private void CustodyCard_Click(object sender, RoutedEventArgs e) =>
            TreasuryCard_Click(sender, e);

        private void ClientsCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, this))
                return;
            WindowStateService.Navigate(this, new ClientsSummaryPage());
        }

        private void SuppliersCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, this))
                return;
            WindowStateService.Navigate(this, new SupplierAccountStatementPage());
        }

        private void LicensesCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, this))
                return;
            WindowStateService.Navigate(this, new WorkflowDashboard());
        }

        private void ContractsCard_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewFinancialRecords, this))
                return;
            var home = new HomePage();
            WindowStateService.Navigate(this, home);
            home.NavigateToContracts();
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
            if (!PermissionService.RequireOrWarn(AppPermission.Print, this))
                return;
            _exportOrPrintInProgress = true;
            try
            {
                ReportPrintHelper.ShowPrintWindow(BuildBoardDocument(), this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء الطباعة: {ex.Message}",
                    "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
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
            if (!PermissionService.RequireOrWarn(AppPermission.Export, this))
                return;
            _exportOrPrintInProgress = true;
            try
            {
                await new ExportService().ShowSaveDialogAndExportAsync(
                    BuildBoardDocument(), ExportService.TabularFormats, owner: this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}",
                    "خطأ في التصدير", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(this, new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج", MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }
    }
}
