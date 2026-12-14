using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Quantity;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Quantity;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew
{
    public partial class AutoCADImportPage : Page
    {
        private AutoCADImportService _importService;
        private DXFImportService _dxfImportService;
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
            
            var context = new AppDbContext();
            _quantityTakeoffService = new QuantityTakeoffService(context);
            _brickCalculationEngine = new BrickCalculationEngine();
            _deductionEngine = new DeductionEngine();
            
            CheckAutoCADStatus();
            LoadBrickMaterials();
            
            // Initialize openings DataGrid
            InitializeBrickOpenings();

            // حاسبات الكميات والمقايسة (تعمل بدون استيراد)
            dgBasket.ItemsSource = _basket;
            UpdateBasketTotal();
            UpdateBrickOpeningsSum();
            LoadBasketClientsAndSuppliers();
            LoadQuantitySettings();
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

        /// <summary>
        /// امتداد الملف هو المرجع دائماً: DXF يُستورد عبر netDxf حتى لو كان
        /// اختيار DWG محدداً في الواجهة، والعكس صحيح. تُزامَن أزرار الاختيار
        /// مع الامتداد حتى تعكس الواجهة ما سيحدث فعلاً.
        /// </summary>
        private bool? SyncImportTypeFromExtension(string filePath)
        {
            string extension = Path.GetExtension(filePath);
            if (string.Equals(extension, ".dxf", StringComparison.OrdinalIgnoreCase))
            {
                rbDXF.IsChecked = true;
                return true;
            }
            if (string.Equals(extension, ".dwg", StringComparison.OrdinalIgnoreCase))
            {
                rbDWG.IsChecked = true;
                return false;
            }
            return null;
        }

        private void btnBrowse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "AutoCAD Files (*.dwg;*.dxf)|*.dwg;*.dxf|DXF Files (*.dxf)|*.dxf|DWG Files (*.dwg)|*.dwg|All Files (*.*)|*.*",
                Title = "اختر ملف DWG أو DXF"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                txtFilePath.Text = openFileDialog.FileName;
                SyncImportTypeFromExtension(openFileDialog.FileName);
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

            // لا نعتمد على زر الاختيار: ملف .dxf يذهب دائماً لمسار netDxf
            // وملف .dwg لمسار AutoCAD COM، مع مزامنة الواجهة مع الامتداد.
            bool? detectedUseDXF = SyncImportTypeFromExtension(txtFilePath.Text);
            if (detectedUseDXF == null)
            {
                MessageBox.Show("صيغة الملف غير مدعومة. اختر ملف DWG أو DXF.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            bool useDXF = detectedUseDXF.Value;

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
                MessageBox.Show($"حدث خطأ أثناء الاستيراد: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

        // ============================================================
        // حاسبات الكميات (QuantityCalculatorService) + المقايسة
        // ============================================================

        /// <summary>بند مقايسة قابل للتحرير في الجدول (كمية/سعر) مع تحديث فوري للإجمالي.</summary>
        public class BasketLine : System.ComponentModel.INotifyPropertyChanged
        {
            private string _description = "";
            private string _unit = "";
            private string _source = "";
            private string _explanation = "";
            private double _quantity;
            private double _unitPrice;

            public string Description
            {
                get => _description;
                set { _description = value ?? ""; OnPropertyChanged(nameof(Description)); }
            }
            public string Unit
            {
                get => _unit;
                set { _unit = value ?? ""; OnPropertyChanged(nameof(Unit)); }
            }
            /// <summary>مصدر البند (حاسبة/تعرف على الرسم) — يظهر في التصدير.</summary>
            public string Source
            {
                get => _source;
                set { _source = value ?? ""; OnPropertyChanged(nameof(Source)); }
            }
            /// <summary>شرح حساب نتيجة المصدر وقت الإضافة — يظهر في التصدير.</summary>
            public string Explanation
            {
                get => _explanation;
                set { _explanation = value ?? ""; OnPropertyChanged(nameof(Explanation)); }
            }
            public double Quantity
            {
                get => _quantity;
                set { _quantity = value; OnPropertyChanged(nameof(Quantity)); OnPropertyChanged(nameof(Total)); }
            }
            public double UnitPrice
            {
                get => _unitPrice;
                set { _unitPrice = value; OnPropertyChanged(nameof(UnitPrice)); OnPropertyChanged(nameof(Total)); }
            }
            public double Total => Math.Round(Quantity * UnitPrice, 2);

            public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
            private void OnPropertyChanged(string name) =>
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
        }

        private readonly System.Collections.ObjectModel.ObservableCollection<BasketLine> _basket =
            new System.Collections.ObjectModel.ObservableCollection<BasketLine>();

        // ---- أدوات إدخال/عرض مشتركة ----

        private static double Req(TextBox box, string label, double min = double.NegativeInfinity, bool exclusiveMin = false)
        {
            double value;
            try { value = ParseInput(box.Text); }
            catch (FormatException)
            {
                throw new FormatException($"خانة «{label}» تحتاج رقماً صحيحاً (القيمة الحالية: «{box.Text}»).");
            }
            if (exclusiveMin ? value <= min : value < min)
                throw new FormatException($"خانة «{label}» يجب أن تكون {(exclusiveMin ? "أكبر من" : "على الأقل")} {min}.");
            return value;
        }

        private static int ReqInt(TextBox box, string label, int min)
        {
            double value = Req(box, label, min);
            return (int)Math.Round(value);
        }

        private void ShowCalcResult(QuantityCalculatorService.CalcResult result, ListBox breakdown, DataGrid lines)
        {
            breakdown.ItemsSource = result.Breakdown;
            lines.ItemsSource = result.Lines;
            SaveQuantitySettings();
        }

        private bool TryCalc(Func<QuantityCalculatorService.CalcResult?> calc, out QuantityCalculatorService.CalcResult? result)
        {
            result = null;
            try
            {
                result = calc();
                return result != null;
            }
            catch (FormatException ex)
            {
                MessageBox.Show(ex.Message, "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void AddResultToBasket(QuantityCalculatorService.CalcResult result, string sourceName)
        {
            foreach (var line in result.Lines)
            {
                var item = new BasketLine
                {
                    Description = line.Description,
                    Unit = line.Unit,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    Source = sourceName,
                    Explanation = string.Join("؛ ", result.Breakdown)
                };
                item.PropertyChanged += BasketLine_PropertyChanged;
                _basket.Add(item);
            }
            UpdateBasketTotal();
            if (txtStatus != null)
                txtStatus.Text = $"تمت إضافة {result.Lines.Count} بنود ({sourceName}) إلى المقايسة — الإجمالي الحالي {_basket.Sum(b => b.Total):N2} ج. افتح تبويب «🧾 المقايسة» للمراجعة.";
        }

        private void BasketLine_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(BasketLine.Total))
                UpdateBasketTotal();
        }

        private void UpdateBasketTotal()
        {
            if (txtBasketTotal != null)
                txtBasketTotal.Text = $"الإجمالي العام: {_basket.Sum(b => b.Total):N2} ج  ({_basket.Count} بند)";
        }

        private void tabCalculations_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // اسم مشروع المقايسة يتبع اسم المشروع بالأعلى ما لم يُكتب يدوياً
            if (txtBasketProject != null && string.IsNullOrWhiteSpace(txtBasketProject.Text)
                && !string.IsNullOrWhiteSpace(txtProjectName?.Text))
                txtBasketProject.Text = txtProjectName.Text;
        }

        // ---- فتحات الطوب ----

        private double BrickOpeningsArea()
        {
            dgBrickOpenings?.CommitEdit(DataGridEditingUnit.Row, true);
            return _brickOpenings.Sum(o => Math.Max(0, o.Width) * Math.Max(0, o.Height) * Math.Max(0, o.Count));
        }

        private void UpdateBrickOpeningsSum()
        {
            if (txtBrickOpeningsSum != null)
                txtBrickOpeningsSum.Text = $"مجموع مساحة الفتحات: {BrickOpeningsArea():F2} م²";
        }

        private void RefreshBrickOpeningsGrid()
        {
            dgBrickOpenings.ItemsSource = null;
            dgBrickOpenings.ItemsSource = _brickOpenings;
            UpdateBrickOpeningsSum();
        }

        private void btnAddBrickOpening_Click(object sender, RoutedEventArgs e)
        {
            _brickOpenings.Add(new OpeningItem { Type = "باب", Width = 1.0, Height = 2.1, Count = 1 });
            RefreshBrickOpeningsGrid();
        }

        private void btnDeleteBrickOpening_Click(object sender, RoutedEventArgs e)
        {
            if (dgBrickOpenings.SelectedItem is OpeningItem selected)
            {
                _brickOpenings.Remove(selected);
                RefreshBrickOpeningsGrid();
            }
            else
            {
                MessageBox.Show("اختر صف فتحة من الجدول أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void dgBrickOpenings_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(UpdateBrickOpeningsSum),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        private void CopyOpeningsTo(TextBox target)
        {
            double area = BrickOpeningsArea();
            target.Text = area.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            UpdateBrickOpeningsSum();
            if (txtStatus != null)
                txtStatus.Text = $"تم نسخ مجموع الفتحات ({area:F2} م²) من جدول فتحات الطوب.";
        }

        private void btnCopyOpeningsPlaster_Click(object sender, RoutedEventArgs e) => CopyOpeningsTo(txtCalcPlasterOpenings);
        private void btnCopyOpeningsCeramic_Click(object sender, RoutedEventArgs e) => CopyOpeningsTo(txtCalcCeramicOpenings);
        private void btnCopyOpeningsPaint_Click(object sender, RoutedEventArgs e) => CopyOpeningsTo(txtCalcPaintOpenings);

        // ---- الحاسبات الخمس ----

        private QuantityCalculatorService.CalcResult CalcBrick()
        {
            int wythes = (cmbBrickWallType.SelectedIndex >= 0 ? cmbBrickWallType.SelectedIndex : 1) + 1;
            var result = QuantityCalculatorService.Brick(
                wallLength: Req(txtCalcBrickWallLength, "طول الحائط", 0, true),
                wallHeight: Req(txtCalcBrickWallHeight, "ارتفاع الحائط", 0, true),
                wallCount: ReqInt(txtCalcBrickWallCount, "عدد الحوائط", 1),
                openingsArea: BrickOpeningsArea(),
                wythes: wythes,
                brickLengthCm: Req(txtCalcBrickLenCm, "طول الطوبة", 0, true),
                brickWidthCm: Req(txtCalcBrickWidthCm, "عرض الطوبة", 0, true),
                brickHeightCm: Req(txtCalcBrickHeightCm, "ارتفاع الطوبة", 0, true),
                jointCm: Req(txtCalcBrickJointCm, "سمك الفاصل", 0),
                wastePercent: Req(txtCalcBrickWaste, "نسبة الهالك", 0),
                sandRatio: Req(txtCalcBrickSandRatio, "نسبة الخلط", 0, true),
                dryFactor: Req(txtCalcBrickDryFactor, "معامل المونة الجافة", 0, true),
                brickPrice: Req(txtPriceBrick, "سعر الطوبة", 0),
                cementBagPrice: Req(txtPriceBrickCement, "سعر شيكارة الأسمنت", 0),
                sandPrice: Req(txtPriceBrickSand, "سعر متر الرمل", 0));
            UpdateBrickOpeningsSum();
            ShowCalcResult(result, lstBrickBreakdown, dgBrickLines);
            return result;
        }

        private void btnCalcBrick_Click(object sender, RoutedEventArgs e) => TryCalc(CalcBrick, out _);
        private void btnAddBrickToBasket_Click(object sender, RoutedEventArgs e)
        {
            if (TryCalc(CalcBrick, out var r) && r != null) AddResultToBasket(r, "مباني طوب");
        }

        private QuantityCalculatorService.CalcResult CalcPlaster()
        {
            var result = QuantityCalculatorService.Plaster(
                grossArea: Req(txtCalcPlasterGrossArea, "المساحة الإجمالية", 0, true),
                openingsArea: Req(txtCalcPlasterOpenings, "خصم الفتحات", 0),
                thicknessCm: Req(txtCalcPlasterThicknessCm, "سمك المحارة", 0, true),
                sandRatio: Req(txtCalcPlasterSandRatio, "نسبة الخلط", 0, true),
                dryFactor: Req(txtCalcPlasterDryFactor, "معامل المونة الجافة", 0, true),
                wastePercent: Req(txtCalcPlasterWaste, "نسبة الهالك", 0),
                cementBagPrice: Req(txtPricePlasterCement, "سعر شيكارة الأسمنت", 0),
                sandPrice: Req(txtPricePlasterSand, "سعر متر الرمل", 0));
            ShowCalcResult(result, lstPlasterBreakdown, dgPlasterLines);
            return result;
        }

        private void btnCalcPlaster_Click(object sender, RoutedEventArgs e) => TryCalc(CalcPlaster, out _);
        private void btnAddPlasterToBasket_Click(object sender, RoutedEventArgs e)
        {
            if (TryCalc(CalcPlaster, out var r) && r != null) AddResultToBasket(r, "محارة");
        }

        private QuantityCalculatorService.CalcResult CalcCeramic()
        {
            var result = QuantityCalculatorService.Ceramic(
                grossArea: Req(txtCalcCeramicGrossArea, "المساحة الإجمالية", 0, true),
                openingsArea: Req(txtCalcCeramicOpenings, "الخصومات", 0),
                tileLengthCm: Req(txtCalcCeramicTileLengthCm, "طول البلاطة", 0, true),
                tileWidthCm: Req(txtCalcCeramicTileWidthCm, "عرض البلاطة", 0, true),
                jointMm: Req(txtCalcCeramicJointMm, "عرض الفاصل", 0),
                wastePercent: Req(txtCalcCeramicWaste, "هالك القص", 0),
                tilesPerCarton: ReqInt(txtCalcCeramicTilesPerCarton, "عدد البلاطات بالكرتونة", 1),
                adhesiveKgPerM2: Req(txtCalcCeramicAdhesiveKgPerM2, "اللاصق كجم/م²", 0),
                adhesiveBagKg: Req(txtCalcCeramicAdhesiveBagKg, "وزن شيكارة اللاصق", 0, true),
                groutKgPerM2: Req(txtCalcCeramicGroutKgPerM2, "الجروت كجم/م²", 0),
                cartonPrice: Req(txtPriceCeramicCarton, "سعر الكرتونة", 0),
                adhesiveBagPrice: Req(txtPriceCeramicAdhesive, "سعر شيكارة اللاصق", 0),
                groutKgPrice: Req(txtPriceCeramicGrout, "سعر الجروت", 0));
            ShowCalcResult(result, lstCeramicBreakdown, dgCeramicLines);
            return result;
        }

        private void btnCalcCeramic_Click(object sender, RoutedEventArgs e) => TryCalc(CalcCeramic, out _);
        private void btnAddCeramicToBasket_Click(object sender, RoutedEventArgs e)
        {
            if (TryCalc(CalcCeramic, out var r) && r != null) AddResultToBasket(r, "سيراميك");
        }

        private QuantityCalculatorService.CalcResult CalcPaint()
        {
            var result = QuantityCalculatorService.Paint(
                grossArea: Req(txtCalcPaintGrossArea, "المساحة الإجمالية", 0, true),
                openingsArea: Req(txtCalcPaintOpenings, "خصم الفتحات", 0),
                puttyKgPerM2: Req(txtCalcPaintPuttyKgPerM2, "المعجون كجم/م²", 0),
                puttyBagKg: Req(txtCalcPaintPuttyBagKg, "وزن شيكارة المعجون", 0, true),
                primerCoats: ReqInt(txtCalcPaintPrimerCoats, "عدد وشوش البرايمر", 0),
                primerCoverageM2PerLiter: Req(txtCalcPaintPrimerCoverage, "فرد البرايمر", 0, true),
                paintCoats: ReqInt(txtCalcPaintCoats, "عدد وشوش الدهان", 0),
                paintCoverageM2PerLiter: Req(txtCalcPaintCoverage, "فرد الدهان", 0, true),
                wastePercent: Req(txtCalcPaintWaste, "نسبة الهالك", 0),
                bucketLiters: Req(txtCalcPaintBucketLiters, "سعة الجردل", 0, true),
                puttyBagPrice: Req(txtPricePaintPutty, "سعر شيكارة المعجون", 0),
                primerLiterPrice: Req(txtPricePaintPrimer, "سعر البرايمر", 0),
                paintLiterPrice: Req(txtPricePaintPaint, "سعر الدهان", 0));
            ShowCalcResult(result, lstPaintBreakdown, dgPaintLines);
            return result;
        }

        private void btnCalcPaint_Click(object sender, RoutedEventArgs e) => TryCalc(CalcPaint, out _);
        private void btnAddPaintToBasket_Click(object sender, RoutedEventArgs e)
        {
            if (TryCalc(CalcPaint, out var r) && r != null) AddResultToBasket(r, "دهانات");
        }

        private QuantityCalculatorService.CalcResult CalcConcrete()
        {
            double sandParts = Req(txtCalcConcreteSandParts, "أجزاء الرمل", 0);
            double aggregateParts = Req(txtCalcConcreteAggregateParts, "أجزاء الزلط", 0);
            if (sandParts + aggregateParts <= 0)
                throw new FormatException("أجزاء الرمل والزلط في الخلط لا يمكن أن تكون صفراً معاً.");
            var result = QuantityCalculatorService.Concrete(
                volumeM3: Req(txtCalcConcreteVolume, "حجم الخرسانة", 0, true),
                cementKgPerM3: Req(txtCalcConcreteCementKgPerM3, "محتوى الأسمنت", 0, true),
                sandParts: sandParts,
                aggregateParts: aggregateParts,
                dryFactor: Req(txtCalcConcreteDryFactor, "معامل الحجم الجاف", 0, true),
                steelKgPerM3: Req(txtCalcConcreteSteelKgPerM3, "الحديد التقديري", 0),
                wastePercent: Req(txtCalcConcreteWaste, "نسبة الهالك", 0),
                cementBagPrice: Req(txtPriceConcreteCement, "سعر شيكارة الأسمنت", 0),
                sandPrice: Req(txtPriceConcreteSand, "سعر متر الرمل", 0),
                aggregatePrice: Req(txtPriceConcreteAggregate, "سعر متر الزلط", 0),
                steelKgPrice: Req(txtPriceConcreteSteel, "سعر الحديد", 0));
            ShowCalcResult(result, lstConcreteBreakdown, dgConcreteLines);
            return result;
        }

        private void btnCalcConcrete_Click(object sender, RoutedEventArgs e) => TryCalc(CalcConcrete, out _);
        private void btnAddConcreteToBasket_Click(object sender, RoutedEventArgs e)
        {
            if (TryCalc(CalcConcrete, out var r) && r != null) AddResultToBasket(r, "خرسانة");
        }

        // ---- المقايسة: عملاء/موردون ----

        private void LoadBasketClientsAndSuppliers()
        {
            try
            {
                using var context = new AppDbContext();
                cmbBasketClient.ItemsSource = context.Clients.AsNoTracking()
                    .OrderBy(c => c.OwnerName).ToList();
                cmbBasketSupplier.ItemsSource = context.SuppliersOrContractors.AsNoTracking()
                    .OrderBy(s => s.Name).ToList();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"تعذر تحميل العملاء/الموردين للمقايسة: {ex.Message}");
            }
        }


        // اختيار العميل/المورد: من القائمة، أو بمطابقة النص المكتوب يدوياً
        private Client? SelectedBasketClient()
        {
            if (cmbBasketClient.SelectedItem is Client selected) return selected;
            string text = (cmbBasketClient.Text ?? "").Trim();
            if (text.Length == 0) return null;
            return (cmbBasketClient.ItemsSource as IEnumerable<Client>)?.FirstOrDefault(c =>
                string.Equals(c.OwnerName, text, StringComparison.OrdinalIgnoreCase)
                || string.Equals($"{c.OwnerName} ({c.ClientCode})", text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.ClientCode, text, StringComparison.OrdinalIgnoreCase));
        }

        private SupplierOrContractor? SelectedBasketSupplier()
        {
            if (cmbBasketSupplier.SelectedItem is SupplierOrContractor selected) return selected;
            string text = (cmbBasketSupplier.Text ?? "").Trim();
            if (text.Length == 0) return null;
            return (cmbBasketSupplier.ItemsSource as IEnumerable<SupplierOrContractor>)?.FirstOrDefault(x =>
                string.Equals(x.Name, text, StringComparison.OrdinalIgnoreCase));
        }

        private void btnDeleteBasketRow_Click(object sender, RoutedEventArgs e)
        {
            if (dgBasket.SelectedItem is BasketLine selected)
            {
                selected.PropertyChanged -= BasketLine_PropertyChanged;
                _basket.Remove(selected);
                UpdateBasketTotal();
            }
            else
            {
                MessageBox.Show("اختر بنداً من جدول المقايسة أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void btnClearBasket_Click(object sender, RoutedEventArgs e)
        {
            if (_basket.Count == 0) return;
            if (MessageBox.Show("مسح كل بنود المقايسة؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            foreach (var item in _basket) item.PropertyChanged -= BasketLine_PropertyChanged;
            _basket.Clear();
            UpdateBasketTotal();
        }

        private string BasketProjectName() =>
            !string.IsNullOrWhiteSpace(txtBasketProject.Text) ? txtBasketProject.Text.Trim()
            : (txtProjectName?.Text ?? "").Trim();

        private async void btnExportBasketExcel_Click(object sender, RoutedEventArgs e)
        {
            dgBasket.CommitEdit(DataGridEditingUnit.Row, true);
            if (_basket.Count == 0)
            {
                MessageBox.Show("المقايسة فارغة — احسب بنداً واضغط «➕ أضف للمقايسة» أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var client = SelectedBasketClient();
            var supplier = SelectedBasketSupplier();
            // رفض السالب والاسم الحر (نص مكتوب لا يطابق عميلًا/موردًا مسجلًا)
            // برسالة عربية قبل أي تصدير — نفس منطق إنشاء الفاتورة.
            string? error = AutoCadBasketReportBuilder.Validate(
                _basket.ToList(), cmbBasketClient.Text, client != null,
                cmbBasketSupplier.Text, supplier != null);
            if (error != null)
            {
                MessageBox.Show(error, "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var document = AutoCadBasketReportBuilder.Build(
                    _basket.ToList(),
                    client?.OwnerName, client?.ClientCode, supplier?.Name,
                    BasketProjectName(), DateTime.Now,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    App.CurrentUsername);
                // Excel/HTML/PDF وCSV إضافي من مستند واحد بنفس المحتوى
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // إنشاء فاتورة مشتريات من المقايسة — يطابق مسار الحفظ في PurchaseInvoicesPage:
        // فاتورة + بنودها + معاملة CostOfPurchase مرتبطة تُحمَّل على العميل،
        // كلها في معاملة قاعدة بيانات واحدة.
        private void btnCreatePurchaseInvoice_Click(object sender, RoutedEventArgs e)
        {
            dgBasket.CommitEdit(DataGridEditingUnit.Row, true);

            var client = SelectedBasketClient();
            if (client == null)
            {
                MessageBox.Show("اختر العميل أولاً من قائمة العملاء.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var supplier = SelectedBasketSupplier();
            if (supplier == null)
            {
                MessageBox.Show("اختر المورد أولاً من قائمة الموردين.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_basket.Count == 0)
            {
                MessageBox.Show("المقايسة فارغة — أضف بنوداً أولاً.", "بنود ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_basket.Any(b => b.Quantity < 0 || b.UnitPrice < 0))
            {
                MessageBox.Show("لا يمكن أن تكون الكمية أو سعر الوحدة بالسالب.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            decimal total = (decimal)Math.Round(_basket.Sum(b => b.Total), 2);
            if (total <= 0)
            {
                MessageBox.Show("إجمالي المقايسة يجب أن يكون أكبر من صفر.", "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string projectName = BasketProjectName();
            string summary =
                $"سيتم إنشاء فاتورة مشتريات جديدة:\n\n" +
                $"العميل: {client.OwnerName} ({client.ClientCode})\n" +
                $"المورد: {supplier.Name}\n" +
                $"المشروع: {(string.IsNullOrWhiteSpace(projectName) ? "—" : projectName)}\n" +
                $"عدد البنود: {_basket.Count}\n" +
                $"الإجمالي: {total:N2} ج\n\n" +
                $"⚠ تنبيه: هذا ينشئ فاتورة مشتريات ومعاملة «تكلفة مشتريات» مرتبطة بها تُحمَّل على حساب العميل (غير مسددة)، وستظهر في حساباته فوراً.\n\n" +
                $"هل تريد المتابعة؟";
            if (MessageBox.Show(summary, "تأكيد إنشاء فاتورة مشتريات",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            try
            {
                using var context = new AppDbContext();
                using var transaction = context.Database.BeginTransaction();
                try
                {
                    // أكبر لاحقة رقمية بين أرقام PI- (نفس GenerateInvoiceNumber)
                    int num = 0;
                    foreach (var number in context.PurchaseInvoices
                                 .Where(p => p.InvoiceNumber.StartsWith("PI-"))
                                 .Select(p => p.InvoiceNumber)
                                 .ToList())
                    {
                        if (int.TryParse(number.Substring(3), out int parsed) && parsed > num)
                            num = parsed;
                    }
                    string invoiceNumber = $"PI-{num + 1}";

                    var invoice = new PurchaseInvoice
                    {
                        InvoiceNumber = invoiceNumber,
                        InvoiceDate = DateTime.Today,
                        SupplierOrContractorId = supplier.ID,
                        ClientId = client.ID,
                        TotalAmount = total,
                        IsPaid = false,
                        Notes = string.IsNullOrWhiteSpace(projectName)
                            ? "مقايسة كميات"
                            : $"مقايسة كميات - {projectName}",
                        CreatedDate = DateTime.Now,
                        LastModifiedDate = DateTime.Now
                    };
                    foreach (var line in _basket)
                    {
                        string description = line.Description.Length > 255
                            ? line.Description.Substring(0, 255)
                            : line.Description;
                        invoice.Items.Add(new PurchaseInvoiceItem
                        {
                            GeneralItem = description,
                            ItemDescription = description,
                            Unit = line.Unit,
                            Quantity = (decimal)Math.Round(line.Quantity, 3),
                            UnitPrice = (decimal)Math.Round(line.UnitPrice, 3)
                        });
                    }
                    context.PurchaseInvoices.Add(invoice);
                    context.SaveChanges();

                    var costTransaction = new Transaction
                    {
                        Type = TransactionType.CostOfPurchase,
                        PaymentCode = invoiceNumber,
                        Item = "تكلفة مشتريات",
                        Amount = total,
                        Date = DateTime.Today,
                        Notes = string.IsNullOrWhiteSpace(projectName)
                            ? $"فاتورة مشتريات رقم {invoiceNumber} - مقايسة كميات"
                            : $"فاتورة مشتريات رقم {invoiceNumber} - مقايسة كميات - {projectName}",
                        FromAccount = supplier.Name,
                        ToAccount = client.OwnerName,
                        Operation = "تحميل تكلفة",
                        ClientId = client.ID,
                        PurchaseInvoiceId = invoice.ID,
                        PaymentStatus = "Unpaid"
                    };
                    context.Transactions.Add(costTransaction);
                    context.SaveChanges();
                    transaction.Commit();

                    foreach (var item in _basket) item.PropertyChanged -= BasketLine_PropertyChanged;
                    _basket.Clear();
                    UpdateBasketTotal();

                    MessageBox.Show(
                        $"تم إنشاء فاتورة المشتريات رقم {invoiceNumber} بنجاح بإجمالي {total:N2} ج، وحُمّلت تكلفتها على العميل {client.OwnerName}.",
                        "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch
                {
                    transaction.Rollback();
                    throw;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إنشاء الفاتورة:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ---- حفظ/تحميل معاملات الحاسبات والأسعار ----

        private static string QuantitySettingsPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TripleA_UserData", "quantity-settings.json");

        private IEnumerable<TextBox> CalculatorTextBoxes()
        {
            var found = new List<TextBox>();
            void Walk(object node)
            {
                if (node is TextBox box && !string.IsNullOrEmpty(box.Name)
                    && (box.Name.StartsWith("txtCalc") || box.Name.StartsWith("txtPrice")))
                    found.Add(box);
                foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(node as DependencyObject ?? new DependencyObject()))
                    Walk(child);
            }
            if (tabCalculations != null) Walk(tabCalculations);
            return found;
        }

        // خانات أسعار الحاسبات ← مفاتيح جدول الأسعار الموحد
        private static readonly Dictionary<string, string> PriceBoxKeys = new Dictionary<string, string>
        {
            ["txtPriceBrick"] = PriceBookService.Keys.BrickUnit,
            ["txtPriceBrickCement"] = PriceBookService.Keys.CementBag,
            ["txtPricePlasterCement"] = PriceBookService.Keys.CementBag,
            ["txtPriceConcreteCement"] = PriceBookService.Keys.CementBag,
            ["txtPriceBrickSand"] = PriceBookService.Keys.SandM3,
            ["txtPricePlasterSand"] = PriceBookService.Keys.SandM3,
            ["txtPriceConcreteSand"] = PriceBookService.Keys.SandM3,
            ["txtPriceConcreteAggregate"] = PriceBookService.Keys.GravelM3,
            ["txtPriceConcreteSteel"] = PriceBookService.Keys.SteelKg,
            ["txtPriceCeramicCarton"] = PriceBookService.Keys.CeramicCarton,
            ["txtPriceCeramicAdhesive"] = PriceBookService.Keys.AdhesiveBag,
            ["txtPriceCeramicGrout"] = PriceBookService.Keys.GroutKg,
            ["txtPricePaintPutty"] = PriceBookService.Keys.PuttyBag,
            ["txtPricePaintPrimer"] = PriceBookService.Keys.PrimerLiter,
            ["txtPricePaintPaint"] = PriceBookService.Keys.PaintLiter,
        };

        /// <summary>تهيئة خانات الأسعار من جدول الأسعار (آخر سعر محفوظ).</summary>
        private void InitPriceBoxesFromBook()
        {
            foreach (var box in CalculatorTextBoxes())
                if (PriceBoxKeys.TryGetValue(box.Name, out var key))
                    box.Text = PriceBook.GetPrice(key).ToString("0.##",
                        System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>كتابة أي سعر تغيّر في الحاسبات عودة لجدول الأسعار كآخر سعر.</summary>
        private void SyncPriceBoxesToBook()
        {
            foreach (var box in CalculatorTextBoxes())
            {
                if (!PriceBoxKeys.TryGetValue(box.Name, out var key)) continue;
                try
                {
                    double v = ParseInput(box.Text);
                    if (v >= 0 && Math.Abs(v - PriceBook.GetPrice(key)) > 0.0001)
                        PriceBook.SetPrice(key, v);
                }
                catch { /* خانة غير صالحة — تجاهل */ }
            }
        }

        private void SaveQuantitySettings()
        {
            SyncPriceBoxesToBook();
            try
            {
                var values = new Dictionary<string, string>();
                foreach (var box in CalculatorTextBoxes())
                    values[box.Name] = box.Text ?? "";
                if (cmbBrickWallType != null)
                    values["__cmbBrickWallType"] = cmbBrickWallType.SelectedIndex.ToString();
                string path = QuantitySettingsPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,
                    System.Text.Json.JsonSerializer.Serialize(values,
                        new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"تعذر حفظ إعدادات الحاسبات: {ex.Message}");
            }
        }

        private void LoadQuantitySettings()
        {
            try
            {
                string path = QuantitySettingsPath;
                if (!File.Exists(path)) { InitPriceBoxesFromBook(); return; }
                var values = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllText(path));
                if (values == null) return;
                foreach (var box in CalculatorTextBoxes())
                {
                    if (values.TryGetValue(box.Name, out var value) && value != null)
                        box.Text = value;
                }
                if (cmbBrickWallType != null
                    && values.TryGetValue("__cmbBrickWallType", out var indexText)
                    && int.TryParse(indexText, out int index)
                    && index >= 0 && index < cmbBrickWallType.Items.Count)
                    cmbBrickWallType.SelectedIndex = index;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"تعذر تحميل إعدادات الحاسبات: {ex.Message}");
            }
            InitPriceBoxesFromBook();
        }

        private void btnSaveQuantitySettings_Click(object sender, RoutedEventArgs e)
        {
            SaveQuantitySettings();
            MessageBox.Show("تم حفظ معاملات الحاسبات والأسعار، وستُحمَّل تلقائياً عند فتح الصفحة.",
                "حفظ الإعدادات", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // قراءة رقم من خانة إدخال بصرف النظر عن لغة النظام (نقطة أو فاصلة عشرية)
        private static double ParseInput(string text)
        {
            text = (text ?? "").Trim().Replace('٫', '.').Replace(',', '.');
            if (double.TryParse(text, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var value))
                return value;
            throw new FormatException($"القيمة «{text}» ليست رقماً صحيحاً.");
        }

        private async void btnExportToInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (_importedQuantities == null || _importedQuantities.Count == 0)
            {
                MessageBox.Show("لا توجد كميات مستوردة للتصدير.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // تصدير الكميات للمراجعة والتسعير عبر نواة التصدير الموحدة.
            // (إنشاء فاتورة شراء مباشرة من الكميات وحدها غير آمن محاسبياً:
            //  الفاتورة تحتاج مورداً وعميلاً وأسعاراً، وإنشاءها ناقصة يلوّث الحسابات)
            try
            {
                var document = AutoCadQuantitiesReportBuilder.Build(
                    _importedQuantities, (txtProjectName?.Text ?? "").Trim(), DateTime.Now,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    App.CurrentUsername);
                // Excel/HTML/PDF وCSV إضافي: تفاصيل X/Y/Z + تجميع
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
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
    /// <summary>
    /// بناء مستند مقايسة/سلة الكميات لنواة التصدير الموحدة: قيم مكتوبة
    /// النوع، إجمالي Excel بصيغة SUM حية (خلية الإجمالي فارغة عمدًا)،
    /// ومصدر وشرح حساب لكل بند كما أُضيف من الحاسبة/التعرف.
    /// ملحوظة نواة: لا توجد صيغة ضرب لكل بند (كمية×سعر) في ReportDocument؛
    /// إجمالي البند قيمة محسوبة، والإجمالي العام وحده صيغة حية.
    /// </summary>
    internal static class AutoCadBasketReportBuilder
    {
        /// <summary>تحقق قبل التصدير؛ null = صالح. يرفض السالب وغير المحدود والاسم الحر.</summary>
        public static string? Validate(
            IReadOnlyList<AutoCADImportPage.BasketLine> lines,
            string? clientText, bool clientMatched,
            string? supplierText, bool supplierMatched)
        {
            if (lines.Count == 0)
                return "المقايسة فارغة — أضف بندًا واحدًا على الأقل قبل التصدير.";
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (!double.IsFinite(line.Quantity) || !double.IsFinite(line.UnitPrice))
                    return $"البند رقم {i + 1} «{line.Description}» كميته أو سعره ليس رقمًا صالحًا — صحّحه قبل التصدير.";
                if (line.Quantity < 0 || line.UnitPrice < 0)
                    return $"البند رقم {i + 1} «{line.Description}» كميته أو سعر وحدته بالسالب — لا يمكن تصدير مقايسة بقيم سالبة.";
            }
            if (!string.IsNullOrWhiteSpace(clientText) && !clientMatched)
                return $"اسم العميل «{clientText.Trim()}» مكتوب يدويًا ولا يطابق عميلًا مسجلًا — اختر العميل من القائمة أو امسح الاسم قبل التصدير.";
            if (!string.IsNullOrWhiteSpace(supplierText) && !supplierMatched)
                return $"اسم المورد «{supplierText.Trim()}» مكتوب يدويًا ولا يطابق موردًا مسجلًا — اختر المورد من القائمة أو امسح الاسم قبل التصدير.";
            return null;
        }

        public static ReportDocument Build(
            IReadOnlyList<AutoCADImportPage.BasketLine> lines,
            string? clientName, string? clientCode, string? supplierName,
            string? projectName, DateTime issuedAt,
            string officeName, string? logoPath = null, string? userName = null)
        {
            decimal grandTotal = lines.Sum(l => (decimal)l.Total);
            var filters = new List<string> { $"عدد البنود: {lines.Count}" };
            if (!string.IsNullOrWhiteSpace(clientName))
                filters.Add("العميل: " + clientName +
                    (string.IsNullOrWhiteSpace(clientCode) ? "" : $" ({clientCode})"));
            if (!string.IsNullOrWhiteSpace(supplierName))
                filters.Add("المورد: " + supplierName);
            if (!string.IsNullOrWhiteSpace(projectName))
                filters.Add("المشروع: " + projectName);

            var table = new TableSection
            {
                Title = "بنود المقايسة",
                SheetName = "المقايسة",
                EmptyText = "لا توجد بنود في المقايسة.",
                Columns = new List<ReportColumn>
                {
                    new("index", "م", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 42),
                    new("unit", "الوحدة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("quantity", "الكمية", ReportValueKind.Quantity, 14),
                    new("unitPrice", "سعر الوحدة", ReportValueKind.Money, 16),
                    new("total", "الإجمالي", ReportValueKind.Money, 18, isSummable: true),
                    new("source", "المصدر", ReportValueKind.Text, 20),
                    new("explanation", "شرح الحساب", ReportValueKind.Text, 42),
                }
            };
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(l.Description),
                    ReportValue.FromText(l.Unit),
                    ReportValue.FromQuantity((decimal)l.Quantity),
                    ReportValue.FromMoney((decimal)l.UnitPrice),
                    ReportValue.FromMoney((decimal)l.Total),
                    ReportValue.FromText(string.IsNullOrWhiteSpace(l.Source) ? "إدخال/تعديل يدوي في المقايسة" : l.Source),
                    ReportValue.FromText(l.Explanation)));
            }
            if (lines.Count > 0)
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty,
                    ReportValue.FromText("الإجمالي العام"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, // SUM حية في Excel، ومجموع البيانات في باقي الصيغ
                    ReportValue.Empty, ReportValue.Empty));

            return new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    ReportType = "مقايسة_كميات",
                    Title = "مقايسة كميات",
                    EntityName = !string.IsNullOrWhiteSpace(projectName) ? projectName : clientName,
                    EntityCode = string.IsNullOrWhiteSpace(projectName) ? clientCode : null,
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                },
                Sections = new List<ReportSection>
                {
                    new SummarySection
                    {
                        Title = "ملخص المقايسة",
                        SheetName = "المقايسة",
                        Metrics = new List<SummaryMetric>
                        {
                            new("عدد البنود", ReportValue.FromNumber(lines.Count)),
                            new("العميل", ReportValue.FromText(clientName)),
                            new("المورد", ReportValue.FromText(supplierName)),
                            new("المشروع", ReportValue.FromText(projectName)),
                            new("الإجمالي العام", ReportValue.FromMoney(grandTotal), SummaryEmphasis.Total),
                        }
                    },
                    table
                }
            };
        }
    }

    /// <summary>
    /// بناء مستند الكميات المستوردة من AutoCAD: تفاصيل كل عنصر بإحداثيات
    /// X/Y/Z كما على الشاشة (بوحدات الرسم المستوردة)، ثم تجميع حسب
    /// الطبقة/البلوك/الوصف بإجمالي عدد بصيغة SUM حية في Excel.
    /// </summary>
    internal static class AutoCadQuantitiesReportBuilder
    {
        public static ReportDocument Build(
            IReadOnlyList<AutoCADImportService.QuantityItem> items,
            string? projectName, DateTime issuedAt,
            string officeName, string? logoPath = null, string? userName = null)
        {
            long totalCount = items.Sum(i => (long)i.Count);
            var detail = new TableSection
            {
                Title = "تفاصيل الكميات المستوردة (الإحداثيات بوحدات الرسم)",
                SheetName = "الكميات المستوردة",
                EmptyText = "لا توجد كميات مستوردة.",
                Columns = new List<ReportColumn>
                {
                    new("index", "م", ReportValueKind.Number, 6, ReportAlignment.Center),
                    new("layer", "الطبقة (Layer)", ReportValueKind.Text, 24),
                    new("block", "البلوك (Block)", ReportValueKind.Text, 24),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("count", "العدد", ReportValueKind.Number, 12, isSummable: true),
                    new("x", "X", ReportValueKind.Number, 16),
                    new("y", "Y", ReportValueKind.Number, 16),
                    new("z", "Z", ReportValueKind.Number, 16),
                    new("handle", "المعرّف (Handle)", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("attributes", "خصائص إضافية", ReportValueKind.Text, 36),
                }
            };
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                detail.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(i + 1),
                    ReportValue.FromText(item.Layer),
                    ReportValue.FromText(item.BlockName),
                    ReportValue.FromText(item.Description),
                    ReportValue.FromNumber(item.Count),
                    ReportValue.FromNumber((decimal)item.X),
                    ReportValue.FromNumber((decimal)item.Y),
                    ReportValue.FromNumber((decimal)item.Z),
                    ReportValue.FromText(item.Handle),
                    ReportValue.FromText(item.Attributes != null && item.Attributes.Count > 0
                        ? string.Join(" | ", item.Attributes.Select(a => $"{a.Key}: {a.Value}"))
                        : null)));
            }
            if (items.Count > 0)
                detail.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("إجمالي العدد"),
                    ReportValue.Empty, // SUM حية في Excel
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));

            var groups = items
                .GroupBy(i => new { Layer = i.Layer ?? "", Block = i.BlockName ?? "", Desc = i.Description ?? "" })
                .OrderBy(g => g.Key.Layer).ThenBy(g => g.Key.Block).ThenBy(g => g.Key.Desc)
                .ToList();
            var grouped = new TableSection
            {
                Title = "تجميع الكميات حسب الطبقة والبلوك والوصف",
                SheetName = "تجميع الكميات",
                EmptyText = "لا توجد كميات مستوردة للتجميع.",
                Columns = new List<ReportColumn>
                {
                    new("layer", "الطبقة (Layer)", ReportValueKind.Text, 24),
                    new("block", "البلوك (Block)", ReportValueKind.Text, 24),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("rows", "عدد الصفوف", ReportValueKind.Number, 14, isSummable: true),
                    new("count", "إجمالي العدد", ReportValueKind.Number, 16, isSummable: true),
                }
            };
            foreach (var g in groups)
                grouped.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(g.Key.Layer),
                    ReportValue.FromText(g.Key.Block),
                    ReportValue.FromText(g.Key.Desc),
                    ReportValue.FromNumber(g.Count()),
                    ReportValue.FromNumber(g.Sum(i => i.Count))));
            if (groups.Count > 0)
                grouped.Rows.Add(ReportRow.Total(
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty)); // SUM حية في Excel

            var filters = new List<string>
            {
                $"عدد الصفوف المستوردة: {items.Count}",
                $"إجمالي العدد: {totalCount}",
                $"عدد مجموعات التجميع: {groups.Count}",
            };
            if (!string.IsNullOrWhiteSpace(projectName))
                filters.Insert(0, "المشروع: " + projectName);

            return new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    ReportType = "كميات_مستوردة",
                    Title = "الكميات المستوردة من AutoCAD",
                    EntityName = projectName,
                    AppliedFilters = filters,
                    IssuedAt = issuedAt,
                    UserName = userName
                },
                Sections = new List<ReportSection>
                {
                    new SummarySection
                    {
                        Title = "ملخص الكميات المستوردة",
                        SheetName = "تجميع الكميات",
                        Metrics = new List<SummaryMetric>
                        {
                            new("عدد الصفوف المستوردة", ReportValue.FromNumber(items.Count)),
                            new("إجمالي العدد", ReportValue.FromNumber(totalCount), SummaryEmphasis.Total),
                            new("عدد مجموعات التجميع", ReportValue.FromNumber(groups.Count)),
                        }
                    },
                    grouped,
                    detail
                }
            };
        }
    }

}
