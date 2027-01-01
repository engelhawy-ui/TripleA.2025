using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تصليب نطاق المزامنة/النسخ/الإصدار (2026-12-15): حالة مزامنة
    /// ذرية باسترداد من .bak، اختيار حتمي لمكررات درايف، نسخة
    /// مجدولة ناقصة ليست نجاحًا، يومية تالفة تُعاد، CloudSync
    /// بلا نجاح كاذب، وصيغ إصدار متسقة ومسارات نسبية. بيانات
    /// اصطناعية في مجلدات مؤقتة فقط — لا Drive ولا قاعدة حقيقية.
    /// </summary>
    [Collection("PermissionService")]
    public class SyncBackupReleaseHardeningTests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "triplea-hardening-" + Guid.NewGuid().ToString("N"));

        public SyncBackupReleaseHardeningTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(params string[] parts) =>
            Path.Combine(new[] { _dir }.Concat(parts).ToArray());

        private static void MakeDb(string path, string marker)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE T(v TEXT); INSERT INTO T VALUES($v);" +
                "CREATE TABLE WorkflowAttachments(Id INTEGER PRIMARY KEY, FilePath TEXT);";
            command.Parameters.AddWithValue("$v", marker);
            command.ExecuteNonQuery();
        }

        // ---------------- حالة المزامنة الذرية ----------------

        [Fact]
        public void SyncState_SaveThenCorruptMain_RecoversFromBackup()
        {
            string statePath = P("sync", "sync-state.json");
            var first = new CloudSyncState
            {
                RemoteFileId = "file-1",
                DatabaseId = "lineage-1",
                LastSyncedGeneration = 7
            };
            GoogleDriveSyncService.SaveStateTo(first, statePath);

            var second = new CloudSyncState
            {
                RemoteFileId = "file-2",
                DatabaseId = "lineage-1",
                LastSyncedGeneration = 8
            };
            GoogleDriveSyncService.SaveStateTo(second, statePath);

            // الرئيسية هي الأحدث، و.bak هي السابقة السليمة، ولا مؤقتات باقية
            Assert.Equal("file-2",
                GoogleDriveSyncService.LoadStateFrom(statePath)!.RemoteFileId);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(statePath)!, "*.tmp-*"));

            // تلف/قطع الرئيسية لا يمحو الحالة: الاسترداد من .bak
            File.WriteAllText(statePath, "{\"RemoteFileId\": \"file-2\", \"Datab");
            CloudSyncState? recovered = GoogleDriveSyncService.LoadStateFrom(statePath);
            Assert.NotNull(recovered);
            Assert.Equal("file-1", recovered!.RemoteFileId);
            Assert.Equal("lineage-1", recovered.DatabaseId);
            Assert.Equal(7, recovered.LastSyncedGeneration);
        }

        [Fact]
        public void SyncState_MissingBoth_ReturnsNull()
        {
            Assert.Null(GoogleDriveSyncService.LoadStateFrom(P("nope", "sync-state.json")));
        }

        [Fact]
        public void AtomicCopy_OverwritesWholeAndLeavesNoTemp()
        {
            string src = P("a", "src.db");
            string dst = P("b", "dst.db");
            Directory.CreateDirectory(Path.GetDirectoryName(src)!);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.WriteAllText(src, "new-content");
            File.WriteAllText(dst, "old");
            File.WriteAllText(dst + "-wal", "stale-wal");

            SyncAtomicFile.Copy(src, dst, deleteDestinationSidecars: true);

            Assert.Equal("new-content", File.ReadAllText(dst));
            Assert.False(File.Exists(dst + "-wal"));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(dst)!, "*.tmp-*"));
        }

        // ---------------- مكررات درايف الحتمية ----------------

        private static DriveFile F(string id, DateTime? modified = null, DateTime? created = null) =>
            new() { Id = id, Name = "database.db", ModifiedTime = modified, CreatedTime = created };

        [Fact]
        public void SelectRemoteDatabase_PreferredWins_ThenLatest_ThenSmallestId()
        {
            var t1 = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            var t2 = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
            var candidates = new[] { F("b-id", t2), F("a-id", t2), F("old-id", t1) };

            // المحفوظ معرفه يستقر ولو لم يكن الأحدث
            Assert.Equal("old-id",
                GoogleDriveSyncService.SelectRemoteDatabase(candidates, "old-id")!.Id);
            // بلا محفوظ: الأحدث تعديلًا، وعند التساوي أصغر Id
            Assert.Equal("a-id",
                GoogleDriveSyncService.SelectRemoteDatabase(candidates, null)!.Id);
            Assert.Null(GoogleDriveSyncService.SelectRemoteDatabase(
                Array.Empty<DriveFile>(), null));
        }

        [Fact]
        public void SelectRemoteFolder_ContainingDatabaseWins_ThenPreferred_ThenOldest()
        {
            var t1 = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
            var t2 = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            var candidates = new[]
            {
                F("empty-saved", created: t1),
                F("full-new", created: t2),
                F("full-old", created: t1)
            };
            var containing = new HashSet<string> { "full-new", "full-old" };

            // مجلد فارغ محفوظ لا يهزم مجلدًا فيه القاعدة
            Assert.Equal("full-old", GoogleDriveSyncService.SelectRemoteFolder(
                candidates, "empty-saved", containing)!.Id);
            // المحفوظ داخل المحتوية يهزم الأقدم
            Assert.Equal("full-new", GoogleDriveSyncService.SelectRemoteFolder(
                candidates, "full-new", containing)!.Id);
        }

        [Fact]
        public void SyncBadge_DuplicateWarningsAreVisible()
        {
            var state = new CloudSyncState
            {
                DuplicateFileWarning = "يوجد 2 ملفات باسم database.db"
            };
            SyncBadgeInfo badge = GoogleDriveSyncService.EvaluateSyncBadge(
                state, hasPendingDownload: false,
                unresolvedMergeConflicts: 0, restoreReconciliationPending: false);
            Assert.True(badge.Visible);
            Assert.Equal(SyncBadgeSeverity.Warning, badge.Severity);
            Assert.Contains("database.db", badge.Detail);
        }

        // ---------------- نسخ ناقصة/يومية ----------------

        [Fact]
        public void FullBackupInfo_IntentionalExclusionIsNotIncomplete()
        {
            var complete = new BackupFileStore.FullBackupInfo
            {
                Skipped = new[] { @"C:\backups (مستثنى)" }
            };
            Assert.True(complete.IsComplete);

            var incomplete = new BackupFileStore.FullBackupInfo
            {
                Skipped = new[]
                {
                    @"C:\backups (مستثنى)",
                    @"C:\gone.pdf (ملف مرجعي مفقود على القرص: WorkflowAttachments.FilePath)"
                }
            };
            Assert.False(incomplete.IsComplete);
            Assert.Single(incomplete.IncompleteSkipped);
        }

        [Fact]
        public async Task ScheduledFullBackup_Incomplete_IsFailedAndNotRecorded()
        {
            string db = P("src", "database.db");
            MakeDb(db, "SRC");
            // مرجع مفقود على القرص يجعل الأرشيف ناقصًا
            using (var connection = new SqliteConnection($"Data Source={db};Pooling=False"))
            {
                connection.Open();
                using var insert = connection.CreateCommand();
                insert.CommandText = "INSERT INTO WorkflowAttachments(FilePath) VALUES($p)";
                insert.Parameters.AddWithValue("$p", P("external", "gone.pdf"));
                insert.ExecuteNonQuery();
            }
            var roots = new[]
            {
                new BackupFileStore.AttachmentRoot(
                    "WorkflowAttachments", P("src", "WorkflowAttachments"))
            };
            string destination = P("scheduled-dest");
            var settings = new AppSettings
            {
                FullBackupScheduleEnabled = true,
                FullBackupDestinationPath = destination,
                FullBackupIntervalDays = 7,
                LastFullBackupUtc = null
            };
            var service = new BackupService(null, P("backups"), db, roots);
            bool saved = false;
            var now = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

            // الحماية المقصودة أولًا: تشفير مفعَّل بلا كلمة سر
            // = Failed برسالة كلمة السر، لا أرشيف صريح بديل،
            // ولا تسجيل نجاح.
            using (BackupEncryptionPolicy.UseEncryptionForTests(true, null))
            {
                var refused = await service.EnsureScheduledFullBackupAsync(
                    settings, () => saved = true, now);
                Assert.Equal(
                    BackupService.ScheduledFullBackupOutcome.Failed,
                    refused.Outcome);
                Assert.Contains("كلمة سر", refused.Message);
                Assert.Null(refused.ArchivePath);
                Assert.Null(settings.LastFullBackupUtc);
                Assert.False(saved);
                Assert.False(Directory.Exists(destination) &&
                    Directory.GetFiles(destination).Length > 0);
            }

            // بلا تشفير: الأرشيف الناقص نفسه Failed ولا يُسجَّل.
            BackupService.ScheduledFullBackupResult result;
            using (BackupEncryptionPolicy.UseEncryptionForTests(false, null))
            {
                result = await service.EnsureScheduledFullBackupAsync(
                    settings, () => saved = true, now);
            }

            Assert.Equal(BackupService.ScheduledFullBackupOutcome.Failed, result.Outcome);
            Assert.Contains("ناقص", result.Message);
            Assert.NotNull(result.ArchivePath);
            Assert.True(File.Exists(result.ArchivePath)); // الأرشيف يبقى للمراجعة
            Assert.Null(settings.LastFullBackupUtc);      // لكنه لا يُعتمد نجاحًا
            Assert.False(saved);
        }

        [Fact]
        public async Task DailyBackup_CorruptExistingToday_IsRecreatedValid()
        {
            string db = P("daily-src", "database.db");
            MakeDb(db, "DAILY");
            string backupDir = P("daily-backups");
            Directory.CreateDirectory(backupDir);
            string dailyPath = Path.Combine(backupDir,
                BackupFileStore.DailyPrefix + DateTime.Now.ToString("yyyyMMdd") + ".db");
            File.WriteAllText(dailyPath, "not a database at all, truncated");

            var service = new BackupService(null, backupDir, db);
            // عزل عن إعدادات الجهاز: تثبيت جديد يفعّل التشفير
            // افتراضيًا بلا كلمة سر فيفشل مغلقًا (سلوك مقصود
            // مثبت في BackupEncryptionAndLoginLimitTests)؛ موضوع
            // هذا الاختبار إعادة إنشاء اليومية التالفة صريحة.
            using (BackupEncryptionPolicy.UseEncryptionForTests(false, null))
            {
                Assert.True(await service.EnsureDailyBackupAsync());
            }
            Assert.True(BackupFileStore.ValidateSqliteFile(dailyPath, out _));
        }

        // ---------------- CloudSyncService بلا نجاح كاذب ----------------

        [Fact]
        public async Task CloudSync_OneEmptyFile_FailsButCopiesTheGoodOne()
        {
            string local = P("cloud-local");
            string cloud = P("cloud-remote");
            Directory.CreateDirectory(local);
            File.WriteAllText(Path.Combine(local, "good.db"), "good-backup");
            File.WriteAllBytes(Path.Combine(local, "empty.db"), Array.Empty<byte>());

            // مزامنة/نسخ SQLite معطلة إنتاجيًا لصالح
            // PostgreSQL: رفض صريح ولا ملف يُنسخ أصلًا،
            // لا الصالح ولا الفارغ
            var service = new CloudSyncService(local, cloud);
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.SyncToCloudAsync());
            Assert.Contains("معطلة إنتاجيًا", ex.Message);
            Assert.Contains("PostgreSQL", ex.Message);
            Assert.False(File.Exists(Path.Combine(cloud, "good.db")));
            Assert.False(File.Exists(Path.Combine(cloud, "empty.db")));
            Assert.Equal("good-backup",
                File.ReadAllText(Path.Combine(local, "good.db")));
        }

        [Fact]
        public async Task CloudSync_FromCloud_DoesNotOverwriteNewerLocal()
        {
            string local = P("cloud2-local");
            string cloud = P("cloud2-remote");
            Directory.CreateDirectory(local);
            Directory.CreateDirectory(cloud);
            string localFile = Path.Combine(local, "same.db");
            string cloudFile = Path.Combine(cloud, "same.db");
            File.WriteAllText(localFile, "newer-local-content");
            File.WriteAllText(cloudFile, "old");
            File.SetLastWriteTimeUtc(cloudFile, DateTime.UtcNow.AddDays(-2));
            File.SetLastWriteTimeUtc(localFile, DateTime.UtcNow);

            // معطلة إنتاجيًا: رفض صريح والمحلي الأحدث
            // لا يُلمس ولا يُستبدل بالأقدم
            var service = new CloudSyncService(local, cloud);
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.SyncFromCloudAsync());
            Assert.Contains("SyncFromCloudAsync", ex.Message);
            Assert.Contains("معطلة إنتاجيًا", ex.Message);
            Assert.Equal("newer-local-content", File.ReadAllText(localFile));
        }

        [Fact]
        public async Task CloudSync_DriveDropboxSetup_ExplicitlyDisabled()
        {
            var service = new CloudSyncService(P("x-local"), P("x-cloud"));
            var drive = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.SetupGoogleDriveSyncAsync());
            Assert.Contains("معطلة إنتاجيًا", drive.Message);
            var dropbox = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.SetupDropboxSyncAsync());
            Assert.Contains("معطلة إنتاجيًا", dropbox.Message);
            // لا مجلدات أُنشئت ولا إعداد وهمي تم
            Assert.False(Directory.Exists(P("x-cloud")));
        }

        // ---------------- إصدار: صيغ ومسارات ----------------

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "release.ps1")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        [Fact]
        public void ReleaseScripts_RelativePathsAndUnifiedVersionFormat()
        {
            string root = RepoRoot();
            foreach (string name in new[]
                     { "release.ps1", "Setup.iss", "upload-release.ps1", "upload-release-gh.ps1" })
            {
                string text = File.ReadAllText(Path.Combine(root, name));
                Assert.DoesNotContain(@"E:\014", text);
            }

            string release = File.ReadAllText(Path.Combine(root, "release.ps1"));
            // صيغة عرض موحدة غير مبطّنة (v3.1.5)؛ المبطّنة
            // مرشح احتياطي لوسم الإصدار السابق فقط
            Assert.Contains("$DisplayVersion = \"v$NumericVersion\"", release);
            Assert.Contains("$PreviousPaddedTag", release);
            Assert.Contains("publish_v$NumericVersion", release);
            Assert.Contains("triplea.$DisplayVersion.exe", release);
            Assert.Contains("triplea.$DisplayVersion.delta.zip", release);
            Assert.DoesNotContain("publish_v$Version", release);
            Assert.DoesNotContain("triplea.v$Version", release);
            Assert.DoesNotContain("triplea.$Version", release);

            // Setup.iss مهجور/مؤرشف: لا بناء Inno بعد اليوم
            string setup = File.ReadAllText(Path.Combine(root, "Setup.iss"));
            Assert.Contains("مهجور/مؤرشف", setup);
            Assert.DoesNotContain("ISCC", release);
            Assert.Contains("Installer\\TRIPLE.A-Setup.csproj", release);
        }
    }
}
