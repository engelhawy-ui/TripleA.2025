using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class LicenseContractForm : Window
    {
        private readonly AppDbContext _context;
        private ProfessionalLicenseContract? _editingContract;

        public LicenseContractForm()
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            InitializeData();
            LoadDefaultObligations();
            SetupServiceCheckboxes();

            this.Closing += LicenseContractForm_Closing;
        }

        public LicenseContractForm(int contractId)
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            InitializeData();
            LoadDefaultObligations();
            SetupServiceCheckboxes();
            LoadContractForEditing(contractId);

            this.Closing += LicenseContractForm_Closing;
        }

        private void LicenseContractForm_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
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
            string year = DateTime.Now.Year.ToString();
            int count = _context.ProfessionalLicenseContracts.Count() + 1;
            return $"LIC-{year}-{count:D3}";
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
            try
            {
                // Validate
                if (ClientComboBox.SelectedItem == null)
                {
                    MessageBox.Show("الرجاء اختيار عميل", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (string.IsNullOrWhiteSpace(ContractNumberTextBox.Text))
                {
                    MessageBox.Show("الرجاء إدخال رقم العقد", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                if (!decimal.TryParse(TotalFeesTextBox.Text, out decimal totalFees) || totalFees <= 0)
                {
                    MessageBox.Show("الرجاء إدخال مبلغ الأتعاب الصحيح", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // Engineer is optional for now
                // if (EngineerComboBox.SelectedItem == null)
                // {
                //     MessageBox.Show("الرجاء اختيار مهندس", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                //     return;
                // }

                // Get engineer data if selected
                var selectedEngineer = EngineerComboBox.SelectedItem as Engineer;
                string engineerPhone = selectedEngineer?.PhoneNumber ?? "";
                string engineerTaxId = selectedEngineer?.TaxCardNumber ?? "";
                string engineerLicenseNumber = selectedEngineer?.EngineeringRegistry ?? "";

                // Parse duration
                int duration = 30; // default
                if (!string.IsNullOrWhiteSpace(EstimatedDurationTextBox.Text) && int.TryParse(EstimatedDurationTextBox.Text, out int parsedDuration))
                {
                    duration = parsedDuration;
                }

                // Create contract
                var contract = new ProfessionalLicenseContract
                {
                    ContractNumber = ContractNumberTextBox.Text,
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
                    PaymentSchedule = "",
                    HasDownPayment = !string.IsNullOrWhiteSpace(DownPaymentTextBox.Text),
                    DownPaymentDate = DownPaymentDatePicker.SelectedDate,
                    DownPaymentAmount = decimal.TryParse(DownPaymentAmountTextBox.Text, out decimal downPaymentAmount) ? downPaymentAmount : 0,
                    EstimatedDurationDays = duration,
                    StartDate = DateTime.Today,
                    EndDate = DateTime.Today.AddDays(duration),
                    Notes = NotesTextBox.Text,
                    CreatedAt = DateTime.Now
                };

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

                MessageBox.Show("تم حفظ العقد بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                this.DialogResult = true;
                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الحفظ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadDefaultObligationsButton_Click(object sender, RoutedEventArgs e)
        {
            LoadDefaultObligations();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            HomePage homePage = new HomePage();
            homePage.Show();
            this.Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
            this.Close();
        }
    }
}
