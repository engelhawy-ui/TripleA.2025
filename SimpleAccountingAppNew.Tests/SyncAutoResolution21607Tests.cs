using System;
using System.IO;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.16.07: السحابة أحدث جيلًا والمحلي لم يتغير إلا بترحيل مخطط
    /// ⇒ تنزيل تلقائي لا تعارض يدوي؛ وتغيّر بيانات حقيقي ⇒ منع رفع
    /// (ثم دمج تلقائي في الخدمة) — الحارس نفسه لا يضعف.
    /// </summary>
    public class SyncAutoResolution21607Tests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "TripleA_SyncAuto_" + Guid.NewGuid().ToString("N"));

        public SyncAutoResolution21607Tests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string CreateDb(string name, params string[] statements)
        {
            string path = Path.Combine(_dir, name);
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            foreach (string sql in statements)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
            return path;
        }

        [Fact]
        public void Guard_RemoteNewer_LocalMigrationOnly_DownloadsAutomatically()
        {
            var result = SyncUploadGuard.Evaluate(new SyncGuardInput
            {
                LocalHash = "LOCAL-AFTER-MIGRATION",
                RemoteHash = "REMOTE",
                AncestorHash = "ANCESTOR",
                LocalGeneration = 11,
                RemoteGeneration = 14,
                AncestorGeneration = 11,
                RemoteKnown = true,
                LocalDataUnchangedSinceAncestor = true,
            });
            Assert.Equal(SyncGuardDecision.DownloadRemote, result.Decision);
        }

        [Fact]
        public void Guard_RemoteNewer_LocalDataChanged_StillBlocksUpload()
        {
            var result = SyncUploadGuard.Evaluate(new SyncGuardInput
            {
                LocalHash = "LOCAL-EDITED",
                RemoteHash = "REMOTE",
                AncestorHash = "ANCESTOR",
                LocalGeneration = 11,
                RemoteGeneration = 14,
                AncestorGeneration = 11,
                RemoteKnown = true,
                LocalDataUnchangedSinceAncestor = false,
            });
            Assert.Equal(SyncGuardDecision.BlockRemoteNewer, result.Decision);
            Assert.False(result.IsUploadAllowed);
        }

        [Fact]
        public void Guard_LocalNewer_RemoteUnchanged_UploadsAsUsual()
        {
            var result = SyncUploadGuard.Evaluate(new SyncGuardInput
            {
                LocalHash = "LOCAL-EDITED",
                RemoteHash = "ANCESTOR",
                AncestorHash = "ANCESTOR",
                LocalGeneration = 15,
                RemoteGeneration = 14,
                AncestorGeneration = 14,
                RemoteKnown = true,
            });
            Assert.Equal(SyncGuardDecision.AllowUpload, result.Decision);
        }

        [Fact]
        public void Comparison_MigrationOnly_IsNotDataChange()
        {
            string ancestor = CreateDb("ancestor.db",
                "CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);",
                "INSERT INTO Clients VALUES (1, 'أ'), (2, 'ب');",
                "CREATE TABLE _SyncMeta (Key TEXT PRIMARY KEY, Value TEXT);",
                "INSERT INTO _SyncMeta VALUES ('SyncGeneration', '11');");
            string local = CreateDb("local.db",
                "CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT, Notes TEXT, Score INTEGER NOT NULL DEFAULT 0);",
                "INSERT INTO Clients (Id, Name) VALUES (1, 'أ'), (2, 'ب');",
                "CREATE TABLE Partners (Id INTEGER PRIMARY KEY, Name TEXT);",
                "CREATE TABLE __EFMigrationsHistory (MigrationId TEXT PRIMARY KEY, ProductVersion TEXT);",
                "INSERT INTO __EFMigrationsHistory VALUES ('20261216090000_AddPartners', '8.0');",
                "CREATE TABLE _SyncMeta (Key TEXT PRIMARY KEY, Value TEXT);",
                "INSERT INTO _SyncMeta VALUES ('SyncGeneration', '12');");

            Assert.False(SyncDataComparison.HasUserDataChanges(ancestor, local));
        }

        [Fact]
        public void Comparison_RealEditOrNewRows_IsDataChange()
        {
            string ancestor = CreateDb("ancestor2.db",
                "CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);",
                "INSERT INTO Clients VALUES (1, 'أ');");
            string edited = CreateDb("edited.db",
                "CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);",
                "INSERT INTO Clients VALUES (1, 'أ معدّل');");
            string newTableRows = CreateDb("newrows.db",
                "CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);",
                "INSERT INTO Clients VALUES (1, 'أ');",
                "CREATE TABLE Partners (Id INTEGER PRIMARY KEY, Name TEXT);",
                "INSERT INTO Partners VALUES (1, 'شريك');");
            string newColumnValue = CreateDb("newcol.db",
                "CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT, Notes TEXT);",
                "INSERT INTO Clients VALUES (1, 'أ', 'ملاحظة كتبها المستخدم');");

            Assert.True(SyncDataComparison.HasUserDataChanges(ancestor, edited));
            Assert.True(SyncDataComparison.HasUserDataChanges(ancestor, newTableRows));
            Assert.True(SyncDataComparison.HasUserDataChanges(ancestor, newColumnValue));
        }
    }
}
