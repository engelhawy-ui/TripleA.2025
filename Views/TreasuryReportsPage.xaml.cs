using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    public partial class TreasuryReportsPageContent : ReportsAdminContentBase, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.ReportsCenter);
        }

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home);
        }

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        // السياق المشترك يُقرأ عند كل استعمال لا يُلتقط مرة واحدة
        // حتى لا يصرفه إغلاق شاشة سابقة تحت هذه الشاشة.
        private AppDbContext _context => DbContextManager.GetSharedContext();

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

        public TreasuryReportsPageContent()
        {
            InitializeComponent();
            RegisterShellChrome(BackButton, HomeButton, ExitButton);
            SetUnsavedChangesTitle("تقارير الخزينة");
            // بوابة فتح داخلية مطابقة لصلاحية المسار (ViewReports).
            GuardWindowPermissionOnLoad(AppPermission.ViewReports);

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

            // تصريف السياق انتقل إلى OnHostClosing (Closed عبر
            // الـwrapper؛ داخل Shell عند التخلص الصريح فقط).
        }

        // لا تصريف للسياق المشترك عند الإزالة: صفحة تالية قد
        // تكون بُنيت أصلًا وتعمل عليه، ويُقرأ عند كل استعمال.
        public override void OnHostClosing() => Cleanup();

        public override void RefreshOnActivate() => LoadData();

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

                ArabicError.Show(HostWindow, "تحميل بيانات التقارير", ex);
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
    }
}
