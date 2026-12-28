// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من AutoCADImportPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Models;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AutoCADImportPage
    {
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
            /// <summary>مفتاح سعر البند في دفتر الأسعار إن جاء منه؛ يصل المقايسة بحفظ BOQ بمصدر سعر معروف.</summary>
            public string? PriceKey { get; set; }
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
                AppDialogs.Show(ex.Message, "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                    PriceKey = line.PriceKey,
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
                AppDialogs.Show("اختر صف فتحة من الجدول أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                || string.Equals(c.DisplayName, text, StringComparison.OrdinalIgnoreCase)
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
                AppDialogs.Show("اختر بنداً من جدول المقايسة أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void btnClearBasket_Click(object sender, RoutedEventArgs e)
        {
            if (_basket.Count == 0) return;
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask("مسح كل بنود المقايسة؟", "تأكيد", yesText: "نعم، احذف"))
                return;
            foreach (var item in _basket) item.PropertyChanged -= BasketLine_PropertyChanged;
            _basket.Clear();
            UpdateBasketTotal();
        }

        private string BasketProjectName() =>
            !string.IsNullOrWhiteSpace(txtBasketProject.Text) ? txtBasketProject.Text.Trim()
            : (txtProjectName?.Text ?? "").Trim();
    }
}
