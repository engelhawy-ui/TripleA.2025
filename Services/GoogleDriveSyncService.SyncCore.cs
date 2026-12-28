// حلقة إعادة التقييم وقرار المزامنة الأساسي.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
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
    }
}
