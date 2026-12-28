// فقاعات المحادثة وملحقاتها وحوار SQL وتصدير الجدول ورسالة التحميل.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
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
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class AIChatPage
    {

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
                Foreground = entry.IsUser ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush") : SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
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
                        Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush"),
                        BorderBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiBorderStrongBrush"),
                        HorizontalGridLinesBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiBorderBrush"),
                        VerticalGridLinesBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiBorderBrush"),
                        HeadersVisibility = DataGridHeadersVisibility.Column
                    };
                    panel.Children.Add(dataGrid);
                }

                var exportTableButton = new Button
                {
                    Content = "تصدير الجدول (Excel / HTML / PDF) 📊",
                    Margin = new Thickness(0, 4, 0, 0),
                    Padding = new Thickness(12, 4, 12, 4),
                    Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"),
                    Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"),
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
                    ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryTextBrush")
                    : SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });

            var copyButton = FooterButton("نسخ", entry.IsUser ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush") : SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryTextBrush"));
            var capturedText = entry.Text;
            copyButton.Click += (s, args) => SafeCopy(capturedText);
            footer.Children.Add(copyButton);

            if (entry.Sql != null)
            {
                var showSqlButton = FooterButton("الاستعلام", SimpleAccountingAppNew.Services.ThemeService.Brush("UiPurpleTextBrush"));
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
                    Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerBrush"),
                    Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"),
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
                    Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"),
                    Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"),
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
                    ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush")
                    : SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryTextBrush"),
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
                Foreground = isUserBubble ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush") : SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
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
                AppDialogs.Show(ArabicError.Format("تصدير الجدول", ex), "خطأ في التصدير",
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
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 640,
                VerticalAlignment = VerticalAlignment.Center
            };
            var dots = new TextBlock
            {
                Name = "LoadingDots",
                Text = "...",
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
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
    }
}
