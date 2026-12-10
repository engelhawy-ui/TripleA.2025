using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class NotificationsPage : Page
    {
        private List<Notification> _allNotifications = new List<Notification>();
        private List<Notification> _filteredNotifications = new List<Notification>();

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
        }

        private void ApplyFilter()
        {
            IEnumerable<Notification> filtered = _allNotifications;

            // Apply type filter
            if (AllRadio?.IsChecked == true)
            {
                filtered = filtered.ToList();
            }
            else if (UnreadRadio?.IsChecked == true)
            {
                filtered = filtered.Where(n => !n.IsRead);
            }
            else if (HighPriorityRadio?.IsChecked == true)
            {
                filtered = filtered.Where(n => n.Priority == NotificationPriority.High || n.Priority == NotificationPriority.Critical);
            }
            else if (MediumPriorityRadio?.IsChecked == true)
            {
                filtered = filtered.Where(n => n.Priority == NotificationPriority.Medium || n.Priority == NotificationPriority.Low);
            }

            // Apply search
            if (!string.IsNullOrEmpty(SearchTextBox?.Text))
            {
                var searchTerm = SearchTextBox.Text.ToLower();
                filtered = filtered.Where(n => 
                    n.Title.ToLower().Contains(searchTerm) || 
                    n.Message.ToLower().Contains(searchTerm));
            }

            // Apply sort
            if (SortComboBox?.SelectedItem is ComboBoxItem item && item.Tag != null)
            {
                var sortType = item.Tag.ToString();
                switch (sortType)
                {
                    case "Newest":
                        filtered = filtered.OrderByDescending(n => n.CreatedAt);
                        break;
                    case "Oldest":
                        filtered = filtered.OrderBy(n => n.CreatedAt);
                        break;
                    case "Priority":
                        filtered = filtered.OrderByDescending(n => n.Priority);
                        break;
                }
            }

            _filteredNotifications = filtered.ToList();

            if (NotificationsList != null)
            {
                NotificationsList.ItemsSource = _filteredNotifications.Select(n => new NotificationViewModel(n)).ToList();
            }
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

        private void ExportNotifications_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "CSV Files|*.csv|All Files|*.*",
                    DefaultExt = "csv",
                    FileName = $"notifications_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    // Export to a real .csv file (content and extension match)
                    using (var context = new AppDbContext())
                    {
                        var notifications = context.Notifications.OrderByDescending(n => n.CreatedAt).ToList();
                        var csv = new System.Text.StringBuilder();
                        csv.AppendLine("العنوان,الرسالة,النوع,الأولوية,الحالة,التاريخ");

                        foreach (var n in notifications)
                        {
                            var viewModel = new NotificationViewModel(n);
                            csv.AppendLine(string.Join(",",
                                CsvEscape(n.Title),
                                CsvEscape(n.Message),
                                CsvEscape(viewModel.TypeName),
                                CsvEscape(viewModel.PriorityName),
                                n.IsRead ? "مقروء" : "غير مقروء",
                                n.CreatedAt.ToString("dd/MM/yyyy HH:mm:ss")));
                        }

                        // UTF8 مع BOM حتى يعرض Excel العربية صحيحة
                        System.IO.File.WriteAllText(saveFileDialog.FileName, csv.ToString(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                    }

                    MessageBox.Show("تم تصدير الإشعارات بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء تصدير الإشعارات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string CsvEscape(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            return value;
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
        private string GetNotificationTypeName(NotificationType type)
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

        private string GetPriorityName(NotificationPriority priority)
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
}
