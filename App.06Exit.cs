// مرشح استعادة الترحيل والإغلاق ونسخة الخروج.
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
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    partial class App
    {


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
                if (AppProfile.IsTrial && settings.AutoBackup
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
                        // سياق مباشر قصدًا: نسخة خروج لا تطلق تحويل عقود قديم عبر المصنع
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
                if (_startupComplete && !_restarting && AppProfile.IsTrial)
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
