// التنزيل المرحّل والتعارض والدمج الثلاثي.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using Google.Apis.Drive.v3;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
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
    }
}
