using System;
using System.IO;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// حارس مخطط المزامنة (شرط سند 2069/2070): جهاز أقدم
    /// يُرفض ضد سحابة أحدث مخططًا، والترقية مسموحة.
    /// </summary>
    public class SyncSchemaGuardTests
    {
        [Fact]
        public void RemoteNewer_Refused()
        {
            var result = SyncSchemaGuard.Evaluate(
                new[] { "20261223030000_AddStageEstimatedBudget" },
                new[]
                {
                    "20261223030000_AddStageEstimatedBudget",
                    "20261223160000_AddAuditEntries"
                });
            Assert.False(result.Allowed);
            Assert.Contains(
                "20261223160000_AddAuditEntries",
                result.RemoteOnlyMigrations);
            Assert.Contains("حدّث البرنامج", result.Message);
        }

        [Fact]
        public void LocalNewer_UpgradeAllowed()
        {
            var result = SyncSchemaGuard.Evaluate(
                new[]
                {
                    "20261223030000_AddStageEstimatedBudget",
                    "20261223160000_AddAuditEntries"
                },
                new[] { "20261223030000_AddStageEstimatedBudget" });
            Assert.True(result.Allowed);
        }

        [Fact]
        public void SameSchema_Allowed()
        {
            var migrations = new[] { "20261223160000_AddAuditEntries" };
            Assert.True(SyncSchemaGuard.Evaluate(
                migrations, migrations).Allowed);
        }

        [Fact]
        public void RemoteWithoutHistory_LocalWithHistory_Allowed()
        {
            Assert.True(SyncSchemaGuard.Evaluate(
                new[] { "20261223160000_AddAuditEntries" },
                Array.Empty<string>()).Allowed);
            Assert.False(SyncSchemaGuard.Evaluate(
                Array.Empty<string>(),
                new[] { "20261223160000_AddAuditEntries" }).Allowed);
        }

        [Fact]
        public void Files_ReadMigrationsAndRefuseOlderLocal()
        {
            string dir = Path.Combine(
                Path.GetTempPath(),
                "triplea-schema-guard-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string local = CreateDb(dir, "local.db",
                    "20261223030000_AddStageEstimatedBudget");
                string remote = CreateDb(dir, "remote.db",
                    "20261223030000_AddStageEstimatedBudget",
                    "20261223160000_AddAuditEntries");
                Assert.False(SyncSchemaGuard
                    .EvaluateFiles(local, remote).Allowed);
                Assert.True(SyncSchemaGuard
                    .EvaluateFiles(remote, local).Allowed);
                // ملف غير قابل للقراءة: رفض صريح لا سماح صامت
                Assert.False(SyncSchemaGuard.EvaluateFiles(
                    Path.Combine(dir, "missing.db"), remote).Allowed);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static string CreateDb(
            string dir, string name, params string[] migrations)
        {
            string path = Path.Combine(dir, name);
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Pooling = false
            };
            using var connection = new SqliteConnection(builder.ToString());
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText =
                "CREATE TABLE __EFMigrationsHistory " +
                "(MigrationId TEXT NOT NULL PRIMARY KEY, " +
                "ProductVersion TEXT NOT NULL)";
            create.ExecuteNonQuery();
            foreach (string migration in migrations)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText =
                    "INSERT INTO __EFMigrationsHistory VALUES ($id, '9.0.8')";
                insert.Parameters.AddWithValue("$id", migration);
                insert.ExecuteNonQuery();
            }
            return path;
        }
    }
}
