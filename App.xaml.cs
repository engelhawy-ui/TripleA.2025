// App.xaml.cs
using System;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Settings;
using Microsoft.Data.Sqlite;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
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

        private static async Task RunDailyBackupAsync()
        {
            try
            {
                // يحترم إعداد "النسخ الاحتياطي التلقائي" الحالي (مفعّل افتراضياً)
                AppSettings settings = AppSettings.LoadSettings();
                if (!settings.AutoBackup)
                {
                    return;
                }

                // بوابة الفترة (BackupIntervalIndex: 0 يومي، 1 أسبوعي،
                // 2 شهري، 3 عند الخروج): كانت الفترة ميتة فتعمل
                // اليومية كل بدء مهما اختار المستخدم. «عند الخروج»
                // يتخطى المجدولة، والأسبوعي/الشهري يتخطيانها إن
                // وُجدت نسخة مجدولة صالحة أصغر من 7/30 يومًا.
                if (!BackupFileStore.ShouldRunDailyBackup(
                        settings.BackupIntervalIndex,
                        settings.BackupPath, DateTime.Now))
                {
                    return;
                }

                using (var context = new AppDbContext())
                {
                    var backupService = new BackupService(context);
                    if (!await backupService.EnsureDailyBackupAsync() &&
                        !string.IsNullOrEmpty(backupService.LastError))
                        LogException(new Exception(
                            "Daily backup failed: " + backupService.LastError),
                            "DailyBackup");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "DailyBackup");
            }
        }

        private static async Task RunStartupCloudSyncAsync()
        {
            try
            {
                // مزامنة سحابية تلقائية محافظة عند بدء التشغيل:
                // تعمل فقط إذا كان هناك اتصال محفوظ مسبقاً (لا تفتح متصفحاً أبداً دون طلب المستخدم)،
                // الرفع من لقطة آمنة، والتنزيل يُرحَّل فقط ولا يُطبق إلا عند إعادة التشغيل التالية.
                var syncService = new GoogleDriveSyncService();
                if (!syncService.IsConnected)
                {
                    return;
                }

                // استعادة بانتظار مصالحة (معلنة أو مكتشفة عند بدء التشغيل):
                // لا مزامنة تلقائية حتى يقرر المستخدم من صفحة النسخ الاحتياطي، حتى لا
                // تصطدم المستعادة بحارس الرفع برسالة محيّرة قبل قراره.
                // الشارة في الرئيسية وبطاقة الإعدادات تعرضان الحالة.
                if (GoogleDriveSyncService.HasRestoreReconciliationPending)
                {
                    LogException(new Exception(
                        "Auto cloud sync skipped: restore reconciliation pending."),
                        "CloudSyncAuto");
                    return;
                }

                var result = await syncService.SyncAsync(null, CancellationToken.None);
                LogException(new Exception($"Auto cloud sync result: {result.Status} - {result.Message}"), "CloudSyncAuto");

                // التحذير لا يُبتلع صامتاً: حارس الرفع يحفظه في sync-state
                // (LastWarningMessage) فيظهر في بطاقة المزامنة بصفحة النسخ الاحتياطي
                // عند فتحها، ونسجّله هنا صراحة أيضاً حتى لا يضيع أثره
                string? savedWarning = GoogleDriveSyncService.GetSavedState()?.LastWarningMessage;
                if (!string.IsNullOrEmpty(savedWarning))
                {
                    LogException(new Exception($"Auto cloud sync warning saved for Settings page: {savedWarning}"), "CloudSyncAutoWarning");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "CloudSyncAuto");
            }
        }

        internal static void LogException(Exception ex, string context = "")
        {
            // كل أخطاء البرنامج إلى السجل الواحد المدوّر نفسه.
            RotatingLogService.WriteError(
                string.IsNullOrWhiteSpace(context) ? "App" : context, ex.Message, ex);
        }

        private void SetupExceptionHandlers()
        {
            // DispatcherUnhandledException - UI thread exceptions
            this.DispatcherUnhandledException += (sender, e) =>
            {
                LogException(e.Exception, "DispatcherUnhandledException");
                // لمس نافذة تُغلق من عملية خلفية (تحميل صفحة غادرها
                // المستخدم): النتيجة المطلوبة — الإغلاق — تحققت،
                // فلا حوار خطأ. التمييز ضيق (رسالة WPF نفسها) فلا
                // يُخفى خطأ حقيقي؛ انظر WindowClosingSafety.
                if (WindowClosingLogic.IsBenignClosingException(e.Exception))
                {
                    e.Handled = true;
                    return;
                }
                // سياق الشاشة النشطة في الرسالة نفسها (اسم النافذة
                // فقط، لا بيانات) حتى يسمّي بلاغ المستخدم مكانه.
                string? activeWindow = null;
                try
                {
                    activeWindow = Current?.Windows.Cast<Window>()
                        .FirstOrDefault(w => w.IsActive)?.GetType().Name;
                }
                catch { /* السياق تحسين بلاغ لا شرط */ }
                string action = _startupComplete
                    ? "إتمام الإجراء الأخير"
                    : "بدء تشغيل البرنامج";
                if (!string.IsNullOrEmpty(activeWindow))
                    action += $" (الشاشة: {activeWindow})";
                // رسالة عربية «ما حدث + ما تفعل» مركزيًا (بند 15)
                ArabicError.Show(null, action, e.Exception, "خطأ في البرنامج");
                e.Handled = true;

                // خطأ قبل اكتمال بدء التشغيل: لا نافذة عمل يعود
                // إليها المستخدم، وOnExplicitShutdown يبقي العملية
                // حية في الخلفية بلا واجهة (شوهد فعليًا: OK ثم
                // إغلاق، والعملية باقية حتى قُتلت من Task Manager،
                // وكل فتح يعيد الخطأ). الخروج النظيف هنا يحرر قفل
                // النسخة الواحدة ويمنع الزومبي.
                if (!_startupComplete && !_shuttingDown)
                    ShutdownApplication();
            };

            // AppDomain.UnhandledException - non-UI thread exceptions
            AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    LogException(ex, "AppDomain.UnhandledException");
                    ArabicError.Show(null, "متابعة تشغيل البرنامج وسيتم إغلاقه", ex, "خطأ في البرنامج");
                }
            };

            // TaskScheduler.UnobservedTaskException - task exceptions
            TaskScheduler.UnobservedTaskException += (sender, e) =>
            {
                LogException(e.Exception, "UnobservedTaskException");
                e.SetObserved();
                // استثناء «نافذة تُغلق» وحده غير مؤذٍ (بلاغا العقود
                // المهنية ومتابعة المواقع): سجل فقط بلا حوار. أي
                // شيء آخر — ولو Aggregate مختلط — خطأ حقيقي يُعرض
                // كما كان، لكن على خيط الواجهة لا خيط جمع القمامة
                // الذي يعمل عليه هذا المعالج.
                if (!WindowClosingLogic.IsBenignClosingException(e.Exception))
                    SafeWindowOps.ShowBackgroundError(e.Exception);
            };
        }

        public static void ShutdownApplication()
        {
            if (_shuttingDown) return;
            _shuttingDown = true;

            try
            {
                LogException(new Exception($"ShutdownApplication called. Windows count: {Current.Windows.Count}\nStackTrace: {Environment.StackTrace}"), "ShutdownApplication");
                System.Diagnostics.Debug.WriteLine($"ShutdownApplication called. Windows count: {Current.Windows.Count}");

                // Close all open windows first
                foreach (Window window in Current.Windows.OfType<Window>().ToList())
                {
                    LogException(new Exception($"Closing window: {window.Title} ({window.GetType().Name})"), "ShutdownApplication");
                    System.Diagnostics.Debug.WriteLine($"Closing window: {window.Title} ({window.GetType().Name})");
                    window.Close();
                }

                // Force shutdown after a short delay to ensure all windows close
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() =>
                {
                    LogException(new Exception("Calling Current.Shutdown()"), "ShutdownApplication");
                    System.Diagnostics.Debug.WriteLine("Calling Current.Shutdown()");
                    Current.Shutdown();
                }, System.Windows.Threading.DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                LogException(ex, "ShutdownApplication");
                System.Diagnostics.Debug.WriteLine($"Error during shutdown: {ex.Message}");
                // Force shutdown anyway
                Current.Shutdown();
            }
        }


        /// <summary>
        /// إعادة تشغيل البرنامج بأمان: تُطلق نسخة جديدة تنتظر خروج هذه
        /// العملية (--restart-wait) قبل فحص قفل النسخة الواحدة، ثم تُغلق
        /// الحالية إغلاقاً طبيعياً. الإطلاق المباشر ثم الإغلاق (السلوك
        /// القديم في زر إعادة التشغيل بالإعدادات) كان يصطدم بقفل النسخة
        /// الواحدة فتُغلق النسختان معاً بدل إعادة التشغيل. مزامنة الإغلاق
        /// تُتخطى عند إعادة التشغيل: أسبابها (تطبيق تنزيل مرحّل/استعادة)
        /// تعني أن القاعدة الحالية ليست ما يجب رفعه الآن.
        /// </summary>
        public static void RestartApplication(string reason)
        {
            if (_restarting)
            {
                return;
            }
            _restarting = true;
            LogException(new Exception($"RestartApplication: {reason}"), "RestartApplication");

            try
            {
                string? exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = $"--restart-wait {Environment.ProcessId}"
                            + (AppProfile.IsTrial ? " --trial" : ""),
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                // فشل إطلاق النسخة الجديدة لا يمنع الإغلاق الآمن؛ المستخدم
                // يعيد التشغيل يدوياً وكل الحالة محفوظة على القرص
                LogException(ex, "RestartApplication");
                MessageBox.Show(
                    "تعذّر إطلاق نسخة جديدة تلقائياً. سيُغلق البرنامج الآن — أعد تشغيله يدوياً.",
                    "إعادة تشغيل البرنامج", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            ShutdownApplication();
        }

        /// <summary>
        /// ما بعد نجاح استعادة نسخة احتياطية فوق القاعدة الحية — نقطة
        /// التنسيق الوحيدة مع مسار الاستعادة: تُعلَّم المصالحة معلّقة،
        /// ثم يُفرض إعادة التشغيل قبل أي عمل آخر (البيانات في ذاكرة
        /// النوافذ المفتوحة صارت قديمة والكتابة منها فوق المستعادة خطر
        /// حقيقي). الخيار الوحيد للمستخدم هو مصير حالة المزامنة:
        /// اعتبار المستعادة هي الأساس الآن، أو إعادة التشغيل فقط
        /// والمصالحة لاحقاً من صفحة النسخ الاحتياطي. إغلاق الحوار من X يعني إعادة
        /// التشغيل فقط — لا خيار «متابعة العمل دون إعادة تشغيل».
        /// </summary>
        public static void HandleRestoreCompleted(Window? owner, string? sourceDescription = null)
        {
            GoogleDriveSyncService.MarkRestoreCompleted(sourceDescription);

            bool reconcileAsBaseline = ShowRestoreRestartDialog(owner);
            if (reconcileAsBaseline)
            {
                try
                {
                    RestoreReconciliationResult result =
                        GoogleDriveSyncService.ReconcileRestoredDatabaseAsBaseline();
                    MessageBox.Show(result.Message,
                        "مصالحة حالة المزامنة بعد الاستعادة",
                        MessageBoxButton.OK,
                        result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }
                catch (Exception ex)
                {
                    LogException(ex, "RestoreReconciliation");
                    MessageBox.Show(
                        $"فشلت المصالحة الآن ({ex.Message}). يمكنك إتمامها بعد إعادة التشغيل " +
                        "من بطاقة المزامنة في صفحة النسخ الاحتياطي — المزامنة التلقائية متوقفة حتى تقرر.",
                        "مصالحة حالة المزامنة بعد الاستعادة",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            RestartApplication("بعد استعادة نسخة احتياطية");
        }

        /// <summary>
        /// حوار فرض إعادة التشغيل بعد الاستعادة. يعيد true إن اختار
        /// المستخدم اعتبار المستعادة هي الأساس قبل إعادة التشغيل.
        /// </summary>
        private static bool ShowRestoreRestartDialog(Window? owner)
        {
            bool reconcile = false;
            var dialog = new Window
            {
                Title = "تمت الاستعادة — إعادة التشغيل مطلوبة",
                Width = 560,
                Height = 340,
                WindowStartupLocation = owner != null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ResizeMode = ResizeMode.NoResize,
                FlowDirection = FlowDirection.RightToLeft,
                Background = System.Windows.Media.Brushes.White
            };

            var panel = new System.Windows.Controls.StackPanel
            {
                Margin = new Thickness(24)
            };
            panel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "تمت استعادة النسخة الاحتياطية بنجاح.\n\n" +
                       "يجب إعادة تشغيل البرنامج الآن قبل أي عمل آخر، لأن البيانات المعروضة " +
                       "في النوافذ المفتوحة صارت قديمة والكتابة منها قد تمحو المستعادة.\n\n" +
                       "اختر مصير حالة المزامنة مع جوجل درايف:",
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 18)
            });

            var baselineButton = new System.Windows.Controls.Button
            {
                Content = "اعتبار المستعادة هي الأساس وإعادة التشغيل",
                FontSize = 14,
                Padding = new Thickness(16, 10, 16, 10),
                Margin = new Thickness(0, 0, 0, 10),
                ToolTip = "تصبح النسخة المستعادة هي المعتمدة وتُرفع إلى جوجل درايف في المزامنة التالية، " +
                          "ما دامت نسخة درايف على آخر اتفاق معروف"
            };
            baselineButton.Click += (_, _) =>
            {
                reconcile = true;
                dialog.DialogResult = true;
            };
            panel.Children.Add(baselineButton);

            var restartOnlyButton = new System.Windows.Controls.Button
            {
                Content = "إعادة التشغيل فقط — أقرر المصالحة لاحقاً من صفحة النسخ الاحتياطي",
                FontSize = 14,
                Padding = new Thickness(16, 10, 16, 10),
                ToolTip = "المزامنة التلقائية تبقى متوقفة وتظهر شارة في الرئيسية حتى تقرر"
            };
            restartOnlyButton.Click += (_, _) =>
            {
                reconcile = false;
                dialog.DialogResult = false;
            };
            panel.Children.Add(restartOnlyButton);

            dialog.Content = panel;
            dialog.ShowDialog();
            return reconcile;
        }

        public static void BeginWindowTransition()
        {
            _transitioningWindows = true;
        }

        public static void EndWindowTransition()
        {
            _transitioningWindows = false;
        }

        public static void StopBackgroundServices()
        {
            try
            {
                LogException(new Exception("StopBackgroundServices called"), "StopBackgroundServices");
                System.Diagnostics.Debug.WriteLine("StopBackgroundServices called");

                // Stop daily backup timer
                LogException(new Exception($"Disposing daily backup timer (is null: {_dailyBackupTimer == null})"), "StopBackgroundServices");
                _dailyBackupTimer?.Dispose();
                _dailyBackupTimer = null;
                LogException(new Exception("Daily backup timer disposed"), "StopBackgroundServices");

                // Stop and dispose notification scheduler
                LogException(new Exception($"Stopping notification scheduler (is null: {_notificationScheduler == null})"), "StopBackgroundServices");
                _notificationScheduler?.Stop();
                _notificationScheduler?.Dispose();
                _notificationScheduler = null;
                LogException(new Exception("Notification scheduler stopped and disposed"), "StopBackgroundServices");

                // Dispose shared DbContext
                LogException(new Exception("Disposing shared DbContext"), "StopBackgroundServices");
                DbContextManager.DisposeSharedContext();
                LogException(new Exception("Shared DbContext disposed"), "StopBackgroundServices");

                System.Diagnostics.Debug.WriteLine("Background services stopped");
                LogException(new Exception("Background services stopped successfully"), "StopBackgroundServices");
            }
            catch (Exception ex)
            {
                LogException(ex, "StopBackgroundServices");
                System.Diagnostics.Debug.WriteLine($"Error stopping background services: {ex.Message}");
            }
        }

        /// <summary>
        /// انتظار خروج العملية السابقة عند إعادة تشغيل مقصودة
        /// (--restart-wait &lt;pid&gt;) حتى 30 ثانية. انقضاء المهلة لا
        /// يمنع البدء: فحص قفل النسخة الواحدة التالي يحسم كالمعتاد.
        /// </summary>
        private static void WaitForPreviousInstanceIfRestarting()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 1; i < args.Length - 1; i++)
                {
                    if (args[i] == "--restart-wait"
                        && int.TryParse(args[i + 1], out int previousPid)
                        && previousPid != Environment.ProcessId)
                    {
                        using var previous =
                            System.Diagnostics.Process.GetProcessById(previousPid);
                        previous.WaitForExit(30000);
                        return;
                    }
                }
            }
            catch
            {
                // العملية السابقة خرجت أصلاً أو تعذر فحصها — نكمل البدء الطبيعي
            }
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            // عملية إطلاق مثبّت تحديث متحقق منه: قبل قفل النسخة
            // الواحدة والإعدادات والقاعدة كلها — النسخة الحالية ما
            // زالت تُغلق وتمسك القفل، وهذه العملية لا تفتح أي بيانات،
            // فقط تنتظر ثم تعيد التحقق من بصمة المثبّت لحظة تشغيله
            // وتمسك ملفه حتى ينتهي (UpdateService).
            string[] startupArgs = Environment.GetCommandLineArgs();
            try
            {
                _ = AppProfile.Current; // فشل مغلق عند بروفايل غير معروف
                if (TrialModeService.IsResetRequested(startupArgs))
                {
                    TrialModeService.WaitForPidIfRequested(startupArgs);
                    TrialModeService.ResetTrialRoot();
                }
                TrialModeService.EnsureTrialRoot();
                if (AppProfile.IsTrial) Directory.CreateDirectory(AppProfile.TempRoot);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "TRIPLE.A", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }
            // فحص دخان معزول (بوابة جودة): قبل قفل النسخة الواحدة
            // والإعدادات والقاعدة الحقيقية والمزامنة — قاعدة جديدة
            // في مجلد معطى فقط، وكود خروج واضح لسكربت الفحص.
            if (SmokeTest.IsSmokeTest(startupArgs))
            {
                int smokeExit = SmokeTest.Run(startupArgs);
                Shutdown(smokeExit);
                return;
            }
            // عملية تطبيق تحديث جزئي (v02.18.00): كعملية المثبّت
            // أدناه، قبل قفل النسخة الواحدة والقاعدة — تنتظر إغلاق
            // النسخة الحالية، تستبدل الملفات المعدّلة المتحقق منها
            // مع نسخة أمان ورجوع عند الفشل، ثم تعيد تشغيل البرنامج.
            if (AppProfile.IsTrial && startupArgs.Length > 1
                && (startupArgs[1] == DeltaUpdate.ApplyArgument
                    || startupArgs[1] == UpdateService.VerifiedInstallerArgument))
            {
                MessageBox.Show("التحديث معطل صراحة في النسخة التجريبية.", "TRIPLE.A", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }
            if (startupArgs.Length > 1
                && startupArgs[1] == DeltaUpdate.ApplyArgument)
            {
                InitializeLogging();
                _ = Task.Run(() =>
                {
                    DeltaUpdate.RunDeltaApplier(startupArgs);
                    Dispatcher.Invoke(() => Shutdown());
                });
                return;
            }
            if (startupArgs.Length > 1
                && startupArgs[1] == UpdateService.VerifiedInstallerArgument)
            {
                InitializeLogging();
                _ = Task.Run(() =>
                {
                    UpdateService.RunVerifiedInstallerLauncher(startupArgs);
                    Dispatcher.Invoke(() => Shutdown());
                });
                return;
            }

            // إعادة تشغيل مقصودة (RestartApplication): النسخة السابقة ما
            // زالت تُغلق وتمسك قفل النسخة الواحدة وربما تنهي نسخة الإغلاق
            // الاحتياطية — ننتظر خروجها فعلياً قبل فحص القفل حتى لا نصطدم
            // بها ولا نتسابق معها على القاعدة وحالة المزامنة.
            WaitForPreviousInstanceIfRestarting();

            // منع تشغيل نسختين معاً: نسخة ثانية خفية بقيت تعمل في الخلفية (2026-11-30)
            // كانت تمسك ملف القاعدة وتكتب فوق حالة المزامنة فتفسد تطبيق التنزيلات السحابية
            try
            {
                _singleInstanceMutex = new Mutex(true, AppProfile.MutexName, out bool createdNewInstance);
                if (!createdNewInstance)
                {
                    MessageBox.Show("البرنامج يعمل بالفعل. أغلق النسخة المفتوحة أولاً قبل تشغيل نسخة جديدة.",
                        "TRIPLE.A", MessageBoxButton.OK, MessageBoxImage.Information);
                    Shutdown();
                    return;
                }
                _isPrimaryInstance = true;
            }
            catch (AbandonedMutexException)
            {
                // نسخة سابقة أُغلقت قسراً وتركت القفل — نعتبر أنفسنا النسخة الأولى ونكمل
                _isPrimaryInstance = true;
            }
            catch
            {
                // أي فشل في القفل لا يجب أن يمنع تشغيل البرنامج
            }

            // Initialize logging and exception handlers first
            InitializeLogging();
            this.SetupExceptionHandlers();
            ShowStartupStatus("قراءة الإعدادات…");

            // بوابة الإعدادات: تلف الملف يوقف بدء التشغيل صراحة
            // برسالة تسمي مساره، ولا تُستخدم قيم افتراضية تفتح
            // قاعدة افتراضية فارغة تبدو كأن البيانات ضاعت.
            AppSettings startupSettings;
            _settingsExistedAtStartup = File.Exists(UnifiedSettingsStore.CanonicalPath)
                || File.Exists(UnifiedSettingsStore.LegacyPath);
            try
            {
                startupSettings = AppSettings.LoadSettings();
            }
            catch (Exception ex)
            {
                LogException(ex, "InitializeSettings");
                CloseStartupStatus();
                MessageBox.Show(
                    ex is CorruptSettingsException
                        ? ex.Message
                        : "تعذر تحميل إعدادات البرنامج، وتوقف بدء التشغيل حتى لا يعمل بقيم افتراضية:\n" + ex.Message,
                    "إعدادات البرنامج", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }
            if (!AppProfile.IsTrial && _settingsExistedAtStartup
                && !File.Exists(startupSettings.DatabasePath)
                && !GoogleDriveSyncService.HasPendingDownload)
            {
                CloseStartupStatus();
                MessageBox.Show(
                    "قاعدة بيانات المكتب غير موجودة في مسارها المتوقع:\n" + startupSettings.DatabasePath
                    + "\n\nتوقف البرنامج ولم ينشئ قاعدة فارغة. أعد الملف أو استعد نسخة احتياطية ثم شغّل البرنامج.",
                    "قاعدة البيانات غير موجودة", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }
            try
            {
                Directory.CreateDirectory(startupSettings.DatabasePath.Replace("database.db", ""));
                Directory.CreateDirectory(startupSettings.ContractsPath);
                Directory.CreateDirectory(startupSettings.BackupPath);
            }
            catch (Exception ex)
            {
                LogException(ex, "InitializeSettingsDirectories");
                System.Diagnostics.Debug.WriteLine($"Error initializing settings directories: {ex.Message}");
            }

            base.OnStartup(e);

            // شبكة أمان لـ OnExplicitShutdown: مراقبة إغلاق جميع النوافذ
            // يستخدم class handler لمراقبة كل النوافذ، ليس فقط MainWindow
            // تلميحات الأزرار المعطلة مركزيًا (بند 15): كل زر في
            // البرنامج يظهر تلميحه وهو معطّل، وسبب عام عند غياب
            // تلميح خاص — دون لمس شاشات المسارات الأخرى.
            EventManager.RegisterClassHandler(
                typeof(System.Windows.Controls.Button),
                FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) =>
                {
                    // معالج مركزي لكل زر: أي فشل فيه لا يجب أن
                    // يصل إلى DispatcherUnhandledException فيكسر
                    // فتح الشاشة كلها من أجل تلميح.
                    try
                    {
                        if (sender is System.Windows.Controls.Button button)
                            DisabledButtonTooltips.Attach(button);
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "DisabledButtonTooltipsAttach");
                    }
                }));

            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) =>
                {
                    if (sender is Window w)
                    {
                        // توريث حالة النافذة الرئيسية (تكبير/حجم/موضع) عبر
                        // التنقل: المسارات المركزية تطبّق قبل Show عبر
                        // WindowStateService.Navigate، وهذه شبكة أمان لأي
                        // صفحة رئيسية فُتحت دون المساعد. الحوارات المملوكة
                        // وثابتة الحجم لا يمسّها شيء (انظر الخدمة).
                        // شبكة أمان تحسينية (توريث حالة/اختصارات/
                        // سقف حجم): فشلها يُسجَّل ولا يكسر فتح
                        // النافذة عبر DispatcherUnhandledException.
                        try { WindowStateService.OnWindowLoaded(w); }
                        catch (Exception ex)
                        {
                            LogException(ex, "WindowStateOnLoaded");
                        }

                        w.Closed += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                        {
                            // لا تغلق البرنامج أثناء الانتقال بين النوافذ
                            // بلا شرط اكتمال البدء: إغلاق آخر نافذة
                            // أثناء البدء (شاشة حالة/أول تشغيل) يجب
                            // أن ينهي العملية لا أن يتركها حية بلا
                            // واجهة. أثناء البدء الطبيعي توجد دائمًا
                            // نافذة أخرى (حالة مخفية/حوار) فلا يبلغ
                            // العدد صفرًا إلا بقصد الإغلاق فعلًا.
                            // نافذة دخول مخفية تبقى في Windows بعد فتح الرئيسية،
                            // فإغلاق الرئيسية كان يترك العملية حية بلا واجهة
                            // (مثبت على Windows نظيف Actions Run #11: لا OnExit
                            // بعد 90 ثانية) — العبرة بآخر نافذة ظاهرة لا بالعدد.
                            if (!_shuttingDown && !_transitioningWindows
                                && !Current.Windows.Cast<Window>().Any(win => win.IsVisible))
                            {
                                ShutdownApplication();
                            }
                        }), System.Windows.Threading.DispatcherPriority.Background);
                    }
                }));

            // Initialize settings
            await SetStartupStatusAsync("تهيئة الإعدادات والنوافذ…");
            try
            {
                SettingsManager.LoadSettings();
            }
            catch (Exception ex)
            {
                LogException(ex, "LoadSettingsManager");
                CloseStartupStatus();
                MessageBox.Show(ex.Message, "إعدادات البرنامج",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            // آخر حالة نافذة رئيسية محفوظة، لتطبَّق على أول صفحة بعد الدخول
            WindowStateService.RestorePersisted();

            // --import-backup معطَّل صراحة: كان استيرادًا جزئيًا
            // يخلط البيانات فوق الحية ويتجاهل جداول بصمت. لا فك
            // تشفير ولا استيراد ولا تعليم مصالحة مزامنة — رسالة
            // عربية توجه للاستعادة الرسمية ثم إغلاق.
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && args[1] == "--import-backup")
            {
                CloseStartupStatus();
                MessageBox.Show(
                    DatabaseImporter.DisabledMessage,
                    "استيراد نسخة احتياطية", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
                return;
            }

            // مسار قاعدة مخصص مفقود: رسالة صريحة وتوقف، لا قاعدة
            // فارغة صامتة (بند 20). الاستثناء الوحيد تنزيل سحابي
            // مرحّل بانتظار التطبيق — قد يعيد الملف نفسه، فيُطبَّق
            // أولًا ثم يُعاد الفحص بعده.
            string? missingCustomDb = DataMigration.GetMissingCustomDatabasePath();
            if (missingCustomDb != null && !GoogleDriveSyncService.HasPendingDownload)
            {
                CloseStartupStatus();
                MessageBox.Show(
                    DataMigration.BuildMissingCustomDatabaseMessage(missingCustomDb),
                    "قاعدة البيانات غير موجودة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            await SetStartupStatusAsync("فحص المزامنة المرحّلة…");
            // تطبيق أي تنزيل سحابي مُرحَّل (pending-download) قبل فتح قاعدة البيانات
            // أو إنشاء أي DbContext — الاستبدال أثناء التشغيل غير آمن مع اتصالات مفتوحة
            try
            {
                if (!AppProfile.IsTrial && GoogleDriveSyncService.ApplyPendingDownloadAtStartup())
                {
                    LogException(new Exception("Applied staged cloud download (pending-download) to the local database."), "CloudSyncPendingDownload");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "CloudSyncPendingDownload");
            }

            // كشف استعادة لم تُعلن (نسخ ملف يدوياً/إصدار أقدم): تُعلَّم
            // للمصالحة وتتوقف المزامنة التلقائية حتى يقرر المستخدم من
            // الإعدادات، بدل اصطدامها بحارس الرفع برسالة محيّرة.
            try
            {
                if (!AppProfile.IsTrial && GoogleDriveSyncService.DetectAndMarkRestoredDatabase())
                {
                    LogException(new Exception(
                        "Restore reconciliation pending at startup; auto sync paused until user decides."),
                        "RestoreReconciliation");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "RestoreReconciliation");
            }

            // إعادة فحص المسار المخصص بعد تطبيق التنزيل المرحّل:
            // إن بقي مفقودًا فلا فتح لسياق ينشئ قاعدة فارغة مكانه.
            missingCustomDb = DataMigration.GetMissingCustomDatabasePath();
            if (missingCustomDb != null)
            {
                CloseStartupStatus();
                MessageBox.Show(
                    DataMigration.BuildMissingCustomDatabaseMessage(missingCustomDb),
                    "قاعدة البيانات غير موجودة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            await SetStartupStatusAsync("فحص قاعدة البيانات…");
            // كشف التثبيت الجديد: ملف القاعدة الحية غير موجود قبل Migrate.
            // ترحيل مسار قديم فاشل أو إعدادات تالفة يرمي هنا برسالة
            // عربية: توقف صريح، لا متابعة لقاعدة فارغة.
            bool isNewInstall;
            try
            {
                isNewInstall = !File.Exists(GoogleDriveSyncService.GetLiveDatabasePath());
            }
            catch (Exception ex)
            {
                LogException(ex, "ResolveDatabasePath");
                CloseStartupStatus();
                MessageBox.Show(ex.Message, "قاعدة البيانات",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            // شاشة أول تشغيل للتثبيت الجديد فقط
            if (isNewInstall && !AppProfile.IsTrial)
            {
                HideStartupStatus();
                var firstRunWindow = new FirstRunSetupWindow();
                bool? result = firstRunWindow.ShowDialog();

                if (result != true)
                {
                    // المستخدم ألغى - إنهاء البرنامج
                    CloseStartupStatus();
                    ShutdownApplication();
                    return;
                }
                ShowStartupStatus("تهيئة قاعدة البيانات…");

                // إذا اختار "الاتصال بالسحابة"، قاعدة البيانات موجودة الآن
                // إذا اختار "قاعدة جديدة"، سنقوم بإنشائها في الخطوات التالية
            }

            // Initialize database
            await SetStartupStatusAsync("تهيئة قاعدة البيانات…");
            try
            {
                // Use SettingsManager for database path (unified system)
                string dbPath = DataMigration.GetDatabasePath();
                string? dbDirectory = Path.GetDirectoryName(dbPath);
                if (dbDirectory != null)
                    Directory.CreateDirectory(dbDirectory);

                // Create backup directory if it doesn't exist
                string backupDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppProfile.LocalRootName, "Backup");
                Directory.CreateDirectory(backupDir);

                using (var dbContext = new AppDbContext())
                {
                    // نسخة ما قبل الترحيل لهذا التشغيل تحديداً: هي وحدها
                    // مرشحة الاستعادة عند فشل الترحيل، وبموافقة المستخدم.
                    // أحدث نسخة في المجلد (نسخة إغلاق/قبل تنزيل سحابي/يومية)
                    // لا تُستعاد صامتاً أبداً — قد تكون أقدم من شغل حقيقي
                    // أو من حالة لا علاقة لها بهذا الترحيل.
                    string? preMigrationBackupPath = null;
                    await SetStartupStatusAsync("فحص تحديثات قاعدة البيانات…");
                    var pendingMigrations = dbContext.Database.GetPendingMigrations().ToList();
                    if (pendingMigrations.Any())
                    {
                        string currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "unknown";
                        string backupFileName = $"backup_v{currentVersion}_to_pending_{DateTime.Now:yyyyMMdd_HHmmss}.db";
                        string backupPath = Path.Combine(backupDir, backupFileName);

                        // Create backup using SQLite backup API (not File.Copy for WAL databases)
                        try
                        {
                            using (var sourceConnection = new Microsoft.Data.Sqlite.SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(dbPath)))
                            using (var backupConnection = new Microsoft.Data.Sqlite.SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(backupPath)))
                            {
                                sourceConnection.Open();
                                backupConnection.Open();

                                sourceConnection.BackupDatabase(backupConnection);
                            }

                            // نسخة ما قبل الترحيل نسخة احتياطية كاملة:
                            // مشفرة إن كان التشفير مفعَّلًا (وفشل
                            // تشفيرها يعامل كفشل نسخ أدناه بحوار صريح)
                            preMigrationBackupPath =
                                BackupEncryptionPolicy.EncryptInPlaceIfEnabled(backupPath);
                            LogException(new Exception(
                                $"Pre-migration backup created: {Path.GetFileName(preMigrationBackupPath)}"),
                                "MigrationBackup");

                            // تقليم نسخ ما قبل الترحيل فقط (آخر 5): النمط
                            // العام backup_*.db كان يحذف أيضاً نسخ أمان
                            // أخرى في المجلد (قبل تنزيل سحابي مثلاً)
                            var oldPreMigrationBackups = Directory
                                .GetFiles(backupDir, "backup_v*_to_pending_*")
                                .Where(f => f.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ||
                                            f.EndsWith(".db.enc", StringComparison.OrdinalIgnoreCase))
                                .OrderByDescending(f => File.GetCreationTime(f))
                                .Skip(5);

                            foreach (var oldBackup in oldPreMigrationBackups)
                            {
                                try
                                {
                                    File.Delete(oldBackup);
                                }
                                catch (Exception ex)
                                {
                                    LogException(ex, "DeleteOldBackup");
                                }
                            }
                        }
                        catch (Exception backupEx)
                        {
                            LogException(backupEx, "MigrationBackup");
                            // حوار واحد حاسم (السابق كان يسأل سؤالين
                            // ويتجاهل إجابة الأول): بلا نسخة ما قبل ترحيل
                            // لن توجد استعادة تلقائية عند الفشل
                            // تأكيد خطر: الافتراضي «لا» وEnter لا يعني نعم (بند 15)
                            bool proceed = SafeConfirm.Ask((Window?)null,
                                $"فشل إنشاء النسخة الاحتياطية قبل تحديث قاعدة البيانات:\n\n{backupEx.Message}\n\n" +
                                "إن تابعت وفشل التحديث فلن توجد نسخة ما قبل ترحيل للاستعادة منها.\n\n" +
                                "هل تريد متابعة التحديث دون نسخة احتياطية؟",
                                "تحذير: النسخة الاحتياطية قبل التحديث",
                                yesText: "نعم، تابع دون نسخة",
                                noText: "لا، أوقف التحديث");

                            if (!proceed)
                            {
                                CloseStartupStatus();
                                Shutdown();
                                return;
                            }
                        }
                    }

                    // Set a reasonable timeout for the migration
                    dbContext.Database.SetCommandTimeout(TimeSpan.FromSeconds(30));

                    try
                    {
#if DEBUG
                        // TEST: Use isolated database for testing
                        string isolatedDb = Environment.GetEnvironmentVariable("TRIPLEA_ISOLATED_DB");
                        if (!string.IsNullOrEmpty(isolatedDb))
                        {
                            dbContext.Database.SetConnectionString(isolatedDb);
                        }

                        // TEST: Simulate failed migration using environment variable
                        if (Environment.GetEnvironmentVariable("TRIPLEA_FAIL_MIGRATION") == "1")
                        {
                            throw new Exception("TEST: Simulated migration failure for testing (TRIPLEA_FAIL_MIGRATION=1)");
                        }
#endif
                        await SetStartupStatusAsync("تحديث قاعدة البيانات…");
                        dbContext.Database.Migrate();
                    }
                    catch (Exception migrationEx)
                    {
                        LogException(migrationEx, "DatabaseMigration");

                        // مرشح الاستعادة الوحيد: نسخة ما قبل ترحيل هذا
                        // التشغيل إن وُجدت وكانت سليمة — لا أحدث نسخة
                        // خروج/يومية صامتاً، ولا استعادة بلا موافقة صريحة
                        // نسخة ما قبل ترحيل مشفرة تُفك مؤقتًا أولًا
                        // (محفوظة أو بطلب كلمة السر)؛ تعذر الفك = لا
                        // مرشح استعادة، والنسخة المشفرة باقية في مكانها.
                        string? candidatePath = preMigrationBackupPath;
                        string? decryptedCandidateTemp = null;
                        if (!string.IsNullOrEmpty(preMigrationBackupPath) &&
                            BackupFileEncryption.IsEncryptedFile(preMigrationBackupPath))
                        {
                            if (TryDecryptBackupForStartup(preMigrationBackupPath,
                                    out string plainCandidate, out bool candidateIsTemp,
                                    out string decryptError))
                            {
                                candidatePath = plainCandidate;
                                decryptedCandidateTemp = candidateIsTemp ? plainCandidate : null;
                            }
                            else
                            {
                                LogException(new Exception(
                                    "Pre-migration backup decrypt failed: " + decryptError),
                                    "MigrationRestore");
                                candidatePath = null;
                            }
                        }
                        string? restoreCandidate = ChooseMigrationRestoreCandidate(
                            candidatePath,
                            path => GoogleDriveSyncService.ValidateDatabaseFile(path, out _));
                        // اسم المرشح المؤقت يجب أن يطابق نمط ما قبل
                        // الترحيل؛ فكّنا إلى اسم عشوائي فيُقبل هنا
                        // صراحة ما دام هو ملف هذا التشغيل نفسه مفكوكًا.
                        if (restoreCandidate == null && decryptedCandidateTemp != null &&
                            GoogleDriveSyncService.ValidateDatabaseFile(
                                decryptedCandidateTemp, out _))
                            restoreCandidate = decryptedCandidateTemp;

                        if (restoreCandidate == null)
                        {
                            if (decryptedCandidateTemp != null)
                            {
                                try { File.Delete(decryptedCandidateTemp); } catch { }
                            }
                            MessageBox.Show(
                                $"فشل تحديث قاعدة البيانات، ولا توجد نسخة ما قبل ترحيل سليمة من هذا التشغيل للاستعادة منها، " +
                                $"فلن تُستعاد أي نسخة أخرى تلقائياً.\n\n{migrationEx.Message}\n\n" +
                                $"النسخ الاحتياطية موجودة في:\n{backupDir}\n\n" +
                                "يرجى التواصل مع الدعم الفني قبل أي محاولة استعادة يدوية.",
                                "فشل تحديث قاعدة البيانات",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error);
                            CloseStartupStatus();
                            Shutdown();
                            return;
                        }

                        bool restoreChoice = SafeConfirm.Ask((Window?)null,
                            $"فشل تحديث قاعدة البيانات:\n\n{migrationEx.Message}\n\n" +
                            $"توجد نسخة ما قبل الترحيل من هذا التشغيل:\n{Path.GetFileName(restoreCandidate)}\n\n" +
                            "هل تريد استعادتها فوق قاعدة البيانات الحالية؟\n" +
                            "سيعود البرنامج لقاعدة ما قبل التحديث، وسيحاول التحديث نفسه عند التشغيل التالي " +
                            "بهذا الإصدار — تواصل مع الدعم الفني قبل إعادة التشغيل.",
                            "فشل تحديث قاعدة البيانات",
                            yesText: "نعم، استعد النسخة",
                            noText: "لا، لا تستعد");

                        if (!restoreChoice)
                        {
                            if (decryptedCandidateTemp != null)
                            {
                                try { File.Delete(decryptedCandidateTemp); } catch { }
                            }
                            MessageBox.Show(
                                "لم تُستعاد أي نسخة. قاعدة البيانات قد تكون في حالة ترحيل جزئي — " +
                                "لا تستخدم البرنامج وتواصل مع الدعم الفني.",
                                "فشل تحديث قاعدة البيانات",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                            CloseStartupStatus();
                            Shutdown();
                            return;
                        }

                        try
                        {
                            dbContext.Dispose();
                            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                            using (var sourceConnection = new Microsoft.Data.Sqlite.SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(restoreCandidate)))
                            using (var targetConnection = new Microsoft.Data.Sqlite.SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(dbPath)))
                            {
                                sourceConnection.Open();
                                targetConnection.Open();
                                sourceConnection.BackupDatabase(targetConnection);
                            }
                            LogException(new Exception(
                                $"Restored pre-migration backup with user consent: {Path.GetFileName(restoreCandidate)}"),
                                "MigrationRestore");
                            MessageBox.Show(
                                "تمت استعادة نسخة ما قبل الترحيل بموافقتك.\n\n" +
                                "سيُغلق البرنامج الآن. تواصل مع الدعم الفني قبل إعادة التشغيل بهذا الإصدار " +
                                "حتى لا يتكرر فشل التحديث نفسه.",
                                "فشل تحديث قاعدة البيانات — تمت الاستعادة",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        catch (Exception restoreEx)
                        {
                            LogException(restoreEx, "BackupRestore");
                            MessageBox.Show(
                                $"فشل تحديث قاعدة البيانات وفشلت أيضاً استعادة نسخة ما قبل الترحيل.\n\n" +
                                $"التحديث: {migrationEx.Message}\nالاستعادة: {restoreEx.Message}\n\n" +
                                $"نسخة ما قبل الترحيل محفوظة في:\n{restoreCandidate}\n\nتواصل مع الدعم الفني.",
                                "خطأ حرج", MessageBoxButton.OK, MessageBoxImage.Error);
                        }

                        if (decryptedCandidateTemp != null)
                        {
                            try { File.Delete(decryptedCandidateTemp); } catch { }
                        }
                        CloseStartupStatus();
                        Shutdown();
                        return;
                    }

                    // Enable WAL Mode for better concurrency
                    await SetStartupStatusAsync("تهيئة الحسابات والبيانات…");
                    AppDbContext.EnableWalMode();

                    // تنظيف العقود المكررة من تحويل النظام القديم (مطابقة
                    // تمامًا وغير مرتبطة بأي شيء فقط، نسخة واحدة من كل
                    // مجموعة، داخل Transaction مع تسجيل). فشله لا يمنع
                    // التشغيل ويُعاد في التشغيل التالي.
                    try
                    {
                        ContractDeduplicationService.Cleanup(dbContext);
                    }
                    catch (Exception dedupEx)
                    {
                        LogException(dedupEx, "ContractDeduplication");
                    }

                    // حساب المدير الأول من أول تشغيل (إن وجد ملفه المؤقت):
                    // يُنشأ بالاسم المكتوب فعلاً وفقط على قاعدة بلا مستخدمين.
                    string tempSettingsPath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        AppProfile.LocalRootName,
                        "firstrun_temp.json");

                    if (File.Exists(tempSettingsPath))
                    {
                        try
                        {
                            var settingsJson = File.ReadAllText(tempSettingsPath);
                            // Deserialize<dynamic> يعيد JsonElement ومقارنته
                            // بـ null ترمي RuntimeBinderException فلا يُنشأ
                            // المدير أبدًا وتتكرر شاشة أول تشغيل (مثبت على
                            // Windows نظيف في Actions Run #4) — تحليل صريح.
                            using var firstrunDoc = System.Text.Json.JsonDocument.Parse(settingsJson);
                            var firstrunSettings = firstrunDoc.RootElement;

                            if (firstrunSettings.GetProperty("Mode").GetString() == "NewDatabase")
                            {
                                string username = firstrunSettings.GetProperty("Username").GetString() ?? string.Empty;
                                string passwordHash = firstrunSettings.GetProperty("Password").GetString() ?? string.Empty;
                                var applied = FirstRunAdminService.ApplyFirstRunAdmin(
                                    dbContext, username, passwordHash);
                                if (applied != FirstRunAdminResult.Created)
                                {
                                    LogException(new Exception(
                                        $"First-run admin not applied: {applied}"), "ApplyFirstRunSettings");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            LogException(ex, "ApplyFirstRunSettings");
                        }
                        finally
                        {
                            // حذف ملف الإعدادات المؤقت دائماً (يحمل هاش كلمة المرور)
                            if (File.Exists(tempSettingsPath))
                            {
                                try
                                {
                                    File.Delete(tempSettingsPath);
                                }
                                catch (Exception ex)
                                {
                                    LogException(ex, "DeleteFirstRunTempFile");
                                }
                            }
                        }
                    }

                    // تدقيق الحسابات الافتراضية قبل فحص أول تشغيل: قاعدة
                    // طازجة حساباتها كلها مزروعة من ترحيلات قديمة تُحذف
                    // حساباتها هنا فتظهر شاشة أول تشغيل بدل الدخول بكلمة
                    // معروفة. التنبيه نفسه يظهر لاحقًا بعد الإعداد.
                    var accountAudit = DatabaseSeeder.SeedDefaultUsers(dbContext);

                    // زرع خريطة «عناصر القوالب» الافتراضية (52 عنصرًا)
                    // عند أول تشغيل بعد ترحيل v02.17.00؛ فشله لا يمنع
                    // التشغيل لأن قراءة الخريطة نفسها تعيد الزرع عند
                    // أول تعبئة قالب أو فتح للصفحة.
                    // أول تشغيل على قاعدة جديدة: نماذج العملاء
                    // وتكاليف التراخيص جاهزة تلقائيًا؛ القائمة لا تُمس.
                    try
                    {
                        DefaultDataSeeder.EnsureFirstRunDefaults(
                            dbContext, isNewInstall);
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "SeedFirstRunDefaults");
                    }

                    try
                    {
                        TrialModeService.SeedTrialAccountAndSample(dbContext);
                        TemplatePlaceholderCatalog.EnsureSeeded(dbContext);
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "SeedTemplatePlaceholders");
                    }

                    // قاعدة بلا أي مستخدمين (جديدة أو مسترجعة فارغة): شاشة أول
                    // تشغيل بدل قفل صاحب البرنامج خارجاً بلا أي حساب دخول.
                    if (!dbContext.Users.Any())
                    {
                        // تحرير مقابض الملف تحسباً لاختيار استرجاع قاعدة سحابية
                        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                        HideStartupStatus();
                        var setupWindow = new FirstRunSetupWindow();
                        if (setupWindow.ShowDialog() != true)
                        {
                            CloseStartupStatus();
                            ShutdownApplication();
                            return;
                        }
                        ShowStartupStatus("تهيئة الحسابات والبيانات…");

                        if (File.Exists(tempSettingsPath))
                        {
                            try
                            {
                                var settingsJson = File.ReadAllText(tempSettingsPath);
                                using var firstrunDoc = System.Text.Json.JsonDocument.Parse(settingsJson);
                                var firstrunSettings = firstrunDoc.RootElement;
                                if (firstrunSettings.GetProperty("Mode").GetString() == "NewDatabase")
                                {
                                    FirstRunAdminService.ApplyFirstRunAdmin(
                                        dbContext,
                                        firstrunSettings.GetProperty("Username").GetString(),
                                        firstrunSettings.GetProperty("Password").GetString());
                                }
                            }
                            catch (Exception ex)
                            {
                                LogException(ex, "ApplyFirstRunSettings");
                            }
                            finally
                            {
                                try { File.Delete(tempSettingsPath); } catch { }
                            }
                        }

                        if (!dbContext.Users.Any())
                        {
                            CloseStartupStatus();
                            MessageBox.Show(
                                "لا يوجد أي حساب مستخدم للدخول. أعد تشغيل البرنامج وأكمل إعداد أول تشغيل.",
                                "إعداد أول تشغيل", MessageBoxButton.OK, MessageBoxImage.Warning);
                            ShutdownApplication();
                            return;
                        }
                    }

                    // تنبيه إبطال الحسابات الافتراضية (التدقيق نفسه جرى
                    // قبل فحص أول تشغيل أعلاه)، ويُعاد التنبيه للمدير
                    // بعد دخوله من LoginPage.
                    // التنبيه المنبثق مرة واحدة فقط عند أول اكتشاف؛
                    // بعدها يظهر فقط داخل صفحة إدارة المستخدمين حتى
                    // تُغيَّر كلمات المرور أو تُحذف الحسابات، فلا يتكرر
                    // كل تشغيل أو دخول. زوال الحسابات الافتراضية
                    // يُصفّر العلم حتى يظهر تنبيه اكتشاف جديد لاحقًا.
                    try
                    {
                        var noticeSettings = UnifiedSettingsStore.Load();
                        if (accountAudit.DefaultAccountsFound == 0
                            && accountAudit.LegacySeededForcedChange == 0)
                        {
                            if (noticeSettings.DefaultAccountNoticeShown)
                            {
                                noticeSettings.DefaultAccountNoticeShown = false;
                                UnifiedSettingsStore.Save(noticeSettings);
                            }
                        }
                        else if (accountAudit.NeedsAdminNotice
                            && !noticeSettings.DefaultAccountNoticeShown)
                        {
                            MessageBox.Show(
                                DefaultAccountGuard.BuildAdminNotice(accountAudit),
                                "تنبيه أمان الحسابات", MessageBoxButton.OK, MessageBoxImage.Warning);
                            noticeSettings.DefaultAccountNoticeShown = true;
                            UnifiedSettingsStore.Save(noticeSettings);
                        }
                    }
                    catch (Exception ex)
                    {
                        // فشل قراءة/حفظ علم التنبيه لا يمنع التشغيل ولا
                        // يعيد التنبيه المنبثق؛ يبقى ظاهرًا في إدارة
                        // المستخدمين.
                        LogException(ex, "DefaultAccountNoticeOnce");
                    }

                    // تشفير كلمات مرور بوابة العملاء القديمة الصريحة مرة واحدة
                    try
                    {
                        ClientSecretProtector.MigrateLegacyValues(dbContext);
                    }
                    catch (Exception ex)
                    {
                        // فشل التشفير لا يمنع التشغيل؛ القيم تبقى كما هي
                        // ويُعاد المحاولة في التشغيل التالي.
                        LogException(ex, "MigrateClientSecrets");
                    }

                    await SetStartupStatusAsync("فحص مرفقات الموظفين…");
                    // استيراد مرفقات الموظفين القديمة (PhotoPath وملفات
                    // EmployeeFiles على القرص) داخل القاعدة أول تشغيل
                    // إن وُجدت ملفاتها، مع بقاء المسارات احتياطًا.
                    // idempotent وفشله لا يمنع التشغيل ويُعاد التالي.
                    try
                    {
                        if (!AppProfile.IsTrial)
                        {
                        var legacyAttachments =
                            EmployeeAttachmentService.MigrateLegacyAttachments(dbContext);
                        if (legacyAttachments.TotalImported > 0 ||
                            legacyAttachments.Failed > 0)
                            LogException(new Exception(
                                $"Employee attachments legacy import: " +
                                $"photos={legacyAttachments.PhotosImported}, " +
                                $"files={legacyAttachments.FilesImported}, " +
                                $"missing={legacyAttachments.MissingFiles}, " +
                                $"failed={legacyAttachments.Failed}"),
                                "MigrateEmployeeAttachments");
                        }
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "MigrateEmployeeAttachments");
                    }

                    await SetStartupStatusAsync("حساب تقدم سير العمل…");
                    // Recalculate all workflows progress with weighted calculation (only once)
                    var progressService = new WorkflowProgressService(dbContext);
                    try
                    {
                        await progressService.RecalculateAllWorkflowsProgressAsyncOnceAsync();
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "RecalculateProgress");
                        System.Diagnostics.Debug.WriteLine($"Error recalculating progress: {ex.Message}");
                    }

                    await SetStartupStatusAsync("تشغيل الإشعارات…");
                    // Start notification scheduler
                    try
                    {
                        LogException(new Exception("Starting notification scheduler"), "StartNotificationScheduler");
                        _notificationScheduler = new NotificationSchedulerService();
                        _notificationScheduler.Start();
                        System.Diagnostics.Debug.WriteLine("Notification scheduler started successfully");
                        LogException(new Exception("Notification scheduler started successfully"), "StartNotificationScheduler");
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "StartNotificationScheduler");
                        System.Diagnostics.Debug.WriteLine($"Error starting notification scheduler: {ex.Message}");
                    }

                    // Check for unread notifications on startup
                    try
                    {
                        // نفس عدّ الشارة: ما تعرضه الصفحة فقط
                        var unreadCount = new Services.NotificationService(dbContext)
                            .GetUnreadCount();
                        if (unreadCount > 0)
                        {
                            // Store count for later use in login page
                            App.UnreadNotificationCount = unreadCount;
                            System.Diagnostics.Debug.WriteLine($"Found {unreadCount} unread notifications on startup");
                        }
                    }
                    catch (Exception ex)
                    {
                        LogException(ex, "CheckUnreadNotifications");
                        System.Diagnostics.Debug.WriteLine($"Error checking unread notifications: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                // فشل تهيئة القاعدة يوقف بدء التشغيل صراحة في كل
                // صوره: كان يعرض رسالة ثم يكمل لمؤقتات النسخ وشاشة
                // الدخول على قاعدة غير مهيأة/جزئية الترحيل.
                LogException(ex, "InitializeDatabase");
                CloseStartupStatus();
                if (ex is MissingCustomDatabaseException missingEx)
                {
                    MessageBox.Show(
                        DataMigration.BuildMissingCustomDatabaseMessage(missingEx.CustomPath),
                        "قاعدة البيانات غير موجودة",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                else if (ex is CorruptSettingsException)
                {
                    MessageBox.Show(ex.Message, "إعدادات البرنامج",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                else
                {
                    string? missingNow = null;
                    try { missingNow = DataMigration.GetMissingCustomDatabasePath(); }
                    catch { /* الرسالة العامة أدناه تكفي */ }
                    MessageBox.Show(
                        missingNow != null
                            ? DataMigration.BuildMissingCustomDatabaseMessage(missingNow)
                            : "فشلت تهيئة قاعدة البيانات وتوقف بدء التشغيل، " +
                              "حتى لا يعمل البرنامج على قاعدة غير مكتملة:\n\n" +
                              ex.Message +
                              "\n\nلم تُحذف أي بيانات. أعد تشغيل البرنامج، " +
                              "وإن تكرر الخطأ فاستعد أحدث نسخة احتياطية من داخل البرنامج أو تواصل مع الدعم الفني. " +
                              "سُجّل الخطأ في سجل الأحداث.",
                        "فشل تهيئة قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                Shutdown();
                return;
            }

            await SetStartupStatusAsync("تهيئة النسخ الاحتياطي…");
            // النسخ الاحتياطي اليومي التلقائي: مرة عند بدء التشغيل إذا لم تُنشأ نسخة اليوم،
            // ثم مؤقّت كل 24 ساعة طالما البرنامج يعمل
            try
            {
                if (!AppProfile.IsTrial)
                {
                LogException(new Exception("Starting daily backup timer"), "DailyBackupTimer");
                _ = RunDailyBackupAsync();
                _dailyBackupTimer = new System.Threading.Timer(
                    async _ => await RunDailyBackupAsync(),
                    null,
                    TimeSpan.FromHours(24),
                    TimeSpan.FromHours(24));
                LogException(new Exception("Daily backup timer started"), "DailyBackupTimer");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "DailyBackupTimer");
            }

            // النسخة الشاملة المجدولة بالمرفقات + تنظيف نسخ مرفقات
            // الموظفين المؤقتة + تنبيه القدم (سطر واحد، التفاصيل في الخدمة)
            if (!AppProfile.IsTrial) BackupSchedulerService.StartShared();

            // Open login window (this prevents the app from exiting immediately)
            CloseStartupStatus();
            try
            {
                LoginPage loginWindow = new LoginPage();
                loginWindow.Show();
                StartIdleSessionLockWatch();

                // علم اكتمال بدء التشغيل بعد ظهور شاشة الدخول فقط
                _startupComplete = true;
            }
            catch (Exception ex)
            {
                LogException(ex, "OpenLoginPage");
                MessageBox.Show($"خطأ في فتح نافذة تسجيل الدخول: {ex.Message}\n\nتم تسجيل الخطأ في سجل الأحداث.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }

            // فحص التحديثات بعد اكتمال بدء التشغيل فقط: لا إشعار
            // تحديث يسبق بوابات الإعدادات/القاعدة أو يصارع إغلاقًا
            // بسبب فشل تهيئة. غير حاجب ولا يعطّل العمل دون اتصال.
            try
            {
                if (!AppProfile.IsTrial) _ = CheckForUpdatesAsync();
            }
            catch
            {
                // Silently ignore update check errors - app should work offline
            }

            // مزامنة سحابية تلقائية في الخلفية بعد اكتمال بدء التشغيل (لا تعطّل الواجهة أبداً)
            if (!AppProfile.IsTrial) _ = RunStartupCloudSyncAsync();
        }


        /// <summary>
        /// هل اسم الملف نسخة ما قبل ترحيل (backup_v{إصدار}_to_pending_{وقت}.db)؟
        /// نسخ الإغلاق واليومية وقبل التنزيل السحابي ليست مرشحة استعادة
        /// فشل ترحيل أبداً.
        /// </summary>
        internal static bool IsPreMigrationBackupFileName(string? fileName)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }
            string name = Path.GetFileName(fileName);
            return name.StartsWith("backup_v", StringComparison.OrdinalIgnoreCase)
                && name.Contains("_to_pending_", StringComparison.OrdinalIgnoreCase)
                && (name.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".db.enc", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// مرشح استعادة فشل الترحيل الوحيد: نسخة ما قبل ترحيل هذا
        /// التشغيل إن طابقت النمط وكانت سليمة. لا بحث في المجلد عن
        /// «الأحدث» — ذلك كان يستعيد نسخة إغلاق/يومية صامتاً فوق شغل
        /// حقيقي. منطق نقي للاختبار.
        /// </summary>
        internal static string? ChooseMigrationRestoreCandidate(
            string? preMigrationBackupPath, Func<string, bool> isValidDatabase)
        {
            if (string.IsNullOrEmpty(preMigrationBackupPath)
                || !IsPreMigrationBackupFileName(preMigrationBackupPath))
            {
                return null;
            }
            return isValidDatabase(preMigrationBackupPath)
                ? preMigrationBackupPath
                : null;
        }

        protected override void OnExit(ExitEventArgs e)
        {
            LogException(new Exception($"OnExit called. StackTrace: {Environment.StackTrace}"), "OnExit");
            System.Diagnostics.Debug.WriteLine("OnExit called");

            // نسخة ثانية رُفضت بقفل النسخة الواحدة: لا نسخة إغلاق
            // احتياطية ولا مزامنة إغلاق منها — كانت تتسابق مع النسخة
            // الأساسية على القاعدة وحالة المزامنة وهي تُغلق
            if (!_isPrimaryInstance)
            {
                LogException(new Exception("OnExit: non-primary instance, skipping exit backup/sync."), "OnExit");
                base.OnExit(e);
                return;
            }

            // Watchdog أخير فقط: 60 ثانية تتسع لنسخة الإغلاق الاحتياطية
            // ولمهلة مزامنة الإغلاق (20 ثانية + سماح الإلغاء) — الخمس
            // ثوانٍ السابقة كانت تقتل الإغلاق أثناء نسخته الاحتياطية نفسها
            new Thread(() =>
            {
                Thread.Sleep(60000);
                LogException(new Exception("Watchdog triggered - forcing Environment.Exit(0)"), "OnExit");
                Environment.Exit(0);
            })
            { IsBackground = true }.Start();

            // قفل النسخة الواحدة يُحرَّر بعد نسخة/مزامنة الإغلاق لا
            // قبلهما، حتى لا تبدأ نسخة جديدة وتتسابق معهما على القاعدة

            // Stop daily backup timer
            try
            {
                LogException(new Exception($"Disposing daily backup timer (is null: {_dailyBackupTimer == null})"), "OnExit");
                _dailyBackupTimer?.Dispose();
                _dailyBackupTimer = null;
                LogException(new Exception("Daily backup timer disposed"), "OnExit");
            }
            catch (Exception ex)
            {
                LogException(ex, "StopDailyBackupTimer");
            }

            // Stop notification scheduler
            try
            {
                LogException(new Exception($"Stopping notification scheduler (is null: {_notificationScheduler == null})"), "OnExit");
                _notificationScheduler?.Stop();
                System.Diagnostics.Debug.WriteLine("Notification scheduler stopped");
                LogException(new Exception("Notification scheduler stopped"), "OnExit");
            }
            catch (Exception ex)
            {
                LogException(ex, "StopNotificationScheduler");
                System.Diagnostics.Debug.WriteLine($"Error stopping notification scheduler: {ex.Message}");
            }

            // Cleanup and backup on exit
            try
            {
                AppSettings settings = AppSettings.LoadSettings();
                // بوابة الفترة: نسخة الإغلاق لاختيار «عند الخروج»
                // (BackupIntervalIndex=3) وحده؛ اليومي/الأسبوعي/
                // الشهري يعتمدون على نسخهم المجدولة، وكانت نسخة
                // إغلاق تُنشأ عند كل إغلاق مهما كانت الفترة.
                if (settings.AutoBackup
                    && BackupFileStore.ShouldRunExitBackup(
                        settings.BackupIntervalIndex))
                {
                    LogException(new Exception("Starting exit backup"), "OnExit");
                    // Dispose all DbContexts to release database locks
                    DbContextManager.DisposeSharedContext();

                    // Wait a bit to ensure all connections are closed
                    System.Threading.Thread.Sleep(200);

                    // Use BackupService for safer direct backup
                    // Use Task.Run to avoid deadlock with UI thread
                    Task.Run(() =>
                    {
                        using (var ctx = new AppDbContext())
                        {
                            var backupService = new BackupService(ctx);
                            // مجلد الخدمة المحلّل (افتراضي عند فراغ
                            // الإعداد) لا خام الإعدادات: فراغه كان
                            // يجعل المسار نسبيًا لمجلد التشغيل
                            string exitBackupDir = backupService.GetBackupPath();
                            Directory.CreateDirectory(exitBackupDir);
                            // صيغة ExitBackup_ المدوّرة: الاسم القديم
                            // backup_* كان خارج كل تدوير فيتراكم بلا حد
                            string backupFile = Path.Combine(exitBackupDir,
                                BackupFileStore.ExitPrefix +
                                $"{DateTime.Now:yyyyMMdd_HHmmss}.db");
                            if (backupService.CreateDirectBackupAsync(backupFile)
                                    .GetAwaiter().GetResult())
                            {
                                BackupFileStore.CleanupExitBackups(
                                    exitBackupDir, keep: 7);
                                // حد «آخر 10 نسخ تلقائية» على المجموع
                                // بعد تدوير الإغلاق أيضًا: كانت نسخة
                                // الإغلاق وحدها خارج التنفيذ فيتجاوز
                                // المجموع 10 حتى النسخ التالي/فتح النافذة
                                backupService.EnforceAutomaticBackupRetention();
                            }
                            else if (!string.IsNullOrEmpty(backupService.LastError))
                                LogException(new Exception(
                                    "Exit backup failed: " + backupService.LastError),
                                    "OnExit");
                        }
                    }).GetAwaiter().GetResult();

                    LogException(new Exception("Exit backup completed"), "OnExit");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "ExitBackup");
                // Log error but don't prevent exit
                Console.WriteLine($"Error during exit backup: {ex.Message}");
            }

            // مزامنة إغلاق بمهلة قصيرة (20 ثانية) وإلغاء آمن: آخر شغل
            // الجلسة يصل درايف دون أن يتعلق الإغلاق بالشبكة. تُتخطى عند
            // إعادة تشغيل مقصودة (تطبيق تنزيل مرحّل/استعادة) وإن لم يكتمل
            // بدء التشغيل أصلاً (فشل ترحيل/إلغاء أول تشغيل) — وداخل
            // الخدمة تُتخطى أيضاً عند تنزيل مرحّل أو مصالحة استعادة معلّقة
            // أو غياب اتصال محفوظ.
            try
            {
                if (_startupComplete && !_restarting && !AppProfile.IsTrial)
                {
                    LogException(new Exception(
                        $"Starting exit sync (timeout {GoogleDriveSyncService.ExitSyncTimeout.TotalSeconds:0}s)"),
                        "ExitSync");
                    CloudSyncResult? exitSyncResult = Task.Run(
                        () => new GoogleDriveSyncService().SyncOnExitAsync())
                        .GetAwaiter().GetResult();
                    LogException(new Exception(exitSyncResult == null
                        ? "Exit sync skipped (not connected / staged download / restore pending)."
                        : $"Exit sync result: {exitSyncResult.Status} - {exitSyncResult.Message}"),
                        "ExitSync");
                }
            }
            catch (Exception ex)
            {
                // فشل مزامنة الإغلاق لا يمنع الإغلاق أبداً؛ المزامنة
                // التالية عند بدء التشغيل تعيد التقييم بالحارس
                LogException(ex, "ExitSync");
            }

            // Release single-instance mutex (after exit backup/sync)
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
                _singleInstanceMutex?.Dispose();
                _singleInstanceMutex = null;
                LogException(new Exception("Single-instance mutex released and disposed"), "OnExit");
            }
            catch (Exception ex)
            {
                LogException(ex, "ReleaseMutex");
                System.Diagnostics.Debug.WriteLine($"Error releasing mutex: {ex.Message}");
            }

            LogException(new Exception("Calling base.OnExit(e)"), "OnExit");
            base.OnExit(e);
            LogException(new Exception("base.OnExit(e) completed"), "OnExit");

            // Force exit as last resort to kill any hanging threads
            LogException(new Exception("Calling Environment.Exit(0) as last resort"), "OnExit");
            System.Diagnostics.Debug.WriteLine("Calling Environment.Exit(0) as last resort");
            Environment.Exit(0);
        }
    }
}

