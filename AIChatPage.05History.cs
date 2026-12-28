// سجل المحادثات والشريط الجانبي وتصدير المحادثة والحالة والثيم.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using SimpleAccountingAppNew.Views;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AIChatPage
    {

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
                        AppDialogs.Show(ArabicError.Format("حفظ سجل المحادثة", ex), "تنبيه",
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
                    AppDialogs.Show(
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
                AppDialogs.Show("لا توجد محادثة لتصديرها.", "تنبيه",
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
                    AppDialogs.Show($"تم تصدير المحادثة كملف نصي بنجاح إلى:\n{finalPath}",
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
                        AppDialogs.Show($"تم تصدير المحادثة بنجاح إلى:\n{result.FilePath}",
                            "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                    else if (!result.Cancelled)
                        AppDialogs.Show(result.ErrorMessage, "خطأ في التصدير",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                AppDialogs.Show(ArabicError.Format("حفظ الملف", ex), "خطأ",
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
                StatusIndicator.Fill = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessTextBrush");
                StatusText.Text = "متصل";
            }
            else
            {
                StatusIndicator.Fill = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush");
                StatusText.Text = "غير متصل — أضف المفتاح من إعدادات AI";
            }
        }

        private static void SafeCopy(string text)
        {
            try { Clipboard.SetText(text); }
            catch { AppDialogs.Show("تعذر النسخ، حاول مرة أخرى.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning); }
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
                ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush")
                : SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush");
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
