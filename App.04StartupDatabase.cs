// تهيئة قاعدة البيانات عند البدء ومرحلة الترحيل ونسخته الاحتياطية.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
// App.xaml.cs
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using Microsoft.Data.Sqlite;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    public partial class App
    {
        /// <summary>
        /// هيكل تهيئة قاعدة البيانات عند بدء التشغيل: المجلدات
        /// والسياق ومرحلتا الترحيل والبذر وفشل التهيئة الموقف
        /// للبدء، منقولة حرفيًا من OnStartup؛ false توقف البدء.
        /// </summary>
        private async System.Threading.Tasks.Task<bool>
            InitializeDatabaseOnStartupAsync(bool isNewInstall)
        {
            // Initialize database
            await SetStartupStatusAsync("تهيئة قاعدة البيانات…");
            try
            {
                // الإنتاج PostgreSQL على سيرفر مُدار: لا مسار
                // ملف ولا مجلد قاعدة محلي. المسار للتجريبي
                // المعزول وحده.
                string dbPath = AppProfile.IsTrial
                    ? DataMigration.GetDatabasePath() : string.Empty;
                string? dbDirectory = AppProfile.IsTrial
                    ? Path.GetDirectoryName(dbPath) : null;
                if (dbDirectory != null)
                    Directory.CreateDirectory(dbDirectory);

                // Create backup directory if it doesn't exist
                string backupDir = AppProfile.LocalPath("Backup");
                Directory.CreateDirectory(backupDir);

                // سياق مباشر قصدًا: قبل نسخة ما قبل الترحيل والترحيل نفسه،
                // والمصنع كان سيطلق تحويل العقود القديمة قبلهما
                using (var dbContext = new AppDbContext())
                {
                    if (!await MigrateDatabaseOnStartupAsync(
                            dbContext, dbPath, backupDir))
                        return false;
                    if (!await SeedAndAuditOnStartupAsync(
                            dbContext, isNewInstall))
                        return false;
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
                    AppDialogs.Show(
                        DataMigration.BuildMissingCustomDatabaseMessage(missingEx.CustomPath),
                        "قاعدة البيانات غير موجودة",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                else if (ex is CorruptSettingsException)
                {
                    AppDialogs.Show(ex.Message, "إعدادات البرنامج",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                else
                {
                    string? missingNow = null;
                    try { missingNow = DataMigration.GetMissingCustomDatabasePath(); }
                    catch { /* الرسالة العامة أدناه تكفي */ }
                    AppDialogs.Show(
                        missingNow != null
                            ? DataMigration.BuildMissingCustomDatabaseMessage(missingNow)
                            : "فشلت تهيئة قاعدة البيانات وتوقف بدء التشغيل، " +
                              "حتى لا يعمل البرنامج على قاعدة غير مكتملة:\n\n" +
                              ex.Message +
                              "\n\nلم تُحذف أي بيانات. أعد تشغيل البرنامج، " +
                              (AppProfile.IsTrial
                                  ? "وإن تكرر الخطأ فاستعد أحدث نسخة احتياطية من داخل البرنامج أو تواصل مع الدعم الفني. "
                                  : "وإن تكرر الخطأ فتواصل مع مسؤول السيرفر؛ النسخ والاستعادة على السيرفر المُدار لا من جهاز العميل. ") +
                              "سُجّل الخطأ في سجل الأحداث.",
                        "فشل تهيئة قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                Shutdown();
                return false;
            }
            return true;
        }
        /// <summary>
        /// نسخة ما قبل الترحيل والترحيل نفسه واستعادته عند الفشل،
        /// منقولة حرفيًا من كتلة تهيئة القاعدة في OnStartup؛
        /// false تعني إيقاف بدء التشغيل كما كان return فيها.
        /// السياق مباشر قصدًا في المضيف: المصنع كان سيطلق تحويل
        /// عقود النظام القديم قبل نسخة ما قبل الترحيل والترحيل.
        /// </summary>
        private async System.Threading.Tasks.Task<bool>
            MigrateDatabaseOnStartupAsync(
                AppDbContext dbContext, string dbPath,
                string backupDir)
        {
            // نسخة ما قبل الترحيل لهذا التشغيل تحديداً: هي وحدها
            // مرشحة الاستعادة عند فشل الترحيل، وبموافقة المستخدم.
            // أحدث نسخة في المجلد (نسخة إغلاق/قبل تنزيل سحابي/يومية)
            // لا تُستعاد صامتاً أبداً — قد تكون أقدم من شغل حقيقي
            // أو من حالة لا علاقة لها بهذا الترحيل.
            string? preMigrationBackupPath = null;
            await SetStartupStatusAsync("فحص تحديثات قاعدة البيانات…");
            // إنتاج PostgreSQL: خدمة الترحيل نفسها تتحقق
            // الاتصال والمخطط برسالة عربية وترفض الترحيل من
            // العميل؛ لا فحص معلق خام هنا يسبقها بخطأ Npgsql.
            var pendingMigrations = AppProfile.IsTrial
                ? DatabaseMigrationService
                    .GetPendingMigrations(dbContext).ToList()
                : new List<string>();
            // قاعدة قائمة + ترحيلات معلقة = نسخة ما قبل
            // ترحيل سليمة شرط لا خيار: فشلها يوقف التحديث
            // والبرنامج (fail-closed)، ولا يوجد «تابع دون
            // نسخة» — ترحيل فوق بيانات حية بلا رجوع ممنوع.
            // ملف غير موجود = قاعدة جديدة تُنشأ بالترحيلات،
            // لا شيء يُنسخ ولا شيء يُفقد.
            if (pendingMigrations.Any() && AppProfile.IsTrial && File.Exists(dbPath))
            {
                string currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "unknown";
                try
                {
                    preMigrationBackupPath =
                        PreMigrationBackup.CreateVerified(
                            dbPath, backupDir,
                            $"backup_v{currentVersion}_to_pending_");
                    LogException(new Exception(
                        $"Pre-migration backup created: {Path.GetFileName(preMigrationBackupPath)}"),
                        "MigrationBackup");
                }
                catch (Exception backupEx)
                {
                    LogException(backupEx, "MigrationBackup");
                    CloseStartupStatus();
                    AppDialogs.Show(
                        $"فشل إنشاء النسخة الاحتياطية قبل تحديث قاعدة البيانات:\n\n{backupEx.Message}\n\n" +
                        "أُوقف التحديث ولم يُغيَّر شيء في قاعدة البيانات، " +
                        "لأن الترحيل دون نسخة سليمة قد يفقد بيانات بلا رجوع.\n\n" +
                        $"تحقق من مساحة القرص وصلاحيات مجلد النسخ:\n{backupDir}\n" +
                        "ثم أعد تشغيل البرنامج، أو تواصل مع الدعم الفني.",
                        "أُوقف تحديث قاعدة البيانات",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    Shutdown();
                    return false;
                }

                // تقليم نسخ ما قبل الترحيل فقط (آخر 5): النمط
                // العام backup_*.db كان يحذف أيضاً نسخ أمان
                // أخرى في المجلد (قبل تنزيل سحابي مثلاً).
                // فشل التقليم لا يوقف ترحيلًا نسخته سليمة.
                try
                {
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
                catch (Exception pruneEx)
                {
                    LogException(pruneEx, "DeleteOldBackup");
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
                // خدمة الترحيل الواحدة: بوابة أعمدة
                // الفلوس قبل أي ترحيل داخلها (الموجة صفر)
                DatabaseMigrationService.Migrate(dbContext);
                if (AppProfile.IsTrial)
                    DatabaseLocationService.MarkSetupCompleted();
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
                    AppDialogs.Show(
                        $"فشل تحديث قاعدة البيانات، ولا توجد نسخة ما قبل ترحيل سليمة من هذا التشغيل للاستعادة منها، " +
                        $"فلن تُستعاد أي نسخة أخرى تلقائياً.\n\n{migrationEx.Message}\n\n" +
                        $"النسخ الاحتياطية موجودة في:\n{backupDir}\n\n" +
                        "يرجى التواصل مع الدعم الفني قبل أي محاولة استعادة يدوية.",
                        "فشل تحديث قاعدة البيانات",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    CloseStartupStatus();
                    Shutdown();
                    return false;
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
                    AppDialogs.Show(
                        "لم تُستعاد أي نسخة. قاعدة البيانات قد تكون في حالة ترحيل جزئي — " +
                        "لا تستخدم البرنامج وتواصل مع الدعم الفني.",
                        "فشل تحديث قاعدة البيانات",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    CloseStartupStatus();
                    Shutdown();
                    return false;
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
                    AppDialogs.Show(
                        "تمت استعادة نسخة ما قبل الترحيل بموافقتك.\n\n" +
                        "سيُغلق البرنامج الآن. تواصل مع الدعم الفني قبل إعادة التشغيل بهذا الإصدار " +
                        "حتى لا يتكرر فشل التحديث نفسه.",
                        "فشل تحديث قاعدة البيانات — تمت الاستعادة",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                catch (Exception restoreEx)
                {
                    LogException(restoreEx, "BackupRestore");
                    AppDialogs.Show(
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
                return false;
            }

            return true;
        }
    }
}
