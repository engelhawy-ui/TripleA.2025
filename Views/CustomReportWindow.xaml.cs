using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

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

            LoadTemplates();

            // Load initial data
            LoadData();

            this.Closing += (s, e) => DbContextManager.DisposeSharedContext();
        }


        // ───────────────────────────────────────────────
        //  قوالب التقارير المخصصة المحفوظة بالاسم (بند 21)
        // ───────────────────────────────────────────────

        private readonly CustomReportTemplateService _templates = new();

        private void LoadTemplates(string? selectName = null)
        {
            try
            {
                var templates = _templates.GetAll();
                TemplatesComboBox.ItemsSource = templates;
                TemplatesComboBox.SelectedItem = selectName == null
                    ? null
                    : templates.FirstOrDefault(t => string.Equals(
                        t.Name, selectName, StringComparison.OrdinalIgnoreCase));
                bool hasTemplates = templates.Count > 0;
                ApplyTemplateButton.IsEnabled = hasTemplates
                    && PermissionService.CanCurrentUser(AppPermission.ViewReports);
                DeleteTemplateButton.IsEnabled = hasTemplates
                    && PermissionService.CanCurrentUser(AppPermission.Delete);
                SaveTemplateButton.IsEnabled =
                    PermissionService.CanCurrentUser(AppPermission.Edit);
                TemplateNameTextBox.IsEnabled =
                    PermissionService.CanCurrentUser(AppPermission.Edit);
            }
            catch (Exception ex)
            {
                // ملف قوالب تالف: رسالة صريحة، لا مسح صامت للقوالب
                TemplatesComboBox.ItemsSource = null;
                ApplyTemplateButton.IsEnabled = false;
                DeleteTemplateButton.IsEnabled = false;
                MessageBox.Show(ex.Message, "قوالب التقارير",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private CustomReportTemplate? SelectedTemplate =>
            TemplatesComboBox.SelectedItem as CustomReportTemplate;

        private void ApplyTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, this))
                return;
            var template = SelectedTemplate;
            if (template == null)
            {
                MessageBox.Show("اختر قالبًا محفوظًا من القائمة أولًا.",
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // استدعاء صريح: الفلاتر والفترة كما حُفظت تمامًا، ثم
            // إنشاء التقرير بها فورًا حتى يرى المستخدم نتيجتها.
            SelectComboValue(ReportTypeComboBox, template.ReportType);
            SelectComboValue(AccountComboBox, template.Account);
            SelectComboValue(CategoryComboBox, template.Category);
            FromDateDatePicker.SelectedDate = template.FromDate.Date;
            ToDateDatePicker.SelectedDate = template.ToDate.Date;
            TemplateNameTextBox.Text = template.Name;
            GenerateReport(showMessage: false);
        }

        private static void SelectComboValue(ComboBox combo, string value)
        {
            foreach (var item in combo.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Content?.ToString(), value,
                        StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = item;
                    return;
                }
            }
            // قيمة لم تعد في القائمة: لا تخمين — تبقى الاختيارات كما هي
            // وسيظهر الفرق في الفلاتر قبل إنشاء التقرير.
        }

        private void SaveTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, this))
                return;
            string name = TemplateNameTextBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show("اكتب اسمًا للقالب أولًا حتى يمكن استدعاؤه به لاحقًا.",
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
                TemplateNameTextBox.Focus();
                return;
            }
            if (!TryReadFilters(out var filters))
                return;

            try
            {
                var existing = _templates.Get(name);
                if (existing != null && MessageBox.Show(
                        $"يوجد قالب باسم «{existing.Name}» محفوظ بتاريخ {existing.SavedAt:dd/MM/yyyy}. " +
                        "استبداله بالفلاتر الحالية؟",
                        "استبدال قالب", MessageBoxButton.YesNo, MessageBoxImage.Question)
                    != MessageBoxResult.Yes)
                    return;

                bool replaced = _templates.Save(new CustomReportTemplate
                {
                    Name = name,
                    ReportType = filters.ReportType,
                    FromDate = filters.FromDate,
                    ToDate = filters.ToDate,
                    Account = filters.Account,
                    Category = filters.Category
                });
                LoadTemplates(name);
                MessageBox.Show(replaced
                        ? $"تم استبدال قالب «{name}» بالفلاتر الحالية."
                        : $"تم حفظ قالب «{name}». استدعِه لاحقًا من قائمة القوالب المحفوظة.",
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "قوالب التقارير",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeleteTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, this))
                return;
            var template = SelectedTemplate;
            if (template == null)
            {
                MessageBox.Show("اختر القالب المراد حذفه من القائمة أولًا.",
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (MessageBox.Show(
                    $"حذف قالب «{template.Name}» نهائيًا؟ لن يتأثر أي تقرير أو بيانات مالية.",
                    "حذف قالب", MessageBoxButton.YesNo, MessageBoxImage.Question)
                != MessageBoxResult.Yes)
                return;

            try
            {
                if (_templates.Delete(template.Name))
                {
                    TemplateNameTextBox.Text = string.Empty;
                    LoadTemplates();
                    MessageBox.Show($"تم حذف قالب «{template.Name}».",
                        "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    LoadTemplates();
                    MessageBox.Show("لم يعد هذا القالب موجودًا — حُدّثت القائمة.",
                        "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "قوالب التقارير",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void LoadData()
        {
            GenerateReport(showMessage: false);
        }

        // لقطة الفلاتر كما هي على الشاشة لحظة الضغط: كل مخرج
        // (عرض/تصدير/طباعة) يُبنى منها وحدها، فلا تخرج بيانات
        // قديمة بعنوان أو فلاتر جديدة.
        private bool TryReadFilters(out CustomReportFilters filters)
        {
            filters = null!;
            if (!FromDateDatePicker.SelectedDate.HasValue || !ToDateDatePicker.SelectedDate.HasValue)
            {
                MessageBox.Show("الرجاء تحديد تاريخي بداية الفترة ونهايتها أولًا.",
                    "فترة غير مكتملة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            var from = FromDateDatePicker.SelectedDate.Value.Date;
            var to = ToDateDatePicker.SelectedDate.Value.Date;
            if (from > to)
            {
                MessageBox.Show(
                    $"تاريخ بداية الفترة ({from:dd/MM/yyyy}) بعد تاريخ نهايتها ({to:dd/MM/yyyy}) — " +
                    "صحّح الفترة أولًا، ولن يُنشأ تقرير بفترة معكوسة.",
                    "فترة معكوسة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            filters = new CustomReportFilters
            {
                FromDate = from,
                ToDate = to,
                ReportType = (ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
                             ?? CustomReportExportBuilder.GeneralReportType,
                Account = (AccountComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
                          ?? CustomReportExportBuilder.AllAccounts,
                Category = (CategoryComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
                           ?? CustomReportExportBuilder.AllCategories
            };
            return true;
        }

        // لقطة واحدة مادية لكل حركات الخزينة بترتيبها الزمني:
        // الافتتاحي قبل الفترة وصفوف الفترة وإجمالياتها كلها
        // تُشتق منها، فلا تتغير البيانات بين حساب وآخر.
        private List<TreasuryTransaction> LoadSnapshot() =>
            _context.TreasuryTransactions
                .AsNoTracking()
                .OrderBy(t => t.Date).ThenBy(t => t.Id)
                .ToList();

        private void GenerateReportButton_Click(object sender, RoutedEventArgs e)
        {
            GenerateReport(showMessage: true);
        }

        private void GenerateReport(bool showMessage)
        {
            if (!TryReadFilters(out var filters))
                return;

            try
            {
                var result = CustomReportExportBuilder.Compute(LoadSnapshot(), filters);

                ReportData.Clear();
                foreach (var row in result.Rows)
                {
                    ReportData.Add(new TransactionViewModel
                    {
                        Date = row.Transaction.Date,
                        Description = row.Transaction.Description ?? "",
                        FromAccount = row.Transaction.FromAccount ?? "",
                        ToAccount = row.Transaction.ToAccount ?? "",
                        Category = row.Category,
                        Amount = row.Amount,
                        Type = row.Direction,
                        IsExpense = row.Direction == CustomReportExportBuilder.ExpenseLabel,
                        Balance = row.RunningBalance
                    });
                }

                ReportDataGrid.ItemsSource = ReportData;
                UpdateSummary(result);

                if (showMessage)
                {
                    MessageBox.Show(result.Rows.Count == 0
                            ? "لا توجد حركات مطابقة للفترة والفلاتر المختارة.\n" +
                              $"الرصيد الافتتاحي قبل الفترة: {result.OpeningBalance:N2} ج.م، " +
                              "وهو نفسه الرصيد الختامي لعدم وجود حركة."
                            : $"تم إنشاء التقرير بنجاح!\nعدد السجلات: {result.Rows.Count}",
                        result.Rows.Count == 0 ? "لا توجد بيانات" : "نجاح",
                        MessageBoxButton.OK,
                        result.Rows.Count == 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء التقرير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UpdateSummary(CustomReportResult result)
        {
            OpeningBalanceText.Text = $"{result.OpeningBalance:N2} ج.م";
            TotalIncomeText.Text = $"{result.TotalIncome:N2} ج.م";
            TotalExpenseText.Text = $"{result.TotalExpense:N2} ج.م";
            NetMovementText.Text = $"{result.NetMovement:N2} ج.م";
            ClosingBalanceText.Text = $"{result.ClosingBalance:N2} ج.م";
            TransactionCountText.Text = result.Rows.Count.ToString();
        }

        // مستند واحد من لقطة لحظة الضغط يغذي التصدير والطباعة
        // معًا؛ الحالة الفارغة تُصدَّر موثقة بالفلاتر بعد تأكيد
        // صريح، لا ملفًا فارغًا صامتًا ولا رفضًا بلا مخرج.
        private bool TryBuildDocument(string actionName, out ReportDocument document)
        {
            document = null!;
            if (!TryReadFilters(out var filters))
                return false;

            document = CustomReportExportBuilder.BuildDocument(
                LoadSnapshot(), filters, DateTime.Now, CompanyInfoService.CompanyName);

            var rowCount = document.Sections.OfType<TableSection>().First()
                .Rows.Count(r => r.Kind == ReportRowKind.Data);
            if (rowCount > 0)
                return true;

            var choice = MessageBox.Show(
                "لا توجد حركات مطابقة للفترة والفلاتر المختارة.\n\n" +
                $"هل تريد {actionName} تقرير فارغ موثّق بالفترة والفلاتر والرصيد الافتتاحي؟",
                "لا توجد بيانات", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return choice == MessageBoxResult.Yes;
        }

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!TryBuildDocument("تصدير", out var document))
                    return;

                // Excel/HTML/PDF وCSV إضافي لا وحيد، باختيار الصيغة
                // من حوار الحفظ الموحد في نواة التصدير.
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ في التصدير",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PrintReportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!TryBuildDocument("طباعة", out var document))
                    return;

                // الطباعة من نفس المستند: نافذة معاينة/طباعة موحدة
                // (طباعة مباشرة على طابعة مختارة وحفظ PDF/HTML/Excel
                // من النافذة) — لا PDF مؤقت للطابعة الافتراضية.
                ReportPrintHelper.ShowPrintWindow(document, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الطباعة: {ex.Message}", "خطأ في الطباعة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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

    /// <summary>فلاتر التقرير المخصص كما اختيرت لحظة الضغط.</summary>
    public sealed class CustomReportFilters
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string ReportType { get; set; } = CustomReportExportBuilder.GeneralReportType;
        public string Account { get; set; } = CustomReportExportBuilder.AllAccounts;
        public string Category { get; set; } = CustomReportExportBuilder.AllCategories;
    }

    /// <summary>صف محسوب واحد: حركة واتجاهها ورصيدها الجاري.</summary>
    public sealed class CustomReportRow
    {
        public TreasuryTransaction Transaction { get; init; } = null!;
        public string Direction { get; init; } = "";
        public string Category { get; init; } = "";

        /// <summary>المبلغ كمقدار موجب؛ الاتجاه في Direction.</summary>
        public decimal Amount { get; init; }

        /// <summary>الرصيد الجاري بعد هذه الحركة، بادئًا من الافتتاحي الحقيقي.</summary>
        public decimal RunningBalance { get; init; }
    }

    /// <summary>نتيجة حساب التقرير المخصص من لقطة واحدة.</summary>
    public sealed class CustomReportResult
    {
        public List<CustomReportRow> Rows { get; init; } = new();

        /// <summary>رصيد ما قبل الفترة بنفس الفلاتر والتصنيف — لا يبدأ من صفر.</summary>
        public decimal OpeningBalance { get; init; }
        public decimal TotalIncome { get; init; }
        public decimal TotalExpense { get; init; }
        public decimal TotalTransfers { get; init; }
        public int TransferCount { get; init; }
        public decimal NetMovement => TotalIncome - TotalExpense;
        public decimal ClosingBalance => OpeningBalance + NetMovement;

        // مصدر الفرق الوحيد عن تعريف التقارير المتقدمة (النظرة
        // العامة) داخل الصفوف المعروضة، بمبلغيه صراحة.
        public decimal IssueCommitmentTotal { get; init; }
        public decimal OtherTotal { get; init; }
    }

    /// <summary>
    /// حساب وبناء مستند التقرير المخصص عبر نواة التصدير الموحدة
    /// (Services/Export): لقطة واحدة من حركات الخزينة وفلاتر
    /// لحظة الضغط، ومستند واحد يغذي Excel/HTML/PDF/CSV والطباعة
    /// فلا تختلف الأرقام بين صيغة وأخرى ولا بين الشاشة والمخرج.
    ///
    /// التصنيف: إيراد = وارد/إيداع/دفع عميل. مصروف = مصروف/سحب/
    /// مصروف مكتب/دفع مورد/إصدار التزام/تكلفة مشتريات/صندوق
    /// عهدة/أخرى — «تكلفة مشتريات» و«صندوق عهدة» و«أخرى» مصروفات
    /// بتصنيفها الحقيقي وليست «تحويل». تحويل = تحويل/تحويل خزينة
    /// فقط، ولا يدخل في الإيرادات ولا المصروفات ولا صافي الحركة
    /// ولا يغيّر الرصيد الجاري. مرآة أتعاب الإشراف المستحقة
    /// (SupervisionFeeAccrual) قيد استحقاق على العميل وليست حركة
    /// خزينة أصلًا: مصنّفة صراحة خارج المجموعات الثلاث ولا تظهر
    /// في الكشف حتى لو وُجدت خطأً في جدول حركات الخزينة.
    ///
    /// الرصيد الافتتاحي والجاري حسب النوع (إيراد + / مصروف −)
    /// وبنفس فلاتر التقرير، من أول حركة مسجلة — ليس رصيد
    /// الخزينة الرسمي (كاش+بنك+محفظة+عهد) ولا رصيد حساب بعينه،
    /// ويُسمّى كذلك في المستند حتى لا يُقرأ على غير تعريفه.
    /// </summary>
    public static class CustomReportExportBuilder
    {
        public const string AllAccounts = "جميع الحسابات";
        public const string AllCategories = "جميع التصنيفات";
        public const string GeneralReportType = "كشف حساب عام";
        public const string IncomeLabel = "إيراد";
        public const string ExpenseLabel = "مصروف";
        public const string TransferLabel = "تحويل";

        /// <summary>مرآة أتعاب إشراف مستحقة: خارج الإيرادات
        /// والمصروفات والتحويلات، وليست حركة خزينة.</summary>
        public const string MirrorLabel = "مرآة أتعاب — خارج الإيرادات والمصروفات";

        // التعريف الموحّد من FinancialSummaryService (بند 6): دخل
        // واحد لكل التقارير، ومصروفات أساس الكشف المخصص الشامل
        // CustomStatement (التشغيلي + إصدار التزام + أخرى).
        public static bool IsIncomeType(TransactionType type) =>
            FinancialSummaryService.IsIncomeType(type);

        public static bool IsExpenseType(TransactionType type) =>
            FinancialSummaryService.IsExpenseType(type, FinancialBasis.CustomStatement);

        public static bool IsTransferType(TransactionType type) =>
            FinancialSummaryService.IsTransferType(type);

        /// <summary>هل النوع مرآة أتعاب إشراف مستحقة (خارج كل المجموعات)؟</summary>
        public static bool IsMirrorType(TransactionType type) =>
            FinancialSummaryService.IsSupervisionFeeMirrorType(type);

        /// <summary>
        /// اتجاه الحركة: إيراد/مصروف/تحويل/مرآة — كل نوع مصنّف
        /// صراحة، ولا نوع يسقط في «تحويل» افتراضيًا (مرآة أتعاب
        /// الإشراف Outside على كل أساس وليست تحويلًا).
        /// </summary>
        public static string DirectionOf(TransactionType type) =>
            IsIncomeType(type) ? IncomeLabel :
            IsExpenseType(type) ? ExpenseLabel :
            IsTransferType(type) ? TransferLabel :
            MirrorLabel;

        /// <summary>التصنيف الحقيقي للحركة: اسم نوعها بالعربي كما هو معرّف.</summary>
        public static string CategoryDisplayName(TransactionType type)
        {
            var field = typeof(TransactionType).GetField(type.ToString());
            var display = field?.GetCustomAttributes(
                    typeof(System.ComponentModel.DataAnnotations.DisplayAttribute), false)
                .FirstOrDefault() as System.ComponentModel.DataAnnotations.DisplayAttribute;
            return display?.Name ?? type.ToString();
        }

        /// <summary>
        /// مطابقة حساب لفلتر الحساب بنفس دلالة حسابات الخزينة
        /// الرسمية: «جميع الحسابات» يطابق الكل، و«عهدة» تطابق كل
        /// حسابات العهد («عهدة» أو «عهدة &lt;اسم&gt;»)، وغيرهما
        /// مطابقة اسم كاملة (كاش/حساب بنكي/محفظة).
        /// </summary>
        public static bool AccountMatches(string? account, string? accountFilter)
        {
            if (string.IsNullOrWhiteSpace(accountFilter) || accountFilter == AllAccounts)
                return true;
            if (accountFilter == TreasuryBalanceService.CustodyMarker)
                return TreasuryBalanceService.IsCustodyAccount(account);
            return string.Equals(account, accountFilter, StringComparison.Ordinal);
        }

        private static bool TouchesAccount(TreasuryTransaction transaction, string accountFilter) =>
            AccountMatches(transaction.FromAccount, accountFilter) ||
            AccountMatches(transaction.ToAccount, accountFilter);

        // فلاتر النوع/التصنيف/الحساب مجتمعة (تقاطع كما في الشاشة):
        // «تقرير الإيرادات»/«تقرير المصروفات» يقيّدان الاتجاه،
        // وباقي أنواع التقرير (عام/حركات حساب/ملخص) بلا تقييد.
        private static bool PassesFilters(TreasuryTransaction transaction, CustomReportFilters filters)
        {
            var direction = DirectionOf(transaction.Type);

            if (filters.ReportType.Contains("إيرادات") && direction != IncomeLabel)
                return false;
            if (filters.ReportType.Contains("مصروفات") && direction != ExpenseLabel)
                return false;

            if (filters.Category == "إيرادات" && direction != IncomeLabel)
                return false;
            if (filters.Category == "مصروفات" && direction != ExpenseLabel)
                return false;
            if (filters.Category == "تحويلات" && direction != TransferLabel)
                return false;

            return TouchesAccount(transaction, filters.Account);
        }

        private static decimal SignedDelta(TreasuryTransaction transaction) =>
            DirectionOf(transaction.Type) switch
            {
                IncomeLabel => Math.Abs(transaction.Amount),
                ExpenseLabel => -Math.Abs(transaction.Amount),
                _ => 0m
            };

        /// <summary>
        /// حساب التقرير من لقطة واحدة: افتتاحي حقيقي قبل الفترة
        /// بنفس الفلاتر، وصفوف الفترة برصيد جارٍ صحيح الاتجاه
        /// (إيراد يزيد، مصروف ينقص، تحويل لا يغيّر)، وإجماليات
        /// من الصفوف المعروضة نفسها.
        /// </summary>
        public static CustomReportResult Compute(
            IReadOnlyList<TreasuryTransaction> snapshot, CustomReportFilters filters)
        {
            var from = filters.FromDate.Date;
            var to = filters.ToDate.Date;
            if (from > to)
                throw new InvalidOperationException(
                    $"تاريخ بداية الفترة ({from:dd/MM/yyyy}) بعد تاريخ نهايتها ({to:dd/MM/yyyy}) — " +
                    "صحّح الفترة أولًا، ولن يُنشأ تقرير بفترة معكوسة.");

            var ordered = snapshot.OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();
            // مرآة أتعاب الإشراف ليست حركة خزينة: تُستبعد قبل أي
            // فلتر أو رصيد حتى لو وُجدت خطأً في هذا الجدول (نفس
            // استبعاد GetTreasuryBasedSummary وTreasuryBalanceService).
            var matching = ordered
                .Where(t => !IsMirrorType(t.Type) && PassesFilters(t, filters))
                .ToList();

            var opening = matching.Where(t => t.Date.Date < from).Sum(SignedDelta);

            var rows = new List<CustomReportRow>();
            decimal running = opening;
            decimal totalIncome = 0, totalExpense = 0, totalTransfers = 0;
            decimal issueCommitmentTotal = 0, otherTotal = 0;
            var transferCount = 0;

            foreach (var transaction in matching.Where(t => t.Date.Date >= from && t.Date.Date <= to))
            {
                var direction = DirectionOf(transaction.Type);
                var amount = Math.Abs(transaction.Amount);
                running += SignedDelta(transaction);

                if (direction == IncomeLabel)
                    totalIncome += amount;
                else if (direction == ExpenseLabel)
                    totalExpense += amount;
                else
                {
                    totalTransfers += amount;
                    transferCount++;
                }

                if (transaction.Type == TransactionType.IssueCommitment)
                    issueCommitmentTotal += amount;
                else if (transaction.Type == TransactionType.Other)
                    otherTotal += amount;

                rows.Add(new CustomReportRow
                {
                    Transaction = transaction,
                    Direction = direction,
                    Category = CategoryDisplayName(transaction.Type),
                    Amount = amount,
                    RunningBalance = running
                });
            }

            return new CustomReportResult
            {
                Rows = rows,
                OpeningBalance = opening,
                TotalIncome = totalIncome,
                TotalExpense = totalExpense,
                TotalTransfers = totalTransfers,
                TransferCount = transferCount,
                IssueCommitmentTotal = issueCommitmentTotal,
                OtherTotal = otherTotal
            };
        }

        private static string DateText(DateTime date) =>
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string MoneyText(decimal value) =>
            value.ToString("N2", CultureInfo.InvariantCulture);

        /// <summary>
        /// بناء مستند التقرير: ترويسة بالفلاتر والفترة وعدد
        /// الصفوف (واسم الملف يحملها)، ملخص افتتاحي/إيرادات/
        /// مصروفات/تحويلات/صافي/ختامي، جدول بقيم مكتوبة النوع
        /// وإجماليات SUM حية تحت أعمدتها، وشرح صريح لتعريف
        /// الأرقام ومصدر أي فرق عن التقارير المتقدمة.
        /// </summary>
        public static ReportDocument BuildDocument(
            IReadOnlyList<TreasuryTransaction> snapshot, CustomReportFilters filters,
            DateTime issuedAt, string? officeName = null)
        {
            var result = Compute(snapshot, filters);
            var from = filters.FromDate.Date;
            var to = filters.ToDate.Date;
            var periodText = $"{DateText(from)} إلى {DateText(to)}";
            var isUnfiltered =
                filters.Account == AllAccounts &&
                filters.Category == AllCategories &&
                !filters.ReportType.Contains("إيرادات") &&
                !filters.ReportType.Contains("مصروفات");

            var table = new TableSection
            {
                Title = "حركات التقرير",
                SheetName = "تقرير مخصص",
                EmptyText = "لا توجد حركات مطابقة للفترة والفلاتر المختارة — " +
                            "الرصيد الافتتاحي في الملخص هو نفسه الختامي لعدم وجود حركة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("category", "التصنيف", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("direction", "الاتجاه", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("income", "وارد", ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("expense", "صادر", ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("transfer", "تحويلات", ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("balance", "الرصيد الجاري", ReportValueKind.Money, 16, ReportAlignment.Center)
                }
            };

            foreach (var row in result.Rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(row.Transaction.Date),
                    ReportValue.FromText(row.Transaction.Description),
                    ReportValue.FromText(row.Transaction.FromAccount),
                    ReportValue.FromText(row.Transaction.ToAccount),
                    ReportValue.FromText(row.Category),
                    ReportValue.FromText(row.Direction),
                    // فارغ لا صفر في غير عمود الاتجاه، فتجمع SUM الحية كل عمود على حدة
                    row.Direction == IncomeLabel ? ReportValue.FromMoney(row.Amount) : ReportValue.Empty,
                    row.Direction == ExpenseLabel ? ReportValue.FromMoney(row.Amount) : ReportValue.Empty,
                    row.Direction == TransferLabel ? ReportValue.FromMoney(row.Amount) : ReportValue.Empty,
                    ReportValue.FromMoney(row.RunningBalance)));
            }

            // وارد/صادر/تحويلات فارغة في صف الإجمالي لتبني Excel
            // صيغ SUM حية، وباقي الصيغ تعرض مجموع الصفوف نفسه؛
            // والختامي صريح لأنه افتتاحي + صافي لا مجموع عمود.
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty,
                ReportValue.FromText("الإجمالي"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(result.ClosingBalance)));

            var doc = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    // نوع التقرير والجهة والفترة تدخل اسم الملف عبر
                    // النواة، فتُحمل الفلاتر وعدد الصفوف فيه صراحة.
                    ReportType = $"تقرير_مخصص_{filters.ReportType}",
                    Title = $"تقرير مخصص — {filters.ReportType}",
                    EntityName = $"{filters.Account}_{filters.Category}_{result.Rows.Count}حركة",
                    PeriodText = periodText,
                    AppliedFilters = new List<string>
                    {
                        $"الفترة: {periodText}",
                        $"نوع التقرير: {filters.ReportType}",
                        $"الحساب: {filters.Account}",
                        $"التصنيف: {filters.Category}",
                        $"عدد الصفوف: {result.Rows.Count} حركة"
                    },
                    IssuedAt = issuedAt
                }
            };

            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new("الرصيد الافتتاحي قبل الفترة (حسب النوع، بنفس الفلاتر)",
                        ReportValue.FromMoney(result.OpeningBalance)),
                    new("إجمالي الإيرادات", ReportValue.FromMoney(result.TotalIncome),
                        SummaryEmphasis.Income),
                    new("إجمالي المصروفات", ReportValue.FromMoney(result.TotalExpense),
                        SummaryEmphasis.Expense),
                    new($"تحويلات ({result.TransferCount} حركة) — لا تدخل في الصافي",
                        ReportValue.FromMoney(result.TotalTransfers)),
                    new("صافي حركة الفترة", ReportValue.FromMoney(result.NetMovement)),
                    new("الرصيد الختامي (حسب النوع، بنفس الفلاتر)",
                        ReportValue.FromMoney(result.ClosingBalance), SummaryEmphasis.Total),
                    new("عدد العمليات", ReportValue.FromNumber(result.Rows.Count))
                }
            });
            doc.Sections.Add(table);
            doc.Sections.Add(new TextSection
            {
                Title = "تعريف الأرقام والمطابقة مع التقارير المتقدمة",
                Paragraphs = DefinitionParagraphs(result, filters, isUnfiltered, from)
            });
            return doc;
        }

        private static List<string> DefinitionParagraphs(
            CustomReportResult result, CustomReportFilters filters, bool isUnfiltered, DateTime from)
        {
            var paragraphs = new List<string>
            {
                "التصنيف: الإيرادات هي وارد/إيداع/دفع عميل، والمصروفات هي مصروف/سحب/مصروف مكتب/" +
                "دفع مورد/إصدار التزام/تكلفة مشتريات/صندوق عهدة/أخرى — فـ«تكلفة مشتريات» و«صندوق عهدة» " +
                "و«أخرى» مصروفات بتصنيفها الحقيقي وليست تحويلات. التحويلات هي تحويل/تحويل خزينة فقط، " +
                "وتظهر بمبلغها وحسابَي من/إلى ولا تدخل في الإيرادات ولا المصروفات ولا صافي الحركة " +
                "ولا تغيّر الرصيد الجاري. مرآة أتعاب الإشراف المستحقة قيد على العميل وليست حركة " +
                "خزينة، فلا تظهر في هذا الكشف ولا تدخل أي إجمالي فيه.",
                $"الرصيد الافتتاحي هو مجموع (إيرادات − مصروفات) كل الحركات المطابقة لنفس الفلاتر " +
                $"قبل {DateText(from)}، والرصيد الجاري يبدأ منه ويتحرك باتجاه كل حركة. هذا رصيد " +
                "حسب نوع الحركة وبنفس فلاتر التقرير، وليس رصيد الخزينة الرسمي " +
                "(كاش+بنك+محفظة+عهد) ولا رصيد حساب بعينه، فقد يختلف عنهما باختلاف التعريف."
            };

            var difference = result.IssueCommitmentTotal + result.OtherTotal;
            if (isUnfiltered)
            {
                paragraphs.Add(difference == 0
                    ? "المطابقة: بلا فلاتر، إجماليات هذا التقرير تطابق تعريف النظرة العامة في " +
                      "التقارير المتقدمة لنفس الفترة (نفس جدول حركات الخزينة ونفس مجموعات الأنواع)، " +
                      "ولا توجد في الفترة حركات «إصدار التزام» أو «أخرى» تفرّق بين التعريفين."
                    : "المطابقة: بلا فلاتر، إجمالي الإيرادات هنا يطابق تعريف النظرة العامة في " +
                      "التقارير المتقدمة لنفس الفترة، أما المصروفات فتزيد عنه بمبلغ " +
                      $"{MoneyText(difference)} ج.م، وهو مجموع «إصدار التزام» " +
                      $"({MoneyText(result.IssueCommitmentTotal)} ج.م) و«أخرى» " +
                      $"({MoneyText(result.OtherTotal)} ج.م) الداخلين هنا في المصروفات وغير " +
                      "الداخلين في تعريف التقارير المتقدمة الحالي؛ وبدونهما تتطابق المصروفات عند " +
                      $"{MoneyText(result.TotalExpense - difference)} ج.م. لم يُغيَّر تعريف أيٍّ " +
                      "من التقريرين صامتًا — الفرق مسمّى بمصدره ومبلغه.");
            }
            else
            {
                paragraphs.Add(
                    $"المطابقة: هذا التقرير مفلتر (نوع التقرير: {filters.ReportType}، الحساب: " +
                    $"{filters.Account}، التصنيف: {filters.Category})، فإجمالياته لجزء من حركات " +
                    "الفترة ولا تُقارن مباشرة بإجماليات النظرة العامة غير المفلترة في التقارير " +
                    "المتقدمة. وداخل المعروض يدخل «إصدار التزام» " +
                    $"({MoneyText(result.IssueCommitmentTotal)} ج.م) و«أخرى» " +
                    $"({MoneyText(result.OtherTotal)} ج.م) في المصروفات، وهما غير داخلين في " +
                    "تعريف التقارير المتقدمة الحالي — هذا مصدر الفرق التعريفي الوحيد بينهما.");
            }

            return paragraphs;
        }
    }
}
