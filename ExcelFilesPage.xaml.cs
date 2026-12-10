using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using ClosedXML.Excel;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Collections.Generic;
using Excel = Microsoft.Office.Interop.Excel;
using NPOI.XWPF.UserModel;

namespace SimpleAccountingAppNew
{
    public partial class ExcelFilesPage : Window
    {
        private readonly int _selectedClientId;

        public ExcelFilesPage(int clientId)
        {
            InitializeComponent();
            _selectedClientId = clientId;
            LoadExcelFileNames();
        }

        private static string GetFileNameFromPath(string? filePath, string defaultText) =>
            !string.IsNullOrEmpty(filePath) && File.Exists(filePath) ? Path.GetFileName(filePath) : defaultText;

        private void LoadExcelFileNames()
        {
            if (SettingsManager.CurrentSettings is not null)
            {
                var excelButtons = new List<Button>
                {
                    ExcelButton1, ExcelButton2, ExcelButton3, ExcelButton4,
                    ExcelButton5, ExcelButton6, ExcelButton7, ExcelButton8,
                    ExcelButton9, ExcelButton10, ExcelButton11, ExcelButton12
                };

                // Excel files 1-9
                for (int i = 0; i < 9; i++)
                {
                    var property = typeof(AppSettings).GetProperty($"ExcelFile{i + 1}Path");
                    string? path = property?.GetValue(SettingsManager.CurrentSettings) as string;
                    excelButtons[i].Content = GetFileNameFromPath(path, $"ملف إكسل {i + 1}");
                }

                // Word files 10-12
                for (int i = 9; i < 12; i++)
                {
                    var property = typeof(AppSettings).GetProperty($"WordFile{i - 8}Path");
                    string? path = property?.GetValue(SettingsManager.CurrentSettings) as string;
                    excelButtons[i].Content = GetFileNameFromPath(path, $"ملف وورد {i - 8}");
                }
            }
        }

        private void ExcelButton_Click(object sender, RoutedEventArgs e)
        {
            // sender قد يكون الزر أو عنصر القائمة السياقية (MenuItem) — كلاهما يحمل Tag
            if (sender is not FrameworkElement clickedButton || clickedButton.Tag is not string excelFilePathSettingName) return;

            string? filePath = GetExcelFilePathFromSettings(excelFilePathSettingName);

            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                MessageBox.Show("لم يتم تحديد أو العثور على ملف الإكسل.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            using var dbContext = new AppDbContext();

            var selectedClient = dbContext.Clients
                .Include(c => c.Engineer)
                .FirstOrDefault(c => c.ID == _selectedClientId);

            if (selectedClient == null)
            {
                MessageBox.Show("لم يتم العثور على العميل المحدد في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var modelConfiguration = !string.IsNullOrEmpty(selectedClient.Model)
                ? dbContext.ClientModelConfigurations.FirstOrDefault(m => m.ModelName == selectedClient.Model)
                : null;

            var licenseCostItems = dbContext.LicenseCostItems.ToList();

            string tempFilePath = Path.Combine(Path.GetTempPath(), $"TempExcel_{Guid.NewGuid()}.xlsx");

            try
            {
                File.Copy(filePath, tempFilePath, true);
                ModifyExcelFile(tempFilePath, selectedClient, modelConfiguration, licenseCostItems);

                // فتح نافذة المعاينة بشكل آمن
                var previewWindow = new PreviewWindow(tempFilePath);
                previewWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إعداد الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                
                // تنظيف الملف المؤقت في حالة الخطأ
                try
                {
                    if (File.Exists(tempFilePath))
                        File.Delete(tempFilePath);
                }
                catch { }
            }
        }

        private static string? GetExcelFilePathFromSettings(string settingName)
        {
            if (SettingsManager.CurrentSettings == null) return null;
            var property = typeof(AppSettings).GetProperty(settingName);
            return property?.GetValue(SettingsManager.CurrentSettings) as string;
        }

        private static string? GetWordFilePathFromSettings(string settingName)
        {
            if (SettingsManager.CurrentSettings == null) return null;
            var property = typeof(AppSettings).GetProperty(settingName);
            return property?.GetValue(SettingsManager.CurrentSettings) as string;
        }

        private void WordButton_Click(object sender, RoutedEventArgs e)
        {
            // sender قد يكون الزر أو عنصر القائمة السياقية (MenuItem) — كلاهما يحمل Tag
            if (sender is not FrameworkElement clickedButton || clickedButton.Tag is not string wordFilePathSettingName) return;

            string? filePath = GetWordFilePathFromSettings(wordFilePathSettingName);

            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                MessageBox.Show("لم يتم تحديد أو العثور على ملف الوورد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            using var dbContext = new AppDbContext();

            var selectedClient = dbContext.Clients
                .Include(c => c.Engineer)
                .FirstOrDefault(c => c.ID == _selectedClientId);

            if (selectedClient == null)
            {
                MessageBox.Show("لم يتم العثور على العميل المحدد في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var modelConfiguration = !string.IsNullOrEmpty(selectedClient.Model)
                ? dbContext.ClientModelConfigurations.FirstOrDefault(m => m.ModelName == selectedClient.Model)
                : null;

            var licenseCostItems = dbContext.LicenseCostItems.ToList();

            string tempFilePath = Path.Combine(Path.GetTempPath(), $"TempWord_{Guid.NewGuid()}.docx");

            try
            {
                File.Copy(filePath, tempFilePath, true);
                ModifyWordFile(tempFilePath, selectedClient, modelConfiguration, licenseCostItems);

                // فتح نافذة المعاينة بشكل آمن
                var previewWindow = new PreviewWindow(tempFilePath);
                previewWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إعداد الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                
                // تنظيف الملف المؤقت في حالة الخطأ
                try
                {
                    if (File.Exists(tempFilePath))
                        File.Delete(tempFilePath);
                }
                catch { }
            }
        }

        private void WordButton_PrintDirect(object sender, RoutedEventArgs e)
        {
            // sender قد يكون الزر أو عنصر القائمة السياقية (MenuItem) — كلاهما يحمل Tag
            if (sender is not FrameworkElement clickedButton || clickedButton.Tag is not string wordFilePathSettingName) return;

            string? filePath = GetWordFilePathFromSettings(wordFilePathSettingName);

            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                MessageBox.Show("لم يتم تحديد أو العثور على ملف الوورد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            using var dbContext = new AppDbContext();

            var selectedClient = dbContext.Clients
                .Include(c => c.Engineer)
                .FirstOrDefault(c => c.ID == _selectedClientId);

            if (selectedClient == null)
            {
                MessageBox.Show("لم يتم العثور على العميل المحدد في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var modelConfiguration = !string.IsNullOrEmpty(selectedClient.Model)
                ? dbContext.ClientModelConfigurations.FirstOrDefault(m => m.ModelName == selectedClient.Model)
                : null;

            var licenseCostItems = dbContext.LicenseCostItems.ToList();

            string tempFilePath = Path.Combine(Path.GetTempPath(), $"TempWord_{Guid.NewGuid()}.docx");

            try
            {
                File.Copy(filePath, tempFilePath, true);
                ModifyWordFile(tempFilePath, selectedClient, modelConfiguration, licenseCostItems);

                // طباعة مباشرة
                PrintWordDocument(tempFilePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء طباعة الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                
                // تنظيف الملف المؤقت في حالة الخطأ
                try
                {
                    if (File.Exists(tempFilePath))
                        File.Delete(tempFilePath);
                }
                catch { }
            }
        }

        private static void ModifyExcelFile(string filePath, Client selectedClient, ClientModelConfiguration? modelConfiguration, List<LicenseCostItem> licenseCostItems)
        {
            try
            {
                using var workbook = new XLWorkbook(filePath, new LoadOptions { RecalculateAllFormulas = false });
                var worksheet = workbook.Worksheet(1);

                decimal totalCost = 0;
                var costItems = new List<(string ItemName, decimal Quantity, decimal UnitPrice, decimal Total)>();

                decimal GetUnitPrice(string keyword)
                {
                    var item = licenseCostItems.FirstOrDefault(c => c.ItemName.Contains(keyword));
                    if (item == null)
                    {
                        MessageBox.Show($"تحذير: لم يتم العثور على البند '{keyword}' في قاعدة البيانات.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return 0;
                    }
                    return item.UnitPrice;
                }

                if (modelConfiguration != null)
                {
                    if (selectedClient.BasementCount > 0)
                        AddCostItem(costItems, "بدروم", modelConfiguration.DefaultBasementArea * selectedClient.BasementCount.Value, GetUnitPrice("بدروم"));

                    if (selectedClient.GroundFloor > 0)
                        AddCostItem(costItems, "دور أرضي", modelConfiguration.DefaultGroundFloorArea * selectedClient.GroundFloor, GetUnitPrice("ارضي"));

                    if (modelConfiguration.DefaultMezzanineArea > 0 && selectedClient.HasMezzanineFloor)
                        AddCostItem(costItems, "ميزانين", modelConfiguration.DefaultMezzanineArea, GetUnitPrice("ميزانين"));

                    if (modelConfiguration.DefaultRepeatedFloorArea > 0 && selectedClient.RepeatedFloors > 0)
                        AddCostItem(costItems, "دور متكرر", modelConfiguration.DefaultRepeatedFloorArea * selectedClient.RepeatedFloors.Value, GetUnitPrice("متكرر"));

                    if (selectedClient.RoofRooms > 0)
                        AddCostItem(costItems, "غرف سطح", modelConfiguration.DefaultRoofRoomsArea * selectedClient.RoofRooms.Value, GetUnitPrice("سطح"));

                    if (modelConfiguration.DefaultWaterTankArea > 0 && selectedClient.HasWaterTank)
                        AddCostItem(costItems, "خزان مياه", modelConfiguration.DefaultWaterTankArea, GetUnitPrice("خزان"));

                    if (modelConfiguration.DefaultFenceLength > 0)
                    {
                        AddCostItem(costItems, "سور", modelConfiguration.DefaultFenceLength, GetUnitPrice("سور"));
                    }

                    totalCost = costItems.Sum(item => item.Total);
                }
                else
                {
                    MessageBox.Show($"لم يتم العثور على تكوين النموذج: {selectedClient.Model}", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                string licenseDescription = GetLicenseDescription(selectedClient, modelConfiguration);
                string landAddress = GetLandAddress(selectedClient);

                string projectType = "";
                string modelDetails = "";

                if (selectedClient.Model == "أ" || selectedClient.Model == "ب" || selectedClient.Model == "ج")
                {
                    projectType = "مشروع الاسكان الاجتماعي";
                    modelDetails = $"نموذج {selectedClient.Model}";
                }
                else if (selectedClient.Model == "متميز" || selectedClient.Model == "مميز")
                {
                    projectType = "مشروع الاسكان المتميز";
                    decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                    modelDetails = $"{landArea.ToString("G", new CultureInfo("ar-EG"))} م2";
                }
                else if (selectedClient.Model == "صناعي")
                {
                    projectType = "مشروع صناعي";
                    decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                    modelDetails = $"{landArea.ToString("G", new CultureInfo("ar-EG"))} م2";
                }

                string basementDepth = "";
                string foundationLevel = "";
                string constructionHeight = "";
                decimal? landAreaTotal = (selectedClient.LandLength.HasValue && selectedClient.LandWidth.HasValue)
                                       ? selectedClient.LandLength.Value * selectedClient.LandWidth.Value
                                       : (decimal?)null;

                if (selectedClient.BasementCount == 1)
                {
                    basementDepth = "-2.20 متر";
                }
                else if (selectedClient.BasementCount == 2)
                {
                    basementDepth = "-6.20 متر";
                }
                else
                {
                    basementDepth = "0";
                }

                if (selectedClient.BasementCount == 1)
                {
                    foundationLevel = "-3.20 متر";
                }
                else if (selectedClient.BasementCount == 2)
                {
                    foundationLevel = "-7.20 متر";
                }
                else
                {
                    foundationLevel = "-1.5 متر";
                }

                if (selectedClient.Model == "أ" || selectedClient.Model == "ب" || selectedClient.Model == "ج")
                {
                    constructionHeight = "13.20 متر";
                }
                else
                {
                    constructionHeight = "";
                }

                // حساب التكاليف الأصلية مباشرة من جدول LicenseCostItems
                decimal fenceCost = modelConfiguration != null && modelConfiguration.DefaultFenceLength > 0 ? GetUnitPrice("سور") : 0;
                decimal basementCost = modelConfiguration != null && selectedClient.BasementCount > 0 ? GetUnitPrice("بدروم") : 0;
                decimal groundFloorCost = modelConfiguration != null && selectedClient.GroundFloor > 0 ? GetUnitPrice("ارضي") : 0;
                decimal repeatedFloorCost = modelConfiguration != null && selectedClient.RepeatedFloors > 0 ? GetUnitPrice("متكرر") : 0;
                decimal roofRoomsCost = modelConfiguration != null && selectedClient.RoofRooms > 0 ? GetUnitPrice("سطح") : 0;

                // حساب إجمالي التكاليف
                decimal totalFenceCost = modelConfiguration != null && modelConfiguration.DefaultFenceLength > 0 ? modelConfiguration.DefaultFenceLength * GetUnitPrice("سور") : 0;
                decimal totalBasementCost = modelConfiguration != null && selectedClient.BasementCount > 0
                    ? modelConfiguration.DefaultBasementArea * selectedClient.BasementCount.Value * GetUnitPrice("بدروم")
                    + (selectedClient.HasMezzanineFloor ? modelConfiguration.DefaultMezzanineArea * GetUnitPrice("ميزانين") : 0)
                    : 0;
                decimal totalGroundFloorCost = modelConfiguration != null && selectedClient.GroundFloor > 0
                    ? GetUnitPrice("ارضي") * modelConfiguration.DefaultGroundFloorArea * selectedClient.GroundFloor
                    : 0;
                decimal totalRepeatedFloorCost = modelConfiguration != null && selectedClient.RepeatedFloors > 0
                    ? GetUnitPrice("متكرر") * modelConfiguration.DefaultRepeatedFloorArea * selectedClient.RepeatedFloors.Value
                    : 0;
                decimal totalRoofRoomsCost = modelConfiguration != null && selectedClient.RoofRooms > 0
                    ? modelConfiguration.DefaultRoofRoomsArea * GetUnitPrice("سطح") * selectedClient.RoofRooms.Value
                    : 0;

                // تحويل تكلفة الترخيص إلى نص عربي لفظي
                string totalCostInWords = ConvertToArabicWords(totalCost);

                var replacements = new Dictionary<string, string>
                {
                    { "[اسم المالك]", selectedClient?.OwnerName ?? "" },
                    { "[رقم بطاقة المالك]", selectedClient?.IDCardNumber ?? "" },
                    { "[عنوان المالك]", selectedClient?.Address ?? "" },
                    { "[المدينة و المحافظة للمالك]", selectedClient?.CityAndGovernorate ?? "" },
                    { "[رقم الهاتف للمالك]", selectedClient?.PhoneNumber ?? "" },
                    { "[اسم المهندس]", selectedClient?.Engineer?.Name ?? "" },
                    { "[رقم بطاقة المهندس]", selectedClient?.Engineer?.IDCardNumber ?? "" },
                    { "[عنوان المهندس]", selectedClient?.Engineer?.Address ?? "" },
                    { "[المدينة والمحافظة للمهندس]", selectedClient?.Engineer?.CityAndGovernorate ?? "" },
                    { "[رقم القيد للمهندس]", selectedClient?.Engineer?.SyndicateRegistration ?? "" },
                    { "[رقم السجل الهندسي للمهندس]", selectedClient?.Engineer?.EngineeringRegistry ?? "" },
                    { "[رقم الهاتف للمهندس]", selectedClient?.Engineer?.PhoneNumber ?? "" },
                    { "[منطوق الترخيص]", licenseDescription },
                    { "[عنوان قطعة الأرض]", landAddress },
                    { "[تكلفة الترخيص]", totalCost.ToString("N2", new CultureInfo("ar-EG")) },
                    { "[تكلفة الترخيص بالعربي]", totalCostInWords },
                    { "[نوع المشروع]", projectType },
                    { "[النموزج]", modelDetails },
                    { "[رقم القطعه]", selectedClient?.PieceNumber ?? "" },
                    { "[المجاوة]", selectedClient?.NeighborhoodNumber ?? "" },
                    { "[الحي]", selectedClient?.DistrictNumber ?? "" },
                    { "[المدينة]", selectedClient?.PieceCity ?? "" },
                    { "[المحافظة]", selectedClient?.PieceGovernorate ?? "" },
                    { "[مساحة الأرض]", landAreaTotal.HasValue ? landAreaTotal.Value.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[مساحة البناء]", modelConfiguration != null ? modelConfiguration.DefaultGroundFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[عمق البدروم]", basementDepth },
                    { "[منسوب ألتأسيس]", foundationLevel },
                    { "[ارتفاع ألمنشأ]", constructionHeight },
                    { "[طول السور]", modelConfiguration != null ? modelConfiguration.DefaultFenceLength.ToString("G", new CultureInfo("ar-EG")) + " م" : "" },
                    { "[مسلحة البدروم]", modelConfiguration != null ? (selectedClient.HasMezzanineFloor ? (modelConfiguration.DefaultBasementArea + modelConfiguration.DefaultMezzanineArea).ToString("G", new CultureInfo("ar-EG")) + " م2" : modelConfiguration.DefaultBasementArea.ToString("G", new CultureInfo("ar-EG")) + " م2") : "" },
                    { "[مساحة الدور أرضي]", modelConfiguration != null ? modelConfiguration.DefaultGroundFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[مساحة الدور المتكرر]", modelConfiguration != null ? modelConfiguration.DefaultRepeatedFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[مساحة غرف السطح]", modelConfiguration != null ? modelConfiguration.DefaultRoofRoomsArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[تكلفة ألسور]", fenceCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[تكلفة البدروم]", basementCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[تكلفة أرضي]", groundFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[تكلفة الدور المتكرر]", repeatedFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[تكلفة غرف السطح]", roofRoomsCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي السور]", totalFenceCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي البدروم]", totalBasementCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي الأرضي]", totalGroundFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي المتكرر]", totalRepeatedFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي السطح]", totalRoofRoomsCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" }
                };

                foreach (var cell in worksheet.CellsUsed().Where(c => !c.HasFormula && !string.IsNullOrEmpty(c.GetValue<string>())))
                {
                    string cellText = cell.GetValue<string>();
                    foreach (var replacement in replacements)
                        cellText = cellText.Replace(replacement.Key, replacement.Value);
                    cell.Value = cellText;
                }

                workbook.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تعديل الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void AddCostItem(List<(string, decimal, decimal, decimal)> list, string name, decimal quantity, decimal unitPrice)
        {
            if (unitPrice > 0)
            {
                list.Add((name, quantity, unitPrice, quantity * unitPrice));
            }
        }

        private static string GetLicenseDescription(Client client, ClientModelConfiguration? modelConfiguration)
        {
            var parts = new List<string>();
            if (client.BasementCount > 0) parts.Add("البدروم السفلي");
            if (client.GroundFloor > 0) parts.Add("الدور الارضي");
            if (client.RepeatedFloors > 0) parts.Add($"{client.RepeatedFloors} أدوار متكررة");
            if (client.RoofRooms > 0) parts.Add("غرف السطح");
            if (modelConfiguration?.DefaultFenceLength > 0) parts.Add("السور");
            if (client.HasWaterTank) parts.Add("خزان مياه");
            if (client.HasMezzanineFloor) parts.Add("ميزانين");
            return string.Join(" و", parts);
        }

        private static string GetLandAddress(Client client)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(client.PieceNumber)) parts.Add($"قطعة {client.PieceNumber}");
            if (!string.IsNullOrEmpty(client.NeighborhoodNumber)) parts.Add($"المجاورة {client.NeighborhoodNumber}");
            if (!string.IsNullOrEmpty(client.DistrictNumber)) parts.Add($"الحي {client.DistrictNumber}");
            if (!string.IsNullOrEmpty(client.PieceCity)) parts.Add($"مدينة {client.PieceCity}");
            if (!string.IsNullOrEmpty(client.PieceGovernorate)) parts.Add($"محافظة {client.PieceGovernorate}");
            return string.Join(" - ", parts);
        }

        private static void ModifyWordFile(string filePath, Client selectedClient, ClientModelConfiguration? modelConfiguration, List<LicenseCostItem> licenseCostItems)
        {
            try
            {
                byte[] fileBytes = File.ReadAllBytes(filePath);
                using var document = new XWPFDocument(new System.IO.MemoryStream(fileBytes));

                decimal totalCost = 0;
                var costItems = new List<(string ItemName, decimal Quantity, decimal UnitPrice, decimal Total)>();

                decimal GetUnitPrice(string keyword)
                {
                    var item = licenseCostItems.FirstOrDefault(c => c.ItemName.Contains(keyword));
                    if (item == null)
                    {
                        MessageBox.Show($"تحذير: لم يتم العثور على البند '{keyword}' في قاعدة البيانات.", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return 0;
                    }
                    return item.UnitPrice;
                }

                if (modelConfiguration != null)
                {
                    if (selectedClient.BasementCount > 0)
                        AddCostItem(costItems, "بدروم", modelConfiguration.DefaultBasementArea * selectedClient.BasementCount.Value, GetUnitPrice("بدروم"));

                    if (selectedClient.GroundFloor > 0)
                        AddCostItem(costItems, "دور أرضي", modelConfiguration.DefaultGroundFloorArea * selectedClient.GroundFloor, GetUnitPrice("ارضي"));

                    if (modelConfiguration.DefaultMezzanineArea > 0 && selectedClient.HasMezzanineFloor)
                        AddCostItem(costItems, "ميزانين", modelConfiguration.DefaultMezzanineArea, GetUnitPrice("ميزانين"));

                    if (modelConfiguration.DefaultRepeatedFloorArea > 0 && selectedClient.RepeatedFloors > 0)
                        AddCostItem(costItems, "دور متكرر", modelConfiguration.DefaultRepeatedFloorArea * selectedClient.RepeatedFloors.Value, GetUnitPrice("متكرر"));

                    if (selectedClient.RoofRooms > 0)
                        AddCostItem(costItems, "غرف سطح", modelConfiguration.DefaultRoofRoomsArea * selectedClient.RoofRooms.Value, GetUnitPrice("سطح"));

                    if (modelConfiguration.DefaultWaterTankArea > 0 && selectedClient.HasWaterTank)
                        AddCostItem(costItems, "خزان مياه", modelConfiguration.DefaultWaterTankArea, GetUnitPrice("خزان"));

                    if (modelConfiguration.DefaultFenceLength > 0)
                    {
                        AddCostItem(costItems, "سور", modelConfiguration.DefaultFenceLength, GetUnitPrice("سور"));
                    }

                    totalCost = costItems.Sum(item => item.Total);
                }
                else
                {
                    MessageBox.Show($"لم يتم العثور على تكوين النموذج: {selectedClient.Model}", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                string licenseDescription = GetLicenseDescription(selectedClient, modelConfiguration);
                string landAddress = GetLandAddress(selectedClient);

                string projectType = "";
                string modelDetails = "";

                if (selectedClient.Model == "أ" || selectedClient.Model == "ب" || selectedClient.Model == "ج")
                {
                    projectType = "مشروع الاسكان الاجتماعي";
                    modelDetails = $"نموذج {selectedClient.Model}";
                }
                else if (selectedClient.Model == "متميز" || selectedClient.Model == "مميز")
                {
                    projectType = "مشروع الاسكان المتميز";
                    decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                    modelDetails = $"{landArea.ToString("G", new CultureInfo("ar-EG"))} م2";
                }
                else if (selectedClient.Model == "صناعي")
                {
                    projectType = "مشروع صناعي";
                    decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                    modelDetails = $"{landArea.ToString("G", new CultureInfo("ar-EG"))} م2";
                }

                string basementDepth = "";
                string foundationLevel = "";
                string constructionHeight = "";
                decimal? landAreaTotal = (selectedClient.LandLength.HasValue && selectedClient.LandWidth.HasValue)
                                       ? selectedClient.LandLength.Value * selectedClient.LandWidth.Value
                                       : (decimal?)null;

                if (selectedClient.BasementCount == 1)
                {
                    basementDepth = "-2.20 متر";
                }
                else if (selectedClient.BasementCount == 2)
                {
                    basementDepth = "-6.20 متر";
                }
                else
                {
                    basementDepth = "0";
                }

                if (selectedClient.BasementCount == 1)
                {
                    foundationLevel = "-3.20 متر";
                }
                else if (selectedClient.BasementCount == 2)
                {
                    foundationLevel = "-7.20 متر";
                }
                else
                {
                    foundationLevel = "-1.5 متر";
                }

                if (selectedClient.Model == "أ" || selectedClient.Model == "ب" || selectedClient.Model == "ج")
                {
                    constructionHeight = "13.20 متر";
                }
                else
                {
                    constructionHeight = "";
                }

                // حساب التكاليف الأصلية مباشرة من جدول LicenseCostItems
                decimal fenceCost = modelConfiguration != null && modelConfiguration.DefaultFenceLength > 0 ? GetUnitPrice("سور") : 0;
                decimal basementCost = modelConfiguration != null && selectedClient.BasementCount > 0 ? GetUnitPrice("بدروم") : 0;
                decimal groundFloorCost = modelConfiguration != null && selectedClient.GroundFloor > 0 ? GetUnitPrice("ارضي") : 0;
                decimal repeatedFloorCost = modelConfiguration != null && selectedClient.RepeatedFloors > 0 ? GetUnitPrice("متكرر") : 0;
                decimal roofRoomsCost = modelConfiguration != null && selectedClient.RoofRooms > 0 ? GetUnitPrice("سطح") : 0;

                // حساب إجمالي التكاليف
                decimal totalFenceCost = modelConfiguration != null && modelConfiguration.DefaultFenceLength > 0 ? modelConfiguration.DefaultFenceLength * GetUnitPrice("سور") : 0;
                decimal totalBasementCost = modelConfiguration != null && selectedClient.BasementCount > 0
                    ? modelConfiguration.DefaultBasementArea * selectedClient.BasementCount.Value * GetUnitPrice("بدروم")
                    + (selectedClient.HasMezzanineFloor ? modelConfiguration.DefaultMezzanineArea * GetUnitPrice("ميزانين") : 0)
                    : 0;
                decimal totalGroundFloorCost = modelConfiguration != null && selectedClient.GroundFloor > 0
                    ? GetUnitPrice("ارضي") * modelConfiguration.DefaultGroundFloorArea * selectedClient.GroundFloor
                    : 0;
                decimal totalRepeatedFloorCost = modelConfiguration != null && selectedClient.RepeatedFloors > 0
                    ? GetUnitPrice("متكرر") * modelConfiguration.DefaultRepeatedFloorArea * selectedClient.RepeatedFloors.Value
                    : 0;
                decimal totalRoofRoomsCost = modelConfiguration != null && selectedClient.RoofRooms > 0
                    ? modelConfiguration.DefaultRoofRoomsArea * GetUnitPrice("سطح") * selectedClient.RoofRooms.Value
                    : 0;

                // تحويل تكلفة الترخيص إلى نص عربي لفظي
                string totalCostInWords = ConvertToArabicWords(totalCost);

                var replacements = new Dictionary<string, string>
                {
                    { "[اسم المالك]", selectedClient?.OwnerName ?? "" },
                    { "[رقم بطاقة المالك]", selectedClient?.IDCardNumber ?? "" },
                    { "[عنوان المالك]", selectedClient?.Address ?? "" },
                    { "[المدينة و المحافظة للمالك]", selectedClient?.CityAndGovernorate ?? "" },
                    { "[رقم الهاتف للمالك]", selectedClient?.PhoneNumber ?? "" },
                    { "[اسم المهندس]", selectedClient?.Engineer?.Name ?? "" },
                    { "[رقم بطاقة المهندس]", selectedClient?.Engineer?.IDCardNumber ?? "" },
                    { "[عنوان المهندس]", selectedClient?.Engineer?.Address ?? "" },
                    { "[المدينة والمحافظة للمهندس]", selectedClient?.Engineer?.CityAndGovernorate ?? "" },
                    { "[رقم القيد للمهندس]", selectedClient?.Engineer?.SyndicateRegistration ?? "" },
                    { "[رقم السجل الهندسي للمهندس]", selectedClient?.Engineer?.EngineeringRegistry ?? "" },
                    { "[رقم الهاتف للمهندس]", selectedClient?.Engineer?.PhoneNumber ?? "" },
                    { "[منطوق الترخيص]", licenseDescription },
                    { "[عنوان قطعة الأرض]", landAddress },
                    { "[تكلفة الترخيص]", totalCost.ToString("N2", new CultureInfo("ar-EG")) },
                    { "[تكلفة الترخيص بالعربي]", totalCostInWords },
                    { "[نوع المشروع]", projectType },
                    { "[النموزج]", modelDetails },
                    { "[رقم القطعه]", selectedClient?.PieceNumber ?? "" },
                    { "[المجاوة]", selectedClient?.NeighborhoodNumber ?? "" },
                    { "[الحي]", selectedClient?.DistrictNumber ?? "" },
                    { "[المدينة]", selectedClient?.PieceCity ?? "" },
                    { "[المحافظة]", selectedClient?.PieceGovernorate ?? "" },
                    { "[مساحة الأرض]", landAreaTotal.HasValue ? landAreaTotal.Value.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[مساحة البناء]", modelConfiguration != null ? modelConfiguration.DefaultGroundFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[عمق البدروم]", basementDepth },
                    { "[منسوب ألتأسيس]", foundationLevel },
                    { "[ارتفاع ألمنشأ]", constructionHeight },
                    { "[طول السور]", modelConfiguration != null ? modelConfiguration.DefaultFenceLength.ToString("G", new CultureInfo("ar-EG")) + " م" : "" },
                    { "[مسلحة البدروم]", modelConfiguration != null ? (selectedClient.HasMezzanineFloor ? (modelConfiguration.DefaultBasementArea + modelConfiguration.DefaultMezzanineArea).ToString("G", new CultureInfo("ar-EG")) + " م2" : modelConfiguration.DefaultBasementArea.ToString("G", new CultureInfo("ar-EG")) + " م2") : "" },
                    { "[مساحة الدور أرضي]", modelConfiguration != null ? modelConfiguration.DefaultGroundFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[مساحة الدور المتكرر]", modelConfiguration != null ? modelConfiguration.DefaultRepeatedFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[مساحة غرف السطح]", modelConfiguration != null ? modelConfiguration.DefaultRoofRoomsArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                    { "[تكلفة ألسور]", fenceCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[تكلفة البدروم]", basementCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[تكلفة أرضي]", groundFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[تكلفة الدور المتكرر]", repeatedFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[تكلفة غرف السطح]", roofRoomsCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي السور]", totalFenceCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي البدروم]", totalBasementCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي الأرضي]", totalGroundFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي المتكرر]", totalRepeatedFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                    { "[اجمالي السطح]", totalRoofRoomsCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" }
                };

                // استبدال النصوص في الفقرات
                foreach (var paragraph in document.Paragraphs)
                {
                    string text = paragraph.ParagraphText;
                    foreach (var replacement in replacements)
                        text = text.Replace(replacement.Key, replacement.Value);
                    
                    // تحديث النص
                    for (int i = 0; i < paragraph.Runs.Count; i++)
                    {
                        if (i == 0)
                            paragraph.Runs[i].SetText(text);
                        else
                            paragraph.Runs[i].SetText("");
                    }
                }

                // استبدال النصوص في الجداول
                foreach (var table in document.Tables)
                {
                    foreach (var row in table.Rows)
                    {
                        foreach (var cell in row.GetTableCells())
                        {
                            foreach (var paragraph in cell.Paragraphs)
                            {
                                string text = paragraph.ParagraphText;
                                foreach (var replacement in replacements)
                                    text = text.Replace(replacement.Key, replacement.Value);
                                
                                for (int i = 0; i < paragraph.Runs.Count; i++)
                                {
                                    if (i == 0)
                                        paragraph.Runs[i].SetText(text);
                                    else
                                        paragraph.Runs[i].SetText("");
                                }
                            }
                        }
                    }
                }

                // حفظ الملف
                using var stream = new FileStream(filePath, FileMode.Create);
                document.Write(stream);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تعديل ملف الوورد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void PrintWordDocument(string filePath)
        {
            try
            {
                // استخدام Process.Start لفتح ملف Word مع الطباعة
                var printProcess = new System.Diagnostics.Process();
                printProcess.StartInfo.FileName = filePath;
                printProcess.StartInfo.Verb = "print";
                printProcess.StartInfo.CreateNoWindow = true;
                printProcess.StartInfo.UseShellExecute = true;
                printProcess.Start();
                printProcess.WaitForExit();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء طباعة ملف الوورد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string ConvertToArabicWords(decimal amount)
        {
            if (amount == 0) return "صفر جنيهات";

            // قوائم الأرقام والوحدات
            string[] ones = { "", "واحد", "اثنان", "ثلاثة", "أربعة", "خمسة", "ستة", "سبعة", "ثمانية", "تسعة" };
            string[] teens = { "عشرة", "أحد عشر", "اثنا عشر", "ثلاثة عشر", "أربعة عشر", "خمسة عشر", "ستة عشر", "سبعة عشر", "ثمانية عشر", "تسعة عشر" };
            string[] tens = { "", "", "عشرون", "ثلاثون", "أربعون", "خمسون", "ستون", "سبعون", "ثمانون", "تسعون" };
            string[] hundreds = { "", "مائة", "مائتان", "ثلاثمائة", "أربعمائة", "خمسمائة", "ستمائة", "سبعمائة", "ثمانمائة", "تسعمائة" };
            string[] thousands = { "", "ألف", "ألفان", "ثلاثة آلاف", "أربعة آلاف", "خمسة آلاف", "ستة آلاف", "سبعة آلاف", "ثمانية آلاف", "تسعة آلاف", "آلاف" };
            string[] millions = { "", "مليون", "مليونان", "ثلاثة ملايين", "أربعة ملايين", "خمسة ملايين", "ستة ملايين", "سبعة ملايين", "ثمانية ملايين", "تسعة ملايين", "ملايين" };

            long pounds = (long)Math.Floor(amount);
            int piasters = (int)Math.Round((amount - pounds) * 100);

            List<string> result = new List<string>();

            // تحويل الجزء الصحيح (الجنيهات)
            if (pounds > 0)
            {
                // ملايين
                if (pounds >= 1000000)
                {
                    long millionsCount = pounds / 1000000;
                    pounds %= 1000000;
                    if (millionsCount == 1)
                        result.Add(millions[1]);
                    else if (millionsCount == 2)
                        result.Add(millions[2]);
                    else if (millionsCount <= 10)
                        result.Add($"{ones[millionsCount]} {millions[10]}");
                    else
                        result.Add($"{ConvertToArabicWords(millionsCount)} {millions[10]}");
                }

                // آلاف
                if (pounds >= 1000)
                {
                    long thousandsCount = pounds / 1000;
                    pounds %= 1000;
                    if (thousandsCount == 1)
                        result.Add(thousands[1]);
                    else if (thousandsCount == 2)
                        result.Add(thousands[2]);
                    else if (thousandsCount <= 10)
                        result.Add(thousands[thousandsCount]);
                    else
                        result.Add($"{ConvertToArabicWords(thousandsCount)} {thousands[10]}");
                }

                // مئات
                if (pounds >= 100)
                {
                    long hundredsCount = pounds / 100;
                    pounds %= 100;
                    result.Add(hundreds[hundredsCount]);
                }

                // عشرات وآحاد
                if (pounds > 0)
                {
                    if (pounds <= 10)
                        result.Add(ones[pounds]);
                    else if (pounds <= 19)
                        result.Add(teens[pounds - 10]);
                    else
                    {
                        long ten = pounds / 10;
                        long one = pounds % 10;
                        if (one == 0)
                            result.Add(tens[ten]);
                        else
                            result.Add($"{tens[ten]} و{ones[one]}");
                    }
                }

                // إضافة كلمة "جنيه"
                long totalPounds = (long)Math.Floor(amount);
                if (totalPounds == 1)
                    result.Add("جنيه واحد");
                else if (totalPounds == 2)
                    result.Add("جنيهان");
                else
                    result.Add("جنيهات");
            }

            // تحويل القروش
            if (piasters > 0)
            {
                if (piasters <= 10)
                {
                    if (piasters == 1)
                        result.Add("قرش واحد");
                    else if (piasters == 2)
                        result.Add("قرشان");
                    else
                        result.Add($"{ones[piasters]} قروش");
                }
                else if (piasters <= 19)
                {
                    result.Add($"{teens[piasters - 10]} قرشًا");
                }
                else
                {
                    int ten = piasters / 10;
                    int one = piasters % 10;
                    if (one == 0)
                        result.Add($"{tens[ten]} قرشًا");
                    else
                        result.Add($"{tens[ten]} و{ones[one]} قرشًا");
                }
            }

            return string.Join(" و", result.Where(s => !string.IsNullOrEmpty(s)));
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            new HomePage().Show();
            Close();
        }

        private void BackToClientManagementButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            new ClientsPage().Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                App.ShutdownApplication();
        }

        private void ExcelButton_PrintDirect(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem menuItem || menuItem.Tag is not string excelFilePathSettingName) return;

            string? filePath = GetExcelFilePathFromSettings(excelFilePathSettingName);

            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                MessageBox.Show("لم يتم تحديد أو العثور على ملف الإكسل.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            using var dbContext = new AppDbContext();

            var selectedClient = dbContext.Clients
                .Include(c => c.Engineer)
                .FirstOrDefault(c => c.ID == _selectedClientId);

            if (selectedClient == null)
            {
                MessageBox.Show("لم يتم العثور على العميل المحدد في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var modelConfiguration = !string.IsNullOrEmpty(selectedClient.Model)
                ? dbContext.ClientModelConfigurations.FirstOrDefault(m => m.ModelName == selectedClient.Model)
                : null;

            var licenseCostItems = dbContext.LicenseCostItems.ToList();

            string tempFilePath = Path.Combine(Path.GetTempPath(), $"TempExcel_{Guid.NewGuid()}.xlsx");

            try
            {
                File.Copy(filePath, tempFilePath, true);
                ModifyExcelFile(tempFilePath, selectedClient, modelConfiguration, licenseCostItems);

                // قراءة عدد النسخ
                if (!int.TryParse(CopiesTextBox.Text, out int copies) || copies < 1)
                {
                    MessageBox.Show("الرجاء إدخال عدد نسخ صحيح (1 أو أكثر).", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // استخدام Excel Automation لفتح نافذة إعدادات الطباعة
                Excel.Application excelApp = new Excel.Application();
                Excel.Workbook workbook = excelApp.Workbooks.Open(tempFilePath);
                
                // إظهار نافذة إعدادات الطباعة — إلغاؤها يعني عدم طباعة أي نسخة إضافية
                bool dialogResult = (bool)excelApp.Dialogs[Excel.XlBuiltInDialog.xlDialogPrint].Show();

                if (dialogResult)
                {
                    // الحوار نفسه يطبع النسخة الأولى؛ نطبع الباقي
                    for (int i = 1; i < copies; i++)
                    {
                        workbook.PrintOut();
                    }
                    MessageBox.Show($"تم إرسال {copies} نسخة/نسخ للطباعة بنجاح.", "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                // إغلاق Excel دون حفظ التغييرات
                workbook.Close(false);
                excelApp.Quit();
                System.Runtime.InteropServices.Marshal.ReleaseComObject(workbook);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(excelApp);

                // حذف الملف المؤقت بعد الطباعة
                try
                {
                    if (File.Exists(tempFilePath))
                        File.Delete(tempFilePath);
                }
                catch (Exception) { }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء الطباعة المباشرة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}