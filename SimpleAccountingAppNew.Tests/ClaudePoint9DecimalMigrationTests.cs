using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// نقطة Claude 9 (2026-12-28): مطابقة مجاميع قبل/بعد
    /// على قاعدة SQLite وهمية معزولة فقط — تُرحَّل حتى ما
    /// قبل ترحيلات النقطة، تُزرع قيم REAL/double وهمية
    /// منها ما يزيد عن منزلتين، ثم تُرحَّل للنهاية.
    /// السياسة المثبتة هنا: لا تقريب صامت لمنزلتين؛
    /// القيمة تُحفظ بكامل دقتها نصًا (200.005 تبقى
    /// 200.005)، والمجموع بعد يساوي المجموع كما كان
    /// التطبيق يقرأه decimal من REAL قبل التحويل، وكل
    /// القيم typeof=text. لا بيانات حقيقية إطلاقًا.
    /// </summary>
    public class ClaudePoint9DecimalMigrationTests : IDisposable
    {
        private const string BeforePoint9 =
            "20261228150000_AddPlan4NumberSequencesAndVersionTokens";

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-point9-" + Guid.NewGuid().ToString("N"));

        public ClaudePoint9DecimalMigrationTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    "Data Source=" + Path.Combine(_dir, "dummy.db")
                    + ";Pooling=False")
                .Options;
            return new AppDbContext(options);
        }

        private static void Exec(AppDbContext context, string sql) =>
            context.Database.ExecuteSqlRaw(sql);

        private static List<object?> Column(
            AppDbContext context, string sql)
        {
            var values = new List<object?>();
            using var command = context.Database
                .GetDbConnection().CreateCommand();
            command.CommandText = sql;
            if (command.Connection!.State
                != System.Data.ConnectionState.Open)
                command.Connection.Open();
            using var reader = command.ExecuteReader();
            while (reader.Read())
                values.Add(reader.IsDBNull(0)
                    ? null : reader.GetValue(0));
            return values;
        }

        // المجموع كما يقرأه التطبيق: REAL يُقرأ decimal
        // (تحويل double إلى decimal)، وTEXT يُحلَّل decimal.
        private static decimal SumAsAppReads(
            IEnumerable<object?> values) => values.Sum(v => v switch
            {
                double d => (decimal)d,
                string s => decimal.Parse(
                    s, CultureInfo.InvariantCulture),
                long l => l,
                _ => throw new InvalidOperationException(
                    "نوع تخزين غير متوقع: " + v?.GetType().Name)
            });

        private static void SeedDummyRealRows(AppDbContext context)
        {
            const string date = "'2026-12-28 00:00:00'";
            Exec(context,
                "INSERT INTO Employees (Id, Name, BaseSalary, "
                + "NetSalary, HireDate, Status, SyncId, "
                + "UpdatedAtUtc) VALUES "
                + "(1, 'موظف وهمي أول', 12345.67, 11111.11, "
                + date + ", 0, 'point9-emp-1', " + date + "), "
                + "(2, 'موظف وهمي ثانٍ', 10000.005, 9200.999, "
                + date + ", 0, 'point9-emp-2', " + date + ")");
            Exec(context,
                "INSERT INTO TreasuryTransactions (Id, Type, "
                + "Date, Amount, FromAccount, ToAccount, "
                + "SyncId, UpdatedAtUtc) VALUES "
                + "(1, 0, " + date + ", 100.10, NULL, 'كاش', "
                + "'point9-tt-1', " + date + "), "
                + "(2, 0, " + date + ", 200.20, NULL, 'كاش', "
                + "'point9-tt-2', " + date + "), "
                + "(3, 0, " + date + ", 0.07, NULL, 'كاش', "
                + "'point9-tt-3', " + date + "), "
                + "(4, 0, " + date + ", 200.005, NULL, 'كاش', "
                + "'point9-tt-4', " + date + "), "
                + "(5, 1, " + date + ", -80169.98, 'كاش', NULL, "
                + "'point9-tt-5', " + date + "), "
                + "(6, 0, " + date + ", 1234567.891, NULL, 'بنك', "
                + "'point9-tt-6', " + date + ")");
            Exec(context,
                "INSERT INTO Clients (ID, ClientCode, OwnerName, "
                + "GroundFloor, HasMezzanineFloor, HasWaterTank, "
                + "SyncId, UpdatedAtUtc) VALUES (1, 'P9-1', "
                + "'عميل وهمي', 0, 0, 0, 'point9-client-1', "
                + date + ")");
            // مهندس قائم أولًا: العقود تشير إلى EngineerId=1
            // دون تعطيل المفاتيح الأجنبية
            Exec(context,
                "INSERT INTO Engineers (Id, Name, "
                + "EngineeringRegistry, SyndicateRegistration) "
                + "VALUES (1, 'مهندس وهمي', '', '')");
            Exec(context,
                "INSERT INTO NewContracts (ID, ClientId, "
                + "EngineerId, ContractDate, ContractType, "
                + "CreatedDate, GrandTotal, LastModifiedDate, "
                + "SyncId, TotalCost, TotalFees, UpdatedAtUtc) "
                + "VALUES (1, 1, 1, " + date + ", 1, " + date
                + ", '0', " + date + ", 'point9-contract-1', "
                + "'0', '0', " + date + ")");
            Exec(context,
                "INSERT INTO SupervisionContracts (ID, ClientId, "
                + "ContractDate, ContractId, CreatedDate, "
                + "EngineerId, FeeAmount, FeeType, "
                + "FullContractText, LastModifiedDate) VALUES "
                + "(1, 1, " + date + ", 1, " + date + ", 1, '0', "
                + "'نسبة مئوية', 'نص وهمي', " + date + ")");
            Exec(context,
                "INSERT INTO SuppliersOrContractors (ID, Name, "
                + "Type, CreatedDate, LastModifiedDate) VALUES "
                + "(1, 'مورد وهمي', 'مورد', " + date + ", "
                + date + ")");
            Exec(context,
                "INSERT INTO ContractPayments (ID, AmountPaid, "
                + "ClientId, ContractId, CreatedDate, "
                + "DeductedFromClient, LastModifiedDate, "
                + "OfficeFeeAmount, OfficeFeePercentage, "
                + "PaymentDate, RecipientType) VALUES "
                + "(1, '1000', 1, 1, " + date + ", 0, " + date
                + ", '45', 4.5, " + date + ", 1), "
                + "(2, '1000', 1, 1, " + date + ", 0, " + date
                + ", '26.75', 2.675, " + date + ", 1)");
            Exec(context,
                "INSERT INTO SupplierPayments (ID, Amount, "
                + "CreatedDate, DeductedFromClient, "
                + "LastModifiedDate, OfficeFeeAmount, "
                + "OfficeFeePercentage, PaymentDate, "
                + "PaymentMethod, "
                + "SupplierOrContractorId, SyncId, "
                + "TransactionNumber, UpdatedAtUtc) VALUES "
                + "(1, '1000', " + date + ", 0, " + date
                + ", '45', 4.5, " + date + ", 'كاش', 1, "
                + "'point9-sp-1', 'P9-SP-1', " + date + "), "
                + "(2, '1000', " + date + ", 0, " + date
                + ", '1.25', 0.125, " + date + ", 'كاش', 1, "
                + "'point9-sp-2', 'P9-SP-2', " + date + ")");
            Exec(context,
                "INSERT INTO SupervisionItems (ID, CalculatedFee, "
                + "ExpectedCost, FeePercentage, FeeType, "
                + "FixedFeeAmount, ItemName, \"Order\", "
                + "SupervisionContractId) VALUES "
                + "(1, '4500', '100000', 4.5, 1, '0', "
                + "'بند وهمي أول', 1, 1), "
                + "(2, '2675', '100000', 2.675, 1, '0', "
                + "'بند وهمي ثانٍ', 2, 1)");
        }

        [Fact]
        public void Point9Migrations_PreserveSumsAndFullPrecision()
        {
            using var context = NewContext();
            var migrator = context.GetService<IMigrator>();
            migrator.Migrate(BeforePoint9);
            SeedDummyRealRows(context);

            (string Table, string Column, decimal Expected)[]
                columns =
            {
                ("TreasuryTransactions", "Amount",
                    100.10m + 200.20m + 0.07m + 200.005m
                    - 80169.98m + 1234567.891m),
                ("Employees", "BaseSalary", 12345.67m + 10000.005m),
                ("Employees", "NetSalary", 11111.11m + 9200.999m),
                ("ContractPayments", "OfficeFeePercentage",
                    4.5m + 2.675m),
                ("SupplierPayments", "OfficeFeePercentage",
                    4.5m + 0.125m),
                ("SupervisionItems", "FeePercentage", 4.5m + 2.675m)
            };

            var before = columns.ToDictionary(
                c => c.Table + "." + c.Column,
                c => SumAsAppReads(Column(context,
                    $"SELECT \"{c.Column}\" FROM \"{c.Table}\"")));
            foreach (var c in columns)
                Assert.Equal(c.Expected,
                    before[c.Table + "." + c.Column]);

            migrator.Migrate();

            Assert.Empty(context.Database.GetPendingMigrations());
            Assert.False(context.Database.HasPendingModelChanges());
            foreach (var c in columns)
            {
                var values = Column(context,
                    $"SELECT \"{c.Column}\" FROM \"{c.Table}\"");
                Assert.Equal(before[c.Table + "." + c.Column],
                    SumAsAppReads(values));
                Assert.Equal(c.Expected, SumAsAppReads(values));
                var types = Column(context,
                    $"SELECT typeof(\"{c.Column}\") "
                    + $"FROM \"{c.Table}\"");
                Assert.All(types, t => Assert.Equal("text", t));
            }

            // أكثر من منزلتين محفوظة حرفيًا، لا تقريب صامت.
            var treasury = Column(context,
                "SELECT Amount FROM TreasuryTransactions "
                + "WHERE Id IN (4, 6) ORDER BY Id");
            Assert.Equal(new object?[] { "200.005", "1234567.891" },
                treasury);
            var percent = Column(context,
                "SELECT FeePercentage FROM SupervisionItems "
                + "WHERE ID = 2");
            Assert.Equal(new object?[] { "2.675" }, percent);

            Assert.Equal("ok", Column(context,
                "PRAGMA integrity_check")[0]);
            Assert.Empty(Column(context,
                "SELECT * FROM pragma_foreign_key_check"));
        }

        [Fact]
        public void Point9Model_PercentagesAreDecimal()
        {
            using var context = NewContext();
            foreach (var (entity, property) in new[]
            {
                ("SimpleAccountingAppNew.Models.ContractPayment",
                    "OfficeFeePercentage"),
                ("SimpleAccountingAppNew.Models.SupplierPayment",
                    "OfficeFeePercentage"),
                ("SimpleAccountingAppNew.Models.SupervisionItem",
                    "FeePercentage")
            })
            {
                var prop = context.Model.FindEntityType(entity)!
                    .FindProperty(property)!;
                Assert.Equal(typeof(decimal), prop.ClrType);
                Assert.Equal("TEXT", prop.GetColumnType());
            }
            // نسبة 2.675% من 100,000 = 2,675.00 حتميًا.
            Assert.Equal(2675.00m, Math.Round(
                100000m * 2.675m / 100m, 2,
                MidpointRounding.AwayFromZero));
        }
    }
}
