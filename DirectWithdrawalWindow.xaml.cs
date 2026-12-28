using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.Windows;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    public partial class DirectWithdrawalWindow : DirectMoneyWindowBase
    {
        private readonly AppDbContext _dbContext;

        // خصائص لربط حقول الإدخال في الواجهة الأمامية
        private decimal _withdrawalAmount;
        private DateTime _withdrawalDate;
        private string? _selectedTreasuryAccount; // الحساب الذي سيتم السحب منه
        private string? _selectedWithdrawalDestination; // وجهة السحب
        private string? _withdrawalDescription;

        public decimal WithdrawalAmount
        {
            get => _withdrawalAmount;
            set
            {
                if (_withdrawalAmount != value)
                {
                    _withdrawalAmount = value;
                    OnPropertyChanged();
                }
            }
        }

        public DateTime WithdrawalDate
        {
            get => _withdrawalDate;
            set
            {
                if (_withdrawalDate != value)
                {
                    _withdrawalDate = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? SelectedTreasuryAccount
        {
            get => _selectedTreasuryAccount;
            set
            {
                if (_selectedTreasuryAccount != value)
                {
                    _selectedTreasuryAccount = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? SelectedWithdrawalDestination
        {
            get => _selectedWithdrawalDestination;
            set
            {
                if (_selectedWithdrawalDestination != value)
                {
                    _selectedWithdrawalDestination = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? WithdrawalDescription
        {
            get => _withdrawalDescription;
            set
            {
                if (_withdrawalDescription != value)
                {
                    _withdrawalDescription = value;
                    OnPropertyChanged();
                }
            }
        }

        // قوائم لملء الـ ComboBoxes
        public ObservableCollection<string> TreasuryAccounts { get; set; } = new();
        public ObservableCollection<string> WithdrawalDestinations { get; set; } = new();

        public DirectWithdrawalWindow()
        {
            InitializeComponent();
            // هذا هو تهيئة _dbContext. تأكد من وجوده هنا.
            _dbContext = AppDbContextFactory.Default.CreateDbContext();
            this.DataContext = this;

            WithdrawalDate = DateTime.Today; // تعيين التاريخ الافتراضي لليوم

            LoadTreasuryAccounts();
            LoadWithdrawalDestinations();
        }

        private void LoadTreasuryAccounts()
        {
            TreasuryAccounts.Clear();
            TreasuryAccounts.Add("كاش");
            TreasuryAccounts.Add("حساب بنكي");
            TreasuryAccounts.Add("محفظة");
            TreasuryAccounts.Add("عهدة"); // يمكن السحب من العهدة أيضاً
            // معالجة Nullability: إذا كانت القائمة فارغة، قم بتعيين قيمة افتراضية غير null
            SelectedTreasuryAccount = TreasuryAccounts.FirstOrDefault() ?? string.Empty;
        }

        private void LoadWithdrawalDestinations()
        {
            WithdrawalDestinations.Clear();
            WithdrawalDestinations.Add("مصروفات شخصية للمالك");
            WithdrawalDestinations.Add("سداد قرض");
            WithdrawalDestinations.Add("مصروفات نثرية");
            WithdrawalDestinations.Add("تحويل خارجي");
            WithdrawalDestinations.Add("أخرى");
            SelectedWithdrawalDestination = WithdrawalDestinations.FirstOrDefault() ?? string.Empty;
        }

        private async void SaveWithdrawalButton_Click(object sender, RoutedEventArgs e) =>
            await RunSaveGuardedAsync(
                SaveWithdrawalButton, CancelButton, SaveWithdrawalCoreAsync);

        private async Task SaveWithdrawalCoreAsync()
        {
            if (!ValidateAmountAndDate(
                    AmountTextBox, WithdrawalDatePicker,
                    "السحب", WithdrawalDate))
                return;
            // التحقق من صحة المدخلات
            if (WithdrawalAmount <= 0)
            {
                AppDialogs.Show("الرجاء إدخال مبلغ صحيح أكبر من الصفر.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedTreasuryAccount))
            {
                AppDialogs.Show("الرجاء تحديد حساب المصدر (حساب الخزينة).", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedWithdrawalDestination))
            {
                AppDialogs.Show("الرجاء تحديد وجهة السحب.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // تحذير عند عدم كفاية الرصيد مع إمكانية المتابعة (الأرصدة قد تكون سالبة تاريخيًا)
            decimal currentBalance = await GetAccountBalance(_dbContext.TreasuryTransactions, SelectedTreasuryAccount);
            if (currentBalance < WithdrawalAmount &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"رصيد حساب {SelectedTreasuryAccount} الحالي {currentBalance:N2} ج.م وهو أقل من مبلغ السحب، وسيصبح الرصيد {currentBalance - WithdrawalAmount:N2} ج.م. هل تريد المتابعة؟", "رصيد غير كافٍ"))
            {
                return;
            }

            // إنشاء معاملة سحب
            var newTransaction = new TreasuryTransaction
            {
                Amount = WithdrawalAmount,
                Date = WithdrawalDate,
                Type = TransactionType.Withdrawal,
                FromAccount = SelectedTreasuryAccount,
                ToAccount = SelectedWithdrawalDestination,
                Description = WithdrawalDescription,
                EmployeeId = CurrentUser.LoggedInUser?.EmployeeId ?? 1,
                CreatedByUserId = CurrentUser.LoggedInUser?.Id,        // ✅ جديد
                CreatedByUsername = CurrentUser.LoggedInUser?.Username  // ✅ جديد
            };
            _dbContext.TreasuryTransactions.Add(newTransaction);

            try
            {
                await _dbContext.SaveChangesAsync();
                // إرسال إشعار بتحديث المعاملات لتحديث صفحة الخزينة الرئيسية
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();

                AppDialogs.Show("تم حفظ السحب بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                this.Close(); // إغلاق النافذة بعد الحفظ الناجح
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ السحب", ex.InnerException ?? ex);
            }
        }

    }
}
