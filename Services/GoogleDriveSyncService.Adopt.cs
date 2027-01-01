// اعتماد نسخة السحابة/المحلية وبوابة القفل.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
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
            AppProfile.ThrowIfProduction("AdoptRemoteAsync");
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
            AppProfile.ThrowIfProduction("AdoptLocalAsync");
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
                    Message = "حدث خطأ أثناء حسم المزامنة ولم تُستبدل أي نسخة. حاول مرة أخرى، وإن تكرر الخطأ راجع سجل البرنامج." };
            }
            finally
            {
                processLock?.Dispose();
                SyncGate.Release();
            }
        }
    }
}
