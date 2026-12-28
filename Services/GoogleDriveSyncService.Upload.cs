// الرفع وترحيل التنزيل وحراس المخطط (منطق نقي: SchemaGuardRefusal).
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using Google.Apis.Drive.v3;
using Google.Apis.Upload;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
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
    }
}
