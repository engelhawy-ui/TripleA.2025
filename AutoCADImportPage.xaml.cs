using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Quantity;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Quantity;
using Microsoft.EntityFrameworkCore;

using SimpleAccountingAppNew.Views.Ui;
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
            // موجة 2 (43): منتقي مشروع/اتفاق/رسم مضبوط لحفظ BOQ.
            LoadBoqSelectors();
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
                AppDialogs.Show("يجب إضافة حائط أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                AppDialogs.Show("يجب إضافة حائط أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                AppDialogs.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnSaveTakeoff_Click(object sender, RoutedEventArgs e)
        {
            if (_walls.Count == 0)
            {
                AppDialogs.Show("يجب إضافة حائط أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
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

                AppDialogs.Show("تم حفظ الحصر بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ في الحفظ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CheckAutoCADStatus()
        {
            bool isInstalled = _importService.IsAutoCADInstalled();
            if (isInstalled)
            {
                txtAutoCADStatus.Text = "AutoCAD: متصل ✓";
                txtAutoCADStatus.Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessTextBrush");
            }
            else
            {
                txtAutoCADStatus.Text = "AutoCAD: غير مثبت ✗";
                txtAutoCADStatus.Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush");
                AppDialogs.Show("AutoCAD غير مثبت على الجهاز. يجب تثبيت AutoCAD لاستخدام هذه الميزة.",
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
    }
}
