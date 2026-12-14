using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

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
        // بصمة المدخلات وقت الحساب — شبكة أمان عند الإضافة/التصدير لأي تعديل
        // لم تلتقطه أحداث الواجهة (حذف صف، تبديل «تضمين»، سعر عُدّل في تبويب آخر)
        private string? _recCalcFingerprint;
        private bool _recInputHooksAttached;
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
            if (!_recInputHooksAttached)
            {
                _recInputHooksAttached = true;
                HookRecInputInvalidation();
            }
            // سعر قد يكون عُدّل في تبويب حاسبة آخر أثناء غيابنا عن هذا التبويب
            if (_recCalcResult != null) RecCalcIsCurrent();
            RefreshPriceGrid();
        }

        /// <summary>
        /// تصفير نتيجة الحساب وعرضها: أي تعديل لاحق في المدخلات يجعل النتيجة
        /// السابقة غير صالحة للإضافة أو التصدير حتى يُعاد الحساب.
        /// </summary>
        private void InvalidateRecCalcResult()
        {
            if (_recCalcResult == null && _recCalcFingerprint == null) return;
            _recCalcResult = null;
            _recCalcFingerprint = null;
            lstRecBreakdown.ItemsSource = null;
            dgRecLines.ItemsSource = null;
            txtStatus.Text = "تغيّرت مدخلات التعرف — أعد حساب الكميات قبل الإضافة للمقايسة أو التصدير.";
        }

        /// <summary>
        /// ربط كل مدخلات تؤثر في نتيجة الحساب بتصفيرها عند التعديل:
        /// جداول العناصر والأسعار (تحرير خلية/صف)، معاملات الحساب النصية،
        /// وبنود التضمين الإضافية. إضافة/حذف صفوف الجداول تُربط في
        /// ShowRecognition لأن مصدر كل جدول يُستبدل مع كل رسم.
        /// تصنيف الطبقات ووحدة الرسم لا يدخلان الحساب الحالي (يؤثران عند
        /// إعادة التحليل، وهي تصفّر النتيجة أصلاً) فلا يُربطان.
        /// </summary>
        private void HookRecInputInvalidation()
        {
            foreach (var box in new[]
                     {
                         txtRecColHeight, txtRecWallHeight, txtRecFootThick, txtRecExcDepth,
                         txtRecColRebar, txtRecBeamRebar, txtRecFootRebar
                     })
                box.TextChanged += (_, _) => InvalidateRecCalcResult();

            foreach (var chk in new[] { chkRecBrick, chkRecPlaster, chkRecPaint })
            {
                chk.Checked += (_, _) => InvalidateRecCalcResult();
                chk.Unchecked += (_, _) => InvalidateRecCalcResult();
            }

            foreach (var dg in new[]
                     {
                         dgRecColumns, dgRecBeams, dgRecFootings, dgRecOpenings,
                         dgRecWalls, dgRecPrices
                     })
            {
                dg.CellEditEnding += (_, e) =>
                {
                    if (e.EditAction == DataGridEditAction.Commit) InvalidateRecCalcResult();
                };
                dg.RowEditEnding += (_, e) =>
                {
                    if (e.EditAction == DataGridEditAction.Commit) InvalidateRecCalcResult();
                };
            }
        }

        /// <summary>
        /// بصمة كل ما يدخل ComputeQuantities فعلاً: الرسم الحالي، جداول
        /// العناصر (بما فيها «تضمين»)، معاملات الحساب، وبنود التضمين،
        /// وكل أسعار جدول الأسعار. تُحسب بعد SyncRecognitionFromGrids.
        /// </summary>
        private string RecCalcFingerprint()
        {
            static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            var sb = new StringBuilder();
            sb.Append(_recognition?.FileName).Append('|');

            void Elements(string tag, IEnumerable<CadRecognitionService.DetectedElement> els)
            {
                sb.Append(tag);
                foreach (var e in els)
                    sb.Append(e.Include ? '1' : '0').Append(',').Append(e.Name).Append(',')
                      .Append(N(e.Width)).Append(',').Append(N(e.Depth)).Append(',')
                      .Append(N(e.Length)).Append(',').Append(N(e.Thickness)).Append(',')
                      .Append(e.Count).Append(',').Append(N(e.RebarKgPerM3)).Append(',')
                      .Append(e.RebarText).Append(',').Append(N(e.RebarKgPerMeter)).Append(',')
                      .Append(e.Notes).Append(';');
                sb.Append('|');
            }

            if (_recognition != null)
            {
                Elements("C", _recognition.Columns);
                Elements("B", _recognition.Beams);
                Elements("F", _recognition.Footings);
                Elements("O", _recognition.Openings);
                sb.Append('W');
                foreach (var w in _recognition.Walls)
                    sb.Append(w.Include ? '1' : '0').Append(',').Append(N(w.ThicknessCm)).Append(',')
                      .Append(w.Classification).Append(',').Append(w.Wythes).Append(',')
                      .Append(N(w.TotalLength)).Append(';');
                sb.Append('|');
            }

            foreach (var box in new[]
                     {
                         txtRecColHeight, txtRecWallHeight, txtRecFootThick, txtRecExcDepth,
                         txtRecColRebar, txtRecBeamRebar, txtRecFootRebar
                     })
                sb.Append(box.Text.Trim()).Append('|');
            sb.Append(chkRecBrick.IsChecked == true ? '1' : '0')
              .Append(chkRecPlaster.IsChecked == true ? '1' : '0')
              .Append(chkRecPaint.IsChecked == true ? '1' : '0').Append('|');

            foreach (var price in PriceBook.GetAll().OrderBy(p => p.Key, StringComparer.Ordinal))
                sb.Append(price.Key).Append('=').Append(N(price.LastPrice)).Append(';');
            return sb.ToString();
        }

        /// <summary>
        /// هل نتيجة الحساب الحالية مطابقة للمدخلات الحالية؟ عند عدم المطابقة
        /// تُصفَّر النتيجة. يجب استدعاؤها بعد SyncRecognitionFromGrids.
        /// </summary>
        private bool RecCalcIsCurrent()
        {
            if (_recCalcResult == null) return false;
            if (_recCalcFingerprint != null && _recCalcFingerprint == RecCalcFingerprint())
                return true;
            InvalidateRecCalcResult();
            return false;
        }

        private void RefreshPriceGrid()
        {
            dgRecPrices.ItemsSource = null;
            dgRecPrices.ItemsSource = PriceBook.GetAll().ToList();
        }

        /// <summary>
        /// اقتراح تحديث سعر بند دفتر الأسعار من آخر فاتورة شراء
        /// مطابقة (بند 21): عرض السعر والمورد والتاريخ ورقم الفاتورة،
        /// ولا تحديث إلا بتأكيد نقرة واحدة من المستخدم.
        /// </summary>
        private void btnRecPriceFromInvoice_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button
                || button.DataContext is not PriceBookService.PriceBookItem bookItem)
                return;
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;

            PriceBookUpdateSuggestion? suggestion;
            try
            {
                using var context = new AppDbContext();
                suggestion = PriceBookInvoiceLogic.SuggestUpdateFromLastInvoice(
                    context, bookItem);
            }
            catch (Exception ex)
            {
                App.LogException(ex, "PriceBookLastInvoice");
                MessageBox.Show($"تعذر قراءة آخر فاتورة مطابقة:\n{ex.Message}",
                    "دفتر الأسعار", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (suggestion == null)
            {
                MessageBox.Show(
                    $"لا توجد فاتورة شراء مطابقة لبند «{bookItem.NameAr}» بوحدة متوافقة " +
                    "بسعر مختلف عن سعر الدفتر الحالي، فلا اقتراح تحديث.",
                    "دفتر الأسعار", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string unit = string.IsNullOrWhiteSpace(suggestion.UnitAr)
                ? "وحدة" : suggestion.UnitAr;
            string current = suggestion.CurrentIsSeed
                ? $"السعر الإرشادي الحالي {suggestion.CurrentBookPrice:N2} ج/{unit} (لم يؤكد بفاتورة بعد)"
                : $"سعر الدفتر الحالي {suggestion.CurrentBookPrice:N2} ج/{unit}";
            var choice = MessageBox.Show(
                $"بند «{suggestion.NameAr}»\n{current}\n" +
                $"آخر فاتورة مطابقة: {suggestion.InvoicePrice:N2} ج/{unit} — " +
                $"فاتورة {suggestion.InvoiceNumber} بتاريخ {suggestion.InvoiceDate:dd/MM/yyyy}" +
                (string.IsNullOrWhiteSpace(suggestion.SupplierName)
                    ? "" : $" من {suggestion.SupplierName}") +
                "\n\nتحديث سعر الدفتر إلى سعر الفاتورة؟",
                "تحديث دفتر الأسعار", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (choice != MessageBoxResult.Yes)
                return;

            if (PriceBook.SetPrice(suggestion.Key,
                    (double)suggestion.InvoicePrice,
                    suggestion.NameAr, suggestion.UnitAr))
            {
                RefreshPriceGrid();
                if (_recCalcResult != null) RecCalcIsCurrent();
                MessageBox.Show(
                    $"تم تحديث سعر «{suggestion.NameAr}» إلى {suggestion.InvoicePrice:N2} ج/{unit} من آخر فاتورة مطابقة.",
                    "دفتر الأسعار", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(
                    "لم يُحفظ تحديث دفتر الأسعار. تحقق من صلاحية التعديل ومن إمكانية الكتابة في مجلد بيانات البرنامج، ثم أعد المحاولة.",
                    "دفتر الأسعار", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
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
            // اختيار رسم مختلف عن المعروض: نتيجة حساب الرسم السابق لا تصلح له
            if (_recognition != null && !string.Equals(Path.GetFileName(_recFilePath),
                    _recognition.FileName, StringComparison.OrdinalIgnoreCase))
                InvalidateRecCalcResult();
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
                // ShowRecognition تصفّر نتيجة حساب أي رسم سابق
                ShowRecognition();
                txtStatus.Text = $"حُمّلت جلسة التعرف المحفوظة ({saved.FileName}) — " +
                                 "راجع الجداول ثم احسب الكميات قبل الإضافة أو التصدير.";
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
            // عرض رسم/جلسة جديدة: نتيجة حساب الرسم السابق لا تُرحَّل إليه أبداً
            InvalidateRecCalcResult();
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
            // إضافة/حذف صف في أي جدول عناصر تعديل مدخلات يصفّر نتيجة الحساب
            foreach (var dg in new[] { dgRecColumns, dgRecBeams, dgRecFootings, dgRecOpenings, dgRecWalls })
                if (dg.ItemsSource is INotifyCollectionChanged coll)
                    coll.CollectionChanged += (_, _) => InvalidateRecCalcResult();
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
                _recCalcFingerprint = RecCalcFingerprint();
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
            // مزامنة أي تحرير معلّق أولاً حتى يُكتشف تغيّر المدخلات بعد الحساب
            SyncRecognitionFromGrids();
            if (!RecCalcIsCurrent() || _recCalcResult!.Lines.Count == 0)
            {
                MessageBox.Show("احسب الكميات أولاً — لا توجد نتيجة حساب مطابقة للمدخلات الحالية.",
                    "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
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

        private async void btnRecExportExcel_Click(object sender, RoutedEventArgs e)
        {
            if (_recognition == null)
            {
                MessageBox.Show("حلّل رسماً أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SyncRecognitionFromGrids();
            // بصمة مرحلة 0 محفوظة: بلا نتيجة حساب حالية لا تُصدَّر مقايسة
            // قديمة؛ تحذير صريح، والتصدير عند الموافقة لجداول التعرف
            // والأسعار فقط دون «المقايسة» (ويُكتب ذلك داخل الملف نفسه).
            bool calcCurrent = RecCalcIsCurrent();
            if (!calcCurrent && MessageBox.Show(
                    "لا توجد نتيجة حساب مطابقة للمدخلات الحالية (لم تُحسب بعد أو تغيّرت المدخلات بعد الحساب).\n" +
                    "التصدير الآن سيشمل جداول التعرف وجدول الأسعار فقط، دون ورقة «المقايسة».\n\nمتابعة التصدير؟",
                    "لا توجد مقايسة حالية", MessageBoxButton.YesNo, MessageBoxImage.Warning)
                != MessageBoxResult.Yes)
                return;
            try
            {
                var inputLines = new List<string>
                {
                    $"ارتفاع العمود: {txtRecColHeight.Text.Trim()} م",
                    $"ارتفاع الحائط: {txtRecWallHeight.Text.Trim()} م",
                    $"سمك القاعدة الافتراضي: {txtRecFootThick.Text.Trim()} م",
                    $"عمق الحفر: {txtRecExcDepth.Text.Trim()} م",
                    $"حديد الأعمدة: {txtRecColRebar.Text.Trim()} كجم/م³",
                    $"حديد الكمرات: {txtRecBeamRebar.Text.Trim()} كجم/م³",
                    $"حديد القواعد: {txtRecFootRebar.Text.Trim()} كجم/م³",
                    "بنود إضافية: " + string.Join("، ", new[]
                    {
                        chkRecBrick.IsChecked == true ? "طوب" : null,
                        chkRecPlaster.IsChecked == true ? "محارة" : null,
                        chkRecPaint.IsChecked == true ? "دهانات" : null
                    }.Where(x => x != null).DefaultIfEmpty("لا شيء")),
                };
                var document = AutoCadRecognitionReportBuilder.Build(
                    _recognition, PriceBook.GetAll().ToList(),
                    calcCurrent ? _recCalcResult : null, inputLines, DateTime.Now,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    App.CurrentUsername);
                // أوراق متعددة عبر SheetName في النواة؛ CSV لا يناسب
                // مستندًا متعدد الجداول فلا يُعرض هنا.
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document,
                    new[] { ExportFormat.Excel, ExportFormat.Html, ExportFormat.Pdf },
                    Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء التصدير: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// اسم ورقة Excel صالح وفريد: يستبدل الرموز الممنوعة (\ / ? * [ ] :)
        /// ورموز التحكم بمسافة، يقصّ إلى 31 حرفاً كحد أقصى، وعند تكرار الاسم
        /// (جدولان مكتشفان من نفس النوع مثلاً) يضيف لاحقة رقمية « (2)» مع
        /// تقصير الأساس حتى لا يتجاوز الحد. المقارنة بلا حساسية لحالة الأحرف
        /// كما في Excel، و«History» اسم محجوز فيه.
        /// </summary>
        internal static string UniqueExcelSheetName(string? name, HashSet<string> usedNames)
        {
            var sb = new StringBuilder();
            foreach (char ch in name ?? "")
                sb.Append(ch is '\\' or '/' or '?' or '*' or '[' or ']' or ':'
                          || char.IsControl(ch) ? ' ' : ch);
            string baseName = sb.ToString().Trim().Trim('\'').Trim();
            if (baseName.Length > 31)
                baseName = baseName[..31].TrimEnd().TrimEnd('\'').TrimEnd();
            // لا نترك نصف زوج Unicode معلّقاً بعد القص
            if (baseName.Length > 0 && char.IsHighSurrogate(baseName[^1]))
                baseName = baseName[..^1].TrimEnd();
            if (baseName.Length == 0) baseName = "ورقة";

            string candidate = baseName;
            for (int i = 2; usedNames.Contains(candidate)
                            || string.Equals(candidate, "History", StringComparison.OrdinalIgnoreCase); i++)
            {
                string suffix = $" ({i})";
                int keep = Math.Min(baseName.Length, 31 - suffix.Length);
                string head = baseName[..keep].TrimEnd();
                if (head.Length > 0 && char.IsHighSurrogate(head[^1]))
                    head = head[..^1].TrimEnd();
                candidate = head + suffix;
            }
            usedNames.Add(candidate);
            return candidate;
        }
    }
    /// <summary>
    /// بناء مستند تعرف الرسم لنواة التصدير الموحدة: قسم لكل جدول بورقة
    /// Excel مستقلة (SheetName)، قيم مكتوبة النوع، عمود «تضمين» كما في
    /// الشاشة، ومقايسة + شرح حساب + معاملات فقط عند وجود نتيجة حساب
    /// حالية مطابقة لبصمة المدخلات (يمرّرها المعالج null عند القدم).
    /// </summary>
    internal static class AutoCadRecognitionReportBuilder
    {
        private static ReportValue Num(double v) => ReportValue.FromNumber((decimal)v);
        private static ReportValue Qty(double v) => ReportValue.FromQuantity((decimal)v);
        private static ReportValue Pct(int v) => ReportValue.FromPercent(v / 100m);
        private static ReportValue Inc(bool include) => ReportValue.FromText(include ? "نعم" : "لا");

        private static ReportColumn Col(string key, string title,
            ReportValueKind kind = ReportValueKind.Text, double width = 16,
            bool summable = false)
            => new(key, title, kind, width,
                kind == ReportValueKind.Text ? ReportAlignment.Right : ReportAlignment.Center,
                summable);

        private static TableSection ElementTable(
            string title, IEnumerable<CadRecognitionService.DetectedElement> elements,
            bool length, bool thickness, bool rebar, bool notes)
        {
            var list = elements.ToList();
            var columns = new List<ReportColumn>
            {
                Col("include", "تضمين", width: 10),
                Col("name", "الاسم", width: 16),
                Col("width", "العرض (م)", ReportValueKind.Quantity, 13),
                Col("depth", "العمق/الارتفاع (م)", ReportValueKind.Quantity, 16),
            };
            if (length) columns.Add(Col("length", "الطول (م)", ReportValueKind.Quantity, 13));
            if (thickness) columns.Add(Col("thickness", "السمك (م)", ReportValueKind.Quantity, 13));
            columns.Add(Col("count", "العدد", ReportValueKind.Number, 11, summable: true));
            if (rebar)
            {
                columns.Add(Col("rebarText", "التسليح", width: 18));
                columns.Add(Col("rebarKgM3", "حديد (كجم/م³)", ReportValueKind.Number, 15));
                columns.Add(Col("rebarKgM", "حديد (كجم/م)", ReportValueKind.Number, 14));
            }
            columns.Add(Col("source", "المصدر", width: 26));
            columns.Add(Col("confidence", "الثقة", ReportValueKind.Percent, 11));
            if (notes) columns.Add(Col("notes", "ملاحظات", width: 30));

            var table = new TableSection
            {
                Title = title, SheetName = title, Columns = columns,
                EmptyText = $"لا توجد عناصر في جدول «{title}»."
            };
            foreach (var e in list)
            {
                var cells = new List<ReportValue>
                    { Inc(e.Include), ReportValue.FromText(e.Name), Qty(e.Width), Qty(e.Depth) };
                if (length) cells.Add(Qty(e.Length));
                if (thickness) cells.Add(Qty(e.Thickness));
                cells.Add(ReportValue.FromNumber(e.Count));
                if (rebar)
                {
                    cells.Add(ReportValue.FromText(e.RebarText));
                    cells.Add(Num(e.RebarKgPerM3));
                    cells.Add(Num(e.RebarKgPerMeter));
                }
                cells.Add(ReportValue.FromText(e.Source));
                cells.Add(Pct(e.Confidence));
                if (notes) cells.Add(ReportValue.FromText(e.Notes));
                table.Rows.Add(new ReportRow(ReportRowKind.Data, cells.ToArray()));
            }
            if (list.Count > 0)
            {
                var total = columns.Select(_ => ReportValue.Empty).ToList();
                total[1] = ReportValue.FromText(
                    $"إجمالي العدد (المضمّن في الحساب: {list.Where(e => e.Include).Sum(e => e.Count)})");
                table.Rows.Add(new ReportRow(ReportRowKind.Total, total.ToArray()));
            }
            return table;
        }

        public static ReportDocument Build(
            CadRecognitionService.RecognitionResult r,
            IReadOnlyList<PriceBookService.PriceBookItem> prices,
            QuantityCalculatorService.CalcResult? calc,
            IReadOnlyList<string> inputLines, DateTime issuedAt,
            string officeName, string? logoPath = null, string? userName = null)
        {
            var sections = new List<ReportSection>();
            decimal calcTotal = calc?.Lines.Sum(l => (decimal)l.Total) ?? 0m;

            var metrics = new List<SummaryMetric>
            {
                new("ملف الرسم", ReportValue.FromText(r.FileName)),
                new("الوحدات", ReportValue.FromText(r.UnitsName)),
                new("المقياس إلى المتر", Num(r.ScaleToMeters)),
                new("المقياس مخمَّن؟", ReportValue.FromText(r.ScaleGuessed ? "نعم — يحتاج تأكيدًا" : "لا")),
                new("عرض اللوحة (م)", Qty(r.BoundsWidthM)),
                new("ارتفاع اللوحة (م)", Qty(r.BoundsHeightM)),
                new("عدد الكيانات", ReportValue.FromNumber(r.TotalEntities)),
                new("الأعمدة المضمّنة/الكل",
                    ReportValue.FromText($"{r.Columns.Where(e => e.Include).Sum(e => e.Count)}/{r.Columns.Sum(e => e.Count)}")),
                new("الكمرات المضمّنة/الكل",
                    ReportValue.FromText($"{r.Beams.Where(e => e.Include).Count()}/{r.Beams.Count}")),
                new("القواعد المضمّنة/الكل",
                    ReportValue.FromText($"{r.Footings.Where(e => e.Include).Sum(e => e.Count)}/{r.Footings.Sum(e => e.Count)}")),
                new("الفتحات المضمّنة/الكل",
                    ReportValue.FromText($"{r.Openings.Where(e => e.Include).Sum(e => e.Count)}/{r.Openings.Sum(e => e.Count)}")),
                new("مجموعات الحوائط المضمّنة/الكل",
                    ReportValue.FromText($"{r.Walls.Count(w => w.Include)}/{r.Walls.Count}")),
                new("حالة المقايسة", ReportValue.FromText(calc != null
                    ? "مشمولة — نتيجة حساب مطابقة للمدخلات الحالية"
                    : "غير مشمولة — لا توجد نتيجة حساب مطابقة للمدخلات الحالية")),
            };
            if (calc != null)
                metrics.Add(new SummaryMetric("إجمالي المقايسة",
                    ReportValue.FromMoney(calcTotal), SummaryEmphasis.Total));
            sections.Add(new SummarySection
            {
                Title = "ملخص الرسمة", SheetName = "ملخص الرسمة", Metrics = metrics
            });
            if (r.Warnings.Count > 0)
                sections.Add(new TextSection
                {
                    Title = "تحذيرات التحليل", SheetName = "ملخص الرسمة",
                    Paragraphs = r.Warnings.ToList()
                });
            if (inputLines.Count > 0)
                sections.Add(new TextSection
                {
                    Title = "معاملات الحساب وقت التصدير", SheetName = "ملخص الرسمة",
                    Paragraphs = inputLines.ToList()
                });

            var layers = new TableSection
            {
                Title = "الطبقات", SheetName = "الطبقات",
                EmptyText = "لا توجد طبقات مكتشفة.",
                Columns = new List<ReportColumn>
                {
                    Col("name", "الطبقة", width: 30),
                    Col("entities", "الكيانات", ReportValueKind.Number, 13, summable: true),
                    Col("types", "الأنواع", width: 30),
                    Col("category", "التصنيف", width: 18),
                    Col("confidence", "الثقة", ReportValueKind.Percent, 11),
                }
            };
            foreach (var l in r.Layers)
                layers.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(l.Name), ReportValue.FromNumber(l.EntityCount),
                    ReportValue.FromText(l.EntityTypes),
                    ReportValue.FromText(CadRecognitionService.CategoryName(l.Category)),
                    Pct(l.Confidence)));
            if (r.Layers.Count > 0)
                layers.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("إجمالي الكيانات"), ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            sections.Add(layers);

            sections.Add(ElementTable("الأعمدة", r.Columns, length: false, thickness: false, rebar: true, notes: true));
            sections.Add(ElementTable("الكمرات", r.Beams, length: true, thickness: false, rebar: true, notes: true));
            sections.Add(ElementTable("القواعد", r.Footings, length: false, thickness: true, rebar: true, notes: true));
            sections.Add(ElementTable("الفتحات", r.Openings, length: false, thickness: false, rebar: false, notes: true));

            var walls = new TableSection
            {
                Title = "الحوائط", SheetName = "الحوائط",
                EmptyText = "لا توجد حوائط مكتشفة.",
                Columns = new List<ReportColumn>
                {
                    Col("include", "تضمين", width: 10),
                    Col("thicknessCm", "السمك (سم)", ReportValueKind.Number, 13),
                    Col("classification", "التصنيف", width: 18),
                    Col("wythes", "طبقات الطوب", ReportValueKind.Number, 14),
                    Col("totalLength", "إجمالي الطول (م)", ReportValueKind.Quantity, 17, summable: true),
                    Col("segments", "قطاعات", ReportValueKind.Number, 11, summable: true),
                    Col("source", "المصدر", width: 26),
                    Col("confidence", "الثقة", ReportValueKind.Percent, 11),
                }
            };
            foreach (var w in r.Walls)
                walls.Rows.Add(ReportRow.Data(
                    Inc(w.Include), Num(w.ThicknessCm),
                    ReportValue.FromText(w.Classification),
                    ReportValue.FromNumber(w.Wythes), Qty(w.TotalLength),
                    ReportValue.FromNumber(w.Segments),
                    ReportValue.FromText(w.Source), Pct(w.Confidence)));
            if (r.Walls.Count > 0)
                walls.Rows.Add(ReportRow.Total(
                    ReportValue.Empty,
                    ReportValue.FromText($"الإجمالي (طول المضمّن: {r.Walls.Where(w => w.Include).Sum(w => w.TotalLength):F2} م)"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty));
            sections.Add(walls);

            for (int i = 0; i < r.Schedules.Count; i++)
            {
                var schedule = r.Schedules[i];
                int colCount = Math.Max(schedule.Headers.Count,
                    schedule.Rows.Count == 0 ? 0 : schedule.Rows.Max(row => row.Count));
                if (colCount == 0) colCount = 1;
                var table = new TableSection
                {
                    Title = string.IsNullOrWhiteSpace(schedule.Title)
                        ? $"جدول مكتشف ({schedule.Kind}) — ثقة {schedule.Confidence}%"
                        : $"{schedule.Title} ({schedule.Kind}) — ثقة {schedule.Confidence}%",
                    // اسم ورقة فريد لكل جدول حتى عند تكرار النوع؛ النواة
                    // تعقّم وتقصّ وتضيف لاحقة عند أي تصادم متبقٍّ.
                    SheetName = $"جدول {schedule.Kind} ({i + 1})",
                    EmptyText = "جدول مكتشف بلا صفوف.",
                    Columns = Enumerable.Range(0, colCount).Select(c => new ReportColumn(
                        $"c{c}",
                        c < schedule.Headers.Count && !string.IsNullOrWhiteSpace(schedule.Headers[c])
                            ? schedule.Headers[c].Trim() : $"عمود {c + 1}",
                        ReportValueKind.Text, 20)).ToList()
                };
                foreach (var row in schedule.Rows)
                {
                    var cells = new List<ReportValue>();
                    for (int c = 0; c < colCount; c++)
                    {
                        string text = c < row.Count ? (row[c] ?? "").Trim() : "";
                        // قيمة رقمية بتمثيل قانوني تُكتب رقمًا؛ معرّفات
                        // مثل «001» تبقى نصًا كما في الرسم دون تغيير
                        cells.Add(decimal.TryParse(text,
                                NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                            && text == number.ToString(CultureInfo.InvariantCulture)
                            ? ReportValue.FromNumber(number)
                            : ReportValue.FromText(text));
                    }
                    table.Rows.Add(new ReportRow(ReportRowKind.Data, cells.ToArray()));
                }
                sections.Add(table);
            }

            var priceTable = new TableSection
            {
                Title = "جدول الأسعار (آخر سعر محفوظ)", SheetName = "جدول الأسعار",
                EmptyText = "جدول الأسعار فارغ.",
                Columns = new List<ReportColumn>
                {
                    Col("name", "البند", width: 34),
                    Col("unit", "الوحدة", width: 14),
                    Col("price", "آخر سعر", ReportValueKind.Money, 16),
                    Col("status", "الحالة", width: 26),
                    Col("updated", "تاريخ آخر تحديث", ReportValueKind.Date, 17),
                }
            };
            foreach (var price in prices)
                priceTable.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(price.NameAr),
                    ReportValue.FromText(price.UnitAr),
                    ReportValue.FromMoney((decimal)price.LastPrice),
                    ReportValue.FromText(price.StatusText),
                    price.UpdatedAt == default
                        ? ReportValue.Empty
                        : ReportValue.FromDate(price.UpdatedAt)));
            sections.Add(priceTable);

            if (calc != null)
            {
                var estimate = new TableSection
                {
                    Title = "المقايسة الناتجة من التعرف", SheetName = "المقايسة",
                    EmptyText = "لا توجد بنود مقايسة ناتجة.",
                    Columns = new List<ReportColumn>
                    {
                        Col("index", "م", ReportValueKind.Number, 6),
                        Col("description", "الوصف", width: 44),
                        Col("unit", "الوحدة", width: 12),
                        Col("quantity", "الكمية", ReportValueKind.Quantity, 15),
                        Col("unitPrice", "سعر الوحدة", ReportValueKind.Money, 16),
                        Col("total", "الإجمالي", ReportValueKind.Money, 18, summable: true),
                        Col("source", "المصدر", width: 30),
                        Col("explanation", "شرح الحساب", width: 34),
                    }
                };
                for (int i = 0; i < calc.Lines.Count; i++)
                {
                    var line = calc.Lines[i];
                    estimate.Rows.Add(ReportRow.Data(
                        ReportValue.FromNumber(i + 1),
                        ReportValue.FromText(line.Description),
                        ReportValue.FromText(line.Unit),
                        Qty(line.Quantity),
                        ReportValue.FromMoney((decimal)line.UnitPrice),
                        ReportValue.FromMoney((decimal)line.Total),
                        ReportValue.FromText($"التعرف على الرسم ({r.FileName}) بآخر الأسعار المحفوظة"),
                        ReportValue.FromText("انظر قسم «شرح الحساب» التالي")));
                }
                if (calc.Lines.Count > 0)
                    estimate.Rows.Add(ReportRow.Total(
                        ReportValue.Empty, ReportValue.FromText("الإجمالي العام"),
                        ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                        ReportValue.Empty, // SUM حية في Excel
                        ReportValue.Empty, ReportValue.Empty));
                sections.Add(estimate);
                if (calc.Breakdown.Count > 0)
                    sections.Add(new TextSection
                    {
                        Title = "شرح الحساب", SheetName = "المقايسة",
                        Paragraphs = calc.Breakdown.ToList()
                    });
            }
            else
            {
                sections.Add(new TextSection
                {
                    Title = "المقايسة غير مشمولة", SheetName = "المقايسة",
                    Paragraphs = new List<string>
                    {
                        "لا توجد نتيجة حساب مطابقة للمدخلات الحالية (لم تُحسب بعد أو تغيّرت المدخلات بعد الحساب)، " +
                        "لذلك لم تُصدَّر أي مقايسة في هذا الملف حتى لا تخرج بنود قديمة تحت اسم الرسمة الحالية. " +
                        "احسب الكميات ثم أعد التصدير لتشمل المقايسة وشرح حسابها."
                    }
                });
            }

            return new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName,
                    LogoPath = logoPath,
                    ReportType = "حصر_تعرف_رسم",
                    Title = "حصر التعرف على الرسم" + (calc != null ? " والمقايسة" : ""),
                    EntityName = r.FileName,
                    AppliedFilters = new List<string>
                    {
                        $"الملف: {r.FileName}",
                        $"الوحدات: {r.UnitsName} — المقياس ×{r.ScaleToMeters}" +
                            (r.ScaleGuessed ? " (مخمَّن)" : ""),
                        calc != null
                            ? "المقايسة: مشمولة (نتيجة حالية مطابقة لبصمة المدخلات)"
                            : "المقايسة: غير مشمولة (لا نتيجة حالية مطابقة لبصمة المدخلات)",
                    },
                    IssuedAt = issuedAt,
                    UserName = userName
                },
                Sections = sections
            };
        }
    }

}
