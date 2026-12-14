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
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Interaction logic for PreviewWindow.xaml
    /// </summary>
    public partial class PreviewWindow : Window
    {
        private readonly string _filePath;

        // العناصر النائبة المعروفة التي عُبّئت قبل المعاينة؛ تُعاد مراجعتها قبل
        // الطباعة/الحفظ حتى لا يخرج ملف أعاد إليه التعديل عنصرًا غير مستبدل
        private readonly IReadOnlyCollection<string>? _knownPlaceholders;

        // بصمة الملف المؤقت عند فتح المعاينة، لمعرفة إن عدّله المستخدم في Word/Excel
        private readonly string? _initialFingerprint;
        private volatile bool _windowClosed;
        private bool _keptForUser;
        private DateTime? _editLaunchedAtUtc;

        public PreviewWindow(
            string filePath,
            string? displayName = null,
            IReadOnlyCollection<string>? knownPlaceholders = null)
        {
            InitializeComponent();
            _filePath = filePath;
            _knownPlaceholders = knownPlaceholders;

            // اسم القالب والعميل ظاهران في عنوان المعاينة وترويستها
            if (!string.IsNullOrWhiteSpace(displayName))
            {
                Title = $"معاينة الملف — {displayName}";
                HeaderTextBlock.Text = $"معاينة: {displayName}";
            }
            _initialFingerprint = ComputeFingerprint();
            Closed += (_, _) => _windowClosed = true;

            // تحميل البيانات وعرضها (Excel فقط؛ ملفات Word تُفتح/تُطبع مباشرة)
            if (Path.GetExtension(_filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(_filePath).Equals(".doc", StringComparison.OrdinalIgnoreCase))
            {
                var infoText = new TextBlock
                {
                    Text = "📄 هذا ملف Word — المعاينة الداخلية للإكسل فقط.\nاستخدم «طباعة الملف» للطباعة أو «تعديل الملف» لفتحه في Word أو «حفظ الملف» لحفظ نسخة.",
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

            // فحص دوري لتنظيف الملف المؤقت — لا يحذف أبدًا أثناء فتح المعاينة
            // أو إن كان الملف مفتوحًا للتعديل/معدّلًا (انظر ScheduleTempCleanupCheck)
            ScheduleTempCleanupCheck();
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
                MessageBox.Show($"حدث خطأ أثناء تحميل الملف للعرض: {ex.Message}\n\nقد يحتوي الملف على مراجب خارجية غير مدعومة.\nيمكنك تجربة طباعة الملف مباشرة بدلاً من المعاينة.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            if (_knownPlaceholders == null || _knownPlaceholders.Count == 0)
                return true;

            List<string> remaining;
            try
            {
                remaining = ClientTemplateFiles.FindKnownPlaceholders(_filePath, _knownPlaceholders);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"تعذّر فحص الملف قبل {actionArabic} ({ex.Message}).\n\n" +
                    "أغلق الملف في Word/Excel إن كان مفتوحًا للتعديل ثم حاول مجددًا. " +
                    $"لم تتم {actionArabic}.",
                    "فحص الملف", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (remaining.Count == 0) return true;

            string listed = string.Join("\n", remaining.Take(10).Select(p => $"• {p}"));
            if (remaining.Count > 10)
                listed += $"\n• … و{remaining.Count - 10} عناصر أخرى";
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
        private void PrintButton_Click(object sender, RoutedEventArgs e)
        {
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

                // طباعة نظام موحّدة للوورد والإكسل: الطابعة الافتراضية عبر
                // التطبيق المقترن بالملف في النظام، دون نافذة إعدادات طباعة
                ShellPrintService.PrintFile(_filePath, copies,
                    new ExportAuditContext(ExportAuditAction.Print, "قالب عميل", Title));
                MessageBox.Show(
                    $"تم إرسال {copies} نسخة/نسخ إلى الطابعة الافتراضية عبر التطبيق المقترن بهذا النوع من الملفات في النظام، " +
                    "دون فتح نافذة إعدادات الطباعة.",
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء محاولة الطباعة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"حدث خطأ أثناء فتح الملف للتعديل: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

                    // نسخ الملف المؤقت إلى المسار الذي يختاره المستخدم
                    File.Copy(_filePath, destination, true);
                    ExportAuditRecorder.TryRecord(
                        new ExportAuditContext(ExportAuditAction.Export, "قالب عميل", Title),
                        ExportAuditOutcome.Success,
                        extension.TrimStart('.').ToUpperInvariant(), destination);
                    MessageBox.Show(
                        $"تم حفظ الملف بنجاح:\n{destination}",
                        "تم الحفظ", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء حفظ الملف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                        $"تعذّر حذف الملف المؤقت ({ex.Message}).\n\nيبقى محفوظًا في:\n{_filePath}",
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
