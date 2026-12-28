using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew
{
    public partial class ProfessionalContractsPage : UserControl
    {
        public ObservableCollection<ProfessionalContractRow> Contracts { get; } = new();
        // كل العقود المحملة؛ Contracts المعروضة هي المفلترة بخانة البحث (بند 11)
        private readonly List<ProfessionalContractRow> _allContracts = new();
        // عقد يُحدَّد عند أول تحميل (من البحث الشامل) — بالمصدر مع
        // المعرف لأن معرفات عقود الترخيص والإشراف تتكرر بين الجدولين
        private int? _preselectedContractId;
        // نطاق عميل من رابط عميق: القائمة مقيدة بعقود هذا العميل
        // حتى يمسح المستخدم البحث (زر «مسح» يلغي النطاق أيضًا)
        private int? _clientScopeId;
        private GlobalSearchContractSource? _preselectedContractSource;
        // إلغاء التحميل عند مغادرة الصفحة: التحميل استعلامات متتابعة
        // (ملخص أتعاب لكل عقد إشراف) قد تطول، واكتمالها بعد إغلاق
        // النافذة كان يلمس الواجهة المغلقة ويعرض خطأها للمستخدم.
        private CancellationTokenSource? _loadCts;
        // كتم حدث خانة «إظهار المؤرشفة» حين يضبطها الكود نفسه
        // (فتح عقد مؤرشف من البحث الشامل) حتى لا تتكرر الفلترة
        private bool _suppressArchivedToggle;

        public ProfessionalContractsPage()
            : this(null, null, null)
        {
        }

        /// <summary>
        /// مدخل Shell/الرابط العميق: عقد محدد بالمعرف+المصدر،
        /// و/أو تقييد القائمة بعقود عميل واحد.
        /// </summary>
        public ProfessionalContractsPage(
            int? preselectedContractId,
            GlobalSearchContractSource? preselectedContractSource,
            int? clientScopeId)
        {
            InitializeComponent();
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
                using (var context = AppDbContextFactory.Default.CreateDbContext())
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
                    AppDialogs.Show($"خطأ في تحميل العقود: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
    }
}
