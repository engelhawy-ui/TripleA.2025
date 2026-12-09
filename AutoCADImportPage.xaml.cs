using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Quantity;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Quantity;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew
{
    public partial class AutoCADImportPage : Page
    {
        private AutoCADImportService _importService;
        private DXFImportService _dxfImportService;
        private CalculationService _calculationService;
        private QuantityTakeoffService _quantityTakeoffService;
        private BrickCalculationEngine _brickCalculationEngine;
        private DeductionEngine _deductionEngine;
        
        private List<AutoCADImportService.QuantityItem>? _importedQuantities;
        private List<OpeningItem> _brickOpenings = new List<OpeningItem>();
        private AutoCADImportService.GeometryData? _importedGeometry;
        
        private List<Wall> _walls = new List<Wall>();
        private List<WallDeduction> _deductions = new List<WallDeduction>();
        private BrickMaterial? _selectedBrickMaterial;
        private BrickCalculationResult? _calculationResult;

        public AutoCADImportPage()
        {
            InitializeComponent();
            _importService = new AutoCADImportService();
            _dxfImportService = new DXFImportService();
            _calculationService = new CalculationService();
            
            var context = new AppDbContext();
            _quantityTakeoffService = new QuantityTakeoffService(context);
            _brickCalculationEngine = new BrickCalculationEngine();
            _deductionEngine = new DeductionEngine();
            
            CheckAutoCADStatus();
            LoadBrickMaterials();
            
            // Initialize openings DataGrid
            InitializeBrickOpenings();
        }

        private void InitializeBrickOpenings()
        {
            _brickOpenings.Add(new OpeningItem { Type = "باب", Width = 1.0, Height = 2.1, Count = 1 });
            _brickOpenings.Add(new OpeningItem { Type = "شباك", Width = 1.5, Height = 1.5, Count = 2 });
            dgBrickOpenings.ItemsSource = _brickOpenings;
        }

        private void LoadBrickMaterials()
        {
            // Load default brick material
            _selectedBrickMaterial = new BrickMaterial
            {
                Name = "طوب أحمر 25×12×6",
                Length = 0.25,
                Width = 0.12,
                Height = 0.06,
                MortarThicknessHorizontal = 0.01,
                MortarThicknessVertical = 0.01,
                WallType = "طوبة",
                WallThickness = 0.12,
                DefaultWastePercentage = 5.0
            };
        }

        private void btnAddWall_Click(object sender, RoutedEventArgs e)
        {
            var wall = new Wall
            {
                WallNumber = $"W-{_walls.Count + 1:000}",
                Floor = txtFloor.Text,
                Location = "غير محدد",
                WallType = "طوبة",
                Length = 5.0,
                Height = 3.0,
                Thickness = 0.12,
                Source = "Manual"
            };
            
            _walls.Add(wall);
            dgWalls.ItemsSource = null;
            dgWalls.ItemsSource = _walls;
        }

        private void btnAddDeduction_Click(object sender, RoutedEventArgs e)
        {
            if (_walls.Count == 0)
            {
                MessageBox.Show("يجب إضافة حائط أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var deduction = new WallDeduction
            {
                WallId = _walls[0].Id,
                DeductionType = "باب",
                DeductionNumber = $"D-{_deductions.Count + 1:000}",
                Width = 1.0,
                Height = 2.1,
                Count = 1,
                Source = "Manual"
            };
            
            _deductions.Add(deduction);
            dgDeductions.ItemsSource = null;
            dgDeductions.ItemsSource = _deductions;
        }

        private void btnCalculateAdvanced_Click(object sender, RoutedEventArgs e)
        {
            if (_walls.Count == 0)
            {
                MessageBox.Show("يجب إضافة حائط أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Parse brick dimensions from input fields
                if (!double.TryParse(txtBrickLength.Text, out double brickLength))
                    brickLength = 0.25;
                if (!double.TryParse(txtBrickWidth.Text, out double brickWidth))
                    brickWidth = 0.12;
                if (!double.TryParse(txtBrickHeight.Text, out double brickHeight))
                    brickHeight = 0.065;
                if (!double.TryParse(txtWastePercentage.Text, out double wastePercentage))
                    wastePercentage = 5.0;

                // Create brick material from input
                _selectedBrickMaterial = new BrickMaterial
                {
                    Name = "طوب مخصص",
                    Length = brickLength,
                    Width = brickWidth,
                    Height = brickHeight,
                    MortarThicknessHorizontal = 0.01,
                    MortarThicknessVertical = 0.01,
                    WallType = "طوبة",
                    WallThickness = 0.25,
                    DefaultWastePercentage = wastePercentage
                };

                // Calculate deductions for all walls
                _deductionEngine.CalculateMultipleWallsDeductions(_walls);

                // Calculate brick quantities
                _calculationResult = _brickCalculationEngine.CalculateMultipleWalls(_walls, _selectedBrickMaterial);

                // Display results
                txtNetQuantity.Text = $"{_calculationResult.NetQuantity:F0}";
                txtPurchaseQuantity.Text = $"{_calculationResult.PurchaseQuantity:F0}";

                txtBrickCountAdvanced.Text = $"{_calculationResult.PurchaseQuantity:F0}";
                txtCementBags.Text = $"{_calculationResult.CementBags:F0}";
                txtSandVolume.Text = $"{_calculationResult.SandVolume:F3}";

                txtBrickWastePercentage.Text = $"{_calculationResult.WastePercentage:F1}%";
                txtMortarWastePercentage.Text = $"{_calculationResult.MortarWastePercentage:F1}%";

                // عرض تفاصيل الخصومات من نتيجة الحساب
                txtBrickBeforeDeduction.Text = $"{_calculationResult.GrossBrickQuantity:F0}";
                txtBrickWindowDeduction.Text = $"{_calculationResult.WindowDeductionBricks:F0}";
                txtBrickDoorDeduction.Text = $"{_calculationResult.DoorDeductionBricks:F0}";
                txtBrickWasteAmount.Text = $"{_calculationResult.WasteQuantity:F0}";

                // Refresh walls grid to show net areas
                dgWalls.ItemsSource = null;
                dgWalls.ItemsSource = _walls;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnSaveTakeoff_Click(object sender, RoutedEventArgs e)
        {
            if (_walls.Count == 0)
            {
                MessageBox.Show("يجب إضافة حائط أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var takeoff = new QuantityTakeoff
                {
                    ProjectName = txtProjectName.Text,
                    BuildingName = txtBuildingName.Text,
                    Floor = txtFloor.Text,
                    DrawingNumber = txtDrawingNumber.Text,
                    RevisionNumber = txtRevisionNumber.Text,
                    TakeoffBy = txtTakeoffBy.Text,
                    Status = "Draft"
                };

                _quantityTakeoffService.CreateTakeoff(takeoff);

                foreach (var wall in _walls)
                {
                    wall.QuantityTakeoffId = takeoff.Id;
                    _quantityTakeoffService.AddWall(wall);

                    foreach (var deduction in wall.Deductions)
                    {
                        deduction.WallId = wall.Id;
                        _quantityTakeoffService.AddDeduction(deduction);
                    }
                }

                MessageBox.Show("تم حفظ الحصر بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحفظ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CheckAutoCADStatus()
        {
            bool isInstalled = _importService.IsAutoCADInstalled();
            if (isInstalled)
            {
                txtAutoCADStatus.Text = "AutoCAD: متصل ✓";
                txtAutoCADStatus.Foreground = System.Windows.Media.Brushes.Green;
            }
            else
            {
                txtAutoCADStatus.Text = "AutoCAD: غير مثبت ✗";
                txtAutoCADStatus.Foreground = System.Windows.Media.Brushes.Red;
                MessageBox.Show("AutoCAD غير مثبت على الجهاز. يجب تثبيت AutoCAD لاستخدام هذه الميزة.", 
                               "تنبيه", 
                               MessageBoxButton.OK, 
                               MessageBoxImage.Warning);
            }
        }

        private void btnBrowse_Click(object sender, RoutedEventArgs e)
        {
            bool useDXF = rbDXF.IsChecked == true;
            
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = useDXF 
                    ? "DXF Files (*.dxf)|*.dxf|All Files (*.*)|*.*" 
                    : "AutoCAD Files (*.dwg)|*.dwg|All Files (*.*)|*.*",
                Title = useDXF ? "اختر ملف DXF" : "اختر ملف DWG"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                txtFilePath.Text = openFileDialog.FileName;
            }
        }

        private async void btnImport_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtFilePath.Text) || txtFilePath.Text == "لم يتم اختيار ملف")
            {
                MessageBox.Show("يرجى اختيار ملف DWG أو DXF أولاً.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!File.Exists(txtFilePath.Text))
            {
                MessageBox.Show("الملف المحدد غير موجود.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            bool useDXF = rbDXF.IsChecked == true;

            if (!useDXF && !_importService.IsAutoCADInstalled())
            {
                MessageBox.Show("AutoCAD غير مثبت على الجهاز. يرجى اختيار DXF أو تثبيت AutoCAD.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                // Show progress
                if (borderProgress != null)
                    borderProgress.Visibility = Visibility.Visible;
                if (borderResults != null)
                    borderResults.Visibility = Visibility.Collapsed;
                if (tabCalculations != null)
                    tabCalculations.Visibility = Visibility.Collapsed;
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
                        MessageBox.Show("فشل استيراد البيانات من DXF.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                        MessageBox.Show($"خطأ في استيراد DWG: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    if (txtStatus != null)
                        txtStatus.Text = "جاري الاستيراد من AutoCAD... 50%";

                    if (_importedQuantities == null)
                    {
                        MessageBox.Show("فشل استيراد البيانات من AutoCAD.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                        Location = "من DWG",
                        WallType = "طوبة",
                        Length = totalWallLength,
                        Height = netFloorHeight,
                        Thickness = wallThickness,
                        Source = "AutoCAD DWG"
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

                // Import geometry data
                try
                {
                    _importedGeometry = _importService.ImportGeometryFromDWG(txtFilePath.Text);
                }
                catch (Exception ex)
                {
                    _importedGeometry = null;
                }

                if (txtStatus != null)
                    txtStatus.Text = useDXF ? "جاري الاستيراد من DXF... 100%" : "جاري الاستيراد من AutoCAD... 100%";

                // Auto-fill input fields with imported geometry
                if (_importedGeometry != null)
                {
                    // Fill brick calculation inputs
                    if (_importedGeometry.WallArea > 0 && txtBrickWallArea != null)
                    {
                        txtBrickWallArea.Text = _importedGeometry.WallArea.ToString("F2");
                    }
                    if (_importedGeometry.WallHeight > 0 && txtBrickFloorHeight != null)
                    {
                        txtBrickFloorHeight.Text = _importedGeometry.WallHeight.ToString("F2");
                    }

                    // Fill ceramic calculation inputs
                    if (_importedGeometry.FloorArea > 0 && txtCeramicFloorArea != null)
                    {
                        txtCeramicFloorArea.Text = _importedGeometry.FloorArea.ToString("F2");
                    }

                    // Fill plaster calculation inputs
                    if (_importedGeometry.WallArea > 0 && txtPlasterWallArea != null)
                    {
                        txtPlasterWallArea.Text = _importedGeometry.WallArea.ToString("F2");
                    }
                    if (_importedGeometry.CeilingArea > 0 && txtPlasterCeilingArea != null)
                    {
                        txtPlasterCeilingArea.Text = _importedGeometry.CeilingArea.ToString("F2");
                    }

                    // Fill marble calculation inputs
                    if (_importedGeometry.WallArea > 0 && txtMarbleWallArea != null)
                    {
                        txtMarbleWallArea.Text = _importedGeometry.WallArea.ToString("F2");
                    }
                    if (_importedGeometry.FloorArea > 0 && txtMarbleFloorArea != null)
                    {
                        txtMarbleFloorArea.Text = _importedGeometry.FloorArea.ToString("F2");
                    }

                    // Fill paint calculation inputs
                    if (_importedGeometry.WallArea > 0 && txtPaintWallArea != null)
                    {
                        txtPaintWallArea.Text = _importedGeometry.WallArea.ToString("F2");
                    }
                    if (_importedGeometry.CeilingArea > 0 && txtPaintCeilingArea != null)
                    {
                        txtPaintCeilingArea.Text = _importedGeometry.CeilingArea.ToString("F2");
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
                        if (dgBrickOpenings != null)
                        {
                            dgBrickOpenings.ItemsSource = null;
                            dgBrickOpenings.ItemsSource = _brickOpenings;
                        }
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
                MessageBox.Show($"حدث خطأ أثناء الاستيراد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                if (borderProgress != null)
                    borderProgress.Visibility = Visibility.Collapsed;
                if (btnImport != null)
                    btnImport.IsEnabled = true;
                if (txtStatus != null)
                    txtStatus.Text = "فشل الاستيراد";
            }
        }

        private void btnCalculateBrick_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Get inputs
                var inputs = new Dictionary<string, double>
                {
                    ["WallArea"] = double.Parse(txtBrickWallArea.Text),
                    ["FloorHeight"] = double.Parse(txtBrickFloorHeight.Text),
                    ["BrickWidth"] = double.Parse(txtBrickWidth.Text),
                    ["BrickHeight"] = double.Parse(txtBrickHeight.Text),
                    ["MortarThickness"] = double.Parse(txtBrickMortarThickness.Text)
                };

                // Get openings deductions
                var deductions = _calculationService.GetOpeningDeductions(_brickOpenings);

                // Calculate
                var results = _calculationService.Calculate("Brick", inputs, deductions);

                // Display results
                txtBrickNetArea.Text = $"{results["NetArea"]:F2} م²";
                txtBrickCount.Text = $"{results["BrickCount"]:F0}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnCalculateCeramic_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var inputs = new Dictionary<string, double>
                {
                    ["FloorArea"] = double.Parse(txtCeramicFloorArea.Text),
                    ["CeramicWeight"] = double.Parse(txtCeramicWeight.Text),
                    ["CeramicSize"] = double.Parse(txtCeramicSize.Text),
                    ["WastagePercentage"] = double.Parse(txtCeramicWastage.Text) / 100
                };

                var results = _calculationService.Calculate("Ceramic", inputs, new Dictionary<string, double>());

                txtCeramicPieces.Text = $"{results["TotalPieces"]:F0}";
                txtCeramicTotalWeight.Text = $"{results["TotalWeight"]:F2}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnCalculatePlaster_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var inputs = new Dictionary<string, double>
                {
                    ["WallArea"] = double.Parse(txtPlasterWallArea.Text),
                    ["CeilingArea"] = double.Parse(txtPlasterCeilingArea.Text),
                    ["PlasterThickness"] = double.Parse(txtPlasterThickness.Text),
                    ["WastagePercentage"] = double.Parse(txtPlasterWastage.Text) / 100
                };

                var results = _calculationService.Calculate("Plaster", inputs, new Dictionary<string, double>());

                txtPlasterTotalVolume.Text = $"{results["TotalVolume"]:F3} م³";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnCalculateMarble_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var inputs = new Dictionary<string, double>
                {
                    ["WallArea"] = double.Parse(txtMarbleWallArea.Text),
                    ["FloorArea"] = double.Parse(txtMarbleFloorArea.Text),
                    ["MarbleThickness"] = double.Parse(txtMarbleThickness.Text),
                    ["MarbleDensity"] = double.Parse(txtMarbleDensity.Text),
                    ["WastagePercentage"] = 0.08 // Fixed for marble
                };

                var results = _calculationService.Calculate("Marble", inputs, new Dictionary<string, double>());

                txtMarbleTotalVolume.Text = $"{results["TotalVolume"]:F3} م³";
                txtMarbleTotalWeight.Text = $"{results["TotalWeight"]:F2}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnCalculatePaint_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var inputs = new Dictionary<string, double>
                {
                    ["WallArea"] = double.Parse(txtPaintWallArea.Text),
                    ["CeilingArea"] = double.Parse(txtPaintCeilingArea.Text),
                    ["PaintCoverage"] = double.Parse(txtPaintCoverage.Text),
                    ["Coats"] = double.Parse(txtPaintCoats.Text),
                    ["WastagePercentage"] = 0.05 // Fixed for paint
                };

                var results = _calculationService.Calculate("Paint", inputs, new Dictionary<string, double>());

                txtPaintLiters.Text = $"{results["PaintLiters"]:F2} لتر";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnExportToInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_importedQuantities == null || _importedQuantities.Count == 0)
            {
                MessageBox.Show("لا توجد كميات مستوردة للتصدير.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            MessageBox.Show("سيتم ربط الكميات المستوردة بفاتورة شراء جديدة.\nهذه الميزة قيد التطوير.", 
                           "تنبيه", 
                           MessageBoxButton.OK, 
                           MessageBoxImage.Information);
            // TODO: Implement export to Purchase Invoice
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var currentWindow = Window.GetWindow(this);
            if (currentWindow != null)
            {
                currentWindow.Hide();
                HomePage homePage = new HomePage();
                homePage.Show();
                currentWindow.Close();
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }
    }
}
