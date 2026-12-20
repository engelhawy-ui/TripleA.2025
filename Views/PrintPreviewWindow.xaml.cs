using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Printing;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Xps;
using Microsoft.Win32;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// نافذة معاينة وطباعة عامة عربية RTL: معاينة FlowDocument كما
    /// ستخرج (الألوان/الأبيض والأسود ومقاس الورقة والاتجاه تنعكس
    /// فورًا)، وطباعة مباشرة على الطابعة المختارة من طابعات النظام
    /// عبر PrintQueue/PrintTicket وXpsDocumentWriter — بلا أي تطبيق
    /// خارجي أو اقتران PDF — وحفظ PDF (بكاتب مخصص إن مرّره المستدعي
    /// كإيصال A4، وإلا نواة التصدير) أو HTML/Excel عبر ExportService.
    /// التدقيق: الطباعة تُسجَّل هنا نجاحًا وفشلًا باسم الطابعة والنسخ،
    /// والحفظ يسجّله ExportService، وعند الكاتب المخصص تُسجّله النافذة.
    /// الإلغاء بلا أي أثر، وغياب الطابعات لا يعطّل الحفظ.
    /// </summary>
    public partial class PrintPreviewWindow : Window
    {
        private readonly ReportDocument _document;
        private readonly ExportAuditContext _printAuditContext;
        private readonly ExportAuditContext _saveAuditContext;
        private readonly Func<PrintColorMode, FlowDocument> _previewBuilder;
        private readonly Func<PrintColorMode, string, Task>? _customPdfSave;
        private readonly string? _initialSaveDirectory;
        private readonly string? _suggestedSaveBaseName;
        private bool _ready;
        private bool _busy;
        private bool _previewFailed;

        /// <param name="document">مستند النواة: لاسم الملف المقترح وحفظ HTML/Excel وPDF غير المخصص.</param>
        /// <param name="printAuditContext">سياق تدقيق فعل الطباعة (Print أو ReceiptPrint).</param>
        /// <param name="saveAuditContext">سياق تدقيق فعل الحفظ (Export أو ReceiptSave).</param>
        /// <param name="previewBuilder">باني مستند المعاينة/الطباعة حسب وضع الألوان.</param>
        /// <param name="customPdfSave">حفظ PDF مخصص اختياري (وضع الألوان، المسار الكامل).</param>
        /// <param name="title">عنوان النافذة؛ الافتراضي عنوان المستند.</param>
        /// <param name="initialSaveDirectory">مجلد يفتح فيه حوار الحفظ
        /// (مجلد ملف العميل للعقود) بدل المستندات.</param>
        /// <param name="suggestedSaveBaseName">اسم ملف مقترح بلا امتداد
        /// لحفظ PDF/HTML/Excel بدل اسم النواة.</param>
        public PrintPreviewWindow(
            ReportDocument document,
            ExportAuditContext printAuditContext,
            ExportAuditContext saveAuditContext,
            Func<PrintColorMode, FlowDocument> previewBuilder,
            Func<PrintColorMode, string, Task>? customPdfSave = null,
            string? title = null,
            string? initialSaveDirectory = null,
            string? suggestedSaveBaseName = null)
        {
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _printAuditContext = printAuditContext
                ?? throw new ArgumentNullException(nameof(printAuditContext));
            _saveAuditContext = saveAuditContext
                ?? throw new ArgumentNullException(nameof(saveAuditContext));
            _previewBuilder = previewBuilder
                ?? throw new ArgumentNullException(nameof(previewBuilder));
            _customPdfSave = customPdfSave;
            _initialSaveDirectory = initialSaveDirectory;
            _suggestedSaveBaseName = suggestedSaveBaseName;

            InitializeComponent();

            var windowTitle = string.IsNullOrWhiteSpace(title)
                ? document.Header.Title : title.Trim();
            Title = windowTitle;
            WindowTitleText.Text = windowTitle;

            OrientationCombo.Items.Add(new ComboBoxItem
            {
                Content = "عمودي",
                Tag = PrintOrientationChoice.Portrait
            });
            OrientationCombo.Items.Add(new ComboBoxItem
            {
                Content = "أفقي",
                Tag = PrintOrientationChoice.Landscape
            });
            // افتراضي كـPDF: جدول أعرض من 6 أعمدة يفتح أفقيًا حتى
            // لا تنضغط أعمدته عموديًا فتلتف الخلايا وتتمدد الصفوف؛
            // الإيصال/العقد/الكشف الضيق عمودي كما كان، والمستند
            // المضغوط الرأسي (مستخلص مقاول) عمودي دائمًا ولو زادت
            // أعمدته. المستخدم يبدّل الاتجاه في النافذة متى شاء
            // وتنعكس المعاينة فورًا.
            OrientationCombo.SelectedIndex =
                PrintOptions.PreferredOrientation(document)
                    == PrintOrientationChoice.Landscape ? 1 : 0;

            PaperCombo.Items.Add(new ComboBoxItem
            {
                Content = "A4 (210×297 مم)",
                Tag = PrintPaperChoice.A4
            });
            PaperCombo.Items.Add(new ComboBoxItem
            {
                Content = "A5 (148×210 مم)",
                Tag = PrintPaperChoice.A5
            });
            PaperCombo.Items.Add(new ComboBoxItem
            {
                Content = "Letter (8.5×11 بوصة)",
                Tag = PrintPaperChoice.Letter
            });
            PaperCombo.SelectedIndex = 0;

            LoadPrinters();

            OrientationCombo.SelectionChanged += (_, _) => RefreshPreview();
            PaperCombo.SelectionChanged += (_, _) => RefreshPreview();
            ColorRadio.Checked += (_, _) => RefreshPreview();
            GrayscaleRadio.Checked += (_, _) => RefreshPreview();

            // ترقيم الصفحات العربي يتبع العارض: الصفحة الحالية
            // والعدد الكلي كلما اكتمل التصفيح أو تنقّل المستخدم.
            var pageDescriptor = DependencyPropertyDescriptor.FromProperty(
                DocumentViewerBase.MasterPageNumberProperty,
                typeof(FlowDocumentPageViewer));
            pageDescriptor?.AddValueChanged(PreviewViewer,
                (_, _) => UpdatePageNumberText());
            var countDescriptor = DependencyPropertyDescriptor.FromProperty(
                DocumentViewerBase.PageCountProperty,
                typeof(FlowDocumentPageViewer));
            countDescriptor?.AddValueChanged(PreviewViewer,
                (_, _) => UpdatePageNumberText());

            // صلاحيات: الطباعة والحفظ أفعال مستقلة — تُعطَّل أزرار
            // ما لا يملكه المستخدم (فتح النافذة مباشرة من شاشات
            // العقود/الكشوف لا يتجاوز الحارس)، والفحص الفعلي يعاد
            // عند الضغط نفسه أدناه.
            PrintButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.Print);
            SavePdfButton.IsEnabled = SaveOtherButton.IsEnabled =
                PermissionService.CanCurrentUser(AppPermission.Export);

            _ready = true;
            RefreshPreview();
        }

        // ---------- الخيارات الحالية ----------

        private PrintColorMode SelectedColorMode =>
            GrayscaleRadio.IsChecked == true
                ? PrintColorMode.Grayscale : PrintColorMode.Color;

        private bool IsGrayscale => SelectedColorMode == PrintColorMode.Grayscale;

        private PrintJobOptions CurrentOptions()
        {
            // نسخ غير رقمية تُمرَّر صفرًا فيعطي Validate رسالته العربية.
            int.TryParse(NormalizeDigits(CopiesBox.Text), out var copies);
            return new PrintJobOptions
            {
                PrinterName = (PrinterCombo.SelectedItem as PrinterItem)?.FullName,
                Copies = copies,
                Orientation = SelectedTag(OrientationCombo,
                    PrintOrientationChoice.Portrait),
                Paper = SelectedTag(PaperCombo, PrintPaperChoice.A4),
                FitToPage = FitToPageCheck.IsChecked == true,
                ColorMode = SelectedColorMode
            };
        }

        private static T SelectedTag<T>(ComboBox combo, T fallback)
            => (combo.SelectedItem as ComboBoxItem)?.Tag is T value ? value : fallback;

        // ---------- الطابعات ----------

        /// <summary>طابعة معروضة باسمها ومُعرَّفة باسمها الكامل عند النظام (للطابعات الشبكية).</summary>
        private sealed record PrinterItem(string Name, string FullName)
        {
            public override string ToString() => Name;
        }

        private void LoadPrinters()
        {
            var printers = new List<PrinterItem>();
            string? systemDefault = null;
            try
            {
                using var server = new LocalPrintServer();
                try
                {
                    using var defaultQueue = server.DefaultPrintQueue;
                    systemDefault = defaultQueue?.FullName ?? defaultQueue?.Name;
                }
                catch
                {
                    // لا طابعة افتراضية مضبوطة؛ الاختيار يقع على أول طابعة.
                }
                using var queues = server.GetPrintQueues(
                    new[]
                    {
                        EnumeratedPrintQueueTypes.Local,
                        EnumeratedPrintQueueTypes.Connections
                    });
                foreach (var queue in queues)
                {
                    using (queue)
                    {
                        var fullName = string.IsNullOrWhiteSpace(queue.FullName)
                            ? queue.Name : queue.FullName;
                        if (!string.IsNullOrWhiteSpace(fullName)
                            && printers.All(p => p.FullName != fullName))
                            printers.Add(new PrinterItem(
                                string.IsNullOrWhiteSpace(queue.Name)
                                    ? fullName : queue.Name, fullName));
                    }
                }
            }
            catch
            {
                // خدمة الطباعة غير متاحة: تُعامل كغياب طابعات ويبقى الحفظ.
                printers.Clear();
            }

            foreach (var printer in printers)
                PrinterCombo.Items.Add(printer);

            var chosen = PrintOptions.ChooseDefaultPrinter(
                printers.Select(p => p.FullName).ToList(), systemDefault);
            if (chosen != null)
                PrinterCombo.SelectedItem =
                    printers.First(p => p.FullName == chosen);

            bool hasPrinters = printers.Count > 0;
            PrinterCombo.IsEnabled = hasPrinters;
            NoPrinterText.Visibility = hasPrinters
                ? Visibility.Collapsed : Visibility.Visible;
            PrintButton.IsEnabled = hasPrinters;
        }

        // ---------- المعاينة ----------

        private void RefreshPreview()
        {
            if (!_ready || _busy)
                return;
            try
            {
                var options = CurrentOptions();
                var preview = _previewBuilder(options.ColorMode);
                ApplyPaperSize(preview, options);
                PreviewViewer.Document = preview;
                UpdatePageNumberText();
                _previewFailed = false;
                PrintButton.IsEnabled = PrinterCombo.Items.Count > 0;
                if (string.IsNullOrEmpty(StatusText.Text)
                    || StatusText.Text.StartsWith("تعذّرت معاينة", StringComparison.Ordinal))
                    StatusText.Text = string.Empty;
            }
            catch
            {
                _previewFailed = true;
                PrintButton.IsEnabled = false;
                StatusText.Text =
                    "تعذّرت معاينة المستند. جرّب إغلاق النافذة وإعادة فتحها، " +
                    "وإن استمرت المشكلة فالمستند نفسه يحتاج مراجعة قبل الطباعة.";
            }
        }

        /// <summary>أبعاد صفحة المستند بالمقاس والاتجاه المختارين (DIP).</summary>
        private static (double Width, double Height) PaperSizeDip(PrintJobOptions options)
        {
            var (widthPoints, heightPoints) =
                options.Paper.SizePoints(options.Orientation);
            return (widthPoints * 96.0 / 72.0, heightPoints * 96.0 / 72.0);
        }

        private static void ApplyPaperSize(FlowDocument document, PrintJobOptions options)
        {
            var (width, height) = PaperSizeDip(options);
            document.PageWidth = width;
            document.PageHeight = height;
            // عمود محتوى واحد بعرض منطقة الصفحة تمامًا وبلا مرونة
            // أو فجوة أعمدة: بغير ذلك قد يعيد المحرك توزيع المحتوى
            // على عمودين ضيقين (خصوصًا أفقيًا) فتنضغط الجداول
            // وتلتف خلاياها وتتمدد صفوفها رأسيًا.
            document.ColumnWidth = Math.Max(100,
                width - document.PagePadding.Left - document.PagePadding.Right);
            document.IsColumnWidthFlexible = false;
            document.ColumnGap = 0;
        }

        /// <summary>
        /// ترقيم «صفحة X من Y» العربي من حالة العارض، بقيم لا
        /// تنقلب أبدًا (الكلية لا تقل عن الحالية أثناء اكتمال
        /// التصفيح الخلفي للمستندات الطويلة).
        /// </summary>
        private void UpdatePageNumberText()
        {
            PageNumberText.Text = PrintOptions.PageNumberText(
                PreviewViewer.MasterPageNumber, PreviewViewer.PageCount);
        }

        // ---------- الطباعة المباشرة ----------

        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_busy || _previewFailed)
                    return;
                if (!PermissionService.RequireOrWarn(AppPermission.Print, this))
                    return;
                var options = CurrentOptions();
                var errors = options.Validate();
                if (errors.Count > 0)
                {
                    ShowError(string.Join("\n", errors));
                    return;
                }

                SetBusy(true, $"جارٍ إرسال المستند إلى الطابعة «{options.PrinterName}»...");
                try
                {
                    // فرصة لرسم حالة الانشغال قبل الإرسال المتزامن للطابعة.
                    await Task.Yield();
                    PrintDirect(options);
                    ExportAuditRecorder.TryRecord(_printAuditContext,
                        ExportAuditOutcome.Success, "طباعة مباشرة",
                        options.PrinterName!, copies: options.Copies);
                    StatusText.Text =
                        $"أُرسل المستند إلى الطابعة «{options.PrinterName}» " +
                        $"({options.Copies} {(options.Copies == 1 ? "نسخة" : "نسخ")}). " +
                        "يمكنك الحفظ أيضًا أو الإلغاء للإغلاق.";
                }
                catch (Exception ex)
                {
                    ExportAuditRecorder.TryRecord(_printAuditContext,
                        ExportAuditOutcome.Failure, "طباعة مباشرة",
                        options.PrinterName ?? string.Empty,
                        copies: options.Copies, error: ex.Message);
                    ShowError("تعذّرت الطباعة. " + FriendlyPrintReason(ex));
                }
                finally
                {
                    SetBusy(false);
                }
            }
            catch (Exception ex)
            {
                ShowError(ArabicError.Format("تجهيز الطباعة", ex.InnerException ?? ex));
            }
            finally
            {
                if (_busy) SetBusy(false);
            }
        }

        /// <summary>
        /// إرسال مباشر للطابعة المختارة: تذكرة بالنسخ والألوان
        /// والاتجاه والمقاس تُتحقق منها الطابعة نفسها، والمستند
        /// يُكتب XPS إلى قائمتها. إن لم تقبل الطابعة عدد النسخ في
        /// التذكرة يُرسل الباقي مهمات متتالية حتى يكتمل العدد.
        /// </summary>
        private void PrintDirect(PrintJobOptions options)
        {
            using var server = new LocalPrintServer();
            using var queue = server.GetPrintQueue(options.PrinterName);

            var baseTicket = queue.DefaultPrintTicket ?? new PrintTicket();
            var delta = baseTicket.Clone();
            delta.CopyCount = options.Copies;
            delta.OutputColor = options.ColorMode == PrintColorMode.Grayscale
                ? OutputColor.Grayscale : OutputColor.Color;
            delta.PageOrientation = options.Orientation
                    == PrintOrientationChoice.Landscape
                ? PageOrientation.Landscape : PageOrientation.Portrait;
            delta.PageMediaSize = new PageMediaSize(options.Paper switch
            {
                PrintPaperChoice.A5 => PageMediaSizeName.ISOA5,
                PrintPaperChoice.Letter => PageMediaSizeName.NorthAmericaLetter,
                _ => PageMediaSizeName.ISOA4
            });

            var validated = queue
                .MergeAndValidatePrintTicket(baseTicket, delta)
                .ValidatedPrintTicket ?? delta;

            int perJob = validated.CopyCount ?? 1;
            if (perJob < 1) perJob = 1;
            int remaining = options.Copies;
            while (remaining > 0)
            {
                var ticket = validated.Clone();
                int thisJob = Math.Min(perJob, remaining);
                ticket.CopyCount = thisJob;

                var document = _previewBuilder(options.ColorMode);
                ApplyPaperSize(document, options);
                var paginator = BuildPaginator(document, queue, ticket, options);

                var writer = PrintQueue.CreateXpsDocumentWriter(queue);
                writer.Write(paginator, ticket);
                remaining -= thisJob;
            }
        }

        /// <summary>
        /// مُصفِّح بمقاس الورقة الفعلي للطابعة؛ عند الملاءمة يُصغَّر
        /// المحتوى داخل منطقة الطباعة الفعلية (داخل هوامش الطابعة)
        /// ويُمركز فيها، وبدونها يخرج بمقاسه الطبيعي.
        /// </summary>
        private static DocumentPaginator BuildPaginator(FlowDocument document,
            PrintQueue queue, PrintTicket ticket, PrintJobOptions options)
        {
            var (docWidth, docHeight) = PaperSizeDip(options);
            double mediaWidth = docWidth, mediaHeight = docHeight;
            double originX = 0, originY = 0;
            double imageableWidth = docWidth, imageableHeight = docHeight;
            try
            {
                // مقاس الورقة من التذكرة (أبعاده عمودية الأساس فتُبدَّل
                // عند الأفقي)، ومنطقة الطباعة الفعلية من قدرات الطابعة:
                // Origin إزاحة الهامش وExtent أبعاد المنطقة القابلة
                // للطباعة داخل الورقة، بالاتجاه المختار.
                if (ticket.PageMediaSize is { Width: > 0, Height: > 0 } media)
                {
                    mediaWidth = media.Width!.Value;
                    mediaHeight = media.Height!.Value;
                    if (options.Orientation == PrintOrientationChoice.Landscape
                        && mediaWidth < mediaHeight)
                        (mediaWidth, mediaHeight) = (mediaHeight, mediaWidth);
                }
                var area = queue.GetPrintCapabilities(ticket).PageImageableArea;
                if (area != null && area.ExtentWidth > 0 && area.ExtentHeight > 0)
                {
                    originX = area.OriginWidth;
                    originY = area.OriginHeight;
                    imageableWidth = area.ExtentWidth;
                    imageableHeight = area.ExtentHeight;
                }
            }
            catch
            {
                // قدرات الطابعة غير مقروءة: المقاس المختار كما هو.
            }

            double scale = 1, offsetX = (mediaWidth - docWidth) / 2,
                offsetY = (mediaHeight - docHeight) / 2;
            if (options.FitToPage && imageableWidth > 0 && imageableHeight > 0)
            {
                scale = Math.Min(imageableWidth / docWidth,
                    imageableHeight / docHeight);
                offsetX = originX + (imageableWidth - docWidth * scale) / 2;
                offsetY = originY + (imageableHeight - docHeight * scale) / 2;
            }

            var inner = ((IDocumentPaginatorSource)document).DocumentPaginator;
            inner.PageSize = new Size(docWidth, docHeight);
            // تصفيح كامل قبل الإرسال: بغيره يعلن المصفّح الديناميكي
            // عددًا كليًا ناقصًا لحظيًا (صفحة واحدة) بينما ينتج
            // صفحات أكثر، فيظهر الترقيم «3 من 1» عند الطابعة/XPS.
            inner.ComputePageCount();
            return new TransformedPaginator(inner,
                new Size(mediaWidth, mediaHeight), scale, offsetX, offsetY);
        }

        /// <summary>مُصفِّح يحوّل كل صفحة بمقياس وإزاحة ثابتين داخل مقاس الورقة.</summary>
        private sealed class TransformedPaginator : DocumentPaginator
        {
            private readonly DocumentPaginator _inner;
            private readonly Size _pageSize;
            private readonly double _scale;
            private readonly double _offsetX;
            private readonly double _offsetY;

            public TransformedPaginator(DocumentPaginator inner, Size pageSize,
                double scale, double offsetX, double offsetY)
            {
                _inner = inner;
                _pageSize = pageSize;
                _scale = scale;
                _offsetX = offsetX;
                _offsetY = offsetY;
                _inner.PagesChanged += (_, e) => OnPagesChanged(e);
            }

            public override bool IsPageCountValid => _inner.IsPageCountValid;
            public override int PageCount => _inner.PageCount;
            public override IDocumentPaginatorSource Source => _inner.Source;

            public override Size PageSize
            {
                get => _pageSize;
                set { /* مقاس الورقة ثابت من تذكرة الطابعة */ }
            }

            public override void ComputePageCount() => _inner.ComputePageCount();

            public override DocumentPage GetPage(int pageNumber)
            {
                var page = _inner.GetPage(pageNumber);
                var container = new ContainerVisual();
                if (page.Visual != null)
                    container.Children.Add(page.Visual);
                var transform = new TransformGroup();
                transform.Children.Add(new ScaleTransform(_scale, _scale));
                transform.Children.Add(new TranslateTransform(_offsetX, _offsetY));
                container.Transform = transform;
                var rect = new Rect(_pageSize);
                return new DocumentPage(container, _pageSize, rect, rect);
            }
        }

        // ---------- الحفظ ----------

        private async void SavePdfButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_busy)
                    return;
                // يشمل الكاتب المخصص (عقد/إيصال) الذي لا يمر بـExportService
                if (!PermissionService.RequireOrWarn(AppPermission.Export, this))
                    return;
                var service = new ExportService(grayscale: IsGrayscale);
                var path = ChooseSavePath("حفظ نسخة PDF",
                    "ملف PDF (*.pdf)|*.pdf", "pdf",
                    SuggestedName(service, ExportFormat.Pdf, "pdf"));
                if (path == null)
                    return; // إلغاء حوار الحفظ بلا أثر ولا تسجيل.
                path = Path.ChangeExtension(path, "pdf");

                if (_customPdfSave != null)
                {
                    SetBusy(true, "جارٍ حفظ نسخة PDF...");
                    try
                    {
                        await _customPdfSave(SelectedColorMode, path);
                        ExportAuditRecorder.TryRecord(_saveAuditContext,
                            ExportAuditOutcome.Success, ExportFormat.Pdf.ToString(), path);
                        StatusText.Text = $"حُفظت نسخة PDF في:\n{path}";
                    }
                    catch (Exception ex)
                    {
                        ExportAuditRecorder.TryRecord(_saveAuditContext,
                            ExportAuditOutcome.Failure, ExportFormat.Pdf.ToString(), path,
                            error: ex.Message);
                        ShowError("تعذّر حفظ نسخة PDF. " + FriendlySaveReason(ex));
                    }
                    finally
                    {
                        SetBusy(false);
                    }
                    return;
                }

                await SaveViaExportServiceAsync(service, ExportFormat.Pdf, path);
            }
            catch (Exception ex)
            {
                ShowError(ArabicError.Format("تجهيز حفظ نسخة PDF", ex.InnerException ?? ex));
            }
            finally
            {
                if (_busy) SetBusy(false);
            }
        }

        private void SaveOtherButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            var menu = SaveOtherButton.ContextMenu;
            if (menu == null)
                return;
            menu.PlacementTarget = SaveOtherButton;
            menu.IsOpen = true;
        }

        private async void SaveOtherFormat_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_busy)
                    return;
                if (!PermissionService.RequireOrWarn(AppPermission.Export, this))
                    return;
                var format = (sender as MenuItem)?.Tag as string == "Excel"
                    ? ExportFormat.Excel : ExportFormat.Html;
                var service = new ExportService(grayscale: IsGrayscale);
                var (filter, extension) = format == ExportFormat.Excel
                    ? ("ملف Excel (*.xlsx)|*.xlsx", "xlsx")
                    : ("صفحة HTML (*.html)|*.html", "html");
                var path = ChooseSavePath("حفظ بتنسيق آخر", filter, extension,
                    SuggestedName(service, format, extension));
                if (path == null)
                    return;
                await SaveViaExportServiceAsync(service, format, path);
            }
            catch (Exception ex)
            {
                ShowError(ArabicError.Format("تجهيز حفظ المستند", ex.InnerException ?? ex));
            }
            finally
            {
                if (_busy) SetBusy(false);
            }
        }

        /// <summary>حفظ عبر النواة: هي تولّد ذريًا وتسجّل التدقيق بنفسها.</summary>
        private async Task SaveViaExportServiceAsync(ExportService service,
            ExportFormat format, string path)
        {
            SetBusy(true, "جارٍ حفظ الملف...");
            try
            {
                var result = await service.GenerateAsync(_document, format, path,
                    auditContext: _saveAuditContext);
                if (result.Success)
                    StatusText.Text = $"حُفظ الملف في:\n{result.FilePath}";
                else if (!result.Cancelled)
                    ShowError(result.ErrorMessage
                        ?? "تعذّر حفظ الملف. اختر مجلدًا آخر وحاول مجددًا.");
            }
            catch (Exception ex)
            {
                // GenerateAsync يعيد الفشل نتيجةً عادة؛ هذا احتياط أخير.
                ShowError("تعذّر حفظ الملف. " + FriendlySaveReason(ex));
            }
            finally
            {
                SetBusy(false);
            }
        }

        private string SuggestedName(ExportService service,
            ExportFormat format, string extension) =>
            string.IsNullOrWhiteSpace(_suggestedSaveBaseName)
                ? service.BuildFileName(_document, format)
                : $"{_suggestedSaveBaseName}.{extension}";

        private string? ChooseSavePath(string title, string filter,
            string extension, string suggestedName)
        {
            var dialog = new SaveFileDialog
            {
                Title = title,
                Filter = filter,
                DefaultExt = extension,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = suggestedName,
                InitialDirectory =
                    !string.IsNullOrWhiteSpace(_initialSaveDirectory) &&
                    Directory.Exists(_initialSaveDirectory)
                        ? _initialSaveDirectory
                        : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        /// <summary>قبول الأرقام العربية (٠-٩) والفارسية في عدد النسخ.</summary>
        private static string NormalizeDigits(string? text) =>
            ArabicTextNormalizer.NormalizeDigits(text?.Trim());

        private void ZoomInButton_Click(object sender, RoutedEventArgs e)
            => PreviewViewer.Zoom = Math.Min(300, PreviewViewer.Zoom * 1.25);

        private void ZoomOutButton_Click(object sender, RoutedEventArgs e)
            => PreviewViewer.Zoom = Math.Max(20, PreviewViewer.Zoom / 1.25);

        private void ZoomFitButton_Click(object sender, RoutedEventArgs e)
        {
            if (PreviewViewer.Document is not FlowDocument document
                || PreviewViewer.ActualHeight <= 0)
                return;
            double fit = PreviewViewer.ActualHeight
                / document.PageHeight * 100;
            PreviewViewer.Zoom = Math.Clamp(fit, 20, 300);
        }

        // ---------- إلغاء وحالة وأخطاء ----------

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            DialogResult = false;
            Close();
        }

        private void SetBusy(bool busy, string? status = null)
        {
            _busy = busy;
            PrintButton.IsEnabled = !busy && !_previewFailed
                && PrinterCombo.Items.Count > 0;
            SavePdfButton.IsEnabled = !busy;
            SaveOtherButton.IsEnabled = !busy;
            CancelButton.IsEnabled = !busy;
            PrinterCombo.IsEnabled = !busy && PrinterCombo.Items.Count > 0;
            CopiesBox.IsEnabled = !busy;
            OrientationCombo.IsEnabled = !busy;
            PaperCombo.IsEnabled = !busy;
            FitToPageCheck.IsEnabled = !busy;
            ColorRadio.IsEnabled = !busy;
            GrayscaleRadio.IsEnabled = !busy;
            if (status != null)
                StatusText.Text = status;
        }

        private void ShowError(string message)
        {
            StatusText.Text = message;
            MessageBox.Show(this, message, Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>تلخيص عربي لسبب فشل الطباعة دون رسائل نظام خام.</summary>
        private static string FriendlyPrintReason(Exception ex) => ex switch
        {
            PrintSystemException =>
                "تعذّر الوصول إلى الطابعة المختارة أو خدمة الطباعة في النظام — " +
                "تأكد أن الطابعة موصلة ومشغّلة ثم حاول مجددًا، أو اختر طابعة أخرى.",
            UnauthorizedAccessException =>
                "لا توجد صلاحية لاستخدام هذه الطابعة — جرّب طابعة أخرى أو راجع مسؤول الجهاز.",
            InvalidOperationException =>
                "الطابعة المختارة غير جاهزة لاستقبال مهمة طباعة الآن — " +
                "تأكد من الورق والحبر وعدم وجود مهمة عالقة ثم حاول مجددًا.",
            _ =>
                "حدث خطأ غير متوقع أثناء الإرسال إلى الطابعة، وسُجّل في سجل التدقيق. " +
                "يمكنك حفظ نسخة PDF وطباعتها لاحقًا."
        };

        /// <summary>تلخيص عربي لسبب فشل الحفظ دون رسائل نظام خام.</summary>
        private static string FriendlySaveReason(Exception ex) => ex switch
        {
            UnauthorizedAccessException =>
                "لا توجد صلاحية كتابة في المجلد المختار — اختر مجلدًا آخر.",
            IOException =>
                "قد يكون الملف مفتوحًا في برنامج آخر أو المجلد غير قابل للكتابة — " +
                "أغلق الملف أو اختر اسمًا آخر وحاول مجددًا.",
            _ =>
                "حدث خطأ غير متوقع أثناء الحفظ، وسُجّل في سجل التدقيق."
        };
    }
}
