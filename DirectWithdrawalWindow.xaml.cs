using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleAccountingAppNew.Views
{
    public partial class DirectWithdrawalWindow : Window, INotifyPropertyChanged
    {
        // هذا هو تعريف _dbContext. تأكد من وجوده هنا.
        private readonly AppDbContext _dbContext;
        private bool _isSaving;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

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
            _dbContext = new AppDbContext();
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

        private async void SaveWithdrawalButton_Click(object sender, RoutedEventArgs e)
        {
            // حارس الانشغال يُضبط قبل أي await (فحص الرصيد مثلًا)
            // ويُصفَّر في finally، مع تعطيل زري الحفظ والإلغاء
            // أثناء الحفظ فلا يُحفظ مرتين ولا تُغلق النافذة منتصفه
            if (_isSaving) return;
            _isSaving = true;
            SaveWithdrawalButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            try
            {
                await SaveWithdrawalCoreAsync();
            }
            finally
            {
                _isSaving = false;
                SaveWithdrawalButton.IsEnabled = true;
                CancelButton.IsEnabled = true;
            }
        }

        private async Task SaveWithdrawalCoreAsync()
        {
            // مسح خانة مربوطة لا يصفّر القيمة في النموذج (المبلغ
            // decimal والتاريخ DateTime غير قابلين للفراغ) فيبقى
            // الرقم/التاريخ القديم: افحص نص الخانة وSelectedDate
            // الفعليين قبل أي حفظ حتى لا تُحفظ قيمة سابقة صامتة
            if (string.IsNullOrWhiteSpace(AmountTextBox.Text)
                || Validation.GetHasError(AmountTextBox))
            {
                MessageBox.Show("خانة المبلغ فارغة أو غير صحيحة؛ أدخل المبلغ قبل الحفظ حتى لا يُحفظ بمبلغ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                AmountTextBox.Focus();
                return;
            }
            if (WithdrawalDatePicker.SelectedDate == null
                || Validation.GetHasError(WithdrawalDatePicker))
            {
                MessageBox.Show("خانة تاريخ السحب فارغة أو غير صحيحة؛ أدخل التاريخ قبل الحفظ حتى لا يُحفظ بتاريخ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                WithdrawalDatePicker.Focus();
                return;
            }
            if (WithdrawalDate.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
                return;
            // التحقق من صحة المدخلات
            if (WithdrawalAmount <= 0)
            {
                MessageBox.Show("الرجاء إدخال مبلغ صحيح أكبر من الصفر.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedTreasuryAccount))
            {
                MessageBox.Show("الرجاء تحديد حساب المصدر (حساب الخزينة).", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedWithdrawalDestination))
            {
                MessageBox.Show("الرجاء تحديد وجهة السحب.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // تحذير عند عدم كفاية الرصيد مع إمكانية المتابعة (الأرصدة قد تكون سالبة تاريخيًا)
            decimal currentBalance = await GetAccountBalance(SelectedTreasuryAccount);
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

                MessageBox.Show("تم حفظ السحب بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                this.Close(); // إغلاق النافذة بعد الحفظ الناجح
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ السحب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close(); // إغلاق النافذة دون حفظ
        }



        // دالة للتحقق من أن الإدخال في مربع النص للمبلغ هو رقم فقط
        private void AmountTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(c => char.IsDigit(c) || (c == '.' && !((TextBox)sender).Text.Contains('.')));
        }

        // دالة التحقق من الرصيد (مقتبسة من TreasuryPage.xaml.cs)
        // تأكد أن هذه الدالة موجودة داخل أقواس الكلاس DirectWithdrawalWindow
        private async Task<decimal> GetAccountBalance(string accountToCheck)
        {
            IQueryable<TreasuryTransaction> toTransactions;
            IQueryable<TreasuryTransaction> fromTransactions;

            if (accountToCheck.Contains("عهدة"))
            {
                toTransactions = _dbContext.TreasuryTransactions.Where(t => t.ToAccount != null && t.ToAccount.Contains("عهدة"));
                fromTransactions = _dbContext.TreasuryTransactions.Where(t => t.FromAccount != null && t.FromAccount.Contains("عهدة"));
            }
            else
            {
                toTransactions = _dbContext.TreasuryTransactions.Where(t => t.ToAccount == accountToCheck);
                fromTransactions = _dbContext.TreasuryTransactions.Where(t => t.FromAccount == accountToCheck);
            }

            decimal totalIn = await toTransactions.SumAsync(t => t.Amount);
            decimal totalOut = await fromTransactions.SumAsync(t => t.Amount);
            decimal currentBalance = totalIn - totalOut;

            return currentBalance;
        }
    }
}
