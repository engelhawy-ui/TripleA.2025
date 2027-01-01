using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تحقق شامل لقاعدة البيانات (مسار الاختبارات 2026-12-26):
    /// إنشاء قاعدة جديدة فارغة، ترحيل قاعدة موجودة ببيانات،
    /// غياب الفهارس المكررة، ونموذج التشغيل مقابل اللقطة
    /// بصفر فروق. يكمل MigrationsModelConsistencyTests.
    /// </summary>
    public class DatabaseMigrationVerificationTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-db-verify-" + Guid.NewGuid().ToString("N"));

        public DatabaseMigrationVerificationTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            return new AppDbContext(options);
        }

        [Fact]
        public void FreshEmptyDatabase_MigratesClean_IntegrityOk()
        {
            using var context = NewContext("fresh.db");
            context.Database.Migrate();

            Assert.Empty(context.Database.GetPendingMigrations());
            Assert.False(context.Database.HasPendingModelChanges());
            Assert.Equal("ok", Scalar(context, "PRAGMA integrity_check"));
            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM pragma_foreign_key_check")));
            long tables = Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' " +
                "AND name NOT LIKE 'sqlite_%'"));
            Assert.True(tables > 50, $"جداول قليلة غير متوقعة: {tables}");
        }

        [Fact]
        public void ExistingDatabase_MigratesForward_PreservingData()
        {
            using var context = NewContext("existing.db");
            var migrator = context.GetService<IMigrator>();

            // قاعدة موجودة عند نقطة قبل بنود 26 ديسمبر، ببيانات.
            migrator.Migrate("20261224010000_AddChangeOrders");
            context.Database.ExecuteSqlRaw(
                "INSERT INTO AppMetaEntries (Key, Value, LastUpdated) " +
                "VALUES ('verify-key', 'verify-value', '2026-12-26')");

            migrator.Migrate();

            Assert.Empty(context.Database.GetPendingMigrations());
            Assert.False(context.Database.HasPendingModelChanges());
            Assert.Equal("verify-value", Scalar(context,
                "SELECT Value FROM AppMetaEntries " +
                "WHERE Key='verify-key'"));
            Assert.Equal("ok", Scalar(context, "PRAGMA integrity_check"));
        }

        [Fact]
        public void MigratedSchema_HasNoDuplicateIndexes()
        {
            using var context = NewContext("indexes.db");
            context.Database.Migrate();

            var seen = new Dictionary<string, string>();
            var duplicates = new List<string>();
            using var connection = new SqliteConnection(
                $"Data Source={Path.Combine(_dir, "indexes.db")};" +
                "Mode=ReadOnly;Pooling=False");
            connection.Open();

            var indexes = new List<(string Name, string Table, bool Unique)>();
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT name, tbl_name FROM sqlite_master " +
                    "WHERE type='index' AND sql IS NOT NULL";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    indexes.Add((reader.GetString(0),
                        reader.GetString(1), false));
            }

            foreach (var (name, table, _) in indexes)
            {
                var columns = new List<string>();
                using var cmd = connection.CreateCommand();
                cmd.CommandText = $"PRAGMA index_info(\"{name}\")";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    columns.Add(reader.GetString(2));

                string signature = table + "(" +
                    string.Join(",", columns) + ")";
                if (seen.TryGetValue(signature, out string? other))
                    duplicates.Add($"{other} = {name} على {signature}");
                else
                    seen[signature] = name;
            }

            Assert.True(duplicates.Count == 0,
                "فهارس مكررة: " + string.Join("؛ ", duplicates));
        }

        [Fact]
        public void RuntimeModelVersusSnapshot_ZeroDifferences()
        {
            using var context = NewContext("differ.db");
            var differ = context.GetService<IMigrationsModelDiffer>();
            var snapshot = context.GetService<IMigrationsAssembly>()
                .ModelSnapshot;
            Assert.NotNull(snapshot);

            var initializer = context.GetService<IModelRuntimeInitializer>();
            var snapshotModel = initializer.Initialize(
                snapshot!.Model, designTime: true, validationLogger: null);
            // نموذج وقت التصميم لا read-optimized: الثاني
            // لا يحمل إعدادات كاملة فيرمي عند قراءتها
            var differences = differ.GetDifferences(
                snapshotModel.GetRelationalModel(),
                context.GetService<IDesignTimeModel>().Model
                    .GetRelationalModel());
            Assert.Empty(differences);
        }

        private static object? Scalar(AppDbContext context, string sql)
        {
            using var cmd = context.Database.GetDbConnection()
                .CreateCommand();
            cmd.CommandText = sql;
            if (cmd.Connection!.State != System.Data.ConnectionState.Open)
                cmd.Connection.Open();
            return cmd.ExecuteScalar();
        }
    }
}
