using System;
using System.Collections.Generic;
using System.Linq;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using System.Windows;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة المجدولة للإشعارات - تعمل في الخلفية وتفحص دورياً
    /// لا تحتفظ بأي AppDbContext حيّ: كل دورة تنشئ سياقها الخاص وتتخلص منه،
    /// فلا استخدام لسياق واحد من خيط المؤقّت وخيط الواجهة معًا.
    /// إيقاعان: التذكيرات المجدولة كل دقيقة، والفحوص التلقائية كل ١٥ دقيقة
    /// + مرة واحدة بعد بدء التشغيل بقليل. كل الأخطاء تذهب إلى App.LogException.
    /// </summary>
    public class NotificationSchedulerService : IDisposable
    {
        private readonly System.Timers.Timer _reminderTimer;
        private readonly System.Timers.Timer _autoCheckTimer;
        private bool _isRunning;
        private int _reminderTickRunning;
        private int _autoCheckRunning;

        public NotificationSchedulerService()
        {
            // التذكيرات المجدولة كل دقيقة (مسار توصيل تذكيرات TodoPage الوحيد)
            _reminderTimer = new System.Timers.Timer(60000);
            _reminderTimer.Elapsed += OnReminderTimerElapsed;
            _reminderTimer.AutoReset = true;

            // الفحوص التلقائية كل ١٥ دقيقة
            _autoCheckTimer = new System.Timers.Timer(15 * 60 * 1000);
            _autoCheckTimer.Elapsed += OnAutoCheckTimerElapsed;
            _autoCheckTimer.AutoReset = true;
        }

        /// <summary>
        /// بدء تشغيل الخدمة
        /// </summary>
        public void Start()
        {
            if (!_isRunning)
            {
                _isRunning = true;
                _reminderTimer.Start();
                _autoCheckTimer.Start();

                // فحص تلقائي واحد بعد بدء التشغيل بقليل
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(5000);
                        if (_isRunning)
                            RunAutoChecks();
                    }
                    catch (Exception ex)
                    {
                        App.LogException(ex, "NotificationScheduler.InitialAutoCheck");
                    }
                });
            }
        }

        /// <summary>
        /// إيقاف تشغيل الخدمة
        /// </summary>
        public void Stop()
        {
            if (_isRunning)
            {
                _isRunning = false;
                _reminderTimer.Stop();
                _autoCheckTimer.Stop();
            }
        }

        /// <summary>
        /// دورة التذكيرات (كل دقيقة): سياق جديد يُتخلص منه داخل الدورة،
        /// وتُمرَّر نصوص عادية فقط إلى خيط الواجهة لعرض النوافذ.
        /// </summary>
        private void OnReminderTimerElapsed(object? sender, ElapsedEventArgs e)
        {
            if (Interlocked.Exchange(ref _reminderTickRunning, 1) == 1)
                return; // دورة سابقة ما زالت تعمل

            try
            {
                List<(string Title, string Message)> dueReminders;

                using (var context = new AppDbContext())
                {
                    var notificationService = new NotificationService(context);
                    dueReminders = notificationService.CheckScheduledReminders()
                        .Select(r => (r.Title, r.Message))
                        .ToList();
                }

                foreach (var reminder in dueReminders)
                {
                    PlayNotificationSound();
                    ShowSingleNotificationPopup(reminder.Title, reminder.Message);
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationScheduler.Reminders");
            }
            finally
            {
                Interlocked.Exchange(ref _reminderTickRunning, 0);
            }
        }

        private void OnAutoCheckTimerElapsed(object? sender, ElapsedEventArgs e)
        {
            RunAutoChecks();
        }

        /// <summary>
        /// دورة الفحوص التلقائية (كل ١٥ دقيقة + عند بدء التشغيل):
        /// العدّ والتوليد وجلب أحدث إشعار كلها داخل سياق الدورة نفسه،
        /// ولا يصل إلى خيط الواجهة إلا نصوص جاهزة.
        /// </summary>
        private void RunAutoChecks()
        {
            if (Interlocked.Exchange(ref _autoCheckRunning, 1) == 1)
                return; // دورة سابقة ما زالت تعمل

            try
            {
                int newCount;
                string? latestTitle;
                string? latestMessage;

                using (var context = new AppDbContext())
                {
                    var notificationService = new NotificationService(context);

                    // الجديد = ما أُنشئ في هذه الدورة فعلًا (معرف
                    // أكبر من آخر معرف قبلها) وغير مقروء: فرق
                    // العددين يكذب منذ صار الفحص ينظّف منتهي
                    // السبب بتعليمه مقروءًا (قد ينقص العدد الكلي
                    // رغم توليد جديد حقيقي فتضيع المنبّهة).
                    var beforeMaxId = context.Notifications
                        .Select(n => (int?)n.Id).Max() ?? 0;
                    notificationService.CheckAndGenerateNotifications();
                    newCount = context.Notifications
                        .Count(n => n.Id > beforeMaxId && !n.IsRead);

                    var latestNotification = context.Notifications
                        .Where(n => n.Id > beforeMaxId && !n.IsRead)
                        .OrderByDescending(n => n.CreatedAt)
                        .FirstOrDefault();
                    latestTitle = latestNotification?.Title;
                    latestMessage = latestNotification?.Message;
                }

                if (newCount > 0)
                {
                    PlayNotificationSound();
                    ShowNotificationPopup(newCount, latestTitle, latestMessage);
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationScheduler.AutoChecks");
            }
            finally
            {
                Interlocked.Exchange(ref _autoCheckRunning, 0);
            }
        }

        /// <summary>
        /// تشغيل صوت الإشعار
        /// </summary>
        private void PlayNotificationSound()
        {
            try
            {
                // Play system notification sound
                SystemSounds.Exclamation.Play();
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationScheduler.PlayNotificationSound");
            }
        }

        /// <summary>
        /// عرض رسالة منبثقة للإشعارات الجديدة — تستقبل نصوصًا جاهزة فقط،
        /// ولا تستعلم عن أي سياق على خيط الواجهة.
        /// </summary>
        private void ShowNotificationPopup(int newCount, string? latestTitle, string? latestMessage)
        {
            try
            {
                var title = latestTitle ?? "إشعار جديد";
                var message = latestMessage ?? (newCount == 1
                    ? "لديك إشعار جديد! اضغط على زر الإشعارات 🔔 لعرضه."
                    : $"لديك {newCount} إشعارات جديدة غير مقروءة! اضغط على زر الإشعارات 🔔 لعرضها.");

                // Must use Dispatcher to show UI from timer thread
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    var toast = new ToastNotificationWindow(title, message);
                    toast.Show();
                });
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationScheduler.ShowNotificationPopup");
            }
        }

        /// <summary>
        /// عرض إشعار واحد محدد (للتذكيرات المجدولة) — نصوص جاهزة فقط.
        /// </summary>
        private void ShowSingleNotificationPopup(string title, string message)
        {
            try
            {
                // Must use Dispatcher to show UI from timer thread
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    var toast = new ToastNotificationWindow(title, message);
                    toast.Show();
                });
            }
            catch (Exception ex)
            {
                App.LogException(ex, "NotificationScheduler.ShowSingleNotificationPopup");
            }
        }

        /// <summary>
        /// التخلص من الموارد
        /// </summary>
        public void Dispose()
        {
            Stop();
            _reminderTimer?.Dispose();
            _autoCheckTimer?.Dispose();
        }
    }
}
