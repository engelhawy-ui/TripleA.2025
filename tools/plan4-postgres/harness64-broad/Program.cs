using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Npgsql;
using SimpleAccountingAppNew.Services.Plan4.Postgres;

/// <summary>
/// بروفة 64 الأوسع (+ تقوية 66/67 على نفس الحجم): مخطط وهمي
/// بأسماء جداول النموذج الحقيقي كلها (DbSets من
/// AppDbContext.02DbSets.cs) بأعمدة ممثلة (فلوس decimal كنص
/// كما يخزنها EF في SQLite، bool، تاريخ UTC، نص عربي، NULL،
/// REAL، BLOB، قيد فريد، FK متسلسل وذاتي، جداول فارغة، جدول
/// كبير 2000 صف) وبيانات وهمية مولدة حتميًا — لا بيانات
/// حقيقية. يرحّل بالمنفذ الفعلي، يطابق كل جدول
/// (عد/مجموع/بصمة/نطاق مفتاح)، يكشف عبث 0.01 وعبث نص
/// بالبصمة، ثم لقطة مختومة وعكس PG←SQLite ونسخة pg_dump
/// مشفرة واستعادة، كلها على العنقود الوهمي المعزول.
/// التشغيل: setup_dummy_cluster.sh ثم
/// dotnet run -c Release --project tools/plan4-postgres/harness64-broad
/// </summary>
internal static class Program
{
    private static readonly string Root =
        Environment.GetEnvironmentVariable("PG61_ROOT")
        ?? "/tmp/pg61";
    private static int _pass, _fail;

    private static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine(
            $"{(ok ? "PASS" : "FAIL")}  {name}"
            + (detail.Length > 0 ? $"  [{detail}]" : ""));
    }

    private static PostgresDeviceSettings Settings(
        string user, string db) => new(
        Enabled: true, Host: "localhost", Port: 55441,
        Database: db, Username: user,
        SslMode: PgSslModePlan.VerifyFull,
        TimeoutSeconds: 5, CommandTimeoutSeconds: 120,
        SearchPath: "triplea",
        RootCertificatePath: Root + "/ca.crt");

    private sealed record Expected(
        long Rows, decimal Sum, long? MinKey, long? MaxKey);

    private static async Task<int> Main()
    {
        var work = Path.Combine(Root, "work64");
        Directory.CreateDirectory(work);
        var repoRoot = FindRepoRoot();
        var tableNames = ReadDbSetNames(repoRoot);
        Check("64 أسماء جداول النموذج من AppDbContext",
            tableNames.Count >= 150
            && tableNames.Distinct().Count() == tableNames.Count,
            $"tables={tableNames.Count}");

        // ---------- توليد SQLite وهمي واسع ----------
        var sqlitePath = Path.Combine(work, "broad-source.db");
        if (File.Exists(sqlitePath)) File.Delete(sqlitePath);
        var expected = new Dictionary<string, Expected>();
        long totalRows = 0;
        decimal grandSum = 0m;
        var rowCounts = new int[tableNames.Count];
        for (var i = 0; i < tableNames.Count; i++)
            rowCounts[i] =
                tableNames[i] == "Clients" ? 2000
                : i % 17 == 16 ? 0
                : 3 + i % 7;

        using (var sqlite = new SqliteConnection(
                   new SqliteConnectionStringBuilder { DataSource = sqlitePath }.ConnectionString))
        {
            sqlite.Open();
            void Exec(string sql)
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
            Exec("PRAGMA journal_mode=WAL");
            Exec("PRAGMA foreign_keys=ON");
            using var tx = sqlite.BeginTransaction();
            for (var i = 0; i < tableNames.Count; i++)
            {
                var t = tableNames[i];
                var parentFk = i == 0 ? ""
                    : $", \"ParentId\" INTEGER REFERENCES "
                      + $"\"{tableNames[i - 1]}\"(\"Id\")";
                Exec($@"CREATE TABLE ""{t}"" (
                    ""Id"" INTEGER PRIMARY KEY,
                    ""Code"" TEXT NOT NULL UNIQUE,
                    ""Name"" TEXT,
                    ""Amount"" TEXT NOT NULL,
                    ""IsActive"" INTEGER NOT NULL,
                    ""CreatedAtUtc"" TEXT NOT NULL,
                    ""Status"" TEXT NOT NULL,
                    ""Ratio"" REAL,
                    ""Payload"" BLOB,
                    ""SelfParentId"" INTEGER
                        REFERENCES ""{t}""(""Id"")
                    {parentFk},
                    ""RowVersion"" INTEGER NOT NULL)");
                decimal sum = 0m;
                long? minKey = null, maxKey = null;
                for (var r = 0; r < rowCounts[i]; r++)
                {
                    var id = (long)i * 10000 + r + 1;
                    var amount = r == 0 && i % 25 == 0
                        ? 9999999.99m
                        : ((i * 1000L + r * 37L) % 100000) / 100m
                          - 250.25m;
                    sum += amount;
                    minKey ??= id;
                    maxKey = id;
                    using var insert = sqlite.CreateCommand();
                    insert.Transaction = tx;
                    insert.CommandText =
                        $"INSERT INTO \"{t}\" (\"Id\",\"Code\","
                        + "\"Name\",\"Amount\",\"IsActive\","
                        + "\"CreatedAtUtc\",\"Status\",\"Ratio\","
                        + "\"Payload\",\"SelfParentId\""
                        + (i == 0 ? "" : ",\"ParentId\"")
                        + ",\"RowVersion\") VALUES "
                        + "(@id,@code,@name,@amount,@active,"
                        + "@created,@status,@ratio,@payload,"
                        + "@self" + (i == 0 ? "" : ",@parent")
                        + ",@ver)";
                    void P(string n, object? v) =>
                        insert.Parameters.AddWithValue(
                            n, v ?? DBNull.Value);
                    P("@id", id);
                    P("@code", $"T{i}-{r}");
                    P("@name", r % 5 == 4 ? null
                        : $"صف وهمي {t} رقم {r}");
                    P("@amount", amount.ToString(
                        "0.00", CultureInfo.InvariantCulture));
                    P("@active", r % 3 == 2 ? 0 : 1);
                    P("@created", new DateTime(
                        2026, 1 + i % 12, 1 + r % 28,
                        r % 24, r % 60, 0, DateTimeKind.Utc)
                        .ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ",
                            CultureInfo.InvariantCulture));
                    P("@status", r % 4 == 3 ? "Draft" : "Posted");
                    P("@ratio", r % 6 == 5 ? null
                        : (object)((i + r) % 97 / 13.0));
                    P("@payload", r % 7 == 6 ? null
                        : (object)new byte[]
                            { (byte)i, (byte)r, 1, 2, 3 });
                    P("@self", r == 0 ? null : (object)(id - 1));
                    if (i > 0)
                        P("@parent", rowCounts[i - 1] == 0
                            ? null
                            : (object)((long)(i - 1) * 10000
                                + r % rowCounts[i - 1] + 1));
                    P("@ver", 1 + r % 3);
                    insert.ExecuteNonQuery();
                }
                expected[t] = new Expected(
                    rowCounts[i], sum, minKey, maxKey);
                totalRows += rowCounts[i];
                grandSum += sum;
            }
            tx.Commit();
        }
        var emptyTables = rowCounts.Count(c => c == 0);
        Check("64 مصدر وهمي مولد (جداول فارغة وكبير وFK متسلسل)",
            totalRows > 2500 && emptyTables > 0,
            $"rows={totalRows} empty={emptyTables} "
            + $"grandSum={grandSum}");

        // أوصاف من المخطط ثم إغناء دلالات EF (فلوس/تاريخ/bool)
        var descriptors = SqliteSchemaDescriptorBuilder
            .Build(sqlitePath)
            .Select(t => t with
            {
                Columns = t.Columns.Select(c => c.Name switch
                {
                    "Amount" => c with
                    {
                        ClrKind = PgClrKind.Decimal,
                        IsMoney = true, Precision = 18, Scale = 2
                    },
                    "CreatedAtUtc" => c with
                    {
                        ClrKind = PgClrKind.DateTime,
                        DateSemantics = PgDateSemantics.UtcInstant
                    },
                    "IsActive" => c with
                        { ClrKind = PgClrKind.Boolean },
                    "RowVersion" => c with
                        { IsConcurrencyToken = true },
                    _ => c
                }).ToList()
            }).ToList();
        Check("64 أوصاف كل الجداول بقيود FK وفريدة",
            descriptors.Count == tableNames.Count
            && descriptors.Sum(t => t.ForeignKeys.Count)
               >= tableNames.Count
            && descriptors.All(t => t.Uniques.Count >= 1),
            $"fk={descriptors.Sum(t => t.ForeignKeys.Count)} "
            + $"unique={descriptors.Sum(t => t.Uniques.Count)}");

        // ---------- قاعدة هدف وهمية + صلابة 62 ----------
        await AdminSql(
            "DROP DATABASE IF EXISTS triplea_broad64 "
            + "WITH (FORCE)");
        await AdminSql(
            "CREATE DATABASE triplea_broad64 "
            + "OWNER migrator_login");
        await AdminFile("triplea_broad64", Path.Combine(
            repoRoot, "tools", "plan4-postgres",
            "62_roles_triggers_audit.sql"));

        var migrator = Settings("migrator_login", "triplea_broad64");
        var sw = Stopwatch.StartNew();
        var migration = await PostgresMigrationExecutor.ExecuteAsync(
            new PostgresMigrationOptions(
                sqlitePath, migrator, "dummy-migrator-pw",
                descriptors,
                ConfirmDatabaseName: "triplea_broad64",
                BatchSize: 500));
        sw.Stop();
        var outcomes = migration.Copy.Tables;
        Check("64 ترحيل واسع ملتزم بمطابقة كل الجداول",
            migration.Copy.Committed
            && migration.Copy.IsReconciled
            && outcomes.Count == tableNames.Count
            && migration.Copy.TotalRows == totalRows,
            $"tables={outcomes.Count} "
            + $"rows={migration.Copy.TotalRows} "
            + $"{sw.Elapsed.TotalSeconds:F1}s");
        Check("64 بصمة ومجموع ونطاق مفتاح كل جدول متطابقان",
            outcomes.All(o =>
                o.TargetSnapshot != null
                && o.SourceSnapshot.Checksum
                   == o.TargetSnapshot.Checksum
                && o.SourceSnapshot.RowCount
                   == expected[o.Table].Rows
                && o.SourceSnapshot.Sums["Amount"]
                   == expected[o.Table].Sum
                && o.SourceSnapshot.MinKey
                   == expected[o.Table].MinKey
                && o.SourceSnapshot.MaxKey
                   == expected[o.Table].MaxKey),
            "sha+sum+keyrange × " + outcomes.Count);
        var clientsOutcome = outcomes.First(
            o => o.Table == "Clients");
        Check("64 جدول كبير بدفعات (2000 صف / دفعة 500)",
            clientsOutcome.RowsWritten == 2000
            && clientsOutcome.Batches >= 4,
            $"batches={clientsOutcome.Batches}");

        // ---------- تحقق مستقل من PG نفسه ----------
        long pgRows = 0;
        decimal pgSum = 0m;
        var mismatched = new List<string>();
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             migrator, "dummy-migrator-pw"))
        {
            await conn.OpenAsync();
            foreach (var t in tableNames)
            {
                await using var cmd = new NpgsqlCommand(
                    "SELECT count(*), coalesce(sum(\"Amount\"),0),"
                    + " min(\"Id\"), max(\"Id\") FROM triplea.\""
                    + t + "\"", conn);
                await using var reader =
                    await cmd.ExecuteReaderAsync();
                await reader.ReadAsync();
                var rows = reader.GetInt64(0);
                var sum = reader.GetDecimal(1);
                long? min = reader.IsDBNull(2)
                    ? null : reader.GetInt64(2);
                long? max = reader.IsDBNull(3)
                    ? null : reader.GetInt64(3);
                pgRows += rows;
                pgSum += sum;
                var e = expected[t];
                if (rows != e.Rows || sum != e.Sum
                    || min != e.MinKey || max != e.MaxKey)
                    mismatched.Add(t);
            }
        }
        Check("64 تحقق مستقل: عد ومجاميع PG = المصدر المتوقع",
            mismatched.Count == 0 && pgRows == totalRows
            && pgSum == grandSum,
            $"pgRows={pgRows} pgSum={pgSum} "
            + $"mismatch={mismatched.Count}");

        var fkCount = await ScalarLong(migrator, "dummy-migrator-pw",
            "SELECT count(*) FROM pg_constraint c "
            + "JOIN pg_namespace n ON n.oid=c.connamespace "
            + "WHERE n.nspname='triplea' AND c.contype='f'");
        var orphans = await ScalarLong(migrator, "dummy-migrator-pw",
            "SELECT count(*) FROM triplea.\"Transactions\" c "
            + "LEFT JOIN triplea.\"Clients\" p "
            + "ON p.\"Id\"=c.\"ParentId\" "
            + "WHERE c.\"ParentId\" IS NOT NULL AND p.\"Id\" IS NULL");
        Check("64 قيود FK منشأة فعلًا ولا يتامى في عينة متسلسلة",
            fkCount >= tableNames.Count && orphans == 0,
            $"fkConstraints={fkCount} orphans={orphans}");

        // sequence على MAX لجدول أخير ثم حذف الصف التجريبي
        var lastTable = tableNames[^1];
        var lastExpected = expected[lastTable];
        long newId;
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             migrator, "dummy-migrator-pw"))
        {
            await conn.OpenAsync();
            await using var insert = new NpgsqlCommand(
                $"INSERT INTO triplea.\"{lastTable}\" "
                + "(\"Code\",\"Amount\",\"IsActive\","
                + "\"CreatedAtUtc\",\"Status\",\"RowVersion\") "
                + "VALUES ('SEQ-PROBE', 1.00, true, now(),"
                + " 'Draft', 1) RETURNING \"Id\"", conn);
            newId = (long)(await insert.ExecuteScalarAsync())!;
            await using var delete = new NpgsqlCommand(
                $"DELETE FROM triplea.\"{lastTable}\" "
                + "WHERE \"Id\"=@id", conn);
            delete.Parameters.AddWithValue("id", newId);
            await delete.ExecuteNonQueryAsync();
        }
        Check("64 sequence على MAX في آخر جدول",
            lastExpected.MaxKey == null
            || newId == lastExpected.MaxKey + 1,
            $"{lastTable} newId={newId} "
            + $"max={lastExpected.MaxKey}");

        // ---------- عبث 0.01 وعبث نص ----------
        var probe = outcomes.First(o =>
            o.SourceSnapshot.RowCount is >= 3 and < 100);
        var probeId = probe.SourceSnapshot.MinKey!.Value;
        await ExecPg(migrator, "dummy-migrator-pw",
            $"UPDATE triplea.\"{probe.Table}\" SET "
            + "\"Amount\"=\"Amount\"+0.01 WHERE \"Id\"=" + probeId);
        var tamperedSnapshot = await ReadSnapshot(
            migrator, probe.Table);
        var tamperCompare = PostgresReconciliation.Compare(
            new[] { probe.SourceSnapshot },
            new[] { tamperedSnapshot });
        Check("64 عبث +0.01 مكشوف بالمطابقة والفرق مسمى",
            !tamperCompare.IsReconciled
            && tamperCompare.Tables[0].MoneyDifferences
                .Any(d => d.Difference == 0.01m),
            $"{probe.Table} diff="
            + tamperCompare.Tables[0].MoneyDifferences
                .FirstOrDefault()?.Difference);
        await ExecPg(migrator, "dummy-migrator-pw",
            $"UPDATE triplea.\"{probe.Table}\" SET "
            + "\"Amount\"=\"Amount\"-0.01 WHERE \"Id\"=" + probeId);
        var restoredCompare = PostgresReconciliation.Compare(
            new[] { probe.SourceSnapshot },
            new[] { await ReadSnapshot(migrator, probe.Table) });
        Check("64 بعد إرجاع العبث تعود المطابقة كاملة",
            restoredCompare.IsReconciled);

        var probeDescriptor = descriptors.First(
            t => t.Name == probe.Table);
        var checksumBefore = await ReadChecksum(
            migrator, probeDescriptor);
        Check("64 بصمة محسوبة مستقلًا من PG = بصمة المصدر",
            checksumBefore == probe.SourceSnapshot.Checksum,
            checksumBefore[..12] + "…");
        await ExecPg(migrator, "dummy-migrator-pw",
            $"UPDATE triplea.\"{probe.Table}\" SET "
            + "\"Name\"='عبث نصي' WHERE \"Id\"=" + probeId);
        var checksumTampered = await ReadChecksum(
            migrator, probeDescriptor);
        Check("64 عبث نصي بلا أثر مالي تكشفه البصمة",
            checksumTampered != checksumBefore);
        // إرجاع الاسم الأصلي من المصدر
        string? originalName;
        using (var sqlite = new SqliteConnection(
                   new SqliteConnectionStringBuilder { DataSource = sqlitePath, Mode = SqliteOpenMode.ReadOnly }.ConnectionString))
        {
            sqlite.Open();
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText =
                $"SELECT \"Name\" FROM \"{probe.Table}\" "
                + "WHERE \"Id\"=" + probeId;
            originalName = cmd.ExecuteScalar() as string;
        }
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             migrator, "dummy-migrator-pw"))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                $"UPDATE triplea.\"{probe.Table}\" SET "
                + "\"Name\"=@n WHERE \"Id\"=@id", conn);
            cmd.Parameters.AddWithValue(
                "n", (object?)originalName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("id", probeId);
            await cmd.ExecuteNonQueryAsync();
        }
        Check("64 بعد إرجاع النص تعود البصمة الأصلية",
            await ReadChecksum(migrator, probeDescriptor)
            == checksumBefore);

        // ---------- 67 على الحجم الواسع ----------
        var backupSettings = Settings(
            "backup_login", "triplea_broad64");
        var sealKey = SHA256.HashData(Encoding.UTF8.GetBytes(
            "dummy-device-seal-key-broad64"));
        var snapshotPath = Path.Combine(work, "broad-snapshot.db");
        sw.Restart();
        var snapshot = await PostgresOfflineReverse.CopyToSqliteAsync(
            new PgReverseCopyOptions(
                backupSettings, "dummy-backup-pw", descriptors,
                snapshotPath, SealedSnapshot: true,
                SealKey: sealKey, OverwriteExisting: true));
        sw.Stop();
        Check("67 لقطة مختومة واسعة كل الجداول",
            snapshot.Tables.Count == tableNames.Count
            && snapshot.TotalRows == totalRows,
            $"rows={snapshot.TotalRows} "
            + $"{sw.Elapsed.TotalSeconds:F1}s");
        var sealErrors = await PostgresOfflineReverse
            .VerifySealedSnapshotAsync(snapshotPath, sealKey);
        Check("67 ختم اللقطة الواسعة سليم", sealErrors.Count == 0,
            string.Join("؛", sealErrors.Take(2)));

        File.SetAttributes(snapshotPath, FileAttributes.Normal);
        using (var sqlite = new SqliteConnection(
                   new SqliteConnectionStringBuilder { DataSource = snapshotPath }.ConnectionString))
        {
            sqlite.Open();
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText =
                "UPDATE \"Clients\" SET \"Amount\"='0.01' "
                + "WHERE \"Id\"=(SELECT min(\"Id\") FROM \"Clients\")";
            cmd.ExecuteNonQuery();
        }
        var tamperErrors = await PostgresOfflineReverse
            .VerifySealedSnapshotAsync(snapshotPath, sealKey);
        Check("67 عبث بلقطة واسعة مكشوف بالختم",
            tamperErrors.Count > 0,
            string.Join("؛", tamperErrors.Take(1)));

        var reversePath = Path.Combine(work, "broad-reverse.db");
        var reverse = await PostgresOfflineReverse.CopyToSqliteAsync(
            new PgReverseCopyOptions(
                backupSettings, "dummy-backup-pw", descriptors,
                reversePath, OverwriteExisting: true));
        long reverseRows = 0;
        decimal reverseSum = 0m;
        int reverseTables;
        using (var sqlite = new SqliteConnection(
                   new SqliteConnectionStringBuilder { DataSource = reversePath, Mode = SqliteOpenMode.ReadOnly }.ConnectionString))
        {
            sqlite.Open();
            using (var cmd = sqlite.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT count(*) FROM sqlite_master "
                    + "WHERE type='table' "
                    + "AND name NOT LIKE 'sqlite_%'";
                reverseTables =
                    Convert.ToInt32(cmd.ExecuteScalar());
            }
            foreach (var t in tableNames)
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText =
                    $"SELECT \"Amount\" FROM \"{t}\"";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    reverseRows++;
                    reverseSum += decimal.Parse(
                        Convert.ToString(reader.GetValue(0),
                            CultureInfo.InvariantCulture)!,
                        CultureInfo.InvariantCulture);
                }
            }
        }
        Check("67 عكسي واسع PG←SQLite: جداول وصفوف ومجموع",
            reverse.TotalRows == totalRows
            && reverseTables == tableNames.Count
            && reverseRows == totalRows
            && reverseSum == grandSum,
            $"tables={reverseTables} rows={reverseRows} "
            + $"sum={reverseSum}");

        // ---------- 66 على الحجم الواسع ----------
        var backupDir = Path.Combine(work, "backups");
        var backup = await PostgresBackupRestore.BackupAsync(
            new PgBackupOptions(
                backupSettings, "dummy-backup-pw", backupDir,
                "dummy-passphrase-broad64"));
        var plainLeak = Directory.EnumerateFiles(backupDir)
            .Any(f => f.EndsWith(".dump")
                      || f.Contains(".tmp-"));
        Check("66 pg_dump واسع مشفر بلا ملف صريح",
            backup.EncryptedBytes > 0 && !plainLeak
            && File.Exists(backup.ManifestFile),
            $"{backup.EncryptedBytes}B "
            + $"sha={backup.Sha256Hex[..12]}… "
            + $"{backup.Duration.TotalSeconds:F1}s");

        await AdminSql(
            "DROP DATABASE IF EXISTS triplea_broad64_restored "
            + "WITH (FORCE)");
        await AdminSql(
            "CREATE DATABASE triplea_broad64_restored "
            + "OWNER migrator_login");
        var restoredSettings = Settings(
            "migrator_login", "triplea_broad64_restored");
        var restore = await PostgresBackupRestore.RestoreAsync(
            new PgRestoreOptions(
                restoredSettings, "dummy-migrator-pw",
                backup.EncryptedFile, "dummy-passphrase-broad64",
                ConfirmDatabaseName: "triplea_broad64_restored"));
        var restoredTables = await ScalarLong(
            restoredSettings, "dummy-migrator-pw",
            "SELECT count(*) FROM information_schema.tables "
            + "WHERE table_schema='triplea'");
        long restoredRows = 0;
        decimal restoredSum = 0m;
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             restoredSettings,
                             "dummy-migrator-pw"))
        {
            await conn.OpenAsync();
            foreach (var t in tableNames)
            {
                await using var cmd = new NpgsqlCommand(
                    "SELECT count(*), coalesce(sum(\"Amount\"),0)"
                    + " FROM triplea.\"" + t + "\"", conn);
                await using var reader =
                    await cmd.ExecuteReaderAsync();
                await reader.ReadAsync();
                restoredRows += reader.GetInt64(0);
                restoredSum += reader.GetDecimal(1);
            }
        }
        Check("66 استعادة واسعة مجربة: جداول وصفوف ومجموع",
            restoredTables == tableNames.Count
            && restoredRows == totalRows
            && restoredSum == grandSum,
            $"tables={restoredTables} rows={restoredRows} "
            + $"sum={restoredSum} "
            + $"entries={restore.ArchiveEntries} "
            + $"{restore.Duration.TotalSeconds:F1}s");

        Console.WriteLine($"== {_pass} PASS / {_fail} FAIL ==");
        return _fail == 0 ? 0 : 1;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(
                    dir.FullName, "AppDbContext.02DbSets.cs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        // مسار الشجرة المعروف عند التشغيل من أدواتها
        var cwd = Directory.GetCurrentDirectory();
        if (File.Exists(Path.Combine(
                cwd, "AppDbContext.02DbSets.cs")))
            return cwd;
        throw new InvalidOperationException(
            "لم يُعثر على جذر الشجرة (AppDbContext.02DbSets.cs)");
    }

    private static List<string> ReadDbSetNames(string repoRoot)
    {
        var text = File.ReadAllText(Path.Combine(
            repoRoot, "AppDbContext.02DbSets.cs"));
        return Regex.Matches(text,
                @"DbSet<[^>]+>\s+([A-Za-z0-9_]+)")
            .Select(m => m.Groups[1].Value)
            .ToList();
    }

    private static async Task AdminSql(string sql) =>
        await Psql("postgres", "-c", sql);

    private static async Task AdminFile(string db, string file) =>
        await Psql(db, "-q", "-f", file);

    private static async Task Psql(string db, params string[] extra)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "psql",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in new[]
                 {
                     "-h", Root, "-p", "55441", "-U", "postgres",
                     "-d", db, "-v", "ON_ERROR_STOP=1"
                 }.Concat(extra))
            psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                "psql: " + stderr);
    }

    private static async Task<long> ScalarLong(
        PostgresDeviceSettings settings, string pw, string sql)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, pw);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private static async Task ExecPg(
        PostgresDeviceSettings settings, string pw, string sql)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, pw);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<PgTableSnapshot> ReadSnapshot(
        PostgresDeviceSettings settings, string table)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, "dummy-migrator-pw");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*), coalesce(sum(\"Amount\"),0),"
            + " min(\"Id\"), max(\"Id\") FROM triplea.\""
            + table + "\"", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return new PgTableSnapshot(
            table, reader.GetInt64(0),
            new Dictionary<string, decimal>
                { ["Amount"] = reader.GetDecimal(1) },
            Checksum: null,
            MinKey: reader.IsDBNull(2)
                ? null : reader.GetInt64(2),
            MaxKey: reader.IsDBNull(3)
                ? null : reader.GetInt64(3));
    }

    private static async Task<string> ReadChecksum(
        PostgresDeviceSettings settings,
        PgTableDescriptor table)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, "dummy-migrator-pw");
        await conn.OpenAsync();
        var columns = string.Join(",",
            table.Columns.Select(c => "\"" + c.Name + "\""));
        await using var cmd = new NpgsqlCommand(
            $"SELECT {columns} FROM triplea.\"{table.Name}\" "
            + "ORDER BY \"Id\" ASC", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        var builder = new PgCopyChecksumBuilder(table);
        while (await reader.ReadAsync())
        {
            var values = new Dictionary<string, object?>();
            for (var i = 0; i < table.Columns.Count; i++)
            {
                // نفس تطبيع المنفذ الموثق: timestamptz يعود
                // محليًا فيُرد UTC ثم تُنزع المنطقة قبل البصمة.
                object? value = reader.IsDBNull(i)
                    ? null : reader.GetValue(i);
                if (value is DateTime moment)
                    value = DateTime.SpecifyKind(
                        moment.Kind == DateTimeKind.Local
                            ? moment.ToUniversalTime() : moment,
                        DateTimeKind.Unspecified);
                values[table.Columns[i].Name] = value;
            }
            builder.Add(new PgCopyRow(
                Convert.ToInt64(values["Id"]), values));
        }
        return builder.Digest();
    }
}
