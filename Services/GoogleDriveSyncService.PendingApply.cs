// تطبيق التنزيل المرحّل عند بدء التشغيل.
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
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
                string backupDir = AppProfile.LocalPath("Backup");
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
    }
}
