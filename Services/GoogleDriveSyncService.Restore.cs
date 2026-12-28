// مصالحة الاستعادة (منطق نقي: LooksLikeRestoredOlderDatabase).
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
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
    }
}
