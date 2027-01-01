using System.IO;
using Microsoft.Extensions.Logging;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// نسخ ملفات النسخ الاحتياطي من/إلى مجلد محلي وسيط
    /// (Documents\AccountingAppCloudSync) قد يزامنه برنامج خارجي.
    /// هذه ليست مزامنة سحابية بذاتها: مزامنة قاعدة البيانات
    /// الحقيقية هي GoogleDriveSyncService من صفحة النسخ الاحتياطي.
    ///
    /// قواعد الصدق هنا:
    /// - نجاح = كل ملف نسخ قائم نُسخ وتحقق حجمه، أو كان محدّثًا
    ///   أصلًا في الوجهة. أي ملف فارغ/فاشل يجعل النتيجة فشلًا
    ///   مع LastError عربي بعدد المنسوخ والفاشل — لا true بعد
    ///   ابتلاع أخطاء الملفات واحدًا واحدًا كما كان.
    /// - النسخ ذري (مؤقت بجانب الوجهة ثم نقل): انقطاع في المنتصف
    ///   لا يترك نسخة مقطوعة باسم نسخة صالحة.
    /// - لا كتابة فوق وجهة أحدث من المصدر: «من السحابة» لا يمحو
    ///   نسخة محلية أحدث بنسخة أقدم تحمل الاسم نفسه.
    /// - إعداد Google Drive/Dropbox باختراع مجلد تحت Documents
    ///   معطَّل صراحةً: لا شيء يضمن أن عميل المزامنة يراقب ذلك
    ///   المجلد، فإعلان «تم الإعداد» كان نجاحًا كاذبًا.
    /// القسم مخفي في نافذة النسخ منذ 1.1.1؛ الخدمة باقية للتوافق.
    /// </summary>
    public class CloudSyncService
    {
        private readonly ILogger<CloudSyncService>? _logger;
        private readonly string _localBackupPath;
        private readonly string _cloudSyncPath;

        public CloudSyncService(ILogger<CloudSyncService>? logger = null)
            : this(
                SettingsManager.CurrentSettings?.BackupPath
                    ?? AppProfile.LocalPath("Backup"),
                AppProfile.DocumentsPath("AccountingAppCloudSync"),
                logger)
        {
        }

        /// <summary>منشئ قابل للاختبار بمسارات اصطناعية.</summary>
        internal CloudSyncService(string localBackupPath, string cloudSyncPath,
            ILogger<CloudSyncService>? logger = null)
        {
            _logger = logger;
            _localBackupPath = localBackupPath;
            _cloudSyncPath = cloudSyncPath;
        }

        /// <summary>آخر سبب فشل بصيغة عربية للعرض، أو null عند النجاح.</summary>
        public string? LastError { get; private set; }

        /// <summary>مجلد النسخ الوسيط المحلي (ليس سحابة بذاته).</summary>
        public string CloudSyncPath => _cloudSyncPath;

        /// <summary>
        /// ملفات النسخ القابلة للنسخ للمجلد الوسيط: الصريحة
        /// والمشفرة (.db.enc/.zip.enc) معًا — استبعاد المشفرة كان
        /// سيترك أحدث النسخ خارج المجلد بصمت بعد تفعيل التشفير.
        /// المحتوى يُنسخ كما هو؛ الفك عند الاستعادة فقط.
        /// </summary>
        /// <summary>
        /// هل الاسم نسخة مكتملة قابلة للنسخ للوسيط؟ الشاملة
        /// الصريحة .zip كانت مستبعدة وحدها فلا تصل الوسيط أبدًا
        /// رغم أن المشفرة .zip.enc تصل. والملفات الوسيطة
        /// المؤقتة أثناء الإنشاء/الاستعادة (.tmp-/.plain-/
        /// .restore-) تنتهي بـ.db أحيانًا فكانت تُنسخ ناقصة
        /// باسم يبدو نسخة؛ تُستبعد صراحة.
        /// </summary>
        internal static bool IsCopyableBackupFileName(string fileName)
        {
            string name = Path.GetFileName(fileName);
            if (name.Contains(".tmp-", StringComparison.OrdinalIgnoreCase)
                || name.Contains(".plain-", StringComparison.OrdinalIgnoreCase)
                || name.Contains(".restore-", StringComparison.OrdinalIgnoreCase)
                || name.Contains(".pre-restore-", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-wal", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-shm", StringComparison.OrdinalIgnoreCase))
                return false;
            return name.EndsWith(".db", StringComparison.OrdinalIgnoreCase)
                   || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                   || name.EndsWith(".db.enc", StringComparison.OrdinalIgnoreCase)
                   || name.EndsWith(".zip.enc", StringComparison.OrdinalIgnoreCase);
        }

        private static string[] BackupFilesIn(string directory) =>
            Directory.Exists(directory)
                ? Directory.GetFiles(directory)
                    .Where(IsCopyableBackupFileName)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToArray()
                : Array.Empty<string>();

        public Task<bool> SyncToCloudAsync() =>
            Task.Run(() => CopyBackupFiles(_localBackupPath, _cloudSyncPath,
                "مجلد النسخ الاحتياطي المحلي", "المجلد الوسيط",
                "SyncToCloudAsync"));

        public Task<bool> SyncFromCloudAsync() =>
            Task.Run(() => CopyBackupFiles(_cloudSyncPath, _localBackupPath,
                "المجلد الوسيط", "مجلد النسخ الاحتياطي المحلي",
                "SyncFromCloudAsync"));

        private bool CopyBackupFiles(string sourceDir, string destinationDir,
            string sourceLabel, string destinationLabel,
            string operationName)
        {
            AppProfile.ThrowIfTrial(operationName);
            AppProfile.ThrowIfProduction(operationName);
            LastError = null;
            try
            {
                if (!Directory.Exists(sourceDir))
                {
                    LastError = $"{sourceLabel} غير موجود: {sourceDir}";
                    _logger?.LogWarning(LastError);
                    return false;
                }

                string[] files = BackupFilesIn(sourceDir);
                if (files.Length == 0)
                {
                    LastError = $"لا توجد ملفات نسخ احتياطي في {sourceLabel}: {sourceDir}";
                    _logger?.LogWarning(LastError);
                    return false;
                }

                Directory.CreateDirectory(destinationDir);
                var failures = new List<string>();
                int copied = 0, alreadyCurrent = 0;

                foreach (string sourceFile in files)
                {
                    string fileName = Path.GetFileName(sourceFile);
                    string destinationFile = Path.Combine(destinationDir, fileName);
                    try
                    {
                        var sourceInfo = new FileInfo(sourceFile);
                        if (!sourceInfo.Exists || sourceInfo.Length == 0)
                        {
                            failures.Add($"{fileName} (فارغ أو اختفى)");
                            continue;
                        }

                        // مراجعة سند الثانية (5): .db يرافقه
                        // WAL غير فارغ ليست نسخة مكتملة؛ نسخ
                        // الملف وحده يفقد معاملات الـWAL بصمت.
                        // تُرفض صراحة ولا تُعدّل (لا فتح يفرّغ
                        // WAL في نسخة المستخدم من هنا)
                        if (fileName.EndsWith(".db",
                                StringComparison.OrdinalIgnoreCase)
                            && File.Exists(sourceFile + "-wal")
                            && new FileInfo(sourceFile + "-wal").Length > 0)
                        {
                            failures.Add(
                                $"{fileName} (يرافقه WAL غير مفرّغ؛ " +
                                "ليست نسخة مكتملة ولم تُنسخ)");
                            continue;
                        }

                        // وجهة بنفس الحجم وأحدث/مساوية زمنيًا: محدّثة،
                        // ولا تُكتب فوقها نسخة أقدم بالاسم نفسه أبدًا
                        var destInfo = new FileInfo(destinationFile);
                        if (destInfo.Exists
                            && destInfo.Length == sourceInfo.Length
                            && destInfo.LastWriteTimeUtc >= sourceInfo.LastWriteTimeUtc)
                        {
                            alreadyCurrent++;
                            continue;
                        }
                        if (destInfo.Exists
                            && destInfo.LastWriteTimeUtc > sourceInfo.LastWriteTimeUtc)
                        {
                            failures.Add(
                                $"{fileName} (الوجهة أحدث من المصدر، لم تُستبدل)");
                            continue;
                        }

                        SyncAtomicFile.Copy(sourceFile, destinationFile);
                        // الحفاظ على زمن المصدر حتى لا تبدو النسخة
                        // المنسوخة أحدث من أصلها في مقارنة قادمة
                        File.SetLastWriteTimeUtc(destinationFile,
                            sourceInfo.LastWriteTimeUtc);
                        if (new FileInfo(destinationFile).Length != sourceInfo.Length)
                        {
                            failures.Add($"{fileName} (حجم الوجهة لا يطابق المصدر)");
                            continue;
                        }
                        copied++;
                    }
                    catch (Exception fileEx)
                    {
                        _logger?.LogError(fileEx, "Error copying backup file {File}", sourceFile);
                        failures.Add($"{fileName} ({fileEx.Message})");
                    }
                }

                if (failures.Count > 0)
                {
                    LastError =
                        $"لم تكتمل النسخ إلى {destinationLabel}: نُسخ {copied}، " +
                        $"وكان محدّثًا {alreadyCurrent}، وفشل {failures.Count}: " +
                        string.Join("؛ ", failures.Take(5));
                    _logger?.LogWarning(LastError);
                    return false;
                }

                _logger?.LogInformation(
                    "Backup copy completed: {Copied} copied, {Current} already current",
                    copied, alreadyCurrent);
                return true;
            }
            catch (Exception ex)
            {
                LastError = $"فشل النسخ إلى {destinationLabel}: {ex.Message}";
                _logger?.LogError(ex, "Backup copy failed");
                return false;
            }
        }

        /// <summary>
        /// معطَّل صراحةً: إنشاء مجلد Documents\Google Drive ونسخ
        /// النسخ إليه ليس إعداد مزامنة Google Drive — عميل Drive
        /// الحقيقي يزامن مجلده الخاص، ولا ضمان أنه يراقب هذا
        /// المجلد. مزامنة القاعدة الحقيقية من صفحة النسخ الاحتياطي
        /// (GoogleDriveSyncService) بصلاحية DriveFile.
        /// </summary>
        public Task<bool> SetupGoogleDriveSyncAsync()
        {
            AppProfile.ThrowIfTrial("SetupGoogleDriveSyncAsync");
            AppProfile.ThrowIfProduction("SetupGoogleDriveSyncAsync");
            LastError =
                "إعداد Google Drive من هنا معطَّل: نسخ النسخ إلى مجلد محلي " +
                "لا يعني أن Google Drive يزامنه. استخدم مزامنة Google Drive " +
                "الحقيقية من صفحة النسخ الاحتياطي ← المزامنة السحابية.";
            _logger?.LogWarning(LastError);
            return Task.FromResult(false);
        }

        /// <summary>معطَّل صراحةً — كسابقه لDropbox.</summary>
        public Task<bool> SetupDropboxSyncAsync()
        {
            AppProfile.ThrowIfTrial("SetupDropboxSyncAsync");
            AppProfile.ThrowIfProduction("SetupDropboxSyncAsync");
            LastError =
                "إعداد Dropbox من هنا معطَّل: نسخ النسخ إلى مجلد محلي " +
                "لا يعني أن Dropbox يزامنه. ضع مجلد النسخ الاحتياطي نفسه " +
                "داخل مجلد Dropbox الحقيقي من صفحة النسخ الاحتياطي إن أردت ذلك.";
            _logger?.LogWarning(LastError);
            return Task.FromResult(false);
        }

        public bool IsCloudSyncAvailable() =>
            BackupFilesIn(_cloudSyncPath).Length > 0;

        public int GetCloudBackupCount() => BackupFilesIn(_cloudSyncPath).Length;
    }
}
