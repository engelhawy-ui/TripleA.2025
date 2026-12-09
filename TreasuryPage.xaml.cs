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

            // تحديث البيانات عند بداية التحميل
            RefreshData();

            // إعداد مؤقت لتحديث الوقت كل ثانية
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += (sender, e) => UpdateDateTime();
            _timer.Start();

            // الاشتراك في حدث تحديث المعاملات
            SharedServices.TreasuryEvents.TransactionUpdated += RefreshData;

            // عند إلغاء تحميل الصفحة، يجب إلغاء الاشتراك من الحدث والمؤقت لتجنب تسرب الذاكرة
            this.Unloaded += (sender, e) =>
            {
                _timer.Stop();
                SharedServices.TreasuryEvents.TransactionUpdated -= RefreshData;
                DbContextManager.DisposeSharedContext();
            };
        }

        /// <summary>
        /// تحديث البيانات بشكل متزامن.
        /// </summary>
        public async void RefreshData()
        {
            await UpdateAllBalances();
            LoadRecentTransactions();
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

            // رسالة مؤقتة للتشخيص
            System.Diagnostics.Debug.WriteLine($"DEBUG: Cash={CashBalance}, Bank={BankBalance}, Wallet={WalletBalance}, Total={CashBalance + BankBalance + WalletBalance}");
        }

        /// <summary>
        /// تحديث الوقت والتاريخ في واجهة المستخدم.
        /// </summary>
        private void UpdateDateTime()
        {
            if (DateTimeTextBlock != null)
            {
                DateTimeTextBlock.Text = DateTime.Now.ToString("dd-MM-yyyy | HH:mm");
            }
        }

        /// <summary>
        /// دالة لإضافة حركة مالية جديدة.
        /// </summary>
        private async System.Threading.Tasks.Task AddTransaction(TransactionType type, decimal amount, string fromAccount, string toAccount, string description, int employeeId = 1)
        {
            var newTransaction = new TreasuryTransaction
            {
                Amount = amount,
                Date = DateTime.Now,
                Type = type,
                FromAccount = fromAccount,
                ToAccount = toAccount,
                Description = description,
                EmployeeId = employeeId,                                    // ✅ لاحظ الفاصلة هنا
                CreatedByUserId = CurrentUser.LoggedInUser?.Id,             // ✅ جديد
                CreatedByUsername = CurrentUser.LoggedInUser?.Username       // ✅ جديد
            };

            try
            {
                _context.TreasuryTransactions.Add(newTransaction);
                await _context.SaveChangesAsync();
                MessageBox.Show("تم حفظ الحركة بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                RefreshData();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ الحركة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// التحقق من أن الرصيد كافٍ قبل تنفيذ عملية السحب.
        /// </summary>
        private async System.Threading.Tasks.Task<bool> CheckBalanceSufficient(string accountToCheck, decimal amount)
        {
            // استرجاع جميع المعاملات من قاعدة البيانات
            var allTransactions = await _context.TreasuryTransactions.ToListAsync();

            IQueryable<TreasuryTransaction> toTransactions = allTransactions.AsQueryable();
            IQueryable<TreasuryTransaction> fromTransactions = allTransactions.AsQueryable();

            if (accountToCheck.Contains(AccountNames.EmployeeCommitments))
            {
                toTransactions = toTransactions.Where(t => t.ToAccount != null && t.ToAccount.Contains(AccountNames.EmployeeCommitments));
                fromTransactions = fromTransactions.Where(t => t.FromAccount != null && t.FromAccount.Contains(AccountNames.EmployeeCommitments));
            }
            else
            {
                toTransactions = toTransactions.Where(t => t.ToAccount == accountToCheck);
                fromTransactions = fromTransactions.Where(t => t.FromAccount == accountToCheck);
            }

            decimal totalIn = toTransactions.Sum(t => t.Amount);
            decimal totalOut = fromTransactions.Sum(t => t.Amount);
            decimal currentBalance = totalIn - totalOut;

            return currentBalance >= amount;
        }

        private void DepositButton_Click(object sender, RoutedEventArgs e)
        {
            DirectDepositWindow depositWindow = new();
            depositWindow.ShowDialog();
        }

        private void WithdrawButton_Click(object sender, RoutedEventArgs e)
        {
            DirectWithdrawalWindow withdrawalWindow = new();
            withdrawalWindow.ShowDialog();
        }

        private void TransferButton_Click(object sender, RoutedEventArgs e)
        {
            DirectTransferWindow transferWindow = new();
            transferWindow.ShowDialog();
        }

        private void ViewHistoryButton_Click(object sender, RoutedEventArgs e)
        {
            TreasuryHistoryWindow historyWindow = new();
            historyWindow.ShowDialog();
        }

        private void ReportsButton_Click(object sender, RoutedEventArgs e)
        {
            TreasuryReportsPage reportsPage = new TreasuryReportsPage();
            reportsPage.Show();
        }

        private void EmployeeCommitmentButton_Click(object sender, RoutedEventArgs e)
        {
            EmployeeCommitmentWindow commitmentWindow = new();
            commitmentWindow.ShowDialog();
        }

        private void HomePage_Click(object sender, RoutedEventArgs e)
        {
            Window.GetWindow(this)?.Hide();
            HomePage homePage = new();
            homePage.Show();
            Window.GetWindow(this)?.Close();
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    "هل أنت متأكد من رغبتك في إغلاق التطبيق؟",
                    "تأكيد الخروج",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) is MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }
    }
}