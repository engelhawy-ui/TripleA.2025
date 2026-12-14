using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew
{
    public partial class NotificationsPage : Page
    {
        private List<Notification> _allNotifications = new List<Notification>();
        private List<Notification> _filteredNotifications = new List<Notification>();
        private List<SmartAlert> _smartAlerts = new List<SmartAlert>();
        private bool _exportOrPrintInProgress;

        public NotificationsPage()
        {
            InitializeComponent();
            LoadNotifications();
        }

        private void LoadNotifications()
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    _allNotifications = context.Notifications
                        .OrderBy(n => n.IsRead)
                        .ThenByDescending(n => n.CreatedAt)
                        .ToList();

                    ApplyFilter();
                    UpdateStatistics();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحميل الإشعارات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            LoadSmartAlerts();
        }

        /// <summary>
        /// التنبيهات الذكية حية: تُحسب من البيانات لحظة التحميل/التحديث
        /// ولا تُخزَّن في جدول الإشعارات — فلا تكرار عند كل فتح، وتختفي
        /// وحدها عند زوال سببها. فشلها لا يعطّل قائمة الإشعارات المخزّنة.
        /// </summary>
        private void LoadSmartAlerts()
        {
            string? error = null;
            try
            {
                using (var context = new AppDbContext())
                {
                    _smartAlerts = SmartAlertsService.Load(context, DateTime.Today);
                }
            }
            catch (Exception ex)
            {
                _smartAlerts = new List<SmartAlert>();
                error = ex.Message;
            }

            if (SmartAlertsList != null)
                SmartAlertsList.ItemsSource = _smartAlerts.Select(a => new SmartAlertViewModel(a)).ToList();
            if (SmartAlertsCountText != null)
                SmartAlertsCountText.Text = _smartAlerts.Count > 0 ? $"({_smartAlerts.Count})" : "";
            if (SmartAlertsEmptyText != null)
            {
                if (error != null)
                {
                    SmartAlertsEmptyText.Text = $"تعذّر حساب التنبيهات الذكية: {error}";
                    SmartAlertsEmptyText.Visibility = Visibility.Visible;
                }
                else if (_smartAlerts.Count == 0)
                {
                    SmartAlertsEmptyText.Text =
                        "لا توجد تنبيهات ذكية حاليًا: لا مستحقات، ولا عقود قربت تنتهي، ولا تراخيص واقفة.";
                    SmartAlertsEmptyText.Visibility = Visibility.Visible;
                }
                else
                {
                    SmartAlertsEmptyText.Visibility = Visibility.Collapsed;
                }
            }
        }

        /// <summary>
        /// ملخص واتساب: نص عربي جاهز يُنسخ للحافظة ويُعرض للنسخ اليدوي —
        /// بلا إرسال تلقائي وبلا أرقام هواتف (لا تدخل المدخلات أصلًا).
        /// يُعاد حساب التنبيهات لحظة الضغط حتى لا يُنسخ ملخص قديم.
        /// </summary>
        private void WhatsAppSummary_Click(object sender, RoutedEventArgs e)
        {
            LoadSmartAlerts();
            var summary = SmartAlertsBuilder.BuildWhatsAppSummary(_smartAlerts, DateTime.Today);

            var copied = false;
            try
            {
                Clipboard.SetText(summary);
                copied = true;
            }
            catch
            {
                // الحافظة قد تكون مشغولة — النص معروض في النافذة للنسخ اليدوي
            }

            var textBox = new TextBox
            {
                Text = summary,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FlowDirection = FlowDirection.RightToLeft,
                FontSize = 14,
                Margin = new Thickness(10)
            };
            var copyButton = new Button
            {
                Content = copied ? "تم النسخ — انسخ مرة أخرى" : "نسخ النص",
                Padding = new Thickness(15, 8, 15, 8),
                Margin = new Thickness(10, 0, 5, 10)
            };
            var closeButton = new Button
            {
                Content = "إغلاق",
                Padding = new Thickness(15, 8, 15, 8),
                Margin = new Thickness(5, 0, 10, 10)
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            buttons.Children.Add(copyButton);
            buttons.Children.Add(closeButton);

            var layout = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            layout.Children.Add(buttons);
            layout.Children.Add(textBox);

            var window = new Window
            {
                Title = "ملخص واتساب — جاهز للنسخ (لا يُرسل تلقائيًا)",
                Content = layout,
                Width = 560,
                Height = 520,
                FlowDirection = FlowDirection.RightToLeft,
                Owner = Window.GetWindow(this),
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            copyButton.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(summary);
                    copyButton.Content = "تم النسخ";
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"تعذّر النسخ للحافظة: {ex.Message}\nحدّد النص وانسخه يدويًا.",
                        "نسخ", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            closeButton.Click += (_, _) => window.Close();
            window.ShowDialog();
        }

        private void ApplyFilter()
        {
            // منطق الفلتر/البحث/الترتيب في NotificationsReportBuilder.ApplyView
            // حتى تكون لقطة التصدير/الطباعة هي نفس المعروض تمامًا بلا نسخة ثانية.
            _filteredNotifications = NotificationsReportBuilder.ApplyView(
                _allNotifications, CurrentFilter(), SearchTextBox?.Text, CurrentSort());

            if (NotificationsList != null)
            {
                NotificationsList.ItemsSource = _filteredNotifications.Select(n => new NotificationViewModel(n)).ToList();
            }
        }

        /// <summary>فلتر الشاشة المطبق فعلًا الآن (أزرار الراديو).</summary>
        private NotificationExportFilter CurrentFilter()
        {
            if (UnreadRadio?.IsChecked == true)
                return NotificationExportFilter.Unread;
            if (HighPriorityRadio?.IsChecked == true)
                return NotificationExportFilter.HighPriority;
            if (MediumPriorityRadio?.IsChecked == true)
                return NotificationExportFilter.MediumPriority;
            return NotificationExportFilter.All;
        }

        /// <summary>ترتيب الشاشة المطبق فعلًا الآن؛ بلا اختيار يبقى ترتيب التحميل.</summary>
        private NotificationExportSort CurrentSort()
        {
            if (SortComboBox?.SelectedItem is ComboBoxItem item && item.Tag != null)
            {
                return item.Tag.ToString() switch
                {
                    "Newest" => NotificationExportSort.Newest,
                    "Oldest" => NotificationExportSort.Oldest,
                    "Priority" => NotificationExportSort.Priority,
                    _ => NotificationExportSort.ScreenOrder
                };
            }
            return NotificationExportSort.ScreenOrder;
        }

        private void UpdateStatistics()
        {
            if (TotalCountText != null)
                TotalCountText.Text = _allNotifications.Count.ToString();
            if (UnreadCountText != null)
                UnreadCountText.Text = _allNotifications.Count(n => !n.IsRead).ToString();
            if (HighPriorityCountText != null)
                HighPriorityCountText.Text = _allNotifications.Count(n => n.Priority == NotificationPriority.High || n.Priority == NotificationPriority.Critical).ToString();
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            ApplyFilter();
        }

        private void MarkAllAsRead_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    var unreadNotifications = context.Notifications.Where(n => !n.IsRead).ToList();
                    foreach (var notification in unreadNotifications)
                    {
                        notification.IsRead = true;
                        notification.ReadAt = DateTime.Now;
                    }
                    context.SaveChanges();
                }

                LoadNotifications();
                MessageBox.Show("تم تحديد جميع الإشعارات كمقروءة", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحديث الإشعارات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void DeleteAll_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show($"هل أنت متأكد من حذف جميع الإشعارات ({_allNotifications.Count} إشعار)؟ لا يمكن التراجع.", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    using (var context = new AppDbContext())
                    {
                        context.Notifications.RemoveRange(context.Notifications);
                        context.SaveChanges();
                    }

                    LoadNotifications();
                    MessageBox.Show("تم حذف جميع الإشعارات", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء حذف الإشعارات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

#if DEBUG
        // زر/معالج الإشعار التجريبي متاح في نسخ التطوير فقط — لا يظهر في نسخة الإنتاج
        private void CreateTestNotification_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using (var context = new AppDbContext())
                {
                    var notification = new Notification
                    {
                        Title = "إشعار تجريبي",
                        Message = $"هذا إشعار تجريبي تم إنشاؤه في {DateTime.Now:HH:mm:ss}",
                        Type = NotificationType.General,
                        Priority = NotificationPriority.Medium,
                        IsRead = false,
                        CreatedAt = DateTime.Now
                    };

                    context.Notifications.Add(notification);
                    context.SaveChanges();
                }

                LoadNotifications();
                MessageBox.Show("تم إنشاء إشعار تجريبي بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إنشاء الإشعار التجريبي: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

#endif

        private void CheckNow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // توليد فوري بطلب المستخدم على سياق جديد، ثم إعادة تحميل القائمة
                using (var context = new AppDbContext())
                {
                    var service = new NotificationService(context);
                    service.CheckAndGenerateNotifications();
                }

                LoadNotifications();
                MessageBox.Show("تم إجراء الفحص الآن وتحديث الإشعارات", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إجراء الفحص: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RefreshNow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                LoadNotifications();
                MessageBox.Show("تم تحديث الإشعارات بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تحديث الإشعارات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SendCustomNotification_Click(object sender, RoutedEventArgs e)
        {
            var title = Microsoft.VisualBasic.Interaction.InputBox("أدخل عنوان الإشعار:", "إرسال إشعار مخصص", "");
            if (string.IsNullOrEmpty(title))
                return;

            var message = Microsoft.VisualBasic.Interaction.InputBox("أدخل رسالة الإشعار:", "إرسال إشعار مخصص", "");
            if (string.IsNullOrEmpty(message))
                return;

            var useReminder = MessageBox.Show("هل تريد تحديد موعد للتذكير؟", "تذكير مجدول", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            
            DateTime? reminderDate = null;
            if (useReminder)
            {
                var dateInput = Microsoft.VisualBasic.Interaction.InputBox(
                    "أدخل التاريخ والوقت (مثال: 2026-10-22 14:30):",
                    "موعد التذكير",
                    DateTime.Now.AddDays(1).ToString("yyyy-MM-dd HH:mm")
                );
                
                if (!string.IsNullOrEmpty(dateInput) && DateTime.TryParse(dateInput, out var parsedDate))
                {
                    reminderDate = parsedDate;
                }
                else
                {
                    MessageBox.Show("تنسيق التاريخ غير صحيح. سيتم إنشاء الإشعار بدون تذكير مجدول.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            try
            {
                using (var context = new AppDbContext())
                {
                    var notification = new Notification
                    {
                        Title = title,
                        Message = message,
                        Type = NotificationType.General,
                        Priority = reminderDate.HasValue ? NotificationPriority.High : NotificationPriority.Medium,
                        IsRead = false,
                        CreatedAt = DateTime.Now,
                        ReminderDate = reminderDate,
                        IsReminderSent = false
                    };

                    context.Notifications.Add(notification);
                    context.SaveChanges();
                }

                LoadNotifications();
                
                var reminderText = reminderDate.HasValue ? 
                    $"سيتم تذكيرك في: {reminderDate.Value:yyyy-MM-dd HH:mm}" : 
                    "تم إنشاء الإشعار بدون تذكير مجدول";
                    
                MessageBox.Show($"تم إرسال الإشعار بنجاح!\n\n{reminderText}", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إرسال الإشعار: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// لقطة واحدة لحظة الضغط: إعادة استعلام طازجة (نفس ترتيب تحميل
        /// الشاشة: غير المقروء أولًا ثم الأحدث)، ثم تطبيق فلتر وبحث وترتيب
        /// الشاشة المطبقة فعلًا، وتحديث الشاشة من اللقطة ذاتها حتى لا
        /// يختلف المُصدَّر/المطبوع عما يراه المستخدم بعد الضغط. لا يُصدَّر
        /// الكل أبدًا عند وجود فلتر/بحث.
        /// </summary>
        private ReportDocument BuildSnapshotDocument()
        {
            var filter = CurrentFilter();
            var sort = CurrentSort();
            var searchText = SearchTextBox?.Text ?? string.Empty;

            using (var context = new AppDbContext())
            {
                _allNotifications = context.Notifications
                    .AsNoTracking()
                    .OrderBy(n => n.IsRead)
                    .ThenByDescending(n => n.CreatedAt)
                    .ToList();
            }

            ApplyFilter();
            UpdateStatistics();

            return NotificationsReportBuilder.Build(
                _filteredNotifications.ToList(),
                totalCount: _allNotifications.Count,
                filter: filter,
                searchText: searchText,
                sort: sort,
                officeName: CompanyInfoService.CompanyName,
                logoPath: CompanyInfoService.HasLogo ? CompanyInfoService.LogoPath : null,
                issuedAt: DateTime.Now);
        }

        private async void ExportNotifications_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                var document = BuildSnapshotDocument();
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تصدير الإشعارات: {ex.Message}", "خطأ في التصدير",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        /// <summary>
        /// الطباعة من نفس مستند التقرير: يُولَّد PDF عبر نواة التصدير
        /// ويُرسل للطابعة الافتراضية عبر التطبيق المقترن بملفات PDF في
        /// النظام — لا مسار طباعة منفصل.
        /// </summary>
        private async void PrintNotifications_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            string? tempPath = null;
            try
            {
                var document = BuildSnapshotDocument();
                tempPath = Path.Combine(Path.GetTempPath(),
                    $"TRIPLEA_Notifications_{Guid.NewGuid():N}.pdf");

                var result = await new ExportService()
                    .GenerateAsync(document, ExportFormat.Pdf, tempPath,
                        auditContext: ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print));
                if (!result.Success || result.FilePath == null)
                {
                    MessageBox.Show(result.ErrorMessage ?? "تعذّر إنشاء ملف الطباعة.",
                        "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                tempPath = result.FilePath;
                // الإرسال قد ينتظر التطبيق المقترن — لا نعلّق واجهة المستخدم
                await Task.Run(() => ShellPrintService.PrintFile(tempPath, copies: 1,
                        auditContext: ExportAuditRecorder.FromDocument(document, ExportAuditAction.Print)));

                var cleanupNote = TryDeleteTempFile(tempPath)
                    ? string.Empty
                    : $"\nلم يُحذف الملف المؤقت لأن التطبيق المقترن قد يكون ما زال يستخدمه؛ مكانه:\n{tempPath}\nويمكن حذفه بعد انتهاء الطباعة.";
                MessageBox.Show(
                    "تم إرسال الإشعارات إلى الطابعة الافتراضية عبر التطبيق المقترن بملفات PDF في النظام." + cleanupNote,
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                var note = tempPath != null && File.Exists(tempPath)
                    ? $"\nالملف المؤقت موجود في:\n{tempPath}"
                    : string.Empty;
                MessageBox.Show($"حدث خطأ أثناء طباعة الإشعارات: {ex.Message}{note}",
                    "خطأ في الطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private static bool TryDeleteTempFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void SortChanged(object sender, SelectionChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void ViewNotification_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is NotificationViewModel viewModel)
            {
                try
                {
                    using (var context = new AppDbContext())
                    {
                        var notification = context.Notifications.FirstOrDefault(n => n.Id == viewModel.Id);
                        if (notification != null)
                        {
                            notification.IsRead = true;
                            notification.ReadAt = DateTime.Now;
                            context.SaveChanges();
                        }
                    }

                    LoadNotifications();

                    // Show notification details
                    string commentText = !string.IsNullOrEmpty(viewModel.Comment) ? $"\n\nالتعليق: {viewModel.Comment}" : "";
                    MessageBox.Show(
                        $"العنوان: {viewModel.Title}\n\n" +
                        $"الرسالة: {viewModel.Message}\n\n" +
                        $"التاريخ: {viewModel.CreatedAtFormatted}\n\n" +
                        $"الأولوية: {viewModel.PriorityName}{commentText}",
                        "تفاصيل الإشعار",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information
                    );
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء عرض الإشعار: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void AddComment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is NotificationViewModel viewModel)
            {
                try
                {
                    var currentComment = viewModel.Comment ?? "";
                    var comment = Microsoft.VisualBasic.Interaction.InputBox(
                        "أدخل تعليقك على هذا الإشعار:",
                        "إضافة تعليق",
                        currentComment
                    );

                    // إلغاء InputBox يعيد نصاً فارغاً — لا نمسح التعليق الحالي عند الإلغاء
                    if (!string.IsNullOrWhiteSpace(comment))
                    {
                        using (var context = new AppDbContext())
                        {
                            var notification = context.Notifications.FirstOrDefault(n => n.Id == viewModel.Id);
                            if (notification != null)
                            {
                                notification.Comment = comment;
                                context.SaveChanges();
                            }
                        }

                        LoadNotifications();
                        MessageBox.Show("تم حفظ التعليق بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء إضافة التعليق: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            var window = Window.GetWindow(this);
            var homePage = new HomePage();
            homePage.Show();
            window?.Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Application.Current.Shutdown();
            }
        }

        private void DeleteNotification_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is NotificationViewModel viewModel)
            {
                var result = MessageBox.Show("هل أنت متأكد من حذف هذا الإشعار؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        using (var context = new AppDbContext())
                        {
                            var notification = context.Notifications.FirstOrDefault(n => n.Id == viewModel.Id);
                            if (notification != null)
                            {
                                context.Notifications.Remove(notification);
                                context.SaveChanges();
                            }
                        }

                        LoadNotifications();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"حدث خطأ أثناء حذف الإشعار: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }
    }

    /// <summary>عرض تنبيه ذكي حي في اللوحة (لون الأولوية بنفس ألوان الإشعارات).</summary>
    public class SmartAlertViewModel
    {
        public SmartAlertViewModel(SmartAlert alert)
        {
            KindLabel = alert.KindLabel;
            Title = alert.Title;
            Detail = alert.Detail;
            DueText = alert.DueText;
            PriorityLabel = alert.PriorityLabel;
            PriorityColor = alert.Priority switch
            {
                NotificationPriority.Critical => new SolidColorBrush(Color.FromRgb(192, 57, 43)),
                NotificationPriority.High => new SolidColorBrush(Color.FromRgb(231, 76, 60)),
                NotificationPriority.Medium => new SolidColorBrush(Color.FromRgb(243, 156, 18)),
                _ => new SolidColorBrush(Color.FromRgb(46, 204, 113))
            };
        }

        public string KindLabel { get; }
        public string Title { get; }
        public string Detail { get; }
        public string DueText { get; }
        public string PriorityLabel { get; }
        public Brush PriorityColor { get; }
    }

    public class NotificationViewModel
    {
        public NotificationViewModel(Notification notification)
        {
            Id = notification.Id;
            Title = notification.Title;
            Message = notification.Message;
            Type = notification.Type;
            TypeName = GetNotificationTypeName(notification.Type);
            Priority = notification.Priority;
            PriorityName = GetPriorityName(notification.Priority);
            IsRead = notification.IsRead;
            CreatedAt = notification.CreatedAt;
            CreatedAtFormatted = FormatDate(notification.CreatedAt);
            ActionUrl = notification.ActionUrl;
            ActionButtonText = notification.ActionButtonText;
            Comment = !string.IsNullOrEmpty(notification.Comment) ? notification.Comment : null;
            ReminderDate = notification.ReminderDate;
            ReminderDateFormatted = notification.ReminderDate.HasValue ? FormatReminderDate(notification.ReminderDate.Value) : null;
            if (string.IsNullOrEmpty(ReminderDateFormatted))
                ReminderDateFormatted = null;
            PriorityColor = GetPriorityColor(notification.Priority);
        }

        public int Id { get; set; }
        public string Title { get; set; }
        public string Message { get; set; }
        public NotificationType Type { get; set; }
        public string TypeName { get; set; }
        public NotificationPriority Priority { get; set; }
        public string PriorityName { get; set; }
        public bool IsRead { get; set; }
        public DateTime CreatedAt { get; set; }
        public string CreatedAtFormatted { get; set; }
        public string? ActionUrl { get; set; }
        public string? ActionButtonText { get; set; }
        public string? Comment { get; set; }
        public DateTime? ReminderDate { get; set; }
        public string? ReminderDateFormatted { get; set; }
        public Brush PriorityColor { get; set; }

        // نفس خريطة أسماء الأنواع في HomePage.GetNotificationTypeName — يجب أن تبقيا متطابقتين
        internal static string GetNotificationTypeName(NotificationType type)
        {
            return type switch
            {
                NotificationType.TransactionDelayed => "معاملة متأخرة",
                NotificationType.SupplierOverdue => "رصيد مستحق للمورد",
                NotificationType.ProjectPaused => "مشروع متوقف",
                NotificationType.WorkflowStepDelayed => "بند متأخر",
                NotificationType.TreasuryShortage => "عجز خزينة",
                NotificationType.ContractExpiring => "عقد منتهي",
                NotificationType.EmployeeContractExpiring => "عقد موظف منتهي",
                NotificationType.General => "عام",
                NotificationType.BalanceExhausted => "انتهاء رصيد",
                NotificationType.SiteStageDelayed => "تأخر مرحلة مشروع",
                _ => "غير محدد"
            };
        }

        internal static string GetPriorityName(NotificationPriority priority)
        {
            return priority switch
            {
                NotificationPriority.Critical => "عاجل جداً",
                NotificationPriority.High => "عاجل",
                NotificationPriority.Medium => "متوسط",
                NotificationPriority.Low => "عادي",
                _ => "غير محدد"
            };
        }

        private string FormatDate(DateTime date)
        {
            var now = DateTime.Now;
            var span = now - date;

            if (span.TotalMinutes < 1)
                return "الآن";
            if (span.TotalMinutes < 60)
                return $"منذ {(int)span.TotalMinutes} دقيقة";
            if (span.TotalHours < 24)
                return $"منذ {(int)span.TotalHours} ساعة";
            if (span.TotalDays < 7)
                return $"منذ {(int)span.TotalDays} يوم";
            if (span.TotalDays < 30)
                return $"منذ {(int)(span.TotalDays / 7)} أسبوع";
            if (span.TotalDays < 365)
                return $"منذ {(int)(span.TotalDays / 30)} شهر";
            return date.ToString("dd/MM/yyyy");
        }

        private string FormatReminderDate(DateTime date)
        {
            var now = DateTime.Now;
            var span = date - now;

            if (span.TotalMinutes < 0)
                return "تم التذكير";
            if (span.TotalMinutes < 60)
                return $"خلال {(int)span.TotalMinutes} دقيقة";
            if (span.TotalHours < 24)
                return $"خلال {(int)span.TotalHours} ساعة";
            if (span.TotalDays < 7)
                return $"خلال {(int)span.TotalDays} يوم";
            if (span.TotalDays < 30)
                return $"خلال {(int)(span.TotalDays / 7)} أسبوع";
            if (span.TotalDays < 365)
                return $"خلال {(int)(span.TotalDays / 30)} شهر";
            return date.ToString("dd/MM/yyyy HH:mm");
        }

        private Brush GetPriorityColor(NotificationPriority priority)
        {
            return priority switch
            {
                NotificationPriority.Critical => new SolidColorBrush(Color.FromRgb(192, 57, 43)),
                NotificationPriority.High => new SolidColorBrush(Color.FromRgb(231, 76, 60)),
                NotificationPriority.Medium => new SolidColorBrush(Color.FromRgb(243, 156, 18)),
                NotificationPriority.Low => new SolidColorBrush(Color.FromRgb(46, 204, 113)),
                _ => new SolidColorBrush(Color.FromRgb(149, 165, 166))
            };
        }
    }

    /// <summary>فلاتر شاشة الإشعارات كما هي في أزرار الراديو.</summary>
    public enum NotificationExportFilter
    {
        All,
        Unread,
        /// <summary>زر «عاجل»: High + Critical.</summary>
        HighPriority,
        /// <summary>زر «عادي»: Medium + Low (كما تطبقه الشاشة فعلًا).</summary>
        MediumPriority
    }

    /// <summary>ترتيب شاشة الإشعارات كما هو في قائمة الترتيب.</summary>
    public enum NotificationExportSort
    {
        /// <summary>بلا اختيار في القائمة: ترتيب التحميل (غير المقروء أولًا ثم الأحدث).</summary>
        ScreenOrder,
        Newest,
        Oldest,
        Priority
    }

    /// <summary>
    /// بناء مستند «الإشعارات» الموحد من لقطة صفوف جاهزة — منطق خالص بلا
    /// واجهة ولا قاعدة بيانات حتى يُختبر ببيانات اصطناعية. نفس المستند
    /// يغذي Excel/HTML/PDF وCSV الإضافي والطباعة عبر نواة التصدير،
    /// وApplyView هي مصدر دلالات الفلتر/البحث/الترتيب الوحيد للشاشة
    /// واللقطة معًا.
    /// </summary>
    public static class NotificationsReportBuilder
    {
        public const string ReportTitle = "الإشعارات";
        public const string PeriodText = "كل الفترات";

        /// <summary>
        /// تطبيق فلتر وبحث وترتيب الشاشة على صفوف بترتيب التحميل:
        /// البحث احتواء نصي في العنوان والرسالة فقط (كما الشاشة)،
        /// والترتيب ثابت (stable) فيحفظ ترتيب التحميل عند التساوي.
        /// </summary>
        public static List<Notification> ApplyView(
            IReadOnlyList<Notification> all,
            NotificationExportFilter filter,
            string? searchText,
            NotificationExportSort sort)
        {
            IEnumerable<Notification> filtered = filter switch
            {
                NotificationExportFilter.Unread =>
                    all.Where(n => !n.IsRead),
                NotificationExportFilter.HighPriority =>
                    all.Where(n => n.Priority == NotificationPriority.High
                                   || n.Priority == NotificationPriority.Critical),
                NotificationExportFilter.MediumPriority =>
                    all.Where(n => n.Priority == NotificationPriority.Medium
                                   || n.Priority == NotificationPriority.Low),
                _ => all
            };

            if (!string.IsNullOrEmpty(searchText))
            {
                var needle = searchText.ToLower();
                filtered = filtered.Where(n =>
                    (n.Title ?? string.Empty).ToLower().Contains(needle)
                    || (n.Message ?? string.Empty).ToLower().Contains(needle));
            }

            filtered = sort switch
            {
                NotificationExportSort.Newest => filtered.OrderByDescending(n => n.CreatedAt),
                NotificationExportSort.Oldest => filtered.OrderBy(n => n.CreatedAt),
                NotificationExportSort.Priority => filtered.OrderByDescending(n => n.Priority),
                _ => filtered
            };

            return filtered.ToList();
        }

        /// <summary>اسم الفلتر كما يظهر على زر الشاشة.</summary>
        public static string FilterLabel(NotificationExportFilter filter) => filter switch
        {
            NotificationExportFilter.Unread => "غير مقروء",
            NotificationExportFilter.HighPriority => "عاجل",
            NotificationExportFilter.MediumPriority => "عادي",
            _ => "الكل"
        };

        private static string FilterDetail(NotificationExportFilter filter) => filter switch
        {
            NotificationExportFilter.Unread => "غير المقروء فقط",
            NotificationExportFilter.HighPriority => "عاجل (يشمل عاجل وعاجل جدًا)",
            NotificationExportFilter.MediumPriority => "عادي (يشمل متوسط وعادي كما تطبقه الشاشة)",
            _ => "الكل (بلا فلتر حالة/أولوية)"
        };

        public static string SortLabel(NotificationExportSort sort) => sort switch
        {
            NotificationExportSort.Newest => "الأحدث أولًا",
            NotificationExportSort.Oldest => "الأقدم أولًا",
            NotificationExportSort.Priority => "الأولوية (عاجل أولًا)",
            _ => "ترتيب الشاشة الافتراضي (غير المقروء أولًا ثم الأحدث)"
        };

        public static ReportDocument Build(
            IReadOnlyList<Notification> rows,
            int totalCount,
            NotificationExportFilter filter,
            string? searchText,
            NotificationExportSort sort,
            string? officeName,
            string? logoPath,
            DateTime issuedAt)
        {
            var search = searchText ?? string.Empty;
            var hasSearch = search.Length > 0;
            var filterLabel = FilterLabel(filter);

            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    // نوع التقرير يدخل اسم الملف: الفلتر والبحث والعدد يظهرون فيه
                    ReportType = hasSearch
                        ? $"{ReportTitle} - {filterLabel} - بحث {search} - {rows.Count} إشعار"
                        : $"{ReportTitle} - {filterLabel} - {rows.Count} إشعار",
                    Title = ReportTitle,
                    PeriodText = PeriodText,
                    AppliedFilters = new List<string>
                    {
                        $"الفلتر: {FilterDetail(filter)}",
                        hasSearch
                            ? $"البحث: «{search}» (في العنوان والرسالة)"
                            : "البحث: بدون بحث",
                        $"الترتيب: {SortLabel(sort)}",
                        $"عدد الإشعارات في التقرير: {rows.Count} من إجمالي {totalCount} إشعار"
                    },
                    IssuedAt = issuedAt
                }
            };

            var summary = new SummarySection
            {
                Title = "ملخص اللقطة",
                SheetName = ReportTitle,
                Metrics = new List<SummaryMetric>
                {
                    new("عدد الإشعارات في التقرير", ReportValue.FromNumber(rows.Count)),
                    new("غير المقروء في التقرير",
                        ReportValue.FromNumber(rows.Count(n => !n.IsRead))),
                    new("العاجل في التقرير",
                        ReportValue.FromNumber(rows.Count(n =>
                            n.Priority == NotificationPriority.High
                            || n.Priority == NotificationPriority.Critical))),
                    new("إجمالي الإشعارات قبل الفلتر", ReportValue.FromNumber(totalCount))
                }
            };
            document.Sections.Add(summary);

            var table = new TableSection
            {
                Title = ReportTitle,
                SheetName = ReportTitle,
                EmptyText = hasSearch
                    ? $"لا توجد إشعارات مطابقة لفلتر «{filterLabel}» وبحث «{search}»."
                    : filter != NotificationExportFilter.All
                        ? $"لا توجد إشعارات في فلتر «{filterLabel}»."
                        : "لا توجد إشعارات مسجلة.",
                Columns = new List<ReportColumn>
                {
                    new("id", "الرقم", ReportValueKind.Number, 8, ReportAlignment.Center),
                    new("title", "العنوان", ReportValueKind.Text, 30),
                    new("message", "الرسالة", ReportValueKind.Text, 45),
                    new("type", "النوع", ReportValueKind.Text, 18, ReportAlignment.Center),
                    new("priority", "الأولوية", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("isRead", "الحالة", ReportValueKind.Text, 12, ReportAlignment.Center),
                    new("createdAt", "تاريخ الإنشاء", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("createdTime", "وقت الإنشاء", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("readAt", "تاريخ القراءة", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("readTime", "وقت القراءة", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("comment", "التعليق", ReportValueKind.Text, 30),
                    new("reminderDate", "تاريخ التذكير", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("reminderTime", "وقت التذكير", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("isReminderSent", "تم إرسال التذكير", ReportValueKind.Text, 13, ReportAlignment.Center),
                    new("relatedEntityType", "نوع الكيان المرتبط", ReportValueKind.Text, 18),
                    new("relatedEntityId", "رقم الكيان المرتبط", ReportValueKind.Number, 13, ReportAlignment.Center),
                    new("actionButtonText", "نص زر الإجراء", ReportValueKind.Text, 16),
                    new("actionUrl", "رابط الإجراء", ReportValueKind.Text, 30),
                    new("targetUser", "المستخدم المستهدف", ReportValueKind.Text, 16),
                    new("additionalData", "بيانات إضافية", ReportValueKind.Text, 30),
                    new("isDesktopNotificationSent", "أُرسل إشعار سطح مكتب", ReportValueKind.Text, 15, ReportAlignment.Center),
                    new("desktopNotificationSentAt", "تاريخ إرسال إشعار سطح المكتب", ReportValueKind.Date, 16, ReportAlignment.Center),
                    new("desktopNotificationSentTime", "وقت إرسال إشعار سطح المكتب", ReportValueKind.Text, 13, ReportAlignment.Center),
                }
            };

            foreach (var n in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(n.Id),
                    ReportValue.FromText(n.Title),
                    ReportValue.FromText(n.Message),
                    ReportValue.FromText(
                        $"{NotificationViewModel.GetNotificationTypeName(n.Type)} ({(int)n.Type})"),
                    ReportValue.FromText(
                        $"{NotificationViewModel.GetPriorityName(n.Priority)} ({(int)n.Priority})"),
                    ReportValue.FromText(n.IsRead ? "مقروء" : "غير مقروء"),
                    ReportValue.FromDate(n.CreatedAt),
                    TimeValue(n.CreatedAt),
                    DateValue(n.ReadAt),
                    TimeValue(n.ReadAt),
                    ReportValue.FromText(n.Comment),
                    DateValue(n.ReminderDate),
                    TimeValue(n.ReminderDate),
                    YesNo(n.IsReminderSent),
                    ReportValue.FromText(n.RelatedEntityType),
                    n.RelatedEntityId.HasValue
                        ? ReportValue.FromNumber(n.RelatedEntityId.Value)
                        : ReportValue.Empty,
                    ReportValue.FromText(n.ActionButtonText),
                    ReportValue.FromText(n.ActionUrl),
                    ReportValue.FromText(n.TargetUser),
                    ReportValue.FromText(n.AdditionalData),
                    YesNo(n.IsDesktopNotificationSent),
                    DateValue(n.DesktopNotificationSentAt),
                    TimeValue(n.DesktopNotificationSentAt)));
            }
            document.Sections.Add(table);

            document.Sections.Add(new TextSection
            {
                Title = "ملاحظات",
                SheetName = ReportTitle,
                Paragraphs = new List<string>
                {
                    "هذا التقرير لقطة لحظة الضغط تحترم فلتر وبحث وترتيب شاشة الإشعارات؛ " +
                    "البحث في العنوان والرسالة فقط كما في الشاشة. النوع والأولوية يظهران " +
                    "بالاسم العربي وبين قوسين رمز القيمة في النموذج. التواريخ قيم مكتوبة " +
                    "النوع، والوقت في عمود منفصل بجانب كل تاريخ حتى لا يضيع في أي صيغة."
                }
            });

            return document;
        }

        private static ReportValue DateValue(DateTime? value)
            => value.HasValue ? ReportValue.FromDate(value.Value) : ReportValue.Empty;

        private static ReportValue TimeValue(DateTime? value)
            => value.HasValue
                ? ReportValue.FromText(value.Value.ToString("HH:mm:ss", CultureInfo.InvariantCulture))
                : ReportValue.Empty;

        private static ReportValue YesNo(bool value)
            => ReportValue.FromText(value ? "نعم" : "لا");
    }

}
