// الاقتراحات والأسئلة السريعة وإرفاق الملفات ولصق الصور.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using SimpleAccountingAppNew.Views;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AIChatPage
    {

        private static readonly string[] CommonQuestions =
        {
            "كم رصيد العملاء؟", "من هم الموردين المدينين؟", "كم في الخزينة الآن؟",
            "كم العقد المنتهية؟", "ما إجمالي الإيرادات هذا الشهر؟", "كم عدد المشاريع النشطة؟",
            "ما إجمالي المصاريف هذا الشهر؟", "كم عدد العملاء الجدد؟", "كم عدد الموظفين؟",
            "ما رصيد كاش؟", "ما رصيد البنك؟", "ما رصيد المحفظة؟", "ما رصيد العهدة؟",
            "كم عدد العملاء؟", "كم عدد الموردين؟", "كم عدد العقود؟",
            "ارصدة الخزينة", "وارد اليوم", "منصرف اليوم", "وارد امس", "منصرف امس"
        };

        private void ShowSuggestions(string text)
        {
            if (_isBusy) { SuggestionsPopup.IsOpen = false; return; }
            if (SuggestionsPopup == null || SuggestionsPanel == null) return;
            if (text.Length < 2)
            {
                SuggestionsPopup.IsOpen = false;
                return;
            }
            var matches = CommonQuestions
                .Where(q => GlobalSearchService.MatchesListQuery(new[] { q }, text))
                .Take(8).ToList();
            if (matches.Count == 0)
            {
                SuggestionsPopup.IsOpen = false;
                return;
            }
            FillSuggestions(matches);
            SuggestionsPopup.IsOpen = true;
        }

        private void FillSuggestions(IEnumerable<string> questions)
        {
            SuggestionsPanel.Children.Clear();
            foreach (var question in questions)
            {
                var button = new Button
                {
                    Content = question,
                    Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush"),
                    Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    BorderBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiBorderBrush"),
                    Padding = new Thickness(12, 7, 12, 7),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                    Cursor = Cursors.Hand
                };
                var captured = question;
                button.Click += (s, e) =>
                {
                    QuestionTextBox.Text = captured;
                    QuestionTextBox.CaretIndex = captured.Length;
                    SuggestionsPopup.IsOpen = false;
                    QuestionTextBox.Focus();
                };
                SuggestionsPanel.Children.Add(button);
            }
        }

        private void QuickQuestionsButton_Click(object sender, RoutedEventArgs e)
        {
            QuickQuestionsBar.Visibility = QuickQuestionsBar.Visibility == Visibility.Visible
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private void QuickQuestion_Click(object sender, RoutedEventArgs e)
        {
            // أثناء تنفيذ سؤال: لا مسح لنص مكتوب ولا إرسال صامت
            // يضيع — الأزرار معطلة أصلًا في SetBusyUi وهذا حارسها.
            if (_isBusy) return;
            if (sender is Button button && button.Tag is string question)
            {
                QuestionTextBox.Text = question;
                _ = SendCurrentAsync();
            }
        }

        /// <summary>
        /// حالة قيد التنفيذ ظاهرة ومانعة: زر الإرسال والأسئلة
        /// السريعة والاقتراحات تُعطَّل حتى تصل الإجابة أو
        /// يُلغى الطلب، فلا ضغط مزدوج ولا سؤال يضيع صامتًا.
        /// </summary>
        private void SetBusyUi(bool busy)
        {
            SendButton.IsEnabled = !busy;
            SendButton.Content = busy ? "قيد التنفيذ…" : "إرسال ➤";
            CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            QuickQuestionsBar.IsEnabled = !busy;
            QuickQuestionsButton.IsEnabled = !busy;
            if (busy) SuggestionsPopup.IsOpen = false;
        }

        private void QuestionTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // لصق صورة أو ملفات من الحافظة
            if (e.Key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                if (Clipboard.ContainsImage())
                {
                    e.Handled = true;
                    PasteImageFromClipboard();
                    return;
                }
                if (Clipboard.ContainsFileDropList())
                {
                    e.Handled = true;
                    AttachFiles(Clipboard.GetFileDropList().Cast<string>());
                    return;
                }
            }

            if (e.Key == Key.Escape)
            {
                SuggestionsPopup.IsOpen = false;
                return;
            }

            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                e.Handled = true;
                SuggestionsPopup.IsOpen = false;
                _ = SendCurrentAsync();
            }
            // Shift+Enter: سطر جديد (AcceptsReturn مفعّلة)
        }

        // ================== المرفقات ==================
        private void UploadImageButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "الصور والمستندات|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif;*.pdf;*.xlsx;*.docx;*.txt;*.csv;*.md" +
                         "|الصور|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif" +
                         "|المستندات|*.pdf;*.xlsx;*.docx;*.txt;*.csv;*.md",
                Title = "اختر صورة أو مستندًا لإرفاقه",
                Multiselect = true
            };
            if (dlg.ShowDialog() == true)
                AttachFiles(dlg.FileNames);
        }

        private void AttachFiles(IEnumerable<string> filePaths)
        {
            var rejected = new List<string>();
            foreach (var path in filePaths)
            {
                if (!File.Exists(path)) continue;
                var ext = Path.GetExtension(path).ToLowerInvariant();
                bool isImage = ImageExtensions.Contains(ext);
                bool isDoc = DocumentExtensions.Contains(ext);
                if (!isImage && !isDoc)
                {
                    rejected.Add($"{Path.GetFileName(path)}: نوع غير مدعوم");
                    continue;
                }
                var size = new FileInfo(path).Length;
                if (size > MaxFileBytes)
                {
                    rejected.Add($"{Path.GetFileName(path)}: أكبر من 15 ميجابايت");
                    continue;
                }
                if (_attachedFiles.Count >= MaxAttachments)
                {
                    rejected.Add($"الحد الأقصى {MaxAttachments} مرفقات في الرسالة الواحدة");
                    break;
                }
                if (_attachedFiles.Sum(f => f.SizeBytes) + size > MaxTotalBytes)
                {
                    rejected.Add($"{Path.GetFileName(path)}: تجاوز إجمالي المرفقات 30 ميجابايت");
                    continue;
                }
                if (_attachedFiles.Any(f => string.Equals(f.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                    continue;

                _attachedFiles.Add(new AttachedFile
                {
                    FilePath = path,
                    FileName = Path.GetFileName(path),
                    FileIcon = GetFileIcon(ext),
                    IsImage = isImage,
                    IsPdf = ext == ".pdf",
                    SizeBytes = size,
                    Thumbnail = isImage ? LoadThumbnail(path) : null
                });
            }

            UpdateAttachedFilesPanel();
            if (rejected.Count > 0)
                AppDialogs.Show("لم تُرفق بعض الملفات:\n• " + string.Join("\n• ", rejected),
                    "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            QuestionTextBox.Focus();
        }

        private static BitmapImage? LoadThumbnail(string path)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 160;
                bitmap.UriSource = new Uri(path);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        private void PasteImageFromClipboard()
        {
            try
            {
                var image = Clipboard.GetImage();
                if (image == null) return;
                var dir = Path.Combine(AiDataDir, "pasted");
                Directory.CreateDirectory(dir);
                var tempPath = Path.Combine(dir, $"صورة-ملصقة-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
                using (var fs = new FileStream(tempPath, FileMode.Create))
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(image));
                    encoder.Save(fs);
                }
                AttachFiles(new[] { tempPath });
            }
            catch (Exception ex)
            {
                AppDialogs.Show(ArabicError.Format("لصق الصورة", ex), "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static string GetFileIcon(string extension) => extension switch
        {
            ".pdf" => "📕",
            ".docx" => "📝",
            ".xlsx" => "📊",
            ".txt" or ".md" => "📃",
            ".csv" => "🧾",
            ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".gif" => "🖼️",
            _ => "📎"
        };

        private void UpdateAttachedFilesPanel()
        {
            AttachedFilesPanel.Items.Clear();
            foreach (var file in _attachedFiles)
                AttachedFilesPanel.Items.Add(file);
            AttachmentsStrip.Visibility = _attachedFiles.Count > 0
                ? Visibility.Visible : Visibility.Collapsed;
            if (_attachedFiles.Count > 0)
            {
                var totalMb = _attachedFiles.Sum(f => f.SizeBytes) / (1024.0 * 1024);
                AttachmentsTitle.Text =
                    $"المرفقات الجاهزة للإرسال: {_attachedFiles.Count} ملف ({totalMb:N1} ميجابايت) — اضغط على المرفق للمعاينة";
            }
        }

        private void RemoveAttachment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is AttachedFile file)
            {
                _attachedFiles.Remove(file);
                UpdateAttachedFilesPanel();
            }
        }

        private void AttachmentChip_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is Border border && border.Tag is AttachedFile file)
                _ = ShowAttachmentPreviewAsync(file);
        }
    }
}
