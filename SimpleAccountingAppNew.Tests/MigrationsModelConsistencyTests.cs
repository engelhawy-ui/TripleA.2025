using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بوابة منع تكرار سلسلة أعطال 2026-12-26 (OwnersAssociation
    /// .Charges ثم PendingModelChanges ثم فهرس مكرر): سببها
    /// الجذري أن ملفات Designer لترحيلات متوازية أُعيد توليدها
    /// بالنموذج النهائي كلها، فانهار تسلسل نماذج الهدف،
    /// وأُضيف ترحيل يعيد إنشاء فهارس موجودة أصلًا.
    ///
    /// هذه الاختبارات تفرض دائمًا:
    /// 1) نموذج التشغيل يطابق اللقطة (صفر فروق).
    /// 2) قاعدة فارغة تُرحَّل كاملة من الصفر ومخططها الفعلي
    ///    (جداول/فهارس/أعمدة بأنواعها وقابليتها للNULL) يطابق
    ///    مخطط النموذج نفسه (EnsureCreated) بلا انحراف.
    /// 3) كل ترحيل من 20261226120000 فصاعدًا يبني نموذجه
    ///    الهدف فعلًا: فروق differ بين هدف السابق وهدفه تساوي
    ///    عمليات Up فيه (عدا AlignSchemaWithModel الموثَّق:
    ///    عمليات إصلاح مخطط هدفه اللقطة كما هي).
    /// 4) معرفات الترحيلات فريدة ومرتبة ترتيبًا صارمًا بلا
    ///    طوابع زمنية مكررة جديدة (الزوج التاريخي 1900 وحده
    ///    مستثنى لأنه مطبق أصلًا وإعادة تسميته تكسر القواعد).
    /// 5) سلسلة 26 ديسمبر تنزل Down حتى ما قبلها وتصعد Up
    ///    من جديد ببيانات محفوظة ومخطط مطابق للنموذج.
    /// 6) خدمة الترحيل الواحدة ترفض صراحة مخططًا بلا سجل
    ///    ترحيلات (EnsureCreated) وسجلًا فيه ترحيل مجهول
    ///    (قاعدة من إصدار أحدث) — بلا أي تغيير في الحالتين.
    /// </summary>
    public class MigrationsModelConsistencyTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-migrations-consistency-" + Guid.NewGuid().ToString("N"));

        public MigrationsModelConsistencyTests() =>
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
        public void RuntimeModelMatchesSnapshot_NoPendingModelChanges()
        {
            using var context = NewContext("pending.db");
            Assert.False(context.Database.HasPendingModelChanges());
        }

        [Fact]
        public void FreshDatabase_MigratesFully_AndSchemaMatchesModel()
        {
            string migratedPath = Path.Combine(_dir, "migrated.db");
            using (var context = NewContext("migrated.db"))
            {
                context.Database.Migrate();
                Assert.Empty(context.Database.GetPendingMigrations());
                Assert.False(context.Database.HasPendingModelChanges());
            }

            string ensurePath = Path.Combine(_dir, "ensure.db");
            using (var context = NewContext("ensure.db"))
            {
                context.Database.EnsureCreated();
            }

            Assert.Equal(
                SchemaSignature(ensurePath),
                SchemaSignature(migratedPath));
        }

        [Fact]
        public void RecentMigrations_EachBuildsItsTargetModel()
        {
            using var context = NewContext("differ.db");
            var assembly = context.GetService<IMigrationsAssembly>();
            var differ = context.GetService<IMigrationsModelDiffer>();
            var initializer = context.GetService<IModelRuntimeInitializer>();

            IModel? previous = null;
            foreach (var (id, type) in assembly.Migrations)
            {
                var migration = assembly.CreateMigration(
                    type, context.Database.ProviderName);
                var target = initializer.Initialize(
                    migration.TargetModel,
                    designTime: true, validationLogger: null);

                if (string.CompareOrdinal(id, "20261226120000") >= 0
                    && id != "20261226210000_AlignSchemaWithModel")
                {
                    var expected = differ.GetDifferences(
                            previous?.GetRelationalModel(),
                            target.GetRelationalModel())
                        .SelectMany(Signatures).OrderBy(s => s).ToList();
                    var actual = migration.UpOperations
                        .SelectMany(Signatures).OrderBy(s => s).ToList();
                    Assert.True(expected.SequenceEqual(actual),
                        $"{id}: differ لا يطابق عمليات Up.\n" +
                        "متوقع: " + string.Join(" | ", expected) + "\n" +
                        "فعلي: " + string.Join(" | ", actual));
                }
                previous = target;
            }
        }

        [Fact]
        public void MigrationIds_UniqueStrictlyOrdered_NoNewDuplicateTimestamps()
        {
            using var context = NewContext("ids.db");
            var ids = context.Database.GetMigrations().ToList();

            Assert.True(ids.Count > 100,
                $"ترحيلات قليلة غير متوقعة: {ids.Count}");
            Assert.Equal(ids.Count,
                ids.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(
                ids.OrderBy(id => id, StringComparer.Ordinal).ToList(),
                ids);
            foreach (string id in ids)
                Assert.Matches(@"^\d{14}_.+", id);

            // الطابع المكرر الوحيد المسموح تاريخيًا: ترحيلا
            // 20261226190000 مطبقان أصلًا، وترتيب EF بينهما
            // حتمي بالمعرف الكامل؛ أي تكرار جديد ممنوع.
            var duplicateTimestamps = ids
                .GroupBy(id => id.Substring(0, 14))
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            Assert.Equal(
                new[] { "20261226190000" }, duplicateTimestamps);
        }

        // قرار سند 2026-12-28: لا قائمة سماح في حارس الترحيل
        // للترحيلات القديمة الثلاثة المطبقة في قاعدة المكتب
        // والغائبة من الكود؛ البديل كلاسات هجرة فارغة بنفس
        // المعرّفات. آثارها مثبتة من المخطط الفعلي المجهّل:
        // TreasuryAccounts وSupplierPayments موجودان بأعمدتهما
        // وروابطهما، ونماذج الهدف المحيطة بكل ترحيل لا تختلف
        // بسببه (فرق differ صفر)، فالفراغ آمن على قاعدة المكتب
        // (مطبقة أصلًا) وعلى قاعدة جديدة (لا أثر متبقٍ).
        [Fact]
        public void LegacyOfficeMigrations_KnownEmptyAndZeroDiffer()
        {
            string[] legacyIds =
            {
                "20250821164531_AddTreasuryAccounts",
                "20250909105720_UpdateSupplierPayments",
                "20250929114412_RemoveCalculatedFields"
            };
            using var context = NewContext("legacy.db");
            var known = context.Database.GetMigrations().ToList();
            foreach (string id in legacyIds)
                Assert.Contains(id, known);

            var assembly = context.GetService<IMigrationsAssembly>();
            var differ = context.GetService<IMigrationsModelDiffer>();
            var initializer = context.GetService<IModelRuntimeInitializer>();
            IModel? previous = null;
            foreach (var (id, type) in assembly.Migrations)
            {
                var migration = assembly.CreateMigration(
                    type, context.Database.ProviderName);
                var target = initializer.Initialize(
                    migration.TargetModel,
                    designTime: true, validationLogger: null);
                if (legacyIds.Contains(id))
                {
                    Assert.Empty(migration.UpOperations);
                    Assert.Empty(migration.DownOperations);
                    Assert.Empty(differ.GetDifferences(
                        previous?.GetRelationalModel(),
                        target.GetRelationalModel()));
                }
                previous = target;
            }
        }

        [Fact]
        public void RecentChain_DownToPreDecember26_AndBackUp_PreservesDataAndSchema()
        {
            const string floor = "20261224010000_AddChangeOrders";
            string path = Path.Combine(_dir, "downup.db");
            using (var context = NewContext("downup.db"))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate();
                Assert.Empty(context.Database.GetPendingMigrations());
                context.Database.ExecuteSqlRaw(
                    "INSERT INTO AppMetaEntries (Key, Value, LastUpdated) " +
                    "VALUES ('downup-key', 'downup-value', '2026-12-26')");

                // النزول عبر كل سلسلة 26 ديسمبر: Down كل ترحيل
                // فيها يُنفَّذ فعلًا لا يُقرأ فقط.
                migrator.Migrate(floor);
                Assert.Equal(floor,
                    context.Database.GetAppliedMigrations().Last());
                Assert.NotEmpty(context.Database.GetPendingMigrations());
                Assert.Equal("downup-value", Scalar(context,
                    "SELECT Value FROM AppMetaEntries " +
                    "WHERE Key = 'downup-key'"));
                Assert.Equal("ok", Scalar(context,
                    "PRAGMA integrity_check"));
                Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                    "SELECT COUNT(*) FROM pragma_foreign_key_check")));

                migrator.Migrate();
                Assert.Empty(context.Database.GetPendingMigrations());
                Assert.False(context.Database.HasPendingModelChanges());
                Assert.Equal("downup-value", Scalar(context,
                    "SELECT Value FROM AppMetaEntries " +
                    "WHERE Key = 'downup-key'"));
                Assert.Equal("ok", Scalar(context,
                    "PRAGMA integrity_check"));
            }

            string ensurePath = Path.Combine(_dir, "downup-ensure.db");
            using (var context = NewContext("downup-ensure.db"))
                context.Database.EnsureCreated();
            Assert.Equal(
                SchemaSignature(ensurePath), SchemaSignature(path));
        }

        [Fact]
        public void MigrationService_RefusesEnsureCreatedSchemaWithoutHistory()
        {
            using var context = NewContext("ensurecreated.db");
            context.Database.EnsureCreated();
            Assert.Empty(context.Database.GetAppliedMigrations());

            var ex = Assert.Throws<InvalidOperationException>(
                () => DatabaseMigrationService.Migrate(context));
            Assert.Contains("بلا أي سجل ترحيلات", ex.Message);

            // الرفض بلا تغيير: لا سجل أُنشئ والمخطط كما هو.
            Assert.Empty(context.Database.GetAppliedMigrations());
            Assert.True(Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM sqlite_master " +
                "WHERE type = 'table' AND name = 'Clients'")) == 1);
        }

        [Fact]
        public void MigrationService_RefusesUnknownAppliedMigration()
        {
            using var context = NewContext("future.db");
            DatabaseMigrationService.Migrate(context);
            Assert.Empty(context.Database.GetPendingMigrations());
            context.Database.ExecuteSqlRaw(
                "INSERT INTO \"__EFMigrationsHistory\" " +
                "(MigrationId, ProductVersion) VALUES " +
                "('29990101000000_FromFutureVersion', '9.0.8')");

            var ex = Assert.Throws<InvalidOperationException>(
                () => DatabaseMigrationService.Migrate(context));
            Assert.Contains("29990101000000_FromFutureVersion",
                ex.Message);

            // الرفض بلا تغيير: الصف المجهول باقٍ كما هو.
            Assert.Contains("29990101000000_FromFutureVersion",
                context.Database.GetAppliedMigrations());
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

        // CreateTable بمفاتيح أجنبية مضمّنة يكافئ CreateTable
        // ثم AddForeignKey منفصلة (differ يفصلها عند الدورات).
        private static IEnumerable<string> Signatures(MigrationOperation op)
        {
            if (op is CreateTableOperation create)
            {
                yield return $"CreateTable:{create.Name}";
                foreach (var fk in create.ForeignKeys)
                    yield return $"AddFK:{fk.Name}@{create.Name}";
                yield break;
            }
            yield return Signature(op);
        }

        private static string Signature(MigrationOperation op) => op switch
        {
            DropTableOperation o => $"DropTable:{o.Name}",
            AddColumnOperation o => $"AddColumn:{o.Table}.{o.Name}",
            DropColumnOperation o => $"DropColumn:{o.Table}.{o.Name}",
            AlterColumnOperation o => $"AlterColumn:{o.Table}.{o.Name}",
            CreateIndexOperation o => $"CreateIndex:{o.Name}@{o.Table}",
            DropIndexOperation o => $"DropIndex:{o.Name}@{o.Table}",
            AddForeignKeyOperation o => $"AddFK:{o.Name}@{o.Table}",
            DropForeignKeyOperation o => $"DropFK:{o.Name}@{o.Table}",
            _ => op.GetType().Name
        };

        private static List<string> SchemaSignature(string path)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            var lines = new List<string>();
            var tables = new List<string>();
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT type, name, tbl_name FROM sqlite_master " +
                    "WHERE name NOT LIKE 'sqlite_%' " +
                    "AND name NOT LIKE '__EFMigrations%' ORDER BY type, name";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    lines.Add(
                        $"{reader.GetString(0)}:{reader.GetString(1)}" +
                        $"@{reader.GetString(2)}");
                    if (reader.GetString(0) == "table")
                        tables.Add(reader.GetString(1));
                }
            }
            foreach (string table in tables)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    lines.Add(
                        $"col:{table}.{reader.GetString(1)}" +
                        $":{reader.GetString(2)}" +
                        $":notnull={reader.GetInt32(3)}" +
                        $":pk={reader.GetInt32(5)}");
            }
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }
    }
}
