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
            _context = new AppDbContext();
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
        }

        private void LoadData()
        {
            try
            {
                var transactions = _context.TreasuryTransactions
                    .OrderByDescending(t => t.Date)
                    .Take(100) // Load last 100 transactions
                    .ToList();

                ReportData.Clear();
                foreach (var transaction in transactions)
                {
                    ReportData.Add(ConvertToViewModel(transaction));
                }

                ReportDataGrid.ItemsSource = ReportData;
                UpdateSummary();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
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

        private string GetTransactionCategory(TreasuryTransaction transaction)
        {
            if (transaction.FromAccount != null && transaction.ToAccount != null)
                return "تحويل";
            else if (transaction.ToAccount != null && (transaction.ToAccount.Contains("كاش") || transaction.ToAccount.Contains("بنك") || transaction.ToAccount.Contains("محفظة")))
                return "إيداع";
            else
                return "سحب";
        }

        private string GetTransactionType(TreasuryTransaction transaction)
        {
            var category = GetTransactionCategory(transaction);
            // Fix: "مصروفات" should be negative amounts (outgoing), "إيرادات" should be positive amounts (incoming)
            return category == "إيداع" ? "إيراد" : "مصروف";
        }

        private void GenerateReportButton_Click(object sender, RoutedEventArgs e)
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

                // Apply category filter
                var selectedCategory = CategoryComboBox.SelectedItem as ComboBoxItem;
                if (selectedCategory != null && selectedCategory.Content?.ToString() != "جميع التصنيفات")
                {
                    var category = selectedCategory.Content?.ToString();
                    transactions = transactions.Where(t => GetTransactionCategory(t) == category);
                }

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
                    var category = GetTransactionCategory(transaction);
                    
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
                    
                    // Calculate running balance
                    if (viewModel.Type == "إيراد")
                        runningBalance += viewModel.Amount;
                    else
                        runningBalance -= viewModel.Amount;
                    
                    viewModel.Balance = runningBalance;
                    ReportData.Add(viewModel);
                }

                ReportDataGrid.ItemsSource = ReportData;
                UpdateSummary();
                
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
                var headers = new[] { "التاريخ", "الوصف", "الحساب من", "الحساب إلى", "التصنيف", "المبلغ", "الرصيد" };
                var data = new List<string[]>();

                foreach (var item in ReportData)
                {
                    data.Add(new[]
                    {
                        item.Date.ToString("dd/MM/yyyy"),
                        item.Description,
                        item.FromAccount,
                        item.ToAccount,
                        item.Category,
                        item.Amount.ToString("N2"),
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
                // Create Excel-like HTML with proper table formatting
                var html = new System.Text.StringBuilder();
                
                // HTML header with Excel styling
                html.AppendLine("<!DOCTYPE html>");
                html.AppendLine("<html>");
                html.AppendLine("<head>");
                html.AppendLine("<meta charset='UTF-8'>");
                html.AppendLine("<style>");
                html.AppendLine("body { font-family: Arial, sans-serif; margin: 20px; direction: rtl; }");
                html.AppendLine("table { border-collapse: collapse; width: 100%; margin: 20px 0; }");
                html.AppendLine("th { background-color: #4472C4; color: white; font-weight: bold; padding: 12px; border: 1px solid #ddd; text-align: center; }");
                html.AppendLine("td { padding: 10px; border: 1px solid #ddd; text-align: center; }");
                html.AppendLine(".income { color: #27AE60; font-weight: bold; }");
                html.AppendLine(".expense { color: #E74C3C; font-weight: bold; }");
                html.AppendLine(".header { background-color: #34495E; color: white; font-size: 16px; font-weight: bold; text-align: center; padding: 15px; }");
                html.AppendLine(".summary { background-color: #F8F9FA; padding: 15px; margin: 20px 0; border-radius: 5px; }");
                html.AppendLine(".summary-item { margin: 10px 0; display: inline-block; margin-left: 20px; }");
                html.AppendLine("</style>");
                html.AppendLine("</head>");
                html.AppendLine("<body>");

                // Report title
                var reportTitle = $"تقرير مخصص - {(ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "تقرير عام"}";
                var periodText = $"الفترة: {FromDateDatePicker.SelectedDate:dd/MM/yyyy} - {ToDateDatePicker.SelectedDate:dd/MM/yyyy}";
                
                html.AppendLine($"<div class='header'>{reportTitle}</div>");
                html.AppendLine($"<div class='header'>{periodText}</div>");

                // Summary section
                html.AppendLine("<div class='summary'>");
                html.AppendLine($"<div class='summary-item'><strong>إجمالي الإيرادات:</strong> <span class='income'>{TotalIncomeText.Text}</span></div>");
                html.AppendLine($"<div class='summary-item'><strong>إجمالي المصروفات:</strong> <span class='expense'>{TotalExpenseText.Text}</span></div>");
                
                var netMovementValue = NetMovementText.Text.Replace(" ج.م", "");
                decimal netMovementDecimal;
                if (decimal.TryParse(netMovementValue, out netMovementDecimal))
                {
                    var netMovementColor = netMovementDecimal >= 0 ? "#27AE60" : "#E74C3C";
                    html.AppendLine($"<div class='summary-item'><strong>صافي الحركة:</strong> <span style='color: {netMovementColor}; font-weight: bold;'>{NetMovementText.Text}</span></div>");
                }
                else
                {
                    html.AppendLine($"<div class='summary-item'><strong>صافي الحركة:</strong> <span style='color: #666; font-weight: bold;'>{NetMovementText.Text}</span></div>");
                }
                
                html.AppendLine($"<div class='summary-item'><strong>عدد العمليات:</strong> {TransactionCountText.Text}</div>");
                html.AppendLine("</div>");

                // Data table
                html.AppendLine("<table>");
                
                // Table header
                html.AppendLine("<tr>");
                html.AppendLine("<th>التاريخ</th>");
                html.AppendLine("<th>الوصف</th>");
                html.AppendLine("<th>الحساب من</th>");
                html.AppendLine("<th>الحساب إلى</th>");
                html.AppendLine("<th>التصنيف</th>");
                html.AppendLine("<th>المبلغ</th>");
                html.AppendLine("<th>الرصيد</th>");
                html.AppendLine("</tr>");

                // Data rows
                foreach (var item in ReportData)
                {
                    var amountClass = item.Type == "إيراد" ? "income" : "expense";
                    html.AppendLine("<tr>");
                    html.AppendLine($"<td>{item.Date:dd/MM/yyyy}</td>");
                    html.AppendLine($"<td style='text-align: right;'>{item.Description}</td>");
                    html.AppendLine($"<td>{item.FromAccount}</td>");
                    html.AppendLine($"<td>{item.ToAccount}</td>");
                    html.AppendLine($"<td>{item.Category}</td>");
                    html.AppendLine($"<td class='{amountClass}'>{item.Amount:N2} ج.م</td>");
                    html.AppendLine($"<td style='font-weight: bold;'>{item.Balance:N2} ج.م</td>");
                    html.AppendLine("</tr>");
                }

                html.AppendLine("</table>");

                // Footer
                html.AppendLine("<div style='text-align: center; margin-top: 30px; color: #666; font-size: 12px;'>");
                html.AppendLine($"تم إنشاء التقرير بتاريخ: {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
                html.AppendLine("</div>");

                html.AppendLine("</body>");
                html.AppendLine("</html>");

                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "HTML files (*.html)|*.html|Excel files (*.xlsx)|*.xlsx",
                    FileName = $"تقرير_{DateTime.Now:yyyyMMdd_HHmmss}.html"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    var fileName = saveFileDialog.FileName;
                    
                    // Save as HTML (can be opened in Excel)
                    System.IO.File.WriteAllText(fileName, html.ToString(), System.Text.Encoding.UTF8);
                    
                    // Also save as CSV for compatibility
                    var csvFileName = fileName.Replace(".html", ".csv");
                    var csv = new System.Text.StringBuilder();
                    csv.AppendLine("التاريخ,الوصف,الحساب من,الحساب إلى,التصنيف,المبلغ,الرصيد,نوع الحركة");
                    
                    foreach (var item in ReportData)
                    {
                        csv.AppendLine($"{item.Date:yyyy-MM-dd},{item.Description},{item.FromAccount},{item.ToAccount},{item.Category},{item.Amount},{item.Balance},{item.Type}");
                    }
                    
                    System.IO.File.WriteAllText(csvFileName, csv.ToString(), System.Text.Encoding.UTF8);
                    
                    MessageBox.Show($"تم تصدير التقرير بنجاح!\n\n" +
                                 $"تم حفظ الملف كـ HTML (يمكن فتحه في Excel):\n{fileName}\n\n" +
                                 $"تم حفظ نسخة CSV:\n{csvFileName}\n\n" +
                                 "ملاحظة: ملف HTML يحافظ على التنسيق والألوان عند الفتح في Excel", 
                                 "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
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

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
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
