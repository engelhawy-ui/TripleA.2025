using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using System.Windows.Controls;
using ClosedXML.Excel;
using System.Data;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Xps.Packaging;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// معاينة ملف قالب معبّأ (Word/Excel): الأصل معاينة حقيقية
    /// مطابقة للمطبوع يصيّرها Office المثبت نفسه XPS
    /// (OfficePreviewService) وتعرضها النافذة، والطباعة على
    /// الطابعة المختارة في النافذة (تُتذكَّر بين الجلسات) عبر
    /// التطبيق المقترن. تعذّر معاينة Office لا يمنع شيئًا:
    /// يُعرض البديل الداخلي التقريبي القديم مع شرح السبب.
    /// </summary>
    public partial class PreviewWindow : Window
    {
        private readonly string _filePath;
        private readonly string? _initialPrinterName;
        private bool _loadingPrinters;
        private bool _previewLoading;
        private bool _fallbackLoaded;
        private XpsDocument? _xpsDocument;
        private string? _xpsPath;

        // العناصر النائبة المعروفة التي عُبّئت قبل المعاينة؛ تُعاد مراجعتها قبل
        // الطباعة/الحفظ حتى لا يخرج ملف أعاد إليه التعديل عنصرًا غير مستبدل
        private readonly IReadOnlyCollection<string>? _knownPlaceholders;

        // مسارات لا يجوز الحفظ فوقها: القوالب الأصلية المضبوطة
        // في الإعدادات والملف المؤقت نفسه
        private readonly IReadOnlyCollection<string> _protectedSavePaths;

        // يُستدعى بعد طباعة/حفظ فعلي ناجح فقط (لا عند فتح
        // المعاينة أو إغلاقها بلا إخراج) — لتثبيت لقطة التكلفة.
        private readonly Action? _onActualOutput;

        // بصمة الملف المؤقت عند فتح المعاينة، لمعرفة إن عدّله المستخدم في Word/Excel
        private readonly string? _initialFingerprint;
        private volatile bool _windowClosed;
        // حارس انشغال الطباعة: الإرسال للطابعة عبر Office قد يطول،
        // فلا نقر مزدوج يرسل نسخًا إضافية ولا واجهة مجمّدة
        private bool _printing;
        private bool _keptForUser;
        private DateTime? _editLaunchedAtUtc;

        public PreviewWindow(
            string filePath,
            string? displayName = null,
            IReadOnlyCollection<string>? knownPlaceholders = null,
            string? printerName = null,
            IReadOnlyCollection<string>? protectedSavePaths = null,
            Action? onActualOutput = null)
        {
            InitializeComponent();
            _filePath = filePath;
            _knownPlaceholders = knownPlaceholders;
            _initialPrinterName = printerName;
            _onActualOutput = onActualOutput;
            _protectedSavePaths = (protectedSavePaths ?? Array.Empty<string>())
                .Append(filePath).ToList();

            // اسم القالب والعميل ظاهران في عنوان المعاينة وترويستها
            if (!string.IsNullOrWhiteSpace(displayName))
            {
                Title = $"معاينة الملف — {displayName}";
                HeaderTextBlock.Text = $"معاينة: {displayName}";
            }
            _initialFingerprint = ComputeFingerprint();
            Closed += (_, _) => _windowClosed = true;

            LoadPrinters();

            // المعاينة الحقيقية عبر Office بعد ظهور النافذة حتى لا
            // تتجمد الواجهة أثناء تصدير XPS؛ البديل الداخلي يُحمَّل
            // فقط إن تعذّرت
            Loaded += async (_, _) => await RefreshOfficePreviewAsync();

            // فحص دوري لتنظيف الملف المؤقت — لا يحذف أبدًا أثناء فتح المعاينة
            // أو إن كان الملف مفتوحًا للتعديل/معدّلًا (انظر ScheduleTempCleanupCheck)
            ScheduleTempCleanupCheck();
        }

        // ---------- الطابعة المختارة ----------

        private string? SelectedPrinterName =>
            (PrinterComboBox.SelectedItem as TemplatePrinter)?.FullName;

        private void LoadPrinters()
        {
            var (printers, systemDefault) = TemplatePrinterService.ListPrinters();
            _loadingPrinters = true;
            try
            {
                PrinterComboBox.ItemsSource = printers;
                // اختيار شاشة الملفات أولًا، ثم آخر اختيار محفوظ،
                // ثم افتراضية النظام
                string? chosen = TemplatePrinterService.ChooseInitialPrinter(
                    printers.Select(p => p.FullName).ToList(),
                    !string.IsNullOrWhiteSpace(_initialPrinterName)
                        ? _initialPrinterName
                        : TemplatePrinterService.RememberedPrinterName(),
                    systemDefault);
                PrinterComboBox.SelectedItem = chosen == null
                    ? null
                    : printers.FirstOrDefault(p => p.FullName == chosen);
            }
            finally
            {
                _loadingPrinters = false;
            }
            PrinterComboBox.IsEnabled = printers.Count > 0;
        }

        private void PrinterComboBox_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loadingPrinters) return;
            TemplatePrinterService.RememberPrinterName(SelectedPrinterName);
        }

        // ---------- المعاينة الحقيقية عبر Office ----------

        private async void RefreshPreviewButton_Click(
            object sender, RoutedEventArgs e) =>
            await RefreshOfficePreviewAsync();

        private async Task RefreshOfficePreviewAsync()
        {
            if (_previewLoading || _windowClosed)
                return;
            _previewLoading = true;
            RefreshPreviewButton.IsEnabled = false;
            PreviewStatusTextBlock.Text =
                "جارٍ تجهيز معاينة مطابقة للمطبوع عبر Office المثبت...";
            try
            {
                var (ok, xpsPath, error) = await Task.Run(() =>
                {
                    bool success = OfficePreviewService.TryExportToXps(
                        _filePath, out string? path, out string? message);
                    return (success, path, message);
                });
                if (_windowClosed)
                {
                    DeleteXpsFile(xpsPath);
                    return;
                }

                if (ok && xpsPath != null && TryShowXps(xpsPath))
                {
                    PreviewStatusTextBlock.Text =
                        "معاينة كما ستُطبع تمامًا، صيّرها Office المثبت نفسه من آخر نسخة محفوظة. " +
                        "إن عدّلت في Word/Excel فاحفظ ثم اضغط «تحديث المعاينة».";
                    return;
                }

                DeleteXpsFile(xpsPath);
                if (_xpsDocument != null)
                {
                    // تحديث فاشل لا يمحو معاينة صالحة معروضة
                    PreviewStatusTextBlock.Text =
                        (error ?? "تعذّر تحديث المعاينة عبر Office.") +
                        " المعاينة المعروضة من آخر تجهيز ناجح.";
                    return;
                }

                PreviewStatusTextBlock.Text =
                    (error ?? "تعذّرت المعاينة عبر Office.") +
                    " يُعرض بديل داخلي تقريبي لا يطابق المطبوع بالضرورة، " +
                    "والطباعة نفسها تبقى عبر Office.";
                LoadFallbackPreview();
            }
            finally
            {
                _previewLoading = false;
                if (!_windowClosed)
                    RefreshPreviewButton.IsEnabled = true;
            }
        }

        private bool TryShowXps(string xpsPath)
        {
            XpsDocument? document = null;
            try
            {
                document = new XpsDocument(xpsPath, FileAccess.Read);
                var sequence = document.GetFixedDocumentSequence();
                if (sequence == null)
                {
                    document.Close();
                    return false;
                }
                CloseXpsPreview();
                _xpsDocument = document;
                _xpsPath = xpsPath;
                OfficePreviewViewer.Document = sequence;
                OfficePreviewViewer.Visibility = Visibility.Visible;
                FallbackPreviewScroll.Visibility = Visibility.Collapsed;
                return true;
            }
            catch
            {
                try { document?.Close(); }
                catch { /* عرض فاشل لا يبطل شيئًا */ }
                return false;
            }
        }

        private void CloseXpsPreview()
        {
            try { _xpsDocument?.Close(); }
            catch { /* إغلاق عرض لا يبطل شيئًا */ }
            _xpsDocument = null;
            DeleteXpsFile(_xpsPath);
            _xpsPath = null;
        }

        private static void DeleteXpsFile(string? path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // مؤقت يتيم في مجلد النظام لا يضر
            }
        }

        /// <summary>البديل الداخلي القديم عند تعذر معاينة Office.</summary>
        private void LoadFallbackPreview()
        {
            if (_fallbackLoaded)
                return;
            _fallbackLoaded = true;
            OfficePreviewViewer.Visibility = Visibility.Collapsed;
            FallbackPreviewScroll.Visibility = Visibility.Visible;

            if (Path.GetExtension(_filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(_filePath).Equals(".doc", StringComparison.OrdinalIgnoreCase))
            {
                var infoText = new TextBlock
                {
                    Text = "📄 هذا ملف Word — تعذّرت معاينته عبر Office كما هو موضح أعلاه.\nاستخدم «طباعة الملف» للطباعة أو «تعديل الملف» لفتحه في Word أو «حفظ الملف» لحفظ نسخة.",
                    FontSize = 16,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(20)
                };
                PrintPreviewContainer.Children.Add(infoText);
            }
            else
            {
                LoadExcelData();
            }
        }

        /// <summary>بصمة الملف (الحجم + وقت التعديل + تجزئة المحتوى)، أو null عند تعذّر قراءته.</summary>
        private string? ComputeFingerprint()
        {
            try
            {
                var info = new FileInfo(_filePath);
                if (!info.Exists) return null;
                using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sha = SHA256.Create();
                return $"{info.Length}|{info.LastWriteTimeUtc.Ticks}|{Convert.ToHexString(sha.ComputeHash(stream))}";
            }
            catch (Exception)
            {
                // تعذّر حساب البصمة يُعامل لاحقًا كتعديل محتمل: الأأمن عدم الحذف
                return null;
            }
        }

        private bool IsModifiedSincePreview()
        {
            if (!File.Exists(_filePath)) return false;
            string? current = ComputeFingerprint();
            return _initialFingerprint == null || current == null || current != _initialFingerprint;
        }

        /// <summary>
        /// هل الملف مفتوح الآن في Word/Excel؟ يُفحص ملف المالك (~$…) وقفل الملف نفسه.
        /// عند تعذّر الفحص نعتبره مفتوحًا حتى لا نحذف ملفًا قيد التحرير.
        /// </summary>
        private bool IsOpenInOfficeOrLocked()
        {
            try
            {
                string? directory = Path.GetDirectoryName(_filePath);
                string nameWithoutExtension = Path.GetFileNameWithoutExtension(_filePath);
                int separatorIndex = nameWithoutExtension.LastIndexOf('_');
                string uniquePart = separatorIndex >= 0
                    ? nameWithoutExtension[(separatorIndex + 1)..]
                    : nameWithoutExtension;
                if (!string.IsNullOrEmpty(directory) && uniquePart.Length >= 8 &&
                    Directory.EnumerateFiles(directory, "~$*" + uniquePart + "*").Any())
                    return true;
            }
            catch (Exception)
            {
                return true;
            }

            try
            {
                using var probe = new FileStream(_filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return false;
            }
            catch (IOException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>
        /// تنظيف مؤجّل للملف المؤقت: لا حذف والمعاينة مفتوحة، ولا حذف لملف
        /// مفتوح للتعديل أو معدّل، ولا حذف لملف أُبقي عمدًا وأُعلم المستخدم بمكانه.
        /// </summary>
        private void ScheduleTempCleanupCheck()
        {
            Task.Delay(TimeSpan.FromMinutes(15)).ContinueWith(_ =>
            {
                if (!_windowClosed)
                {
                    ScheduleTempCleanupCheck();
                    return;
                }
                if (_keptForUser) return;

                try
                {
                    if (File.Exists(_filePath) && !IsModifiedSincePreview() && !IsOpenInOfficeOrLocked())
                        File.Delete(_filePath);
                }
                catch (Exception)
                {
                    // يبقى الملف في مجلد المؤقتات؛ إغلاق المعاينة هو موضع إعلام المستخدم
                }
            });
        }

        /// <summary>
        /// تقرأ البيانات من ملف الإكسل وتقوم بإنشاء عناصر واجهة المستخدم ديناميكيًا لعرضها.
        /// </summary>
        private void LoadExcelData()
        {
            // التحقق من وجود الملف
            if (!File.Exists(_filePath))
            {
                MessageBox.Show("الملف المحدد غير موجود.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                // استخدام LoadOptions لتجنب مشاكل المراجب الخارجية
                using (var workbook = new XLWorkbook(_filePath, new LoadOptions { RecalculateAllFormulas = false }))
                {
                    // الحصول على ورقة العمل الأولى
                    var worksheet = workbook.Worksheet(1);

                    // الحصول على نطاق الخلايا المستخدمة
                    var usedRange = worksheet.RangeUsed();
                    if (usedRange == null)
                    {
                        PrintPreviewContainer.Children.Add(new TextBlock
                        {
                            Text = "الملف فارغ — لا توجد بيانات للعرض.",
                            FontSize = 16,
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(20)
                        });
                        return;
                    }

                    // مسح أي محتوى سابق من الـ StackPanel
                    PrintPreviewContainer.Children.Clear();

                    // إضافة البيانات كـ TextBlocks
                    // Iterate through each row in the used range
                    foreach (var row in usedRange.Rows())
                    {
                        var rowPanel = new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Margin = new Thickness(0, 5, 0, 5) // هوامش بين الصفوف
                        };

                        // Iterate through each cell in the current row
                        foreach (var cell in row.Cells())
                        {
                            var textBlock = new TextBlock
                            {
                                Text = cell.GetFormattedString(),
                                Margin = new Thickness(0, 0, 20, 0), // هوامش بين الخلايا
                                FontSize = (cell.Address.RowNumber == 1) ? 16 : 14, // حجم خط أكبر للصف الأول (العناوين)
                                FontWeight = (cell.Address.RowNumber == 1) ? FontWeights.Bold : FontWeights.Normal // جعل الصف الأول بخط عريض
                            };

                            rowPanel.Children.Add(textBlock);
                        }

                        // إضافة صف TextBlocks إلى الـ StackPanel الرئيسي
                        PrintPreviewContainer.Children.Add(rowPanel);
                    }
                }
            }
            catch (Exception ex) when (ex.Message.Contains("References from other files"))
            {
                // معالجة خاصة لملفات Excel التي تحتوي على مراجب خارجية
                PrintPreviewContainer.Children.Clear();
                
                var infoText = new TextBlock
                {
                    Text = "⚠️ هذا الملف يحتوي على مراجب خارجية غير مدعومة للمعاينة",
                    FontSize = 18,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Colors.Orange),
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 20, 0, 20)
                };
                PrintPreviewContainer.Children.Add(infoText);

                var hintText = new TextBlock
                {
                    Text = "يمكنك:\n1. استخدام زر 'طباعة الملف' للطباعة مباشرة\n2. استخدام زر 'تعديل الملف' لفتحه في Excel\n3. استخدام زر 'حفظ الملف' لحفظه في مكان آخر",
                    FontSize = 14,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 10, 0, 20)
                };
                PrintPreviewContainer.Children.Add(hintText);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ArabicError.Format("تحميل الملف للعرض", ex) +
                    "\n\nقد يحتوي الملف على مراجب خارجية غير مدعومة.\nيمكنك تجربة طباعة الملف مباشرة بدلاً من المعاينة.",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                // لا تغلق النافذة، دع المستخدم يقرر
            }
        }

        /// <summary>
        /// إعادة فحص العناصر النائبة المعروفة قبل الطباعة/الحفظ من المعاينة:
        /// الملف عُبّئ وفُحص قبل فتح المعاينة، لكن المستخدم قد يعدّله في
        /// Word/Excel ويعيد عنصرًا نائبًا؛ عندها يُمنع الإخراج. وتعذّر قراءة
        /// الملف للفحص يمنع الإخراج أيضًا بدل التجاوز الصامت.
        /// </summary>
        private bool EnsureNoKnownPlaceholders(string actionArabic)
        {
            List<string> remaining;
            List<ClientTemplateFiles.UnsupportedPlaceholder> unsupported;
            try
            {
                remaining = _knownPlaceholders == null || _knownPlaceholders.Count == 0
                    ? new List<string>()
                    : ClientTemplateFiles.FindKnownPlaceholders(_filePath, _knownPlaceholders);
                // عنصر في موضع لا يُعبَّأ (صيغة/تعليق/شكل/مخطط)
                // يمنع الإخراج ولو لم يكن معروفًا في الخريطة
                unsupported = ClientTemplateFiles.FindUnsupportedPlaceholders(_filePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ArabicError.Format($"فحص الملف قبل {actionArabic}", ex) +
                    "\n\nأغلق الملف في Word/Excel إن كان مفتوحًا للتعديل ثم حاول مجددًا. " +
                    $"لم تتم {actionArabic}.",
                    "فحص الملف", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (remaining.Count == 0 && unsupported.Count == 0) return true;

            var lines = remaining.Take(10).Select(p => $"• {p}").ToList();
            lines.AddRange(unsupported.Take(10)
                .Select(f => $"• {f.Placeholder} — في {f.Location}"));
            string listed = string.Join("\n", lines);
            MessageBox.Show(
                $"الملف يحتوي عناصر نائبة غير مستبدلة:\n{listed}\n\n" +
                $"استبدلها بقيم حقيقية في Word/Excel أو احذفها، ثم أعد {actionArabic}. " +
                $"لم تتم {actionArabic}.",
                "عناصر نائبة غير مستبدلة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        /// <summary>
        /// يتعامل مع حدث النقر على زر الطباعة.
        /// </summary>
        private async void PrintButton_Click(object sender, RoutedEventArgs e)
        {
            if (_printing) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Print, this))
                return;
            try
            {
                // قراءة عدد النسخ بنفس التحقق الموحّد لكل مسارات الطباعة
                if (!ClientTemplateFiles.TryParseCopies(CopiesTextBox.Text, out int copies))
                {
                    MessageBox.Show(
                        $"الرجاء إدخال عدد نسخ صحيح (بين 1 و{ClientTemplateFiles.MaxCopies}).",
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (!EnsureNoKnownPlaceholders("الطباعة")) return;

                // طباعة نظام موحّدة للوورد والإكسل: الطابعة المختارة
                // في النافذة عبر التطبيق المقترن بالملف (Office نفسه
                // يصيّر القالب)، دون نافذة إعدادات طباعة
                string? printerName = SelectedPrinterName;
                string printerLabel = printerName == null
                    ? "الطابعة الافتراضية" : $"الطابعة «{printerName}»";
                // التقاط قيم الواجهة قبل الخيط الخلفي (Title خاصية
                // واجهة لا تُقرأ من خيط آخر)، والطابعة والنسخ كما اختيرت
                string filePath = _filePath;
                var auditContext = new ExportAuditContext(
                    ExportAuditAction.Print, "قالب عميل", Title);
                _printing = true;
                PrintButton.IsEnabled = false;
                try
                {
                    // الإرسال عبر Office قد ينتظر دقائق: على خيط
                    // خلفي حتى لا تتجمّد الواجهة
                    await Task.Run(() => ShellPrintService.PrintFile(
                        filePath, copies, auditContext, printerName));
                }
                finally
                {
                    _printing = false;
                    PrintButton.IsEnabled = true;
                }
                TemplatePrinterService.RememberPrinterName(printerName);
                _onActualOutput?.Invoke();
                MessageBox.Show(
                    $"تم إرسال {copies} نسخة/نسخ إلى {printerLabel} عبر التطبيق المقترن بهذا النوع من الملفات في النظام، " +
                    "دون فتح نافذة إعدادات الطباعة.",
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(_windowClosed ? null : this,
                    "طباعة الملف", ex, "خطأ في الطباعة");
            }
        }

        /// <summary>
        /// يتعامل مع حدث النقر على زر التعديل.
        /// </summary>
        private void EditButton_Click(object sender, RoutedEventArgs e)
        {
            // فتح القالب في Word/Excel تعديل فعلي خارج البرنامج
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, this))
                return;
            try
            {
                // فتح الملف باستخدام التطبيق الافتراضي (Word/Excel) — نسجّل وقت الفتح
                // حتى لا يُحذف المؤقت إن أُغلقت المعاينة قبل أن يقفل Office الملف
                _editLaunchedAtUtc = DateTime.UtcNow;
                Process.Start(new ProcessStartInfo(_filePath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _editLaunchedAtUtc = null;
                ArabicError.Show(this, "فتح الملف للتعديل", ex);
            }
        }

        /// <summary>
        /// يتعامل مع حدث النقر على زر الحفظ.
        /// </summary>
        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            // حفظ نسخة القالب خارج البرنامج تصدير مباشر لا يمر
            // بـExportService، فحارسه موضعي هنا
            if (!PermissionService.RequireOrWarn(AppPermission.Export, this))
                return;
            try
            {
                if (!EnsureNoKnownPlaceholders("الحفظ")) return;

                // الامتداد يطابق المحتوى دائمًا: فلتر واحد بلا «كل الملفات»،
                // واسم افتراضي يحمل اسم القالب والعميل
                string extension = Path.GetExtension(_filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase)
                    ? ".docx"
                    : ".xlsx";
                SaveFileDialog saveFileDialog = new SaveFileDialog
                {
                    Filter = extension == ".docx"
                        ? "Word Files (*.docx)|*.docx"
                        : "Excel Files (*.xlsx)|*.xlsx",
                    DefaultExt = extension,
                    AddExtension = true,
                    FileName = Path.GetFileName(_filePath)
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    string destination = saveFileDialog.FileName;
                    if (!Path.GetExtension(destination).Equals(extension, StringComparison.OrdinalIgnoreCase))
                        destination = Path.ChangeExtension(destination, extension);

                    // لا كتابة فوق قالب أصلي مضبوط في الإعدادات
                    // ولا فوق الملف المؤقت نفسه — ذلك يدمر القالب
                    // لكل العملاء أو ملف المعاينة الجاري
                    if (ClientTemplateFiles.IsProtectedSaveDestination(
                            destination, _protectedSavePaths))
                    {
                        MessageBox.Show(
                            "لا يمكن الحفظ فوق هذا المسار لأنه قالب أصلي مضبوط في الإعدادات " +
                            "أو الملف المؤقت نفسه.\n\nاختر اسمًا أو مكانًا آخر لنسخة العميل، " +
                            "ثم أعد الحفظ. لم يُحفظ أي ملف ولم يتغير القالب الأصلي.",
                            "مسار محمي", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    // نسخ الملف المؤقت إلى المسار الذي يختاره المستخدم
                    File.Copy(_filePath, destination, true);
                    ExportAuditRecorder.TryRecord(
                        new ExportAuditContext(ExportAuditAction.Export, "قالب عميل", Title),
                        ExportAuditOutcome.Success,
                        extension.TrimStart('.').ToUpperInvariant(), destination);
                    _onActualOutput?.Invoke();
                    MessageBox.Show(
                        $"تم حفظ الملف بنجاح:\n{destination}",
                        "تم الحفظ", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "حفظ الملف", ex);
            }
        }

        /// <summary>
        /// يتعامل مع حدث النقر على زر الإغلاق.
        /// </summary>
        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        /// <summary>
        /// عند إغلاق المعاينة يُحذف الملف المؤقت فقط إن لم يتغير ولم يكن مفتوحًا
        /// في Word/Excel؛ غير ذلك يبقى ويُعلم المستخدم بمكانه حتى لا تضيع تعديلاته.
        /// </summary>
        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            CloseXpsPreview();
            if (!File.Exists(_filePath)) return;

            bool modified = IsModifiedSincePreview();
            bool locked = IsOpenInOfficeOrLocked();
            bool editJustLaunched = _editLaunchedAtUtc.HasValue &&
                DateTime.UtcNow - _editLaunchedAtUtc.Value < TimeSpan.FromSeconds(10);

            if (!modified && !locked && !editJustLaunched)
            {
                try
                {
                    File.Delete(_filePath);
                }
                catch (Exception ex)
                {
                    _keptForUser = true;
                    MessageBox.Show(
                        ArabicError.Format("حذف الملف المؤقت", ex) +
                        $"\n\nيبقى محفوظًا في:\n{_filePath}",
                        "الملف المؤقت", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return;
            }

            _keptForUser = true;
            var reasons = new List<string>();
            if (locked) reasons.Add("ما زال مفتوحًا في Word/Excel");
            else if (editJustLaunched) reasons.Add("قد يكون ما زال يُفتح في Word/Excel");
            if (modified) reasons.Add("تم تعديله بعد فتح المعاينة");

            MessageBox.Show(
                $"لم يُحذف الملف المؤقت لأنه {string.Join(" و", reasons)}، حتى لا تضيع تعديلاتك.\n\n" +
                $"مكانه:\n{_filePath}\n\n" +
                "انسخه إلى مكان دائم إن أردت الاحتفاظ به؛ سيبقى في مجلد الملفات المؤقتة " +
                "حتى تحذفه بنفسك أو ينظّفه النظام.",
                "الملف المؤقت محفوظ", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
