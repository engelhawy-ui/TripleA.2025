using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.IO;
using System.Text;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClosedXML.Excel;
using iTextSharp.text;
using iTextSharp.text.pdf;
using PdfParagraph = iTextSharp.text.Paragraph;
using OxyPlot;
using OxyPlot.Series;
using OxyPlot.Axes;
using PdfElement = iTextSharp.text.Element;
using PdfPageSize = iTextSharp.text.PageSize;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfTable = System.Windows.Documents.Table;
using WpfFontWeights = System.Windows.FontWeights;
using System.Drawing.Imaging;

namespace SimpleAccountingAppNew.Views
{
    public partial class AdvancedReportsWindow : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private ObservableCollection<MonthlyData> _monthlyData = new();
        private ObservableCollection<CategoryData> _categoryData = new();
        private ObservableCollection<TopClientData> _topClientsData = new();
        private ObservableCollection<TopSupplierData> _topSuppliersData = new();
        private ObservableCollection<MonthlyAnalysisData> _monthlyAnalysisData = new();

        public ObservableCollection<MonthlyData> MonthlyData
        {
            get => _monthlyData;
            set
            {
                _monthlyData = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<CategoryData> CategoryData
        {
            get => _categoryData;
            set
            {
                _categoryData = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<TopClientData> TopClientsData
        {
            get => _topClientsData;
            set
            {
                _topClientsData = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<TopSupplierData> TopSuppliersData
        {
            get => _topSuppliersData;
            set
            {
                _topSuppliersData = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<MonthlyAnalysisData> MonthlyAnalysisData
        {
            get => _monthlyAnalysisData;
            set
            {
                _monthlyAnalysisData = value;
                OnPropertyChanged();
            }
        }

        public AdvancedReportsWindow()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();

            // Set default dates
            FromDateDatePicker.SelectedDate = DateTime.Today.AddMonths(-12);
            ToDateDatePicker.SelectedDate = DateTime.Today;

            LoadReportData();

            // Subscribe to window closing event
            this.Closing += AdvancedReportsWindow_Closing;
        }

        private void AdvancedReportsWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Dispose the shared context when window closes
            DbContextManager.DisposeSharedContext();
        }

        private void LoadReportData()
        {
            try
            {
                var fromDate = FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12);
                var toDate = ToDateDatePicker.SelectedDate ?? DateTime.Today;

                LoadSummaryData(fromDate, toDate);
                LoadChartData(fromDate, toDate);
                LoadTopClients(fromDate, toDate);
                LoadTopSuppliers(fromDate, toDate);
                LoadMonthlyAnalysis(fromDate, toDate);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل بيانات التقرير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Helper method to safely get date range with validation
        private (DateTime fromDate, DateTime toDate) GetValidDateRange()
        {
            var fromDate = FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12);
            var toDate = ToDateDatePicker.SelectedDate ?? DateTime.Today;

            // Validate date range
            if (fromDate > toDate)
            {
                MessageBox.Show("تاريخ البداية يجب أن يكون قبل تاريخ النهاية", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                // Swap dates
                var temp = fromDate;
                fromDate = toDate;
                toDate = temp;
            }

            return (fromDate, toDate);
        }

        private void LoadSummaryData(DateTime fromDate, DateTime toDate)
        {
            try
            {
                // [W5] Computation centralized in FinancialSummaryService,
                // definition A (GetAdvancedOverviewSummary) — replicates the
                // previous inline queries exactly: TreasuryTransactions in
                // range + PurchaseInvoices added to expenses. Numbers unchanged.
                var summary = FinancialSummaryService.GetAdvancedOverviewSummary(_context, fromDate, toDate);

                var totalIncome = summary.TotalIncome;
                var totalExpense = summary.TotalExpense;
                var purchaseInvoicesTotal = summary.PurchaseInvoicesTotal;
                var netProfit = summary.NetProfit;
                var totalTransactions = summary.TransactionCount;

                System.Diagnostics.Debug.WriteLine($"Income: {totalIncome:N0}");
                System.Diagnostics.Debug.WriteLine($"Expense (without purchase invoices): {totalExpense - purchaseInvoicesTotal:N0}");
                System.Diagnostics.Debug.WriteLine($"Purchase Invoices: {purchaseInvoicesTotal:N0}");
                System.Diagnostics.Debug.WriteLine($"Total Expense: {totalExpense:N0}");

                TotalIncomeText.Text = $"{totalIncome:N0} ج.م";
                TotalExpenseText.Text = $"{totalExpense:N0} ج.م";
                NetProfitText.Text = $"{netProfit:N0} ج.م";
                TotalTransactionsText.Text = totalTransactions.ToString();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error in LoadSummaryData: {ex.Message}");
                MessageBox.Show($"خطأ في تحميل بيانات التقرير: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadChartData(DateTime fromDate, DateTime toDate)
        {
            // Monthly data for chart - Use Transactions table
            var monthlyTransactions = _context.Transactions
                .Where(t => t.Date >= fromDate && t.Date <= toDate)
                .GroupBy(t => new { t.Date.Year, t.Date.Month })
                .Select(g => new
                {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    Income = g.Where(t => t.Type == TransactionType.Income || t.Type == TransactionType.Deposit || t.Type == TransactionType.CustomerPayment).Sum(t => t.Amount),
                    Expense = g.Where(t => 
                        t.Type == TransactionType.Expense || 
                        t.Type == TransactionType.Withdrawal || 
                        t.Type == TransactionType.PaySupplier || 
                        t.Type == TransactionType.OfficeExpense ||
                        t.Type == TransactionType.CostOfPurchase ||
                        t.Type == TransactionType.PettyCash).Sum(t => t.Amount)
                })
                .AsEnumerable()
                .OrderBy(x => x.Year).ThenBy(x => x.Month)
                .ToList();

            // Add purchase invoices to monthly expenses
            var monthlyPurchaseInvoices = _context.PurchaseInvoices
                .Where(pi => pi.InvoiceDate >= fromDate && pi.InvoiceDate <= toDate)
                .GroupBy(pi => new { pi.InvoiceDate.Year, pi.InvoiceDate.Month })
                .Select(g => new
                {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    Amount = g.Sum(pi => pi.TotalAmount)
                })
                .ToList();

            // Merge purchase invoices into monthly data
            var mergedMonthlyData = new List<dynamic>();
            foreach (var monthData in monthlyTransactions)
            {
                var purchaseAmount = monthlyPurchaseInvoices
                    .FirstOrDefault(pi => pi.Year == monthData.Year && pi.Month == monthData.Month)?.Amount ?? 0;
                mergedMonthlyData.Add(new
                {
                    Year = monthData.Year,
                    Month = monthData.Month,
                    Income = monthData.Income,
                    Expense = monthData.Expense + purchaseAmount
                });
            }

            var monthNames = new[] { "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", 
                                  "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر" };

            MonthlyData.Clear();
            foreach (var item in mergedMonthlyData)
            {
                MonthlyData.Add(new MonthlyData
                {
                    Month = monthNames[item.Month - 1],
                    Income = item.Income,
                    Expense = item.Expense,
                    NetProfit = item.Income - item.Expense
                });
            }

            // Create Monthly Chart Model
            var monthlyPlotModel = new PlotModel { Title = "التحليل المالي الشهري" };
            var xAxis = new CategoryAxis { Position = AxisPosition.Bottom, Title = "الشهر" };
            var yAxis = new LinearAxis { Position = AxisPosition.Left, Title = "المبلغ (ج.م)" };
            
            var incomeSeries = new LineSeries
            {
                Title = "الإيرادات",
                Color = OxyColors.Green,
                StrokeThickness = 2,
                MarkerType = MarkerType.Circle,
                MarkerSize = 4
            };
            
            var expenseSeries = new LineSeries
            {
                Title = "المصروفات",
                Color = OxyColors.Red,
                StrokeThickness = 2,
                MarkerType = MarkerType.Circle,
                MarkerSize = 4
            };

            int monthIndex = 0;
            foreach (var item in mergedMonthlyData.OrderBy(x => x.Year).ThenBy(x => x.Month))
            {
                xAxis.Labels.Add(monthNames[item.Month - 1]);
                incomeSeries.Points.Add(new DataPoint(monthIndex, (double)item.Income));
                expenseSeries.Points.Add(new DataPoint(monthIndex, (double)item.Expense));
                monthIndex++;
            }

            monthlyPlotModel.Axes.Add(xAxis);
            monthlyPlotModel.Axes.Add(yAxis);
            monthlyPlotModel.Series.Add(incomeSeries);
            monthlyPlotModel.Series.Add(expenseSeries);
            MonthlyChart2.Model = monthlyPlotModel;
            MonthlyChart2.Model.InvalidatePlot(true);

            // Category data for pie chart - Use Transactions table
            var categoryData = _context.Transactions
                .Where(t => t.Date >= fromDate && t.Date <= toDate && (
                    t.Type == TransactionType.Expense || 
                    t.Type == TransactionType.Withdrawal || 
                    t.Type == TransactionType.PaySupplier || 
                    t.Type == TransactionType.OfficeExpense ||
                    t.Type == TransactionType.CostOfPurchase ||
                    t.Type == TransactionType.PettyCash))
                .AsEnumerable()
                .GroupBy(t => {
                    // Create clear categories based on transaction type
                    switch (t.Type)
                    {
                        case TransactionType.PaySupplier:
                            return "مدفوعات الموردين";
                        case TransactionType.OfficeExpense:
                            return "مصروفات المكتب";
                        case TransactionType.CostOfPurchase:
                            return "تكلفة المشتريات";
                        case TransactionType.PettyCash:
                            return "الصندوق الصغير";
                        case TransactionType.Withdrawal:
                            return "سحوبات";
                        default:
                            return "غير مصنف";
                    }
                })
                .Select(g => new
                {
                    Category = g.Key,
                    Amount = g.Sum(t => t.Amount)
                })
                .AsEnumerable()
                .OrderByDescending(x => x.Amount)
                .Take(10)
                .ToList();

            // Add purchase invoices as a category
            var purchaseTotal = _context.PurchaseInvoices
                .Where(pi => pi.InvoiceDate >= fromDate && pi.InvoiceDate <= toDate)
                .Sum(pi => pi.TotalAmount);
            
            if (purchaseTotal > 0)
            {
                categoryData.Add(new { Category = "مشتريات وموردين", Amount = purchaseTotal });
            }

            CategoryData.Clear();
            foreach (var item in categoryData.AsEnumerable().OrderByDescending(x => x.Amount))
            {
                var totalAmount = (double)(categoryData.Sum(x => x.Amount) + purchaseTotal);
                CategoryData.Add(new CategoryData
                {
                    Category = item.Category,
                    Amount = item.Amount,
                    Percentage = totalAmount > 0 ? (double)item.Amount / totalAmount : 0
                });
            }

            // Create Category Pie Chart Model
            var categoryPlotModel = new PlotModel { Title = "توزيع المصروفات حسب الفئة" };
            var pieSeries = new PieSeries
            {
                InsideLabelFormat = "{0}",
                OutsideLabelFormat = "{1} - {0:P1}"
            };

            var colors = new[] { OxyColors.Blue, OxyColors.Orange, OxyColors.Green, OxyColors.Purple, OxyColors.Cyan, OxyColors.Magenta, OxyColors.Yellow, OxyColors.Gray };
            int colorIndex = 0;
            foreach (var item in categoryData.AsEnumerable().OrderByDescending(x => x.Amount))
            {
                pieSeries.Slices.Add(new PieSlice(item.Category, (double)item.Amount)
                {
                    Fill = colors[colorIndex % colors.Length]
                });
                colorIndex++;
            }

            if (purchaseTotal > 0)
            {
                pieSeries.Slices.Add(new PieSlice("مشتريات وموردين", (double)purchaseTotal)
                {
                    Fill = OxyColors.Orange
                });
            }

            categoryPlotModel.Series.Add(pieSeries);
            CategoryChart2.Model = categoryPlotModel;
            CategoryChart2.Model.InvalidatePlot(true);

            // Load Top Clients Data
            var topClients = _context.Transactions
                .Where(t => t.Date >= fromDate && t.Date <= toDate && 
                           (t.Type == TransactionType.Income || t.Type == TransactionType.CustomerPayment))
                .GroupBy(t => t.Client)
                .Select(g => new
                {
                    Client = g.Key,
                    TotalAmount = g.Sum(t => t.Amount),
                    TransactionCount = g.Count()
                })
                .AsEnumerable()
                .OrderByDescending(x => x.TotalAmount)
                .Take(5)
                .ToList();

            TopClientsData.Clear();
            foreach (var item in topClients)
            {
                if (item.Client != null)
                {
                    TopClientsData.Add(new TopClientData
                    {
                        ClientName = item.Client.OwnerName,
                        TransactionCount = item.TransactionCount,
                        TotalIncome = item.TotalAmount,
                        TotalExpense = 0,
                        TotalAmount = item.TotalAmount
                    });
                }
            }

            // Create Top Clients Bar Chart Model
            var topClientsPlotModel = new PlotModel { Title = "أهم 5 عملاء حسب الإيرادات" };
            var clientsXAxis = new LinearAxis { Position = AxisPosition.Bottom, Title = "الإيرادات (ج.م)" };
            var clientsYAxis = new CategoryAxis { Position = AxisPosition.Left, Title = "العميل" };
            
            var clientsSeries = new BarSeries
            {
                Title = "الإيرادات",
                FillColor = OxyColors.Blue
            };

            foreach (var item in TopClientsData)
            {
                clientsYAxis.Labels.Add(item.ClientName);
                clientsSeries.Items.Add(new BarItem((double)item.TotalAmount));
            }

            topClientsPlotModel.Axes.Add(clientsXAxis);
            topClientsPlotModel.Axes.Add(clientsYAxis);
            topClientsPlotModel.Series.Add(clientsSeries);
            // TopClientsChart2.Model = topClientsPlotModel;
            // TopClientsChart2.Model.InvalidatePlot(true);

            // Bind directly to DataGrid
            TopClientsDataGrid.ItemsSource = TopClientsData;

            // Load Top Suppliers Data
            var topSuppliers = _context.PurchaseInvoices
                .Where(pi => pi.InvoiceDate >= fromDate && pi.InvoiceDate <= toDate)
                .GroupBy(pi => pi.SupplierOrContractor)
                .Select(g => new
                {
                    Supplier = g.Key,
                    TotalAmount = g.Sum(pi => pi.TotalAmount),
                    PaymentCount = g.Count()
                })
                .AsEnumerable()
                .OrderByDescending(x => x.TotalAmount)
                .Take(5)
                .ToList();

            TopSuppliersData.Clear();
            foreach (var item in topSuppliers)
            {
                if (item.Supplier != null)
                {
                    TopSuppliersData.Add(new TopSupplierData
                    {
                        SupplierName = item.Supplier.Name,
                        PaymentCount = item.PaymentCount,
                        TotalAmount = item.TotalAmount
                    });
                }
            }

            // Create Top Suppliers Bar Chart Model
            var topSuppliersPlotModel = new PlotModel { Title = "أهم 5 موردين حسب المدفوعات" };
            var suppliersXAxis = new LinearAxis { Position = AxisPosition.Bottom, Title = "المدفوعات (ج.م)" };
            var suppliersYAxis = new CategoryAxis { Position = AxisPosition.Left, Title = "المورد" };
            
            var suppliersSeries = new BarSeries
            {
                Title = "المدفوعات",
                FillColor = OxyColors.Orange
            };

            foreach (var item in TopSuppliersData)
            {
                suppliersYAxis.Labels.Add(item.SupplierName);
                suppliersSeries.Items.Add(new BarItem((double)item.TotalAmount));
            }

            topSuppliersPlotModel.Axes.Add(suppliersXAxis);
            topSuppliersPlotModel.Axes.Add(suppliersYAxis);
            topSuppliersPlotModel.Series.Add(suppliersSeries);
            // TopSuppliersChart2.Model = topSuppliersPlotModel;
            // TopSuppliersChart2.Model.InvalidatePlot(true);

            // Bind directly to DataGrid
            TopSuppliersDataGrid.ItemsSource = TopSuppliersData;

            // Load Monthly Analysis Data
        }

        private void LoadTopClients(DateTime fromDate, DateTime toDate)
        {
            try
            {
                // Get all Transactions with clients
                var transactionsWithClients = _context.Transactions
                    .Where(t => t.Date >= fromDate && t.Date <= toDate && t.ClientId.HasValue)
                    .Include(t => t.Client)
                    .AsEnumerable()
                    .ToList();

                // Group by client and separate income and expense
                var topClients = transactionsWithClients
                    .Where(t => t.Client != null)
                    .GroupBy(t => t.ClientId)
                    .Select(g => new TopClientData
                    {
                        ClientName = g.FirstOrDefault()?.Client?.OwnerName ?? "غير معروف",
                        TransactionCount = g.Count(),
                        TotalIncome = g.Where(t => t.Type == TransactionType.Income || t.Type == TransactionType.Deposit || t.Type == TransactionType.CustomerPayment).Sum(t => t.Amount),
                        TotalExpense = g.Where(t => 
                            t.Type == TransactionType.Expense || 
                            t.Type == TransactionType.Withdrawal || 
                            t.Type == TransactionType.PaySupplier || 
                            t.Type == TransactionType.OfficeExpense ||
                            t.Type == TransactionType.CostOfPurchase ||
                            t.Type == TransactionType.PettyCash).Sum(t => t.Amount),
                        TotalAmount = g.Where(t => t.Type == TransactionType.Income || t.Type == TransactionType.Deposit || t.Type == TransactionType.CustomerPayment).Sum(t => t.Amount)
                    })
                    .AsEnumerable()
                    .OrderByDescending(x => x.TotalAmount)
                    .Take(10)
                    .ToList();

                // If no clients found, try to get all clients directly
                if (!topClients.Any())
                {
                    var allClients = _context.Clients
                        .Where(c => c.ID > 0)
                        .Select(c => new TopClientData
                        {
                            ClientName = c.OwnerName ?? "غير معروف",
                            TransactionCount = 0,
                            TotalIncome = 0,
                            TotalExpense = 0,
                            TotalAmount = 0
                        })
                        .AsEnumerable()
                        .OrderByDescending(x => x.TotalAmount)
                        .Take(10)
                        .ToList();
                    
                    TopClientsData.Clear();
                    foreach (var client in allClients)
                    {
                        TopClientsData.Add(client);
                    }
                }
                else
                {
                    TopClientsData.Clear();
                    foreach (var client in topClients)
                    {
                        TopClientsData.Add(client);
                    }
                }

                // Bind directly to DataGrid
                TopClientsDataGrid.ItemsSource = TopClientsData;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading top clients: {ex.Message}");
                // Fallback to empty list
                TopClientsData.Clear();
            }
        }

        private void LoadTopSuppliers(DateTime fromDate, DateTime toDate)
        {
            try
            {
                // Get all purchase invoices with suppliers
                var invoicesWithSuppliers = _context.PurchaseInvoices
                    .Where(pi => pi.InvoiceDate >= fromDate && pi.InvoiceDate <= toDate)
                    .Include(pi => pi.SupplierOrContractor)
                    .AsEnumerable()
                    .ToList();

                // Group by supplier and calculate totals
                var topSuppliers = invoicesWithSuppliers
                    .Where(pi => pi.SupplierOrContractor != null)
                    .GroupBy(pi => pi.SupplierOrContractorId)
                    .Select(g => new TopSupplierData
                    {
                        SupplierName = g.FirstOrDefault()?.SupplierOrContractor?.Name ?? "غير معروف",
                        PaymentCount = g.Count(),
                        TotalAmount = g.Sum(pi => pi.TotalAmount)
                    })
                    .AsEnumerable()
                    .OrderByDescending(x => x.TotalAmount)
                    .Take(10)
                    .ToList();

                // If no suppliers found, try to get all suppliers directly
                if (!topSuppliers.Any())
                {
                    var allSuppliers = _context.SuppliersOrContractors
                        .Where(s => s.ID > 0)
                        .Select(s => new TopSupplierData
                        {
                            SupplierName = s.Name ?? "غير معروف",
                            PaymentCount = 0,
                            TotalAmount = 0
                        })
                        .AsEnumerable()
                        .OrderByDescending(x => x.TotalAmount)
                        .Take(10)
                        .ToList();
                    
                    TopSuppliersData.Clear();
                    foreach (var supplier in allSuppliers)
                    {
                        TopSuppliersData.Add(supplier);
                    }
                }
                else
                {
                    TopSuppliersData.Clear();
                    foreach (var supplier in topSuppliers)
                    {
                        TopSuppliersData.Add(supplier);
                    }
                }

                // Bind directly to DataGrid
                TopSuppliersDataGrid.ItemsSource = TopSuppliersData;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading top suppliers: {ex.Message}");
                // Fallback to empty list
                TopSuppliersData.Clear();
            }
        }

        private void LoadMonthlyAnalysis(DateTime fromDate, DateTime toDate)
        {
            // [W5] Computation centralized in FinancialSummaryService,
            // definition B (GetTransactionsBasedMonthlySummary) — replicates
            // the previous inline queries exactly: Transactions grouped by
            // month + PurchaseInvoices merged per month. Numbers unchanged.
            var monthlySummary = FinancialSummaryService.GetTransactionsBasedMonthlySummary(_context, fromDate, toDate);

            var monthlyData = monthlySummary.Select(s => new MonthlyAnalysisData
            {
                Month = s.Month,
                Year = s.Year,
                MonthNumber = s.MonthNumber,
                Income = s.Income,
                Expense = s.Expense,
                NetProfit = s.NetProfit,
                ProfitPercentage = s.ProfitPercentage,
                TransactionCount = s.TransactionCount
            }).ToList();

            MonthlyAnalysisData.Clear();
            foreach (var item in monthlyData)
            {
                MonthlyAnalysisData.Add(item);
            }

            // Bind directly to DataGrid
            MonthlyAnalysisDataGrid.ItemsSource = MonthlyAnalysisData;
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            LoadReportData();
        }

        private void PrintReportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Create print dialog
                PrintDialog printDialog = new PrintDialog();
                if (printDialog.ShowDialog() == true)
                {
                    // Create a FlowDocument for printing
                    var flowDocument = CreatePrintDocument(printDialog);
                    
                    // Get a DocumentPaginator for the FlowDocument
                    var paginator = ((IDocumentPaginatorSource)flowDocument).DocumentPaginator;
                    
                    // Print the document
                    printDialog.PrintDocument(paginator, "تقرير متقدم");
                    
                    MessageBox.Show("تمت طباعة التقرير بنجاح", "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء الطباعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private FlowDocument CreatePrintDocument(PrintDialog printDialog)
        {
            var flowDocument = new FlowDocument
            {
                PageWidth = printDialog.PrintableAreaWidth,
                PageHeight = printDialog.PrintableAreaHeight,
                PagePadding = new Thickness(50),
                ColumnWidth = printDialog.PrintableAreaWidth - 100
            };

            // Title
            var title = new WpfParagraph(new Run("تقرير شامل عن الأداء المالي"))
            {
                FontSize = 24,
                FontWeight = WpfFontWeights.Bold,
                TextAlignment = TextAlignment.Center
            };
            flowDocument.Blocks.Add(title);

            // Date Range
            var dateRange = new WpfParagraph(new Run($"الفترة: {FromDateDatePicker.SelectedDate:yyyy/MM/dd} إلى {ToDateDatePicker.SelectedDate:yyyy/MM/dd}"))
            {
                FontSize = 14,
                TextAlignment = TextAlignment.Center
            };
            flowDocument.Blocks.Add(dateRange);

            // Summary Section
            var summaryTitle = new WpfParagraph(new Run("الملخص المالي"))
            {
                FontSize = 18,
                FontWeight = WpfFontWeights.Bold,
                Margin = new Thickness(0, 20, 0, 10)
            };
            flowDocument.Blocks.Add(summaryTitle);

            var summaryText = new WpfParagraph(new Run($"إجمالي الإيرادات: {TotalIncomeText.Text}\n" +
                                                          $"إجمالي المصروفات: {TotalExpenseText.Text}\n" +
                                                          $"صافي الربح: {NetProfitText.Text}\n" +
                                                          $"إجمالي المعاملات: {TotalTransactionsText.Text}"))
            {
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 20)
            };
            flowDocument.Blocks.Add(summaryText);

            // Monthly Summary Table
            var monthlyTitle = new WpfParagraph(new Run("الملخص الشهري"))
            {
                FontSize = 18,
                FontWeight = WpfFontWeights.Bold,
                Margin = new Thickness(0, 20, 0, 10)
            };
            flowDocument.Blocks.Add(monthlyTitle);

            var monthlyTable = new WpfTable
            {
                CellSpacing = 0,
                Margin = new Thickness(0, 0, 0, 20)
            };

            monthlyTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            monthlyTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            monthlyTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            monthlyTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });

            // Header row
            var headerRow = new TableRow();
            headerRow.Cells.Add(new TableCell(new WpfParagraph(new Run("الشهر")) { FontWeight = WpfFontWeights.Bold }));
            headerRow.Cells.Add(new TableCell(new WpfParagraph(new Run("الإيرادات")) { FontWeight = WpfFontWeights.Bold }));
            headerRow.Cells.Add(new TableCell(new WpfParagraph(new Run("المصروفات")) { FontWeight = WpfFontWeights.Bold }));
            headerRow.Cells.Add(new TableCell(new WpfParagraph(new Run("صافي الربح")) { FontWeight = WpfFontWeights.Bold }));
            monthlyTable.RowGroups.Add(new TableRowGroup());
            monthlyTable.RowGroups[0].Rows.Add(headerRow);

            // Data rows
            foreach (var item in MonthlyData)
            {
                var row = new TableRow();
                row.Cells.Add(new TableCell(new WpfParagraph(new Run(item.Month))));
                row.Cells.Add(new TableCell(new WpfParagraph(new Run(item.Income.ToString("N0")))));
                row.Cells.Add(new TableCell(new WpfParagraph(new Run(item.Expense.ToString("N0")))));
                row.Cells.Add(new TableCell(new WpfParagraph(new Run(item.NetProfit.ToString("N0")))));
                monthlyTable.RowGroups[0].Rows.Add(row);
            }

            flowDocument.Blocks.Add(monthlyTable);

            // Add Charts
            var chartsTitle = new WpfParagraph(new Run("الرسوم البيانية"))
            {
                FontSize = 18,
                FontWeight = WpfFontWeights.Bold,
                Margin = new Thickness(0, 20, 0, 10)
            };
            flowDocument.Blocks.Add(chartsTitle);

            // Monthly Chart
            if (MonthlyChart2.Model != null)
            {
                var monthlyChartImage = CreateChartImage(MonthlyChart2.Model, 600, 300);
                if (monthlyChartImage != null)
                {
                    var monthlyChartTitle = new WpfParagraph(new Run("التحليل المالي الشهري"))
                    {
                        FontSize = 14,
                        FontWeight = WpfFontWeights.Bold,
                        Margin = new Thickness(0, 10, 0, 5)
                    };
                    flowDocument.Blocks.Add(monthlyChartTitle);
                    
                    var monthlyChartBlock = new BlockUIContainer
                    {
                        Child = new System.Windows.Controls.Image { Source = monthlyChartImage, Width = 600, Height = 300, Margin = new Thickness(0, 0, 0, 20) }
                    };
                    flowDocument.Blocks.Add(monthlyChartBlock);
                }
            }

            // Category Chart
            if (CategoryChart2.Model != null)
            {
                var categoryChartImage = CreateChartImage(CategoryChart2.Model, 400, 300);
                if (categoryChartImage != null)
                {
                    var categoryChartTitle = new WpfParagraph(new Run("توزيع المصروفات حسب الفئة"))
                    {
                        FontSize = 14,
                        FontWeight = WpfFontWeights.Bold,
                        Margin = new Thickness(0, 10, 0, 5)
                    };
                    flowDocument.Blocks.Add(categoryChartTitle);
                    
                    var categoryChartBlock = new BlockUIContainer
                    {
                        Child = new System.Windows.Controls.Image { Source = categoryChartImage, Width = 400, Height = 300, Margin = new Thickness(0, 0, 0, 20) }
                    };
                    flowDocument.Blocks.Add(categoryChartBlock);
                }
            }

            // Top Clients Chart
            // if (TopClientsChart2.Model != null)
            // {
            //     var clientsChartImage = CreateChartImage(TopClientsChart2.Model, 500, 300);
            //     if (clientsChartImage != null)
            //     {
            //         var clientsChartTitle = new WpfParagraph(new Run("أهم العملاء"))
            //         {
            //             FontSize = 14,
            //             FontWeight = WpfFontWeights.Bold,
            //             Margin = new Thickness(0, 10, 0, 5)
            //         };
            //         flowDocument.Blocks.Add(clientsChartTitle);
            //
            //         var clientsChartBlock = new BlockUIContainer
            //         {
            //             Child = new System.Windows.Controls.Image { Source = clientsChartImage, Width = 500, Height = 300, Margin = new Thickness(0, 0, 0, 20) }
            //         };
            //         flowDocument.Blocks.Add(clientsChartBlock);
            //     }
            // }

            // Top Suppliers Chart
            // if (TopSuppliersChart2.Model != null)
            // {
            //     var suppliersChartImage = CreateChartImage(TopSuppliersChart2.Model, 500, 300);
            //     if (suppliersChartImage != null)
            //     {
            //         var suppliersChartTitle = new WpfParagraph(new Run("أهم الموردين"))
            //         {
            //             FontSize = 14,
            //             FontWeight = WpfFontWeights.Bold,
            //             Margin = new Thickness(0, 10, 0, 5)
            //         };
            //         flowDocument.Blocks.Add(suppliersChartTitle);
            //
            //         var suppliersChartBlock = new BlockUIContainer
            //         {
            //             Child = new System.Windows.Controls.Image { Source = suppliersChartImage, Width = 500, Height = 300, Margin = new Thickness(0, 0, 0, 20) }
            //         };
            //         flowDocument.Blocks.Add(suppliersChartBlock);
            //     }
            // }

            return flowDocument;
        }

        private BitmapImage? CreateChartImage(PlotModel plotModel, int width, int height)
        {
            try
            {
                // Create a PNG exporter
                var exporter = new OxyPlot.Wpf.PngExporter { Width = width, Height = height };
                var bitmapSource = exporter.ExportToBitmap(plotModel);

                // Convert BitmapSource to BitmapImage
                var bitmapImage = new BitmapImage();
                using (var memory = new MemoryStream())
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmapSource));
                    encoder.Save(memory);
                    memory.Position = 0;
                    bitmapImage.BeginInit();
                    bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                    bitmapImage.StreamSource = memory;
                    bitmapImage.EndInit();
                    bitmapImage.Freeze();
                }
                return bitmapImage;
            }
            catch
            {
                return null;
            }
        }

        private void ExportExcelButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Create save file dialog
                SaveFileDialog saveFileDialog = new SaveFileDialog
                {
                    Filter = "Excel Files (*.xlsx)|*.xlsx",
                    Title = "حفظ التقرير",
                    FileName = $"تقرير_متقدم_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    string filePath = saveFileDialog.FileName;
                    ExportToExcelAdvanced(filePath);
                    MessageBox.Show("تم تصدير التقرير بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    
                    // Try to open the Excel file
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = filePath,
                            UseShellExecute = true
                        });
                    }
                    catch
                    {
                        // If can't open, just show success message
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportToCSV(string filePath)
        {
            var sb = new StringBuilder();
            
            // Add BOM for proper UTF-8 support in Excel
            sb.Append('\uFEFF');
            
            // Header with proper CSV formatting
            sb.AppendLine("التاريخ,النوع,الوصف,المبلغ,العميل/المورد");
            
            // Get all data
            var transactions = _context.TreasuryTransactions
                .Where(t => t.Date >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && t.Date <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                .OrderBy(t => t.Date)
                .ToList();

            // Data rows with proper CSV escaping
            foreach (var transaction in transactions)
            {
                string description = (transaction.Description ?? "").Replace("\"", "\"\"");
                string type = transaction.Type.ToString();
                string amount = transaction.Amount.ToString("N2");
                
                sb.AppendLine($"{transaction.Date:yyyy-MM/dd},\"{type}\",\"{description}\",{amount},-");
            }

            // Add purchase invoices
            var purchaseInvoices = _context.PurchaseInvoices
                .Where(pi => pi.InvoiceDate >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && pi.InvoiceDate <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                .OrderBy(pi => pi.InvoiceDate)
                .ToList();

            foreach (var invoice in purchaseInvoices)
            {
                string supplierName = (invoice.SupplierOrContractor?.Name ?? "").Replace("\"", "\"\"");
                string invoiceNumber = (invoice.InvoiceNumber ?? "").Replace("\"", "\"\"");
                string amount = invoice.TotalAmount.ToString("N2");
                
                sb.AppendLine($"{invoice.InvoiceDate:yyyy-MM/dd},\"فاتورة شراء\",\"{invoiceNumber}\",{amount},\"{supplierName}\"");
            }

            File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
        }

        private void ExportToExcel(string filePath)
        {
            // Create CSV content (simple Excel-compatible format)
            var csvContent = new StringBuilder();
            
            // Header with BOM for proper UTF-8 support in Excel
            csvContent.AppendLine("\uFEFFالتاريخ,النوع,الوصف,المبلغ,العميل/المورد");
            
            // Get all data
            var transactions = _context.TreasuryTransactions
                .Where(t => t.Date >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && t.Date <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                .OrderBy(t => t.Date)
                .ToList();

            // Data rows
            foreach (var transaction in transactions)
            {
                csvContent.AppendLine($"{transaction.Date:yyyy-MM/dd},{transaction.Type},{transaction.Description},{transaction.Amount},-");
            }

            // Add purchase invoices
            var purchaseInvoices = _context.PurchaseInvoices
                .Where(pi => pi.InvoiceDate >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && pi.InvoiceDate <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                .OrderBy(pi => pi.InvoiceDate)
                .ToList();

            foreach (var invoice in purchaseInvoices)
            {
                csvContent.AppendLine($"{invoice.InvoiceDate:yyyy-MM/dd},فاتورة شراء,{invoice.InvoiceNumber},{invoice.TotalAmount},{invoice.SupplierOrContractor?.Name}");
            }

            // Save as .xlsx (Excel-compatible CSV)
            File.WriteAllText(filePath, csvContent.ToString());
        }

        private void ExportPDFButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Create save file dialog
                SaveFileDialog saveFileDialog = new SaveFileDialog
                {
                    Filter = "PDF Files (*.pdf)|*.pdf",
                    Title = "حفظ التقرير",
                    FileName = $"تقرير_متقدم_{DateTime.Now:yyyyMMdd_HHmmss}.pdf"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    string filePath = saveFileDialog.FileName;
                    
                    // Export PDF with proper disposal
                    using (var memoryStream = new MemoryStream())
                    {
                        // Create PDF in memory first
                        Document doc = new Document(PdfPageSize.A4);
                        PdfWriter writer = PdfWriter.GetInstance(doc, memoryStream);
                        writer.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                        doc.Open();

                        // تحميل الخط العربي
                        string fontPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
                        BaseFont baseFont = BaseFont.CreateFont(fontPath, BaseFont.IDENTITY_H, BaseFont.NOT_EMBEDDED);
                        Font arabicFont = new Font(baseFont, 12, Font.NORMAL);
                        Font arabicFontBold = new Font(baseFont, 14, Font.BOLD);
                        Font titleFont = new Font(baseFont, 18, Font.BOLD);

                        // ─── عنوان التقرير ───
                        PdfPTable titleTable = new PdfPTable(1) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
                        titleTable.AddCell(new PdfPCell(new Phrase("تقرير متقدم", titleFont))
                        {
                            Border = PdfPCell.NO_BORDER,
                            HorizontalAlignment = PdfElement.ALIGN_CENTER
                        });
                        doc.Add(titleTable);
                        doc.Add(new PdfParagraph(" ", arabicFont));

                        // معلومات الفترة
                        PdfPTable periodInfoTable = new PdfPTable(2) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
                        periodInfoTable.SetWidths(new float[] { 50, 50 });
                        periodInfoTable.AddCell(new PdfPCell(new Phrase($"الفترة: {(FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)):yyyy/MM/dd} - {(ToDateDatePicker.SelectedDate ?? DateTime.Today):yyyy/MM/dd}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
                        periodInfoTable.AddCell(new PdfPCell(new Phrase($"تاريخ التصدير: {DateTime.Now:yyyy/MM/dd HH:mm:ss}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
                        doc.Add(periodInfoTable);
                        doc.Add(new PdfParagraph(" ", arabicFont));

                        // ─── ملخص مالي ───
                        PdfPTable summaryTitleTable = new PdfPTable(1) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
                        summaryTitleTable.AddCell(new PdfPCell(new Phrase("ملخص مالي", titleFont))
                        {
                            Border = PdfPCell.NO_BORDER,
                            HorizontalAlignment = PdfElement.ALIGN_CENTER
                        });
                        doc.Add(summaryTitleTable);
                        doc.Add(new PdfParagraph(" ", arabicFont));

                        PdfPTable summaryTable = new PdfPTable(2) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
                        summaryTable.SetWidths(new float[] { 50, 50 });
                        summaryTable.AddCell(new PdfPCell(new Phrase($"الإجمالي الإيرادات: {TotalIncomeText.Text}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
                        summaryTable.AddCell(new PdfPCell(new Phrase($"الإجمالي المصروفات: {TotalExpenseText.Text}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
                        summaryTable.AddCell(new PdfPCell(new Phrase($"صافي الربح: {NetProfitText.Text}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
                        summaryTable.AddCell(new PdfPCell(new Phrase($"إجمالي المعاملات: {TotalTransactionsText.Text}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
                        doc.Add(summaryTable);
                        doc.Add(new PdfParagraph(" ", arabicFont));

                        // ─── تفاصيل المعاملات ───
                        PdfPTable transactionsTitleTable = new PdfPTable(1) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
                        transactionsTitleTable.AddCell(new PdfPCell(new Phrase("تفاصيل المعاملات", titleFont))
                        {
                            Border = PdfPCell.NO_BORDER,
                            HorizontalAlignment = PdfElement.ALIGN_CENTER
                        });
                        doc.Add(transactionsTitleTable);
                        doc.Add(new PdfParagraph(" ", arabicFont));

                        // جدول المعاملات
                        PdfPTable transactionsTable = new PdfPTable(4) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
                        transactionsTable.SetWidths(new float[] { 2, 2, 2, 4 });
                        string[] transactionsHeaders = { "التاريخ", "النوع", "المبلغ", "الوصف" };
                        foreach (var h in transactionsHeaders) 
                            transactionsTable.AddCell(new PdfPCell(new Phrase(h, arabicFontBold)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });

                        var transactionList = _context.TreasuryTransactions
                            .Where(t => t.Date >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && t.Date <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                            .OrderBy(t => t.Date)
                            .ToList();

                        foreach (var t in transactionList)
                        {
                            transactionsTable.AddCell(new PdfPCell(new Phrase(t.Date.ToString("yyyy/MM/dd"), arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                            transactionsTable.AddCell(new PdfPCell(new Phrase(t.Type.ToString(), arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                            transactionsTable.AddCell(new PdfPCell(new Phrase($"{t.Amount:N2}", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                            transactionsTable.AddCell(new PdfPCell(new Phrase(t.Description ?? "", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                        }
                        doc.Add(transactionsTable);
                        doc.Add(new PdfParagraph(" ", arabicFont));

                        // ─── فواتير المشتريات ───
                        PdfPTable invoicesTitleTable = new PdfPTable(1) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
                        invoicesTitleTable.AddCell(new PdfPCell(new Phrase("فواتير المشتريات", titleFont))
                        {
                            Border = PdfPCell.NO_BORDER,
                            HorizontalAlignment = PdfElement.ALIGN_CENTER
                        });
                        doc.Add(invoicesTitleTable);
                        doc.Add(new PdfParagraph(" ", arabicFont));

                        // جدول فواتير المشتريات
                        PdfPTable invoicesTable = new PdfPTable(4) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
                        invoicesTable.SetWidths(new float[] { 2, 2, 2, 4 });
                        string[] invoicesHeaders = { "التاريخ", "النوع", "المبلغ", "التفاصيل" };
                        foreach (var h in invoicesHeaders) 
                            invoicesTable.AddCell(new PdfPCell(new Phrase(h, arabicFontBold)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });

                        var purchaseInvoices = _context.PurchaseInvoices
                            .Where(pi => pi.InvoiceDate >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && pi.InvoiceDate <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                            .OrderBy(pi => pi.InvoiceDate)
                            .ToList();

                        foreach (var invoice in purchaseInvoices)
                        {
                            invoicesTable.AddCell(new PdfPCell(new Phrase(invoice.InvoiceDate.ToString("yyyy/MM/dd"), arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                            invoicesTable.AddCell(new PdfPCell(new Phrase("فاتورة شراء", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                            invoicesTable.AddCell(new PdfPCell(new Phrase($"{invoice.TotalAmount:N2}", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                            invoicesTable.AddCell(new PdfPCell(new Phrase($"{invoice.InvoiceNumber} | {invoice.SupplierOrContractor?.Name ?? ""}", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                        }
                        doc.Add(invoicesTable);

                        doc.Close();

                        // Save from memory to file
                        File.WriteAllBytes(filePath, memoryStream.ToArray());
                    }

                    MessageBox.Show("تم تصدير التقرير بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    
                    // Wait a bit longer to ensure file is fully written
                    System.Threading.Thread.Sleep(1000);
                    
                    // Try to open the PDF file
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = filePath,
                            UseShellExecute = true
                        });
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"تم حفظ الملف بنجاح في: {filePath}\n\nيمكنك فتح الملف يدوياً. الخطأ: {ex.Message}", "معلومات", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}\n\nالحل المقترح:\n1. تأكد من وجود خطوط Arabic في النظام\n2. قم بتثبيت خطوط مثل Arial, Tahoma, Times New Roman\n3. إذا استمرت المشكلة، جرب التصدير كـ Excel بدلاً من PDF", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportToPDF(string filePath)
        {
            // ────────────────────────────────
            //       بداية إنشاء ملف PDF
            // ────────────────────────────────
            Document doc = new Document(PdfPageSize.A4);
            PdfWriter writer = PdfWriter.GetInstance(doc, new FileStream(filePath, FileMode.Create));
            writer.RunDirection = PdfWriter.RUN_DIRECTION_RTL;   // مهم جدًا للغة العربية

            doc.Open();

            // تحميل الخط العربي (arial أو أي خط يدعم العربية)
            string fontPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
            BaseFont baseFont = BaseFont.CreateFont(fontPath, BaseFont.IDENTITY_H, BaseFont.NOT_EMBEDDED);
            Font arabicFont = new Font(baseFont, 12, Font.NORMAL);
            Font arabicFontBold = new Font(baseFont, 14, Font.BOLD);
            Font titleFont = new Font(baseFont, 18, Font.BOLD);

            // ─── عنوان التقرير ───
            PdfPTable titleTable = new PdfPTable(1) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
            titleTable.AddCell(new PdfPCell(new Phrase("تقرير متقدم", titleFont))
            {
                Border = PdfPCell.NO_BORDER,
                HorizontalAlignment = PdfElement.ALIGN_CENTER
            });
            doc.Add(titleTable);
            doc.Add(new PdfParagraph(" ", arabicFont));

            // معلومات الفترة
            PdfPTable periodInfoTable = new PdfPTable(2) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
            periodInfoTable.SetWidths(new float[] { 50, 50 });
            periodInfoTable.AddCell(new PdfPCell(new Phrase($"الفترة: {(FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)):yyyy/MM/dd} - {(ToDateDatePicker.SelectedDate ?? DateTime.Today):yyyy/MM/dd}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
            periodInfoTable.AddCell(new PdfPCell(new Phrase($"تاريخ التصدير: {DateTime.Now:yyyy/MM/dd HH:mm:ss}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
            doc.Add(periodInfoTable);
            doc.Add(new PdfParagraph(" ", arabicFont));

            // ─── ملخص مالي ───
            PdfPTable summaryTitleTable = new PdfPTable(1) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
            summaryTitleTable.AddCell(new PdfPCell(new Phrase("ملخص مالي", titleFont))
            {
                Border = PdfPCell.NO_BORDER,
                HorizontalAlignment = PdfElement.ALIGN_CENTER
            });
            doc.Add(summaryTitleTable);
            doc.Add(new PdfParagraph(" ", arabicFont));

            PdfPTable summaryTable = new PdfPTable(2) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
            summaryTable.SetWidths(new float[] { 50, 50 });
            summaryTable.AddCell(new PdfPCell(new Phrase($"الإجمالي الإيرادات: {TotalIncomeText.Text}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
            summaryTable.AddCell(new PdfPCell(new Phrase($"الإجمالي المصروفات: {TotalExpenseText.Text}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
            summaryTable.AddCell(new PdfPCell(new Phrase($"صافي الربح: {NetProfitText.Text}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
            summaryTable.AddCell(new PdfPCell(new Phrase($"إجمالي المعاملات: {TotalTransactionsText.Text}", arabicFontBold)) { Border = 0, HorizontalAlignment = PdfElement.ALIGN_RIGHT });
            doc.Add(summaryTable);
            doc.Add(new PdfParagraph(" ", arabicFont));

            // ─── تفاصيل المعاملات ───
            PdfPTable transactionsTitleTable = new PdfPTable(1) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
            transactionsTitleTable.AddCell(new PdfPCell(new Phrase("تفاصيل المعاملات", titleFont))
            {
                Border = PdfPCell.NO_BORDER,
                HorizontalAlignment = PdfElement.ALIGN_CENTER
            });
            doc.Add(transactionsTitleTable);
            doc.Add(new PdfParagraph(" ", arabicFont));

            // جدول المعاملات
            PdfPTable transactionsTable = new PdfPTable(4) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
            transactionsTable.SetWidths(new float[] { 2, 2, 2, 4 });
            string[] transactionsHeaders = { "التاريخ", "النوع", "المبلغ", "الوصف" };
            foreach (var h in transactionsHeaders) 
                transactionsTable.AddCell(new PdfPCell(new Phrase(h, arabicFontBold)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });

            var transactionList = _context.TreasuryTransactions
                .Where(t => t.Date >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && t.Date <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                .OrderBy(t => t.Date)
                .ToList();

            foreach (var t in transactionList)
            {
                transactionsTable.AddCell(new PdfPCell(new Phrase(t.Date.ToString("yyyy/MM/dd"), arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                transactionsTable.AddCell(new PdfPCell(new Phrase(t.Type.ToString(), arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                transactionsTable.AddCell(new PdfPCell(new Phrase($"{t.Amount:N2}", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                transactionsTable.AddCell(new PdfPCell(new Phrase(t.Description ?? "", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
            }
            doc.Add(transactionsTable);
            doc.Add(new PdfParagraph(" ", arabicFont));

            // ─── فواتير المشتريات ───
            PdfPTable invoicesTitleTable = new PdfPTable(1) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
            invoicesTitleTable.AddCell(new PdfPCell(new Phrase("فواتير المشتريات", titleFont))
            {
                Border = PdfPCell.NO_BORDER,
                HorizontalAlignment = PdfElement.ALIGN_CENTER
            });
            doc.Add(invoicesTitleTable);
            doc.Add(new PdfParagraph(" ", arabicFont));

            // جدول فواتير المشتريات
            PdfPTable invoicesTable = new PdfPTable(4) { RunDirection = PdfWriter.RUN_DIRECTION_RTL, WidthPercentage = 100 };
            invoicesTable.SetWidths(new float[] { 2, 2, 2, 4 });
            string[] invoicesHeaders = { "التاريخ", "النوع", "المبلغ", "التفاصيل" };
            foreach (var h in invoicesHeaders) 
                invoicesTable.AddCell(new PdfPCell(new Phrase(h, arabicFontBold)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });

            var purchaseInvoices = _context.PurchaseInvoices
                .Where(pi => pi.InvoiceDate >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && pi.InvoiceDate <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                .OrderBy(pi => pi.InvoiceDate)
                .ToList();

            foreach (var invoice in purchaseInvoices)
            {
                invoicesTable.AddCell(new PdfPCell(new Phrase(invoice.InvoiceDate.ToString("yyyy/MM/dd"), arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                invoicesTable.AddCell(new PdfPCell(new Phrase("فاتورة شراء", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                invoicesTable.AddCell(new PdfPCell(new Phrase($"{invoice.TotalAmount:N2}", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
                invoicesTable.AddCell(new PdfPCell(new Phrase($"{invoice.InvoiceNumber} | {invoice.SupplierOrContractor?.Name ?? ""}", arabicFont)) { HorizontalAlignment = PdfElement.ALIGN_CENTER });
            }
            doc.Add(invoicesTable);

            doc.Close();
        }

        private void ExportToExcelAdvanced(string filePath)
        {
            using (var workbook = new XLWorkbook())
            {
                var worksheet = workbook.Worksheets.Add("تقرير متقدم");
                worksheet.RightToLeft = true;
                int row = 1;

                // ─── إعدادات الصفحة ───
                worksheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
                worksheet.PageSetup.Margins.Top = 0.5;
                worksheet.PageSetup.Margins.Bottom = 0.5;
                worksheet.PageSetup.Margins.Left = 0.5;
                worksheet.PageSetup.Margins.Right = 0.5;

                // ─── عنوان التقرير ───
                worksheet.Cell(row, 1).Value = "تقرير متقدم";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 18;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#2C3E50");
                worksheet.Range(row, 1, row, 6).Merge();
                worksheet.Range(row, 1, row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Range(row, 1, row, 6).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                worksheet.Range(row, 1, row, 6).Style.Fill.BackgroundColor = XLColor.FromHtml("#ECF0F1");
                worksheet.Range(row, 1, row, 6).Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                worksheet.Range(row, 1, row, 6).Style.Border.OutsideBorderColor = XLColor.FromHtml("#34495E");
                row += 2;

                // ─── معلومات الفترة ───
                worksheet.Cell(row, 1).Value = $"الفترة: {(FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)):yyyy/MM/dd} - {(ToDateDatePicker.SelectedDate ?? DateTime.Today):yyyy/MM/dd}";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 12;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#2C3E50");
                worksheet.Range(row, 1, row, 3).Merge();
                worksheet.Range(row, 1, row, 3).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F6F3");
                worksheet.Range(row, 1, row, 3).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                worksheet.Range(row, 1, row, 3).Style.Border.OutsideBorderColor = XLColor.FromHtml("#27AE60");
                row++;
                
                worksheet.Cell(row, 1).Value = $"تاريخ التصدير: {DateTime.Now:yyyy/MM/dd HH:mm:ss}";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 12;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#2C3E50");
                worksheet.Range(row, 1, row, 3).Merge();
                worksheet.Range(row, 1, row, 3).Style.Fill.BackgroundColor = XLColor.FromHtml("#FEF5E7");
                worksheet.Range(row, 1, row, 3).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                worksheet.Range(row, 1, row, 3).Style.Border.OutsideBorderColor = XLColor.FromHtml("#F39C12");
                row += 2;

                // ─── ملخص مالي ───
                worksheet.Cell(row, 1).Value = "ملخص مالي";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 14;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#FFFFFF");
                worksheet.Range(row, 1, row, 6).Merge();
                worksheet.Range(row, 1, row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Range(row, 1, row, 6).Style.Fill.BackgroundColor = XLColor.FromHtml("#3498DB");
                worksheet.Range(row, 1, row, 6).Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                worksheet.Range(row, 1, row, 6).Style.Border.OutsideBorderColor = XLColor.FromHtml("#2980B9");
                row++;

                // إطار الملخص المالي
                var summaryRange = worksheet.Range(row, 1, row + 4, 6);
                summaryRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                summaryRange.Style.Border.OutsideBorderColor = XLColor.FromHtml("#3498DB");
                summaryRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                summaryRange.Style.Border.InsideBorderColor = XLColor.FromHtml("#BDC3C7");

                worksheet.Cell(row, 1).Value = "الإجمالي الإيرادات:";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 12;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#27AE60");
                worksheet.Cell(row, 2).Value = TotalIncomeText.Text;
                worksheet.Cell(row, 2).Style.Font.Bold = true;
                worksheet.Cell(row, 2).Style.Font.FontSize = 12;
                worksheet.Cell(row, 2).Style.Font.FontColor = XLColor.FromHtml("#27AE60");
                worksheet.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
                worksheet.Range(row, 1, row, 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#D5F4E6");
                row++;
                
                worksheet.Cell(row, 1).Value = "الإجمالي المصروفات:";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 12;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#E74C3C");
                worksheet.Cell(row, 2).Value = TotalExpenseText.Text;
                worksheet.Cell(row, 2).Style.Font.Bold = true;
                worksheet.Cell(row, 2).Style.Font.FontSize = 12;
                worksheet.Cell(row, 2).Style.Font.FontColor = XLColor.FromHtml("#E74C3C");
                worksheet.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
                worksheet.Range(row, 1, row, 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#FADBD8");
                row++;
                
                worksheet.Cell(row, 1).Value = "صافي الربح:";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 12;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#8E44AD");
                worksheet.Cell(row, 2).Value = NetProfitText.Text;
                worksheet.Cell(row, 2).Style.Font.Bold = true;
                worksheet.Cell(row, 2).Style.Font.FontSize = 12;
                worksheet.Cell(row, 2).Style.Font.FontColor = XLColor.FromHtml("#8E44AD");
                worksheet.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
                worksheet.Range(row, 1, row, 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#EBDEF0");
                row++;
                
                worksheet.Cell(row, 1).Value = "إجمالي المعاملات:";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 12;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#F39C12");
                worksheet.Cell(row, 2).Value = TotalTransactionsText.Text;
                worksheet.Cell(row, 2).Style.Font.Bold = true;
                worksheet.Cell(row, 2).Style.Font.FontSize = 12;
                worksheet.Cell(row, 2).Style.Font.FontColor = XLColor.FromHtml("#F39C12");
                worksheet.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
                worksheet.Range(row, 1, row, 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#FEF9E7");
                row += 3;

                // ─── تفاصيل المعاملات ───
                worksheet.Cell(row, 1).Value = "تفاصيل المعاملات";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 14;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#FFFFFF");
                worksheet.Range(row, 1, row, 6).Merge();
                worksheet.Range(row, 1, row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Range(row, 1, row, 6).Style.Fill.BackgroundColor = XLColor.FromHtml("#16A085");
                worksheet.Range(row, 1, row, 6).Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                worksheet.Range(row, 1, row, 6).Style.Border.OutsideBorderColor = XLColor.FromHtml("#138D75");
                row++;

                // Headers for transactions
                string[] headers = { "التاريخ", "النوع", "المبلغ", "الوصف", "الحالة", "ملاحظات" };
                for (int i = 0; i < headers.Length; i++)
                {
                    worksheet.Cell(row, i + 1).Value = headers[i];
                    worksheet.Cell(row, i + 1).Style.Font.Bold = true;
                    worksheet.Cell(row, i + 1).Style.Font.FontSize = 12;
                    worksheet.Cell(row, i + 1).Style.Font.FontColor = XLColor.FromHtml("#FFFFFF");
                    worksheet.Cell(row, i + 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, i + 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                }
                
                var headerRange = worksheet.Range(row, 1, row, headers.Length);
                headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#2ECC71");
                headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                headerRange.Style.Border.OutsideBorderColor = XLColor.FromHtml("#27AE60");
                headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                headerRange.Style.Border.InsideBorderColor = XLColor.FromHtml("#229954");
                row++;

                // Add transaction data
                var transactionList = _context.TreasuryTransactions
                    .Where(t => t.Date >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && t.Date <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                    .OrderBy(t => t.Date)
                    .ToList();

                int dataStartRow = row;
                foreach (var t in transactionList)
                {
                    worksheet.Cell(row, 1).Value = t.Date.ToString("yyyy/MM/dd");
                    worksheet.Cell(row, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 1).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 2).Value = t.Type.ToString();
                    worksheet.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 2).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 3).Value = t.Amount;
                    worksheet.Cell(row, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 3).Style.NumberFormat.Format = "#,##0.00";
                    worksheet.Cell(row, 3).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 4).Value = t.Description ?? "";
                    worksheet.Cell(row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                    worksheet.Cell(row, 4).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 5).Value = t.Type == TransactionType.Income ? "وارد" : "منصرف";
                    worksheet.Cell(row, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 5).Style.Font.FontSize = 11;
                    if (t.Type == TransactionType.Income)
                    {
                        worksheet.Cell(row, 5).Style.Font.FontColor = XLColor.FromHtml("#27AE60");
                        worksheet.Cell(row, 5).Style.Fill.BackgroundColor = XLColor.FromHtml("#D5F4E6");
                    }
                    else
                    {
                        worksheet.Cell(row, 5).Style.Font.FontColor = XLColor.FromHtml("#E74C3C");
                        worksheet.Cell(row, 5).Style.Fill.BackgroundColor = XLColor.FromHtml("#FADBD8");
                    }
                    
                    worksheet.Cell(row, 6).Value = "";
                    worksheet.Cell(row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                    worksheet.Cell(row, 6).Style.Font.FontSize = 11;
                    
                    row++;
                }

                // Apply borders to data range
                var dataRange = worksheet.Range(dataStartRow, 1, row - 1, headers.Length);
                dataRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                dataRange.Style.Border.OutsideBorderColor = XLColor.FromHtml("#34495E");
                dataRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                dataRange.Style.Border.InsideBorderColor = XLColor.FromHtml("#BDC3C7");
                
                // Alternate row colors
                for (int i = dataStartRow; i < row; i++)
                {
                    if ((i - dataStartRow) % 2 == 0)
                    {
                        worksheet.Range(i, 1, i, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#F8F9F9");
                    }
                }
                row += 2;

                // ─── فواتير المشتريات ───
                worksheet.Cell(row, 1).Value = "فواتير المشتريات";
                worksheet.Cell(row, 1).Style.Font.Bold = true;
                worksheet.Cell(row, 1).Style.Font.FontSize = 14;
                worksheet.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#FFFFFF");
                worksheet.Range(row, 1, row, 6).Merge();
                worksheet.Range(row, 1, row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Range(row, 1, row, 6).Style.Fill.BackgroundColor = XLColor.FromHtml("#E67E22");
                worksheet.Range(row, 1, row, 6).Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                worksheet.Range(row, 1, row, 6).Style.Border.OutsideBorderColor = XLColor.FromHtml("#D35400");
                row++;

                // Headers for purchase invoices
                string[] invoiceHeaders = { "التاريخ", "رقم الفاتورة", "المورد", "المبلغ", "الضريبة", "الإجمالي" };
                for (int i = 0; i < invoiceHeaders.Length; i++)
                {
                    worksheet.Cell(row, i + 1).Value = invoiceHeaders[i];
                    worksheet.Cell(row, i + 1).Style.Font.Bold = true;
                    worksheet.Cell(row, i + 1).Style.Font.FontSize = 12;
                    worksheet.Cell(row, i + 1).Style.Font.FontColor = XLColor.FromHtml("#FFFFFF");
                    worksheet.Cell(row, i + 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, i + 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                }
                
                var invoiceHeaderRange = worksheet.Range(row, 1, row, invoiceHeaders.Length);
                invoiceHeaderRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#E74C3C");
                invoiceHeaderRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                invoiceHeaderRange.Style.Border.OutsideBorderColor = XLColor.FromHtml("#C0392B");
                invoiceHeaderRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                invoiceHeaderRange.Style.Border.InsideBorderColor = XLColor.FromHtml("#A93226");
                row++;

                // Add invoice data
                var purchaseInvoices = _context.PurchaseInvoices
                    .Where(pi => pi.InvoiceDate >= (FromDateDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-12)) && pi.InvoiceDate <= (ToDateDatePicker.SelectedDate ?? DateTime.Today))
                    .OrderBy(pi => pi.InvoiceDate)
                    .ToList();

                int invoiceDataStartRow = row;
                foreach (var invoice in purchaseInvoices)
                {
                    worksheet.Cell(row, 1).Value = invoice.InvoiceDate.ToString("yyyy/MM/dd");
                    worksheet.Cell(row, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 1).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 2).Value = invoice.InvoiceNumber ?? "";
                    worksheet.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 2).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 3).Value = invoice.SupplierOrContractor?.Name ?? "";
                    worksheet.Cell(row, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                    worksheet.Cell(row, 3).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 4).Value = invoice.TotalAmount * 0.8m; // Assuming 80% is base amount
                    worksheet.Cell(row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 4).Style.NumberFormat.Format = "#,##0.00";
                    worksheet.Cell(row, 4).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 5).Value = invoice.TotalAmount * 0.2m; // Assuming 20% is tax
                    worksheet.Cell(row, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 5).Style.NumberFormat.Format = "#,##0.00";
                    worksheet.Cell(row, 5).Style.Font.FontSize = 11;
                    
                    worksheet.Cell(row, 6).Value = invoice.TotalAmount;
                    worksheet.Cell(row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    worksheet.Cell(row, 6).Style.NumberFormat.Format = "#,##0.00";
                    worksheet.Cell(row, 6).Style.Font.Bold = true;
                    worksheet.Cell(row, 6).Style.Font.FontSize = 11;
                    worksheet.Cell(row, 6).Style.Font.FontColor = XLColor.FromHtml("#E74C3C");
                    
                    row++;
                }

                // Apply borders to invoice data range
                var invoiceDataRange = worksheet.Range(invoiceDataStartRow, 1, row - 1, invoiceHeaders.Length);
                invoiceDataRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                invoiceDataRange.Style.Border.OutsideBorderColor = XLColor.FromHtml("#34495E");
                invoiceDataRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                invoiceDataRange.Style.Border.InsideBorderColor = XLColor.FromHtml("#BDC3C7");
                
                // Alternate row colors for invoices
                for (int i = invoiceDataStartRow; i < row; i++)
                {
                    if ((i - invoiceDataStartRow) % 2 == 0)
                    {
                        worksheet.Range(i, 1, i, invoiceHeaders.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#FDF2E9");
                    }
                }

                // ─── إجماليات الفواتير ───
                row += 2;
                worksheet.Cell(row, 4).Value = "الإجمالي:";
                worksheet.Cell(row, 4).Style.Font.Bold = true;
                worksheet.Cell(row, 4).Style.Font.FontSize = 12;
                worksheet.Cell(row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
                worksheet.Cell(row, 5).Value = purchaseInvoices.Sum(pi => pi.TotalAmount * 0.2m);
                worksheet.Cell(row, 5).Style.Font.Bold = true;
                worksheet.Cell(row, 5).Style.Font.FontSize = 12;
                worksheet.Cell(row, 5).Style.NumberFormat.Format = "#,##0.00";
                worksheet.Cell(row, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Cell(row, 5).Style.Fill.BackgroundColor = XLColor.FromHtml("#FADBD8");
                worksheet.Cell(row, 6).Value = purchaseInvoices.Sum(pi => pi.TotalAmount);
                worksheet.Cell(row, 6).Style.Font.Bold = true;
                worksheet.Cell(row, 6).Style.Font.FontSize = 12;
                worksheet.Cell(row, 6).Style.NumberFormat.Format = "#,##0.00";
                worksheet.Cell(row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                worksheet.Cell(row, 6).Style.Fill.BackgroundColor = XLColor.FromHtml("#FADBD8");
                
                var totalRange = worksheet.Range(row, 4, row, 6);
                totalRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                totalRange.Style.Border.OutsideBorderColor = XLColor.FromHtml("#E74C3C");

                // ─── ضبط عرض الأعمدة ───
                worksheet.Columns().AdjustToContents();
                worksheet.Column(4).Width = 30; // Description column
                worksheet.Column(6).Width = 15; // Total column

                // ─── إضافة تذييل الصفحة ───
                var lastRow = worksheet.LastRowUsed();
                int footerRow;
                
                if (lastRow != null)
                {
                    footerRow = lastRow.RowNumber() + 2;
                    worksheet.Cell(footerRow, 1).Value = $"تم إنشاء هذا التقرير بواسطة نظام المحاسبة المتقدم - {DateTime.Now:yyyy/MM/dd HH:mm:ss}";
                    worksheet.Cell(footerRow, 1).Style.Font.Italic = true;
                    worksheet.Cell(footerRow, 1).Style.Font.FontSize = 10;
                    worksheet.Cell(footerRow, 1).Style.Font.FontColor = XLColor.FromHtml("#7F8C8D");
                }
                else
                {
                    // Fallback if no data
                    footerRow = 2;
                    worksheet.Cell(footerRow, 1).Value = $"تم إنشاء هذا التقرير بواسطة نظام المحاسبة المتقدم - {DateTime.Now:yyyy/MM/dd HH:mm:ss}";
                    worksheet.Cell(footerRow, 1).Style.Font.Italic = true;
                    worksheet.Cell(footerRow, 1).Style.Font.FontSize = 10;
                    worksheet.Cell(footerRow, 1).Style.Font.FontColor = XLColor.FromHtml("#7F8C8D");
                }
                
                worksheet.Range(footerRow, 1, footerRow, 6).Merge();
                worksheet.Range(footerRow, 1, footerRow, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                workbook.SaveAs(filePath);
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            HomePage homePage = new();
            homePage.Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد تسجيل الخروج؟", "تأكيد تسجيل الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    // Data classes for binding
    public class MonthlyData
    {
        public string Month { get; set; } = string.Empty;
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal NetProfit { get; set; }
    }

    public class CategoryData
    {
        public string Category { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public double Percentage { get; set; }
    }

    public class TopClientData
    {
        public string ClientName { get; set; } = string.Empty;
        public int TransactionCount { get; set; }
        public decimal TotalIncome { get; set; }
        public decimal TotalExpense { get; set; }
        public decimal TotalAmount { get; set; } // This will represent income for ranking
    }

    public class TopSupplierData
    {
        public string SupplierName { get; set; } = string.Empty;
        public int PaymentCount { get; set; }
        public decimal TotalAmount { get; set; }
    }

    public class MonthlyAnalysisData
    {
        public string Month { get; set; } = string.Empty;
        public int Year { get; set; }
        public int MonthNumber { get; set; }
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal NetProfit { get; set; }
        public double ProfitPercentage { get; set; }
        public int TransactionCount { get; set; }
    }
}
