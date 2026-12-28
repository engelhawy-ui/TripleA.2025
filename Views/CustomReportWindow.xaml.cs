using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Navigation;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew.Views
{
    public partial class CustomReportWindowContent : ReportsAdminContentBase, INotifyPropertyChanged
    {
        private void BackToReportsCenter_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.ReportsCenter);
        }

        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home);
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
                AppDialogs.Show(ArabicError.Format("تحميل قوالب التقارير", ex),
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
                AppDialogs.Show("اختر قالبًا محفوظًا من القائمة أولًا.",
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
                AppDialogs.Show("اكتب اسمًا للقالب أولًا حتى يمكن استدعاؤه به لاحقًا.",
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
                AppDialogs.Show(replaced
                        ? $"تم استبدال قالب «{name}» بالفلاتر الحالية."
                        : $"تم حفظ قالب «{name}». استدعِه لاحقًا من قائمة القوالب المحفوظة.",
                    "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(ArabicError.Format("حفظ قالب التقرير", ex),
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
                AppDialogs.Show("اختر القالب المراد حذفه من القائمة أولًا.",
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
                    AppDialogs.Show($"تم حذف قالب «{template.Name}».",
                        "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    LoadTemplates();
                    AppDialogs.Show("لم يعد هذا القالب موجودًا — حُدّثت القائمة.",
                        "قوالب التقارير", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                AppDialogs.Show(ArabicError.Format("حذف قالب التقرير", ex),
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
                AppDialogs.Show("الرجاء تحديد تاريخي بداية الفترة ونهايتها أولًا.",
                    "فترة غير مكتملة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            var from = FromDateDatePicker.SelectedDate.Value.Date;
            var to = ToDateDatePicker.SelectedDate.Value.Date;
            if (from > to)
            {
                AppDialogs.Show(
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
                AppDialogs.Show(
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
                    AppDialogs.Show(result.Rows.Count == 0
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
}
