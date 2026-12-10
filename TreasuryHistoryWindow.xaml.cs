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
using System.Windows.Data;
using System.IO; // لتصدير Excel
using ClosedXML.Excel; // إضافة هذا الـ using لـ ClosedXML

namespace SimpleAccountingAppNew.Views
{
    public partial class TreasuryHistoryWindow : Window, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoReportsCenter(this);

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoHome(this);

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        private readonly AppDbContext _dbContext;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        // خصائص لربط حقول الفلاتر
        private DateTime? _fromDate;
        private DateTime? _toDate;
        private string? _selectedTransactionType;
        private string? _selectedAccount;
        private Employee? _selectedEmployee;
        private string? _descriptionSearchText;

        // خصائص لعرض الإجماليات
        private decimal _totalDeposits;
        private decimal _totalWithdrawals;
        private decimal _netMovement;
        private decimal _finalBalance;
        private decimal _custodyBalance;

        public DateTime? FromDate
        {
            get => _fromDate;
            set { _fromDate = value; OnPropertyChanged(); }
        }

        public DateTime? ToDate
        {
            get => _toDate;
            set { _toDate = value; OnPropertyChanged(); }
        }

        public string? SelectedTransactionType
        {
            get => _selectedTransactionType;
            set { _selectedTransactionType = value; OnPropertyChanged(); }
        }

        public string? SelectedAccount
        {
            get => _selectedAccount;
            set { _selectedAccount = value; OnPropertyChanged(); }
        }

        public Employee? SelectedEmployee
        {
            get => _selectedEmployee;
            set { _selectedEmployee = value; OnPropertyChanged(); }
        }

        public string? DescriptionSearchText
        {
            get => _descriptionSearchText;
            set { _descriptionSearchText = value; OnPropertyChanged(); }
        }

        public decimal TotalDeposits
        {
            get => _totalDeposits;
            set { _totalDeposits = value; OnPropertyChanged(); }
        }

        public decimal TotalWithdrawals
        {
            get => _totalWithdrawals;
            set { _totalWithdrawals = value; OnPropertyChanged(); }
        }

        public decimal NetMovement
        {
            get => _netMovement;
            set { _netMovement = value; OnPropertyChanged(); }
        }

        public decimal FinalBalance
        {
            get => _finalBalance;
            set { _finalBalance = value; OnPropertyChanged(); }
        }

        // عهد لدى الأفراد — مكوّن من رصيد الخزينة الرسمي، عمود تفصيل
        public decimal CustodyBalance
        {
            get => _custodyBalance;
            set { _custodyBalance = value; OnPropertyChanged(); }
        }

        // مجموعات البيانات للـ ComboBoxes والـ DataGrid
        public ObservableCollection<TreasuryTransaction> AllTransactions { get; set; } = new();
        public ObservableCollection<TreasuryTransaction> FilteredTransactions { get; set; } = new();
        public ObservableCollection<string> TransactionTypes { get; set; } = new();
        public ObservableCollection<string> TreasuryAccounts { get; set; } = new();
        public ObservableCollection<Employee> Employees { get; set; } = new();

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
        };

        public static string TypeDisplayName(TransactionType type) =>
            TypeNames.TryGetValue(type, out var name) ? name : type.ToString();

        // اتجاه الحركة حسب النوع — لإجماليات إيرادات/مصروفات الفترة فقط.
        // رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) من TreasuryBalanceService.
        private static bool IsTreasuryIncome(TransactionType type) =>
            type == TransactionType.Income ||
            type == TransactionType.Deposit ||
            type == TransactionType.CustomerPayment;

        private static bool IsTreasuryExpense(TransactionType type) =>
            type == TransactionType.Withdrawal ||
            type == TransactionType.Expense ||
            type == TransactionType.OfficeExpense ||
            type == TransactionType.PaySupplier ||
            type == TransactionType.IssueCommitment;

        public TreasuryHistoryWindow()
        {
            InitializeComponent();
            _dbContext = new AppDbContext();
            DataContext = this;

            // تهيئة قوائم الـ ComboBoxes
            LoadTransactionTypes();
            LoadTreasuryAccounts();

            Closed += (_, _) => _dbContext.Dispose();

            // تحميل البيانات ثم تطبيق الفلاتر — بالترتيب، لا بالتوازي
            // (كان الجدول يظهر فارغًا عند الفتح لأن الفلترة سبقت التحميل)
            _ = InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            await LoadEmployeesAsync();
            await LoadAllTransactionsAsync();
            ApplyFilters();
        }

        private void LoadTransactionTypes()
        {
            TransactionTypes.Add("الكل");
            foreach (var type in Enum.GetValues(typeof(TransactionType)).Cast<TransactionType>())
            {
                TransactionTypes.Add(TypeDisplayName(type));
            }
            SelectedTransactionType = "الكل";
        }

        private void LoadTreasuryAccounts()
        {
            TreasuryAccounts.Add("الكل");
            TreasuryAccounts.Add("كاش");
            TreasuryAccounts.Add("حساب بنكي");
            TreasuryAccounts.Add("محفظة");
            TreasuryAccounts.Add("عهدة");
            SelectedAccount = "الكل";
        }

        private async Task LoadEmployeesAsync()
        {
            Employees.Clear();
            Employees.Add(new Employee { Id = 0, Name = "الكل" });
            var employeesFromDb = await _dbContext.Employees.ToListAsync();
            foreach (var emp in employeesFromDb)
            {
                Employees.Add(emp);
            }
            SelectedEmployee = Employees.FirstOrDefault(e => e.Id == 0) ?? Employees.FirstOrDefault();
        }

        private async Task LoadAllTransactionsAsync()
        {
            AllTransactions.Clear();
            var transactions = await _dbContext.TreasuryTransactions
                                                .Include(t => t.Employee)
                                                .OrderBy(t => t.Date)
                                                .ToListAsync();
            foreach (var transaction in transactions)
            {
                AllTransactions.Add(transaction);
            }
        }

        private void ApplyFiltersButton_Click(object sender, RoutedEventArgs e)
        {
            ApplyFilters();
        }

        private void ClearFiltersButton_Click(object sender, RoutedEventArgs e)
        {
            // إعادة تعيين جميع الفلاتر
            FromDate = null;
            ToDate = null;
            SelectedTransactionType = "الكل";
            SelectedAccount = "الكل";
            SelectedEmployee = Employees.FirstOrDefault(e => e.Id == 0);
            DescriptionSearchText = string.Empty;

            ApplyFilters(); // تطبيق الفلاتر بعد المسح
        }

        private void ApplyFilters()
        {
            IEnumerable<TreasuryTransaction> query = AllTransactions;

            // تصفية حسب التاريخ
            if (FromDate.HasValue)
            {
                query = query.Where(t => t.Date.Date >= FromDate.Value.Date);
            }
            if (ToDate.HasValue)
            {
                query = query.Where(t => t.Date.Date <= ToDate.Value.Date);
            }

            // تصفية حسب نوع العملية
            if (SelectedTransactionType != "الكل" && !string.IsNullOrWhiteSpace(SelectedTransactionType))
            {
                query = query.Where(t => TypeDisplayName(t.Type) == SelectedTransactionType);
            }

            // تصفية حسب الحساب (من أو إلى)
            if (SelectedAccount != "الكل" && !string.IsNullOrWhiteSpace(SelectedAccount))
            {
                query = query.Where(t => (t.FromAccount != null && t.FromAccount == SelectedAccount) || (t.ToAccount != null && t.ToAccount == SelectedAccount));
            }

            // تصفية حسب الموظف
            if (SelectedEmployee != null && SelectedEmployee.Id != 0)
            {
                query = query.Where(t => t.EmployeeId == SelectedEmployee.Id);
            }

            // تصفية حسب الوصف
            if (!string.IsNullOrWhiteSpace(DescriptionSearchText))
            {
                query = query.Where(t => (t.Description != null && t.Description.Contains(DescriptionSearchText, StringComparison.OrdinalIgnoreCase)));
            }

            // ترتيب الحركات مرة أخرى بالتاريخ قبل حساب الرصيد التراكمي
            var orderedTransactions = query.OrderBy(t => t.Date).ToList();

            // حساب الرصيد التراكمي والإجماليات
            CalculateBalancesAndSummaries(orderedTransactions);
        }

        private void CalculateBalancesAndSummaries(List<TreasuryTransaction> transactions)
        {
            // «الرصيد بعد الحركة» = رصيد الخزينة الرسمي
            // (كاش+بنك+محفظة+عهد) بعد الحركة، محسوبًا على كل الحركات
            // بترتيبها الزمني حتى يظل صحيحًا حتى مع الفلاتر. التحويل
            // الداخلي بين حسابين رسميين لا يغيّره.
            decimal running = 0;
            foreach (var t in AllTransactions.OrderBy(t => t.Date).ThenBy(t => t.Id))
            {
                running += TreasuryBalanceService.OfficialDelta(t);
                t.BalanceAfterTransaction = running;
            }
            FinalBalance = running;
            CustodyBalance = TreasuryBalanceService.GetCustodyBalance(AllTransactions);

            FilteredTransactions.Clear();
            TotalDeposits = 0;
            TotalWithdrawals = 0;

            foreach (var transaction in transactions)
            {
                if (IsTreasuryIncome(transaction.Type))
                    TotalDeposits += transaction.Amount;
                else if (IsTreasuryExpense(transaction.Type))
                    TotalWithdrawals += transaction.Amount;

                FilteredTransactions.Add(transaction);
            }

            NetMovement = TotalDeposits - TotalWithdrawals;
        }

        private void BackToTreasuryButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using (var workbook = new XLWorkbook()) // استخدام ClosedXML
                {
                    var worksheet = workbook.Worksheets.Add("سجل حركات الخزينة");

                    // إضافة العناوين
                    worksheet.Cell(1, 1).Value = "ID";
                    worksheet.Cell(1, 2).Value = "التاريخ والوقت";
                    worksheet.Cell(1, 3).Value = "نوع العملية";
                    worksheet.Cell(1, 4).Value = "المبلغ";
                    worksheet.Cell(1, 5).Value = "من حساب";
                    worksheet.Cell(1, 6).Value = "إلى حساب";
                    worksheet.Cell(1, 7).Value = "الوصف/الملاحظات";
                    worksheet.Cell(1, 8).Value = "الموظف";
                    worksheet.Cell(1, 9).Value = "رصيد الخزينة الرسمي بعد الحركة (كاش+بنك+محفظة+عهد)";

                    // تعبئة البيانات
                    for (int i = 0; i < FilteredTransactions.Count; i++)
                    {
                        var transaction = FilteredTransactions[i];
                        worksheet.Cell(i + 2, 1).Value = transaction.Id;
                        worksheet.Cell(i + 2, 2).Value = transaction.Date.ToString("dd/MM/yyyy HH:mm");
                        worksheet.Cell(i + 2, 3).Value = TypeDisplayName(transaction.Type);
                        worksheet.Cell(i + 2, 4).Value = transaction.Amount;
                        worksheet.Cell(i + 2, 5).Value = transaction.FromAccount;
                        worksheet.Cell(i + 2, 6).Value = transaction.ToAccount;
                        worksheet.Cell(i + 2, 7).Value = transaction.Description;
                        worksheet.Cell(i + 2, 8).Value = transaction.Employee?.Name;
                        worksheet.Cell(i + 2, 9).Value = transaction.BalanceAfterTransaction;
                    }

                    // صف الإجماليات
                    int totalsRow = FilteredTransactions.Count + 2;
                    worksheet.Cell(totalsRow, 3).Value = "الإجمالي";
                    worksheet.Cell(totalsRow, 4).Value = NetMovement;
                    worksheet.Cell(totalsRow, 7).Value =
                        $"إيرادات الفترة (حسب النوع) {TotalDeposits:N2} - مصروفات الفترة (حسب النوع) {TotalWithdrawals:N2} - رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) {FinalBalance:N2} - منها عهد لدى الأفراد {CustodyBalance:N2}";
                    worksheet.Row(totalsRow).Style.Font.Bold = true;

                    // تنسيق الأعمدة
                    worksheet.ColumnsUsed().AdjustToContents();
                    worksheet.RightToLeft = true;

                    // حفظ الملف
                    var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                    {
                        FileName = "سجل_حركات_الخزينة",
                        DefaultExt = ".xlsx",
                        Filter = "Excel Files (*.xlsx)|*.xlsx|All files (*.*)|*.*"
                    };

                    bool? result = saveFileDialog.ShowDialog();
                    if (result == true)
                    {
                        workbook.SaveAs(saveFileDialog.FileName);
                        MessageBox.Show("تم تصدير البيانات إلى Excel بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تصدير البيانات: {ex.Message}", "خطأ في التصدير", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

    }
    // عرض نوع الحركة بالعربي في الجدول
    public class TransactionTypeNameConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return value is TransactionType type
                ? TreasuryHistoryWindow.TypeDisplayName(type)
                : value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

}
