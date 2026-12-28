// App.xaml.cs
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        // الثيم قبل أول نافذة: يُقرأ الاختيار ويُطبَّق من
        // المنشئ (قبل InitializeComponent وRun)، ثم يُعاد
        // تطبيقه مرة واحدة قبل إنشاء نافذة حالة بدء التشغيل
        // لأن موارد App.xaml تُحمَّل بعد المنشئ وبوابات ما
        // قبل بدء التشغيل قد تفتح تلك النافذة قبل OnStartup.
        // فشل التحميل المبكر لا يمنع الإقلاع؛ OnStartup يعيد
        // المحاولة ويسجّل الخطأ.
        public App()
        {
            try { ThemeService.LoadAndApply(); }
            catch { /* إعادة المحاولة والتسجيل في OnStartup */ }
        }

        private static bool _themeAppliedBeforeFirstWindow;

        private static NotificationSchedulerService? _notificationScheduler;
        private static System.Threading.Timer? _dailyBackupTimer;
        public static int UnreadNotificationCount { get; set; } = 0;
        private static Views.StartupStatusWindow? _startupStatusWindow;
        private static Mutex? _singleInstanceMutex;
        public static string? CurrentUsername { get; set; }

        /// <summary>
        /// النص الإرشادي لمنتقي التاريخ يأتي من موارد WPF بلغة
        /// نظام التشغيل لا من Language، فبقي «Select a date»
        /// على ويندوز إنجليزي رغم التعريب. نستبدله عربيًا عند
        /// التحميل وعند مسح التاريخ، دون مساس بالقيمة المختارة.
        /// </summary>
        private void DatePicker_LoadedArabicWatermark(
            object sender, RoutedEventArgs e)
        {
            if (sender is not DatePicker picker)
                return;
            void Apply()
            {
                if (picker.SelectedDate.HasValue)
                    return;
                picker.ApplyTemplate();
                // PART_Watermark داخل قالب DatePickerTextBox
                // الداخلي لا قالب المنتقي نفسه، فالبحث بالاسم
                // المباشر لا يصل إليه؛ نمشي الشجرة البصرية كلها
                var stack = new Stack<DependencyObject>();
                stack.Push(picker);
                while (stack.Count > 0)
                {
                    var node = stack.Pop();
                    if (node is ContentControl watermark
                        && watermark.Name == "PART_Watermark")
                        watermark.Content = "اختر التاريخ";
                    int children = VisualTreeHelper.GetChildrenCount(node);
                    for (int i = 0; i < children; i++)
                        stack.Push(VisualTreeHelper.GetChild(node, i));
                }
            }
            Apply();
            picker.SelectedDateChanged -= DatePicker_SelectedDateChangedWatermark;
            picker.SelectedDateChanged += DatePicker_SelectedDateChangedWatermark;
        }

        private void DatePicker_SelectedDateChangedWatermark(
            object? sender, SelectionChangedEventArgs e)
        {
            if (sender is DatePicker picker && !picker.SelectedDate.HasValue)
                DatePicker_LoadedArabicWatermark(picker, new RoutedEventArgs());
        }

        // حالة Full Screen المشتركة بين جميع الصفحات
        public static bool IsFullScreen { get; set; } = false;
        private static UpdateService? _updateService;
        private static bool _settingsExistedAtStartup;
        private static bool _shuttingDown = false;
        private static bool _startupComplete = false;
        private static bool _transitioningWindows = false; // علم مؤقت لتعطيل شبكة الأمان أثناء الانتقال
        private static bool _isPrimaryInstance = false; // هذه العملية صاحبة قفل النسخة الواحدة
        private static bool _restarting = false; // إعادة تشغيل مقصودة: لا مزامنة إغلاق فوقها

        // قفل خمول الجلسة (بند 22): إخفاء النوافذ وطلب دخول صاحب
        // الجلسة نفسه، دون إغلاق أي نافذة أو فقد عمل غير محفوظ.
        private static DispatcherTimer? _idleLockTimer;
        private static DateTime _lastActivityUtc = DateTime.UtcNow;
        private static bool _idleLocked = false;
        private static readonly List<Window> _idleHiddenWindows = new();

        private static void StartIdleSessionLockWatch()
        {
            if (_idleLockTimer != null)
                return;
            _lastActivityUtc = DateTime.UtcNow;
            InputManager.Current.PreProcessInput += (_, e) =>
            {
                if (e.StagingItem.Input is MouseEventArgs or KeyEventArgs
                    or TouchEventArgs or StylusEventArgs)
                    _lastActivityUtc = DateTime.UtcNow;
            };
            _idleLockTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(15)
            };
            _idleLockTimer.Tick += (_, _) => CheckIdleSessionLock();
            _idleLockTimer.Start();
        }

        private static void CheckIdleSessionLock()
        {
            try
            {
                if (_idleLocked || _shuttingDown || CurrentUser.LoggedInUser == null)
                    return;
                int idleMinutes = SettingsManager.CurrentSettings?.IdleSessionLockMinutes ?? 0;
                if (idleMinutes <= 0)
                    return;
                if (DateTime.UtcNow - _lastActivityUtc < TimeSpan.FromMinutes(idleMinutes))
                    return;
                LockIdleSession();
            }
            catch (Exception ex)
            {
                LogException(ex, "IdleSessionLock");
            }
        }

        private static void LockIdleSession()
        {
            string username = CurrentUser.LoggedInUser?.Username ?? CurrentUsername ?? string.Empty;
            _idleHiddenWindows.Clear();
            foreach (Window window in Current.Windows.Cast<Window>().ToList())
            {
                if (window.IsVisible)
                {
                    _idleHiddenWindows.Add(window);
                    window.Hide();
                }
            }
            _idleLocked = true;
            var login = new LoginPage(idleLock: true, lockedUsername: username);
            login.Show();
            login.Activate();
            LogException(new Exception("Idle session locked."), "IdleSessionLock");
        }

        /// <summary>فتح قفل الخمول بعد دخول صاحب الجلسة: إعادة النوافذ كما كانت.</summary>
        public static void UnlockIdleSession(LoginPage login)
        {
            foreach (Window window in _idleHiddenWindows.ToList())
            {
                try { window.Show(); }
                catch (Exception ex) { LogException(ex, "IdleSessionUnlock"); }
            }
            _idleHiddenWindows.Clear();
            _idleLocked = false;
            _lastActivityUtc = DateTime.UtcNow;
            login.Close();
            LogException(new Exception("Idle session unlocked."), "IdleSessionLock");
        }

        /// <summary>
        /// فك نسخة مشفرة مؤقتًا لمسارات بدء التشغيل (استيراد/ما قبل
        /// ترحيل): المحفوظة أولًا، فإن غابت أو أخطأت يُطلب من
        /// المستخدم مرة. يعيد false برسالة عربية عند الإلغاء/الخطأ.
        /// </summary>
        private static bool TryDecryptBackupForStartup(
            string backupPath, out string plainPath, out bool isTemp, out string error)
        {
            plainPath = backupPath;
            isTemp = false;
            error = string.Empty;
            if (!BackupFileEncryption.IsEncryptedFile(backupPath))
                return true;
            try
            {
                (plainPath, isTemp, _) =
                    BackupService.DecryptToTempIfEncrypted(backupPath, null);
                return true;
            }
            catch (BackupEncryptionException)
            {
                string? entered = Views.BackupPasswordPrompt.Ask(null,
                    $"النسخة «{Path.GetFileName(backupPath)}» مشفرة بكلمة سر.\n" +
                    "أدخل كلمة سر التشفير لفكها. الإلغاء أو كلمة خاطئة يعني عدم استخدامها.");
                if (entered == null)
                {
                    error = "أُلغي إدخال كلمة سر النسخة المشفرة.";
                    return false;
                }
                try
                {
                    (plainPath, isTemp, _) =
                        BackupService.DecryptToTempIfEncrypted(backupPath, entered);
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
                }
            }
        }

        private static void InitializeLogging()
        {
            // سجل تشخيصي واحد مدوّر لكل البرنامج (بند 20) بدل ملف
            // جديد باسم وقت التشغيل عند كل إقلاع.
            RotatingLogService.InitializeDefault();
        }

        // ---------- شاشة حالة بدء التشغيل (بند 20) ----------

        private static void ShowStartupStatus(string status)
        {
            try
            {
                if (!_themeAppliedBeforeFirstWindow)
                {
                    _themeAppliedBeforeFirstWindow = true;
                    try { ThemeService.LoadAndApply(); }
                    catch { /* OnStartup يعيد المحاولة ويسجّل */ }
                }
                _startupStatusWindow ??= new Views.StartupStatusWindow();
                _startupStatusWindow.SetStatus(status);
                if (!_startupStatusWindow.IsVisible)
                    _startupStatusWindow.Show();
            }
            catch
            {
                // شاشة الحالة تجميلية: فشلها لا يمنع بدء التشغيل
                _startupStatusWindow = null;
            }
        }

        private async Task SetStartupStatusAsync(string status)
        {
            ShowStartupStatus(status);
            // إفساح المجال لخيط الواجهة لرسم الحالة قبل المرحلة
            // الثقيلة التالية المتزامنة، فلا تبقى الشاشة مجمدة على
            // مرحلة قديمة طوال الإقلاع.
            try
            {
                await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            catch { /* رسم الحالة لا يعطّل مرحلة بدء التشغيل نفسها */ }
        }

        private static void HideStartupStatus()
        {
            try { _startupStatusWindow?.Hide(); } catch { }
        }

        private static void CloseStartupStatus()
        {
            try { _startupStatusWindow?.Close(); } catch { }
            _startupStatusWindow = null;
        }





        private static async Task CheckForUpdatesAsync()
        {
            try
            {
                _updateService = new UpdateService();
                var release = await _updateService.CheckForUpdatesAsync();

                if (release != null)
                {
                    // إشعار تحديث ظاهر للمستخدم (بند 6) بدل سطر سجل صامت
                    UpdateService.NotifyUpdateAvailable(release);
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "UpdateCheck");
            }
        }
    }
}
