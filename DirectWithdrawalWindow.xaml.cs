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

            // نقطة 8: سحب فوق الرصيد ليس تحذير متابعة؛ يحتاج
            // اعتماد صاحب صلاحية ApproveBalanceOverrun بسبب
            // مصنّف ومكتوب داخل الحد السالب الصلب (عهدة صفر)،
            // وإلا رفض بلا حفظ. حساب «عهدة» هنا مجموع العهد
            // كما كان (النافذة لا تختار صاحب عهدة بعينه).
            async Task<IReadOnlyList<OverrunCheck>> ComputeChecksAsync()
            {
                decimal balance = await GetAccountBalance(
                    _dbContext.TreasuryTransactions,
                    SelectedTreasuryAccount);
                return new[]
                {
                    OverrunPolicyService.TreasuryCheck(
                        SelectedTreasuryAccount, balance,
                        WithdrawalAmount,
                        OverrunPolicyService.TreasuryHardFloorFor(
                            SelectedTreasuryAccount))
                };
            }
            var overrunChecks = await ComputeChecksAsync();
            var overrunApproval = OverrunApprovalDialog.TryApprove(
                this, overrunChecks, "السحب المباشر");
            if (!overrunApproval.CanProceed)
                return;
            // إعادة حساب قبل الحفظ مباشرة: تغيّر الرصيد بعد
            // الاعتماد بما يزيد التجاوز أو يكسر الحد يلغي الاعتماد.
            if (!OverrunPolicyService.ApprovalStillCovers(
                    overrunChecks, await ComputeChecksAsync()))
            {
                AppDialogs.Show(
                    "تغيّر رصيد الحساب بعد اعتماد التجاوز فلم يعد الاعتماد يغطي السحب الحالي، لذلك لم يُحفظ السحب. راجع الرصيد ثم احفظ من جديد.",
                    "تجاوز رصيد تغيّر", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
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
                        ? "تم حفظ السحب بنجاح."
                        : "تم حفظ السحب بنجاح — تجاوز معتمد مسجل بسببه في سجل التدقيق.",
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                this.Close(); // إغلاق النافذة بعد الحفظ الناجح
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ السحب", ex.InnerException ?? ex);
            }
        }

    }
}
