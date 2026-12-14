using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// حوار إضافة سريعة لخامات دفعها العميل مباشرة من حسابه. عقد النسبة
    /// ومشروع الموقع يُربطان تلقائيًا ويُسأل المستخدم عند التعدد فقط
    /// (نفس مبدأ صفحة المشتريات المبسطة). الحفظ عبر
    /// QuickClientDirectMaterialService على سياق جديد معزول عن سياق
    /// شاشة الحسابات المشترك، والإلغاء بلا أي كتابة في القاعدة.
    /// </summary>
    public partial class QuickClientDirectMaterialWindow : Window
    {
        private readonly int _clientId;
        private readonly AppDbContext _context = new();
        private readonly QuickClientDirectMaterialService _service;
        private QuickClientDirectOptions? _options;
        private bool _busy;

        /// <summary>نتيجة الحفظ الناجح (الفاتورة وأتعابها)، وإلا null.</summary>
        public QuickClientDirectResult? Result { get; private set; }

        public QuickClientDirectMaterialWindow(int clientId, string clientName)
        {
            _clientId = clientId;
            _service = new QuickClientDirectMaterialService(_context);
            InitializeComponent();
            HeaderText.Text = string.IsNullOrWhiteSpace(clientName)
                ? "خامات دفعها العميل مباشرة"
                : $"خامات دفعها العميل مباشرة — {clientName.Trim()}";
            DateBox.SelectedDate = DateTime.Today;
            SaveButton.IsEnabled = false;
            Loaded += async (_, _) => await LoadOptionsAsync();
            Closed += (_, _) => _context.Dispose();
        }

        private async Task LoadOptionsAsync()
        {
            try
            {
                _options = await _service.LoadOptionsAsync(_clientId);
                RegisteredSupplierCombo.ItemsSource = _options.Suppliers;
                if (_options.Suppliers.Count == 0)
                {
                    RegisteredSupplierRadio.IsEnabled = false;
                    RegisteredSupplierRadio.ToolTip =
                        "لا يوجد موردون مسجلون بعد؛ استخدم اسمًا نصيًا أو «غير معروف».";
                }
                PopulateContracts();
                PopulateProjects(preserveSelection: false);
                UpdatePreview();

                if (_options.Resolution.ErrorMessage != null)
                {
                    ShowError(_options.Resolution.ErrorMessage);
                    SaveButton.IsEnabled = false;
                }
                else
                {
                    SaveButton.IsEnabled = true;
                    DescriptionBox.Focus();
                }
            }
            catch (Exception ex)
            {
                ShowError($"تعذر تحميل عقود/مشاريع العميل: {ex.Message}");
                SaveButton.IsEnabled = false;
            }
        }

        // ---------- العقد/المشروع: تلقائي، وسؤال عند التعدد فقط ----------

        private sealed record ComboOption(int? Id, string Display);

        private void PopulateContracts()
        {
            var resolution = _options!.Resolution;
            var items = new List<ComboOption>();
            if (resolution.ContractNeedsChoice)
                items.Add(new ComboOption(null, "— اختر عقد النسبة —"));
            items.AddRange(_options.Contracts
                .Select(c => new ComboOption(c.Id, c.Display)));
            ContractCombo.ItemsSource = items;
            ContractCombo.SelectedItem = resolution.ContractNeedsChoice
                ? items[0]
                : items.FirstOrDefault(i => i.Id == resolution.ContractId);
            ContractCombo.IsEnabled = resolution.ContractNeedsChoice;
            ContractHint.Text = resolution.ErrorMessage != null
                ? string.Empty
                : resolution.ContractNeedsChoice
                    ? "للعميل أكثر من عقد نسبة؛ اختر العقد الذي تُحتسب عليه أتعاب هذه الخامات."
                    : "رُبط تلقائيًا بعقد النسبة الخاص بالعميل.";
        }

        private int? SelectedContractId
            => (ContractCombo.SelectedItem as ComboOption)?.Id;

        private int? SelectedProjectId
            => (ProjectCombo.SelectedItem as ComboOption)?.Id;

        private void PopulateProjects(bool preserveSelection)
        {
            var resolution = _options!.Resolution;
            int? previous = preserveSelection ? SelectedProjectId : null;
            var items = new List<ComboOption>();

            if (resolution.ProjectNeedsChoice)
            {
                // عند التعدد نسأل، مع خيار صريح «بدون مشروع». المشاريع
                // المرتبطة بعقد مختلف عن المختار لا تُعرض حتى لا يفشل
                // الحفظ بتعارض كان يمكن تجنبه في الاختيار نفسه.
                int? contractId = SelectedContractId;
                items.Add(new ComboOption(null,
                    "— اختر مشروع الموقع أو «بدون مشروع» —"));
                items.Add(new ComboOption(null, "بدون مشروع موقع"));
                items.AddRange(_options.Projects
                    .Where(p => !contractId.HasValue
                                || !p.SupervisionContractId.HasValue
                                || p.SupervisionContractId.Value == contractId.Value)
                    .Select(p => new ComboOption(p.Id, p.Display)));
                ProjectCombo.ItemsSource = items;
                ProjectCombo.SelectedItem =
                    items.FirstOrDefault(i => i.Id.HasValue && i.Id == previous)
                    ?? items[0];
                ProjectCombo.IsEnabled = true;
                ProjectHint.Text =
                    "للعميل أكثر من مشروع موقع؛ اختر مشروع هذه الخامات أو «بدون مشروع».";
                return;
            }

            if (resolution.ProjectId.HasValue)
            {
                var project = _options.Projects
                    .First(p => p.Id == resolution.ProjectId.Value);
                items.Add(new ComboOption(project.Id, project.Display));
                ProjectHint.Text = "رُبط تلقائيًا بمشروع موقع العميل.";
            }
            else
            {
                items.Add(new ComboOption(null, "بدون مشروع موقع"));
                ProjectHint.Text = resolution.ProjectDroppedForConflict
                    ? "مشروع موقع العميل مرتبط بعقد إشراف مختلف عن عقد النسبة، فلن يُربط بهذه الفاتورة حتى لا يتعارض الربط."
                    : "لا يوجد مشروع موقع مسجل لهذا العميل؛ الربط بالمشروع اختياري.";
            }
            ProjectCombo.ItemsSource = items;
            ProjectCombo.SelectedIndex = 0;
            ProjectCombo.IsEnabled = false;
        }

        private void ContractCombo_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (_options == null) return;
            if (_options.Resolution.ProjectNeedsChoice)
                PopulateProjects(preserveSelection: true);
            UpdatePreview();
        }

        // ---------- المورد والمعاينة ----------

        private void SupplierMode_Checked(object sender, RoutedEventArgs e)
        {
            if (FreeTextSupplierBox == null) return; // أثناء InitializeComponent
            FreeTextSupplierBox.Visibility =
                FreeTextSupplierRadio.IsChecked == true
                    ? Visibility.Visible : Visibility.Collapsed;
            RegisteredSupplierCombo.Visibility =
                RegisteredSupplierRadio.IsChecked == true
                    ? Visibility.Visible : Visibility.Collapsed;
        }

        private QuickSupplierMode SelectedSupplierMode =>
            RegisteredSupplierRadio.IsChecked == true
                ? QuickSupplierMode.Registered
                : FreeTextSupplierRadio.IsChecked == true
                    ? QuickSupplierMode.FreeTextName
                    : QuickSupplierMode.Unknown;

        private void Input_TextChanged(object sender, TextChangedEventArgs e)
            => UpdatePreview();

        private void UpdatePreview()
        {
            if (PreviewText == null) return;
            var input = BuildInput(out _);
            decimal? total = QuickClientDirectMaterialService
                .ResolveTotal(input, out string? error);
            var contract = _options?.Contracts
                .FirstOrDefault(c => c.Id == SelectedContractId);
            if (!total.HasValue)
            {
                PreviewText.Text = error
                    ?? "أدخل المبلغ أو الكمية × السعر لعرض الأتعاب المستحقة.";
                return;
            }
            PreviewText.Text = contract == null
                ? $"إجمالي الخامات {total.Value:N2} ج.م — اختر عقد النسبة لعرض الأتعاب المستحقة."
                : $"إجمالي الخامات {total.Value:N2} ج.م × أتعاب إشراف {contract.FeesPercentage:0.####}% " +
                  $"= {ClientDirectPurchaseService.CalculateFee(total.Value, contract.FeesPercentage):N2} ج.م " +
                  "مستحقة على العميل. قيمة الخامات نفسها لا تدخل الخزينة ولا تُسجل مديونية مورد على المكتب.";
        }

        // ---------- الحفظ/الإلغاء ----------

        private QuickClientDirectMaterialInput BuildInput(out List<string> parseErrors)
        {
            var errors = new List<string>();
            parseErrors = errors;
            decimal? ParseBox(TextBox box, string label)
            {
                if (string.IsNullOrWhiteSpace(box.Text))
                    return null;
                decimal? value = MoneyTextParser.TryParse(box.Text);
                if (!value.HasValue)
                    errors.Add($"{label} ليس رقمًا صحيحًا؛ اكتبه أرقامًا فقط مثل 50000 أو 12.5.");
                return value;
            }

            return new QuickClientDirectMaterialInput(
                ClientId: _clientId,
                Description: DescriptionBox.Text,
                Amount: ParseBox(AmountBox, "المبلغ"),
                Quantity: ParseBox(QuantityBox, "الكمية"),
                UnitPrice: ParseBox(UnitPriceBox, "سعر الوحدة"),
                Unit: UnitBox.Text,
                Date: DateBox.SelectedDate,
                SupplierMode: SelectedSupplierMode,
                RegisteredSupplierId:
                    (RegisteredSupplierCombo.SelectedItem as QuickSupplierOption)?.Id,
                FreeTextSupplierName: FreeTextSupplierBox.Text,
                SupervisionContractId: SelectedContractId,
                SiteProjectId: ProjectCombo.SelectedItem is ComboOption option
                    ? option.Id : null,
                Notes: NotesBox.Text);
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _options == null) return;
            var input = BuildInput(out var parseErrors);
            var errors = parseErrors
                .Concat(QuickClientDirectMaterialService.Validate(input))
                .Distinct().ToList();
            // «اختر مشروعًا أو بدون» عند التعدد: الخيار الأول توجيهي،
            // فلا يمر كأنه اختيار «بدون مشروع» صامت.
            if (_options.Resolution.ProjectNeedsChoice
                && ProjectCombo.SelectedIndex == 0)
                errors.Add("اختر مشروع الموقع، أو اختر «بدون مشروع موقع» صراحة.");
            if (errors.Count > 0)
            {
                ShowError(string.Join("\n", errors));
                return;
            }
            HideError();

            _busy = true;
            SaveButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            try
            {
                decimal total = QuickClientDirectMaterialService
                    .ResolveTotal(input, out _)!.Value;
                if (await _service.HasPossibleDuplicateSiteExpenseAsync(
                        input.ClientId, input.SiteProjectId,
                        input.Date!.Value, total)
                    && MessageBox.Show(this,
                        "يوجد مصروف مشروع مسجل كدفع عميل مباشر بنفس التاريخ والمبلغ. " +
                        "إن كان هو نفس الشراء، فحفظ هذه الفاتورة أيضًا قد يضاعف تكلفة المشروع وأتعاب النسبة. " +
                        "هل تؤكد أنه شراء مختلف وتريد الحفظ؟",
                        "احتمال ازدواج تسجيل",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning)
                        != MessageBoxResult.Yes)
                {
                    return;
                }

                Result = await _service.CreateAsync(input, App.CurrentUsername);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                // رسائل الخدمة/التسوية عربية أصلًا؛ تبقى النافذة مفتوحة
                // للإصلاح، ولم يُحفظ شيء (Transaction واحدة).
                ShowError(ex.Message);
            }
            finally
            {
                _busy = false;
                if (Result == null)
                {
                    SaveButton.IsEnabled =
                        _options.Resolution.ErrorMessage == null;
                    CancelButton.IsEnabled = true;
                }
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            DialogResult = false;
            Close();
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void HideError()
        {
            ErrorText.Text = string.Empty;
            ErrorText.Visibility = Visibility.Collapsed;
        }
    }
}
