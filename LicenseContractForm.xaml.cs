using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class LicenseContractForm : Window,
        IUnsavedChangesSource, IKeyboardShortcutHost
    {
        // حارس التغييرات غير المحفوظة (بند 8): يُسلَّح بعد التحميل فقط
        private readonly DirtyTracker _dirty = new();
        public bool HasUnsavedChanges => _dirty.IsDirty;
        public string UnsavedChangesTitle => "عقد الترخيص";
        public async System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync()
        {
            bool saved = await SaveContractAsync();
            if (saved) TrySetDialogResultTrue();
            return saved;
        }
        public void DiscardUnsavedChanges() => _dirty.Disarm();

        // اختصارات لوحة المفاتيح (بند 10)
        public bool EnterSavesForm => true;
        public bool TrySaveShortcut() { SaveButton_Click(this, new RoutedEventArgs()); return true; }
        public bool TryCancelShortcut() { Close(); return true; }

        private void TrySetDialogResultTrue()
        {
            try { DialogResult = true; } catch { /* ليست حوارًا مفتوحًا بـ ShowDialog */ }
        }

        private readonly AppDbContext _context;
        private ProfessionalLicenseContract? _editingContract;
        // حارس حفظ/تسجيل دفعة مزدوج: نقر مزدوج أو Enter متكرر
        // أثناء حفظ جارٍ لا ينشئ عقدًا أو قيد دفعة ثانيًا؛ الحارس
        // داخل مسار الحفظ نفسه فيغطي الزر وEnter وCtrl+S وحارس
        // التغييرات غير المحفوظة وزر تسجيل الدفعة معًا.
        private bool _isSaving;
        // قيمة الدفعة الأولى كما كانت محفوظة عند فتح النموذج — للتمييز بين
        // دفعة قديمة غير مسجلة في الخزينة (لا تُسجَّل تلقائيًا) ودفعة جديدة
        private decimal _originalDownPaymentAmount;

        // تعبئة ذاتية (بند 13): لقطة قابلة للتعديل، لا طغيان على يدوي/قائم
        private readonly ContractAutoFillTracker _autoFill = new();
        private bool _suppressAutoFill = true;
        private Dictionary<string, TextBox> _autoFillFields = new();

        private void BuildAutoFillFieldMap()
        {
            _autoFillFields = new Dictionary<string, TextBox>
            {
                [ContractAutoFillLogic.ClientAddressKey] = ClientAddressTextBox,
                [ContractAutoFillLogic.PlotNumberKey] = PlotNumberTextBox,
                [ContractAutoFillLogic.PlotAreaKey] = PlotAreaTextBox,
                [ContractAutoFillLogic.PlotLocationKey] = PlotLocationTextBox,
                [ContractAutoFillLogic.PlotDistrictKey] = PlotDistrictTextBox,
                [ContractAutoFillLogic.PlotNeighborhoodKey] = PlotNeighborhoodTextBox,
                [ContractAutoFillLogic.OfficeNameKey] = OfficeNameTextBox,
                [ContractAutoFillLogic.OfficeAddressKey] = OfficeAddressTextBox,
                [ContractAutoFillLogic.OfficePhoneKey] = OfficePhoneTextBox,
                [ContractAutoFillLogic.EngineerNameKey] = EngineerNameTextBox,
                [ContractAutoFillLogic.EngineerPhoneKey] = EngineerPhoneTextBox,
                [ContractAutoFillLogic.EngineerTaxIdKey] = EngineerTaxIdTextBox,
                [ContractAutoFillLogic.EngineerLicenseNumberKey] = EngineerLicenseNumberTextBox,
                [ContractAutoFillLogic.EngineerOfficeAddressKey] = EngineerOfficeAddressTextBox,
            };
        }

        // يُستدعى بعد التحميل/فتح العقد القائم: بذر حماية القائم ثم تفعيل الاختيار
        private void SetupAutoFill(bool existingContract)
        {
            if (existingContract)
            {
                _autoFill.SeedExisting(_autoFillFields.Select(
                    pair => new KeyValuePair<string, string?>(pair.Key, pair.Value.Text)));
            }
            ClientComboBox.SelectionChanged += ClientComboBox_SelectionChanged;
            EngineerComboBox.SelectionChanged += EngineerComboBox_SelectionChanged;
            _suppressAutoFill = false;
        }

        private void ClientComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAutoFill) return;
            if (ClientComboBox.SelectedItem is Client client)
                ApplyAutoFills(ContractAutoFillLogic.ClientFills(client),
                    ClientAutoFillNoticeText, "العميل", force: false);
            else
                // إلغاء الاختيار يمسح ما عبّأه النظام من العميل
                // السابق وحده؛ المعدّل يدويًا/القائم يبقى
                ApplyAutoFills(ContractAutoFillLogic.EmptyClientFills(),
                    ClientAutoFillNoticeText, "العميل", force: false, clearing: true);
        }

        private void EngineerComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressAutoFill) return;
            if (EngineerComboBox.SelectedItem is Engineer engineer)
                ApplyAutoFills(ContractAutoFillLogic.EngineerFills(engineer, true),
                    EngineerAutoFillNoticeText, "المهندس", force: false);
            else
                ApplyAutoFills(ContractAutoFillLogic.EmptyEngineerFills(true),
                    EngineerAutoFillNoticeText, "المهندس", force: false, clearing: true);
        }

        /// <summary>
        /// كتابة نتائج التعبئة في الحقول وتنبيه واحد بلا إدخال زائد:
        /// ما عُبئ، أو ما احتُفظ به لأنه يدوي/من العقد القائم.
        /// التحديث الصريح (force) يطلب تأكيدًا واحدًا قبل أي طغيان.
        /// </summary>
        private void ApplyAutoFills(IReadOnlyList<ContractFieldFill> fills,
            TextBlock notice, string sourceLabel, bool force, bool clearing = false)
        {
            var applicable = fills.Where(f => _autoFillFields.ContainsKey(f.Key)).ToList();
            if (force)
            {
                var overwrites = applicable
                    .Where(f => _autoFill.WouldOverwrite(f, _autoFillFields[f.Key].Text))
                    .Select(f => f.Label).ToList();
                if (overwrites.Count > 0 && !SimpleAccountingAppNew.Services.SafeConfirm.Ask($"سيُستبدل ما عدّلته يدويًا أو ما في العقد القائم في: {string.Join("، ", overwrites)}\n" + $"ببيانات {sourceLabel} الحالية. متابعة؟", "تحديث من " + sourceLabel, yesText: "نعم، استبدل"))
                    return;
            }

            var results = force
                ? _autoFill.ForceApplyAll(applicable, key => _autoFillFields[key].Text)
                : _autoFill.ApplyAll(applicable, key => _autoFillFields[key].Text);
            foreach (var result in results)
            {
                var box = _autoFillFields[result.Key];
                if (box.Text != result.NewValue)
                    box.Text = result.NewValue;
            }

            var kept = results
                .Where(r => r.Outcome == ContractFillOutcome.KeptManualOrExisting)
                .Select(r => r.Label).ToList();
            bool changed = results.Any(r =>
                r.Outcome is ContractFillOutcome.Filled or ContractFillOutcome.Cleared);
            if (kept.Count > 0)
            {
                notice.Text = clearing
                    ? $"مُسحت البيانات المعبأة تلقائيًا من {sourceLabel} بعد إلغاء الاختيار، " +
                      $"واحتُفظ بقيم معدّلة يدويًا أو من العقد القائم: {string.Join("، ", kept)}."
                    : $"احتُفظ بقيم معدّلة يدويًا أو من العقد القائم: {string.Join("، ", kept)} — " +
                      $"زر «تحديث من {sourceLabel}» يستبدلها بعد تأكيدك.";
                notice.Visibility = Visibility.Visible;
            }
            else if (changed)
            {
                notice.Text = clearing
                    ? $"مُسحت البيانات المعبأة تلقائيًا من {sourceLabel} بعد إلغاء الاختيار."
                    : $"عُبّئت البيانات تلقائيًا من {sourceLabel} — يمكنك تعديلها، " +
                      "ولن تُستبدل تعديلاتك عند تغيير الاختيار.";
                notice.Visibility = Visibility.Visible;
            }
            else
            {
                notice.Visibility = Visibility.Collapsed;
            }
        }

        public LicenseContractForm()
        {
            InitializeComponent();
            BuildAutoFillFieldMap();
            _context = DbContextManager.GetSharedContext();
            InitializeData();
            LoadDefaultObligations();
            SetupServiceCheckboxes();
            SetupAutoFill(existingContract: false);

            this.Closed += LicenseContractForm_Closing;
            RegisterUnsavedGuard();
        }

        public LicenseContractForm(int contractId)
        {
            InitializeComponent();
            BuildAutoFillFieldMap();
            _context = DbContextManager.GetSharedContext();
            InitializeData();
            LoadDefaultObligations();
            SetupServiceCheckboxes();
            LoadContractForEditing(contractId);
            SetupAutoFill(existingContract: true);

            this.Closed += LicenseContractForm_Closing;
            RegisterUnsavedGuard();
        }

        // التسليح بعد اكتمال التحميل/التعبئة حتى لا يظهر الحوار بلا تغيير
        private void RegisterUnsavedGuard()
        {
            Loaded += (_, _) => HideShellChromeIfHosted();
            DirtyTracking.Attach(this, _dirty);
            UnsavedChangesGuard.Register(this, this);
            _dirty.Arm();
        }

        private void LicenseContractForm_Closing(object? sender, System.EventArgs e) // Closed: بعد الإغلاق الفعلي لا قبله
        {
            DbContextManager.DisposeSharedContext();
        }

        private void SetupServiceCheckboxes()
        {
            ServiceBuildingLicenseCheckBox.Checked += UpdateSelectedServices;
            ServiceBuildingLicenseCheckBox.Unchecked += UpdateSelectedServices;
            ServiceDrawingsCheckBox.Checked += UpdateSelectedServices;
            ServiceDrawingsCheckBox.Unchecked += UpdateSelectedServices;
            ServiceModifyDrawingsCheckBox.Checked += UpdateSelectedServices;
            ServiceModifyDrawingsCheckBox.Unchecked += UpdateSelectedServices;
            ServiceArchitecturalDesignCheckBox.Checked += UpdateSelectedServices;
            ServiceArchitecturalDesignCheckBox.Unchecked += UpdateSelectedServices;
            ServiceStructuralDesignCheckBox.Checked += UpdateSelectedServices;
            ServiceStructuralDesignCheckBox.Unchecked += UpdateSelectedServices;
            ServiceEMDesignCheckBox.Checked += UpdateSelectedServices;
            ServiceEMDesignCheckBox.Unchecked += UpdateSelectedServices;
            ServiceReconciliationCheckBox.Checked += UpdateSelectedServices;
            ServiceReconciliationCheckBox.Unchecked += UpdateSelectedServices;
            ServiceElectricityMeterCheckBox.Checked += UpdateSelectedServices;
            ServiceElectricityMeterCheckBox.Unchecked += UpdateSelectedServices;
            ServiceWaterMeterCheckBox.Checked += UpdateSelectedServices;
            ServiceWaterMeterCheckBox.Unchecked += UpdateSelectedServices;
            ServiceSupervisionCertificateCheckBox.Checked += UpdateSelectedServices;
            ServiceSupervisionCertificateCheckBox.Unchecked += UpdateSelectedServices;
            ServiceOperationLicenseCheckBox.Checked += UpdateSelectedServices;
            ServiceOperationLicenseCheckBox.Unchecked += UpdateSelectedServices;
            ServiceInsuranceCoverageCheckBox.Checked += UpdateSelectedServices;
            ServiceInsuranceCoverageCheckBox.Unchecked += UpdateSelectedServices;
            ServiceCivilProtectionCheckBox.Checked += UpdateSelectedServices;
            ServiceCivilProtectionCheckBox.Unchecked += UpdateSelectedServices;
            OtherServiceTextBox.TextChanged += UpdateSelectedServices;
        }

        private void UpdateSelectedServices(object sender, RoutedEventArgs e)
        {
            var selectedServices = new System.Collections.Generic.List<string>();

            if (ServiceBuildingLicenseCheckBox.IsChecked == true) selectedServices.Add("استخراج ترخيص بناء");
            if (ServiceDrawingsCheckBox.IsChecked == true) selectedServices.Add("رسومات هندسية");
            if (ServiceModifyDrawingsCheckBox.IsChecked == true) selectedServices.Add("تعديل رسومات");
            if (ServiceArchitecturalDesignCheckBox.IsChecked == true) selectedServices.Add("تصميم معماري");
            if (ServiceStructuralDesignCheckBox.IsChecked == true) selectedServices.Add("تصميم إنشائي");
            if (ServiceEMDesignCheckBox.IsChecked == true) selectedServices.Add("تصميم كهرباء وميكانيكا");
            if (ServiceReconciliationCheckBox.IsChecked == true) selectedServices.Add("إنهاء إجراءات التصالح");
            if (ServiceElectricityMeterCheckBox.IsChecked == true) selectedServices.Add("توصيل عداد كهرباء");
            if (ServiceWaterMeterCheckBox.IsChecked == true) selectedServices.Add("توصيل عداد مياه");
            if (ServiceSupervisionCertificateCheckBox.IsChecked == true) selectedServices.Add("شهادة إشراف");
            if (ServiceOperationLicenseCheckBox.IsChecked == true) selectedServices.Add("رخصة تشغيل");
            if (ServiceInsuranceCoverageCheckBox.IsChecked == true) selectedServices.Add("رفع التغطية التأمينية");
            if (ServiceCivilProtectionCheckBox.IsChecked == true) selectedServices.Add("إجراءات الحماية المدنية");

            if (!string.IsNullOrWhiteSpace(OtherServiceTextBox.Text))
            {
                selectedServices.Add($"أخرى: {OtherServiceTextBox.Text}");
            }

            if (selectedServices.Count > 0)
            {
                SelectedServicesTextBlock.Text = string.Join("، ", selectedServices);
            }
            else
            {
                SelectedServicesTextBlock.Text = "لم يتم اختيار أي خدمة بعد";
            }
        }

        private void InitializeData()
        {
            try
            {
                // Load clients
                var clients = _context.Clients.OrderBy(c => c.OwnerName).ToList();
                ClientComboBox.ItemsSource = clients;

                // Load engineers
                var engineers = _context.Engineers.OrderBy(e => e.Name).ToList();
                EngineerComboBox.ItemsSource = engineers;

                // Set default date
                ContractDatePicker.SelectedDate = DateTime.Today;

                // Generate contract number
                ContractNumberTextBox.Text = GenerateContractNumber();

                // افتراضيات المكتب من الإعدادات الموحدة (عقد جديد؛
                // فتح عقد قائم يكتب فوقها بلقطته في LoadContractForEditing)
                foreach (var fill in ContractAutoFillLogic.OfficeFills(
                             SettingsManager.CurrentSettings))
                {
                    if (_autoFillFields.TryGetValue(fill.Key, out var box))
                    {
                        box.Text = fill.Value;
                        _autoFill.NoteAutoFilled(fill.Key, fill.Value);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private string GenerateContractNumber()
        {
            // أعلى رقم تسلسلي موجود في نفس السنة + 1 — العدّ وحده يكرر الرقم بعد أي حذف
            string prefix = $"LIC-{DateTime.Now.Year}-";
            int max = 0;
            foreach (var number in _context.ProfessionalLicenseContracts
                         .Where(c => c.ContractNumber.StartsWith(prefix))
                         .Select(c => c.ContractNumber).ToList())
            {
                if (int.TryParse(number.Substring(prefix.Length), out int seq) && seq > max)
                    max = seq;
            }
            return $"{prefix}{max + 1:D3}";
        }
        /// <summary>تحويل مبلغ مكتوب بأي أرقام (عربية ٠١٢ أو إنجليزية) وفواصل آلاف إلى decimal بأمان.</summary>
        private static bool TryParseAmount(string? text, out decimal value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var normalized = new System.Text.StringBuilder();
            foreach (char ch in text.Trim())
            {
                if (ch >= '\u0660' && ch <= '\u0669') normalized.Append((char)('0' + (ch - '\u0660')));
                else if (ch == '\u066B') normalized.Append('.');
                else if (ch == '\u066C' || ch == ',') { /* فاصل آلاف */ }
                else normalized.Append(ch);
            }
            return decimal.TryParse(normalized.ToString(),
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }


        private void LoadClientData_Click(object sender, RoutedEventArgs e)
        {
            // تحديث صريح من العميل المختار — التعبئة العادية تحدث عند الاختيار نفسه
            if (ClientComboBox.SelectedItem is not Client client)
            {
                MessageBox.Show("الرجاء اختيار عميل أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ApplyAutoFills(ContractAutoFillLogic.ClientFills(client),
                ClientAutoFillNoticeText, "العميل", force: true);
        }

        private void LoadDefaultObligations()
        {
            // النص الافتراضي يملأ الفارغ فقط — لا يمسح ما عدّله
            // المستخدم يدويًا أبدًا (زر «النص الافتراضي» أيضًا)
            if (ContractAutoFillLogic.ShouldFillDefaultText(OfficeResponsibilitiesTextBox.Text))
            OfficeResponsibilitiesTextBox.Text = @"يلتزم المكتب الهندسي بما يلي:
- إعداد وتقديم المستندات المطلوبة للحصول على التراخيص.
- إعداد الرسومات الهندسية طبقًا للمعايير والاشتراطات.
- مراجعة وتعديل الرسومات وفق متطلبات الجهات المختصة.
- متابعة إجراءات استخراج التراخيص.
- تقديم الاستشارات الفنية اللازمة للعميل.";

            if (ContractAutoFillLogic.ShouldFillDefaultText(ClientResponsibilitiesTextBox.Text))
            ClientResponsibilitiesTextBox.Text = @"يلتزم العميل بما يلي:
- توفير المستندات والمعلومات المطلوبة لإتمام الخدمة.
- سداد الأتعاب وفق الجدول المتفق عليه.
- مراجعة الرسومات والموافقة عليها في الوقت المناسب.
- تقديم المعلومات اللازمة للجهات المختصة.
- الالتزام بالتعليمات الفنية للمكتب الهندسي.";
        }

        private void LoadContractForEditing(int contractId)
        {
            _editingContract = _context.ProfessionalLicenseContracts
                .Include(c => c.Client)
                .Include(c => c.Engineer)
                .FirstOrDefault(c => c.ID == contractId);

            if (_editingContract == null)
            {
                MessageBox.Show("تعذر العثور على عقد التراخيص المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ContractNumberTextBox.Text = _editingContract.ContractNumber ?? "";
            ContractDatePicker.SelectedDate = _editingContract.ContractDate;
            ClientComboBox.SelectedValue = _editingContract.ClientId;
            EngineerComboBox.SelectedValue = _editingContract.EngineerId;

            // كتلة بيانات العميل للعرض (غير محفوظة في العقد) — تُبذر محمية بعدها
            ClientAddressTextBox.Text = _editingContract.Client != null
                ? ContractAutoFillLogic.ClientAddressBlock(_editingContract.Client)
                : "";

            OfficeNameTextBox.Text = _editingContract.OfficeName ?? "";
            OfficeAddressTextBox.Text = _editingContract.OfficeAddress ?? "";
            OfficePhoneTextBox.Text = _editingContract.OfficePhone ?? "";

            // لقطة الاسم/العنوان كما حُفظت في العقد، والمهندس الحي احتياط فقط
            var engineerSnapshot = ContractAutoFillLogic.ParseEngineerDetails(
                _editingContract.EngineerDetails);
            EngineerNameTextBox.Text = engineerSnapshot.Name.Length > 0
                ? engineerSnapshot.Name : _editingContract.Engineer?.Name ?? "";
            EngineerPhoneTextBox.Text = _editingContract.EngineerPhone;
            EngineerTaxIdTextBox.Text = _editingContract.EngineerTaxId;
            EngineerLicenseNumberTextBox.Text = _editingContract.EngineerLicenseNumber;
            EngineerOfficeAddressTextBox.Text = engineerSnapshot.OfficeAddress.Length > 0
                ? engineerSnapshot.OfficeAddress
                : _editingContract.Engineer?.OfficeAddress ?? "";

            PlotNumberTextBox.Text = _editingContract.PlotNumber ?? "";
            PlotAreaTextBox.Text = _editingContract.PlotArea ?? "";
            PlotLocationTextBox.Text = _editingContract.PlotLocation ?? "";
            PlotDistrictTextBox.Text = _editingContract.PlotDistrict ?? "";
            PlotNeighborhoodTextBox.Text = _editingContract.PlotNeighborhood ?? "";

            ServiceDescriptionTextBox.Text = _editingContract.ServiceDescription;
            EstimatedDurationTextBox.Text = _editingContract.EstimatedDurationDays > 0 ? _editingContract.EstimatedDurationDays.ToString() : "";

            ServiceBuildingLicenseCheckBox.IsChecked = _editingContract.ServiceBuildingLicense;
            ServiceDrawingsCheckBox.IsChecked = _editingContract.ServiceDrawings;
            ServiceModifyDrawingsCheckBox.IsChecked = _editingContract.ServiceModifyDrawings;
            ServiceArchitecturalDesignCheckBox.IsChecked = _editingContract.ServiceArchitecturalDesign;
            ServiceStructuralDesignCheckBox.IsChecked = _editingContract.ServiceStructuralDesign;
            ServiceEMDesignCheckBox.IsChecked = _editingContract.ServiceEMDesign;
            ServiceReconciliationCheckBox.IsChecked = _editingContract.ServiceReconciliation;
            ServiceElectricityMeterCheckBox.IsChecked = _editingContract.ServiceElectricityMeter;
            ServiceWaterMeterCheckBox.IsChecked = _editingContract.ServiceWaterMeter;
            ServiceSupervisionCertificateCheckBox.IsChecked = _editingContract.ServiceSupervisionCertificate;
            ServiceOperationLicenseCheckBox.IsChecked = _editingContract.ServiceOperationLicense;
            ServiceInsuranceCoverageCheckBox.IsChecked = _editingContract.ServiceInsuranceCoverage;
            ServiceCivilProtectionCheckBox.IsChecked = _editingContract.ServiceCivilProtection;
            OtherServiceTextBox.Text = _editingContract.OtherService;

            OfficeResponsibilitiesTextBox.Text = _editingContract.OfficeResponsibilities;
            ClientResponsibilitiesTextBox.Text = _editingContract.ClientResponsibilities;

            TotalFeesTextBox.Text = _editingContract.TotalFees.ToString();
            PaymentMethodComboBox.Text = _editingContract.PaymentMethod;
            NotesTextBox.Text = _editingContract.Notes;

            DownPaymentTextBox.Text = _editingContract.HasDownPayment ? "نعم" : "";
            DownPaymentDatePicker.SelectedDate = _editingContract.DownPaymentDate;
            DownPaymentAmountTextBox.Text = _editingContract.DownPaymentAmount > 0 ? _editingContract.DownPaymentAmount.ToString() : "";
            _originalDownPaymentAmount = _editingContract.DownPaymentAmount;

            if (_editingContract.DownPaymentTransactionId.HasValue)
            {
                var linkedTx = _context.Transactions
                    .FirstOrDefault(t => t.ID == _editingContract.DownPaymentTransactionId.Value);
                if (linkedTx != null)
                    DownPaymentMethodComboBox.Text = linkedTx.PaymentCode;
            }
            RefreshDownPaymentTreasuryUi();

            UpdateSelectedServices(null, null);
        }

        private void LoadEngineerData_Click(object sender, RoutedEventArgs e)
        {
            // تحديث صريح من المهندس المختار — لا يطغى على عنوان المكتب
            // الافتراضي من الإعدادات كما كان التحميل القديم يفعل
            if (EngineerComboBox.SelectedItem is not Engineer engineer)
            {
                MessageBox.Show("الرجاء اختيار مهندس أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ApplyAutoFills(ContractAutoFillLogic.EngineerFills(engineer, true),
                EngineerAutoFillNoticeText, "المهندس", force: true);
        }

        private void LoadDefaultObligations_Click(object sender, RoutedEventArgs e)
        {
            // يملأ الفارغ فقط؛ المعدّل يدويًا لا يُمسح
            LoadDefaultObligations();
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (await SaveContractAsync())
            {
                TrySetDialogResultTrue();
                Close();
            }
        }

        private async System.Threading.Tasks.Task<bool> SaveContractAsync()
        {
            if (_isSaving) return false;
            _isSaving = true;
            SaveContractButton.IsEnabled = false;
            try
            {
                return await SaveContractCoreAsync();
            }
            finally
            {
                _isSaving = false;
                SaveContractButton.IsEnabled = true;
            }
        }

        private async System.Threading.Tasks.Task<bool> SaveContractCoreAsync()
        {
            // صلاحية الإضافة/التعديل بحسب وضع النموذج (مصفوفة v02.15.01)
            if (!PermissionService.RequireOrWarn(
                    _editingContract == null ? AppPermission.Create : AppPermission.Edit, this))
                return false;
            // المؤرشف مغلق تشغيليًا: لا تعديل ولا مزامنة قيد
            // دفعة أولى قبل إلغاء أرشفة صريح من صفحة العقود؛
            // زر التعديل معطّل له هناك أصلًا وهذا دفاع ثانٍ لو
            // فُتح النموذج بأي مسار آخر.
            if (_editingContract?.IsArchived == true)
            {
                MessageBox.Show(
                    ContractArchiveService.ArchivedEditBlockedMessage(
                        _editingContract.ContractNumber),
                    "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            try
            {
                // Validate
                if (ClientComboBox.SelectedItem == null)
                {
                    MessageBox.Show("الرجاء اختيار عميل", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (string.IsNullOrWhiteSpace(ContractNumberTextBox.Text))
                {
                    MessageBox.Show("الرجاء إدخال رقم العقد", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (!TryParseAmount(TotalFeesTextBox.Text, out decimal totalFees) || totalFees <= 0)
                {
                    MessageBox.Show("الرجاء إدخال مبلغ الأتعاب الصحيح", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                string contractNumber = ContractNumberTextBox.Text.Trim();
                bool duplicateNumber = _context.ProfessionalLicenseContracts.Any(c =>
                    c.ContractNumber == contractNumber &&
                    (_editingContract == null || c.ID != _editingContract.ID));
                if (duplicateNumber)
                {
                    MessageBox.Show($"رقم العقد {contractNumber} مستخدم في عقد آخر. اختر رقمًا مختلفًا.",
                        "رقم مكرر", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                decimal downPaymentAmount = 0;
                if (!string.IsNullOrWhiteSpace(DownPaymentAmountTextBox.Text) &&
                    (!TryParseAmount(DownPaymentAmountTextBox.Text, out downPaymentAmount) || downPaymentAmount < 0))
                {
                    MessageBox.Show("قيمة الدفعة المقدمة غير صحيحة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
                if (downPaymentAmount > totalFees)
                {
                    MessageBox.Show("الدفعة المقدمة أكبر من إجمالي الأتعاب — راجع المبلغين.",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // هل سيُنشأ/يُحدَّث قيد الخزينة مع هذا الحفظ؟
                // عقد جديد أو دفعة جديدة على عقد قائم أو قيد مرتبط أصلًا: نعم.
                // دفعة قديمة غير مرتبطة: لا تسجيل تلقائي (قد تكون مسجلة يدويًا) —
                // التسجيل بزر «تسجيل الدفعة الأولى في الخزينة» فقط.
                bool hasLinkedEntry = _editingContract?.DownPaymentTransactionId.HasValue == true;
                bool willSyncEntry = hasLinkedEntry
                    || (_editingContract == null && downPaymentAmount > 0)
                    || (_editingContract != null && _originalDownPaymentAmount == 0 && downPaymentAmount > 0);
                string downPaymentMethod = (DownPaymentMethodComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString()?.Trim()
                    ?? DownPaymentMethodComboBox.Text?.Trim() ?? "";
                if (willSyncEntry && downPaymentAmount > 0 && string.IsNullOrWhiteSpace(downPaymentMethod))
                {
                    MessageBox.Show("اختر طريقة استلام الدفعة الأولى (كاش/محفظة/بنك) لتسجيلها في الخزينة.",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // Engineer is optional for now
                // if (EngineerComboBox.SelectedItem == null)
                // {
                //     MessageBox.Show("الرجاء اختيار مهندس", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                //     return;
                // }

                // خانات المهندس كما هي في الشاشة حرفيًا: مسح خانة
                // يثبت فارغًا ولا يعود من بيانات القائمة صامتًا —
                // التعبئة الذاتية ملأتها عند الاختيار أصلًا
                string engineerPhone = EngineerPhoneTextBox.Text.Trim();
                string engineerTaxId = EngineerTaxIdTextBox.Text.Trim();
                string engineerLicenseNumber = EngineerLicenseNumberTextBox.Text.Trim();

                // المدة: فارغة عند التعديل تبقي مدة العقد القائمة
                // (لا 30 صامتة)، والافتراضي 30 لعقد جديد فقط
                string? durationError = ContractAutoFillLogic.ResolveLicenseDurationDays(
                    EstimatedDurationTextBox.Text,
                    _editingContract?.EstimatedDurationDays ?? 0,
                    isEditing: _editingContract != null,
                    out int duration);
                if (durationError != null)
                {
                    MessageBox.Show(durationError,
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // Create contract
                var contract = new ProfessionalLicenseContract
                {
                    ContractNumber = ContractNumberTextBox.Text.Trim(),
                    ContractDate = ContractDatePicker.SelectedDate ?? DateTime.Today,
                    ClientId = (int)ClientComboBox.SelectedValue,
                    OfficeName = OfficeNameTextBox.Text,
                    OfficeAddress = OfficeAddressTextBox.Text,
                    OfficePhone = OfficePhoneTextBox.Text,
                    // حقول غير موجودة في الشاشة — لا نمسحها عند التعديل
                    OfficeTaxNumber = _editingContract?.OfficeTaxNumber ?? "",
                    OfficeLicenseNumber = _editingContract?.OfficeLicenseNumber ?? "",
                    EngineerId = EngineerComboBox.SelectedValue != null ? (int)EngineerComboBox.SelectedValue : 0,
                    EngineerPhone = engineerPhone,
                    EngineerTaxId = engineerTaxId,
                    EngineerLicenseNumber = engineerLicenseNumber,
                    EngineerDetails = $"الاسم: {EngineerNameTextBox.Text}\nعنوان المكتب: {EngineerOfficeAddressTextBox.Text}",
                    PlotNumber = PlotNumberTextBox.Text,
                    PlotArea = PlotAreaTextBox.Text,
                    PlotLocation = PlotLocationTextBox.Text,
                    PlotDistrict = PlotDistrictTextBox.Text,
                    PlotNeighborhood = PlotNeighborhoodTextBox.Text,
                    ServiceType = ServiceDescriptionTextBox.Text,
                    ServiceDescription = ServiceDescriptionTextBox.Text,
                    ServiceBuildingLicense = ServiceBuildingLicenseCheckBox.IsChecked ?? false,
                    ServiceDrawings = ServiceDrawingsCheckBox.IsChecked ?? false,
                    ServiceModifyDrawings = ServiceModifyDrawingsCheckBox.IsChecked ?? false,
                    ServiceArchitecturalDesign = ServiceArchitecturalDesignCheckBox.IsChecked ?? false,
                    ServiceStructuralDesign = ServiceStructuralDesignCheckBox.IsChecked ?? false,
                    ServiceEMDesign = ServiceEMDesignCheckBox.IsChecked ?? false,
                    ServiceReconciliation = ServiceReconciliationCheckBox.IsChecked ?? false,
                    ServiceElectricityMeter = ServiceElectricityMeterCheckBox.IsChecked ?? false,
                    ServiceWaterMeter = ServiceWaterMeterCheckBox.IsChecked ?? false,
                    ServiceSupervisionCertificate = ServiceSupervisionCertificateCheckBox.IsChecked ?? false,
                    ServiceOperationLicense = ServiceOperationLicenseCheckBox.IsChecked ?? false,
                    ServiceInsuranceCoverage = ServiceInsuranceCoverageCheckBox.IsChecked ?? false,
                    ServiceCivilProtection = ServiceCivilProtectionCheckBox.IsChecked ?? false,
                    OtherService = OtherServiceTextBox.Text,
                    OfficeResponsibilities = OfficeResponsibilitiesTextBox.Text,
                    ClientResponsibilities = ClientResponsibilitiesTextBox.Text,
                    TotalFees = totalFees,
                    PaymentMethod = PaymentMethodComboBox.Text,
                    PaymentSchedule = _editingContract?.PaymentSchedule ?? "",
                    HasDownPayment = ContractAutoFillLogic.ParseHasDownPayment(DownPaymentTextBox.Text, downPaymentAmount),
                    DownPaymentDate = DownPaymentDatePicker.SelectedDate,
                    DownPaymentAmount = downPaymentAmount,
                    EstimatedDurationDays = duration,
                    // عند التعديل لا نعيد ضبط البداية لليوم — تاريخ البدء الأصلي يبقى، والنهاية تُحسب منه
                    StartDate = _editingContract?.StartDate ?? (ContractDatePicker.SelectedDate ?? DateTime.Today),
                    EndDate = (_editingContract?.StartDate ?? (ContractDatePicker.SelectedDate ?? DateTime.Today)).AddDays(duration),
                    Notes = NotesTextBox.Text,
                    CreatedAt = DateTime.Now
                };

                var savedContract = _editingContract ?? contract;
                using var dbTransaction = await _context.Database.BeginTransactionAsync();
                if (_editingContract == null)
                {
                    _context.ProfessionalLicenseContracts.Add(contract);
                }
                else
                {
                    // Update existing contract
                    // حالة الأرشفة ليست حقلًا في الشاشة: تُنسخ من
                    // القائم لكائن التعديل ثم تُعاد صراحة أدناه،
                    // فلا يكتب أي نسخ حقول افتراضي الكائن الجديد
                    // (false/null) فوقها فيلغي الأرشفة صامتًا
                    ContractArchiveService.PreserveArchiveState(
                        _editingContract, contract);
                    _editingContract.ContractNumber = contract.ContractNumber;
                    _editingContract.ContractDate = contract.ContractDate;
                    _editingContract.ClientId = contract.ClientId;
                    _editingContract.EngineerId = contract.EngineerId;
                    _editingContract.OfficeName = contract.OfficeName;
                    _editingContract.OfficeAddress = contract.OfficeAddress;
                    _editingContract.OfficePhone = contract.OfficePhone;
                    _editingContract.EngineerPhone = contract.EngineerPhone;
                    _editingContract.EngineerTaxId = contract.EngineerTaxId;
                    _editingContract.EngineerLicenseNumber = contract.EngineerLicenseNumber;
                    _editingContract.EngineerDetails = contract.EngineerDetails;
                    _editingContract.PlotNumber = contract.PlotNumber;
                    _editingContract.PlotArea = contract.PlotArea;
                    _editingContract.PlotLocation = contract.PlotLocation;
                    _editingContract.PlotDistrict = contract.PlotDistrict;
                    _editingContract.PlotNeighborhood = contract.PlotNeighborhood;
                    _editingContract.ServiceType = contract.ServiceType;
                    _editingContract.ServiceDescription = contract.ServiceDescription;
                    _editingContract.ServiceBuildingLicense = contract.ServiceBuildingLicense;
                    _editingContract.ServiceDrawings = contract.ServiceDrawings;
                    _editingContract.ServiceModifyDrawings = contract.ServiceModifyDrawings;
                    _editingContract.ServiceArchitecturalDesign = contract.ServiceArchitecturalDesign;
                    _editingContract.ServiceStructuralDesign = contract.ServiceStructuralDesign;
                    _editingContract.ServiceEMDesign = contract.ServiceEMDesign;
                    _editingContract.ServiceReconciliation = contract.ServiceReconciliation;
                    _editingContract.ServiceElectricityMeter = contract.ServiceElectricityMeter;
                    _editingContract.ServiceWaterMeter = contract.ServiceWaterMeter;
                    _editingContract.ServiceSupervisionCertificate = contract.ServiceSupervisionCertificate;
                    _editingContract.ServiceOperationLicense = contract.ServiceOperationLicense;
                    _editingContract.ServiceInsuranceCoverage = contract.ServiceInsuranceCoverage;
                    _editingContract.ServiceCivilProtection = contract.ServiceCivilProtection;
                    _editingContract.OtherService = contract.OtherService;
                    _editingContract.OfficeResponsibilities = contract.OfficeResponsibilities;
                    _editingContract.ClientResponsibilities = contract.ClientResponsibilities;
                    _editingContract.TotalFees = contract.TotalFees;
                    _editingContract.PaymentMethod = contract.PaymentMethod;
                    _editingContract.PaymentSchedule = contract.PaymentSchedule;
                    _editingContract.HasDownPayment = contract.HasDownPayment;
                    _editingContract.DownPaymentDate = contract.DownPaymentDate;
                    _editingContract.DownPaymentAmount = contract.DownPaymentAmount;
                    _editingContract.EstimatedDurationDays = contract.EstimatedDurationDays;
                    _editingContract.StartDate = contract.StartDate;
                    _editingContract.EndDate = contract.EndDate;
                    _editingContract.Notes = contract.Notes;
                    _editingContract.IsArchived = contract.IsArchived;
                    _editingContract.ArchivedAt = contract.ArchivedAt;
                    _editingContract.UpdatedAt = DateTime.Now;

                    _context.ProfessionalLicenseContracts.Update(_editingContract);
                }

                await _context.SaveChangesAsync();

                if (willSyncEntry)
                {
                    await SyncDownPaymentEntryAsync(savedContract, downPaymentAmount, downPaymentMethod);
                    await _context.SaveChangesAsync();
                }
                await dbTransaction.CommitAsync();
                if (willSyncEntry)
                    SharedServices.TreasuryEvents.RaiseTransactionUpdated();

                _dirty.MarkClean();
                MessageBox.Show("تم حفظ العقد بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ عقد التراخيص", ex.InnerException ?? ex);
                return false;
            }
        }


        // ===== الدفعة الأولى في الخزينة =====
        // الاتفاقية نفسها في AccountsContent: معاملة وارد للعميل + مرآة خزينة مرتبطة بها.

        private void RefreshDownPaymentTreasuryUi()
        {
            // المؤرشف مغلق: لا زر تسجيل قيد جديد له أصلًا
            bool legacyUnregistered = _editingContract != null
                && !_editingContract.IsArchived
                && _editingContract.DownPaymentAmount > 0
                && !_editingContract.DownPaymentTransactionId.HasValue;
            RegisterDownPaymentButton.Visibility = legacyUnregistered ? Visibility.Visible : Visibility.Collapsed;
            DownPaymentTreasuryStatusText.Visibility = legacyUnregistered ? Visibility.Visible : Visibility.Collapsed;
            if (legacyUnregistered)
            {
                DownPaymentTreasuryStatusText.Text =
                    "تنبيه: الدفعة الأولى لهذا العقد غير مسجلة في الخزينة. " +
                    "إن لم تكن سجلتها يدويًا في حسابات العميل، اختر طريقة الاستلام واضغط الزر لتسجيلها الآن.";
            }
        }

        private string DownPaymentItem(ProfessionalLicenseContract contract) =>
            $"دفعة أولى - عقد ترخيص {contract.ContractNumber}";

        /// <summary>إنشاء معاملة الدفعة الأولى ومرآتها وربطها بالعقد. لا يحفظ — الحفظ على المستدعي.</summary>
        private async System.Threading.Tasks.Task CreateDownPaymentEntryAsync(
            ProfessionalLicenseContract contract, decimal amount, string method, DateTime date)
        {
            var client = await _context.Clients.FindAsync(contract.ClientId);
            string clientName = client?.OwnerName ?? "";
            var tx = new Transaction
            {
                ClientId = contract.ClientId,
                // ربط صريح بالعقد (بند 18) حتى يُحسب في محصّل أتعابه
                ProfessionalLicenseContractId = contract.ID > 0 ? contract.ID : null,
                Item = DownPaymentItem(contract),
                Amount = amount,
                Date = date,
                Notes = $"دفعة أولى لعقد الترخيص {contract.ContractNumber}",
                Type = TransactionType.Income,
                PaymentCode = method,
                Operation = method,
                PaymentStatus = "Paid",
                FromAccount = string.Empty,
                ToAccount = string.Empty,
                IsArchived = false
            };
            _context.Transactions.Add(tx);
            await _context.SaveChangesAsync(); // للحصول على معرف المعاملة قبل المرآة والربط

            string treasuryAccountName = method == "بنك" ? "حساب بنكي" : method;
            if (!await _context.TreasuryAccounts.AnyAsync(t => t.AccountName == treasuryAccountName))
            {
                _context.TreasuryAccounts.Add(new TreasuryAccount
                {
                    AccountName = treasuryAccountName,
                    LastUpdated = DateTime.Now
                });
            }
            _context.TreasuryTransactions.Add(new TreasuryTransaction
            {
                Type = TransactionType.Income,
                Date = date,
                Amount = amount,
                Description = $"معاملة للعميل {clientName} - {tx.Item}",
                FromAccount = clientName,
                ToAccount = treasuryAccountName,
                RelatedAccountId = tx.ID
            });
            contract.DownPaymentTransactionId = tx.ID;
        }

        /// <summary>مزامنة قيد الدفعة الأولى مع قيم النموذج: إنشاء/تحديث في مكانه/حذف عند التصفير.</summary>
        private async System.Threading.Tasks.Task SyncDownPaymentEntryAsync(
            ProfessionalLicenseContract contract, decimal amount, string method)
        {
            DateTime date = contract.DownPaymentDate ?? contract.ContractDate;
            if (!contract.DownPaymentTransactionId.HasValue)
            {
                if (amount > 0)
                    await CreateDownPaymentEntryAsync(contract, amount, method, date);
                return;
            }

            var tx = await _context.Transactions
                .FirstOrDefaultAsync(t => t.ID == contract.DownPaymentTransactionId.Value);
            if (tx == null)
            {
                // الربط يشير لمعاملة محذوفة — نعيد الإنشاء بدل ترك العقد بلا قيد
                contract.DownPaymentTransactionId = null;
                if (amount > 0)
                    await CreateDownPaymentEntryAsync(contract, amount, method, date);
                return;
            }

            var mirrors = await _context.TreasuryTransactions
                .Where(t => t.RelatedAccountId == tx.ID && t.Type == TransactionType.Income)
                .ToListAsync();

            if (amount <= 0)
            {
                _context.TreasuryTransactions.RemoveRange(mirrors);
                _context.Transactions.Remove(tx);
                contract.DownPaymentTransactionId = null;
                return;
            }

            var client = await _context.Clients.FindAsync(contract.ClientId);
            string clientName = client?.OwnerName ?? "";
            string treasuryAccountName = method == "بنك" ? "حساب بنكي" : method;

            tx.ClientId = contract.ClientId;
            tx.ProfessionalLicenseContractId = contract.ID;
            tx.Item = DownPaymentItem(contract);
            tx.Amount = amount;
            tx.Date = date;
            tx.PaymentCode = method;
            tx.Operation = method;
            tx.PaymentStatus = "Paid";

            if (mirrors.Count == 0)
            {
                _context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Type = TransactionType.Income,
                    Date = date,
                    Amount = amount,
                    Description = $"معاملة للعميل {clientName} - {tx.Item}",
                    FromAccount = clientName,
                    ToAccount = treasuryAccountName,
                    RelatedAccountId = tx.ID
                });
            }
            else
            {
                var mirror = mirrors[0];
                mirror.Date = date;
                mirror.Amount = amount;
                mirror.Description = $"معاملة للعميل {clientName} - {tx.Item}";
                mirror.FromAccount = clientName;
                mirror.ToAccount = treasuryAccountName;
                // أي مرايا مكررة زائدة تُحذف حتى لا يتضاعف القيد
                if (mirrors.Count > 1)
                    _context.TreasuryTransactions.RemoveRange(mirrors.Skip(1));
            }
        }

        /// <summary>تسجيل دفعة عقد قديم في الخزينة بطلب صريح — لا تسجيل تلقائي بأثر رجعي.</summary>
        private async void RegisterDownPaymentButton_Click(object sender, RoutedEventArgs e)
        {
            // نفس حارس الحفظ: لا تسجيل دفعة مزدوج بنقر متكرر،
            // ولا تسجيل أثناء حفظ جارٍ (والعكس)
            if (_isSaving) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, this))
                return;
            _isSaving = true;
            RegisterDownPaymentButton.IsEnabled = false;
            SaveContractButton.IsEnabled = false;
            try
            {
                if (_editingContract == null || _editingContract.DownPaymentTransactionId.HasValue)
                    return;
                if (_editingContract.IsArchived)
                {
                    MessageBox.Show(
                        ContractArchiveService.ArchivedEditBlockedMessage(
                            _editingContract.ContractNumber),
                        "عقد مؤرشف", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (!TryParseAmount(DownPaymentAmountTextBox.Text, out decimal amount) || amount <= 0)
                {
                    MessageBox.Show("قيمة الدفعة المقدمة غير صحيحة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                if (!TryParseAmount(TotalFeesTextBox.Text, out decimal totalFees) || amount > totalFees)
                {
                    MessageBox.Show("الدفعة المقدمة أكبر من إجمالي الأتعاب — راجع المبلغين.",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                string method = (DownPaymentMethodComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString()?.Trim()
                    ?? DownPaymentMethodComboBox.Text?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(method))
                {
                    MessageBox.Show("اختر طريقة استلام الدفعة الأولى (كاش/محفظة/بنك) أولًا.",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"سيُسجَّل مبلغ {amount:N2} جنيه كوارد للعميل في حساباته والخزينة ({method}).\n" + "تأكد أنك لم تسجل هذه الدفعة يدويًا من قبل حتى لا تتكرر. متابعة؟", "تسجيل الدفعة الأولى في الخزينة");
                if (!confirm)
                    return;

                using var dbTransaction = await _context.Database.BeginTransactionAsync();
                _editingContract.DownPaymentAmount = amount;
                _editingContract.HasDownPayment = true;
                _editingContract.DownPaymentDate = DownPaymentDatePicker.SelectedDate;
                await CreateDownPaymentEntryAsync(_editingContract, amount, method,
                    _editingContract.DownPaymentDate ?? _editingContract.ContractDate);
                await _context.SaveChangesAsync();
                await dbTransaction.CommitAsync();

                _originalDownPaymentAmount = amount;
                RefreshDownPaymentTreasuryUi();
                SharedServices.TreasuryEvents.RaiseTransactionUpdated();
                MessageBox.Show("تم تسجيل الدفعة الأولى في الخزينة وربطها بالعقد.\n" +
                                "أي تعديلات أخرى في النموذج تُحفظ بزر حفظ العقد.",
                    "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تسجيل الدفعة الأولى لعقد التراخيص", ex.InnerException ?? ex);
            }
            finally
            {
                _isSaving = false;
                RegisterDownPaymentButton.IsEnabled = true;
                SaveContractButton.IsEnabled = true;
            }
        }

        private void LoadDefaultObligationsButton_Click(object sender, RoutedEventArgs e)
        {
            LoadDefaultObligations();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            // بلا DialogResult مسبق: الإغلاق يمر بحارس التغييرات أولًا
            this.Close();
        }

        // داخل Shell زرّا «الرئيسية/الخروج» مكرران: يُخفيان
        // حين المالك هو الـShell. الرجوع/الإلغاء (بحارس
        // التغييرات) هو مخرج الحوار المستضاف.
        private void HideShellChromeIfHosted()
        {
            if (Owner is SimpleAccountingAppNew.Views.Shell.ShellWindow)
            {
                HomeButton.Visibility = Visibility.Collapsed;
                ExitButton.Visibility = Visibility.Collapsed;
            }
        }

        private async void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            // حارس تغييرات النموذج أولًا، ثم إغلاق الحوار
            // والعودة لرئيسية Shell المستضافة.
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            Close();
            Views.Shell.ShellWindow.GoHome();
        }

        private async void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                Application.Current.Shutdown();
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
