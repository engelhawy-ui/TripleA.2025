// النسخ اليومي والمزامنة عند البدء والتسجيل والاستثناءات والإغلاق وإعادة التشغيل وحوار الاستعادة.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
// App.xaml.cs
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class App
    {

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

                // سياق مباشر قصدًا: نسخ يومي لا يطلق تحويل عقود قديم عبر المصنع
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
                AppDialogs.Show(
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
                    AppDialogs.Show(result.Message,
                        "مصالحة حالة المزامنة بعد الاستعادة",
                        MessageBoxButton.OK,
                        result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }
                catch (Exception ex)
                {
                    LogException(ex, "RestoreReconciliation");
                    AppDialogs.Show(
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
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush")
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
    }
}
