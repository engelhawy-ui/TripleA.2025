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
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class NotificationsPage
    {
        private async void SendCustomNotification_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            var title = Microsoft.VisualBasic.Interaction.InputBox("أدخل عنوان الإشعار:", "إرسال إشعار مخصص", "");
            if (string.IsNullOrEmpty(title))
                return;

            var message = Microsoft.VisualBasic.Interaction.InputBox("أدخل رسالة الإشعار:", "إرسال إشعار مخصص", "");
            if (string.IsNullOrEmpty(message))
                return;

            var useReminder = SafeConfirm.Ask(Window.GetWindow(this),
                "هل تريد تحديد موعد للتذكير؟", "تذكير مجدول",
                yesText: "نعم، حدّد موعدًا", noText: "لا، بدون تذكير");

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
                    AppDialogs.Show("تنسيق التاريخ غير صحيح. سيتم إنشاء الإشعار بدون تذكير مجدول.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            try
            {
                using (var context = new AppDbContext())
                {
                    var now = DateTime.Now;
                    // تذكير مستقبلي يُنشأ مقروءًا حتى لا يظهر في
                    // الشارة قبل موعده؛ المجدول يقلبه غير مقروء
                    // عند حلول ReminderDate.
                    bool futureReminder = reminderDate.HasValue &&
                                          reminderDate.Value > now;
                    var notification = new Notification
                    {
                        Title = title,
                        Message = message,
                        Type = NotificationType.General,
                        Priority = reminderDate.HasValue ? NotificationPriority.High : NotificationPriority.Medium,
                        IsRead = futureReminder,
                        ReadAt = futureReminder ? now : null,
                        CreatedAt = now,
                        ReminderDate = reminderDate,
                        IsReminderSent = false
                    };

                    context.Notifications.Add(notification);
                    context.SaveChanges();
                }

                // صفحة أولى محدثة فقط، بلا حساب تنبيهات ذكية
                await LoadNotificationsAsync(reloadSmartAlerts: false);

                var reminderText = reminderDate.HasValue ?
                    $"سيتم تذكيرك في: {ArabicDate.FormatWithTime(reminderDate.Value)}" :
                    "تم إنشاء الإشعار بدون تذكير مجدول";

                AppDialogs.Show($"تم إرسال الإشعار بنجاح!\n\n{reminderText}", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إرسال الإشعار", ex);
            }
        }

        /// <summary>
        /// لقطة واحدة لحظة الضغط: استعلام طازج خارج خيط الواجهة
        /// بفلتر وبحث وترتيب الشاشة المطبقة فعلًا (كل المطابق،
        /// بلا سقف الصفحة — التصدير/الطباعة فعل صريح بطلب
        /// المستخدم)، ونفس إخفاء المكرر الحي كما الشاشة فالمُصدَّر
        /// هو المعروض. لا يُصدَّر الكل أبدًا عند وجود فلتر/بحث.
        /// الشاشة تُحدَّث من اللقطة ذاتها (أول صفحة منها +
        /// إحصائياتها) حتى لا يختلف المُصدَّر عما يراه المستخدم.
        /// </summary>
        private async Task<ReportDocument> BuildSnapshotDocumentAsync()
        {
            var filter = CurrentFilter();
            var sort = CurrentSort();
            var searchText = SearchTextBox?.Text ?? string.Empty;

            var snapshot = await Task.Run(() =>
            {
                using var context = new AppDbContext();
                var service = new NotificationService(context);
                var hiddenIds = service.HiddenLiveDuplicateNotificationIds();
                var allowedIds = service.VisibleNotificationIds(
                    PermissionService.CurrentRole);
                var visible = context.Notifications.AsNoTracking()
                    .Where(n => !hiddenIds.Contains(n.Id)
                        && allowedIds.Contains(n.Id));
                var rows = QueryViewPage(context, filter, searchText, sort,
                    hiddenIds, skip: 0, take: int.MaxValue, allowedIds).Rows;
                return (Rows: rows, HiddenIds: hiddenIds,
                    Total: visible.Count(),
                    Unread: visible.Count(n => !n.IsRead),
                    High: visible.Count(n =>
                        n.Priority == NotificationPriority.High ||
                        n.Priority == NotificationPriority.Critical));
            });

            _hiddenDuplicateIds = snapshot.HiddenIds;
            _totalVisibleCount = snapshot.Total;
            _unreadVisibleCount = snapshot.Unread;
            _highVisibleCount = snapshot.High;
            _matchingCount = snapshot.Rows.Count;
            _loadedNotifications = snapshot.Rows.Take(PageSize).ToList();
            RefreshShownFromLoaded();
            UpdateStatistics();

            return NotificationsReportBuilder.Build(
                snapshot.Rows,
                totalCount: snapshot.Total,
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
                var document = await BuildSnapshotDocumentAsync();
                await new ExportService().ShowSaveDialogAndExportAsync(
                    document, ExportService.TabularFormats, owner: Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تصدير الإشعارات", ex, "خطأ في التصدير");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        /// <summary>
        /// الطباعة من نفس مستند التقرير: نافذة معاينة/طباعة موحدة
        /// (معاينة BuildGeneric، طباعة مباشرة على طابعة مختارة،
        /// وحفظ PDF/HTML/Excel من النافذة) — لا PDF مؤقت للطابعة
        /// الافتراضية ولا مسار طباعة منفصل.
        /// </summary>
        private async void PrintNotifications_Click(object sender, RoutedEventArgs e)
        {
            if (_exportOrPrintInProgress)
                return;
            _exportOrPrintInProgress = true;
            try
            {
                var document = await BuildSnapshotDocumentAsync();
                ReportPrintHelper.ShowPrintWindow(document, Window.GetWindow(this));
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "طباعة الإشعارات", ex, "خطأ في الطباعة");
            }
            finally
            {
                _exportOrPrintInProgress = false;
            }
        }

        private void SortChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initialized)
                return;
            _ = LoadNotificationsAsync(reloadSmartAlerts: false);
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_initialized || _searchDebounce == null)
                return;
            // Debounce: لا استعلام مع كل حرف؛ 300ms بعد آخر حرف
            // فقط، وأي تحميل أقدم تُلغى نتيجته بجيل التحميل.
            _searchDebounce!.Stop();
            _searchDebounce.Start();
        }

        private void ViewNotification_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is NotificationViewModel viewModel)
            {
                try
                {
                    // تعليم مقروء + انعكاس محلي، بلا إعادة تحميل الصفحة
                    MarkNotificationRead(viewModel.Id);

                    string commentText = !string.IsNullOrEmpty(viewModel.Comment) ? $"\n\nالتعليق: {viewModel.Comment}" : "";
                    AppDialogs.Show(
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
                    ArabicError.Show(Window.GetWindow(this), "عرض الإشعار", ex);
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

                        // انعكاس محلي فقط
                        var row = _loadedNotifications.FirstOrDefault(n => n.Id == viewModel.Id);
                        if (row != null)
                            row.Comment = comment;
                        RefreshShownFromLoaded();
                        AppDialogs.Show("تم حفظ التعليق بنجاح!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "حفظ تعليق الإشعار", ex);
                }
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            Views.Shell.ShellWindow.GoHome();

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SafeConfirm.Ask(Window.GetWindow(this),
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج",
                    yesText: "نعم، الخروج", noText: "لا، البقاء"))
            {
                Application.Current.Shutdown();
            }
        }

        private void DeleteNotification_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is NotificationViewModel viewModel)
            {
                if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                    return;
                bool result = SafeConfirm.Ask(Window.GetWindow(this),
                    "هل أنت متأكد من حذف هذا الإشعار؟ إشعار المبلغ التلقائي لن يعود بنفس المبلغ، وسيظهر من جديد إذا تغيّر المبلغ.", "تأكيد الحذف",
                    yesText: "نعم، احذف", noText: "لا، إلغاء");
                if (result)
                {
                    try
                    {
                        using (var context = new AppDbContext())
                        {
                            // عبر الخدمة حتى يُخفى سبب إشعار
                            // المبلغ بنفس مبلغه حتى يتغيّر.
                            new NotificationService(context)
                                .DeleteNotification(viewModel.Id);
                        }

                        // إزالة محلية وتعديل العدّادات، بلا إعادة تحميل
                        var row = _loadedNotifications.FirstOrDefault(n => n.Id == viewModel.Id);
                        if (row != null)
                        {
                            _loadedNotifications.Remove(row);
                            if (_matchingCount > 0) _matchingCount--;
                            if (_totalVisibleCount > 0) _totalVisibleCount--;
                            if (!row.IsRead && _unreadVisibleCount > 0) _unreadVisibleCount--;
                            if ((row.Priority == NotificationPriority.High ||
                                 row.Priority == NotificationPriority.Critical) &&
                                _highVisibleCount > 0)
                                _highVisibleCount--;
                        }
                        RefreshShownFromLoaded();
                        UpdateStatistics();
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "حذف الإشعار", ex);
                    }
                }
            }
        }
    }
}
