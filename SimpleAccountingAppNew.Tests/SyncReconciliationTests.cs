using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 7 — تنبيه مزامنة فوري ومصالحة: شارة حالة المزامنة، مصالحة
    /// «اعتبار المستعادة هي الأساس»، كشف الاستعادة الأقدم، مهلة مزامنة
    /// الإغلاق، واختيار مرشح استعادة فشل الترحيل. كلها منطق قابل
    /// للاختبار بقواعد مؤقتة اصطناعية — لا Drive حقيقي ولا قاعدة حقيقية،
    /// ولا لمس لحالة المزامنة في AppData (النوى بمسارات صريحة).
    /// المسارات التي لا تُختبر إلا على ويندوز/Drive حقيقي: حوار فرض
    /// إعادة التشغيل، إعادة التشغيل الفعلية بقفل النسخة الواحدة،
    /// ومزامنة الإغلاق ضد درايف فعلي — انظر تقرير البند.
    /// </summary>
    // مجموعة بلا توازٍ: مهلات المزامنة حساسة لحمل الجهاز،
    // وClearAllPools عند التخلص يمس تجميعات اتصالات اختبارات
    // متوازية — التسلسل يمنع تعثرًا متقطعًا لا علاقة له بالكود.
    [CollectionDefinition("SyncReconciliation", DisableParallelization = true)]
    public sealed class SyncReconciliationCollection { }

    [Collection("SyncReconciliation")]
    public class SyncReconciliationTests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "triplea-sync-reconcile-" + Guid.NewGuid().ToString("N"));

        public SyncReconciliationTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(string name) => Path.Combine(_dir, name);

        /// <summary>قاعدة اصطناعية بصف واحد وهوية/جيل اختياريين في _SyncMeta.</summary>
        private static void MakeDb(string path, string marker,
            string? databaseId = null, long? generation = null)
        {
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE T(Id INTEGER PRIMARY KEY, V TEXT);" +
                "INSERT INTO T VALUES(1, $v);" +
                "CREATE TABLE _SyncMeta(Key TEXT PRIMARY KEY, Value TEXT);";
            command.Parameters.AddWithValue("$v", marker);
            command.ExecuteNonQuery();

            if (databaseId != null)
                InsertMeta(connection, "DatabaseId", databaseId);
            if (generation != null)
                InsertMeta(connection, "SyncGeneration",
                    generation.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private static void InsertMeta(SqliteConnection connection, string key, string value)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO _SyncMeta(Key, Value) VALUES($k, $v);";
            command.Parameters.AddWithValue("$k", key);
            command.Parameters.AddWithValue("$v", value);
            command.ExecuteNonQuery();
        }

        private static string? ReadMeta(string path, string key)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Value FROM _SyncMeta WHERE Key = $k;";
            command.Parameters.AddWithValue("$k", key);
            return command.ExecuteScalar() as string;
        }

        private static CloudSyncState AgreedState(long generation = 5) => new()
        {
            DatabaseId = "lineage-1",
            LastSyncedGeneration = generation,
            LastSyncedLocalHash = "AGREEDHASH",
            AncestorFingerprint = "AGREEDHASH",
            LastSyncedRemoteMd5 = "remotemd5",
            PendingDownload = new PendingDownloadInfo { RemoteMd5 = "staged" },
            LastWarningMessage = "تحذير استعادة",
            LastWarningKind = GoogleDriveSyncService.WarningKindRestore,
            LastWarningUtc = DateTime.UtcNow
        };

        // ===== شارة حالة المزامنة =====

        [Fact]
        public void Badge_NothingPending_Hidden()
        {
            var badge = GoogleDriveSyncService.EvaluateSyncBadge(
                new CloudSyncState(), hasPendingDownload: false,
                unresolvedMergeConflicts: 0, restoreReconciliationPending: false);
            Assert.False(badge.Visible);
            Assert.Equal(SyncBadgeSeverity.None, badge.Severity);

            // تعارض قديم حُلّ بمزامنة نظيفة (التحذير مُسح) لا يُظهر الشارة
            // رغم بقاء LastConflictUtc للأبد
            var oldConflict = new CloudSyncState
            {
                LastConflictUtc = DateTime.UtcNow.AddDays(-3),
                LastConflictFilePath = "conflict.db"
            };
            Assert.False(GoogleDriveSyncService.EvaluateSyncBadge(
                oldConflict, false, 0, false).Visible);
        }

        [Fact]
        public void Badge_PendingDownloadOnly_Info()
        {
            var badge = GoogleDriveSyncService.EvaluateSyncBadge(
                new CloudSyncState(), hasPendingDownload: true, 0, false);
            Assert.True(badge.Visible);
            Assert.Equal(SyncBadgeSeverity.Info, badge.Severity);
            Assert.Contains("إعادة التشغيل", badge.Text);
            Assert.Contains("الإعدادات", badge.Detail);
        }

        [Fact]
        public void Badge_ConflictWarning_ConflictSeverity()
        {
            var state = new CloudSyncState
            {
                LastWarningMessage = "تغيّرت النسختان معاً",
                LastWarningKind = GoogleDriveSyncService.WarningKindConflict,
                LastWarningUtc = DateTime.UtcNow,
                LastConflictUtc = DateTime.UtcNow
            };
            var badge = GoogleDriveSyncService.EvaluateSyncBadge(state, false, 0, false);
            Assert.True(badge.Visible);
            Assert.Equal(SyncBadgeSeverity.Conflict, badge.Severity);
            Assert.Contains("تغيّرت النسختان معاً", badge.Detail);

            state.LastWarningKind = GoogleDriveSyncService.WarningKindBlockedRemoteNewer;
            Assert.Equal(SyncBadgeSeverity.Conflict,
                GoogleDriveSyncService.EvaluateSyncBadge(state, false, 0, false).Severity);
        }

        [Fact]
        public void Badge_LegacyWarningWithoutKind_InfersConflictOnlyWhenSimultaneous()
        {
            var now = DateTime.UtcNow;
            var simultaneous = new CloudSyncState
            {
                LastWarningMessage = "تعارض قديم الصيغة",
                LastWarningUtc = now,
                LastConflictUtc = now.AddSeconds(-2)
            };
            Assert.Equal(SyncBadgeSeverity.Conflict,
                GoogleDriveSyncService.EvaluateSyncBadge(simultaneous, false, 0, false).Severity);

            // تحذير لاحق لتعارض قديم: تحذير عادي لا تعارض قائم
            var laterWarning = new CloudSyncState
            {
                LastWarningMessage = "تحذير آخر لاحق",
                LastWarningUtc = now,
                LastConflictUtc = now.AddDays(-2)
            };
            Assert.Equal(SyncBadgeSeverity.Warning,
                GoogleDriveSyncService.EvaluateSyncBadge(laterWarning, false, 0, false).Severity);
        }

        [Fact]
        public void Badge_RestorePendingAndMergeConflicts_WarningWithFullDetail()
        {
            var badge = GoogleDriveSyncService.EvaluateSyncBadge(
                AgreedState(), hasPendingDownload: true,
                unresolvedMergeConflicts: 3, restoreReconciliationPending: true);
            Assert.True(badge.Visible);
            Assert.Equal(SyncBadgeSeverity.Warning, badge.Severity);
            Assert.Contains("استعادة بانتظار مصالحة", badge.Text);
            // التفصيل يجمع كل الحالات القائمة لا الأخطر فقط
            Assert.Contains("بيانات اتعدلت", badge.Detail);
            Assert.Contains("إعادة تشغيل البرنامج لتطبيقها", badge.Detail);
        }

        [Fact]
        public void Badge_ConflictOutranksPendingDownload()
        {
            var state = new CloudSyncState
            {
                LastWarningMessage = "منع رفع",
                LastWarningKind = GoogleDriveSyncService.WarningKindBlockedRemoteNewer,
                LastWarningUtc = DateTime.UtcNow
            };
            var badge = GoogleDriveSyncService.EvaluateSyncBadge(state, true, 0, false);
            Assert.Equal(SyncBadgeSeverity.Conflict, badge.Severity);
            Assert.Contains("تعارض", badge.Text);
        }

        [Fact]
        public void Badge_TechnicalMergeWarnings_HiddenFromUser()
        {
            var state = new CloudSyncState
            {
                LastWarningMessage = "تحذيرات دمج (1): جدول «TemplatePlaceholderMappings» جديد",
                LastWarningKind = GoogleDriveSyncService.WarningKindMergeWarnings,
                LastWarningUtc = DateTime.UtcNow
            };
            var badge = GoogleDriveSyncService.EvaluateSyncBadge(state, false, 0, false);
            Assert.False(badge.Visible);
        }

        [Fact]
        public void Badge_UnresolvedChoices_SimpleWordingNoTechnicalTerms()
        {
            var badge = GoogleDriveSyncService.EvaluateSyncBadge(
                AgreedState(), hasPendingDownload: false,
                unresolvedMergeConflicts: 1, restoreReconciliationPending: false);
            Assert.True(badge.Visible);
            Assert.Contains("بيانات محتاجة اختيارك (1)", badge.Text);
            Assert.DoesNotContain("تعارضات", badge.Text + badge.Detail);
            Assert.DoesNotContain("دمج", badge.Text);
        }

        // ===== مصالحة «اعتبار المستعادة هي الأساس» =====

        [Fact]
        public void Reconcile_StampsGenerationAboveAgreement_AndGuardAllowsUpload()
        {
            string ancestor = P("ancestor.db");
            string live = P("live.db");
            MakeDb(ancestor, "agreed", "lineage-1", generation: 5);
            MakeDb(live, "restored-older", "lineage-1", generation: 3);
            var state = AgreedState(generation: 5);

            var result = GoogleDriveSyncService.ReconcileRestoredAsBaselineCore(
                live, ancestor, state);

            Assert.True(result.Success, result.Message);
            Assert.Equal(6, result.StampedGeneration);
            Assert.Equal("6", ReadMeta(live, "SyncGeneration"));
            // التنزيل المرحّل والتحذير أُلغيا، وآخر اتفاق فعلي لم يُزوَّر
            Assert.Null(state.PendingDownload);
            Assert.Null(state.LastWarningMessage);
            Assert.Null(state.LastWarningKind);
            Assert.Equal("AGREEDHASH", state.LastSyncedLocalHash);
            Assert.Equal("remotemd5", state.LastSyncedRemoteMd5);
            Assert.NotNull(state.LastRestoreReconciledUtc);

            // المزامنة التالية: درايف ما زال على الاتفاق المعروف (جيل 5)
            // فيسمح الحارس برفع المستعادة سليلةً مؤكدة بقرار صاحبها
            var guard = SyncUploadGuard.Evaluate(new SyncGuardInput
            {
                LocalHash = "RESTOREDHASH",
                RemoteHash = "AGREEDHASH",
                AncestorHash = "AGREEDHASH",
                LastSyncedLocalHash = state.LastSyncedLocalHash,
                LocalGeneration = result.StampedGeneration,
                RemoteGeneration = 5,
                AncestorGeneration = 5,
                RemoteKnown = true
            });
            Assert.Equal(SyncGuardDecision.AllowUpload, guard.Decision);
        }

        [Fact]
        public void Reconcile_DoesNotWeakenGuard_WhenDriveMovedBeyondKnownAgreement()
        {
            string ancestor = P("ancestor.db");
            string live = P("live.db");
            MakeDb(ancestor, "agreed", "lineage-1", generation: 5);
            MakeDb(live, "restored-older", "lineage-1", generation: 3);
            var state = AgreedState(generation: 5);

            var result = GoogleDriveSyncService.ReconcileRestoredAsBaselineCore(
                live, ancestor, state);
            Assert.True(result.Success, result.Message);

            // جهاز آخر رفع إلى درايف بعد آخر اتفاق معروف (جيل 9):
            // المصالحة لا تمنح حق الكتابة فوقه — الحارس يمنع كالمعتاد
            var guard = SyncUploadGuard.Evaluate(new SyncGuardInput
            {
                LocalHash = "RESTOREDHASH",
                RemoteHash = "NEWERHASH",
                AncestorHash = "AGREEDHASH",
                LastSyncedLocalHash = state.LastSyncedLocalHash,
                LocalGeneration = result.StampedGeneration,
                RemoteGeneration = 9,
                AncestorGeneration = 5,
                RemoteKnown = true
            });
            Assert.Equal(SyncGuardDecision.BlockRemoteNewer, guard.Decision);
        }

        [Fact]
        public void Reconcile_AdoptsRestoredIdentity_AndCreatesItWhenLegacy()
        {
            string foreign = P("foreign.db");
            MakeDb(foreign, "foreign-restore", "lineage-foreign", generation: 2);
            var state = AgreedState();
            var result = GoogleDriveSyncService.ReconcileRestoredAsBaselineCore(
                foreign, null, state);
            Assert.True(result.Success, result.Message);
            Assert.Equal("lineage-foreign", state.DatabaseId);
            Assert.Contains("سلالة مختلفة", result.Message);

            string legacy = P("legacy.db");
            MakeDb(legacy, "legacy-restore"); // بلا هوية ولا جيل
            var legacyState = AgreedState();
            var legacyResult = GoogleDriveSyncService.ReconcileRestoredAsBaselineCore(
                legacy, null, legacyState);
            Assert.True(legacyResult.Success, legacyResult.Message);
            Assert.False(string.IsNullOrEmpty(ReadMeta(legacy, "DatabaseId")));
            Assert.Equal(ReadMeta(legacy, "DatabaseId"), legacyState.DatabaseId);
            Assert.Equal(6, legacyResult.StampedGeneration);
        }

        [Fact]
        public void Reconcile_InvalidLiveDatabase_ChangesNothing()
        {
            string live = P("not-a-db.db");
            File.WriteAllText(live, "this is not sqlite at all, padding padding padding");
            var state = AgreedState();

            var result = GoogleDriveSyncService.ReconcileRestoredAsBaselineCore(
                live, null, state);

            Assert.False(result.Success);
            Assert.Null(result.StampedGeneration);
            Assert.NotNull(state.PendingDownload);
            Assert.NotNull(state.LastWarningMessage);
            Assert.Null(state.LastRestoreReconciledUtc);
        }

        // ===== كشف الاستعادة الأقدم =====

        [Fact]
        public void Detect_OlderGenerationDifferentContentSameLineage_True()
        {
            var state = AgreedState(generation: 5);
            Assert.True(GoogleDriveSyncService.LooksLikeRestoredOlderDatabase(
                state, "lineage-1", liveGeneration: 3, liveFingerprint: "OLDERHASH"));
            // نسخة legacy بلا جيل من نفس السلالة
            Assert.True(GoogleDriveSyncService.LooksLikeRestoredOlderDatabase(
                state, "lineage-1", liveGeneration: null, liveFingerprint: "OLDERHASH"));
        }

        [Fact]
        public void Detect_NormalDescendantOrSyncedOrForeign_False()
        {
            var state = AgreedState(generation: 5);
            // سليل طبيعي معدَّل: جيل محجوز أكبر من الاتفاق
            Assert.False(GoogleDriveSyncService.LooksLikeRestoredOlderDatabase(
                state, "lineage-1", liveGeneration: 6, liveFingerprint: "EDITEDHASH"));
            // نفس محتوى آخر اتفاق رغم جيل أقدم (استعادة النسخة المتزامنة نفسها)
            Assert.False(GoogleDriveSyncService.LooksLikeRestoredOlderDatabase(
                state, "lineage-1", liveGeneration: 3, liveFingerprint: "AGREEDHASH"));
            // سلالة غريبة: حارس القاعدة غير المعروفة لا المصالحة
            Assert.False(GoogleDriveSyncService.LooksLikeRestoredOlderDatabase(
                state, "lineage-other", liveGeneration: 3, liveFingerprint: "OLDERHASH"));
            // لا اتفاق سابق أصلاً
            Assert.False(GoogleDriveSyncService.LooksLikeRestoredOlderDatabase(
                new CloudSyncState(), "lineage-1", 3, "OLDERHASH"));
            Assert.False(GoogleDriveSyncService.LooksLikeRestoredOlderDatabase(
                null, "lineage-1", 3, "OLDERHASH"));
        }

        // ===== مهلة مزامنة الإغلاق =====

        [Fact]
        public async Task ExitSync_FastOperation_ReturnsItsResult()
        {
            var result = await GoogleDriveSyncService.RunSyncWithTimeoutAsync(
                _ => Task.FromResult(new CloudSyncResult
                {
                    Status = CloudSyncStatus.Uploaded,
                    Message = "تم الرفع"
                }),
                TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
            Assert.Equal(CloudSyncStatus.Uploaded, result.Status);
        }

        [Fact]
        public async Task ExitSync_CooperativeCancellation_ReportsTimeoutClearly()
        {
            var stopwatch = Stopwatch.StartNew();
            var result = await GoogleDriveSyncService.RunSyncWithTimeoutAsync(
                async token =>
                {
                    await Task.Delay(TimeSpan.FromMinutes(5), token);
                    return new CloudSyncResult { Status = CloudSyncStatus.Uploaded };
                },
                TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(2));
            stopwatch.Stop();

            Assert.Equal(CloudSyncStatus.Error, result.Status);
            Assert.Contains("مهلة مزامنة الإغلاق", result.Message);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5),
                $"الإلغاء التعاوني يجب أن يحرر الإغلاق سريعاً، أخذ {stopwatch.Elapsed}");
        }

        [Fact]
        public async Task ExitSync_OperationIgnoringCancellation_DoesNotHangShutdown()
        {
            var stopwatch = Stopwatch.StartNew();
            var result = await GoogleDriveSyncService.RunSyncWithTimeoutAsync(
                async _ =>
                {
                    // جزء لا يقبل الإلغاء (بصمة/دمج): يتجاهل الرمز تماماً
                    await Task.Delay(TimeSpan.FromMinutes(5));
                    return new CloudSyncResult { Status = CloudSyncStatus.Uploaded };
                },
                TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(300));
            stopwatch.Stop();

            Assert.Equal(CloudSyncStatus.Error, result.Status);
            Assert.Contains("مهلة مزامنة الإغلاق", result.Message);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5),
                $"ترك العمل يجب أن يحرر الإغلاق بعد المهلة+السماح، أخذ {stopwatch.Elapsed}");
        }

        // ===== مرشح استعادة فشل الترحيل =====

        [Fact]
        public void MigrationRestore_OnlyPreMigrationBackupOfThisRun()
        {
            Assert.True(App.IsPreMigrationBackupFileName(
                "backup_v2.15.2_to_pending_20261214_221600.db"));
            Assert.False(App.IsPreMigrationBackupFileName(
                "backup_20261214_221600.db")); // نسخة إغلاق
            Assert.False(App.IsPreMigrationBackupFileName(
                "backup_before_cloud_download_20261214_221600.db"));
            Assert.False(App.IsPreMigrationBackupFileName(null));

            string preMigration = P("backup_v2.15.2_to_pending_20261214_221600.db");
            Assert.Equal(preMigration, App.ChooseMigrationRestoreCandidate(
                preMigration, _ => true));
            // غير سليمة: لا مرشح، ولا سقوط لأحدث نسخة أخرى
            Assert.Null(App.ChooseMigrationRestoreCandidate(preMigration, _ => false));
            // لم تُنشأ نسخة ما قبل ترحيل هذا التشغيل: لا مرشح أبداً
            Assert.Null(App.ChooseMigrationRestoreCandidate(null, _ => true));
            Assert.Null(App.ChooseMigrationRestoreCandidate(
                P("backup_20261214_221600.db"), _ => true));
        }
    }
}
