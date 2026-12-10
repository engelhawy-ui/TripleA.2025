using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// تبويب «التعرف على الرسم» — واجهة محرك CadRecognitionService:
    /// تحليل DXF → مراجعة الطبقات والعناصر → حساب الكميات بجدول الأسعار
    /// الدائم (آخر سعر) → إضافة للمقايسة أو تصدير Excel.
    /// </summary>
    public partial class AutoCADImportPage
    {
        private CadRecognitionService.RecognitionResult? _recognition;
        private PriceBookService? _priceBook;
        private QuantityCalculatorService.CalcResult? _recCalcResult;
        private string _recFilePath = "";

        /// <summary>جدول الأسعار الموحد الوحيد (price-book.json) للحاسبات والتعرف.</summary>
        private PriceBookService PriceBook => _priceBook ??= new PriceBookService();

        private void RecTab_Loaded(object sender, RoutedEventArgs e)
        {
            // قائمة تصنيفات الطبقات في عمود القائمة المنسدلة
            if (dgRecLayers.Columns.Count > 3 && dgRecLayers.Columns[3] is DataGridComboBoxColumn combo
                && combo.ItemsSource == null)
            {
                combo.ItemsSource = Enum.GetValues(typeof(CadRecognitionService.CadCategory))
                    .Cast<CadRecognitionService.CadCategory>()
                    .Select(CadRecognitionService.CategoryName).ToList();
            }
            RefreshPriceGrid();
        }

        private void RefreshPriceGrid()
        {
            dgRecPrices.ItemsSource = null;
            dgRecPrices.ItemsSource = PriceBook.GetAll().ToList();
        }

        private void btnRecBrowse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "اختر ملف DXF",
                Filter = "AutoCAD Files (*.dwg;*.dxf)|*.dwg;*.dxf|DXF Files (*.dxf)|*.dxf|DWG Files (*.dwg)|*.dwg|All Files (*.*)|*.*"
            };
            if (dialog.ShowDialog() != true) return;
            _recFilePath = dialog.FileName;
            txtRecFile.Text = _recFilePath;
            // نفس منطق الامتداد: DXF فقط للتعرف، وDWG يُوجَّه للحفظ بصيغة DXF
            if (string.Equals(Path.GetExtension(_recFilePath), ".dwg", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("التعرف العميق يعمل على DXF. افتح ملف DWG في AutoCAD واحفظه بصيغة DXF " +
                                "(Save As → DXF) ثم اختر ملف DXF هنا.",
                    "ملف DWG", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // جلسة محفوظة لنفس الرسم؟
            var saved = CadRecognitionService.LoadSession(Path.GetFileName(_recFilePath));
            if (saved != null && MessageBox.Show(
                    $"توجد جلسة تعرف محفوظة لهذا الرسم ({saved.FileName}).\nتحميلها بدل إعادة التحليل؟",
                    "جلسة محفوظة", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _recognition = saved;
                ShowRecognition();
            }
        }

        private void btnRecAnalyze_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_recFilePath) || !File.Exists(_recFilePath))
            {
                MessageBox.Show("اختر ملف DXF أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!string.Equals(Path.GetExtension(_recFilePath), ".dxf", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("التعرف العميق يعمل على DXF. افتح ملف DWG في AutoCAD واحفظه بصيغة DXF " +
                                "(Save As → DXF) ثم اختر ملف DXF هنا.",
                    "ملف غير مدعوم", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                // حفظ تصنيف الطبقات المعدَّل قبل إعادة التحليل
                if (_recognition != null)
                {
                    dgRecLayers.CommitEdit(DataGridEditingUnit.Row, true);
                    CadRecognitionService.SaveLayerMapping(_recognition.Layers);
                }
                double? scaleOverride = cmbRecScale.SelectedIndex switch
                {
                    1 => 1.0,
                    2 => 0.01,
                    3 => 0.001,
                    _ => (double?)null
                };
                _recognition = CadRecognitionService.Analyze(_recFilePath,
                    CadRecognitionService.LoadLayerMapping(), scaleOverride);
                _recCalcResult = null;
                ShowRecognition();
                txtStatus.Text = $"تم تحليل {_recognition.FileName}: " +
                    $"{_recognition.Columns.Sum(c => c.Count)} عمود، " +
                    $"{_recognition.Beams.Count} نوع كمرة، " +
                    $"{_recognition.Footings.Sum(f => f.Count)} قاعدة، " +
                    $"{_recognition.Openings.Sum(o => o.Count)} فتحة، " +
                    $"{_recognition.Walls.Count} مجموعة حوائط — راجع الجداول ثم احسب.";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحليل الرسم:\n{ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowRecognition()
        {
            if (_recognition == null) return;
            var r = _recognition;
            txtRecSummary.Text =
                $"الملف: {r.FileName} | الوحدات: {r.UnitsName} | المقياس ×{r.ScaleToMeters}" +
                (r.ScaleGuessed ? " (مخمَّن — أكّده)" : "") +
                $" | أبعاد اللوحة: {r.BoundsWidthM:F1}×{r.BoundsHeightM:F1} م | كيانات: {r.TotalEntities}";
            lstRecWarnings.ItemsSource = r.Warnings;
            if (r.SuggestedFloorHeight > 0)
            {
                txtRecColHeight.Text = r.SuggestedFloorHeight.ToString("F2",
                    System.Globalization.CultureInfo.InvariantCulture);
                txtRecWallHeight.Text = txtRecColHeight.Text;
            }
            dgRecLayers.ItemsSource = new ObservableCollection<CadRecognitionService.LayerInfo>(r.Layers);
            dgRecColumns.ItemsSource = new ObservableCollection<CadRecognitionService.DetectedElement>(r.Columns);
            dgRecBeams.ItemsSource = new ObservableCollection<CadRecognitionService.DetectedElement>(r.Beams);
            dgRecFootings.ItemsSource = new ObservableCollection<CadRecognitionService.DetectedElement>(r.Footings);
            dgRecOpenings.ItemsSource = new ObservableCollection<CadRecognitionService.DetectedElement>(r.Openings);
            dgRecWalls.ItemsSource = new ObservableCollection<CadRecognitionService.WallGroup>(r.Walls);
            lstRecSchedules.ItemsSource = r.Schedules.Select(s =>
                $"{s.Title} — {s.Kind}: {s.Rows.Count} صف × {s.Headers.Count} عمود [{string.Join(" | ", s.Headers)}]").ToList();
        }

        /// <summary>مزامنة الجداول المعدَّلة (إضافة/حذف صفوف) عودة إلى نتيجة التعرف.</summary>
        private void SyncRecognitionFromGrids()
        {
            if (_recognition == null) return;
            foreach (var dg in new[] { dgRecColumns, dgRecBeams, dgRecFootings, dgRecOpenings, dgRecWalls, dgRecLayers, dgRecPrices })
                dg.CommitEdit(DataGridEditingUnit.Row, true);

            List<CadRecognitionService.DetectedElement> Read(DataGrid dg) =>
                (dg.ItemsSource as IEnumerable<CadRecognitionService.DetectedElement>)?.ToList()
                ?? new List<CadRecognitionService.DetectedElement>();

            _recognition.Columns = Read(dgRecColumns);
            _recognition.Beams = Read(dgRecBeams);
            _recognition.Footings = Read(dgRecFootings);
            _recognition.Openings = Read(dgRecOpenings);
            _recognition.Walls = (dgRecWalls.ItemsSource as IEnumerable<CadRecognitionService.WallGroup>)?.ToList()
                ?? new List<CadRecognitionService.WallGroup>();
            _recognition.Layers = (dgRecLayers.ItemsSource as IEnumerable<CadRecognitionService.LayerInfo>)?.ToList()
                ?? _recognition.Layers;
            CadRecognitionService.SaveLayerMapping(_recognition.Layers);

            // أي سعر عُدّل في الجدول يصبح «آخر سعر» محفوظاً بتاريخه وسجله
            if (dgRecPrices.ItemsSource is IEnumerable<PriceBookService.PriceBookItem> edited)
                foreach (var item in edited)
                    if (Math.Abs(item.LastPrice - PriceBook.GetPrice(item.Key)) > 0.0001)
                        PriceBook.SetPrice(item.Key, item.LastPrice, item.NameAr, item.UnitAr);
            RefreshPriceGrid();
        }

        private void btnRecCalc_Click(object sender, RoutedEventArgs e)
        {
            if (_recognition == null)
            {
                MessageBox.Show("حلّل رسماً أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                SyncRecognitionFromGrids();
                var inputs = new CadRecognitionService.ComputeInputs
                {
                    ColumnHeight = Req(txtRecColHeight, "ارتفاع العمود", 0, true),
                    WallHeight = Req(txtRecWallHeight, "ارتفاع الحائط", 0, true),
                    FootingThickness = Req(txtRecFootThick, "سمك القاعدة", 0, true),
                    ExcavationDepth = Req(txtRecExcDepth, "عمق الحفر", 0),
                    ColumnRebarKgPerM3 = Req(txtRecColRebar, "حديد الأعمدة", 0),
                    BeamRebarKgPerM3 = Req(txtRecBeamRebar, "حديد الكمرات", 0),
                    FootingRebarKgPerM3 = Req(txtRecFootRebar, "حديد القواعد", 0),
                    IncludeBrick = chkRecBrick.IsChecked == true,
                    IncludePlaster = chkRecPlaster.IsChecked == true,
                    IncludePaint = chkRecPaint.IsChecked == true,
                    Price = key => PriceBook.GetPrice(key)
                };
                _recCalcResult = CadRecognitionService.ComputeQuantities(_recognition, inputs);
                lstRecBreakdown.ItemsSource = _recCalcResult.Breakdown;
                dgRecLines.ItemsSource = _recCalcResult.Lines;
                txtStatus.Text = $"حُسبت {_recCalcResult.Lines.Count} بنود بإجمالي " +
                                 $"{_recCalcResult.Lines.Sum(l => l.Total):N2} ج بآخر الأسعار المحفوظة.";
            }
            catch (FormatException ex)
            {
                MessageBox.Show(ex.Message, "بيانات غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في الحساب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnRecAddBasket_Click(object sender, RoutedEventArgs e)
        {
            if (_recCalcResult == null || _recCalcResult.Lines.Count == 0)
            {
                MessageBox.Show("احسب الكميات أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            AddResultToBasket(_recCalcResult, "التعرف على الرسم");
        }

        private void btnRecSaveSession_Click(object sender, RoutedEventArgs e)
        {
            if (_recognition == null)
            {
                MessageBox.Show("حلّل رسماً أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SyncRecognitionFromGrids();
            string path = CadRecognitionService.SaveSession(_recognition);
            MessageBox.Show($"حُفظت جلسة التعرف:\n{path}\nستُعرض عند اختيار نفس الرسم مرة أخرى.",
                "حفظ الجلسة", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void btnRecExportExcel_Click(object sender, RoutedEventArgs e)
        {
            if (_recognition == null)
            {
                MessageBox.Show("حلّل رسماً أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SyncRecognitionFromGrids();
            var dialog = new SaveFileDialog
            {
                Title = "تصدير التعرف والمقايسة",
                Filter = "Excel Files (*.xlsx)|*.xlsx",
                FileName = $"حصر-{Path.GetFileNameWithoutExtension(_recognition.FileName)}-{DateTime.Now:yyyyMMdd-HHmm}.xlsx"
            };
            if (dialog.ShowDialog() != true) return;
            try
            {
                var r = _recognition;
                using var workbook = new ClosedXML.Excel.XLWorkbook();

                void Sheet(string name, string[] headers, IEnumerable<string[]> rows)
                {
                    var sheet = workbook.Worksheets.Add(name);
                    sheet.RightToLeft = true;
                    for (int c = 0; c < headers.Length; c++)
                    {
                        sheet.Cell(1, c + 1).Value = headers[c];
                        sheet.Cell(1, c + 1).Style.Font.Bold = true;
                    }
                    int row = 2;
                    foreach (var cells in rows)
                    {
                        for (int c = 0; c < cells.Length; c++)
                            sheet.Cell(row, c + 1).Value = cells[c];
                        row++;
                    }
                    sheet.Columns().AdjustToContents();
                }

                Sheet("الطبقات", new[] { "الطبقة", "الكيانات", "الأنواع", "التصنيف", "الثقة %" },
                    r.Layers.Select(l => new[] { l.Name, l.EntityCount.ToString(), l.EntityTypes,
                        CadRecognitionService.CategoryName(l.Category), l.Confidence.ToString() }));
                Sheet("الأعمدة", new[] { "الاسم", "العرض م", "العمق م", "العدد", "التسليح", "المصدر", "الثقة %", "ملاحظات" },
                    r.Columns.Select(c => new[] { c.Name, c.Width.ToString("F2"), c.Depth.ToString("F2"),
                        c.Count.ToString(), c.RebarText, c.Source, c.Confidence.ToString(), c.Notes }));
                Sheet("الكمرات", new[] { "الاسم", "العرض م", "العمق م", "الطول م", "العدد", "التسليح", "المصدر", "الثقة %", "ملاحظات" },
                    r.Beams.Select(b => new[] { b.Name, b.Width.ToString("F2"), b.Depth.ToString("F2"),
                        b.Length.ToString("F2"), b.Count.ToString(), b.RebarText, b.Source, b.Confidence.ToString(), b.Notes }));
                Sheet("القواعد", new[] { "الاسم", "الطول م", "العرض م", "السمك م", "العدد", "المصدر", "الثقة %" },
                    r.Footings.Select(f => new[] { f.Name, f.Width.ToString("F2"), f.Depth.ToString("F2"),
                        f.Thickness.ToString("F2"), f.Count.ToString(), f.Source, f.Confidence.ToString() }));
                Sheet("الفتحات", new[] { "الرمز", "النوع", "العرض م", "الارتفاع م", "العدد", "المصدر", "الثقة %" },
                    r.Openings.Select(o => new[] { o.Name, o.Notes, o.Width.ToString("F2"),
                        o.Depth.ToString("F2"), o.Count.ToString(), o.Source, o.Confidence.ToString() }));
                Sheet("الحوائط", new[] { "السمك سم", "التصنيف", "طبقات", "الطول م", "قطاعات", "المصدر", "الثقة %" },
                    r.Walls.Select(w => new[] { w.ThicknessCm.ToString("F0"), w.Classification,
                        w.Wythes.ToString(), w.TotalLength.ToString("F2"), w.Segments.ToString(),
                        w.Source, w.Confidence.ToString() }));
                foreach (var s in r.Schedules)
                    Sheet($"جدول {s.Kind}", s.Headers.ToArray(), s.Rows.Select(row => row.ToArray()));
                Sheet("جدول الأسعار", new[] { "البند", "الوحدة", "آخر سعر", "الحالة" },
                    PriceBook.GetAll().Select(p => new[] { p.NameAr, p.UnitAr,
                        p.LastPrice.ToString("N2"), p.StatusText }));
                if (_recCalcResult != null)
                    Sheet("المقايسة", new[] { "الوصف", "الوحدة", "الكمية", "سعر الوحدة", "الإجمالي" },
                        _recCalcResult.Lines.Select(l => new[] { l.Description, l.Unit,
                            l.Quantity.ToString("N2"), l.UnitPrice.ToString("N2"), l.Total.ToString("N2") }));

                workbook.SaveAs(dialog.FileName);
                MessageBox.Show($"تم التصدير إلى:\n{dialog.FileName}", "تصدير Excel",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
