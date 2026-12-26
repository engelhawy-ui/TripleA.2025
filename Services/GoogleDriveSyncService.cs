using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Download;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Upload;
using Google.Apis.Util.Store;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// معلومات قاعدة البيانات السحابية للاستخدام في أول تشغيل.
    /// </summary>
    public class CloudDatabaseInfo
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Md5Checksum { get; set; }
        public DateTime? ModifiedTime { get; set; }
    }

    /// <summary>
    /// نتيجة عملية المزامنة السحابية.
    /// </summary>
    public enum CloudSyncStatus
    {
        /// <summary>تم رفع قاعدة البيانات المحلية إلى جوجل درايف.</summary>
        Uploaded,
        /// <summary>تم تنزيل نسخة أحدث من السحابة وتجهيزها — تُطبق عند إعادة تشغيل البرنامج.</summary>
        Downloaded,
        /// <summary>النسختان متطابقتان، لا شيء للقيام به.</summary>
        UpToDate,
        /// <summary>تغيّرت النسختان معاً — حُفظت النسخة السحابية كملف تعارض ولم تُمس المحلية.</summary>
        Conflict,
        /// <summary>تغيّرت النسختان معاً ودُمجتا تلقائياً (دمج ثلاثي) — النتيجة مرفوعة ومُرحّلة للتطبيق عند إعادة التشغيل.</summary>
        Merged,
        /// <summary>القاعدة المحلية ليست القاعدة التي تعرفها المزامنة — رُفض الرفع حمايةً للنسخة السحابية.</summary>
        UnrecognizedLocalDatabase,
        /// <summary>نسخة درايف أحدث من المحلية (جيلاً أو محتوى) — منع حارس الرفع الكتابة فوقها وحُفظت كتعارض/تحذير.</summary>
        BlockedRemoteNewer,
        /// <summary>لا يوجد اتصال محفوظ بحساب جوجل.</summary>
        NotConnected,
        /// <summary>حدث خطأ (تفاصيله في ملف السجل).</summary>
        Error
    }

    /// <summary>
    /// كائن نتيجة المزامنة: الحالة + رسالة عربية ودودة للمستخدم.
    /// </summary>
    public sealed class CloudSyncResult
    {
        public CloudSyncStatus Status { get; set; }
        public string Message { get; set; } = string.Empty;
        public string? ConflictFilePath { get; set; }
        /// <summary>عدد تعارضات الدمج الحقيقية (عندما تكون الحالة Merged) — سُجلت في جدول _MergeConflicts وبانتظار قرار المستخدم.</summary>
        public int MergeConflictCount { get; set; }
    }

    /// <summary>
    /// يُرمى عندما لا يوجد ملف بيانات اعتماد جوجل (client_secret.json) في أي من مكاني البحث.
    /// الرسالة عربية واضحة وتخبر المستخدم أين يضع الملف بالضبط.
    /// </summary>
    public sealed class ClientSecretMissingException : Exception
    {
        public ClientSecretMissingException(string message) : base(message) { }
    }

    /// <summary>
    /// معلومات تنزيل سحابي مُرحّل (pending-download) بانتظار التطبيق عند بدء التشغيل التالي.
    /// </summary>
    public sealed class PendingDownloadInfo
    {
        public string? RemoteFileId { get; set; }
        public string? RemoteMd5 { get; set; }
        public string? RemoteModifiedTime { get; set; }
        /// <summary>بصمة SHA-256 لملف التنزيل المُرحّل نفسه (للتحقق بعد الاستبدال).</summary>
        public string? StagedFileHash { get; set; }
        /// <summary>
        /// هوية سلالة الملف المرحّل كما قُرئت منه لحظة الترحيل. عند التطبيق يجب أن
        /// تطابق هوية الملف الفعلية وهوية السلالة المتفق عليها، وإلا حُجر الملف.
        /// null في سجلات مرحّلة قبل هذا الحقل — عندها يُعتمد على DatabaseId في
        /// الحالة، وغيابهما معاً يعني سلالة غير قابلة للتحقق فيُحجر الملف.
        /// </summary>
        public string? DatabaseId { get; set; }
        /// <summary>بصمة محتوى الملف المرحّل لحظة الترحيل (تُقارن قبل التطبيق).</summary>
        public string? ContentFingerprint { get; set; }
        /// <summary>
        /// بصمة القاعدة الحية كما كانت لحظة بناء هذا الترحيل (لقطة المزامنة).
        /// ناتج دمج يُبنى من محلي متباعد عن آخر اتفاق عمدًا، فمقارنة الحي
        /// بآخر اتفاق عند التطبيق تحجره دائمًا؛ الصح مقارنته بلقطة البناء:
        /// يطبق إن لم يتغير بعدها، ويُحجر إن تغيّر شغل جديد بعد الترحيل.
        /// null في سجلات أقدم — عندها يبقى مرجع آخر اتفاق كما كان.
        /// </summary>
        public string? ExpectedLiveFingerprint { get; set; }
        /// <summary>جيل مزامنة الملف المرحّل لحظة الترحيل (للتسجيل والتحقق).</summary>
        public long? Generation { get; set; }
        /// <summary>اعتماد صريح بقرار المستخدم من بطاقة المزامنة: عند التطبيق لا تُقرأ القاعدة الحية (قد تكون تالفة) ولا تُقارن، ونسخة أمانها نسخ خام كما هي.</summary>
        public bool ExplicitAdopt { get; set; }
        public DateTime StagedUtc { get; set; }
    }

    /// <summary>
    /// حالة المزامنة المحفوظة محلياً في %AppData%\TripleA\sync-state.json
    /// </summary>
    public sealed class CloudSyncState
    {
        public string? RemoteFileId { get; set; }
        public string? RemoteFolderId { get; set; }
        /// <summary>بصمة SHA-256 لآخر لقطة محلية تمت مزامنتها بنجاح.</summary>
        public string? LastSyncedLocalHash { get; set; }
        /// <summary>قيمة md5Checksum للملف السحابي عند آخر مزامنة ناجحة.</summary>
        public string? LastSyncedRemoteMd5 { get; set; }
        public string? LastSyncedRemoteModifiedTime { get; set; }
        public DateTime? LastSyncUtc { get; set; }
        /// <summary>"Upload" أو "Download".</summary>
        public string? LastDirection { get; set; }
        public DateTime? LastConflictUtc { get; set; }
        public string? LastConflictFilePath { get; set; }
        public PendingDownloadInfo? PendingDownload { get; set; }
        /// <summary>بصمة محتوى نسخة الأصل المشترك (ancestor.db) عند آخر تقدم لها — إصدار 1.2.</summary>
        public string? AncestorFingerprint { get; set; }
        /// <summary>
        /// هوية سلالة قاعدة البيانات (GUID محفوظ داخل القاعدة نفسها في جدول _SyncMeta).
        /// بصمات المحتوى وحدها لا تفرّق بين «نسخة معدّلة من قاعدتنا» و«قاعدة غريبة» —
        /// الهوية وحدها تفرّق. انظر حارس القاعدة غير المعروفة في SyncCoreAsync.
        /// </summary>
        public string? DatabaseId { get; set; }
        /// <summary>
        /// جيل المزامنة (SyncGeneration في _SyncMeta) لآخر نسخة متفق عليها مع درايف.
        /// مرجع احتياطي فقط عند غياب جيل ملف الأصل — الحقيقة دائماً من الملفات نفسها
        /// (المحلي/المنزّل من درايف/الأصل)، لا من هذه الحالة وحدها.
        /// </summary>
        public long? LastSyncedGeneration { get; set; }
        /// <summary>وقت آخر تحذير مزامنة محفوظ (منع رفع/تعارض) — يُعرض في بطاقة المزامنة بصفحة النسخ الاحتياطي.</summary>
        public DateTime? LastWarningUtc { get; set; }
        /// <summary>
        /// نص آخر تحذير مزامنة بالعربية. يُحفظ عند منع الرفع أو التعارض حتى لا تبتلعه
        /// المزامنة التلقائية الصامتة، ويُمسح عند أول مزامنة نظيفة ناجحة.
        /// </summary>
        public string? LastWarningMessage { get; set; }
        /// <summary>
        /// نوع آخر تحذير محفوظ: Conflict / BlockedRemoteNewer / Unrecognized /
        /// MergeConflicts / Restore / Other — لشارة حالة المزامنة في الرئيسية
        /// حتى لا تستنتج النوع من نص الرسالة أو من توقيت آخر تعارض قديم
        /// (LastConflictUtc لا يُمسح أبداً فلا يصلح وحده دليل تعارض قائم).
        /// null في حالات محفوظة قبل هذا الحقل.
        /// </summary>
        public string? LastWarningKind { get; set; }
        /// <summary>وقت آخر مصالحة «اعتبار المستعادة هي الأساس» ناجحة.</summary>
        public DateTime? LastRestoreReconciledUtc { get; set; }
        /// <summary>
        /// هل محتوى ملف درايف الحالي مشفر (بند 22)؟ null = لم يُفحص
        /// بعد (حالة قبل هذا الحقل). يُحدَّث عند كل رفع/تنزيل فعلي
        /// من المحتوى نفسه، ويمنع مسار «محدّثة» السريع من ترك نسخة
        /// صريحة على درايف بعد تفعيل التشفير (أو مشفرة بعد تعطيله).
        /// </summary>
        public bool? RemoteEncrypted { get; set; }
        /// <summary>
        /// نسخة درايف مشفرة بكلمة السر السابقة لا الحالية: تُعاد
        /// كتابتها بالحالية في أول مزامنة ممكنة حتى يكتمل تدوير
        /// كلمة السر ولا تبقى نسخة درايف بالقديمة إلى أجل غير معلوم.
        /// </summary>
        public bool RemoteEncryptedWithPreviousPassword { get; set; }
        /// <summary>
        /// تحذير مجلدات TripleA مكررة على درايف (اختيار حتمي موثق في
        /// EnsureRemoteFolderAsync). يبقى ظاهرًا في الشارة حتى يؤكد
        /// بحث لاحق زوال التكرار — مزامنة نظيفة وحدها لا تمسحه، لأن
        /// التكرار خطر قائم لا حدث عابر.
        /// </summary>
        public string? DuplicateFolderWarning { get; set; }
        /// <summary>تحذير ملفات database.db مكررة داخل مجلد المزامنة — كسابقه.</summary>
        public string? DuplicateFileWarning { get; set; }
        public DateTime? DuplicateWarningUtc { get; set; }
    }

    /// <summary>خطورة شارة حالة المزامنة في الصفحة الرئيسية.</summary>
    public enum SyncBadgeSeverity
    {
        None,
        /// <summary>معلومة تنتظر إجراءً بسيطاً (تنزيل معلّق بانتظار إعادة التشغيل).</summary>
        Info,
        /// <summary>تحذير محفوظ أو مصالحة استعادة أو تعارضات دمج بانتظار الحسم.</summary>
        Warning,
        /// <summary>تعارض مزامنة أو منع رفع فوق سحابة أحدث — يحتاج مراجعة.</summary>
        Conflict
    }

    /// <summary>
    /// شارة حالة المزامنة: نص قصير للشارة وتفصيل كامل للتلميح (Tooltip).
    /// منطق نقي في <see cref="GoogleDriveSyncService.EvaluateSyncBadge"/>
    /// حتى يُختبر دون قرص أو شبكة.
    /// </summary>
    public sealed record SyncBadgeInfo(
        bool Visible, SyncBadgeSeverity Severity, string Text, string Detail);

    /// <summary>نتيجة مصالحة «اعتبار المستعادة هي الأساس».</summary>
    public sealed record RestoreReconciliationResult(
        bool Success, string Message, long? StampedGeneration);

    /// <summary>
    /// كتابة/نسخ ذري لملفات المزامنة: يُكتب المحتوى كاملًا في ملف
    /// مؤقت بجانب الوجهة (نفس القرص) ويُفرَّغ على القرص، ثم يُنقل
    /// فوق الوجهة بـrename واحد. انقطاع الكهرباء/انهيار العملية في
    /// أي لحظة يترك إما القديم كاملًا أو الجديد كاملًا — لا ملف
    /// حالة/أصل/مرحّل/حي مقطوع في المنتصف كما كان File.WriteAllText
    /// وFile.Copy فوق الوجهة مباشرة يفعلان.
    /// </summary>
    internal static class SyncAtomicFile
    {
        public static void WriteAllBytes(string path, byte[] bytes)
        {
            string full = Path.GetFullPath(path);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string temp = full + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew,
                           FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, full, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        public static void WriteAllText(string path, string text) =>
            WriteAllBytes(path, Encoding.UTF8.GetBytes(text));

        /// <summary>
        /// نسخ ذري فوق الوجهة. deleteDestinationSidecars لقواعد
        /// SQLite: ملفا -wal/-shm الباليان للوجهة القديمة يُحذفان
        /// قبل النقل مباشرة حتى لا يُطبَّقا على المحتوى الجديد.
        /// </summary>
        public static void Copy(string sourcePath, string destinationPath,
            bool deleteDestinationSidecars = false)
        {
            string fullDest = Path.GetFullPath(destinationPath);
            string? dir = Path.GetDirectoryName(fullDest);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string temp = fullDest + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                // مراجعة سند الثانية (5): مصدر .db يرافقه WAL
                // غير فارغ لا يُنسخ ملفه وحده (يضيع ما في
                // الـWAL بصمت — كأسطر تدقيق حُفظت في المرحّلة
                // قبل تطبيقها)؛ Backup API تدمجه في المؤقت.
                // المصادر هنا ملفات مرحّلة/لقطات داخلية لا
                // قاعدة حية، ففتحها قراءة/كتابة للاسترداد آمن.
                string walPath = sourcePath + "-wal";
                bool sourceHasWal =
                    sourcePath.EndsWith(".db",
                        StringComparison.OrdinalIgnoreCase)
                    && File.Exists(walPath)
                    && new FileInfo(walPath).Length > 0;
                if (sourceHasWal)
                {
                    using var sourceConnection = new SqliteConnection(
                        SqliteConnectionStrings.ReadWriteNoPooling(sourcePath));
                    using var destConnection = new SqliteConnection(
                        SqliteConnectionStrings.ReadWriteNoPooling(temp));
                    sourceConnection.Open();
                    destConnection.Open();
                    sourceConnection.BackupDatabase(destConnection);
                }
                else
                {
                    using var input = new FileStream(sourcePath, FileMode.Open,
                               FileAccess.Read, FileShare.ReadWrite);
                    using var output = new FileStream(temp, FileMode.CreateNew,
                               FileAccess.Write, FileShare.None);
                    input.CopyTo(output);
                    output.Flush(flushToDisk: true);
                }
                if (deleteDestinationSidecars)
                {
                    foreach (string suffix in new[] { "-wal", "-shm" })
                    {
                        try { if (File.Exists(fullDest + suffix)) File.Delete(fullDest + suffix); }
                        catch { }
                    }
                }
                File.Move(temp, fullDest, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }
    }

    /// <summary>
    /// مخزن رموز OAuth يحفظ الرمز مشفراً بـ DPAPI (نطاق CurrentUser) —
    /// نفس أسلوب تشفير مفتاح Gemini في هذا المشروع. لا يُستخدم FileDataStore الافتراضي
    /// لأنه يحفظ الرموز كنص صريح على القرص.
    /// الملفات في %AppData%\TripleA\google-token\
    /// </summary>
    internal sealed class DpapiDataStore : IDataStore
    {
        private readonly string _folderPath;

        public DpapiDataStore(string folderPath)
        {
            _folderPath = folderPath;
            Directory.CreateDirectory(_folderPath);
        }

        private string GetFilePath<T>(string key)
        {
            string safeKey = GetSafeKey(key);
            string typeName = typeof(T).FullName ?? typeof(T).Name;
            return Path.Combine(_folderPath, $"{safeKey}__{typeName}.token");
        }

        private static string GetSafeKey(string key)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(key.Length);
            foreach (char c in key)
            {
                sb.Append(invalidChars.Contains(c) ? '_' : c);
            }
            return sb.ToString();
        }

        public Task StoreAsync<T>(string key, T value)
        {
            string json = JsonConvert.SerializeObject(value);
            byte[] plainBytes = Encoding.UTF8.GetBytes(json);
            byte[] encrypted = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
            SyncAtomicFile.WriteAllBytes(GetFilePath<T>(key), encrypted);
            return Task.CompletedTask;
        }

        public Task<T> GetAsync<T>(string key)
        {
            string path = GetFilePath<T>(key);
            if (!File.Exists(path))
            {
                return Task.FromResult(default(T)!);
            }

            try
            {
                byte[] encrypted = File.ReadAllBytes(path);
                byte[] plainBytes = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                string json = Encoding.UTF8.GetString(plainBytes);
                T value = JsonConvert.DeserializeObject<T>(json)!;
                return Task.FromResult(value);
            }
            catch
            {
                // ملف تالف أو نُقل من جهاز/حساب آخر (DPAPI مرتبط بالجهاز والحساب) —
                // نعامله كأنه غير موجود بدل أن ينهار البرنامج.
                return Task.FromResult(default(T)!);
            }
        }

        public Task DeleteAsync<T>(string key)
        {
            string path = GetFilePath<T>(key);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            return Task.CompletedTask;
        }

        public Task ClearAsync()
        {
            if (Directory.Exists(_folderPath))
            {
                foreach (string file in Directory.GetFiles(_folderPath, "*.token"))
                {
                    try { File.Delete(file); } catch (Exception ex) { App.LogException(ex, "DeleteTokenFile"); }
                }
            }
            return Task.CompletedTask;
        }
    }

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
    public sealed class GoogleDriveSyncService
    {
        private const string TokenUserKey = "user";
        private const string RemoteFolderName = "TripleA";
        private const string RemoteDatabaseName = "database.db";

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
        // دوال لشاشة أول التشغيل (FirstRunSetupWindow)
        // ---------------------------------------------------------------

        /// <summary>
        /// البحث عن قاعدة البيانات على Drive للتنزيل في أول تشغيل.
        /// </summary>
        public async Task<CloudDatabaseInfo?> FindCloudDatabaseAsync(CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("FindCloudDatabaseAsync");
            var service = await GetDriveServiceAsync(cancellationToken);
            var state = LoadState() ?? new CloudSyncState();
            string folderId = await EnsureRemoteFolderAsync(service, state, cancellationToken);
            var remoteFile = await FindRemoteDatabaseAsync(service, state, folderId, cancellationToken);

            if (remoteFile == null)
            {
                return null;
            }

            return new CloudDatabaseInfo
            {
                Id = remoteFile.Id,
                Name = remoteFile.Name,
                Md5Checksum = remoteFile.Md5Checksum,
                ModifiedTime = remoteFile.ModifiedTime
            };
        }

        /// <summary>
        /// تنزيل قاعدة درايف إلى مسار (أول تشغيل): إن كانت مشفرة
        /// تُفك بكلمة السر المُدخلة أو المحفوظة، وغيابها/خطؤها يرمي
        /// BackupEncryptionException ليطلبها المستدعي من المستخدم.
        /// يعيد هل كانت نسخة درايف مشفرة.
        /// </summary>
        public async Task<bool> DownloadDatabaseAsync(string fileId, string destinationPath,
            CancellationToken cancellationToken = default, string? password = null)
        {
            AppProfile.ThrowIfTrial("DownloadDatabaseAsync");
            var service = await GetDriveServiceAsync(cancellationToken);
            await DownloadFileAsync(service, fileId, destinationPath, cancellationToken);
            return DecryptDownloadedIfEncrypted(destinationPath, password);
        }

        /// <summary>
        /// التحقق من سلامة قاعدة البيانات (يستخدم ValidateDatabaseFile الموجودة).
        /// </summary>
        public async Task<bool> VerifyDatabaseIntegrityAsync(string filePath, CancellationToken cancellationToken = default)
        {
            return await Task.Run(() => ValidateDatabaseFile(filePath, out _), cancellationToken);
        }

        /// <summary>
        /// إنشاء حالة المزامنة الأولية بعد تنزيل قاعدة من السحابة.
        /// </summary>
        public async Task InitializeCloudSyncStateAsync(string remoteFileId,
            CancellationToken cancellationToken = default, bool? remoteEncrypted = null)
        {
            AppProfile.ThrowIfTrial("مزامنة Google Drive");
            var service = await GetDriveServiceAsync(cancellationToken);
            var state = LoadState() ?? new CloudSyncState();

            state.RemoteFileId = remoteFileId;
            state.LastSyncUtc = DateTime.UtcNow;
            state.LastDirection = "Download";
            if (remoteEncrypted.HasValue)
                state.RemoteEncrypted = remoteEncrypted.Value;

            // حساب بصمة القاعدة المحلية
            string livePath = GetLiveDatabasePath();
            CreateSnapshot(livePath, SnapshotPath);
            string liveFingerprint = ComputeContentFingerprint(SnapshotPath);
            TryDeleteFile(SnapshotPath);

            state.LastSyncedLocalHash = liveFingerprint;

            // إنشاء نسخة الأصل
            CreateSnapshot(livePath, AncestorPath);
            state.AncestorFingerprint = liveFingerprint;

            // هوية السلالة وجيل المزامنة من النسخة المنزّلة نفسها، وبيانات ملف
            // درايف الحالية حتى لا تبدو أول مزامنة تالية «حالة مفقودة» بلا داعٍ
            state.DatabaseId = TryReadDatabaseIdentity(AncestorPath) ?? state.DatabaseId;
            state.LastSyncedGeneration = TryReadSyncGeneration(AncestorPath);
            try
            {
                var getRequest = service.Files.Get(remoteFileId);
                getRequest.Fields = "id,md5Checksum,modifiedTime,headRevisionId";
                var remote = await getRequest.ExecuteAsync(cancellationToken);
                state.LastSyncedRemoteMd5 = remote?.Md5Checksum;
                state.LastSyncedRemoteModifiedTime = remote?.ModifiedTime?.ToString("o");
            }
            catch (Exception ex)
            {
                LogError($"InitializeCloudSyncState: remote metadata fetch failed: {ex.Message}");
            }
            ClearSyncWarning(state);

            SaveState(state);

            // حجز الجيل التالي في الحي إن كانت النسخة المنزّلة تحمل جيلاً،
            // حتى تكون تعديلاته القادمة سليلة مؤكدة (انظر مخطط الأجيال)
            if (state.LastSyncedGeneration.HasValue)
            {
                EnsureLiveReservedGeneration(state.LastSyncedGeneration.Value);
            }
        }

        // ---------------------------------------------------------------
        // الاتصال / قطع الاتصال
        // ---------------------------------------------------------------

        /// <summary>
        /// اتصال صريح بطلب المستخدم: يشغّل تدفق OAuth في المتصفح (إن لم يوجد رمز محفوظ)،
        /// ثم يتحقق من مجلد المزامنة على درايف أو ينشئه.
        /// </summary>
        public async Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("مزامنة Google Drive");
            var service = await GetDriveServiceAsync(cancellationToken);
            var state = LoadState() ?? new CloudSyncState();
            await EnsureRemoteFolderAsync(service, state, cancellationToken);
            SaveState(state);
        }

        /// <summary>
        /// قطع الاتصال: إبطال الرمز لدى جوجل (أفضل جهد)، حذف الرمز المحلي المشفر،
        /// وحذف حالة المزامنة وملف التنزيل المُرحّل إن وجد. الملف السحابي يبقى كما هو.
        /// </summary>
        public async Task DisconnectAsync()
        {
            AppProfile.ThrowIfTrial("DisconnectAsync");
            using IDisposable? gate = TryEnterSyncGateBusyReject();
            if (gate == null)
                throw new InvalidOperationException(SyncBusyMessage);

            // 1) إبطال الرمز لدى جوجل — أفضل جهد فقط، الفشل هنا لا يمنع قطع الاتصال المحلي
            try
            {
                var token = await _dataStore.GetAsync<TokenResponse>(TokenUserKey);
                string? tokenValue = token?.RefreshToken ?? token?.AccessToken;
                if (!string.IsNullOrEmpty(tokenValue))
                {
                    using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                    using var content = new FormUrlEncodedContent(new[]
                    {
                        new KeyValuePair<string, string>("token", tokenValue)
                    });
                    await httpClient.PostAsync("https://oauth2.googleapis.com/revoke", content);
                }
            }
            catch
            {
                // تجاهل — قطع الاتصال المحلي هو الأهم
            }

            // 2) حذف الرمز المحلي وحالة المزامنة والتنزيل المُرحّل ونسخة الأصل المشترك
            //    (حذف الحالة يمسح هوية القاعدة وبصمة الأصل — إعادة الاتصال بعدها تُعدّ
            //    اعتماداً جديداً من الصفر، وهو المخرج المقصود من رفض «قاعدة غير معروفة»)
            try { await _dataStore.ClearAsync(); } catch (Exception ex) { App.LogException(ex, "ClearDataStore"); }
            try { if (File.Exists(SyncStatePath)) File.Delete(SyncStatePath); } catch (Exception ex) { App.LogException(ex, "DeleteSyncState"); }
            // نسخة الحالة الاحتياطية أيضًا، وإلا بعثت الحالة بعد قطع الاتصال
            try { if (File.Exists(SyncStatePath + ".bak")) File.Delete(SyncStatePath + ".bak"); } catch (Exception ex) { App.LogException(ex, "DeleteSyncStateBackup"); }
            try { if (File.Exists(PendingDownloadPath)) File.Delete(PendingDownloadPath); } catch (Exception ex) { App.LogException(ex, "DeletePendingDownload"); }
            try { if (File.Exists(AncestorPath)) File.Delete(AncestorPath); } catch (Exception ex) { App.LogException(ex, "DeleteAncestor"); }
            // قطع الاتصال اعتماد جديد من الصفر: علامة مصالحة الاستعادة لا معنى لها بعده
            try { if (File.Exists(RestoreMarkerPath)) File.Delete(RestoreMarkerPath); } catch (Exception ex) { App.LogException(ex, "DeleteRestoreMarker"); }
            _driveService = null;
        }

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


        /// <summary>
        /// رسالة اعتماد نسخة السحابة للمستخدم: بلا مسارات ملفات
        /// خام (المسار في السجل الداخلي فقط) — المسار الطويل في
        /// وش المستخدم يبدو كعطل ويسأل عنه بلا فائدة.
        /// </summary>
        internal static string AdoptRemoteSuccessMessage(bool hasSafetyBackup) =>
            "تم اعتماد نسخة السحابة — أعد تشغيل البرنامج لتطبيقها."
            + (hasSafetyBackup
                ? " واتحفظت نسخة أمان من بيانات هذا الجهاز قبل التبديل."
                : string.Empty);

        /// <summary>
        /// معاينة اعتماد السحابة قبل تأكيد المستخدم: عدّ أحداث
        /// وتقارير ومسوح تسليم هذا الجهاز غير الموجودة في نسخة
        /// السحابة، حتى يظهر العدّ في رسالة التأكيد قبل أي
        /// تنفيذ. تنزيل مؤقت للقراءة فقط، بلا تغيير أي نسخة.
        /// </summary>
        public Task<(bool Ok, string Message,
            SiteManagement.SnagRecoveryCounts? Counts)>
            PreviewAdoptRemoteSnagRecoveryAsync(
                CancellationToken cancellationToken) =>
            WithSyncLockAsync(cancellationToken,
                message => (false, message,
                    (SiteManagement.SnagRecoveryCounts?)null),
                async () =>
            {
                if (!IsConnected)
                    return (false,
                        "غير متصل بحساب جوجل — اضغط «مزامنة الآن» للاتصال أولاً.",
                        (SiteManagement.SnagRecoveryCounts?)null);
                var service = await GetDriveServiceAsync(cancellationToken);
                var state = LoadState() ?? new CloudSyncState();
                string folderId = await EnsureRemoteFolderAsync(
                    service, state, cancellationToken);
                var remoteFile = await FindRemoteDatabaseAsync(
                    service, state, folderId, cancellationToken);
                if (remoteFile == null)
                    return (false,
                        "لا توجد نسخة على جوجل درايف لاعتمادها.",
                        (SiteManagement.SnagRecoveryCounts?)null);
                try
                {
                    TryDeleteFile(DownloadTempPath);
                    await DownloadFileAsync(service, remoteFile.Id,
                        DownloadTempPath, cancellationToken);
                    DecryptDownloadedIfEncrypted(DownloadTempPath);
                    if (!ValidateDatabaseFile(DownloadTempPath,
                            out string remoteError))
                        return (false,
                            "نسخة جوجل درايف الحالية غير سليمة: "
                            + remoteError,
                            (SiteManagement.SnagRecoveryCounts?)null);
                    var counts = SiteManagement.SnagRecoveryExport
                        .Compare(ResolveLiveDbPath(), DownloadTempPath);
                    return (true, string.Empty, counts);
                }
                finally { TryDeleteFile(DownloadTempPath); }
            });

        /// <summary>
        /// حسم يدوي صريح من بطاقة المزامنة: اعتماد نسخة السحابة كما هي.
        /// نسخة أمان من المحلية أولًا، ثم تنزيل مرحّل يُطبق عند إعادة
        /// التشغيل (وتُؤخذ نسخة أمان ثانية عند التطبيق نفسه). لا أوامر خارجية.
        /// </summary>
        public Task<CloudSyncResult> AdoptRemoteAsync(
            IProgress<string>? progress, CancellationToken cancellationToken) =>
            WithSyncLockAsync(progress, cancellationToken, async () =>
            {
            AppProfile.ThrowIfTrial("AdoptRemoteAsync");
                if (!IsConnected)
                    return new CloudSyncResult { Status = CloudSyncStatus.NotConnected,
                        Message = "غير متصل بحساب جوجل — اضغط «مزامنة الآن» للاتصال أولاً." };
                var service = await GetDriveServiceAsync(cancellationToken);
                var state = LoadState() ?? new CloudSyncState();
                string folderId = await EnsureRemoteFolderAsync(service, state, cancellationToken);
                var remoteFile = await FindRemoteDatabaseAsync(service, state, folderId, cancellationToken);
                if (remoteFile == null)
                    return new CloudSyncResult { Status = CloudSyncStatus.Error,
                        Message = "لا توجد نسخة على جوجل درايف لاعتمادها — لم يتم تغيير أي نسخة." };

                string localDbPath = ResolveLiveDbPath();
                string? safetyBackup = null;
                if (File.Exists(localDbPath))
                {
                    string backupDir = Path.Combine(TripleAFolder, "backups");
                    Directory.CreateDirectory(backupDir);
                    safetyBackup = Path.Combine(backupDir,
                        $"backup_before_adopt_remote_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                    CreateRawSafetyCopy(localDbPath, safetyBackup);
                }

                if (safetyBackup != null)
                    RotatingLogService.WriteInfo("Sync",
                        "Adopt-remote safety backup: " + safetyBackup);

                // ملف استرجاع تسليم هذا الجهاز الغائب عن السحابة
                // قبل الاستبدال، بلا استيراد: فشل كتابته يوقف
                // الاعتماد بدل فقدان صامت.
                SiteManagement.SnagRecoveryCounts? recovery = null;
                string? recoveryPath = null;
                try
                {
                    TryDeleteFile(DownloadTempPath);
                    await DownloadFileAsync(service, remoteFile.Id,
                        DownloadTempPath, cancellationToken);
                    DecryptDownloadedIfEncrypted(DownloadTempPath);
                    if (!ValidateDatabaseFile(DownloadTempPath,
                            out string cloudError))
                        return new CloudSyncResult
                        {
                            Status = CloudSyncStatus.Error,
                            Message = "نسخة جوجل درايف الحالية غير سليمة " +
                                      "فأوقفت الاعتماد دون تغيير: "
                                      + cloudError
                        };
                    string backupDir2 = Path.Combine(
                        TripleAFolder, "backups");
                    recoveryPath = Path.Combine(backupDir2,
                        "snag_recovery_before_adopt_remote_" +
                        $"{DateTime.Now:yyyyMMdd_HHmmss}.json");
                    recovery = SiteManagement.SnagRecoveryExport
                        .WriteRecoveryFile(localDbPath, DownloadTempPath,
                            recoveryPath);
                    if (recovery.Total == 0)
                        recoveryPath = null;
                    else
                        RotatingLogService.WriteInfo("Sync",
                            "Adopt-remote snag recovery: " + recoveryPath
                            + " (" + recovery.ArabicText + ")");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "تعذر حفظ ملف استرجاع ملاحظات التسليم " +
                                  "قبل اعتماد السحابة، فأوقفت الاعتماد " +
                                  "دون تغيير أي نسخة."
                    };
                }
                finally { TryDeleteFile(DownloadTempPath); }

                var result = await DownloadAndStageAsync(service, state, remoteFile, progress, cancellationToken,
                    explicitAdopt: true,
                    successMessage: AdoptRemoteSuccessMessage(safetyBackup != null)
                        + (recovery is { Total: > 0 }
                            ? $" واتحفظ ملف استرجاع لبيانات تسليم هذا الجهاز " +
                              $"غير الموجودة في السحابة ({recovery.ArabicText}) " +
                              "بجانب نسخة الأمان، بلا استيراد تلقائي."
                            : string.Empty));
                if (result.Status == CloudSyncStatus.Downloaded)
                    ClearRestoreMarker();
                DeviceAudit.TryRecord(DeviceAuditCategory.Sync,
                    "AdoptRemote" + result.Status,
                    "حسم تعارض مزامنة باعتماد نسخة السحابة بقرار صريح",
                    outcome: result.Status == CloudSyncStatus.Downloaded
                        ? "Success" : "Failure");
                return result;
            });

        /// <summary>
        /// حسم يدوي صريح من بطاقة المزامنة: اعتماد النسخة المحلية ورفعها
        /// فوق السحابة بقرار المستخدم وحده. نسخة أمان من نسخة السحابة
        /// الحالية أولًا، وفحص هوية السلالة، وإعادة فحص لحظية قبل الرفع
        /// داخل UploadAsync — الحارس لا يُلغى، بل يُستبدل بقرار صريح موثق.
        /// </summary>
        public Task<CloudSyncResult> AdoptLocalAsync(
            IProgress<string>? progress, CancellationToken cancellationToken) =>
            WithSyncLockAsync(progress, cancellationToken, async () =>
            {
            AppProfile.ThrowIfTrial("AdoptLocalAsync");
                if (!IsConnected)
                    return new CloudSyncResult { Status = CloudSyncStatus.NotConnected,
                        Message = "غير متصل بحساب جوجل — اضغط «مزامنة الآن» للاتصال أولاً." };
                string localDbPath = ResolveLiveDbPath();
                if (!File.Exists(localDbPath))
                    return new CloudSyncResult { Status = CloudSyncStatus.Error,
                        Message = "لا توجد قاعدة بيانات محلية لاعتمادها — لم يتم تغيير أي نسخة." };

                var service = await GetDriveServiceAsync(cancellationToken);
                var state = LoadState() ?? new CloudSyncState();
                string folderId = await EnsureRemoteFolderAsync(service, state, cancellationToken);
                var remoteFile = await FindRemoteDatabaseAsync(service, state, folderId, cancellationToken);

                long? remoteGeneration = null;
                string? cloudBackup = null;
                if (remoteFile != null)
                {
                    // نسخة أمان من السحابة كما هي قبل أي كتابة فوقها
                    Directory.CreateDirectory(ConflictsFolder);
                    cloudBackup = Path.Combine(ConflictsFolder,
                        $"cloud_before_adopt_local_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                    await DownloadFileAsync(service, remoteFile.Id, cloudBackup, cancellationToken);
                    if (BackupFileEncryption.IsEncryptedFile(cloudBackup))
                    {
                        string encPath = BackupFileEncryption.EncryptedPathFor(cloudBackup);
                        File.Move(cloudBackup, encPath, overwrite: true);
                        cloudBackup = encPath;
                    }

                    TryDeleteFile(DownloadTempPath);
                    await DownloadFileAsync(service, remoteFile.Id, DownloadTempPath, cancellationToken);
                    try
                    {
                        DecryptDownloadedIfEncrypted(DownloadTempPath);
                        if (!ValidateDatabaseFile(DownloadTempPath, out string remoteError))
                            return new CloudSyncResult { Status = CloudSyncStatus.Error,
                                Message = "نسخة جوجل درايف الحالية غير سليمة فأوقفت الاعتماد دون كتابة فوقها: " + remoteError };
                        string? remoteIdentity = TryReadDatabaseIdentity(DownloadTempPath);
                        string? localIdentity = TryReadDatabaseIdentity(localDbPath);
                        if (!string.IsNullOrEmpty(remoteIdentity) && !string.IsNullOrEmpty(localIdentity)
                            && !string.Equals(remoteIdentity, localIdentity, StringComparison.Ordinal))
                            return new CloudSyncResult { Status = CloudSyncStatus.UnrecognizedLocalDatabase,
                                Message = "قاعدة هذا الجهاز ليست من سلالة نسخة جوجل درايف، فرفضت اعتمادها فوقها حتى لا تُمحى قاعدة أخرى." };
                        // حارس مخطط: اعتماد محلي صريح لا يمحو
                        // سحابة أحدث مخططًا بجداول لا يعرفها هذا
                        // الإصدار — حدّث البرنامج أولًا.
                        var adoptRefusal = AdoptLocalSchemaRefusal(
                            localDbPath, DownloadTempPath);
                        if (adoptRefusal != null)
                            return adoptRefusal;
                        remoteGeneration = TryReadSyncGeneration(DownloadTempPath);
                    }
                    finally { TryDeleteFile(DownloadTempPath); }
                }

                CleanupStaleSnapshots();
                await Task.Run(() => CreateSnapshot(localDbPath, SnapshotPath), cancellationToken);
                string localHash = ComputeContentFingerprint(SnapshotPath);
                long? localGeneration = TryReadSyncGeneration(SnapshotPath);
                long newGeneration = Math.Max(
                    Math.Max(localGeneration ?? 0, remoteGeneration ?? 0),
                    state.LastSyncedGeneration ?? 0) + 1;
                if (cloudBackup != null)
                    RotatingLogService.WriteInfo("Sync",
                        "Adopt-local cloud safety backup: " + cloudBackup);
                var result = await UploadAsync(service, state, folderId, remoteFile, localHash,
                    newGeneration, progress, cancellationToken,
                    successMessage: "تم اعتماد نسخة هذا الجهاز ورفعها إلى السحابة."
                        + (cloudBackup != null
                            ? " واتحفظت نسخة أمان من نسخة السحابة السابقة قبل التبديل."
                            : string.Empty));
                if (result.Status == CloudSyncStatus.Uploaded)
                    ClearRestoreMarker();
                DeviceAudit.TryRecord(DeviceAuditCategory.Sync,
                    "AdoptLocal" + result.Status,
                    "حسم تعارض مزامنة باعتماد نسخة هذا الجهاز بقرار صريح",
                    outcome: result.Status == CloudSyncStatus.Uploaded
                        ? "Success" : "Failure");
                return result;
            });

        /// <summary>نفس بوابة وقفل المزامنة لعملية قراءة معاينة.</summary>
        private async Task<T> WithSyncLockAsync<T>(
            CancellationToken cancellationToken,
            Func<string, T> onError, Func<Task<T>> action)
        {
            try { await SyncGate.WaitAsync(cancellationToken); }
            catch (OperationCanceledException)
            {
                return onError("تم إلغاء المزامنة.");
            }
            IDisposable? processLock = null;
            try
            {
                string lockPath = Path.Combine(TripleAFolder, "sync-process.lock");
                processLock = await Task.Run(
                    () => SyncProcessLock.TryAcquire(lockPath, TimeSpan.FromSeconds(30)));
                if (processLock == null)
                    return onError(
                        "توجد عملية مزامنة أخرى تعمل الآن — انتظر حتى تنتهي ثم حاول مرة أخرى. لم يتم تغيير أي نسخة.");
                return await action();
            }
            catch (OperationCanceledException)
            {
                return onError("تم إلغاء المزامنة.");
            }
            catch (Exception ex)
            {
                LogError($"Adopt preview: {ex}");
                return onError(
                    "حدث خطأ أثناء فحص نسخة السحابة ولم تُستبدل أي نسخة.");
            }
            finally
            {
                processLock?.Dispose();
                SyncGate.Release();
            }
        }

        /// <summary>بوابة وقفل عملية المزامنة نفسهما لأي عملية حسم يدوي.</summary>
        private async Task<CloudSyncResult> WithSyncLockAsync(
            IProgress<string>? progress, CancellationToken cancellationToken,
            Func<Task<CloudSyncResult>> action)
        {
            try { await SyncGate.WaitAsync(cancellationToken); }
            catch (OperationCanceledException)
            {
                return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = "تم إلغاء المزامنة." };
            }
            IDisposable? processLock = null;
            try
            {
                string lockPath = Path.Combine(TripleAFolder, "sync-process.lock");
                processLock = await Task.Run(
                    () => SyncProcessLock.TryAcquire(lockPath, TimeSpan.FromSeconds(30)));
                if (processLock == null)
                    return new CloudSyncResult { Status = CloudSyncStatus.Error,
                        Message = "توجد عملية مزامنة أخرى تعمل الآن — انتظر حتى تنتهي ثم حاول مرة أخرى. لم يتم تغيير أي نسخة." };
                return await action();
            }
            catch (OperationCanceledException)
            {
                return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = "تم إلغاء المزامنة." };
            }
            catch (Exception ex)
            {
                LogError($"Adopt sync resolution: {ex}");
                return new CloudSyncResult { Status = CloudSyncStatus.Error,
                    Message = "حدث خطأ أثناء حسم المزامنة ولم تُستبدل أي نسخة. السبب: " + ex.Message };
            }
            finally
            {
                processLock?.Dispose();
                SyncGate.Release();
            }
        }

        // ---------------------------------------------------------------
        // حارس رفع المزامنة (SyncUploadGuard) — درس حادثة 2026-12-13:
        // رُفعت نسخة كاملة إلى درايف 12:15:32، وبعد 16 ثانية رُفعت فوقها نسخة
        // محلية قديمة ناقصة 25 مصروفاً و26 قيد خزينة، لأن localChanged/
        // remoteChanged المحسوبتين من sync-state بدتا رفعاً عادياً (حالة مشتركة
        // أو قديمة جعلت remoteChanged=false رغم أن السحابة أحدث فعلياً).
        // القاعدة الجديدة: لا رفع أعمى أبداً. إن وُجد ملف سحابي يُنزَّل محتواه
        // الحالي وتُقارن بصمته وجيله بالأصل والمحلي عبر الحارس قبل أي قرار رفع،
        // وقبل الرفع نفسه تُعاد قراءة بيانات ملف درايف لحظياً ومقارنتها بما بُني
        // عليه القرار؛ إن تغيّرت يُعاد التقييم كاملاً (حلقة محدودة) أو تتوقف
        // المزامنة برسالة عربية — لا تُكتب نسخة فوق نسخة أحدث منها أبداً.
        // ---------------------------------------------------------------

        /// <summary>يُرمى عندما يتغيّر ملف درايف بين قرار المزامنة وتنفيذه — يعيد التقييم بدل الكتابة فوق نسخة أحدث.</summary>
        private sealed class RemoteChangedDuringSyncException : Exception
        {
            public RemoteChangedDuringSyncException(string message) : base(message) { }
        }

        /// <summary>لقطة بيانات ملف درايف التي بُني عليها قرار المزامنة، للمقارنة اللحظية قبل أي رفع.</summary>
        private sealed class RemoteFileBasis
        {
            public string Id { get; init; } = string.Empty;
            public string? Md5Checksum { get; init; }
            public string? ModifiedTimeRaw { get; init; }
            public DateTime? ModifiedTime { get; init; }
            public string? HeadRevisionId { get; init; }

            public static RemoteFileBasis From(DriveFile file) => new RemoteFileBasis
            {
                Id = file.Id,
                Md5Checksum = file.Md5Checksum,
                ModifiedTimeRaw = file.ModifiedTimeRaw,
                ModifiedTime = file.ModifiedTime,
                HeadRevisionId = file.HeadRevisionId
            };

            public bool Matches(DriveFile current)
            {
                if (current.Trashed == true)
                {
                    return false;
                }
                if (!string.Equals(Id, current.Id, StringComparison.Ordinal))
                {
                    return false;
                }
                if (!string.Equals(Md5Checksum ?? string.Empty, current.Md5Checksum ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                if (!string.IsNullOrEmpty(HeadRevisionId) && !string.IsNullOrEmpty(current.HeadRevisionId)
                    && !string.Equals(HeadRevisionId, current.HeadRevisionId, StringComparison.Ordinal))
                {
                    return false;
                }
                if (!string.IsNullOrEmpty(ModifiedTimeRaw) && !string.IsNullOrEmpty(current.ModifiedTimeRaw))
                {
                    return string.Equals(ModifiedTimeRaw, current.ModifiedTimeRaw, StringComparison.Ordinal);
                }
                if (ModifiedTime.HasValue && current.ModifiedTime.HasValue)
                {
                    return ModifiedTime.Value == current.ModifiedTime.Value;
                }
                return true;
            }
        }

        /// <summary>
        /// إعادة قراءة بيانات ملف درايف لحظياً قبل الرفع ومقارنتها بأساس القرار
        /// (id + md5Checksum + modifiedTime + headRevisionId إن توفر). فحص MD5 مقابل
        /// sync-state وحده لا يكفي — هو سبب الحادثة — لأن الحالة قد تكون قديمة أو
        /// كتبتها عملية أخرى. أي اختلاف يرمي RemoteChangedDuringSyncException
        /// فيُعاد تقييم الحارس على المحتوى الحالي بدل الرفع الأعمى.
        /// </summary>
        private static async Task VerifyRemoteUnchangedAsync(
            DriveService service, RemoteFileBasis basis, CancellationToken cancellationToken)
        {
            DriveFile? current;
            try
            {
                var request = service.Files.Get(basis.Id);
                request.Fields = "id,name,md5Checksum,modifiedTime,headRevisionId,trashed";
                current = await request.ExecuteAsync(cancellationToken);
            }
            catch (Exception ex) when (ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
            {
                throw new RemoteChangedDuringSyncException(
                    "ملف قاعدة البيانات على درايف حُذف أو نُقل أثناء المزامنة.");
            }

            if (current == null || !basis.Matches(current))
            {
                throw new RemoteChangedDuringSyncException(
                    "تغيّرت بيانات ملف درايف (id/md5Checksum/modifiedTime/headRevisionId) عمّا بُني عليه قرار المزامنة.");
            }
        }

        // أنواع التحذير المحفوظ (LastWarningKind) — ثوابت نصية حتى تبقى
        // الحالة المحفوظة مقروءة يدوياً في sync-state.json
        internal const string WarningKindConflict = "Conflict";
        internal const string WarningKindBlockedRemoteNewer = "BlockedRemoteNewer";
        internal const string WarningKindUnrecognized = "Unrecognized";
        internal const string WarningKindMergeConflicts = "MergeConflicts";
        internal const string WarningKindMergeWarnings = "MergeWarnings";
        internal const string WarningKindRestore = "Restore";
        internal const string WarningKindOther = "Other";

        /// <summary>حفظ تحذير مزامنة في الحالة ليعرض في بطاقة الإعدادات وشارة الرئيسية — المزامنة التلقائية لا تبتلعه.</summary>
        private static void SetSyncWarning(CloudSyncState state, string message,
            string kind = WarningKindOther)
        {
            state.LastWarningUtc = DateTime.UtcNow;
            state.LastWarningMessage = message;
            state.LastWarningKind = kind;
        }

        /// <summary>مسح التحذير المحفوظ عند مزامنة نظيفة ناجحة.</summary>
        private static void ClearSyncWarning(CloudSyncState state)
        {
            state.LastWarningUtc = null;
            state.LastWarningMessage = null;
            state.LastWarningKind = null;
        }

        /// <summary>
        /// نص تحذير الدمج الظاهر في بطاقة المزامنة وشارتها ورسالة
        /// النتيجة — تحذيرات محرك الدمج لا تبقى في السجل وحده.
        /// يُعرض أول خمسة تحذيرات مقصوصة ويُصرَّح بالباقي،
        /// والنص الكامل يبقى في السجل. null = دمج نظيف.
        /// </summary>
        internal static string? BuildMergeWarningMessage(
            int conflictCount, IReadOnlyList<string> warnings)
        {
            // تحذيرات محرك الدمج تقنية (أسماء جداول ونحوها): تُسجَّل في
            // السجل الداخلي فقط ولا تصل للمستخدم إطلاقاً. ما يظهر هو
            // فقط ما يحتاج قراره، بصياغة بسيطة.
            _ = warnings;
            if (conflictCount == 0)
                return null;
            return $"فيه {conflictCount} بيانات اتعدلت على هذا الجهاز وعلى السحابة " +
                   "في نفس الوقت ومحتاجة اختيارك. بعد إعادة تشغيل البرنامج " +
                   "هتلاقي تنبيهاً في الصفحة الرئيسية يوصلك لاختيار القيمة الصحيحة.";
        }

        // ---------------------------------------------------------------
        // جيل المزامنة SyncGeneration داخل _SyncMeta (بجانب DatabaseId،
        // والمستبعد أصلاً من بصمة المحتوى ومن الدمج الثلاثي).
        //
        // مخطط الأجيال (مهم لفهم قرارات الحارس):
        // - النسخة المتفق عليها على درايف ونسخة الأصل تحملان الجيل G.
        // - القاعدة الحية تحمل بعد كل اتفاق الجيل G+1 «محجوزاً» لتعديلاتها
        //   القادمة، فيكون أي تعديل محلي لاحق — بما فيه حذف مشروع لصفوف —
        //   سليلاً مؤكداً بجيل أكبر من جيل السحابة فيسمح الحارس برفعه.
        //   بدون الحجز يتساوى الجيلان، وعندها يمنع الحارس (بحق، احتياطاً)
        //   أي نسخة محلية تفتقد صفوفاً من الأصل لأنه لا يميّز الحذف المشروع
        //   من النسخة القديمة الناقصة — أي يُمنع كل حذف مشروع إلى الأبد.
        // - الرفع يختم اللقطة المرفوعة فقط بالجيل الجديد قبل الرفع، ولا يختم
        //   الحي بالجيل المحجوز التالي إلا بعد نجاح الرفع فعلاً: فشل الرفع لا
        //   يخلق جيلاً كاذباً في الحي يمنع مزامنة لاحقة، والبصمة لا تتأثر لأن
        //   _SyncMeta مستبعد منها. إن نجح الرفع على الخادم وضاع الرد، يطابق
        //   المحلي السحابة بالبصمة فيُصلح مسار «محدّثة» حجز الحي.
        // - التنزيل/الدمج المرحّل يحمل جيل السحابة/الناتج مع الملف، وعند
        //   تطبيقه عند بدء التشغيل يُختم الحي بالجيل المحجوز التالي.
        // - Legacy بلا جيل: لا يُؤسَّس جيل إلا عند تطابق مثبت بالبصمة أو رفع
        //   سمح به الحارس بمقارنة الأصل وفحص الصفوف — لا افتراض من الحالة.
        // ---------------------------------------------------------------

        private const string GenerationKey = "SyncGeneration";

        /// <summary>قراءة جيل المزامنة من ملف قاعدة (null عند غياب الجدول/الصف أو قيمة غير صالحة — legacy).</summary>
        private static long? TryReadSyncGeneration(string dbPath)
        {
            try
            {
                if (!File.Exists(dbPath))
                {
                    return null;
                }

                using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(dbPath));
                connection.Open();

                using (var check = connection.CreateCommand())
                {
                    check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
                    check.Parameters.AddWithValue("@name", IdentityTableName);
                    if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                    {
                        return null;
                    }
                }

                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT \"Value\" FROM \"{IdentityTableName}\" WHERE \"Key\" = @key";
                command.Parameters.AddWithValue("@key", GenerationKey);
                string? raw = command.ExecuteScalar() as string;
                if (raw != null
                    && long.TryParse(raw.Trim(), System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out long generation)
                    && generation > 0)
                {
                    return generation;
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>كتابة قيمة في _SyncMeta لملف قاعدة (إنشاء الجدول عند الحاجة) — للقطات والنسخ المرحّلة والحي بعد اتفاق فقط.</summary>
        private static void WriteSyncMetaValue(string dbPath, string key, string value)
        {
            using var connection = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(dbPath));
            connection.Open();

            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA busy_timeout=5000";
                pragma.ExecuteNonQuery();
            }

            using (var create = connection.CreateCommand())
            {
                create.CommandText =
                    $"CREATE TABLE IF NOT EXISTS \"{IdentityTableName}\" (\"Key\" TEXT PRIMARY KEY, \"Value\" TEXT)";
                create.ExecuteNonQuery();
            }

            using var upsert = connection.CreateCommand();
            upsert.CommandText =
                $"INSERT INTO \"{IdentityTableName}\" (\"Key\", \"Value\") VALUES (@key, @value) " +
                "ON CONFLICT(\"Key\") DO UPDATE SET \"Value\" = excluded.\"Value\"";
            upsert.Parameters.AddWithValue("@key", key);
            upsert.Parameters.AddWithValue("@value", value);
            upsert.ExecuteNonQuery();
        }

        /// <summary>ختم جيل مزامنة في ملف قاعدة (لقطة مرفوعة/ناتج دمج/حي بعد اتفاق).</summary>
        private static void StampSyncGeneration(string dbPath, long generation) =>
            WriteSyncMetaValue(dbPath, GenerationKey,
                generation.ToString(System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>
        /// جيل النسخة المرفوعة: أكبر من جيل السحابة والأصل يقيناً، ولا يقل عن جيل
        /// المحلي المحجوز. Legacy (كلها null) يبدأ من 1.
        /// </summary>
        private static long NextUploadGeneration(long? localGeneration, long? remoteGeneration, long? ancestorGeneration)
        {
            long candidate = Math.Max((remoteGeneration ?? 0) + 1, (ancestorGeneration ?? 0) + 1);
            return Math.Max(candidate, localGeneration ?? 0);
        }

        /// <summary>
        /// ضمان أن القاعدة الحية تحمل جيلاً محجوزاً أكبر من جيل النسخة المتفق عليها،
        /// حتى تكون تعديلاتها القادمة سليلة مؤكدة. أفضل جهد: الفشل يُسجَّل ولا يُفشل
        /// مزامنة نجحت فعلاً — مسار «محدّثة» القادم يعيد المحاولة.
        /// </summary>
        private static void EnsureLiveReservedGeneration(long agreedGeneration)
        {
            try
            {
                string liveDbPath = ResolveLiveDbPath();
                if (!File.Exists(liveDbPath))
                {
                    return;
                }

                long? liveGeneration = TryReadSyncGeneration(liveDbPath);
                if (liveGeneration == null || liveGeneration.Value <= agreedGeneration)
                {
                    StampSyncGeneration(liveDbPath, agreedGeneration + 1);
                }
            }
            catch (Exception ex)
            {
                LogError($"EnsureLiveReservedGeneration: {ex.Message}");
            }
        }

        /// <summary>
        /// حلقة إعادة تقييم محدودة: إن تغيّر ملف درايف بين قرار الحارس وتنفيذه
        /// (رُفع فوقه من جهاز/عملية أخرى أثناء فحصنا) نعيد التقييم كاملاً على
        /// المحتوى الحالي بدل الكتابة فوقه، وبعد 3 محاولات نتوقف بتحذير محفوظ.
        /// </summary>
        private async Task<CloudSyncResult> SyncCoreAsync(IProgress<string>? progress, CancellationToken cancellationToken)
        {
            const int maxAttempts = 3;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return await SyncAttemptAsync(progress, cancellationToken);
                }
                catch (RemoteChangedDuringSyncException ex)
                {
                    LogError($"SyncAsync: remote changed during sync (attempt {attempt}/{maxAttempts}): {ex.Message}");
                    if (attempt >= maxAttempts)
                    {
                        string warning = "تغيّرت نسخة جوجل درايف أثناء المزامنة أكثر من مرة، فأوقفت المزامنة " +
                                         "دون الكتابة فوقها. حاول المزامنة مرة أخرى بعد قليل.";
                        var state = LoadState() ?? new CloudSyncState();
                        SetSyncWarning(state, warning);
                        SaveState(state);
                        return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = warning };
                    }
                    progress?.Report("تغيّرت نسخة جوجل درايف أثناء الفحص — جارٍ إعادة التقييم قبل أي رفع…");
                }
                catch (ClientSecretMissingException ex)
                {
                    return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = ex.Message };
                }
                catch (BackupEncryptionException ex)
                {
                    // كلمة سر تشفير مفقودة/خاطئة: تحذير محفوظ يظهر في
                    // الإعدادات والشارة، لا خطأ عام يبتلعه التلقائي.
                    LogError($"SyncAsync: backup encryption: {ex.Message}");
                    var state = LoadState() ?? new CloudSyncState();
                    SetSyncWarning(state, ex.Message);
                    SaveState(state);
                    return new CloudSyncResult
                        { Status = CloudSyncStatus.Error, Message = ex.Message };
                }
                catch (OperationCanceledException)
                {
                    return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = "تم إلغاء عملية المزامنة." };
                }
                catch (Exception ex)
                {
                    LogError($"SyncAsync: {ex}");
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "حدث خطأ أثناء المزامنة. تأكد من اتصال الإنترنت وحاول مرة أخرى — التفاصيل محفوظة في ملف السجل."
                    };
                }
            }
        }

        private async Task<CloudSyncResult> SyncAttemptAsync(IProgress<string>? progress, CancellationToken cancellationToken)
        {
            if (!IsConnected)
            {
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.NotConnected,
                    Message = "غير متصل بحساب جوجل. اضغط «مزامنة الآن» للاتصال أولاً."
                };
            }

            progress?.Report("جارٍ الاتصال بجوجل درايف…");
            var service = await GetDriveServiceAsync(cancellationToken);
            var state = LoadState() ?? new CloudSyncState();

            progress?.Report("جارٍ التحقق من مجلد المزامنة على درايف…");
            string folderId = await EnsureRemoteFolderAsync(service, state, cancellationToken);
            var remoteFile = await FindRemoteDatabaseAsync(service, state, folderId, cancellationToken);

            string localDbPath = ResolveLiveDbPath();
            bool localExists = File.Exists(localDbPath);

            if (!localExists && remoteFile == null)
            {
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Error,
                    Message = "لم يتم العثور على قاعدة بيانات محلية ولا على نسخة سحابية للمزامنة."
                };
            }

            if (!localExists)
            {
                // لا محلي يُكتب فوقه ولا رفع يُخشى منه: تنزيل مرحّل مباشرة
                return await DownloadAndStageAsync(service, state, remoteFile!, progress, cancellationToken);
            }

            // هوية سلالة القاعدة (إصدار 1.2): إن لم تكن الحالة تعرف هوية بعد،
            // نعتمد هوية القاعدة الحالية أو ننشئها فيها — قبل أخذ اللقطة حتى تحملها
            // النسخة المرفوعة إلى درايف. الاعتماد الأولي ثقة-عند-أول-استخدام (TOFU):
            // الحارس يشتدّ من أول مزامنة ناجحة بعدها، وفحص هوية نسخة درايف المنزّلة
            // أدناه يمنع اعتماد قاعدة غريبة فوق سلالة سحابية قائمة. انظر CHANGES-v1.2-merge.md.
            if (state.DatabaseId == null)
            {
                try
                {
                    state.DatabaseId = TryReadDatabaseIdentity(localDbPath) ?? CreateDatabaseIdentity(localDbPath);
                    SaveState(state);
                }
                catch (Exception identityEx)
                {
                    LogError($"SyncAsync: database identity bootstrap failed: {identityEx.Message}");
                }
            }

            // لقطة محلية متسقة + بصمتها (أبداً من الملف الحي مباشرة)
            progress?.Report("جارٍ تجهيز نسخة محلية آمنة للمقارنة…");
            CleanupStaleSnapshots();
            await Task.Run(() => CreateSnapshot(localDbPath, SnapshotPath), cancellationToken);
            string localHash = ComputeContentFingerprint(SnapshotPath);
            string? localIdentity = null;
            try { localIdentity = TryReadDatabaseIdentity(SnapshotPath); }
            catch (Exception ex) { App.LogException(ex, "ReadDatabaseIdentity"); }
            long? localGeneration = TryReadSyncGeneration(SnapshotPath);

            // نسخة الأصل المشترك: البصمة والجيل من الملف نفسه لا من الحالة،
            // فالحالة قد تكون قديمة أو كتبتها عملية أخرى (درس الحادثة)
            string ancestorError = string.Empty;
            bool ancestorFileUsable = File.Exists(AncestorPath) && ValidateDatabaseFile(AncestorPath, out ancestorError);
            if (File.Exists(AncestorPath) && !ancestorFileUsable)
            {
                LogError($"SyncAsync: ancestor snapshot unusable: {ancestorError}");
            }
            string? ancestorIdentity = ancestorFileUsable ? TryReadDatabaseIdentity(AncestorPath) : null;
            if (ancestorFileUsable
                && !string.IsNullOrEmpty(ancestorIdentity) && !string.IsNullOrEmpty(localIdentity)
                && !string.Equals(ancestorIdentity, localIdentity, StringComparison.Ordinal))
            {
                // أصل من سلالة غريبة لا يصلح مرجعاً للدمج ولا للمقارنة
                LogError("SyncAsync: ancestor identity does not match local lineage; ignoring ancestor.");
                ancestorFileUsable = false;
            }
            string? ancestorHash = ancestorFileUsable
                ? ComputeContentFingerprint(AncestorPath)
                : state.AncestorFingerprint;
            long? ancestorGeneration = ancestorFileUsable ? TryReadSyncGeneration(AncestorPath) : null;
            ancestorGeneration ??= state.LastSyncedGeneration;

            // ---------------------------------------------------------------
            // حارس القاعدة غير المعروفة (إصدار 1.2) — درس حادثة 2026-12-02:
            // المزامنة التلقائية رفعت قاعدة تجريبية فارغة فوق النسخة السحابية
            // الحقيقية لأن «المحلي تغيّر والسحابي لم يتغيّر» بدا لها رفعاً عادياً.
            // بصمة المحتوى وحدها لا تفرّق بين نسخة معدّلة من قاعدتنا وقاعدة غريبة
            // (أي تعديل يغيّر البصمة)، لذلك القرار الحاسم لهوية السلالة (_SyncMeta):
            // قاعدة لا تطابق بصمتها آخر حالة معروفة ولا تحمل هوية السلالة المحفوظة
            // تُرفض — يدوياً وتلقائياً — قبل أي رفع أو دمج.
            // أول مزامنة على الإطلاق (لا توجد حالة سابقة) مستثناة بطبيعتها.
            // ---------------------------------------------------------------
            if (state.LastSyncedLocalHash != null
                && !string.Equals(localHash, state.LastSyncedLocalHash, StringComparison.OrdinalIgnoreCase)
                && (ancestorHash == null
                    || !string.Equals(localHash, ancestorHash, StringComparison.OrdinalIgnoreCase))
                && state.DatabaseId != null
                && !string.Equals(localIdentity, state.DatabaseId, StringComparison.Ordinal))
            {
                string message = "تنبيه: قاعدة البيانات الموجودة على هذا الجهاز ليست نفس القاعدة التي تمت مزامنتها سابقاً مع هذا الحساب، " +
                                 "لذلك رفضت المزامنة حتى لا تُستبدل النسخة السحابية بقاعدة غريبة. لم يتم تغيير أي نسخة. " +
                                 "إذا كنت قد استبدلت القاعدة عمداً وتريد اعتماد الحالية، اقطع الاتصال بحساب جوجل من الصفحة الرئيسية ثم أعد الاتصال والمزامنة.";
                LogError("SyncAsync: refused to sync — local database identity does not match the synced lineage.");
                SetSyncWarning(state, message, WarningKindUnrecognized);
                SaveState(state);
                TryDeleteFile(SnapshotPath);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.UnrecognizedLocalDatabase,
                    Message = message
                };
            }

            // تنزيل مرحّل يطابق نسخة درايف الحالية والمحلي لم يتغير منذ ترحيله:
            // لا قرار جديد يُتخذ، بانتظار إعادة التشغيل فقط. مرجع «لم يتغير»
            // هو لقطة بناء الترحيل إن سُجلت (ناتج دمج من محلي متباعد)،
            // وإلا آخر اتفاق كما في السجلات الأقدم.
            if (remoteFile != null && state.PendingDownload != null
                && !string.IsNullOrEmpty(state.PendingDownload.RemoteMd5)
                && string.Equals(state.PendingDownload.RemoteMd5, remoteFile.Md5Checksum, StringComparison.OrdinalIgnoreCase)
                && string.Equals(localHash,
                    state.PendingDownload.ExpectedLiveFingerprint ?? state.LastSyncedLocalHash,
                    StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(SnapshotPath);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Downloaded,
                    Message = "توجد نسخة أحدث تم تنزيلها بالفعل — أعد تشغيل البرنامج لتطبيقها على قاعدة البيانات."
                };
            }

            if (remoteFile == null)
            {
                // لا ملف سحابي: لا شيء يُمحى بالرفع، لكن UploadAsync يعيد التحقق
                // لحظياً من عدم ظهور ملف أثناء المزامنة قبل الإنشاء
                long newGeneration = NextUploadGeneration(localGeneration, null, ancestorGeneration);
                return await UploadAsync(service, state, folderId, null, localHash, newGeneration, progress, cancellationToken);
            }

            bool localMatchesSynced = string.Equals(localHash, state.LastSyncedLocalHash, StringComparison.OrdinalIgnoreCase);
            bool localMatchesAncestor = ancestorHash != null
                && string.Equals(localHash, ancestorHash, StringComparison.OrdinalIgnoreCase);
            bool remoteMatchesState = state.LastSyncedRemoteMd5 != null
                && string.Equals(state.RemoteFileId, remoteFile.Id, StringComparison.Ordinal)
                && string.Equals(state.LastSyncedRemoteMd5, remoteFile.Md5Checksum, StringComparison.OrdinalIgnoreCase);

            // خمول مثبت بالكامل: المحلي = آخر متفق عليه = الأصل، وبيانات ملف
            // درايف تطابق الحالة، والأجيال مؤسسة — لا قرار رفع أصلاً حتى يُفحص.
            // أي نقص (حالة مفقودة/قديمة، جيل legacy، اختلاف أصل) يسقط إلى
            // تنزيل المحتوى الحالي وتقييم الحارس أدناه، فلا افتراض أن السحابة
            // لم تتغير اعتماداً على الحالة وحدها.
            // صيغة درايف يجب أن تطابق قرار التشفير الحالي أيضًا، وإلا
            // سقطنا لتنزيل المحتوى وإعادة رفعه بالصيغة المطلوبة أدناه
            bool remoteFormatMatches = EncryptionDesired
                ? state.RemoteEncrypted == true &&
                  !state.RemoteEncryptedWithPreviousPassword
                : state.RemoteEncrypted != true;
            if (remoteMatchesState && localMatchesSynced && localMatchesAncestor
                && remoteFormatMatches
                && state.PendingDownload == null
                && state.LastSyncedGeneration != null && localGeneration != null)
            {
                EnsureLiveReservedGeneration(state.LastSyncedGeneration.Value);
                ClearSyncWarning(state);
                state.LastSyncUtc = DateTime.UtcNow;
                SaveState(state);
                TryDeleteFile(SnapshotPath);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.UpToDate,
                    Message = "قاعدة البيانات محدّثة — لا توجد تغييرات للمزامنة."
                };
            }

            // لا رفع أعمى: نزّل محتوى درايف الحالي وقارن بصمته وجيله بالأصل
            // والمحلي عبر الحارس قبل أي قرار — خاصة مسار الحادثة حيث تبدو
            // السحابة «لم تتغير» في الحالة بينما المحلي مختلف عن آخر متفق عليه.
            progress?.Report("جارٍ تنزيل نسخة جوجل درايف الحالية ومقارنتها قبل أي قرار رفع…");
            TryDeleteFile(DownloadTempPath);
            await DownloadFileAsync(service, remoteFile.Id, DownloadTempPath, cancellationToken);

            // المحتوى المنزّل يجب أن يطابق بيانات الملف التي سيُبنى عليها القرار
            if (!string.IsNullOrEmpty(remoteFile.Md5Checksum)
                && !string.Equals(ComputeFileMd5(DownloadTempPath), remoteFile.Md5Checksum, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(DownloadTempPath);
                throw new RemoteChangedDuringSyncException(
                    "محتوى الملف المنزّل لا يطابق md5Checksum المعلن — تغيّرت السحابة أثناء التنزيل.");
            }

            // فك التشفير بعد فحص MD5 الخام وقبل أي فحص محتوى؛ كلمة
            // خاطئة/مفقودة ترمي فيلتقطها SyncCore بتحذير محفوظ.
            bool remoteEncrypted;
            bool remoteUsedPreviousPassword;
            try
            {
                remoteEncrypted = DecryptDownloadedIfEncrypted(
                    DownloadTempPath, out remoteUsedPreviousPassword);
            }
            catch
            {
                TryDeleteFile(DownloadTempPath);
                TryDeleteFile(SnapshotPath);
                throw;
            }
            state.RemoteEncrypted = remoteEncrypted;
            state.RemoteEncryptedWithPreviousPassword = remoteUsedPreviousPassword;

            if (!ValidateDatabaseFile(DownloadTempPath, out string remoteError))
            {
                TryDeleteFile(DownloadTempPath);
                TryDeleteFile(SnapshotPath);
                string warning = "نسخة قاعدة البيانات على جوجل درايف غير سليمة، فأوقفت المزامنة ولم تُستبدل أي نسخة. " +
                                 "راجع نسخة درايف يدوياً قبل أي مزامنة قادمة.";
                LogError($"SyncAsync: downloaded cloud copy failed validation: {remoteError}");
                SetSyncWarning(state, warning);
                SaveState(state);
                return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = warning };
            }

            string remoteHash = ComputeContentFingerprint(DownloadTempPath);
            long? remoteGeneration = TryReadSyncGeneration(DownloadTempPath);
            string? remoteIdentity = TryReadDatabaseIdentity(DownloadTempPath);

            // هوية سلالة نسخة درايف نفسها: محلي غريب عن سلالة السحابة يُرفض حتى
            // لو كانت الحالة المحلية مفقودة (بعد قطع وإعادة اتصال مثلاً) — إلا
            // إن تطابق المحتوى بالبصمة فلا خطر كتابة ويُعاد تأسيس الحالة أدناه.
            if (!string.IsNullOrEmpty(remoteIdentity) && !string.IsNullOrEmpty(localIdentity)
                && !string.Equals(remoteIdentity, localIdentity, StringComparison.Ordinal)
                && !string.Equals(remoteHash, localHash, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(DownloadTempPath);
                TryDeleteFile(SnapshotPath);
                string message = "تنبيه: قاعدة البيانات الموجودة على هذا الجهاز ليست من سلالة النسخة الموجودة على جوجل درايف، " +
                                 "لذلك رفضت المزامنة حتى لا تُستبدل نسخة درايف بقاعدة غريبة. لم يتم تغيير أي نسخة. " +
                                 "إذا كنت قد استبدلت القاعدة عمداً وتريد اعتماد الحالية، اقطع الاتصال بحساب جوجل من الصفحة الرئيسية ثم أعد الاتصال والمزامنة.";
                LogError("SyncAsync: refused to sync — local database identity does not match the cloud lineage.");
                SetSyncWarning(state, message, WarningKindUnrecognized);
                SaveState(state);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.UnrecognizedLocalDatabase,
                    Message = message
                };
            }

            // حارس مخطط (شرط سند 2069): جهاز أقدم لا يزامن ضد
            // سحابة بمخطط أحدث — لا رفع ولا تنزيل ولا دمج — حتى
            // لا يعدّل بلا تدقيق ولا يمحو جداول لا يعرفها إصداره.
            // المحلي الأحدث مخططًا مسار ترقية مسموح.
            var schemaGuard = SyncSchemaGuard.EvaluateFiles(
                SnapshotPath, DownloadTempPath);
            if (!schemaGuard.Allowed)
            {
                TryDeleteFile(DownloadTempPath);
                TryDeleteFile(SnapshotPath);
                LogError("SyncAsync: refused to sync — remote schema is newer " +
                         $"than local ({string.Join(",", schemaGuard.RemoteOnlyMigrations)}).");
                SetSyncWarning(state, schemaGuard.Message, WarningKindUnrecognized);
                SaveState(state);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.UnrecognizedLocalDatabase,
                    Message = schemaGuard.Message
                };
            }

            // تغيّر بصمة المحلي عن الأصل قد يكون ترحيل مخطط عند أول فتح
            // بعد تحديث البرنامج لا تغيير بيانات: المقارنة الدلالية تميّز،
            // فلا يبدو الطرفان متغيرين كلما تقدّمت السحابة بقيود خارجية.
            bool localDataUnchanged = localMatchesAncestor
                || (ancestorFileUsable
                    && !SyncDataComparison.HasUserDataChanges(AncestorPath, SnapshotPath));

            bool localMissingAncestorRows = false;
            if (ancestorFileUsable && !localMatchesAncestor)
            {
                try
                {
                    localMissingAncestorRows = SyncUploadGuard.HasMissingAncestorRows(AncestorPath, SnapshotPath);
                }
                catch (Exception ex)
                {
                    // فشل الفحص لا يفتح باب الرفع الأعمى وحده: البصمات والأجيال
                    // ما زالت تحسم، والفشل يُسجَّل للمراجعة
                    LogError($"SyncAsync: HasMissingAncestorRows failed: {ex.Message}");
                }
            }

            // RemoteKnown=true لأن محتوى السحابة الحالي نُزّل وفُحص سلامته وبصمته
            // في هذه المحاولة نفسها — لا اعتماد على حالة محفوظة قد تكون قديمة.
            // الحالة المفقودة/القديمة لا تبرر رفعاً عند الحارس أصلاً: بلا أصل
            // معروف ومحلي مختلف عن آخر متفق عليه يكون القرار تعارضاً لا رفعاً.
            var guardInput = new SyncGuardInput
            {
                LocalHash = localHash,
                RemoteHash = remoteHash,
                AncestorHash = ancestorHash,
                LastSyncedLocalHash = state.LastSyncedLocalHash,
                LocalGeneration = localGeneration,
                RemoteGeneration = remoteGeneration,
                AncestorGeneration = ancestorGeneration,
                RemoteKnown = true,
                LocalMissingAncestorRows = localMissingAncestorRows,
                LocalDataUnchangedSinceAncestor = localDataUnchanged
            };
            var (decision, reason) = SyncUploadGuard.Evaluate(guardInput);
            LogApply($"guard decision={decision} localGen={localGeneration} remoteGen={remoteGeneration} " +
                     $"ancestorGen={ancestorGeneration} missingAncestorRows={localMissingAncestorRows} reason={reason}");

            switch (decision)
            {
                case SyncGuardDecision.AllowUpload:
                {
                    TryDeleteFile(DownloadTempPath);
                    long newGeneration = NextUploadGeneration(localGeneration, remoteGeneration, ancestorGeneration);
                    return await UploadAsync(service, state, folderId, remoteFile, localHash, newGeneration, progress, cancellationToken);
                }

                case SyncGuardDecision.UpToDate:
                {
                    // المحتوى متطابق لكن صيغة درايف لا تطابق قرار
                    // التشفير (فُعّل/عُطّل للتو): إعادة رفع اللقطة
                    // نفسها بالصيغة المطلوبة وبنفس الجيل، فلا يبدو
                    // لجهاز آخر أن المحتوى تقدّم.
                    if (remoteEncrypted != EncryptionDesired ||
                        (EncryptionDesired && remoteUsedPreviousPassword))
                    {
                        TryDeleteFile(DownloadTempPath);
                        long reformatGeneration = remoteGeneration
                            ?? NextUploadGeneration(localGeneration, null, ancestorGeneration);
                        return await UploadAsync(service, state, folderId, remoteFile,
                            localHash, reformatGeneration, progress, cancellationToken,
                            bootstrapOnly: true,
                            stampGenerationOverride: remoteGeneration,
                            successMessage: EncryptionDesired
                                ? "قاعدة البيانات محدّثة — وتم تشفير نسخة Google Drive بكلمة سرك."
                                : "قاعدة البيانات محدّثة — وأُعيد رفع نسخة Google Drive دون تشفير كما اخترت في صفحة النسخ الاحتياطي.");
                    }

                    // تطابق مثبت بالبصمة: إعادة تأسيس الحالة والأصل على النسخة
                    // المتطابقة (يشمل حالة مفقودة أو ما بعد قطع وإعادة اتصال)
                    if (remoteGeneration == null)
                    {
                        // تأسيس جيل legacy آمن عند تطابق مثبت: رفع اللقطة نفسها
                        // مختومة بجيل حتى تحمي الأجيال الرفع القادم. المحتوى لا
                        // يتغير (بصمة _SyncMeta مستبعدة)، والنتيجة «محدّثة».
                        TryDeleteFile(DownloadTempPath);
                        long bootstrapGeneration = NextUploadGeneration(localGeneration, null, ancestorGeneration);
                        return await UploadAsync(service, state, folderId, remoteFile, localHash,
                            bootstrapGeneration, progress, cancellationToken, bootstrapOnly: true);
                    }

                    state.RemoteFileId = remoteFile.Id;
                    state.RemoteFolderId = folderId;
                    state.LastSyncedLocalHash = localHash;
                    state.LastSyncedRemoteMd5 = remoteFile.Md5Checksum;
                    state.LastSyncedRemoteModifiedTime = remoteFile.ModifiedTime?.ToString("o");
                    state.LastSyncUtc = DateTime.UtcNow;
                    state.LastDirection = "UpToDate";
                    state.PendingDownload = null;
                    state.LastSyncedGeneration = remoteGeneration;
                    if (!string.IsNullOrEmpty(localIdentity))
                    {
                        state.DatabaseId = localIdentity;
                    }
                    else if (!string.IsNullOrEmpty(remoteIdentity))
                    {
                        state.DatabaseId = remoteIdentity;
                    }
                    ClearSyncWarning(state);
                    // الأصل من نسخة درايف المنزّلة حتى يحمل جيل السحابة الحالي
                    RefreshAncestor(DownloadTempPath, remoteHash, state);
                    SaveState(state);
                    TryDeleteFile(DownloadTempPath);
                    TryDeleteFile(SnapshotPath);
                    EnsureLiveReservedGeneration(remoteGeneration.Value);
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.UpToDate,
                        Message = "قاعدة البيانات محدّثة — لا توجد تغييرات للمزامنة."
                    };
                }

                case SyncGuardDecision.DownloadRemote:
                {
                    TryDeleteFile(DownloadTempPath);
                    TryDeleteFile(SnapshotPath);
                    // تنزيل تلقائي آمن: نسخة أمان محلية تُؤخذ عند التطبيق
                    // قبل الاستبدال، والرسالة تسمّي الجيل الجديد باختصار.
                    return await DownloadAndStageAsync(service, state, remoteFile, progress, cancellationToken,
                        expectedLiveFingerprint: localHash,
                        successMessage: remoteGeneration != null
                            ? $"تم تحديث البيانات من جوجل درايف إلى جيل {remoteGeneration} — أعد تشغيل البرنامج لتطبيقها."
                            : null);
                }

                case SyncGuardDecision.MergeOrConflict:
                {
                    TryDeleteFile(DownloadTempPath);
                    if (ancestorFileUsable)
                    {
                        return await MergeAndSyncAsync(service, state, folderId, remoteFile,
                            localGeneration, remoteGeneration, ancestorGeneration, progress, cancellationToken);
                    }

                    TryDeleteFile(SnapshotPath);
                    return await HandleConflictAsync(service, state, remoteFile, progress, cancellationToken,
                        warningMessage: "تغيّرت النسخة المحلية ونسخة جوجل درايف معاً ولا توجد نسخة أصل مشترك صالحة " +
                                        "للدمج التلقائي، فلم تُستبدل أي نسخة وحُفظت نسخة درايف كملف تعارض لمراجعتها يدوياً. " + reason);
                }

                case SyncGuardDecision.BlockRemoteNewer:
                default:
                {
                    // منع مطلق للكتابة فوق السحابة، مع تحذير محفوظ وتوجيه آمن:
                    // المحلي هو الأصل القديم نفسه => تنزيل مرحّل لا يفقد شغلاً،
                    // وإن اختلف الاثنان عن الأصل => تعارض محفوظ للمراجعة/الدمج.
                    // أي قرار غير معروف مستقبلاً يسقط هنا احتياطاً (fail-closed).
                    TryDeleteFile(DownloadTempPath);
                    // اللقطة تبقى: الدمج الثلاثي يحتاجها إن تغيّر الطرفان
                    string warning = "تحذير: نسخة جوجل درايف أحدث من نسخة هذا الجهاز أو تحتوي قيوداً غير موجودة محلياً، " +
                                     "لذلك لم تُستبدل نسخة درايف بالنسخة المحلية. " + reason;
                    LogError($"SyncAsync: upload blocked by guard (remote newer): {reason}");

                    if (localDataUnchanged)
                    {
                        TryDeleteFile(SnapshotPath);
                        return await DownloadAndStageAsync(service, state, remoteFile, progress, cancellationToken,
                            expectedLiveFingerprint: localHash,
                            warningMessage: warning + " تم تنزيل النسخة الأحدث وتجهيزها — أعد تشغيل البرنامج لتطبيقها.");
                    }

                    // الطرفان تغيّرا فعليًا والسحابة أحدث جيلًا: الدمج
                    // الثلاثي تلقائيًا أولًا — لا تعارض يدوي إلا إن تعذّر
                    // الدمج أو تعارضت نفس القيود (يعالجه MergeAndSyncAsync).
                    if (ancestorFileUsable)
                    {
                        return await MergeAndSyncAsync(service, state, folderId, remoteFile,
                            localGeneration, remoteGeneration, ancestorGeneration, progress, cancellationToken);
                    }

                    TryDeleteFile(SnapshotPath);
                    return await HandleConflictAsync(service, state, remoteFile, progress, cancellationToken,
                        warningMessage: warning + " وحُفظت نسخة درايف كملف تعارض. لحسمها من داخل البرنامج: " +
                                        "من صفحة النسخ الاحتياطي ← بطاقة المزامنة اختر «اعتماد نسخة السحابة» أو «اعتماد النسخة المحلية».",
                        blockedRemoteNewer: true);
                }
            }
        }

        private async Task<CloudSyncResult> UploadAsync(
            DriveService service, CloudSyncState state, string folderId, DriveFile? remoteFile,
            string localHash, long newGeneration, IProgress<string>? progress, CancellationToken cancellationToken,
            bool bootstrapOnly = false, long? stampGenerationOverride = null,
            string? successMessage = null)
        {
            // جيل الختم: الجديد عادة، أو جيل درايف نفسه عند إعادة
            // رفع المحتوى ذاته بصيغة تشفير مختلفة فقط.
            long stampGeneration = stampGenerationOverride ?? newGeneration;
            progress?.Report(bootstrapOnly
                ? "جارٍ تأسيس جيل المزامنة في نسخة جوجل درايف…"
                : "جارٍ رفع قاعدة البيانات إلى جوجل درايف…");

            // إعادة فحص لحظية قبل الرفع: مقارنة بيانات ملف درايف الآن بما بُني
            // عليه قرار الحارس (id/md5Checksum/modifiedTime/headRevisionId).
            // فحص MD5 مقابل sync-state وحده لا يكفي — هو سبب حادثة 2026-12-13 —
            // لأن الحالة قد تكون قديمة أو كتبتها عملية أخرى. أي تغيّر يرمي
            // RemoteChangedDuringSyncException فيُعاد التقييم كاملاً ولا يُرفع شيء.
            if (remoteFile != null)
            {
                await VerifyRemoteUnchangedAsync(service, RemoteFileBasis.From(remoteFile), cancellationToken);
            }
            else
            {
                // القرار كان إنشاء ملف جديد: تأكد لحظياً أنه لم يظهر ملف أثناء المزامنة
                var appeared = await FindRemoteDatabaseAsync(service, state, folderId, cancellationToken);
                if (appeared != null)
                {
                    throw new RemoteChangedDuringSyncException(
                        "ظهر ملف قاعدة بيانات على درايف أثناء المزامنة بعد أن كان القرار إنشاء ملف جديد.");
                }
            }

            // ختم الجيل الجديد على اللقطة المرفوعة فقط قبل الرفع، لا على الحي:
            // _SyncMeta مستبعد من بصمة المحتوى فلا تتغير البصمة، وإن فشل الرفع
            // لا يبقى في الحي جيل كاذب. الحي يُختم بالجيل المحجوز التالي بعد
            // نجاح الرفع فقط (انظر مخطط الأجيال أعلى SyncCoreAsync).
            StampSyncGeneration(SnapshotPath, stampGeneration);
            string? snapshotIdentity = TryReadDatabaseIdentity(SnapshotPath);
            if (string.IsNullOrEmpty(snapshotIdentity) && !string.IsNullOrEmpty(state.DatabaseId))
            {
                WriteSyncMetaValue(SnapshotPath, IdentityKey, state.DatabaseId);
                snapshotIdentity = state.DatabaseId;
            }

            var uploaded = await UploadFileToDriveAsync(service, folderId, remoteFile, SnapshotPath, cancellationToken);

            state.RemoteFileId = uploaded.Id;
            state.RemoteFolderId = folderId;
            state.LastSyncedLocalHash = localHash;
            state.LastSyncedRemoteMd5 = uploaded.Md5Checksum;
            state.LastSyncedRemoteModifiedTime = uploaded.ModifiedTime?.ToString("o");
            state.LastSyncUtc = DateTime.UtcNow;
            state.LastDirection = bootstrapOnly ? "UpToDate" : "Upload";
            state.PendingDownload = null;
            state.LastSyncedGeneration = stampGeneration;
            state.RemoteEncrypted = EncryptionDesired;
            state.RemoteEncryptedWithPreviousPassword = false;
            if (!string.IsNullOrEmpty(snapshotIdentity))
            {
                state.DatabaseId = snapshotIdentity;
            }
            ClearSyncWarning(state);

            // الرفع الناجح لحظة اتفاق: المحلي صار هو السحابي — تقدّم بالأصل
            // المشترك من اللقطة المختومة نفسها حتى يحمل الأصل جيل الاتفاق
            RefreshAncestor(SnapshotPath, localHash, state);
            SaveState(state);

            TryDeleteFile(SnapshotPath);

            // حجز الجيل التالي في الحي بعد نجاح الرفع فقط، حتى تكون تعديلاته
            // القادمة (حذفاً مشروعاً ضمناً) سليلة مؤكدة بجيل أكبر من السحابة
            EnsureLiveReservedGeneration(stampGeneration);

            return new CloudSyncResult
            {
                Status = bootstrapOnly ? CloudSyncStatus.UpToDate : CloudSyncStatus.Uploaded,
                Message = successMessage ?? (bootstrapOnly
                    ? "قاعدة البيانات محدّثة — وتم تأسيس جيل المزامنة في نسخة جوجل درايف لحماية الرفع القادم."
                    : "تم رفع قاعدة البيانات إلى جوجل درايف بنجاح.")
            };
        }

        /// <summary>
        /// رفع ملف قاعدة بيانات إلى درايف (تحديث الملف الموجود أو إنشاء جديد داخل مجلد
        /// المزامنة) وإرجاع بياناته — دون لمس حالة المزامنة؛ يقرر المستدعي دلالات الحالة.
        /// </summary>
        private static async Task<DriveFile> UploadFileToDriveAsync(
            DriveService service, string folderId, DriveFile? remoteFile,
            string filePath, CancellationToken cancellationToken)
        {
            // تشفير مفعَّل: يُرفع مشفرًا من ملف مؤقت ويُحذف بعده؛
            // كلمة سر مفقودة ترمي قبل أي رفع (لا صريح بديل أبدًا).
            string? encryptionPassword = BackupEncryptionPolicy.PasswordForNewBackup();
            string uploadPath = filePath;
            string? encryptedTemp = null;
            if (encryptionPassword != null)
            {
                encryptedTemp = Path.Combine(TripleAFolder,
                    $"upload-encrypted-{Environment.ProcessId}.enc");
                await Task.Run(() => BackupFileEncryption.EncryptFile(
                    filePath, encryptedTemp, encryptionPassword), cancellationToken);
                uploadPath = encryptedTemp;
            }

            try
            {
            var metadata = new DriveFile
            {
                Name = RemoteDatabaseName,
                MimeType = "application/octet-stream"
            };

            DriveFile uploaded;
            await using (var stream = new FileStream(uploadPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (remoteFile != null)
                {
                    var request = service.Files.Update(metadata, remoteFile.Id, stream, metadata.MimeType);
                    request.Fields = "id,md5Checksum,modifiedTime,headRevisionId";
                    var uploadProgress = await request.UploadAsync(cancellationToken);
                    if (uploadProgress.Status != UploadStatus.Completed)
                    {
                        throw new InvalidOperationException($"فشل الرفع: {uploadProgress.Exception?.Message ?? uploadProgress.Status.ToString()}");
                    }
                    uploaded = request.ResponseBody;
                }
                else
                {
                    metadata.Parents = new List<string> { folderId };
                    var request = service.Files.Create(metadata, stream, metadata.MimeType);
                    request.Fields = "id,md5Checksum,modifiedTime,headRevisionId";
                    var uploadProgress = await request.UploadAsync(cancellationToken);
                    if (uploadProgress.Status != UploadStatus.Completed)
                    {
                        throw new InvalidOperationException($"فشل الرفع: {uploadProgress.Exception?.Message ?? uploadProgress.Status.ToString()}");
                    }
                    uploaded = request.ResponseBody;
                }
            }

            // في حالات نادرة لا يرجع md5Checksum مع الرد — جلبه بطلب منفصل
            if (string.IsNullOrEmpty(uploaded.Md5Checksum))
            {
                var getRequest = service.Files.Get(uploaded.Id);
                getRequest.Fields = "id,md5Checksum,modifiedTime,headRevisionId";
                uploaded = await getRequest.ExecuteAsync(cancellationToken);
            }

            return uploaded;
            }
            finally
            {
                if (encryptedTemp != null)
                    TryDeleteFile(encryptedTemp);
            }
        }

        /// <summary>
        /// تقدّم بنسخة الأصل المشترك (ancestor.db) إلى نسخة من قاعدة متفق عليها،
        /// وتسجيل بصمتها في الحالة. أفضل جهد: فشل النسخ لا يُفشل المزامنة نفسها —
        /// غياب الأصل يعني فقط الرجوع لسلوك التعارض عند أول تغيّر مزدوج قادم.
        /// </summary>
        private static void RefreshAncestor(string agreedDbPath, string agreedFingerprint, CloudSyncState state)
        {
            try
            {
                SyncAtomicFile.Copy(agreedDbPath, AncestorPath,
                    deleteDestinationSidecars: true);
                state.AncestorFingerprint = agreedFingerprint;
            }
            catch (Exception ex)
            {
                LogError($"RefreshAncestor: {ex.Message}");
            }
        }

        /// <summary>
        /// تسجيل تنزيل مرحّل ببصمته وسلالته وجيله كما هي في الملف نفسه لحظة
        /// الترحيل، حتى يتحقق منها التطبيق عند بدء التشغيل قبل أي استبدال.
        /// </summary>
        private static PendingDownloadInfo RecordStagedDownload(
            CloudSyncState state, string? remoteFileId, string? remoteMd5,
            string? remoteModifiedTime, bool explicitAdopt = false,
            string? expectedLiveFingerprint = null)
        {
            // نسخة سحابية قديمة بلا هوية سلالة: تُختم بهوية الاتفاق المعروفة، أو
            // بهوية جديدة عند أول تنزيل على جهاز بلا قاعدة، قبل حساب البصمة —
            // وإلا حُجرت عند التطبيق لسلالة غير قابلة للتحقق ودخلت المزامنة حلقة
            string? identity = TryReadDatabaseIdentity(PendingDownloadPath);
            if (string.IsNullOrWhiteSpace(identity))
            {
                identity = !string.IsNullOrWhiteSpace(state.DatabaseId)
                    ? state.DatabaseId
                    : Guid.NewGuid().ToString("D");
                WriteSyncMetaValue(PendingDownloadPath, IdentityKey, identity);
            }

            return new PendingDownloadInfo
            {
                RemoteFileId = remoteFileId,
                RemoteMd5 = remoteMd5,
                RemoteModifiedTime = remoteModifiedTime,
                StagedFileHash = ComputeSha256(PendingDownloadPath),
                DatabaseId = identity,
                ContentFingerprint = ComputeContentFingerprint(PendingDownloadPath),
                ExpectedLiveFingerprint = expectedLiveFingerprint,
                Generation = TryReadSyncGeneration(PendingDownloadPath),
                ExplicitAdopt = explicitAdopt,
                StagedUtc = DateTime.UtcNow
            };
        }

        /// <summary>
        /// قرار حارس المخطط لمساري الاعتماد اليدوي (محلي/سحابة)
        /// وكل تنزيل مرحّل: null = مسموح، غيره رفض صريح.
        /// </summary>
        internal static CloudSyncResult? SchemaGuardRefusal(
            string localDbPath, string remoteDbPath)
        {
            var guard = SyncSchemaGuard.EvaluateFiles(
                localDbPath, remoteDbPath);
            return guard.Allowed ? null : new CloudSyncResult
            {
                Status = CloudSyncStatus.UnrecognizedLocalDatabase,
                Message = guard.Message
            };
        }

        /// <summary>حارس اعتماد النسخة المحلية فوق السحابة.</summary>
        internal static CloudSyncResult? AdoptLocalSchemaRefusal(
            string localDbPath, string cloudDbPath) =>
            SchemaGuardRefusal(localDbPath, cloudDbPath);

        /// <summary>حارس اعتماد/ترحيل نسخة سحابة منزّلة.</summary>
        internal static CloudSyncResult? DownloadStageSchemaRefusal(
            string localDbPath, string downloadedDbPath) =>
            SchemaGuardRefusal(localDbPath, downloadedDbPath);

        private async Task<CloudSyncResult> DownloadAndStageAsync(
            DriveService service, CloudSyncState state, DriveFile remoteFile,
            IProgress<string>? progress, CancellationToken cancellationToken,
            string? warningMessage = null, string? successMessage = null,
            bool explicitAdopt = false, string? expectedLiveFingerprint = null)
        {
            progress?.Report("جارٍ تنزيل النسخة الأحدث من جوجل درايف…");

            TryDeleteFile(DownloadTempPath);
            await DownloadFileAsync(service, remoteFile.Id, DownloadTempPath, cancellationToken);

            // المحتوى المنزّل يجب أن يطابق بيانات الملف التي بُني عليها القرار؛
            // اختلافه يعني أن السحابة تغيّرت أثناء التنزيل فيُعاد التقييم كاملاً
            if (!string.IsNullOrEmpty(remoteFile.Md5Checksum)
                && !string.Equals(ComputeFileMd5(DownloadTempPath), remoteFile.Md5Checksum, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(DownloadTempPath);
                throw new RemoteChangedDuringSyncException(
                    "محتوى الملف المنزّل لا يطابق md5Checksum المعلن — تغيّرت السحابة أثناء التنزيل.");
            }

            // فك التشفير بعد فحص MD5 الخام؛ المرحّل المحلي صريح
            // ليُطبق عند بدء التشغيل دون طلب كلمة سر.
            bool wasEncrypted;
            bool usedPreviousPassword;
            try
            {
                wasEncrypted = DecryptDownloadedIfEncrypted(
                    DownloadTempPath, out usedPreviousPassword);
            }
            catch
            {
                TryDeleteFile(DownloadTempPath);
                throw;
            }
            state.RemoteEncrypted = wasEncrypted;
            state.RemoteEncryptedWithPreviousPassword = usedPreviousPassword;

            // التحقق قبل لمس أي شيء: ترويسة SQLite + فحص سلامة كامل
            if (!ValidateDatabaseFile(DownloadTempPath, out string validationError))
            {
                TryDeleteFile(DownloadTempPath);
                LogError($"DownloadAndStage: downloaded file failed validation: {validationError}");
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Error,
                    Message = "النسخة التي تم تنزيلها من السحابة غير سليمة، ولم يتم تغيير قاعدة البيانات المحلية."
                };
            }

            // حارس مخطط: لا تُرحَّل سحابة أحدث مخططًا من قاعدة
            // هذا الجهاز حتى باعتماد يدوي صريح — حدّث البرنامج
            // أولًا. (المسار العادي يفحص أبكر؛ هذا سدّ لاعتماد
            // السحابة وكل تنزيل مرحّل.)
            string liveDbPath = ResolveLiveDbPath();
            if (File.Exists(liveDbPath))
            {
                var stageRefusal = DownloadStageSchemaRefusal(
                    liveDbPath, DownloadTempPath);
                if (stageRefusal != null)
                {
                    TryDeleteFile(DownloadTempPath);
                    SetSyncWarning(state, stageRefusal.Message,
                        WarningKindUnrecognized);
                    SaveState(state);
                    return stageRefusal;
                }
            }

            // الترحيل فقط — الاستبدال الفعلي عند بدء التشغيل التالي (قبل فتح أي DbContext)،
            // وجيل السحابة وهويتها ينتقلان مع الملف المرحّل نفسه
            SyncAtomicFile.Copy(DownloadTempPath, PendingDownloadPath,
                deleteDestinationSidecars: true);
            TryDeleteFile(DownloadTempPath);

            state.RemoteFileId = remoteFile.Id;
            state.PendingDownload = RecordStagedDownload(
                state, remoteFile.Id, remoteFile.Md5Checksum, remoteFile.ModifiedTime?.ToString("o"),
                explicitAdopt, expectedLiveFingerprint);
            // تنزيل نظيف يمسح التحذير؛ تنزيل بعد منع رفع (سحابة أحدث) يُبقي
            // التحذير محفوظاً ظاهراً حتى تطبق النسخة وتتم مزامنة نظيفة
            if (!string.IsNullOrEmpty(warningMessage))
            {
                // المستدعي الوحيد برسالة تحذير هنا هو منع الرفع فوق سحابة أحدث
                SetSyncWarning(state, warningMessage, WarningKindBlockedRemoteNewer);
            }
            else
            {
                ClearSyncWarning(state);
            }
            SaveState(state);
            LogApply($"staged download from Drive: fileId={remoteFile.Id}, md5={remoteFile.Md5Checksum}");

            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Downloaded,
                Message = !string.IsNullOrEmpty(warningMessage)
                    ? warningMessage
                    : successMessage
                      ?? "تم تنزيل نسخة أحدث من السحابة. أعد تشغيل البرنامج لتطبيقها على قاعدة البيانات."
            };
        }

        private async Task<CloudSyncResult> HandleConflictAsync(
            DriveService service, CloudSyncState state, DriveFile remoteFile,
            IProgress<string>? progress, CancellationToken cancellationToken,
            string? warningMessage = null, bool blockedRemoteNewer = false)
        {
            progress?.Report("تم اكتشاف تعارض بين النسختين — جارٍ حفظ النسخة السحابية كنسخة تعارض…");

            Directory.CreateDirectory(ConflictsFolder);
            string conflictPath = Path.Combine(ConflictsFolder, $"database_conflict_{DateTime.Now:yyyyMMdd_HHmm}.db");

            await DownloadFileAsync(service, remoteFile.Id, conflictPath, cancellationToken);

            // نسخة التعارض تبقى كما هي على درايف: مشفرة إن كانت
            // مشفرة (بامتداد .db.enc صادق) فلا نضيف صريحًا جديدًا
            // لمجلد التعارضات، واستعادتها من نافذة النسخ تطلب كلمة السر.
            bool conflictEncrypted = BackupFileEncryption.IsEncryptedFile(conflictPath);
            state.RemoteEncrypted = conflictEncrypted;
            if (conflictEncrypted)
            {
                string encryptedConflictPath =
                    BackupFileEncryption.EncryptedPathFor(conflictPath);
                File.Move(conflictPath, encryptedConflictPath, overwrite: true);
                conflictPath = encryptedConflictPath;
            }

            string message = !string.IsNullOrEmpty(warningMessage)
                ? warningMessage
                : "يوجد تعارض: تغيّرت قاعدة البيانات على هذا الجهاز وعلى السحابة منذ آخر مزامنة. " +
                  "لم يتم استبدال أي نسخة. تم حفظ النسخة السحابية كملف تعارض لمراجعتها يدوياً.";

            if (conflictEncrypted)
                message += " نسخة التعارض مشفرة بكلمة سر النسخ (‎.db.enc‎) — " +
                           "استعادتها من نافذة النسخ الاحتياطي تطلب كلمة السر.";
            state.LastConflictUtc = DateTime.UtcNow;
            state.LastConflictFilePath = conflictPath;
            // التحذير محفوظ في الحالة حتى لا تبتلعه المزامنة التلقائية الصامتة؛
            // يظهر في بطاقة المزامنة بصفحة النسخ الاحتياطي ويُمسح عند مزامنة نظيفة قادمة
            SetSyncWarning(state, message,
                blockedRemoteNewer ? WarningKindBlockedRemoteNewer : WarningKindConflict);
            SaveState(state);

            return new CloudSyncResult
            {
                Status = blockedRemoteNewer ? CloudSyncStatus.BlockedRemoteNewer : CloudSyncStatus.Conflict,
                Message = message,
                ConflictFilePath = conflictPath
            };
        }

        /// <summary>
        /// الدمج الثلاثي (إصدار 1.2): النسختان تغيّرتا معاً وتوجد نسخة أصل مشترك سليمة.
        /// ننزّل السحابية، ندمج (الأصل، لقطة المحلي، السحابية) بمحرك ThreeWayMergeService،
        /// نرفع الناتج إلى درايف، ونُرحّله محلياً بنفس آلية التنزيل المُرحّل ليُطبق عند
        /// إعادة التشغيل التالية. نسخة الأصل لا تتقدم هنا — تتقدم فقط عندما يُطبق
        /// الناتج فعلياً عند بدء التشغيل (ApplyPendingDownloadAtStartup)، لأن المحلي
        /// الحي لم يصبح الناتج بعد.
        /// </summary>
        private async Task<CloudSyncResult> MergeAndSyncAsync(
            DriveService service, CloudSyncState state, string folderId, DriveFile remoteFile,
            long? localGeneration, long? remoteGeneration, long? ancestorGeneration,
            IProgress<string>? progress, CancellationToken cancellationToken)
        {
            progress?.Report("جارٍ مزامنة بيانات هذا الجهاز مع السحابة…");

            try
            {
                TryDeleteFile(DownloadTempPath);
                await DownloadFileAsync(service, remoteFile.Id, DownloadTempPath, cancellationToken);

                // الدمج يجب أن يبنى على محتوى السحابة الذي قيّمه الحارس نفسه؛
                // اختلاف MD5 يعني تغيّراً أثناء التنزيل فيُعاد التقييم كاملاً
                if (!string.IsNullOrEmpty(remoteFile.Md5Checksum)
                    && !string.Equals(ComputeFileMd5(DownloadTempPath), remoteFile.Md5Checksum, StringComparison.OrdinalIgnoreCase))
                {
                    throw new RemoteChangedDuringSyncException(
                        "محتوى الملف المنزّل للدمج لا يطابق md5Checksum المعلن — تغيّرت السحابة أثناء التنزيل.");
                }

                // فك بعد فحص MD5 الخام وقبل الدمج؛ كلمة خاطئة ترمي
                // فيلتقطها SyncCore بتحذير محفوظ دون مساس بأي نسخة.
                DecryptDownloadedIfEncrypted(DownloadTempPath);

                if (!ValidateDatabaseFile(DownloadTempPath, out string cloudError))
                {
                    LogError($"MergeAndSync: downloaded cloud copy failed validation: {cloudError}");
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "النسخة التي تم تنزيلها من السحابة غير سليمة، ولم يتم تغيير أي نسخة."
                    };
                }

                var mergeService = new ThreeWayMergeService();
                MergeResult mergeResult;
                try
                {
                    mergeResult = await Task.Run(
                        () => mergeService.Merge(AncestorPath, SnapshotPath, DownloadTempPath, MergeOutputPath),
                        cancellationToken);
                }
                catch (MergeRefusedException refused)
                {
                    // رفض صريح من محرك الدمج: لا رفع ولا ترحيل. يُحفظ ملف
                    // تعارض ويُحسم من أزرار بطاقة المزامنة داخل البرنامج،
                    // لا بأوامر خارجية.
                    LogError($"MergeAndSync: merge refused: {refused.Message}");
                    return await HandleConflictAsync(service, state, remoteFile, progress, cancellationToken,
                        warningMessage: "تعذّر الدمج التلقائي: " + refused.Message +
                                        " لم تُستبدل أي نسخة. لحسمها من داخل البرنامج: من صفحة النسخ الاحتياطي ← بطاقة المزامنة " +
                                        "اختر «اعتماد نسخة السحابة» أو «اعتماد النسخة المحلية».");
                }
                foreach (string mergeWarning in mergeResult.Warnings)
                {
                    LogApply($"merge warning: {mergeWarning}");
                }

                // ناتج غير سليم لا يُرفع ولا يُرحَّل أبداً — لا تُمس أي نسخة حية
                string mergedError = string.Empty;
                if (!mergeResult.IntegrityOk || mergeResult.ForeignKeyViolations > 0
                    || !ValidateDatabaseFile(MergeOutputPath, out mergedError))
                {
                    LogError($"MergeAndSync: merge output rejected (integrityOk={mergeResult.IntegrityOk}, " +
                             $"fkViolations={mergeResult.ForeignKeyViolations}, validation={mergedError})");
                    return await HandleConflictAsync(service, state, remoteFile, progress, cancellationToken,
                        warningMessage: "تعذّر إتمام الدمج التلقائي بأمان، ولم يتم تغيير أي نسخة. " +
                                        "لحسمها من داخل البرنامج: من صفحة النسخ الاحتياطي ← بطاقة المزامنة " +
                                        "اختر «اعتماد نسخة السحابة» أو «اعتماد النسخة المحلية».");
                }

                // جيل ناتج الدمج أكبر من أجيال الطرفين والأصل يقيناً، ويُختم في
                // الناتج نفسه قبل رفعه وترحيله فينتقل مع الملف إلى الحي عند التطبيق
                long mergedGeneration = Math.Max(
                    Math.Max(localGeneration ?? 0, remoteGeneration ?? 0),
                    Math.Max(ancestorGeneration ?? 0, state.LastSyncedGeneration ?? 0)) + 1;
                StampSyncGeneration(MergeOutputPath, mergedGeneration);
                if (string.IsNullOrEmpty(TryReadDatabaseIdentity(MergeOutputPath))
                    && !string.IsNullOrEmpty(state.DatabaseId))
                {
                    WriteSyncMetaValue(MergeOutputPath, IdentityKey, state.DatabaseId);
                }

                // إعادة فحص لحظية قبل رفع الناتج: إن تغيّر ملف درايف عمّا بُني
                // عليه الدمج لا يُرفع الناتج فوقه، ويُعاد تقييم الحارس كاملاً
                await VerifyRemoteUnchangedAsync(service, RemoteFileBasis.From(remoteFile), cancellationToken);

                progress?.Report("جارٍ حفظ البيانات بعد المزامنة على جوجل درايف…");
                var uploaded = await UploadFileToDriveAsync(service, folderId, remoteFile, MergeOutputPath, cancellationToken);

                // ترحيل الناتج محلياً بنفس آلية التنزيل المُرحّل — يُطبق عند إعادة التشغيل
                SyncAtomicFile.Copy(MergeOutputPath, PendingDownloadPath,
                    deleteDestinationSidecars: true);
                state.PendingDownload = RecordStagedDownload(
                    state, uploaded.Id, uploaded.Md5Checksum, uploaded.ModifiedTime?.ToString("o"),
                    expectedLiveFingerprint: ComputeContentFingerprint(SnapshotPath));
                state.RemoteFileId = uploaded.Id;
                state.RemoteFolderId = folderId;
                state.LastSyncedRemoteMd5 = uploaded.Md5Checksum;
                state.LastSyncedRemoteModifiedTime = uploaded.ModifiedTime?.ToString("o");
                state.LastSyncUtc = DateTime.UtcNow;
                state.LastDirection = "Download";
                state.LastSyncedGeneration = mergedGeneration;
                state.RemoteEncrypted = EncryptionDesired;
                state.RemoteEncryptedWithPreviousPassword = false;
                // دمج نظيف بلا تحذيرات يمسح التحذير؛ التعارضات
                // وتحذيرات الدمج تُحفظ تحذيراً ظاهراً في بطاقة
                // المزامنة وشارتها حتى لا تبقى في السجل وحده
                string? mergeWarningMessage = BuildMergeWarningMessage(
                    mergeResult.Conflicts.Count, mergeResult.Warnings);
                if (mergeWarningMessage != null)
                {
                    SetSyncWarning(state, mergeWarningMessage,
                        mergeResult.Conflicts.Count > 0
                            ? WarningKindMergeConflicts
                            : WarningKindMergeWarnings);
                }
                else
                {
                    ClearSyncWarning(state);
                }
                // LastSyncedLocalHash و AncestorFingerprint لا يتغيران هنا عمداً:
                // المحلي الحي لم يُطبق الناتج بعد، والأصل يتقدم عند التطبيق فقط.
                SaveState(state);
                LogApply($"merge staged: tables={mergeResult.TablesProcessed}, rows={mergeResult.RowsWritten}, " +
                         $"localAdds={mergeResult.LocalAdds}, cloudAdds={mergeResult.CloudAdds}, " +
                         $"remapped={mergeResult.AddsRemapped}, deleted={mergeResult.RowsDeleted}, " +
                         $"conflicts={mergeResult.Conflicts.Count}, remoteMd5={uploaded.Md5Checksum}");

                string message = "تمت مزامنة بيانات هذا الجهاز والسحابة بنجاح. " +
                                 "أعد تشغيل البرنامج عشان تظهر أحدث البيانات.";
                if (mergeResult.Conflicts.Count > 0)
                {
                    message += " " + BuildMergeWarningMessage(
                        mergeResult.Conflicts.Count, mergeResult.Warnings);
                }

                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Merged,
                    Message = message,
                    MergeConflictCount = mergeResult.Conflicts.Count
                };
            }
            finally
            {
                TryDeleteFile(DownloadTempPath);
                TryDeleteFile(MergeOutputPath);
                TryDeleteFile(MergeOutputPath + "-wal");
                TryDeleteFile(MergeOutputPath + "-shm");
                TryDeleteFile(SnapshotPath);
            }
        }

        // ---------------------------------------------------------------
        // هوية سلالة قاعدة البيانات (_SyncMeta) — إصدار 1.2
        // ---------------------------------------------------------------

        internal const string IdentityTableName = "_SyncMeta";
        private const string IdentityKey = "DatabaseId";

        /// <summary>قراءة هوية السلالة من ملف قاعدة بيانات (null إن غاب الجدول أو الصف).</summary>
        private static string? TryReadDatabaseIdentity(string dbPath)
        {
            if (!File.Exists(dbPath))
            {
                return null;
            }

            using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(dbPath));
            connection.Open();

            using (var check = connection.CreateCommand())
            {
                check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
                check.Parameters.AddWithValue("@name", IdentityTableName);
                if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                {
                    return null;
                }
            }

            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT \"Value\" FROM \"{IdentityTableName}\" WHERE \"Key\" = @key";
            command.Parameters.AddWithValue("@key", IdentityKey);
            return command.ExecuteScalar() as string;
        }

        /// <summary>
        /// إنشاء جدول الهوية في قاعدة البيانات الحية وكتابة GUID جديد فيه (مرة واحدة عند
        /// الاعتماد الأولي). كتابة صغيرة ومقصودة في الملف الحي — جدول _SyncMeta مستبعد
        /// من بصمة المحتوى ومن الدمج، فلا يولّد تغييرات وهمية.
        /// </summary>
        private static string CreateDatabaseIdentity(string dbPath)
        {
            using var connection = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(dbPath));
            connection.Open();

            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA busy_timeout=5000";
                pragma.ExecuteNonQuery();
            }

            using (var create = connection.CreateCommand())
            {
                create.CommandText =
                    $"CREATE TABLE IF NOT EXISTS \"{IdentityTableName}\" (\"Key\" TEXT PRIMARY KEY, \"Value\" TEXT)";
                create.ExecuteNonQuery();
            }

            string id = Guid.NewGuid().ToString("D");
            using (var insert = connection.CreateCommand())
            {
                insert.CommandText = $"INSERT OR IGNORE INTO \"{IdentityTableName}\" (\"Key\", \"Value\") VALUES (@key, @value)";
                insert.Parameters.AddWithValue("@key", IdentityKey);
                insert.Parameters.AddWithValue("@value", id);
                insert.ExecuteNonQuery();
            }

            // قراءة ما استقر فعلياً (سباق نادر بين نسختين) — القيمة المخزونة هي الحقيقة
            return TryReadDatabaseIdentity(dbPath) ?? id;
        }

        /// <summary>مسار القاعدة الحية الذي تقرأ منه المزامنة والواجهة (مصدر الحقيقة نفسه).</summary>
        public static string GetLiveDatabasePath() => ResolveLiveDbPath();

        /// <summary>عدد تعارضات الدمج غير المحسومة في القاعدة الحية الحالية (0 عند أي خطأ).</summary>
        public static int CountUnresolvedMergeConflicts()
        {
            try
            {
                string dbPath = ResolveLiveDbPath();
                if (!File.Exists(dbPath))
                {
                    return 0;
                }

                using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(dbPath));
                connection.Open();

                using (var check = connection.CreateCommand())
                {
                    check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
                    check.Parameters.AddWithValue("@name", ThreeWayMergeService.ConflictsTableName);
                    if (Convert.ToInt64(check.ExecuteScalar()) == 0)
                    {
                        return 0;
                    }
                }

                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT COUNT(*) FROM \"{ThreeWayMergeService.ConflictsTableName}\" WHERE Resolved = 0";
                return Convert.ToInt32(command.ExecuteScalar());
            }
            catch
            {
                return 0;
            }
        }

        // ---------------------------------------------------------------
        // شارة حالة المزامنة في الرئيسية + مصالحة الاستعادة + مزامنة الإغلاق
        // (بند 7: تنبيه مزامنة فوري ومصالحة)
        // ---------------------------------------------------------------

        /// <summary>
        /// تقييم شارة حالة المزامنة من الحالة المحفوظة فقط — منطق نقي بلا
        /// قرص أو شبكة. الشارة تظهر عند: تعارض/منع رفع، استعادة بانتظار
        /// مصالحة، تحذير محفوظ، تعارضات دمج غير محسومة، أو تنزيل معلّق
        /// بانتظار إعادة التشغيل. النص لأخطر حالة قائمة، والتفصيل يجمع
        /// كل الحالات القائمة لتلميح الشارة. تعارض قديم حُلّ بمزامنة نظيفة
        /// لا يُظهر الشارة: الحكم لنوع التحذير المحفوظ الحالي لا لتوقيت
        /// آخر تعارض (الذي لا يُمسح أبداً).
        /// </summary>
        public static SyncBadgeInfo EvaluateSyncBadge(
            CloudSyncState? state, bool hasPendingDownload,
            int unresolvedMergeConflicts, bool restoreReconciliationPending)
        {
            var details = new List<string>();
            string? text = null;
            var severity = SyncBadgeSeverity.None;

            void Consider(SyncBadgeSeverity candidateSeverity, string candidateText, string detail)
            {
                details.Add(detail);
                if (candidateSeverity > severity)
                {
                    severity = candidateSeverity;
                    text = candidateText;
                }
            }

            string? warning = state?.LastWarningMessage;
            string? warningKind = state?.LastWarningKind;
            bool hasWarning = !string.IsNullOrEmpty(warning);

            // حالات محفوظة قبل حقل النوع: تعارض كان آخر ما حدث إن تطابق
            // توقيتا التعارض والتحذير تقريباً (يُكتبان معاً في HandleConflict)
            bool legacyConflict = hasWarning && warningKind == null
                && state!.LastConflictUtc.HasValue && state.LastWarningUtc.HasValue
                && Math.Abs((state.LastWarningUtc.Value - state.LastConflictUtc.Value).TotalMinutes) < 1;

            bool conflictWarning = hasWarning && (warningKind == WarningKindConflict
                || warningKind == WarningKindBlockedRemoteNewer || legacyConflict);
            if (conflictWarning)
            {
                Consider(SyncBadgeSeverity.Conflict,
                    "⚠ تعارض مزامنة يحتاج مراجعة",
                    "تعارض مزامنة: " + warning);
            }
            // التحذير العام مؤجل لما بعد «بيانات محتاجة اختيارك»
            // (انظر أسفل): بنفس الخطورة كان يسبقها فيفوز بنص
            // الشارة ويخفي أن الحسم المطلوب اختيار قيم بعينها.

            // تكرار ملفات/مجلدات درايف: تحذير قائم حتى يزول التكرار فعلًا
            foreach (string? duplicateWarning in new[]
                     { state?.DuplicateFolderWarning, state?.DuplicateFileWarning })
            {
                if (!string.IsNullOrEmpty(duplicateWarning))
                {
                    Consider(SyncBadgeSeverity.Warning,
                        "⚠ ملفات مكررة على جوجل درايف",
                        duplicateWarning);
                }
            }

            if (restoreReconciliationPending)
            {
                Consider(SyncBadgeSeverity.Warning,
                    "⚠ استعادة بانتظار مصالحة المزامنة",
                    "استُعيدت نسخة احتياطية ولم تُصالَح حالة المزامنة بعد — " +
                    "من صفحة النسخ الاحتياطي اختر «اعتبار المستعادة هي الأساس» أو زامِن يدوياً. " +
                    "المزامنة التلقائية متوقفة حتى تقرر.");
            }
            // بقايا تحذير الاستعادة (بلا علامة مصالحة) مؤجلة
            // هي الأخرى لما بعد «بيانات محتاجة اختيارك».

            if (unresolvedMergeConflicts > 0)
            {
                Consider(SyncBadgeSeverity.Warning,
                    $"⚠ بيانات محتاجة اختيارك ({unresolvedMergeConflicts})",
                    $"فيه {unresolvedMergeConflicts} بيانات اتعدلت على هذا الجهاز وعلى السحابة " +
                    "في نفس الوقت. اضغط هنا واختار القيمة الصحيحة لكل واحدة.");
            }
            // تحذير دمج محفوظ بلا بيانات معلّقة فعلياً: إما حُسمت أو
            // تقني بحت — لا يظهر للمستخدم.

            if (!restoreReconciliationPending && hasWarning
                && warningKind == WarningKindRestore)
            {
                // تحذير استعادة بلا علامة (حُلّت العلامة وبقي النص): يظهر
                // تحذيراً عادياً حتى تمسحه مزامنة نظيفة
                Consider(SyncBadgeSeverity.Warning,
                    "⚠ تحذير مزامنة",
                    "تحذير مزامنة محفوظ: " + warning);
            }
            else if (!conflictWarning && hasWarning
                && warningKind != WarningKindRestore
                && warningKind != WarningKindMergeConflicts
                && warningKind != WarningKindMergeWarnings)
            {
                Consider(SyncBadgeSeverity.Warning,
                    "⚠ تحذير مزامنة",
                    "تحذير مزامنة محفوظ: " + warning);
            }

            if (hasPendingDownload)
            {
                Consider(SyncBadgeSeverity.Info,
                    "⬇ نسخة سحابية بانتظار إعادة التشغيل",
                    "تم تنزيل نسخة أحدث من جوجل درايف وتجهيزها — يلزم إعادة تشغيل البرنامج لتطبيقها.");
            }

            if (text == null)
            {
                return new SyncBadgeInfo(false, SyncBadgeSeverity.None, string.Empty, string.Empty);
            }

            return new SyncBadgeInfo(true, severity, text,
                string.Join("\n", details) + "\nاضغط لفتح الإعدادات.");
        }

        /// <summary>شارة حالة المزامنة الحالية من القرص المحلي فقط (لا شبكة).</summary>
        public static SyncBadgeInfo GetSyncBadgeInfo() => EvaluateSyncBadge(
            GetSavedState(), HasPendingDownload,
            CountUnresolvedMergeConflicts(), HasRestoreReconciliationPending);

        /// <summary>
        /// إعلان اكتمال استعادة نسخة احتياطية فوق القاعدة الحية. واجهة
        /// التنسيق الوحيدة المطلوبة من مسار الاستعادة (BackupService/
        /// نافذة الاستعادة — عامل آخر): استدعاء واحد بعد نجاح الاستعادة،
        /// ثم فرض إعادة التشغيل من App.HandleRestoreCompleted.
        /// الآثار: علامة مصالحة تبقى عبر إعادة التشغيل، إلغاء أي تنزيل
        /// سحابي مرحّل (تطبيقه عند إعادة التشغيل كان سيمحو المستعادة
        /// للتو)، وتحذير محفوظ يظهر في الشارة وبطاقة الإعدادات.
        /// لا تلمس نسخة الأصل ولا آخر اتفاق مع درايف — المصالحة قرار
        /// صريح لاحق من المستخدم.
        /// </summary>
        public static void MarkRestoreCompleted(string? sourceDescription = null)
        {
            try
            {
                Directory.CreateDirectory(TripleAFolder);
                string json = System.Text.Json.JsonSerializer.Serialize(new
                {
                    RestoredUtc = DateTime.UtcNow,
                    Source = sourceDescription ?? string.Empty
                }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                SyncAtomicFile.WriteAllText(RestoreMarkerPath, json);
            }
            catch (Exception ex)
            {
                LogError($"MarkRestoreCompleted: marker write failed: {ex.Message}");
            }

            // تنزيل مرحّل قبل الاستعادة لا يجب أن يُطبق فوق المستعادة
            DeleteStagedFiles();

            var state = LoadState();
            if (state != null)
            {
                state.PendingDownload = null;
                SetSyncWarning(state,
                    "تمت استعادة نسخة احتياطية فوق قاعدة البيانات. المزامنة التلقائية متوقفة " +
                    "حتى تقرر: من بطاقة المزامنة في صفحة النسخ الاحتياطي اختر «اعتبار المستعادة هي الأساس» " +
                    "لتصبح النسخة المستعادة هي المعتمدة وتُرفع إلى جوجل درايف في المزامنة التالية، " +
                    "أو زامِن يدوياً ليتعامل حارس الرفع والدمج مع النسختين كما هما.",
                    WarningKindRestore);
                SaveState(state);
            }

            LogApply($"restore completed, reconciliation pending: {sourceDescription}");
        }

        private static void ClearRestoreMarker()
        {
            try
            {
                if (File.Exists(RestoreMarkerPath))
                {
                    File.Delete(RestoreMarkerPath);
                }
            }
            catch (Exception ex)
            {
                LogError($"ClearRestoreMarker: {ex.Message}");
            }
        }

        /// <summary>
        /// هل تبدو القاعدة الحية نسخة مستعادة أقدم من آخر اتفاق مع درايف؟
        /// منطق نقي: نفس سلالة آخر اتفاق، بصمة مختلفة عن آخر متفق عليه
        /// وعن الأصل، وجيل أقدم من جيل الاتفاق أو غائب (نسخة legacy).
        /// السليل الطبيعي المعدَّل يحمل دائماً جيلاً محجوزاً أكبر من جيل
        /// الاتفاق فلا يُعلَّم أبداً، والقاعدة الغريبة السلالة يعالجها
        /// حارس القاعدة غير المعروفة لا المصالحة.
        /// </summary>
        internal static bool LooksLikeRestoredOlderDatabase(
            CloudSyncState? state, string? liveIdentity,
            long? liveGeneration, string? liveFingerprint)
        {
            if (state?.LastSyncedGeneration == null
                || string.IsNullOrEmpty(state.DatabaseId)
                || string.IsNullOrEmpty(liveFingerprint))
            {
                return false;
            }

            if (!string.Equals(liveIdentity, state.DatabaseId, StringComparison.Ordinal))
            {
                return false;
            }

            if (liveGeneration.HasValue
                && liveGeneration.Value >= state.LastSyncedGeneration.Value)
            {
                return false;
            }

            if (string.Equals(liveFingerprint, state.LastSyncedLocalHash,
                    StringComparison.OrdinalIgnoreCase)
                || string.Equals(liveFingerprint, state.AncestorFingerprint,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// كشف استعادة لم تمر بمسار الاستعادة المعلن (نسخ ملف يدوياً أو
        /// استعادة بإصدار أقدم) عند بدء التشغيل، وتعليمها للمصالحة بدل أن
        /// تصطدم المزامنة التلقائية بحارس الرفع برسالة محيّرة. يعيد true
        /// إن كانت المصالحة معلّقة (علامة قائمة أو كشف جديد) — وعندها
        /// يجب تخطي المزامنة التلقائية بدءاً وإغلاقاً. الفحص الرخيص أولاً
        /// (الهوية والجيل) ولا تُحسب بصمة المحتوى إلا عند اشتباه حقيقي.
        /// </summary>
        public static bool DetectAndMarkRestoredDatabase()
        {
            try
            {
                var state = LoadState();
                if (state?.LastSyncedGeneration == null
                    || string.IsNullOrEmpty(state.DatabaseId))
                {
                    return HasRestoreReconciliationPending;
                }

                string liveDbPath = ResolveLiveDbPath();
                if (!File.Exists(liveDbPath))
                {
                    return HasRestoreReconciliationPending;
                }

                string? liveIdentity = TryReadDatabaseIdentity(liveDbPath);
                long? liveGeneration = TryReadSyncGeneration(liveDbPath);

                // علامة بقيت بعد تطبيق ناتج دمج/تنزيل ناجح: الحي لم يعد
                // أقدم من الاتفاق، فالمصالحة انتهت فعليًا ومسح العلامة
                // يعيد المزامنة التلقائية بدل إيقافها للأبد.
                if (HasRestoreReconciliationPending
                    && string.Equals(liveIdentity, state.DatabaseId, StringComparison.Ordinal)
                    && liveGeneration.HasValue
                    && liveGeneration.Value >= state.LastSyncedGeneration.Value)
                {
                    ClearRestoreMarker();
                    LogApply("stale restore marker cleared: live generation caught up");
                    return false;
                }
                if (HasRestoreReconciliationPending)
                {
                    return true;
                }

                // خروج رخيص للمسار الطبيعي: سليل محجوز الجيل أو سلالة أخرى
                if (!string.Equals(liveIdentity, state.DatabaseId, StringComparison.Ordinal)
                    || (liveGeneration.HasValue
                        && liveGeneration.Value >= state.LastSyncedGeneration.Value))
                {
                    return false;
                }

                string liveFingerprint = ComputeContentFingerprint(liveDbPath);
                if (!LooksLikeRestoredOlderDatabase(
                        state, liveIdentity, liveGeneration, liveFingerprint))
                {
                    return false;
                }

                LogApply($"restored older database detected at startup " +
                         $"(liveGen={liveGeneration}, agreedGen={state.LastSyncedGeneration})");
                MarkRestoreCompleted("اكتُشفت عند بدء التشغيل: قاعدة أقدم جيلاً من آخر مزامنة");
                return true;
            }
            catch (Exception ex)
            {
                LogError($"DetectAndMarkRestoredDatabase: {ex.Message}");
                return HasRestoreReconciliationPending;
            }
        }

        /// <summary>
        /// مصالحة «اعتبار المستعادة هي الأساس» بقرار صريح من المستخدم
        /// (صلاحية Restore): تُختم القاعدة الحية المستعادة بجيل أكبر من
        /// آخر جيل متفق عليه مع درايف ومن جيل الأصل ومن جيلها الحالي،
        /// وتُعتمد هويتها سلالةً للمزامنة، ويُلغى التنزيل المرحّل
        /// والتحذير وعلامة المصالحة. لا تُمس بصمات آخر اتفاق ولا نسخة
        /// الأصل: تبقى الحقيقة أن درايف على الاتفاق القديم، والمزامنة
        /// التالية تنزّل محتوى درايف الفعلي وتقيّمه بالحارس كالمعتاد —
        /// فإن كان درايف ما زال على الاتفاق المعروف سمح الحارس بالرفع
        /// لأن المستعادة صارت سليلة مؤكدة بقرار صاحبها، وإن تقدّم درايف
        /// من جهاز آخر بما يتجاوز الجيل المختوم منع الحارس الرفع كالمعتاد.
        /// المصالحة لا تضعف الحارس أبداً؛ هي قرار موثّق يغيّر مدخلاته.
        /// </summary>
        public static RestoreReconciliationResult ReconcileRestoredDatabaseAsBaseline()
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Restore))
            {
                throw new PermissionDeniedException(AppPermission.Restore,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Restore));
            }

            using IDisposable? gate = TryEnterSyncGateBusyReject();
            if (gate == null)
                return new RestoreReconciliationResult(false, SyncBusyMessage, null);

            var state = LoadState() ?? new CloudSyncState();
            RestoreReconciliationResult result = ReconcileRestoredAsBaselineCore(
                ResolveLiveDbPath(),
                File.Exists(AncestorPath) ? AncestorPath : null,
                state);

            if (result.Success)
            {
                SaveState(state);
                DeleteStagedFiles();
                ClearRestoreMarker();
                LogApply($"restore reconciled as baseline: stampedGen={result.StampedGeneration}");
            }

            return result;
        }

        /// <summary>
        /// نواة المصالحة بمسارات صريحة للاختبار: تتحقق من سلامة الحية،
        /// تختم الجيل، تعتمد الهوية، وتحدّث الحالة الممررة في الذاكرة
        /// (الحفظ على المستدعي). فشل التحقق لا يغيّر شيئاً.
        /// </summary>
        internal static RestoreReconciliationResult ReconcileRestoredAsBaselineCore(
            string liveDbPath, string? ancestorDbPath, CloudSyncState state)
        {
            ArgumentNullException.ThrowIfNull(state);

            if (!ValidateDatabaseFile(liveDbPath, out string validationError))
            {
                return new RestoreReconciliationResult(false,
                    "قاعدة البيانات الحالية غير سليمة فلم تتم المصالحة ولم يتغير شيء: "
                    + validationError, null);
            }

            string? liveIdentity = TryReadDatabaseIdentity(liveDbPath);
            bool adoptedForeignLineage = !string.IsNullOrEmpty(liveIdentity)
                && !string.IsNullOrEmpty(state.DatabaseId)
                && !string.Equals(liveIdentity, state.DatabaseId, StringComparison.Ordinal);
            if (string.IsNullOrEmpty(liveIdentity))
            {
                // نسخة مستعادة legacy بلا هوية: تُنشأ فيها الآن وتُعتمد،
                // وإلا رفضها حارس القاعدة غير المعروفة في أول مزامنة
                liveIdentity = CreateDatabaseIdentity(liveDbPath);
            }
            state.DatabaseId = liveIdentity;

            long? ancestorGeneration = ancestorDbPath != null
                && ValidateDatabaseFile(ancestorDbPath, out _)
                    ? TryReadSyncGeneration(ancestorDbPath)
                    : null;
            long? liveGeneration = TryReadSyncGeneration(liveDbPath);

            long stampedGeneration = Math.Max(
                Math.Max(state.LastSyncedGeneration ?? 0, ancestorGeneration ?? 0),
                liveGeneration ?? 0) + 1;
            StampSyncGeneration(liveDbPath, stampedGeneration);

            state.PendingDownload = null;
            state.LastRestoreReconciledUtc = DateTime.UtcNow;
            ClearSyncWarning(state);
            // LastSyncedLocalHash / LastSyncedRemoteMd5 / AncestorFingerprint
            // تبقى كما هي عمداً: آخر اتفاق فعلي مع درايف لم يتغير بعد،
            // والمزامنة التالية هي من يقدّمها بعد رفع ناجح يسمح به الحارس.

            string message =
                "اعتُبرت النسخة المستعادة هي الأساس. في المزامنة التالية ستُرفع إلى جوجل درايف " +
                "بدل نسختها الحالية ما دامت نسخة درايف على آخر اتفاق معروف؛ وإن كانت نسخة درايف " +
                "قد تقدّمت من جهاز آخر بعد ذلك فسيمنع حارس الرفع الكتابة فوقها ويعرض التعارض كالمعتاد.";
            if (adoptedForeignLineage)
            {
                message += " ملحوظة: النسخة المستعادة من سلالة مختلفة عن آخر سلالة متزامنة، " +
                           "وقد اعتُمدت هويتها بقرارك الصريح هذا.";
            }

            return new RestoreReconciliationResult(true, message, stampedGeneration);
        }

        /// <summary>مهلة مزامنة الإغلاق القصوى — الإغلاق لا يتعلق بالمزامنة أبداً.</summary>
        public static readonly TimeSpan ExitSyncTimeout = TimeSpan.FromSeconds(20);

        /// <summary>
        /// مزامنة عند إغلاق البرنامج بمهلة قصيرة وإلغاء آمن: لا تعمل إن لم
        /// يوجد اتصال محفوظ، أو وُجد تنزيل مرحّل بانتظار إعادة التشغيل
        /// (الإغلاق نفسه هو خطوة تطبيقه)، أو استعادة بانتظار مصالحة.
        /// عند انقضاء المهلة تُلغى المزامنة تعاونياً، وإن لم تستجب أجزاء
        /// لا تقبل الإلغاء (بصمة/دمج) يُترك العمل ويُكمل الإغلاق — أي رفع
        /// وصل درايف ولم يُحفظ أثره في الحالة تعيد المزامنة التالية
        /// تقييمه من محتوى درايف الفعلي بالحارس، فلا كتابة عمياء ممكنة.
        /// تعيد null إن تُخطيت المزامنة قصداً.
        /// </summary>
        public async Task<CloudSyncResult?> SyncOnExitAsync(
            TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("مزامنة الإغلاق");
            if (!IsConnected)
            {
                return null;
            }
            if (HasPendingDownload)
            {
                LogApply("exit sync skipped: staged download awaits restart");
                return null;
            }
            if (HasRestoreReconciliationPending)
            {
                LogApply("exit sync skipped: restore reconciliation pending");
                return null;
            }

            TimeSpan limit = timeout ?? ExitSyncTimeout;
            CloudSyncResult result = await RunSyncWithTimeoutAsync(
                token => SyncAsync(null, token), limit,
                gracePeriod: TimeSpan.FromSeconds(5), cancellationToken);
            LogApply($"exit sync finished: status={result.Status}, message={result.Message}");
            return result;
        }

        /// <summary>
        /// تشغيل مزامنة بمهلة صريحة: إلغاء تعاوني عند انقضائها، وفترة
        /// سماح قصيرة لاستجابة الإلغاء، ثم ترك العمل دون انتظار أبدي.
        /// قابلة للاختبار بعمليات وهمية دون درايف حقيقي.
        /// </summary>
        internal static async Task<CloudSyncResult> RunSyncWithTimeoutAsync(
            Func<CancellationToken, Task<CloudSyncResult>> operation,
            TimeSpan timeout, TimeSpan gracePeriod,
            CancellationToken externalToken = default)
        {
            using var timeoutSource =
                CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            timeoutSource.CancelAfter(timeout);

            Task<CloudSyncResult> operationTask;
            try
            {
                operationTask = operation(timeoutSource.Token);
            }
            catch (Exception ex)
            {
                LogError($"exit sync failed to start: {ex.Message}");
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.Error,
                    Message = "تعذّر بدء مزامنة الإغلاق — ستتم المزامنة عند بدء التشغيل التالي."
                };
            }

            Task completed = await Task.WhenAny(
                operationTask, Task.Delay(timeout + gracePeriod))
                .ConfigureAwait(false);

            if (completed == operationTask)
            {
                CloudSyncResult result;
                try
                {
                    result = await operationTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!externalToken.IsCancellationRequested)
                {
                    result = new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "تم إلغاء عملية المزامنة."
                    };
                }
                catch (Exception ex)
                {
                    LogError($"exit sync failed: {ex.Message}");
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "فشلت مزامنة الإغلاق — ستتم المزامنة عند بدء التشغيل التالي."
                    };
                }
                if (timeoutSource.IsCancellationRequested
                    && result.Status == CloudSyncStatus.Error
                    && !externalToken.IsCancellationRequested)
                {
                    // أُلغيت تعاونياً بسبب المهلة لا بسبب خطأ مزامنة حقيقي
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = $"انتهت مهلة مزامنة الإغلاق ({timeout.TotalSeconds:0} ثانية) " +
                                  "فأُلغيت بأمان دون تعليق الإغلاق. ستتم المزامنة عند بدء التشغيل التالي."
                    };
                }
                return result;
            }

            // العمل لم يستجب للإلغاء داخل فترة السماح: لا نعلّق الإغلاق.
            // نراقب استثناءه لاحقاً حتى لا يبقى غير ملاحظ، ونكمل الإغلاق؛
            // حالة المزامنة على القرص تبقى كما كانت قبل المحاولة أو كما
            // كتبها الحارس، والمزامنة التالية تعيد التقييم من المحتوى الفعلي.
            _ = operationTask.ContinueWith(
                t => LogError($"exit sync abandoned after timeout: {t.Exception?.GetBaseException().Message}"),
                TaskContinuationOptions.OnlyOnFaulted);
            LogError($"exit sync timed out after {timeout.TotalSeconds:0}s " +
                     $"(+{gracePeriod.TotalSeconds:0}s grace) and was abandoned to not hang shutdown.");
            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Error,
                Message = $"انتهت مهلة مزامنة الإغلاق ({timeout.TotalSeconds:0} ثانية) " +
                          "فأُلغيت بأمان دون تعليق الإغلاق. ستتم المزامنة عند بدء التشغيل التالي."
            };
        }

        // ---------------------------------------------------------------
        // OAuth + إنشاء خدمة درايف
        // ---------------------------------------------------------------

        /// <summary>
        /// رفع صفحة HTML كشف حساب إلى Drive المستخدم نفسه ومشاركتها
        /// «أي شخص لديه الرابط — للعرض فقط». الاسم عشوائي من
        /// المستدعي، ولا يُرسل شيء لأي عميل هنا.
        /// </summary>
        public async Task<(string FileId, string Url)> UploadSharedHtmlAsync(
            string fileName, string html, CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("UploadSharedHtmlAsync");
            var service = await GetDriveServiceAsync(cancellationToken);
            var metadata = new DriveFile { Name = fileName, MimeType = "text/html" };
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(html));
            var create = service.Files.Create(metadata, stream, "text/html");
            create.Fields = "id,webViewLink";
            var file = await create.UploadAsync(cancellationToken);
            if (file.Status != Google.Apis.Upload.UploadStatus.Completed || create.ResponseBody?.Id == null)
                throw new InvalidOperationException("تعذّر رفع كشف الحساب إلى Google Drive.");
            string fileId = create.ResponseBody.Id;
            var permission = new Google.Apis.Drive.v3.Data.Permission
                { Type = "anyone", Role = "reader" };
            await service.Permissions.Create(permission, fileId).ExecuteAsync(cancellationToken);
            var get = service.Files.Get(fileId);
            get.Fields = "id,webViewLink";
            var shared = await get.ExecuteAsync(cancellationToken);
            string url = shared.WebViewLink
                ?? $"https://drive.google.com/file/d/{fileId}/view?usp=sharing";
            return (fileId, url);
        }

        /// <summary>حذف ملف كشف حساب مشارك من Drive نهائيًا (إلغاء الرابط).</summary>
        public async Task DeleteSharedFileAsync(
            string fileId, CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("DeleteSharedFileAsync");
            var service = await GetDriveServiceAsync(cancellationToken);
            await service.Files.Delete(fileId).ExecuteAsync(cancellationToken);
        }

        private async Task<DriveService> GetDriveServiceAsync(CancellationToken cancellationToken)
        {
            if (_driveService != null)
            {
                return _driveService;
            }

            var clientSecrets = LoadClientSecrets();
            var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                clientSecrets.Secrets,
                new[] { DriveService.Scope.DriveFile },
                TokenUserKey,
                cancellationToken,
                _dataStore);

            _driveService = new DriveService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = "TRIPLE.A"
            });

            return _driveService;
        }

        /// <summary>
        /// تحميل بيانات اعتماد جوجل من ملف client_secret.json.
        /// ترتيب البحث: %AppData%\TripleA\client_secret.json ثم بجانب ملف البرنامج التنفيذي.
        /// </summary>
        private static GoogleClientSecrets LoadClientSecrets()
        {
            string appDataPath = Path.Combine(TripleAFolder, "client_secret.json");
            string exePath = Path.Combine(AppContext.BaseDirectory, "client_secret.json");

            string? foundPath = File.Exists(appDataPath) ? appDataPath
                : File.Exists(exePath) ? exePath
                : null;

            if (foundPath == null)
            {
                throw new ClientSecretMissingException(
                    "لم يتم العثور على ملف بيانات اعتماد جوجل (client_secret.json).\n\n" +
                    "يرجى إعادة تسمية الملف الذي نزّلته من Google Cloud Console إلى client_secret.json " +
                    "وضعه في أحد المكانين التاليين:\n" +
                    $"• {appDataPath}\n" +
                    $"• {exePath}\n\n" +
                    "بدون هذا الملف لا يمكن للبرنامج الاتصال بجوجل درايف.");
            }

            using var stream = new FileStream(foundPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return GoogleClientSecrets.FromStream(stream);
        }

        // ---------------------------------------------------------------
        // المجلد والملف على درايف
        // ---------------------------------------------------------------

        // ---------------------------------------------------------------
        // ملفات/مجلدات مكررة على درايف: Drive يسمح بنفس الاسم مرات،
        // وأخذ «أول نتيجة» بـPageSize=1 كان اختيارًا صامتًا غير
        // حتمي (ترتيب API غير مضمون) قد يزامن نسخة ويترك أخرى
        // تتقادم ثم تُستعاد يومًا كأنها الحالية. القاعدة الموثقة:
        // تُجلب كل المطابقات (بصفحاتها)، ويُختار واحد حتميًا:
        //   مجلد TripleA: الذي يحتوي database.db أولًا (حتى لا
        //     يُنشأ ملف ثانٍ في مجلد فارغ مكرر)، ثم المحفوظ
        //     معرفه، ثم الأقدم إنشاءً، ثم أصغر Id أبجديًا.
        //   ملف database.db: المحفوظ معرفه أولًا (استقرار وحارس
        //     الرفع يقارن محتواه فعليًا)، ثم الأحدث تعديلًا، ثم
        //     أصغر Id أبجديًا.
        // المختار يُحفظ معرفه في الحالة فتستقر المزامنات التالية
        // عليه، ويُحفظ تحذير عربي ظاهر في الشارة حتى يؤكد بحث
        // لاحق زوال التكرار. لا حذف تلقائي لأي مكرر أبدًا — حذف
        // نسخة قاعدة قرار المستخدم بعد مراجعتها على درايف.
        // ---------------------------------------------------------------

        /// <summary>اختيار حتمي لمجلد المزامنة من مكررات (نقي، قابل للاختبار).</summary>
        internal static DriveFile? SelectRemoteFolder(
            IReadOnlyList<DriveFile> candidates, string? preferredId,
            IReadOnlySet<string> folderIdsContainingDatabase) =>
            candidates
                .OrderByDescending(f => folderIdsContainingDatabase.Contains(f.Id))
                .ThenByDescending(f => string.Equals(f.Id, preferredId, StringComparison.Ordinal))
                .ThenBy(f => f.CreatedTime ?? DateTime.MaxValue)
                .ThenBy(f => f.Id, StringComparer.Ordinal)
                .FirstOrDefault();

        /// <summary>اختيار حتمي لملف القاعدة من مكررات (نقي، قابل للاختبار).</summary>
        internal static DriveFile? SelectRemoteDatabase(
            IReadOnlyList<DriveFile> candidates, string? preferredId) =>
            candidates
                .OrderByDescending(f => string.Equals(f.Id, preferredId, StringComparison.Ordinal))
                .ThenByDescending(f => f.ModifiedTime ?? DateTime.MinValue)
                .ThenBy(f => f.Id, StringComparer.Ordinal)
                .FirstOrDefault();

        /// <summary>كل نتائج بحث درايف بصفحاتها (سقف 20 صفحة × 100) لا أول نتيجة فقط.</summary>
        private static async Task<List<DriveFile>> ListAllDriveFilesAsync(
            DriveService service, string query, string fields,
            CancellationToken cancellationToken)
        {
            var all = new List<DriveFile>();
            string? pageToken = null;
            for (int page = 0; page < 20; page++)
            {
                var listRequest = service.Files.List();
                listRequest.Q = query;
                listRequest.Fields = "nextPageToken,files(" + fields + ")";
                listRequest.Spaces = "drive";
                listRequest.PageSize = 100;
                listRequest.PageToken = pageToken;
                var listResult = await listRequest.ExecuteAsync(cancellationToken);
                if (listResult.Files != null)
                    all.AddRange(listResult.Files);
                pageToken = listResult.NextPageToken;
                if (string.IsNullOrEmpty(pageToken))
                    break;
            }
            return all;
        }

        private async Task<string> EnsureRemoteFolderAsync(DriveService service, CloudSyncState state, CancellationToken cancellationToken)
        {
            string? previousFolderId = state.RemoteFolderId;
            string? previousWarning = state.DuplicateFolderWarning;

            // كل مجلدات TripleA المطابقة (بصلاحية DriveFile لا تظهر
            // إلا التي أنشأها التطبيق) لا أول واحد فقط
            var candidates = await ListAllDriveFilesAsync(service,
                $"name = '{RemoteFolderName}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false",
                "id,name,mimeType,createdTime,modifiedTime,trashed",
                cancellationToken);

            // المعرف المحفوظ إن كان ما زال مجلد TripleA فعلًا ولم
            // يظهر في البحث (ترقيم/تأخر فهرسة) يُضم للمرشحين؛
            // مجلد أُعيدت تسميته أو لم يعد مجلدًا لا يُستخدم صامتًا
            if (!string.IsNullOrEmpty(state.RemoteFolderId)
                && candidates.All(f => f.Id != state.RemoteFolderId))
            {
                try
                {
                    var getRequest = service.Files.Get(state.RemoteFolderId);
                    getRequest.Fields = "id,name,mimeType,createdTime,modifiedTime,trashed";
                    var existing = await getRequest.ExecuteAsync(cancellationToken);
                    if (existing != null && existing.Trashed != true
                        && string.Equals(existing.Name, RemoteFolderName, StringComparison.Ordinal)
                        && string.Equals(existing.MimeType,
                            "application/vnd.google-apps.folder", StringComparison.Ordinal))
                    {
                        candidates.Add(existing);
                    }
                    else if (existing != null)
                    {
                        LogError($"EnsureRemoteFolder: saved folder id {state.RemoteFolderId} " +
                                 $"is no longer a '{RemoteFolderName}' folder; ignoring it");
                    }
                }
                catch (Exception ex) when (ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
                {
                    // المجلد حُذف من درايف — البحث/الإنشاء أدناه هو الحكم
                }
            }

            if (candidates.Count > 0)
            {
                var containing = new HashSet<string>(StringComparer.Ordinal);
                if (candidates.Count > 1)
                {
                    foreach (DriveFile folder in candidates)
                    {
                        var inside = await ListAllDriveFilesAsync(service,
                            $"name = '{RemoteDatabaseName}' and '{folder.Id}' in parents and trashed = false",
                            "id", cancellationToken);
                        if (inside.Count > 0)
                            containing.Add(folder.Id);
                    }
                }

                DriveFile chosen = SelectRemoteFolder(
                    candidates, state.RemoteFolderId, containing)!;
                state.RemoteFolderId = chosen.Id;
                state.DuplicateFolderWarning = candidates.Count > 1
                    ? $"يوجد {candidates.Count} مجلدات باسم «{RemoteFolderName}» على جوجل درايف. " +
                      "البرنامج يستخدم واحدًا محددًا حتميًا (الذي يحتوي قاعدة البيانات، " +
                      "ثم المحفوظ معرفه، ثم الأقدم) ويحفظ معرفه، ولن يحذف الباقي تلقائيًا. " +
                      "راجع المجلدات على درايف واحذف المكرر الفارغ/القديم بنفسك بعد التأكد."
                    : null;
                if (candidates.Count > 1)
                {
                    state.DuplicateWarningUtc = DateTime.UtcNow;
                    LogError($"EnsureRemoteFolder: {candidates.Count} duplicate " +
                             $"'{RemoteFolderName}' folders; chose {chosen.Id} deterministically");
                }
                if (previousFolderId != state.RemoteFolderId
                    || previousWarning != state.DuplicateFolderWarning)
                {
                    SaveState(state);
                }
                return chosen.Id;
            }

            // لا مجلد: الإنشاء، ومسح أي تحذير تكرار قديم زال سببه
            var folderMetadata = new DriveFile
            {
                Name = RemoteFolderName,
                MimeType = "application/vnd.google-apps.folder"
            };
            var createRequest = service.Files.Create(folderMetadata);
            createRequest.Fields = "id";
            var created = await createRequest.ExecuteAsync(cancellationToken);
            state.RemoteFolderId = created.Id;
            state.DuplicateFolderWarning = null;
            SaveState(state);
            return created.Id;
        }

        private async Task<DriveFile?> FindRemoteDatabaseAsync(DriveService service, CloudSyncState state, string folderId, CancellationToken cancellationToken)
        {
            string? previousFileId = state.RemoteFileId;
            string? previousWarning = state.DuplicateFileWarning;

            // كل ملفات database.db داخل مجلد المزامنة لا أول واحد فقط
            var candidates = await ListAllDriveFilesAsync(service,
                $"name = '{RemoteDatabaseName}' and '{folderId}' in parents and trashed = false",
                "id,name,md5Checksum,modifiedTime,createdTime,headRevisionId,parents,trashed",
                cancellationToken);

            // المعرف المحفوظ إن كان ما زال database.db داخل هذا
            // المجلد ولم يظهر في البحث يُضم للمرشحين؛ ملف أُعيدت
            // تسميته أو نُقل خارج المجلد لا يُكتب فوقه صامتًا
            if (!string.IsNullOrEmpty(state.RemoteFileId)
                && candidates.All(f => f.Id != state.RemoteFileId))
            {
                try
                {
                    var getRequest = service.Files.Get(state.RemoteFileId);
                    getRequest.Fields = "id,name,md5Checksum,modifiedTime,createdTime,headRevisionId,parents,trashed";
                    var existing = await getRequest.ExecuteAsync(cancellationToken);
                    if (existing != null && existing.Trashed != true
                        && string.Equals(existing.Name, RemoteDatabaseName, StringComparison.Ordinal)
                        && existing.Parents != null && existing.Parents.Contains(folderId))
                    {
                        candidates.Add(existing);
                    }
                    else if (existing != null)
                    {
                        LogError($"FindRemoteDatabase: saved file id {state.RemoteFileId} " +
                                 "is no longer database.db inside the sync folder; ignoring it");
                        state.RemoteFileId = null;
                    }
                }
                catch (Exception ex) when (ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
                {
                    // الملف حُذف من درايف — البحث بالاسم أعلاه هو الحكم
                    state.RemoteFileId = null;
                }
            }

            DriveFile? chosen = SelectRemoteDatabase(candidates, state.RemoteFileId);
            state.DuplicateFileWarning = candidates.Count > 1
                ? $"يوجد {candidates.Count} ملفات باسم «{RemoteDatabaseName}» داخل مجلد " +
                  $"«{RemoteFolderName}» على جوجل درايف. البرنامج يزامن واحدًا محددًا حتميًا " +
                  "(المحفوظ معرفه، ثم الأحدث تعديلًا) ويحفظ معرفه، ولن يحذف الباقي تلقائيًا " +
                  "ولا يكتب فوقه. راجع الملفات على درايف واحذف المكرر القديم بنفسك بعد التأكد " +
                  "أنه ليس النسخة التي تحتاجها."
                : null;
            if (candidates.Count > 1)
            {
                state.DuplicateWarningUtc = DateTime.UtcNow;
                LogError($"FindRemoteDatabase: {candidates.Count} duplicate " +
                         $"'{RemoteDatabaseName}' files in folder {folderId}; " +
                         $"chose {chosen?.Id} deterministically");
            }
            if (chosen != null)
                state.RemoteFileId = chosen.Id;
            if (previousFileId != state.RemoteFileId
                || previousWarning != state.DuplicateFileWarning)
            {
                SaveState(state);
            }
            return chosen;
        }

        private static async Task DownloadFileAsync(DriveService service, string fileId, string destinationPath, CancellationToken cancellationToken)
        {
            // تنزيل لمؤقت بجانب الوجهة ثم نقل ذري: تنزيل مقطوع لا
            // يترك ملفًا ناقصًا باسم الوجهة (نسخة تعارض/مؤقت مرحّل)
            string fullDest = Path.GetFullPath(destinationPath);
            string? destDir = Path.GetDirectoryName(fullDest);
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);
            string tempPath = fullDest + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                var request = service.Files.Get(fileId);
                await using (var stream = new FileStream(tempPath, FileMode.CreateNew,
                                 FileAccess.Write, FileShare.None))
                {
                    var downloadProgress = await request.DownloadAsync(stream, cancellationToken);
                    if (downloadProgress.Status != DownloadStatus.Completed)
                    {
                        throw new InvalidOperationException($"فشل التنزيل: {downloadProgress.Exception?.Message ?? downloadProgress.Status.ToString()}");
                    }
                    stream.Flush(flushToDisk: true);
                }
                File.Move(tempPath, fullDest, overwrite: true);
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        // ---------------------------------------------------------------
        // تطبيق التنزيل المُرحّل عند بدء التشغيل (يُستدعى من App.xaml.cs)
        // ---------------------------------------------------------------

        /// <summary>نتيجة تطبيق/حجر تنزيل مرحّل — للاختبار والتسجيل.</summary>
        internal sealed record PendingApplyResult(
            bool Applied, string? Warning, string? QuarantinePath, string? BackupPath)
        {
            /// <summary>أسطر تدقيق محلية حُفظت بالاتحاد في النسخة المطبقة (إصلاح 7).</summary>
            public int AuditLinesPreserved { get; init; }
            /// <summary>يلزم تدوير مقطع سجل الجهاز بعد الاستبدال (إصلاح 7).</summary>
            public bool AuditSegmentRotationNeeded { get; init; }
            /// <summary>تحذير حفظ أسطر التدقيق المحلية إن تعذر كليًا/جزئيًا.</summary>
            public string? AuditPreservationWarning { get; init; }
        }

        /// <summary>
        /// يُستدعى في بداية OnStartup — قبل Database.Migrate() وقبل إنشاء أي DbContext.
        /// إذا وُجد تنزيل مُرحّل (pending-download.db) يُتحقق من سلالته وبصمته قبل
        /// أي استبدال (انظر ApplyPendingDownloadCore): ملف لا يثبت أنه ما رُحّل
        /// فعلاً ومن نفس السلالة يُحجر مع نسخة أمان وتحذير محفوظ، ولا يُطبق أعمى.
        /// يعيد true إذا تم تطبيق استبدال فعلياً.
        /// </summary>
        public static bool ApplyPendingDownloadAtStartup()
        {
            if (!File.Exists(PendingDownloadPath))
            {
                return false;
            }

            LogApply($"staged file found: {PendingDownloadPath} ({new FileInfo(PendingDownloadPath).Length} bytes)");

            try
            {
                var state = LoadState() ?? new CloudSyncState();
                string backupDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppProfile.LocalRootName, "Backup");
                var result = ApplyPendingDownloadCore(
                    PendingDownloadPath, ResolveLiveDbPath(), AncestorPath,
                    backupDir, ConflictsFolder, state, encryptBackup: true);
                SaveState(state);
                if (result.Applied)
                {
                    // تطبيق ناجح يعني الحي صار نسخة الاتفاق نفسها؛
                    // علامة مصالحة سابقة لم يعد لها موضوع.
                    ClearRestoreMarker();
                }
                if (result.AuditSegmentRotationNeeded)
                {
                    // إصلاح مراجعة سند (7): مسارا اعتماد نسخة
                    // السحابة (اعتماد صريح وتنزيل عادي) يستبدلان
                    // القاعدة المحلية عند بدء التشغيل؛ بلا تدوير
                    // مقطع كانت أسطر تدقيق محلية تُفقد أو يُعاد
                    // استعمال تسلسلها فيتفرع السلسلة. الأسطر
                    // المحلية حُفظت بالاتحاد قبل الاستبدال حيث
                    // أمكن، والمقطع الجديد يعلن الانقطاع صراحة.
                    DeviceAudit.StartNewSegmentAfterRestore(
                        "بدأ مقطع سجل تدقيق جديد بعد اعتماد نسخة " +
                        "السحابة واستبدال القاعدة المحلية" +
                        (result.AuditLinesPreserved > 0
                            ? $"؛ حُفظ {result.AuditLinesPreserved} سطر " +
                              "تدقيق محلي بالاتحاد في النسخة المطبقة"
                            : string.Empty) +
                        (result.AuditPreservationWarning != null
                            ? "؛ " + result.AuditPreservationWarning
                            : string.Empty));
                }
                if (result.Warning != null)
                {
                    LogApply($"staged download not applied: {result.Warning}");
                    LogError($"ApplyPendingDownloadAtStartup: {result.Warning}");
                }
                return result.Applied;
            }
            catch (Exception ex)
            {
                LogApply($"EXCEPTION: {ex}");
                LogError($"ApplyPendingDownloadAtStartup: {ex}");
                return false;
            }
        }

        /// <summary>
        /// نواة تطبيق التنزيل المرحّل بمسارات صريحة (قابلة للاختبار دون Drive أو
        /// AppData). التحقق قبل الاستبدال، وكل فشل يعني حجر الملف المرحّل في
        /// مجلد التعارضات مع نسخة أمان من القاعدة الحية وتحذير عربي محفوظ في
        /// الحالة — لا حذف صامت ولا تطبيق أعمى:
        ///   * لا سجل ترحيل في الحالة (ملف يتيم) ← حجر؛ إعادة المزامنة تنزّله من جديد
        ///   * ملف غير سليم أو ملف WAL جانبي غير فارغ (محتوى خارج البصمة) ← حجر
        ///   * بصمة ملف مرحّل مفقودة (سجل قديم) أو مختلفة عما سُجّل عند الترحيل ← حجر
        ///   * بصمة محتوى مسجلة مختلفة عن الفعلية ← حجر
        ///   * سلالة الملف مختلفة عن المسجلة عند الترحيل أو عن سلالة الاتفاق أو
        ///     عن سلالة القاعدة الحية، أو غير قابلة للتحقق أصلاً ← حجر
        ///   * القاعدة الحية تغيّرت بعد اللقطة/الترحيل ← حجر حمايةً لشغل الجلسة
        /// عند نجاح التحقق: نسخة أمان من الحية، استبدال، تحقق بصمة بعد الاستبدال،
        /// تقدّم بالأصل المشترك، اعتماد هوية/جيل المطبق وحجز الجيل التالي في الحي.
        /// الحالة تُعدَّل في مكانها وعلى المستدعي حفظها.
        /// </summary>
        internal static PendingApplyResult ApplyPendingDownloadCore(
            string pendingPath, string liveDbPath, string ancestorPath,
            string backupDir, string quarantineDir, CloudSyncState state,
            bool encryptBackup)
        {
            if (!File.Exists(pendingPath))
            {
                return new PendingApplyResult(false, null, null, null);
            }

            PendingApplyResult Quarantine(string reason, string kind = WarningKindOther,
                bool clearRemoteMd5 = false)
            {
                string? backupPath = null;
                if (File.Exists(liveDbPath))
                {
                    try
                    {
                        Directory.CreateDirectory(backupDir);
                        backupPath = Path.Combine(backupDir,
                            $"backup_before_quarantine_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                        try { CreateSnapshot(liveDbPath, backupPath); }
                        catch { CreateRawSafetyCopy(liveDbPath, backupPath); }
                        if (encryptBackup)
                        {
                            backupPath = BackupEncryptionPolicy.EncryptInPlaceIfEnabled(backupPath);
                        }
                    }
                    catch (Exception backupEx)
                    {
                        LogError($"ApplyPendingDownloadCore: safety backup failed: {backupEx.Message}");
                        backupPath = null;
                    }
                }

                Directory.CreateDirectory(quarantineDir);
                string quarantinePath = Path.Combine(quarantineDir,
                    $"pending_quarantine_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                int suffix = 1;
                while (File.Exists(quarantinePath))
                {
                    quarantinePath = Path.Combine(quarantineDir,
                        $"pending_quarantine_{DateTime.Now:yyyyMMdd_HHmmss}_{suffix++}.db");
                }
                File.Move(pendingPath, quarantinePath);
                foreach (string sidecar in new[] { "-wal", "-shm" })
                {
                    if (File.Exists(pendingPath + sidecar))
                    {
                        File.Move(pendingPath + sidecar, quarantinePath + sidecar);
                    }
                }

                state.PendingDownload = null;
                if (clearRemoteMd5)
                {
                    // إجبار المزامنة التالية على إعادة تقييم السحابة فتدمج بدل الرفع فوقها
                    state.LastSyncedRemoteMd5 = null;
                }
                string warning =
                    "تحذير: لم يُطبق التنزيل المرحّل على قاعدة البيانات. " + reason +
                    $" حُفظ الملف المرحّل محجوراً في «{quarantinePath}» دون حذفه" +
                    (backupPath != null
                        ? $"، وأُخذت نسخة أمان من قاعدة البيانات الحالية في «{backupPath}»."
                        : ".") +
                    " لم تُستبدل قاعدة البيانات الحالية؛ أعد المزامنة لتنزيل نسخة موثقة من جديد.";
                SetSyncWarning(state, warning, kind);
                LogApply($"staged download quarantined: {reason} quarantine={quarantinePath} backup={backupPath}");
                return new PendingApplyResult(false, warning, quarantinePath, backupPath);
            }

            var pending = state.PendingDownload;
            if (pending == null)
            {
                return Quarantine(
                    "وُجد ملف مرحّل بلا سجل ترحيل مطابق في حالة المزامنة، فلا يمكن إثبات مصدره أو سلالته أو بصمته.",
                    WarningKindUnrecognized);
            }

            if (!ValidateDatabaseFile(pendingPath, out string validationError))
            {
                return Quarantine(
                    $"الملف المرحّل غير سليم ({validationError}).");
            }

            if (File.Exists(pendingPath + "-wal")
                && new FileInfo(pendingPath + "-wal").Length > 0)
            {
                return Quarantine(
                    "يوجد ملف WAL جانبي غير فارغ بجانب الملف المرحّل، فمحتواه الفعلي خارج البصمة المسجلة عند الترحيل.");
            }

            if (string.IsNullOrWhiteSpace(pending.StagedFileHash))
            {
                return Quarantine(
                    "سجل الترحيل لا يحمل بصمة للملف المرحّل (سجل من إصدار أقدم)، فلا يمكن إثبات أن الملف الحالي هو ما رُحّل فعلاً.");
            }
            string actualFileHash = ComputeSha256(pendingPath);
            if (!string.Equals(actualFileHash, pending.StagedFileHash, StringComparison.OrdinalIgnoreCase))
            {
                return Quarantine(
                    "بصمة الملف المرحّل الحالية مختلفة عن البصمة المسجلة لحظة الترحيل، فقد تغيّر الملف بعد ترحيله.");
            }

            string stagedFingerprint = ComputeContentFingerprint(pendingPath);
            if (!string.IsNullOrWhiteSpace(pending.ContentFingerprint)
                && !string.Equals(stagedFingerprint, pending.ContentFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                return Quarantine(
                    "بصمة محتوى الملف المرحّل مختلفة عن بصمة المحتوى المسجلة لحظة الترحيل.");
            }

            // السلالة: الملف نفسه، وسجل الترحيل، وحالة الاتفاق، والقاعدة الحية
            // يجب أن يتفقوا كلما وُجدت هوية؛ وغياب أي مرجع يجعلها غير قابلة للتحقق
            string? stagedIdentity = TryReadDatabaseIdentity(pendingPath);
            string? expectedIdentity = !string.IsNullOrWhiteSpace(pending.DatabaseId)
                ? pending.DatabaseId
                : state.DatabaseId;
            if (string.IsNullOrWhiteSpace(expectedIdentity))
            {
                // اعتماد أول فقط: لا قاعدة حية ولا اتفاق سابق، فبصمة الملف
                // الموثقة تكفي وتُعتمد هوية الملف نفسه سلالةً للمزامنة
                bool firstAdoption = !File.Exists(liveDbPath)
                    && state.LastSyncedLocalHash == null;
                if (!firstAdoption)
                {
                    return Quarantine(
                        "لا توجد هوية سلالة مسجلة يمكن التحقق منها لهذا التنزيل المرحّل.",
                        WarningKindUnrecognized);
                }
                expectedIdentity = stagedIdentity;
            }
            if (!string.IsNullOrWhiteSpace(expectedIdentity)
                && (string.IsNullOrWhiteSpace(stagedIdentity)
                    || !string.Equals(stagedIdentity, expectedIdentity, StringComparison.Ordinal)))
            {
                return Quarantine(
                    "هوية سلالة الملف المرحّل لا تطابق السلالة المسجلة عند الترحيل، فهو ليس من قاعدة البيانات المتفق عليها.",
                    WarningKindUnrecognized);
            }
            if (!string.IsNullOrWhiteSpace(state.DatabaseId)
                && !string.Equals(stagedIdentity, state.DatabaseId, StringComparison.Ordinal))
            {
                return Quarantine(
                    "هوية سلالة الملف المرحّل لا تطابق سلالة آخر اتفاق مع جوجل درايف.",
                    WarningKindUnrecognized);
            }
            if (!pending.ExplicitAdopt && File.Exists(liveDbPath))
            {
                string? liveIdentity = TryReadDatabaseIdentity(liveDbPath);
                if (!string.IsNullOrWhiteSpace(liveIdentity)
                    && !string.Equals(stagedIdentity, liveIdentity, StringComparison.Ordinal))
                {
                    return Quarantine(
                        "هوية سلالة الملف المرحّل لا تطابق سلالة قاعدة البيانات الحالية على هذا الجهاز.",
                        WarningKindUnrecognized);
                }
            }

            // حماية شغل الجلسة: الحية تغيّرت بعد ما بُني عليه الترحيل.
            // مرجع المقارنة لقطة بناء الترحيل إن سُجلت — ناتج الدمج يُبنى
            // من محلي متباعد عن آخر اتفاق أصلًا، فمقارنته بآخر اتفاق
            // تحجره في كل مرة ولا يصل أبدًا (حادثة صور 278: محلي جيل 64
            // وناتج دمج جيل 68/69 حُجر مرتين فبقي التقرير بمسارات قديمة).
            // الاعتماد الصريح قرار مستخدم باستبدال الحية كما هي، فلا تُقرأ أصلًا
            // (قد تكون تالفة Error 11 فترمي البصمة ويُحجر التنزيل السليم)
            if (!pending.ExplicitAdopt && File.Exists(liveDbPath))
            {
                string liveFingerprint = ComputeContentFingerprint(liveDbPath);
                string? expectedLive = pending.ExpectedLiveFingerprint
                    ?? state.LastSyncedLocalHash;
                if (expectedLive != null
                    && !string.Equals(liveFingerprint, expectedLive, StringComparison.OrdinalIgnoreCase))
                {
                    return Quarantine(
                        "قاعدة البيانات الحالية تغيّرت بعد تجهيز النسخة المرحّلة، وتطبيقها الآن قد يفقد شغلاً حديثاً. أعد المزامنة ثم أعد التشغيل مباشرة.",
                        WarningKindConflict, clearRemoteMd5: true);
                }
                if (expectedLive == null
                    && !string.Equals(liveFingerprint, stagedFingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    return Quarantine(
                        "توجد قاعدة بيانات حالية مختلفة عن التنزيل المرحّل ولا يوجد مرجع مزامنة يثبت أن استبدالها آمن.",
                        WarningKindConflict, clearRemoteMd5: true);
                }
            }

            // إصلاح (7): حفظ أسطر تدقيق البيانات المحلية
            // بالاتحاد (GUID) داخل النسخة المرحّلة قبل
            // استبدال المحلية بها، في مساري الاعتماد الصريح
            // والتنزيل العادي معًا (كلاهما يمر هنا). بصمة
            // المحتوى تستثني AuditEntries أصلًا فلا يفسد
            // الإدخال تحقق ما بعد الاستبدال، ونسخة الأصل
            // المشترك بعده تحمل الأسطر المحفوظة. نفس GUID
            // بمحتوى مختلف = عبث/تفرّع يُحجر ولا يُستبدل.
            var auditPreservation = PreserveLocalAuditEntries(
                liveDbPath, pendingPath);
            if (auditPreservation.Conflict != null)
            {
                return Quarantine(auditPreservation.Conflict);
            }
            bool auditRotationNeeded = pending.ExplicitAdopt
                || auditPreservation.RotationNeeded;

            // نسخة أمان من القاعدة الحالية قبل الاستبدال
            string? preSwapBackup = null;
            if (File.Exists(liveDbPath))
            {
                Directory.CreateDirectory(backupDir);
                preSwapBackup = Path.Combine(backupDir,
                    $"backup_before_cloud_download_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                if (pending.ExplicitAdopt)
                    CreateRawSafetyCopy(liveDbPath, preSwapBackup);
                else
                    CreateSnapshot(liveDbPath, preSwapBackup);
                // نسخة أمان قبل الاستبدال: مشفرة إن كان التشفير مفعَّلًا، وفشلها
                // (كلمة مفقودة) يوقف التطبيق قبل الاستبدال ويبقي المرحّل لتشغيل تالٍ
                if (encryptBackup)
                {
                    preSwapBackup = BackupEncryptionPolicy.EncryptInPlaceIfEnabled(preSwapBackup);
                }
                LogApply($"pre-swap backup written: {preSwapBackup}");
            }

            string? liveDir = Path.GetDirectoryName(liveDbPath);
            if (!string.IsNullOrEmpty(liveDir))
            {
                Directory.CreateDirectory(liveDir);
            }
            // استبدال ذري: نسخ فوق الحي مباشرة كان يترك قاعدة مقطوعة
            // لو انقطعت الكهرباء في المنتصف؛ وبقايا WAL/SHM القديمة
            // تُحذف قبل النقل مباشرة حتى لا تُطبق على الجديدة
            SyncAtomicFile.Copy(pendingPath, liveDbPath,
                deleteDestinationSidecars: true);

            // تحقق فعلي أن الاستبدال تم: بصمة الحية الآن يجب أن تطابق المرحّلة
            string verifyPath = pendingPath + ".verify.db";
            try
            {
                CreateSnapshot(liveDbPath, verifyPath);
                string appliedFingerprint = ComputeContentFingerprint(verifyPath);
                if (!string.Equals(appliedFingerprint, stagedFingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    string warning =
                        "تحذير: بصمة قاعدة البيانات بعد تطبيق التنزيل المرحّل لا تطابق بصمة الملف المرحّل. " +
                        (preSwapBackup != null
                            ? $"نسخة الأمان قبل الاستبدال محفوظة في «{preSwapBackup}». "
                            : string.Empty) +
                        "راجع قاعدة البيانات قبل أي مزامنة قادمة.";
                    SetSyncWarning(state, warning);
                    LogApply("ERROR: post-swap fingerprint mismatch");
                    return new PendingApplyResult(false, warning, null, preSwapBackup)
                    {
                        AuditLinesPreserved = auditPreservation.Preserved,
                        AuditSegmentRotationNeeded = auditRotationNeeded,
                        AuditPreservationWarning = auditPreservation.Warning
                    };
                }
            }
            finally
            {
                TryDeleteFile(verifyPath);
                TryDeleteFile(verifyPath + "-wal");
                TryDeleteFile(verifyPath + "-shm");
            }

            TryDeleteFile(pendingPath);
            TryDeleteFile(pendingPath + "-wal");
            TryDeleteFile(pendingPath + "-shm");

            // التطبيق الناجح لحظة اتفاق (ويشمل تطبيق نتائج الدمج الثلاثي):
            // تقدّم بنسخة الأصل المشترك إلى القاعدة المطبقة حديثاً
            try
            {
                CreateSnapshot(liveDbPath, ancestorPath);
                state.AncestorFingerprint = stagedFingerprint;
                LogApply("ancestor advanced to the applied database");
            }
            catch (Exception ancestorEx)
            {
                LogApply($"ancestor refresh after apply failed: {ancestorEx.Message}");
            }

            state.RemoteFileId = pending.RemoteFileId ?? state.RemoteFileId;
            state.LastSyncedRemoteMd5 = pending.RemoteMd5;
            state.LastSyncedRemoteModifiedTime = pending.RemoteModifiedTime;
            state.LastSyncUtc = DateTime.UtcNow;
            state.LastDirection = "Download";
            state.PendingDownload = null;
            state.LastSyncedLocalHash = stagedFingerprint;

            // هوية السلالة وجيل المزامنة انتقلا مع الملف المطبق نفسه: اعتمادهما
            // في الحالة، ثم حجز الجيل التالي في الحي حتى تكون تعديلاته القادمة
            // سليلة مؤكدة بجيل أكبر من جيل السحابة. نسخة الأصل أُخذت قبل الحجز
            // فتحمل جيل الاتفاق نفسه.
            string? appliedIdentity = TryReadDatabaseIdentity(liveDbPath);
            if (!string.IsNullOrEmpty(appliedIdentity))
            {
                state.DatabaseId = appliedIdentity;
            }
            long? appliedGeneration = TryReadSyncGeneration(liveDbPath);
            if (appliedGeneration.HasValue)
            {
                state.LastSyncedGeneration = appliedGeneration;
                try
                {
                    long? liveGeneration = TryReadSyncGeneration(liveDbPath);
                    if (liveGeneration == null || liveGeneration.Value <= appliedGeneration.Value)
                    {
                        StampSyncGeneration(liveDbPath, appliedGeneration.Value + 1);
                    }
                }
                catch (Exception ex)
                {
                    LogError($"ApplyPendingDownloadCore: reserve generation failed: {ex.Message}");
                }
            }

            if (auditPreservation.Warning != null)
            {
                // تعذّر حفظ أسطر محلية يُعلن للمستخدم في تحذير
                // المزامنة لا في سجل الجهاز وحده
                SetSyncWarning(state,
                    "تحذير: اعتُمدت نسخة السحابة، لكن " +
                    auditPreservation.Warning +
                    (preSwapBackup != null
                        ? $" نسخة الأمان قبل الاستبدال في «{preSwapBackup}»."
                        : string.Empty));
            }
            LogApply("staged download applied successfully");
            return new PendingApplyResult(true, null, null, preSwapBackup)
            {
                AuditLinesPreserved = auditPreservation.Preserved,
                AuditSegmentRotationNeeded = auditRotationNeeded,
                AuditPreservationWarning = auditPreservation.Warning
            };
        }
        /// <summary>نتيجة حفظ أسطر التدقيق المحلية قبل استبدال القاعدة (إصلاح 7).</summary>
        internal sealed record AuditPreservationResult(
            int Preserved, bool RotationNeeded, string? Warning,
            string? Conflict);

        private static readonly string[] AuditEntryColumns =
        {
            "Id", "DeviceId", "SegmentId", "Sequence", "PrevHash",
            "Hash", "OccurredAtUtc", "LocalOffsetMinutes",
            "CorrelationId", "ActorUsername", "ActorRole",
            "ActorUserKey", "ActorType", "MachineName", "EntityType",
            "TableName", "EntityKey", "Action", "Summary",
            "ChangesJson", "Reason"
        };

        /// <summary>
        /// اتحاد أسطر AuditEntries المحلية داخل النسخة
        /// المرحّلة قبل أن تحل محل المحلية: سطر محلي لم
        /// يصل السحابة بعد لا يضيع باعتماد نسختها، ولا
        /// يُعاد استعمال تسلسله. تعذّر القراءة/غياب الجدول
        /// في المرحّلة (مخطط أقدم) لا يوقف الاعتماد لكنه
        /// يطلب تدوير مقطع ويُعلن أن الأسطر بقيت في نسخة
        /// الأمان وحدها. نفس GUID بمحتوى مختلف تعارض
        /// صريح يوقف الاستبدال (حجر عند المستدعي).
        /// </summary>
        internal static AuditPreservationResult PreserveLocalAuditEntries(
            string liveDbPath, string pendingPath)
        {
            if (!File.Exists(liveDbPath))
                return new AuditPreservationResult(0, false, null, null);

            List<object?[]> localRows;
            try
            {
                using var live = new SqliteConnection(
                    SqliteConnectionStrings.ReadOnlyNoPooling(liveDbPath));
                live.Open();
                if (!TableExists(live, "AuditEntries"))
                    return new AuditPreservationResult(0, false, null, null);
                if (!HasAllAuditColumns(live))
                    return new AuditPreservationResult(0, true,
                        "جدول تدقيق البيانات المحلي ناقص الأعمدة فتعذر " +
                        "حفظ أسطره بالاتحاد؛ بقيت في نسخة الأمان.",
                        null);
                localRows = ReadAuditRows(live);
            }
            catch (Exception ex)
            {
                return new AuditPreservationResult(0, true,
                    "تعذر قراءة أسطر تدقيق البيانات المحلية قبل " +
                    $"اعتماد نسخة السحابة ({ex.Message})؛ بقيت في " +
                    "نسخة الأمان إن أمكن أخذها.",
                    null);
            }
            if (localRows.Count == 0)
                return new AuditPreservationResult(0, false, null, null);

            try
            {
                var builder = new SqliteConnectionStringBuilder
                {
                    DataSource = pendingPath,
                    Pooling = false
                };
                using var pending = new SqliteConnection(
                    builder.ConnectionString);
                pending.Open();
                if (!TableExists(pending, "AuditEntries")
                    || !HasAllAuditColumns(pending))
                {
                    return new AuditPreservationResult(0, true,
                        $"نسخة السحابة بمخطط أقدم بلا جدول تدقيق " +
                        $"بيانات كامل، فلم تُحفظ {localRows.Count} " +
                        "سطر تدقيق محلي فيها؛ بقيت في نسخة الأمان " +
                        "قبل الاستبدال.",
                        null);
                }
                var pendingById = ReadAuditRows(pending)
                    .ToDictionary(r => Convert.ToString(r[0]) ?? string.Empty);
                var missing = new List<object?[]>();
                foreach (var row in localRows)
                {
                    string id = Convert.ToString(row[0]) ?? string.Empty;
                    if (!pendingById.TryGetValue(id, out var existing))
                    {
                        missing.Add(row);
                        continue;
                    }
                    for (int i = 0; i < AuditEntryColumns.Length; i++)
                    {
                        string? a = row[i]?.ToString();
                        string? b = existing[i]?.ToString();
                        if (!string.Equals(a, b, StringComparison.Ordinal))
                        {
                            return new AuditPreservationResult(0, true,
                                null,
                                "سطر سجل تدقيق محلي بنفس المعرّف " +
                                "ومحتوى مختلف عن نسخة السحابة — " +
                                "تفرّع أو عبث، فلم يُستبدل شيء.");
                        }
                    }
                }
                if (missing.Count == 0)
                    return new AuditPreservationResult(0, false, null, null);

                using var transaction = pending.BeginTransaction();
                string columns = string.Join(", ",
                    AuditEntryColumns.Select(c => $"\"{c}\""));
                string parameters = string.Join(", ",
                    AuditEntryColumns.Select((_, i) => $"$p{i}"));
                foreach (var row in missing)
                {
                    using var insert = pending.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText =
                        $"INSERT INTO \"AuditEntries\" ({columns}) " +
                        $"VALUES ({parameters});";
                    for (int i = 0; i < row.Length; i++)
                        insert.Parameters.AddWithValue(
                            $"$p{i}", row[i] ?? DBNull.Value);
                    insert.ExecuteNonQuery();
                }
                transaction.Commit();
                // إفراغ WAL المرحّل حتى لا يبقى محتوى خارج ملفه
                using (var checkpoint = pending.CreateCommand())
                {
                    checkpoint.CommandText =
                        "PRAGMA wal_checkpoint(TRUNCATE);";
                    checkpoint.ExecuteNonQuery();
                }
                pending.Close();
                TryDeleteFile(pendingPath + "-wal");
                TryDeleteFile(pendingPath + "-shm");
                return new AuditPreservationResult(
                    missing.Count, true, null, null);
            }
            catch (Exception ex)
            {
                return new AuditPreservationResult(0, true,
                    "تعذر حفظ أسطر تدقيق البيانات المحلية داخل " +
                    $"نسخة السحابة ({ex.Message})؛ بقيت في نسخة " +
                    "الأمان قبل الاستبدال.",
                    null);
            }
        }

        private static bool TableExists(
            SqliteConnection connection, string table)
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT COUNT(*) FROM sqlite_master " +
                "WHERE type='table' AND name=$name;";
            command.Parameters.AddWithValue("$name", table);
            return Convert.ToInt64(command.ExecuteScalar()) > 0;
        }

        private static bool HasAllAuditColumns(SqliteConnection connection)
        {
            var columns = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info(\"AuditEntries\");";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                columns.Add(reader.GetString(1));
            return AuditEntryColumns.All(columns.Contains);
        }

        private static List<object?[]> ReadAuditRows(
            SqliteConnection connection)
        {
            var rows = new List<object?[]>();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT " + string.Join(", ",
                    AuditEntryColumns.Select(c => $"\"{c}\"")) +
                " FROM \"AuditEntries\";";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var row = new object?[AuditEntryColumns.Length];
                for (int i = 0; i < row.Length; i++)
                    row[i] = reader.IsDBNull(i)
                        ? null
                        : reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>حذف الملف المُرحّل وملفيه الجانبيين (-wal/-shm) معاً — ترك الجانبيين وحدهما كان يحدث قبل fix5.</summary>
        private static void DeleteStagedFiles()
        {
            TryDeleteFile(PendingDownloadPath);
            TryDeleteFile(PendingDownloadPath + "-wal");
            TryDeleteFile(PendingDownloadPath + "-shm");
        }

        /// <summary>سجل خطوات تطبيق التنزيلات المُرحّلة — ملف مستقل حتى لا تضيع وسط أخطاء المزامنة.</summary>
        private static void LogApply(string message) =>
            // سجل تشخيصي واحد مدوّر (بند 20) بدل sync-apply.log منفصل
            RotatingLogService.WriteInfo("SyncApply", message);

        // ---------------------------------------------------------------
        // أدوات مساعدة: لقطة SQLite، بصمة، تحقق، حالة، سجل
        // ---------------------------------------------------------------

        /// <summary>
        /// إنشاء لقطة متسقة من قاعدة البيانات عبر SQLite Backup API —
        /// نفس أسلوب BackupService.EnsureDailyBackupAsync في المرحلة الأولى (آمن مع WAL).
        /// </summary>
        /// <summary>حذف لقطات مزامنة قديمة (من عمليات سابقة أو بالاسم القديم) — تجميلي وآمن.</summary>
        private static void CleanupStaleSnapshots()
        {
            try
            {
                foreach (string file in Directory.GetFiles(TripleAFolder, "sync-snapshot*.db"))
                {
                    if (!string.Equals(file, SnapshotPath, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDeleteFile(file);
                        TryDeleteFile(file + "-wal");
                        TryDeleteFile(file + "-shm");
                    }
                }
            }
            catch
            {
                // تجاهل أي فشل: التنظيف ليس شرطاً لنجاح المزامنة
            }
        }

        /// <summary>
        /// نسخة أمان خام كما هي دون فتح SQLite: اعتماد السحابة يجب أن يعمل
        /// حتى لو المحلية تالفة (Error 11) فترمي Backup API قبل الاستبدال.
        /// تُنسخ الجانبيات -wal/-shm معها حتى تبقى النسخة قابلة للفحص لاحقًا.
        ///
        /// مراجعة سند الثانية (5) — حدود موثقة لا ادعاء:
        /// هذه نسخة جنائية أخيرة لقاعدة قد تكون تالفة، لا
        /// نسخة احتياطية مضمونة الاستعادة؛ الثلاثي
        /// (قاعدة+WAL+SHM) لا يُنسخ ذريًا كوحدة، وشرط
        /// سلامتها ألا كاتب متزامن (تُستدعى عند بدء
        /// التشغيل قبل فتح القاعدة). التجهيز مؤقتًا ثم
        /// نقل الجانبيات والقاعدة أخيرًا يجعل القاعدة نقطة
        /// الالتزام فلا يقترن WAL جديد بقاعدة قديمة عند
        /// انقطاع في المنتصف.
        /// </summary>
        internal static void CreateRawSafetyCopy(string sourceDbPath, string destinationPath)
        {
            string fullDestination = Path.GetFullPath(destinationPath);
            string? dir = Path.GetDirectoryName(fullDestination);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string stamp = ".tmp-" + Guid.NewGuid().ToString("N");
            string temp = fullDestination + stamp;
            try
            {
                File.Copy(sourceDbPath, temp, overwrite: false);
                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    if (File.Exists(sourceDbPath + suffix))
                        File.Copy(sourceDbPath + suffix,
                            fullDestination + stamp + suffix,
                            overwrite: false);
                }
                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    string staged = fullDestination + stamp + suffix;
                    if (File.Exists(staged))
                        File.Move(staged, fullDestination + suffix,
                            overwrite: true);
                    else
                        TryDeleteFile(fullDestination + suffix);
                }
                File.Move(temp, fullDestination, overwrite: true);
            }
            finally
            {
                TryDeleteFile(temp);
                TryDeleteFile(fullDestination + stamp + "-wal");
                TryDeleteFile(fullDestination + stamp + "-shm");
            }
        }

        internal static void CreateSnapshot(string sourceDbPath, string snapshotPath)
        {
            string fullSnapshot = Path.GetFullPath(snapshotPath);
            string? snapshotDir = Path.GetDirectoryName(fullSnapshot);
            if (!string.IsNullOrEmpty(snapshotDir))
            {
                Directory.CreateDirectory(snapshotDir);
            }

            // تُبنى اللقطة في ملف مؤقت بجانب الوجهة وتُفحص سلامتها،
            // ثم تُنقل ذريًا فوقها: حذف الوجهة أولًا ثم الكتابة فيها
            // مباشرة كان يدمّر نسخة الأصل/الأمان القائمة لو فشل أو
            // انقطع النسخ في المنتصف، فيبقى ملف مقطوع باسمها.
            string tempSnapshot = fullSnapshot + ".tmp-" +
                                  Guid.NewGuid().ToString("N") + ".db";
            try
            {
                // Pooling=False ضروري: بدونه يبقى اتصال النسخة مجمّعاً ويمسك مقبض الملف
                // حتى بعد إغلاقه، فيفشل أي فتح لاحق للملف (حساب البصمة أو الرفع) داخل نفس العملية
                using (var sourceConnection = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(sourceDbPath)))
                using (var backupConnection = new SqliteConnection(SqliteConnectionStrings.ReadWriteNoPooling(tempSnapshot)))
                {
                    sourceConnection.Open();
                    backupConnection.Open();
                    sourceConnection.BackupDatabase(backupConnection);
                }

                if (!ValidateDatabaseFile(tempSnapshot, out string snapshotError))
                {
                    throw new InvalidDataException(
                        "لقطة قاعدة البيانات المنشأة لم تجتز فحص السلامة، " +
                        "ولم تُمس النسخة القائمة في الوجهة: " + snapshotError);
                }

                foreach (string suffix in new[] { "-wal", "-shm" })
                {
                    TryDeleteFile(fullSnapshot + suffix);
                }
                File.Move(tempSnapshot, fullSnapshot, overwrite: true);
            }
            finally
            {
                TryDeleteFile(tempSnapshot);
                TryDeleteFile(tempSnapshot + "-wal");
                TryDeleteFile(tempSnapshot + "-shm");
            }
        }

        // جداول صيانة/مشتقة تتغير من تشغيل البرنامج نفسه دون تغيير حقيقي في بيانات الشغل،
        // فتُستبعد من بصمة المحتوى حتى لا تولّد "تغييرات" وهمية وتعاظمات كاذبة
        private static readonly HashSet<string> FingerprintExcludedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "__EFMigrationsHistory", "__EFMigrationsLock", "Notifications", "SiteAuditLogs", "AuditEntries",
            // إصدار 1.2: جدولا المزامنة الداخليان — هوية السلالة ثابتة بطبيعتها، وحسم
            // تعارض دمج لا يجب أن يبدو «تغييراً في البيانات» وحده
            "_SyncMeta", "_MergeConflicts",
            // علامات حالة داخلية يزرعها البرنامج/الترحيل نفسه (علامة زرع
            // القوالب الافتراضية) — كسجل الترحيلات تماماً: ظهورها عند أول
            // فتح بعد تحديث لا يحرّك البصمة، وإلا بدا الجهاز معدِّلاً
            // لبيانات لم يمسّها فيتعارض وهمياً مع سحابة تقدّمت من جهاز آخر
            "AppMetaEntries"
        };

        /// <summary>
        /// بصمة محتوى قاعدة البيانات: تجزئة SHA-256 فوق بيانات الجداول الفعلية صفاً بصف
        /// (بترتيب rowid) بدلاً من بايتات الملف. بايتات ملف SQLite تتغير بلا تغيير حقيقي
        /// (عداد التغييرات الداخلي، دمج WAL، صفحات حرة) فكانت بصمة الملف تولّد تعارضات
        /// وهمية؛ بصمة المحتوى لا تتحرك إلا إذا تغير بيان فعلي.
        /// </summary>
        internal static string ComputeContentFingerprint(string dbFilePath)
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            void AppendBytes(byte[] bytes)
            {
                hasher.AppendData(BitConverter.GetBytes(bytes.Length));
                hasher.AppendData(bytes);
            }

            void AppendText(string text) => AppendBytes(Encoding.UTF8.GetBytes(text));

            using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(dbFilePath));
            connection.Open();

            var tables = new List<string>();
            using (var tablesCommand = connection.CreateCommand())
            {
                tablesCommand.CommandText =
                    "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
                using var tablesReader = tablesCommand.ExecuteReader();
                while (tablesReader.Read())
                {
                    string tableName = tablesReader.GetString(0);
                    if (!FingerprintExcludedTables.Contains(tableName))
                    {
                        tables.Add(tableName);
                    }
                }
            }

            foreach (string tableName in tables)
            {
                AppendText("TABLE:" + tableName);
                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT * FROM \"{tableName}\" ORDER BY rowid";
                using var reader = command.ExecuteReader();
                int fieldCount = reader.FieldCount;
                while (reader.Read())
                {
                    for (int i = 0; i < fieldCount; i++)
                    {
                        if (reader.IsDBNull(i))
                        {
                            hasher.AppendData(new byte[] { 0 });
                            continue;
                        }

                        object value = reader.GetValue(i);
                        switch (value)
                        {
                            case long longValue:
                                hasher.AppendData(new byte[] { 1 });
                                hasher.AppendData(BitConverter.GetBytes(longValue));
                                break;
                            case double doubleValue:
                                hasher.AppendData(new byte[] { 2 });
                                hasher.AppendData(BitConverter.GetBytes(BitConverter.DoubleToInt64Bits(doubleValue)));
                                break;
                            case string stringValue:
                                hasher.AppendData(new byte[] { 3 });
                                AppendText(stringValue);
                                break;
                            case byte[] blobValue:
                                hasher.AppendData(new byte[] { 4 });
                                AppendBytes(blobValue);
                                break;
                            default:
                                hasher.AppendData(new byte[] { 5 });
                                AppendText(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                                break;
                        }
                    }
                }
            }

            return Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        }

        internal static string ComputeSha256(string filePath)
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sha256 = SHA256.Create();
            byte[] hash = sha256.ComputeHash(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        /// <summary>
        /// التحقق من أن الملف قاعدة SQLite سليمة: الترويسة + PRAGMA integrity_check بفتح قراءة فقط.
        /// </summary>
        internal static bool ValidateDatabaseFile(string filePath, out string error)
        {
            error = string.Empty;
            try
            {
                if (!File.Exists(filePath) || new FileInfo(filePath).Length < 100)
                {
                    error = "الملف غير موجود أو أصغر من أن يكون قاعدة بيانات.";
                    return false;
                }

                byte[] header = new byte[16];
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int read = fs.Read(header, 0, header.Length);
                    if (read < header.Length)
                    {
                        error = "تعذرت قراءة ترويسة الملف.";
                        return false;
                    }
                }

                string magic = Encoding.ASCII.GetString(header, 0, 15);
                if (magic != "SQLite format 3" || header[15] != 0)
                {
                    error = "ترويسة الملف ليست ترويسة قاعدة SQLite.";
                    return false;
                }

                using var connection = new SqliteConnection(SqliteConnectionStrings.ReadOnlyNoPooling(filePath));
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA integrity_check;";
                string? result = command.ExecuteScalar() as string;
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    error = $"فشل فحص السلامة: {result}";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static CloudSyncState? LoadState() => LoadStateFrom(SyncStatePath);

        /// <summary>
        /// قراءة حالة المزامنة من مسار صريح (قابل للاختبار). ملف
        /// رئيسي تالف/مقطوع لا يعني «لا حالة» صامتًا — ذلك كان
        /// يمحو هوية السلالة وبصمات الاتفاق فيبدو كل شيء جديدًا —
        /// بل تُقرأ النسخة الاحتياطية sync-state.json.bak (آخر حالة
        /// سليمة قبل الحفظ الأخير) ويُسجَّل التلف. غياب الاثنين
        /// وحده يعني لا حالة محفوظة.
        /// </summary>
        internal static CloudSyncState? LoadStateFrom(string statePath)
        {
            CloudSyncState? TryParse(string path, out string? error)
            {
                error = null;
                try
                {
                    if (!File.Exists(path))
                        return null;
                    string json = File.ReadAllText(path);
                    return System.Text.Json.JsonSerializer.Deserialize<CloudSyncState>(json)
                           ?? throw new InvalidDataException("حالة مزامنة فارغة");
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return null;
                }
            }

            CloudSyncState? state = TryParse(statePath, out string? mainError);
            if (state != null)
                return state;
            if (mainError == null && !File.Exists(statePath + ".bak"))
                return null;

            CloudSyncState? backup = TryParse(statePath + ".bak", out string? backupError);
            if (backup != null)
            {
                LogError($"LoadState: sync-state unreadable ({mainError ?? "missing"}); " +
                         "recovered last good state from sync-state.json.bak");
                return backup;
            }
            LogError($"LoadState: sync-state and its backup unreadable " +
                     $"(main: {mainError ?? "missing"}, bak: {backupError ?? "missing"}); " +
                     "treating as no saved state");
            return null;
        }

        private static void SaveState(CloudSyncState state)
        {
            try
            {
                SaveStateTo(state, SyncStatePath);
            }
            catch (Exception ex)
            {
                LogError($"SaveState: {ex.Message}");
            }
        }

        /// <summary>
        /// حفظ حالة المزامنة ذريًا إلى مسار صريح (قابل للاختبار):
        /// الحالة السليمة القائمة تُنسخ أولًا إلى .bak ذريًا، ثم
        /// تُكتب الجديدة في مؤقت وتُنقل فوق الرئيسية بـrename واحد.
        /// انقطاع في أي لحظة يترك حالة كاملة قابلة للقراءة (جديدة
        /// أو سابقة) لا JSON مقطوعًا يبتلعه LoadState كـ«لا حالة».
        /// </summary>
        internal static void SaveStateTo(CloudSyncState state, string statePath)
        {
            string full = Path.GetFullPath(statePath);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            if (File.Exists(full))
            {
                // لا ننسخ تالفًا فوق .bak سليم: الرئيسية تُنسخ فقط
                // إن كانت قابلة للتحليل أصلًا
                try
                {
                    System.Text.Json.JsonSerializer.Deserialize<CloudSyncState>(
                        File.ReadAllText(full));
                    SyncAtomicFile.Copy(full, full + ".bak");
                }
                catch
                {
                    // رئيسية تالفة: .bak القائم أثمن منها، يُترك كما هو
                }
            }

            string json = System.Text.Json.JsonSerializer.Serialize(state,
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            SyncAtomicFile.WriteAllText(full, json);
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // تجاهل أخطاء الحذف للملفات المؤقتة
            }
        }

        private static void LogError(string message) =>
            // سجل تشخيصي واحد مدوّر (بند 20) بدل sync-errors.log منفصل
            RotatingLogService.WriteError("Sync", message);
    }
}
