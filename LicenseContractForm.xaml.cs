using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SimpleAccountingAppNew.Models;
using System;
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
        // قيمة الدفعة الأولى كما كانت محفوظة عند فتح النموذج — للتمييز بين
        // دفعة قديمة غير مسجلة في الخزينة (لا تُسجَّل تلقائيًا) ودفعة جديدة
        private decimal _originalDownPaymentAmount;

        public LicenseContractForm()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            InitializeData();
            LoadDefaultObligations();
            SetupServiceCheckboxes();

            this.Closed += LicenseContractForm_Closing;
            RegisterUnsavedGuard();
        }

        public LicenseContractForm(int contractId)
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            InitializeData();
            LoadDefaultObligations();
            SetupServiceCheckboxes();
            LoadContractForEditing(contractId);

            this.Closed += LicenseContractForm_Closing;
            RegisterUnsavedGuard();
        }

        // التسليح بعد اكتمال التحميل/التعبئة حتى لا يظهر الحوار بلا تغيير
        private void RegisterUnsavedGuard()
        {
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
            try
            {
                var client = ClientComboBox.SelectedItem as Client;
                if (client == null)
                {
                    MessageBox.Show("الرجاء اختيار عميل أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Load client data into fields
                ClientAddressTextBox.Text = $"الاسم: {client.OwnerName}\n" +
                                         $"العنوان: {client.Address}\n" +
                                         $"المدينة: {client.CityAndGovernorate}\n" +
                                         $"رقم الهاتف: {client.PhoneNumber}\n" +
                                         $"رقم البطاقة: {client.IDCardNumber}\n" +
                                         $"رقم القطعة: {client.PieceNumber}\n" +
                                         $"الحي: {client.NeighborhoodNumber}\n" +
                                         $"المنطقة: {client.DistrictNumber}";

                // Load plot data
                PlotNumberTextBox.Text = client.PieceNumber;
                PlotAreaTextBox.Text = client.LandArea.ToString();
                PlotLocationTextBox.Text = client.CityAndGovernorate;
                PlotDistrictTextBox.Text = client.NeighborhoodNumber;
                PlotNeighborhoodTextBox.Text = client.DistrictNumber;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل بيانات العميل: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadDefaultObligations()
        {
            // Office responsibilities default text
            OfficeResponsibilitiesTextBox.Text = @"يلتزم المكتب الهندسي بما يلي:
- إعداد وتقديم المستندات المطلوبة للحصول على التراخيص.
- إعداد الرسومات الهندسية طبقًا للمعايير والاشتراطات.
- مراجعة وتعديل الرسومات وفق متطلبات الجهات المختصة.
- متابعة إجراءات استخراج التراخيص.
- تقديم الاستشارات الفنية اللازمة للعميل.";

            // Client responsibilities default text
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

            OfficeNameTextBox.Text = _editingContract.OfficeName ?? "";
            OfficeAddressTextBox.Text = _editingContract.OfficeAddress ?? "";
            OfficePhoneTextBox.Text = _editingContract.OfficePhone ?? "";

            EngineerNameTextBox.Text = _editingContract.Engineer?.Name ?? "";
            EngineerPhoneTextBox.Text = _editingContract.EngineerPhone;
            EngineerTaxIdTextBox.Text = _editingContract.EngineerTaxId;
            EngineerLicenseNumberTextBox.Text = _editingContract.EngineerLicenseNumber;
            EngineerOfficeAddressTextBox.Text = _editingContract.Engineer?.OfficeAddress ?? "";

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
            try
            {
                var engineer = EngineerComboBox.SelectedItem as Engineer;
                if (engineer == null)
                {
                    MessageBox.Show("الرجاء اختيار مهندس أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Load engineer details into separate fields
                EngineerNameTextBox.Text = engineer.Name;
                EngineerPhoneTextBox.Text = engineer.PhoneNumber;
                EngineerTaxIdTextBox.Text = engineer.TaxCardNumber;
                EngineerLicenseNumberTextBox.Text = engineer.EngineeringRegistry;
                EngineerOfficeAddressTextBox.Text = engineer.OfficeAddress ?? "غير محدد";

                // Also populate office fields
                OfficeAddressTextBox.Text = engineer.OfficeAddress ?? string.Empty;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل بيانات المهندس: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadDefaultObligations_Click(object sender, RoutedEventArgs e)
        {
            // Office responsibilities default text
            if (string.IsNullOrWhiteSpace(OfficeResponsibilitiesTextBox.Text))
            {
                OfficeResponsibilitiesTextBox.Text = @"يلتزم المكتب الهندسي بما يلي:
- إعداد وتقديم المستندات المطلوبة للحصول على التراخيص.
- إعداد الرسومات الهندسية طبقًا للمعايير والاشتراطات.
- مراجعة وتعديل الرسومات وفق متطلبات الجهات المختصة.
- متابعة إجراءات استخراج التراخيص.
- تقديم الاستشارات الفنية اللازمة للعميل.";
            }

            // Client responsibilities default text
            if (string.IsNullOrWhiteSpace(ClientResponsibilitiesTextBox.Text))
            {
                ClientResponsibilitiesTextBox.Text = @"يلتزم العميل بما يلي:
- توفير المستندات والمعلومات المطلوبة لإتمام الخدمة.
- سداد الأتعاب وفق الجدول المتفق عليه.
- مراجعة الرسومات والموافقة عليها في الوقت المناسب.
- تقديم المعلومات اللازمة للجهات المختصة.
- الالتزام بالتعليمات الفنية للمكتب الهندسي.";
            }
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

                // Get engineer data if selected
                var selectedEngineer = EngineerComboBox.SelectedItem as Engineer;
                // ما كتبه المستخدم في الخانات يعلو على بيانات القائمة — لا نمسح تعديله اليدوي
                string engineerPhone = !string.IsNullOrWhiteSpace(EngineerPhoneTextBox.Text)
                    ? EngineerPhoneTextBox.Text.Trim() : selectedEngineer?.PhoneNumber ?? "";
                string engineerTaxId = !string.IsNullOrWhiteSpace(EngineerTaxIdTextBox.Text)
                    ? EngineerTaxIdTextBox.Text.Trim() : selectedEngineer?.TaxCardNumber ?? "";
                string engineerLicenseNumber = !string.IsNullOrWhiteSpace(EngineerLicenseNumberTextBox.Text)
                    ? EngineerLicenseNumberTextBox.Text.Trim() : selectedEngineer?.EngineeringRegistry ?? "";

                // Parse duration
                int duration = 30; // default
                if (!string.IsNullOrWhiteSpace(EstimatedDurationTextBox.Text))
                {
                    if (!int.TryParse(EstimatedDurationTextBox.Text.Trim(), out int parsedDuration) || parsedDuration <= 0)
                    {
                        MessageBox.Show("المدة المتوقعة يجب أن تكون عدد أيام صحيحًا أكبر من صفر.",
                            "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }
                    duration = parsedDuration;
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
                    OfficeTaxNumber = "",
                    OfficeLicenseNumber = "",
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
                    HasDownPayment = downPaymentAmount > 0 || !string.IsNullOrWhiteSpace(DownPaymentTextBox.Text),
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
                MessageBox.Show($"خطأ في الحفظ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }


        // ===== الدفعة الأولى في الخزينة =====
        // الاتفاقية نفسها في AccountsForm: معاملة وارد للعميل + مرآة خزينة مرتبطة بها.

        private void RefreshDownPaymentTreasuryUi()
        {
            bool legacyUnregistered = _editingContract != null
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
            try
            {
                if (_editingContract == null || _editingContract.DownPaymentTransactionId.HasValue)
                    return;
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
                var confirm = MessageBox.Show(
                    $"سيُسجَّل مبلغ {amount:N2} جنيه كوارد للعميل في حساباته والخزينة ({method}).\n" +
                    "تأكد أنك لم تسجل هذه الدفعة يدويًا من قبل حتى لا تتكرر. متابعة؟",
                    "تسجيل الدفعة الأولى في الخزينة", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes)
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
                MessageBox.Show($"خطأ في تسجيل الدفعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(this, new HomePage());
        }

        private async void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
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
