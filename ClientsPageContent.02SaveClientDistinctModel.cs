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
        private bool SaveClient()
        {
            if (CurrentClient == null)
            {
                AppDialogs.Show("لا يوجد عميل لحفظ بياناته.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            // Update client data from UI
            CurrentClient.ClientCode = ClientCodeTextBox.Text;
            CurrentClient.OwnerName = OwnerNameTextBox.Text;
            CurrentClient.AgentName = AgentNameTextBox.Text;
            CurrentClient.PhoneNumber = PhoneNumberTextBox.Text;
            CurrentClient.IDCardNumber = IDCardNumberTextBox.Text;
            CurrentClient.Address = AddressTextBox.Text;
            CurrentClient.CityAndGovernorate = CityAndGovernorateTextBox.Text;
            CurrentClient.Profession = ProfessionTextBox.Text;

            // حفظ EngineerId من الكومبوبوكس
            CurrentClient.EngineerId = EngineerComboBox.SelectedValue is int engineerId && engineerId > 0
                ? engineerId : null; // «بدون» (0) تعني مسح المهندس

            CurrentClient.PieceNumber = PieceNumberTextBox.Text;
            CurrentClient.NeighborhoodNumber = NeighborhoodNumberTextBox.Text;
            CurrentClient.DistrictNumber = DistrictNumberTextBox.Text;
            CurrentClient.Model = ModelTextBox.Text;

            // مدينة ونشاط تسعير الترخيص، واسم المدينة مرآة للقطعة
            CurrentClient.LicenseCityId =
                (LicenseCityComboBox.SelectedItem as LicenseCity)?.Id;
            CurrentClient.LicenseActivityId =
                (LicenseActivityComboBox.SelectedItem as LicenseActivity)?.Id;
            CurrentClient.PieceCity =
                (LicenseCityComboBox.SelectedItem as LicenseCity)?.Name ?? PieceCityTextBox.Text;
            CurrentClient.PieceGovernorate = PieceGovernorateTextBox.Text;

            CurrentClient.BasementCount = int.TryParse(BasementCountTextBox.Text, out int bc) ? bc : (int?)null;
            CurrentClient.GroundFloor = int.TryParse(GroundFloorTextBox.Text, out int gf) ? gf : 1;
            CurrentClient.RepeatedFloors = int.TryParse(RepeatedFloorsTextBox.Text, out int rf) ? rf : (int?)null;
            CurrentClient.RoofRooms = int.TryParse(RoofRoomsTextBox.Text, out int rr) ? rr : (int?)null;
            CurrentClient.HasWaterTank = HasWaterTankCheckBox.IsChecked ?? false;
            CurrentClient.HasMezzanineFloor = HasMezzanineFloorCheckBox.IsChecked ?? false;
            CurrentClient.LandArea = decimal.TryParse(LandAreaTextBox.Text, out decimal la) ? la : (decimal?)null;
            CurrentClient.LandLength = decimal.TryParse(LandLengthTextBox.Text, out decimal ll) ? ll : (decimal?)null;
            // عرض الأرض يُحفظ فعلًا (كان يُعرض محسوبًا ولا يُكتب):
            // المحسوب من المساحة÷الطول، وإلا المعروض/المحفوظ
            CurrentClient.LandWidth =
                Client.CalculateLandWidth(CurrentClient.LandArea, CurrentClient.LandLength)
                ?? (decimal.TryParse(LandWidthTextBox.Text, out decimal lw) && lw > 0
                    ? lw : CurrentClient.LandWidth);
            CurrentClient.BackfillLandWidth();

            // حدود القطعة ومحضر الاستلام واستشاري التربة (اختيارية)
            CurrentClient.NorthBoundary = NullIfBlank(NorthBoundaryTextBox.Text);
            CurrentClient.SouthBoundary = NullIfBlank(SouthBoundaryTextBox.Text);
            CurrentClient.EastBoundary = NullIfBlank(EastBoundaryTextBox.Text);
            CurrentClient.WestBoundary = NullIfBlank(WestBoundaryTextBox.Text);
            CurrentClient.HandoverReportNumber = NullIfBlank(HandoverReportNumberTextBox.Text);
            CurrentClient.HandoverReportDate = HandoverReportDatePicker.SelectedDate?.Date;
            CurrentClient.SoilConsultantEngineerId = SoilConsultantComboBox.SelectedValue is int soilId && soilId > 0
                ? soilId : null; // «بدون» (0) تعني مسح استشاري التربة

            // حفظ بيانات موقع هيئة المجتمعات العمرانية
            CurrentClient.UrbanUsername = UrbanUsernameTextBox.Text;
            // لا تُكتب كلمة المرور صريحة في الكائن؛ تُشفَّر داخل سياق الحفظ
            _enteredUrbanPassword = EnteredUrbanPassword;
            CurrentClient.UrbanPassword = _enteredUrbanPassword;
            CurrentClient.UrbanMotherName = UrbanMotherNameTextBox.Text;
            CurrentClient.UrbanEmail = UrbanEmailTextBox.Text;
            CurrentClient.UrbanLandCode = UrbanLandCodeTextBox.Text;

            // نموذج «متميز» + مساحة أرض: ربط بـ«متميز N» القائم،
            // أو إنشاؤه نسخًا من أقرب متميز بعد تأكيد وتعديل أرقامه.
            if (!EnsureDistinctModelForClient())
                return false;

            // Validate client data using Data Annotations
            var validationErrors = ValidationHelper.ValidateEntity(CurrentClient);
            if (validationErrors.Any())
            {
                AppDialogs.Show($"خطأ في البيانات:\n{string.Join("\n", validationErrors)}", "خطأ في التحقق", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            CurrentClient.OwnerName = CurrentClient.OwnerName?.Trim() ?? string.Empty;
            CurrentClient.ClientCode = CurrentClient.ClientCode?.Trim() ?? string.Empty;

            int savedClientId;
            try
            {
                using (var dbContext = new AppDbContext())
                {
                    // منع تكرار كود العميل (كان الحفظ يقبله صامتًا)
                    bool duplicateCode = dbContext.Clients.Any(c =>
                        c.ClientCode == CurrentClient.ClientCode && c.ID != CurrentClient.ID);
                    if (duplicateCode)
                    {
                        AppDialogs.Show($"كود العميل {CurrentClient.ClientCode} مستخدم لعميل آخر.", "كود مكرر", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return false;
                    }

                    // تنبيه اسم مكرر يفرّق بين تكرار نفس القطعة
                    // وقطعة ثانية مشروعة لنفس الشخص، دون منع
                    // الثانية: القرار للمستخدم بعد التنبيه في
                    // الحالتين، ولا يتكرر التنبيه عند تعديل لاحق
                    // لم يغيّر الاسم أو بيانات القطعة.
                    var otherClients = dbContext.Clients
                        .AsNoTracking()
                        .Where(c => c.ID != CurrentClient.ID)
                        .Select(c => new Client
                        {
                            ID = c.ID,
                            ClientCode = c.ClientCode,
                            OwnerName = c.OwnerName,
                            PieceNumber = c.PieceNumber,
                            DistrictNumber = c.DistrictNumber,
                            NeighborhoodNumber = c.NeighborhoodNumber
                        })
                        .ToList();
                    Client? storedOriginal = _isAddingNewClient
                        ? null
                        : dbContext.Clients.AsNoTracking()
                            .FirstOrDefault(c => c.ID == CurrentClient.ID);
                    var duplicateKind = ClientPieceLogic.ClassifyForSave(
                        CurrentClient, storedOriginal, otherClients);
                    if (duplicateKind != ClientDuplicateKind.None)
                    {
                        string listed = string.Join("\n",
                            ClientPieceLogic.SameNameDisplayNames(
                                    CurrentClient, otherClients)
                                .Take(10)
                                .Select(name => $"• {name}"));
                        bool proceed = duplicateKind == ClientDuplicateKind.SamePiece
                            ? SafeConfirm.Ask(Window.GetWindow(this),
                                "يوجد سجل بنفس الاسم ونفس القطعة (رقم القطعة والحي والمجاورة):\n" +
                                listed + "\n\n" +
                                "قد يكون هذا تسجيلًا مكررًا لنفس القطعة. إن كانت قطعة أخرى فعلًا، " +
                                "غيّر رقم القطعة أو الحي أو المجاورة قبل الحفظ.\n\nحفظ رغم ذلك؟",
                                "تكرار محتمل لنفس القطعة",
                                yesText: "نعم، احفظ رغم ذلك")
                            : SafeConfirm.Ask(Window.GetWindow(this),
                                "يوجد سجل آخر بنفس الاسم بقطعة مختلفة:\n" +
                                listed + "\n\n" +
                                "إن كان نفس الشخص وله قطعة ثانية فهذا مشروع، وسيُحفظ سجلًا مستقلًا " +
                                "لقطعته بحساباته وعقوده. وإن كان شخصًا آخر بنفس الاسم فتأكد من بياناته.\n\n" +
                                "متابعة الحفظ؟",
                                "اسم مكرر — قطعة مختلفة",
                                yesText: "نعم، احفظ");
                        if (!proceed)
                            return false;
                    }

                    // تشفير كلمة بوابة العميل قبل أي كتابة؛ والقيمة المتعذر
                    // فكّها تُحفظ كما هي إن لم يُدخل بديل حتى لا تضيع صامتاً.
                    CurrentClient.UrbanPassword =
                        !CanRevealUrbanPassword
                            ? _urbanPasswordStoredOriginal
                            : string.IsNullOrEmpty(_enteredUrbanPassword)
                              && _urbanPasswordUndecryptableStored != null
                                ? _urbanPasswordUndecryptableStored
                                : ClientSecretProtector.Protect(dbContext, _enteredUrbanPassword);

                    if (_isAddingNewClient)
                    {
                        dbContext.Clients.Add(CurrentClient);
                    }
                    else
                    {
                        var existingClient = dbContext.Clients.FirstOrDefault(c => c.ID == CurrentClient.ID);
                        if (existingClient == null)
                        {
                            AppDialogs.Show("لم يتم العثور على العميل في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                            return false;
                        }
                        dbContext.Entry(existingClient).CurrentValues.SetValues(CurrentClient);
                        existingClient.EngineerId = CurrentClient.EngineerId;
                        existingClient.SoilConsultantEngineerId = CurrentClient.SoilConsultantEngineerId;
                        existingClient.LicenseCityId = CurrentClient.LicenseCityId;
                        existingClient.LicenseActivityId = CurrentClient.LicenseActivityId;
                    }
                    dbContext.SaveChanges();
                    savedClientId = CurrentClient.ID;
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "حفظ العميل", ex.InnerException ?? ex);
                return false;
            }

            // تصفير العلم قبل إعادة العرض البرمجية حتى لا تُحسب تغييرًا
            _dirty.Disarm();
            AppDialogs.Show(_isAddingNewClient ? "تمت إضافة العميل بنجاح." : "تم تحديث بيانات العميل بنجاح.",
                "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);

            LoadAllClients();
            // إعادة تحديد العميل المحفوظ حتى لا تبقى الواجهة على كائن قديم منفصل
            var saved = _allClients.FirstOrDefault(c => c.ID == savedClientId);
            if (saved != null)
            {
                ClientsListBox.SelectedItem = saved;
                CurrentClient = saved;
            }
            SetInputFieldsReadOnly(true);
            _isEditMode = false;
            _isAddingNewClient = false;
            UpdateActionButtonsState();
            return true;
        }

        private bool EnsureDistinctModelForClient()
        {
            if (!ClientModelService.IsDistinctModelName(CurrentClient.Model)
                || !CurrentClient.LandArea.HasValue
                || CurrentClient.LandArea.Value <= 0)
                return true;
            decimal landArea = CurrentClient.LandArea.Value;
            string targetName = ClientModelService.DistinctModelName(landArea);
            using var dbContext = new AppDbContext();
            var models = dbContext.ClientModelConfigurations.ToList();
            var existing = ClientModelService.FindByName(models, targetName);
            if (existing != null)
            {
                CurrentClient.Model = existing.ModelName;
                ModelTextBox.Text = existing.ModelName;
                return true;
            }
            var nearest = ClientModelService.NearestDistinctModel(models, landArea);
            if (nearest == null)
            {
                AppDialogs.Show(
                    $"لا يوجد نموذج «{targetName}» ولا أي نموذج متميز قائم " +
                    "يُنسخ منه. أنشئ أول نموذج متميز من الإعدادات ← " +
                    "نماذج العملاء ← نسخ النموذج، عدّل مساحاته وسمّه " +
                    $"«{targetName}»، ثم احفظ العميل.",
                    "نموذج متميز غير موجود",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            var copy = ClientModelService.CopyModel(nearest, targetName);
            if (!ShowDistinctModelEditDialog(copy, nearest.ModelName))
                return false;
            // إعادة فحص قبل الإضافة حتى لا يتكرر لو أُنشئ أثناء الحوار
            if (!dbContext.ClientModelConfigurations.Any(m =>
                    m.ModelName == targetName))
            {
                try
                {
                    dbContext.ClientModelConfigurations.Add(copy);
                    SaveFailureCleanup.SaveChangesOrClear(dbContext);
                }
                catch (Exception ex)
                {
                    dbContext.ChangeTracker.Clear();
                    AppDialogs.Show(
                        $"تعذّر إنشاء نموذج «{targetName}»: {ex.InnerException?.Message ?? ex.Message}",
                        "نموذج متميز", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }
            CurrentClient.Model = targetName;
            ModelTextBox.Text = targetName;
            return true;
        }

        // تعديل أرقام النموذج المنسوخ مرة واحدة قبل حفظ العميل.
        private bool ShowDistinctModelEditDialog(
            ClientModelConfiguration copy, string sourceName)
        {
            var fields = new (string Label, Func<decimal> Get,
                Action<decimal> Set)[]
            {
                ("مساحة الأرضي (م²)", () => copy.DefaultGroundFloorArea,
                    v => copy.DefaultGroundFloorArea = v),
                ("مساحة المتكرر (م²)", () => copy.DefaultRepeatedFloorArea,
                    v => copy.DefaultRepeatedFloorArea = v),
                ("مساحة البدروم (م²)", () => copy.DefaultBasementArea,
                    v => copy.DefaultBasementArea = v),
                ("مساحة الميزانين (م²)", () => copy.DefaultMezzanineArea,
                    v => copy.DefaultMezzanineArea = v),
                ("مساحة غرف السطح (م²)", () => copy.DefaultRoofRoomsArea,
                    v => copy.DefaultRoofRoomsArea = v),
                ("مساحة الخزان (م²)", () => copy.DefaultWaterTankArea,
                    v => copy.DefaultWaterTankArea = v),
                ("طول السور (م)", () => copy.DefaultFenceLength,
                    v => copy.DefaultFenceLength = v),
            };
            var grid = new Grid { Margin = new Thickness(16) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            var boxes = new List<TextBox>();
            var intro = new TextBlock
            {
                Text = $"سيُنشأ نموذج «{copy.ModelName}» نسخًا من " +
                       $"«{sourceName}». عدّل الأرقام المتغيرة إن لزم ثم أكّد:",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumnSpan(intro, 2);
            grid.Children.Add(intro);
            for (int i = 0; i < fields.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock
                {
                    Text = fields[i].Label,
                    Margin = new Thickness(0, 4, 10, 4),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetRow(label, i + 1);
                var box = new TextBox
                {
                    Text = DecimalText.FormatLossless(fields[i].Get()),
                    Margin = new Thickness(0, 4, 0, 4), Height = 30
                };
                Grid.SetRow(box, i + 1);
                Grid.SetColumn(box, 1);
                boxes.Add(box);
                grid.Children.Add(label);
                grid.Children.Add(box);
            }
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var ok = new Button { Content = "إنشاء النموذج وربطه بالعميل",
                Width = 220, Height = 36, Margin = new Thickness(0, 0, 10, 0) };
            var cancel = new Button { Content = "إلغاء", Width = 100, Height = 36 };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, fields.Length + 1);
            Grid.SetColumnSpan(buttons, 2);
            grid.Children.Add(buttons);
            var window = new Window
            {
                Title = "إنشاء نموذج متميز",
                Content = grid,
                FlowDirection = FlowDirection.RightToLeft,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                ResizeMode = ResizeMode.NoResize
            };
            ok.Click += (_, _) =>
            {
                for (int i = 0; i < fields.Length; i++)
                {
                    if (!decimal.TryParse(boxes[i].Text,
                            System.Globalization.NumberStyles.Number,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out decimal value) || value < 0)
                    {
                        AppDialogs.Show($"قيمة «{fields[i].Label}» غير صحيحة.",
                            "خطأ في الإدخال", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }
                    fields[i].Set(value);
                }
                copy.HasMezzanineFloor =
                    ClientModelService.DeriveHasMezzanine(copy.DefaultMezzanineArea);
                window.DialogResult = true;
            };
            cancel.Click += (_, _) => window.DialogResult = false;
            return window.ShowDialog() == true;
        }

        private void CalculateLandWidth_LostFocus(object sender, RoutedEventArgs e)
        {
            decimal? area = decimal.TryParse(LandAreaTextBox.Text, out decimal a) ? a : (decimal?)null;
            decimal? length = decimal.TryParse(LandLengthTextBox.Text, out decimal l) ? l : (decimal?)null;

            decimal? calculatedWidth = Client.CalculateLandWidth(area, length)
                ?? CurrentClient?.LandWidth;
            LandWidthTextBox.Text = calculatedWidth?.ToString("N2") ?? string.Empty;
        }

        private static string? NullIfBlank(string? text) =>
            string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
