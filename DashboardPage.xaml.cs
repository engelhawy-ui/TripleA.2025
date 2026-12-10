using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class DashboardPage : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private DateTime _fromDate;
        private DateTime _toDate;

        public DateTime FromDate
        {
            get => _fromDate;
            set { _fromDate = value; OnPropertyChanged(); }
        }

        public DateTime ToDate
        {
            get => _toDate;
            set { _toDate = value; OnPropertyChanged(); }
        }

        public ObservableCollection<AlertData> Alerts { get; set; } = new ObservableCollection<AlertData>();

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public DashboardPage()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            DataContext = this;

            // Set default dates
            FromDate = DateTime.Today.AddMonths(-6);
            ToDate = DateTime.Today;

            // Load data
            LoadDashboardData();

            this.Closing += DashboardPage_Closing;
        }

        private void DashboardPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            DbContextManager.DisposeSharedContext();
        }

        private void LoadDashboardData()
        {
            try
            {
                LoadSummaryData();
                LoadMonthlyChartData();
                LoadCategoryChartData();
                LoadTopClientsData();
                LoadRecentTransactions();
                LoadAlerts();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل بيانات لوحة التحكم: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadSummaryData()
        {
            try
            {
                var transactions = _context.Transactions
                    .Where(t => t.Date >= FromDate && t.Date <= ToDate)
                    .ToList();

                var totalIncome = transactions
                    .Where(t => t.Type == TransactionType.Income || 
                               t.Type == TransactionType.Deposit || 
                               t.Type == TransactionType.CustomerPayment)
                    .Sum(t => t.Amount);

                var totalExpense = transactions
                    .Where(t => t.Type == TransactionType.Expense || 
                               t.Type == TransactionType.Withdrawal || 
                               t.Type == TransactionType.PaySupplier || 
                               t.Type == TransactionType.OfficeExpense ||
                               t.Type == TransactionType.CostOfPurchase ||
                               t.Type == TransactionType.PettyCash)
                    .Sum(t => t.Amount);

                // Add purchase invoices to expenses
                var purchaseInvoicesTotal = _context.PurchaseInvoices
                    .Where(pi => pi.InvoiceDate >= FromDate && pi.InvoiceDate <= ToDate)
                    .Sum(pi => pi.TotalAmount);

                totalExpense += purchaseInvoicesTotal;

                var netProfit = totalIncome - totalExpense;
                var totalTransactions = transactions.Count + _context.PurchaseInvoices.Count(pi => pi.InvoiceDate >= FromDate && pi.InvoiceDate <= ToDate);

                TotalIncomeText.Text = $"{totalIncome:N0} ج.م";
                TotalExpenseText.Text = $"{totalExpense:N0} ج.م";
                NetProfitText.Text = $"{netProfit:N0} ج.م";
                TotalTransactionsText.Text = totalTransactions.ToString();

                // Calculate changes (comparing with previous period)
                var previousFromDate = FromDate.AddMonths(-6);
                var previousToDate = ToDate.AddMonths(-6);

                var previousIncome = _context.Transactions
                    .Where(t => t.Date >= previousFromDate && t.Date <= previousToDate)
                    .Where(t => t.Type == TransactionType.Income || 
                               t.Type == TransactionType.Deposit || 
                               t.Type == TransactionType.CustomerPayment)
                    .Sum(t => t.Amount);

                var previousExpense = _context.Transactions
                    .Where(t => t.Date >= previousFromDate && t.Date <= previousToDate)
                    .Where(t => t.Type == TransactionType.Expense || 
                               t.Type == TransactionType.Withdrawal || 
                               t.Type == TransactionType.PaySupplier || 
                               t.Type == TransactionType.OfficeExpense ||
                               t.Type == TransactionType.CostOfPurchase ||
                               t.Type == TransactionType.PettyCash)
                    .Sum(t => t.Amount);

                var previousPurchaseInvoices = _context.PurchaseInvoices
                    .Where(pi => pi.InvoiceDate >= previousFromDate && pi.InvoiceDate <= previousToDate)
                    .Sum(pi => pi.TotalAmount);

                previousExpense += previousPurchaseInvoices;

                var previousProfit = previousIncome - previousExpense;

                // Calculate percentage changes
                var incomeChange = previousIncome > 0 ? ((totalIncome - previousIncome) / previousIncome) * 100 : 0;
                var expenseChange = previousExpense > 0 ? ((totalExpense - previousExpense) / previousExpense) * 100 : 0;
                var profitChange = previousProfit > 0 ? ((netProfit - previousProfit) / previousProfit) * 100 : 0;

                IncomeChangeText.Text = $"{incomeChange:+0.0}%";
                ExpenseChangeText.Text = $"{expenseChange:+0.0}%";
                ProfitChangeText.Text = $"{profitChange:+0.0}%";

                // Color coding based on change
                IncomeChangeText.Foreground = incomeChange >= 0 ? 
                    new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(39, 174, 96)) : 
                    new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(192, 57, 43));

                ExpenseChangeText.Foreground = expenseChange <= 0 ? 
                    new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(39, 174, 96)) : 
                    new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(192, 57, 43));

                ProfitChangeText.Foreground = profitChange >= 0 ? 
                    new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(5, 150, 105)) : 
                    new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(192, 57, 43));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in LoadSummaryData: {ex.Message}");
            }
        }

        private void LoadMonthlyChartData()
        {
            try
            {
                var monthlyData = _context.Transactions
                    .Where(t => t.Date >= FromDate && t.Date <= ToDate)
                    .GroupBy(t => new { t.Date.Year, t.Date.Month })
                    .Select(g => new MonthlyChartData
                    {
                        Year = g.Key.Year,
                        Month = g.Key.Month,
                        Income = g.Where(t => t.Type == TransactionType.Income || t.Type == TransactionType.Deposit || t.Type == TransactionType.CustomerPayment).Sum(t => t.Amount),
                        Expense = g.Where(t => t.Type == TransactionType.Expense || t.Type == TransactionType.Withdrawal || t.Type == TransactionType.PaySupplier || t.Type == TransactionType.OfficeExpense || t.Type == TransactionType.CostOfPurchase || t.Type == TransactionType.PettyCash).Sum(t => t.Amount)
                    })
                    .OrderBy(x => x.Year).ThenBy(x => x.Month)
                    .ToList();

                // Add purchase invoices to monthly expenses
                var monthlyPurchaseInvoices = _context.PurchaseInvoices
                    .Where(pi => pi.InvoiceDate >= FromDate && pi.InvoiceDate <= ToDate)
                    .GroupBy(pi => new { pi.InvoiceDate.Year, pi.InvoiceDate.Month })
                    .Select(g => new
                    {
                        Year = g.Key.Year,
                        Month = g.Key.Month,
                        Amount = g.Sum(pi => pi.TotalAmount)
                    })
                    .ToList();

                foreach (var purchaseInv in monthlyPurchaseInvoices)
                {
                    var existingMonth = monthlyData.FirstOrDefault(d => d.Year == purchaseInv.Year && d.Month == purchaseInv.Month);
                    if (existingMonth != null)
                    {
                        existingMonth.Expense += purchaseInv.Amount;
                    }
                    else
                    {
                        monthlyData.Add(new MonthlyChartData
                        {
                            Year = purchaseInv.Year,
                            Month = purchaseInv.Month,
                            Income = 0m,
                            Expense = purchaseInv.Amount
                        });
                    }
                }

                monthlyData = monthlyData.OrderBy(x => x.Year).ThenBy(x => x.Month).ToList();

                // Update chart data as DataGrid
                var monthlyDataList = monthlyData.Select(d => new MonthlyChartData
                {
                    Year = d.Year,
                    Month = d.Month,
                    MonthLabel = $"{d.Year}/{d.Month}",
                    Income = d.Income,
                    Expense = d.Expense,
                    NetProfit = d.Income - d.Expense
                }).ToList();

                MonthlyDataGrid.ItemsSource = monthlyDataList;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in LoadMonthlyChartData: {ex.Message}");
            }
        }

        private void LoadCategoryChartData()
        {
            try
            {
                var transactions = _context.Transactions
                    .Where(t => t.Date >= FromDate && t.Date <= ToDate)
                    .Where(t => t.Type == TransactionType.Expense || 
                               t.Type == TransactionType.Withdrawal || 
                               t.Type == TransactionType.PaySupplier || 
                               t.Type == TransactionType.OfficeExpense ||
                               t.Type == TransactionType.CostOfPurchase ||
                               t.Type == TransactionType.PettyCash)
                    .ToList();

                var officeExpenses = transactions
                    .Where(t => t.Type == TransactionType.OfficeExpense)
                    .Sum(t => t.Amount);

                var purchaseCosts = transactions
                    .Where(t => t.Type == TransactionType.CostOfPurchase)
                    .Sum(t => t.Amount);

                var supplierPayments = transactions
                    .Where(t => t.Type == TransactionType.PaySupplier)
                    .Sum(t => t.Amount);

                var otherExpenses = transactions
                    .Where(t => t.Type == TransactionType.Expense || t.Type == TransactionType.Withdrawal || t.Type == TransactionType.PettyCash)
                    .Sum(t => t.Amount);

                // Add purchase invoices
                var purchaseInvoicesTotal = _context.PurchaseInvoices
                    .Where(pi => pi.InvoiceDate >= FromDate && pi.InvoiceDate <= ToDate)
                    .Sum(pi => pi.TotalAmount);

                purchaseCosts += purchaseInvoicesTotal;

                var totalExpenses = officeExpenses + purchaseCosts + supplierPayments + otherExpenses;

                var categoryDataList = new List<CategoryChartData>
                {
                    new CategoryChartData { Category = "مصروفات المكتب", Amount = officeExpenses, Percentage = totalExpenses > 0 ? officeExpenses / totalExpenses : 0 },
                    new CategoryChartData { Category = "المشتريات", Amount = purchaseCosts, Percentage = totalExpenses > 0 ? purchaseCosts / totalExpenses : 0 },
                    new CategoryChartData { Category = "مدفوعات الموردين", Amount = supplierPayments, Percentage = totalExpenses > 0 ? supplierPayments / totalExpenses : 0 },
                    new CategoryChartData { Category = "أخرى", Amount = otherExpenses, Percentage = totalExpenses > 0 ? otherExpenses / totalExpenses : 0 }
                };

                CategoryDataGrid.ItemsSource = categoryDataList;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in LoadCategoryChartData: {ex.Message}");
            }
        }

        private void LoadTopClientsData()
        {
            try
            {
                var topClients = _context.Transactions
                    .Where(t => t.Date >= FromDate && t.Date <= ToDate)
                    .Where(t => t.Type == TransactionType.Income || t.Type == TransactionType.CustomerPayment)
                    .GroupBy(t => t.ClientId)
                    .Select(g => new
                    {
                        ClientId = g.Key,
                        TotalAmount = g.Sum(t => t.Amount)
                    })
                    .OrderByDescending(g => g.TotalAmount)
                    .Take(5)
                    .ToList();

                var topClientsList = new List<TopClientData>();
                foreach (var client in topClients)
                {
                    var clientData = _context.Clients.FirstOrDefault(c => c.ID == client.ClientId);
                    if (clientData != null)
                    {
                        topClientsList.Add(new TopClientData
                        {
                            ClientName = clientData.OwnerName ?? "غير معروف",
                            Amount = client.TotalAmount
                        });
                    }
                }

                TopClientsDataGrid.ItemsSource = topClientsList;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in LoadTopClientsData: {ex.Message}");
            }
        }

        private void LoadRecentTransactions()
        {
            try
            {
                var recentTransactions = _context.Transactions
                    .Where(t => t.Date >= FromDate && t.Date <= ToDate)
                    .OrderByDescending(t => t.Date)
                    .Take(10)
                    .Select(t => new
                    {
                        Date = t.Date,
                        Type = t.Type.ToString(),
                        Amount = t.Amount,
                        Description = t.Item ?? t.Notes ?? "بدون وصف"
                    })
                    .ToList();

                RecentTransactionsDataGrid.ItemsSource = recentTransactions;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in LoadRecentTransactions: {ex.Message}");
            }
        }

        private void LoadAlerts()
        {
            try
            {
                Alerts.Clear();

                // Check for overdue client payments
                var overdueClients = _context.Transactions
                    .Where(t => t.Type == TransactionType.Income && t.PaymentStatus == "Unpaid")
                    .GroupBy(t => t.ClientId)
                    .Select(g => new
                    {
                        ClientId = g.Key,
                        OverdueAmount = g.Sum(t => t.Amount)
                    })
                    .Where(g => g.OverdueAmount > 0)
                    .ToList();

                foreach (var client in overdueClients)
                {
                    var clientData = _context.Clients.FirstOrDefault(c => c.ID == client.ClientId);
                    if (clientData != null)
                    {
                        Alerts.Add(new AlertData
                        {
                            Message = $"العميل {clientData.OwnerName} لديه مدفوعات متأخرة بقيمة {client.OverdueAmount:N0} ج.م"
                        });
                    }
                }

                // Check for low treasury balance - calculate from TreasuryTransactions
                var allTreasuryTransactions = _context.TreasuryTransactions.ToList();
                var cashBalance = allTreasuryTransactions.Where(t => t.ToAccount == "كاش").Sum(t => t.Amount) -
                                  allTreasuryTransactions.Where(t => t.FromAccount == "كاش").Sum(t => t.Amount);
                var bankBalance = allTreasuryTransactions.Where(t => t.ToAccount == "حساب بنكي").Sum(t => t.Amount) -
                                  allTreasuryTransactions.Where(t => t.FromAccount == "حساب بنكي").Sum(t => t.Amount);
                var walletBalance = allTreasuryTransactions.Where(t => t.ToAccount == "محفظة").Sum(t => t.Amount) -
                                   allTreasuryTransactions.Where(t => t.FromAccount == "محفظة").Sum(t => t.Amount);
                var treasuryBalance = cashBalance + bankBalance + walletBalance;
                if (treasuryBalance < 0)
                {
                    Alerts.Add(new AlertData
                    {
                        Message = $"رصيد الخزينة بالسالب: {treasuryBalance:N0} ج.م"
                    });
                }

                // Check for high expenses
                var monthlyExpenses = _context.Transactions
                    .Where(t => t.Date >= DateTime.Today.AddMonths(-1))
                    .Where(t => t.Type == TransactionType.Expense || t.Type == TransactionType.Withdrawal || t.Type == TransactionType.PaySupplier || t.Type == TransactionType.OfficeExpense || t.Type == TransactionType.CostOfPurchase || t.Type == TransactionType.PettyCash)
                    .Sum(t => t.Amount);

                var purchaseInvoicesMonthly = _context.PurchaseInvoices
                    .Where(pi => pi.InvoiceDate >= DateTime.Today.AddMonths(-1))
                    .Sum(pi => pi.TotalAmount);

                var totalMonthlyExpenses = monthlyExpenses + purchaseInvoicesMonthly;

                if (totalMonthlyExpenses > 100000)
                {
                    Alerts.Add(new AlertData
                    {
                        Message = $"المصروفات الشهرية مرتفعة: {totalMonthlyExpenses:N0} ج.م"
                    });
                }

                AlertsItemsControl.ItemsSource = Alerts;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in LoadAlerts: {ex.Message}");
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            FromDate = FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-6);
            ToDate = ToDateDatePicker.SelectedDate ?? DateTime.Today;
            LoadDashboardData();
        }

        private void ReportsCenterButton_Click(object sender, RoutedEventArgs e)
        {
            new Views.ReportsCenterWindow().Show();
            Close();
        }

        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"الفترة: من {FromDate:yyyy/MM/dd} إلى {ToDate:yyyy/MM/dd}");
            sb.AppendLine();
            sb.AppendLine($"إجمالي الدخل: {TotalIncomeText.Text}");
            sb.AppendLine($"إجمالي المصروفات: {TotalExpenseText.Text}");
            sb.AppendLine($"صافي الربح: {NetProfitText.Text}");
            sb.AppendLine($"إجمالي المعاملات: {TotalTransactionsText.Text}");
            sb.AppendLine();
            sb.AppendLine("التحليل المالي الشهري:");
            if (MonthlyDataGrid.ItemsSource is IEnumerable<MonthlyChartData> monthly)
            {
                foreach (var m in monthly)
                    sb.AppendLine($"{m.MonthLabel} | الدخل {m.Income:N0} | المصروفات {m.Expense:N0} | صافي الربح {m.NetProfit:N0}");
            }
            sb.AppendLine();
            sb.AppendLine("توزيع المصروفات حسب الفئة:");
            if (CategoryDataGrid.ItemsSource is IEnumerable<CategoryChartData> categories)
            {
                foreach (var c in categories)
                    sb.AppendLine($"{c.Category} | {c.Amount:N0} ج.م | {c.Percentage:0.0%}");
            }
            sb.AppendLine();
            sb.AppendLine("أعلى العملاء:");
            if (TopClientsDataGrid.ItemsSource is IEnumerable<TopClientData> topClients)
            {
                foreach (var c in topClients)
                    sb.AppendLine($"{c.ClientName} | {c.Amount:N0} ج.م");
            }

            ProfessionalReportPrinter.PrintProfessionalReport("لوحة التحكم والإحصائيات", sb.ToString(), "Dashboard");
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new SaveFileDialog
                {
                    Filter = "Excel (*.xlsx)|*.xlsx",
                    FileName = $"لوحة-التحكم-{DateTime.Today:yyyy-MM-dd}.xlsx"
                };
                if (dialog.ShowDialog() != true) return;

                using var workbook = new XLWorkbook();

                var summary = workbook.Worksheets.Add("ملخص");
                summary.RightToLeft = true;
                summary.Cell(1, 1).Value = "الفترة";
                summary.Cell(1, 2).Value = $"من {FromDate:yyyy/MM/dd} إلى {ToDate:yyyy/MM/dd}";
                summary.Cell(2, 1).Value = "إجمالي الدخل";
                summary.Cell(2, 2).Value = TotalIncomeText.Text;
                summary.Cell(3, 1).Value = "إجمالي المصروفات";
                summary.Cell(3, 2).Value = TotalExpenseText.Text;
                summary.Cell(4, 1).Value = "صافي الربح";
                summary.Cell(4, 2).Value = NetProfitText.Text;
                summary.Cell(5, 1).Value = "إجمالي المعاملات";
                summary.Cell(5, 2).Value = TotalTransactionsText.Text;
                summary.Columns().AdjustToContents();

                var monthlySheet = workbook.Worksheets.Add("التحليل الشهري");
                monthlySheet.RightToLeft = true;
                monthlySheet.Cell(1, 1).Value = "الشهر";
                monthlySheet.Cell(1, 2).Value = "الدخل";
                monthlySheet.Cell(1, 3).Value = "المصروفات";
                monthlySheet.Cell(1, 4).Value = "صافي الربح";
                var row = 2;
                if (MonthlyDataGrid.ItemsSource is IEnumerable<MonthlyChartData> monthly)
                {
                    foreach (var m in monthly)
                    {
                        monthlySheet.Cell(row, 1).Value = m.MonthLabel;
                        monthlySheet.Cell(row, 2).Value = m.Income;
                        monthlySheet.Cell(row, 3).Value = m.Expense;
                        monthlySheet.Cell(row, 4).Value = m.NetProfit;
                        row++;
                    }
                }
                monthlySheet.Columns().AdjustToContents();

                var categorySheet = workbook.Worksheets.Add("توزيع المصروفات");
                categorySheet.RightToLeft = true;
                categorySheet.Cell(1, 1).Value = "الفئة";
                categorySheet.Cell(1, 2).Value = "المبلغ";
                categorySheet.Cell(1, 3).Value = "النسبة";
                row = 2;
                if (CategoryDataGrid.ItemsSource is IEnumerable<CategoryChartData> categories)
                {
                    foreach (var c in categories)
                    {
                        categorySheet.Cell(row, 1).Value = c.Category;
                        categorySheet.Cell(row, 2).Value = c.Amount;
                        categorySheet.Cell(row, 3).Value = c.Percentage;
                        categorySheet.Cell(row, 3).Style.NumberFormat.Format = "0.0%";
                        row++;
                    }
                }
                categorySheet.Columns().AdjustToContents();

                var clientsSheet = workbook.Worksheets.Add("أعلى العملاء");
                clientsSheet.RightToLeft = true;
                clientsSheet.Cell(1, 1).Value = "العميل";
                clientsSheet.Cell(1, 2).Value = "المبلغ";
                row = 2;
                if (TopClientsDataGrid.ItemsSource is IEnumerable<TopClientData> topClients)
                {
                    foreach (var c in topClients)
                    {
                        clientsSheet.Cell(row, 1).Value = c.ClientName;
                        clientsSheet.Cell(row, 2).Value = c.Amount;
                        row++;
                    }
                }
                clientsSheet.Columns().AdjustToContents();

                workbook.SaveAs(dialog.FileName);
                MessageBox.Show("تم تصدير لوحة التحكم إلى Excel بنجاح.", "تصدير", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "تصدير", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            new HomePage().Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }
    }

    public class AlertData
    {
        public string Message { get; set; } = string.Empty;
    }

    public class MonthlyChartData
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public string MonthLabel { get; set; } = string.Empty;
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal NetProfit { get; set; }
    }

    public class CategoryChartData
    {
        public string Category { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public decimal Percentage { get; set; }
    }

    public class TopClientData
    {
        public string ClientName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }
}