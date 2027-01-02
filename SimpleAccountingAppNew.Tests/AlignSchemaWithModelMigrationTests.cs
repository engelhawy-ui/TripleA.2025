using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// ترحيل 20261226210000_AlignSchemaWithModel على قاعدة
    /// اصطناعية عند النقطة السابقة له مباشرة، ببيانات قديمة
    /// بالحالات التي كان المخطط يسمح بها والنموذج لا:
    /// 1) SupervisionContracts.FeeType أرقام قديمة في عمود
    ///    INTEGER (0/1/2 ذات المصدر، و3/7 بلا مصدر) ونص
    ///    عربي قائم — Up يحوّل ذا المصدر وحده ويترك غير
    ///    المعروف كما هو، وDown يعيد النصين ذوي المصدر
    ///    لرقميهما دون اختراع ترقيم لغيرهما.
    /// 1ب) SuppliersOrContractors.Balance غير الصفري
    ///    يُؤرشف في AppMetaEntries قبل حذف العمود
    ///    ويُستعاد عند Down، لا يُحذف صامتًا.
    /// 2) ChangeOrderEvents.Id بقيم NULL/فارغة في مفتاح
    ///    أساسي كان قابلًا لـNULL — Up يمنحها معرّفات GUID
    ///    فريدة قبل فرض NOT NULL دون حذف حدث تدقيق.
    /// 3) LicenseCostItems بقيم NULL بعد Up — Down يملؤها
    ///    بمعناها المعتمد في النموذج (2024-01-01 وفعّال)
    ///    قبل فرض NOT NULL فلا يفشل الرجوع.
    /// لا قاعدة حية ولا بيانات مكتب.
    /// </summary>
    public class AlignSchemaWithModelMigrationTests : IDisposable
    {
        private const string PreviousMigration =
            "20261226200000_AddMissingFkIndexes";
        private const string TargetMigration =
            "20261226210000_AlignSchemaWithModel";
        private const string KnownEventId =
            "11111111-2222-3333-4444-555555555555";

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-align-schema-" + Guid.NewGuid().ToString("N"));

        public AlignSchemaWithModelMigrationTests() =>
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

        // قاعدة عند النقطة السابقة للترحيل، مزروعة بالحالات
        // القديمة. تُعطَّل المفاتيح الأجنبية على اتصال السياق
        // نفسه لأن الصفوف المزروعة اصطناعية بلا آباء، والهدف
        // سلوك الترحيل على القيم لا سلامة العلاقات.
        private AppDbContext SeedLegacyDatabase(string name)
        {
            var context = NewContext(name);
            var migrator = context.GetService<IMigrator>();
            migrator.Migrate(PreviousMigration);

            DisableForeignKeys(context);

            // FeeType: 0 غير محدد، 1 مبلغ مقطوع، 2 نسبة
            // مئوية (الترقيم ذو المصدر وحده)، 3 و7 بلا
            // مصدر فلا معنى مخترعًا لهما، ونصان عربيان
            // قائمان أصلًا في عمود INTEGER.
            context.Database.ExecuteSqlRaw(@"
INSERT INTO SupervisionContracts
    (ID, ContractId, ClientId, EngineerId, ContractDate,
     FeeType, FeeAmount, FullContractText,
     CreatedDate, LastModifiedDate)
VALUES
    (1, 101, 1, 1, '2026-01-01', 0, 0, '',
     '2026-01-01', '2026-01-01'),
    (2, 102, 1, 1, '2026-01-01', 1, 0, '',
     '2026-01-01', '2026-01-01'),
    (3, 103, 1, 1, '2026-01-01', 2, 0, '',
     '2026-01-01', '2026-01-01'),
    (4, 104, 1, 1, '2026-01-01', 3, 0, '',
     '2026-01-01', '2026-01-01'),
    (5, 105, 1, 1, '2026-01-01', 7, 0, '',
     '2026-01-01', '2026-01-01'),
    (6, 106, 1, 1, '2026-01-01', 'نسبة مئوية', 0, '',
     '2026-01-01', '2026-01-01'),
    (7, 107, 1, 1, '2026-01-01', 'راتب شهري', 0, '',
     '2026-01-01', '2026-01-01');");

            // أرصدة موردين: غير صفري موجب وسالب وصفر —
            // غير الصفري وحده يُؤرشف قبل حذف العمود
            context.Database.ExecuteSqlRaw(@"
INSERT INTO SuppliersOrContractors
    (ID, Name, Type, CreatedDate, LastModifiedDate, Balance)
VALUES
    (1, 'مورد أول', 'مورد', '2026-01-01', '2026-01-01', 123.45),
    (2, 'مورد ثانٍ', 'مورد', '2026-01-01', '2026-01-01', 0),
    (3, 'مقاول ثالث', 'مقاول', '2026-01-01', '2026-01-01', -50.25);");

            // أحداث تدقيق بمعرّفات NULL (مرتين) وفارغ ومسافات
            // ومعرّف سليم يجب ألا يتغير.
            context.Database.ExecuteSqlRaw($@"
INSERT INTO ChangeOrderEvents
    (Id, ChangeOrderId, ProjectId, EventType,
     OccurredAtUtc, IsExceptionalApproval)
VALUES
    (NULL, 1, 1, 'Created', '2026-01-01', 0),
    (NULL, 1, 1, 'Issued', '2026-01-02', 0),
    ('', 1, 1, 'Approved', '2026-01-03', 0),
    ('   ', 1, 1, 'Rejected', '2026-01-04', 0),
    ('{KnownEventId}', 1, 1, 'Created', '2026-01-05', 0);");

            context.Database.ExecuteSqlRaw(@"
INSERT INTO LicenseCostItems
    (Id, ItemName, UnitPrice, EffectiveFrom, IsActive,
     LastUpdated)
VALUES
    (9001, 'بند تجريبي', 10, '2025-06-01 00:00:00', 0,
     '2026-01-01');");

            return context;
        }

        [Fact]
        public void Up_ConvertsLegacyFeeTypeCodes_ToApprovedTexts()
        {
            using var context = SeedLegacyDatabase("up-fee.db");
            context.GetService<IMigrator>().Migrate(TargetMigration);

            Assert.Equal("مبلغ مقطوع", FeeTypeOf(context, 1));
            Assert.Equal("مبلغ مقطوع", FeeTypeOf(context, 2));
            Assert.Equal("نسبة مئوية", FeeTypeOf(context, 3));
            // 3 بلا مصدر ترقيم: لا يُخترع له «راتب شهري»
            Assert.Equal("3", FeeTypeOf(context, 4));
            // غير المعروف يبقى كما هو دون اختراع معنى.
            Assert.Equal("7", FeeTypeOf(context, 5));
            // النص العربي القائم لا يُمس.
            Assert.Equal("نسبة مئوية", FeeTypeOf(context, 6));
            Assert.Equal("راتب شهري", FeeTypeOf(context, 7));

            // العمود صار TEXT فعلًا والقيم نصية التخزين.
            Assert.Equal("TEXT", ColumnType(
                context, "SupervisionContracts", "FeeType"));
            Assert.Equal("text", Scalar(context,
                "SELECT typeof(FeeType) FROM SupervisionContracts " +
                "WHERE ID = 3"));
        }

        [Fact]
        public void Up_ArchivesNonZeroSupplierBalances_BeforeDrop()
        {
            using var context = SeedLegacyDatabase("up-balance.db");
            context.GetService<IMigrator>().Migrate(TargetMigration);

            // العمود حُذف من المخطط فعلًا
            Assert.Null(ColumnType(
                context, "SuppliersOrContractors", "Balance"));
            // وغير الصفري محفوظ في الأرشيف بمعرف صاحبه،
            // والصفر وحده لا يدخله
            string archive = Scalar(context,
                "SELECT Value FROM AppMetaEntries WHERE Key = " +
                "'archived-supplier-or-contractor-balances'")
                ?.ToString() ?? string.Empty;
            Assert.Contains("\"id\":1", archive);
            Assert.Contains("123.45", archive);
            Assert.Contains("\"id\":3", archive);
            Assert.Contains("-50.25", archive);
            Assert.DoesNotContain("\"id\":2", archive);
        }

        [Fact]
        public void Up_MergesExistingArchive_AndDownKeepsUnrestored()
        {
            using var context = SeedLegacyDatabase("archive-merge.db");
            // أرشيف قائم: قيد لصاحب غائب (9) وقيد قديم
            // للمورد 3 تناقضه قيمة العمود الحالية
            // JSON كباراميتر: أقواسه داخل نص ExecuteSqlRaw
            // تُقرأ مواضع String.Format فتكسر التنفيذ
            context.Database.ExecuteSqlRaw(@"
INSERT INTO AppMetaEntries (Key, Value, LastUpdated)
VALUES ('archived-supplier-or-contractor-balances',
        {0},
        '2026-01-01');",
                "[{\"id\":9,\"balance\":\"77.10\"}," +
                "{\"id\":3,\"balance\":\"999\"}]");
            var migrator = context.GetService<IMigrator>();
            migrator.Migrate(TargetMigration);

            string archive = Scalar(context,
                "SELECT Value FROM AppMetaEntries WHERE Key = " +
                "'archived-supplier-or-contractor-balances'")
                ?.ToString() ?? string.Empty;
            // الغائب بقي، والحالي غلب القديم، ولا كتابة فوق الكل
            Assert.Contains("\"id\":9", archive);
            Assert.Contains("77.10", archive);
            Assert.Contains("-50.25", archive);
            Assert.DoesNotContain("999", archive);

            // صاحب رصيد حُذف بعد Up: قيده يبقى في الأرشيف
            // عند Down ولا يُحذف معه، والباقي يُستعاد
            DisableForeignKeys(context);
            context.Database.ExecuteSqlRaw(
                "DELETE FROM SuppliersOrContractors WHERE ID = 1;");
            DisableForeignKeys(context);
            migrator.Migrate(PreviousMigration);
            Assert.Equal(-50.25, Convert.ToDouble(Scalar(context,
                "SELECT Balance FROM SuppliersOrContractors " +
                "WHERE ID = 3")), precision: 2);
            string remaining = Scalar(context,
                "SELECT Value FROM AppMetaEntries WHERE Key = " +
                "'archived-supplier-or-contractor-balances'")
                ?.ToString() ?? string.Empty;
            Assert.Contains("\"id\":1", remaining);
            Assert.Contains("123.45", remaining);
            Assert.Contains("\"id\":9", remaining);
            Assert.DoesNotContain("\"id\":3", remaining);
        }

        [Fact]
        public void Up_RepairsNullOrEmptyEventIds_BeforeNotNull()
        {
            using var context = SeedLegacyDatabase("up-events.db");
            context.GetService<IMigrator>().Migrate(TargetMigration);

            // لا حدث حُذف، ولا معرّف فارغ بقي.
            Assert.Equal(5L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM ChangeOrderEvents")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM ChangeOrderEvents " +
                "WHERE Id IS NULL OR TRIM(Id) = ''")));

            // المعرّفات المُصلحة GUID بطول 36 وفريدة كلها.
            var ids = new List<string>();
            using (var cmd = context.Database.GetDbConnection()
                       .CreateCommand())
            {
                cmd.CommandText =
                    "SELECT Id FROM ChangeOrderEvents";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    ids.Add(reader.GetString(0));
            }
            Assert.Equal(5, new HashSet<string>(ids).Count);
            foreach (string id in ids)
            {
                Assert.Equal(36, id.Length);
                Assert.True(Guid.TryParse(id, out _),
                    $"معرّف ليس GUID: {id}");
            }

            // المعرّف السليم لم يتغير، والعمود صار NOT NULL.
            Assert.Contains(KnownEventId, ids);
            Assert.Equal(1L, ColumnNotNull(
                context, "ChangeOrderEvents", "Id"));
        }

        [Fact]
        public void Down_RestoresFeeTypeCodes_AndFillsLicenseNulls()
        {
            using var context = SeedLegacyDatabase("down.db");
            var migrator = context.GetService<IMigrator>();
            migrator.Migrate(TargetMigration);

            // بعد Up صار NULL مسموحًا في LicenseCostItems
            // وقد توجد صفوف به فعلًا قبل أي رجوع.
            context.Database.ExecuteSqlRaw(@"
UPDATE LicenseCostItems
SET EffectiveFrom = NULL, IsActive = NULL
WHERE Id = 9001;
INSERT INTO LicenseCostItems
    (Id, ItemName, UnitPrice, EffectiveFrom, IsActive,
     LastUpdated)
VALUES
    (9002, 'بند بلا قيم', 20, NULL, NULL, '2026-01-01');");

            DisableForeignKeys(context);
            migrator.Migrate(PreviousMigration);

            // النصان ذوا المصدر عادا رقمين (0 الأصلي صار
            // 1 القانوني)، و3/7 المجهولان بقيا كما هما،
            // و«راتب شهري» النصية لم تُخترع لها قيمة 3
            Assert.Equal(1L, FeeTypeCodeOf(context, 1));
            Assert.Equal(1L, FeeTypeCodeOf(context, 2));
            Assert.Equal(2L, FeeTypeCodeOf(context, 3));
            Assert.Equal(3L, FeeTypeCodeOf(context, 4));
            Assert.Equal(7L, FeeTypeCodeOf(context, 5));
            Assert.Equal(2L, FeeTypeCodeOf(context, 6));
            Assert.Equal("راتب شهري", FeeTypeOf(context, 7));

            // أرصدة الموردين المؤرشفة عادت لأصحابها
            // وصف الأرشيف حُذف بعد الاستعادة
            Assert.Equal(123.45, Convert.ToDouble(Scalar(context,
                "SELECT Balance FROM SuppliersOrContractors " +
                "WHERE ID = 1")), precision: 2);
            Assert.Equal(0.0, Convert.ToDouble(Scalar(context,
                "SELECT Balance FROM SuppliersOrContractors " +
                "WHERE ID = 2")), precision: 2);
            Assert.Equal(-50.25, Convert.ToDouble(Scalar(context,
                "SELECT Balance FROM SuppliersOrContractors " +
                "WHERE ID = 3")), precision: 2);
            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM AppMetaEntries WHERE Key = " +
                "'archived-supplier-or-contractor-balances'")));
            Assert.Equal("INTEGER", ColumnType(
                context, "SupervisionContracts", "FeeType"));

            // قيم NULL مُلئت بمعنى النموذج قبل NOT NULL.
            Assert.Equal(0L, Convert.ToInt64(Scalar(context,
                "SELECT COUNT(*) FROM LicenseCostItems " +
                "WHERE EffectiveFrom IS NULL OR IsActive IS NULL")));
            Assert.Equal("2024-01-01 00:00:00", Scalar(context,
                "SELECT EffectiveFrom FROM LicenseCostItems " +
                "WHERE Id = 9002"));
            Assert.Equal(1L, Convert.ToInt64(Scalar(context,
                "SELECT IsActive FROM LicenseCostItems " +
                "WHERE Id = 9002")));
            Assert.Equal(1L, ColumnNotNull(
                context, "LicenseCostItems", "EffectiveFrom"));
            Assert.Equal(1L, ColumnNotNull(
                context, "LicenseCostItems", "IsActive"));
        }

        // فتح صريح يُبقي الاتصال حيًا بعد الترحيل/التنفيذ،
        // فلا يضيع PRAGMA بإغلاق EF للاتصال وإعادة فتحه
        // بمفاتيح أجنبية مفعّلة على الصفوف الاصطناعية
        private static void DisableForeignKeys(AppDbContext context)
        {
            var connection = context.Database.GetDbConnection();
            if (connection.State != System.Data.ConnectionState.Open)
                connection.Open();
            context.Database.ExecuteSqlRaw(
                "PRAGMA foreign_keys = OFF;");
        }

        private static string? FeeTypeOf(AppDbContext context, int id) =>
            Scalar(context,
                "SELECT FeeType FROM SupervisionContracts " +
                $"WHERE ID = {id}")?.ToString();

        private static long FeeTypeCodeOf(
            AppDbContext context, int id) =>
            Convert.ToInt64(Scalar(context,
                "SELECT FeeType FROM SupervisionContracts " +
                $"WHERE ID = {id}"));

        private static string? ColumnType(
            AppDbContext context, string table, string column) =>
            Scalar(context,
                $"SELECT type FROM pragma_table_info('{table}') " +
                $"WHERE name = '{column}'")?.ToString();

        private static long ColumnNotNull(
            AppDbContext context, string table, string column) =>
            Convert.ToInt64(Scalar(context,
                $"SELECT \"notnull\" FROM pragma_table_info('{table}') " +
                $"WHERE name = '{column}'"));

        private static object? Scalar(AppDbContext context, string sql)
        {
            using var cmd = context.Database.GetDbConnection()
                .CreateCommand();
            cmd.CommandText = sql;
            if (cmd.Connection!.State !=
                System.Data.ConnectionState.Open)
                cmd.Connection.Open();
            return cmd.ExecuteScalar();
        }
    }
}
