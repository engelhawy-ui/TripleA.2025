// النواة: المسارات وبوابة المزامنة والتشفير والمنشئ ومدخل SyncAsync.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.Security.Cryptography;
using Google.Apis.Drive.v3;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خدمة المزامنة السحابية مع Google Drive (إصدار 1.1.1 + دمج ثلاثي 1.2).
    ///
    /// التصميم:
    /// - صلاحية DriveFile فقط (الأقل امتيازاً): التطبيق لا يرى إلا الملفات التي أنشأها بنفسه.
    /// - على درايف: مجلد واحد باسم "TripleA" يحتوي ملفاً واحداً "database.db".
    /// - الرفع لا يتم أبداً من ملف القاعدة الحي مباشرة (WAL) — تُبنى لقطة متسقة أولاً
    ///   عبر SQLite Backup API (نفس أسلوب النسخ الاحتياطي اليومي في BackupService).
    /// - التنزيل لا يستبدل القاعدة الحية أبداً أثناء التشغيل — يُرحَّل إلى
    ///   pending-download.db ويُطبق عند بدء التشغيل التالي قبل فتح أي DbContext
    ///   (انظر ApplyPendingDownloadAtStartup المستدعاة من App.xaml.cs).
    /// - عند تعارض النسختين: تُحفظ النسخة السحابية في مجلد conflicts ولا تُكتب أي نسخة فوق الأخرى.
    /// - (1.2) عند تغيّر النسختين معاً ووجود نسخة أصل مشترك (ancestor.db) تُدمج النسختان
    ///   ثلاثياً على مستوى الحقل عبر ThreeWayMergeService بدل إعلان التعارض الكلي،
    ///   وتُسجَّل التعارضات الحقيقية في جدول _MergeConflicts ليحسمها المستخدم.
    /// - (1.2) حارس هوية السلالة (_SyncMeta) يرفض مزامنة أي قاعدة غريبة عن السلالة
    ///   المعروفة — درس حادثة رفع قاعدة تجريبية فوق السحابة (2026-12-02).
    /// </summary>
    public sealed partial class GoogleDriveSyncService
    {
        private const string TokenUserKey = "user";
        private const string RemoteFolderName = "TripleA";
        private const string RemoteDatabaseName = AppProfile.DatabaseFileName;

        private static string TripleAFolder =>
            AppProfile.RoamingPath("TripleA");

        private static string TokenFolder => Path.Combine(TripleAFolder, "google-token");
        private static string SyncStatePath => Path.Combine(TripleAFolder, "sync-state.json");
        private static string PendingDownloadPath => Path.Combine(TripleAFolder, "pending-download.db");
        /// <summary>نسخة الأصل المشترك للدمج الثلاثي (آخر حالة اتفقت عليها النسختان) — إصدار 1.2.</summary>
        private static string AncestorPath => Path.Combine(TripleAFolder, "ancestor.db");
        /// <summary>ملف ناتج الدمج المؤقت قبل رفعه وترحيله.</summary>
        private static string MergeOutputPath => Path.Combine(TripleAFolder, "merge-output.db");
        private static string SnapshotPath => Path.Combine(TripleAFolder, $"sync-snapshot-{Environment.ProcessId}.db");

        // بوابة ثابتة عبر كل نسخ الخدمة: تمنع تزامن مزامنتين معاً (التلقائية عند بدء
        // التشغيل واليدوية من الزر) لأنهما تستخدمان ملف اللقطة نفسه فيتقاتلان عليه
        private static readonly SemaphoreSlim SyncGate = new SemaphoreSlim(1, 1);

        /// <summary>رسالة رفض الانشغال الموحدة لعمليات لا تنتظر بوابة المزامنة.</summary>
        internal const string SyncBusyMessage =
            "توجد عملية مزامنة تعمل الآن، فلم يتم تنفيذ هذا الإجراء حتى لا يتصادم معها. " +
            "انتظر حتى تنتهي المزامنة ثم حاول مرة أخرى — لم يتم تغيير أي نسخة.";

        /// <summary>
        /// احتجاز بوابة المزامنة وقفل العملية فورًا أو رفض الانشغال:
        /// قطع الاتصال ومصالحة الاستعادة يمسّان حالة المزامنة
        /// والرمز والجيل، واستعادة نسخة احتياطية تستبدل القاعدة
        /// الحية نفسها، فتشغيل أيٍّ منها أثناء مزامنة جارية
        /// (تلقائية بدء/إغلاق أو يدوية، أو من نسخة برنامج أخرى)
        /// كان يحذف الحالة تحت قدميها أو يختم جيلًا وهي تقرأه أو
        /// يستبدل القاعدة وهي تلتقط لقطتها/ترفعها. لا انتظار
        /// صامت هنا: رفض فوري برسالة عربية يقرر بعده المستخدم.
        /// يعيد مقبض تحرير، أو null عند الانشغال.
        /// </summary>
        internal static IDisposable? TryEnterSyncGateBusyReject()
        {
            if (!SyncGate.Wait(0))
                return null;
            IDisposable? processLock;
            try
            {
                string lockPath = Path.Combine(TripleAFolder, "sync-process.lock");
                processLock = SyncProcessLock.TryAcquire(lockPath);
            }
            catch
            {
                SyncGate.Release();
                throw;
            }
            if (processLock == null)
            {
                SyncGate.Release();
                return null;
            }
            return new SyncGateHandle(processLock);
        }

        private sealed class SyncGateHandle : IDisposable
        {
            private IDisposable? _processLock;
            public SyncGateHandle(IDisposable processLock) => _processLock = processLock;
            public void Dispose()
            {
                IDisposable? processLock =
                    System.Threading.Interlocked.Exchange(ref _processLock, null);
                if (processLock == null)
                    return;
                processLock.Dispose();
                SyncGate.Release();
            }
        }
        private static string DownloadTempPath => Path.Combine(TripleAFolder, "download-temp.db");

        /// <summary>
        /// مسار القاعدة الحية من مصدر الحقيقة نفسه الذي يستخدمه AppDbContext لفتح القاعدة:
        /// يستخدم SettingsManager فقط (نظام موحد - لا احتياطي).
        /// </summary>
        private static string ResolveLiveDbPath()
        {
            // نفس محلّل المسار الذي يفتح به AppDbContext القاعدة فعليًا،
            // فيسري المسار المخصص على المزامنة كما يسري على البرنامج
            return DataMigration.GetDatabasePath();
        }

        /// <summary>بصمة MD5 لملف (نفس بصمة Drive للملفات المرفوعة) — تُستخدم عند استرداد ملف مُرحّل يتيم.</summary>
        private static string ComputeFileMd5(string filePath)
        {
            using var md5 = MD5.Create();
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] hash = md5.ComputeHash(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
        private static string ConflictsFolder => Path.Combine(TripleAFolder, "conflicts");

        // ---------------------------------------------------------------
        // تشفير ملف درايف (بند 22): الاسم على درايف يبقى database.db
        // والمحتوى حاوية مشفرة عند التفعيل. التشفير/الفك عند حدود
        // الرفع/التنزيل فقط، فكل منطق الحارس والبصمات والأجيال والدمج
        // يعمل على صريح محلي كما كان. MD5 درايف بصمة المحتوى المشفر
        // المرفوع، وتُفحص على الخام المنزَّل قبل فكه. كلمة السر من
        // المخزن المحلي (DPAPI) لأن المزامنة التلقائية بلا حاضر؛
        // غيابها/خطؤها يوقف المزامنة برسالة صريحة ولا يرفع صريحًا
        // بديلًا ولا يستبدل محليًا. القاعدة الحية والأصل والمرحّل
        // ملفات محلية صريحة — انظر docs/SECURITY-BACKUP-ENCRYPTION.md.
        // ---------------------------------------------------------------

        private static bool EncryptionDesired => BackupEncryptionPolicy.IsEnabled;

        /// <summary>
        /// فك ملف منزَّل في مكانه إن كان مشفرًا. يعيد هل كان مشفرًا.
        /// كلمة مفقودة/خاطئة ترمي BackupEncryptionException برسالة
        /// عربية؛ المستدعي لم يمس أي نسخة بعد عند هذه النقطة.
        /// </summary>
        private static bool DecryptDownloadedIfEncrypted(
            string path, string? passwordOverride = null)
            => DecryptDownloadedIfEncrypted(path, out _, passwordOverride);

        private static bool DecryptDownloadedIfEncrypted(
            string path, out bool usedPreviousPassword, string? passwordOverride = null)
        {
            usedPreviousPassword = false;
            if (!BackupFileEncryption.IsEncryptedFile(path))
                return false;
            // المُدخلة وحدها إن وُجدت، وإلا المحفوظة: الحالية ثم
            // السابقة — نسخة Drive قد تكون بكلمة ما قبل التغيير،
            // والرفع التالي يعيد تشفيرها بالحالية.
            IReadOnlyList<string> passwords = !string.IsNullOrEmpty(passwordOverride)
                ? new[] { passwordOverride }
                : BackupEncryptionPolicy.TryGetDecryptPasswords();
            if (passwords.Count == 0)
                throw new BackupEncryptionException(
                    "نسخة Google Drive مشفرة بكلمة سر، ولا توجد كلمة سر محفوظة على " +
                    "هذا الجهاز. أدخل كلمة سر التشفير نفسها في صفحة النسخ الاحتياطي ← أمان النسخ " +
                    "والمزامنة ثم زامن مرة أخرى — لم يتم تغيير أي نسخة.");
            string plainTemp = path + ".plain-" + Guid.NewGuid().ToString("N") + ".db";
            try
            {
                WrongBackupPasswordException? lastWrong = null;
                for (int i = 0; i < passwords.Count; i++)
                {
                    try
                    {
                        BackupFileEncryption.DecryptFile(path, plainTemp, passwords[i]);
                        // الثانية في القائمة هي السابقة (المُدخلة وحدها أولى دائمًا)
                        usedPreviousPassword = i > 0;
                        lastWrong = null;
                        break;
                    }
                    catch (WrongBackupPasswordException ex)
                    {
                        lastWrong = ex;
                    }
                }
                if (lastWrong != null)
                    throw lastWrong;
                File.Move(plainTemp, path, overwrite: true);
            }
            finally
            {
                TryDeleteFile(plainTemp);
            }
            return true;
        }
        /// <summary>
        /// علامة «استُعيدت نسخة ولم تُصالَح حالة المزامنة بعد». تبقى عبر إعادة
        /// التشغيل حتى يختار المستخدم المصالحة من صفحة النسخ الاحتياطي أو تنجح مزامنة
        /// نظيفة أو يُقطع الاتصال — وطوال بقائها تتوقف المزامنة التلقائية
        /// (بدءاً وإغلاقاً) حتى لا تصطدم النسخة المستعادة بحارس الرفع برسالة
        /// محيّرة قبل أن يقرر المستخدم مصيرها.
        /// </summary>
        private static string RestoreMarkerPath =>
            Path.Combine(TripleAFolder, "restore-reconciliation.json");

        private readonly DpapiDataStore _dataStore;
        private DriveService? _driveService;

        public GoogleDriveSyncService()
        {
            Directory.CreateDirectory(TripleAFolder);
            _dataStore = new DpapiDataStore(TokenFolder);
        }

        /// <summary>
        /// هل يوجد رمز OAuth محفوظ من اتصال سابق؟ (فحص محلي فقط — لا يفتح متصفحاً ولا يتصل بالشبكة)
        /// </summary>
        public bool IsConnected =>
            Directory.Exists(TokenFolder) && Directory.GetFiles(TokenFolder, "*.token").Length > 0;

        /// <summary>هل توجد نسخة سحابية مُرحّلة بانتظار التطبيق عند إعادة التشغيل؟</summary>
        public static bool HasPendingDownload => File.Exists(PendingDownloadPath);

        /// <summary>قراءة حالة المزامنة المحفوظة (بدون أي اتصال بالشبكة).</summary>
        public static CloudSyncState? GetSavedState() => LoadState();

        /// <summary>هل توجد استعادة بانتظار مصالحة حالة المزامنة؟ (فحص ملف محلي فقط)</summary>
        public static bool HasRestoreReconciliationPending => File.Exists(RestoreMarkerPath);


        // ---------------------------------------------------------------
        // المزامنة
        // ---------------------------------------------------------------

        /// <summary>
        /// مزامنة كاملة باتجاه واحد حسب التغيّر:
        /// المحلي فقط تغيّر → رفع | السحابي فقط تغيّر → تنزيل مُرحّل | الاثنان → تعارض | لا شيء → محدّث.
        /// لا يفتح متصفحاً أبداً: إذا لم يوجد رمز محفوظ يعيد NotConnected.
        /// </summary>
        public async Task<CloudSyncResult> SyncAsync(IProgress<string>? progress, CancellationToken cancellationToken)
        {
            AppProfile.ThrowIfTrial("مزامنة Google Drive");
            AppProfile.ThrowIfProduction("مزامنة Google Drive");
            try
            {
                await SyncGate.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = "تم إلغاء المزامنة." };
            }

            IDisposable? processLock = null;
            try
            {
                // قفل عبر العمليات فوق SyncGate: البوابة تمنع تزامن مزامنتين داخل هذه
                // العملية، والقفل يمنع نسخة ثانية من البرنامج (أو عملية أخرى) من
                // المزامنة في اللحظة نفسها — أحد مسارات حادثة 2026-12-13 المحتملة،
                // إذ قد تقرأ عمليتان الحالة نفسها ثم ترفع القديمة فوق الجديدة.
                // المسار مشتق من مجلد TripleA نفسه الذي يحمل sync-state والأصل،
                // لأن الحالة المشتركة هي ما يجب حمايته. المهلة 30 ثانية: تكفي
                // لمزامنة عادية جارية، وبعدها رسالة عربية واضحة بدل انتظار صامت.
                // الاحتجاز في Task.Run حتى لا يتجمد خيط الواجهة أثناء الانتظار.
                progress?.Report("جارٍ التحقق من عدم وجود مزامنة أخرى تعمل…");
                string lockPath = Path.Combine(TripleAFolder, "sync-process.lock");
                processLock = await Task.Run(
                    () => SyncProcessLock.TryAcquire(lockPath, TimeSpan.FromSeconds(30)));
                if (processLock == null)
                {
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "توجد عملية مزامنة أخرى تعمل الآن (ربما نسخة أخرى من البرنامج). " +
                                  "انتظر حتى تنتهي ثم حاول مرة أخرى — لم يتم تغيير أي نسخة."
                    };
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = "تم إلغاء المزامنة." };
                }

                CloudSyncResult result = await SyncCoreAsync(progress, cancellationToken);

                // مزامنة نظيفة بعد استعادة (رفع/محدّثة/دمج/تنزيل مرحّل بقرار
                // المستخدم الصريح) تعني أن حالة المزامنة تصالحت فعلاً مع
                // النسخة الحالية، فلا تبقى علامة المصالحة معلّقة. التعارض
                // ومنع الرفع والخطأ يُبقونها ظاهرة في الشارة والإعدادات.
                if (result.Status is CloudSyncStatus.Uploaded or CloudSyncStatus.UpToDate
                    or CloudSyncStatus.Merged or CloudSyncStatus.Downloaded)
                {
                    ClearRestoreMarker();
                }

                // حدث جهاز (بند 6): نتيجة المزامنة وحالتها،
                // وعدد تعارضات الدمج إن وُجدت — بلا بيانات عملاء
                DeviceAudit.TryRecord(DeviceAuditCategory.Sync,
                    "Sync" + result.Status,
                    result.Status == CloudSyncStatus.Merged
                        && result.MergeConflictCount > 0
                        ? $"اكتملت المزامنة بالدمج مع {result.MergeConflictCount} تعارض بانتظار الحسم"
                        : $"انتهت المزامنة بحالة {result.Status}",
                    outcome: result.Status is CloudSyncStatus.Error
                        or CloudSyncStatus.Conflict
                        or CloudSyncStatus.BlockedRemoteNewer
                        or CloudSyncStatus.UnrecognizedLocalDatabase
                        ? "Failure"
                        : "Success",
                    reference: result.MergeConflictCount > 0
                        ? $"تعارضات دمج: {result.MergeConflictCount}"
                        : null);

                return result;
            }
            finally
            {
                processLock?.Dispose();
                SyncGate.Release();
            }
        }
    }
}
