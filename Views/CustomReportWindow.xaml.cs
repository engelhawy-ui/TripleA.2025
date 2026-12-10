using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    public partial class CustomReportWindow : Window, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoReportsCenter(this);

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.GoHome(this);

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        private readonly AppDbContext _context;
        private ObservableCollection<TransactionViewModel> _reportData = new();

        public ObservableCollection<TransactionViewModel> ReportData
        {
            get => _reportData;
            set
            {
                _reportData = value;
                OnPropertyChanged();
            }
        }

        public CustomReportWindow()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            DataContext = this;

            // Set default dates
            FromDateDatePicker.SelectedDate = DateTime.Today.AddDays(-30);
            ToDateDatePicker.SelectedDate = DateTime.Today;

            // Set default selections
            ReportTypeComboBox.SelectedIndex = 0;
            AccountComboBox.SelectedIndex = 0;
            CategoryComboBox.SelectedIndex = 0;

            // Load initial data
            LoadData();

            this.Closing += (s, e) => DbContextManager.DisposeSharedContext();
        }

        private void LoadData()
        {
            GenerateReport(showMessage: false);
        }

        private TransactionViewModel ConvertToViewModel(TreasuryTransaction transaction)
        {
            var viewModel = new TransactionViewModel
            {
                Date = transaction.Date,
                Description = transaction.Description ?? "",
                FromAccount = transaction.FromAccount ?? "",
                ToAccount = transaction.ToAccount ?? "",
                Category = GetTransactionCategory(transaction),
                Amount = Math.Abs(transaction.Amount), // Always show positive amount
                Type = GetTransactionType(transaction),
                IsExpense = GetTransactionType(transaction) == "مصروف"
            };
            return viewModel;
        }

        private static bool IsIncomeType(TransactionType type) =>
            type == TransactionType.Income ||
            type == TransactionType.Deposit ||
            type == TransactionType.CustomerPayment;

        private static bool IsExpenseType(TransactionType type) =>
            type == TransactionType.Expense ||
            type == TransactionType.Withdrawal ||
            type == TransactionType.OfficeExpense ||
            type == TransactionType.PaySupplier ||
            type == TransactionType.IssueCommitment;

        private string GetTransactionCategory(TreasuryTransaction transaction)
        {
            // اسم النوع بالعربي كما هو معرّف في TransactionType
            var field = typeof(TransactionType).GetField(transaction.Type.ToString());
            var display = field?.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.DisplayAttribute), false)
                .FirstOrDefault() as System.ComponentModel.DataAnnotations.DisplayAttribute;
            return display?.Name ?? transaction.Type.ToString();
        }

        private string GetTransactionType(TreasuryTransaction transaction)
        {
            if (IsIncomeType(transaction.Type)) return "إيراد";
            if (IsExpenseType(transaction.Type)) return "مصروف";
            return "تحويل"; // تحويلات داخلية: لا تدخل في الإيرادات ولا المصروفات
        }

        private void GenerateReportButton_Click(object sender, RoutedEventArgs e)
        {
            GenerateReport(showMessage: true);
        }

        private void GenerateReport(bool showMessage)
        {
            try
            {
                if (!FromDateDatePicker.SelectedDate.HasValue || !ToDateDatePicker.SelectedDate.HasValue)
                {
                    MessageBox.Show("الرجاء تحديد التاريخين", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var fromDate = FromDateDatePicker.SelectedDate.Value;
                var toDate = ToDateDatePicker.SelectedDate.Value.Date.AddDays(1).AddTicks(-1);

                // Get base transactions
                var transactions = _context.TreasuryTransactions.AsQueryable();

                // Apply date filter
                transactions = transactions.Where(t => t.Date >= fromDate && t.Date <= toDate);

                // Apply account filter
                var selectedAccount = AccountComboBox.SelectedItem as ComboBoxItem;
                if (selectedAccount != null && selectedAccount.Content?.ToString() != "جميع الحسابات")
                {
                    var accountName = selectedAccount.Content?.ToString();
                    transactions = transactions.Where(t => 
                        (t.FromAccount != null && t.FromAccount.Contains(accountName)) || 
                        (t.ToAccount != null && t.ToAccount.Contains(accountName)));
                }

                // Category filter is applied client-side below (EF cannot
                // translate the local classification method).
                var selectedCategory = (CategoryComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString();

                // Apply report type filter using client-side filtering
                var reportTypeComboBox = ReportTypeComboBox.SelectedItem as ComboBoxItem;
                var reportType = reportTypeComboBox?.Content.ToString() ?? "تقرير عام";

                // Load all data first for client-side filtering
                var allTransactions = transactions.OrderBy(t => t.Date).ToList();

                // Apply client-side filtering based on report type
                var transactionList = new List<TreasuryTransaction>();
                foreach (var transaction in allTransactions)
                {
                    var transactionType = GetTransactionType(transaction);

                    // Filter based on category selection
                    if (selectedCategory == "إيرادات" && transactionType != "إيراد")
                        continue;
                    if (selectedCategory == "مصروفات" && transactionType != "مصروف")
                        continue;
                    if (selectedCategory == "تحويلات" && transactionType != "تحويل")
                        continue;

                    // Filter based on report type
                    if (reportType.Contains("إيرادات") && transactionType != "إيراد")
                        continue; // Skip expenses
                    else if (reportType.Contains("مصروفات") && transactionType != "مصروف")
                        continue; // Skip incomes
                    else
                    {
                        // General report - include all transactions
                        transactionList.Add(transaction);
                    }
                }

                ReportData.Clear();
                decimal runningBalance = 0;
                foreach (var transaction in transactionList)
                {
                    var viewModel = ConvertToViewModel(transaction);
                    
                    // Calculate running balance (internal transfers don't move it)
                    if (viewModel.Type == "إيراد")
                        runningBalance += viewModel.Amount;
                    else if (viewModel.Type == "مصروف")
                        runningBalance -= viewModel.Amount;
                    
                    viewModel.Balance = runningBalance;
                    ReportData.Add(viewModel);
                }

                ReportDataGrid.ItemsSource = ReportData;
                UpdateSummary();
                
                if (showMessage)
                    MessageBox.Show($"تم إنشاء التقرير بنجاح!\nعدد السجلات: {ReportData.Count}", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UpdateSummary()
        {
            var income = ReportData.Where(x => x.Type == "إيراد").Sum(x => x.Amount);
            var expense = ReportData.Where(x => x.Type == "مصروف").Sum(x => x.Amount);
            var netMovement = income - expense;

            TotalIncomeText.Text = $"{income:N2} ج.م";
            TotalExpenseText.Text = $"{expense:N2} ج.م";
            NetMovementText.Text = $"{netMovement:N2} ج.م";
            TransactionCountText.Text = ReportData.Count.ToString();
        }

        private void PrintReportButton_Click(object sender, RoutedEventArgs e)
        {
            if (ReportData.Count == 0)
            {
                MessageBox.Show("لا توجد بيانات للطباعة", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Prepare data for professional report
                var headers = new[] { "التاريخ", "الوصف", "الحساب من", "الحساب إلى", "النوع", "التصنيف", "المبلغ", "الرصيد التراكمي" };
                var data = new List<string[]>();

                foreach (var item in ReportData)
                {
                    data.Add(new[]
                    {
                        item.Date.ToString("dd/MM/yyyy"),
                        item.Description,
                        item.FromAccount,
                        item.ToAccount,
                        item.Type,
                        item.Category,
                        (item.Type == "مصروف" ? "-" : "") + item.Amount.ToString("N2"),
                        item.Balance.ToString("N2")
                    });
                }

                // Create professional report
                var reportTitle = $"تقرير مخصص - {(ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "تقرير عام"}";
                var periodText = $"الفترة: {FromDateDatePicker.SelectedDate:dd/MM/yyyy} - {ToDateDatePicker.SelectedDate:dd/MM/yyyy}";

                var summary = $"إجمالي الإيرادات: {TotalIncomeText.Text}\n" +
                             $"إجمالي المصروفات: {TotalExpenseText.Text}\n" +
                             $"صافي الحركة: {NetMovementText.Text}\n" +
                             $"عدد العمليات: {TransactionCountText.Text}\n" +
                             periodText;

                var reportContent = ProfessionalReportPrinter.FormatProfessionalReport(reportTitle, headers, data.ToArray(), summary);

                // Print with professional formatting
                ProfessionalReportPrinter.PrintProfessionalReport(reportTitle, reportContent, "CustomReport");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الطباعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportExcelButton_Click(object sender, RoutedEventArgs e)
        {
            if (ReportData.Count == 0)
            {
                MessageBox.Show("لا توجد بيانات للتصدير", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "Excel files (*.xlsx)|*.xlsx",
                    FileName = $"تقرير_مخصص_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx"
                };
                if (saveFileDialog.ShowDialog() != true) return;

                using var workbook = new ClosedXML.Excel.XLWorkbook();
                var sheet = workbook.Worksheets.Add("تقرير مخصص");
                sheet.RightToLeft = true;

                var reportTitle = $"تقرير مخصص - {(ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "تقرير عام"}";
                sheet.Cell(1, 1).Value = reportTitle;
                sheet.Cell(1, 1).Style.Font.Bold = true;
                sheet.Cell(1, 1).Style.Font.FontSize = 14;
                sheet.Cell(2, 1).Value = $"الفترة: {FromDateDatePicker.SelectedDate:dd/MM/yyyy} - {ToDateDatePicker.SelectedDate:dd/MM/yyyy}";
                sheet.Cell(3, 1).Value = $"إجمالي الإيرادات: {TotalIncomeText.Text} | إجمالي المصروفات: {TotalExpenseText.Text} | صافي الحركة: {NetMovementText.Text} | عدد العمليات: {TransactionCountText.Text}";

                var headers = new[] { "التاريخ", "الوصف", "من حساب", "إلى حساب", "النوع", "التصنيف", "المبلغ", "الرصيد التراكمي" };
                const int headerRow = 5;
                for (int i = 0; i < headers.Length; i++)
                {
                    var cell = sheet.Cell(headerRow, i + 1);
                    cell.Value = headers[i];
                    cell.Style.Font.Bold = true;
                    cell.Style.Font.FontColor = ClosedXML.Excel.XLColor.White;
                    cell.Style.Fill.BackgroundColor = ClosedXML.Excel.XLColor.FromHtml("#34495E");
                    cell.Style.Alignment.Horizontal = ClosedXML.Excel.XLAlignmentHorizontalValues.Center;
                }

                int row = headerRow + 1;
                foreach (var item in ReportData)
                {
                    sheet.Cell(row, 1).Value = item.Date;
                    sheet.Cell(row, 1).Style.NumberFormat.Format = "dd/MM/yyyy";
                    sheet.Cell(row, 2).Value = item.Description;
                    sheet.Cell(row, 3).Value = item.FromAccount;
                    sheet.Cell(row, 4).Value = item.ToAccount;
                    sheet.Cell(row, 5).Value = item.Type;
                    sheet.Cell(row, 6).Value = item.Category;
                    sheet.Cell(row, 7).Value = item.Type == "مصروف" ? -item.Amount : item.Amount;
                    sheet.Cell(row, 7).Style.NumberFormat.Format = "#,##0.00";
                    sheet.Cell(row, 7).Style.Font.FontColor = item.Type == "إيراد"
                        ? ClosedXML.Excel.XLColor.FromHtml("#27AE60")
                        : item.Type == "مصروف"
                            ? ClosedXML.Excel.XLColor.FromHtml("#E74C3C")
                            : ClosedXML.Excel.XLColor.FromHtml("#2C3E50");
                    sheet.Cell(row, 8).Value = item.Balance;
                    sheet.Cell(row, 8).Style.NumberFormat.Format = "#,##0.00";
                    sheet.Cell(row, 8).Style.Font.Bold = true;
                    row++;
                }

                sheet.Columns().AdjustToContents();
                workbook.SaveAs(saveFileDialog.FileName);
                MessageBox.Show("تم تصدير التقرير بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            FromDateDatePicker.SelectedDate = DateTime.Today.AddDays(-30);
            ToDateDatePicker.SelectedDate = DateTime.Today;
            ReportTypeComboBox.SelectedIndex = 0;
            AccountComboBox.SelectedIndex = 0;
            CategoryComboBox.SelectedIndex = 0;

            LoadData();
        }


        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged(string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class TransactionViewModel
    {
        public DateTime Date { get; set; }
        public string Description { get; set; } = "";
        public string FromAccount { get; set; } = "";
        public string ToAccount { get; set; } = "";
        public string Category { get; set; } = "";
        public decimal Amount { get; set; }
        public string Type { get; set; } = "";
        public bool IsExpense { get; set; }
        public decimal Balance { get; set; }
    }
}
