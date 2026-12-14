using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew
{
    public partial class SupervisionContractForm : Window,
        IUnsavedChangesSource, IKeyboardShortcutHost
    {
        // حارس التغييرات غير المحفوظة (بند 8): يُسلَّح بعد التحميل فقط
        private readonly DirtyTracker _dirty = new();
        public bool HasUnsavedChanges => _dirty.IsDirty;
        public string UnsavedChangesTitle => "عقد الإشراف";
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
        private ProfessionalSupervisionContract? _editingContract;

        public SupervisionContractForm()
            : this(null)
        {
        }

        public SupervisionContractForm(int? contractId)
        {
            InitializeComponent();
            _context = DbContextManager.GetSharedContext();
            InitializeData();

            if (contractId.HasValue)
            {
                LoadContractForEditing(contractId.Value);
            }

            this.Closed += SupervisionContractForm_Closing;

            // التسليح بعد اكتمال التحميل/التعبئة حتى لا يظهر الحوار بلا تغيير
            DirtyTracking.Attach(this, _dirty);
            UnsavedChangesGuard.Register(this, this);
            _dirty.Arm();
        }

        private void SupervisionContractForm_Closing(object? sender, System.EventArgs e) // Closed: بعد الإغلاق الفعلي لا قبله
        {
            DbContextManager.DisposeSharedContext();
        }

        private void InitializeData()
        {
            try
            {
                var clients = _context.Clients.OrderBy(c => c.OwnerName).ToList();
                ClientComboBox.ItemsSource = clients;

                var engineers = _context.Engineers.OrderBy(e => e.Name).ToList();
                EngineerComboBox.ItemsSource = engineers;

                ContractDatePicker.SelectedDate = DateTime.Today;
                ContractNumberTextBox.Text = GenerateContractNumber();
            
            // Load default obligations for new contracts
            EngineerObligationsTextBox.Text = @"يلتزم المهندس بما يلي:
- متابعة الأعمال محل الإشراف ومراجعة تنفيذها طبقًا للرسومات والمواصفات المتفق عليها.
- إبداء الملاحظات الفنية اللازمة أثناء مراحل التنفيذ.
- متابعة جودة التنفيذ في حدود الأعمال المشمولة بالعقد.
- تنبيه المالك إلى أي مخالفات أو أخطاء تنفيذية جوهرية يتم ملاحظتها أثناء الزيارات.
- متابعة الأعمال أثناء الزيارات المتفق عليها، دون أن يُعد ذلك إشرافًا مستمرًا أو تواجدًا دائمًا بموقع العمل.";

            OwnerObligationsTextBox.Text = @"يلتزم المالك بما يلي:
- توفير الرسومات والمستندات اللازمة للتنفيذ.
- الالتزام بتوفير العمالة والمقاولين والخامات اللازمة لتنفيذ الأعمال.
- إخطار المهندس بمواعيد الأعمال التي تحتاج إلى مراجعة أو معاينة.
- عدم تنفيذ أي أعمال مخالفة للرسومات أو التعليمات الفنية التي تم إبلاغه بها.
- سداد أتعاب المهندس في المواعيد المتفق عليها.";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadContractForEditing(int contractId)
        {
            _editingContract = _context.ProfessionalSupervisionContracts
                .Include(c => c.Client)
                .Include(c => c.Engineer)
                .FirstOrDefault(c => c.ID == contractId);

            if (_editingContract == null)
            {
                MessageBox.Show("تعذر العثور على عقد الإشراف المحدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ContractNumberTextBox.Text = _editingContract.ContractNumber;
            ContractDatePicker.SelectedDate = _editingContract.ContractDate;
            ClientComboBox.SelectedValue = _editingContract.ClientId;
            EngineerComboBox.SelectedValue = _editingContract.EngineerId;

            OfficeNameTextBox.Text = _editingContract.OfficeName;
            OfficeAddressTextBox.Text = _editingContract.OfficeAddress;
            OfficePhoneTextBox.Text = _editingContract.OfficePhone;
            EngineerPhoneTextBox.Text = _editingContract.EngineerPhone;
            EngineerTaxIdTextBox.Text = _editingContract.EngineerTaxId;
            EngineerLicenseNumberTextBox.Text = _editingContract.EngineerLicenseNumber;

            ClientAddressTextBox.Text = $"الاسم: {_editingContract.Client?.OwnerName}\n" +
                $"العنوان: {_editingContract.Client?.Address}\n" +
                $"رقم البطاقة: {_editingContract.Client?.IDCardNumber}";

            PlotNumberTextBox.Text = _editingContract.PlotNumber;
            PlotAreaTextBox.Text = _editingContract.PlotArea;
            PlotLocationTextBox.Text = _editingContract.PlotLocation;
            PlotDistrictTextBox.Text = _editingContract.PlotDistrict;
            PlotNeighborhoodTextBox.Text = _editingContract.PlotNeighborhood;
            BuildingLicenseNumberTextBox.Text = _editingContract.BuildingLicenseNumber;
            BuildingModelTextBox.Text = _editingContract.BuildingModel;
            ProjectNameTextBox.Text = _editingContract.ProjectName;
            ScopeConcreteWorksCheckBox.IsChecked = _editingContract.ScopeConcreteWorks;
            ScopeMasonryWorksCheckBox.IsChecked = _editingContract.ScopeMasonryWorks;
            ScopePlasterWorksCheckBox.IsChecked = _editingContract.ScopePlasterWorks;
            ScopeInsulationWorksCheckBox.IsChecked = _editingContract.ScopeInsulationWorks;
            ScopeFlooringWorksCheckBox.IsChecked = _editingContract.ScopeFlooringWorks;
            ScopePaintingWorksCheckBox.IsChecked = _editingContract.ScopePaintingWorks;
            ScopeFinishingWorksCheckBox.IsChecked = _editingContract.ScopeFinishingWorks;
            ScopePlumbingWorksCheckBox.IsChecked = _editingContract.ScopePlumbingWorks;
            ScopeElectricalWorksCheckBox.IsChecked = _editingContract.ScopeElectricalWorks;
            ScopeOtherWorkTextBox.Text = _editingContract.ScopeOtherWork;

            EngineerObligationsTextBox.Text = _editingContract.EngineerObligations;
            OwnerObligationsTextBox.Text = _editingContract.OwnerObligations;
            NotesTextBox.Text = _editingContract.Notes;
            PaymentMethodComboBox.Text = _editingContract.PaymentMethod;
            PaymentScheduleTextBox.Text = _editingContract.PaymentSchedule;
            ContractDurationTextBox.Text = _editingContract.ContractDuration;
            
            // [W3] ContractEndDate نص حر قديم قد لا يكون تاريخًا صالحًا — TryParse بدل Parse حتى لا تنهار شاشة التعديل
            ContractEndDateDatePicker.SelectedDate = _editingContract.EndDate
                ?? (DateTime.TryParse(_editingContract.ContractEndDate, out var parsedEndDate) ? parsedEndDate : (DateTime?)null);
            VisitScheduleTextBox.Text = _editingContract.VisitSchedule;
            FeeBasisTextBox.Text = _editingContract.FeeBasisDescription;

            var feeTypeItem = FeesTypeComboBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => item.Content?.ToString() == _editingContract.FeesType);
            FeesTypeComboBox.SelectedItem = feeTypeItem;
            FeesPercentageTextBox.Text = _editingContract.FeesPercentage > 0
                ? _editingContract.FeesPercentage.ToString(System.Globalization.CultureInfo.CurrentCulture)
                : string.Empty;
            if (_editingContract.FeesType == "مبلغ ثابت" || _editingContract.FeesType == "خدمة")
            {
                TotalFeesTextBox.Text = _editingContract.TotalFees?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;
            }
        }

        private string GenerateContractNumber()
        {
            // أعلى رقم تسلسلي موجود في نفس السنة + 1 — العدّ وحده يكرر الرقم بعد أي حذف
            string prefix = $"SUP-{DateTime.Now.Year}-";
            int max = 0;
            foreach (var number in _context.ProfessionalSupervisionContracts
                         .Where(c => c.ContractNumber.StartsWith(prefix))
                         .Select(c => c.ContractNumber).ToList())
            {
                if (int.TryParse(number.Substring(prefix.Length), out int seq) && seq > max)
                    max = seq;
            }
            return $"{prefix}{max + 1:D3}";
        }
        /// <summary>تحويل مبلغ/نسبة مكتوبة بأي أرقام (عربية ٠١٢ أو إنجليزية) وفواصل آلاف إلى decimal بأمان.</summary>
        private static bool TryParseAmount(string? text, out decimal value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var normalized = new System.Text.StringBuilder();
            foreach (char ch in text.Trim().TrimEnd('%', '\u066A'))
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
                if (string.IsNullOrWhiteSpace(BuildingModelTextBox.Text))
                {
                    BuildingModelTextBox.Text = BuildPermitDescription(client);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل بيانات العميل: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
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

                // Load engineer data into fields
                EngineerPhoneTextBox.Text = engineer.PhoneNumber ?? "";
                EngineerTaxIdTextBox.Text = engineer.TaxCardNumber ?? "";
                EngineerLicenseNumberTextBox.Text = engineer.SyndicateRegistration ?? "";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل بيانات المهندس: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LoadDefaultObligations_Click(object sender, RoutedEventArgs e)
        {
            // التزامات المهندس الافتراضية
            if (string.IsNullOrWhiteSpace(EngineerObligationsTextBox.Text))
            {
                EngineerObligationsTextBox.Text = @"يلتزم المهندس بما يلي:
- متابعة الأعمال محل الإشراف ومراجعة تنفيذها طبقًا للرسومات والمواصفات المتفق عليها.
- إبداء الملاحظات الفنية اللازمة أثناء مراحل التنفيذ.
- متابعة جودة التنفيذ في حدود الأعمال المشمولة بالعقد.
- تنبيه المالك إلى أي مخالفات أو أخطاء تنفيذية جوهرية يتم ملاحظتها أثناء الزيارات.
- متابعة الأعمال أثناء الزيارات المتفق عليها، دون أن يُعد ذلك إشرافًا مستمرًا أو تواجدًا دائمًا بموقع العمل.";
            }

            // التزامات المالك الافتراضية
            if (string.IsNullOrWhiteSpace(OwnerObligationsTextBox.Text))
            {
                OwnerObligationsTextBox.Text = @"يلتزم المالك بما يلي:
- توفير الرسومات والمستندات اللازمة للتنفيذ.
- الالتزام بتوفير العمالة والمقاولين والخامات اللازمة لتنفيذ الأعمال.
- إخطار المهندس بمواعيد الأعمال التي تحتاج إلى مراجعة أو معاينة.
- عدم تنفيذ أي أعمال مخالفة للرسومات أو التعليمات الفنية التي تم إبلاغه بها.
- سداد أتعاب المهندس في المواعيد المتفق عليها.";
            }
        }

        private void FeesTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FeesTypeComboBox.SelectedItem == null) return;

            var selectedType = ((ComboBoxItem)FeesTypeComboBox.SelectedItem).Content.ToString();
            
            if (selectedType == "نسبة مئوية")
            {
                FeesPercentageTextBox.IsEnabled = true;
                FeeBasisTextBox.IsEnabled = true;
                TotalFeesTextBox.IsEnabled = false;
                TotalFeesTextBox.Text = "يحدد المبلغ حسب أساس النسبة المتفق عليه";
            }
            else if (selectedType == "مبلغ ثابت" || selectedType == "خدمة")
            {
                FeesPercentageTextBox.IsEnabled = false;
                FeesPercentageTextBox.Text = "";
                FeeBasisTextBox.IsEnabled = false;
                FeeBasisTextBox.Text = "";
                TotalFeesTextBox.IsEnabled = true;
                TotalFeesTextBox.Text = "";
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

                if (EngineerComboBox.SelectedItem == null)
                {
                    MessageBox.Show("الرجاء اختيار مهندس", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (string.IsNullOrWhiteSpace(ContractNumberTextBox.Text))
                {
                    MessageBox.Show("الرجاء إدخال رقم العقد", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                var feesType = (FeesTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
                decimal? totalFees = null;
                decimal feesPercentage = 0m;

                if (feesType == "مبلغ ثابت" || feesType == "خدمة")
                {
                    if (!TryParseAmount(TotalFeesTextBox.Text, out var fixedFees) || fixedFees <= 0)
                    {
                        MessageBox.Show("الرجاء إدخال مبلغ الأتعاب الصحيح", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }

                    totalFees = fixedFees;
                }
                else if (feesType == "نسبة مئوية")
                {
                    if (!TryParseAmount(FeesPercentageTextBox.Text, out feesPercentage) || feesPercentage <= 0 || feesPercentage > 100)
                    {
                        MessageBox.Show("نسبة الأتعاب يجب أن تكون أكبر من صفر ولا تتجاوز 100%.\nمثال: اكتب 5 لنسبة خمسة بالمائة.",
                            "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(FeeBasisTextBox.Text))
                    {
                        MessageBox.Show("يرجى تحديد أساس احتساب النسبة بوضوح.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return false;
                    }
                }
                else
                {
                    MessageBox.Show("الرجاء اختيار نوع الأتعاب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                string contractNumber = ContractNumberTextBox.Text.Trim();
                bool duplicateNumber = _context.ProfessionalSupervisionContracts.Any(c =>
                    c.ContractNumber == contractNumber &&
                    (_editingContract == null || c.ID != _editingContract.ID));
                if (duplicateNumber)
                {
                    MessageBox.Show($"رقم العقد {contractNumber} مستخدم في عقد آخر. اختر رقمًا مختلفًا.",
                        "رقم مكرر", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                if (ContractEndDateDatePicker.SelectedDate.HasValue &&
                    ContractDatePicker.SelectedDate.HasValue &&
                    ContractEndDateDatePicker.SelectedDate.Value.Date < ContractDatePicker.SelectedDate.Value.Date)
                {
                    MessageBox.Show("تاريخ انتهاء العقد قبل تاريخ العقد — راجع التواريخ.",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }

                // Create contract
                var contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = contractNumber,
                    ContractDate = ContractDatePicker.SelectedDate ?? DateTime.Today,
                    ClientId = (int)ClientComboBox.SelectedValue,
                    OfficeName = OfficeNameTextBox.Text,
                    OfficeAddress = OfficeAddressTextBox.Text,
                    OfficePhone = OfficePhoneTextBox.Text,
                    OfficeTaxNumber = "",
                    OfficeLicenseNumber = "",
                    EngineerId = (int)EngineerComboBox.SelectedValue,
                    EngineerPhone = EngineerPhoneTextBox.Text,
                    EngineerTaxId = EngineerTaxIdTextBox.Text,
                    EngineerLicenseNumber = EngineerLicenseNumberTextBox.Text,
                    PlotNumber = PlotNumberTextBox.Text,
                    PlotArea = PlotAreaTextBox.Text,
                    PlotLocation = PlotLocationTextBox.Text,
                    PlotDistrict = PlotDistrictTextBox.Text,
                    PlotNeighborhood = PlotNeighborhoodTextBox.Text,
                    ProjectName = ProjectNameTextBox.Text,
                    BuildingLicenseNumber = BuildingLicenseNumberTextBox.Text,
                    BuildingModel = BuildingModelTextBox.Text,
                    ScopeConcreteWorks = ScopeConcreteWorksCheckBox.IsChecked ?? false,
                    ScopeMasonryWorks = ScopeMasonryWorksCheckBox.IsChecked ?? false,
                    ScopePlasterWorks = ScopePlasterWorksCheckBox.IsChecked ?? false,
                    ScopeInsulationWorks = ScopeInsulationWorksCheckBox.IsChecked ?? false,
                    ScopeFlooringWorks = ScopeFlooringWorksCheckBox.IsChecked ?? false,
                    ScopePaintingWorks = ScopePaintingWorksCheckBox.IsChecked ?? false,
                    ScopeFinishingWorks = ScopeFinishingWorksCheckBox.IsChecked ?? false,
                    ScopePlumbingWorks = ScopePlumbingWorksCheckBox.IsChecked ?? false,
                    ScopeElectricalWorks = ScopeElectricalWorksCheckBox.IsChecked ?? false,
                    ScopeOtherWork = ScopeOtherWorkTextBox.Text,
                    EngineerObligations = EngineerObligationsTextBox.Text,
                    OwnerObligations = OwnerObligationsTextBox.Text,
                    FeesType = feesType!,
                    FeesPercentage = feesPercentage,
                    TotalFees = totalFees,
                    ContractKind = feesType == "نسبة مئوية" ? SupervisionContractKind.Percentage
                        : feesType == "خدمة" ? SupervisionContractKind.Service
                        : SupervisionContractKind.FixedAmount,
                    EndDate = ContractEndDateDatePicker.SelectedDate,
                    FeeBasisDescription = FeeBasisTextBox.Text,
                    PaymentMethod = PaymentMethodComboBox.Text,
                    PaymentSchedule = PaymentScheduleTextBox.Text,
                    ContractDuration = ContractDurationTextBox.Text,
                    ContractEndDate = ContractEndDateDatePicker.SelectedDate?.ToString("dd/MM/yyyy") ?? string.Empty,
                    VisitSchedule = VisitScheduleTextBox.Text,
                    Notes = NotesTextBox.Text,
                    CreatedAt = _editingContract?.CreatedAt ?? DateTime.Now
                };

                if (_editingContract == null)
                {
                    _context.ProfessionalSupervisionContracts.Add(contract);
                }
                else
                {
                    contract.ID = _editingContract.ID;
                    contract.CreatedAt = _editingContract.CreatedAt;
                    // حقول غير موجودة في الشاشة — لا نمسحها عند التعديل
                    contract.OfficeTaxNumber = _editingContract.OfficeTaxNumber;
                    contract.OfficeLicenseNumber = _editingContract.OfficeLicenseNumber;
                    contract.UpdatedAt = DateTime.Now;
                    _context.Entry(_editingContract).CurrentValues.SetValues(contract);
                }

                await _context.SaveChangesAsync();

                // توثيق شروط الأتعاب (v1.3.00): أول صف عند الإنشاء، وصف جديد عند أي تعديل لاحق — التطبيق للأمام فقط
                try
                {
                    var savedContract = _editingContract ?? contract;
                    var feeService = new SupervisionFeeService(_context);
                    await feeService.RecordTermsIfChangedAsync(savedContract, App.CurrentUsername,
                        _editingContract == null ? "إنشاء العقد" : "تعديل شروط العقد — يسري من اليوم");
                }
                catch (Exception termsEx)
                {
                    // فشل توثيق الشروط لا يُسقط حفظ العقد نفسه — لكن نُعلم المستخدم
                    MessageBox.Show(
                        $"حُفظ العقد، لكن تعذّر توثيق شروط الأتعاب في السجل: {termsEx.Message}\n" +
                        "افتح العقد واحفظه مرة أخرى لتوثيق الشروط.",
                        "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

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

        private static string BuildPermitDescription(Client client)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (client.BasementCount.GetValueOrDefault() > 0)
            {
                parts.Add(client.BasementCount == 1 ? "البدروم السفلي" : $"{client.BasementCount} أدوار بدروم");
            }
            if (client.GroundFloor > 0)
            {
                parts.Add("الدور الأرضي");
            }
            if (client.RepeatedFloors.GetValueOrDefault() > 0)
            {
                parts.Add($"{client.RepeatedFloors} أدوار متكررة");
            }
            if (client.HasMezzanineFloor)
            {
                parts.Add("دور ميزانين");
            }
            if (client.RoofRooms.GetValueOrDefault() > 0)
            {
                parts.Add("غرف السطح");
            }
            if (client.HasWaterTank)
            {
                parts.Add("خزان مياه");
            }

            return string.Join(" و ", parts);
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            // بلا DialogResult مسبق: الإغلاق يمر بحارس التغييرات أولًا
            this.Close();
        }

        private async void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var homePage = Owner as HomePage;
            if (!await UnsavedChangesGuard.ConfirmLeaveAsync(this))
                return;
            homePage?.NavigateToDashboard();
            this.Close();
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
