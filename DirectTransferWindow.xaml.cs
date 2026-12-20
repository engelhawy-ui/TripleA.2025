using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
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
    public partial class DirectTransferWindow : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _dbContext;
        private bool _isSaving;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        // خصائص لربط حقول الإدخال في الواجهة الأمامية
        private decimal _transferAmount;
        private DateTime _transferDate;
        private string? _selectedFromAccount;
        private string? _selectedToAccount;
        private string? _transferDescription;
        private Employee? _selectedEmployee; // للموظف عند التحويل لعهدة

        // خاصية للتحكم في ظهور حقل اختيار الموظف
        private Visibility _employeeSelectionVisibility = Visibility.Collapsed;

        public decimal TransferAmount
        {
            get => _transferAmount;
            set
            {
                if (_transferAmount != value)
                {
                    _transferAmount = value;
                    OnPropertyChanged();
                }
            }
        }

        public DateTime TransferDate
        {
            get => _transferDate;
            set
            {
                if (_transferDate != value)
                {
                    _transferDate = value;
                    OnPropertyChanged();
                }
            }
        }

        public string? SelectedFromAccount
        {
            get => _selectedFromAccount;
            set
            {
                if (_selectedFromAccount != value)
                {
                    _selectedFromAccount = value;
                    OnPropertyChanged();
                    UpdateEmployeeSelectionVisibility();
                }
            }
        }

        public string? SelectedToAccount
        {
            get => _selectedToAccount;
            set
            {
                if (_selectedToAccount != value)
                {
                    _selectedToAccount = value;
                    OnPropertyChanged();
                    UpdateEmployeeSelectionVisibility();
                }
            }
        }

        public string? TransferDescription
        {
            get => _transferDescription;
            set
            {
                if (_transferDescription != value)
                {
                    _transferDescription = value;
                    OnPropertyChanged();
                }
            }
        }

        public Employee? SelectedEmployee
        {
            get => _selectedEmployee;
            set
            {
                if (_selectedEmployee != value)
                {
                    _selectedEmployee = value;
                    OnPropertyChanged();
                }
            }
        }

        public Visibility EmployeeSelectionVisibility
        {
            get => _employeeSelectionVisibility;
            set
            {
                if (_employeeSelectionVisibility != value)
                {
                    _employeeSelectionVisibility = value;
                    OnPropertyChanged();
                }
            }
        }


        // قوائم لملء الـ ComboBoxes
        public ObservableCollection<string> TreasuryAccounts { get; set; } = new();
        public ObservableCollection<Employee> Employees { get; set; } = new(); // قائمة الموظفين

        public DirectTransferWindow()
        {
            InitializeComponent();
            _dbContext = new AppDbContext();
            this.DataContext = this;

            TransferDate = DateTime.Today; // تعيين التاريخ الافتراضي لليوم

            LoadTreasuryAccounts();
            LoadEmployees(); // تحميل قائمة الموظفين
        }

        private void LoadTreasuryAccounts()
        {
            TreasuryAccounts.Clear();
            TreasuryAccounts.Add("كاش");
            TreasuryAccounts.Add("حساب بنكي");
            TreasuryAccounts.Add("محفظة");
            TreasuryAccounts.Add("عهدة"); // يمكن التحويل من وإلى العهدة
            SelectedFromAccount = TreasuryAccounts.FirstOrDefault() ?? string.Empty;
            SelectedToAccount = TreasuryAccounts.Skip(1).FirstOrDefault() ?? string.Empty;
        }

        private void UpdateEmployeeSelectionVisibility() =>
            EmployeeSelectionVisibility =
                (SelectedFromAccount?.Contains("عهدة") == true ||
                 SelectedToAccount?.Contains("عهدة") == true)
                    ? Visibility.Visible : Visibility.Collapsed;

        private async void LoadEmployees()
        {
            try
            {
                Employees.Clear();
                var employees = await _dbContext.Employees.Where(e => e.Status == EmployeeStatus.Active || e.Status == EmployeeStatus.OnLeave).OrderBy(e => e.Name).ToListAsync(); // النشطون فقط
                foreach (var emp in employees)
                {
                    Employees.Add(emp);
                }
                // لا موظف وهمي: إن لم يوجد موظف نشط يبقى الاختيار فارغًا
                // ويُمنع تحويل العهدة حتى يُختار موظف حقيقي بمعرفه (بند 19)
                SelectedEmployee = Employees.FirstOrDefault();
            }
            catch (Exception ex)
            {
                SelectedEmployee = null;
                ArabicError.Show(null, "تحميل الموظفين لتحويل العهدة", ex.InnerException ?? ex);
            }
        }

        private async void SaveTransferButton_Click(object sender, RoutedEventArgs e)
        {
            // حارس الانشغال يُضبط قبل أي await (فحص الرصيد مثلًا)
            // ويُصفَّر في finally، مع تعطيل زري الحفظ والإلغاء
            // أثناء الحفظ فلا يُحفظ مرتين ولا تُغلق النافذة منتصفه
            if (_isSaving) return;
            _isSaving = true;
            SaveTransferButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            try
            {
                await SaveTransferCoreAsync();
            }
            finally
            {
                _isSaving = false;
                SaveTransferButton.IsEnabled = true;
                CancelButton.IsEnabled = true;
            }
        }

        private async Task SaveTransferCoreAsync()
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
            if (TransferDatePicker.SelectedDate == null
                || Validation.GetHasError(TransferDatePicker))
            {
                MessageBox.Show("خانة تاريخ التحويل فارغة أو غير صحيحة؛ أدخل التاريخ قبل الحفظ حتى لا يُحفظ بتاريخ سابق.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                TransferDatePicker.Focus();
                return;
            }
            if (TransferDate.Date > DateTime.Today &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask("التاريخ المختار في المستقبل. هل تريد المتابعة؟", "تأكيد التاريخ"))
                return;
            // التحقق من صحة المدخلات
            if (TransferAmount <= 0)
            {
                MessageBox.Show("الرجاء إدخال مبلغ صحيح أكبر من الصفر.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedFromAccount))
            {
                MessageBox.Show("الرجاء تحديد حساب المصدر.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedToAccount))
            {
                MessageBox.Show("الرجاء تحديد حساب الوجهة.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (SelectedFromAccount == SelectedToAccount)
            {
                MessageBox.Show("لا يمكن التحويل بين نفس الحسابين.", "خطأ في التحويل", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // العهدة تُربط بالموظف بمعرفه لا بمطابقة الاسم (بند 19):
            // إصدار عهدة إليه أو تصفية/إرجاع منها كلاهما يحمل معرفه،
            // وتحويل بلا عهدة لا يحمل معرف موظف مخترعًا.
            string finalFromAccount = SelectedFromAccount;
            string finalToAccount = SelectedToAccount;
            int? employeeId = null;
            bool fromCustody = SelectedFromAccount != null && SelectedFromAccount.Contains("عهدة");
            bool toCustody = SelectedToAccount != null && SelectedToAccount.Contains("عهدة");

            if (fromCustody || toCustody)
            {
                if (SelectedEmployee == null)
                {
                    MessageBox.Show("الرجاء تحديد الموظف صاحب العهدة.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                employeeId = SelectedEmployee.Id;
                if (toCustody)
                    finalToAccount = $"عهدة {SelectedEmployee.Name.Trim()}";
                if (fromCustody)
                    finalFromAccount = $"عهدة {SelectedEmployee.Name.Trim()}";
            }

            // تحذير عند عدم كفاية الرصيد مع إمكانية المتابعة (الأرصدة قد تكون سالبة تاريخيًا)
            decimal currentBalance = await GetAccountBalance(SelectedFromAccount);
            if (currentBalance < TransferAmount &&
                !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"رصيد حساب {SelectedFromAccount} الحالي {currentBalance:N2} ج.م وهو أقل من مبلغ التحويل، وسيصبح الرصيد {currentBalance - TransferAmount:N2} ج.م. هل تريد المتابعة؟", "رصيد غير كافٍ"))
            {
                return;
            }

            // إنشاء معاملة تحويل
            var newTransaction = new TreasuryTransaction
            {
                Amount = TransferAmount,
                Date = TransferDate,
                Type = TransactionType.Transfer,
                FromAccount = finalFromAccount,
                ToAccount = finalToAccount,
                Description = TransferDescription,
                EmployeeId = employeeId,
                CreatedByUserId = CurrentUser.LoggedInUser?.Id,        // ✅ جديد
                CreatedByUsername = CurrentUser.LoggedInUser?.Username  // ✅ جديد
            };
            _dbContext.TreasuryTransactions.Add(newTransaction);

            try
            {
                await _dbContext.SaveChangesAsync();
                // إرسال إشعار بتحديث المعاملات لتحديث صفحة الخزينة الرئيسية
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();

                MessageBox.Show("تم حفظ التحويل بنجاح.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                this.Close(); // إغلاق النافذة بعد الحفظ الناجح
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ التحويل", ex.InnerException ?? ex);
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

        // حدث عند تغيير اختيار حساب الوجهة لتحديث ظهور حقل الموظف
        private void ToAccountComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // يتم تحديث خاصية EmployeeSelectionVisibility تلقائياً بفضل الـ binding في SelectedToAccount
            // ولكن يمكن إضافة منطق إضافي هنا إذا لزم الأمر.
        }
    }
}
