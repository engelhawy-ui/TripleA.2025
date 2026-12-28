// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من NotificationsPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class NotificationsPage
    {
        /// <summary>
        /// ملخص واتساب: نص عربي جاهز يُنسخ للحافظة ويُعرض للنسخ اليدوي —
        /// بلا إرسال تلقائي وبلا أرقام هواتف (لا تدخل المدخلات أصلًا).
        /// يُعاد حساب التنبيهات لحظة الضغط حتى لا يُنسخ ملخص قديم.
        /// </summary>
        private async void WhatsAppSummary_Click(object sender, RoutedEventArgs e)
        {
            // إعادة الحساب لحظة الضغط لكن خارج خيط الواجهة
            try
            {
                var alerts = await Task.Run(() =>
                {
                    using var context = new AppDbContext();
                    return SmartAlertsService.Load(context, DateTime.Today);
                });
                _smartAlerts = alerts;
                _shownSmartAlerts.Clear();
                foreach (var alert in _smartAlerts)
                    _shownSmartAlerts.Add(new SmartAlertViewModel(alert));
                if (SmartAlertsCountText != null)
                    SmartAlertsCountText.Text =
                        _smartAlerts.Count > 0 ? $"({_smartAlerts.Count})" : "";
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "حساب التنبيهات الذكية", ex);
                return;
            }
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
                    AppDialogs.Show($"تعذّر النسخ للحافظة: {ex.Message}\nحدّد النص وانسخه يدويًا.",
                        "نسخ", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            closeButton.Click += (_, _) => window.Close();
            window.ShowDialog();
        }

        private void OpenSmartAlert_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is SmartAlertViewModel viewModel)
                OpenTarget(viewModel.Target);
        }

        private void OpenNotificationTarget_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not NotificationViewModel viewModel)
                return;
            MarkNotificationRead(viewModel.Id);
            OpenTarget(viewModel.Target);
        }

        private void MarkNotificationRead(int notificationId)
        {
            try
            {
                using var context = new AppDbContext();
                var notification = context.Notifications.FirstOrDefault(n => n.Id == notificationId);
                if (notification != null && !notification.IsRead)
                {
                    notification.IsRead = true;
                    notification.ReadAt = DateTime.Now;
                    context.SaveChanges();
                    ApplyLocalRead(notificationId);
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationsPage.MarkNotificationRead");
            }
        }

        /// <summary>
        /// انعكاس «قُرئ» على الحالة المحلية فقط: تحديث الصف
        /// المحمّل والعدّادات، وإخراجه من عرض «غير مقروء» إن كان
        /// هو الفلتر — بلا إعادة جلب ولا حساب تنبيهات.
        /// </summary>
        private void ApplyLocalRead(int notificationId)
        {
            var row = _loadedNotifications.FirstOrDefault(n => n.Id == notificationId);
            if (row == null || row.IsRead)
                return;
            row.IsRead = true;
            row.ReadAt = DateTime.Now;
            if (_unreadVisibleCount > 0)
                _unreadVisibleCount--;
            if (CurrentFilter() == NotificationExportFilter.Unread)
            {
                _loadedNotifications.Remove(row);
                if (_matchingCount > 0)
                    _matchingCount--;
            }
            RefreshShownFromLoaded();
            UpdateStatistics();
        }

        /// <summary>
        /// نقل الإشعار/التنبيه إلى شاشة عنصره المرتبط (بند 17)
        /// مع احترام الصلاحيات وحارس التغييرات عبر تنقل Shell
        /// المركزي المستضاف.
        /// </summary>
        private void OpenTarget(NotificationTarget? target)
        {
            if (target == null)
            {
                AppDialogs.Show(
                    "هذا الإشعار لا يحمل عنصرًا مرتبطًا يمكن فتحه. ما تفعل: راجع نصه أو ابحث عن العنصر بالبحث الشامل (Ctrl+K).",
                    "لا وجهة مرتبطة", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Window? owner = Window.GetWindow(this);
            bool allowed = target.Kind == NotificationTargetKind.Employee
                ? PermissionService.CanCurrentUser(AppPermission.ManageEmployees) ||
                  PermissionService.CanCurrentUser(AppPermission.ViewEmployeeAttachments)
                : PermissionService.CanCurrentUser(target.RequiredPermission);
            if (!allowed)
            {
                PermissionService.RequireOrWarn(
                    target.Kind == NotificationTargetKind.Employee
                        ? AppPermission.ManageEmployees
                        : target.RequiredPermission, owner);
                return;
            }

            try
            {
                // وجهة Shell مستضافة بمعاملاتها دائمًا، بنفس
                // ترجمة تنبيهات لوحة المعلومات.
                HomeRouteRequest request =
                    DashboardPageContent.RouteRequestForAlert(target);
                Views.Shell.ShellWindow.GoToRoute(
                    request.RouteKey,
                    request.Parameters == null
                        ? null
                        : new Services.Navigation.NavigationParameters(
                            new Dictionary<string, string>(
                                request.Parameters)));
            }
            catch (Exception ex)
            {
                ArabicError.Show(owner, "فتح العنصر المرتبط بالإشعار", ex);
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
                TotalCountText.Text = _totalVisibleCount.ToString();
            if (UnreadCountText != null)
                UnreadCountText.Text = _unreadVisibleCount.ToString();
            if (HighPriorityCountText != null)
                HighPriorityCountText.Text = _highVisibleCount.ToString();
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            if (!_initialized)
                return;
            // صفحة أولى من العرض الجديد فقط، بلا حساب تنبيهات ذكية
            _ = LoadNotificationsAsync(reloadSmartAlerts: false);
        }

        private async void MarkAllAsRead_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this)))
                return;
            try
            {
                await Task.Run(() =>
                {
                    using var context = new AppDbContext();
                    // تحديث SQL واحد عبر الخدمة (بند 20)؛ حارس
                    // الصلاحية أعلاه وفي الخدمة معًا.
                    new NotificationService(context).MarkAllAsRead();
                });

                // انعكاس محلي فقط: لا إعادة جلب ولا حساب تنبيهات.
                // المخفي المكرر صار مقروءًا فيظهر تاريخًا عند
                // التحديث التالي؛ حتى ذلك الحين تبقى أعداد
                // المعروض كما هي عدا غير المقروء = صفر.
                foreach (var row in _loadedNotifications)
                    row.IsRead = true;
                _unreadVisibleCount = 0;
                if (CurrentFilter() == NotificationExportFilter.Unread)
                {
                    _loadedNotifications.Clear();
                    _matchingCount = 0;
                }
                RefreshShownFromLoaded();
                UpdateStatistics();
                AppDialogs.Show("تم تحديد جميع الإشعارات كمقروءة", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تحديد الإشعارات كمقروءة", ex);
            }
        }

        private async void DeleteAll_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                return;
            // تأكيد حذف خطر: الافتراضي «لا» وEnter لا يعني نعم
            bool result = SafeConfirm.Ask(Window.GetWindow(this),
                $"هل أنت متأكد من حذف جميع الإشعارات ({_totalVisibleCount} إشعار معروض، والمخفي المكرر أيضًا)؟ لا يمكن التراجع. إشعار المبلغ التلقائي لن يعود بنفس المبلغ، وسيظهر من جديد إذا تغيّر المبلغ.",
                "تأكيد الحذف", yesText: "نعم، احذف الكل", noText: "لا، إلغاء");
            if (result)
            {
                try
                {
                    await Task.Run(() =>
                    {
                        using var context = new AppDbContext();
                        // عبر الخدمة حتى يُسجَّل إخفاء أسباب
                        // إشعارات المبلغ بنفس مبالغها فلا تعود
                        // في الفحص الدوري التالي.
                        new NotificationService(context).DeleteAllNotifications();
                    });

                    // تصفير محلي؛ التنبيهات الحية تبقى (تُحسب من البيانات)
                    _loadedNotifications.Clear();
                    _hiddenDuplicateIds.Clear();
                    _matchingCount = 0;
                    _totalVisibleCount = 0;
                    _unreadVisibleCount = 0;
                    _highVisibleCount = 0;
                    if (HiddenDuplicatesText != null)
                    {
                        HiddenDuplicatesText.Text = "";
                        HiddenDuplicatesText.Visibility = Visibility.Collapsed;
                    }
                    RefreshShownFromLoaded();
                    UpdateStatistics();
                    AppDialogs.Show("تم حذف جميع الإشعارات", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "حذف الإشعارات", ex);
                }
            }
        }

        private async void CheckNow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // الفحص (تنظيف + توليد، ~25 استعلامًا) خارج خيط
                // الواجهة بسياق خاص، ثم إعادة تحميل الصفحة.
                await Task.Run(() =>
                {
                    using var context = new AppDbContext();
                    new NotificationService(context).CheckAndGenerateNotifications();
                });

                await LoadNotificationsAsync(reloadSmartAlerts: true);
                AppDialogs.Show("تم إجراء الفحص الآن وتحديث الإشعارات", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "فحص الإشعارات الآن", ex);
            }
        }

        private async void RefreshNow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await LoadNotificationsAsync(reloadSmartAlerts: true);
                AppDialogs.Show("تم تحديث الإشعارات بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDialogs.Show($"حدث خطأ أثناء تحديث الإشعارات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
