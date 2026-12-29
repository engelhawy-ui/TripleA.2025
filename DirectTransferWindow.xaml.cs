using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    public partial class DirectTransferWindow : DirectMoneyWindowBase
    {
        private readonly AppDbContext _dbContext;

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
            _dbContext = AppDbContextFactory.Default.CreateDbContext();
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

        private async void SaveTransferButton_Click(object sender, RoutedEventArgs e) =>
            await RunSaveGuardedAsync(
                SaveTransferButton, CancelButton, SaveTransferCoreAsync);

        private async Task SaveTransferCoreAsync()
        {
            if (!ValidateAmountAndDate(
                    AmountTextBox, TransferDatePicker,
                    "التحويل", TransferDate))
                return;
            // التحقق من صحة المدخلات
            if (TransferAmount <= 0)
            {
                AppDialogs.Show("الرجاء إدخال مبلغ صحيح أكبر من الصفر.", "خطأ في الإدخال", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedFromAccount))
            {
                AppDialogs.Show("الرجاء تحديد حساب المصدر.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(SelectedToAccount))
            {
                AppDialogs.Show("الرجاء تحديد حساب الوجهة.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (SelectedFromAccount == SelectedToAccount)
            {
                AppDialogs.Show("لا يمكن التحويل بين نفس الحسابين.", "خطأ في التحويل", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                    AppDialogs.Show("الرجاء تحديد الموظف صاحب العهدة.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                employeeId = SelectedEmployee.Id;
                if (toCustody)
                    finalToAccount = $"عهدة {SelectedEmployee.Name.Trim()}";
                if (fromCustody)
                    finalFromAccount = $"عهدة {SelectedEmployee.Name.Trim()}";
            }

            // نقطة 8: تحويل فوق رصيد المصدر نفس باب السحب؛
            // يحتاج اعتماد صاحب صلاحية ApproveBalanceOverrun
            // بسبب مصنّف ومكتوب داخل الحد السالب الصلب، وإلا
            // رفض بلا حفظ. المصدر عهدة يُقاس برصيد صاحبها
            // بعينه (الاسم الحرفي) لا مجموع كل العهد، وحدّها
            // الصلب صفر.
            async Task<IReadOnlyList<OverrunCheck>> ComputeChecksAsync()
            {
                decimal balance =
                    await OverrunPolicyService
                        .GetExactAccountBalanceAsync(
                            _dbContext.TreasuryTransactions
                                .AsNoTracking(),
                            finalFromAccount);
                return new[]
                {
                    OverrunPolicyService.TreasuryCheck(
                        finalFromAccount, balance, TransferAmount,
                        OverrunPolicyService.TreasuryHardFloorFor(
                            finalFromAccount))
                };
            }
            var overrunChecks = await ComputeChecksAsync();
            var overrunApproval = OverrunApprovalDialog.TryApprove(
                this, overrunChecks, "التحويل المباشر");
            if (!overrunApproval.CanProceed)
                return;
            // إعادة حساب قبل الحفظ مباشرة: تغيّر الرصيد بعد
            // الاعتماد بما يزيد التجاوز أو يكسر الحد يلغي الاعتماد.
            if (!OverrunPolicyService.ApprovalStillCovers(
                    overrunChecks, await ComputeChecksAsync()))
            {
                AppDialogs.Show(
                    "تغيّر رصيد حساب المصدر بعد اعتماد التجاوز فلم يعد الاعتماد يغطي التحويل الحالي، لذلك لم يُحفظ التحويل. راجع الرصيد ثم احفظ من جديد.",
                    "تجاوز رصيد تغيّر", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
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
                // اعتماد التجاوز يُسجَّل في جدوله المستقل داخل
                // حفظ الحركة نفسه (نقطة 8): لا اعتماد يتيم
                // ولا تجاوز محفوظ بلا سجل اعتماد.
                OverrunApprovalService.AddToContext(
                    _dbContext, overrunApproval.Approval,
                    nameof(TreasuryTransaction));
                // سبب اعتماد التجاوز يدخل التدقيق في حفظ الحركة
                // نفسه؛ فشل التدقيق يفشل الحفظ كله.
                using var overrunAuditScope =
                    overrunApproval.AuditReason == null
                        ? null
                        : DataAuditService.BeginReasonScope(
                            overrunApproval.AuditReason);
                await ConcurrencyConflictPresenter.SaveChangesOrThrowArabicAsync(_dbContext);
                // إرسال إشعار بتحديث المعاملات لتحديث صفحة الخزينة الرئيسية
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();

                AppDialogs.Show(
                    overrunApproval.AuditReason == null
                        ? "تم حفظ التحويل بنجاح."
                        : "تم حفظ التحويل بنجاح — تجاوز معتمد مسجل بسببه في سجل التدقيق.",
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                this.Close(); // إغلاق النافذة بعد الحفظ الناجح
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ التحويل", ex.InnerException ?? ex);
            }
        }

        // حدث عند تغيير اختيار حساب الوجهة لتحديث ظهور حقل الموظف
        private void ToAccountComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // يتم تحديث خاصية EmployeeSelectionVisibility تلقائياً بفضل الـ binding في SelectedToAccount
            // ولكن يمكن إضافة منطق إضافي هنا إذا لزم الأمر.
        }
    }
}
