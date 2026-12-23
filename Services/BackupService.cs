using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// نسخ احتياطي صادق: ملف SQLite حقيقي بامتداد .db دائمًا، يُنشأ بواجهة
    /// SQLite Backup API ويُفحص قبل اعتماده (انظر BackupFileStore).
    ///
    /// أُلغيت صيغة .abk: إنشاؤها كان يفشل دائمًا (إغلاق التيار قبل أرشيف
    /// Zip) أو يكتب قاعدة خامًا بامتداد مضغوط من الزر اليدوي، واستعادتها
    /// النصية كانت تستورد 4 جداول فقط وتتجاهل الباقي بصمت. ملف .abk قديم
    /// محتواه SQLite فعليًا ما زال قابلًا للاستعادة بالكشف عن المحتوى،
    /// أما المضغوط النصي فيُرفض برسالة صريحة بدل استيراد جزئي خطير.
    ///
    /// مسار القاعدة الحية من DataMigration.GetDatabasePath — نفس محلّل
    /// AppDbContext — فيسري المسار المخصص على النسخ كما يسري على البرنامج.
    /// ومجلد النسخ من إعدادات الواجهة الموحدة (BackupPath).
    /// </summary>
    public class BackupService
    {
        private readonly AppDbContext? _context;
        private string _backupPath;
        private readonly string? _liveDbPathOverride;
        private readonly IReadOnlyList<BackupFileStore.AttachmentRoot>? _attachmentRootsOverride;

        // بوابة ثابتة عبر كل نسخ الخدمة: نسخ واستعادة لا يتزامنان
        // أبدًا (مؤقت يومي + يدوي + إغلاق + استعادة من نافذة
        // أخرى كانوا يتقاتلون على القاعدة الحية ومجلد النسخ
        // والتدوير). العمليات تُسلسَل بالانتظار لا تُرفض، فلا
        // يضيع طلب مستخدم ولا تُستبدل قاعدة أثناء نسخها.
        private static readonly SemaphoreSlim BackupGate = new(1, 1);

        /// <summary>هل عملية نسخ/استعادة جارية الآن؟ (للاختبار والتشخيص)</summary>
        internal static bool IsBackupOperationRunning =>
            BackupGate.CurrentCount == 0;

        private static async Task<T> WithBackupGateAsync<T>(
            Func<Task<T>> operation)
        {
            await BackupGate.WaitAsync().ConfigureAwait(false);
            try
            {
                return await operation().ConfigureAwait(false);
            }
            finally
            {
                BackupGate.Release();
            }
        }

        /// <summary>
        /// بوابتا الاستعادة معًا: بوابة النسخ بالانتظار أولًا (استعادتان
        /// متزامنتان تتسلسلان كما كانتا)، ثم بوابة المزامنة برفض انشغال
        /// فوري — استعادة تستبدل القاعدة الحية أثناء مزامنة جارية كانت
        /// تستبدلها تحت لقطتها/رفعها، ومزامنة تبدأ أثناء الاستعادة قد
        /// ترفع نصف المستعادة أو تكتب فوقها. احتجاز بوابة المزامنة طوال
        /// الاستعادة يمنع الاتجاهين، وانشغالها يرفض الاستعادة قبل أي
        /// مساس بالحالية برسالة عربية صريحة. ترتيب البوابتين ثابت هنا،
        /// والمزامنة لا تأخذ بوابة النسخ أبدًا، فلا جمود متبادل. النواة
        /// الداخلية (RestoreFullBackupCoreAsync المستدعاة من استعادة
        /// الأرشيف) لا تعيد دخول البوابتين.
        /// </summary>
        private static Task<T> WithRestoreGatesAsync<T>(
            Func<Task<T>> operation) =>
            WithBackupGateAsync(async () =>
            {
                using IDisposable? syncGate =
                    GoogleDriveSyncService.TryEnterSyncGateBusyReject()
                    ?? throw new InvalidOperationException(
                        GoogleDriveSyncService.SyncBusyMessage);
                return await operation().ConfigureAwait(false);
            });

        public BackupService(AppDbContext? context)
            : this(context, ResolveBackupPath(), null)
        {
        }

        /// <summary>منشئ قابل للاختبار بمسارات اصطناعية.</summary>
        public BackupService(AppDbContext? context, string backupPath, string? liveDbPathOverride)
            : this(context, backupPath, liveDbPathOverride, null)
        {
        }

        /// <summary>منشئ قابل للاختبار بجذور مرفقات اصطناعية أيضًا.</summary>
        public BackupService(
            AppDbContext? context,
            string backupPath,
            string? liveDbPathOverride,
            IReadOnlyList<BackupFileStore.AttachmentRoot>? attachmentRootsOverride)
        {
            _context = context;
            _backupPath = backupPath;
            _liveDbPathOverride = liveDbPathOverride;
            _attachmentRootsOverride = attachmentRootsOverride;
            Directory.CreateDirectory(_backupPath);
        }

        private static string ResolveBackupPath()
        {
            string? configured = SettingsManager.CurrentSettings?.BackupPath;
            return !string.IsNullOrWhiteSpace(configured)
                ? configured
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TripleA_UserData", "Backup");
        }

        private string LiveDbPath => _liveDbPathOverride ?? DataMigration.GetDatabasePath();

        /// <summary>
        /// آخر خطأ نسخ بصيغة عربية للعرض/السجل: مسارات bool القديمة
        /// (تلقائي/يومي/مباشر) لا ترمي، فبدون هذا كان فشل التشفير
        /// (كلمة سر مفقودة مثلًا) صامتًا تمامًا.
        /// </summary>
        public string? LastError { get; private set; }

        // ------------------------------------------------------------
        // تشفير النسخ (بند 22): القرار وكلمة السر من BackupEncryptionPolicy
        // وحدها. مفعَّل بلا كلمة سر = فشل صريح، لا نسخة صريحة بديلة.
        // وجهة .enc مع تشفير معطَّل تُرفض حتى لا يُكتب صريح باسم مشفر.
        // ------------------------------------------------------------

        private static (string ActualPath, string? Password) ResolveNewDestination(
            string destinationPath)
        {
            string? password = BackupEncryptionPolicy.PasswordForNewBackup();
            if (password == null)
            {
                if (BackupFileEncryption.HasEncryptedExtension(destinationPath))
                    throw new BackupEncryptionException(
                        "اسم الوجهة ينتهي بـ .enc لكن تشفير النسخ معطَّل في الإعدادات؛ " +
                        "فعّل التشفير وعيّن كلمة سره من الإعدادات، أو اختر اسمًا بلا .enc. " +
                        "لم يتم إنشاء أي نسخة.");
                return (destinationPath, null);
            }
            return (BackupFileEncryption.EncryptedPathFor(destinationPath), password);
        }

        /// <summary>إنشاء نسخة قاعدة إلى وجهة فعلية، مشفرة إن وُجدت كلمة سر.</summary>
        private static void CreateDbBackupMaybeEncrypted(
            string liveDbPath, string actualDestination, string? password)
        {
            if (password == null)
            {
                BackupFileStore.CreateSqliteBackup(liveDbPath, actualDestination);
                return;
            }
            // صريح مؤقت بجانب الوجهة ثم تشفير وحذف: لا يبقى صريح
            // باسم نسخة، وفشل التشفير يحذف المؤقت ولا يترك ناقصًا.
            string plainTemp = actualDestination + ".plain-" +
                               Guid.NewGuid().ToString("N") + ".db";
            try
            {
                BackupFileStore.CreateSqliteBackup(liveDbPath, plainTemp);
                BackupFileEncryption.EncryptFile(plainTemp, actualDestination, password);
            }
            finally
            {
                try { if (File.Exists(plainTemp)) File.Delete(plainTemp); } catch { }
            }
        }

        /// <summary>إنشاء أرشيف شامل إلى وجهة فعلية، مشفرًا إن وُجدت كلمة سر.</summary>
        private static BackupFileStore.FullBackupInfo CreateFullMaybeEncrypted(
            string liveDbPath,
            IReadOnlyList<BackupFileStore.AttachmentRoot> roots,
            string actualDestination,
            IEnumerable<string> excludedPaths,
            string? password)
        {
            if (password == null)
                return BackupFileStore.CreateFullBackup(
                    liveDbPath, roots, actualDestination, excludedPaths);

            string plainTemp = actualDestination + ".plain-" +
                               Guid.NewGuid().ToString("N") + ".zip";
            try
            {
                BackupFileStore.FullBackupInfo info = BackupFileStore.CreateFullBackup(
                    liveDbPath, roots, plainTemp,
                    excludedPaths.Concat(new[] { actualDestination }));
                BackupFileEncryption.EncryptFile(plainTemp, actualDestination, password);
                return new BackupFileStore.FullBackupInfo
                {
                    ArchivePath = actualDestination,
                    AttachmentFileCount = info.AttachmentFileCount,
                    AttachmentBytes = info.AttachmentBytes,
                    ArchiveBytes = new FileInfo(actualDestination).Length,
                    Skipped = info.Skipped,
                    CreatedUtc = info.CreatedUtc
                };
            }
            finally
            {
                try { if (File.Exists(plainTemp)) File.Delete(plainTemp); } catch { }
            }
        }

        /// <summary>
        /// فك نسخة مشفرة إلى ملف مؤقت صريح للاستعادة/الفحص. يعيد
        /// (مسار الصريح، هل هو مؤقت يجب حذفه، الامتداد الداخلي).
        /// كلمة السر: المُدخلة عند الاستعادة أولًا، ثم المحفوظة؛
        /// غيابهما خطأ صريح يطلب إدخالها، والخاطئة ترمي من الفك.
        /// </summary>
        internal static (string PlainPath, bool IsTemp, string InnerExtension)
            DecryptToTempIfEncrypted(string backupFilePath, string? passwordOverride)
        {
            if (!BackupFileEncryption.IsEncryptedFile(backupFilePath))
                return (backupFilePath, false, Path.GetExtension(backupFilePath));

            // المُدخلة وحدها إن وُجدت، وإلا المحفوظة: الحالية ثم
            // السابقة (نسخ ما قبل تغيير كلمة السر).
            IReadOnlyList<string> passwords = !string.IsNullOrEmpty(passwordOverride)
                ? new[] { passwordOverride }
                : BackupEncryptionPolicy.TryGetDecryptPasswords();
            if (passwords.Count == 0)
                throw new BackupEncryptionException(
                    "هذه النسخة مشفرة بكلمة سر، ولا توجد كلمة سر محفوظة على هذا الجهاز. " +
                    "أدخل كلمة سر النسخة عند الاستعادة، أو عيّنها في الإعدادات ← " +
                    "أمان النسخ والمزامنة. لم يتم استبدال أي شيء.");

            string inner = backupFilePath;
            if (BackupFileEncryption.HasEncryptedExtension(inner))
                inner = inner[..^BackupFileEncryption.EncryptedExtension.Length];
            string innerExtension = Path.GetExtension(inner);
            if (string.IsNullOrEmpty(innerExtension))
                innerExtension = ".db";
            string tempPath = Path.Combine(Path.GetTempPath(),
                "triplea-restore-" + Guid.NewGuid().ToString("N") + innerExtension);
            WrongBackupPasswordException? lastWrong = null;
            foreach (string password in passwords)
            {
                try
                {
                    BackupFileEncryption.DecryptFile(backupFilePath, tempPath, password);
                    return (tempPath, true, innerExtension);
                }
                catch (WrongBackupPasswordException ex)
                {
                    lastWrong = ex;
                }
            }
            throw lastWrong ?? new WrongBackupPasswordException();
        }

        /// <summary>
        /// كلمة سر نسخة أمان ما قبل الاستعادة: إن كان التشفير مفعَّلًا
        /// فهي المحفوظة (أو المُدخلة للاستعادة)، وغيابهما يوقف
        /// الاستعادة قبل أي مساس بدل ترك أمان صريح — تعطيل التشفير
        /// من الإعدادات هو القرار الصريح البديل.
        /// </summary>
        private static string? SafetyPassword(string? passwordOverride)
        {
            if (!BackupEncryptionPolicy.IsEnabled)
                return null;
            return BackupEncryptionPolicy.TryGetStoredPassword()
                   ?? (!string.IsNullOrEmpty(passwordOverride)
                       ? passwordOverride
                       : throw new BackupPasswordMissingException());
        }

        private static void DeleteTempQuietly(string path, bool isTemp)
        {
            if (!isTemp)
                return;
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        /// <summary>
        /// فحص نسخة (صريحة أو مشفرة) دون استعادتها: مشفرة تُفك
        /// مؤقتًا بكلمة السر المُدخلة/المحفوظة ثم تُفحص كقاعدة أو
        /// أرشيف شامل بحسب امتدادها الداخلي.
        /// </summary>
        public bool ValidateBackupFile(string backupFilePath, string? password, out string error)
        {
            string plainPath = backupFilePath;
            bool isTemp = false;
            try
            {
                string innerExtension;
                (plainPath, isTemp, innerExtension) =
                    DecryptToTempIfEncrypted(backupFilePath, password);
                if (innerExtension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    return BackupFileStore.IsFullBackupArchive(plainPath, out error);
                return BackupFileStore.ValidateSqliteFile(plainPath, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                DeleteTempQuietly(plainPath, isTemp);
            }
        }

        public string GetBackupPath() => _backupPath;

        /// <summary>
        /// تنفيذ «آخر 10 نسخ تلقائية فقط» إن كان مفعَّلًا في
        /// الإعدادات الموحدة، على مجموع التلقائية في مجلد النسخ.
        /// يُستدعى بعد كل إنشاء تلقائي/يومي وعند وجود اليومية
        /// أصلًا، فلا يبقى المجموع فوق 10 بانتظار فتح النافذة.
        /// </summary>
        internal void EnforceAutomaticBackupRetention()
        {
            if (SettingsManager.CurrentSettings?
                    .KeepLast10AutomaticBackups ?? true)
                BackupFileStore.CleanupAutomaticBackups(_backupPath, keep: 10);
        }

        public void SetBackupPath(string backupPath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                throw new PermissionDeniedException(AppPermission.Backup,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Backup));
            if (!BackupGate.Wait(0))
                throw new InvalidOperationException(
                    "توجد عملية نسخ أو استعادة تعمل الآن؛ انتظر حتى تنتهي ثم غيّر مجلد النسخ.");
            try
            {
                _backupPath = backupPath;
                Directory.CreateDirectory(_backupPath);
            }
            finally
            {
                BackupGate.Release();
            }
        }

        /// <summary>نسخة تلقائية AutoBackup_*.db؛ يُحتفظ بأحدث 7 منها فقط.</summary>
        public Task<bool> CreateBackupAsync() =>
            WithBackupGateAsync(CreateBackupCoreAsync);

        private async Task<bool> CreateBackupCoreAsync()
        {
            // مستخدم مسجل بلا صلاحية نسخ لا ينشئ نسخًا؛ غياب الجلسة
            // (نسخ يومي/تلقائي قبل الدخول) يمر — انظر PermissionService
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return false;
            try
            {
                string destination = Path.Combine(_backupPath,
                    BackupFileStore.AutoPrefix + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
                (string actual, string? password) = ResolveNewDestination(destination);
                string live = LiveDbPath;
                await Task.Run(() => CreateDbBackupMaybeEncrypted(live, actual, password));
                BackupFileStore.CleanupPattern(_backupPath, BackupFileStore.AutoPrefix, keep: 7);
                EnforceAutomaticBackupRetention();
                LastError = null;
                DeviceAudit.TryRecord(DeviceAuditCategory.Backup,
                    "AutoBackupCreated",
                    $"أُنشئت نسخة تلقائية «{Path.GetFileName(actual)}»",
                    reference: actual);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Console.WriteLine($"Backup failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>نسخة مباشرة إلى مسار يختاره المستخدم (.db، أو .db.enc مشفرة).</summary>
        public async Task<bool> CreateDirectBackupAsync(string destinationPath) =>
            await CreateDirectBackupWithPathAsync(destinationPath) != null;

        /// <summary>
        /// كالمباشرة لكن تعيد المسار الفعلي المكتوب (يلحق .enc عند
        /// تفعيل التشفير) أو null عند الفشل مع LastError.
        /// </summary>
        public Task<string?> CreateDirectBackupWithPathAsync(string destinationPath) =>
            WithBackupGateAsync(() => CreateDirectBackupWithPathCoreAsync(destinationPath));

        private async Task<string?> CreateDirectBackupWithPathCoreAsync(string destinationPath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return null;
            try
            {
                (string actual, string? password) = ResolveNewDestination(destinationPath);
                string live = LiveDbPath;
                await Task.Run(() => CreateDbBackupMaybeEncrypted(live, actual, password));
                LastError = null;
                DeviceAudit.TryRecord(DeviceAuditCategory.Backup,
                    "DirectBackupCreated",
                    $"أُنشئت نسخة قاعدة يدوية «{Path.GetFileName(actual)}»",
                    reference: actual);
                return actual;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Console.WriteLine($"Direct backup failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// نسخة يومية واحدة DailyBackup_yyyyMMdd.db؛ يُحتفظ بأحدث 14 يومية.
        /// اليدوية والتلقائية لا تُمس هنا أبدًا.
        /// </summary>
        public Task<bool> EnsureDailyBackupAsync() =>
            WithBackupGateAsync(EnsureDailyBackupCoreAsync);

        private async Task<bool> EnsureDailyBackupCoreAsync()
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return false;
            try
            {
                string dailyPath = Path.Combine(_backupPath,
                    BackupFileStore.DailyPrefix + DateTime.Now.ToString("yyyyMMdd") + ".db");
                // نسخة اليوم موجودة وسليمة صريحة أو مشفرة: لا ثانية
                // في اليوم نفسه حتى لو فُعّل التشفير في منتصفه. أما
                // موجودة تالفة/فارغة (انقطاع قديم) فوجودها وحده ليس
                // نسخة: تُعاد كتابتها بدل إعلان نجاح يومي كاذب.
                string encryptedDailyPath =
                    BackupFileEncryption.EncryptedPathFor(dailyPath);
                if ((File.Exists(encryptedDailyPath)
                        && BackupFileEncryption.IsEncryptedFile(encryptedDailyPath))
                    || (File.Exists(dailyPath)
                        && BackupFileStore.ValidateSqliteFile(dailyPath, out _)))
                {
                    // اليومية موجودة: لا إنشاء، لكن حدّ العشر
                    // التلقائية يُنفَّذ عند بدء التشغيل أيضًا فلا
                    // يتراكم فوقه بانتظار إنشاء جديد أو فتح النافذة
                    EnforceAutomaticBackupRetention();
                    return true;
                }

                (string actual, string? password) = ResolveNewDestination(dailyPath);
                string live = LiveDbPath;
                await Task.Run(() => CreateDbBackupMaybeEncrypted(live, actual, password));
                BackupFileStore.CleanupPattern(_backupPath, BackupFileStore.DailyPrefix, keep: 14);
                EnforceAutomaticBackupRetention();
                LastError = null;
                DeviceAudit.TryRecord(DeviceAuditCategory.Backup,
                    "DailyBackupCreated",
                    $"أُنشئت نسخة يومية «{Path.GetFileName(actual)}»",
                    reference: actual);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Console.WriteLine($"Daily backup failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// استعادة فوق القاعدة الحية. المحتوى هو الحكم لا الامتداد:
        /// SQLite سليم يُستعاد، وغيره (ومنها .abk النصية القديمة) يُرفض
        /// دون مساس بالحالية. تحت بوابتي النسخ والمزامنة
        /// (WithRestoreGatesAsync): مزامنة جارية ترفضها فورًا.
        /// </summary>
        public Task<bool> RestoreBackupAsync(
            string backupFilePath, string? password = null) =>
            WithRestoreGatesAsync(() => RestoreBackupCoreAsync(backupFilePath, password));

        private async Task<bool> RestoreBackupCoreAsync(
            string backupFilePath, string? password = null)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Restore))
                throw new PermissionDeniedException(AppPermission.Restore,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Restore));

            // مشفرة: تُفك مؤقتًا بكلمة السر المُدخلة/المحفوظة أولًا؛
            // خاطئة/مفقودة ترمي قبل أي مساس بالحالية.
            (string plainPath, bool isTemp, string innerExtension) =
                DecryptToTempIfEncrypted(backupFilePath, password);
            try
            {
                // أرشيف شامل (.zip ببيان معروف) يُستعاد شاملًا؛ zip بلا بيان يُرفض صراحة
                if (innerExtension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    if (!BackupFileStore.IsFullBackupArchive(plainPath, out string zipError))
                        throw new InvalidDataException(
                            "الملف ليس نسخة شاملة من TRIPLE.A، ولم يتم استبدال أي شيء: " + zipError);
                    await RestoreFullBackupCoreAsync(plainPath, password);
                    return true;
                }

                if (!BackupFileStore.ValidateSqliteFile(plainPath, out string error))
                {
                    throw new InvalidDataException(
                        "ملف النسخة ليس قاعدة SQLite سليمة، ولم يتم استبدال أي شيء: " + error +
                        (backupFilePath.EndsWith(".abk", StringComparison.OrdinalIgnoreCase)
                            ? "\nملفات .abk النصية القديمة كانت جزئية ولا تُستعاد؛ استخدم نسخة .db."
                            : string.Empty));
                }

                string? safetyPassword = SafetyPassword(password);
                string currentDbPath = LiveDbPath;
                DbContextManager.DisposeSharedContext();
                _context?.Dispose();
                await Task.Delay(500).ConfigureAwait(false);

                string? safetyPath = await Task.Run(() =>
                    BackupFileStore.RestoreSqliteBackup(
                        plainPath, currentDbPath, _backupPath, safetyPassword));
                // استعادة ناجحة: حدث جهاز + مقطع سجل جديد حتى
                // لا تُقرأ أحداث ما بعدها فجوة في مقطع ما قبلها
                DeviceAudit.TryRecord(DeviceAuditCategory.Restore,
                    "DatabaseRestored",
                    $"استُعيدت قاعدة من «{Path.GetFileName(backupFilePath)}»",
                    reference: safetyPath == null
                        ? backupFilePath
                        : $"{backupFilePath} | نسخة أمان: {safetyPath}");
                DeviceAudit.StartNewSegmentAfterRestore(
                    "بدأ مقطع سجل تدقيق جديد بعد استعادة قاعدة");
                return true;
            }
            finally
            {
                DeleteTempQuietly(plainPath, isTemp);
            }
        }

        /// <summary>
        /// استعادة إلى مسار مخصص واعتماده مسارًا حيًا في الإعدادات
        /// الموحدة، تحت بوابتي النسخ والمزامنة كسائر الاستعادات:
        /// اعتماد مسار حي جديد أثناء مزامنة جارية يبدّل القاعدة تحتها.
        /// </summary>
        public Task<bool> RestoreFromDbFileToCustomPathAsync(
            string dbFilePath, string targetPath, string? password = null) =>
            WithRestoreGatesAsync(() =>
                RestoreFromDbFileToCustomPathCoreAsync(dbFilePath, targetPath, password));

        private async Task<bool> RestoreFromDbFileToCustomPathCoreAsync(
            string dbFilePath, string targetPath, string? password = null)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Restore))
                throw new PermissionDeniedException(AppPermission.Restore,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Restore));

            (string plainPath, bool isTemp, _) =
                DecryptToTempIfEncrypted(dbFilePath, password);
            try
            {
                if (!BackupFileStore.ValidateSqliteFile(plainPath, out string error))
                    throw new InvalidDataException(
                        "ملف النسخة غير سليم، ولم يتم استبدال أي شيء: " + error);

                string? safetyPassword = SafetyPassword(password);
                DbContextManager.DisposeSharedContext();
                _context?.Dispose();
                await Task.Delay(500).ConfigureAwait(false);

                // الهدف مسار قاعدة حية جديدة: يُكتب صريحًا دائمًا،
                // التشفير للنسخ لا للقاعدة الحية أبدًا.
                string? customSafetyPath = await Task.Run(() =>
                    BackupFileStore.RestoreSqliteBackup(
                        plainPath, targetPath, _backupPath, safetyPassword));

                // AllowCustomDatabasePath شرط لاحترام المسار في DataMigration؛
                // كان يُكتب المسار وحده فيُتجاهل عند أول تشغيل تالٍ.
                // والحفظ متحقَّق منه: فشله كان يعلن نجاحًا والمسار
                // الحي الفعلي باقيًا على القديم عند التشغيل التالي.
                string? previousPath = SettingsManager.CurrentSettings.DatabasePath;
                bool previousAllowCustom =
                    SettingsManager.CurrentSettings.AllowCustomDatabasePath;
                SettingsManager.CurrentSettings.DatabasePath = targetPath;
                SettingsManager.CurrentSettings.AllowCustomDatabasePath =
                    DataMigration.IsCustomDatabasePath(
                        true, targetPath, DataMigration.DefaultDatabasePath);
                if (!SettingsManager.TrySaveSettings(out string? saveError))
                {
                    SettingsManager.CurrentSettings.DatabasePath = previousPath;
                    SettingsManager.CurrentSettings.AllowCustomDatabasePath =
                        previousAllowCustom;
                    throw new IOException(
                        "استُعيدت القاعدة إلى المسار المخصص لكن تعذر اعتماد المسار " +
                        "في الإعدادات، فلم يتغير المسار الحي: " + saveError);
                }
                DeviceAudit.TryRecord(DeviceAuditCategory.Restore,
                    "DatabaseRestoredToCustomPath",
                    $"استُعيدت قاعدة من «{Path.GetFileName(dbFilePath)}» " +
                    "إلى مسار مخصص واعتُمد مسارًا حيًا",
                    reference: customSafetyPath == null
                        ? targetPath
                        : $"{targetPath} | نسخة أمان: {customSafetyPath}");
                DeviceAudit.StartNewSegmentAfterRestore(
                    "بدأ مقطع سجل تدقيق جديد بعد استعادة لمسار مخصص");
                return true;
            }
            finally
            {
                DeleteTempQuietly(plainPath, isTemp);
            }
        }

        /// <summary>كل النسخ المرئية (.db و.zip الشاملة)، الأحدث أولًا.</summary>
        public List<string> GetBackupFiles() => BackupFileStore.ListBackupFiles(_backupPath);

        /// <summary>
        /// كل النسخ مميزة النوع للعرض: قاعدة فقط / شامل
        /// بالمرفقات، الأحدث إنشاءً أولًا (طابع الاسم ثم
        /// وقت الملف) فيأخذ زر تجربة الاستعادة الأحدث فعلًا.
        /// </summary>
        public List<BackupFileStore.BackupListEntry> GetBackupEntries() =>
            BackupFileStore.ListBackupEntries(_backupPath);

        // ============================================================
        // النسخ الشامل بالمرفقات
        //
        // أماكن المرفقات الفعلية في الكود (مُكتشفة لا مفترضة):
        // - صور/ملفات الموقع: %AppData%\SimpleAccountingApp\Attachments
        //   (SiteAttachmentService) — مسارات مطلقة في SiteAttachments.
        // - صور الموظفين وملفاتهم: %AppData%\SimpleAccountingApp\
        //   EmployeePhotos وEmployeeFiles (EmployeesPage).
        // - ملفات العملاء: إعداد ClientFilesSavePath (ClientsPage).
        // - العقود: إعداد ContractsPath.
        // - شعار الشركة: %AppData%\SimpleAccountingAppNew\Logos
        //   (SettingsPage ينسخه هناك وLogoPath يشير إليه).
        // - بيانات المساعد: %LocalAppData%\TripleA_UserData\AI
        //   (محادثات؛ مرفقات المساعد نفسها مسارات خارجية عابرة لا
        //   ينسخها البرنامج فلا تدخل).
        // - مرفقات فواتير الشراء BLOB داخل القاعدة (AttachmentData)
        //   فتغطيها لقطة القاعدة نفسها.
        // - مرفقات سير العمل وصورة غلاف المشروع: مسارات خارجية خام
        //   (WorkflowAttachments.FilePath وSiteProjects.CoverImagePath)
        //   تُجمع ملفاتها عند النسخ تحت جذرين يملكهما البرنامج
        //   (WorkflowAttachments وProjectCovers في TripleA_UserData)
        //   وتُعاد كتابة قيم العمودين عند الاستعادة — انظر
        //   BackupFileStore.ReferencedPathColumns.
        // - دفتر الأسعار: ملف واحد %LocalAppData%\TripleA_UserData\
        //   price-book.json (PriceBookService) — جذر ملف منفرد، لا
        //   يُضم مجلد TripleA_UserData كله (فيه القاعدة والمزامنة).
        // - مسارات الرسومات الخارجية الخام تبقى خارج النسخ الشامل.
        //
        // المزامنة: Google Drive يزامن database.db وحده، وCloudSync
        // ينسخ *.db فقط؛ الأرشيف الشامل .zip خارج المزامنتين أصلًا
        // ولا يدخلهما.
        // ============================================================

        /// <summary>جذور المرفقات الفعلية، مدمجة المتداخل منها في الأب.</summary>
        public IReadOnlyList<BackupFileStore.AttachmentRoot> ResolveAttachmentRoots()
        {
            if (_attachmentRootsOverride != null)
                return _attachmentRootsOverride;

            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var settings = SettingsManager.CurrentSettings;

            var candidates = new List<BackupFileStore.AttachmentRoot>
            {
                new("SiteAttachments", Path.Combine(roaming, "SimpleAccountingApp", "Attachments")),
                new("EmployeePhotos", Path.Combine(roaming, "SimpleAccountingApp", "EmployeePhotos")),
                new("EmployeeFiles", Path.Combine(roaming, "SimpleAccountingApp", "EmployeeFiles")),
                new("ClientFiles", !string.IsNullOrWhiteSpace(settings?.ClientFilesSavePath)
                    ? settings!.ClientFilesSavePath
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                        "SimpleAccountingAppClientFiles")),
                new("Contracts", !string.IsNullOrWhiteSpace(settings?.ContractsPath)
                    ? settings!.ContractsPath
                    : Path.Combine(local, "TripleA_UserData", "Contracts")),
                new("Logos", Path.Combine(roaming, "SimpleAccountingAppNew", "Logos")),
                new("AI", Path.Combine(local, "TripleA_UserData", "AI")),
                // جذرا استعادة الملفات المرجعية الخارجية (سير عمل/أغلفة)
                new("WorkflowAttachments", Path.Combine(local, "TripleA_UserData", "WorkflowAttachments")),
                new("ProjectCovers", Path.Combine(local, "TripleA_UserData", "ProjectCovers")),
                // دفتر الأسعار ملف منفرد لا مجلد
                new("PriceBook", Path.Combine(local, "TripleA_UserData", "price-book.json"))
                    { IsFile = true },
                // ملف الإعدادات نفسه حتى لا يفقد النقل لجهاز آخر
                // إعدادات المكتب ووجهة النسخة الشاملة (v02.15.03)
                new("AppSettings", Path.Combine(roaming, "SimpleAccountingAppNew", "appsettings.json"))
                    { IsFile = true },
                // قوالب التقارير المخصصة ملف منفرد (v02.15.06)
                new("CustomReportTemplates", Path.Combine(local, "TripleA_UserData", "custom-report-templates.json"))
                    { IsFile = true }
            };

            // إزالة التكرار والتداخل: الجذر الواقع داخل جذر آخر يغطيه الأب
            var roots = new List<BackupFileStore.AttachmentRoot>();
            foreach (BackupFileStore.AttachmentRoot candidate in
                     candidates.OrderBy(c => Path.GetFullPath(c.Path).Length))
            {
                string full = Path.GetFullPath(candidate.Path);
                bool covered = roots.Any(r =>
                {
                    string existing = Path.GetFullPath(r.Path)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    return string.Equals(full, existing, StringComparison.OrdinalIgnoreCase) ||
                           full.StartsWith(existing + Path.DirectorySeparatorChar,
                               StringComparison.OrdinalIgnoreCase);
                });
                if (!covered)
                    roots.Add(candidate);
            }
            return roots;
        }

        /// <summary>
        /// إنشاء نسخة شاملة بالمرفقات (.zip) إلى مسار يختاره المستخدم.
        /// مجلد النسخ نفسه مستثنى إن وقع داخل جذر مرفقات حتى لا تنسخ
        /// النسخُ نفسَها.
        /// </summary>
        public Task<BackupFileStore.FullBackupInfo> CreateFullBackupAsync(string destinationZipPath) =>
            WithBackupGateAsync(() => CreateFullBackupCoreAsync(destinationZipPath));

        private async Task<BackupFileStore.FullBackupInfo> CreateFullBackupCoreAsync(string destinationZipPath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                throw new PermissionDeniedException(AppPermission.Backup,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Backup));
            (string actual, string? password) = ResolveNewDestination(destinationZipPath);
            string liveDb = LiveDbPath;
            IReadOnlyList<BackupFileStore.AttachmentRoot> roots = ResolveAttachmentRoots();
            string backupDir = _backupPath;
            BackupFileStore.FullBackupInfo info = await Task.Run(() =>
                CreateFullMaybeEncrypted(
                    liveDb, roots, actual, new[] { backupDir }, password));
            // ناقصة (رابط رمزي/مرجع مفقود تُخطي) لا تُسجَّل آخر
            // نسخة شاملة: تنبيه القدم والجدولة يبقيان صادقين،
            // والأرشيف نفسه يبقى للمستخدم مع قائمة المتخطى
            if (info.IsComplete)
                RecordLastFullBackup(info);
            DeviceAudit.TryRecord(DeviceAuditCategory.Backup,
                info.IsComplete ? "FullBackupCreated" : "FullBackupIncomplete",
                info.IsComplete
                    ? $"أُنشئت نسخة شاملة «{Path.GetFileName(info.ArchivePath)}» " +
                      $"بـ{info.AttachmentFileCount} ملف مرفقات"
                    : $"أُنشئت نسخة شاملة ناقصة «{Path.GetFileName(info.ArchivePath)}» " +
                      $"({info.IncompleteSkipped.Count} عنصر متخطى)",
                outcome: info.IsComplete ? "Success" : "Failure",
                reference: info.ArchivePath);
            return info;
        }

        /// <summary>
        /// تسجيل آخر نسخة شاملة ناجحة في الإعدادات (أساس تنبيه
        /// القدم والجدولة). فشل الحفظ فشل صريح يرمي بمسار
        /// الأرشيف القائم: SaveSettings القديمة كانت تبتلعه في
        /// MessageBox وتعود void فيبدو التاريخ مسجلًا وهو ليس
        /// على القرص، ويكذب تنبيه القدم والجدولة بعدها. الذاكرة
        /// ترجع للتاريخ السابق حتى لا تبدو الجدولة متقدمة بقية
        /// الجلسة رغم أن الحفظ لم يثبت.
        /// </summary>
        private static void RecordLastFullBackup(
            BackupFileStore.FullBackupInfo info)
        {
            var settings = SettingsManager.CurrentSettings;
            if (settings == null)
                return;
            DateTime? previousLastFullBackupUtc = settings.LastFullBackupUtc;
            settings.LastFullBackupUtc = info.CreatedUtc;
            if (!SettingsManager.TrySaveSettings(out string? error))
            {
                settings.LastFullBackupUtc = previousLastFullBackupUtc;
                throw new InvalidOperationException(
                    "أُنشئت النسخة الشاملة في:\n" + info.ArchivePath +
                    "\nلكن تعذر حفظ تاريخها في الإعدادات: " + error +
                    "\nالأرشيف موجود وسليم، لكن تنبيه قدم النسخة " +
                    "والجدولة سيبقيان على التاريخ السابق حتى ينجح الحفظ.");
            }
        }

        // ============================================================
        // النسخة الشاملة المجدولة لوجهة محلية
        // ============================================================

        public enum ScheduledFullBackupOutcome
        {
            Created,
            NotDue,
            Disabled,
            NoDestination,
            Denied,
            Failed
        }

        public sealed record ScheduledFullBackupResult(
            ScheduledFullBackupOutcome Outcome,
            FullBackupScheduleDecision Decision,
            string? ArchivePath,
            string? Message);

        /// <summary>حالة الجدولة/القدم الحالية للعرض في الإعدادات ونافذة النسخ.</summary>
        public FullBackupScheduleDecision GetFullBackupScheduleDecision(
            DateTime? nowUtc = null)
        {
            var settings = SettingsManager.CurrentSettings;
            return BackupSchedulerService.Evaluate(
                settings?.FullBackupScheduleEnabled ?? true,
                settings?.FullBackupDestinationPath,
                settings?.FullBackupIntervalDays ?? 7,
                settings?.LastFullBackupUtc,
                nowUtc ?? DateTime.UtcNow);
        }

        /// <summary>
        /// التحقق من وجهة النسخ الشامل المجدول قبل اعتمادها: مجلد
        /// محلي لا يقع داخل جذر مرفقات (وإلا رفضت الاستعادة
        /// الأرشيف من داخله) ولا يطابق ملفًا قائمًا.
        /// </summary>
        public void ValidateFullBackupDestination(string destinationPath)
        {
            if (string.IsNullOrWhiteSpace(destinationPath))
                throw new ArgumentException(
                    "اختر مجلد وجهة للنسخة الشاملة المجدولة أولًا.", nameof(destinationPath));
            string full = Path.GetFullPath(destinationPath.Trim());
            if (File.Exists(full))
                throw new ArgumentException(
                    "وجهة النسخة الشاملة يجب أن تكون مجلدًا لا ملفًا: " + full,
                    nameof(destinationPath));
            foreach (BackupFileStore.AttachmentRoot root in ResolveAttachmentRoots())
            {
                if (root.IsFile)
                    continue;
                string rootFull = Path.GetFullPath(root.Path)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase) ||
                    full.StartsWith(rootFull + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException(
                        $"وجهة النسخة الشاملة داخل مجلد مرفقات ({rootFull})؛ " +
                        "اختر مجلدًا خارج مجلدات بيانات البرنامج حتى لا تنسخ النسخة نفسها " +
                        "وحتى تقبل الاستعادة الأرشيف من مكانه.",
                        nameof(destinationPath));
            }
        }

        /// <summary>
        /// إنشاء النسخة الشاملة المجدولة إن استحقت، إلى الوجهة
        /// المحلية المختارة في الإعدادات، مع تدوير المجدولة وحدها
        /// (FullAutoBackup_*.zip) لآخر عدد مضبوط. لا رفع سحابي.
        /// مستخدم مسجل بلا صلاحية نسخ لا ينشئ شيئًا (Denied)؛
        /// غياب الجلسة عند بدء التشغيل يمر كالنسخ اليومي.
        /// </summary>
        public Task<ScheduledFullBackupResult> EnsureScheduledFullBackupAsync(
            DateTime? nowUtc = null)
        {
            var settings = SettingsManager.CurrentSettings ?? new AppSettings();
            // SaveSettingsOrThrow لا SaveSettings: الثانية تبتلع
            // الفشل في MessageBox وتعود void فلا يصل catch أدناه
            // أبدًا ويُعلن نجاح مجدول وتاريخه لم يثبت على القرص
            return EnsureScheduledFullBackupAsync(
                settings, SettingsManager.SaveSettingsOrThrow,
                nowUtc ?? DateTime.UtcNow);
        }

        /// <summary>نسخة قابلة للاختبار بإعدادات اصطناعية وحفظ اصطناعي.</summary>
        public Task<ScheduledFullBackupResult> EnsureScheduledFullBackupAsync(
            AppSettings settings, Action? saveSettings, DateTime nowUtc) =>
            WithBackupGateAsync(() =>
                EnsureScheduledFullBackupCoreAsync(settings, saveSettings, nowUtc));

        private async Task<ScheduledFullBackupResult> EnsureScheduledFullBackupCoreAsync(
            AppSettings settings, Action? saveSettings, DateTime nowUtc)
        {
            FullBackupScheduleDecision decision = BackupSchedulerService.Evaluate(
                settings.FullBackupScheduleEnabled,
                settings.FullBackupDestinationPath,
                settings.FullBackupIntervalDays,
                settings.LastFullBackupUtc,
                nowUtc);

            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return new ScheduledFullBackupResult(
                    ScheduledFullBackupOutcome.Denied, decision, null,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Backup));

            switch (decision.State)
            {
                case FullBackupScheduleState.Disabled:
                    return new ScheduledFullBackupResult(
                        ScheduledFullBackupOutcome.Disabled, decision, null, null);
                case FullBackupScheduleState.NoDestination:
                    return new ScheduledFullBackupResult(
                        ScheduledFullBackupOutcome.NoDestination, decision, null,
                        decision.WarningMessage);
                case FullBackupScheduleState.NotDue:
                    return new ScheduledFullBackupResult(
                        ScheduledFullBackupOutcome.NotDue, decision, null, null);
            }

            string destinationDir = Path.GetFullPath(
                settings.FullBackupDestinationPath.Trim());
            try
            {
                ValidateFullBackupDestination(destinationDir);
                Directory.CreateDirectory(destinationDir);
                string archivePath = Path.Combine(destinationDir,
                    BackupFileStore.FullAutoPrefix +
                    nowUtc.ToLocalTime().ToString("yyyyMMdd_HHmmss") + ".zip");
                // كلمة سر مفقودة مع تشفير مفعَّل = Failed برسالتها
                // (تظهر في تنبيه الجدولة)، لا أرشيف صريح بديل.
                (string actual, string? password) = ResolveNewDestination(archivePath);

                string liveDb = LiveDbPath;
                IReadOnlyList<BackupFileStore.AttachmentRoot> roots =
                    ResolveAttachmentRoots();
                string backupDir = _backupPath;
                BackupFileStore.FullBackupInfo info = await Task.Run(() =>
                    CreateFullMaybeEncrypted(
                        liveDb, roots, actual,
                        new[] { backupDir, destinationDir }, password));

                // أرشيف ناقص ليس نجاحًا مجدولًا: لا يُسجَّل آخر
                // نسخة شاملة (فلا يتأجل الاستحقاق أسبوعًا على
                // نسخة ناقصة)، ولا يدور فوق نسخ أقدم كاملة.
                // الأرشيف يبقى في الوجهة للمراجعة، والفحص التالي
                // يعيد المحاولة ويُظهر التحذير من جديد.
                if (!info.IsComplete)
                {
                    return new ScheduledFullBackupResult(
                        ScheduledFullBackupOutcome.Failed, decision,
                        info.ArchivePath,
                        $"أُنشئ أرشيف شامل لكنه ناقص: تُخطي {info.IncompleteSkipped.Count} عنصر " +
                        "(رابط رمزي أو ملف مرجعي مفقود/غير صالح)، فلم يُعتمد نسخة شاملة ناجحة " +
                        "ولم يُحدَّث تاريخ آخر نسخة. أول المتخطى: " +
                        string.Join("؛ ", info.IncompleteSkipped.Take(3)));
                }

                DateTime? previousLastFullBackupUtc = settings.LastFullBackupUtc;
                settings.LastFullBackupUtc = info.CreatedUtc;
                try { saveSettings?.Invoke(); }
                catch (Exception ex)
                {
                    // الذاكرة ترجع أيضًا، وإلا بدت الجدولة غير
                    // مستحقة بقية الجلسة رغم أن الحفظ لم يثبت
                    settings.LastFullBackupUtc = previousLastFullBackupUtc;
                    // الأرشيف كامل وموجود، لكن تسجيله لم يثبت:
                    // إعلان نجاح كان سيعيد الإنشاء كل فحص بصمت
                    // أو يخفي أن الجدولة لا تتقدم. فشل صريح
                    // بمسار الأرشيف، والاستحقاق يبقى قائمًا.
                    return new ScheduledFullBackupResult(
                        ScheduledFullBackupOutcome.Failed, decision,
                        info.ArchivePath,
                        "أُنشئت النسخة الشاملة المجدولة لكن تعذر حفظ تاريخها في الإعدادات: " +
                        ex.Message);
                }

                int keep = Math.Clamp(settings.FullBackupKeepCount, 1, 100);
                BackupFileStore.CleanupPattern(
                    destinationDir, BackupFileStore.FullAutoPrefix, keep, ".zip");

                DeviceAudit.TryRecord(DeviceAuditCategory.Backup,
                    "ScheduledFullBackupCreated",
                    $"أُنشئت نسخة شاملة مجدولة «{Path.GetFileName(info.ArchivePath)}»",
                    reference: info.ArchivePath);
                return new ScheduledFullBackupResult(
                    ScheduledFullBackupOutcome.Created, decision,
                    info.ArchivePath, null);
            }
            catch (Exception ex)
            {
                return new ScheduledFullBackupResult(
                    ScheduledFullBackupOutcome.Failed, decision, null, ex.Message);
            }
        }

        /// <summary>
        /// استعادة نسخة شاملة فوق القاعدة الحية وجذور المرفقات الحالية،
        /// بنفس إغلاق السياق قبل الاستبدال كاستعادة القاعدة فقط، وتحت
        /// بوابتي النسخ والمزامنة كسائر الاستعادات.
        /// </summary>
        public Task<BackupFileStore.FullRestoreInfo> RestoreFullBackupAsync(
            string archivePath, string? password = null) =>
            WithRestoreGatesAsync(() => RestoreFullBackupCoreAsync(archivePath, password));

        private async Task<BackupFileStore.FullRestoreInfo> RestoreFullBackupCoreAsync(
            string archivePath, string? password = null)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Restore))
                throw new PermissionDeniedException(AppPermission.Restore,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Restore));

            (string plainPath, bool isTemp, _) =
                DecryptToTempIfEncrypted(archivePath, password);
            try
            {
                if (!BackupFileStore.IsFullBackupArchive(plainPath, out string error))
                    throw new InvalidDataException(
                        "الملف ليس نسخة شاملة من TRIPLE.A، ولم يتم استبدال أي شيء: " + error);

                string? safetyPassword = SafetyPassword(password);
                string liveDb = LiveDbPath;
                IReadOnlyList<BackupFileStore.AttachmentRoot> roots = ResolveAttachmentRoots();
                string backupDir = _backupPath;

                DbContextManager.DisposeSharedContext();
                _context?.Dispose();
                await Task.Delay(500).ConfigureAwait(false);

                BackupFileStore.FullRestoreInfo info = await Task.Run(() =>
                    BackupFileStore.RestoreFullBackup(
                        plainPath, liveDb, roots, backupDir, new[] { backupDir },
                        safetyPassword));

                // النسخة الشاملة كتبت appsettings.json المستعاد على
                // القرص؛ إعادة تحميله إلى الذاكرة واجبة قبل أي حفظ
                // لاحق، وإلا كتب أول SaveSettings (إصلاح الشعار
                // أدناه أو أي حفظ في الجلسة) إعدادات الذاكرة البائتة
                // فوق المستعادة فمحاها. تلف المستعاد يرمي صراحة
                // باسم الملف ولا يُكتب فوقه شيء.
                // فقط إن كان جذر الإعدادات المستعاد هو الملف المعتمد
                // نفسه (إنتاج) لا جذر اختبار مؤقتًا
                bool settingsRestoredToCanonical = SettingsRestoredToCanonical(
                    roots, UnifiedSettingsStore.CanonicalPath);
                if (settingsRestoredToCanonical)
                {
                    SettingsManager.ReloadSettingsFromDisk();
                    FixLogoPathAfterRestore(roots);
                }
                DeviceAudit.TryRecord(DeviceAuditCategory.Restore,
                    "FullBackupRestored",
                    $"استُعيدت نسخة شاملة «{Path.GetFileName(archivePath)}» " +
                    $"بـ{info.AttachmentFileCount} ملف مرفقات",
                    reference: info.SafetyArchivePath == null
                        ? archivePath
                        : $"{archivePath} | نسخة أمان: {info.SafetyArchivePath}");
                DeviceAudit.StartNewSegmentAfterRestore(
                    "بدأ مقطع سجل تدقيق جديد بعد استعادة شاملة");
                return info;
            }
            finally
            {
                DeleteTempQuietly(plainPath, isTemp);
            }
        }

        /// <summary>
        /// هل استُعيد جذر الإعدادات إلى الملف المعتمد نفسه (إنتاج)
        /// لا إلى جذر مؤقت (اختبار)؟ عندها فقط تُعاد قراءة
        /// الإعدادات إلى الذاكرة حتى لا تكتب ذاكرة بائتة فوقها.
        /// </summary>
        internal static bool SettingsRestoredToCanonical(
            IReadOnlyList<BackupFileStore.AttachmentRoot> roots, string canonicalPath) =>
            roots.Any(r =>
                string.Equals(r.Name, "AppSettings", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFullPath(r.Path),
                    Path.GetFullPath(canonicalPath),
                    StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// إن كان مسار الشعار في الإعدادات ميتًا بعد النقل لجهاز آخر
        /// ووجد ملف بنفس الاسم في مجلد الشعارات المستعاد، حدّثه.
        /// </summary>
        private static void FixLogoPathAfterRestore(
            IReadOnlyList<BackupFileStore.AttachmentRoot> roots)
        {
            try
            {
                var settings = SettingsManager.CurrentSettings;
                string? logoPath = settings?.LogoPath;
                if (settings == null || string.IsNullOrWhiteSpace(logoPath) || File.Exists(logoPath))
                    return;
                BackupFileStore.AttachmentRoot? logos = roots.FirstOrDefault(
                    r => string.Equals(r.Name, "Logos", StringComparison.OrdinalIgnoreCase));
                if (logos == null)
                    return;
                string candidate = Path.Combine(logos.Path, Path.GetFileName(logoPath));
                if (File.Exists(candidate))
                {
                    settings.LogoPath = candidate;
                    SettingsManager.SaveSettings();
                }
            }
            catch
            {
                // إصلاح الشعار تحسيني؛ فشله لا يبطل استعادة ناجحة
            }
        }
        /// <summary>
        /// تجربة استعادة معزولة لنسخة مختارة (بند 6): لا تمس
        /// البيانات الحية، وتُسجَّل نتيجتها حدث جهاز وفي
        /// الإعدادات (آخر تجربة/آخر ناجحة) لتنبيه القدم.
        /// صلاحية الاستعادة نفسها: التجربة تقرأ نسخة كاملة
        /// ببيانات العملاء فليست عملية خفيفة الصلاحية.
        /// تحت بوابة النسخ حتى لا تتزامن مع نسخ/استعادة جارية.
        /// </summary>
        public Task<RestoreTrialReport> TrialRestoreAsync(
            string backupPath, string? password = null) =>
            WithBackupGateAsync(async () =>
            {
                if (PermissionService.IsDeniedForLoggedInUser(
                        AppPermission.Restore))
                    throw new PermissionDeniedException(
                        AppPermission.Restore,
                        PermissionService.DeniedMessage(
                            PermissionService.CurrentRole,
                            AppPermission.Restore));
                IReadOnlyCollection<string>? knownMigrations = null;
                try
                {
                    // بلا سياق محقون: سياق مؤقت لقراءة ترحيلات
                    // هذا الإصدار من التجميع فقط (لا يفتح قاعدة)
                    // حتى تُجرى مقارنة المخطط فعلًا؛ تعذّرها
                    // يبقى null فتفشل التجربة صراحة في فحص
                    // التوافق (إصلاح مراجعة سند 8) لا تنجح بلا حكم
                    if (_context != null)
                    {
                        knownMigrations = _context.Database
                            .GetMigrations().ToList();
                    }
                    else
                    {
                        using var migrationContext = new AppDbContext();
                        knownMigrations = migrationContext.Database
                            .GetMigrations().ToList();
                    }
                }
                catch
                {
                    knownMigrations = null;
                }
                RestoreTrialReport report = await Task.Run(() =>
                    RestoreTrialService.TrialRestore(
                        backupPath, password, knownMigrations));
                RecordRestoreTrial(report);
                DeviceAudit.TryRecord(
                    DeviceAuditCategory.RestoreTrial,
                    report.Success
                        ? "RestoreTrialSucceeded"
                        : "RestoreTrialFailed",
                    report.SummaryText,
                    outcome: report.Success ? "Success" : "Failure",
                    reference: $"{report.BackupPath} | SHA-256: {report.FileSha256}");
                return report;
            });

        private static void RecordRestoreTrial(RestoreTrialReport report)
        {
            var settings = SettingsManager.CurrentSettings;
            if (settings == null)
                return;
            var previousTrial = settings.LastRestoreTrialUtc;
            var previousSuccess = settings.LastSuccessfulRestoreTrialUtc;
            var previousName = settings.LastRestoreTrialBackupName;
            var previousFlag = settings.LastRestoreTrialSuccess;
            settings.LastRestoreTrialUtc = report.TriedAtUtc;
            if (report.Success)
                settings.LastSuccessfulRestoreTrialUtc = report.TriedAtUtc;
            settings.LastRestoreTrialBackupName = report.BackupFileName;
            settings.LastRestoreTrialSuccess = report.Success;
            if (!SettingsManager.TrySaveSettings(out string? error))
            {
                settings.LastRestoreTrialUtc = previousTrial;
                settings.LastSuccessfulRestoreTrialUtc = previousSuccess;
                settings.LastRestoreTrialBackupName = previousName;
                settings.LastRestoreTrialSuccess = previousFlag;
                // نتيجة التجربة نفسها لا تُخفى لفشل حفظ تاريخها
                DeviceAudit.TryRecord(
                    DeviceAuditCategory.RestoreTrial,
                    "RestoreTrialRecordSaveFailed",
                    "تعذر حفظ تاريخ تجربة الاستعادة في الإعدادات: "
                    + error,
                    outcome: "Failure",
                    reference: report.BackupPath);
            }
        }

        /// <summary>
        /// حالة حماية النسخ الصادقة من المواضع المعروفة للبرنامج:
        /// مجلد النسخ + وجهة الشاملة المجدولة إن وُجدت.
        /// </summary>
        public BackupProtectionStatus.Report GetProtectionStatus()
        {
            var entries = new List<BackupFileStore.BackupListEntry>();
            try { entries.AddRange(GetBackupEntries()); } catch { }
            string? fullDestination =
                SettingsManager.CurrentSettings?.FullBackupDestinationPath;
            if (!string.IsNullOrWhiteSpace(fullDestination)
                && Directory.Exists(fullDestination)
                && !string.Equals(
                    Path.GetFullPath(fullDestination),
                    Path.GetFullPath(_backupPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    entries.AddRange(
                        BackupFileStore.ListBackupEntries(fullDestination));
                }
                catch { }
            }
            return BackupProtectionStatus.Evaluate(
                LiveDbPath,
                entries.Select(e => e.FullPath),
                entries.Select(e => e.IsEncrypted));
        }

    }
}
