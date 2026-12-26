using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.Generic;
using System.Windows.Threading; // إضافة هذه المكتبة لتحديث الوقت

namespace SimpleAccountingAppNew.Views
{
    // تعريف الثوابت لأسماء الحسابات لتجنب الأخطاء الإملائية والتحسين
    public static class AccountNames
    {
        public const string Cash = "كاش";
        public const string Bank = "حساب بنكي";
        public const string Wallet = "محفظة";
        public const string EmployeeCommitments = "عهدة";
    }

    public partial class TreasuryPage : Page, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private decimal _cashBalance;
        private decimal _bankBalance;
        private decimal _walletBalance;
        private decimal _employeeCommitmentsBalance;
        private DispatcherTimer _timer; // إضافة مؤقت لتحديث الوقت تلقائيًا

        public ObservableCollection<TreasuryTransaction> RecentTransactions { get; set; } = [];

        public decimal CashBalance
        {
            get => _cashBalance;
            set
            {
                if (_cashBalance != value)
                {
                    _cashBalance = value;
                    OnPropertyChanged();
                }
            }
        }
        public decimal BankBalance
        {
            get => _bankBalance;
            set
            {
                if (_bankBalance != value)
                {
                    _bankBalance = value;
                    OnPropertyChanged();
                }
            }
        }
        public decimal WalletBalance
        {
            get => _walletBalance;
            set
            {
                if (_walletBalance != value)
                {
                    _walletBalance = value;
                    OnPropertyChanged();
                }
            }
        }
        public decimal EmployeeCommitmentsBalance
        {
            get => _employeeCommitmentsBalance;
            set
            {
                if (_employeeCommitmentsBalance != value)
                {
                    _employeeCommitmentsBalance = value;
                    OnPropertyChanged();
                }
            }
        }

        public TreasuryPage()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            this.DataContext = this;

            UpdateDateTime();
            // تحديث البيانات عند بداية التحميل
            RefreshData();

            // إعداد مؤقت لتحديث الوقت كل ثانية
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += (sender, e) => UpdateDateTime();
            _timer.Start();

            ApplyPermissionGates();
            // الاشتراك في حدث تحديث المعاملات والمؤقت يعيشان
            // ما عاشت الصفحة؛ فكهما عند الإزالة النهائية
            // (Cleanup) لا عند مجرد Unloaded/إخفاء مستضافًا،
            // وإلا عادت نسخة معاد استخدامها بلا تحديث حي
            EnsureAlive();

            this.Unloaded += (sender, e) =>
            {
                if (IsHostedInShell)
                    return;
                Cleanup();
                DbContextManager.DisposeSharedContext();
            };
        }

        /// <summary>
        /// تحديث البيانات بشكل متزامن.
        /// </summary>
        public async void RefreshData()
        {
            try
            {
                await UpdateAllBalances();
                LoadRecentTransactions();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TreasuryPage.RefreshData: {ex.Message}");
            }
        }

        /// <summary>
        /// يقوم بتحميل آخر 100 حركة من قاعدة البيانات.
        /// </summary>
        private void LoadRecentTransactions()
        {
            RecentTransactions.Clear();
            var latestTransactions = _context.TreasuryTransactions
                                             .Include(t => t.Employee)
                                             .OrderByDescending(t => t.Date)
                                             .Take(100)
                                             .ToList();

            foreach (var transaction in latestTransactions)
            {
                RecentTransactions.Add(transaction);
            }
        }

        /// <summary>
        /// يقوم بتحديث جميع الأرصدة في استعلام واحد لتحسين الأداء.
        /// </summary>
        private async System.Threading.Tasks.Task UpdateAllBalances()
        {
            // استرجاع جميع المعاملات في قائمة واحدة لتحسين الأداء وتجنب استعلامات متعددة
            var allTransactions = await _context.TreasuryTransactions.ToListAsync();

            CashBalance = allTransactions.Where(t => t.ToAccount == AccountNames.Cash).Sum(t => t.Amount) -
                          allTransactions.Where(t => t.FromAccount == AccountNames.Cash).Sum(t => t.Amount);

            BankBalance = allTransactions.Where(t => t.ToAccount == AccountNames.Bank).Sum(t => t.Amount) -
                          allTransactions.Where(t => t.FromAccount == AccountNames.Bank).Sum(t => t.Amount);

            WalletBalance = allTransactions.Where(t => t.ToAccount == AccountNames.Wallet).Sum(t => t.Amount) -
                            allTransactions.Where(t => t.FromAccount == AccountNames.Wallet).Sum(t => t.Amount);

            EmployeeCommitmentsBalance = allTransactions.Where(t => t.ToAccount != null && t.ToAccount.Contains(AccountNames.EmployeeCommitments)).Sum(t => t.Amount) -
                                            allTransactions.Where(t => t.FromAccount != null && t.FromAccount.Contains(AccountNames.EmployeeCommitments)).Sum(t => t.Amount);

            // الأرصدة السالبة بالأحمر حتى لا تمر دون انتباه
            CashBalanceTextBlock.Foreground = BalanceBrush(CashBalance);
            BankBalanceTextBlock.Foreground = BalanceBrush(BankBalance);
            WalletBalanceTextBlock.Foreground = BalanceBrush(WalletBalance);
            EmployeeCommitmentsBalanceTextBlock.Foreground = BalanceBrush(EmployeeCommitmentsBalance);

            // رسالة مؤقتة للتشخيص
            System.Diagnostics.Debug.WriteLine($"DEBUG: Cash={CashBalance}, Bank={BankBalance}, Wallet={WalletBalance}, Total={CashBalance + BankBalance + WalletBalance}");
        }

        private static System.Windows.Media.Brush BalanceBrush(decimal balance) =>
            balance < 0
                ? System.Windows.Media.Brushes.Red
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2C, 0x3E, 0x50));

        /// <summary>
        /// تحديث الوقت والتاريخ في واجهة المستخدم.
        /// </summary>
        private void UpdateDateTime()
        {
            if (DateTimeTextBlock != null)
            {
                DateTimeTextBlock.Text = DateTime.Now.ToString("yyyy-MM-dd | HH:mm");
            }
        }

        private void DepositButton_Click(object sender, RoutedEventArgs e)
        {
            // بوابة مطابقة لصلاحية مسار الخزينة؛ الحوار
            // المركز نفسه يبقى نافذة كما هو
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ViewFinancialRecords,
                    Window.GetWindow(this)))
                return;
            DirectDepositWindow depositWindow = new();
            depositWindow.ShowDialog();
        }

        private void WithdrawButton_Click(object sender, RoutedEventArgs e)
        {
            // بوابة مطابقة لصلاحية مسار الخزينة؛ الحوار
            // المركز نفسه يبقى نافذة كما هو
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ViewFinancialRecords,
                    Window.GetWindow(this)))
                return;
            DirectWithdrawalWindow withdrawalWindow = new();
            withdrawalWindow.ShowDialog();
        }

        private void TransferButton_Click(object sender, RoutedEventArgs e)
        {
            // بوابة مطابقة لصلاحية مسار الخزينة؛ الحوار
            // المركز نفسه يبقى نافذة كما هو
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ViewFinancialRecords,
                    Window.GetWindow(this)))
                return;
            DirectTransferWindow transferWindow = new();
            transferWindow.ShowDialog();
        }

        private void ViewHistoryButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ViewFinancialRecords,
                    Window.GetWindow(this)))
                return;
            // مستضافًا مسار سجل الخزينة داخل Shell بدل حوار
            // فوقها؛ بلا مشترك يبقى الحوار الكلاسيكي
            if (RequestRoute("treasury-history"))
                return;
            TreasuryHistoryWindow historyWindow = new();
            historyWindow.ShowDialog();
        }

        private void ReportsButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ViewFinancialRecords,
                    Window.GetWindow(this)))
                return;
            if (RequestRoute("treasury-reports"))
                return;
            WindowStateService.Navigate(
                Window.GetWindow(this), new TreasuryReportsPage(), closeCurrent: false);
        }

        private void EmployeeCommitmentButton_Click(object sender, RoutedEventArgs e)
        {
            // بوابة مطابقة لصلاحية مسار الخزينة؛ الحوار
            // المركز نفسه يبقى نافذة كما هو
            if (!PermissionService.RequireOrWarn(
                    AppPermission.ViewFinancialRecords,
                    Window.GetWindow(this)))
                return;
            EmployeeCommitmentWindow commitmentWindow = new();
            commitmentWindow.ShowDialog();
        }

        private void HomePage_Click(object sender, RoutedEventArgs e)
        {
            if (RequestRoute("home"))
                return;
            WindowStateService.Navigate(Window.GetWindow(this), new HomePage());
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من رغبتك في إغلاق التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }
    }
}