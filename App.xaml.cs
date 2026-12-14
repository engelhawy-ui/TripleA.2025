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
        private static string? _logFilePath;
        private static Mutex? _singleInstanceMutex;
        public static string? CurrentUsername { get; set; }

        // حالة Full Screen المشتركة بين جميع الصفحات
        public static bool IsFullScreen { get; set; } = false;
        private static UpdateService? _updateService;
        private static bool _shuttingDown = false;
        private static bool _startupComplete = false;
        private static bool _transitioningWindows = false; // علم مؤقت لتعطيل شبكة الأمان أثناء الانتقال

        private static void InitializeLogging()
        {
            try
            {
                string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "Logs");
                Directory.CreateDirectory(logDir);
                _logFilePath = Path.Combine(logDir, $"app_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error initializing logging: {ex.Message}");
            }
        }





        private static async Task CheckForUpdatesAsync()
        {
            try
            {
                _updateService = new UpdateService();
                var release = await _updateService.CheckForUpdatesAsync();

                if (release != null)
                {
                    // Show update banner (will be implemented in UI)
                    LogException(new Exception($"Update available: {release.TagName}"), "UpdateCheck");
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

                using (var context = new AppDbContext())
                {
                    var backupService = new BackupService(context);
                    await backupService.EnsureDailyBackupAsync();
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

                var result = await syncService.SyncAsync(null, CancellationToken.None);
                LogException(new Exception($"Auto cloud sync result: {result.Status} - {result.Message}"), "CloudSyncAuto");

                // التحذير لا يُبتلع صامتاً: حارس الرفع يحفظه في sync-state
                // (LastWarningMessage) فيظهر في بطاقة المزامنة بصفحة الإعدادات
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
            try
            {
                if (_logFilePath == null) return;

                string logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}\n" +
                                   $"Exception: {ex.GetType().Name}\n" +
                                   $"Message: {ex.Message}\n" +
                                   $"StackTrace: {ex.StackTrace}\n";

                if (ex.InnerException != null)
                {
                    logMessage += $"Inner Exception: {ex.InnerException.Message}\n";
                }

                File.AppendAllText(_logFilePath, logMessage + "\n" + new string('-', 80) + "\n");
            }
            catch
            {
                // If logging fails, at least write to debug
                System.Diagnostics.Debug.WriteLine($"Error logging exception: {ex.Message}");
            }
        }

        private void SetupExceptionHandlers()
        {
            // DispatcherUnhandledException - UI thread exceptions
            this.DispatcherUnhandledException += (sender, e) =>
            {
                LogException(e.Exception, "DispatcherUnhandledException");
                string errorMessage = $"حدث خطأ غير متوقع:\n\n{e.Exception.Message}\n\nتم تسجيل الخطأ في سجل الأحداث.";
                MessageBox.Show(errorMessage, "خطأ في البرنامج", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };

            // AppDomain.UnhandledException - non-UI thread exceptions
            AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    LogException(ex, "AppDomain.UnhandledException");
                    string errorMessage = $"حدث خطأ خطير غير متوقع:\n\n{ex.Message}\n\nتم تسجيل الخطأ في سجل الأحداث.\nالبرنامج سيتم إغلاقه.";
                    MessageBox.Show(errorMessage, "خطأ في البرنامج", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            // TaskScheduler.UnobservedTaskException - task exceptions
            TaskScheduler.UnobservedTaskException += (sender, e) =>
            {
                LogException(e.Exception, "UnobservedTaskException");
                string errorMessage = $"حدث خطأ في عملية خلفية:\n\n{e.Exception.Message}\n\nتم تسجيل الخطأ في سجل الأحداث.";
                MessageBox.Show(errorMessage, "خطأ في البرنامج", MessageBoxButton.OK, MessageBoxImage.Warning);
                e.SetObserved();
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

        protected override async void OnStartup(StartupEventArgs e)
        {
            // منع تشغيل نسختين معاً: نسخة ثانية خفية بقيت تعمل في الخلفية (2026-11-30)
            // كانت تمسك ملف القاعدة وتكتب فوق حالة المزامنة فتفسد تطبيق التنزيلات السحابية
            try
            {
                _singleInstanceMutex = new Mutex(true, "TripleA_SingleInstance", out bool createdNewInstance);
                if (!createdNewInstance)
                {
                    MessageBox.Show("البرنامج يعمل بالفعل. أغلق النسخة المفتوحة أولاً قبل تشغيل نسخة جديدة.",
                        "TRIPLE.A", MessageBoxButton.OK, MessageBoxImage.Information);
                    Shutdown();
                    return;
                }
            }
            catch (AbandonedMutexException)
            {
                // نسخة سابقة أُغلقت قسراً وتركت القفل — نعتبر أنفسنا النسخة الأولى ونكمل
            }
            catch
            {
                // أي فشل في القفل لا يجب أن يمنع تشغيل البرنامج
            }

            // Initialize logging and exception handlers first
            InitializeLogging();
            this.SetupExceptionHandlers();

            // Initialize settings and directories
            try
            {
                AppSettings settings = AppSettings.LoadSettings();
                Directory.CreateDirectory(settings.DatabasePath.Replace("database.db", ""));
                Directory.CreateDirectory(settings.ContractsPath);
                Directory.CreateDirectory(settings.BackupPath);
            }
            catch (Exception ex)
            {
                LogException(ex, "InitializeSettings");
                System.Diagnostics.Debug.WriteLine($"Error initializing settings: {ex.Message}");
            }

            base.OnStartup(e);

            // شبكة أمان لـ OnExplicitShutdown: مراقبة إغلاق جميع النوافذ
            // يستخدم class handler لمراقبة كل النوافذ، ليس فقط MainWindow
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
                        WindowStateService.OnWindowLoaded(w);

                        w.Closed += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                        {
                            // لا تغلق البرنامج أثناء الانتقال بين النوافذ
                            if (!_shuttingDown && !_transitioningWindows && Current.Windows.Count == 0 && _startupComplete)
                            {
                                ShutdownApplication();
                            }
                        }), System.Windows.Threading.DispatcherPriority.Background);
                    }
                }));

            // Initialize settings
            SettingsManager.LoadSettings();

            // آخر حالة نافذة رئيسية محفوظة، لتطبَّق على أول صفحة بعد الدخول
            WindowStateService.RestorePersisted();

            // Check for updates in background (non-blocking) - won't block app if offline
            try
            {
                _ = CheckForUpdatesAsync();
            }
            catch
            {
                // Silently ignore update check errors - app should work offline
            }

            // Check for import command line argument
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && args[1] == "--import-backup")
            {
                string backupPath = args.Length > 2 ? args[2] : 
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), 
                    "simpleaccounting_backup.db");
                DatabaseImporter.ImportFromBackup(backupPath);
                Shutdown();
                return;
            }

            // تطبيق أي تنزيل سحابي مُرحَّل (pending-download) قبل فتح قاعدة البيانات
            // أو إنشاء أي DbContext — الاستبدال أثناء التشغيل غير آمن مع اتصالات مفتوحة
            try
            {
                if (GoogleDriveSyncService.ApplyPendingDownloadAtStartup())
                {
                    LogException(new Exception("Applied staged cloud download (pending-download) to the local database."), "CloudSyncPendingDownload");
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "CloudSyncPendingDownload");
            }

            // كشف التثبيت الجديد: ملف القاعدة الحية غير موجود قبل Migrate
            bool isNewInstall = !File.Exists(GoogleDriveSyncService.GetLiveDatabasePath());

            // شاشة أول تشغيل للتثبيت الجديد فقط
            if (isNewInstall)
            {
                var firstRunWindow = new FirstRunSetupWindow();
                bool? result = firstRunWindow.ShowDialog();

                if (result != true)
                {
                    // المستخدم ألغى - إنهاء البرنامج
                    ShutdownApplication();
                    return;
                }

                // إذا اختار "الاتصال بالسحابة"، قاعدة البيانات موجودة الآن
                // إذا اختار "قاعدة جديدة"، سنقوم بإنشائها في الخطوات التالية
            }

            // Initialize database
            try
            {
                // Use SettingsManager for database path (unified system)
                string dbPath = DataMigration.GetDatabasePath();
                string? dbDirectory = Path.GetDirectoryName(dbPath);
                if (dbDirectory != null)
                    Directory.CreateDirectory(dbDirectory);

                // Create backup directory if it doesn't exist
                string backupDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "Backup");
                Directory.CreateDirectory(backupDir);

                using (var dbContext = new AppDbContext())
                {
                    // Check if there are pending migrations
                    var pendingMigrations = dbContext.Database.GetPendingMigrations().ToList();
                    if (pendingMigrations.Any())
                    {
                        string currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "unknown";
                        string backupFileName = $"backup_v{currentVersion}_to_pending_{DateTime.Now:yyyyMMdd_HHmmss}.db";
                        string backupPath = Path.Combine(backupDir, backupFileName);

                        // Create backup using SQLite backup API (not File.Copy for WAL databases)
                        try
                        {
                            using (var sourceConnection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
                            using (var backupConnection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={backupPath}"))
                            {
                                sourceConnection.Open();
                                backupConnection.Open();

                                sourceConnection.BackupDatabase(backupConnection);
                            }

                            LogException(new Exception($"Backup created: {backupFileName}"), "MigrationBackup");

                            // Keep only last 5 backups
                            var backupFiles = Directory.GetFiles(backupDir, "backup_*.db")
                                .OrderByDescending(f => File.GetCreationTime(f))
                                .Skip(5);

                            foreach (var oldBackup in backupFiles)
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
                            MessageBox.Show(
                                $"فشل إنشاء النسخة الاحتياطية قبل التحديث:\n\n{backupEx.Message}\n\nهل تريد المتابعة؟",
                                "تحذير: النسخ الاحتياطية",
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Warning);

                            if (MessageBoxResult.No == MessageBox.Show(
                                "هل تريد إلغاء عملية التحديث؟",
                                "إلغاء التحديث",
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Question))
                            {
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
                        dbContext.Database.Migrate();
                    }
                    catch (Exception migrationEx)
                    {
                        LogException(migrationEx, "DatabaseMigration");

                        // Find the most recent backup
                        var backupFiles = Directory.GetFiles(backupDir, "backup_*.db")
                            .OrderByDescending(f => File.GetCreationTime(f))
                            .FirstOrDefault();

                        if (backupFiles != null)
                        {
                            // استرجاع تلقائي بدون سؤال المستخدم
                            try
                            {
                                dbContext.Dispose();
                                using (var sourceConnection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={backupFiles}"))
                                using (var targetConnection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
                                {
                                    sourceConnection.Open();
                                    targetConnection.Open();
                                    sourceConnection.BackupDatabase(targetConnection);
                                }
                                MessageBox.Show($"Migration failed. Auto-restored from backup.\n\n{migrationEx.Message}\n\nBackup: {Path.GetFileName(backupFiles)}\n\nContact support.", "Migration Failed - Auto-Restored", MessageBoxButton.OK, MessageBoxImage.Error);
                                Shutdown();
                                return;
                            }
                            catch (Exception restoreEx)
                            {
                                LogException(restoreEx, "BackupRestore");
                                MessageBox.Show($"Migration failed AND restore failed.\n\nMigration: {migrationEx.Message}\nRestore: {restoreEx.Message}\n\nContact support.", "Critical Error", MessageBoxButton.OK, MessageBoxImage.Error);
                                Shutdown();
                                return;
                            }
                        }
                        else
                        {
                            MessageBox.Show(
                                $"فشل تحديث قاعدة البيانات ولا توجد نسخة احتياطية:\n\n{migrationEx.Message}\n\nيرجى التواصل مع الدعم الفني.",
                                "فشل التحديث",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error);

                            Shutdown();
                            return;
                        }
                    }

                    // Enable WAL Mode for better concurrency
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
                        "TripleA_UserData",
                        "firstrun_temp.json");

                    if (File.Exists(tempSettingsPath))
                    {
                        try
                        {
                            var settingsJson = File.ReadAllText(tempSettingsPath);
                            var firstrunSettings = System.Text.Json.JsonSerializer.Deserialize<dynamic>(settingsJson);

                            if (firstrunSettings != null && firstrunSettings.GetProperty("Mode").GetString() == "NewDatabase")
                            {
                                string username = firstrunSettings.GetProperty("Username").GetString();
                                string passwordHash = firstrunSettings.GetProperty("Password").GetString();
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

                    // قاعدة بلا أي مستخدمين (جديدة أو مسترجعة فارغة): شاشة أول
                    // تشغيل بدل قفل صاحب البرنامج خارجاً بلا أي حساب دخول.
                    if (!dbContext.Users.Any())
                    {
                        // تحرير مقابض الملف تحسباً لاختيار استرجاع قاعدة سحابية
                        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                        var setupWindow = new FirstRunSetupWindow();
                        if (setupWindow.ShowDialog() != true)
                        {
                            ShutdownApplication();
                            return;
                        }

                        if (File.Exists(tempSettingsPath))
                        {
                            try
                            {
                                var settingsJson = File.ReadAllText(tempSettingsPath);
                                var firstrunSettings = System.Text.Json.JsonSerializer.Deserialize<dynamic>(settingsJson);
                                if (firstrunSettings != null && firstrunSettings.GetProperty("Mode").GetString() == "NewDatabase")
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
                            MessageBox.Show(
                                "لا يوجد أي حساب مستخدم للدخول. أعد تشغيل البرنامج وأكمل إعداد أول تشغيل.",
                                "إعداد أول تشغيل", MessageBoxButton.OK, MessageBoxImage.Warning);
                            ShutdownApplication();
                            return;
                        }
                    }

                    // إبطال الحسابات الافتراضية المعروفة دون قفل صاحب البرنامج،
                    // مع تنبيه فوري بعددها حتى لا يفاجأ صاحبها عند الدخول،
                    // ويُعاد التنبيه للمدير بعد دخوله من LoginPage.
                    var accountAudit = DatabaseSeeder.SeedDefaultUsers(dbContext);
                    if (accountAudit.NeedsAdminNotice)
                    {
                        MessageBox.Show(
                            DefaultAccountGuard.BuildAdminNotice(accountAudit),
                            "تنبيه أمان الحسابات", MessageBoxButton.OK, MessageBoxImage.Warning);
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

                    // استيراد مرفقات الموظفين القديمة (PhotoPath وملفات
                    // EmployeeFiles على القرص) داخل القاعدة أول تشغيل
                    // إن وُجدت ملفاتها، مع بقاء المسارات احتياطًا.
                    // idempotent وفشله لا يمنع التشغيل ويُعاد التالي.
                    try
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
                    catch (Exception ex)
                    {
                        LogException(ex, "MigrateEmployeeAttachments");
                    }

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
                        var unreadCount = dbContext.Notifications.Count(n => !n.IsRead);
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
                LogException(ex, "InitializeDatabase");
                MessageBox.Show($"حدث خطأ أثناء تهيئة قاعدة البيانات: {ex.Message}\n\nتم تسجيل الخطأ في سجل الأحداث.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            // النسخ الاحتياطي اليومي التلقائي: مرة عند بدء التشغيل إذا لم تُنشأ نسخة اليوم،
            // ثم مؤقّت كل 24 ساعة طالما البرنامج يعمل
            try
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
            catch (Exception ex)
            {
                LogException(ex, "DailyBackupTimer");
            }

            // Open login window (this prevents the app from exiting immediately)
            try
            {
                LoginPage loginWindow = new LoginPage();
                loginWindow.Show();

                // علم اكتمال بدء التشغيل بعد ظهور شاشة الدخول فقط
                _startupComplete = true;
            }
            catch (Exception ex)
            {
                LogException(ex, "OpenLoginPage");
                MessageBox.Show($"خطأ في فتح نافذة تسجيل الدخول: {ex.Message}\n\nتم تسجيل الخطأ في سجل الأحداث.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }

            // مزامنة سحابية تلقائية في الخلفية بعد اكتمال بدء التشغيل (لا تعطّل الواجهة أبداً)
            _ = RunStartupCloudSyncAsync();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            LogException(new Exception($"OnExit called. StackTrace: {Environment.StackTrace}"), "OnExit");
            System.Diagnostics.Debug.WriteLine("OnExit called");

            // Watchdog: Force kill process after 5 seconds if anything hangs
            new Thread(() =>
            {
                Thread.Sleep(5000);
                LogException(new Exception("Watchdog triggered - forcing Environment.Exit(0)"), "OnExit");
                Environment.Exit(0);
            })
            { IsBackground = true }.Start();

            // Release single-instance mutex
            try
            {
                LogException(new Exception($"Releasing single-instance mutex (is null: {_singleInstanceMutex == null})"), "OnExit");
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
                if (settings.AutoBackup)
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
                            string backupFile = Path.Combine(settings.BackupPath, $"backup_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                            backupService.CreateDirectBackupAsync(backupFile).GetAwaiter().GetResult();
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

