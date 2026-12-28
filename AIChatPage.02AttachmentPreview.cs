// معاينة المرفقات واستخراج نصها والسحب والإفلات وزرا الإرسال والإلغاء.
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

        /// <summary>معاينة المرفق: صورة بحجم كبير أو نص مستخرج من مستند.</summary>
        private async Task ShowAttachmentPreviewAsync(AttachedFile file)
        {
            var window = new Window
            {
                Title = $"معاينة: {file.FileName}",
                Width = 900,
                Height = 700,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                FlowDirection = FlowDirection.RightToLeft
            };

            var grid = new Grid { Margin = new Thickness(14) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new TextBlock
            {
                Text = $"{file.FileIcon} {file.FileName} — {file.SizeText}",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            UIElement body;
            if (file.IsImage && File.Exists(file.FilePath))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(file.FilePath);
                bitmap.EndInit();
                var image = new Image { Source = bitmap, Stretch = Stretch.Uniform };
                body = new ScrollViewer
                {
                    Content = image,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
            }
            else
            {
                var textBox = new TextBox
                {
                    IsReadOnly = true,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    FontSize = 13,
                    Text = file.IsPdf
                        ? "ملف PDF — سيقرأه المساعد مباشرة عند الإرسال (نص وصور الصفحات)."
                        : "جاري استخراج النص للمعاينة..."
                };
                body = textBox;
                if (!file.IsPdf)
                {
                    var captured = file;
                    _ = Task.Run(() => ExtractDocumentText(captured)).ContinueWith(t =>
                    {
                        Dispatcher.Invoke(() =>
                            textBox.Text = t.IsFaulted
                                ? "تعذر استخراج نص هذا الملف."
                                : (string.IsNullOrWhiteSpace(t.Result) ? "لا يوجد نص قابل للاستخراج." : t.Result));
                    });
                }
            }
            Grid.SetRow((FrameworkElement)body, 1);
            grid.Children.Add(body);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var openButton = new Button
            {
                Content = "فتح الملف الأصلي",
                Padding = new Thickness(16, 7, 16, 7),
                Margin = new Thickness(0, 0, 10, 0),
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryBrush"),
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            openButton.Click += (s, args) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(file.FilePath) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    AppDialogs.Show(ArabicError.Format("فتح الملف", ex), "تنبيه",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            var closeButton = new Button
            {
                Content = "إغلاق",
                Padding = new Thickness(16, 7, 16, 7),
                Cursor = Cursors.Hand
            };
            closeButton.Click += (s, args) => window.Close();
            buttons.Children.Add(openButton);
            buttons.Children.Add(closeButton);
            Grid.SetRow(buttons, 2);
            grid.Children.Add(buttons);

            window.Content = grid;
            window.ShowDialog();
            await Task.CompletedTask;
        }

        // ================== استخراج نص المستندات محليًا ==================
        private static string ExtractDocumentText(AttachedFile file)
        {
            var ext = Path.GetExtension(file.FilePath).ToLowerInvariant();
            string text = ext switch
            {
                ".xlsx" => ExtractExcelText(file.FilePath),
                ".docx" => ExtractWordText(file.FilePath),
                ".txt" or ".csv" or ".md" => File.ReadAllText(file.FilePath),
                _ => string.Empty
            };
            if (text.Length > MaxExtractedChars)
                text = text.Substring(0, MaxExtractedChars) + "\n... (تم اقتطاع باقي المحتوى لطوله)";
            return text;
        }

        private static string ExtractExcelText(string path)
        {
            var sb = new StringBuilder();
            using var workbook = new ClosedXML.Excel.XLWorkbook(path);
            foreach (var sheet in workbook.Worksheets)
            {
                sb.AppendLine($"[ورقة: {sheet.Name}]");
                var range = sheet.RangeUsed();
                if (range == null)
                {
                    sb.AppendLine("(فارغة)");
                    continue;
                }
                int rows = 0;
                foreach (var row in range.Rows())
                {
                    if (++rows > 200)
                    {
                        sb.AppendLine("... (تم اقتطاع باقي الصفوف)");
                        break;
                    }
                    var cells = row.Cells().Select(c => c.GetFormattedString()?.Trim() ?? string.Empty);
                    sb.AppendLine(string.Join(" | ", cells));
                    if (sb.Length > MaxExtractedChars) break;
                }
                sb.AppendLine();
                if (sb.Length > MaxExtractedChars) break;
            }
            return sb.ToString();
        }

        private static string ExtractWordText(string path)
        {
            // قراءة document.xml مباشرة — بلا حزم إضافية
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("word/document.xml");
            if (entry == null) return string.Empty;
            using var stream = entry.Open();
            var doc = XDocument.Load(stream);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var sb = new StringBuilder();
            foreach (var paragraph in doc.Descendants(w + "p"))
            {
                var line = string.Concat(paragraph.Descendants(w + "t").Select(t => t.Value));
                if (!string.IsNullOrWhiteSpace(line))
                    sb.AppendLine(line);
                if (sb.Length > MaxExtractedChars) break;
            }
            return sb.ToString();
        }

        // ================== سحب وإفلات ==================
        private void Grid_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                DragDropOverlay.Visibility = Visibility.Visible;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Grid_DragLeave(object sender, DragEventArgs e)
        {
            DragDropOverlay.Visibility = Visibility.Collapsed;
        }

        private void Grid_Drop(object sender, DragEventArgs e)
        {
            DragDropOverlay.Visibility = Visibility.Collapsed;
            if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
                e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                AttachFiles(files);
            }
        }

        // ================== الإرسال ==================
        private void SendButton_Click(object sender, RoutedEventArgs e) => _ = SendCurrentAsync();

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) _aiService.CancelRequest();
        }
    }
}
