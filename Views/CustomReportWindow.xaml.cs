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
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    public partial class CustomReportWindowContent : ReportsAdminContentBase, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.ReportsCenter, null,
                () => new ReportsCenterWindow());
        }

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home, null, () => new HomePage());
        }

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        // السياق المشترك يُقرأ عند كل استعمال لا يُلتقط مرة واحدة
        // حتى لا يصرفه إغلاق شاشة سابقة تحت هذه الشاشة.
        private AppDbContext _context => DbContextManager.GetSharedContext();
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

        public CustomReportWindowContent()
        {
            InitializeComponent();
            RegisterShellChrome(BackButton, HomeButton, ExitButton);
            SetUnsavedChangesTitle("التقرير المخصص");
            GuardWindowPermissionOnLoad(AppPermission.ViewReports);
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

            // تتبع اتساخ الفلاتر بعد التهيئة الافتراضية والتحميل الأول:
            // كشف للمضيف فقط، لا يغيّر الحفظ ولا الإنشاء.
            EnableDirtyTracking();
            ResetTrackedDirty();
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
                // اختيار القالب برمجيًا عند التحميل/التفعيل ليس
                // تعديل فلاتر: لا يُوسّخ ولا يمنع تحديث التفعيل.
                using (SuspendDirtyTracking())
                {
                    TemplatesComboBox.ItemsSource = templates;
                    TemplatesComboBox.SelectedItem = selectName == null
                        ? null
                        : templates.FirstOrDefault(t => string.Equals(
                            t.Name, selectName, StringComparison.OrdinalIgnoreCase));
                }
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
                MessageBox.Show(ArabicError.Format("تحميل قوالب التقارير", ex),
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private CustomReportTemplate? SelectedTemplate =>
            TemplatesComboBox.SelectedItem as CustomReportTemplate;

        private void ApplyTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ViewReports, HostWindow))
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
            // استدعاء القالب إنشاء صريح بالفلاتر المستدعاة:
            // نجاحه يصفّر اتساخ الفلاتر كزر الإنشاء.
            if (GenerateReport(showMessage: false))
                ResetTrackedDirty();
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
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, HostWindow))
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
                if (existing != null && !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"يوجد قالب باسم «{existing.Name}» محفوظ بتاريخ {existing.SavedAt:yyyy-MM-dd}. " + "استبداله بالفلاتر الحالية؟", "استبدال قالب", yesText: "نعم، استبدل"))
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
                MessageBox.Show(ArabicError.Format("حفظ قالب التقرير", ex),
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeleteTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, HostWindow))
                return;
            var template = SelectedTemplate;
            if (template == null)
            {
                MessageBox.Show("اختر القالب المراد حذفه من القائمة أولًا.",
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask($"حذف قالب «{template.Name}» نهائيًا؟ لن يتأثر أي تقرير أو بيانات مالية.", "حذف قالب", yesText: "نعم، احذف"))
                return;

            try
            {
                if (_templates.Delete(template.Name))
                {
                    using (SuspendDirtyTracking())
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
                MessageBox.Show(ArabicError.Format("حذف قالب التقرير", ex),
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                    $"تاريخ بداية الفترة ({from:yyyy-MM-dd}) بعد تاريخ نهايتها ({to:yyyy-MM-dd}) — " +
                    "صحّح الفترة أولًا، ولن يُنشأ تقرير بفترة معكوسة.",
                    "فترة معكوسة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string reportType = (ReportTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
                             ?? CustomReportExportBuilder.GeneralReportType;
            string account = (AccountComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
                          ?? CustomReportExportBuilder.AllAccounts;
            if (reportType == CustomReportExportBuilder.AccountMovementsReportType
                && account == CustomReportExportBuilder.AllAccounts)
            {
                MessageBox.Show(
                    "«تقرير حركات حساب» يحتاج اختيار حساب بعينه من قائمة الحساب، " +
                    "وإلا كان كشفًا عامًا باسم آخر. اختر الحساب أو غيّر نوع التقرير.",
                    "اختر حسابًا", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            filters = new CustomReportFilters
            {
                FromDate = from,
                ToDate = to,
                ReportType = reportType,
                Account = account,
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
            if (GenerateReport(showMessage: true))
                ResetTrackedDirty();
        }

        // تفعيل داخل Shell: قوالب وبيانات طازجة ما لم توجد فلاتر
        // معدّلة لم تُنشأ بعد — التحديث لا يدهس تعديل المستخدم.
        public override void RefreshOnActivate()
        {
            LoadTemplates();
            if (!HasUnsavedChanges)
                GenerateReport(showMessage: false);
        }

        // حفظ حارس المغادرة = إنشاء التقرير بالفلاتر الحالية
        // بمسار الزر نفسه؛ فلاتر غير صالحة تعني البقاء للتصحيح.
        public override System.Threading.Tasks.Task<bool>
            SaveUnsavedChangesAsync()
        {
            bool generated = GenerateReport(showMessage: false);
            if (generated)
                ResetTrackedDirty();
            return System.Threading.Tasks.Task.FromResult(generated);
        }

        // تجاهل حارس المغادرة = مسح الفلاتر للافتراضي وإعادة
        // الإنشاء، كزر المسح نفسه.
        public override void DiscardUnsavedChanges()
        {
            ClearFilters();
            ResetTrackedDirty();
        }

        // كان تصريف السياق في Closing للنافذة المستقلة؛ الآن عند
        // Closed عبر الـwrapper، وداخل Shell عند التخلص الصريح فقط.
        // لا تصريف للسياق المشترك عند الإزالة: صفحة تالية قد
        // تكون بُنيت أصلًا وتعمل عليه، ويُقرأ عند كل استعمال.
        public override void OnHostClosing() => Cleanup();

        private bool GenerateReport(bool showMessage)
        {
            if (!TryReadFilters(out var filters))
                return false;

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

                // ملخص فعلي: بطاقات الإجماليات فقط بلا تفصيل
                // حركات على الشاشة (التجميع بالتصنيف في
                // التصدير/الطباعة)، لا كشف عام باسم ملخص.
                bool isSummary = CustomReportExportBuilder.IsSummaryReportType(filters);
                if (isSummary)
                    ReportData.Clear();
                ReportDataGrid.ItemsSource = ReportData;
                UpdateSummary(result, filters);

                if (showMessage)
                {
                    MessageBox.Show(result.Rows.Count == 0
                            ? "لا توجد حركات مطابقة للفترة والفلاتر المختارة.\n" +
                              $"الرصيد الافتتاحي قبل الفترة: {result.OpeningBalance:N2} ج.م، " +
                              "وهو نفسه الرصيد الختامي لعدم وجود حركة."
                            : isSummary
                                ? $"تم إنشاء التقرير الملخص: إجماليات {result.Rows.Count} حركة " +
                                  "في البطاقات أعلاه بلا تفصيل حركات، والتجميع بالتصنيف في التصدير/الطباعة."
                                : $"تم إنشاء التقرير بنجاح!\nعدد السجلات: {result.Rows.Count}",
                        result.Rows.Count == 0 ? "لا توجد بيانات" : "نجاح",
                        MessageBoxButton.OK,
                        result.Rows.Count == 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إنشاء التقرير", ex);
                return false;
            }
            return true;
        }

        private void UpdateSummary(CustomReportResult result, CustomReportFilters filters)
        {
            string balanceLabel = CustomReportExportBuilder.BalanceLabel(filters);
            OpeningBalanceLabel.Text = $"الرصيد الافتتاحي — {balanceLabel}";
            ClosingBalanceLabel.Text = $"الرصيد الختامي — {balanceLabel}";
            BalanceColumn.Header = $"الرصيد الجاري — {balanceLabel}";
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
                LoadSnapshot(), filters, DateTime.Now, CompanyInfoService.CompanyName,
                CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null);

            var rowCount = document.Sections.OfType<TableSection>().First()
                .Rows.Count(r => r.Kind == ReportRowKind.Data);
            if (rowCount > 0)
                return true;

            var choice = SimpleAccountingAppNew.Services.SafeConfirm.Ask("لا توجد حركات مطابقة للفترة والفلاتر المختارة.\n\n" + $"هل تريد {actionName} تقرير فارغ موثّق بالفترة والفلاتر والرصيد الافتتاحي؟", "لا توجد بيانات");
            return choice;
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
                    document, ExportService.TabularFormats, owner: HostWindow);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تصدير التقرير", ex, "خطأ في التصدير");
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
                ReportPrintHelper.ShowPrintWindow(document, HostWindow);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "طباعة التقرير", ex, "خطأ في الطباعة");
            }
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            ClearFilters();
            ResetTrackedDirty();
        }

        private void ClearFilters()
        {
            using (SuspendDirtyTracking())
            {
                FromDateDatePicker.SelectedDate = DateTime.Today.AddDays(-30);
                ToDateDatePicker.SelectedDate = DateTime.Today;
                ReportTypeComboBox.SelectedIndex = 0;
                AccountComboBox.SelectedIndex = 0;
                CategoryComboBox.SelectedIndex = 0;
                // الافتراضي كاملًا: لا قالب مختار ولا اسم قالب.
                TemplatesComboBox.SelectedItem = null;
                TemplateNameTextBox.Text = string.Empty;
            }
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
        /// <summary>صافي الحركة = الختامي − الافتتاحي بنفس
        /// تعريف الرصيد (حساب حقيقي أو حسب النوع).</summary>
        public decimal NetMovement { get; init; }
        public decimal ClosingBalance { get; init; }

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
        public const string AccountMovementsReportType = "تقرير حركات حساب";
        public const string SummaryReportType = "تقرير ملخص";

        public static bool IsSummaryReportType(CustomReportFilters filters) =>
            filters.ReportType == SummaryReportType;

        /// <summary>
        /// تسمية الرصيد صادقة بتعريفه: حساب بعينه = رصيده
        /// الحقيقي (داخل − خارج الحساب)، وجميع الحسابات =
        /// رصيد حسب نوع الحركة وبنفس الفلاتر لا رصيد خزينة.
        /// </summary>
        public static string BalanceLabel(CustomReportFilters filters)
        {
            if (string.IsNullOrWhiteSpace(filters.Account)
                || filters.Account == AllAccounts)
                return "حسب نوع الحركة وبنفس الفلاتر — ليس رصيد الخزينة الرسمي ولا حساب بعينه";
            bool filtered = filters.Category != AllCategories
                || filters.ReportType.Contains("إيرادات")
                || filters.ReportType.Contains("مصروفات");
            return $"رصيد حساب «{filters.Account}» الحقيقي (داخل − خارج الحساب" +
                   (filtered ? "، ضمن فلاتر التقرير" : string.Empty) + ")";
        }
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

        private static decimal SignedDelta(
            TreasuryTransaction transaction, CustomReportFilters filters)
        {
            // حساب بعينه: الرصيد الحقيقي للحساب — داخل إليه
            // موجب وخارج منه سالب أيًا كان نوع الحركة (التحويل
            // بين حسابين ينقص المرسل ويزيد المستقبل)، وداخل
            // وخارج معًا (عهدة لعهدة) صافيه صفر.
            if (!string.IsNullOrWhiteSpace(filters.Account)
                && filters.Account != AllAccounts)
            {
                decimal delta = 0;
                if (AccountMatches(transaction.ToAccount, filters.Account))
                    delta += Math.Abs(transaction.Amount);
                if (AccountMatches(transaction.FromAccount, filters.Account))
                    delta -= Math.Abs(transaction.Amount);
                return delta;
            }
            return DirectionOf(transaction.Type) switch
            {
                IncomeLabel => Math.Abs(transaction.Amount),
                ExpenseLabel => -Math.Abs(transaction.Amount),
                _ => 0m
            };
        }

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
                    $"تاريخ بداية الفترة ({from:yyyy-MM-dd}) بعد تاريخ نهايتها ({to:yyyy-MM-dd}) — " +
                    "صحّح الفترة أولًا، ولن يُنشأ تقرير بفترة معكوسة.");

            var ordered = snapshot.OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();
            // مرآة أتعاب الإشراف ليست حركة خزينة: تُستبعد قبل أي
            // فلتر أو رصيد حتى لو وُجدت خطأً في هذا الجدول (نفس
            // استبعاد GetTreasuryBasedSummary وTreasuryBalanceService).
            var matching = ordered
                .Where(t => !IsMirrorType(t.Type) && PassesFilters(t, filters))
                .ToList();

            var opening = matching.Where(t => t.Date.Date < from)
                .Sum(t => SignedDelta(t, filters));

            var rows = new List<CustomReportRow>();
            decimal running = opening;
            decimal totalIncome = 0, totalExpense = 0, totalTransfers = 0;
            decimal issueCommitmentTotal = 0, otherTotal = 0;
            var transferCount = 0;

            foreach (var transaction in matching.Where(t => t.Date.Date >= from && t.Date.Date <= to))
            {
                var direction = DirectionOf(transaction.Type);
                var amount = Math.Abs(transaction.Amount);
                running += SignedDelta(transaction, filters);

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
                ClosingBalance = running,
                NetMovement = running - opening,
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
            DateTime issuedAt, string? officeName = null, string? logoPath = null)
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
                    new("balance", $"الرصيد الجاري — {BalanceLabel(filters)}",
                        ReportValueKind.Money, 16, ReportAlignment.Center)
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
            // فترة فارغة بلا صف إجمالي: نص الفراغ والملخص
            // (افتتاحي = ختامي) يكفيان، وصف إجمالي وحيد في
            // جدول فارغ يوهم بحركة.
            if (result.Rows.Count > 0)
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
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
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
                    new($"الرصيد الافتتاحي قبل الفترة — {BalanceLabel(filters)}",
                        ReportValue.FromMoney(result.OpeningBalance)),
                    new("إجمالي الإيرادات", ReportValue.FromMoney(result.TotalIncome),
                        SummaryEmphasis.Income),
                    new("إجمالي المصروفات", ReportValue.FromMoney(result.TotalExpense),
                        SummaryEmphasis.Expense),
                    new($"تحويلات ({result.TransferCount} حركة) — لا تدخل في الصافي",
                        ReportValue.FromMoney(result.TotalTransfers)),
                    new("صافي حركة الفترة (الختامي − الافتتاحي بنفس تعريف الرصيد)",
                        ReportValue.FromMoney(result.NetMovement)),
                    new($"الرصيد الختامي — {BalanceLabel(filters)}",
                        ReportValue.FromMoney(result.ClosingBalance), SummaryEmphasis.Total),
                    new("عدد العمليات", ReportValue.FromNumber(result.Rows.Count))
                }
            });
            // ملخص فعلي: جدول تجميعي بالتصنيف والاتجاه بدل
            // تفصيل الحركات، والإجماليات في الملخص أعلاه.
            doc.Sections.Add(IsSummaryReportType(filters)
                ? BuildSummaryBreakdownTable(result)
                : table);
            doc.Sections.Add(new TextSection
            {
                Title = "تعريف الأرقام والمطابقة مع التقارير المتقدمة",
                Paragraphs = DefinitionParagraphs(result, filters, isUnfiltered, from)
            });
            return doc;
        }

        private static TableSection BuildSummaryBreakdownTable(CustomReportResult result)
        {
            var table = new TableSection
            {
                Title = "تجميع الفترة بالتصنيف والاتجاه (ملخص بلا تفصيل حركات)",
                SheetName = "تقرير مخصص",
                EmptyText = "لا توجد حركات مطابقة للفترة والفلاتر المختارة — " +
                            "الرصيد الافتتاحي في الملخص هو نفسه الختامي لعدم وجود حركة.",
                Columns = new List<ReportColumn>
                {
                    new("category", "التصنيف", ReportValueKind.Text, 24),
                    new("direction", "الاتجاه", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("count", "عدد الحركات", ReportValueKind.Number, 16,
                        ReportAlignment.Center, isSummable: true),
                    new("income", "وارد", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true),
                    new("expense", "صادر", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true),
                    new("transfer", "تحويلات", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var group in result.Rows
                         .GroupBy(r => (r.Category, r.Direction))
                         .OrderBy(g => g.Key.Direction).ThenBy(g => g.Key.Category))
            {
                decimal total = group.Sum(r => r.Amount);
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(group.Key.Category),
                    ReportValue.FromText(group.Key.Direction),
                    ReportValue.FromNumber(group.Count()),
                    group.Key.Direction == IncomeLabel
                        ? ReportValue.FromMoney(total) : ReportValue.Empty,
                    group.Key.Direction == ExpenseLabel
                        ? ReportValue.FromMoney(total) : ReportValue.Empty,
                    group.Key.Direction == TransferLabel
                        ? ReportValue.FromMoney(total) : ReportValue.Empty));
            }
            if (result.Rows.Count > 0)
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            return table;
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
                $"الرصيد الافتتاحي والجاري والختامي بتعريف: {BalanceLabel(filters)}. " +
                $"الافتتاحي من كل الحركات المطابقة لنفس الفلاتر قبل {DateText(from)}، " +
                "والجاري يبدأ منه ويتحرك مع كل حركة؛ وعند اختيار حساب بعينه فهو رصيد " +
                "ذلك الحساب الحقيقي (داخل − خارج) لا مجموع حسب نوع الحركة."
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
