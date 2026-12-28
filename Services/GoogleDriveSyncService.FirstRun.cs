// أول تشغيل + الاتصال/قطع الاتصال.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.Net.Http;
using Google.Apis.Auth.OAuth2.Responses;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
        // ---------------------------------------------------------------
        // دوال لشاشة أول التشغيل (FirstRunSetupWindow)
        // ---------------------------------------------------------------

        /// <summary>
        /// البحث عن قاعدة البيانات على Drive للتنزيل في أول تشغيل.
        /// </summary>
        public async Task<CloudDatabaseInfo?> FindCloudDatabaseAsync(CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("FindCloudDatabaseAsync");
            AppProfile.ThrowIfProduction("FindCloudDatabaseAsync");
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
            AppProfile.ThrowIfProduction("DownloadDatabaseAsync");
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
            AppProfile.ThrowIfProduction("مزامنة Google Drive");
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
            AppProfile.ThrowIfProduction("مزامنة Google Drive");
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
            AppProfile.ThrowIfProduction("DisconnectAsync");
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
    }
}
