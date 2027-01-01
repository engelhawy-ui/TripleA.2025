using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Npgsql;
using SimpleAccountingAppNew.Services.Plan4.Postgres;

/// <summary>
/// بروفة 63/64 الأوسع للمفاتيح ودورات FK: SQLite وهمي
/// بمفاتيح نصية وGuid ومركبة (نص+عدد وGuid+نص) وFK
/// مركب، ودورة FK قابلة للإلغاء على مرحلتين مع FK ذاتي
/// أبوه بعده، ودورة NOT NULL بقيود مؤجلة تُفحص قبل
/// الالتزام وتُعاد فورية، ودورة مركبة، ويتيم دوري يجب
/// أن يتراجع بالترحيل كله. كلها على عنقود PostgreSQL
/// وهمي معزول وبيانات وهمية فقط — لا بيانات حقيقية.
/// التشغيل: PG61_ROOT=/tmp/pg63-64 bash
/// tools/plan4-postgres/setup_dummy_cluster.sh ثم
/// PG61_ROOT=/tmp/pg63-64 dotnet run -c Release
/// --project tools/plan4-postgres/harness63-64-keys
/// </summary>
internal static class Program
{
    private static readonly string Root =
        Environment.GetEnvironmentVariable("PG61_ROOT")
        ?? "/tmp/pg63-64";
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

    private static async Task<int> Main()
    {
        var work = Path.Combine(Root, "work63");
        Directory.CreateDirectory(work);
        var repoRoot = FindRepoRoot();

        await KeysScenario(work, repoRoot);
        await NullableCycleScenario(work, repoRoot);
        await NotNullCycleScenario(work, repoRoot);
        await CompositeCycleScenario(work, repoRoot);
        await OrphanCycleScenario(work, repoRoot);

        Console.WriteLine($"== {_pass} PASS / {_fail} FAIL ==");
        return _fail == 0 ? 0 : 1;
    }

    // ---------- مفاتيح نصية/Guid/مركبة ----------

    private static async Task KeysScenario(
        string work, string repoRoot)
    {
        var sqlitePath = Path.Combine(work, "keys-source.db");
        var lowGuid = "7fffffff-0000-0000-0000-000000000001";
        var highGuid = "80000000-0000-0000-0000-000000000002";
        CreateSqlite(sqlitePath, new[]
        {
            @"CREATE TABLE ""TextCodes"" (
                ""Code"" TEXT PRIMARY KEY,
                ""Name"" TEXT,
                ""Amount"" TEXT NOT NULL)",
            @"CREATE TABLE ""GuidDevices"" (
                ""Id"" GUID PRIMARY KEY,
                ""Name"" TEXT NOT NULL,
                ""Amount"" TEXT NOT NULL)",
            // إعلان Seq قبل Code وترتيب المفتاح Code ثم Seq.
            @"CREATE TABLE ""CompositeLines"" (
                ""Seq"" INTEGER NOT NULL,
                ""Code"" TEXT NOT NULL,
                ""Amount"" TEXT NOT NULL,
                PRIMARY KEY (""Code"", ""Seq""))",
            @"CREATE TABLE ""GuidTextLines"" (
                ""DeviceId"" GUID NOT NULL
                    REFERENCES ""GuidDevices""(""Id""),
                ""Code"" TEXT NOT NULL,
                ""Amount"" TEXT NOT NULL,
                PRIMARY KEY (""DeviceId"", ""Code""))",
            @"CREATE TABLE ""CodeRefs"" (
                ""Id"" INTEGER PRIMARY KEY,
                ""Code"" TEXT REFERENCES ""TextCodes""(""Code""),
                ""LineCode"" TEXT,
                ""LineSeq"" INTEGER,
                ""Amount"" TEXT NOT NULL,
                FOREIGN KEY (""LineCode"", ""LineSeq"")
                    REFERENCES ""CompositeLines""
                        (""Code"", ""Seq""))",
            @"CREATE TABLE ""EmptyText"" (
                ""Code"" TEXT PRIMARY KEY,
                ""Amount"" TEXT NOT NULL)",
            "INSERT INTO \"TextCodes\" VALUES "
                + "('A-1','أول','10.00'),('a10',NULL,'20.00'),"
                + "('a2','ثالث','30.00'),('عميل-1','رابع','40.00')",
            $"INSERT INTO \"GuidDevices\" VALUES "
                + $"('{lowGuid.ToUpperInvariant()}','جهاز أول','1.50'),"
                + $"('{highGuid}','جهاز ثانٍ','2.50')",
            "INSERT INTO \"CompositeLines\" VALUES "
                + "(2,'A','1.00'),(10,'A','2.00'),"
                + "(1,'B','4.00'),(2,'B','8.00')",
            // نفس شكل التخزين الكبير الأحرف: FK النصي في
            // SQLite حساس للحالة، والتطبيع لـ Guid عند النسخ.
            $"INSERT INTO \"GuidTextLines\" VALUES "
                + $"('{lowGuid.ToUpperInvariant()}','x','3.00'),"
                + $"('{highGuid}','a','5.00')",
            "INSERT INTO \"CodeRefs\" VALUES "
                + "(1,'a2','A',10,'7.00'),"
                + "(2,NULL,NULL,NULL,'8.00'),"
                + "(3,'عميل-1','B',1,'9.00')"
        });

        var descriptors = Descriptors(sqlitePath);
        var composite = descriptors.Single(
            t => t.Name == "CompositeLines");
        Check("63 وصف مركب بترتيب مفتاح Code ثم Seq",
            composite.PrimaryKeyColumns
                .Select(c => c.Name)
                .SequenceEqual(new[] { "Code", "Seq" })
            && composite.PrimaryKeyColumns.All(c => !c.IsIdentity),
            string.Join(",", composite.PrimaryKeyColumns
                .Select(c => c.Name)));
        var refs = descriptors.Single(t => t.Name == "CodeRefs");
        Check("63 وصف FK مركب بأعمدته مرتبة",
            refs.ForeignKeys.Any(fk =>
                fk.Columns.SequenceEqual(
                    new[] { "LineCode", "LineSeq" })
                && fk.PrincipalTable == "CompositeLines"
                && fk.PrincipalColumns.SequenceEqual(
                    new[] { "Code", "Seq" })),
            $"fk={refs.ForeignKeys.Count}");

        const string db = "triplea_keys63";
        await CreateDb(db, repoRoot);
        var migration = await Migrate(
            sqlitePath, db, descriptors, batchSize: 2);
        var outcomes = migration.Copy.Tables;
        Check("63/64 ترحيل مفاتيح نصية/Guid/مركبة ملتزم ومطابق",
            migration.Copy.Committed
            && migration.Copy.IsReconciled
            && migration.Copy.TotalRows == 15,
            $"tables={outcomes.Count} rows={migration.Copy.TotalRows}");
        Check("63 نطاقات مفتاح قانونية لكل نوع",
            Outcome(outcomes, "TextCodes")
                    .SourceSnapshot.MinKeyText == "s:3:A-1"
                && Outcome(outcomes, "TextCodes")
                    .SourceSnapshot.MaxKeyText == "s:6:عميل-1"
                && Outcome(outcomes, "GuidDevices")
                    .SourceSnapshot.MinKeyText == "g:" + lowGuid
                && Outcome(outcomes, "GuidDevices")
                    .SourceSnapshot.MaxKeyText == "g:" + highGuid
                && Outcome(outcomes, "CompositeLines")
                    .SourceSnapshot.MinKeyText == "s:1:A|n:2"
                && Outcome(outcomes, "CompositeLines")
                    .SourceSnapshot.MaxKeyText == "s:1:B|n:2"
                && Outcome(outcomes, "EmptyText")
                    .SourceSnapshot.MinKeyText is null,
            Outcome(outcomes, "CompositeLines")
                .SourceSnapshot.MaxKeyText ?? "");
        Check("63 مجاميع فلوس الجداول الجديدة",
            Outcome(outcomes, "TextCodes")
                    .SourceSnapshot.Sums["Amount"] == 100m
                && Outcome(outcomes, "GuidDevices")
                    .SourceSnapshot.Sums["Amount"] == 4m
                && Outcome(outcomes, "CompositeLines")
                    .SourceSnapshot.Sums["Amount"] == 15m
                && Outcome(outcomes, "CodeRefs")
                    .SourceSnapshot.Sums["Amount"] == 24m);

        var migrator = Settings("migrator_login", db);
        var pkDef = await ScalarText(migrator,
            "SELECT pg_get_constraintdef(oid) FROM pg_constraint "
            + "WHERE conname LIKE '%CompositeLines%' "
            + "AND contype='p'");
        var guidType = await ScalarText(migrator,
            "SELECT data_type FROM information_schema.columns "
            + "WHERE table_schema='triplea' "
            + "AND table_name='GuidDevices' AND column_name='Id'");
        var orphans = await ScalarLong(migrator,
            "SELECT count(*) FROM triplea.\"CodeRefs\" r "
            + "LEFT JOIN triplea.\"CompositeLines\" l "
            + "ON l.\"Code\"=r.\"LineCode\" "
            + "AND l.\"Seq\"=r.\"LineSeq\" "
            + "WHERE r.\"LineCode\" IS NOT NULL "
            + "AND l.\"Code\" IS NULL");
        Check("63 مخطط PG: PK مركب بترتيبه وuuid ولا يتامى مركبة",
            pkDef.Contains("PRIMARY KEY (\"Code\", \"Seq\")")
            && guidType == "uuid" && orphans == 0,
            $"{pkDef} type={guidType} orphans={orphans}");

        // sequence للمفتاح العددي المفرد وحده.
        long newId;
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             migrator, "dummy-migrator-pw"))
        {
            await conn.OpenAsync();
            await using var insert = new NpgsqlCommand(
                "INSERT INTO triplea.\"CodeRefs\" "
                + "(\"Amount\") VALUES (1.00) RETURNING \"Id\"",
                conn);
            newId = (long)(await insert.ExecuteScalarAsync())!;
            await using var delete = new NpgsqlCommand(
                "DELETE FROM triplea.\"CodeRefs\" WHERE \"Id\"=@id",
                conn);
            delete.Parameters.AddWithValue("id", newId);
            await delete.ExecuteNonQueryAsync();
        }
        Check("63 sequence على MAX للمفتاح العددي فقط",
            newId == 4, $"newId={newId}");

        // عبث 0.01 على جدول نصي المفتاح تكشفه المطابقة.
        var textOutcome = Outcome(outcomes, "TextCodes");
        await ExecPg(migrator,
            "UPDATE triplea.\"TextCodes\" "
            + "SET \"Amount\"=\"Amount\"+0.01 WHERE \"Code\"='a2'");
        var tampered = await ReadMoneySnapshot(
            migrator, "TextCodes", "\"Code\"");
        var compare = PostgresReconciliation.Compare(
            new[] { textOutcome.SourceSnapshot },
            new[] { tampered });
        Check("64 عبث +0.01 على مفتاح نصي مكشوف",
            !compare.IsReconciled
            && compare.Tables[0].MoneyDifferences
                .Any(d => d.Difference == 0.01m));
        await ExecPg(migrator,
            "UPDATE triplea.\"TextCodes\" "
            + "SET \"Amount\"=\"Amount\"-0.01 WHERE \"Code\"='a2'");

        // عكس أوفلاين مختوم على نفس المفاتيح.
        var sealKey = SHA256.HashData(Encoding.UTF8.GetBytes(
            "dummy-device-seal-key-keys63"));
        var snapshotPath = Path.Combine(work, "keys-snapshot.db");
        var reverse = await PostgresOfflineReverse.CopyToSqliteAsync(
            new PgReverseCopyOptions(
                Settings("backup_login", db), "dummy-backup-pw",
                descriptors, snapshotPath,
                SealedSnapshot: true, SealKey: sealKey,
                OverwriteExisting: true));
        var sealErrors = await PostgresOfflineReverse
            .VerifySealedSnapshotAsync(snapshotPath, sealKey);
        long reverseRows = 0;
        using (var sqlite = new SqliteConnection(
                   new SqliteConnectionStringBuilder { DataSource = snapshotPath, Mode = SqliteOpenMode.ReadOnly }.ConnectionString))
        {
            sqlite.Open();
            foreach (var table in descriptors)
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText =
                    $"SELECT count(*) FROM \"{table.Name}\"";
                reverseRows += Convert.ToInt64(
                    cmd.ExecuteScalar());
            }
        }
        Check("63 عكس أوفلاين مختوم بمفاتيح نصية/Guid/مركبة",
            reverse.TotalRows == 15 && reverseRows == 15
            && sealErrors.Count == 0
            && reverse.Tables.Single(t => t.Table == "TextCodes")
                .MaxKeyText == "s:6:عميل-1",
            $"rows={reverseRows} sealErrors={sealErrors.Count}");
    }

    // ---------- دورة FK قابلة للإلغاء + ذاتي ----------

    private static async Task NullableCycleScenario(
        string work, string repoRoot)
    {
        var sqlitePath = Path.Combine(work, "cycle-source.db");
        CreateSqlite(sqlitePath, new[]
        {
            @"CREATE TABLE ""Departments"" (
                ""Id"" INTEGER PRIMARY KEY,
                ""Name"" TEXT NOT NULL,
                ""ManagerId"" INTEGER
                    REFERENCES ""Employees""(""Id""))",
            @"CREATE TABLE ""Employees"" (
                ""Id"" INTEGER PRIMARY KEY,
                ""Name"" TEXT NOT NULL,
                ""DepartmentId"" INTEGER
                    REFERENCES ""Departments""(""Id""),
                ""ManagerId"" INTEGER
                    REFERENCES ""Employees""(""Id""),
                ""Amount"" TEXT NOT NULL)",
            "INSERT INTO \"Departments\" VALUES "
                + "(1,'إدارة أولى',10),(2,'إدارة ثانية',11)",
            // مدير 10 هو 11 الآتي بعده في ترتيب المفتاح.
            "INSERT INTO \"Employees\" VALUES "
                + "(10,'موظف أول',1,11,'100.00'),"
                + "(11,'موظف ثانٍ',2,NULL,'200.00'),"
                + "(12,'موظف ثالث',2,10,'300.00')"
        });
        var descriptors = Descriptors(sqlitePath);
        const string db = "triplea_cycle63";
        await CreateDb(db, repoRoot);
        var migration = await Migrate(
            sqlitePath, db, descriptors, batchSize: 2);
        var outcomes = migration.Copy.Tables;
        Check("63 دورة FK قابلة للإلغاء ملتزمة على مرحلتين",
            migration.Copy.Committed
            && migration.Copy.IsReconciled
            && Outcome(outcomes, "Departments")
                .DeferredForeignKeyUpdates == 2
            && Outcome(outcomes, "Employees")
                .DeferredForeignKeyUpdates == 3,
            $"deptUpdates={Outcome(outcomes, "Departments").DeferredForeignKeyUpdates} "
            + $"empUpdates={Outcome(outcomes, "Employees").DeferredForeignKeyUpdates}");

        var migrator = Settings("migrator_login", db);
        var deptManager = await ScalarLong(migrator,
            "SELECT \"ManagerId\" FROM triplea.\"Departments\" "
            + "WHERE \"Id\"=1");
        var empManager = await ScalarLong(migrator,
            "SELECT \"ManagerId\" FROM triplea.\"Employees\" "
            + "WHERE \"Id\"=10");
        var orphans = await ScalarLong(migrator,
            "SELECT (SELECT count(*) FROM triplea.\"Departments\" d "
            + "LEFT JOIN triplea.\"Employees\" e "
            + "ON e.\"Id\"=d.\"ManagerId\" "
            + "WHERE d.\"ManagerId\" IS NOT NULL AND e.\"Id\" IS NULL) "
            + "+ (SELECT count(*) FROM triplea.\"Employees\" e "
            + "LEFT JOIN triplea.\"Departments\" d "
            + "ON d.\"Id\"=e.\"DepartmentId\" "
            + "WHERE e.\"DepartmentId\" IS NOT NULL "
            + "AND d.\"Id\" IS NULL)");
        var deferrable = await ScalarLong(migrator,
            "SELECT count(*) FROM pg_constraint c "
            + "JOIN pg_namespace n ON n.oid=c.connamespace "
            + "WHERE n.nspname='triplea' AND c.contype='f' "
            + "AND (c.condeferrable OR NOT c.convalidated)");
        Check("63 قيم الدورة مملوءة ولا يتامى والقيود فورية بعدها",
            deptManager == 10 && empManager == 11
            && orphans == 0 && deferrable == 0,
            $"deptMgr={deptManager} empMgr={empManager} "
            + $"orphans={orphans} deferrableOrInvalid={deferrable}");

        // قيد فوري فعلًا بعد الترحيل: يتيم جديد يُرفض لحظيًا.
        string? sqlState = null;
        try
        {
            await ExecPg(migrator,
                "INSERT INTO triplea.\"Employees\" "
                + "(\"Id\",\"Name\",\"DepartmentId\",\"Amount\") "
                + "VALUES (99,'يتيم',999,1.00)");
        }
        catch (PostgresException ex)
        {
            sqlState = ex.SqlState;
        }
        Check("63 FK فوري بعد الترحيل يرفض يتيمًا جديدًا",
            sqlState == "23503", $"sqlstate={sqlState}");
    }

    // ---------- دورة NOT NULL بقيود مؤجلة ----------

    private static async Task NotNullCycleScenario(
        string work, string repoRoot)
    {
        var sqlitePath = Path.Combine(work, "notnull-source.db");
        CreateSqlite(sqlitePath, new[]
        {
            @"CREATE TABLE ""Alpha"" (
                ""Id"" INTEGER PRIMARY KEY,
                ""BetaId"" INTEGER NOT NULL
                    REFERENCES ""Beta""(""Id""))",
            @"CREATE TABLE ""Beta"" (
                ""Id"" INTEGER PRIMARY KEY,
                ""AlphaId"" INTEGER NOT NULL
                    REFERENCES ""Alpha""(""Id""))",
            "INSERT INTO \"Alpha\" VALUES (1,1),(2,2)",
            "INSERT INTO \"Beta\" VALUES (1,1),(2,2)"
        });
        var descriptors = Descriptors(sqlitePath);
        const string db = "triplea_notnull63";
        await CreateDb(db, repoRoot);
        var migration = await Migrate(
            sqlitePath, db, descriptors, batchSize: 1);
        var migrator = Settings("migrator_login", db);
        var pairs = await ScalarLong(migrator,
            "SELECT count(*) FROM triplea.\"Alpha\" a "
            + "JOIN triplea.\"Beta\" b "
            + "ON b.\"Id\"=a.\"BetaId\" AND b.\"AlphaId\"=a.\"Id\"");
        var deferrable = await ScalarLong(migrator,
            "SELECT count(*) FROM pg_constraint c "
            + "JOIN pg_namespace n ON n.oid=c.connamespace "
            + "WHERE n.nspname='triplea' AND c.contype='f' "
            + "AND (c.condeferrable OR NOT c.convalidated)");
        Check("63 دورة NOT NULL ملتزمة بقيود مؤجلة ثم فورية",
            migration.Copy.Committed
            && migration.Copy.IsReconciled
            && pairs == 2 && deferrable == 0
            && migration.Copy.Tables.All(
                t => t.DeferredForeignKeyUpdates == 0),
            $"pairs={pairs} deferrableOrInvalid={deferrable}");
    }

    // ---------- دورة FK مركبة ----------

    private static async Task CompositeCycleScenario(
        string work, string repoRoot)
    {
        var sqlitePath = Path.Combine(work, "composite-cycle.db");
        CreateSqlite(sqlitePath, new[]
        {
            @"CREATE TABLE ""ParentLines"" (
                ""Code"" TEXT NOT NULL,
                ""Seq"" INTEGER NOT NULL,
                ""ChildCode"" TEXT,
                ""ChildSeq"" INTEGER,
                PRIMARY KEY (""Code"", ""Seq""),
                FOREIGN KEY (""ChildCode"", ""ChildSeq"")
                    REFERENCES ""ChildLines""(""Code"", ""Seq""))",
            @"CREATE TABLE ""ChildLines"" (
                ""Code"" TEXT NOT NULL,
                ""Seq"" INTEGER NOT NULL,
                ""ParentCode"" TEXT,
                ""ParentSeq"" INTEGER,
                PRIMARY KEY (""Code"", ""Seq""),
                FOREIGN KEY (""ParentCode"", ""ParentSeq"")
                    REFERENCES ""ParentLines""(""Code"", ""Seq""))",
            "INSERT INTO \"ParentLines\" VALUES "
                + "('A',1,'A',1),('A',2,NULL,NULL)",
            "INSERT INTO \"ChildLines\" VALUES "
                + "('A',1,'A',1),('B',1,'A',2)"
        });
        var descriptors = Descriptors(sqlitePath);
        const string db = "triplea_compcycle63";
        await CreateDb(db, repoRoot);
        var migration = await Migrate(
            sqlitePath, db, descriptors, batchSize: 1);
        var outcomes = migration.Copy.Tables;
        var migrator = Settings("migrator_login", db);
        var linked = await ScalarLong(migrator,
            "SELECT count(*) FROM triplea.\"ParentLines\" p "
            + "JOIN triplea.\"ChildLines\" c "
            + "ON c.\"Code\"=p.\"ChildCode\" "
            + "AND c.\"Seq\"=p.\"ChildSeq\" "
            + "AND c.\"ParentCode\"=p.\"Code\" "
            + "AND c.\"ParentSeq\"=p.\"Seq\"");
        Check("63 دورة FK مركبة على مرحلتين ملتزمة ومربوطة",
            migration.Copy.Committed
            && migration.Copy.IsReconciled
            && Outcome(outcomes, "ParentLines")
                .DeferredForeignKeyUpdates == 1
            && Outcome(outcomes, "ChildLines")
                .DeferredForeignKeyUpdates == 2
            && linked == 1,
            $"linked={linked}");
    }

    // ---------- يتيم دوري: تراجع كامل ----------

    private static async Task OrphanCycleScenario(
        string work, string repoRoot)
    {
        var sqlitePath = Path.Combine(work, "orphan-source.db");
        CreateSqlite(sqlitePath, new[]
        {
            @"CREATE TABLE ""Departments"" (
                ""Id"" INTEGER PRIMARY KEY,
                ""ManagerId"" INTEGER
                    REFERENCES ""Employees""(""Id""))",
            @"CREATE TABLE ""Employees"" (
                ""Id"" INTEGER PRIMARY KEY,
                ""DepartmentId"" INTEGER
                    REFERENCES ""Departments""(""Id""))",
            "INSERT INTO \"Departments\" VALUES (1,999)",
            "INSERT INTO \"Employees\" VALUES (10,1)"
        });
        var descriptors = Descriptors(sqlitePath);
        const string db = "triplea_orphan63";
        await CreateDb(db, repoRoot);
        string? failure = null;
        try
        {
            await Migrate(sqlitePath, db, descriptors, batchSize: 2);
        }
        catch (Exception ex)
        {
            failure = ex.GetType().Name + ": " + ex.Message;
        }
        var migrator = Settings("migrator_login", db);
        var tablesLeft = await ScalarLong(migrator,
            "SELECT count(*) FROM information_schema.tables "
            + "WHERE table_schema='triplea' "
            + "AND table_name IN ('Departments','Employees')");
        Check("64 يتيم دوري يمنع الالتزام ويتراجع بالمخطط كله",
            failure is not null && tablesLeft == 0,
            $"tablesLeft={tablesLeft} failure="
            + (failure is null
                ? "none"
                : failure[..Math.Min(90, failure.Length)]));
    }

    // ---------- أدوات ----------

    private static PgTableCopyOutcome Outcome(
        IReadOnlyList<PgTableCopyOutcome> outcomes, string table) =>
        outcomes.Single(o => o.Table == table);

    private static IReadOnlyList<PgTableDescriptor> Descriptors(
        string sqlitePath) =>
        SqliteSchemaDescriptorBuilder.Build(sqlitePath)
            .Select(t => t with
            {
                Columns = t.Columns.Select(c =>
                    c.Name == "Amount"
                        ? c with
                        {
                            ClrKind = PgClrKind.Decimal,
                            IsMoney = true,
                            Precision = 18,
                            Scale = 2
                        }
                        : c).ToList()
            }).ToList();

    private static void CreateSqlite(
        string path, IEnumerable<string> statements)
    {
        if (File.Exists(path))
            File.Delete(path);
        using var sqlite = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path }.ConnectionString);
        sqlite.Open();
        // بيانات دورة FK لا تُدخل بترتيب واحد بفرض لحظي؛
        // المصدر الوهمي يُبنى بلا فرض والسلامة النهائية
        // يفحصها الترحيل نفسه (وسيناريو اليتيم مقصود).
        using (var pragma = sqlite.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys=OFF";
            pragma.ExecuteNonQuery();
        }
        foreach (var sql in statements)
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }

    private static async Task CreateDb(string db, string repoRoot)
    {
        await Psql("postgres",
            "-c", $"DROP DATABASE IF EXISTS {db} WITH (FORCE)");
        await Psql("postgres",
            "-c", $"CREATE DATABASE {db} OWNER migrator_login");
        await Psql(db, "-q", "-f", Path.Combine(
            repoRoot, "tools", "plan4-postgres",
            "62_roles_triggers_audit.sql"));
    }

    private static async Task<PostgresMigrationResult> Migrate(
        string sqlitePath, string db,
        IReadOnlyList<PgTableDescriptor> descriptors,
        int batchSize) =>
        await PostgresMigrationExecutor.ExecuteAsync(
            new PostgresMigrationOptions(
                sqlitePath,
                Settings("migrator_login", db),
                "dummy-migrator-pw",
                descriptors,
                ConfirmDatabaseName: db,
                BatchSize: batchSize));

    private static async Task<PgTableSnapshot> ReadMoneySnapshot(
        PostgresDeviceSettings settings, string table,
        string keyColumn)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, "dummy-migrator-pw");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*), coalesce(sum(\"Amount\"),0) "
            + $"FROM triplea.\"{table}\"", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return new PgTableSnapshot(
            table, reader.GetInt64(0),
            new Dictionary<string, decimal>
                { ["Amount"] = reader.GetDecimal(1) });
    }

    private static async Task<long> ScalarLong(
        PostgresDeviceSettings settings, string sql)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, "dummy-migrator-pw");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToInt64(
            await cmd.ExecuteScalarAsync(),
            CultureInfo.InvariantCulture);
    }

    private static async Task<string> ScalarText(
        PostgresDeviceSettings settings, string sql)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, "dummy-migrator-pw");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToString(
            await cmd.ExecuteScalarAsync(),
            CultureInfo.InvariantCulture) ?? "";
    }

    private static async Task ExecPg(
        PostgresDeviceSettings settings, string sql)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, "dummy-migrator-pw");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task Psql(string db, params string[] extra)
    {
        var psi = new ProcessStartInfo
        {
            FileName = File.Exists(
                    "/usr/lib/postgresql/16/bin/psql")
                ? "/usr/lib/postgresql/16/bin/psql"
                : "psql",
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
            throw new InvalidOperationException("psql: " + stderr);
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
        var cwd = Directory.GetCurrentDirectory();
        if (File.Exists(Path.Combine(
                cwd, "AppDbContext.02DbSets.cs")))
            return cwd;
        throw new InvalidOperationException(
            "لم يُعثر على جذر الشجرة (AppDbContext.02DbSets.cs)");
    }
}
