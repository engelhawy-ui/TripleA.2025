using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات SQLite حقيقية على ملفات مؤقتة (وكيل 7، موجة
    /// إصلاح Shell 2026-12-26) — لا InMemory ولا EnsureCreated
    /// ولا أي مسار حي: قاعدة فارغة من الصفر (ملف غائب وملف
    /// صفر بايت)، ترقية نسخة قديمة عند ترحيل 24 ديسمبر إلى
    /// الأحدث، مفاتيح خارجية مفعّلة فعلًا على سلسلة اتصال
    /// البرنامج، Decimal بدقة كاملة ذهابًا وعودة عبر إغلاق
    /// وإعادة فتح، WAL يبقى ويقرأ أثناء كتابة مفتوحة، فشل
    /// ترحيل عند قيمة مالية فاسدة قبل لمس أي ترحيل ثم استعادة
    /// نسخة ما قبل الترحيل وإتمام الترقية، وintegrity_check
    /// مع foreign_key_check ومطابقة أرصدة قبل/بعد كل خطوة.
    /// يكمل DatabaseMigrationVerificationTests (مخطط/فهارس)
    /// ولا يكرره.
    /// </summary>
    [Collection("PermissionService")]
    public class RealSqliteDatabaseTests : IDisposable
    {
        // آخر ترحيل قبل موجة 26 ديسمبر: نقطة «نسخة قديمة» واقعية
        // تحمل عملاء وحركات وخزينة بمخططها الفعلي وقتها.
        private const string OldMigration =
            "20261224010000_AddChangeOrders";

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-real-sqlite-" + Guid.NewGuid().ToString("N"));

        public RealSqliteDatabaseTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private string DbPath(string name) => Path.Combine(_dir, name);

        private static AppDbContext NewContext(string path)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    path, pooling: false))
                .Options;
            return new AppDbContext(options);
        }

        // ---------- قاعدة فارغة من الصفر ----------

        [Theory]
        [InlineData(false)] // ملف غير موجود أصلًا
        [InlineData(true)]  // ملف موجود بصفر بايت (عنصر نائب)
        public void FreshEmptyDatabase_MigratesFromScratch(
            bool zeroByteFile)
        {
            string path = DbPath(
                zeroByteFile ? "zero.db" : "missing.db");
            if (zeroByteFile)
                File.WriteAllBytes(path, Array.Empty<byte>());

            int applied;
            using (var context = NewContext(path))
            {
                applied = DatabaseMigrationService.Migrate(context);
                Assert.Empty(
                    context.Database.GetPendingMigrations());
                Assert.Equal(
                    context.Database.GetMigrations().Count(),
                    context.Database.GetAppliedMigrations().Count());
                Assert.Equal(0, context.Clients.Count());
                Assert.Equal(0, context.Transactions.Count());
            }

            Assert.True(applied > 0,
                "قاعدة فارغة بلا أي ترحيل مطبق");
            Assert.True(new FileInfo(path).Length > 0);
            Assert.True(BackupFileStore.ValidateSqliteFile(
                path, out string error), error);
            AssertIntegrityOk(path);
        }

        // ---------- ترقية نسخة قديمة + مطابقة أرصدة ----------

        [Fact]
        public void UpgradeFromOldVersion_PreservesBalancesExactly()
        {
            string path = DbPath("upgrade.db");
            SeedOldDatabase(path);
            BalanceSnapshot before = Snapshot(path);
            Assert.Equal(50555.81m, before.ClientBalances[1]);
            Assert.Equal(-52.62m, before.ClientBalances[2]);

            int pendingApplied;
            using (var context = NewContext(path))
            {
                Assert.NotEmpty(
                    context.Database.GetPendingMigrations());
                pendingApplied =
                    DatabaseMigrationService.Migrate(context);
                Assert.Empty(
                    context.Database.GetPendingMigrations());
            }

            Assert.True(pendingApplied > 0);
            AssertSnapshotEqual(before, Snapshot(path));
            AssertIntegrityOk(path);
        }

        // ---------- مفاتيح خارجية ----------

        [Fact]
        public void ForeignKeys_EnforcedOnProductionConnectionString()
        {
            string path = DbPath("fk.db");
            using var context = NewContext(path);
            DatabaseMigrationService.Migrate(context);

            // سلسلة اتصال البرنامج نفسها تفعّل المفاتيح الخارجية
            // على الاتصال الفعلي، لا افتراضًا.
            Assert.Equal(1L, Convert.ToInt64(
                Scalar(context, "PRAGMA foreign_keys")));

            // حركة يتيمة (عميل غير موجود) تُرفض من SQLite نفسه.
            context.Transactions.Add(new Transaction
            {
                PaymentCode = "FK-ORPHAN",
                Item = "حركة يتيمة",
                Amount = 10m,
                Date = new DateTime(2026, 12, 26),
                Type = TransactionType.Income,
                ClientId = 999999
            });
            var ex = Assert.Throws<DbUpdateException>(
                () => context.SaveChanges());
            Assert.IsType<SqliteException>(ex.InnerException);
            context.ChangeTracker.Clear();
            Assert.Equal(0, context.Transactions.Count());

            // حذف عميل بحركاته: لا حذف نهائي لحركة مسجلة
            // (العكس بصف مقابل)، فالحذف المتسلسل مرفوض
            // وتبقى الحركة والعميل ظاهرين.
            var client = new Client
            {
                ClientCode = "C-FK",
                OwnerName = "عميل مفاتيح خارجية"
            };
            context.Clients.Add(client);
            context.SaveChanges();
            context.Transactions.Add(new Transaction
            {
                PaymentCode = "FK-1",
                Item = "وارد",
                Amount = 100m,
                Date = new DateTime(2026, 12, 26),
                Type = TransactionType.Income,
                ClientId = client.ID
            });
            context.SaveChanges();

            context.Clients.Remove(client);
            var deleteEx = Assert.Throws<InvalidOperationException>(
                () => context.SaveChanges());
            Assert.Contains("لا حذف نهائي", deleteEx.Message);
            context.ChangeTracker.Clear();
            Assert.Equal(1, context.Transactions.Count());
            Assert.Equal(1, context.Clients.Count());
            context.Dispose();
            AssertIntegrityOk(path);
        }

        [Fact]
        public void ForeignKeyCheck_DetectsOrphanInsertedWithFkOff()
        {
            string path = DbPath("fk-check.db");
            using (var context = NewContext(path))
                DatabaseMigrationService.Migrate(context);

            // محاكاة فساد خارجي (دمج/استيراد بلا مفاتيح): الصف
            // اليتيم يدخل، وforeign_key_check وحده يكشفه.
            Exec(path, "PRAGMA foreign_keys=OFF");
            using (var connection = OpenRaw(path))
            {
                ExecOn(connection, "PRAGMA foreign_keys=OFF");
                ExecOn(connection,
                    "INSERT INTO Transactions (PaymentCode, Item, " +
                    "Amount, Date, Type, FromAccount, ToAccount, " +
                    "Operation, ClientId, IsArchived, UpdatedAtUtc, RowVersion, " +
                    "SyncId) VALUES ('FK-X', 'يتيمة', '10.00', " +
                    "'2026-12-26', 0, '', '', '', 424242, 0, " +
                    "'2026-12-26', 0, '" + Guid.NewGuid() + "')");
                Assert.Equal(1L, Convert.ToInt64(ScalarOn(
                    connection,
                    "SELECT COUNT(*) FROM pragma_foreign_key_check")));
                ExecOn(connection,
                    "DELETE FROM Transactions " +
                    "WHERE PaymentCode='FK-X'");
            }
            AssertIntegrityOk(path);
        }

        // ---------- Decimal ----------

        [Fact]
        public void Decimal_RoundTripsExactlyThroughRealFile()
        {
            string path = DbPath("decimal.db");
            int clientId;
            using (var context = NewContext(path))
            {
                DatabaseMigrationService.Migrate(context);
                var client = new Client
                {
                    ClientCode = "C-DEC",
                    OwnerName = "عميل دقة عشرية",
                    LandArea = 213.84m
                };
                context.Clients.Add(client);
                context.SaveChanges();
                clientId = client.ID;

                // 0.10+0.20 هي فخ الفاصلة العائمة الشهير،
                // والمبلغ الأخير عند حد decimal(18,2) الأقصى.
                AddTx(context, clientId, "DEC-1",
                    TransactionType.Income, 0.10m);
                AddTx(context, clientId, "DEC-2",
                    TransactionType.Income, 0.20m);
                AddTx(context, clientId, "DEC-3",
                    TransactionType.Expense, 0.07m);
                var foreign = AddTx(context, clientId, "DEC-4",
                    TransactionType.Income, 9999999999999999.99m);
                foreign.OriginalCurrency = "USD";
                foreign.OriginalAmount = 1234.5678m;
                foreign.ExchangeRateToEgp = 48.123456m;
                context.SaveChanges();

                context.TreasuryTransactions.Add(
                    new TreasuryTransaction
                    {
                        Type = TransactionType.Income,
                        Date = new DateTime(2026, 12, 26),
                        Amount = 76942.99m,
                        Description = "خزينة تجريبية"
                    });
                context.SaveChanges();
            }

            // إغلاق كامل وإعادة فتح: القيم من الملف لا من الذاكرة.
            SqliteConnection.ClearAllPools();
            using (var reopened = NewContext(path))
            {
                var client = reopened.Clients
                    .Include(c => c.Transactions)
                    .Single(c => c.ID == clientId);
                Assert.Equal(213.84m, client.LandArea);
                var byCode = client.Transactions
                    .ToDictionary(t => t.PaymentCode);
                Assert.Equal(0.10m, byCode["DEC-1"].Amount);
                Assert.Equal(0.20m, byCode["DEC-2"].Amount);
                Assert.Equal(0.07m, byCode["DEC-3"].Amount);
                Assert.Equal(9999999999999999.99m,
                    byCode["DEC-4"].Amount);
                Assert.Equal(1234.5678m,
                    byCode["DEC-4"].OriginalAmount);
                Assert.Equal(48.123456m,
                    byCode["DEC-4"].ExchangeRateToEgp);
                // الرصيد المحسوب: 0.10+0.20-0.07+الحد الأقصى
                // بلا أي انحراف فاصلة عائمة.
                Assert.Equal(10000000000000000.22m, client.Balance);
                Assert.Equal(76942.99m, reopened
                    .TreasuryTransactions.Single().Amount);
            }

            // مبلغ العميل يُخزن نصًا رقميًا (لا REAL) فلا يفقد
            // دقة عند الحد الأقصى — هذا ما يحرسه الاختبار.
            Assert.Equal("text", ScalarRaw(path,
                "SELECT typeof(Amount) FROM Transactions " +
                "WHERE PaymentCode='DEC-4'"));
            AssertIntegrityOk(path);
        }

        // ---------- WAL ----------

        [Fact]
        public void WalMode_Persists_AndReaderWorksDuringOpenWrite()
        {
            string path = DbPath("wal.db");
            using (var context = NewContext(path))
                DatabaseMigrationService.Migrate(context);

            // نفس أمر AppDbContext.EnableWalMode الإنتاجي؛
            // الدالة نفسها مربوطة بمسار القاعدة الحية فلا
            // تُستدعى في اختبار (انظر تقرير الوكيل).
            using (var writer = OpenRaw(path))
            {
                Assert.Equal("wal", ScalarOn(
                    writer, "PRAGMA journal_mode=WAL"));
                InsertClientRaw(writer, "C-WAL-1");

                ExecOn(writer, "BEGIN IMMEDIATE");
                InsertClientRaw(writer, "C-WAL-2");
                try
                {
                    // قارئ منفصل أثناء معاملة كتابة مفتوحة:
                    // يقرأ آخر ملتزم (1) ولا يُحبس ولا يرى
                    // غير الملتزم.
                    using var reader = OpenRaw(path);
                    Assert.Equal("wal", ScalarOn(
                        reader, "PRAGMA journal_mode"));
                    Assert.Equal(1L, Convert.ToInt64(ScalarOn(
                        reader, "SELECT COUNT(*) FROM Clients")));
                    ExecOn(writer, "COMMIT");
                    Assert.Equal(2L, Convert.ToInt64(ScalarOn(
                        reader, "SELECT COUNT(*) FROM Clients")));
                }
                catch
                {
                    try { ExecOn(writer, "ROLLBACK"); }
                    catch { /* أُلغيت أصلًا */ }
                    throw;
                }
            }

            // وضع WAL خاصية محفوظة في الملف: تبقى بعد إغلاق
            // كل الاتصالات وإعادة الفتح.
            SqliteConnection.ClearAllPools();
            using (var reopened = OpenRaw(path))
            {
                Assert.Equal("wal", ScalarOn(
                    reopened, "PRAGMA journal_mode"));
                Assert.Equal(2L, Convert.ToInt64(ScalarOn(
                    reopened, "SELECT COUNT(*) FROM Clients")));
            }
            AssertIntegrityOk(path);
        }

        // ---------- فشل ترحيل + استعادة ----------

        [Fact]
        public void MigrationFailure_BlocksBeforeTouchingAnything_ThenRestoreAndUpgrade()
        {
            string path = DbPath("fail-restore.db");
            string backup = DbPath("pre-migration.db");
            string safetyDir = Path.Combine(_dir, "safety");
            SeedOldDatabase(path);
            BalanceSnapshot before = Snapshot(path);

            // نسخة ما قبل الترحيل كما يفعل بدء التشغيل.
            BackupFileStore.CreateSqliteBackup(path, backup);

            // قيمة مالية فاسدة في قاعدة قديمة (نص لا يُقرأ رقمًا).
            Exec(path,
                "UPDATE Transactions SET Amount='مش-رقم' WHERE ID=1");
            Assert.Equal("text", ScalarRaw(path,
                "SELECT typeof(Amount) FROM Transactions WHERE ID=1"));

            List<string> appliedBefore;
            int pendingBefore;
            using (var context = NewContext(path))
            {
                appliedBefore = context.Database
                    .GetAppliedMigrations().ToList();
                pendingBefore = context.Database
                    .GetPendingMigrations().Count();

                var ex = Assert.Throws<
                    MoneyColumnAuditService.InvalidMoneyDataException>(
                    () => DatabaseMigrationService.Migrate(context));
                Assert.True(ex.Result.TotalInvalid >= 1);

                // الفشل قبل أي ترحيل: لا ترحيل طُبق، ولا قيمة
                // حُوّلت صامتًا لصفر، والمعلق كما كان.
                Assert.Equal(appliedBefore, context.Database
                    .GetAppliedMigrations().ToList());
                Assert.Equal(pendingBefore, context.Database
                    .GetPendingMigrations().Count());
            }
            Assert.Equal("مش-رقم", ScalarRaw(path,
                "SELECT Amount FROM Transactions WHERE ID=1"));
            // السلامة البنيوية سليمة رغم فساد القيمة المالية:
            // integrity_check لا يغني عن بوابة الفلوس.
            Assert.Equal("ok", ScalarRaw(path,
                "PRAGMA integrity_check"));

            // استعادة نسخة ما قبل الترحيل بأداة البرنامج نفسها
            // (مع نسخة أمان من الحالة الفاسدة)، ثم الترقية.
            SqliteConnection.ClearAllPools();
            string? safety = BackupFileStore.RestoreSqliteBackup(
                backup, path, safetyDir);
            Assert.NotNull(safety);
            Assert.True(File.Exists(safety));
            AssertSnapshotEqual(before, Snapshot(path));

            using (var context = NewContext(path))
            {
                Assert.True(
                    DatabaseMigrationService.Migrate(context) > 0);
                Assert.Empty(
                    context.Database.GetPendingMigrations());
            }
            AssertSnapshotEqual(before, Snapshot(path));
            AssertIntegrityOk(path);
        }

        // ---------- integrity_check: الوجه السلبي ----------

        [Fact]
        public void ValidateSqliteFile_RejectsGarbageAndTruncated()
        {
            string garbage = DbPath("garbage.db");
            File.WriteAllText(garbage,
                "هذا ليس ملف قاعدة بيانات إطلاقًا، " +
                "مجرد نص طويل بما يكفي لتجاوز حد الحجم الأدنى " +
                "حتى يصل الفحص إلى الترويسة والسلامة فعلًا.");
            Assert.False(BackupFileStore.ValidateSqliteFile(
                garbage, out _));

            string path = DbPath("truncated.db");
            using (var context = NewContext(path))
                DatabaseMigrationService.Migrate(context);
            Assert.True(BackupFileStore.ValidateSqliteFile(
                path, out string okError), okError);

            SqliteConnection.ClearAllPools();
            string truncated = DbPath("truncated-copy.db");
            byte[] bytes = File.ReadAllBytes(path);
            File.WriteAllBytes(truncated,
                bytes.Take(bytes.Length / 2).ToArray());
            Assert.False(BackupFileStore.ValidateSqliteFile(
                truncated, out _));
        }

        // ---------- أدوات ----------

        private sealed record BalanceSnapshot(
            Dictionary<int, decimal> ClientBalances,
            decimal TreasuryTotal,
            long ClientCount,
            long TransactionCount);

        /// <summary>
        /// بذر قاعدة عند ترحيل قديم بمخططه الفعلي: SQL صريح
        /// بأعمدة ذلك الوقت فقط (نموذج EF الحالي أحدث من
        /// المخطط فلا يصلح للبذر هنا)، والمبالغ نصوص رقمية
        /// كما تُخزن فعليًا.
        /// </summary>
        private void SeedOldDatabase(string path)
        {
            using (var context = NewContext(path))
            {
                context.GetService<IMigrator>().Migrate(OldMigration);
            }

            using var connection = OpenRaw(path);
            ExecOn(connection,
                "INSERT INTO Clients (ID, ClientCode, OwnerName, " +
                "GroundFloor, HasWaterTank, HasMezzanineFloor, " +
                "SyncId, UpdatedAtUtc) VALUES " +
                "(1, 'C-OLD-1', 'عميل قديم أول', 1, 0, 0, '" +
                Guid.NewGuid() + "', '2026-12-24'), " +
                "(2, 'C-OLD-2', 'عميل قديم ثانٍ', 1, 0, 0, '" +
                Guid.NewGuid() + "', '2026-12-24')");

            // الأنواع: وارد 0، مصروف 1، تكلفة مشتريات 2،
            // استحقاق أتعاب إشراف 13 (ترتيب TransactionType).
            (int Id, int Client, int Type, string Amount)[] rows =
            {
                (1, 1, 0, "100000.10"),
                (2, 1, 0, "0.20"),
                (3, 1, 1, "33333.33"),
                (4, 1, 2, "11111.11"),
                (5, 1, 13, "5000.05"),
                (6, 2, 0, "4628551.80"),
                (7, 2, 1, "4628604.42"),
            };
            foreach (var row in rows)
            {
                ExecOn(connection,
                    "INSERT INTO Transactions (ID, PaymentCode, " +
                    "Item, Amount, Date, Type, FromAccount, " +
                    "ToAccount, Operation, ClientId, IsArchived, " +
                    "UpdatedAtUtc, SyncId) VALUES (" +
                    row.Id + ", 'OLD-" + row.Id + "', 'حركة قديمة', '" +
                    row.Amount + "', '2026-12-24', " + row.Type +
                    ", '', '', '', " + row.Client +
                    ", 0, '2026-12-24', '" + Guid.NewGuid() + "')");
            }

            ExecOn(connection,
                "INSERT INTO TreasuryTransactions (Id, Type, Date, " +
                "Amount, Description, SyncId, UpdatedAtUtc) VALUES " +
                "(1, 0, '2026-12-24', 100000.10, 'وارد خزينة', '" +
                Guid.NewGuid() + "', '2026-12-24'), " +
                "(2, 1, '2026-12-24', 33333.33, 'مصروف خزينة', '" +
                Guid.NewGuid() + "', '2026-12-24')");
        }

        /// <summary>
        /// لقطة أرصدة تُقرأ من الملف مباشرة وتُجمع بـdecimal
        /// في الذاكرة — لا SUM في SQL حتى لا تمر المبالغ
        /// بفاصلة عائمة في طريق المقارنة نفسه.
        /// </summary>
        private static BalanceSnapshot Snapshot(string path)
        {
            using var connection = OpenRaw(path);
            var balances = new Dictionary<int, decimal>();
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT ClientId, Type, Amount FROM Transactions " +
                    "WHERE ClientId IS NOT NULL";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    int clientId = reader.GetInt32(0);
                    int type = reader.GetInt32(1);
                    decimal amount = decimal.Parse(
                        Convert.ToString(reader.GetValue(2),
                            CultureInfo.InvariantCulture)!,
                        CultureInfo.InvariantCulture);
                    decimal signed = type switch
                    {
                        0 => amount,                 // وارد
                        1 or 2 or 13 => -amount,     // مصروف/تكلفة/أتعاب
                        _ => 0m
                    };
                    balances[clientId] =
                        balances.GetValueOrDefault(clientId) + signed;
                }
            }

            decimal treasury = 0m;
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT Type, Amount FROM TreasuryTransactions";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    decimal amount = Convert.ToDecimal(
                        reader.GetValue(1),
                        CultureInfo.InvariantCulture);
                    treasury += reader.GetInt32(0) == 0
                        ? amount : -amount;
                }
            }

            return new BalanceSnapshot(
                balances, treasury,
                Convert.ToInt64(ScalarOn(connection,
                    "SELECT COUNT(*) FROM Clients")),
                Convert.ToInt64(ScalarOn(connection,
                    "SELECT COUNT(*) FROM Transactions")));
        }

        private static void AssertSnapshotEqual(
            BalanceSnapshot expected, BalanceSnapshot actual)
        {
            Assert.Equal(expected.ClientCount, actual.ClientCount);
            Assert.Equal(
                expected.TransactionCount, actual.TransactionCount);
            Assert.Equal(expected.TreasuryTotal, actual.TreasuryTotal);
            Assert.Equal(
                expected.ClientBalances.Count,
                actual.ClientBalances.Count);
            foreach (var pair in expected.ClientBalances)
            {
                Assert.True(
                    actual.ClientBalances.TryGetValue(
                        pair.Key, out decimal value),
                    "عميل اختفى بعد الترقية/الاستعادة: " + pair.Key);
                Assert.Equal(pair.Value, value);
            }
        }

        private static Transaction AddTx(
            AppDbContext context, int clientId, string code,
            TransactionType type, decimal amount)
        {
            var tx = new Transaction
            {
                PaymentCode = code,
                Item = "حركة دقة",
                Amount = amount,
                Date = new DateTime(2026, 12, 26),
                Type = type,
                ClientId = clientId
            };
            context.Transactions.Add(tx);
            return tx;
        }

        private static void InsertClientRaw(
            SqliteConnection connection, string code)
        {
            ExecOn(connection,
                "INSERT INTO Clients (ClientCode, OwnerName, " +
                "GroundFloor, HasWaterTank, HasMezzanineFloor, " +
                "SyncId, UpdatedAtUtc) VALUES ('" + code +
                "', 'عميل WAL', 1, 0, 0, '" + Guid.NewGuid() +
                "', '2026-12-26')");
        }

        private static void AssertIntegrityOk(string path)
        {
            Assert.Equal("ok", ScalarRaw(path,
                "PRAGMA integrity_check"));
            Assert.Equal(0L, Convert.ToInt64(ScalarRaw(path,
                "SELECT COUNT(*) FROM pragma_foreign_key_check")));
        }

        private static SqliteConnection OpenRaw(string path)
        {
            var connection = new SqliteConnection(
                SqliteConnectionStrings.ForPath(path, pooling: false));
            connection.Open();
            return connection;
        }

        private static object? ScalarRaw(string path, string sql)
        {
            using var connection = OpenRaw(path);
            return ScalarOn(connection, sql);
        }

        private static void Exec(string path, string sql)
        {
            using var connection = OpenRaw(path);
            ExecOn(connection, sql);
        }

        private static object? Scalar(AppDbContext context, string sql)
        {
            var connection = context.Database.GetDbConnection();
            if (connection.State != System.Data.ConnectionState.Open)
                connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            return cmd.ExecuteScalar();
        }

        private static object? ScalarOn(
            SqliteConnection connection, string sql)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            return cmd.ExecuteScalar();
        }

        private static void ExecOn(
            SqliteConnection connection, string sql)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }
}
