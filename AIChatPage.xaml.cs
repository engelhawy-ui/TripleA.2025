using SimpleAccountingAppNew.Views;
using System.Data;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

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

    public partial class AIChatPage : ShellHostedPage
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
        private static readonly string AiDataDir = AppProfile.LocalPath("AI");
        private static readonly string LegacyDir = AppProfile.RoamingPath("TripleA");
        private static string ChatsDir => Path.Combine(AiDataDir, "chats");
        private static string ChatsListPath => Path.Combine(AiDataDir, "chats-list.json");
        private static string ThemePath => Path.Combine(AiDataDir, "theme-preference.txt");

        public AIChatPage()
        {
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
        public override bool HasUnsavedChanges =>
            (_isBusy && !_requestDiscarded)
            || !string.IsNullOrWhiteSpace(QuestionTextBox.Text)
            || _attachedFiles.Count > 0;

        private System.Threading.Tasks.Task<bool> SaveDraftForLeaveAsync()
        {
            if (!HasUnsavedChanges)
                return System.Threading.Tasks.Task.FromResult(true);
            AppDialogs.Show(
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
            NavigateToRoute(SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home);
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
    }
}
