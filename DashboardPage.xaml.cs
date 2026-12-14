using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    public partial class DashboardPage : Window, INotifyPropertyChanged
    {
        private readonly AppDbContext _context;
        private DateTime _fromDate;
        private DateTime _toDate;
        private bool _exportOrPrintInProgress;

        public DateTime FromDate
        {
            get => _fromDate;
            set { _fromDate = value; OnPropertyChanged(); }
        }

        public DateTime ToDate
        {
            get => _toDate;
            // نهاية اليوم حتى لا تُستبعد معاملات اليوم الحالي المسجلة بوقت
            set { _toDate = value.Date.AddDays(1).AddTicks(-1); OnPropertyChanged(); }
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
                ApplySnapshot(CaptureSnapshot(FromDate, ToDate));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل بيانات لوحة التحكم: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// لقطة واحدة من قاعدة البيانات لحظة الطلب: معاملات الفترة تُقرأ
        /// مرة واحدة وتُحسب منها المؤشرات والشهري والفئات وأعلى العملاء
        /// وأحدث المعاملات، وتُستكمل بمجاميع الفترة السابقة والمتأخرات
        /// ورصيد الخزينة ومصروفات آخر شهر. نفس اللقطة تُعرض على الشاشة
        /// وتُبنى منها وثيقة التصدير/الطباعة، فلا يخرج رقم من نص الشاشة
        /// ولا تختلف الصيغ عن بعضها ولا عما يراه المستخدم بعد الضغط.
        /// </summary>
        private DashboardSnapshot CaptureSnapshot(DateTime from, DateTime to)
        {
            var fromDate = from.Date;
            var toDate = to.Date;
            var toExclusive = toDate.AddDays(1);
            var previousFrom = fromDate.AddMonths(-6);
            var previousToExclusive = toDate.AddMonths(-6).AddDays(1);

            var periodTransactions = _context.Transactions
                .AsNoTracking()
                .Where(t => t.Date >= fromDate && t.Date < toExclusive)
                .ToList();

            // NOTE: purchase invoices are NOT added here. Every office
            // invoice already has a CostOfPurchase transaction (linked
            // via PurchaseInvoiceId), so adding both counted purchases
            // twice. Client-direct invoices (Payer != Office) have no
            // CostOfPurchase/SupplierPayment at all — they are neither
            // office cost nor supplier debt and never enter income,
            // expense, categories, or alerts here. The supervision-fee
            // mirror (SupervisionFeeAccrual) is likewise outside
            // income/expense: office income is collected fees only.
            // التعريف الموحّد من FinancialSummaryService (بند 6):
            // دخل واحد، ومصروفات الأساس التشغيلي Operating.
            var previousIncome = _context.Transactions
                .AsNoTracking()
                .Where(t => t.Date >= previousFrom && t.Date < previousToExclusive)
                .Where(t => FinancialSummaryService.IncomeTypes.Contains(t.Type))
                .Sum(t => t.Amount);

            var previousExpense = _context.Transactions
                .AsNoTracking()
                .Where(t => t.Date >= previousFrom && t.Date < previousToExclusive)
                .Where(t => FinancialSummaryService.OperatingExpenseTypes.Contains(t.Type))
                .Sum(t => t.Amount);

            var clientNames = _context.Clients
                .AsNoTracking()
                .Select(c => new { c.ID, c.OwnerName })
                .ToList()
                .ToDictionary(c => c.ID, c => c.OwnerName ?? "غير معروف");

            // التنبيهات ليست مقيدة بفترة التقرير (كما في الشاشة):
            // متأخرات كل الفترات، رصيد الخزينة الحالي، مصروفات آخر شهر.
            // متأخرات: وارد غير مدفوع فقط — تعريف ضيق للتنبيه، ليس الدخل العام
            var unpaidIncome = _context.Transactions
                .AsNoTracking()
                .Where(t => t.Type == TransactionType.Income && t.PaymentStatus == "Unpaid")
                .ToList();

            // رصيد الخزينة بالتعريف الرسمي (كاش+بنك+محفظة+عهد) —
            // مرآة أتعاب الإشراف ليست حركة خزينة فتُستبعد ولو وُجدت
            // خطأً في جدول حركات الخزينة (أثرها صفر).
            var treasuryBalance = TreasuryBalanceService.GetOfficialBalance(
                _context.TreasuryTransactions.AsNoTracking()
                    .Where(t => !FinancialSummaryService.NonCashMirrorTypes.Contains(t.Type))
                    .ToList());

            var lastMonthExpenses = _context.Transactions
                .AsNoTracking()
                .Where(t => t.Date >= DateTime.Today.AddMonths(-1))
                .Where(t => FinancialSummaryService.OperatingExpenseTypes.Contains(t.Type))
                .Sum(t => t.Amount);

            return DashboardReportBuilder.Compute(
                fromDate, toDate, periodTransactions,
                previousIncome, previousExpense, clientNames,
                unpaidIncome, treasuryBalance, lastMonthExpenses);
        }

        /// <summary>عرض اللقطة على الشاشة كما هي — نفس الأرقام المُصدَّرة.</summary>
        private void ApplySnapshot(DashboardSnapshot snapshot)
        {
            FromDate = snapshot.FromDate;
            ToDate = snapshot.ToDate;

            TotalIncomeText.Text = $"{snapshot.TotalIncome:N0} ج.م";
            TotalExpenseText.Text = $"{snapshot.TotalExpense:N0} ج.م";
            NetProfitText.Text = $"{snapshot.NetProfit:N0} ج.م";
            TotalTransactionsText.Text = snapshot.TotalTransactions.ToString();

            IncomeChangeText.Text = $"{snapshot.IncomeChangeFraction * 100:+0.0;-0.0;0.0}%";
            ExpenseChangeText.Text = $"{snapshot.ExpenseChangeFraction * 100:+0.0;-0.0;0.0}%";
            ProfitChangeText.Text = $"{snapshot.ProfitChangeFraction * 100:+0.0;-0.0;0.0}%";

            // Color coding based on change
            IncomeChangeText.Foreground = snapshot.IncomeChangeFraction >= 0 ?
                new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(39, 174, 96)) :
                new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(192, 57, 43));

            ExpenseChangeText.Foreground = snapshot.ExpenseChangeFraction <= 0 ?
                new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(39, 174, 96)) :
                new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(192, 57, 43));

            ProfitChangeText.Foreground = snapshot.ProfitChangeFraction >= 0 ?
                new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(5, 150, 105)) :
                new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(192, 57, 43));

            MonthlyDataGrid.ItemsSource = snapshot.Monthly;
            CategoryDataGrid.ItemsSource = snapshot.Categories;
            TopClientsDataGrid.ItemsSource = snapshot.TopClients;
            RecentTransactionsDataGrid.ItemsSource = snapshot.RecentTransactions;

            Alerts.Clear();
            foreach (var alert in snapshot.Alerts)
                Alerts.Add(alert);
            AlertsItemsControl.ItemsSource = Alerts;
        }

        /// <summary>
        /// مستند التقرير من لقطة لحظة الضغط بالفترة المختارة في المنتقيات؛
        /// الشاشة تُحدَّث من اللقطة ذاتها حتى يتطابق المعروض والمُصدَّر.
        /// </summary>
        private ReportDocument BuildSnapshotDocument()
        {
            var from = FromDateDatePicker.SelectedDate ?? FromDate;
            var to = ToDateDatePicker.SelectedDate ?? ToDate;
            if (from.Date > to.Date)
                throw new InvalidOperationException(
                    "تاريخ البداية بعد تاريخ النهاية — صحّح الفترة ثم حاول مجددًا.");

            var snapshot = CaptureSnapshot(from, to);
            ApplySnapshot(snapshot);

            return DashboardReportBuilder.Build(
                snapshot,
                officeName: CompanyInfoService.CompanyName,
                logoPath: CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                issuedAt: DateTime.Now);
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

        /// <summary>
        /// الطباعة من نفس مستند التقرير: يُولَّد PDF عبر نواة التصدير
        /// الموحدة ويُرسل للطابعة الافتراضية عبر التطبيق المقترن بملفات
        /// PDF في النظام — لا مسار طباعة نصي منفصل.
        /// </summary>
        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            string? tempPath = null;
            try
            {
                var document = BuildSnapshotDocument();
                tempPath = Path.Combine(Path.GetTempPath(),
                    $"TRIPLEA_Dashboard_{Guid.NewGuid():N}.pdf");

                var result = await new ExportService()
                    .GenerateAsync(document, ExportFormat.Pdf, tempPath,
                        auditContext: ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print));
                if (!result.Success || result.FilePath == null)
                {
                    MessageBox.Show(result.ErrorMessage ?? "تعذّر إنشاء ملف الطباعة.",
                        "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                tempPath = result.FilePath;
                // الإرسال قد ينتظر التطبيق المقترن — لا نعلّق واجهة المستخدم
                await Task.Run(() => ShellPrintService.PrintFile(tempPath, copies: 1,
                        auditContext: ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print)));

                var cleanupNote = TryDeleteTempFile(tempPath)
                    ? string.Empty
                    : $"\nلم يُحذف الملف المؤقت لأن التطبيق المقترن قد يكون ما زال يستخدمه؛ مكانه:\n{tempPath}\nويمكن حذفه بعد انتهاء الطباعة.";
                MessageBox.Show(
                    "تم إرسال لوحة التحكم إلى الطابعة الافتراضية عبر التطبيق المقترن بملفات PDF في النظام." + cleanupNote,
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                var note = tempPath != null && File.Exists(tempPath)
                    ? $"\nالملف المؤقت موجود في:\n{tempPath}"
                    : string.Empty;
                MessageBox.Show($"حدث خطأ أثناء الطباعة: {ex.Message}{note}",
                    "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                var document = BuildSnapshotDocument();
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ في التصدير",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private static bool TryDeleteTempFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            }
            catch
            {
                return false;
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

        /// <summary>قيمة التنبيه المكتوبة النوع للتصدير (لا تُقرأ من نص الرسالة).</summary>
        public decimal? Amount { get; set; }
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

    public class RecentTransactionData
    {
        public DateTime Date { get; set; }
        public string Type { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Description { get; set; } = string.Empty;
    }

    /// <summary>
    /// لقطة لوحة التحكم المحسوبة من البيانات: المؤشرات وفترة المقارنة
    /// والجداول الخمسة كما تظهر في الشاشة، بقيم مكتوبة النوع.
    /// </summary>
    public sealed class DashboardSnapshot
    {
        public DateTime FromDate { get; init; }
        public DateTime ToDate { get; init; }
        public DateTime PreviousFromDate => FromDate.AddMonths(-6);
        public DateTime PreviousToDate => ToDate.AddMonths(-6);

        public decimal TotalIncome { get; init; }
        public decimal TotalExpense { get; init; }
        public decimal NetProfit => TotalIncome - TotalExpense;
        public int TotalTransactions { get; init; }

        /// <summary>مرآة أتعاب إشراف مستحقة في الفترة — توثيقية خارج
        /// الدخل والمصروفات والخزينة (الدخل هو المحصّل فقط).</summary>
        public decimal SupervisionFeeMirrorTotal { get; init; }
        public int SupervisionFeeMirrorCount { get; init; }

        public decimal PreviousIncome { get; init; }
        public decimal PreviousExpense { get; init; }
        public decimal PreviousNetProfit => PreviousIncome - PreviousExpense;

        /// <summary>نسب التغير ككسور (0.5 = ‎+50%‎)؛ صفر عند غياب أساس موجب للمقارنة.</summary>
        public decimal IncomeChangeFraction =>
            PreviousIncome > 0 ? (TotalIncome - PreviousIncome) / PreviousIncome : 0m;
        public decimal ExpenseChangeFraction =>
            PreviousExpense > 0 ? (TotalExpense - PreviousExpense) / PreviousExpense : 0m;
        public decimal ProfitChangeFraction =>
            PreviousNetProfit > 0 ? (NetProfit - PreviousNetProfit) / PreviousNetProfit : 0m;

        public List<MonthlyChartData> Monthly { get; init; } = new();
        public List<CategoryChartData> Categories { get; init; } = new();
        public List<TopClientData> TopClients { get; init; } = new();
        public List<RecentTransactionData> RecentTransactions { get; init; } = new();
        public List<AlertData> Alerts { get; init; } = new();
    }

    /// <summary>
    /// حساب لقطة لوحة التحكم وبناء مستندها الموحد — منطق خالص بلا واجهة
    /// ولا قاعدة بيانات حتى يُختبر ببيانات اصطناعية. نفس المستند يغذي
    /// Excel/HTML/PDF/CSV والطباعة، وكل جدول في الشاشة قسم مستقل بلا
    /// دمج، والمؤشرات كلها حاضرة بقيم مكتوبة النوع.
    /// </summary>
    public static class DashboardReportBuilder
    {
        public const string ReportTitle = "لوحة التحكم والإحصائيات";
        public const int TopClientsLimit = 5;
        public const int RecentTransactionsLimit = 10;
        public const decimal HighMonthlyExpensesThreshold = 100000m;

        // التعريف الموحّد من FinancialSummaryService (بند 6).
        private static bool IsIncome(TransactionType type) =>
            FinancialSummaryService.IsIncomeType(type);

        private static bool IsExpense(TransactionType type) =>
            FinancialSummaryService.IsExpenseType(type, FinancialBasis.Operating);

        /// <summary>
        /// حساب اللقطة من معاملات الفترة كما قُرئت لحظة الضغط، بنفس
        /// تعريفات الشاشة: الدخل (وارد/إيداع/دفعة عميل — أتعاب محصّلة
        /// فقط)، المصروفات (مصروف/سحب/دفع مورد/مصروف مكتب/تكلفة
        /// مشتريات/عهدة)، المقارنة بالفترة المقابلة قبل 6 أشهر، أعلى
        /// 5 عملاء (وارد+دفعات عميل فقط)، أحدث 10 معاملات. مرآة
        /// أتعاب الإشراف خارج الدخل والمصروفات والفئات والتنبيهات،
        /// وتُجمع توثيقيًا في سطر مستقل.
        /// </summary>
        public static DashboardSnapshot Compute(
            DateTime fromDate,
            DateTime toDate,
            IReadOnlyList<Transaction> periodTransactions,
            decimal previousIncome,
            decimal previousExpense,
            IReadOnlyDictionary<int, string> clientNames,
            IReadOnlyList<Transaction> unpaidIncomeTransactions,
            decimal treasuryBalance,
            decimal lastMonthExpenses)
        {
            var totals = FinancialSummaryService.Summarize(
                periodTransactions, FinancialBasis.Operating, t => t.Type, t => t.Amount);
            var totalIncome = totals.Income;
            var totalExpense = totals.Expense;

            var monthly = periodTransactions
                .GroupBy(t => new { t.Date.Year, t.Date.Month })
                .Select(g =>
                {
                    var monthTotals = FinancialSummaryService.Summarize(
                        g, FinancialBasis.Operating, t => t.Type, t => t.Amount);
                    var income = monthTotals.Income;
                    var expense = monthTotals.Expense;
                    return new MonthlyChartData
                    {
                        Year = g.Key.Year,
                        Month = g.Key.Month,
                        MonthLabel = $"{g.Key.Year}/{g.Key.Month}",
                        Income = income,
                        Expense = expense,
                        NetProfit = income - expense
                    };
                })
                .OrderBy(x => x.Year).ThenBy(x => x.Month)
                .ToList();

            // تفصيل فئات يجزّئ مصروفات الأساس التشغيلي Operating كاملة بلا نقص ولا زيادة
            decimal CategorySum(Func<Transaction, bool> predicate) =>
                periodTransactions.Where(predicate).Sum(t => t.Amount);

            var officeExpenses = CategorySum(t => t.Type == TransactionType.OfficeExpense);
            var purchaseCosts = CategorySum(t => t.Type == TransactionType.CostOfPurchase);
            var supplierPayments = CategorySum(t => t.Type == TransactionType.PaySupplier);
            var otherExpenses = CategorySum(t =>
                t.Type == TransactionType.Expense ||
                t.Type == TransactionType.Withdrawal ||
                t.Type == TransactionType.PettyCash);
            var categoriesTotal = officeExpenses + purchaseCosts + supplierPayments + otherExpenses;

            CategoryChartData Category(string name, decimal amount) => new()
            {
                Category = name,
                Amount = amount,
                Percentage = categoriesTotal > 0 ? amount / categoriesTotal : 0m
            };

            var categories = new List<CategoryChartData>
            {
                Category("مصروفات المكتب", officeExpenses),
                Category("المشتريات", purchaseCosts),
                Category("مدفوعات الموردين", supplierPayments),
                Category("أخرى", otherExpenses)
            };

            var topClients = periodTransactions
                // إيراد عميل فقط (بلا إيداع) — تعريف ضيق مسمّى في الخدمة الموحدة
                .Where(t => FinancialSummaryService.IsClientRevenueType(t.Type))
                .GroupBy(t => t.ClientId)
                .Select(g => new { ClientId = g.Key, TotalAmount = g.Sum(t => t.Amount) })
                .OrderByDescending(g => g.TotalAmount)
                .Take(TopClientsLimit)
                .Where(g => g.ClientId.HasValue && clientNames.ContainsKey(g.ClientId.Value))
                .Select(g => new TopClientData
                {
                    ClientName = clientNames[g.ClientId!.Value],
                    Amount = g.TotalAmount
                })
                .ToList();

            var recent = periodTransactions
                .OrderByDescending(t => t.Date)
                .Take(RecentTransactionsLimit)
                .Select(t => new RecentTransactionData
                {
                    Date = t.Date,
                    Type = GetTransactionTypeName(t.Type),
                    Amount = t.Amount,
                    Description = t.Item ?? t.Notes ?? "بدون وصف"
                })
                .ToList();

            var alerts = new List<AlertData>();

            foreach (var overdue in unpaidIncomeTransactions
                         .GroupBy(t => t.ClientId)
                         .Select(g => new { ClientId = g.Key, OverdueAmount = g.Sum(t => t.Amount) })
                         .Where(g => g.OverdueAmount > 0))
            {
                if (overdue.ClientId.HasValue &&
                    clientNames.TryGetValue(overdue.ClientId.Value, out var clientName))
                {
                    alerts.Add(new AlertData
                    {
                        Message = $"العميل {clientName} لديه مدفوعات متأخرة بقيمة {overdue.OverdueAmount:N0} ج.م",
                        Amount = overdue.OverdueAmount
                    });
                }
            }

            if (treasuryBalance < 0)
            {
                alerts.Add(new AlertData
                {
                    Message = $"رصيد الخزينة بالسالب: {treasuryBalance:N0} ج.م",
                    Amount = treasuryBalance
                });
            }

            if (lastMonthExpenses > HighMonthlyExpensesThreshold)
            {
                alerts.Add(new AlertData
                {
                    Message = $"المصروفات الشهرية مرتفعة: {lastMonthExpenses:N0} ج.م",
                    Amount = lastMonthExpenses
                });
            }

            var feeMirror = periodTransactions
                .Where(t => FinancialSummaryService.IsSupervisionFeeMirrorType(t.Type))
                .ToList();

            return new DashboardSnapshot
            {
                FromDate = fromDate.Date,
                ToDate = toDate.Date,
                TotalIncome = totalIncome,
                TotalExpense = totalExpense,
                TotalTransactions = periodTransactions.Count,
                SupervisionFeeMirrorTotal = feeMirror.Sum(t => t.Amount),
                SupervisionFeeMirrorCount = feeMirror.Count,
                PreviousIncome = previousIncome,
                PreviousExpense = previousExpense,
                Monthly = monthly,
                Categories = categories,
                TopClients = topClients,
                RecentTransactions = recent,
                Alerts = alerts
            };
        }

        public static string GetTransactionTypeName(TransactionType type) => type switch
        {
            TransactionType.Income => "وارد",
            TransactionType.Expense => "مصروف",
            TransactionType.CostOfPurchase => "تكلفة مشتريات",
            TransactionType.CustomerPayment => "دفعة عميل",
            TransactionType.PaySupplier => "دفع مورد",
            TransactionType.OfficeExpense => "مصروف مكتب",
            TransactionType.Deposit => "إيداع",
            TransactionType.Withdrawal => "سحب",
            TransactionType.PettyCash => "عهدة",
            TransactionType.SupervisionFeeAccrual =>
                "أتعاب إشراف مستحقة (مرآة — خارج الدخل والمصروفات)",
            _ => "أخرى"
        };

        /// <summary>
        /// بناء مستند التقرير من اللقطة: مؤشرات مكتوبة النوع، ثم جدول
        /// مستقل لكل قسم في الشاشة (شهري/فئات/أعلى عملاء/أحدث معاملات/
        /// تنبيهات) — لا دمج جداول ولا إسقاط مؤشر. الإجماليات بصيغ SUM
        /// حية في Excel (خلايا فارغة في أعمدة قابلة للجمع) وبقيم محسوبة
        /// من صفوف البيانات نفسها في باقي الصيغ.
        /// </summary>
        public static ReportDocument Build(
            DashboardSnapshot snapshot,
            string? officeName,
            string? logoPath,
            DateTime issuedAt)
        {
            var periodText =
                $"من {snapshot.FromDate:yyyy-MM-dd} إلى {snapshot.ToDate:yyyy-MM-dd}";

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    // نوع التقرير + الفترة يدخلان اسم الملف عبر ExportService
                    ReportType = "لوحة_التحكم",
                    Title = ReportTitle,
                    PeriodText = periodText,
                    AppliedFilters = new List<string>
                    {
                        $"الفترة: من {snapshot.FromDate:yyyy/MM/dd} إلى {snapshot.ToDate:yyyy/MM/dd}",
                        $"المقارنة: الفترة المقابلة قبل 6 أشهر (من {snapshot.PreviousFromDate:yyyy/MM/dd} إلى {snapshot.PreviousToDate:yyyy/MM/dd}) — نسب التغير محسوبة منها",
                        $"أعلى العملاء: أعلى {TopClientsLimit} بوارد ودفعات العملاء في الفترة",
                        $"أحدث المعاملات: أحدث {RecentTransactionsLimit} معاملات في الفترة",
                        "التنبيهات: متأخرات العملاء لكل الفترات، ورصيد الخزينة الحالي، ومصروفات آخر شهر — ليست مقيدة بفترة التقرير",
                        "مرآة أتعاب الإشراف (SupervisionFeeAccrual) ليست دخلًا ولا مصروف مكتب ولا حركة خزينة — الدخل هو الأتعاب المحصّلة فقط، وفواتير دفعها العميل مباشرة ليست تكلفة مكتب ولا مديونية مورد"
                    },
                    IssuedAt = issuedAt
                }
            };

            document.Sections.Add(new SummarySection
            {
                Title = "المؤشرات الرئيسية",
                SheetName = "المؤشرات",
                Metrics = new List<SummaryMetric>
                {
                    new("إجمالي الدخل", ReportValue.FromMoney(snapshot.TotalIncome), SummaryEmphasis.Income),
                    new("تغير الدخل عن الفترة السابقة", ReportValue.FromPercent(snapshot.IncomeChangeFraction)),
                    new("إجمالي المصروفات", ReportValue.FromMoney(snapshot.TotalExpense), SummaryEmphasis.Expense),
                    new("تغير المصروفات عن الفترة السابقة", ReportValue.FromPercent(snapshot.ExpenseChangeFraction)),
                    new("صافي الربح", ReportValue.FromMoney(snapshot.NetProfit), SummaryEmphasis.Total),
                    new("تغير صافي الربح عن الفترة السابقة", ReportValue.FromPercent(snapshot.ProfitChangeFraction)),
                    new("إجمالي المعاملات", ReportValue.FromNumber(snapshot.TotalTransactions)),
                    new($"أتعاب إشراف مستحقة — مرآة توثيقية خارج الدخل والمصروفات والخزينة ({snapshot.SupervisionFeeMirrorCount} قيد)",
                        ReportValue.FromMoney(snapshot.SupervisionFeeMirrorTotal)),
                    new("دخل الفترة السابقة", ReportValue.FromMoney(snapshot.PreviousIncome)),
                    new("مصروفات الفترة السابقة", ReportValue.FromMoney(snapshot.PreviousExpense)),
                    new("صافي ربح الفترة السابقة", ReportValue.FromMoney(snapshot.PreviousNetProfit))
                }
            });

            var monthly = new TableSection
            {
                Title = "التحليل المالي الشهري",
                SheetName = "التحليل الشهري",
                EmptyText = "لا توجد معاملات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("month", "الشهر", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("income", "الدخل", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("expense", "المصروفات", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("netProfit", "صافي الربح", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var month in snapshot.Monthly)
            {
                monthly.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(month.MonthLabel),
                    ReportValue.FromMoney(month.Income),
                    ReportValue.FromMoney(month.Expense),
                    ReportValue.FromMoney(month.Income - month.Expense)));
            }
            if (snapshot.Monthly.Count > 0)
            {
                monthly.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            }
            document.Sections.Add(monthly);

            var categoriesTotal = snapshot.Categories.Sum(c => c.Amount);
            var categories = new TableSection
            {
                Title = "توزيع المصروفات حسب الفئة",
                SheetName = "توزيع المصروفات",
                EmptyText = "لا توجد مصروفات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("category", "الفئة", ReportValueKind.Text, 24),
                    new("amount", "المبلغ", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true),
                    new("percentage", "النسبة", ReportValueKind.Percent, 14, ReportAlignment.Center)
                }
            };
            foreach (var category in snapshot.Categories)
            {
                categories.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(category.Category),
                    ReportValue.FromMoney(category.Amount),
                    ReportValue.FromPercent(
                        categoriesTotal > 0 ? category.Amount / categoriesTotal : 0m)));
            }
            if (snapshot.Categories.Count > 0)
            {
                categories.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty,
                    ReportValue.FromPercent(categoriesTotal > 0 ? 1m : 0m)));
            }
            document.Sections.Add(categories);

            var topClients = new TableSection
            {
                Title = "أعلى العملاء",
                SheetName = "أعلى العملاء",
                EmptyText = "لا يوجد وارد أو دفعات عملاء في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("client", "العميل", ReportValueKind.Text, 34),
                    new("amount", "المبلغ", ReportValueKind.Money, 18, ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var client in snapshot.TopClients)
            {
                topClients.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(client.ClientName),
                    ReportValue.FromMoney(client.Amount)));
            }
            if (snapshot.TopClients.Count > 0)
            {
                topClients.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("إجمالي أعلى العملاء المعروضين"),
                    ReportValue.Empty));
            }
            document.Sections.Add(topClients);

            var recent = new TableSection
            {
                Title = "أحدث المعاملات",
                SheetName = "أحدث المعاملات",
                EmptyText = "لا توجد معاملات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 14, ReportAlignment.Center),
                    new("type", "النوع", ReportValueKind.Text, 18, ReportAlignment.Center),
                    // بلا إجمالي: مجموع أحدث 10 فقط رقم مضلل بجانب مؤشرات الفترة
                    new("amount", "المبلغ", ReportValueKind.Money, 18, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 40)
                }
            };
            foreach (var transaction in snapshot.RecentTransactions)
            {
                recent.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(transaction.Date),
                    ReportValue.FromText(transaction.Type),
                    ReportValue.FromMoney(transaction.Amount),
                    ReportValue.FromText(transaction.Description)));
            }
            document.Sections.Add(recent);

            var alerts = new TableSection
            {
                Title = "التنبيهات والملاحظات",
                SheetName = "التنبيهات",
                EmptyText = "لا توجد تنبيهات حاليًا.",
                Columns = new List<ReportColumn>
                {
                    new("alert", "التنبيه", ReportValueKind.Text, 60),
                    // بلا إجمالي: قيم التنبيهات غير متجانسة (متأخرات/خزينة/مصروفات شهر)
                    new("amount", "القيمة", ReportValueKind.Money, 18, ReportAlignment.Center)
                }
            };
            foreach (var alert in snapshot.Alerts)
            {
                alerts.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(alert.Message),
                    alert.Amount.HasValue
                        ? ReportValue.FromMoney(alert.Amount.Value)
                        : ReportValue.Empty));
            }
            document.Sections.Add(alerts);

            document.Sections.Add(new TextSection
            {
                Title = "تعريفات",
                // نفس ورقة المؤشرات في Excel بدل ورقة ثانية بترويسة مكررة
                SheetName = "المؤشرات",
                Paragraphs = new List<string>
                {
                    "الدخل = وارد + إيداع + دفعة عميل (المحصّل فعلًا؛ مرآة أتعاب الإشراف المستحقة ليست دخلًا وتظهر سطرًا توثيقيًا خارج الدخل والمصروفات والخزينة)، " +
                    "والمصروفات = مصروف + سحب + دفع مورد + مصروف مكتب + تكلفة مشتريات + عهدة، " +
                    "وصافي الربح = الدخل − المصروفات، وإجمالي المعاملات عدد كل معاملات الفترة بكل أنواعها. " +
                    "نسبة التغير = (الحالي − السابق) ÷ السابق، وتظهر صفرًا إذا لم يكن أساس المقارنة موجبًا. " +
                    "إجمالي التحليل الشهري يطابق مؤشرَي الدخل والمصروفات، وإجمالي توزيع الفئات يطابق مؤشر المصروفات. " +
                    $"أعلى العملاء أعلى {TopClientsLimit} بوارد ودفعات العملاء فقط وإجماليه مجموع المعروضين فقط، " +
                    $"وأحدث المعاملات أحدث {RecentTransactionsLimit} بلا إجمالي. " +
                    "التنبيهات ليست مقيدة بفترة التقرير: متأخرات العملاء (وارد غير مدفوع) لكل الفترات، " +
                    "ورصيد الخزينة الحالي بالتعريف الرسمي (كاش+بنك+محفظة+عهد) عند سالبيته، " +
                    $"ومصروفات آخر شهر عند تجاوزها {HighMonthlyExpensesThreshold:N0} ج.م."
                }
            });

            return document;
        }
    }
}
