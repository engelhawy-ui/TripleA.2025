using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using SimpleAccountingAppNew.Views.SiteManagement;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// مصروفات عقد خدمة/تراخيص (v1.3.00) [W3]: مصروفات مرتبطة بعقد الترخيص مباشرة بلا مرحلة،
    /// مع إجمالي المبالغ المدفوعة نيابةً عن العميل والقابلة للاسترداد في الترويسة.
    /// الإدخال/التعديل يتم عبر SiteExpenseWindow في وضع عقد الخدمة.
    /// </summary>
    public partial class ServiceExpensesWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteProjectExpenseService _expenseService;
        private readonly SupervisionFeeService _feeService;
        private readonly int _licenseContractId;

        public ServiceExpensesWindow(int licenseContractId, string? contractNumber = null)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _expenseService = new SiteProjectExpenseService(_context);
            _feeService = new SupervisionFeeService(_context);
            _licenseContractId = licenseContractId;

            ContractInfoText.Text = string.IsNullOrWhiteSpace(contractNumber)
                ? "مصروفات عقد تراخيص ورسومات"
                : $"مصروفات الخدمة — عقد تراخيص ورسومات {contractNumber}";

            Loaded += ServiceExpensesWindow_Loaded;
        }

        private async void ServiceExpensesWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadExpensesAsync();
        }

        private async Task LoadExpensesAsync()
        {
            try
            {
                // قيم جديدة دائمًا: نافذة الإدخال تحفظ عبر سياق آخر
                _context.ChangeTracker.Clear();

                var expenses = await _expenseService.GetLicenseContractExpensesAsync(_licenseContractId);
                ExpensesDataGrid.ItemsSource = expenses.Select(e => new ServiceExpenseRow
                {
                    Expense = e,
                    Date = e.Date,
                    Description = e.Description,
                    Category = e.Category,
                    KindDisplay = e.ExpenseKind == SiteExpenseKind.PassThrough ? "مبالغ نيابةً عن العميل" : "تكلفة خدمة",
                    PaidByDisplay = e.PaidBy == SiteExpensePaidBy.ClientDirect ? "العميل بنفسه" : "المكتب",
                    Amount = e.Amount,
                    PaymentMethod = e.PaymentMethod,
                    IncludeInFeeBase = e.IncludeInFeeBase
                }).ToList();

                var officePaid = expenses.Where(e => e.PaidBy != SiteExpensePaidBy.ClientDirect).Sum(e => e.Amount);
                var clientPaid = expenses.Where(e => e.PaidBy == SiteExpensePaidBy.ClientDirect).Sum(e => e.Amount);
                TotalsText.Text = $"إجمالي مصروفات العقد: {expenses.Sum(e => e.Amount):N2}  |  دفعه المكتب: {officePaid:N2}  |  دفعه العميل بنفسه: {clientPaid:N2}  |  عدد المصروفات: {expenses.Count}";

                var (paidOnBehalf, count) = await _feeService.GetLicenseContractRecoverableAsync(_licenseContractId);
                RecoverableText.Text = $"مدفوع نيابةً عن العميل وقابل للاسترداد (رسوم/طباعة/مشتريات دفعها المكتب): {paidOnBehalf:N2}  |  عدد البنود: {count}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل مصروفات الخدمة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void AddExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            var window = new SiteExpenseWindow(_licenseContractId, true) { Owner = this };
            if (window.ShowDialog() == true)
            {
                await LoadExpensesAsync();
            }
        }

        private async void EditExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (ExpensesDataGrid.SelectedItem is not ServiceExpenseRow selected)
            {
                MessageBox.Show("الرجاء اختيار مصروف للتعديل", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var window = new SiteExpenseWindow(_licenseContractId, true, selected.Expense) { Owner = this };
            if (window.ShowDialog() == true)
            {
                await LoadExpensesAsync();
            }
        }

        private async void DeleteExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (ExpensesDataGrid.SelectedItem is not ServiceExpenseRow selected)
            {
                MessageBox.Show("الرجاء اختيار مصروف للحذف", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = MessageBox.Show(
                $"هل أنت متأكد من حذف المصروف «{selected.Description}» بمبلغ {selected.Amount:N2}؟",
                "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;

            try
            {
                await _expenseService.DeleteExpenseAsync(selected.Expense.Id);
                MessageBox.Show("تم حذف المصروف بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadExpensesAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حذف المصروف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExpensesDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ExpensesDataGrid.SelectedItem is ServiceExpenseRow)
                EditExpenseButton_Click(sender, e);
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }

    /// <summary>صف عرض مصروف عقد خدمة.</summary>
    public class ServiceExpenseRow
    {
        public SiteProjectExpense Expense { get; set; } = null!;
        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string KindDisplay { get; set; } = string.Empty;
        public string PaidByDisplay { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string PaymentMethod { get; set; } = string.Empty;
        public bool IncludeInFeeBase { get; set; }
    }
}
