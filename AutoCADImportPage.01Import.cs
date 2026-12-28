// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من AutoCADImportPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.IO;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Quantity;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AutoCADImportPage
    {
        private async void btnImport_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtFilePath.Text) || txtFilePath.Text == "لم يتم اختيار ملف")
            {
                AppDialogs.Show("يرجى اختيار ملف DWG أو DXF أولاً.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!File.Exists(txtFilePath.Text))
            {
                AppDialogs.Show("الملف المحدد غير موجود.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // لا نعتمد على زر الاختيار: ملف .dxf يذهب دائماً لمسار netDxf
            // وملف .dwg لمسار AutoCAD COM، مع مزامنة الواجهة مع الامتداد.
            bool? detectedUseDXF = SyncImportTypeFromExtension(txtFilePath.Text);
            if (detectedUseDXF == null)
            {
                AppDialogs.Show("صيغة الملف غير مدعومة. اختر ملف DWG أو DXF.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            bool useDXF = detectedUseDXF.Value;

            if (!useDXF && !_importService.IsAutoCADInstalled())
            {
                AppDialogs.Show("AutoCAD غير مثبت على الجهاز. يرجى اختيار DXF أو تثبيت AutoCAD.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                // Show progress
                if (borderProgress != null)
                    borderProgress.Visibility = Visibility.Visible;
                if (borderResults != null)
                    borderResults.Visibility = Visibility.Collapsed;
                if (btnImport != null)
                    btnImport.IsEnabled = false;
                if (txtStatus != null)
                    txtStatus.Text = useDXF ? "جاري الاستيراد من DXF... 10%" : "جاري الاستيراد من AutoCAD... 10%";

                // Force UI update
                Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

                // Import quantities based on file type - use STA thread for COM
                List<AutoCADImportService.OpeningSchedule> openingSchedule;
                double tableX = 0;

                if (useDXF)
                {
                    // DXF import can run on normal thread
                    _importedQuantities = _dxfImportService.ImportQuantitiesFromDXF(txtFilePath.Text);

                    if (txtStatus != null)
                        txtStatus.Text = "جاري الاستيراد من DXF... 50%";

                    if (_importedQuantities == null)
                    {
                        AppDialogs.Show("فشل استيراد البيانات من DXF.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    // Parse opening schedule using DXF service (DXF افتراضياً متر)
                    (openingSchedule, tableX) = _dxfImportService.ParseScheduleRtl(_importedQuantities, 1.0);

                    if (txtStatus != null)
                        txtStatus.Text = "جاري الاستيراد من DXF... 70%";

                    if (openingSchedule == null || openingSchedule.Count == 0)
                    {
                        openingSchedule = new List<AutoCADImportService.OpeningSchedule>();
                    }
                }
                else
                {
                    // DWG import - simple synchronous call (UI may freeze briefly)
                    try
                    {
                        _importedQuantities = _importService.ImportQuantitiesFromDWG(txtFilePath.Text);
                    }
                    catch (Exception ex)
                    {
                        AppDialogs.Show($"خطأ في استيراد DWG: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    if (txtStatus != null)
                        txtStatus.Text = "جاري الاستيراد من AutoCAD... 50%";

                    if (_importedQuantities == null)
                    {
                        AppDialogs.Show("فشل استيراد البيانات من AutoCAD.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    // الحصول على معامل التحويل من الخدمة
                    double unitConversionFactor = _importService.LastUnitConversionFactor;

                    // Parse opening schedule using the new RTL-aware parser
                    (openingSchedule, tableX) = _importService.ParseScheduleRtl(_importedQuantities, unitConversionFactor);

                    if (txtStatus != null)
                        txtStatus.Text = "جاري الاستيراد من AutoCAD... 70%";

                    if (openingSchedule == null || openingSchedule.Count == 0)
                    {
                        // Fallback to old methods if RTL parser fails
                        openingSchedule = _importService.ParseOpeningScheduleFromTable(_importedQuantities, unitConversionFactor);
                        if (openingSchedule == null || openingSchedule.Count == 0)
                        {
                            openingSchedule = _importService.ParseOpeningScheduleFromDrawnTable(_importedQuantities, unitConversionFactor);
                        }
                        if (openingSchedule == null || openingSchedule.Count == 0)
                        {
                            openingSchedule = _importService.ParseOpeningScheduleFromText(_importedQuantities, unitConversionFactor);
                        }
                    }
                }

                if (openingSchedule == null)
                    openingSchedule = new List<AutoCADImportService.OpeningSchedule>();

                if (txtStatus != null)
                    txtStatus.Text = useDXF ? "جاري الاستيراد من DXF... 80%" : "جاري الاستيراد من AutoCAD... 80%";

                // Extract walls from WALL layer
                var wallLines = _importedQuantities
                    .Where(q => q.Layer == "WALL" && q.Description != null && q.Description.Contains("الطول:"))
                    .ToList();

                double totalWallLength = 0;
                foreach (var wallLine in wallLines)
                {
                    if (wallLine.Description == null) continue;
                    var parts = wallLine.Description.Split(new[] { "الطول: " }, StringSplitOptions.None);
                    if (parts.Length > 1 && double.TryParse(parts[1].Trim(), out double length))
                    {
                        totalWallLength += length;
                    }
                }

                // الحوائط ممثلة بخطين متوازيين في AutoCAD
                // لذا نقسم إجمالي الأطوال على 2 للحصول على الطول الفعلي
                totalWallLength = totalWallLength / 2.0;

                // Extract doors and windows with their positions
                var doors = _importedQuantities
                    .Where(q => q.Layer == "door" && !string.IsNullOrEmpty(q.BlockName))
                    .ToList();

                var windows = _importedQuantities
                    .Where(q => q.Layer == "WINDOW" && !string.IsNullOrEmpty(q.BlockName))
                    .ToList();

                // Parse floor height from input
                if (!double.TryParse(txtNetFloorHeight?.Text, out double netFloorHeight))
                {
                    netFloorHeight = 3.0; // Default
                }

                // Parse wall thickness from input OR extract from file
                double wallThickness = 0.25;
                if (!double.TryParse(txtWallThickness?.Text, out wallThickness))
                {
                    // استخراج سمك الحائط من DWG/DXF
                    if (useDXF)
                    {
                        wallThickness = 0.25; // DXF doesn't have ExtractWallThickness yet, use default
                    }
                    else
                    {
                        wallThickness = _importService.ExtractWallThickness(_importedQuantities);
                    }
                    // تحديث الحقل بالمستخرج
                    if (txtWallThickness != null)
                        txtWallThickness.Text = wallThickness.ToString("F2");
                }

                // Clear existing walls and deductions
                _walls.Clear();
                _deductions.Clear();

                // Create walls from extracted data
                if (totalWallLength > 0)
                {
                    var wall = new Wall
                    {
                        WallNumber = $"W-001",
                        Floor = txtFloor?.Text ?? "",
                        Location = useDXF ? "من DXF" : "من DWG",
                        WallType = "طوبة",
                        Length = totalWallLength,
                        Height = netFloorHeight,
                        Thickness = wallThickness,
                        Source = useDXF ? "DXF" : "AutoCAD DWG"
                    };
                    _walls.Add(wall);

                    // Add deductions for doors
                    foreach (var door in doors)
                    {
                        // Find nearest tag for model identification
                        string doorModel = useDXF
                            ? _dxfImportService.FindNearestTag(door, _importedQuantities, tableX) ?? door.BlockName ?? ""
                            : _importService.FindNearestTag(door, _importedQuantities, tableX) ?? door.BlockName ?? "";

                        // Try to get dimensions from schedule using the model
                        double? doorWidth = null;
                        double? doorHeight = null;

                        var scheduleItem = openingSchedule.FirstOrDefault(s => s.Model == doorModel);
                        if (scheduleItem != null)
                        {
                            doorWidth = scheduleItem.Width;
                            doorHeight = scheduleItem.Height;
                        }
                        else if (door.Attributes != null && door.Attributes.Count > 0)
                        {
                            // Fallback to attributes
                            // Look for DOOR_TYPE attribute
                            if (door.Attributes.ContainsKey("DOOR_TYPE") && !string.IsNullOrEmpty(door.Attributes["DOOR_TYPE"]))
                            {
                                doorModel = door.Attributes["DOOR_TYPE"];
                            }
                            // Look for WIDTH attribute
                            if (door.Attributes.ContainsKey("WIDTH") && double.TryParse(door.Attributes["WIDTH"], out double attrWidth))
                            {
                                doorWidth = attrWidth;
                            }
                            // Look for HEIGHT attribute
                            if (door.Attributes.ContainsKey("HEIGHT") && double.TryParse(door.Attributes["HEIGHT"], out double attrHeight))
                            {
                                doorHeight = attrHeight;
                            }
                        }

                        // فقط إذا تم العثور على الأبعاد، أضف الخصم
                        if (doorWidth.HasValue && doorHeight.HasValue)
                        {
                            var deduction = new WallDeduction
                            {
                                WallId = wall.Id,
                                DeductionType = "باب",
                                DeductionNumber = doorModel,
                                Width = doorWidth.Value,
                                Height = doorHeight.Value,
                                Count = 1,
                                Source = useDXF ? "DXF" : "AutoCAD DWG"
                            };
                            _deductions.Add(deduction);
                        }
                        else
                        {
                            // الموديل غير مربوط - يمكن إضافته لقائمة للمراجعة
                            System.Diagnostics.Debug.WriteLine($"باب غير مربوط: {doorModel}");
                        }
                    }

                    // Add deductions for windows
                    foreach (var window in windows)
                    {
                        // Find nearest tag for model identification
                        string windowModel = useDXF
                            ? _dxfImportService.FindNearestTag(window, _importedQuantities, tableX) ?? window.BlockName ?? ""
                            : _importService.FindNearestTag(window, _importedQuantities, tableX) ?? window.BlockName ?? "";

                        // Try to get dimensions from schedule using the model
                        double? windowWidth = null;
                        double? windowHeight = null;

                        var scheduleItem = openingSchedule.FirstOrDefault(s => s.Model == windowModel);
                        if (scheduleItem != null)
                        {
                            windowWidth = scheduleItem.Width;
                            windowHeight = scheduleItem.Height;
                        }
                        else if (window.Attributes != null && window.Attributes.Count > 0)
                        {
                            // Fallback to attributes
                            // Look for WINDOW_TYPE attribute
                            if (window.Attributes.ContainsKey("WINDOW_TYPE") && !string.IsNullOrEmpty(window.Attributes["WINDOW_TYPE"]))
                            {
                                windowModel = window.Attributes["WINDOW_TYPE"];
                            }
                            // Look for WIDTH attribute
                            if (window.Attributes.ContainsKey("WIDTH") && double.TryParse(window.Attributes["WIDTH"], out double attrWidth))
                            {
                                windowWidth = attrWidth;
                            }
                            // Look for HEIGHT attribute
                            if (window.Attributes.ContainsKey("HEIGHT") && double.TryParse(window.Attributes["HEIGHT"], out double attrHeight))
                            {
                                windowHeight = attrHeight;
                            }
                        }

                        // فقط إذا تم العثور على الأبعاد، أضف الخصم
                        if (windowWidth.HasValue && windowHeight.HasValue)
                        {
                            var deduction = new WallDeduction
                            {
                                WallId = wall.Id,
                                DeductionType = "شباك",
                                DeductionNumber = windowModel,
                                Width = windowWidth.Value,
                                Height = windowHeight.Value,
                                Count = 1,
                                Source = useDXF ? "DXF" : "AutoCAD DWG"
                            };
                            _deductions.Add(deduction);
                        }
                        else
                        {
                            // الموديل غير مربوط - يمكن إضافته لقائمة للمراجعة
                            System.Diagnostics.Debug.WriteLine($"شباك غير مربوط: {windowModel}");
                        }
                    }

                    // ربط الخصومات بالحائط
                    wall.Deductions = _deductions;

                    // حساب الخصومات فعلياً
                    _deductionEngine.CalculateWallDeductions(wall);

                    // Update DataGrids
                    if (dgWalls != null)
                    {
                        dgWalls.ItemsSource = null;
                        dgWalls.ItemsSource = _walls;
                    }
                    if (dgDeductions != null)
                    {
                        dgDeductions.ItemsSource = null;
                        dgDeductions.ItemsSource = _deductions;
                    }
                }

                if (txtStatus != null)
                    txtStatus.Text = useDXF ? "جاري الاستيراد من DXF... 90%" : "جاري الاستيراد من AutoCAD... 90%";

                // Import geometry data — DWG فقط؛ DXF لا يلمس AutoCAD COM أبداً
                if (useDXF)
                {
                    _importedGeometry = null;
                }
                else
                {
                    try
                    {
                        _importedGeometry = _importService.ImportGeometryFromDWG(txtFilePath.Text);
                    }
                    catch (Exception)
                    {
                        _importedGeometry = null;
                    }
                }

                if (txtStatus != null)
                    txtStatus.Text = useDXF ? "جاري الاستيراد من DXF... 100%" : "جاري الاستيراد من AutoCAD... 100%";

                // Auto-fill calculator inputs with imported geometry:
                // مساحة الحوائط ← محارة/دهانات، مساحة الأرضية ← سيراميك،
                // ارتفاع الحائط ← حاسبة الطوب (الطول يبقى يدوياً)
                if (_importedGeometry != null)
                {
                    if (_importedGeometry.WallArea > 0)
                    {
                        txtCalcPlasterGrossArea.Text = _importedGeometry.WallArea.ToString("F2");
                        txtCalcPaintGrossArea.Text = _importedGeometry.WallArea.ToString("F2");
                    }
                    if (_importedGeometry.FloorArea > 0)
                    {
                        txtCalcCeramicGrossArea.Text = _importedGeometry.FloorArea.ToString("F2");
                    }
                    if (_importedGeometry.WallHeight > 0)
                    {
                        txtCalcBrickWallHeight.Text = _importedGeometry.WallHeight.ToString("F2");
                    }

                    // Fill openings from geometry
                    if (_importedGeometry.Openings != null && _importedGeometry.Openings.Count > 0)
                    {
                        _brickOpenings.Clear();
                        foreach (var opening in _importedGeometry.Openings)
                        {
                            _brickOpenings.Add(new OpeningItem
                            {
                                Type = opening.Type ?? "غير محدد",
                                Width = opening.Width > 0 ? opening.Width : 1.0,
                                Height = opening.Height > 0 ? opening.Height : 2.1,
                                Count = 1
                            });
                        }
                        RefreshBrickOpeningsGrid();
                    }
                }

                // Show results
                if (dgQuantities != null)
                    dgQuantities.ItemsSource = _importedQuantities;
                if (borderResults != null)
                    borderResults.Visibility = Visibility.Visible;
                if (tabCalculations != null)
                    tabCalculations.Visibility = Visibility.Visible;
                if (txtStatus != null)
                    txtStatus.Text = $"تم استيراد {_importedQuantities?.Count ?? 0} عنصر بنجاح";

                // Hide progress
                if (borderProgress != null)
                    borderProgress.Visibility = Visibility.Collapsed;
                if (btnImport != null)
                    btnImport.IsEnabled = true;
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ أثناء الاستيراد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                if (txtStatus != null)
                    txtStatus.Text = "فشل الاستيراد";
            }
            finally
            {
                if (borderProgress != null)
                    borderProgress.Visibility = Visibility.Collapsed;
                if (btnImport != null)
                    btnImport.IsEnabled = true;
            }
        }
    }
}
