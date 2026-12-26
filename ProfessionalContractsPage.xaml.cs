using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.SiteManagement;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using WpfTextAlignment = System.Windows.TextAlignment;
using WpfParagraph = System.Windows.Documents.Paragraph;

namespace SimpleAccountingAppNew
{
    public partial class ProfessionalContractsPage : UserControl
    {
        private readonly HomePage? _homePage;
        public ObservableCollection<ProfessionalContractRow> Contracts { get; } = new();
        // كل العقود المحملة؛ Contracts المعروضة هي المفلترة بخانة البحث (بند 11)
        private readonly List<ProfessionalContractRow> _allContracts = new();
        // عقد يُحدَّد عند أول تحميل (من البحث الشامل) — بالمصدر مع
        // المعرف لأن معرفات عقود الترخيص والإشراف تتكرر بين الجدولين
        private int? _preselectedContractId;
        // نطاق عميل من رابط عميق: القائمة مقيدة بعقود هذا العميل
        // حتى يمسح المستخدم البحث (زر «مسح» يلغي النطاق أيضًا)
        private int? _clientScopeId;
        private readonly GlobalSearchContractSource? _preselectedContractSource;
        // إلغاء التحميل عند مغادرة الصفحة: التحميل استعلامات متتابعة
        // (ملخص أتعاب لكل عقد إشراف) قد تطول، واكتمالها بعد إغلاق
        // النافذة كان يلمس الواجهة المغلقة ويعرض خطأها للمستخدم.
        private CancellationTokenSource? _loadCts;
        // كتم حدث خانة «إظهار المؤرشفة» حين يضبطها الكود نفسه
        // (فتح عقد مؤرشف من البحث الشامل) حتى لا تتكرر الفلترة
        private bool _suppressArchivedToggle;

        public ProfessionalContractsPage()
            : this(null)
        {
        }

        public ProfessionalContractsPage(HomePage? homePage)
            : this(homePage, null, null)
        {
        }

        public ProfessionalContractsPage(HomePage? homePage,
            int? preselectedContractId,
            GlobalSearchContractSource? preselectedContractSource)
            : this(homePage, preselectedContractId,
                   preselectedContractSource, null)
        {
        }

        /// <summary>
        /// مدخل Shell/الرابط العميق بلا مرجع للرئيسية: عقد محدد
        /// بالمعرف+المصدر، و/أو تقييد القائمة بعقود عميل واحد.
        /// </summary>
        public ProfessionalContractsPage(
            int? preselectedContractId,
            GlobalSearchContractSource? preselectedContractSource,
            int? clientScopeId)
            : this(null, preselectedContractId,
                   preselectedContractSource, clientScopeId)
        {
        }

        private ProfessionalContractsPage(HomePage? homePage,
            int? preselectedContractId,
            GlobalSearchContractSource? preselectedContractSource,
            int? clientScopeId)
        {
            InitializeComponent();
            _homePage = homePage;
            _preselectedContractId = preselectedContractId;
            _preselectedContractSource = preselectedContractSource;
            _clientScopeId = clientScopeId;
            ContractsDataGrid.ItemsSource = Contracts;
            Loaded += async (_, _) => await LoadContractsAsync();
            Unloaded += (_, _) =>
            {
                // إلغاء فقط بلا Dispose: التحميل الجاري ما زال
                // ممسكًا بالرمز، والتخلص منه تحته قد يرمي بدوره
                _loadCts?.Cancel();
                _loadCts = null;
            };
        }

        private async Task LoadContractsAsync()
        {
            // تحميل جديد يلغي سابقه حتى لا يتسابق تحديثان على الواجهة
            _loadCts?.Cancel();
            _loadCts = new CancellationTokenSource();
            CancellationToken token = _loadCts.Token;
            try
            {
                using (var context = new AppDbContext())
                {
                    var supervisionContracts = await context.ProfessionalSupervisionContracts
                        .AsNoTracking()
                        .Select(c => new
                        {
                            c.ID,
                            c.ClientId,
                            c.ContractNumber,
                            c.ContractDate,
                            ClientName = c.Client == null ? string.Empty : c.Client.OwnerName,
                            c.TotalFees,
                            c.FeesType,
                            c.FeesPercentage,
                            c.ContractKind,
                            c.IsArchived,
                            c.Notes
                        })
                        .ToListAsync(token);

                    // ملخصات أتعاب الإشراف الحية من سجل الاستحقاق (v1.3.00) — بدل عرض «غير محسوبة»
                    var feeService = new SimpleAccountingAppNew.Services.SiteManagement.SupervisionFeeService(context);
                    var feeSummaries = new System.Collections.Generic.Dictionary<int, SimpleAccountingAppNew.Services.SiteManagement.SupervisionFeeSummary>();
                    foreach (var sc in supervisionContracts)
                    {
                        token.ThrowIfCancellationRequested();
                        try { feeSummaries[sc.ID] = await feeService.GetContractFeeSummaryAsync(sc.ID); }
                        catch (OperationCanceledException) { throw; }
                        catch { /* عقد بلا بيانات أتعاب بعد — يُعرض المتفق عليه فقط */ }
                    }

                    var licenseContracts = await context.ProfessionalLicenseContracts
                        .AsNoTracking()
                        .Select(c => new
                        {
                            c.ID,
                            c.ClientId,
                            c.ContractNumber,
                            c.ContractDate,
                            ClientName = c.Client == null ? string.Empty : c.Client.OwnerName,
                            c.TotalFees,
                            c.DownPaymentAmount,
                            c.DownPaymentTransactionId,
                            c.IsArchived,
                            c.Notes
                        })
                        .ToListAsync(token);

                    // باقي أتعاب عقود الترخيص ظاهرًا (بند 18) بنفس
                    // تعريف التنبيهات: محصّل مرتبط صراحة + دفعة أولى
                    // غير مسجلة، والباقي = الإجمالي − المحصّل.
                    var licenseDownTxIds = licenseContracts
                        .Where(c => c.DownPaymentTransactionId.HasValue)
                        .Select(c => c.DownPaymentTransactionId!.Value).ToHashSet();
                    var licenseContractIds = licenseContracts.Select(c => c.ID).ToHashSet();
                    var licenseIncome = await context.Transactions
                        .AsNoTracking()
                        .Where(t => t.Type == TransactionType.Income &&
                                    ((t.ProfessionalLicenseContractId.HasValue &&
                                      licenseContractIds.Contains(t.ProfessionalLicenseContractId.Value)) ||
                                     licenseDownTxIds.Contains(t.ID)))
                        .Select(t => new { t.ID, t.ProfessionalLicenseContractId, t.Amount })
                        .ToListAsync(token);

                    // غادر المستخدم أثناء التحميل: لا لمس للواجهة المغلقة
                    token.ThrowIfCancellationRequested();
                    Contracts.Clear();
                    foreach (var contract in supervisionContracts)
                    {
                        feeSummaries.TryGetValue(contract.ID, out var summary);
                        string feesDisplay;
                        if (contract.FeesType == "نسبة مئوية")
                        {
                            feesDisplay = summary != null
                                ? $"{contract.FeesPercentage:N2}% — مستحق حتى الآن: {summary.AccruedFees:N2} | محصّل: {summary.CollectedFees:N2} | متبقٍ: {summary.RemainingFees:N2}"
                                : $"{contract.FeesPercentage:N2}% — مستحق حتى الآن: 0.00";
                        }
                        else if (contract.FeesType == "خدمة")
                        {
                            feesDisplay = summary != null
                                ? $"{contract.TotalFees?.ToString("N2") ?? "—"} (خدمة) — محصّل: {summary.CollectedFees:N2} | متبقٍ: {summary.RemainingFees:N2} | مدفوع نيابةً: {summary.RecoverablePaid:N2}"
                                : contract.TotalFees?.ToString("N2") ?? "—";
                        }
                        else
                        {
                            feesDisplay = summary != null
                                ? $"{contract.TotalFees?.ToString("N2") ?? "—"} — مستحق: {summary.AccruedFees:N2} | محصّل: {summary.CollectedFees:N2} | متبقٍ: {summary.RemainingFees:N2}"
                                : contract.TotalFees?.ToString("N2") ?? "—";
                        }

                        Contracts.Add(new ProfessionalContractRow
                        {
                            ID = contract.ID,
                            ClientId = contract.ClientId,
                            Source = GlobalSearchContractSource.Supervision,
                            ContractType = "عقد إشراف هندسي",
                            ContractNumber = contract.ContractNumber,
                            ContractDate = contract.ContractDate,
                            ClientName = contract.ClientName,
                            // المؤرشف موسوم صراحة حين يُظهَر بخيار
                            // «إظهار المؤرشفة» حتى لا يُقرأ مستحقه
                            // التاريخي كمستحق قائم
                            FeesDisplay = contract.IsArchived
                                ? "مؤرشف — " + feesDisplay
                                : feesDisplay,
                            IsArchived = contract.IsArchived,
                            Notes = contract.Notes
                        });
                    }
                    foreach (var contract in licenseContracts)
                    {
                        decimal linked = licenseIncome
                            .Where(t => t.ProfessionalLicenseContractId == contract.ID ||
                                        (contract.DownPaymentTransactionId.HasValue &&
                                         t.ID == contract.DownPaymentTransactionId.Value))
                            .Sum(t => t.Amount);
                        decimal collected = SimpleAccountingAppNew.Services.LicenseFeesLogic.Collected(
                            contract.DownPaymentAmount, contract.DownPaymentTransactionId, linked);
                        decimal remaining = contract.TotalFees - collected;
                        string licenseFeesDisplay = remaining > 0
                            ? $"{contract.TotalFees:N2} — محصّل: {collected:N2} | باقي مستحق: {remaining:N2}"
                            : $"{contract.TotalFees:N2} — محصّل بالكامل";
                        Contracts.Add(new ProfessionalContractRow
                        {
                            ID = contract.ID,
                            ClientId = contract.ClientId,
                            Source = GlobalSearchContractSource.License,
                            ContractType = "عقد تراخيص ورسومات",
                            ContractNumber = contract.ContractNumber,
                            ContractDate = contract.ContractDate,
                            ClientName = contract.ClientName,
                            FeesDisplay = contract.IsArchived
                                ? "مؤرشف — " + licenseFeesDisplay
                                : licenseFeesDisplay,
                            IsArchived = contract.IsArchived,
                            Notes = contract.Notes
                        });
                    }

                    var orderedContracts = Contracts.OrderByDescending(c => c.ContractDate).ToList();
                    _allContracts.Clear();
                    _allContracts.AddRange(orderedContracts);
                }

                // الفلترة والتحديد والعدّاد من نقطة واحدة؛ إعادة التحميل
                // بلا عقد محدد مسبقًا تلغي التحديد فلا تبقى أزرار مفعّلة
                // على عقد غير محدد
                if (!token.IsCancellationRequested)
                    ApplyContractSearch();
            }
            catch (OperationCanceledException)
            {
                // إلغاء مقصود عند المغادرة/تحميل أحدث — لا رسالة
            }
            catch (Exception ex)
            {
                // خطأ بعد المغادرة يُسجَّل ولا يطارد المستخدم بحوار
                // عن صفحة تركها؛ وهو على الصفحة يُعرض كما كان.
                if (token.IsCancellationRequested || !IsLoaded)
                    App.LogException(ex, "ProfessionalContractsPage.Load");
                else
                    MessageBox.Show($"خطأ في تحميل العقود: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // خانة بحث موحدة لقائمة العقود (بند 11): فلترة فورية بنفس
        // مطابقة البحث الشامل (تطبيع عربي) وعدّاد «X نتيجة» وزر مسح.
        private static IEnumerable<string?> ContractSearchFields(ProfessionalContractRow row) =>
            new[]
            {
                row.ContractNumber,
                row.ClientName,
                row.ContractType,
                row.ContractDate.ToString("dd/MM/yyyy"),
                row.ContractDate.ToString("yyyy-MM-dd"),
                row.ContractDate.ToString("yyyy/MM/dd"),
                row.FeesDisplay,
                row.IsArchived ? "مؤرشف" : null,
                row.Notes
            };

        private void ApplyContractSearch()
        {
            var previouslySelected = ContractsDataGrid.SelectedItem as ProfessionalContractRow;

            // عقد محدد مسبقًا من البحث الشامل وهو مؤرشف: يُظهَر
            // بخيار «إظهار المؤرشفة» تلقائيًا حتى يُحدَّد فعلًا
            // بدل فتح الصفحة بلا تحديد صامت
            if (_preselectedContractId.HasValue
                && ShowArchivedCheckBox?.IsChecked != true
                && _allContracts.Any(r => r.IsArchived
                    && r.ID == _preselectedContractId.Value
                    && (!_preselectedContractSource.HasValue
                        || r.Source == _preselectedContractSource.Value)))
            {
                _suppressArchivedToggle = true;
                try { ShowArchivedCheckBox!.IsChecked = true; }
                finally { _suppressArchivedToggle = false; }
            }

            // المؤرشفة خارج القائمة افتراضيًا (نمط «إظهار
            // المؤرشفة» في متابعة المواقع)؛ البحث والعدّاد على
            // المعروض نفسه لا على الكل
            bool showArchived = ShowArchivedCheckBox?.IsChecked == true;
            var universe = _allContracts
                .Where(r => showArchived || !r.IsArchived)
                .Where(r => !_clientScopeId.HasValue
                            || r.ClientId == _clientScopeId.Value)
                .ToList();
            var filtered = universe
                .Where(r => GlobalSearchService.MatchesListQuery(
                    ContractSearchFields(r), ContractSearchBox?.Text))
                .ToList();
            Contracts.Clear();
            foreach (var row in filtered)
                Contracts.Add(row);
            if (ContractSearchCountText != null)
                ContractSearchCountText.Text = GlobalSearchService.ResultCountText(
                    filtered.Count, universe.Count);

            ProfessionalContractRow? toSelect = null;
            if (_preselectedContractId.HasValue)
            {
                toSelect = filtered.FirstOrDefault(r =>
                    r.ID == _preselectedContractId.Value
                    && (!_preselectedContractSource.HasValue
                        || r.Source == _preselectedContractSource.Value));
                _preselectedContractId = null; // مرة واحدة عند أول تحميل
            }
            else if (previouslySelected != null && filtered.Contains(previouslySelected))
            {
                toSelect = previouslySelected;
            }
            ContractsDataGrid.SelectedItem = toSelect;
            if (toSelect != null)
                ContractsDataGrid.ScrollIntoView(toSelect);
            UpdateActionButtons(toSelect);
        }

        private void ContractSearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
            ApplyContractSearch();

        private void ClearContractSearchButton_Click(object sender, RoutedEventArgs e)
        {
            // المسح يلغي أيضًا نطاق العميل القادم من رابط عميق
            _clientScopeId = null;
            if (string.IsNullOrEmpty(ContractSearchBox.Text))
                ApplyContractSearch(); // لا TextChanged عند مسح فارغ
            else
                ContractSearchBox.Clear(); // يطلق TextChanged فيعيد القائمة كاملة
            ContractSearchBox.Focus();
        }

        private void ShowArchivedCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (!_suppressArchivedToggle)
                ApplyContractSearch();
        }

        private async void SupervisionContract_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                SupervisionContractForm form = new SupervisionContractForm();
                form.Owner = Window.GetWindow(this);
                if (form.ShowDialog() == true)
                {
                    await LoadContractsAsync();
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فتح عقد إشراف جديد", ex.InnerException ?? ex);
            }
        }

        private async void LicenseContract_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                LicenseContractForm form = new LicenseContractForm();
                form.Owner = Window.GetWindow(this);
                if (form.ShowDialog() == true)
                {
                    await LoadContractsAsync();
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فتح عقد تراخيص جديد", ex.InnerException ?? ex);
            }
        }

        // بطاقتا نوع العقد بلوحة المفاتيح: Enter/Space كالنقر
        private void SupervisionContractCard_KeyDown(object sender,
            System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key is System.Windows.Input.Key.Enter
                or System.Windows.Input.Key.Space)
            {
                e.Handled = true;
                SupervisionContract_Click(sender, e);
            }
        }

        private void LicenseContractCard_KeyDown(object sender,
            System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key is System.Windows.Input.Key.Enter
                or System.Windows.Input.Key.Space)
            {
                e.Handled = true;
                LicenseContract_Click(sender, e);
            }
        }

        private async void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await LoadContractsAsync();
        }

        // ===================== مصروفات الخدمة وربط دفعات الأتعاب [W3] =====================

        private void ContractsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateActionButtons(ContractsDataGrid.SelectedItem as ProfessionalContractRow);
        }

        /// <summary>
        /// تفعيل/تعطيل أزرار الإجراءات حسب التحديد، مع تحديث التلميحات
        /// التوضيحية لزري مصروفات الخدمة وربط دفعة أتعاب: الفائدة دائمًا،
        /// وسبب التعطيل صراحة عند التعطيل (التلميح يظهر حتى والزر معطّل
        /// بفضل ToolTipService.ShowOnDisabled في XAML).
        /// </summary>
        private void UpdateActionButtons(ProfessionalContractRow? selected)
        {
            bool hasSelection = selected != null;
            // الطباعة والتصدير (والحذف بقواعده) تبقى للمؤرشف:
            // تاريخه قابل للعرض والمخرجات وهو مغلق تشغيليًا
            foreach (var button in new[] { PrintButton, ExportWordButton, ExportPdfButton, DeleteButton })
            {
                if (button == null) continue;
                button.IsEnabled = hasSelection;
                button.ToolTip = hasSelection
                    ? null
                    : "اختر عقدًا من الجدول أولًا لتفعيل هذا الزر.";
            }

            // التعديل وحده يُعطَّل للمؤرشف كزرَّي مصروفات الخدمة
            // وربط الدفعة: لا تعديل (مالي أو غيره) ولا مزامنة قيد
            // دفعة أولى على عقد مغلق، وإلغاء الأرشفة الصريح هو
            // الطريق الوحيد لإعادته للقائمة والتنبيهات والمستحقات
            if (EditButton != null)
            {
                EditButton.IsEnabled = hasSelection && !selected!.IsArchived;
                EditButton.ToolTip = selected == null
                    ? "اختر عقدًا من الجدول أولًا لتفعيل هذا الزر."
                    : selected.IsArchived
                        ? $"الزر معطّل لأن العقد {selected.ContractNumber} مؤرشف — " +
                          "ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لتعديله. " +
                          "الطباعة والتصدير متاحان وهو مؤرشف."
                        : null;
            }

            if (ArchiveButton != null)
            {
                ArchiveButton.IsEnabled = hasSelection;
                ArchiveButton.Content = selected?.IsArchived == true
                    ? "إلغاء الأرشفة"
                    : "أرشفة";
                ArchiveButton.ToolTip = selected == null
                    ? "اختر عقدًا من الجدول أولًا لتفعيل هذا الزر."
                    : selected.IsArchived
                        ? $"إلغاء أرشفة العقد {selected.ContractNumber} وإعادته للقائمة والتنبيهات والمستحقات المعروضة."
                        : $"أرشفة العقد {selected.ContractNumber}: يختفي من القائمة والتنبيهات والمستحقات المعروضة دون حذف أي سجل أو قيد، ويمكن إظهاره بخيار «إظهار المؤرشفة» وإلغاء أرشفته.";
            }

            const string serviceBenefit =
                "مصروفات الخدمة: تسجيل ومتابعة مصروفات تنفيذ خدمة عقد التراخيص والرسومات " +
                "(رسوم حكومية، طباعة، مشتريات…)، ومنها ما دفعه المكتب نيابةً عن العميل ويُسترد منه.";
            if (ServiceExpensesButton != null)
            {
                ServiceExpensesButton.IsEnabled = selected?.ContractType == "عقد تراخيص ورسومات"
                    && !selected.IsArchived;
                ServiceExpensesButton.ToolTip = MakeToolTip(
                    selected == null
                        ? serviceBenefit + " الزر معطّل الآن: اختر عقد تراخيص ورسومات من الجدول أولًا."
                        : selected.IsArchived
                            ? serviceBenefit + " الزر معطّل لأن العقد المحدد مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لتسجيل مصروفات جديدة عليه."
                            : selected.ContractType == "عقد تراخيص ورسومات"
                                ? serviceBenefit + $" اضغط لفتح مصروفات العقد {selected.ContractNumber}."
                                : serviceBenefit + " الزر معطّل لأن العقد المحدد عقد إشراف هندسي — " +
                                  "مصروفات عقود الإشراف تُدار من مشروع الموقع، وهذا الزر لعقود التراخيص والرسومات فقط. " +
                                  "اختر عقد تراخيص ورسومات لتفعيله.");
            }

            const string linkBenefit =
                "ربط دفعة أتعاب: ربط دفعة محصّلة من العميل بعقد الإشراف المحدد وتخصيصها أتعابًا " +
                "أو استردادًا لمبالغ دُفعت نيابةً عنه، فيُحدَّث المحصّل والمتبقي على العقد دون إنشاء معاملة جديدة.";
            if (LinkCollectionButton != null)
            {
                LinkCollectionButton.IsEnabled = selected?.ContractType == "عقد إشراف هندسي"
                    && !selected.IsArchived;
                LinkCollectionButton.ToolTip = MakeToolTip(
                    selected == null
                        ? linkBenefit + " الزر معطّل الآن: اختر عقد إشراف هندسي من الجدول أولًا."
                        : selected.IsArchived
                            ? linkBenefit + " الزر معطّل لأن العقد المحدد مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لربط دفعات جديدة به."
                            : selected.ContractType == "عقد إشراف هندسي"
                                ? linkBenefit + $" اضغط لربط دفعة بالعقد {selected.ContractNumber}."
                                : linkBenefit + " الزر معطّل لأن العقد المحدد عقد تراخيص ورسومات — " +
                                  "ربط دفعات الأتعاب لعقود الإشراف الهندسي فقط. اختر عقد إشراف هندسي لتفعيله.");
            }
        }

        private static ToolTip MakeToolTip(string text) => new ToolTip
        {
            Content = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 340
            }
        };

        private async void ServiceExpensesButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract
                || selectedContract.ContractType != "عقد تراخيص ورسومات")
            {
                MessageBox.Show("الرجاء اختيار عقد تراخيص ورسومات أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selectedContract.IsArchived)
            {
                MessageBox.Show("هذا العقد مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لتسجيل مصروفات جديدة عليه.", "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var window = new ServiceExpensesWindow(selectedContract.ID, selectedContract.ContractNumber)
            {
                Owner = Window.GetWindow(this)
            };
            window.ShowDialog();
            await LoadContractsAsync();
        }

        private async void LinkCollectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract
                || selectedContract.ContractType != "عقد إشراف هندسي")
            {
                MessageBox.Show("الرجاء اختيار عقد إشراف هندسي أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (selectedContract.IsArchived)
            {
                MessageBox.Show("هذا العقد مؤرشف — ألغِ أرشفته أولًا من زر «إلغاء الأرشفة» لربط دفعات جديدة به.", "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var window = new LinkCollectionWindow(selectedContract.ID)
            {
                Owner = Window.GetWindow(this)
            };
            window.ShowDialog();
            // تحديث الملخصات الحية بعد أي ربط جديد
            await LoadContractsAsync();
        }

        private async void EditButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
                {
                    MessageBox.Show("الرجاء اختيار عقد للتعديل", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                // النقر المزدوج يصل هنا رغم تعطيل الزر للمؤرشف
                if (selectedContract.IsArchived)
                {
                    MessageBox.Show(
                        ContractArchiveService.ArchivedEditBlockedMessage(
                            selectedContract.ContractNumber),
                        "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (selectedContract.ContractType == "عقد إشراف هندسي")
                {
                    var form = new SupervisionContractForm(selectedContract.ID) { Owner = Window.GetWindow(this) };
                    if (form.ShowDialog() == true)
                    {
                        await LoadContractsAsync();
                    }
                }
                else if (selectedContract.ContractType == "عقد تراخيص ورسومات")
                {
                    var form = new LicenseContractForm(selectedContract.ID) { Owner = Window.GetWindow(this) };
                    if (form.ShowDialog() == true)
                    {
                        await LoadContractsAsync();
                    }
                }
                else
                {
                    MessageBox.Show("نوع العقد غير معروف.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فتح العقد للتعديل", ex.InnerException ?? ex);
            }
        }

        private void ContractsDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // النقر المزدوج على صف فقط — لا على الترويسة أو شريط التمرير
            if (e.OriginalSource is System.Windows.DependencyObject source &&
                ItemsControl.ContainerFromElement(ContractsDataGrid, source) is DataGridRow &&
                ContractsDataGrid.SelectedItem is ProfessionalContractRow)
                EditButton_Click(sender, e);
        }

        // أرشفة العقد المحدد أو إلغاؤها: إغلاق تشغيلي يخرجه من
        // القائمة الافتراضية والتنبيهات والمستحقات المعروضة دون
        // حذف سجل الاستحقاق أو أي قيد قائم — وهو البديل الحقيقي
        // الذي تشير إليه رسالة منع حذف عقد له حركة مالية.
        private async void ArchiveButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit,
                    Window.GetWindow(this)))
                return;
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                MessageBox.Show("الرجاء اختيار عقد أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool unarchive = selectedContract.IsArchived;

            // تحذير صريح إن كان عقد الإشراف مرتبطًا بمشروع موقع
            // نشط: الأرشفة إخفاء تشغيلي لا إيقاف لاحتساب أتعاب
            // جديدة من نشاط المشروع القائم، فلا يفاجأ المستخدم
            string activeProjectWarning = string.Empty;
            if (!unarchive
                && selectedContract.Source == GlobalSearchContractSource.Supervision)
            {
                try
                {
                    using var checkContext = new AppDbContext();
                    int activeProjects = await checkContext.SiteProjects
                        .CountAsync(p => p.SupervisionContractId == selectedContract.ID
                            && !p.IsArchived);
                    if (activeProjects > 0)
                        activeProjectWarning =
                            $"\nتنبيه: العقد مرتبط بـ {activeProjects} مشروع موقع غير مؤرشف؛ " +
                            "الأرشفة لا توقف احتساب أتعاب جديدة من نشاط ذلك المشروع، " +
                            "بل تخفي العقد من القائمة والتنبيهات والمستحقات المعروضة فقط.";
                }
                catch
                {
                    // فشل الفحص لا يمنع الأرشفة نفسها
                }
            }

            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                unarchive
                    ? $"إلغاء أرشفة {selectedContract.ContractType} رقم {selectedContract.ContractNumber} " +
                      $"للعميل «{selectedContract.ClientName}» وإعادته للقائمة والتنبيهات والمستحقات المعروضة؟"
                    : $"أرشفة {selectedContract.ContractType} رقم {selectedContract.ContractNumber} " +
                      $"للعميل «{selectedContract.ClientName}»؟\n" +
                      "سيختفي من قائمة العقود ومن التنبيهات والمستحقات المعروضة، " +
                      "دون حذف سجل الاستحقاق أو أي قيد مالي قائم ودون تغيير رصيد العميل. " +
                      "يمكن إظهاره لاحقًا بخيار «إظهار المؤرشفة» وإلغاء أرشفته." +
                      activeProjectWarning,
                unarchive ? "تأكيد إلغاء الأرشفة" : "تأكيد الأرشفة",
                yesText: unarchive ? "نعم، ألغِ الأرشفة" : "نعم، أرشف");
            if (!result)
                return;

            try
            {
                using (var context = new AppDbContext())
                {
                    bool done = await ContractArchiveService.SetArchivedAsync(
                        context,
                        selectedContract.Source == GlobalSearchContractSource.Supervision
                            ? ProfessionalContractKind.Supervision
                            : ProfessionalContractKind.License,
                        selectedContract.ID,
                        archived: !unarchive);
                    if (!done)
                    {
                        MessageBox.Show("تعذر العثور على العقد المحدد — حدّث القائمة وحاول من جديد.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                MessageBox.Show(
                    unarchive
                        ? $"تم إلغاء أرشفة العقد {selectedContract.ContractNumber} بنجاح."
                        : $"تم أرشفة العقد {selectedContract.ContractNumber} بنجاح — لن يظهر في التنبيهات أو المستحقات المعروضة، وسجلاته وقيوده كما هي.",
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadContractsAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في {(unarchive ? "إلغاء الأرشفة" : "الأرشفة")}: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete,
                    Window.GetWindow(this)))
                return;
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                MessageBox.Show("الرجاء اختيار عقد للحذف", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف {selectedContract.ContractType} رقم {selectedContract.ContractNumber} " + $"للعميل «{selectedContract.ClientName}» بتاريخ {selectedContract.ContractDate:yyyy-MM-dd}؟", "تأكيد الحذف", yesText: "نعم، احذف");

            if (result)
            {
                try
                {
                    using (var context = new AppDbContext())
                    {
                        // قواعد الحذف موحدة في الخدمة: إشراف بلا
                        // حركة يُحذف نظيفًا بشروطه وبنوده بمعاملة
                        // واحدة، وترخيص بدفعات مرتبطة يُمنع برسالة
                        var deletion = selectedContract.Source == GlobalSearchContractSource.Supervision
                            ? await ContractDeletionService.DeleteSupervisionContractAsync(
                                context, selectedContract.ID)
                            : await ContractDeletionService.DeleteLicenseContractAsync(
                                context, selectedContract.ID);
                        if (!deletion.Deleted)
                        {
                            MessageBox.Show(deletion.BlockedMessage,
                                "الحذف ممنوع", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                    }

                    MessageBox.Show("تم حذف العقد بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    await LoadContractsAsync();
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "حذف العقد", ex.InnerException ?? ex);
                }
            }
        }

        // ===================== إخراج العقد: مصدر نص واحد لكل الصيغ =====================
        // الطباعة/المعاينة (نافذة الطباعة الموحدة بمعاينة FlowDocument
        // من الفقرات نفسها) وWord وPDF تُبنى كلها من قائمة الفقرات
        // نفسها التي ينتجها ProfessionalContractDocumentBuilder،
        // فلا توجد نسخ نصوص متوازية تختلف بين صيغة وأخرى. قبل أي إخراج
        // يعمل حارس الحقول الإلزامية: عقد ناقص الحقول الجوهرية يُمنع من
        // الإخراج برسالة تسمي الحقول الناقصة (قرار موثق في الباني).

        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            var built = await BuildSelectedContractAsync("للطباعة");
            if (built == null) return;

            var paragraphs = built.Value.Paragraphs;

            // مستند نواة بنفس فقرات العقد حرفيًا (قسم نصي واحد، بلا
            // تذييل مضاف) لحفظ HTML/Excel من نافذة الطباعة؛ المعاينة
            // والطباعة من ToFlowDocument كما كانت، وحفظ PDF بكاتب
            // العقد نفسه WritePdf — فلا يتغير نص العقد في أي صيغة.
            // نص العقد أسود أصلًا، فوضع الألوان/الأبيض والأسود لا
            // يغيّر المعاينة ولا PDF.
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    ReportType = "عقد",
                    Title = built.Value.Title,
                    EntityCode = built.Value.ContractNumber
                },
                Sections = new List<ReportSection>
                {
                    new TextSection
                    {
                        Title = "نص العقد",
                        Paragraphs = paragraphs.Select(p => p.Text).ToList()
                    }
                },
                FooterText = string.Empty
            };

            // سياقا التدقيق كما في إخراج العقد القائم: Print للطباعة
            // وExport للحفظ، بنوع «عقد» وعنوان المعاينة ورقم العقد
            // مرجعًا (كسياقي Word/PDF في هذه الصفحة).
            ExportAuditContext AuditContext(ExportAuditAction action) => new(
                action, "عقد", built.Value.Title,
                reference: built.Value.ContractNumber);

            var window = new Views.PrintPreviewWindow(
                document,
                AuditContext(ExportAuditAction.Print),
                AuditContext(ExportAuditAction.Export),
                _ => ProfessionalContractDocumentBuilder.ToFlowDocument(paragraphs),
                customPdfSave: async (_, path) =>
                {
                    // كتابة ذرية: مؤقت في نفس المجلد ثم نقل فوق الهدف.
                    var directory = Path.GetDirectoryName(
                        Path.GetFullPath(path))!;
                    var tempPath = Path.Combine(directory,
                        $".{Path.GetFileNameWithoutExtension(path)}." +
                        $"{Guid.NewGuid():N}.tmp");
                    try
                    {
                        await Task.Run(() =>
                        {
                            Directory.CreateDirectory(directory);
                            using var stream = new FileStream(tempPath,
                                FileMode.Create, FileAccess.Write);
                            ProfessionalContractDocumentBuilder.WritePdf(
                                paragraphs, stream);
                        });
                        File.Move(tempPath, path, overwrite: true);
                    }
                    catch
                    {
                        try
                        {
                            if (File.Exists(tempPath)) File.Delete(tempPath);
                        }
                        catch { /* مؤقت يتيم أفضل من إخفاء الخطأ الأصلي */ }
                        throw;
                    }
                },
                title: built.Value.Title,
                initialSaveDirectory: ClientContractFileService.EnsureClientFolder(
                    built.Value.ClientName, built.Value.ClientCode),
                suggestedSaveBaseName: Path.GetFileNameWithoutExtension(
                    ClientContractFileService.ContractFileName(
                        built.Value.ContractNumber, built.Value.ContractType,
                        built.Value.ContractDate, "pdf")));
            var owner = Window.GetWindow(this);
            if (owner != null)
                window.Owner = owner;
            window.ShowDialog();
        }

        private async void ExportWordButton_Click(object sender, RoutedEventArgs e)
        {
            // تصدير Word مباشر لا يمر بـExportService — حارس موضعي
            if (!PermissionService.RequireOrWarn(AppPermission.Export,
                    Window.GetWindow(this)))
                return;
            var built = await BuildSelectedContractAsync("للتصدير");
            if (built == null) return;

            // حفظ تلقائي في مجلد ملف العميل بلا حوار (v02.18.05)
            string savePath;
            try
            {
                savePath = ClientContractFileService.ResolveContractSavePath(
                    built.Value.ClientName, built.Value.ContractNumber,
                    built.Value.ContractType, built.Value.ContractDate, "docx",
                    built.Value.ClientCode);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذّر تجهيز مجلد ملف العميل لحفظ العقد: {ex.Message}\n" +
                    "راجع «مسار حفظ ملفات العملاء» في الإعدادات.",
                    "خطأ في الحفظ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                OpenXmlWordService.CreateRtlA4Document(
                    savePath,
                    ProfessionalContractDocumentBuilder.ToWordSpecs(built.Value.Paragraphs));
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "عقد", built.Value.Title,
                        reference: built.Value.ContractNumber),
                    ExportAuditOutcome.Success, "Word", savePath);
                MessageBox.Show($"حُفظ العقد في ملف العميل:\n{savePath}", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "عقد", built.Value.Title,
                        reference: built.Value.ContractNumber),
                    ExportAuditOutcome.Failure, "Word", savePath, error: ex.Message);
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void ExportPdfButton_Click(object sender, RoutedEventArgs e)
        {
            // تصدير PDF مباشر لا يمر بـExportService — حارس موضعي
            if (!PermissionService.RequireOrWarn(AppPermission.Export,
                    Window.GetWindow(this)))
                return;
            var built = await BuildSelectedContractAsync("للتصدير");
            if (built == null) return;

            // حفظ تلقائي في مجلد ملف العميل بلا حوار (v02.18.05)
            string savePath;
            try
            {
                savePath = ClientContractFileService.ResolveContractSavePath(
                    built.Value.ClientName, built.Value.ContractNumber,
                    built.Value.ContractType, built.Value.ContractDate, "pdf",
                    built.Value.ClientCode);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذّر تجهيز مجلد ملف العميل لحفظ العقد: {ex.Message}\n" +
                    "راجع «مسار حفظ ملفات العملاء» في الإعدادات.",
                    "خطأ في الحفظ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                using (var stream = new FileStream(savePath, FileMode.CreateNew, FileAccess.Write))
                {
                    ProfessionalContractDocumentBuilder.WritePdf(built.Value.Paragraphs, stream);
                }
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "عقد", built.Value.Title,
                        reference: built.Value.ContractNumber),
                    ExportAuditOutcome.Success, "Pdf", savePath);
                MessageBox.Show($"حُفظ العقد في ملف العميل:\n{savePath}", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ExportAuditRecorder.TryRecord(
                    new ExportAuditContext(ExportAuditAction.Export, "عقد", built.Value.Title,
                        reference: built.Value.ContractNumber),
                    ExportAuditOutcome.Failure, "Pdf", savePath, error: ex.Message);
                MessageBox.Show($"خطأ في التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// يحمّل العقد المحدد، يتحقق من اكتمال حقوله الإلزامية، ويبني
        /// فقراته من المصدر الواحد. يعيد null بعد عرض رسالة عربية عند
        /// غياب التحديد/العقد أو نقص حقول جوهرية — فلا يصل أي مخرَج
        /// (طباعة أو Word أو PDF) بنص ناقص صامتًا.
        /// </summary>
        private async Task<(IReadOnlyList<ContractParagraph> Paragraphs, string ContractNumber, string Title, string ClientName, string ContractType, DateTime ContractDate, string ClientCode)?>
            BuildSelectedContractAsync(string action)
        {
            if (ContractsDataGrid.SelectedItem is not ProfessionalContractRow selectedContract)
            {
                MessageBox.Show($"الرجاء اختيار عقد {action}", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            using (var context = new AppDbContext())
            {
                if (selectedContract.ContractType == "عقد إشراف هندسي")
                {
                    var contract = await context.ProfessionalSupervisionContracts
                        .AsNoTracking()
                        .Include(c => c.Client)
                        .Include(c => c.Engineer)
                        .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);

                    if (contract == null)
                    {
                        MessageBox.Show("تعذر العثور على العقد المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return null;
                    }

                    if (!EnsureComplete(ProfessionalContractDocumentBuilder.MissingSupervisionFields(contract)))
                        return null;

                    // بنود أتعاب النسبة النشطة تُذكر في بند الأتعاب
                    // بنسبها وأسسها كما هي محفوظة — لا النسبة
                    // العامة وحدها
                    var feeItems = await context.SupervisionFeeItems
                        .AsNoTracking()
                        .Where(i => i.SupervisionContractId == contract.ID && i.IsActive)
                        .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                        .ToListAsync();

                    return (ProfessionalContractDocumentBuilder.BuildSupervision(contract, feeItems),
                            contract.ContractNumber,
                            $"معاينة عقد إشراف {contract.ContractNumber}",
                            contract.Client?.OwnerName ?? string.Empty,
                            "عقد إشراف هندسي",
                            contract.ContractDate,
                            contract.Client?.ClientCode ?? string.Empty);
                }

                if (selectedContract.ContractType == "عقد تراخيص ورسومات")
                {
                    var contract = await context.ProfessionalLicenseContracts
                        .AsNoTracking()
                        .Include(c => c.Client)
                        .Include(c => c.Engineer)
                        .FirstOrDefaultAsync(c => c.ID == selectedContract.ID);

                    if (contract == null)
                    {
                        MessageBox.Show("تعذر العثور على العقد المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return null;
                    }

                    if (!EnsureComplete(ProfessionalContractDocumentBuilder.MissingLicenseFields(contract)))
                        return null;

                    return (ProfessionalContractDocumentBuilder.BuildLicense(contract),
                            contract.ContractNumber,
                            $"معاينة عقد تراخيص {contract.ContractNumber}",
                            contract.Client?.OwnerName ?? string.Empty,
                            "عقد تراخيص ورسومات",
                            contract.ContractDate,
                            contract.Client?.ClientCode ?? string.Empty);
                }

                MessageBox.Show("نوع العقد غير معروف.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
        }

        private static bool EnsureComplete(IReadOnlyList<string> missingFields)
        {
            if (missingFields.Count == 0) return true;

            MessageBox.Show(
                "لا يمكن إخراج العقد لأنه غير مكتمل.\n" +
                "الحقول الإلزامية الناقصة:\n" +
                string.Join("\n", missingFields.Select(f => $"• {f}")) +
                "\nأكملها من «تعديل» العقد ثم حاول مجددًا.",
                "العقد غير مكتمل", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private static string SanitizeFileName(string? name)
        {
            var cleaned = string.Join("_",
                (name ?? string.Empty).Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
            return cleaned.Length == 0 ? "عقد" : cleaned;
        }



        public sealed class ProfessionalContractRow
        {
            public int ID { get; init; }
            public int ClientId { get; init; }
            // مصدر العقد (ترخيص/إشراف) — المعرف وحده يتكرر بين الجدولين
            public GlobalSearchContractSource Source { get; init; }
            public string ContractType { get; init; } = string.Empty;
            public string ContractNumber { get; init; } = string.Empty;
            public DateTime ContractDate { get; init; }
            public string ClientName { get; init; } = string.Empty;
            public string FeesDisplay { get; init; } = string.Empty;
            public bool IsArchived { get; init; }
            public string Notes { get; init; } = string.Empty;
        }
    }

    /// <summary>نوع فقرة العقد — يحدد التنسيق فقط، لا النص.</summary>
    internal enum ContractParagraphKind
    {
        Title,
        Centered,
        Heading,
        Body,
        ListItem,
        Divider
    }

    /// <summary>فقرة عقد واحدة من المصدر النصي الواحد.</summary>
    internal sealed record ContractParagraph(
        string Text,
        ContractParagraphKind Kind = ContractParagraphKind.Body);

    /// <summary>
    /// المصدر النصي الواحد للعقود الاحترافية (إشراف/تراخيص): يبني قائمة
    /// فقرات واحدة من نموذج العقد، وتستهلكها المُخرِجات الثلاثة بنفس النص
    /// حرفيًا — المعاينة/الطباعة (FlowDocument RTL A4)، وWord
    /// (OpenXmlWordService، DocumentFormat.OpenXml MIT)، وPDF
    /// (ITextPdfBuilder، iTextSharp LGPL) — فلا نسخ نصوص متوازية.
    ///
    /// قرار الاكتمال (مرحلة 4): الحقول الجوهرية (الطرفان، موضوع العقد،
    /// نطاق/خدمات، الأتعاب، رقم/تاريخ العقد) إلزامية — نقصها يمنع أي
    /// إخراج برسالة تسميها، ولا يصل «بدون اسم» ولا ديباجة بتاريخ فارغ
    /// لأي مخرَج؛ الديباجة تحمل يوم وتاريخ العقد الفعليين. الحقول
    /// الاختيارية الفارغة تُحذف سطورها/مقاطعها من المستند بدل طباعتها
    /// فراغات صامتة أو «غير محدد». خطوط التوقيع/تاريخ التوقيع تبقى
    /// منقطة عمدًا لأنها تُملأ يدويًا عند التوقيع.
    ///
    /// الأرقام/التواريخ/الأكواد اللاتينية داخل النص العربي تُحاط بعلامة
    /// LRM (U+200E) في المصدر نفسه — كما يفعل ITextPdfBuilder.FixBidi
    /// داخل PDF — فتثبت باتجاه LTR في Word والطباعة أيضًا، ويبقى النص
    /// واحدًا في كل الصيغ (إحاطة PDF الإضافية حولها غير مؤذية بصريًا).
    /// </summary>
    internal static class ProfessionalContractDocumentBuilder
    {
        private const string DividerText =
            "════════════════════════════════════════════════════════════════";
        private const string SignatureLine = "........................";

        // ===================== حارس الحقول الإلزامية =====================

        public static IReadOnlyList<string> MissingSupervisionFields(ProfessionalSupervisionContract contract)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(contract.ContractNumber)) missing.Add("رقم العقد");
            if (contract.ContractDate == default) missing.Add("تاريخ العقد");
            if (string.IsNullOrWhiteSpace(contract.Client?.OwnerName)) missing.Add("اسم المالك");
            if (string.IsNullOrWhiteSpace(contract.Engineer?.Name)) missing.Add("اسم المهندس");
            if (string.IsNullOrWhiteSpace(contract.PlotLocation)) missing.Add("موقع العقار");
            if (!HasSupervisionScope(contract)) missing.Add("نطاق الإشراف (بند واحد على الأقل)");
            if (contract.FeesType == "نسبة مئوية")
            {
                if (contract.FeesPercentage <= 0) missing.Add("نسبة الأتعاب");
                if (string.IsNullOrWhiteSpace(contract.FeeBasisDescription))
                    missing.Add("أساس احتساب نسبة الأتعاب");
            }
            else if (contract.TotalFees is null or <= 0)
            {
                missing.Add("إجمالي الأتعاب");
            }
            return missing;
        }

        public static IReadOnlyList<string> MissingLicenseFields(ProfessionalLicenseContract contract)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(contract.ContractNumber)) missing.Add("رقم العقد");
            if (contract.ContractDate == default) missing.Add("تاريخ العقد");
            if (string.IsNullOrWhiteSpace(contract.Client?.OwnerName)) missing.Add("اسم العميل");
            if (string.IsNullOrWhiteSpace(contract.OfficeName)) missing.Add("اسم المكتب الهندسي");
            if (string.IsNullOrWhiteSpace(contract.Engineer?.Name)) missing.Add("اسم المهندس المسؤول");
            if (string.IsNullOrWhiteSpace(contract.PlotLocation)) missing.Add("موقع العقار");
            if (!HasLicenseServices(contract)) missing.Add("الخدمات المطلوبة (خدمة واحدة على الأقل)");
            if (contract.TotalFees <= 0) missing.Add("إجمالي الأتعاب");
            return missing;
        }

        private static bool HasSupervisionScope(ProfessionalSupervisionContract c) =>
            c.ScopeConcreteWorks || c.ScopeMasonryWorks || c.ScopePlasterWorks ||
            c.ScopeInsulationWorks || c.ScopeFlooringWorks || c.ScopePaintingWorks ||
            c.ScopeFinishingWorks || c.ScopePlumbingWorks || c.ScopeElectricalWorks ||
            !string.IsNullOrWhiteSpace(c.ScopeOtherWork);

        private static bool HasLicenseServices(ProfessionalLicenseContract c) =>
            c.ServiceBuildingLicense || c.ServiceDrawings || c.ServiceModifyDrawings ||
            c.ServiceArchitecturalDesign || c.ServiceStructuralDesign || c.ServiceEMDesign ||
            c.ServiceReconciliation || c.ServiceElectricityMeter || c.ServiceWaterMeter ||
            c.ServiceSupervisionCertificate || c.ServiceOperationLicense ||
            c.ServiceInsuranceCoverage || c.ServiceCivilProtection ||
            !string.IsNullOrWhiteSpace(c.OtherService);

        // ===================== بناء عقد الإشراف =====================

        public static IReadOnlyList<ContractParagraph> BuildSupervision(
            ProfessionalSupervisionContract contract,
            IReadOnlyList<SupervisionFeeItem>? feeItems = null)
        {
            var p = new List<ContractParagraph>();
            void Add(string text, ContractParagraphKind kind = ContractParagraphKind.Body)
                => p.Add(new ContractParagraph(text, kind));

            Add("عقد إشراف هندسي على تنفيذ أعمال محددة", ContractParagraphKind.Title);
            Add(ContractInfoLine(contract.ContractNumber, contract.ContractDate),
                ContractParagraphKind.Centered);
            Add(Preamble(contract.ContractDate));
            Add(PartyLine("أولاً: السيد/", contract.Client?.OwnerName,
                ("رقم قومي", Ltr(contract.Client?.IDCardNumber)),
                ("العنوان", contract.Client?.Address),
                "ويشار إليه بالمالك."));
            Add(PartyLine("ثانياً: المهندس/", contract.Engineer?.Name,
                ("رقم القيد", Ltr(contract.EngineerLicenseNumber)),
                ("العنوان", contract.Engineer?.Address),
                "ويشار إليه بالمهندس."));
            AddIfPresent(p, OfficeLine(contract.OfficeName, contract.OfficeAddress,
                contract.OfficePhone, contract.OfficeTaxNumber, contract.OfficeLicenseNumber));
            Add(DividerText, ContractParagraphKind.Divider);

            Add("البند الأول – موضوع العقد", ContractParagraphKind.Heading);
            Add("اتفق الطرفان على قيام الطرف الثاني بأعمال الإشراف الهندسي على تنفيذ الأعمال الخاصة بالعقار الكائن في:");
            Add(PlotLine(contract.PlotLocation, contract.PlotDistrict, contract.PlotNeighborhood,
                contract.PlotNumber, contract.PlotArea, contract.ProjectName));
            AddIfPresent(p, LabeledLine("ترخيص البناء رقم", Ltr(contract.BuildingLicenseNumber)));
            AddIfPresent(p, LabeledLine("نموذج الترخيص", contract.BuildingModel));
            Add("وذلك طبقًا للرسومات والمواصفات المعتمدة، وفي حدود نطاق الأعمال المحدد بهذا العقد.");

            Add("البند الثاني – نطاق الإشراف", ContractParagraphKind.Heading);
            Add("يكون إشراف الطرف الثاني على البنود التي يتم اختيارها فقط من الآتي:");
            foreach (var item in SupervisionScopeItems(contract))
                Add(item, ContractParagraphKind.ListItem);
            Add("ويقر الطرفان بأن مسؤولية الطرف الثاني تقتصر على البنود المؤشر عليها فقط، ولا تمتد إلى أي أعمال أخرى غير محددة بهذا العقد.");

            Add("البند الثالث – التزامات المهندس", ContractParagraphKind.Heading);
            Add(string.IsNullOrWhiteSpace(contract.EngineerObligations)
                ? "يلتزم المهندس بمتابعة الأعمال محل الإشراف ومراجعة تنفيذها طبقًا للرسومات والمواصفات المتفق عليها، وإبداء الملاحظات الفنية اللازمة أثناء مراحل التنفيذ، ومتابعة جودة التنفيذ في حدود الأعمال المشمولة بالعقد، وتنبيه المالك إلى أي مخالفات أو أخطاء تنفيذية جوهرية يتم ملاحظتها أثناء الزيارات، ومتابعة الأعمال أثناء الزيارات المتفق عليها، دون أن يُعد ذلك إشرافًا مستمرًا أو تواجدًا دائمًا بموقع العمل."
                : contract.EngineerObligations.Trim());

            Add("البند الرابع – التزامات المالك", ContractParagraphKind.Heading);
            Add(string.IsNullOrWhiteSpace(contract.OwnerObligations)
                ? "يلتزم المالك بتوفير الرسومات والمستندات اللازمة للتنفيذ، والالتزام بتوفير العمالة والمقاولين والخامات اللازمة لتنفيذ الأعمال، وإخطار المهندس بمواعيد الأعمال التي تحتاج إلى مراجعة أو معاينة، وعدم تنفيذ أي أعمال مخالفة للرسومات أو التعليمات الفنية التي تم إبلاغه بها، وسداد أتعاب المهندس في المواعيد المتفق عليها."
                : contract.OwnerObligations.Trim());

            Add("البند الخامس – الزيارات", ContractParagraphKind.Heading);
            Add("تتم زيارات المهندس للموقع حسب مراحل التنفيذ وطبيعة الأعمال، وبما يتناسب مع نطاق الإشراف المتفق عليه.");
            AddIfPresent(p, LabeledSentence("جدول الزيارات المتفق عليه", contract.VisitSchedule));
            Add("ولا يُعتبر المهندس مسؤولًا عن الأعمال التي يتم تنفيذها في غير أوقات الزيارة أو دون إخطار المهندس بها، متى تعذر عليه معاينتها أو مراجعتها.");

            Add("البند السادس – مدة العقد", ContractParagraphKind.Heading);
            Add($"تبدأ مدة هذا العقد من تاريخ {Ltr(FormatDate(contract.ContractDate))}.");
            AddIfPresent(p, LabeledSentence("مدة العقد", contract.ContractDuration));
            var endDate = !string.IsNullOrWhiteSpace(contract.ContractEndDate)
                ? contract.ContractEndDate.Trim()
                : contract.EndDate.HasValue ? FormatDate(contract.EndDate.Value) : null;
            AddIfPresent(p, LabeledSentence("تاريخ الانتهاء", Ltr(endDate)));
            Add("أو حتى الانتهاء من الأعمال محل الإشراف، أيهما أقرب، ما لم يتفق الطرفان كتابةً على خلاف ذلك.");

            Add("البند السابع – الأتعاب", ContractParagraphKind.Heading);
            var activeFeeItems = (feeItems ?? Array.Empty<SupervisionFeeItem>())
                .Where(i => i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                .ToList();
            if (contract.FeesType == "نسبة مئوية" && activeFeeItems.Count > 0)
            {
                // بنود النسبة النشطة بنسبها وأسسها كما اتُّفق عليها:
                // أساس البند الخاص (الفرش: إجمالي الفاتورة) يعلو،
                // وغيره على أساس العقد العام المكتوب
                Add("اتفق الطرفان على أن أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد بنسب بنود الأتعاب الآتية:");
                foreach (var item in activeFeeItems)
                {
                    string basis = !string.IsNullOrWhiteSpace(item.BasisNote)
                        ? item.BasisNote.Trim().TrimEnd('.')
                        : $"من {contract.FeeBasisDescription.Trim().TrimEnd('.')}";
                    Add($"- بند «{item.Name.Trim()}»: {Ltr(item.Percentage.ToString("N2", Invariant))}% {basis}.",
                        ContractParagraphKind.ListItem);
                }
            }
            else
            {
                Add(contract.FeesType == "نسبة مئوية"
                    ? $"اتفق الطرفان على أن إجمالي أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد بنسبة {Ltr(contract.FeesPercentage.ToString("N2", Invariant))}% من {contract.FeeBasisDescription.Trim()}."
                    : $"اتفق الطرفان على أن إجمالي أتعاب الطرف الثاني عن أعمال الإشراف محل هذا العقد مبلغ وقدره {Ltr((contract.TotalFees ?? 0m).ToString("N2", Invariant))} جنيه مصري ({AmountInWords(contract.TotalFees ?? 0m)}) فقط لا غير.");
            }
            AddIfPresent(p, LabeledSentence("طريقة الدفع", contract.PaymentMethod));
            AddIfPresent(p, LabeledSentence("جدول السداد", contract.PaymentSchedule));
            Add("وأي أعمال إضافية خارج نطاق هذا العقد يتم الاتفاق على أتعابها بشكل مستقل.");

            Add("البند الثامن – الأعمال الإضافية", ContractParagraphKind.Heading);
            Add("أي أعمال أو خدمات إضافية يطلبها المالك وغير واردة ضمن نطاق هذا العقد، بما في ذلك زيادة نطاق الإشراف أو الأعمال الهندسية الإضافية، يتم الاتفاق عليها وأتعابها بشكل مستقل بين الطرفين.");

            Add("البند التاسع – حدود مسؤولية المهندس", ContractParagraphKind.Heading);
            Add("تقتصر مسؤولية الطرف الثاني على الأعمال المحددة في هذا العقد، وفي حدود ما يمكن ملاحظته ومعاينته أثناء زيارات الموقع.");
            Add("ولا يتحمل الطرف الثاني مسؤولية:");
            foreach (var item in new[]
            {
                "- الأعمال التي تم تنفيذها قبل بدء الإشراف.",
                "- الأعمال التي تم تنفيذها دون علمه أو دون إتاحة الفرصة لمعاينتها.",
                "- جودة أو مصدر الخامات التي يقوم المالك أو المقاول بتوفيرها إذا لم تكن تحت سيطرة المهندس.",
                "- أخطاء المقاولين أو العمال الناتجة عن مخالفة التعليمات أو الرسومات بعد إبلاغ المالك بها.",
                "- أي أعمال غير مشمولة صراحةً في نطاق هذا العقد."
            })
                Add(item, ContractParagraphKind.ListItem);

            Add("البند العاشر – إنهاء العقد", ContractParagraphKind.Heading);
            Add("يجوز لأي من الطرفين إنهاء العقد بعد إخطار الطرف الآخر، على أن تتم تسوية المستحقات المالية عن الأعمال التي تم تنفيذها حتى تاريخ الإنهاء.");
            Add("ويحق للمهندس إنهاء الإشراف عند الإصرار على مخالفة الأصول الفنية أو عدم سداد مستحقاته وفق الاتفاق.");

            AddNotes(p, contract.Notes);

            Add("البند الحادي عشر – نسخ العقد", ContractParagraphKind.Heading);
            Add("حرر هذا العقد من نسختين أصليتين، بيد كل طرف نسخة للعمل بموجبها.");
            Add(DividerText, ContractParagraphKind.Divider);

            Add("الطرف الأول – المالك");
            Add($"الاسم: {contract.Client?.OwnerName?.Trim()}");
            Add($"التوقيع: {SignatureLine}");
            Add($"التاريخ: {SignatureLine}");
            Add("الطرف الثاني – المهندس");
            Add($"الاسم: {contract.Engineer?.Name?.Trim()}");
            AddIfPresent(p, LabeledLine("رقم القيد", Ltr(contract.EngineerLicenseNumber)));
            Add($"التوقيع: {SignatureLine}");
            Add($"التاريخ: {SignatureLine}");

            return p;
        }

        private static IEnumerable<string> SupervisionScopeItems(ProfessionalSupervisionContract c)
        {
            if (c.ScopeConcreteWorks) yield return "☑ أعمال الخرسانات";
            if (c.ScopeMasonryWorks) yield return "☑ أعمال المباني";
            if (c.ScopePlasterWorks) yield return "☑ أعمال المحارة";
            if (c.ScopeInsulationWorks) yield return "☑ أعمال العزل";
            if (c.ScopeFlooringWorks) yield return "☑ أعمال الأرضيات";
            if (c.ScopePaintingWorks) yield return "☑ أعمال الدهانات";
            if (c.ScopeFinishingWorks) yield return "☑ أعمال التشطيبات";
            if (c.ScopePlumbingWorks) yield return "☑ أعمال السباكة";
            if (c.ScopeElectricalWorks) yield return "☑ أعمال الكهرباء";
            if (!string.IsNullOrWhiteSpace(c.ScopeOtherWork))
                yield return $"☑ أعمال أخرى: {c.ScopeOtherWork.Trim()}";
        }

        // ===================== بناء عقد التراخيص =====================

        public static IReadOnlyList<ContractParagraph> BuildLicense(ProfessionalLicenseContract contract)
        {
            var p = new List<ContractParagraph>();
            void Add(string text, ContractParagraphKind kind = ContractParagraphKind.Body)
                => p.Add(new ContractParagraph(text, kind));

            Add("عقد تراخيص ورسومات", ContractParagraphKind.Title);
            Add(ContractInfoLine(contract.ContractNumber, contract.ContractDate),
                ContractParagraphKind.Centered);
            Add(Preamble(contract.ContractDate));
            Add(PartyLine("أولاً: السيد/", contract.Client?.OwnerName,
                ("رقم قومي", Ltr(contract.Client?.IDCardNumber)),
                ("العنوان", contract.Client?.Address),
                "ويشار إليه بالعميل."));
            Add(PartyLine("ثانياً: المكتب الهندسي:", contract.OfficeName,
                ("العنوان", contract.OfficeAddress),
                ("هاتف المكتب", Ltr(contract.OfficePhone)),
                "ويشار إليه بالمكتب."));
            AddIfPresent(p, SegmentsLine("المهندس المسؤول", contract.Engineer?.Name,
                ("العنوان", contract.Engineer?.Address),
                ("رقم الهاتف", Ltr(contract.EngineerPhone))));
            AddIfPresent(p, SegmentsLine(null, null,
                ("رقم البطاقة الضريبية", Ltr(contract.EngineerTaxId)),
                ("رقم القيد الهندسي", Ltr(contract.EngineerLicenseNumber)),
                ("رقم البطاقة الضريبية للمكتب", Ltr(contract.OfficeTaxNumber)),
                ("رقم قيد المكتب", Ltr(contract.OfficeLicenseNumber))));
            if (string.IsNullOrWhiteSpace(contract.OfficeAddress) &&
                !string.IsNullOrWhiteSpace(contract.Engineer?.OfficeAddress))
                Add($"عنوان المكتب: {contract.Engineer!.OfficeAddress!.Trim()}.");
            AddIfPresent(p, LabeledSentence("تفاصيل المهندس", contract.EngineerDetails));
            Add(DividerText, ContractParagraphKind.Divider);

            Add("البند الأول – موضوع العقد", ContractParagraphKind.Heading);
            Add("اتفق الطرفان على قيام المكتب الهندسي بأعمال الخدمات التالية للعقار الكائن في:");
            Add(PlotLine(contract.PlotLocation, contract.PlotDistrict, contract.PlotNeighborhood,
                contract.PlotNumber, contract.PlotArea, null));
            AddIfPresent(p, LabeledSentence("نوع الخدمة", contract.ServiceType));

            Add("البند الثاني – الخدمات المطلوبة", ContractParagraphKind.Heading);
            foreach (var item in LicenseServiceItems(contract))
                Add(item, ContractParagraphKind.ListItem);
            AddIfPresent(p, LabeledSentence("وصف الخدمة", contract.ServiceDescription));

            Add("البند الثالث – التزامات المكتب الهندسي", ContractParagraphKind.Heading);
            Add(string.IsNullOrWhiteSpace(contract.OfficeResponsibilities)
                ? "يلتزم المكتب الهندسي بإعداد وتقديم المستندات المطلوبة للحصول على التراخيص، وإعداد الرسومات الهندسية طبقًا للمعايير والاشتراطات، ومراجعة وتعديل الرسومات وفق متطلبات الجهات المختصة، ومتابعة إجراءات استخراج التراخيص، وتقديم الاستشارات الفنية اللازمة للعميل."
                : contract.OfficeResponsibilities.Trim());

            Add("البند الرابع – التزامات العميل", ContractParagraphKind.Heading);
            Add(string.IsNullOrWhiteSpace(contract.ClientResponsibilities)
                ? "يلتزم العميل بتوفير المستندات والمعلومات المطلوبة لإتمام الخدمة، وسداد الأتعاب وفق الجدول المتفق عليه، ومراجعة الرسومات والموافقة عليها في الوقت المناسب، وتقديم المعلومات اللازمة للجهات المختصة، والالتزام بالتعليمات الفنية للمكتب الهندسي."
                : contract.ClientResponsibilities.Trim());

            Add("البند الخامس – مدة العقد", ContractParagraphKind.Heading);
            Add($"تبدأ مدة هذا العقد من تاريخ {Ltr(FormatDate(contract.ContractDate))}.");
            if (contract.EstimatedDurationDays > 0)
                Add($"المدة المتوقعة: {Ltr(contract.EstimatedDurationDays.ToString(Invariant))} يوم.");
            if (contract.StartDate.HasValue)
                Add($"تاريخ البدء: {Ltr(FormatDate(contract.StartDate.Value))}.");
            if (contract.EndDate.HasValue)
                Add($"تاريخ الانتهاء المتوقع: {Ltr(FormatDate(contract.EndDate.Value))}.");
            Add("أو حتى الانتهاء من الخدمات محل هذا العقد، أيهما أقرب، ما لم يتفق الطرفان كتابةً على خلاف ذلك.");

            Add("البند السادس – الأتعاب", ContractParagraphKind.Heading);
            Add($"اتفق الطرفان على أن إجمالي أتعاب المكتب الهندسي عن الخدمات محل هذا العقد مبلغ وقدره {Ltr(contract.TotalFees.ToString("N2", Invariant))} جنيه مصري ({AmountInWords(contract.TotalFees)}) فقط لا غير.");
            AddIfPresent(p, LabeledSentence("طريقة الدفع", contract.PaymentMethod));
            if (contract.HasDownPayment && contract.DownPaymentAmount > 0)
            {
                Add($"الدفعة المقدمة: {Ltr(contract.DownPaymentAmount.ToString("N2", Invariant))} جنيه مصري ({AmountInWords(contract.DownPaymentAmount)}).");
                if (contract.DownPaymentDate.HasValue)
                    Add($"تاريخ الدفعة المقدمة: {Ltr(FormatDate(contract.DownPaymentDate.Value))}.");
            }
            AddIfPresent(p, LabeledSentence("جدول السداد", contract.PaymentSchedule));
            Add("وأي خدمات إضافية خارج نطاق هذا العقد يتم الاتفاق على أتعابها بشكل مستقل.");

            Add("البند السابع – إنهاء العقد", ContractParagraphKind.Heading);
            Add("يجوز لأي من الطرفين إنهاء العقد بعد إخطار الطرف الآخر، على أن تتم تسوية المستحقات المالية عن الخدمات التي تم تنفيذها حتى تاريخ الإنهاء.");
            Add("ويحق للمكتب الهندسي إنهاء الخدمة عند الإصرار على مخالفة الأصول الفنية أو عدم سداد مستحقاته وفق الاتفاق.");

            AddNotes(p, contract.Notes);

            Add("البند الثامن – نسخ العقد", ContractParagraphKind.Heading);
            Add("حرر هذا العقد من نسختين أصليتين، بيد كل طرف نسخة للعمل بموجبها.");
            Add(DividerText, ContractParagraphKind.Divider);

            Add("الطرف الأول – العميل");
            Add($"الاسم: {contract.Client?.OwnerName?.Trim()}");
            Add($"التوقيع: {SignatureLine}");
            Add($"التاريخ: {SignatureLine}");
            Add("الطرف الثاني – المكتب الهندسي");
            Add($"المكتب: {contract.OfficeName.Trim()}");
            Add($"المهندس: {contract.Engineer?.Name?.Trim()}");
            Add($"التوقيع: {SignatureLine}");
            Add($"التاريخ: {SignatureLine}");

            return p;
        }

        private static IEnumerable<string> LicenseServiceItems(ProfessionalLicenseContract c)
        {
            if (c.ServiceBuildingLicense) yield return "☑ استخراج ترخيص بناء";
            if (c.ServiceDrawings) yield return "☑ رسومات هندسية";
            if (c.ServiceModifyDrawings) yield return "☑ تعديل رسومات";
            if (c.ServiceArchitecturalDesign) yield return "☑ تصميم معماري";
            if (c.ServiceStructuralDesign) yield return "☑ تصميم إنشائي";
            if (c.ServiceEMDesign) yield return "☑ تصميم كهرباء وميكانيكا";
            if (c.ServiceReconciliation) yield return "☑ إنهاء إجراءات التصالح";
            if (c.ServiceElectricityMeter) yield return "☑ توصيل عداد كهرباء";
            if (c.ServiceWaterMeter) yield return "☑ توصيل عداد مياه";
            if (c.ServiceSupervisionCertificate) yield return "☑ شهادة إشراف";
            if (c.ServiceOperationLicense) yield return "☑ رخصة تشغيل";
            if (c.ServiceInsuranceCoverage) yield return "☑ رفع التغطية التأمينية";
            if (c.ServiceCivilProtection) yield return "☑ إجراءات الحماية المدنية";
            if (!string.IsNullOrWhiteSpace(c.OtherService))
                yield return $"☑ أخرى: {c.OtherService.Trim()}";
        }

        // ===================== مقاطع نصية مشتركة =====================

        private static readonly System.Globalization.CultureInfo Invariant =
            System.Globalization.CultureInfo.InvariantCulture;

        public static string FormatDate(DateTime date) => date.ToString("yyyy-MM-dd", Invariant);

        public static string WeekdayArabic(DayOfWeek day) => day switch
        {
            DayOfWeek.Sunday => "الأحد",
            DayOfWeek.Monday => "الاثنين",
            DayOfWeek.Tuesday => "الثلاثاء",
            DayOfWeek.Wednesday => "الأربعاء",
            DayOfWeek.Thursday => "الخميس",
            DayOfWeek.Friday => "الجمعة",
            _ => "السبت"
        };

        /// <summary>
        /// يحيط قيمة لاتينية/رقمية (تاريخ/مبلغ/كود/رقم قومي) بعلامتي LRM
        /// فتثبت LTR داخل النص العربي. القيم العربية أو الفارغة تمر كما هي
        /// (الفارغة تعود null فيُحذف مقطعها بدل طباعته فارغًا).
        /// </summary>
        public static string? Ltr(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var text = value.Trim();
            if (text.Any(ch => ch is >= '\u0600' and <= '\u06FF')) return text;
            return "\u200E" + text + "\u200E";
        }

        private static string ContractInfoLine(string contractNumber, DateTime contractDate) =>
            $"رقم العقد: {Ltr(contractNumber)}    التاريخ: {Ltr(FormatDate(contractDate))}";

        private static string Preamble(DateTime contractDate) =>
            $"إنه في يوم {WeekdayArabic(contractDate.DayOfWeek)} الموافق {Ltr(FormatDate(contractDate))} تم الاتفاق بين:";

        private static string PartyLine(string prefix, string? name,
            (string Label, string? Value) first, (string Label, string? Value) second,
            string closing) =>
            PartyLineCore(prefix, name, closing, first, second);

        private static string PartyLine(string prefix, string? name,
            (string Label, string? Value) first, (string Label, string? Value) second,
            (string Label, string? Value) third, string closing) =>
            PartyLineCore(prefix, name, closing, first, second, third);

        private static string PartyLineCore(string prefix, string? name, string closing,
            params (string Label, string? Value)[] segments)
        {
            var parts = new List<string> { $"{prefix} {name?.Trim()}" };
            parts.AddRange(segments
                .Where(s => !string.IsNullOrWhiteSpace(s.Value))
                .Select(s => $"{s.Label}: {s.Value!.Trim()}"));
            parts.Add(closing);
            return string.Join("، ", parts);
        }

        private static string? SegmentsLine(string? label, string? name,
            params (string Label, string? Value)[] segments)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(name))
                parts.Add($"{label}: {name.Trim()}");
            parts.AddRange(segments
                .Where(s => !string.IsNullOrWhiteSpace(s.Value))
                .Select(s => $"{s.Label}: {s.Value!.Trim()}"));
            return parts.Count == 0 ? null : string.Join("، ", parts) + ".";
        }

        private static string? OfficeLine(string? officeName, string? officeAddress,
            string? officePhone, string? officeTaxNumber, string? officeLicenseNumber) =>
            SegmentsLine("المكتب الهندسي", officeName,
                ("العنوان", officeAddress),
                ("هاتف المكتب", Ltr(officePhone)),
                ("رقم البطاقة الضريبية للمكتب", Ltr(officeTaxNumber)),
                ("رقم قيد المكتب", Ltr(officeLicenseNumber)));

        private static string PlotLine(string? location, string? district, string? neighborhood,
            string? plotNumber, string? plotArea, string? projectName)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(location)) parts.Add(location.Trim());
            if (!string.IsNullOrWhiteSpace(district)) parts.Add($"الحي: {district.Trim()}");
            if (!string.IsNullOrWhiteSpace(neighborhood)) parts.Add($"المجاورة: {Ltr(neighborhood)}");
            if (!string.IsNullOrWhiteSpace(plotNumber)) parts.Add($"القطعة: {Ltr(plotNumber)}");
            if (!string.IsNullOrWhiteSpace(plotArea)) parts.Add($"المساحة: {Ltr(plotArea)} متر مربع");
            if (!string.IsNullOrWhiteSpace(projectName)) parts.Add($"المشروع: {projectName.Trim()}");
            return string.Join(" – ", parts);
        }

        private static string? LabeledLine(string label, string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : $"{label}: {value.Trim()}.";

        private static string? LabeledSentence(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var text = value.Trim();
            return $"{label}: {text}{(text.EndsWith(".") || text.EndsWith("۔") ? "" : ".")}";
        }

        private static void AddIfPresent(List<ContractParagraph> paragraphs, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                paragraphs.Add(new ContractParagraph(text));
        }

        private static void AddNotes(List<ContractParagraph> paragraphs, string? notes)
        {
            if (string.IsNullOrWhiteSpace(notes)) return;
            paragraphs.Add(new ContractParagraph("ملاحظات إضافية", ContractParagraphKind.Heading));
            paragraphs.Add(new ContractParagraph(notes.Trim()));
        }

        // ===================== المُخرِجات: نفس الفقرات، تنسيق لكل صيغة =====================

        /// <summary>النص الكامل للمستند — مرجع تطابق الصيغ في الاختبارات.</summary>
        public static string PlainText(IReadOnlyList<ContractParagraph> paragraphs) =>
            string.Join("\n", paragraphs.Select(p => p.Text));

        public static IReadOnlyList<WordParagraphSpec> ToWordSpecs(
            IReadOnlyList<ContractParagraph> paragraphs) =>
            paragraphs.Select(p => p.Kind switch
            {
                ContractParagraphKind.Title =>
                    new WordParagraphSpec(p.Text, Bold: true, FontSize: 18, Centered: true, SpacingAfterTwips: 200),
                ContractParagraphKind.Centered =>
                    new WordParagraphSpec(p.Text, FontSize: 13, Centered: true, SpacingAfterTwips: 200),
                ContractParagraphKind.Heading =>
                    new WordParagraphSpec(p.Text, Bold: true, FontSize: 14, SpacingAfterTwips: 150),
                ContractParagraphKind.Divider =>
                    new WordParagraphSpec(p.Text, FontSize: 12, Centered: true, SpacingAfterTwips: 200),
                ContractParagraphKind.ListItem =>
                    new WordParagraphSpec(p.Text, FontSize: 13, SpacingAfterTwips: 50),
                _ => new WordParagraphSpec(p.Text, FontSize: 13)
            }).ToList();

        public static System.Windows.Documents.FlowDocument ToFlowDocument(
            IReadOnlyList<ContractParagraph> paragraphs)
        {
            var document = new System.Windows.Documents.FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new System.Windows.Media.FontFamily("Times New Roman"),
                FontSize = 14,
                PageWidth = 793.7,   // A4 عند 96 DPI
                PageHeight = 1122.5,
                PagePadding = new Thickness(50),
                ColumnWidth = 693.7,
                IsColumnWidthFlexible = false
            };

            foreach (var p in paragraphs)
            {
                var paragraph = new WpfParagraph(new System.Windows.Documents.Run(p.Text));
                switch (p.Kind)
                {
                    case ContractParagraphKind.Title:
                        paragraph.FontSize = 20;
                        paragraph.FontWeight = FontWeights.Bold;
                        paragraph.TextAlignment = WpfTextAlignment.Center;
                        paragraph.Margin = new Thickness(0, 0, 0, 20);
                        break;
                    case ContractParagraphKind.Centered:
                        paragraph.FontSize = 16;
                        paragraph.TextAlignment = WpfTextAlignment.Center;
                        paragraph.Margin = new Thickness(0, 0, 0, 20);
                        break;
                    case ContractParagraphKind.Heading:
                        paragraph.FontSize = 18;
                        paragraph.FontWeight = FontWeights.Bold;
                        paragraph.TextAlignment = WpfTextAlignment.Right;
                        paragraph.Margin = new Thickness(0, 10, 0, 5);
                        ((System.Windows.Documents.Run)paragraph.Inlines.FirstInline)
                            .TextDecorations = System.Windows.TextDecorations.Underline;
                        break;
                    case ContractParagraphKind.Divider:
                        paragraph.TextAlignment = WpfTextAlignment.Center;
                        paragraph.Margin = new Thickness(0, 15, 0, 15);
                        break;
                    case ContractParagraphKind.ListItem:
                        paragraph.FontSize = 16;
                        paragraph.TextAlignment = WpfTextAlignment.Right;
                        paragraph.Margin = new Thickness(0, 0, 30, 4);
                        break;
                    default:
                        paragraph.FontSize = 16;
                        paragraph.TextAlignment = WpfTextAlignment.Right;
                        paragraph.Margin = new Thickness(0, 0, 0, 8);
                        break;
                }
                document.Blocks.Add(paragraph);
            }

            return document;
        }

        /// <summary>
        /// PDF من الفقرات نفسها عبر محرك التصدير الموحد (iTextSharp).
        /// بلا ترويسة جارية مكررة (العنوان داخل المستند نفسه)؛ التذييل
        /// رقم صفحة فقط. ملحوظة: هامش المحرك العلوي مضبوط للترويسة
        /// الجارية (92pt) فيظهر فراغ علوي أكبر — يحتاج خيار هامش في
        /// النواة إن أُريد تقليصه (خارج نطاق هذا الملف).
        /// </summary>
        public static void WritePdf(IReadOnlyList<ContractParagraph> paragraphs, Stream stream)
        {
            using var builder = new SimpleAccountingAppNew.Services.Export.ITextPdfBuilder(
                stream, footerText: string.Empty);
            foreach (var p in paragraphs)
            {
                switch (p.Kind)
                {
                    case ContractParagraphKind.Title:
                        builder.AddParagraph(p.Text, 16, bold: true,
                            alignment: iTextSharp.text.Element.ALIGN_CENTER, spaceAfter: 10);
                        break;
                    case ContractParagraphKind.Centered:
                        builder.AddParagraph(p.Text, 12,
                            alignment: iTextSharp.text.Element.ALIGN_CENTER, spaceAfter: 10);
                        break;
                    case ContractParagraphKind.Heading:
                        builder.AddParagraph(p.Text, 13, bold: true, spaceAfter: 6);
                        break;
                    case ContractParagraphKind.Divider:
                        builder.AddParagraph(p.Text, 11,
                            alignment: iTextSharp.text.Element.ALIGN_CENTER, spaceAfter: 8);
                        break;
                    case ContractParagraphKind.ListItem:
                        builder.AddParagraph(p.Text, 11.5f, spaceAfter: 2);
                        break;
                    default:
                        builder.AddParagraph(p.Text, 11.5f, spaceAfter: 6);
                        break;
                }
            }
            builder.Finish();
        }

        // ===================== تفقيط المبلغ =====================

        /// <summary>
        /// تفقيط مبلغ بالجنيه المصري بلا مكتبة: «خمسة آلاف جنيه مصري»،
        /// ومع القروش «... وخمسون قرشًا». يدعم حتى مئات المليارات؛
        /// السالب يرمي استثناءً (حارس الأتعاب يمنع الصفر/السالب أصلًا).
        /// </summary>
        public static string AmountInWords(decimal amount)
        {
            if (amount < 0)
                throw new ArgumentOutOfRangeException(nameof(amount), amount, "المبلغ سالب.");
            var rounded = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            if (rounded >= 1_000_000_000_000m)
                throw new ArgumentOutOfRangeException(nameof(amount), amount,
                    "المبلغ أكبر من حد التفقيط المدعوم (أقل من تريليون جنيه).");
            var pounds = (long)Math.Truncate(rounded);
            var piasters = (int)Math.Round((rounded - pounds) * 100m);

            string poundsText = pounds switch
            {
                0 => "صفر جنيه مصري",
                1 => "جنيه مصري واحد",
                2 => "جنيهان مصريان",
                _ => $"{NumberInWords(pounds)} {CurrencyNoun(pounds, "جنيه مصري", "جنيهات مصرية", "جنيهًا مصريًا")}"
            };
            if (piasters == 0) return poundsText;

            string piastersText = piasters switch
            {
                1 => "قرش واحد",
                2 => "قرشان",
                _ => $"{NumberInWords(piasters)} {CurrencyNoun(piasters, "قرش", "قروش", "قرشًا")}"
            };
            return pounds == 0 ? piastersText : $"{poundsText} و{piastersText}";
        }

        private static string CurrencyNoun(long value, string singular, string plural, string accusative)
        {
            var lastTwo = value % 100;
            if (lastTwo is >= 3 and <= 10) return plural;
            if (lastTwo is >= 11 and <= 99) return accusative;
            return singular;
        }

        private static readonly string[] Ones =
            { "", "واحد", "اثنان", "ثلاثة", "أربعة", "خمسة", "ستة", "سبعة", "ثمانية", "تسعة",
              "عشرة", "أحد عشر", "اثنا عشر", "ثلاثة عشر", "أربعة عشر", "خمسة عشر",
              "ستة عشر", "سبعة عشر", "ثمانية عشر", "تسعة عشر" };
        private static readonly string[] Tens =
            { "", "", "عشرون", "ثلاثون", "أربعون", "خمسون", "ستون", "سبعون", "ثمانون", "تسعون" };
        private static readonly string[] Hundreds =
            { "", "مائة", "مائتان", "ثلاثمائة", "أربعمائة", "خمسمائة",
              "ستمائة", "سبعمائة", "ثمانمائة", "تسعمائة" };

        private static string ThreeDigitsInWords(int value)
        {
            var parts = new List<string>();
            if (value >= 100) parts.Add(Hundreds[value / 100]);
            var rest = value % 100;
            if (rest is >= 1 and <= 19) parts.Add(Ones[rest]);
            else if (rest >= 20)
            {
                if (rest % 10 > 0) parts.Add(Ones[rest % 10]);
                parts.Add(Tens[rest / 10]);
            }
            return string.Join(" و", parts);
        }

        private static string NumberInWords(long value)
        {
            if (value == 0) return "صفر";
            var scales = new[]
            {
                (Divisor: 1_000_000_000L, One: "مليار", Two: "ملياران", Few: "مليارات", Many: "مليارًا"),
                (Divisor: 1_000_000L, One: "مليون", Two: "مليونان", Few: "ملايين", Many: "مليونًا"),
                (Divisor: 1_000L, One: "ألف", Two: "ألفان", Few: "آلاف", Many: "ألفًا"),
            };
            var parts = new List<string>();
            var remaining = value;
            foreach (var scale in scales)
            {
                var group = (int)(remaining / scale.Divisor);
                if (group == 0) continue;
                remaining %= scale.Divisor;
                parts.Add(group switch
                {
                    1 => scale.One,
                    2 => scale.Two,
                    >= 3 and <= 10 => $"{ThreeDigitsInWords(group)} {scale.Few}",
                    _ when group % 100 is >= 3 and <= 10 =>
                        $"{ThreeDigitsInWords(group)} {scale.Few}",
                    // 101 ألف = «مائة وألف» لا «مائة وواحد ألفًا»،
                    // و102 ألف = «مائة وألفان» لا «مائة واثنان ألفًا»
                    _ when group % 100 == 1 =>
                        $"{ThreeDigitsInWords(group - 1)} و{scale.One}",
                    _ when group % 100 == 2 =>
                        $"{ThreeDigitsInWords(group - 2)} و{scale.Two}",
                    _ when group % 100 == 0 =>
                        $"{ThreeDigitsInWords(group)} {scale.One}",
                    _ => $"{ThreeDigitsInWords(group)} {scale.Many}"
                });
            }
            if (remaining > 0) parts.Add(ThreeDigitsInWords((int)remaining));
            return string.Join(" و", parts);
        }
    }

}