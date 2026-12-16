using System;
using System.IO;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.16.09: اعتماد نسخة السحابة يعمل حتى لو القاعدة المحلية تالفة
    /// (SQLite Error 11) — نسخة أمان خام دون فتحها، ولا قراءة/مقارنة لها
    /// عند تطبيق التنزيل المرحّل باعتماد صريح.
    /// </summary>
    public class AdoptCloudCorruptLocal21609Tests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "triplea-adopt-corrupt-" + Guid.NewGuid().ToString("N"));

        public AdoptCloudCorruptLocal21609Tests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(string name) => Path.Combine(_dir, name);

        private static void Sql(string path, string sql)
        {
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static string Query(string path, string sql)
        {
            using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar()?.ToString() ?? string.Empty;
        }

        [Fact]
        public void RawSafetyCopy_CorruptFile_CopiesBytesAndSidecarsWithoutOpening()
        {
            string live = P("live.db"), backup = P("backup.db");
            byte[] garbage = new byte[4096];
            new Random(7).NextBytes(garbage);
            File.WriteAllBytes(live, garbage);
            File.WriteAllText(live + "-wal", "wal-bytes");

            GoogleDriveSyncService.CreateRawSafetyCopy(live, backup);

            Assert.Equal(garbage, File.ReadAllBytes(backup));
            Assert.Equal("wal-bytes", File.ReadAllText(backup + "-wal"));
        }

        [Fact]
        public void ExplicitAdopt_CorruptLive_AppliesStagedCloud()
        {
            string live = P("live.db"), staged = P("pending.db");
            // قاعدة حية تالفة: بايتات عشوائية لا تُفتح SQLite أصلًا
            byte[] garbage = new byte[8192];
            new Random(11).NextBytes(garbage);
            File.WriteAllBytes(live, garbage);
            File.WriteAllText(live + "-wal", "stale-wal");

            Sql(staged,
                "CREATE TABLE T(Id INTEGER PRIMARY KEY, V TEXT);" +
                "INSERT INTO T VALUES(1,'cloud');" +
                "CREATE TABLE _SyncMeta(Key TEXT PRIMARY KEY, Value TEXT);" +
                "INSERT INTO _SyncMeta VALUES('DatabaseId','lineage-1');" +
                "INSERT INTO _SyncMeta VALUES('SyncGeneration','15');");

            var state = new CloudSyncState
            {
                DatabaseId = "lineage-1",
                LastSyncedLocalHash = "old-hash-of-corrupt-local",
                LastSyncedRemoteMd5 = "remotemd5",
                PendingDownload = new PendingDownloadInfo
                {
                    RemoteFileId = "file-1",
                    RemoteMd5 = "remotemd5",
                    StagedFileHash = GoogleDriveSyncService.ComputeSha256(staged),
                    DatabaseId = "lineage-1",
                    ContentFingerprint = GoogleDriveSyncService.ComputeContentFingerprint(staged),
                    Generation = 15,
                    ExplicitAdopt = true,
                    StagedUtc = DateTime.UtcNow
                }
            };

            var result = GoogleDriveSyncService.ApplyPendingDownloadCore(
                staged, live, P("ancestor.db"), P("backup"), P("quarantine"),
                state, encryptBackup: false);

            Assert.True(result.Applied, result.Warning);
            Assert.Equal("cloud", Query(live, "SELECT V FROM T"));
            Assert.False(File.Exists(live + "-wal"), "جانبيات التالفة حُذفت");
            Assert.NotNull(result.BackupPath);
            Assert.Equal(garbage, File.ReadAllBytes(result.BackupPath!));
            Assert.Null(state.PendingDownload);
        }
    }
}
