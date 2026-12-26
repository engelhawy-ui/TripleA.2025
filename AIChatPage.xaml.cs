using System;
using SimpleAccountingAppNew.Views;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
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
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    public class ChatEntry
    {
        public bool IsUser { get; set; }
        public string Text { get; set; } = string.Empty;
        public DateTime Time { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public DataTable? Table { get; set; }

        /// <summary>
        /// نسخة جدول النتائج القابلة للحفظ (مكتوبة النوع): DataTable نفسها
        /// لا تُحفظ في JSON، فبدون هذه النسخة يضيع الجدول بعد إعادة فتح
        /// المحادثة ويختفي من التصدير. تُبنى عند وصول النتيجة وتُسترجع
        /// منها DataTable للعرض عند التحميل.
        /// </summary>
        public ChatTableData? TableData { get; set; }
        public string? Sql { get; set; }
        public string? ExtractedJson { get; set; }
        public List<string>? AttachedImages { get; set; }
        public List<AttachedFile>? AttachedFiles { get; set; }
    }

    /// <summary>جدول نتائج محفوظ مع المحادثة: أعمدة وصفوف مكتوبة النوع.</summary>
    public class ChatTableData
    {
        public List<string> Columns { get; set; } = new List<string>();
        public List<List<ChatTableCell>> Rows { get; set; } = new List<List<ChatTableCell>>();

        /// <summary>العدد الكلي لصفوف النتيجة إن عُرف؛ null = غير متاح من المساعد.</summary>
        public int? TotalRows { get; set; }

        /// <summary>اقتطاع مؤكد (علامة الاقتطاع في نص الإجابة أو كلي أكبر من المعروض).</summary>
        public bool Truncated { get; set; }
    }

    /// <summary>خلية جدول محفوظة: Kind من ReportValueKind، وقيمة واحدة بحسب النوع.</summary>
    public class ChatTableCell
    {
        public string Kind { get; set; } = nameof(ReportValueKind.Empty);
        public string? Text { get; set; }
        public decimal? Number { get; set; }
        public DateTime? Date { get; set; }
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
        private bool _requestDiscarded;
        private bool _exportInProgress;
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
            AppProfile.LocalRootName, "AI");
        private static readonly string LegacyDir = AppProfile.RoamingPath("TripleA");
        private static string ChatsDir => Path.Combine(AiDataDir, "chats");
        private static string ChatsListPath => Path.Combine(AiDataDir, "chats-list.json");
        private static string ThemePath => Path.Combine(AiDataDir, "theme-preference.txt");

        public AIChatPage()
        {
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            _aiService = new GeminiAIService();
            MigrateLegacyData();
            UpdateConnectionStatus();
            LoadChatsList();
            // البدء دائمًا بمحادثة جديدة فارغة: فتح أحدث محادثة
            // محفوظة تلقائيًا كان يعيد عرض إجابات قديمة (قد تكون
            // خاطئة/منتهية) كأنها حالية. السجل يبقى في القائمة
            // الجانبية ويُفتح باختيار صريح من المستخدم فقط.
            StartFreshChat();
            LoadThemePreference();
            // حارس مغادرة كامل للمضيف: المسودة غير المرسلة لا
            // تُحفظ إلا بالإرسال، فلا ادعاء حفظ بلا إرسال.
            ConfigureShellHosting(
                unsavedTitle: "المساعد الذكي",
                hasUnsavedChanges: () => HasUnsavedChanges,
                saveUnsavedChanges: SaveDraftForLeaveAsync,
                discardUnsavedChanges: DiscardDraft,
                refreshOnActivate: RefreshOnActivate,
                cleanup: () =>
                {
                    if (_isBusy) _aiService.CancelRequest();
                });
            QuestionTextBox.Focus();
        }

        // طلب جارٍ أو مسودة مكتوبة أو مرفقات غير مرسلة =
        // مغادرة تحتاج تأكيدًا.
        public bool HasUnsavedChanges =>
            (_isBusy && !_requestDiscarded)
            || !string.IsNullOrWhiteSpace(QuestionTextBox.Text)
            || _attachedFiles.Count > 0;

        private System.Threading.Tasks.Task<bool> SaveDraftForLeaveAsync()
        {
            if (!HasUnsavedChanges)
                return System.Threading.Tasks.Task.FromResult(true);
            MessageBox.Show(
                _isBusy
                    ? "يوجد طلب جارٍ للمساعد الذكي. انتظر اكتماله أو اختر التجاهل لإلغائه والمغادرة."
                    : "مسودة السؤال غير المرسلة لا تُحفظ تلقائيًا. أرسلها أولًا، أو اختر التجاهل للمغادرة دونها.",
                "المساعد الذكي", MessageBoxButton.OK,
                MessageBoxImage.Information);
            return System.Threading.Tasks.Task.FromResult(false);
        }

        private void DiscardDraft()
        {
            // الطلب الملغي بالتجاهل لا يبقي الصفحة متسخة حتى
            // ينتهي فكّ ارتباطه؛ مسودة جديدة بعده تُوسّخ بنفسها.
            if (_isBusy)
            {
                _requestDiscarded = true;
                _aiService.CancelRequest();
            }
            QuestionTextBox.Text = string.Empty;
            _attachedFiles.Clear();
            UpdateAttachedFilesPanel();
        }

        public void RefreshOnActivate()
        {
            UpdateConnectionStatus();
            RefreshSidebarList();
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
            NavigateToRoute(
                SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home,
                null, () => new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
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
            // نفس نسخة الخدمة لعمر الصفحة — يُعاد قراءة المفتاح فقط
            _aiService.ReloadApiKey();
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
                MessageBox.Show(ArabicError.Format("لصق الصورة", ex), "تنبيه",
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
                    MessageBox.Show(ArabicError.Format("فتح الملف", ex), "تنبيه",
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
            _requestDiscarded = false;
            SetBusyUi(true);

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
                                sb.AppendLine("(تعذر استخراج نص هذا الملف.)");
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

                // بثّ تدريجي: النص يظهر كلمة كلمة في فقاعة التحميل نفسها،
                // وقبل بدئه تعرض الفقاعة رسالة المرحلة الحقيقية الحالية
                var lastStreamUpdate = DateTime.MinValue;
                bool streamingStarted = false;
                void OnPartial(string partial)
                {
                    streamingStarted = true;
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
                void OnStage(string stage)
                {
                    if (streamingStarted) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!streamingStarted) loadingText.Text = stage;
                    });
                }

                var (answer, table, sql, extractedJson) = await _aiService.AskAsync(
                    question, aiAttachments, attachmentContext, OnPartial, OnStage);

                StopLoadingAnimation(loadingBorder);
                RemoveLoadingMessage(loadingBorder);
                AddMessage(answer, false, table, sql, extractedJson,
                    attachments.Where(a => a.IsImage).Select(a => a.FilePath).ToList(), null);
            }
            catch (Exception ex)
            {
                StopLoadingAnimation(loadingBorder);
                RemoveLoadingMessage(loadingBorder);
                AddMessage(ArabicError.Format("معالجة سؤالك", ex), false);
            }
            finally
            {
                _isBusy = false;
                _requestDiscarded = false;
                SetBusyUi(false);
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
                var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المساعد الذكي يريد تنفيذ العملية التالية:\n\n{description}\n\nالاستعلام:\n{sql}\n\n" + "قبل التنفيذ ستُنشأ نسخة أمان تلقائية من قاعدة البيانات، وسيُسجَّل الإجراء في سجل تدقيق كتابة الذكاء الاصطناعي، " + $"وأي عملية تؤثر في أكثر من {GeminiAIService.MaxAiWriteRows} صفًا ستُلغى كاملة.\n\nهل توافق على تنفيذ هذه العملية؟", "تأكيد تعديل قاعدة البيانات");
                return result;
            });
        }

        private async Task ExecuteDatabaseChangeAsync(string sql, string description, Button? executeButton = null)
        {
            // حصر كتابة AI بالمسؤول/المدير في الواجهة أيضًا؛ الخدمة
            // تفرضه مجددًا عند التنفيذ فلا يعتمد على إخفاء الزر.
            if (!GeminiAIService.CurrentUserCanWriteViaAi)
            {
                AddMessage(GeminiAIService.AiWriteDeniedMessage(
                    PermissionService.CurrentRole), false);
                return;
            }

            if (await ConfirmDatabaseChangeAsync(sql, description))
            {
                AddMessage("جاري إنشاء نسخة الأمان ثم تنفيذ التعديل...", false);
                var (success, message) = await _aiService.ExecuteNonQueryAsync(sql);
                if (success)
                {
                    // منع إعادة التنفيذ بالخطأ (تكرار INSERT عند الضغط مرتين)
                    if (executeButton != null)
                    {
                        executeButton.IsEnabled = false;
                        executeButton.Content = "تم التنفيذ ✓";
                    }
                    // رسالة الخدمة تحمل عدد الصفوف واسم نسخة الأمان
                    AddMessage(message ?? "تم تنفيذ التعديل بنجاح!", false);
                }
                else
                {
                    AddMessage($"لم يُنفَّذ التعديل:\n{message}", false);
                }
            }
        }

        private async Task AddClientFromJsonAsync(string json, List<string>? images = null)
        {
            // كتابة من بيانات استخرجها الذكاء الاصطناعي: نفس حصر
            // المدير ونسخة الأمان والتدقيق ككتابة SQL، لا مسار جانبي.
            if (!GeminiAIService.CurrentUserCanWriteViaAi)
            {
                AddMessage(GeminiAIService.AiWriteDeniedMessage(
                    PermissionService.CurrentRole), false);
                return;
            }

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
                    AddMessage("جاري إنشاء نسخة الأمان ثم إضافة العميل...", false);

                    // سجل التدقيق ونسخة الأمان قبل الكتابة، كمسار SQL تمامًا
                    var auditUser = CurrentUser.LoggedInUser;
                    AiWriteAuditEntry AuditEntry(string outcome, string? backup, string? detail)
                        => new AiWriteAuditEntry
                        {
                            Username = auditUser?.Username ?? string.Empty,
                            Role = auditUser?.Role.ToString() ?? string.Empty,
                            Operation = "ADD_CLIENT",
                            Sql = $"إضافة عميل من استخراج صورة: {name} (كود {client.ClientCode})",
                            Outcome = outcome,
                            RowsAffected = outcome == "Committed" ? 1 : null,
                            SafetyBackupPath = backup,
                            Detail = detail
                        };
                    try
                    {
                        GeminiAIService.AppendAiWriteAudit(AuditEntry("Started", null, null));
                    }
                    catch (Exception auditEx)
                    {
                        AddMessage($"تعذّرت كتابة سجل تدقيق كتابة الذكاء الاصطناعي، فلم يُضف العميل: {auditEx.Message}", false);
                        return;
                    }

                    var (backupPath, backupError) =
                        await GeminiAIService.CreateAiWriteSafetyBackupAsync();
                    if (backupPath == null)
                    {
                        try { GeminiAIService.AppendAiWriteAudit(AuditEntry("BackupFailed", null, backupError)); } catch { }
                        AddMessage($"تعذّر إنشاء نسخة الأمان قبل الكتابة، فلم يُضف العميل: {backupError}", false);
                        return;
                    }

                    using var context = new AppDbContext();
                    context.Clients.Add(client);
                    await context.SaveChangesAsync();

                    string auditWarning = string.Empty;
                    try
                    {
                        GeminiAIService.AppendAiWriteAudit(AuditEntry("Committed", backupPath, null));
                    }
                    catch (Exception auditEx)
                    {
                        auditWarning = $"\nتحذير: تعذّرت كتابة سطر إتمام سجل التدقيق: {auditEx.Message}";
                    }
                    AddMessage($"تم إضافة العميل '{name}' بنجاح بكود {client.ClientCode}! " +
                        $"نسخة الأمان قبل التنفيذ: {Path.GetFileName(backupPath)}{auditWarning}", false);
                }
            }
            catch (Exception ex)
            {
                AddMessage(ArabicError.Format("معالجة البيانات", ex), false);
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
                TableData = AIChatExportBuilder.CaptureTable(table, message),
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

            AIChatExportBuilder.EnsureTableData(entry);
            if (entry.TableData != null)
            {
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
                }

                var exportTableButton = new Button
                {
                    Content = "تصدير الجدول (Excel / HTML / PDF) 📊",
                    Margin = new Thickness(0, 4, 0, 0),
                    Padding = new Thickness(12, 4, 12, 4),
                    Background = new SolidColorBrush(Color.FromRgb(39, 174, 96)),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                var capturedEntry = entry;
                exportTableButton.Click += async (s, args) => await ExportTableAsync(capturedEntry);
                panel.Children.Add(exportTableButton);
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
                // التنفيذ للمسؤول/المدير فقط؛ لغيره زر معطّل يشرح السبب
                // بدل زر يبدو عاملًا ثم يفشل (والخدمة تفرض الحصر أصلًا).
                bool canWrite = GeminiAIService.CurrentUserCanWriteViaAi;
                var executeButton = new Button
                {
                    Content = canWrite ? "تنفيذ التعديل" : "تنفيذ التعديل (للمدير فقط)",
                    IsEnabled = canWrite,
                    ToolTip = canWrite
                        ? "تُنشأ نسخة أمان ويُسجَّل الإجراء قبل التنفيذ"
                        : GeminiAIService.AiWriteDeniedMessage(PermissionService.CurrentRole),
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
                bool canWrite = GeminiAIService.CurrentUserCanWriteViaAi;
                var addClientButton = new Button
                {
                    Content = canWrite ? "إضافة العميل" : "إضافة العميل (للمدير فقط)",
                    IsEnabled = canWrite,
                    ToolTip = canWrite
                        ? "تُنشأ نسخة أمان ويُسجَّل الإجراء قبل الإضافة"
                        : GeminiAIService.AiWriteDeniedMessage(PermissionService.CurrentRole),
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

        /// <summary>
        /// تصدير جدول نتيجة واحد عبر نواة التصدير الموحدة: حوار صيغ واحد
        /// (Excel/HTML/PDF/CSV) بقيم مكتوبة النوع وتنبيه اقتطاع داخل الملف.
        /// </summary>
        private async Task ExportTableAsync(ChatEntry entry)
        {
            if (_exportInProgress) return;
            AIChatExportBuilder.EnsureTableData(entry);
            if (entry.TableData == null) return;
            _exportInProgress = true;
            try
            {
                var document = AIChatExportBuilder.BuildTableDocument(
                    entry.TableData,
                    CompanyInfoService.CompanyName,
                    CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                    DateTime.Now);
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ArabicError.Format("تصدير الجدول", ex), "خطأ في التصدير",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportInProgress = false;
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
            // جداول النتائج تُحفظ بنسختها مكتوبة النوع حتى لا تضيع بعد إعادة الفتح
            foreach (var entry in _entries)
                AIChatExportBuilder.EnsureTableData(entry);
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
                        MessageBox.Show(ArabicError.Format("حفظ سجل المحادثة", ex), "تنبيه",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                    });
                }
            });
        }

        /// <summary>
        /// محادثة جديدة فارغة بهوية جديدة، دون تحميل أي سجل:
        /// حتى المحادثة المُرحّلة من الإصدار السابق تبقى في
        /// القائمة الجانبية ولا تُفتح من تلقاء نفسها.
        /// </summary>
        private void StartFreshChat()
        {
            _currentChatId = Guid.NewGuid().ToString("N");
            _entries.Clear();
            _suppressSidebarSelection = true;
            ChatHistoryList.SelectedItem = null;
            _suppressSidebarSelection = false;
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
                {
                    // استرجاع جدول النتائج المحفوظ للعرض والتصدير بعد إعادة الفتح
                    if (entry.TableData != null)
                        entry.Table = AIChatExportBuilder.RestoreTable(entry.TableData);
                    _entries.Add(entry);
                }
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
                        "تعذر قراءة سجل هذه المحادثة.\nتم الاحتفاظ بنسخة من الملف التالف وبدء محادثة فارغة.\n\n" +
                        ArabicError.Format("قراءة سجل المحادثة", ex),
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
                    GlobalSearchService.MatchesListQuery(
                        new[] { c.Title, c.Summary }, search)).ToList();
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
                // نفس نسخة الخدمة لعمر الصفحة: يُمسح سياق المحادثة فقط
                _aiService.ClearConversation();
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
            // نفس نسخة الخدمة لعمر الصفحة: يُمسح سياق المحادثة فقط
            _aiService.ClearConversation();
            UpdateConnectionStatus();
            QuestionTextBox.Focus();
        }

        // ================== نسخ وتصدير ==================
        private void CopyAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (_entries.Count == 0) return;
            SafeCopy(BuildTranscript());
        }

        /// <summary>
        /// تصدير المحادثة كاملة: HTML/PDF عبر نواة التصدير الموحدة (تشمل
        /// جداول النتائج كاملة)، أو TXT نصي بامتداده الصحيح. الصيغة تُحسم
        /// من الامتداد المكتوب أو فلتر الحوار، والامتداد النهائي يُفرض من
        /// المحتوى دائمًا فلا يخرج نص بامتداد HTML ولا العكس.
        /// </summary>
        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_entries.Count == 0)
            {
                MessageBox.Show("لا توجد محادثة لتصديرها.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_exportInProgress) return;

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "تصدير المحادثة",
                Filter = "ملف HTML (*.html)|*.html|ملف PDF (*.pdf)|*.pdf|ملف نصي (*.txt)|*.txt",
                FilterIndex = 1,
                DefaultExt = "html",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"محادثة-المساعد-{DateTime.Now:yyyyMMdd-HHmm}"
            };
            var owner = Window.GetWindow(this);
            var confirmed = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
            if (confirmed != true) return;

            var (kind, finalPath) = AIChatExportBuilder.ResolveChatExport(dlg.FileName, dlg.FilterIndex);
            _exportInProgress = true;
            try
            {
                foreach (var entry in _entries)
                    AIChatExportBuilder.EnsureTableData(entry);
                var entries = _entries.ToList();

                if (kind == ChatExportKind.Txt)
                {
                    var transcript = AIChatExportBuilder.BuildTranscript(entries);
                    await Task.Run(() => AIChatExportBuilder.WriteTextAtomically(finalPath, transcript));
                    MessageBox.Show($"تم تصدير المحادثة كملف نصي بنجاح إلى:\n{finalPath}",
                        "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    var document = AIChatExportBuilder.BuildChatDocument(
                        entries,
                        CompanyInfoService.CompanyName,
                        CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                        DateTime.Now);
                    var format = kind == ChatExportKind.Html ? ExportFormat.Html : ExportFormat.Pdf;
                    var result = await new ExportService().GenerateAsync(document, format, finalPath);
                    if (result.Success)
                        MessageBox.Show($"تم تصدير المحادثة بنجاح إلى:\n{result.FilePath}",
                            "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                    else if (!result.Cancelled)
                        MessageBox.Show(result.ErrorMessage, "خطأ في التصدير",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ArabicError.Format("حفظ الملف", ex), "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportInProgress = false;
            }
        }

        private string BuildTranscript() => AIChatExportBuilder.BuildTranscript(_entries);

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

    /// <summary>صيغ تصدير المحادثة: HTML/PDF عبر النواة، وTXT نصي بامتداده الصحيح.</summary>
    internal enum ChatExportKind
    {
        Html,
        Pdf,
        Txt
    }

    /// <summary>
    /// تحويل محادثة المساعد وجداول نتائجها إلى مستندات نواة التصدير
    /// الموحدة. جداول المساعد تصل نصوصًا منسقة («NULL» حرفية، مبالغ
    /// بفواصل آلاف ولاحقة «ج.م»، تواريخ نصية) لأن GeminiAIService يبني
    /// DataTable بلا أنواع؛ هنا تُستعاد الأنواع الحقيقية (رقم/مبلغ/تاريخ)
    /// قبل الحفظ والتصدير، وNULL تصبح خلية فارغة لا نصًا حرفيًا.
    /// </summary>
    internal static class AIChatExportBuilder
    {
        /// <summary>يطابق حد MaxRows في GeminiAIService (اقتطاع النتائج عنده).</summary>
        internal const int ResultRowCap = 100;

        private const string TruncationMarker = "تم اقتطاع باقي النتائج";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ================== الالتقاط مكتوب النوع ==================

        /// <summary>يضمن وجود النسخة القابلة للحفظ لجدول الرسالة إن وُجد.</summary>
        internal static void EnsureTableData(ChatEntry entry)
        {
            if (entry.TableData == null && entry.Table != null)
                entry.TableData = CaptureTable(entry.Table, entry.Text);
            if (entry.Table == null && entry.TableData != null)
                entry.Table = RestoreTable(entry.TableData);
        }

        /// <summary>
        /// يلتقط DataTable نتيجة كبيانات مكتوبة النوع قابلة للحفظ والتصدير.
        /// totalRows إن عُرف من مصدر النتيجة؛ وبدونه يُستدل على الاقتطاع
        /// المؤكد من علامته في نص الإجابة، وعلى المحتمل من بلوغ حد العرض.
        /// </summary>
        internal static ChatTableData? CaptureTable(DataTable? table, string? answerText = null,
            int? totalRows = null)
        {
            if (table == null || table.Columns.Count == 0)
                return null;

            var parsed = new List<List<ParsedCell>>();
            foreach (DataRow row in table.Rows)
            {
                var cells = new List<ParsedCell>();
                for (var c = 0; c < table.Columns.Count; c++)
                    cells.Add(Classify(row[c]));
                parsed.Add(cells);
            }

            var columnKinds = new ReportValueKind[table.Columns.Count];
            for (var c = 0; c < table.Columns.Count; c++)
                columnKinds[c] = ResolveColumnKind(parsed.Select(r => r[c].Kind));

            var data = new ChatTableData
            {
                Columns = table.Columns.Cast<DataColumn>().Select(col => col.ColumnName).ToList(),
                TotalRows = totalRows,
                Truncated = (totalRows.HasValue && totalRows.Value > table.Rows.Count)
                    || (answerText != null && answerText.Contains(TruncationMarker))
            };

            foreach (var row in parsed)
            {
                var cells = new List<ChatTableCell>();
                for (var c = 0; c < row.Count; c++)
                    cells.Add(ToStoredCell(row[c], columnKinds[c]));
                data.Rows.Add(cells);
            }
            return data;
        }

        private readonly struct ParsedCell
        {
            public ReportValueKind Kind { get; init; }
            public string Display { get; init; }
            public decimal? Number { get; init; }
            public DateTime? Date { get; init; }
        }

        private static ParsedCell TextCell(string display)
            => new() { Kind = ReportValueKind.Text, Display = display };

        private static ParsedCell Classify(object? raw)
        {
            switch (raw)
            {
                case null:
                case DBNull:
                    return new ParsedCell { Kind = ReportValueKind.Empty, Display = string.Empty };
                case DateTime dt:
                    return new ParsedCell
                    {
                        Kind = ReportValueKind.Date,
                        Date = dt,
                        Display = dt.ToString("yyyy-MM-dd", Inv)
                    };
                case DateTimeOffset dto:
                    return Classify(dto.LocalDateTime);
                case bool b:
                    return TextCell(b ? "نعم" : "لا");
                case byte[] bytes:
                    return TextCell($"[بيانات ثنائية {bytes.Length} بايت]");
                case decimal or double or float or int or long or short or byte
                    or uint or ulong or ushort or sbyte:
                    if (raw is double d && (double.IsNaN(d) || double.IsInfinity(d)))
                        return TextCell(d.ToString(Inv));
                    if (raw is float f && (float.IsNaN(f) || float.IsInfinity(f)))
                        return TextCell(f.ToString(Inv));
                    if (raw is double big && Math.Abs(big) > 7.9e28)
                        return TextCell(big.ToString(Inv));
                    var number = Convert.ToDecimal(raw, Inv);
                    return new ParsedCell
                    {
                        Kind = ReportValueKind.Number,
                        Number = number,
                        Display = number.ToString(Inv)
                    };
                case string s:
                    return ClassifyString(s);
                default:
                    return TextCell(Convert.ToString(raw, Inv) ?? string.Empty);
            }
        }

        private static ParsedCell ClassifyString(string raw)
        {
            var s = raw.Trim();
            // المساعد يكتب NULL حرفيًا مكان القيمة الفارغة — لا تخرج نصًا في أي ملف.
            if (s.Length == 0 || s == "NULL")
                return new ParsedCell { Kind = ReportValueKind.Empty, Display = string.Empty };

            // مبلغ منسق من المساعد: «1,234.50 ج.م». لاحقة مكررة
            // («ج.م ج.م» من إجابات محفوظة قديمة) تُنزع كلها قبل
            // التحليل فلا تبقى نصًا مكرر العملة في العرض/التصدير.
            if (s.EndsWith("ج.م", StringComparison.Ordinal))
            {
                var numericPart = s;
                while (numericPart.EndsWith("ج.م", StringComparison.Ordinal))
                    numericPart = numericPart
                        .Substring(0, numericPart.Length - "ج.م".Length).Trim();
                if (TryParseNumber(numericPart, out var money))
                    return new ParsedCell
                    {
                        Kind = ReportValueKind.Money,
                        Number = money,
                        Display = numericPart + " ج.م"
                    };
                return TextCell(raw);
            }

            if ((s.EndsWith("%", StringComparison.Ordinal) || s.EndsWith("٪", StringComparison.Ordinal))
                && TryParseNumber(s[..^1].Trim(), out var percent))
                return new ParsedCell
                {
                    Kind = ReportValueKind.Percent,
                    Number = percent / 100m,
                    Display = s
                };

            if (TryParseDate(s, out var date))
                return new ParsedCell
                {
                    Kind = ReportValueKind.Date,
                    Date = date,
                    Display = s
                };

            if (TryParseNumber(s, out var number))
                return new ParsedCell
                {
                    Kind = ReportValueKind.Number,
                    Number = number,
                    Display = s
                };

            return TextCell(raw);
        }

        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy/MM/dd",
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm",
            "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fff",
            // صيغ إدخال المساعد لا صيغ عرض: dd/MM/yyyy تبقى مقبولة
            // رغم أن العرض الموحد yyyy-MM-dd (حذفها في مسح v02.16.02
            // الآلي كان يحوّل تاريخ المساعد بهذه الصيغة إلى نص).
            "dd/MM/yyyy", "dd-MM-yyyy", "dd/MM/yyyy HH:mm:ss"
        };

        private static bool TryParseDate(string s, out DateTime date)
        {
            date = default;
            var normalized = NormalizeDigits(s);
            // تاريخ كامل بسنة رباعية فقط — لا نحوّل أكوادًا أو سنوات مفردة.
            if (normalized.Length < 8 || !normalized.Any(c => c == '-' || c == '/'))
                return false;
            return DateTime.TryParseExact(normalized, DateFormats, Inv,
                DateTimeStyles.None, out date);
        }

        private static bool TryParseNumber(string s, out decimal value)
        {
            value = 0m;
            var t = NormalizeDigits(s).Trim();
            if (t.Length == 0 || t.Any(char.IsLetter))
                return false; // لا ترميز علمي ولا وحدات نصية
            var unsigned = t.TrimStart('+', '-');
            var integerPart = unsigned.Split('.')[0].Replace(",", string.Empty);
            // صفر بادئ = كود/هاتف (0100...) لا رقم؛ وأكثر من 15 رقمًا يفقد
            // دقته في خلية Excel الرقمية فيبقى نصًا كما هو.
            if (integerPart.Length > 1 && integerPart.StartsWith("0", StringComparison.Ordinal))
                return false;
            if (t.Count(char.IsDigit) > 15)
                return false;
            return decimal.TryParse(t,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint
                | NumberStyles.AllowThousands, Inv, out value);
        }

        /// <summary>أرقام عربية مشرقية وفواصلها إلى صيغة قابلة للتحليل.</summary>
        private static string NormalizeDigits(string s)
        {
            var chars = s.Select(c => c switch
            {
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                '٫' => '.',
                '٬' => ',',
                _ => c
            }).ToArray();
            return new string(chars);
        }

        private static ReportValueKind ResolveColumnKind(IEnumerable<ReportValueKind> kinds)
        {
            var present = kinds.Where(k => k != ReportValueKind.Empty).Distinct().ToList();
            if (present.Count == 0)
                return ReportValueKind.Text;
            if (present.All(k => k is ReportValueKind.Number or ReportValueKind.Money))
                return present.Contains(ReportValueKind.Money)
                    ? ReportValueKind.Money
                    : ReportValueKind.Number;
            return present.Count == 1 ? present[0] : ReportValueKind.Text;
        }

        private static ChatTableCell ToStoredCell(ParsedCell cell, ReportValueKind columnKind)
        {
            if (cell.Kind == ReportValueKind.Empty)
                return new ChatTableCell { Kind = nameof(ReportValueKind.Empty) };
            return columnKind switch
            {
                ReportValueKind.Text => new ChatTableCell
                {
                    Kind = nameof(ReportValueKind.Text),
                    Text = cell.Display
                },
                ReportValueKind.Date => new ChatTableCell
                {
                    Kind = nameof(ReportValueKind.Date),
                    Date = cell.Date
                },
                _ => new ChatTableCell
                {
                    Kind = columnKind.ToString(),
                    Number = cell.Number
                }
            };
        }

        // ================== الاسترجاع للعرض ==================

        /// <summary>يعيد بناء DataTable العرض من النسخة المحفوظة (NULL تصبح فارغة).</summary>
        internal static DataTable? RestoreTable(ChatTableData? data)
        {
            if (data == null || data.Columns.Count == 0)
                return null;
            var table = new DataTable();
            foreach (var column in data.Columns)
                table.Columns.Add(column);
            foreach (var row in data.Rows)
            {
                var restored = table.NewRow();
                for (var c = 0; c < data.Columns.Count; c++)
                {
                    var cell = c < row.Count ? row[c] : null;
                    restored[c] = cell == null || cell.Kind == nameof(ReportValueKind.Empty)
                        ? DBNull.Value
                        : DisplayCell(cell);
                }
                table.Rows.Add(restored);
            }
            return table;
        }

        internal static string DisplayCell(ChatTableCell cell) => cell.Kind switch
        {
            nameof(ReportValueKind.Empty) => string.Empty,
            nameof(ReportValueKind.Text) => cell.Text ?? string.Empty,
            nameof(ReportValueKind.Money) => $"{(cell.Number ?? 0m).ToString("#,##0.00", Inv)} ج.م",
            nameof(ReportValueKind.Percent) => $"{((cell.Number ?? 0m) * 100m).ToString("0.##", Inv)}%",
            nameof(ReportValueKind.Date) => cell.Date.HasValue
                ? cell.Date.Value.ToString(
                    cell.Date.Value.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", Inv)
                : string.Empty,
            _ => (cell.Number ?? 0m).ToString("#,##0.##", Inv)
        };

        // ================== مستندات النواة ==================

        /// <summary>تنبيه اقتطاع صريح داخل الملف، أو null إن لا اقتطاع معروفًا/محتملًا.</summary>
        internal static string? TruncationWarning(ChatTableData data)
        {
            var shown = data.Rows.Count;
            if (data.TotalRows.HasValue && data.TotalRows.Value > shown)
                return $"تنبيه اقتطاع: المعروض {shown} صف من أصل {data.TotalRows.Value} صف — باقي النتائج غير موجودة في هذا الملف.";
            if (data.Truncated)
                return $"تنبيه اقتطاع: النتيجة مقتطعة عند {shown} صف والعدد الكلي غير متاح من المساعد — باقي النتائج غير موجودة في هذا الملف.";
            if (shown >= ResultRowCap)
                return $"تنبيه: الجدول عند حد عرض المساعد الأقصى ({ResultRowCap} صف) وقد يكون مقتطعًا والعدد الكلي غير متاح — إن شككت أعد السؤال بفلتر أضيق.";
            return null;
        }

        internal static TableSection BuildTableSection(ChatTableData data, string title)
        {
            var section = new TableSection { Title = title };
            for (var c = 0; c < data.Columns.Count; c++)
            {
                var kind = ColumnKind(data, c);
                var width = Math.Clamp(
                    Math.Max(data.Columns[c].Length,
                        data.Rows.Select(r => c < r.Count ? DisplayCell(r[c]).Length : 0)
                            .DefaultIfEmpty(0).Max()) + 4,
                    12, 42);
                section.Columns.Add(new ReportColumn(
                    $"col{c}", data.Columns[c], kind, width,
                    kind == ReportValueKind.Text ? ReportAlignment.Right : ReportAlignment.Center));
            }

            foreach (var row in data.Rows)
            {
                var cells = new List<ReportValue>();
                for (var c = 0; c < data.Columns.Count; c++)
                    cells.Add(c < row.Count ? ToReportValue(row[c]) : ReportValue.Empty);
                section.Rows.Add(ReportRow.Data(cells.ToArray()));
            }

            var warning = TruncationWarning(data);
            section.EmptyText = warning == null
                ? "لا توجد صفوف في جدول النتائج."
                : $"لا توجد صفوف في جدول النتائج. {warning}";
            if (warning != null && data.Rows.Count > 0)
                section.Rows.Add(ReportRow.Note(warning));
            return section;
        }

        private static ReportValueKind ColumnKind(ChatTableData data, int column)
        {
            foreach (var row in data.Rows)
            {
                if (column < row.Count
                    && row[column].Kind != nameof(ReportValueKind.Empty)
                    && Enum.TryParse<ReportValueKind>(row[column].Kind, out var kind))
                    return kind;
            }
            return ReportValueKind.Text;
        }

        private static ReportValue ToReportValue(ChatTableCell cell) => cell.Kind switch
        {
            nameof(ReportValueKind.Text) => ReportValue.FromText(cell.Text),
            nameof(ReportValueKind.Number) => ReportValue.FromNumber(cell.Number ?? 0m),
            nameof(ReportValueKind.Money) => ReportValue.FromMoney(cell.Number ?? 0m),
            nameof(ReportValueKind.Percent) => ReportValue.FromPercent(cell.Number ?? 0m),
            nameof(ReportValueKind.Date) => cell.Date.HasValue
                ? ReportValue.FromDate(cell.Date.Value)
                : ReportValue.Empty,
            _ => ReportValue.Empty
        };

        /// <summary>مستند جدول نتيجة واحد (Excel/HTML/PDF/CSV من نفس الزر).</summary>
        internal static ReportDocument BuildTableDocument(ChatTableData data,
            string officeName, string? logoPath, DateTime issuedAt)
        {
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = logoPath,
                    ReportType = "نتيجة المساعد الذكي",
                    Title = "نتيجة المساعد الذكي",
                    AppliedFilters = new List<string> { $"عدد الصفوف: {data.Rows.Count}" },
                    IssuedAt = issuedAt
                }
            };
            var table = BuildTableSection(data, "النتيجة");
            table.SheetName = "النتيجة";
            document.Sections.Add(table);
            return document;
        }

        /// <summary>
        /// مستند المحادثة كاملة: كل رسالة مجموعة فيها نصها ومرفقاتها
        /// واستعلامها وجدول نتائجها كاملًا — لا يُحذف جدول ولا يُلخَّص.
        /// </summary>
        internal static ReportDocument BuildChatDocument(IReadOnlyList<ChatEntry> entries,
            string officeName, string? logoPath, DateTime issuedAt)
        {
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = logoPath,
                    ReportType = "محادثة المساعد الذكي",
                    Title = "محادثة المساعد الذكي",
                    PeriodText = entries.Count == 0
                        ? null
                        : $"{entries[0].Time:yyyy/MM/dd HH:mm} - {entries[^1].Time:yyyy/MM/dd HH:mm}",
                    AppliedFilters = new List<string> { $"عدد الرسائل: {entries.Count}" },
                    IssuedAt = issuedAt
                }
            };

            foreach (var entry in entries)
            {
                EnsureTableData(entry);
                var group = new GroupSection
                {
                    Title = $"{(entry.IsUser ? "أنت" : "المساعد")} — {entry.Time:yyyy/MM/dd HH:mm}",
                    SheetName = "المحادثة"
                };
                group.Children.Add(new TextSection
                {
                    Paragraphs = SplitLines(entry.Text)
                });

                if (entry.AttachedFiles != null && entry.AttachedFiles.Count > 0)
                {
                    group.Children.Add(new TextSection
                    {
                        Title = "المرفقات",
                        Paragraphs = entry.AttachedFiles
                            .Select(f => $"• {f.FileName} ({f.SizeText})").ToList()
                    });
                }

                if (entry.TableData != null)
                {
                    group.Children.Add(BuildTableSection(entry.TableData,
                        $"جدول النتائج ({entry.TableData.Rows.Count} صف)"));
                }

                if (!string.IsNullOrWhiteSpace(entry.Sql))
                {
                    group.Children.Add(new TextSection
                    {
                        Title = "الاستعلام",
                        Paragraphs = SplitLines(entry.Sql)
                    });
                }

                document.Sections.Add(group);
            }
            return document;
        }

        private static List<string> SplitLines(string? text)
        {
            var lines = (text ?? string.Empty)
                .Replace("\r\n", "\n").Replace('\r', '\n')
                .Split('\n')
                .Select(line => line.Length == 0 ? " " : line)
                .ToList();
            while (lines.Count > 1 && lines[^1] == " ")
                lines.RemoveAt(lines.Count - 1);
            return lines.Count == 0 ? new List<string> { " " } : lines;
        }

        // ================== النصي وتوجيه الصيغة ==================

        /// <summary>نسخة نصية كاملة تشمل جداول النتائج وتنبيه الاقتطاع.</summary>
        internal static string BuildTranscript(IReadOnlyList<ChatEntry> entries)
        {
            var sb = new StringBuilder();
            foreach (var entry in entries)
            {
                EnsureTableData(entry);
                sb.AppendLine($"[{entry.Time:yyyy/MM/dd HH:mm}] {(entry.IsUser ? "أنت" : "المساعد")}:");
                sb.AppendLine(entry.Text);
                if (entry.AttachedFiles != null && entry.AttachedFiles.Count > 0)
                    sb.AppendLine("المرفقات: " + string.Join("، ",
                        entry.AttachedFiles.Select(f => f.FileName)));
                if (entry.TableData != null)
                {
                    sb.AppendLine($"جدول النتائج ({entry.TableData.Rows.Count} صف):");
                    sb.AppendLine(string.Join("\t",
                        entry.TableData.Columns.Select(SanitizeTranscriptCell)));
                    foreach (var row in entry.TableData.Rows)
                        sb.AppendLine(string.Join("\t",
                            row.Select(cell => SanitizeTranscriptCell(DisplayCell(cell)))));
                    var warning = TruncationWarning(entry.TableData);
                    if (warning != null)
                        sb.AppendLine(warning);
                }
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

        /// <summary>
        /// خلية في النسخة النصية المفصولة بتابات: لا كسر للصفوف، ولا صيغة
        /// حية إن لُصقت في Excel (بادئات = + - @ تُعادَل بعلامة اقتباس).
        /// </summary>
        private static string SanitizeTranscriptCell(string? cell)
        {
            var value = (cell ?? string.Empty)
                .Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
            var trimmed = value.TrimStart();
            if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]))
                value = "'" + value;
            return value;
        }

        /// <summary>
        /// حسم صيغة تصدير المحادثة: امتداد مكتوب معروف يغلب فلتر الحوار،
        /// والامتداد النهائي يُفرض من المحتوى دائمًا (لا TXT بامتداد كاذب).
        /// </summary>
        internal static (ChatExportKind Kind, string FinalPath) ResolveChatExport(
            string fileName, int filterIndex)
        {
            var extension = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
            var kind = extension switch
            {
                "html" or "htm" => ChatExportKind.Html,
                "pdf" => ChatExportKind.Pdf,
                "txt" => ChatExportKind.Txt,
                _ => filterIndex switch
                {
                    2 => ChatExportKind.Pdf,
                    3 => ChatExportKind.Txt,
                    _ => ChatExportKind.Html
                }
            };
            var canonical = kind switch
            {
                ChatExportKind.Html => "html",
                ChatExportKind.Pdf => "pdf",
                _ => "txt"
            };
            return (kind, Path.ChangeExtension(fileName, canonical));
        }

        /// <summary>كتابة نصية ذرية: مؤقت في نفس المجلد ثم نقل فوق الهدف.</summary>
        internal static void WriteTextAtomically(string path, string content)
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath)!;
            Directory.CreateDirectory(directory);
            var tempPath = Path.Combine(directory,
                $".{Path.GetFileNameWithoutExtension(fullPath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(tempPath, content, Encoding.UTF8);
                File.Move(tempPath, fullPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch { /* مؤقت يتيم أفضل من إخفاء الخطأ الأصلي */ }
                throw;
            }
        }
    }

}
