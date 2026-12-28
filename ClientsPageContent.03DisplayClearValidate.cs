// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من ClientsPageContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using Microsoft.EntityFrameworkCore;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Diagnostics; // لإطلاق العمليات (مثل فتح المجلد)
using System.Windows.Controls; // Added SelectionChangedEventArgs using
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Models;
using ClosedXML.Excel;
using MessageBox = System.Windows.MessageBox; // تحديد MessageBox الخاص بـ WPF
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class ClientsPageContent
    {
        private void DisplayClientData(Client client)
        {
            if (client == null)
            {
                ClearClientData();
                AppDialogs.Show("لا يوجد بيانات عميل للعرض.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ClientCodeTextBox.Text = client.ClientCode;
            OwnerNameTextBox.Text = client.OwnerName;
            AgentNameTextBox.Text = client.AgentName;
            PhoneNumberTextBox.Text = client.PhoneNumber;
            IDCardNumberTextBox.Text = client.IDCardNumber;
            AddressTextBox.Text = client.Address;
            CityAndGovernorateTextBox.Text = client.CityAndGovernorate;
            ProfessionTextBox.Text = client.Profession;

            // عرض المهندس المحدد
            EngineerComboBox.SelectedValue = client.EngineerId ?? 0; // 0 = «بدون»

            PieceNumberTextBox.Text = client.PieceNumber;
            NeighborhoodNumberTextBox.Text = client.NeighborhoodNumber;
            DistrictNumberTextBox.Text = client.DistrictNumber;
            ModelTextBox.Text = client.Model;

            // عرض المدينة والمحافظة للقطعة
            PieceCityTextBox.Text = client.PieceCity;
            PieceGovernorateTextBox.Text = client.PieceGovernorate;

            BasementCountTextBox.Text = client.BasementCount?.ToString();
            GroundFloorTextBox.Text = client.GroundFloor.ToString();
            RepeatedFloorsTextBox.Text = client.RepeatedFloors?.ToString();
            RoofRoomsTextBox.Text = client.RoofRooms?.ToString();
            HasWaterTankCheckBox.IsChecked = client.HasWaterTank;
            HasMezzanineFloorCheckBox.IsChecked = client.HasMezzanineFloor;
            LandAreaTextBox.Text = client.LandArea?.ToString("N2");
            LandLengthTextBox.Text = client.LandLength?.ToString("N2");
            client.BackfillLandWidth();
            LandWidthTextBox.Text = client.EffectiveLandWidth?.ToString("N2");
            NorthBoundaryTextBox.Text = client.NorthBoundary;
            SouthBoundaryTextBox.Text = client.SouthBoundary;
            EastBoundaryTextBox.Text = client.EastBoundary;
            WestBoundaryTextBox.Text = client.WestBoundary;
            HandoverReportNumberTextBox.Text = client.HandoverReportNumber;
            HandoverReportDatePicker.SelectedDate = client.HandoverReportDate;
            SoilConsultantComboBox.SelectedValue = client.SoilConsultantEngineerId ?? 0; // 0 = «بدون»
            SelectLicensePricing(client);

            // عرض بيانات موقع هيئة المجتمعات العمرانية
            UrbanUsernameTextBox.Text = client.UrbanUsername;
            _urbanPasswordUndecryptableStored = null;
            _urbanPasswordStoredOriginal = client.UrbanPassword;
            UrbanPasswordBox.ToolTip = null;
            if (CanRevealUrbanPassword)
            {
                using var secretContext = new AppDbContext();
                var (urbanPassword, secretStatus) =
                    ClientSecretProtector.Unprotect(secretContext, client.UrbanPassword);
                if (secretStatus == ClientSecretReadStatus.Undecryptable)
                {
                    _urbanPasswordUndecryptableStored = client.UrbanPassword;
                    UrbanPasswordBox.ToolTip =
                        "تعذّر فك كلمة المرور المحفوظة (مفتاح مختلف). القيمة محفوظة كما هي؛ أدخل كلمة المرور من جديد لاستبدالها.";
                    SetUrbanPasswordDisplay(null);
                }
                else
                {
                    SetUrbanPasswordDisplay(urbanPassword);
                }
            }
            else
            {
                // غير المصرّح لا يرى القيمة ولا تُفك له أصلاً
                SetUrbanPasswordDisplay(null);
            }
            UrbanMotherNameTextBox.Text = client.UrbanMotherName;
            UrbanEmailTextBox.Text = client.UrbanEmail;
            UrbanLandCodeTextBox.Text = client.UrbanLandCode;
            // لا إعادة حساب هنا: كانت تمسح عرضًا محفوظًا عند نقص
            // المساحة/الطول؛ العرض الفعّال عُرض أعلاه كما هو
        }

        private void ClearClientData()
        {
            ClientCodeTextBox.Clear();
            OwnerNameTextBox.Clear();
            AgentNameTextBox.Clear();
            PhoneNumberTextBox.Clear();
            IDCardNumberTextBox.Clear();
            AddressTextBox.Clear();
            CityAndGovernorateTextBox.Clear();
            ProfessionTextBox.Clear();

            EngineerComboBox.SelectedValue = 0; // «بدون»

            PieceNumberTextBox.Clear();
            NeighborhoodNumberTextBox.Clear();
            DistrictNumberTextBox.Clear();
            ModelTextBox.Clear();

            // مسح المدينة والمحافظة للقطعة
            PieceCityTextBox.Clear();
            PieceGovernorateTextBox.Clear();

            BasementCountTextBox.Clear();
            RepeatedFloorsTextBox.Clear();
            RoofRoomsTextBox.Clear();
            HasWaterTankCheckBox.IsChecked = false;
            HasMezzanineFloorCheckBox.IsChecked = false;
            LandAreaTextBox.Clear();
            LandLengthTextBox.Clear();
            LandWidthTextBox.Clear();
            NorthBoundaryTextBox.Clear();
            SouthBoundaryTextBox.Clear();
            EastBoundaryTextBox.Clear();
            WestBoundaryTextBox.Clear();
            HandoverReportNumberTextBox.Clear();
            HandoverReportDatePicker.SelectedDate = null;
            SoilConsultantComboBox.SelectedValue = 0; // «بدون»
            _loadingLicensePricing = true;
            LicenseCityComboBox.SelectedItem = null;
            LicenseActivityComboBox.ItemsSource = null;
            _loadingLicensePricing = false;

            // مسح بيانات موقع هيئة المجتمعات العمرانية
            UrbanUsernameTextBox.Clear();
            _urbanPasswordUndecryptableStored = null;
            _urbanPasswordStoredOriginal = null;
            SetUrbanPasswordDisplay(null);
            UrbanMotherNameTextBox.Clear();
            UrbanEmailTextBox.Clear();
            UrbanLandCodeTextBox.Clear();
        }

        private void SetInputFieldsReadOnly(bool isReadOnly)
        {
            OwnerNameTextBox.IsReadOnly = isReadOnly;
            AgentNameTextBox.IsReadOnly = isReadOnly;
            PhoneNumberTextBox.IsReadOnly = isReadOnly;
            IDCardNumberTextBox.IsReadOnly = isReadOnly;
            AddressTextBox.IsReadOnly = isReadOnly;
            CityAndGovernorateTextBox.IsReadOnly = isReadOnly;
            ProfessionTextBox.IsReadOnly = isReadOnly;

            EngineerComboBox.IsEnabled = !isReadOnly; // تمكين/تعطيل الكومبوبوكس

            PieceNumberTextBox.IsReadOnly = isReadOnly;
            NeighborhoodNumberTextBox.IsReadOnly = isReadOnly;
            DistrictNumberTextBox.IsReadOnly = isReadOnly;
            ModelTextBox.IsReadOnly = isReadOnly;

            // تمكين/تعطيل المدينة والمحافظة للقطعة
            PieceCityTextBox.IsReadOnly = isReadOnly;
            PieceGovernorateTextBox.IsReadOnly = isReadOnly;

            BasementCountTextBox.IsReadOnly = isReadOnly;
            GroundFloorTextBox.IsReadOnly = isReadOnly;
            RepeatedFloorsTextBox.IsReadOnly = isReadOnly;
            RoofRoomsTextBox.IsReadOnly = isReadOnly;
            HasWaterTankCheckBox.IsEnabled = !isReadOnly;
            HasMezzanineFloorCheckBox.IsEnabled = !isReadOnly;
            LandAreaTextBox.IsReadOnly = isReadOnly;
            LandLengthTextBox.IsReadOnly = isReadOnly;
            NorthBoundaryTextBox.IsReadOnly = isReadOnly;
            SouthBoundaryTextBox.IsReadOnly = isReadOnly;
            EastBoundaryTextBox.IsReadOnly = isReadOnly;
            WestBoundaryTextBox.IsReadOnly = isReadOnly;
            HandoverReportNumberTextBox.IsReadOnly = isReadOnly;
            HandoverReportDatePicker.IsEnabled = !isReadOnly;
            SoilConsultantComboBox.IsEnabled = !isReadOnly;
            LicenseCityComboBox.IsEnabled = !isReadOnly;
            LicenseActivityComboBox.IsEnabled = !isReadOnly;

            // تمكين/تعطيل حقول بيانات موقع هيئة المجتمعات العمرانية
            UrbanUsernameTextBox.IsReadOnly = isReadOnly;
            UrbanPasswordBox.IsEnabled = !isReadOnly && CanRevealUrbanPassword;
            UrbanPasswordVisibleTextBox.IsReadOnly = isReadOnly || !CanRevealUrbanPassword;
            ToggleUrbanPasswordButton.IsEnabled = CanRevealUrbanPassword;
            if (isReadOnly && _urbanPasswordVisible)
            {
                // إعادة الإخفاء عند الخروج من وضع التعديل/العرض
                SetUrbanPasswordDisplay(EnteredUrbanPassword);
            }
            UrbanMotherNameTextBox.IsReadOnly = isReadOnly;
            UrbanEmailTextBox.IsReadOnly = isReadOnly;
            UrbanLandCodeTextBox.IsReadOnly = isReadOnly;
        }

        // تكاليف استرشادية للعميل المحدد: عرض على الشاشة فقط
        // (الجهاز + المجمعة التقديرية + التنمية الصناعية إن
        // انطبقت) من البيانات المحفوظة، مع حفظ لقطة عند نجاح
        // الحساب. نقص نموذج/سعر/مساحة أرض يظهر سببه في النافذة.
        private void IndicativeCostsButton_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentClient == null || CurrentClient.ID == 0)
            {
                AppDialogs.Show("اختر عميلًا محفوظًا أولًا.", "تكاليف استرشادية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                using var dbContext = new AppDbContext();
                var client = dbContext.Clients
                    .Include(c => c.LicenseCity)
                    .Include(c => c.LicenseActivity)
                    .FirstOrDefault(c => c.ID == CurrentClient.ID);
                if (client == null)
                {
                    AppDialogs.Show("لم يتم العثور على العميل المحدد في قاعدة البيانات.",
                        "تكاليف استرشادية", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var model = !string.IsNullOrWhiteSpace(client.Model)
                    ? dbContext.ClientModelConfigurations
                        .FirstOrDefault(m => m.ModelName == client.Model)
                    : null;
                var priceRows = dbContext.LicenseCostItems.AsNoTracking().ToList();
                var works = IndicativeLicenseCostsService.ComputeCurrentWorksValue(
                    client, model, priceRows, DateTime.Today);
                var input = IndicativeLicenseCostsService.BuildInput(client, model, works);
                var result = IndicativeLicenseCostsService.Calculate(
                    input,
                    IndicativeLicenseCostsService.IndicativeSettings
                        .FromAppSettings(SettingsManager.CurrentSettings));

                bool snapshotSaved = false;
                if (result.IsComplete)
                {
                    var snapshot = new LicenseCostCalculationSnapshot
                    {
                        ClientId = client.ID,
                        ClientCode = client.ClientCode ?? string.Empty,
                        OwnerName = client.OwnerName ?? string.Empty,
                        CityName = client.LicenseCity?.Name ?? client.PieceCity ?? string.Empty,
                        ActivityName = client.LicenseActivity?.Name ?? string.Empty,
                        ModelName = client.Model ?? string.Empty,
                        TotalCost = result.GrandTotal,
                        LinesJson = System.Text.Json.JsonSerializer.Serialize(new
                        {
                            kind = LicenseSnapshotService.IndicativeKind,
                            currentWorksValue = result.CurrentWorksValue,
                            worksLines = works.Lines.Select(l => new
                            {
                                item = l.ItemName, quantity = l.Quantity,
                                unitPrice = l.UnitPrice, total = l.Total
                            }),
                            groups = new[]
                            {
                                result.City!, result.Insurance!, result.Industrial!
                            }.Select(g => new
                            {
                                title = g.Title, note = g.Note, applies = g.Applies,
                                total = g.Total,
                                lines = g.Lines.Select(l => new
                                {
                                    name = l.Name, basis = l.Basis,
                                    amount = l.Amount, reference = l.IsReference
                                })
                            }),
                            grandTotal = result.GrandTotal,
                            grandTotalIncludesIndustrial = result.GrandTotalIncludesIndustrial,
                            alternativeGrandTotal = result.AlternativeGrandTotal
                        }),
                        CreatedAtUtc = DateTime.UtcNow
                    };
                    // بلا تكرار: إعادة الحساب بنفس الأرقام لا
                    // تكدّس لقطة مطابقة، وفشل الحفظ لا يمنع عرض
                    // الحساب (snapshotSaved تبقى false وتظهر في النافذة)
                    try
                    {
                        snapshotSaved = LicenseSnapshotService.SaveIfChanged(
                            dbContext, snapshot)
                            || dbContext.LicenseCostCalculationSnapshots
                                .Any(x => x.ClientId == client.ID);
                    }
                    catch (Exception)
                    {
                        dbContext.ChangeTracker.Clear();
                        snapshotSaved = false;
                    }
                }

                var window = new IndicativeLicenseCostsWindow(
                    client, works, result, snapshotSaved) { Owner = Window.GetWindow(this) };
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    $"تعذّر حساب التكاليف الاسترشادية: {ex.InnerException?.Message ?? ex.Message}",
                    "تكاليف استرشادية", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UpdateActionButtonsState()
        {
            bool hasSelection = CurrentClient != null;
            bool isAddingOrEditing = _isAddingNewClient || _isEditMode;

            AddClientButton.IsEnabled = !isAddingOrEditing;
            // قطعة ثانية تُنسخ من سجل محفوظ محدد فقط
            AddPieceForClientButton.IsEnabled =
                CurrentClient is { ID: > 0 } && !isAddingOrEditing;
            EditClientButton.IsEnabled = hasSelection && !isAddingOrEditing;
            DeleteClientButton.IsEnabled = hasSelection && !isAddingOrEditing;

            // زر فتح ملف العميل يعتمد فقط على وجود عميل محدد وغير في وضع الإضافة/التعديل
            OpenClientFileButton.IsEnabled = hasSelection && !isAddingOrEditing;
            // الزر الجديد لطباعة ملفات يعتمد أيضًا على وجود عميل محدد
            PrintFilesButton.IsEnabled = hasSelection && !isAddingOrEditing;
            // التكاليف الاسترشادية تُحسب من بيانات العميل المحفوظة
            IndicativeCostsButton.IsEnabled = hasSelection && !isAddingOrEditing;

            SaveClientButton.IsEnabled = isAddingOrEditing;
            CancelButton.IsEnabled = isAddingOrEditing;

            ClientsListBox.IsEnabled = !isAddingOrEditing;
            // البحث يعيد بناء القائمة فيدمر تعديلًا جاريًا
            PieceNumberSearch.IsEnabled = !isAddingOrEditing;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            _dirty.Disarm();
            if (_isAddingNewClient)
            {
                ClearClientData();
                CurrentClient = null; // إعادة تعيين CurrentClient
            }
            else if (_isEditMode && CurrentClient != null)
            {
                // استرجاع المهندس/استشاري التربة قبل إعادة العرض:
                // ربطهما TwoWay عدّل الكائن أثناء التحرير، فإلغاء
                // مسحهما بـ«بدون» يجب أن يعيدهما كما كانا
                CurrentClient.EngineerId = _engineerIdBeforeEdit;
                CurrentClient.SoilConsultantEngineerId = _soilConsultantIdBeforeEdit;
                DisplayClientData(CurrentClient);
            }
            SetInputFieldsReadOnly(true);
            _isEditMode = false;
            _isAddingNewClient = false;
            UpdateActionButtonsState();
        }

        private void ValidateNumericInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = NumericRegex().IsMatch(e.Text);
        }

        private void ValidateDecimalInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = DecimalRegex().IsMatch(e.Text);
        }

        private void OpenClientFileButton_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentClient == null)
            {
                AppDialogs.Show("الرجاء تحديد عميل لفتح ملفه.", "لا يوجد عميل", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string clientFolderPath = Services.ClientContractFileService.ResolveClientFolderPath(
                BaseClientFilesPath, CurrentClient.OwnerName, CurrentClient.ClientCode);

            try
            {
                if (!Directory.Exists(clientFolderPath))
                {
                    Directory.CreateDirectory(clientFolderPath);
                }
                Process.Start(new ProcessStartInfo(clientFolderPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ أثناء فتح ملف العميل: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
