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
            File.WriteAllBytes(GetFilePath<T>(key), encrypted);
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
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TripleA");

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

        // ---------------------------------------------------------------
        // دوال لشاشة أول التشغيل (FirstRunSetupWindow)
        // ---------------------------------------------------------------

        /// <summary>
        /// البحث عن قاعدة البيانات على Drive للتنزيل في أول تشغيل.
        /// </summary>
        public async Task<CloudDatabaseInfo?> FindCloudDatabaseAsync(CancellationToken cancellationToken = default)
        {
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
        /// تنزيل قاعدة البيانات من Drive إلى مسار محدد.
        /// </summary>
        public async Task DownloadDatabaseAsync(string fileId, string destinationPath, CancellationToken cancellationToken = default)
        {
            var service = await GetDriveServiceAsync(cancellationToken);
            await DownloadFileAsync(service, fileId, destinationPath, cancellationToken);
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
        public async Task InitializeCloudSyncStateAsync(string remoteFileId, CancellationToken cancellationToken = default)
        {
            var service = await GetDriveServiceAsync(cancellationToken);
            var state = LoadState() ?? new CloudSyncState();

            state.RemoteFileId = remoteFileId;
            state.LastSyncUtc = DateTime.UtcNow;
            state.LastDirection = "Download";

            // حساب بصمة القاعدة المحلية
            string livePath = GetLiveDatabasePath();
            CreateSnapshot(livePath, SnapshotPath);
            string liveFingerprint = ComputeContentFingerprint(SnapshotPath);
            TryDeleteFile(SnapshotPath);

            state.LastSyncedLocalHash = liveFingerprint;

            // إنشاء نسخة الأصل
            CreateSnapshot(livePath, AncestorPath);
            state.AncestorFingerprint = liveFingerprint;

            SaveState(state);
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
            try { if (File.Exists(PendingDownloadPath)) File.Delete(PendingDownloadPath); } catch (Exception ex) { App.LogException(ex, "DeletePendingDownload"); }
            try { if (File.Exists(AncestorPath)) File.Delete(AncestorPath); } catch (Exception ex) { App.LogException(ex, "DeleteAncestor"); }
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
            try
            {
                await SyncGate.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = "تم إلغاء المزامنة." };
            }

            try
            {
                return await SyncCoreAsync(progress, cancellationToken);
            }
            finally
            {
                SyncGate.Release();
            }
        }

        private async Task<CloudSyncResult> SyncCoreAsync(IProgress<string>? progress, CancellationToken cancellationToken)
        {
            try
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

                // لقطة محلية متسقة + بصمتها (أبداً من الملف الحي مباشرة)
                string localDbPath = ResolveLiveDbPath();
                bool localExists = File.Exists(localDbPath);

                // هوية سلالة القاعدة (إصدار 1.2): إن لم تكن الحالة تعرف هوية بعد،
                // نعتمد هوية القاعدة الحالية أو ننشئها فيها — قبل أخذ اللقطة حتى تحملها
                // النسخة المرفوعة إلى درايف. الاعتماد الأولي ثقة-عند-أول-استخدام (TOFU):
                // الحارس يشتدّ من أول مزامنة ناجحة بعدها. انظر CHANGES-v1.2-merge.md.
                if (localExists && state.DatabaseId == null)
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

                string? localHash = null;
                if (localExists)
                {
                    progress?.Report("جارٍ تجهيز نسخة محلية آمنة للمقارنة…");
                    CleanupStaleSnapshots();
                    await Task.Run(() => CreateSnapshot(localDbPath, SnapshotPath), cancellationToken);
                    localHash = ComputeContentFingerprint(SnapshotPath);
                }

                bool localChanged = localExists &&
                    (state.LastSyncedLocalHash == null ||
                     !string.Equals(state.LastSyncedLocalHash, localHash, StringComparison.OrdinalIgnoreCase));

                bool remoteChanged = remoteFile != null &&
                    (state.RemoteFileId == null ||
                     !string.Equals(state.RemoteFileId, remoteFile.Id, StringComparison.Ordinal) ||
                     state.LastSyncedRemoteMd5 == null ||
                     !string.Equals(state.LastSyncedRemoteMd5, remoteFile.Md5Checksum, StringComparison.OrdinalIgnoreCase));

                if (!localExists && remoteFile == null)
                {
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "لم يتم العثور على قاعدة بيانات محلية ولا على نسخة سحابية للمزامنة."
                    };
                }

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
                if (localExists && localHash != null && state.LastSyncedLocalHash != null
                    && !string.Equals(localHash, state.LastSyncedLocalHash, StringComparison.OrdinalIgnoreCase)
                    && (state.AncestorFingerprint == null
                        || !string.Equals(localHash, state.AncestorFingerprint, StringComparison.OrdinalIgnoreCase)))
                {
                    string? localIdentity = null;
                    try { localIdentity = TryReadDatabaseIdentity(localDbPath); } catch (Exception ex) { App.LogException(ex, "ReadDatabaseIdentity"); }

                    if (state.DatabaseId != null
                        && !string.Equals(localIdentity, state.DatabaseId, StringComparison.Ordinal))
                    {
                        LogError("SyncAsync: refused to sync — local database identity does not match the synced lineage.");
                        return new CloudSyncResult
                        {
                            Status = CloudSyncStatus.UnrecognizedLocalDatabase,
                            Message = "تنبيه: قاعدة البيانات الموجودة على هذا الجهاز ليست نفس القاعدة التي تمت مزامنتها سابقاً مع هذا الحساب، " +
                                      "لذلك رفضت المزامنة حتى لا تُستبدل النسخة السحابية بقاعدة غريبة. لم يتم تغيير أي نسخة. " +
                                      "إذا كنت قد استبدلت القاعدة عمداً وتريد اعتماد الحالية، اقطع الاتصال بحساب جوجل من الصفحة الرئيسية ثم أعد الاتصال والمزامنة."
                        };
                    }
                }

                // الاثنان تغيّرا → دمج ثلاثي إن وُجدت نسخة الأصل المشترك، وإلا سلوك
                // التعارض القديم (لا تُكتب أي نسخة فوق الأخرى أبداً)
                if (localChanged && remoteChanged && remoteFile != null)
                {
                    // تعارض وهمي؟ النسختان متطابقتان في المحتوى رغم أن
                    // بصمات آخر مزامنة مفقودة/قديمة (مثلاً بعد قطع الاتصال
                    // وإعادة الاتصال، حيث يمسح DisconnectAsync ملف الحالة).
                    // قارن بصمة المحتوى، لا بصمة الملف: إذا تطابقتا أعد
                    // تأسيس الحالة على النسخة المتطابقة وارجع «محدّثة».
                    progress?.Report("جارٍ التحقق مما إذا كانت النسختان متطابقتين…");
                    TryDeleteFile(DownloadTempPath);
                    await DownloadFileAsync(service, remoteFile.Id, DownloadTempPath, cancellationToken);
                    if (ValidateDatabaseFile(DownloadTempPath, out _))
                    {
                        string remoteContentHash = ComputeContentFingerprint(DownloadTempPath);
                        if (string.Equals(remoteContentHash, localHash, StringComparison.OrdinalIgnoreCase))
                        {
                            state.RemoteFileId = remoteFile.Id;
                            state.RemoteFolderId = folderId;
                            state.LastSyncedLocalHash = localHash;
                            state.LastSyncedRemoteMd5 = remoteFile.Md5Checksum;
                            state.LastSyncedRemoteModifiedTime = remoteFile.ModifiedTime?.ToString("o");
                            state.LastSyncUtc = DateTime.UtcNow;
                            state.LastDirection = "UpToDate";
                            state.PendingDownload = null;
                            RefreshAncestor(DownloadTempPath, localHash, state);
                            SaveState(state);
                            TryDeleteFile(DownloadTempPath);
                            return new CloudSyncResult
                            {
                                Status = CloudSyncStatus.UpToDate,
                                Message = "قاعدة البيانات محدّثة — لا توجد تغييرات للمزامنة."
                            };
                        }
                    }
                    TryDeleteFile(DownloadTempPath);

                    string ancestorError = string.Empty;
                    if (File.Exists(AncestorPath) && ValidateDatabaseFile(AncestorPath, out ancestorError))
                    {
                        return await MergeAndSyncAsync(service, state, folderId, remoteFile, progress, cancellationToken);
                    }

                    if (File.Exists(AncestorPath))
                    {
                        LogError($"SyncAsync: ancestor snapshot unusable, falling back to conflict: {ancestorError}");
                    }
                    return await HandleConflictAsync(service, state, remoteFile, progress, cancellationToken);
                }

                if (localChanged)
                {
                    return await UploadAsync(service, state, folderId, remoteFile, localHash!, progress, cancellationToken);
                }

                if (remoteChanged && remoteFile != null)
                {
                    return await DownloadAndStageAsync(service, state, remoteFile, progress, cancellationToken);
                }

                // إذا لم يوجد ملف سحابي ولم تتغير المحلية (قاعدة جديدة فارغة لم تُرفع بعد) نرفعها
                if (remoteFile == null && localExists)
                {
                    return await UploadAsync(service, state, folderId, null, localHash!, progress, cancellationToken);
                }

                // لا شيء تغيّر: المحلي يطابق السحابي الآن، فهذه لحظة اتفاق —
                // نتقدّم بنسخة الأصل المشترك إلى اللقطة الحالية (إلا إذا كان هناك
                // تنزيل مُرحّل لم يُطبق بعد؛ عندها يتقدم الأصل عند التطبيق)
                if (localHash != null && state.PendingDownload == null)
                {
                    RefreshAncestor(SnapshotPath, localHash, state);
                }

                state.LastSyncUtc = DateTime.UtcNow;
                SaveState(state);
                return new CloudSyncResult
                {
                    Status = CloudSyncStatus.UpToDate,
                    Message = "قاعدة البيانات محدّثة — لا توجد تغييرات للمزامنة."
                };
            }
            catch (ClientSecretMissingException ex)
            {
                return new CloudSyncResult { Status = CloudSyncStatus.Error, Message = ex.Message };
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

        private async Task<CloudSyncResult> UploadAsync(
            DriveService service, CloudSyncState state, string folderId, DriveFile? remoteFile,
            string localHash, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            progress?.Report("جارٍ رفع قاعدة البيانات إلى جوجل درايف…");

            // فحص التزامن قبل الرفع: إعادة قراءة MD5 للملف السحابي مباشرة
            if (remoteFile != null)
            {
                var checkRequest = service.Files.Get(remoteFile.Id);
                checkRequest.Fields = "md5Checksum,modifiedTime";
                var currentRemote = await checkRequest.ExecuteAsync(cancellationToken);

                if (currentRemote != null && currentRemote.Md5Checksum != state.LastSyncedRemoteMd5)
                {
                    progress?.Report("تم تغيير الملف السحابي منذ آخر مزامنة - جارٍ إعادة الفحص…");

                    // الملف السحابي تغير - نرجع Error برسالة واضحة
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "تم تغيير الملف السحابي أثناء المزامنة. حاول المزامنة مرة أخرى."
                    };
                }
            }

            var uploaded = await UploadFileToDriveAsync(service, folderId, remoteFile, SnapshotPath, cancellationToken);

            state.RemoteFileId = uploaded.Id;
            state.RemoteFolderId = folderId;
            state.LastSyncedLocalHash = localHash;
            state.LastSyncedRemoteMd5 = uploaded.Md5Checksum;
            state.LastSyncedRemoteModifiedTime = uploaded.ModifiedTime?.ToString("o");
            state.LastSyncUtc = DateTime.UtcNow;
            state.LastDirection = "Upload";
            state.PendingDownload = null;

            // الرفع الناجح لحظة اتفاق: المحلي صار هو السحابي — تقدّم بالأصل المشترك
            RefreshAncestor(SnapshotPath, localHash, state);
            SaveState(state);

            TryDeleteFile(SnapshotPath);

            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Uploaded,
                Message = "تم رفع قاعدة البيانات إلى جوجل درايف بنجاح."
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
            var metadata = new DriveFile
            {
                Name = RemoteDatabaseName,
                MimeType = "application/octet-stream"
            };

            DriveFile uploaded;
            await using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (remoteFile != null)
                {
                    var request = service.Files.Update(metadata, remoteFile.Id, stream, metadata.MimeType);
                    request.Fields = "id,md5Checksum,modifiedTime";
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
                    request.Fields = "id,md5Checksum,modifiedTime";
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
                getRequest.Fields = "id,md5Checksum,modifiedTime";
                uploaded = await getRequest.ExecuteAsync(cancellationToken);
            }

            return uploaded;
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
                File.Copy(agreedDbPath, AncestorPath, true);
                TryDeleteFile(AncestorPath + "-wal");
                TryDeleteFile(AncestorPath + "-shm");
                state.AncestorFingerprint = agreedFingerprint;
            }
            catch (Exception ex)
            {
                LogError($"RefreshAncestor: {ex.Message}");
            }
        }

        private async Task<CloudSyncResult> DownloadAndStageAsync(
            DriveService service, CloudSyncState state, DriveFile remoteFile,
            IProgress<string>? progress, CancellationToken cancellationToken)
        {
            progress?.Report("جارٍ تنزيل النسخة الأحدث من جوجل درايف…");

            TryDeleteFile(DownloadTempPath);
            await DownloadFileAsync(service, remoteFile.Id, DownloadTempPath, cancellationToken);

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

            // الترحيل فقط — الاستبدال الفعلي عند بدء التشغيل التالي (قبل فتح أي DbContext)
            File.Copy(DownloadTempPath, PendingDownloadPath, true);
            TryDeleteFile(DownloadTempPath);

            state.PendingDownload = new PendingDownloadInfo
            {
                RemoteFileId = remoteFile.Id,
                RemoteMd5 = remoteFile.Md5Checksum,
                RemoteModifiedTime = remoteFile.ModifiedTime?.ToString("o"),
                StagedFileHash = ComputeSha256(PendingDownloadPath),
                StagedUtc = DateTime.UtcNow
            };
            SaveState(state);
            LogApply($"staged download from Drive: fileId={remoteFile.Id}, md5={remoteFile.Md5Checksum}");

            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Downloaded,
                Message = "تم تنزيل نسخة أحدث من السحابة. أعد تشغيل البرنامج لتطبيقها على قاعدة البيانات."
            };
        }

        private async Task<CloudSyncResult> HandleConflictAsync(
            DriveService service, CloudSyncState state, DriveFile remoteFile,
            IProgress<string>? progress, CancellationToken cancellationToken)
        {
            progress?.Report("تم اكتشاف تعارض بين النسختين — جارٍ حفظ النسخة السحابية كنسخة تعارض…");

            Directory.CreateDirectory(ConflictsFolder);
            string conflictPath = Path.Combine(ConflictsFolder, $"database_conflict_{DateTime.Now:yyyyMMdd_HHmm}.db");

            await DownloadFileAsync(service, remoteFile.Id, conflictPath, cancellationToken);

            state.LastConflictUtc = DateTime.UtcNow;
            state.LastConflictFilePath = conflictPath;
            SaveState(state);

            return new CloudSyncResult
            {
                Status = CloudSyncStatus.Conflict,
                Message = "يوجد تعارض: تغيّرت قاعدة البيانات على هذا الجهاز وعلى السحابة منذ آخر مزامنة. " +
                          "لم يتم استبدال أي نسخة. تم حفظ النسخة السحابية كملف تعارض لمراجعتها يدوياً.",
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
            IProgress<string>? progress, CancellationToken cancellationToken)
        {
            progress?.Report("تغيّرت النسختان معاً — جارٍ الدمج الثلاثي بين نسخة الجهاز ونسخة السحابة…");

            try
            {
                TryDeleteFile(DownloadTempPath);
                await DownloadFileAsync(service, remoteFile.Id, DownloadTempPath, cancellationToken);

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
                MergeResult mergeResult = await Task.Run(
                    () => mergeService.Merge(AncestorPath, SnapshotPath, DownloadTempPath, MergeOutputPath),
                    cancellationToken);

                // ناتج غير سليم لا يُرفع ولا يُرحَّل أبداً — لا تُمس أي نسخة حية
                string mergedError = string.Empty;
                if (!mergeResult.IntegrityOk || mergeResult.ForeignKeyViolations > 0
                    || !ValidateDatabaseFile(MergeOutputPath, out mergedError))
                {
                    LogError($"MergeAndSync: merge output rejected (integrityOk={mergeResult.IntegrityOk}, " +
                             $"fkViolations={mergeResult.ForeignKeyViolations}, validation={mergedError})");
                    return new CloudSyncResult
                    {
                        Status = CloudSyncStatus.Error,
                        Message = "تعذّر إتمام الدمج التلقائي بأمان، ولم يتم تغيير أي نسخة. " +
                                  "راجع ملف السجل أو عالج النسختين يدوياً."
                    };
                }

                progress?.Report("اكتمل الدمج — جارٍ رفع النتيجة إلى جوجل درايف…");
                var uploaded = await UploadFileToDriveAsync(service, folderId, remoteFile, MergeOutputPath, cancellationToken);

                // ترحيل الناتج محلياً بنفس آلية التنزيل المُرحّل — يُطبق عند إعادة التشغيل
                File.Copy(MergeOutputPath, PendingDownloadPath, true);
                state.PendingDownload = new PendingDownloadInfo
                {
                    RemoteFileId = uploaded.Id,
                    RemoteMd5 = uploaded.Md5Checksum,
                    RemoteModifiedTime = uploaded.ModifiedTime?.ToString("o"),
                    StagedFileHash = ComputeSha256(PendingDownloadPath),
                    StagedUtc = DateTime.UtcNow
                };
                state.RemoteFileId = uploaded.Id;
                state.RemoteFolderId = folderId;
                state.LastSyncedRemoteMd5 = uploaded.Md5Checksum;
                state.LastSyncedRemoteModifiedTime = uploaded.ModifiedTime?.ToString("o");
                state.LastSyncUtc = DateTime.UtcNow;
                state.LastDirection = "Download";
                // LastSyncedLocalHash و AncestorFingerprint لا يتغيران هنا عمداً:
                // المحلي الحي لم يُطبق الناتج بعد، والأصل يتقدم عند التطبيق فقط.
                SaveState(state);
                LogApply($"merge staged: tables={mergeResult.TablesProcessed}, rows={mergeResult.RowsWritten}, " +
                         $"localAdds={mergeResult.LocalAdds}, cloudAdds={mergeResult.CloudAdds}, " +
                         $"remapped={mergeResult.AddsRemapped}, deleted={mergeResult.RowsDeleted}, " +
                         $"conflicts={mergeResult.Conflicts.Count}, remoteMd5={uploaded.Md5Checksum}");

                string message = "تم دمج تغييرات هذا الجهاز وتغييرات السحابة تلقائياً بنجاح. " +
                                 "أعد تشغيل البرنامج لتطبيق النتيجة على قاعدة البيانات.";
                if (mergeResult.Conflicts.Count > 0)
                {
                    message += $" توجد {mergeResult.Conflicts.Count} تعارضات حقيقية لم تُحسم تلقائياً — " +
                               "ستظهر في الصفحة الرئيسية بعد إعادة التشغيل لتختار القيم الصحيحة بنفسك.";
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

            using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;Pooling=False");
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
            using var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False");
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

                using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;Pooling=False");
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
        // OAuth + إنشاء خدمة درايف
        // ---------------------------------------------------------------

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

        private async Task<string> EnsureRemoteFolderAsync(DriveService service, CloudSyncState state, CancellationToken cancellationToken)
        {
            // 1) المعرف المحفوظ من مزامنة سابقة
            if (!string.IsNullOrEmpty(state.RemoteFolderId))
            {
                try
                {
                    var getRequest = service.Files.Get(state.RemoteFolderId);
                    getRequest.Fields = "id,name,trashed";
                    var existing = await getRequest.ExecuteAsync(cancellationToken);
                    if (existing != null && existing.Trashed != true)
                    {
                        return existing.Id;
                    }
                }
                catch (Exception ex) when (ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
                {
                    // المجلد حُذف من درايف — سنبحث/ننشئ من جديد
                }
            }

            // 2) البحث بالاسم (بصلاحية DriveFile لا تظهر إلا الملفات التي أنشأها التطبيق)
            var listRequest = service.Files.List();
            listRequest.Q = $"name = '{RemoteFolderName}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false";
            listRequest.Fields = "files(id,name)";
            listRequest.Spaces = "drive";
            listRequest.PageSize = 1;
            var listResult = await listRequest.ExecuteAsync(cancellationToken);
            var found = listResult.Files?.FirstOrDefault();
            if (found != null)
            {
                state.RemoteFolderId = found.Id;
                return found.Id;
            }

            // 3) الإنشاء
            var folderMetadata = new DriveFile
            {
                Name = RemoteFolderName,
                MimeType = "application/vnd.google-apps.folder"
            };
            var createRequest = service.Files.Create(folderMetadata);
            createRequest.Fields = "id";
            var created = await createRequest.ExecuteAsync(cancellationToken);
            state.RemoteFolderId = created.Id;
            return created.Id;
        }

        private async Task<DriveFile?> FindRemoteDatabaseAsync(DriveService service, CloudSyncState state, string folderId, CancellationToken cancellationToken)
        {
            // 1) المعرف المحفوظ
            if (!string.IsNullOrEmpty(state.RemoteFileId))
            {
                try
                {
                    var getRequest = service.Files.Get(state.RemoteFileId);
                    getRequest.Fields = "id,name,md5Checksum,modifiedTime,trashed";
                    var existing = await getRequest.ExecuteAsync(cancellationToken);
                    if (existing != null && existing.Trashed != true)
                    {
                        return existing;
                    }
                }
                catch (Exception ex) when (ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
                {
                    // الملف حُذف من درايف — سنبحث بالاسم
                }
            }

            // 2) البحث بالاسم داخل مجلد المزامنة
            var listRequest = service.Files.List();
            listRequest.Q = $"name = '{RemoteDatabaseName}' and '{folderId}' in parents and trashed = false";
            listRequest.Fields = "files(id,name,md5Checksum,modifiedTime)";
            listRequest.Spaces = "drive";
            listRequest.PageSize = 1;
            var listResult = await listRequest.ExecuteAsync(cancellationToken);
            return listResult.Files?.FirstOrDefault();
        }

        private static async Task DownloadFileAsync(DriveService service, string fileId, string destinationPath, CancellationToken cancellationToken)
        {
            var request = service.Files.Get(fileId);
            await using var stream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            var downloadProgress = await request.DownloadAsync(stream, cancellationToken);
            if (downloadProgress.Status != DownloadStatus.Completed)
            {
                throw new InvalidOperationException($"فشل التنزيل: {downloadProgress.Exception?.Message ?? downloadProgress.Status.ToString()}");
            }
        }

        // ---------------------------------------------------------------
        // تطبيق التنزيل المُرحّل عند بدء التشغيل (يُستدعى من App.xaml.cs)
        // ---------------------------------------------------------------

        /// <summary>
        /// يُستدعى في بداية OnStartup — قبل Database.Migrate() وقبل إنشاء أي DbContext.
        /// إذا وُجد تنزيل مُرحّل (pending-download.db): يتحقق منه مرة أخرى، يأخذ نسخة احتياطية
        /// من القاعدة الحالية إلى مجلد النسخ الاحتياطية المعتاد، ثم يستبدل ملف القاعدة الحي
        /// (مع حذف ملفي -wal و -shm القدماء حتى لا تُطبق بيانات قديمة على القاعدة الجديدة)،
        /// ويحدّث حالة المزامنة ويمسح علم الترحيل.
        /// يعيد true إذا تم تطبيق استبدال فعلياً.
        /// </summary>
        public static bool ApplyPendingDownloadAtStartup()
        {
            if (!File.Exists(PendingDownloadPath))
            {
                return false;
            }

            // من هنا فصاعداً كل خطوة تُسجَّل في sync-apply.log — الصمت في هذه الدالة
            // كلّفنا ليلة كاملة من التخمين (2026-11-30)
            LogApply($"staged file found: {PendingDownloadPath} ({new FileInfo(PendingDownloadPath).Length} bytes)");

            try
            {
                var state = LoadState();
                bool recoveredOrphan = false;

                if (state?.PendingDownload == null)
                {
                    // ملف مُرحّل بلا سجل حالة مطابق (ضاعت الحالة أو كتبت فوقها نسخة أخرى من
                    // البرنامج): بدلاً من حذفه أعمى كما كان يحدث، نتحقق من سلامته — إن كان
                    // سليماً نطبّقه ونعيد بناء الحالة من بصمته، وإن كان تالفاً نحذفه مع التسجيل.
                    if (!ValidateDatabaseFile(PendingDownloadPath, out string orphanError))
                    {
                        LogApply($"orphan staged file failed validation and was deleted: {orphanError}");
                        DeleteStagedFiles();
                        return false;
                    }

                    LogApply("orphan staged file is valid — recovering and applying it");
                    state ??= new CloudSyncState();
                    recoveredOrphan = true;
                }

                // تحقق أخير قبل الاستبدال
                if (!recoveredOrphan && !ValidateDatabaseFile(PendingDownloadPath, out string validationError))
                {
                    LogApply($"staged file failed validation and was deleted: {validationError}");
                    LogError($"ApplyPendingDownloadAtStartup: staged file failed validation: {validationError}");
                    DeleteStagedFiles();
                    state!.PendingDownload = null;
                    SaveState(state);
                    return false;
                }

                // بصمة المحتوى و MD5 للملف المُرحّل قبل الاستبدال — للمقارنة والتحقق بعد النسخ
                string stagedFingerprint = ComputeContentFingerprint(PendingDownloadPath);
                string stagedMd5 = ComputeFileMd5(PendingDownloadPath);

                // نفس المسار الذي يقرأ منه AppDbContext فعلياً (إعدادات SettingsManager)
                string liveDbPath = ResolveLiveDbPath();
                LogApply($"live database path: {liveDbPath}");

                // تحقق من أن القاعدة الحية لم تتغير بعد اللقطة (حماية شغل الجلسة)
                if (File.Exists(liveDbPath) && state!.LastSyncedLocalHash != null)
                {
                    string currentLiveHash = ComputeContentFingerprint(liveDbPath);
                    if (!string.Equals(currentLiveHash, state.LastSyncedLocalHash, StringComparison.Ordinal))
                    {
                        LogApply($"WARNING: live database has changed since last sync (current: {currentLiveHash}, last: {state.LastSyncedLocalHash})");
                        LogApply("User made changes after the snapshot - applying download would lose work");
                        
                        // حماية: لا نستبدل القاعدة الحية إذا تغيرت بعد اللقطة
                        // نحذف الملف المُرحّل ونحفظ النسخة الاحتياطية كمرجع
                        DeleteStagedFiles();
                        state.PendingDownload = null;
                        // نجبر المزامنة الجاية تعتبر السحابة "اتغيرت" فتدمج بدل ما ترفع فوقها
                        state.LastSyncedRemoteMd5 = null;
                        SaveState(state);
                        
                        // نسخة احتياطية من القاعدة الحالية (للأمان)
                        string backupDir = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "TripleA_UserData", "Backup");
                        Directory.CreateDirectory(backupDir);
                        string backupPath = Path.Combine(backupDir, $"backup_changed_since_snapshot_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                        CreateSnapshot(liveDbPath, backupPath);
                        LogApply($"backup saved due to post-snapshot changes: {backupPath}");
                        
                        LogApply("download rejected: local database changed since snapshot - user work protected");
                        return false;
                    }
                }

                // نسخة احتياطية من القاعدة الحالية قبل الاستبدال (نفس مجلد/أسلوب نسخ البرنامج)
                if (File.Exists(liveDbPath))
                {
                    string backupDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "TripleA_UserData", "Backup");
                    Directory.CreateDirectory(backupDir);
                    string backupPath = Path.Combine(backupDir, $"backup_before_cloud_download_{DateTime.Now:yyyyMMdd_HHmmss}.db");
                    CreateSnapshot(liveDbPath, backupPath);
                    LogApply($"pre-swap backup written: {backupPath}");
                }

                // حذف بقايا WAL/SHM الخاصة بالقاعدة القديمة حتى لا تُطبق على الجديدة
                TryDeleteFile(liveDbPath + "-wal");
                TryDeleteFile(liveDbPath + "-shm");

                File.Copy(PendingDownloadPath, liveDbPath, true);

                // تحقق فعلي أن الاستبدال تم: بصمة القاعدة الحية الآن يجب أن تطابق المُرحّلة
                CreateSnapshot(liveDbPath, SnapshotPath);
                string liveFingerprint = ComputeContentFingerprint(SnapshotPath);
                TryDeleteFile(SnapshotPath);
                if (!string.Equals(liveFingerprint, stagedFingerprint, StringComparison.Ordinal))
                {
                    LogApply("ERROR: post-swap fingerprint mismatch — the swap did not take effect");
                    LogError("ApplyPendingDownloadAtStartup: post-swap fingerprint mismatch");
                    return false;
                }

                DeleteStagedFiles();

                // التطبيق الناجح لحظة اتفاق (ويشمل تطبيق نتائج الدمج الثلاثي):
                // تقدّم بنسخة الأصل المشترك إلى القاعدة المطبقة حديثاً — عبر لقطة
                // Backup API لأن الملف الحي قد يكون في وضع WAL (إصدار 1.2)
                try
                {
                    CreateSnapshot(liveDbPath, AncestorPath);
                    state!.AncestorFingerprint = liveFingerprint;
                    LogApply("ancestor advanced to the applied database");
                }
                catch (Exception ancestorEx)
                {
                    LogApply($"ancestor refresh after apply failed: {ancestorEx.Message}");
                }

                // تحديث الحالة: المحلي الآن يطابق السحابي
                if (recoveredOrphan)
                {
                    state!.LastSyncedRemoteMd5 = stagedMd5;
                }
                else
                {
                    state!.RemoteFileId = state.PendingDownload!.RemoteFileId;
                    state.LastSyncedRemoteMd5 = state.PendingDownload.RemoteMd5;
                    state.LastSyncedRemoteModifiedTime = state.PendingDownload.RemoteModifiedTime;
                }
                state.LastSyncUtc = DateTime.UtcNow;
                state.LastDirection = "Download";
                state.PendingDownload = null;
                state.LastSyncedLocalHash = liveFingerprint;

                SaveState(state);
                LogApply("staged download applied successfully");
                return true;
            }
            catch (Exception ex)
            {
                LogApply($"EXCEPTION: {ex}");
                LogError($"ApplyPendingDownloadAtStartup: {ex}");
                return false;
            }
        }

        /// <summary>حذف الملف المُرحّل وملفيه الجانبيين (-wal/-shm) معاً — ترك الجانبيين وحدهما كان يحدث قبل fix5.</summary>
        private static void DeleteStagedFiles()
        {
            TryDeleteFile(PendingDownloadPath);
            TryDeleteFile(PendingDownloadPath + "-wal");
            TryDeleteFile(PendingDownloadPath + "-shm");
        }

        /// <summary>سجل خطوات تطبيق التنزيلات المُرحّلة — ملف مستقل حتى لا تضيع وسط أخطاء المزامنة.</summary>
        private static void LogApply(string message)
        {
            try
            {
                Directory.CreateDirectory(TripleAFolder);
                File.AppendAllText(
                    Path.Combine(TripleAFolder, "sync-apply.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch
            {
                // التسجيل لا يجب أن يعطّل البرنامج أبداً
            }
        }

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

        internal static void CreateSnapshot(string sourceDbPath, string snapshotPath)
        {
            string? snapshotDir = Path.GetDirectoryName(snapshotPath);
            if (!string.IsNullOrEmpty(snapshotDir))
            {
                Directory.CreateDirectory(snapshotDir);
            }

            if (File.Exists(snapshotPath))
            {
                File.Delete(snapshotPath);
            }
            // حذف أي ملفات جانبية قديمة (WAL/SHM) لنفس اللقطة حتى لا تتداخل مع النسخة الجديدة
            if (File.Exists(snapshotPath + "-wal")) File.Delete(snapshotPath + "-wal");
            if (File.Exists(snapshotPath + "-shm")) File.Delete(snapshotPath + "-shm");

            // Pooling=False ضروري: بدونه يبقى اتصال النسخة مجمّعاً ويمسك مقبض الملف
            // حتى بعد إغلاقه، فيفشل أي فتح لاحق للملف (حساب البصمة أو الرفع) داخل نفس العملية
            using (var sourceConnection = new SqliteConnection($"Data Source={sourceDbPath};Pooling=False"))
            using (var backupConnection = new SqliteConnection($"Data Source={snapshotPath};Pooling=False"))
            {
                sourceConnection.Open();
                backupConnection.Open();
                sourceConnection.BackupDatabase(backupConnection);
            }
        }

        // جداول صيانة/مشتقة تتغير من تشغيل البرنامج نفسه دون تغيير حقيقي في بيانات الشغل،
        // فتُستبعد من بصمة المحتوى حتى لا تولّد "تغييرات" وهمية وتعاظمات كاذبة
        private static readonly HashSet<string> FingerprintExcludedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "__EFMigrationsHistory", "__EFMigrationsLock", "Notifications", "SiteAuditLogs",
            // إصدار 1.2: جدولا المزامنة الداخليان — هوية السلالة ثابتة بطبيعتها، وحسم
            // تعارض دمج لا يجب أن يبدو «تغييراً في البيانات» وحده
            "_SyncMeta", "_MergeConflicts"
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

            using var connection = new SqliteConnection($"Data Source={dbFilePath};Mode=ReadOnly;Pooling=False");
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

                using var connection = new SqliteConnection($"Data Source={filePath};Mode=ReadOnly;Pooling=False");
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

        private static CloudSyncState? LoadState()
        {
            try
            {
                if (!File.Exists(SyncStatePath))
                {
                    return null;
                }

                string json = File.ReadAllText(SyncStatePath);
                return System.Text.Json.JsonSerializer.Deserialize<CloudSyncState>(json);
            }
            catch
            {
                return null;
            }
        }

        private static void SaveState(CloudSyncState state)
        {
            try
            {
                Directory.CreateDirectory(TripleAFolder);
                string json = System.Text.Json.JsonSerializer.Serialize(state, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SyncStatePath, json);
            }
            catch (Exception ex)
            {
                LogError($"SaveState: {ex.Message}");
            }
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

        private static void LogError(string message)
        {
            try
            {
                Directory.CreateDirectory(TripleAFolder);
                File.AppendAllText(
                    Path.Combine(TripleAFolder, "sync-errors.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch
            {
                // تسجيل الخطأ لا يجب أن يعطّل البرنامج أبداً
            }
        }
    }
}
