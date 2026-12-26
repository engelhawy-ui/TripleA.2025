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
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Views
{
    public partial class TreasuryHistoryContent : UserControl, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            // مستضافًا يطلب مسار مركز التقارير من Shell بدل
            // نافذة موازية؛ بلا مشترك يبقى الكلاسيكي
            if (RequestRoute("reports-center"))
                return;
            SimpleAccountingAppNew.Views.ReportNavigation.GoReportsCenter(Window.GetWindow(this)!);
        }

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (RequestRoute("home"))
                return;
            SimpleAccountingAppNew.Views.ReportNavigation.GoHome(Window.GetWindow(this)!);
        }

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        private readonly AppDbContext _dbContext;
        private bool _closed;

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
        private decimal _totalNonOperatingOutflow;
        private HashSet<int>? _personalExpenseIds;
        private HashSet<int>? _partnerTreasuryIds;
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

        /// <summary>صادر غير تشغيلي بالمعروض (شخصي + مسحوبات شركاء).</summary>
        public decimal TotalNonOperatingOutflow
        {
            get => _totalNonOperatingOutflow;
            set { _totalNonOperatingOutflow = value; OnPropertyChanged(); }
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

        // أسماء الأنواع واتجاهها من باني تقارير الخزينة المشترك،
        // حتى لا تختلف الشاشة عن المخرجات
        public static string TypeDisplayName(TransactionType type) =>
            TreasuryExportBuilder.TypeDisplayName(type);

        // وصف الفلاتر المطبقة فعلًا على المعروض الآن: يُلتقط عند
        // تطبيق الفلاتر، فلا يدّعي التصدير فلاتر عُدّلت في الشاشة
        // ولم تُطبق بعد
        private List<string> _appliedFilterDescriptions = new() { "الفترة: كل الفترات" };
        private string _appliedPeriodText = "كل الفترات";
        private string _appliedEntityName = "الخزينة";

        public TreasuryHistoryContent()
        {
            InitializeComponent();
            _dbContext = new AppDbContext();
            DataContext = this;

            // تهيئة قوائم الـ ComboBoxes
            LoadTransactionTypes();
            LoadTreasuryAccounts();

            AccountsShellHosting.OnHostWindowLoaded(this, () => IsHostedInShell, host =>
            {
                host.Closing += (_, e) => { if (!e.Cancel) _closed = true; };
                host.Closed += (_, _) => { _closed = true; _dbContext.Dispose(); };
            });

            ApplyPermissionGates();
            // تحميل البيانات ثم تطبيق الفلاتر — بالترتيب، لا بالتوازي
            // (كان الجدول يظهر فارغًا عند الفتح لأن الفلترة سبقت التحميل)
            _ = InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            // مهمة لا منتظر لها، والسياق يُتخلص منه عند الإغلاق:
            // خطؤها يُلاحظ هنا ونتيجتها بعد الإغلاق تُهمَل بدل
            // استثناء غير ملاحظ أو لمس واجهة مغلقة
            try
            {
                await LoadEmployeesAsync();
                if (_closed) return;
                await LoadAllTransactionsAsync();
                if (_closed) return;
                ApplyFilters();
            }
            catch (Exception ex)
            {
                App.LogException(ex, "TreasuryHistory.Initialize");
                if (!_closed)
                    Services.ArabicError.Show(Window.GetWindow(this),
                        "تحميل سجل الخزينة", ex);
            }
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
            // التحديث عند التفعيل يحفظ موظف الفلتر المختار
            // بدل إرجاعه إلى «الكل» صامتًا
            int? selectedEmployeeId = SelectedEmployee?.Id;
            Employees.Clear();
            Employees.Add(new Employee { Id = 0, Name = "الكل" });
            var employeesFromDb = await _dbContext.Employees.ToListAsync();
            foreach (var emp in employeesFromDb)
            {
                Employees.Add(emp);
            }
            SelectedEmployee =
                (selectedEmployeeId.HasValue
                    ? Employees.FirstOrDefault(
                        e => e.Id == selectedEmployeeId.Value)
                    : null)
                ?? Employees.FirstOrDefault(e => e.Id == 0)
                ?? Employees.FirstOrDefault();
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

            // تصفية حسب الحساب (من أو إلى) — «عهدة» تطابق كل
            // حسابات العهد («عهدة <اسم>») لا الاسم الحرفي وحده،
            // بنفس تعريف TreasuryBalanceService
            if (SelectedAccount != "الكل" && !string.IsNullOrWhiteSpace(SelectedAccount))
            {
                query = query.Where(t =>
                    TreasuryExportBuilder.AccountMatches(t.FromAccount, SelectedAccount) ||
                    TreasuryExportBuilder.AccountMatches(t.ToAccount, SelectedAccount));
            }

            // تصفية حسب الموظف
            if (SelectedEmployee != null && SelectedEmployee.Id != 0)
            {
                query = query.Where(t => t.EmployeeId == SelectedEmployee.Id);
            }

            // تصفية حسب الوصف — مطابقة البحث الشامل الموحدة
            // (تطبيع عربي على الطرفين)
            if (!string.IsNullOrWhiteSpace(DescriptionSearchText))
            {
                query = query.Where(t => GlobalSearchService.MatchesListQuery(
                    new[] { t.Description }, DescriptionSearchText));
            }

            // ترتيب الحركات مرة أخرى بالتاريخ قبل حساب الرصيد التراكمي
            var orderedTransactions = query.OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();

            CaptureAppliedFilters();

            // حساب الرصيد التراكمي والإجماليات
            CalculateBalancesAndSummaries(orderedTransactions);
        }

        private void CaptureAppliedFilters()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string DateText(DateTime d) => d.ToString("yyyy-MM-dd", inv);

            var period = (FromDate, ToDate) switch
            {
                ({ } f, { } t) => $"{DateText(f)} إلى {DateText(t)}",
                ({ } f, null) => $"من {DateText(f)}",
                (null, { } t) => $"حتى {DateText(t)}",
                _ => "كل الفترات"
            };
            _appliedPeriodText = period;

            var account = string.IsNullOrWhiteSpace(SelectedAccount)
                ? TreasuryExportBuilder.AllAccounts : SelectedAccount;
            _appliedEntityName = account == TreasuryExportBuilder.AllAccounts
                ? "الخزينة" : account;

            _appliedFilterDescriptions = new List<string>
            {
                $"الفترة: {period}",
                $"نوع العملية: {(string.IsNullOrWhiteSpace(SelectedTransactionType) ? TreasuryExportBuilder.AllAccounts : SelectedTransactionType)}",
                $"الحساب: {account}",
                SelectedEmployee != null && SelectedEmployee.Id != 0
                    ? $"الموظف: {SelectedEmployee.Name}"
                    : "الموظف: الكل",
                string.IsNullOrWhiteSpace(DescriptionSearchText)
                    ? "بحث بالوصف: بدون"
                    : $"بحث بالوصف: «{DescriptionSearchText.Trim()}»"
            };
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
            // تصنيف غير التشغيلي مرة واحدة: الشخصي ومسحوبات
            // الشركاء خارج مصروفات التشغيل هنا وفي التصدير.
            _personalExpenseIds ??= _dbContext.OfficeExpenses
                .AsNoTracking()
                .Where(e => e.ExpenseType == "شخصي")
                .Select(e => e.ID).ToHashSet();
            _partnerTreasuryIds ??= _dbContext.PartnerCurrentEntries
                .AsNoTracking()
                .Where(e => e.Kind == PartnerCurrentEntryKind.Withdrawal
                            && e.TreasuryTransactionId.HasValue)
                .Select(e => e.TreasuryTransactionId!.Value).ToHashSet();
            var totals = FinancialSummaryService.SummarizeTreasury(
                transactions, _personalExpenseIds, _partnerTreasuryIds);
            TotalDeposits = totals.Operating.Income;
            TotalWithdrawals = totals.Operating.Expense;
            TotalNonOperatingOutflow = totals.NonOperatingOutflow;

            foreach (var transaction in transactions)
                FilteredTransactions.Add(transaction);

            NetMovement = TotalDeposits - TotalWithdrawals;
        }

        private void BackToTreasuryButton_Click(object sender, RoutedEventArgs e)
        {
            // مستضافًا يطلب مسار الخزينة من Shell؛ إغلاق
            // الحامل كان سيغلق Shell نفسها. بلا مشترك
            // (كلاسيكي/حوار) يبقى الإغلاق كما كان
            if (RequestRoute("treasury"))
                return;
            Window.GetWindow(this)?.Close();
        }

        // زر «تصدير التقرير»: المعروض بعد الفلاتر المطبقة فعلًا
        // عبر نواة التصدير — Excel/HTML/PDF وCSV إضافي لا وحيد،
        // باختيار الصيغة من حوار الحفظ، والفلاتر المطبقة (تاريخ/
        // نوع/حساب/موظف/بحث) في الترويسة، والفترة والحساب في
        // اسم الملف. الإجمالي تحت عمود المبلغ، وإيرادات/مصروفات
        // الفترة والرصيد الرسمي في قسم الملخص.
        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // لقطة واحدة من المعروض وفلاتره المطبقة وإجمالياته
                var rowsSnapshot = FilteredTransactions.ToList();
                var document = TreasuryExportBuilder.BuildHistoryDocument(
                    rowsSnapshot,
                    _appliedFilterDescriptions.ToList(),
                    _appliedPeriodText,
                    _appliedEntityName,
                    FinalBalance,
                    CustodyBalance,
                    DateTime.Now,
                    CompanyInfoService.CompanyName,
                    _personalExpenseIds,
                    _partnerTreasuryIds);

                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير سجل الخزينة", ex.InnerException ?? ex, "خطأ في التصدير");
            }
        }

    }
    // عرض نوع الحركة بالعربي في الجدول
    public class TransactionTypeNameConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return value is TransactionType type
                ? TreasuryHistoryContent.TypeDisplayName(type)
                : value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

}
