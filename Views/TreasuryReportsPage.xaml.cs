using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Views
{
    public partial class TreasuryReportsPage : Window, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoReportsCenter(this);

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoHome(this);

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        private readonly AppDbContext _context;
        private DateTime _fromDate;
        private DateTime _toDate;
        private decimal _currentBalance;
        private decimal _cashBalance;
        private decimal _bankBalance;
        private decimal _walletBalance;
        private decimal _custodyBalance;
        private decimal _todayIncome;
        private decimal _todayExpense;
        private decimal _todayNonOperatingOutflow;
        private decimal _netToday;
        private int _todayIncomeCount;
        private int _todayExpenseCount;
        private double _balanceChange;
        private ObservableCollection<TreasuryReportTransaction> _recentTransactions;
        private ObservableCollection<BalanceHistoryItem> _balanceHistory;
        private DateTime _lastUpdateTime;

        public static string CurrentDate => DateTime.Now.ToString("dddd، dd MMMM yyyy", new System.Globalization.CultureInfo("ar-EG"));

        public DateTime FromDate
        {
            get => _fromDate;
            set
            {
                _fromDate = value;
                OnPropertyChanged(nameof(FromDate));
            }
        }

        public DateTime ToDate
        {
            get => _toDate;
            set
            {
                _toDate = value;
                OnPropertyChanged(nameof(ToDate));
            }
        }

        public decimal CurrentBalance
        {
            get => _currentBalance;
            set
            {
                _currentBalance = value;
                OnPropertyChanged(nameof(CurrentBalance));
            }
        }

        // تفصيل رصيد الخزينة الرسمي: كاش+بنك+محفظة+عهد
        public decimal CashBalance
        {
            get => _cashBalance;
            set
            {
                _cashBalance = value;
                OnPropertyChanged(nameof(CashBalance));
            }
        }

        public decimal BankBalance
        {
            get => _bankBalance;
            set
            {
                _bankBalance = value;
                OnPropertyChanged(nameof(BankBalance));
            }
        }

        public decimal WalletBalance
        {
            get => _walletBalance;
            set
            {
                _walletBalance = value;
                OnPropertyChanged(nameof(WalletBalance));
            }
        }

        // عهد لدى الأفراد — مكوّن من رصيد الخزينة الرسمي، سطر تفصيل
        public decimal CustodyBalance
        {
            get => _custodyBalance;
            set
            {
                _custodyBalance = value;
                OnPropertyChanged(nameof(CustodyBalance));
            }
        }

        public decimal TodayIncome
        {
            get => _todayIncome;
            set
            {
                _todayIncome = value;
                OnPropertyChanged(nameof(TodayIncome));
            }
        }

        public decimal TodayExpense
        {
            get => _todayExpense;
            set
            {
                _todayExpense = value;
                OnPropertyChanged(nameof(TodayExpense));
            }
        }

        /// <summary>صادر اليوم غير التشغيلي (شخصي + مسحوبات شركاء) — خارج مصروفات التشغيل.</summary>
        public decimal TodayNonOperatingOutflow
        {
            get => _todayNonOperatingOutflow;
            set
            {
                _todayNonOperatingOutflow = value;
                OnPropertyChanged(nameof(TodayNonOperatingOutflow));
            }
        }

        public decimal NetToday
        {
            get => _netToday;
            set
            {
                _netToday = value;
                OnPropertyChanged(nameof(NetToday));
            }
        }

        public int TodayIncomeCount
        {
            get => _todayIncomeCount;
            set
            {
                _todayIncomeCount = value;
                OnPropertyChanged(nameof(TodayIncomeCount));
            }
        }

        public int TodayExpenseCount
        {
            get => _todayExpenseCount;
            set
            {
                _todayExpenseCount = value;
                OnPropertyChanged(nameof(TodayExpenseCount));
            }
        }

        public double BalanceChange
        {
            get => _balanceChange;
            set
            {
                _balanceChange = value;
                OnPropertyChanged(nameof(BalanceChange));
            }
        }

        public ObservableCollection<TreasuryReportTransaction> RecentTransactions
        {
            get => _recentTransactions;
            set
            {
                _recentTransactions = value;
                OnPropertyChanged(nameof(RecentTransactions));
            }
        }

        public ObservableCollection<BalanceHistoryItem> BalanceHistory
        {
            get => _balanceHistory;
            set
            {
                _balanceHistory = value;
                OnPropertyChanged(nameof(BalanceHistory));
            }
        }

        public DateTime LastUpdateTime
        {
            get => _lastUpdateTime;
            set
            {
                _lastUpdateTime = value;
                OnPropertyChanged(nameof(LastUpdateTime));
            }
        }

        // فلتر حساب التصدير/الكشف: «الكل» = رصيد الخزينة الرسمي،
        // وحساب بعينه = دفتر ذلك الحساب برصيده وحده (انظر الباني).
        public List<string> ExportAccounts { get; } = new()
        {
            TreasuryExportBuilder.AllAccounts,
            TreasuryBalanceService.CashAccount,
            TreasuryBalanceService.BankAccount,
            TreasuryBalanceService.WalletAccount,
            TreasuryBalanceService.CustodyMarker
        };

        private string _selectedExportAccount = TreasuryExportBuilder.AllAccounts;
        public string SelectedExportAccount
        {
            get => _selectedExportAccount;
            set
            {
                _selectedExportAccount = value;
                OnPropertyChanged(nameof(SelectedExportAccount));
            }
        }

        private bool _isLoading = false;

        public TreasuryReportsPage()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();

            // Initialize date range
            ToDate = DateTime.Today;
            FromDate = DateTime.Today.AddDays(-30);

            // Initialize collections
            _recentTransactions = new ObservableCollection<TreasuryReportTransaction>();
            _balanceHistory = new ObservableCollection<BalanceHistoryItem>();

            // Set DataContext
            this.DataContext = this;

            // Load initial data
            LoadData();

            // Subscribe to window closing event
            this.Closing += TreasuryReportsPage_Closing;
        }

        private void TreasuryReportsPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Dispose the shared context when window closes
            DbContextManager.DisposeSharedContext();
        }

        private void LoadData()
        {
            if (_isLoading) return; // Prevent multiple loads

            try
            {
                _isLoading = true;
                StatusText.Text = "🔄 جاري التحميل...";

                // Load summary data
                LoadSummaryData();

                // Load recent transactions
                LoadRecentTransactions();

                // Load balance history
                LoadBalanceHistory();

                // Update last update time
                LastUpdateTime = DateTime.Now;
                StatusText.Text = "✅ تم التحميل بنجاح";
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ حدث خطأ";

                // Log the full exception details for debugging
                var errorMessage = $"خطأ في تحميل البيانات: {ex.Message}\n\n" +
                                 $"نوع الاستثناء: {ex.GetType().Name}\n" +
                                 $"المصدر: {ex.Source}\n" +
                                 $"الـ Stack Trace: {ex.StackTrace}";

                // Show detailed error only in debug mode or for critical errors
                #if DEBUG
                MessageBox.Show(errorMessage, "خطأ في تحميل البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                #else
                // In production, show a simpler message
                MessageBox.Show($"حدث خطأ أثناء تحميل بيانات التقارير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                #endif
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void LoadSummaryData()
        {
            // FinancialSummaryService (بند 6): CurrentBalance is the
            // OFFICIAL per-account balance (كاش+بنك+محفظة+عهد); today
            // income/expense are TreasuryByType period analysis (labeled as such).
            // مرآة أتعاب الإشراف ليست حركة خزينة ولا تُعدّ هنا
            StatusText.Text = $"📊 تم العثور على {_context.TreasuryTransactions.Count(t => !FinancialSummaryService.NonCashMirrorTypes.Contains(t.Type))} معاملة";

            var summary = FinancialSummaryService.GetTreasuryBasedSummary(_context);

            // رصيد الخزينة الرسمي: كاش+بنك+محفظة+عهد، والعهد سطر تفصيل
            CurrentBalance = summary.CurrentBalance;
            CashBalance = summary.BalanceBreakdown.Cash;
            BankBalance = summary.BalanceBreakdown.Bank;
            WalletBalance = summary.BalanceBreakdown.Wallet;
            CustodyBalance = summary.CustodyBalance;

            TodayIncome = summary.TodayIncome;
            TodayExpense = summary.TodayExpense;
            TodayNonOperatingOutflow = summary.TodayNonOperatingOutflow;
            NetToday = summary.NetToday;

            TodayIncomeCount = summary.TodayIncomeCount;
            TodayExpenseCount = summary.TodayExpenseCount;

            // نسبة تغير الرصيد الرسمي اليوم مقارنة برصيد أمس الرسمي
            var yesterdayBalance = CurrentBalance - summary.TodayOfficialDelta;
            if (yesterdayBalance > 0)
                BalanceChange = (double)(summary.TodayOfficialDelta / yesterdayBalance) * 100;
            else
                BalanceChange = 0;
        }

        private void LoadRecentTransactions()
        {
            var rawTransactions = _context.TreasuryTransactions
                .Where(t => !FinancialSummaryService.NonCashMirrorTypes.Contains(t.Type))
                .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
                .Take(20)
                .ToList();

            // الوارد/الصادر هنا هو دخول/خروج المال من حسابات الخزينة
            // الرسمية، والرصيد هو رصيد الخزينة الرسمي بعد الحركة، حتى
            // يطابق كل صف الحساب: الرصيد = السابق + وارد − صادر.
            var transactions = rawTransactions.Select(t =>
            {
                decimal delta = TreasuryBalanceService.OfficialDelta(t);
                return new TreasuryReportTransaction
                {
                    Date = t.Date,
                    Description = t.Description ?? "غير محدد",
                    Category = GetTreasuryCategoryName(t),
                    Income = delta > 0 ? delta : 0,
                    Expense = delta < 0 ? -delta : 0,
                    Balance = 0
                };
            }).ToList();

            // القائمة من الأحدث للأقدم: نبدأ من الرصيد الرسمي الحالي ونرجع للخلف
            decimal runningBalance = CalculateTreasuryBalanceAtDate(DateTime.MaxValue);
            foreach (var transaction in transactions)
            {
                transaction.Balance = runningBalance;
                runningBalance = runningBalance - transaction.Income + transaction.Expense;
            }

            RecentTransactions.Clear();
            foreach (var transaction in transactions)
            {
                RecentTransactions.Add(transaction);
            }

            // Debug: Show recent transactions count
            StatusText.Text = $"📊 تم العثور على {transactions.Count} معاملة حديثة";
        }

        private string GetTreasuryCategoryName(TreasuryTransaction transaction)
        {
            if (FinancialSummaryService.IsSupervisionFeeMirrorType(transaction.Type))
                return "أتعاب إشراف مستحقة (مرآة — ليست حركة خزينة)";
            if (FinancialSummaryService.IsIncomeType(transaction.Type))
                return "إيداع";
            else if (FinancialSummaryService.IsExpenseType(
                         transaction.Type, FinancialBasis.TreasuryByType))
                return "سحب";
            else
                return "تحويل";
        }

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
                MessageBox.Show("تم تحديث جميع البيانات بنجاح!", "تحديث", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ فشل التحديث";
                MessageBox.Show($"حدث خطأ أثناء التحديث: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
            MessageBox.Show("تاريخ البداية بعد تاريخ النهاية — صحّح الفترة أولًا.",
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
                    document, ExportService.TabularFormats, owner: this);
                StatusText.Text = result.Success ? "✅ تم التصدير بنجاح"
                    : result.Cancelled ? "جاهز" : "❌ فشل التصدير";
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ فشل التصدير";
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ في التصدير",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // مخرج موحد للتقارير السريعة السبعة: مستند عبر النواة
        // يُصدَّر بصيغة يختارها المستخدم (Excel/HTML/PDF/CSV)
        // أو يذهب لنافذة المعاينة/الطباعة الموحدة — لا رسالة فقط.
        private async Task OfferExportOrPrintAsync(ReportDocument document, string reportName)
        {
            var choice = MessageBox.Show(
                $"{reportName} جاهز.\n\n" +
                "نعم: تصدير بصيغة تختارها (Excel / HTML / PDF / CSV)\n" +
                "لا: معاينة وطباعة (اختيار الطابعة والنسخ والألوان، وحفظ PDF/HTML/Excel من النافذة)\n" +
                "إلغاء: لا شيء",
                reportName, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);

            if (choice == MessageBoxResult.Yes)
            {
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: this);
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
                ReportPrintHelper.ShowPrintWindow(document, this);
                StatusText.Text = "جاهز";
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ فشلت الطباعة";
                MessageBox.Show($"حدث خطأ أثناء طباعة {reportName}: {ex.Message}",
                    "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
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
            // Open TreasuryHistoryWindow to show all transactions
            try
            {
                var historyWindow = new TreasuryHistoryWindow();
                historyWindow.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في فتح سجل الحركات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في فتح نافذة إضافة حركة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في إنشاء تقرير الجرد: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CustomReport_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var customReportWindow = new CustomReportWindow();
                customReportWindow.Owner = this;
                customReportWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في فتح نافذة التقرير المخصص: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

    }

    /// <summary>
    /// باني مستندات تقارير الخزينة عبر نواة التصدير الموحدة
    /// (Services/Export): كل دالة تأخذ لقطة واحدة مادية من الحركات
    /// وتبني ReportDocument واحدًا يغذي Excel/HTML/PDF/CSV والطباعة،
    /// فلا تختلف الأرقام بين صيغة وأخرى ولا بين الملخص والتفاصيل.
    /// تعريفات الأرقام هي تعريفات الشاشة الحالية دون تغيير:
    /// رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) من
    /// TreasuryBalanceService، وتحليل الفترة حسب نوع الحركة حيث
    /// كان كذلك. التحويل الداخلي بين حسابين رسميين يظهر بمبلغه
    /// وحسابَي من/إلى موسومًا «تحويل داخلي» ولا يظهر 0/0.
    /// </summary>
    public static class TreasuryExportBuilder
    {
        public const string AllAccounts = "الكل";
        public const string InternalTransferTag = "تحويل داخلي";

        // أسماء عربية لأنواع الحركات (العرض والفلترة والتصدير)
        private static readonly Dictionary<TransactionType, string> TypeNames = new()
        {
            [TransactionType.Income] = "وارد",
            [TransactionType.Expense] = "مصروف",
            [TransactionType.CostOfPurchase] = "تكلفة مشتريات",
            [TransactionType.TreasuryTransfer] = "تحويل خزينة",
            [TransactionType.PettyCash] = "صندوق عهدة",
            [TransactionType.Deposit] = "إيداع",
            [TransactionType.Withdrawal] = "سحب",
            [TransactionType.Transfer] = "تحويل",
            [TransactionType.IssueCommitment] = "إصدار عهدة",
            [TransactionType.PaySupplier] = "دفع مورد",
            [TransactionType.CustomerPayment] = "دفعة عميل",
            [TransactionType.Other] = "أخرى",
            [TransactionType.OfficeExpense] = "مصروفات مكتب",
            [TransactionType.SupervisionFeeAccrual] =
                "أتعاب إشراف مستحقة (مرآة — ليست حركة خزينة)",
        };

        public static string TypeDisplayName(TransactionType type) =>
            TypeNames.TryGetValue(type, out var name) ? name : type.ToString();

        // التعريف الموحّد من FinancialSummaryService (بند 6): دخل
        // واحد لكل التقارير، ومصروفات أساس الخزينة حسب النوع
        // TreasuryByType — لتحليل إيرادات/مصروفات الفترة فقط؛
        // رصيد الخزينة الرسمي تعريفه حسابي لا نوعي.
        public static bool IsIncomeType(TransactionType type) =>
            FinancialSummaryService.IsIncomeType(type);

        public static bool IsExpenseType(TransactionType type) =>
            FinancialSummaryService.IsExpenseType(type, FinancialBasis.TreasuryByType);

        /// <summary>
        /// صادر غير تشغيلي (شخصي/مسحوبات شركاء) — خارج مصروفات
        /// التشغيل في هذه المستندات، ويبقى صادرًا نقديًا في
        /// الدفتر والرصيد الرسمي. بلا مجموعتي تصنيف تُعرَّف
        /// مسحوبات الشركاء ببادئة حسابها وحدها.
        /// </summary>
        public static bool IsNonOperatingOutflow(
            TreasuryTransaction transaction,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null) =>
            FinancialSummaryService.IsNonOperatingTreasuryOutflow(
                transaction, personalExpenseIds,
                partnerTreasuryTransactionIds);

        /// <summary>تحويل بين حسابين من حسابات الخزينة الرسمية: لا يغيّر الرصيد الرسمي.</summary>
        public static bool IsInternalTransfer(TreasuryTransaction transaction) =>
            TreasuryBalanceService.IsOfficialAccount(transaction.FromAccount) &&
            TreasuryBalanceService.IsOfficialAccount(transaction.ToAccount);

        /// <summary>
        /// مطابقة حساب لفلتر الحساب: «الكل» يطابق أي حساب، و«عهدة»
        /// تطابق كل حسابات العهد («عهدة» أو «عهدة &lt;اسم&gt;»)،
        /// وغيرهما مطابقة اسم كاملة.
        /// </summary>
        public static bool AccountMatches(string? account, string? accountFilter)
        {
            if (string.IsNullOrWhiteSpace(accountFilter) || accountFilter == AllAccounts)
                return true;
            if (accountFilter == TreasuryBalanceService.CustodyMarker)
                return TreasuryBalanceService.IsCustodyAccount(account);
            return string.Equals(account, accountFilter, StringComparison.Ordinal);
        }

        private static bool TouchesAccount(TreasuryTransaction transaction, string accountFilter) =>
            AccountMatches(transaction.FromAccount, accountFilter) ||
            AccountMatches(transaction.ToAccount, accountFilter);

        /// <summary>نص خلية النوع: النوع الأصلي مع وسم التحويل الداخلي عند انطباقه.</summary>
        public static string TypeCellText(TreasuryTransaction transaction)
        {
            var name = TypeDisplayName(transaction.Type);
            if (FinancialSummaryService.IsSupervisionFeeMirrorType(transaction.Type))
                return name;
            if (IsInternalTransfer(transaction))
                return $"{name} — {InternalTransferTag}";
            if (!TreasuryBalanceService.IsOfficialAccount(transaction.FromAccount) &&
                !TreasuryBalanceService.IsOfficialAccount(transaction.ToAccount))
                return $"{name} — خارج حسابات الخزينة";
            return name;
        }

        private static string DateText(DateTime date) =>
            date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        private static string PeriodText(DateTime from, DateTime to) =>
            $"{DateText(from)} إلى {DateText(to)}";

        private static ReportHeader MakeHeader(string reportType, string title, string entityName,
            string periodText, IEnumerable<string> appliedFilters, DateTime issuedAt, string? officeName) =>
            new()
            {
                OfficeName = officeName ?? string.Empty,
                ReportType = reportType,
                Title = title,
                EntityName = entityName,
                PeriodText = periodText,
                AppliedFilters = appliedFilters.ToList(),
                IssuedAt = issuedAt
            };

        // مرآة أتعاب الإشراف (SupervisionFeeAccrual) قيد استحقاق على
        // العميل في جدول المعاملات، ليست دخلًا ولا مصروف مكتب ولا
        // حركة خزينة: تُستبعد من كل مستندات الخزينة حتى لو مرّرها
        // مستدعٍ خطأً ضمن حركات الخزينة، فأثرها في الرصيد صفر.
        // وفواتير دفعها العميل مباشرة لا تولّد حركة خزينة أصلًا.
        private static List<TreasuryTransaction> Ordered(IEnumerable<TreasuryTransaction> snapshot) =>
            snapshot
                .Where(t => !FinancialSummaryService.IsSupervisionFeeMirrorType(t.Type))
                .OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();

        /// <summary>
        /// دفتر حركات الخزينة الكامل للفترة برصيد جارٍ، من لقطة واحدة
        /// لكل الحركات (الافتتاحي والفترة والختامي من نفس اللقطة).
        /// بلا فلتر حساب: الرصيد هو الرسمي (كاش+بنك+محفظة+عهد)
        /// والوارد/الصادر دخول/خروج الحسابات الرسمية. بفلتر حساب:
        /// الحركات الماسة للحساب فقط والرصيد رصيد ذلك الحساب وحده،
        /// ويُذكر ذلك في الترويسة واسم الملف.
        /// </summary>
        public static ReportDocument BuildLedgerDocument(
            IReadOnlyList<TreasuryTransaction> snapshot,
            DateTime fromDate, DateTime toDate, string? accountFilter,
            DateTime issuedAt, string? officeName = null,
            string reportType = "كشف_حركات_الخزينة", string? title = null)
        {
            var from = fromDate.Date;
            var to = toDate.Date;
            var account = string.IsNullOrWhiteSpace(accountFilter) ? AllAccounts : accountFilter.Trim();
            var filtered = account != AllAccounts;
            var ordered = Ordered(snapshot);

            decimal Delta(TreasuryTransaction t)
            {
                if (!filtered)
                    return TreasuryBalanceService.OfficialDelta(t);
                decimal delta = 0;
                if (AccountMatches(t.ToAccount, account))
                    delta += t.Amount;
                if (AccountMatches(t.FromAccount, account))
                    delta -= t.Amount;
                return delta;
            }

            var opening = ordered.Where(t => t.Date.Date < from).Sum(Delta);
            var periodRows = ordered
                .Where(t => t.Date.Date >= from && t.Date.Date <= to &&
                            (!filtered || TouchesAccount(t, account)))
                .ToList();

            var balanceLabel = filtered
                ? $"رصيد حساب {account}"
                : "رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)";
            var table = new TableSection
            {
                Title = "دفتر الحركات",
                SheetName = "دفتر الحركات",
                EmptyText = "لا توجد حركات في الفترة/الحساب المختار.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("type", "النوع", ReportValueKind.Text, 20, ReportAlignment.Center),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 15, ReportAlignment.Center),
                    new("income", filtered ? "وارد للحساب" : "وارد للخزينة",
                        ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("expense", filtered ? "صادر من الحساب" : "صادر من الخزينة",
                        ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("balance", "الرصيد الجاري", ReportValueKind.Money, 16, ReportAlignment.Center)
                }
            };

            decimal running = opening;
            decimal totalIncome = 0, totalExpense = 0, internalTotal = 0;
            var internalCount = 0;
            foreach (var t in periodRows)
            {
                var delta = Delta(t);
                running += delta;
                var income = delta > 0 ? delta : 0;
                var expense = delta < 0 ? -delta : 0;
                totalIncome += income;
                totalExpense += expense;
                if (IsInternalTransfer(t))
                {
                    internalCount++;
                    internalTotal += t.Amount;
                }

                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(t.Description),
                    ReportValue.FromText(TypeCellText(t)),
                    ReportValue.FromText(t.FromAccount),
                    ReportValue.FromText(t.ToAccount),
                    ReportValue.FromMoney(t.Amount),
                    // فارغ لا صفر: التحويل الداخلي لا وارد ولا صادر، ومبلغه في عمود المبلغ
                    income > 0 ? ReportValue.FromMoney(income) : ReportValue.Empty,
                    expense > 0 ? ReportValue.FromMoney(expense) : ReportValue.Empty,
                    ReportValue.FromMoney(running)));
            }

            // الإجماليات تصل لكل مخرج: وارد/صادر بصيغة SUM حية في
            // Excel ومحسوبة من الصفوف في باقي الصيغ، والختامي صريح.
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty,
                ReportValue.FromText("الإجمالي"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(running)));

            var doc = new ReportDocument
            {
                Header = MakeHeader(reportType,
                    title ?? (filtered ? $"كشف حركات حساب {account}" : "كشف حركات الخزينة"),
                    filtered ? account : "الخزينة",
                    PeriodText(from, to),
                    new[]
                    {
                        $"الفترة: {PeriodText(from, to)}",
                        filtered
                            ? $"الحساب: {account} (الرصيد الجاري رصيد هذا الحساب وحده)"
                            : "الحساب: الكل (الرصيد الجاري هو رصيد الخزينة الرسمي كاش+بنك+محفظة+عهد)"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new($"{balanceLabel} — افتتاحي", ReportValue.FromMoney(opening)),
                    new(filtered ? "إجمالي الوارد للحساب" : "إجمالي الوارد للخزينة",
                        ReportValue.FromMoney(totalIncome), SummaryEmphasis.Income),
                    new(filtered ? "إجمالي الصادر من الحساب" : "إجمالي الصادر من الخزينة",
                        ReportValue.FromMoney(totalExpense), SummaryEmphasis.Expense),
                    new($"تحويلات داخلية ({internalCount} حركة) — لا تغيّر الرصيد الرسمي",
                        ReportValue.FromMoney(internalTotal)),
                    new("صافي حركة الفترة", ReportValue.FromMoney(totalIncome - totalExpense)),
                    new($"{balanceLabel} — ختامي", ReportValue.FromMoney(running), SummaryEmphasis.Total)
                }
            });
            doc.Sections.Add(table);
            doc.Sections.Add(new TextSection
            {
                Title = "تعريف الرصيد",
                Paragraphs = new List<string>
                {
                    filtered
                        ? $"الرصيد الجاري هو رصيد حساب {account} وحده (إلى − من) من بداية الحركات، والافتتاحي رصيده قبل {DateText(from)}."
                        : "الرصيد الجاري هو رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) — العهد لدى الأفراد داخله — والافتتاحي رصيده قبل بداية الفترة. التحويل الداخلي بين حسابين رسميين يظهر بمبلغه وحسابَي من/إلى ولا يغيّر الرصيد. مرآة أتعاب الإشراف المستحقة وفواتير دفعها العميل مباشرة ليستا حركات خزينة وأثرهما هنا صفر."
                }
            });
            return doc;
        }

        /// <summary>
        /// سجل حركات الخزينة كما هو معروض بعد الفلاتر المطبقة فعلًا:
        /// الصفوف لقطة واحدة من المعروض، والإجمالي تحت عموده الصحيح
        /// (مجموع عمود المبلغ)، وإيرادات/مصروفات الفترة حسب النوع
        /// والرصيد الرسمي في قسم الملخص لا مكدسة في خلية وصف.
        /// </summary>
        public static ReportDocument BuildHistoryDocument(
            IReadOnlyList<TreasuryTransaction> filteredRows,
            IReadOnlyList<string> appliedFilters,
            string periodText, string entityName,
            decimal finalOfficialBalance, decimal custodyBalance,
            DateTime issuedAt, string? officeName = null,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            var rows = Ordered(filteredRows);
            var periodTotals = FinancialSummaryService.SummarizeTreasury(
                rows, personalExpenseIds, partnerTreasuryTransactionIds);
            var totalDeposits = periodTotals.Operating.Income;
            var totalWithdrawals = periodTotals.Operating.Expense;

            var table = new TableSection
            {
                Title = "سجل الحركات",
                SheetName = "سجل حركات الخزينة",
                EmptyText = "لا توجد حركات مطابقة للفلاتر المطبقة.",
                Columns = new List<ReportColumn>
                {
                    new("id", "ID", ReportValueKind.Number, 9, ReportAlignment.Center),
                    new("datetime", "التاريخ والوقت", ReportValueKind.Text, 17, ReportAlignment.Center),
                    new("type", "نوع العملية", ReportValueKind.Text, 20, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("description", "الوصف/الملاحظات", ReportValueKind.Text, 34),
                    new("employee", "الموظف", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("balance", "رصيد الخزينة الرسمي بعد الحركة",
                        ReportValueKind.Money, 18, ReportAlignment.Center)
                }
            };

            foreach (var t in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(t.Id),
                    ReportValue.FromText(t.Date.ToString("yyyy-MM-dd HH:mm",
                        System.Globalization.CultureInfo.InvariantCulture)),
                    ReportValue.FromText(TypeCellText(t)),
                    ReportValue.FromMoney(t.Amount),
                    ReportValue.FromText(t.FromAccount),
                    ReportValue.FromText(t.ToAccount),
                    ReportValue.FromText(t.Description),
                    ReportValue.FromText(t.Employee?.Name),
                    ReportValue.FromMoney(t.BalanceAfterTransaction)));
            }

            // الإجمالي تحت عمود المبلغ نفسه (SUM حية في Excel)،
            // والرصيد الرسمي الحالي سطر تسوية تحت عمود الرصيد.
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("الإجمالي"),
                ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty));
            table.Rows.Add(ReportRow.Reconciliation(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("رصيد الخزينة الرسمي الحالي (كل الحركات)"),
                ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty,
                ReportValue.FromMoney(finalOfficialBalance)));

            var doc = new ReportDocument
            {
                Header = MakeHeader("سجل_حركات_الخزينة", "سجل حركات الخزينة الكامل",
                    entityName, periodText, appliedFilters, issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص المعروض",
                Metrics = new List<SummaryMetric>
                {
                    new("عدد الحركات المعروضة", ReportValue.FromNumber(rows.Count)),
                    new("إيرادات الفترة (حسب النوع)", ReportValue.FromMoney(totalDeposits),
                        SummaryEmphasis.Income),
                    new("مصروفات تشغيلية بالفترة (حسب النوع، بلا شخصي/مسحوبات شركاء)",
                        ReportValue.FromMoney(totalWithdrawals),
                        SummaryEmphasis.Expense),
                    new("صادر غير تشغيلي بالفترة (شخصي + مسحوبات شركاء — نقدي لا مصروف تشغيل)",
                        ReportValue.FromMoney(periodTotals.NonOperatingOutflow)),
                    new("صافي الفترة التشغيلي (حسب النوع)",
                        ReportValue.FromMoney(totalDeposits - totalWithdrawals)),
                    new("رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) — كل الحركات",
                        ReportValue.FromMoney(finalOfficialBalance), SummaryEmphasis.Total),
                    new("منها عهد لدى الأفراد", ReportValue.FromMoney(custodyBalance))
                }
            });
            doc.Sections.Add(table);
            return doc;
        }

        /// <summary>
        /// حركة اليوم: وارد/صادر اليوم حسب نوع الحركة كما في الشاشة،
        /// مع الرصيد الرسمي الحالي والعهد. عمودا الوصف والحساب
        /// منفصلان بعناوينهما الصحيحة (كان الحساب يطبع تحت «الوصف»).
        /// </summary>
        public static ReportDocument BuildTodayMovementDocument(
            IReadOnlyList<TreasuryTransaction> snapshot, DateTime today,
            DateTime issuedAt, string? officeName = null,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            var day = today.Date;
            var ordered = Ordered(snapshot);
            var rows = ordered.Where(t => t.Date.Date == day).ToList();
            var todayTotals = FinancialSummaryService.SummarizeTreasury(
                rows, personalExpenseIds, partnerTreasuryTransactionIds);
            var totalIn = todayTotals.Operating.Income;
            var totalOut = todayTotals.Operating.Expense;
            var officialBalance = TreasuryBalanceService.GetOfficialBalance(ordered);
            var custody = TreasuryBalanceService.GetCustodyBalance(ordered);

            var table = new TableSection
            {
                Title = "حركات اليوم",
                SheetName = "حركة اليوم",
                EmptyText = "لا توجد حركات اليوم.",
                Columns = new List<ReportColumn>
                {
                    new("time", "الوقت", ReportValueKind.Text, 10, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("type", "النوع", ReportValueKind.Text, 20, ReportAlignment.Center),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 15, ReportAlignment.Center),
                    new("income", "وارد (حسب النوع)", ReportValueKind.Money, 15,
                        ReportAlignment.Center, isSummable: true),
                    new("expense", "صادر (حسب النوع)", ReportValueKind.Money, 15,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var t in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(t.Date.ToString("HH:mm",
                        System.Globalization.CultureInfo.InvariantCulture)),
                    ReportValue.FromText(t.Description),
                    ReportValue.FromText(TypeCellText(t)),
                    ReportValue.FromText(t.FromAccount),
                    ReportValue.FromText(t.ToAccount),
                    ReportValue.FromMoney(t.Amount),
                    IsIncomeType(t.Type) ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty,
                    // الصادر هنا تشغيلي: غير التشغيلي (شخصي/شركاء)
                    // مبلغه في عمود المبلغ وملخصه سطر منفصل.
                    IsExpenseType(t.Type) && !IsNonOperatingOutflow(
                        t, personalExpenseIds, partnerTreasuryTransactionIds)
                        ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty));
            }
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.FromText("الإجمالي"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));

            var doc = new ReportDocument
            {
                Header = MakeHeader("حركة_اليوم", $"حركة اليوم {DateText(day)}",
                    "الخزينة", DateText(day),
                    new[]
                    {
                        $"اليوم: {DateText(day)}",
                        "الحساب: الكل",
                        "الوارد/الصادر حسب نوع الحركة (تحليل فترة، لا تعريف الرصيد)"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص اليوم",
                Metrics = new List<SummaryMetric>
                {
                    new("إيرادات اليوم (حسب النوع)", ReportValue.FromMoney(totalIn),
                        SummaryEmphasis.Income),
                    new("مصروفات تشغيلية اليوم (حسب النوع، بلا شخصي/مسحوبات شركاء)",
                        ReportValue.FromMoney(totalOut),
                        SummaryEmphasis.Expense),
                    new("صادر غير تشغيلي اليوم (شخصي + مسحوبات شركاء — نقدي لا مصروف تشغيل)",
                        ReportValue.FromMoney(todayTotals.NonOperatingOutflow)),
                    new("صافي اليوم التشغيلي (حسب النوع)", ReportValue.FromMoney(totalIn - totalOut)),
                    new("رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)",
                        ReportValue.FromMoney(officialBalance), SummaryEmphasis.Total),
                    new("منها عهد لدى الأفراد", ReportValue.FromMoney(custody))
                }
            });
            doc.Sections.Add(table);
            return doc;
        }

        /// <summary>
        /// جرد الخزينة: الرصيد الرسمي بتفصيله (كاش/بنك/محفظة/عهد
        /// لكل شخص)، إيداعات/سحوبات اليوم حسب النوع، وأحدث 5 حركات
        /// — نفس أرقام الشاشة الحالية.
        /// </summary>
        public static ReportDocument BuildInventoryDocument(
            IReadOnlyList<TreasuryTransaction> snapshot, DateTime today,
            DateTime issuedAt, string? officeName = null,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            var day = today.Date;
            var ordered = Ordered(snapshot);
            var breakdown = TreasuryBalanceService.GetBreakdown(ordered);
            var todayRows = ordered.Where(t => t.Date.Date == day).ToList();
            var inventoryTotals = FinancialSummaryService.SummarizeTreasury(
                todayRows, personalExpenseIds, partnerTreasuryTransactionIds);
            var todayDeposits = inventoryTotals.Operating.Income;
            var todayWithdrawals = inventoryTotals.Operating.Expense;
            var recent = ordered.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
                .Take(5).ToList();

            var doc = new ReportDocument
            {
                Header = MakeHeader("جرد_الخزينة", "تقرير جرد الخزينة",
                    "الخزينة", $"حتى {DateText(day)}",
                    new[]
                    {
                        "الرصيد لحظي من كل الحركات المسجلة",
                        "الحساب: الكل (كاش+بنك+محفظة+عهد)",
                        "إيداعات/سحوبات اليوم تحليل حسب النوع"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)",
                Metrics = new List<SummaryMetric>
                {
                    new("كاش", ReportValue.FromMoney(breakdown.Cash)),
                    new("حساب بنكي", ReportValue.FromMoney(breakdown.Bank)),
                    new("محفظة", ReportValue.FromMoney(breakdown.Wallet)),
                    new("عهد لدى الأفراد", ReportValue.FromMoney(breakdown.Custody)),
                    new("إجمالي رصيد الخزينة الرسمي", ReportValue.FromMoney(breakdown.Total),
                        SummaryEmphasis.Total),
                    new("إيداعات اليوم (حسب النوع)", ReportValue.FromMoney(todayDeposits),
                        SummaryEmphasis.Income),
                    new("مصروفات تشغيلية اليوم (حسب النوع، بلا شخصي/مسحوبات شركاء)",
                        ReportValue.FromMoney(todayWithdrawals),
                        SummaryEmphasis.Expense),
                    new("صادر غير تشغيلي اليوم (شخصي + مسحوبات شركاء — نقدي لا مصروف تشغيل)",
                        ReportValue.FromMoney(inventoryTotals.NonOperatingOutflow)),
                    new("صافي اليوم التشغيلي (حسب النوع)",
                        ReportValue.FromMoney(todayDeposits - todayWithdrawals))
                }
            });

            var custodyTable = new TableSection
            {
                Title = "تفصيل العهد لدى الأفراد",
                SheetName = "جرد الخزينة",
                EmptyText = "لا توجد عهد قائمة.",
                Columns = new List<ReportColumn>
                {
                    new("person", "حساب العهدة", ReportValueKind.Text, 30),
                    new("balance", "رصيد العهدة", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var kv in breakdown.CustodyByPerson.OrderBy(kv => kv.Key))
            {
                custodyTable.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(kv.Key), ReportValue.FromMoney(kv.Value)));
            }
            custodyTable.Rows.Add(ReportRow.Total(
                ReportValue.FromText("إجمالي العهد"), ReportValue.Empty));
            doc.Sections.Add(custodyTable);

            var recentTable = new TableSection
            {
                Title = "أحدث 5 حركات",
                SheetName = "جرد الخزينة",
                EmptyText = "لا توجد حركات مسجلة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("direction", "الاتجاه (حسب النوع)", ReportValueKind.Text, 16,
                        ReportAlignment.Center),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 15, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 34)
                }
            };
            foreach (var t in recent)
            {
                var direction =
                    FinancialSummaryService.IsSupervisionFeeMirrorType(t.Type)
                        ? "مرآة أتعاب — ليست حركة خزينة"
                        : IsInternalTransfer(t) ? InternalTransferTag
                        : IsIncomeType(t.Type) ? "وارد"
                        : IsExpenseType(t.Type) ? "صادر" : "تحويل";
                recentTable.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(direction),
                    ReportValue.FromText(t.FromAccount),
                    ReportValue.FromText(t.ToAccount),
                    ReportValue.FromMoney(t.Amount),
                    ReportValue.FromText(t.Description)));
            }
            doc.Sections.Add(recentTable);
            return doc;
        }

        /// <summary>
        /// المصروفات الرئيسية: أكبر 10 بنود (مصروف + تكلفة مشتريات)
        /// من جدول الحركات العامة في الفترة، والنسبة من إجمالي
        /// العشرة المعروضة — نفس تعريف الشاشة الحالي دون تغيير.
        /// </summary>
        public static ReportDocument BuildMajorExpensesDocument(
            IReadOnlyList<Transaction> periodSnapshot,
            DateTime fromDate, DateTime toDate,
            DateTime issuedAt, string? officeName = null)
        {
            var from = fromDate.Date;
            var to = toDate.Date;
            var expenses = periodSnapshot
                // تعريف ضيق مسمّى في الخدمة الموحدة: مصروف + تكلفة مشتريات فقط
                .Where(t => FinancialSummaryService.IsPerformanceExpenseType(t.Type) &&
                            t.Date.Date >= from && t.Date.Date <= to)
                .OrderByDescending(t => t.Amount)
                .Take(10)
                .ToList();
            var total = expenses.Sum(t => t.Amount);

            var table = new TableSection
            {
                Title = "أهم المصروفات (أكبر 10 بنود)",
                SheetName = "المصروفات الرئيسية",
                EmptyText = "لا توجد مصروفات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("item", "البند", ReportValueKind.Text, 34),
                    new("type", "النوع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true),
                    new("percent", "النسبة من إجمالي العشرة", ReportValueKind.Percent, 16,
                        ReportAlignment.Center)
                }
            };
            foreach (var t in expenses)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(t.Item),
                    ReportValue.FromText(TypeDisplayName(t.Type)),
                    ReportValue.FromMoney(t.Amount),
                    ReportValue.FromPercent(total > 0 ? t.Amount / total : 0)));
            }
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.FromText("إجمالي العشرة المعروضة"),
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromPercent(total > 0 ? 1 : 0)));

            var doc = new ReportDocument
            {
                Header = MakeHeader("المصروفات_الرئيسية", "المصروفات الرئيسية",
                    "الخزينة", PeriodText(from, to),
                    new[]
                    {
                        $"الفترة: {PeriodText(from, to)}",
                        "النوع: مصروف + تكلفة مشتريات (جدول الحركات العامة) — مرآة أتعاب الإشراف خارج المصروفات",
                        "أكبر 10 بنود فقط — النسبة من إجمالي العشرة لا من كل مصروفات الفترة"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new("إجمالي أهم 10 بنود", ReportValue.FromMoney(total),
                        SummaryEmphasis.Total),
                    new("عدد البنود المعروضة", ReportValue.FromNumber(expenses.Count)),
                    new("أكبر بند", ReportValue.FromMoney(
                        expenses.Count > 0 ? expenses[0].Amount : 0))
                }
            });
            doc.Sections.Add(table);
            return doc;
        }

        // دخل/مصروفات الفترة حسب النوع مجمعة بالوصف — تعريف الشاشة الحالي.
        private static ReportDocument BuildGroupedByDescriptionDocument(
            IReadOnlyList<TreasuryTransaction> snapshot,
            DateTime fromDate, DateTime toDate, bool income,
            DateTime issuedAt, string? officeName,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            var from = fromDate.Date;
            var to = toDate.Date;
            var periodRows = Ordered(snapshot)
                .Where(t => t.Date.Date >= from && t.Date.Date <= to)
                .ToList();
            // تقرير المصروفات تشغيلي: الشخصي ومسحوبات الشركاء
            // خارج بنوده وإجماليه، ومبلغهما المستبعد معلن.
            decimal nonOperatingExcluded = income ? 0m : periodRows
                .Where(t => IsNonOperatingOutflow(
                    t, personalExpenseIds, partnerTreasuryTransactionIds))
                .Sum(t => t.Amount);
            var groups = periodRows
                .Where(t => income
                    ? IsIncomeType(t.Type)
                    : IsExpenseType(t.Type) && !IsNonOperatingOutflow(
                        t, personalExpenseIds, partnerTreasuryTransactionIds))
                .GroupBy(t => t.Description ?? "غير محدد")
                .Select(g => new { Item = g.Key, Amount = g.Sum(t => t.Amount), Count = g.Count() })
                .OrderByDescending(g => g.Amount)
                .ToList();
            var total = groups.Sum(g => g.Amount);
            var label = income ? "الدخل" : "المصروفات";

            var table = new TableSection
            {
                Title = $"تفاصيل {label} مجمعة بالوصف",
                SheetName = income ? "تقرير الدخل" : "تقرير المصروفات",
                EmptyText = $"لا توجد بنود {label} في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("description", "الوصف", ReportValueKind.Text, 40),
                    new("amount", "المبلغ", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("count", "عدد الحركات", ReportValueKind.Number, 14,
                        ReportAlignment.Center, isSummable: true),
                    new("percent", "النسبة", ReportValueKind.Percent, 13, ReportAlignment.Center)
                }
            };
            foreach (var g in groups)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(g.Item),
                    ReportValue.FromMoney(g.Amount),
                    ReportValue.FromNumber(g.Count),
                    ReportValue.FromPercent(total > 0 ? g.Amount / total : 0)));
            }
            table.Rows.Add(ReportRow.Total(
                ReportValue.FromText("الإجمالي"), ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromPercent(total > 0 ? 1 : 0)));

            var doc = new ReportDocument
            {
                Header = MakeHeader(income ? "تقرير_الدخل" : "تقرير_المصروفات",
                    $"تقرير {label} الفترة (حسب النوع)",
                    "الخزينة", PeriodText(from, to),
                    new[]
                    {
                        $"الفترة: {PeriodText(from, to)}",
                        income
                            ? "النوع: وارد + إيداع + دفعة عميل (حركات الخزينة)"
                            : "النوع: سحب + مصروف + مصروفات مكتب + دفع مورد + إصدار عهدة (حركات الخزينة) — مصروفات تشغيلية فقط: الشخصي ومسحوبات الشركاء خارجها",
                        "التجميع بالوصف كما هو مسجل"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new($"إجمالي {label}", ReportValue.FromMoney(total),
                        income ? SummaryEmphasis.Income : SummaryEmphasis.Expense),
                    new($"عدد بنود {label}", ReportValue.FromNumber(groups.Count)),
                    new($"متوسط البند", ReportValue.FromMoney(
                        groups.Count > 0 ? total / groups.Count : 0))
                }
            });
            if (!income && nonOperatingExcluded != 0)
                doc.Sections.Add(new TextSection
                {
                    Title = "صادر غير تشغيلي مستبعد",
                    Paragraphs = new List<string>
                    {
                        $"شخصي + مسحوبات شركاء بمبلغ {nonOperatingExcluded:0.00} ج.م " +
                        "صادر غير تشغيلي خرج نقديًا من الخزينة في الفترة ولم يدخل بنود المصروفات " +
                        "التشغيلية ولا إجماليها أعلاه — يظهر في دفتر الحركات والرصيد الرسمي."
                    }
                });
            doc.Sections.Add(table);
            return doc;
        }

        public static ReportDocument BuildIncomeDocument(
            IReadOnlyList<TreasuryTransaction> snapshot,
            DateTime fromDate, DateTime toDate,
            DateTime issuedAt, string? officeName = null) =>
            BuildGroupedByDescriptionDocument(snapshot, fromDate, toDate, true, issuedAt, officeName);

        public static ReportDocument BuildExpenseDocument(
            IReadOnlyList<TreasuryTransaction> snapshot,
            DateTime fromDate, DateTime toDate,
            DateTime issuedAt, string? officeName = null,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null) =>
            BuildGroupedByDescriptionDocument(snapshot, fromDate, toDate, false,
                issuedAt, officeName,
                personalExpenseIds, partnerTreasuryTransactionIds);

        /// <summary>
        /// تحليل الأداء: إيرادات الفترة (نوع وارد فقط) مقابل
        /// المصروفات (مصروف + تكلفة مشتريات) من جدول الحركات
        /// العامة، بنسبة المصروفات للإيرادات وتقييمها ومتوسطات
        /// الحركة — نفس تعريف الشاشة الحالي دون تغيير، وكان بلا
        /// أي إخراج (رسالة فقط) فأصبح مستندًا قابلًا للتصدير والطباعة.
        /// </summary>
        public static ReportDocument BuildPerformanceDocument(
            IReadOnlyList<Transaction> periodSnapshot,
            DateTime fromDate, DateTime toDate,
            DateTime issuedAt, string? officeName = null)
        {
            var from = fromDate.Date;
            var to = toDate.Date;
            var rows = periodSnapshot
                .Where(t => t.Date.Date >= from && t.Date.Date <= to)
                .ToList();

            // تعريف ضيق مسمّى في الخدمة الموحدة: وارد فقط مقابل مصروف + تكلفة مشتريات
            var incomeRows = rows.Where(t => FinancialSummaryService.IsPerformanceIncomeType(t.Type)).ToList();
            var expenseRows = rows.Where(t => t.Type == TransactionType.Expense).ToList();
            var costRows = rows.Where(t => t.Type == TransactionType.CostOfPurchase).ToList();
            var totalIncome = incomeRows.Sum(t => t.Amount);
            var totalExpenseOnly = expenseRows.Sum(t => t.Amount);
            var totalCost = costRows.Sum(t => t.Amount);
            var totalExpense = totalExpenseOnly + totalCost;
            var net = totalIncome - totalExpense;

            var metrics = new List<SummaryMetric>
            {
                new($"إجمالي الوارد ({incomeRows.Count} حركة)",
                    ReportValue.FromMoney(totalIncome), SummaryEmphasis.Income),
                new($"إجمالي الصادر ({expenseRows.Count + costRows.Count} حركة)",
                    ReportValue.FromMoney(totalExpense), SummaryEmphasis.Expense),
                new("صافي الفترة", ReportValue.FromMoney(net), SummaryEmphasis.Total)
            };
            string? rating = null;
            if (totalIncome > 0)
            {
                var ratio = totalExpense / totalIncome;
                metrics.Add(new SummaryMetric("نسبة المصروفات للإيرادات",
                    ReportValue.FromPercent(ratio)));
                rating = ratio <= 0.70m ? "ممتاز" : ratio <= 0.85m ? "جيد" : "يحتاج تحسين";
                metrics.Add(new SummaryMetric("الأداء المالي", ReportValue.FromText(rating)));
            }
            if (incomeRows.Count > 0)
                metrics.Add(new SummaryMetric("متوسط حركة الوارد",
                    ReportValue.FromMoney(totalIncome / incomeRows.Count)));
            if (expenseRows.Count + costRows.Count > 0)
                metrics.Add(new SummaryMetric("متوسط حركة الصادر",
                    ReportValue.FromMoney(totalExpense / (expenseRows.Count + costRows.Count))));

            var table = new TableSection
            {
                Title = "تفصيل الفترة حسب النوع",
                SheetName = "تحليل الأداء",
                EmptyText = "لا توجد حركات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("item", "البند", ReportValueKind.Text, 34),
                    new("count", "عدد الحركات", ReportValueKind.Number, 14, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 18, ReportAlignment.Center)
                }
            };
            table.Rows.Add(ReportRow.Data(
                ReportValue.FromText("إيرادات (وارد)"),
                ReportValue.FromNumber(incomeRows.Count),
                ReportValue.FromMoney(totalIncome)));
            table.Rows.Add(ReportRow.Data(
                ReportValue.FromText("مصروفات (مصروف)"),
                ReportValue.FromNumber(expenseRows.Count),
                ReportValue.FromMoney(totalExpenseOnly)));
            table.Rows.Add(ReportRow.Data(
                ReportValue.FromText("تكلفة مشتريات"),
                ReportValue.FromNumber(costRows.Count),
                ReportValue.FromMoney(totalCost)));
            table.Rows.Add(ReportRow.Subtotal(
                ReportValue.FromText("إجمالي المصروفات (مصروف + تكلفة مشتريات)"),
                ReportValue.FromNumber(expenseRows.Count + costRows.Count),
                ReportValue.FromMoney(totalExpense)));
            table.Rows.Add(ReportRow.Total(
                ReportValue.FromText("صافي الفترة (وارد − مصروفات)"),
                ReportValue.Empty,
                ReportValue.FromMoney(net)));

            var doc = new ReportDocument
            {
                Header = MakeHeader("تحليل_الأداء",
                    "تحليل الأداء (إيرادات/مصروفات الفترة حسب النوع)",
                    "الخزينة", PeriodText(from, to),
                    new[]
                    {
                        $"الفترة: {PeriodText(from, to)}",
                        "المصدر: جدول الحركات العامة — الوارد نوع «وارد» فقط (أتعاب محصّلة)، والصادر مصروف + تكلفة مشتريات؛ مرآة أتعاب الإشراف المستحقة خارج الدخل والمصروفات"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection { Title = "ملخص الأداء", Metrics = metrics });
            doc.Sections.Add(table);
            if (totalIncome <= 0)
            {
                doc.Sections.Add(new TextSection
                {
                    Title = "ملاحظة",
                    Paragraphs = new List<string>
                    {
                        "لا إيرادات (نوع وارد) في الفترة، فلا تُحسب نسبة المصروفات للإيرادات ولا تقييم الأداء."
                    }
                });
            }
            return doc;
        }
    }


    // Supporting classes
    public class TreasuryReportTransaction
    {
        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal Balance { get; set; }
    }

    public class BalanceHistoryItem
    {
        public string Date { get; set; } = string.Empty;
        public decimal Balance { get; set; }
    }

    // Value Converter for NetToday color
    public class NetTodayColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (value is decimal netValue)
            {
                if (netValue > 0) return new SolidColorBrush(Colors.Green);
                if (netValue < 0) return new SolidColorBrush(Colors.Red);
                return new SolidColorBrush(Colors.Gray);
            }
            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
