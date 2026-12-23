using System;
using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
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

        [Fact]
        public void AdoptPaths_RefuseNewerCloudSchema_BothDirections()
        {
            // اعتماد محلي واعتماد سحابة يشتركان قرار الحارس نفسه
            string dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            string local = CreateDb(dir, "adopt-local.db", "m1");
            string cloud = CreateDb(dir, "adopt-cloud.db", "m1", "m2-cashflow");
            var refusal = GoogleDriveSyncService.SchemaGuardRefusal(
                local, cloud);
            Assert.NotNull(refusal);
            Assert.Equal(CloudSyncStatus.UnrecognizedLocalDatabase,
                refusal!.Status);
            Assert.Contains("حدّث البرنامج", refusal.Message);
            // محلي أحدث (ترقية): الاعتماد مسموح
            Assert.Null(GoogleDriveSyncService.SchemaGuardRefusal(
                cloud, local));
        }

        [Fact]
        public void Merge_TwoDevices_CashFlowItemsSurviveBothDirections()
        {
            string dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            string basePath = Path.Combine(dir, "cf-base.db");
            using (var ctx = NewContext(basePath))
                ctx.Database.EnsureCreated();
            string localPath = Path.Combine(dir, "cf-local.db");
            string cloudPath = Path.Combine(dir, "cf-cloud.db");
            File.Copy(basePath, localPath);
            File.Copy(basePath, cloudPath);
            // جهازان مختلفا الهوية حتى لا تتفرع سلسلة تدقيق واحدة
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable,
                "cccccccc-cccc-cccc-cccc-cccccccccccc");
            DeviceAuditIdentity.ResetCacheForTests();
            using (var ctx = NewContext(localPath))
            {
                ctx.CashFlowPlanItems.Add(new CashFlowPlanItem
                {
                    SourceKind = "Manual", Title = "بند جهاز أول",
                    Direction = CashFlowDirection.Outflow,
                    Amount = 1000, ExpectedDate = DateTime.Today.AddDays(5),
                    Certainty = CashFlowCertainty.Confirmed
                });
                ctx.SaveChanges();
            }
            Environment.SetEnvironmentVariable(
                DeviceAuditIdentity.DeviceIdEnvironmentVariable,
                "dddddddd-dddd-dddd-dddd-dddddddddddd");
            DeviceAuditIdentity.ResetCacheForTests();
            using (var ctx = NewContext(cloudPath))
            {
                ctx.CashFlowPlanItems.Add(new CashFlowPlanItem
                {
                    SourceKind = "ClientReceivable", SourceKey = "42",
                    Title = "مستحق جهاز ثانٍ",
                    Direction = CashFlowDirection.Inflow,
                    Amount = 2000, ExpectedDate = DateTime.Today.AddDays(9),
                    Certainty = CashFlowCertainty.Expected
                });
                ctx.SaveChanges();
            }
            foreach (var (a, b, outName) in new[]
            {
                (localPath, cloudPath, "cf-merged1.db"),
                (cloudPath, localPath, "cf-merged2.db")
            })
            {
                string output = Path.Combine(dir, outName);
                var result = new ThreeWayMergeService()
                    .Merge(basePath, a, b, output);
                Assert.True(result.IntegrityOk);
                using var merged = NewContext(output);
                var titles = merged.CashFlowPlanItems.AsNoTracking()
                    .Select(i => i.Title).OrderBy(x => x).ToList();
                Assert.Equal(2, titles.Count);
                Assert.Contains("بند جهاز أول", titles);
                Assert.Contains("مستحق جهاز ثانٍ", titles);
            }
        }

        private static AppDbContext NewContext(string path) =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={path};Pooling=False")
                .Options);
    }
}