using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    public partial class TreasuryReportsPage : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private DateTime _fromDate;
        private DateTime _toDate;
        private decimal _currentBalance;
        private decimal _todayIncome;
        private decimal _todayExpense;
        private decimal _netToday;
        private int _todayIncomeCount;
        private int _todayExpenseCount;
        private double _balanceChange;
        private ObservableCollection<TreasuryReportTransaction> _recentTransactions;
        private ObservableCollection<BalanceHistoryItem> _balanceHistory;
        private DateTime _lastUpdateTime;

        public static string CurrentDate => DateTime.Now.ToString("dddd، dd MMMM yyyy", new System.Globalization.CultureInfo("ar-EG"));

        public DateTime FromDate
        {
            get => _fromDate;
            set
            {
                _fromDate = value;
                OnPropertyChanged(nameof(FromDate));
            }
        }

        public DateTime ToDate
        {
            get => _toDate;
            set
            {
                _toDate = value;
                OnPropertyChanged(nameof(ToDate));
            }
        }

        public decimal CurrentBalance
        {
            get => _currentBalance;
            set
            {
                _currentBalance = value;
                OnPropertyChanged(nameof(CurrentBalance));
            }
        }

        public decimal TodayIncome
        {
            get => _todayIncome;
            set
            {
                _todayIncome = value;
                OnPropertyChanged(nameof(TodayIncome));
            }
        }

        public decimal TodayExpense
        {
            get => _todayExpense;
            set
            {
                _todayExpense = value;
                OnPropertyChanged(nameof(TodayExpense));
            }
        }

        public decimal NetToday
        {
            get => _netToday;
            set
            {
                _netToday = value;
                OnPropertyChanged(nameof(NetToday));
            }
        }

        public int TodayIncomeCount
        {
            get => _todayIncomeCount;
            set
            {
                _todayIncomeCount = value;
                OnPropertyChanged(nameof(TodayIncomeCount));
            }
        }

        public int TodayExpenseCount
        {
            get => _todayExpenseCount;
            set
            {
                _todayExpenseCount = value;
                OnPropertyChanged(nameof(TodayExpenseCount));
            }
        }

        public double BalanceChange
        {
            get => _balanceChange;
            set
            {
                _balanceChange = value;
                OnPropertyChanged(nameof(BalanceChange));
            }
        }

        public ObservableCollection<TreasuryReportTransaction> RecentTransactions
        {
            get => _recentTransactions;
            set
            {
                _recentTransactions = value;
                OnPropertyChanged(nameof(RecentTransactions));
            }
        }

        public ObservableCollection<BalanceHistoryItem> BalanceHistory
        {
            get => _balanceHistory;
            set
            {
                _balanceHistory = value;
                OnPropertyChanged(nameof(BalanceHistory));
            }
        }

        public DateTime LastUpdateTime
        {
            get => _lastUpdateTime;
            set
            {
                _lastUpdateTime = value;
                OnPropertyChanged(nameof(LastUpdateTime));
            }
        }

        private bool _isLoading = false;

        public TreasuryReportsPage()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();

            // Initialize date range
            ToDate = DateTime.Today;
            FromDate = DateTime.Today.AddDays(-30);

            // Initialize collections
            _recentTransactions = new ObservableCollection<TreasuryReportTransaction>();
            _balanceHistory = new ObservableCollection<BalanceHistoryItem>();

            // Set DataContext
            this.DataContext = this;

            // Load initial data
            LoadData();

            // Subscribe to window closing event
            this.Closing += TreasuryReportsPage_Closing;
        }

        private void TreasuryReportsPage_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Dispose the shared context when window closes
            DbContextManager.DisposeSharedContext();
        }

        private void LoadData()
        {
            if (_isLoading) return; // Prevent multiple loads
            
            try
            {
                _isLoading = true;
                StatusText.Text = "🔄 جاري التحميل...";
                
                // Load summary data
                LoadSummaryData();
                
                // Load recent transactions
                LoadRecentTransactions();
                
                // Load balance history
                LoadBalanceHistory();
                
                // Update last update time
                LastUpdateTime = DateTime.Now;
                StatusText.Text = "✅ تم التحميل بنجاح";
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ حدث خطأ";
                
                // Log the full exception details for debugging
                var errorMessage = $"خطأ في تحميل البيانات: {ex.Message}\n\n" +
                                 $"نوع الاستثناء: {ex.GetType().Name}\n" +
                                 $"المصدر: {ex.Source}\n" +
                                 $"الـ Stack Trace: {ex.StackTrace}";
                
                // Show detailed error only in debug mode or for critical errors
                #if DEBUG
                MessageBox.Show(errorMessage, "خطأ في تحميل البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                #else
                // In production, show a simpler message
                MessageBox.Show($"حدث خطأ أثناء تحميل بيانات التقارير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                #endif
            }
            finally
            {
                _isLoading = false;
            }
        }

        private void LoadSummaryData()
        {
            // [W5] Computation centralized in FinancialSummaryService,
            // definition C (GetTreasuryBasedSummary) — replicates the previous
            // inline computation exactly: ALL-TIME TreasuryTransactions totals
            // (income: Income/Deposit/CustomerPayment; expenses: Withdrawal/
            // Expense/OfficeExpense/PaySupplier/IssueCommitment) plus today's
            // figures filtered by Date.Date == today. Numbers unchanged.
            // NOTE: the status line below still reports the raw row count,
            // exactly as before (it counts rows, not a summary figure).
            StatusText.Text = $"📊 تم العثور على {_context.TreasuryTransactions.Count()} معاملة";

            var summary = FinancialSummaryService.GetTreasuryBasedSummary(_context);

            // Current balance = Income - Expenses
            CurrentBalance = summary.CurrentBalance;

            TodayIncome = summary.TodayIncome;
            TodayExpense = summary.TodayExpense;
            NetToday = summary.NetToday;

            TodayIncomeCount = summary.TodayIncomeCount;
            TodayExpenseCount = summary.TodayExpenseCount;

            // Calculate balance change percentage
            var yesterdayBalance = CurrentBalance - NetToday;
            if (yesterdayBalance != 0)
                BalanceChange = (double)(NetToday / yesterdayBalance) * 100;
            else
                BalanceChange = 0;
        }

        private void LoadRecentTransactions()
        {
            var transactions = _context.TreasuryTransactions
                .OrderByDescending(t => t.Date)
                .Take(20)
                .Select(t => new TreasuryReportTransaction
                {
                    Date = t.Date,
                    Description = t.Description ?? "غير محدد",
                    Category = GetTreasuryCategoryName(t),
                    Income = (t.Type == TransactionType.Income || 
                             t.Type == TransactionType.Deposit ||
                             t.Type == TransactionType.CustomerPayment) ? t.Amount : 0,
                    Expense = (t.Type == TransactionType.Withdrawal || 
                              t.Type == TransactionType.Expense || 
                              t.Type == TransactionType.OfficeExpense ||
                              t.Type == TransactionType.PaySupplier ||
                              t.Type == TransactionType.IssueCommitment) ? t.Amount : 0,
                    Balance = 0 // Will be calculated later
                })
                .ToList();

            // Calculate running balance
            decimal runningBalance = CalculateTreasuryBalanceAtDate(DateTime.Today.AddDays(1));
            for (int i = transactions.Count - 1; i >= 0; i--)
            {
                var transaction = transactions[i];
                runningBalance = runningBalance - transaction.Income + transaction.Expense;
                transaction.Balance = runningBalance;
            }

            RecentTransactions.Clear();
            foreach (var transaction in transactions)
            {
                RecentTransactions.Add(transaction);
            }
            
            // Debug: Show recent transactions count
            StatusText.Text = $"📊 تم العثور على {transactions.Count} معاملة حديثة";
        }

        private string GetTreasuryCategoryName(TreasuryTransaction transaction)
        {
            if (transaction.Type == TransactionType.Income || 
                transaction.Type == TransactionType.Deposit ||
                transaction.Type == TransactionType.CustomerPayment)
                return "إيداع";
            else if (transaction.Type == TransactionType.Withdrawal || 
                     transaction.Type == TransactionType.Expense || 
                     transaction.Type == TransactionType.OfficeExpense ||
                     transaction.Type == TransactionType.PaySupplier ||
                     transaction.Type == TransactionType.IssueCommitment)
                return "سحب";
            else
                return "تحويل";
        }

        private void LoadBalanceHistory()
        {
            BalanceHistory.Clear();
            
            var startDate = FromDate.Date;
            var endDate = ToDate.Date;
            var transactions = _context.TreasuryTransactions
                .Where(t => t.Date.Date >= startDate && t.Date.Date <= endDate)
                .OrderBy(t => t.Date)
                .ToList();

            // Group transactions by date and calculate daily balance
            var dailyBalances = new Dictionary<DateTime, decimal>();
            var currentDate = startDate;
            decimal runningBalance = CalculateTreasuryBalanceAtDate(startDate.AddDays(-1));

            while (currentDate <= endDate)
            {
                var dayTransactions = transactions.Where(t => t.Date.Date == currentDate.Date).ToList();
                
                foreach (var transaction in dayTransactions)
                {
                    // Use same logic as LoadSummaryData - REMOVED CostOfPurchase to avoid double counting
                    if (transaction.Type == TransactionType.Income || 
                        transaction.Type == TransactionType.Deposit ||
                        transaction.Type == TransactionType.CustomerPayment)
                        runningBalance += transaction.Amount;
                    else if (transaction.Type == TransactionType.Withdrawal || 
                             transaction.Type == TransactionType.Expense || 
                             transaction.Type == TransactionType.OfficeExpense ||
                             transaction.Type == TransactionType.PaySupplier ||
                             transaction.Type == TransactionType.IssueCommitment)
                        runningBalance -= transaction.Amount;
                }

                dailyBalances[currentDate] = runningBalance;
                currentDate = currentDate.AddDays(1);
            }

            // Add to BalanceHistory collection
            foreach (var kvp in dailyBalances.OrderBy(x => x.Key))
            {
                BalanceHistory.Add(new BalanceHistoryItem
                {
                    Date = kvp.Key.ToString("dd/MM/yyyy"),
                    Balance = kvp.Value
                });
            }
            
            // Debug: Show balance history count
            StatusText.Text = $"📊 تم العثور على {dailyBalances.Count} يوم في تاريخ الرصيد";
        }

        private decimal CalculateTreasuryBalanceAtDate(DateTime date)
        {
            var transactions = _context.TreasuryTransactions
                .Where(t => t.Date.Date <= date.Date)
                .ToList();
            
            // Use the same calculation logic as LoadSummaryData - REMOVED CostOfPurchase to avoid double counting
            decimal totalIncome = transactions
                .Where(t => t.Type == TransactionType.Income || 
                           t.Type == TransactionType.Deposit ||
                           t.Type == TransactionType.CustomerPayment)
                .Sum(t => t.Amount);
            
            decimal totalExpenses = transactions
                .Where(t => t.Type == TransactionType.Withdrawal || 
                           t.Type == TransactionType.Expense || 
                           t.Type == TransactionType.OfficeExpense ||
                           t.Type == TransactionType.PaySupplier ||
                           t.Type == TransactionType.IssueCommitment)
                .Sum(t => t.Amount);
            
            return totalIncome - totalExpenses;
        }

        private static string GetCategoryName(TransactionType type)
        {
            return type == TransactionType.Income ? "إيرادات" : "مصروفات";
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StatusText.Text = "🔄 جاري تحديث البيانات...";
                
                // Force refresh of all data
                LoadSummaryData();
                LoadRecentTransactions();
                LoadBalanceHistory();
                
                // Update last update time
                LastUpdateTime = DateTime.Now;
                StatusText.Text = "✅ تم التحديث بنجاح";
                
                // Show success message
                MessageBox.Show("تم تحديث جميع البيانات بنجاح!", "تحديث", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ فشل التحديث";
                MessageBox.Show($"حدث خطأ أثناء التحديث: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StatusText.Text = "🔄 جاري التصدير...";
                
                // Create a simple CSV export
                var csv = new System.Text.StringBuilder();
                csv.AppendLine("التاريخ,الوصف,التصنيف,الوارد,الصادر,الرصيد");
                
                foreach (var transaction in RecentTransactions)
                {
                    csv.AppendLine($"{transaction.Date:yyyy-MM-dd},{transaction.Description},{transaction.Category},{transaction.Income},{transaction.Expense},{transaction.Balance}");
                }
                
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    FileName = $"تقرير_الخزينة_{DateTime.Now:yyyyMMdd}.csv"
                };
                
                if (saveFileDialog.ShowDialog() == true)
                {
                    System.IO.File.WriteAllText(saveFileDialog.FileName, csv.ToString(), System.Text.Encoding.UTF8);
                    MessageBox.Show("تم تصدير التقرير بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    StatusText.Text = "✅ تم التصدير بنجاح";
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ فشل التصدير";
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void WeeklyChart_Click(object sender, RoutedEventArgs e)
        {
            // Load weekly data and refresh
            FromDate = DateTime.Today.AddDays(-7);
            ToDate = DateTime.Today;
            LoadData();
        }

        private void MonthlyChart_Click(object sender, RoutedEventArgs e)
        {
            // Load monthly data and refresh
            FromDate = DateTime.Today.AddDays(-30);
            ToDate = DateTime.Today;
            LoadData();
        }

        private void ViewAllTransactions_Click(object sender, RoutedEventArgs e)
        {
            // Open TreasuryHistoryWindow to show all transactions
            try
            {
                var historyWindow = new TreasuryHistoryWindow();
                historyWindow.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في فتح سجل الحركات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddTransaction_Click(object sender, RoutedEventArgs e)
        {
            // Open deposit window for adding transactions
            try
            {
                var depositWindow = new DirectDepositWindow();
                depositWindow.ShowDialog();
                // Refresh data after adding transaction
                LoadData();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في فتح نافذة إضافة حركة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void TreasuryStatement_Click(object sender, RoutedEventArgs e)
        {
            GenerateTreasuryStatement();
        }

        private void TodayMovement_Click(object sender, RoutedEventArgs e)
        {
            GenerateTodayMovementReport();
        }

        private void InventoryReport_Click(object sender, RoutedEventArgs e)
        {
            GenerateInventoryReport();
        }

        private void MajorExpenses_Click(object sender, RoutedEventArgs e)
        {
            GenerateMajorExpensesReport();
        }

        private void IncomeReport_Click(object sender, RoutedEventArgs e)
        {
            GenerateIncomeReport();
        }

        private void ExpenseReport_Click(object sender, RoutedEventArgs e)
        {
            GenerateExpenseReport();
        }

        private void PerformanceAnalysis_Click(object sender, RoutedEventArgs e)
        {
            GeneratePerformanceAnalysis();
        }

        private void CustomReport_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var customReportWindow = new CustomReportWindow();
                customReportWindow.Owner = this;
                customReportWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في فتح نافذة التقرير المخصص: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GenerateTreasuryStatement()
        {
            try
            {
                var transactions = _context.TreasuryTransactions
                    .Where(t => t.Date.Date >= FromDate.Date && t.Date.Date <= ToDate.Date)
                    .OrderBy(t => t.Date)
                    .ToList();

                decimal openingBalance = CalculateTreasuryBalanceAtDate(FromDate.AddDays(-1));
                decimal totalIncome = 0;
                decimal totalExpense = 0;
                decimal runningBalance = openingBalance;

                // Prepare data for professional report
                var transactionData = new List<string[]>();
                
                foreach (var transaction in transactions)
                {
                    bool isIncome = transaction.ToAccount != null && 
                        (transaction.ToAccount.Contains("كاش") || transaction.ToAccount.Contains("حساب بنكي") || transaction.ToAccount.Contains("محفظة"));
                    
                    var income = isIncome ? transaction.Amount : 0;
                    var expense = !isIncome ? transaction.Amount : 0;
                    runningBalance += income - expense;
                    
                    if (isIncome)
                        totalIncome += income;
                    else
                        totalExpense += expense;

                    string direction = isIncome ? "→" : "←";
                    string account = isIncome ? transaction.ToAccount ?? "" : transaction.FromAccount ?? "";
                    
                    transactionData.Add(new[]
                    {
                        transaction.Date.ToString("dd/MM/yyyy"),
                        $"{direction} {account}",
                        transaction.Description ?? "",
                        income.ToString("N2"),
                        expense.ToString("N2"),
                        runningBalance.ToString("N2")
                    });
                }

                // Create professional report
                var reportTitle = $"كشف حساب الخزينة من {FromDate:dd/MM/yyyy} إلى {ToDate:dd/MM/yyyy}";
                var reportContent = ProfessionalReportPrinter.CreateTreasuryStatementReport(
                    reportTitle, FromDate, ToDate, openingBalance, totalIncome, totalExpense, 
                    runningBalance, transactionData.ToArray());

                // Show report with professional print option
                MessageBox.Show(reportContent, "كشف الخزينة", MessageBoxButton.OK, MessageBoxImage.Information);
                
                var printResult = MessageBox.Show("هل تريد طباعة كشف الخزينة بشكل احترافي؟", "طباعة التقرير", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (printResult == MessageBoxResult.Yes)
                {
                    ProfessionalReportPrinter.PrintProfessionalReport(reportTitle, reportContent, "TreasuryStatement");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GenerateTodayMovementReport()
        {
            try
            {
                var today = DateTime.Today;
                // Use TreasuryTransactions instead of Transactions
                var transactions = _context.TreasuryTransactions
                    .Where(t => t.Date.Date == today)
                    .OrderBy(t => t.Date)
                    .ToList();

                var report = new System.Text.StringBuilder();
                report.AppendLine($"حركة اليوم - {today:dd/MM/yyyy}");
                report.AppendLine(new string('=', 40));
                
                decimal totalIn = 0;
                decimal totalOut = 0;

                report.AppendLine("الوقت\t\tالوصف\t\t\tالمبلغ\t\tالاتجاه");
                report.AppendLine(new string('-', 50));

                foreach (var transaction in transactions)
                {
                    bool isIncome = transaction.ToAccount != null && 
                        (transaction.ToAccount.Contains("كاش") || transaction.ToAccount.Contains("حساب بنكي") || transaction.ToAccount.Contains("محفظة"));
                    
                    if (isIncome)
                        totalIn += transaction.Amount;
                    else
                        totalOut += transaction.Amount;

                    string direction = isIncome ? "وارد" : "صادر";
                    string account = isIncome ? transaction.ToAccount ?? "" : transaction.FromAccount ?? "";
                    
                    report.AppendLine($"{transaction.Date:HH:mm}\t{account,-15}\t{transaction.Amount,10:N2}\t{direction}");
                }

                report.AppendLine(new string('=', 40));
                report.AppendLine($"إجمالي الوارد: {totalIn:N2} ج.م");
                report.AppendLine($"إجمالي الصادر: {totalOut:N2} ج.م");
                report.AppendLine($"صافي اليوم: {(totalIn - totalOut):+N2;-N2;0} ج.م");

                // Show report with print option
                MessageBox.Show(report.ToString(), "حركة اليوم", MessageBoxButton.OK, MessageBoxImage.Information);
                
                var printResult = MessageBox.Show("هل تريد طباعة حركة اليوم؟", "طباعة التقرير", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (printResult == MessageBoxResult.Yes)
                {
                    PrintReport(report.ToString(), "حركة اليوم");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GenerateInventoryReport()
        {
            try
            {
                var allTreasuryTransactions = _context.TreasuryTransactions.ToList();
                
                // Calculate current balances correctly - same as LoadSummaryData
                decimal totalDeposits = allTreasuryTransactions
                    .Where(t => t.ToAccount != null && 
                        (t.ToAccount.Contains("كاش") || t.ToAccount.Contains("حساب بنكي") || t.ToAccount.Contains("محفظة")))
                    .Sum(t => t.Amount);
                
                decimal totalWithdrawals = allTreasuryTransactions
                    .Where(t => t.FromAccount != null && 
                        (t.FromAccount.Contains("كاش") || t.FromAccount.Contains("حساب بنكي") || t.FromAccount.Contains("محفظة")))
                    .Sum(t => t.Amount);
                
                decimal totalBalance = totalDeposits - totalWithdrawals;

                // Get today's transactions
                var today = DateTime.Today;
                var todayTransactions = allTreasuryTransactions.Where(t => t.Date.Date == today).ToList();
                
                var todayDeposits = todayTransactions.Where(t => t.ToAccount != null && 
                    (t.ToAccount.Contains("كاش") || t.ToAccount.Contains("حساب بنكي") || t.ToAccount.Contains("محفظة"))).Sum(t => t.Amount);
                
                var todayWithdrawals = todayTransactions.Where(t => t.FromAccount != null && 
                    (t.FromAccount.Contains("كاش") || t.FromAccount.Contains("حساب بنكي") || t.FromAccount.Contains("محفظة"))).Sum(t => t.Amount);

                // Prepare recent transactions data
                var recentTransactionsData = new List<string[]>();
                var recentTransactions = allTreasuryTransactions
                    .OrderByDescending(t => t.Date)
                    .Take(5)
                    .ToList();
                
                foreach (var transaction in recentTransactions)
                {
                    string direction = transaction.ToAccount != null && 
                        (transaction.ToAccount.Contains("كاش") || transaction.ToAccount.Contains("حساب بنكي") || transaction.ToAccount.Contains("محفظة")) 
                        ? "→" : "←";
                    
                    string account = direction == "→" ? transaction.ToAccount ?? "" : transaction.FromAccount ?? "";
                    
                    recentTransactionsData.Add(new[]
                    {
                        transaction.Date.ToString("dd/MM/yyyy"),
                        direction,
                        account,
                        transaction.Amount.ToString("N2"),
                        transaction.Description ?? ""
                    });
                }

                // Create professional report
                var reportTitle = "تقرير جرد الخزينة";
                var reportContent = ProfessionalReportPrinter.CreateInventoryReport(
                    totalBalance, todayDeposits, todayWithdrawals, recentTransactionsData.ToArray());

                // Show report with professional print option
                MessageBox.Show(reportContent, "تقرير جرد الخزينة", MessageBoxButton.OK, MessageBoxImage.Information);
                
                var printResult = MessageBox.Show("هل تريد طباعة تقرير الجرد بشكل احترافي؟", "طباعة التقرير", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (printResult == MessageBoxResult.Yes)
                {
                    ProfessionalReportPrinter.PrintProfessionalReport(reportTitle, reportContent, "InventoryReport");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء تقرير الجرد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PrintReport(string reportContent, string title)
        {
            try
            {
                var printDialog = new System.Windows.Controls.PrintDialog();
                if (printDialog.ShowDialog() == true)
                {
                    var flowDocument = new System.Windows.Documents.FlowDocument();
                    flowDocument.PagePadding = new System.Windows.Thickness(50);
                    
                    var paragraph = new System.Windows.Documents.Paragraph();
                    paragraph.FontFamily = new System.Windows.Media.FontFamily("Courier New");
                    paragraph.FontSize = 12;
                    paragraph.Inlines.Add(new System.Windows.Documents.Run(reportContent));
                    
                    flowDocument.Blocks.Add(paragraph);
                    
                    var paginator = ((System.Windows.Documents.IDocumentPaginatorSource)flowDocument).DocumentPaginator;
                    printDialog.PrintDocument(paginator, title);
                    
                    MessageBox.Show("تم طباعة التقرير بنجاح!", "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الطباعة: {ex.Message}", "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GenerateMajorExpensesReport()
        {
            try
            {
                var expenses = _context.Transactions
                    .Where(t => t.Type == TransactionType.Expense && 
                               t.Date.Date >= FromDate.Date && t.Date.Date <= ToDate.Date)
                    .OrderByDescending(t => t.Amount)
                    .Take(10)
                    .ToList();

                var report = new System.Text.StringBuilder();
                report.AppendLine($"أهم المصروفات - من {FromDate:dd/MM/yyyy} إلى {ToDate:dd/MM/yyyy}");
                report.AppendLine(new string('=', 50));
                
                var total = expenses.Sum(t => t.Amount);
                
                foreach (var expense in expenses)
                {
                    var percentage = (expense.Amount / total) * 100;
                    report.AppendLine($"{expense.Item,-30}\t{expense.Amount,10:N0}\t{percentage,5:F1}%");
                }

                report.AppendLine(new string('-', 50));
                report.AppendLine($"الإجمالي:\t\t{total,10:N0}");

                MessageBox.Show(report.ToString(), "أهم المصروفات", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GenerateIncomeReport()
        {
            try
            {
                // Use the same logic as LoadSummaryData - based on TransactionType
                var incomeTransactions = _context.TreasuryTransactions
                    .Where(t => t.Date.Date >= FromDate.Date && t.Date.Date <= ToDate.Date &&
                               (t.Type == TransactionType.Income || 
                                t.Type == TransactionType.Deposit ||
                                t.Type == TransactionType.CustomerPayment))
                    .ToList();

                var income = incomeTransactions
                    .GroupBy(t => t.Description ?? "غير محدد")
                    .Select(g => new { Item = g.Key, Amount = g.Sum(t => t.Amount), Count = g.Count() })
                    .OrderByDescending(g => g.Amount)
                    .ToList();

                var total = income.Sum(g => g.Amount);
                
                // Prepare data for professional report
                var headers = new[] { "الوصف", "المبلغ", "العدد", "النسبة %" };
                var data = new List<string[]>();
                
                foreach (var item in income)
                {
                    var percentage = total > 0 ? (item.Amount / total) * 100 : 0;
                    data.Add(new[]
                    {
                        item.Item,
                        item.Amount.ToString("N2"),
                        item.Count.ToString(),
                        percentage.ToString("F1")
                    });
                }

                // Create professional report
                var reportTitle = $"تقرير الدخل - من {FromDate:dd/MM/yyyy} إلى {ToDate:dd/MM/yyyy}";
                var summary = $"إجمالي الدخل: {total:N2} ج.م\n" +
                             $"عدد بنود الدخل: {income.Count}\n" +
                             $"متوسط الدخل: {(income.Count > 0 ? total / income.Count : 0):N2} ج.م";

                var reportContent = ProfessionalReportPrinter.FormatProfessionalReport(reportTitle, headers, data.ToArray(), summary);

                // Show report with print option
                MessageBox.Show(reportContent, "تقرير الدخل", MessageBoxButton.OK, MessageBoxImage.Information);
                
                var printResult = MessageBox.Show("هل تريد طباعة تقرير الدخل بشكل احترافي؟", "طباعة التقرير", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (printResult == MessageBoxResult.Yes)
                {
                    ProfessionalReportPrinter.PrintProfessionalReport(reportTitle, reportContent);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GenerateExpenseReport()
        {
            try
            {
                // Use TreasuryTransactions instead of Transactions
                var expenseTransactions = _context.TreasuryTransactions
                    .Where(t => t.Date.Date >= FromDate.Date && t.Date.Date <= ToDate.Date &&
                               t.FromAccount != null && 
                               (t.FromAccount.Contains("كاش") || t.FromAccount.Contains("حساب بنكي") || t.FromAccount.Contains("محفظة")))
                    .ToList();

                var expenses = expenseTransactions
                    .GroupBy(t => t.Description ?? "غير محدد")
                    .Select(g => new { Item = g.Key, Amount = g.Sum(t => t.Amount), Count = g.Count() })
                    .OrderByDescending(g => g.Amount)
                    .ToList();

                var report = new System.Text.StringBuilder();
                report.AppendLine($"تقرير المصروفات - من {FromDate:dd/MM/yyyy} إلى {ToDate:dd/MM/yyyy}");
                report.AppendLine(new string('=', 50));
                
                var total = expenses.Sum(g => g.Amount);
                
                report.AppendLine("الوصف\t\t\t\tالمبلغ\t\tالعدد\tالنسبة");
                report.AppendLine(new string('-', 50));
                
                foreach (var item in expenses)
                {
                    var percentage = total > 0 ? (item.Amount / total) * 100 : 0;
                    report.AppendLine($"{item.Item,-25}\t{item.Amount,10:N2}\t{item.Count,3}\t{percentage,5:F1}%");
                }

                report.AppendLine(new string('-', 50));
                report.AppendLine($"الإجمالي:\t\t\t{total,10:N2}");

                // Show report with print option
                MessageBox.Show(report.ToString(), "تقرير المصروفات", MessageBoxButton.OK, MessageBoxImage.Information);
                
                var printResult = MessageBox.Show("هل تريد طباعة تقرير المصروفات؟", "طباعة التقرير", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (printResult == MessageBoxResult.Yes)
                {
                    PrintReport(report.ToString(), "تقرير المصروفات");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void GeneratePerformanceAnalysis()
        {
            try
            {
                var transactions = _context.Transactions
                    .Where(t => t.Date.Date >= FromDate.Date && t.Date.Date <= ToDate.Date)
                    .ToList();

                var report = new System.Text.StringBuilder();
                report.AppendLine($"تحليل الأداء - من {FromDate:dd/MM/yyyy} إلى {ToDate:dd/MM/yyyy}");
                report.AppendLine(new string('=', 60));
                
                var totalIncome = transactions.Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount);
                var totalExpense = transactions.Where(t => t.Type == TransactionType.Expense).Sum(t => t.Amount);
                var net = totalIncome - totalExpense;
                var incomeCount = transactions.Count(t => t.Type == TransactionType.Income);
                var expenseCount = transactions.Count(t => t.Type == TransactionType.Expense);
                
                report.AppendLine($"إجمالي الوارد: {totalIncome:N0} ج.م ({incomeCount} حركة)");
                report.AppendLine($"إجمالي الصادر: {totalExpense:N0} ج.م ({expenseCount} حركة)");
                report.AppendLine($"صافي الفترة: {net:+N0;-N0;0} ج.م");
                report.AppendLine();
                
                if (totalIncome > 0)
                {
                    var expenseRatio = (totalExpense / totalIncome) * 100;
                    report.AppendLine($"نسبة المصروفات للإيرادات: {expenseRatio:F1}%");
                    
                    if (expenseRatio <= 70)
                        report.AppendLine("📊 الأداء المالي: ممتاز");
                    else if (expenseRatio <= 85)
                        report.AppendLine("📊 الأداء المالي: جيد");
                    else
                        report.AppendLine("📊 الأداء المالي: يحتاج تحسين");
                }
                
                report.AppendLine();
                report.AppendLine("متوسطات:");
                if (incomeCount > 0)
                    report.AppendLine($"متوسط حركة الوارد: {totalIncome / incomeCount:N0} ج.م");
                if (expenseCount > 0)
                    report.AppendLine($"متوسط حركة الصادر: {totalExpense / expenseCount:N0} ج.م");

                MessageBox.Show(report.ToString(), "تحليل الأداء", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        protected override void OnClosed(EventArgs e)
        {
            _context?.Dispose();
            base.OnClosed(e);
        }
    }

    // Supporting classes
    public class TreasuryReportTransaction
    {
        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal Income { get; set; }
        public decimal Expense { get; set; }
        public decimal Balance { get; set; }
    }

    public class BalanceHistoryItem
    {
        public string Date { get; set; } = string.Empty;
        public decimal Balance { get; set; }
    }

    // Value Converter for NetToday color
    public class NetTodayColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (value is decimal netValue)
            {
                if (netValue > 0) return new SolidColorBrush(Colors.Green);
                if (netValue < 0) return new SolidColorBrush(Colors.Red);
                return new SolidColorBrush(Colors.Gray);
            }
            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
