using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
        private int _loadingDotCount = 0;

        private readonly List<ChatEntry> _entries = new List<ChatEntry>();
        private readonly List<UIElement> _bubbles = new List<UIElement>();
        private readonly List<ChatHistoryItem> _chatHistoryItems = new List<ChatHistoryItem>();

        private static readonly string HistoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TripleA", "chat-history.json");

        private static readonly string ChatsListPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TripleA", "chats-list.json");

        private readonly List<string> _attachedImages = new List<string>();
        private readonly List<AttachedFile> _attachedFiles = new List<AttachedFile>();

        public AIChatPage()
        {
            InitializeComponent();
            _aiService = new GeminiAIService();
            UpdateConnectionStatus();
            LoadChatsList();
            LoadHistory();
            LoadThemePreference();
        }

        // ================== التنقل ==================
        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var currentWindow = Window.GetWindow(this);
            if (currentWindow != null)
            {
                currentWindow.Hide();
                var homePage = new HomePage();
                homePage.Show();
                currentWindow.Close();
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }

        // ================== مربع الإدخال ==================
        private void QuestionTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // تكبير مربع الإدخال تلقائياً مع الكتابة
            var textBox = sender as TextBox;
            if (textBox != null)
            {
                var lines = textBox.Text.Split('\n').Length;
                textBox.MinHeight = Math.Min(32, 40 + lines * 16);
            }

            // عرض الاقتراحات
            var text = QuestionTextBox.Text;
            if (text == "اكتب سؤالك هنا...")
            {
                text = "";
            }

            ShowSuggestions(text);
        }

        private void ShowSuggestions(string text)
        {
            if (SuggestionsPopup == null || SuggestionsPanel == null)
                return;

            if (string.IsNullOrWhiteSpace(text) || text.Length < 2)
            {
                SuggestionsPopup.IsOpen = false;
                return;
            }

            var suggestions = GetSuggestions(text);
            if (suggestions.Count == 0)
            {
                SuggestionsPopup.IsOpen = false;
                return;
            }

            SuggestionsPanel.Children.Clear();
            foreach (var suggestion in suggestions)
            {
                var button = new Button
                {
                    Content = suggestion,
                    Background = new SolidColorBrush(Colors.White),
                    Foreground = new SolidColorBrush(Colors.Black),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(224, 224, 224)),
                    Padding = new Thickness(10, 5, 10, 5),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Cursor = Cursors.Hand
                };
                button.Click += (s, e) =>
                {
                    QuestionTextBox.Text = suggestion;
                    QuestionTextBox.SelectionStart = suggestion.Length;
                    QuestionTextBox.SelectionLength = 0;
                    SuggestionsPopup.IsOpen = false;
                };
                SuggestionsPanel.Children.Add(button);
            }

            SuggestionsPopup.IsOpen = true;
        }

        private List<string> GetSuggestions(string text)
        {
            var suggestions = new List<string>();
            var commonQuestions = new[]
            {
                "كم رصيد العملاء؟",
                "من هم الموردين المدينين؟",
                "كم في الخزينة الآن؟",
                "كم العقد المنتهية؟",
                "ما إجمالي الإيرادات هذا الشهر؟",
                "كم عدد المشاريع النشطة؟",
                "ما إجمالي المصاريف هذا الشهر؟",
                "كم عدد العملاء الجدد؟",
                "كم عدد الموظفين؟",
                "ما رصيد كاش؟",
                "ما رصيد البنك؟",
                "ما رصيد المحفظة؟",
                "ما رصيد العهدة؟"
            };

            foreach (var question in commonQuestions)
            {
                if (question.Contains(text, StringComparison.OrdinalIgnoreCase))
                {
                    suggestions.Add(question);
                }
            }

            return suggestions;
        }

        private void QuickQuestionsButton_Click(object sender, RoutedEventArgs e)
        {
            ShowAllSuggestions();
        }

        private void ShowAllSuggestions()
        {
            if (SuggestionsPopup == null || SuggestionsPanel == null)
                return;

            var allQuestions = new[]
            {
                "كم رصيد العملاء؟",
                "من هم الموردين المدينين؟",
                "كم في الخزينة الآن؟",
                "كم العقد المنتهية؟",
                "ما إجمالي الإيرادات هذا الشهر؟",
                "كم عدد المشاريع النشطة؟",
                "ما إجمالي المصاريف هذا الشهر؟",
                "كم عدد العملاء الجدد؟",
                "كم عدد الموظفين؟",
                "ما رصيد كاش؟",
                "ما رصيد البنك؟",
                "ما رصيد المحفظة؟",
                "ما رصيد العهدة؟",
                "كم رصيد الكاش؟",
                "كم رصيد البنك؟",
                "كم رصيد المحفظة؟",
                "كم رصيد العهدة؟",
                "كم عدد العملاء؟",
                "كم عدد الموردين؟",
                "كم عدد العقود؟",
                "ارصدة الخزينة",
                "وارد اليوم",
                "منصرف اليوم",
                "وارد امس",
                "منصرف امس"
            };

            SuggestionsPanel.Children.Clear();
            foreach (var question in allQuestions)
            {
                var button = new Button
                {
                    Content = question,
                    Background = new SolidColorBrush(Color.FromRgb(248, 249, 250)),
                    Foreground = new SolidColorBrush(Color.FromRgb(52, 73, 94)),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(15, 8, 15, 8),
                    Margin = new Thickness(0, 2, 0, 2),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Cursor = Cursors.Hand
                };

                button.Click += (s, e) =>
                {
                    QuestionTextBox.Text = question;
                    QuestionTextBox.SelectionStart = question.Length;
                    QuestionTextBox.SelectionLength = 0;
                    SuggestionsPopup.IsOpen = false;
                };

                SuggestionsPanel.Children.Add(button);
            }

            SuggestionsPopup.IsOpen = true;
        }

        private void QuestionTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    // Shift+Enter: إدراج سطر جديد
                    var textBox = sender as TextBox;
                    if (textBox != null)
                    {
                        int caretIndex = textBox.CaretIndex;
                        textBox.Text = textBox.Text.Insert(caretIndex, "\n");
                        textBox.CaretIndex = caretIndex + 1;
                        e.Handled = true;
                    }
                }
                else
                {
                    // Enter فقط: إرسال الرسالة
                    e.Handled = true;
                    if (!_isBusy)
                    {
                        string question = QuestionTextBox.Text.Trim();
                        if (!string.IsNullOrEmpty(question) && question != "اكتب سؤالك هنا...")
                        {
                            _isBusy = true;
                            CancelButton.Visibility = Visibility.Visible;
                            AddMessage(question, true, null, null, null, null, new List<AttachedFile>(_attachedFiles));
                            QuestionTextBox.Text = string.Empty;
                            QuestionTextBox.MinHeight = 40;

                            var loadingMessage = AddLoadingMessage();
                            StartLoadingAnimation(loadingMessage);

                            _ = Task.Run(async () =>
                            {
                                try
                                {
                                    var imageFiles = _attachedFiles.Where(f => f.IsImage).Select(f => f.FilePath).ToList();
                                    var (answer, table, sql, extractedJson) = await _aiService.AskAsync(question, imageFiles);
                                    Dispatcher.Invoke(() =>
                                    {
                                        StopLoadingAnimation(loadingMessage);
                                        RemoveLoadingMessage(loadingMessage);
                                        AddMessage(answer, false, table, sql, extractedJson, null, new List<AttachedFile>(_attachedFiles));
                                        _isBusy = false;
                                        CancelButton.Visibility = Visibility.Collapsed;
                                        UpdateConnectionStatus();
                                        // مسح المرفقات بعد الإرسال
                                        _attachedFiles.Clear();
                                        _attachedImages.Clear();
                                        UpdateAttachedFilesPanel();
                                    });
                                }
                                catch (Exception ex)
                                {
                                    Dispatcher.Invoke(() =>
                                    {
                                        StopLoadingAnimation(loadingMessage);
                                        RemoveLoadingMessage(loadingMessage);
                                        AddMessage($"حدث خطأ: {ex.Message}", false);
                                        _isBusy = false;
                                        CancelButton.Visibility = Visibility.Collapsed;
                                        UpdateConnectionStatus();
                                    });
                                }
                            });
                        }
                    }
                }
            }
        }

        private void QuestionTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // معالجة لصق الصور (Ctrl+V)
            if (e.Key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                if (Clipboard.ContainsImage())
                {
                    e.Handled = true;
                    PasteImageFromClipboard();
                }
            }
        }

        private void PasteImageFromClipboard()
        {
            try
            {
                if (Clipboard.ContainsImage())
                {
                    var image = Clipboard.GetImage();
                    if (image != null)
                    {
                        // حفظ الصورة في ملف مؤقت
                        string tempPath = Path.Combine(Path.GetTempPath(), $"pasted_image_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                        
                        using (var fileStream = new FileStream(tempPath, FileMode.Create))
                        {
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create((BitmapSource)image));
                            encoder.Save(fileStream);
                        }

                        // إضافة الصورة كملف مرفق
                        var attachedFile = new AttachedFile
                        {
                            FilePath = tempPath,
                            FileName = Path.GetFileName(tempPath),
                            IsImage = true
                        };

                        _attachedFiles.Add(attachedFile);
                        _attachedImages.Add(tempPath);
                        UpdateAttachedFilesPanel();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء لصق الصورة: {ex.Message}", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void QuestionTextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (QuestionTextBox.Text == "اكتب سؤالك هنا...")
            {
                QuestionTextBox.Text = string.Empty;
                QuestionTextBox.Foreground = new SolidColorBrush(Color.FromRgb(44, 62, 80));
            }
        }

        private void QuestionTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(QuestionTextBox.Text))
            {
                QuestionTextBox.Text = "اكتب سؤالك هنا...";
                QuestionTextBox.Foreground = new SolidColorBrush(Color.FromRgb(189, 195, 199));
                QuestionTextBox.MinHeight = 40;
            }
        }

        // ================== الإرسال ==================
        private async void SendButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;

            string question = QuestionTextBox.Text.Trim();
            if (string.IsNullOrEmpty(question) || question == "اكتب سؤالك هنا...")
            {
                MessageBox.Show("الرجاء كتابة سؤال أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _isBusy = true;
            SendButton.IsEnabled = false;
            CancelButton.Visibility = Visibility.Visible;
            AddMessage(question, true, null, null, null, null, new List<AttachedFile>(_attachedFiles));
            QuestionTextBox.Text = string.Empty;
            QuestionTextBox.MinHeight = 40;

            var loadingMessage = AddLoadingMessage();
            StartLoadingAnimation(loadingMessage);

            try
            {
                var imageFiles = _attachedFiles.Where(f => f.IsImage).Select(f => f.FilePath).ToList();
                var (answer, table, sql, extractedJson) = await _aiService.AskAsync(question, imageFiles);
                StopLoadingAnimation(loadingMessage);
                RemoveLoadingMessage(loadingMessage);
                AddMessage(answer, false, table, sql, extractedJson, null, new List<AttachedFile>(_attachedFiles));
            }
            catch (Exception ex)
            {
                StopLoadingAnimation(loadingMessage);
                RemoveLoadingMessage(loadingMessage);
                AddMessage($"حدث خطأ: {ex.Message}", false);
            }
            finally
            {
                _isBusy = false;
                SendButton.IsEnabled = true;
                CancelButton.Visibility = Visibility.Collapsed;
                UpdateConnectionStatus();
                // مسح المرفقات بعد الإرسال
                _attachedFiles.Clear();
                _attachedImages.Clear();
                UpdateAttachedFilesPanel();
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
            {
                _aiService.CancelRequest();
            }
        }

        private void CloseSidebar_Click(object sender, RoutedEventArgs e)
        {
            ChatHistorySidebar.Visibility = Visibility.Collapsed;
        }

        private void OpenSidebar_Click(object sender, RoutedEventArgs e)
        {
            ChatHistorySidebar.Visibility = Visibility.Visible;
            LoadChatHistory();
        }

        private void ChatSearchBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (ChatSearchBox.Text == "🔍 ابحث في المحادثات...")
            {
                ChatSearchBox.Text = "";
                ChatSearchBox.Foreground = new SolidColorBrush(Colors.Black);
            }
        }

        private void ChatSearchBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(ChatSearchBox.Text))
            {
                ChatSearchBox.Text = "🔍 ابحث في المحادثات...";
                ChatSearchBox.Foreground = new SolidColorBrush(Color.FromRgb(189, 195, 199));
            }
        }

        private void ChatSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string searchText = ChatSearchBox.Text;
            if (searchText == "🔍 ابحث في المحادثات...")
            {
                searchText = "";
            }

            FilterChatHistory(searchText);
        }

        private void FilterChatHistory(string searchText)
        {
            if (string.IsNullOrWhiteSpace(searchText))
            {
                // عرض جميع المحادثات
                LoadChatHistory();
                return;
            }

            // تصفية المحادثات بناءً على نص البحث
            var filteredChats = _chatHistoryItems
                .Where(c => c.Title.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                           c.Summary.Contains(searchText, StringComparison.OrdinalIgnoreCase))
                .ToList();

            ChatHistoryList.ItemsSource = filteredChats;
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var settingsWindow = new Views.Settings.AISettingsWindow();
            settingsWindow.Owner = Window.GetWindow(this);
            settingsWindow.ShowDialog();
            
            // إعادة تهيئة الخدمة بعد تغيير المفتاح
            _aiService = new GeminiAIService();
            UpdateConnectionStatus();
        }

        private void QuickQuestion_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string question)
            {
                QuestionTextBox.Text = question;
                SendButton_Click(sender, e);
            }
        }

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

        private async Task ExecuteDatabaseChangeAsync(string sql, string description)
        {
            if (await ConfirmDatabaseChangeAsync(sql, description))
            {
                AddMessage("جاري تنفيذ التعديل...", false);

                var (success, error) = await _aiService.ExecuteNonQueryAsync(sql);
                if (success)
                {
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
                // استخراج النص من الصور باستخدام PaddleOCR أولاً
                string extractedText = "";
                if (images != null && images.Count > 0)
                {
                    AddMessage("جاري استخراج النص من الصور...", false);
                    foreach (var imagePath in images)
                    {
                        var text = await ExtractTextFromImageAsync(imagePath);
                        extractedText += text + "\n";
                    }
                    AddMessage($"تم استخراج النص:\n{extractedText}", false);
                }

                // تحليل JSON البسيط
                var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;

                string name = "";
                string clientCode = "";
                string address = "";
                string phone = "";
                string idCard = "";

                if (root.TryGetProperty("اسم_العميل", out var nameProp))
                    name = nameProp.GetString() ?? "";
                if (root.TryGetProperty("رقم_العميل", out var codeProp))
                    clientCode = codeProp.GetString() ?? "";
                if (root.TryGetProperty("العنوان", out var addrProp))
                    address = addrProp.GetString() ?? "";
                if (root.TryGetProperty("رقم_الهاتف", out var phoneProp))
                    phone = phoneProp.GetString() ?? "";
                if (root.TryGetProperty("رقم_البطاقة", out var idProp))
                    idCard = idProp.GetString() ?? "";

                // إذا لم يتم استخراج البيانات من JSON، حاول من النص المستخرج
                if (string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(extractedText))
                {
                    AddMessage("لم يتم استخراج البيانات من JSON، سيتم محاولة استخراجها من النص...", false);
                    // يمكن إضافة منطق تحليل النص هنا
                }

                if (string.IsNullOrEmpty(name))
                {
                    AddMessage("لم يتم استخراج اسم العميل من الصورة.", false);
                    return;
                }

                // استخدام EF Core بدلاً من SQL المباشر
                var client = new Client
                {
                    OwnerName = name,
                    ClientCode = string.IsNullOrEmpty(clientCode) ? GenerateClientCode() : clientCode,
                    Address = address,
                    PhoneNumber = phone,
                    IDCardNumber = idCard
                };

                if (await ConfirmDatabaseChangeAsync("", $"إضافة العميل: {name}"))
                {
                    AddMessage("جاري إضافة العميل...", false);

                    using var context = new AppDbContext();
                    context.Clients.Add(client);
                    await context.SaveChangesAsync();

                    AddMessage($"تم إضافة العميل '{name}' بنجاح!", false);
                }
            }
            catch (Exception ex)
            {
                AddMessage($"خطأ في معالجة البيانات: {ex.Message}", false);
            }
        }

        private string GenerateClientCode()
        {
            // توليد كود عميل تلقائي
            using var context = new AppDbContext();
            var lastClient = context.Clients.OrderByDescending(c => c.ID).FirstOrDefault();
            if (lastClient == null) return "CL001";
            
            // استخراج الرقم من الكود
            var lastNum = 0;
            var code = lastClient.ClientCode;
            if (code.Length > 2 && int.TryParse(code.Substring(2), out var num))
            {
                lastNum = num;
            }
            
            return $"CL{(lastNum + 1):D3}";
        }

        private async Task<string> ExtractTextFromImageAsync(string imagePath)
        {
            try
            {
                using var httpClient = new HttpClient();
                var imageBytes = File.ReadAllBytes(imagePath);
                var base64Image = Convert.ToBase64String(imageBytes);

                var requestBody = new
                {
                    image = $"data:image/jpeg;base64,{base64Image}"
                };

                var jsonContent = System.Text.Json.JsonSerializer.Serialize(requestBody);
                var content = new StringContent(jsonContent, System.Text.Encoding.UTF8, "application/json");

                var response = await httpClient.PostAsync("http://localhost:5000/ocr", content);
                var responseContent = await response.Content.ReadAsStringAsync();
                var jsonDoc = System.Text.Json.JsonDocument.Parse(responseContent);

                if (jsonDoc.RootElement.TryGetProperty("text", out var textProp))
                {
                    return textProp.GetString() ?? "";
                }

                return "";
            }
            catch (Exception ex)
            {
                return $"خطأ في استخراج النص: {ex.Message}";
            }
        }

        // ================== رفع الصور والملفات ==================
        private void UploadImageButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "الصور|*.jpg;*.jpeg;*.png;*.bmp;*.gif|المستندات|*.pdf;*.doc;*.docx;*.txt|جميع الملفات|*.*",
                Title = "اختر صورة أو ملف",
                Multiselect = true
            };

            if (dlg.ShowDialog() == true)
            {
                foreach (var fileName in dlg.FileNames)
                {
                    var extension = Path.GetExtension(fileName).ToLower();
                    var isImage = new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif" }.Contains(extension);

                    var attachedFile = new AttachedFile
                    {
                        FilePath = fileName,
                        FileName = Path.GetFileName(fileName),
                        IsImage = isImage,
                        FileIcon = GetFileIcon(extension)
                    };

                    _attachedFiles.Add(attachedFile);

                    if (isImage)
                    {
                        _attachedImages.Add(fileName);
                    }
                }
                UpdateAttachedFilesPanel();
            }
        }

        private string GetFileIcon(string extension)
        {
            return extension switch
            {
                ".pdf" => "📄",
                ".doc" or ".docx" => "📝",
                ".xls" or ".xlsx" => "📊",
                ".txt" => "📃",
                ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" => "🖼️",
                _ => "📎"
            };
        }

        private void UpdateAttachedFilesPanel()
        {
            AttachedFilesPanel.Items.Clear();
            foreach (var file in _attachedFiles)
            {
                AttachedFilesPanel.Items.Add(file);
            }
        }

        private void RemoveFile_Click(object sender, MouseButtonEventArgs e)
        {
            string filePathTag = "";
            
            if (sender is Border border && border.Tag is string filePath)
            {
                filePathTag = filePath;
            }
            else if (sender is TextBlock textBlock && textBlock.Tag is string filePathTagValue)
            {
                filePathTag = filePathTagValue;
            }

            if (!string.IsNullOrEmpty(filePathTag))
            {
                var file = _attachedFiles.FirstOrDefault(f => f.FilePath == filePathTag);
                if (file != null)
                {
                    _attachedFiles.Remove(file);
                    if (file.IsImage)
                    {
                        _attachedImages.Remove(filePathTag);
                    }
                    UpdateAttachedFilesPanel();
                }
            }
        }

        // ================== عرض المرفقات في الشات ==================
        private void AddFileAttachmentBorder(StackPanel panel, string filePath)
        {
            try
            {
                var extension = Path.GetExtension(filePath).ToLower();
                var isImage = new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif" }.Contains(extension);

                if (isImage)
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(filePath);
                    bitmap.EndInit();

                    var image = new System.Windows.Controls.Image
                    {
                        Source = bitmap,
                        MaxWidth = 300,
                        MaxHeight = 200,
                        Margin = new Thickness(0, 5, 0, 0),
                        Stretch = Stretch.Uniform
                    };
                    panel.Children.Add(image);
                }
                else
                {
                    var icon = GetFileIcon(extension);
                    var textBlock = new TextBlock
                    {
                        Text = $"{icon} {Path.GetFileName(filePath)}",
                        Foreground = new SolidColorBrush(Color.FromRgb(52, 152, 219)),
                        Margin = new Thickness(0, 5, 0, 0),
                        FontSize = 12,
                        Cursor = Cursors.Hand
                    };
                    panel.Children.Add(textBlock);
                }
            }
            catch
            {
                var textBlock = new TextBlock
                {
                    Text = $"📎 {Path.GetFileName(filePath)}",
                    Foreground = new SolidColorBrush(Color.FromRgb(52, 152, 219)),
                    Margin = new Thickness(0, 5, 0, 0),
                    FontSize = 12
                };
                panel.Children.Add(textBlock);
            }
        }

        // ================== عرض الصور في الشات (للتوافق مع الكود القديم) ==================
        private void AddImageAttachmentBorder(StackPanel panel, string imagePath)
        {
            AddFileAttachmentBorder(panel, imagePath);
        }

        // ================== أزرار جديدة ==================
        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            if (_entries.Count == 0)
            {
                MessageBox.Show("لا توجد محادثة لتصديرها.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "ملف HTML (*.html)|*.html|ملف نصي (*.txt)|*.txt",
                FileName = $"محادثة-المساعد-{DateTime.Now:yyyyMMdd-HHmm}"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    if (dlg.FileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                    {
                        ExportToHTML(dlg.FileName);
                        MessageBox.Show("تم تصدير المحادثة كـ HTML بنجاح. يمكنك فتح الملف في المتصفح وطباعته كـ PDF.", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        File.WriteAllText(dlg.FileName, BuildTranscript(), Encoding.UTF8);
                        MessageBox.Show("تم تصدير المحادثة كملف نصي بنجاح.", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("تعذر حفظ الملف: " + ex.Message, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void CopyAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (_entries.Count == 0) return;
            SafeCopy(BuildTranscript());
        }

        private void NewChatButton_Click(object sender, RoutedEventArgs e)
        {
            if (_entries.Count == 0) return;

            if (MessageBox.Show(
                    "سيتم مسح المحادثة الحالية وسجلها المحفوظ. هل تريد المتابعة؟",
                    "محادثة جديدة",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            foreach (var b in _bubbles) ChatMessagesPanel.Children.Remove(b);
            _bubbles.Clear();
            _entries.Clear();
            SaveHistory();

            _aiService = new GeminiAIService();
            UpdateConnectionStatus();
        }

        private string BuildTranscript()
        {
            var sb = new StringBuilder();
            foreach (var entry in _entries)
            {
                sb.AppendLine($"[{entry.Time:yyyy/MM/dd HH:mm}] {(entry.IsUser ? "أنت" : "المساعد")}:");
                sb.AppendLine(entry.Text);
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
            sb.AppendLine("<html dir='rtl' lang='ar'>");
            sb.AppendLine("<head>");
            sb.AppendLine("<meta charset='UTF-8'>");
            sb.AppendLine("<title>المساعد الذكي - TRIPLE.A</title>");
            sb.AppendLine("<style>");
            sb.AppendLine("body { font-family: Arial, sans-serif; margin: 20px; background-color: #f5f5f5; }");
            sb.AppendLine(".container { max-width: 800px; margin: 0 auto; background-color: white; padding: 20px; border-radius: 10px; box-shadow: 0 2px 10px rgba(0,0,0,0.1); }");
            sb.AppendLine(".header { text-align: center; color: #3498DB; font-size: 24px; font-weight: bold; margin-bottom: 20px; padding-bottom: 10px; border-bottom: 2px solid #3498DB; }");
            sb.AppendLine(".entry { margin: 15px 0; padding: 15px; border-radius: 8px; border: 1px solid #e0e0e0; }");
            sb.AppendLine(".user-entry { background-color: #e6f2ff; border-right: 4px solid #3498DB; }");
            sb.AppendLine(".ai-entry { background-color: #f5f5f5; border-right: 4px solid #95a5a6; }");
            sb.AppendLine(".timestamp { font-size: 12px; color: #7f8c8d; margin-bottom: 5px; }");
            sb.AppendLine(".message { font-size: 14px; line-height: 1.6; }");
            sb.AppendLine(".sql { background-color: #f8f9fa; padding: 10px; border-radius: 5px; font-family: monospace; font-size: 12px; margin-top: 10px; color: #2c3e50; }");
            sb.AppendLine(".attachments { margin-top: 10px; font-size: 12px; color: #7f8c8d; }");
            sb.AppendLine("</style>");
            sb.AppendLine("</head>");
            sb.AppendLine("<body>");
            sb.AppendLine("<div class='container'>");
            sb.AppendLine("<div class='header'>المساعد الذكي - TRIPLE.A</div>");

            foreach (var entry in _entries)
            {
                sb.AppendLine($"<div class='entry {(entry.IsUser ? "user-entry" : "ai-entry")}'>");
                sb.AppendLine($"<div class='timestamp'>[{entry.Time:yyyy/MM/dd HH:mm}] {(entry.IsUser ? "أنت" : "المساعد")}</div>");
                sb.AppendLine($"<div class='message'>{WebUtility.HtmlEncode(entry.Text)}</div>");

                if (entry.Sql != null)
                {
                    sb.AppendLine("<div class='sql'>");
                    sb.AppendLine("<strong>الاستعلام:</strong><br/>");
                    sb.AppendLine(WebUtility.HtmlEncode(entry.Sql));
                    sb.AppendLine("</div>");
                }

                if (entry.AttachedFiles != null && entry.AttachedFiles.Count > 0)
                {
                    sb.AppendLine("<div class='attachments'>");
                    sb.AppendLine("<strong>المرفقات:</strong><br/>");
                    foreach (var file in entry.AttachedFiles)
                    {
                        sb.AppendLine($"• {WebUtility.HtmlEncode(file.FileName)}<br/>");
                    }
                    sb.AppendLine("</div>");
                }

                sb.AppendLine("</div>");
            }

            sb.AppendLine("</div>");
            sb.AppendLine("</body>");
            sb.AppendLine("</html>");

            File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
        }

        // ================== الرسائل ==================
        private void AddMessage(string message, bool isUser, DataTable? table = null, string? sql = null, string? extractedJson = null, List<string>? attachedImages = null, List<AttachedFile>? attachedFiles = null)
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
            if (_entries.Count > 200) _entries.RemoveAt(0);
            SaveHistory();

            AddBubble(entry, attachedFiles);
        }

        private void AddBubble(ChatEntry entry, List<AttachedFile>? attachedFiles = null)
        {
            var border = new Border
            {
                Style = (Style)Resources[entry.IsUser ? "UserMessageStyle" : "AIMessageStyle"]
            };

            var panel = new StackPanel();

            // عرض المرفقات إذا كانت رسالة مستخدم
            if (entry.IsUser && attachedFiles != null && attachedFiles.Count > 0)
            {
                foreach (var file in attachedFiles)
                {
                    AddFileAttachmentBorder(panel, file.FilePath);
                }
            }

            // TextBox للقراءة فقط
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

            // عرض الجدول إذا وجد
            if (entry.Table != null && entry.Table.Rows.Count > 0)
            {
                var dataGrid = new DataGrid
                {
                    ItemsSource = entry.Table.DefaultView,
                    AutoGenerateColumns = true,
                    IsReadOnly = true,
                    Margin = new Thickness(0, 8, 0, 0),
                    MaxHeight = 200,
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(189, 195, 199)),
                    HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(236, 240, 241)),
                    VerticalGridLinesBrush = new SolidColorBrush(Color.FromRgb(236, 240, 241)),
                    HeadersVisibility = DataGridHeadersVisibility.Column
                };
                panel.Children.Add(dataGrid);

                // زر تصدير الجدول إلى Excel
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
                exportExcelButton.Click += (s, args) => ExportTableToExcel(entry.Table);
                panel.Children.Add(exportExcelButton);
            }

            // سطر الوقت والأزرار
            var footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };

            footer.Children.Add(new TextBlock
            {
                Text = entry.Time.ToString("yyyy/MM/dd HH:mm"),
                FontSize = 10,
                Foreground = entry.IsUser
                    ? new SolidColorBrush(Color.FromRgb(189, 195, 199))
                    : new SolidColorBrush(Color.FromRgb(149, 165, 166)),
                VerticalAlignment = VerticalAlignment.Center
            });

            var copyButton = new Button
            {
                Content = "نسخ",
                FontSize = 10,
                Margin = new Thickness(10, 0, 0, 0),
                Padding = new Thickness(6, 1, 6, 1),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = entry.IsUser ? Brushes.White : new SolidColorBrush(Color.FromRgb(52, 152, 219)),
                Cursor = Cursors.Hand
            };
            var text = entry.Text;
            copyButton.Click += (s, args) => SafeCopy(text);
            footer.Children.Add(copyButton);

            // زر إظهار الاستعلام
            if (entry.Sql != null)
            {
                var showSqlButton = new Button
                {
                    Content = "الاستعلام",
                    FontSize = 10,
                    Margin = new Thickness(10, 0, 0, 0),
                    Padding = new Thickness(6, 1, 6, 1),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = new SolidColorBrush(Color.FromRgb(155, 89, 182)),
                    Cursor = Cursors.Hand
                };
                showSqlButton.Click += (s, args) => ShowSqlDialog(entry.Sql);
                footer.Children.Add(showSqlButton);
            }

            // زر تنفيذ التعديل (إذا كان الاستعلام INSERT/UPDATE/DELETE)
            if (entry.Sql != null && System.Text.RegularExpressions.Regex.IsMatch(entry.Sql, @"^\s*(INSERT|UPDATE|DELETE)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                var executeButton = new Button
                {
                    Content = "تنفيذ التعديل",
                    FontSize = 10,
                    Margin = new Thickness(10, 0, 0, 0),
                    Padding = new Thickness(6, 1, 6, 1),
                    Background = new SolidColorBrush(Color.FromRgb(231, 76, 60)),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand
                };
                executeButton.Click += async (s, args) => await ExecuteDatabaseChangeAsync(entry.Sql, entry.Text);
                footer.Children.Add(executeButton);
            }

            // زر إضافة العميل (إذا كان هناك JSON مستخرج)
            if (!entry.IsUser && entry.ExtractedJson != null)
            {
                var addClientButton = new Button
                {
                    Content = "إضافة العميل",
                    FontSize = 10,
                    Margin = new Thickness(10, 0, 0, 0),
                    Padding = new Thickness(6, 1, 6, 1),
                    Background = new SolidColorBrush(Color.FromRgb(46, 204, 113)),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand
                };
                addClientButton.Click += async (s, args) => await AddClientFromJsonAsync(entry.ExtractedJson, entry.AttachedImages);
                footer.Children.Add(addClientButton);
            }

            panel.Children.Add(footer);
            border.Child = panel;

            ChatMessagesPanel.Children.Add(border);
            _bubbles.Add(border);
            ScrollToBottom();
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
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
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

                if (dlg.ShowDialog() == true)
                {
                    using (var workbook = new ClosedXML.Excel.XLWorkbook())
                    {
                        var worksheet = workbook.Worksheets.Add(0);
                        
                        // Header row
                        for (int i = 0; i < table.Columns.Count; i++)
                        {
                            worksheet.Cell(1, i + 1).Value = table.Columns[i].ColumnName;
                            worksheet.Cell(1, i + 1).Style.Font.Bold = true;
                            worksheet.Cell(1, i + 1).Style.Fill.BackgroundColor = ClosedXML.Excel.XLColor.FromArgb(52, 152, 219);
                            worksheet.Cell(1, i + 1).Style.Font.FontColor = ClosedXML.Excel.XLColor.White;
                        }
                        
                        // Data rows
                        for (int i = 0; i < table.Rows.Count; i++)
                        {
                            for (int j = 0; j < table.Columns.Count; j++)
                            {
                                var value = table.Rows[i][j]?.ToString() ?? "";
                                worksheet.Cell(i + 2, j + 1).Value = value;
                            }
                        }
                        
                        worksheet.Columns().AdjustToContents();
                        workbook.SaveAs(dlg.FileName);
                    }

                    MessageBox.Show("تم تصدير الجدول بنجاح.", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر تصدير الجدول: " + ex.Message, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private Border AddLoadingMessage()
        {
            var border = new Border
            {
                Style = (Style)Resources["AIMessageStyle"]
            };

            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            
            var textBlock = new TextBlock
            {
                Text = "جاري معالجة سؤالك",
                Foreground = new SolidColorBrush(Color.FromRgb(44, 62, 80)),
                FontSize = 14,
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

            return border;
        }

        private void StartLoadingAnimation(Border loadingMessage)
        {
            _loadingDotCount = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (s, args) =>
            {
                _loadingDotCount = (_loadingDotCount + 1) % 4;
                var dots = loadingMessage.FindName("LoadingDots") as TextBlock;
                if (dots != null)
                {
                    dots.Text = new string('.', _loadingDotCount);
                }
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
        }

        private void RemoveLoadingMessage(Border loadingMessage)
        {
            if (loadingMessage != null && ChatMessagesPanel.Children.Contains(loadingMessage))
                ChatMessagesPanel.Children.Remove(loadingMessage);
        }

        // ================== السجل ==================
        private void SaveHistory()
        {
            try
            {
                string? historyDir = Path.GetDirectoryName(HistoryPath);
                if (historyDir != null)
                    Directory.CreateDirectory(historyDir);
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                File.WriteAllText(HistoryPath, JsonSerializer.Serialize(_entries, options), Encoding.UTF8);
            }
            catch { }
        }

        private void LoadHistory()
        {
            try
            {
                if (!File.Exists(HistoryPath)) return;

                var list = JsonSerializer.Deserialize<List<ChatEntry>>(File.ReadAllText(HistoryPath, Encoding.UTF8));
                if (list == null) return;

                foreach (var entry in list.Where(x => !string.IsNullOrWhiteSpace(x.Text)))
                {
                    _entries.Add(entry);
                    AddBubble(entry);
                }
            }
            catch { }
        }

        private void SaveChatsList()
        {
            try
            {
                string? chatsListDir = Path.GetDirectoryName(ChatsListPath);
                if (chatsListDir != null)
                    Directory.CreateDirectory(chatsListDir);
                var options = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(ChatsListPath, JsonSerializer.Serialize(_chatHistoryItems, options), Encoding.UTF8);
            }
            catch { }
        }

        private void LoadChatsList()
        {
            try
            {
                if (!File.Exists(ChatsListPath)) return;

                var list = JsonSerializer.Deserialize<List<ChatHistoryItem>>(File.ReadAllText(ChatsListPath, Encoding.UTF8));
                if (list == null) return;

                _chatHistoryItems.Clear();
                _chatHistoryItems.AddRange(list);
                ChatHistoryList.ItemsSource = _chatHistoryItems;
            }
            catch { }
        }

        private void LoadChatHistory()
        {
            try
            {
                if (!File.Exists(ChatsListPath)) return;

                var list = JsonSerializer.Deserialize<List<ChatHistoryItem>>(File.ReadAllText(ChatsListPath, Encoding.UTF8));
                if (list == null) return;

                _chatHistoryItems.Clear();
                _chatHistoryItems.AddRange(list);
                ChatHistoryList.ItemsSource = _chatHistoryItems;
            }
            catch { }
        }

        // ================== حالة الاتصال ==================
        private void UpdateConnectionStatus()
        {
            var statusIndicator = StatusIndicator;
            if (statusIndicator != null)
            {
                if (_aiService.IsConnected)
                {
                    statusIndicator.Fill = new SolidColorBrush(Color.FromRgb(76, 175, 80)); // Green
                    StatusText.Text = "متصل";
                    StatusText.Foreground = new SolidColorBrush(Color.FromRgb(76, 175, 80));
                }
                else
                {
                    statusIndicator.Fill = new SolidColorBrush(Color.FromRgb(231, 76, 60)); // Red
                    StatusText.Text = "غير متصل";
                    StatusText.Foreground = new SolidColorBrush(Color.FromRgb(231, 76, 60));
                }
            }
        }

        // ================== أدوات ==================
        private static void SafeCopy(string text)
        {
            try { Clipboard.SetText(text); }
            catch { MessageBox.Show("تعذر النسخ، حاول مرة أخرى.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        private void ScrollToBottom()
        {
            Dispatcher.Invoke(() =>
            {
                ChatScrollViewer.ScrollToBottom();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        // ================== سحب وإفلات الملفات (Drag & Drop) ==================
        private void Grid_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                // فقط إظهار Overlay إذا لم يكن ظاهراً بالفعل لتجنب الارتعاش
                if (DragDropOverlay.Visibility != Visibility.Visible)
                {
                    DragDropOverlay.Visibility = Visibility.Visible;
                }
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void Grid_DragLeave(object sender, DragEventArgs e)
        {
            // إخفاء Overlay فقط عند مغادرة المنطقة تماماً
            DragDropOverlay.Visibility = Visibility.Collapsed;
        }

        private void Grid_Drop(object sender, DragEventArgs e)
        {
            DragDropOverlay.Visibility = Visibility.Collapsed;

            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    AttachFiles(files);
                }
            }
        }

        private void AttachFiles(string[] filePaths)
        {
            foreach (var filePath in filePaths)
            {
                if (File.Exists(filePath))
                {
                    var extension = Path.GetExtension(filePath).ToLower();
                    var isImage = new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif" }.Contains(extension);

                    var attachedFile = new AttachedFile
                    {
                        FilePath = filePath,
                        FileName = Path.GetFileName(filePath),
                        IsImage = isImage
                    };

                    _attachedFiles.Add(attachedFile);
                    if (isImage)
                    {
                        _attachedImages.Add(filePath);
                    }
                }
            }
            UpdateAttachedFilesPanel();
        }

        // ================== الوضع الظلامي/النهار (Dark/Light Mode) ==================
        private bool _isDarkMode = false;

        private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
        {
            _isDarkMode = !_isDarkMode;
            ApplyTheme(_isDarkMode);
            SaveThemePreference();
        }

        private void ApplyTheme(bool isDarkMode)
        {
            if (isDarkMode)
            {
                Background = new SolidColorBrush(Color.FromRgb(30, 30, 30));
                ThemeToggleButton.Content = "☀️";
                ThemeToggleButton.Background = new SolidColorBrush(Color.FromRgb(52, 152, 219));
            }
            else
            {
                Background = new SolidColorBrush(Color.FromRgb(248, 249, 250));
                ThemeToggleButton.Content = "🌙";
                ThemeToggleButton.Background = new SolidColorBrush(Color.FromRgb(44, 62, 80));
            }
        }

        private void LoadThemePreference()
        {
            try
            {
                string themePath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TripleA", "theme-preference.txt");

                if (File.Exists(themePath))
                {
                    string preference = File.ReadAllText(themePath).Trim();
                    _isDarkMode = preference.ToLower() == "dark";
                    ApplyTheme(_isDarkMode);
                }
            }
            catch { }
        }

        private void SaveThemePreference()
        {
            try
            {
                string themeDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TripleA");
                Directory.CreateDirectory(themeDir);

                string themePath = Path.Combine(themeDir, "theme-preference.txt");
                File.WriteAllText(themePath, _isDarkMode ? "dark" : "light");
            }
            catch { }
        }
    }
}
