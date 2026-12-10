using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public class ChatEntry
    {
        public bool IsUser { get; set; }
        public string Text { get; set; } = string.Empty;
        public DateTime Time { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public DataTable? Table { get; set; }
        public string? Sql { get; set; }
        public string? ExtractedJson { get; set; }
        public List<string>? AttachedImages { get; set; }
        public List<AttachedFile>? AttachedFiles { get; set; }
    }

    public class AttachedFile
    {
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string FileIcon { get; set; } = "📎";
        public bool IsImage { get; set; }
        public bool IsPdf { get; set; }
        public long SizeBytes { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string SizeText => SizeBytes switch
        {
            < 1024 => $"{SizeBytes} بايت",
            < 1024 * 1024 => $"{SizeBytes / 1024.0:N0} كيلوبايت",
            _ => $"{SizeBytes / (1024.0 * 1024):N1} ميجابايت"
        };

        [System.Text.Json.Serialization.JsonIgnore]
        public BitmapImage? Thumbnail { get; set; }
    }

    public class ChatHistoryItem
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public partial class AIChatPage : Page
    {
        private GeminiAIService _aiService;
        private bool _isBusy;
        private bool _historySaveErrorShown;
        private bool _corruptHistoryWarned;
        private int _loadingDotCount;
        private bool _isDarkMode;
        private bool _suppressSidebarSelection;

        private readonly List<ChatEntry> _entries = new List<ChatEntry>();
        private readonly List<UIElement> _bubbles = new List<UIElement>();
        private readonly List<ChatHistoryItem> _chatHistoryItems = new List<ChatHistoryItem>();
        private readonly List<AttachedFile> _attachedFiles = new List<AttachedFile>();
        private string _currentChatId = Guid.NewGuid().ToString("N");

        // حدود المرفقات: حماية من بطء الإرسال وتجاوز حدود Gemini
        private const int MaxAttachments = 10;
        private const long MaxFileBytes = 15L * 1024 * 1024;
        private const long MaxTotalBytes = 30L * 1024 * 1024;
        private const int MaxExtractedChars = 30000;

        private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif" };
        private static readonly string[] DocumentExtensions = { ".pdf", ".xlsx", ".docx", ".txt", ".csv", ".md" };

        // بيانات المساعد بجانب قاعدة البيانات (LocalAppData) مع ترحيل من Roaming القديم
        private static readonly string AiDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TripleA_UserData", "AI");
        private static readonly string LegacyDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TripleA");
        private static string ChatsDir => Path.Combine(AiDataDir, "chats");
        private static string ChatsListPath => Path.Combine(AiDataDir, "chats-list.json");
        private static string ThemePath => Path.Combine(AiDataDir, "theme-preference.txt");

        public AIChatPage()
        {
            InitializeComponent();
            _aiService = new GeminiAIService();
            MigrateLegacyData();
            UpdateConnectionStatus();
            LoadChatsList();
            LoadCurrentChat();
            LoadThemePreference();
            QuestionTextBox.Focus();
        }

        // ================== ترحيل البيانات القديمة ==================
        private void MigrateLegacyData()
        {
            try
            {
                Directory.CreateDirectory(AiDataDir);
                Directory.CreateDirectory(ChatsDir);

                // سجل المحادثة القديم الواحد -> محادثة حالية في النظام الجديد
                var legacyHistory = Path.Combine(LegacyDir, "chat-history.json");
                var legacyList = Path.Combine(LegacyDir, "chats-list.json");
                var legacyTheme = Path.Combine(LegacyDir, "theme-preference.txt");

                if (File.Exists(legacyList) && !File.Exists(ChatsListPath))
                    File.Copy(legacyList, ChatsListPath);
                if (File.Exists(legacyTheme) && !File.Exists(ThemePath))
                    File.Copy(legacyTheme, ThemePath);

                if (File.Exists(legacyHistory) && !Directory.EnumerateFiles(ChatsDir, "*.json").Any())
                {
                    var id = Guid.NewGuid().ToString("N");
                    File.Copy(legacyHistory, Path.Combine(ChatsDir, id + ".json"));
                    _currentChatId = id;
                    _chatHistoryItems.Add(new ChatHistoryItem
                    {
                        Id = id,
                        Title = "محادثة سابقة",
                        Summary = "مُرحّلة من الإصدار السابق",
                        CreatedAt = File.GetLastWriteTime(legacyHistory)
                    });
                    SaveChatsList();
                }
            }
            catch
            {
                // الترحيل تحسيني — أي فشل لا يمنع فتح الصفحة
            }
        }

        // ================== التنقل ==================
        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var currentWindow = Window.GetWindow(this);
            if (currentWindow != null)
            {
                currentWindow.Hide();
                new HomePage().Show();
                currentWindow.Close();
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var settingsWindow = new Views.Settings.AISettingsWindow
            {
                Owner = Window.GetWindow(this)
            };
            settingsWindow.ShowDialog();
            _aiService = new GeminiAIService();
            UpdateConnectionStatus();
        }

        // ================== مربع الإدخال والاقتراحات ==================
        private void QuestionTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            QuestionPlaceholder.Visibility = string.IsNullOrEmpty(QuestionTextBox.Text)
                ? Visibility.Visible : Visibility.Collapsed;
            ShowSuggestions(QuestionTextBox.Text.Trim());
        }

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
            if (SuggestionsPopup == null || SuggestionsPanel == null) return;
            if (text.Length < 2)
            {
                SuggestionsPopup.IsOpen = false;
                return;
            }
            var matches = CommonQuestions
                .Where(q => q.Contains(text, StringComparison.OrdinalIgnoreCase))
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
                    Background = Brushes.White,
                    Foreground = new SolidColorBrush(Color.FromRgb(44, 62, 80)),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(236, 240, 241)),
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
            if (sender is Button button && button.Tag is string question)
            {
                QuestionTextBox.Text = question;
                _ = SendCurrentAsync();
            }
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
                MessageBox.Show("لم تُرفق بعض الملفات:\n• " + string.Join("\n• ", rejected),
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
                MessageBox.Show($"تعذر لصق الصورة: {ex.Message}", "تنبيه",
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
                Foreground = new SolidColorBrush(Color.FromRgb(44, 62, 80)),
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
                Background = new SolidColorBrush(Color.FromRgb(52, 152, 219)),
                Foreground = Brushes.White,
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
                    MessageBox.Show($"تعذر فتح الملف: {ex.Message}", "تنبيه",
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

        private async Task SendCurrentAsync()
        {
            if (_isBusy) return;

            string question = QuestionTextBox.Text.Trim();
            var attachments = new List<AttachedFile>(_attachedFiles);
            if (string.IsNullOrEmpty(question) && attachments.Count == 0)
            {
                MessageBox.Show("اكتب سؤالًا أو أرفق ملفًا أولاً.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                QuestionTextBox.Focus();
                return;
            }
            if (string.IsNullOrEmpty(question))
                question = "حلّل المرفقات المرسلة واشرح لي محتواها وأهم ما فيها.";

            _isBusy = true;
            SendButton.IsEnabled = false;
            CancelButton.Visibility = Visibility.Visible;
            SuggestionsPopup.IsOpen = false;

            AddMessage(question, true, null, null, null, null, attachments);
            QuestionTextBox.Text = string.Empty;
            _attachedFiles.Clear();
            UpdateAttachedFilesPanel();

            var (loadingBorder, loadingText) = AddLoadingMessage();
            StartLoadingAnimation(loadingBorder);

            try
            {
                // استخراج نص المستندات خارج خيط الواجهة
                string? attachmentContext = null;
                var docs = attachments.Where(a => !a.IsImage && !a.IsPdf).ToList();
                if (docs.Count > 0)
                {
                    loadingText.Text = "جاري قراءة المستندات المرفقة";
                    attachmentContext = await Task.Run(() =>
                    {
                        var sb = new StringBuilder();
                        foreach (var doc in docs)
                        {
                            sb.AppendLine($"===== بداية محتوى الملف: {doc.FileName} =====");
                            try
                            {
                                sb.AppendLine(ExtractDocumentText(doc));
                            }
                            catch (Exception ex)
                            {
                                sb.AppendLine($"(تعذر استخراج نص هذا الملف: {ex.Message})");
                            }
                            sb.AppendLine($"===== نهاية محتوى الملف: {doc.FileName} =====");
                            sb.AppendLine();
                        }
                        return sb.ToString();
                    });
                }

                var aiAttachments = attachments
                    .Where(a => a.IsImage || a.IsPdf)
                    .Select(a => new AiAttachment
                    {
                        FilePath = a.FilePath,
                        FileName = a.FileName,
                        IsImage = a.IsImage,
                        IsPdf = a.IsPdf,
                        MimeType = a.IsPdf ? "application/pdf" : MimeTypeOf(a.FilePath)
                    }).ToList();

                loadingText.Text = attachments.Count > 0
                    ? "جاري تحليل المرفقات والإجابة"
                    : "جاري معالجة سؤالك";

                // بثّ تدريجي: النص يظهر كلمة كلمة في فقاعة التحميل نفسها
                var lastStreamUpdate = DateTime.MinValue;
                void OnPartial(string partial)
                {
                    var now = DateTime.UtcNow;
                    if ((now - lastStreamUpdate).TotalMilliseconds < 80) return;
                    lastStreamUpdate = now;
                    Dispatcher.BeginInvoke(() =>
                    {
                        StopLoadingAnimation(loadingBorder);
                        loadingText.Text = partial;
                        ScrollToBottomIfNear();
                    });
                }

                var (answer, table, sql, extractedJson) = await _aiService.AskAsync(
                    question, aiAttachments, attachmentContext, OnPartial);

                StopLoadingAnimation(loadingBorder);
                RemoveLoadingMessage(loadingBorder);
                AddMessage(answer, false, table, sql, extractedJson,
                    attachments.Where(a => a.IsImage).Select(a => a.FilePath).ToList(), null);
            }
            catch (Exception ex)
            {
                StopLoadingAnimation(loadingBorder);
                RemoveLoadingMessage(loadingBorder);
                AddMessage($"حدث خطأ: {ex.Message}", false);
            }
            finally
            {
                _isBusy = false;
                SendButton.IsEnabled = true;
                CancelButton.Visibility = Visibility.Collapsed;
                UpdateConnectionStatus();
                QuestionTextBox.Focus();
            }
        }

        private static string MimeTypeOf(string path) =>
            Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".pdf" => "application/pdf",
                _ => "application/octet-stream"
            };

        // ================== التأكيد قبل التعديل ==================
        private async Task<bool> ConfirmDatabaseChangeAsync(string sql, string description)
        {
            return await Dispatcher.InvokeAsync(() =>
            {
                var result = MessageBox.Show(
                    $"المساعد الذكي يريد تنفيذ العملية التالية:\n\n{description}\n\nالاستعلام:\n{sql}\n\nهل توافق على تنفيذ هذه العملية؟",
                    "تأكيد تعديل قاعدة البيانات",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                return result == MessageBoxResult.Yes;
            });
        }

        private async Task ExecuteDatabaseChangeAsync(string sql, string description, Button? executeButton = null)
        {
            if (await ConfirmDatabaseChangeAsync(sql, description))
            {
                AddMessage("جاري تنفيذ التعديل...", false);
                var (success, error) = await _aiService.ExecuteNonQueryAsync(sql);
                if (success)
                {
                    // منع إعادة التنفيذ بالخطأ (تكرار INSERT عند الضغط مرتين)
                    if (executeButton != null)
                    {
                        executeButton.IsEnabled = false;
                        executeButton.Content = "تم التنفيذ ✓";
                    }
                    AddMessage("تم تنفيذ التعديل بنجاح!", false);
                }
                else
                {
                    AddMessage($"فشل تنفيذ التعديل:\n{error}", false);
                }
            }
        }

        private async Task AddClientFromJsonAsync(string json, List<string>? images = null)
        {
            try
            {
                // استخراج نص الصور برؤية Gemini عند الحاجة
                string extractedText = string.Empty;
                if (images != null && images.Count > 0)
                {
                    AddMessage("جاري قراءة بيانات الصورة...", false);
                    foreach (var imagePath in images)
                    {
                        var text = await _aiService.ExtractImageTextAsync(imagePath);
                        if (!string.IsNullOrWhiteSpace(text))
                            extractedText += text + "\n";
                    }
                    if (!string.IsNullOrWhiteSpace(extractedText))
                        AddMessage($"النص المستخرج من الصورة:\n{extractedText}", false);
                }

                var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string Get(string key) =>
                    root.TryGetProperty(key, out var p) ? p.GetString() ?? string.Empty : string.Empty;

                string name = Get("اسم_العميل");
                string clientCode = Get("رقم_العميل");
                string address = Get("العنوان");
                string phone = Get("رقم_الهاتف");
                string idCard = Get("رقم_البطاقة");

                if (string.IsNullOrEmpty(name))
                {
                    AddMessage("لم يتم استخراج اسم العميل من الصورة. جرّب صورة أوضح أو اكتب الاسم في رسالتك.", false);
                    return;
                }

                var client = new Client
                {
                    OwnerName = name,
                    ClientCode = string.IsNullOrEmpty(clientCode) ? GenerateClientCode() : clientCode,
                    Address = address,
                    PhoneNumber = phone,
                    IDCardNumber = idCard
                };

                if (await ConfirmDatabaseChangeAsync("", $"إضافة العميل: {name} (كود {client.ClientCode})"))
                {
                    AddMessage("جاري إضافة العميل...", false);
                    using var context = new AppDbContext();
                    context.Clients.Add(client);
                    await context.SaveChangesAsync();
                    AddMessage($"تم إضافة العميل '{name}' بنجاح بكود {client.ClientCode}!", false);
                }
            }
            catch (Exception ex)
            {
                AddMessage($"خطأ في معالجة البيانات: {ex.Message}", false);
            }
        }

        /// <summary>نفس ترقيم صفحة العملاء: C-## بأكبر رقم موجود + 1.</summary>
        private string GenerateClientCode()
        {
            using var context = new AppDbContext();
            var codes = context.Clients.Select(c => c.ClientCode).ToList();
            int max = 0;
            foreach (var code in codes)
            {
                var trimmed = (code ?? string.Empty).Trim();
                if (trimmed.StartsWith("C-", StringComparison.OrdinalIgnoreCase))
                    trimmed = trimmed.Substring(2);
                else if (trimmed.StartsWith("C", StringComparison.OrdinalIgnoreCase))
                    trimmed = trimmed.Substring(1);
                if (int.TryParse(trimmed, out var n) && n > max) max = n;
            }
            string newCode;
            do
            {
                max++;
                newCode = $"C-{max:D2}";
            } while (codes.Contains(newCode));
            return newCode;
        }

        // ================== الرسائل والفقاعات ==================
        private void AddMessage(string message, bool isUser, DataTable? table = null, string? sql = null,
            string? extractedJson = null, List<string>? attachedImages = null, List<AttachedFile>? attachedFiles = null)
        {
            var entry = new ChatEntry
            {
                IsUser = isUser,
                Text = message,
                Time = DateTime.Now,
                Table = table,
                Sql = sql,
                ExtractedJson = extractedJson,
                AttachedImages = attachedImages,
                AttachedFiles = attachedFiles
            };
            _entries.Add(entry);
            if (_entries.Count > 300) _entries.RemoveAt(0);
            TouchChatListEntry(entry);
            SaveHistory();
            AddBubble(entry);
        }

        private void AddBubble(ChatEntry entry)
        {
            var border = new Border
            {
                Style = (Style)Resources[entry.IsUser ? "UserMessageStyle" : "AIMessageStyle"]
            };
            var panel = new StackPanel();

            // المرفقات داخل فقاعة المستخدم: صور مرئية + شرائح ملفات قابلة للمعاينة
            if (entry.AttachedFiles != null && entry.AttachedFiles.Count > 0)
            {
                foreach (var file in entry.AttachedFiles)
                    panel.Children.Add(BuildBubbleAttachment(file, entry.IsUser));
            }

            var textBox = new TextBox
            {
                Text = entry.Text,
                IsReadOnly = true,
                IsTabStop = false,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = entry.IsUser ? Brushes.White : new SolidColorBrush(Color.FromRgb(44, 62, 80)),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                Cursor = Cursors.IBeam
            };
            panel.Children.Add(textBox);

            if (entry.Table != null && entry.Table.Rows.Count > 0)
            {
                var dataGrid = new DataGrid
                {
                    ItemsSource = entry.Table.DefaultView,
                    AutoGenerateColumns = true,
                    IsReadOnly = true,
                    Margin = new Thickness(0, 8, 0, 0),
                    MaxHeight = 240,
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(189, 195, 199)),
                    HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(236, 240, 241)),
                    VerticalGridLinesBrush = new SolidColorBrush(Color.FromRgb(236, 240, 241)),
                    HeadersVisibility = DataGridHeadersVisibility.Column
                };
                panel.Children.Add(dataGrid);

                var exportExcelButton = new Button
                {
                    Content = "تصدير إلى Excel 📊",
                    Margin = new Thickness(0, 4, 0, 0),
                    Padding = new Thickness(12, 4, 12, 4),
                    Background = new SolidColorBrush(Color.FromRgb(39, 174, 96)),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                var capturedTable = entry.Table;
                exportExcelButton.Click += (s, args) => ExportTableToExcel(capturedTable);
                panel.Children.Add(exportExcelButton);
            }

            var footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            footer.Children.Add(new TextBlock
            {
                Text = entry.Time.ToString("yyyy/MM/dd HH:mm"),
                FontSize = 10,
                Foreground = entry.IsUser
                    ? new SolidColorBrush(Color.FromRgb(214, 234, 248))
                    : new SolidColorBrush(Color.FromRgb(149, 165, 166)),
                VerticalAlignment = VerticalAlignment.Center
            });

            var copyButton = FooterButton("نسخ", entry.IsUser ? Brushes.White : new SolidColorBrush(Color.FromRgb(52, 152, 219)));
            var capturedText = entry.Text;
            copyButton.Click += (s, args) => SafeCopy(capturedText);
            footer.Children.Add(copyButton);

            if (entry.Sql != null)
            {
                var showSqlButton = FooterButton("الاستعلام", new SolidColorBrush(Color.FromRgb(155, 89, 182)));
                var capturedSql = entry.Sql;
                showSqlButton.Click += (s, args) => ShowSqlDialog(capturedSql);
                footer.Children.Add(showSqlButton);
            }

            if (entry.Sql != null && System.Text.RegularExpressions.Regex.IsMatch(entry.Sql,
                    @"^\s*(INSERT|UPDATE|DELETE)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                var executeButton = new Button
                {
                    Content = "تنفيذ التعديل",
                    FontSize = 11,
                    Margin = new Thickness(10, 0, 0, 0),
                    Padding = new Thickness(10, 2, 10, 2),
                    Background = new SolidColorBrush(Color.FromRgb(231, 76, 60)),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand
                };
                var capturedSql = entry.Sql;
                var capturedDesc = entry.Text;
                executeButton.Click += async (s, args) =>
                    await ExecuteDatabaseChangeAsync(capturedSql, capturedDesc, executeButton);
                footer.Children.Add(executeButton);
            }

            if (!entry.IsUser && entry.ExtractedJson != null)
            {
                var addClientButton = new Button
                {
                    Content = "إضافة العميل",
                    FontSize = 11,
                    Margin = new Thickness(10, 0, 0, 0),
                    Padding = new Thickness(10, 2, 10, 2),
                    Background = new SolidColorBrush(Color.FromRgb(46, 204, 113)),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand
                };
                var capturedJson = entry.ExtractedJson;
                var capturedImages = entry.AttachedImages;
                addClientButton.Click += async (s, args) =>
                    await AddClientFromJsonAsync(capturedJson, capturedImages);
                footer.Children.Add(addClientButton);
            }

            panel.Children.Add(footer);
            border.Child = panel;
            ChatMessagesPanel.Children.Add(border);
            _bubbles.Add(border);
            ScrollToBottom();
        }

        private static Button FooterButton(string text, Brush foreground) => new Button
        {
            Content = text,
            FontSize = 11,
            Margin = new Thickness(10, 0, 0, 0),
            Padding = new Thickness(6, 1, 6, 1),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = foreground,
            Cursor = Cursors.Hand
        };

        private UIElement BuildBubbleAttachment(AttachedFile file, bool isUserBubble)
        {
            var container = new Border
            {
                Margin = new Thickness(0, 0, 0, 8),
                CornerRadius = new CornerRadius(10),
                Background = isUserBubble
                    ? new SolidColorBrush(Color.FromArgb(60, 255, 255, 255))
                    : new SolidColorBrush(Color.FromRgb(235, 245, 251)),
                Padding = new Thickness(6),
                Cursor = Cursors.Hand,
                ToolTip = "اضغط للمعاينة بحجم كامل"
            };
            var stack = new StackPanel();

            if (file.IsImage && File.Exists(file.FilePath))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 640;
                bitmap.UriSource = new Uri(file.FilePath);
                bitmap.EndInit();
                bitmap.Freeze();
                stack.Children.Add(new Image
                {
                    Source = bitmap,
                    MaxWidth = 420,
                    MaxHeight = 300,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
            }

            stack.Children.Add(new TextBlock
            {
                Text = $"{file.FileIcon} {file.FileName} — {file.SizeText}",
                FontSize = 12,
                Margin = new Thickness(2, 4, 2, 0),
                Foreground = isUserBubble ? Brushes.White : new SolidColorBrush(Color.FromRgb(44, 62, 80)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 440
            });

            container.Child = stack;
            var captured = file;
            container.MouseLeftButtonUp += (s, args) => _ = ShowAttachmentPreviewAsync(captured);
            return container;
        }

        private void ShowSqlDialog(string sql)
        {
            var window = new Window
            {
                Title = "الاستعلام المنفذ",
                Width = 600,
                Height = 300,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this)
            };
            var grid = new Grid { Margin = new Thickness(20) };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var textBox = new TextBox
            {
                Text = sql,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FlowDirection = FlowDirection.LeftToRight
            };
            Grid.SetRow(textBox, 0);
            grid.Children.Add(textBox);

            var closeButton = new Button
            {
                Content = "إغلاق",
                Width = 100,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            closeButton.Click += (s, args) => window.Close();
            Grid.SetRow(closeButton, 1);
            grid.Children.Add(closeButton);

            window.Content = grid;
            window.ShowDialog();
        }

        private void ExportTableToExcel(DataTable table)
        {
            try
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "ملف Excel (*.xlsx)|*.xlsx",
                    FileName = $"نتيجة-{DateTime.Now:yyyyMMdd-HHmm}.xlsx"
                };
                if (dlg.ShowDialog() != true) return;

                using (var workbook = new ClosedXML.Excel.XLWorkbook())
                {
                    var worksheet = workbook.Worksheets.Add("النتيجة");
                    worksheet.RightToLeft = true;
                    for (int i = 0; i < table.Columns.Count; i++)
                    {
                        worksheet.Cell(1, i + 1).Value = table.Columns[i].ColumnName;
                        worksheet.Cell(1, i + 1).Style.Font.Bold = true;
                        worksheet.Cell(1, i + 1).Style.Fill.BackgroundColor =
                            ClosedXML.Excel.XLColor.FromArgb(52, 152, 219);
                        worksheet.Cell(1, i + 1).Style.Font.FontColor = ClosedXML.Excel.XLColor.White;
                    }
                    for (int i = 0; i < table.Rows.Count; i++)
                        for (int j = 0; j < table.Columns.Count; j++)
                            worksheet.Cell(i + 2, j + 1).Value = table.Rows[i][j]?.ToString() ?? string.Empty;
                    worksheet.Columns().AdjustToContents();
                    workbook.SaveAs(dlg.FileName);
                }
                MessageBox.Show("تم تصدير الجدول بنجاح.", "تم",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر تصدير الجدول: " + ex.Message, "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ================== مؤشر الكتابة ==================
        private (Border border, TextBlock text) AddLoadingMessage()
        {
            var border = new Border { Style = (Style)Resources["AIMessageStyle"] };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var textBlock = new TextBlock
            {
                Text = "جاري معالجة سؤالك",
                Foreground = new SolidColorBrush(Color.FromRgb(44, 62, 80)),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 640,
                VerticalAlignment = VerticalAlignment.Center
            };
            var dots = new TextBlock
            {
                Name = "LoadingDots",
                Text = "...",
                Foreground = new SolidColorBrush(Color.FromRgb(44, 62, 80)),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0)
            };
            panel.Children.Add(textBlock);
            panel.Children.Add(dots);
            border.Child = panel;
            ChatMessagesPanel.Children.Add(border);
            ScrollToBottom();
            return (border, textBlock);
        }

        private void StartLoadingAnimation(Border loadingMessage)
        {
            _loadingDotCount = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            timer.Tick += (s, args) =>
            {
                _loadingDotCount = (_loadingDotCount + 1) % 4;
                if (loadingMessage.FindName("LoadingDots") is TextBlock dots)
                    dots.Text = new string('.', _loadingDotCount);
            };
            timer.Start();
            loadingMessage.Tag = timer;
        }

        private void StopLoadingAnimation(Border loadingMessage)
        {
            if (loadingMessage.Tag is DispatcherTimer timer)
            {
                timer.Stop();
                loadingMessage.Tag = null;
            }
            if (loadingMessage.FindName("LoadingDots") is TextBlock dots)
                dots.Visibility = Visibility.Collapsed;
        }

        private void RemoveLoadingMessage(Border loadingMessage)
        {
            if (ChatMessagesPanel.Children.Contains(loadingMessage))
                ChatMessagesPanel.Children.Remove(loadingMessage);
        }

        // ================== المحادثات والسجل ==================
        private string CurrentChatPath => Path.Combine(ChatsDir, _currentChatId + ".json");

        private void TouchChatListEntry(ChatEntry entry)
        {
            var item = _chatHistoryItems.FirstOrDefault(c => c.Id == _currentChatId);
            if (item == null)
            {
                item = new ChatHistoryItem
                {
                    Id = _currentChatId,
                    Title = Truncate(entry.IsUser ? entry.Text : "محادثة جديدة", 60),
                    CreatedAt = entry.Time
                };
                _chatHistoryItems.Insert(0, item);
            }
            item.Summary = Truncate(entry.Text, 80);
            SaveChatsList();
            RefreshSidebarList();
        }

        private static string Truncate(string value, int max) =>
            value.Length <= max ? value : value.Substring(0, max) + "...";

        private void SaveHistory()
        {
            // كتابة خارج خيط الواجهة حتى لا تتجمد الكتابة مع كل رسالة
            var snapshot = _entries.ToList();
            var path = CurrentChatPath;
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(ChatsDir);
                    var options = new JsonSerializerOptions
                    {
                        WriteIndented = false,
                        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                    };
                    File.WriteAllText(path, JsonSerializer.Serialize(snapshot, options), Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_historySaveErrorShown) return;
                        _historySaveErrorShown = true;
                        MessageBox.Show($"تعذر حفظ سجل المحادثة: {ex.Message}", "تنبيه",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                    });
                }
            });
        }

        private void LoadCurrentChat()
        {
            // أحدث محادثة محفوظة إن وجدت
            var latest = _chatHistoryItems.OrderByDescending(c => c.CreatedAt).FirstOrDefault();
            if (latest != null && File.Exists(Path.Combine(ChatsDir, latest.Id + ".json")))
            {
                _currentChatId = latest.Id;
                LoadChatEntries(_currentChatId);
            }
        }

        private void LoadChatEntries(string chatId)
        {
            foreach (var b in _bubbles) ChatMessagesPanel.Children.Remove(b);
            _bubbles.Clear();
            _entries.Clear();

            var path = Path.Combine(ChatsDir, chatId + ".json");
            if (!File.Exists(path)) return;
            try
            {
                var list = JsonSerializer.Deserialize<List<ChatEntry>>(File.ReadAllText(path, Encoding.UTF8));
                if (list == null) return;
                foreach (var entry in list.Where(x => !string.IsNullOrWhiteSpace(x.Text)))
                    _entries.Add(entry);
                // عرض آخر 100 رسالة فقط لسرعة الفتح
                foreach (var entry in _entries.Skip(Math.Max(0, _entries.Count - 100)))
                    AddBubble(entry);
                ScrollToBottom();
            }
            catch (Exception ex)
            {
                // ملف تالف: نحتفظ بنسخة منه ونبدأ نظيفًا بدل الصمت
                try
                {
                    File.Move(path, path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
                }
                catch { /* إن تعذر النقل نكمل بدون نسخة */ }
                if (!_corruptHistoryWarned)
                {
                    _corruptHistoryWarned = true;
                    MessageBox.Show(
                        $"تعذر قراءة سجل هذه المحادثة ({ex.Message}).\nتم الاحتفاظ بنسخة من الملف التالف وبدء محادثة فارغة.",
                        "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void SaveChatsList()
        {
            try
            {
                Directory.CreateDirectory(AiDataDir);
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                File.WriteAllText(ChatsListPath, JsonSerializer.Serialize(_chatHistoryItems, options), Encoding.UTF8);
            }
            catch
            {
                // قائمة المحادثات تحسينية — فشلها لا يوقف الشات
            }
        }

        private void LoadChatsList()
        {
            try
            {
                if (!File.Exists(ChatsListPath)) return;
                var list = JsonSerializer.Deserialize<List<ChatHistoryItem>>(
                    File.ReadAllText(ChatsListPath, Encoding.UTF8));
                if (list == null) return;
                _chatHistoryItems.Clear();
                _chatHistoryItems.AddRange(list.OrderByDescending(c => c.CreatedAt));
                RefreshSidebarList();
            }
            catch
            {
                // قائمة تالفة: نبدأ بقائمة فارغة، ملفات المحادثات نفسها سليمة
            }
        }

        private void RefreshSidebarList()
        {
            var search = ChatSearchBox?.Text?.Trim() ?? string.Empty;
            var items = string.IsNullOrEmpty(search)
                ? _chatHistoryItems
                : _chatHistoryItems.Where(c =>
                    c.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    c.Summary.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
            _suppressSidebarSelection = true;
            ChatHistoryList.ItemsSource = null;
            ChatHistoryList.ItemsSource = items;
            _suppressSidebarSelection = false;
        }

        private void OpenSidebar_Click(object sender, RoutedEventArgs e)
        {
            ChatHistorySidebar.Visibility = Visibility.Visible;
            RefreshSidebarList();
        }

        private void CloseSidebar_Click(object sender, RoutedEventArgs e)
        {
            ChatHistorySidebar.Visibility = Visibility.Collapsed;
        }

        private void ChatSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ChatSearchPlaceholder.Visibility = string.IsNullOrEmpty(ChatSearchBox.Text)
                ? Visibility.Visible : Visibility.Collapsed;
            RefreshSidebarList();
        }

        private void ChatHistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSidebarSelection || _isBusy) return;
            if (ChatHistoryList.SelectedItem is ChatHistoryItem item && item.Id != _currentChatId)
            {
                _currentChatId = item.Id;
                LoadChatEntries(item.Id);
                _aiService = new GeminiAIService();
                UpdateConnectionStatus();
            }
        }

        private void NewChatButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            // المحادثة الحالية محفوظة أصلًا في السجل — نبدأ واحدة جديدة دون حذف
            _currentChatId = Guid.NewGuid().ToString("N");
            foreach (var b in _bubbles) ChatMessagesPanel.Children.Remove(b);
            _bubbles.Clear();
            _entries.Clear();
            _attachedFiles.Clear();
            UpdateAttachedFilesPanel();
            _aiService = new GeminiAIService();
            UpdateConnectionStatus();
            QuestionTextBox.Focus();
        }

        // ================== نسخ وتصدير ==================
        private void CopyAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (_entries.Count == 0) return;
            SafeCopy(BuildTranscript());
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_entries.Count == 0)
            {
                MessageBox.Show("لا توجد محادثة لتصديرها.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "ملف HTML (*.html)|*.html|ملف نصي (*.txt)|*.txt",
                FileName = $"محادثة-المساعد-{DateTime.Now:yyyyMMdd-HHmm}"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                if (dlg.FileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                {
                    ExportToHTML(dlg.FileName);
                    MessageBox.Show("تم تصدير المحادثة كـ HTML بنجاح. يمكنك فتح الملف في المتصفح وطباعته كـ PDF.",
                        "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    File.WriteAllText(dlg.FileName, BuildTranscript(), Encoding.UTF8);
                    MessageBox.Show("تم تصدير المحادثة كملف نصي بنجاح.", "تم",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر حفظ الملف: " + ex.Message, "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private string BuildTranscript()
        {
            var sb = new StringBuilder();
            foreach (var entry in _entries)
            {
                sb.AppendLine($"[{entry.Time:yyyy/MM/dd HH:mm}] {(entry.IsUser ? "أنت" : "المساعد")}:");
                sb.AppendLine(entry.Text);
                if (entry.AttachedFiles != null && entry.AttachedFiles.Count > 0)
                    sb.AppendLine("المرفقات: " + string.Join("، ", entry.AttachedFiles.Select(f => f.FileName)));
                if (entry.Sql != null)
                {
                    sb.AppendLine();
                    sb.AppendLine("الاستعلام:");
                    sb.AppendLine(entry.Sql);
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private void ExportToHTML(string filePath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html dir='rtl' lang='ar'><head><meta charset='UTF-8'>");
            sb.AppendLine("<title>المساعد الذكي - TRIPLE.A</title>");
            sb.AppendLine("<style>body{font-family:Arial,sans-serif;margin:20px;background:#f5f5f5}" +
                          ".container{max-width:800px;margin:0 auto;background:#fff;padding:20px;border-radius:10px}" +
                          ".header{text-align:center;color:#3498DB;font-size:24px;font-weight:bold;margin-bottom:20px}" +
                          ".entry{margin:15px 0;padding:15px;border-radius:8px;border:1px solid #e0e0e0}" +
                          ".user-entry{background:#e6f2ff;border-right:4px solid #3498DB}" +
                          ".ai-entry{background:#f5f5f5;border-right:4px solid #95a5a6}" +
                          ".timestamp{font-size:12px;color:#7f8c8d;margin-bottom:5px}" +
                          ".message{font-size:14px;line-height:1.6;white-space:pre-wrap}" +
                          ".sql{background:#f8f9fa;padding:10px;border-radius:5px;font-family:monospace;font-size:12px;direction:ltr;text-align:left}" +
                          ".attachments{margin-top:10px;font-size:12px;color:#7f8c8d}</style></head><body>");
            sb.AppendLine("<div class='container'><div class='header'>المساعد الذكي - TRIPLE.A</div>");
            foreach (var entry in _entries)
            {
                sb.AppendLine($"<div class='entry {(entry.IsUser ? "user-entry" : "ai-entry")}'>");
                sb.AppendLine($"<div class='timestamp'>[{entry.Time:yyyy/MM/dd HH:mm}] {(entry.IsUser ? "أنت" : "المساعد")}</div>");
                sb.AppendLine($"<div class='message'>{WebUtility.HtmlEncode(entry.Text)}</div>");
                if (entry.AttachedFiles != null && entry.AttachedFiles.Count > 0)
                {
                    sb.AppendLine("<div class='attachments'><strong>المرفقات:</strong><br/>");
                    foreach (var file in entry.AttachedFiles)
                        sb.AppendLine($"• {WebUtility.HtmlEncode(file.FileName)}<br/>");
                    sb.AppendLine("</div>");
                }
                if (entry.Sql != null)
                {
                    sb.AppendLine("<div class='sql'><strong>الاستعلام:</strong><br/>");
                    sb.AppendLine(WebUtility.HtmlEncode(entry.Sql));
                    sb.AppendLine("</div>");
                }
                sb.AppendLine("</div>");
            }
            sb.AppendLine("</div></body></html>");
            File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
        }

        // ================== حالة الاتصال وأدوات ==================
        private void UpdateConnectionStatus()
        {
            if (_aiService.IsConnected)
            {
                StatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(46, 204, 113));
                StatusText.Text = "متصل";
            }
            else
            {
                StatusIndicator.Fill = new SolidColorBrush(Color.FromRgb(231, 76, 60));
                StatusText.Text = "غير متصل — أضف المفتاح من إعدادات AI";
            }
        }

        private static void SafeCopy(string text)
        {
            try { Clipboard.SetText(text); }
            catch { MessageBox.Show("تعذر النسخ، حاول مرة أخرى.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        private void ScrollToBottom()
        {
            Dispatcher.BeginInvoke(() => ChatScrollViewer.ScrollToBottom(),
                DispatcherPriority.Background);
        }

        private void ScrollToBottomIfNear()
        {
            // أثناء البث: لا نسحب المستخدم لأسفل إن كان يقرأ أعلى المحادثة
            var distanceFromBottom = ChatScrollViewer.ExtentHeight
                - ChatScrollViewer.VerticalOffset - ChatScrollViewer.ViewportHeight;
            if (distanceFromBottom < 160)
                ChatScrollViewer.ScrollToBottom();
        }

        // ================== الوضع الظلامي ==================
        private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
        {
            _isDarkMode = !_isDarkMode;
            ApplyTheme(_isDarkMode);
            SaveThemePreference();
        }

        private void ApplyTheme(bool isDarkMode)
        {
            Background = isDarkMode
                ? new SolidColorBrush(Color.FromRgb(30, 30, 30))
                : new SolidColorBrush(Color.FromRgb(248, 249, 250));
            ThemeToggleButton.Content = isDarkMode ? "☀️" : "🌙";
        }

        private void LoadThemePreference()
        {
            try
            {
                if (File.Exists(ThemePath))
                {
                    _isDarkMode = File.ReadAllText(ThemePath).Trim()
                        .Equals("dark", StringComparison.OrdinalIgnoreCase);
                    ApplyTheme(_isDarkMode);
                }
            }
            catch
            {
                // تفضيل مظهر فقط — الفشل يعني الوضع النهاري
            }
        }

        private void SaveThemePreference()
        {
            try
            {
                Directory.CreateDirectory(AiDataDir);
                File.WriteAllText(ThemePath, _isDarkMode ? "dark" : "light");
            }
            catch
            {
                // تفضيل مظهر فقط
            }
        }
    }
}
