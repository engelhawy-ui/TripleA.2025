// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من TreasuryReportsPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    partial class TreasuryReportsPageContent
    {
        private void LoadBalanceHistory()
        {
            BalanceHistory.Clear();

            var startDate = FromDate.Date;
            var endDate = ToDate.Date;
            var transactions = _context.TreasuryTransactions
                .Where(t => t.Date.Date >= startDate && t.Date.Date <= endDate
                            && !FinancialSummaryService.NonCashMirrorTypes.Contains(t.Type))
                .OrderBy(t => t.Date)
                .ToList();

            // Group transactions by date and calculate daily balance
            var dailyBalances = new Dictionary<DateTime, decimal>();
            var currentDate = startDate;
            decimal runningBalance = CalculateTreasuryBalanceAtDate(startDate.AddDays(-1));

            while (currentDate <= endDate)
            {
                var dayTransactions = transactions.Where(t => t.Date.Date == currentDate.Date).ToList();

                foreach (var transaction in dayTransactions)
                {
                    // تطور رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)
                    runningBalance += TreasuryBalanceService.OfficialDelta(transaction);
                }

                dailyBalances[currentDate] = runningBalance;
                currentDate = currentDate.AddDays(1);
            }

            // Add to BalanceHistory collection
            foreach (var kvp in dailyBalances.OrderBy(x => x.Key))
            {
                BalanceHistory.Add(new BalanceHistoryItem
                {
                    Date = kvp.Key.ToString("yyyy-MM-dd"),
                    Balance = kvp.Value
                });
            }

            // Debug: Show balance history count
            StatusText.Text = $"📊 تم العثور على {dailyBalances.Count} يوم في تاريخ الرصيد";
        }

        // رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) حتى نهاية اليوم المحدد
        private decimal CalculateTreasuryBalanceAtDate(DateTime date)
        {
            var transactions = _context.TreasuryTransactions
                .Where(t => t.Date.Date <= date.Date
                            && !FinancialSummaryService.NonCashMirrorTypes.Contains(t.Type))
                .ToList();
            return TreasuryBalanceService.GetOfficialBalance(transactions);
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StatusText.Text = "🔄 جاري تحديث البيانات...";

                // Force refresh of all data
                LoadSummaryData();
                LoadRecentTransactions();
                LoadBalanceHistory();

                // Update last update time
                LastUpdateTime = DateTime.Now;
                StatusText.Text = "✅ تم التحديث بنجاح";

                // Show success message
                AppDialogs.Show("تم تحديث جميع البيانات بنجاح!", "تحديث", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ فشل التحديث";
                ArabicError.Show(HostWindow, "تحديث بيانات التقارير", ex);
            }
        }

        // لقطة واحدة مادية لكل حركات الخزينة بترتيبها الزمني: كل
        // أرقام المستند (افتتاحي/فترة/ختامي/إجماليات) تُشتق منها،
        // فلا تتغير البيانات بين حساب وآخر أثناء بناء التقرير.
        private List<TreasuryTransaction> LoadTreasurySnapshot() =>
            _context.TreasuryTransactions
                .AsNoTracking()
                // مرآة أتعاب الإشراف أثرها في الخزينة صفر دائمًا
                .Where(t => !FinancialSummaryService.NonCashMirrorTypes.Contains(t.Type))
                .OrderBy(t => t.Date).ThenBy(t => t.Id)
                .ToList();

        // لقطة الحركات العامة للفترة (المصروفات الرئيسية/تحليل الأداء)
        private List<Transaction> LoadTransactionsSnapshot(DateTime from, DateTime to) =>
            _context.Transactions
                .AsNoTracking()
                .Where(t => t.Date.Date >= from.Date && t.Date.Date <= to.Date)
                .OrderBy(t => t.Date).ThenBy(t => t.ID)
                .ToList();

        // مجموعتا تصنيف الصادر غير التشغيلي (شخصي/مسحوبات
        // شركاء) لبناة المستندات — التعريف في FinancialSummaryService.
        private (HashSet<int> Personal, HashSet<int> Partner) LoadNonOperatingSets() =>
            (_context.OfficeExpenses.AsNoTracking()
                .Where(e => e.ExpenseType == "شخصي")
                .Select(e => e.ID).ToHashSet(),
             _context.PartnerCurrentEntries.AsNoTracking()
                .Where(e => e.Kind == PartnerCurrentEntryKind.Withdrawal
                            && e.TreasuryTransactionId.HasValue)
                .Select(e => e.TreasuryTransactionId!.Value).ToHashSet());

        private bool ValidatePeriod(DateTime from, DateTime to)
        {
            if (from.Date <= to.Date)
                return true;
            AppDialogs.Show("تاريخ البداية بعد تاريخ النهاية — صحّح الفترة أولًا.",
                "فترة غير صالحة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        // زر «تصدير»: دفتر حركات الفترة/الحساب المطبقين عبر نواة
        // التصدير — Excel/HTML/PDF وCSV إضافي لا وحيد، باختيار
        // الصيغة من حوار الحفظ، والفلاتر في الترويسة واسم الملف.
        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            // لقطة الفلاتر المطبقة لحظة الضغط
            var from = FromDate;
            var to = ToDate;
            var account = SelectedExportAccount;
            if (!ValidatePeriod(from, to))
                return;

            try
            {
                StatusText.Text = "🔄 جاري تجهيز التصدير...";
                var document = TreasuryExportBuilder.BuildLedgerDocument(
                    LoadTreasurySnapshot(), from, to, account,
                    DateTime.Now, CompanyInfoService.CompanyName);
                var result = await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: HostWindow);
                StatusText.Text = result.Success ? "✅ تم التصدير بنجاح"
                    : result.Cancelled ? "جاهز" : "❌ فشل التصدير";
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ فشل التصدير";
                ArabicError.Show(HostWindow, "تصدير التقرير", ex, "خطأ في التصدير");
            }
        }

        // مخرج موحد للتقارير السريعة السبعة: مستند عبر النواة
        // يُصدَّر بصيغة يختارها المستخدم (Excel/HTML/PDF/CSV)
        // أو يذهب لنافذة المعاينة/الطباعة الموحدة — لا رسالة فقط.
        private async Task OfferExportOrPrintAsync(ReportDocument document, string reportName)
        {
            var choice = AppDialogs.Show(
                $"{reportName} جاهز.\n\n" +
                "نعم: تصدير بصيغة تختارها (Excel / HTML / PDF / CSV)\n" +
                "لا: معاينة وطباعة (اختيار الطابعة والنسخ والألوان، وحفظ PDF/HTML/Excel من النافذة)\n" +
                "إلغاء: لا شيء",
                reportName, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);

            if (choice == MessageBoxResult.Yes)
            {
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: HostWindow);
            }
            else if (choice == MessageBoxResult.No)
            {
                PrintDocument(document, reportName);
            }
        }

        // الطباعة من نفس المستند: نافذة معاينة/طباعة موحدة
        // (طباعة مباشرة على طابعة مختارة وحفظ PDF/HTML/Excel من
        // النافذة) — لا PDF مؤقت للطابعة الافتراضية.
        private void PrintDocument(ReportDocument document, string reportName)
        {
            try
            {
                StatusText.Text = "🖨️ معاينة وطباعة التقرير...";
                ReportPrintHelper.ShowPrintWindow(document, HostWindow);
                StatusText.Text = "جاهز";
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ فشلت الطباعة";
                ArabicError.Show(HostWindow, $"طباعة {reportName}", ex, "خطأ في الطباعة");
            }
        }

        private void WeeklyChart_Click(object sender, RoutedEventArgs e)
        {
            // Load weekly data and refresh
            FromDate = DateTime.Today.AddDays(-7);
            ToDate = DateTime.Today;
            BalanceChartTitle.Text = "📊 تطور رصيد الخزينة الرسمي خلال آخر 7 أيام";
            LoadData();
        }

        private void MonthlyChart_Click(object sender, RoutedEventArgs e)
        {
            // Load monthly data and refresh
            FromDate = DateTime.Today.AddDays(-30);
            ToDate = DateTime.Today;
            BalanceChartTitle.Text = "📊 تطور رصيد الخزينة الرسمي خلال آخر 30 يوم";
            LoadData();
        }

        private void ViewAllTransactions_Click(object sender, RoutedEventArgs e)
        {
            // Open hosted treasury-history route to show all transactions
            try
            {
                // سجل الحركات وجهة رئيسية مستضافة: طلب مسار.
                NavigateToRoute(ShellRoutes.TreasuryHistory);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح سجل الحركات", ex);
            }
        }

        private void AddTransaction_Click(object sender, RoutedEventArgs e)
        {
            // Open deposit window for adding transactions
            try
            {
                var depositWindow = new DirectDepositWindow();
                depositWindow.ShowDialog();
                // Refresh data after adding transaction
                LoadData();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح نافذة إضافة حركة", ex);
            }
        }

        // التقارير السريعة السبعة: كل زر يبني مستندًا عبر نواة
        // التصدير (ملخص + تفاصيل) من لقطة واحدة، ثم اختيار:
        // تصدير Excel/HTML/PDF/CSV أو طباعة PDF. تعريفات الأرقام
        // كما كانت في الشاشة دون تغيير (انظر TreasuryExportBuilder).

        // كشف الخزينة: دفتر الفترة/الحساب المطبقين برصيد جارٍ —
        // Excel/HTML/PDF/CSV أو معاينة/طباعة
        private async void TreasuryStatement_Click(object sender, RoutedEventArgs e)
        {
            var from = FromDate;
            var to = ToDate;
            var account = SelectedExportAccount;
            if (!ValidatePeriod(from, to))
                return;
            try
            {
                var document = TreasuryExportBuilder.BuildLedgerDocument(
                    LoadTreasurySnapshot(), from, to, account,
                    DateTime.Now, CompanyInfoService.CompanyName,
                    reportType: "كشف_الخزينة",
                    title: account == TreasuryExportBuilder.AllAccounts
                        ? "كشف حساب الخزينة"
                        : $"كشف حساب {account}");
                await OfferExportOrPrintAsync(document, "كشف الخزينة");
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إنشاء تقرير كشف الخزينة", ex);
            }
        }

        // حركة اليوم: وارد/صادر اليوم حسب النوع + الرصيد الرسمي —
        // Excel/HTML/PDF/CSV أو معاينة/طباعة
        private async void TodayMovement_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var (personal, partner) = LoadNonOperatingSets();
                var document = TreasuryExportBuilder.BuildTodayMovementDocument(
                    LoadTreasurySnapshot(), DateTime.Today,
                    DateTime.Now, CompanyInfoService.CompanyName,
                    personal, partner);
                await OfferExportOrPrintAsync(document, "حركة اليوم");
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إنشاء تقرير حركة اليوم", ex);
            }
        }

        // جرد الخزينة: الرصيد الرسمي بتفصيله والعهد لكل شخص —
        // Excel/HTML/PDF/CSV أو معاينة/طباعة
        private async void InventoryReport_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var (personal, partner) = LoadNonOperatingSets();
                var document = TreasuryExportBuilder.BuildInventoryDocument(
                    LoadTreasurySnapshot(), DateTime.Today,
                    DateTime.Now, CompanyInfoService.CompanyName,
                    personal, partner);
                await OfferExportOrPrintAsync(document, "تقرير جرد الخزينة");
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إنشاء تقرير جرد الخزينة", ex);
            }
        }

        // المصروفات الرئيسية: أكبر 10 بنود مصروف/تكلفة مشتريات —
        // Excel/HTML/PDF/CSV أو معاينة/طباعة
        private async void MajorExpenses_Click(object sender, RoutedEventArgs e)
        {
            var from = FromDate;
            var to = ToDate;
            if (!ValidatePeriod(from, to))
                return;
            try
            {
                var document = TreasuryExportBuilder.BuildMajorExpensesDocument(
                    LoadTransactionsSnapshot(from, to), from, to,
                    DateTime.Now, CompanyInfoService.CompanyName);
                await OfferExportOrPrintAsync(document, "المصروفات الرئيسية");
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إنشاء تقرير المصروفات الرئيسية", ex);
            }
        }

        // تقرير الدخل: دخل الفترة حسب النوع مجمعًا بالوصف —
        // Excel/HTML/PDF/CSV أو معاينة/طباعة
        private async void IncomeReport_Click(object sender, RoutedEventArgs e)
        {
            var from = FromDate;
            var to = ToDate;
            if (!ValidatePeriod(from, to))
                return;
            try
            {
                var document = TreasuryExportBuilder.BuildIncomeDocument(
                    LoadTreasurySnapshot(), from, to,
                    DateTime.Now, CompanyInfoService.CompanyName);
                await OfferExportOrPrintAsync(document, "تقرير الدخل");
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إنشاء تقرير الدخل", ex);
            }
        }

        // تقرير المصروفات: مصروفات الفترة حسب النوع مجمعة بالوصف —
        // Excel/HTML/PDF/CSV أو معاينة/طباعة
        private async void ExpenseReport_Click(object sender, RoutedEventArgs e)
        {
            var from = FromDate;
            var to = ToDate;
            if (!ValidatePeriod(from, to))
                return;
            try
            {
                var (personal, partner) = LoadNonOperatingSets();
                var document = TreasuryExportBuilder.BuildExpenseDocument(
                    LoadTreasurySnapshot(), from, to,
                    DateTime.Now, CompanyInfoService.CompanyName,
                    personal, partner);
                await OfferExportOrPrintAsync(document, "تقرير المصروفات");
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إنشاء تقرير المصروفات", ex);
            }
        }

        // تحليل الأداء: وارد مقابل مصروفات الفترة ونسبتهما —
        // Excel/HTML/PDF/CSV أو معاينة/طباعة (كان رسالة فقط بلا إخراج)
        private async void PerformanceAnalysis_Click(object sender, RoutedEventArgs e)
        {
            var from = FromDate;
            var to = ToDate;
            if (!ValidatePeriod(from, to))
                return;
            try
            {
                var document = TreasuryExportBuilder.BuildPerformanceDocument(
                    LoadTransactionsSnapshot(from, to), from, to,
                    DateTime.Now, CompanyInfoService.CompanyName);
                await OfferExportOrPrintAsync(document, "تحليل الأداء");
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إنشاء تقرير تحليل الأداء", ex);
            }
        }

        private void CustomReport_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                NavigateToRoute(ShellRoutes.CustomReport);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح التقرير المخصص", ex);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
