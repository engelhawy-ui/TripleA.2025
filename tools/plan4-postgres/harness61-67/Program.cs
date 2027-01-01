using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Npgsql;
using SimpleAccountingAppNew.Services.Plan4.Postgres;

/// <summary>
/// بروفة تنفيذية لمهام 61-67 على عنقود PG16 وهمي معزول
/// (SSL/scram/WAL) ببيانات وهمية وكلمات سر وهمية للبروفة
/// فقط. تُبنى وحدها خارج المشروع حتى لا تصادم بناء الفريق:
/// dotnet run --project tools/plan4-postgres/harness61-67
/// </summary>
internal static class Program
{
    // جذر العنقود الوهمي المعزول (setup_dummy_cluster.sh)
    private static readonly string Root =
        Environment.GetEnvironmentVariable("PG61_ROOT")
        ?? "/tmp/pg61";
    private static int _pass, _fail;
    private static readonly List<string> Results = new();

    private static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        Results.Add($"{(ok ? "PASS" : "FAIL")}  {name}"
                    + (detail.Length > 0 ? $"  [{detail}]" : ""));
        Console.WriteLine(Results[^1]);
    }

    private static PostgresDeviceSettings Settings(
        string user, string db = "triplea_dummy",
        PgSslModePlan ssl = PgSslModePlan.VerifyFull,
        int port = 55441, int timeout = 5) => new(
        Enabled: true, Host: "localhost", Port: port,
        Database: db, Username: user, SslMode: ssl,
        TimeoutSeconds: timeout, CommandTimeoutSeconds: 30,
        SearchPath: "triplea",
        RootCertificatePath: Root + "/ca.crt");

    private static async Task<int> Main()
    {
        var work = Root + "/work";
        Directory.CreateDirectory(work);

        // ---------- 61: مزود/SSL/حالة/retry ----------
        var migrator = Settings("migrator_login");
        var status = await PostgresRuntimeProvider.CheckStatusAsync(
            migrator, "dummy-migrator-pw");
        Check("61 اتصال VerifyFull بشهادة CA خاصة + حالة عربية",
            status.IsReady && status.ServerVersion != null
            && status.ArabicMessage.Contains("متصل"),
            $"{status.State} v={status.ServerVersion} "
            + $"{status.LatencyMilliseconds}ms");

        var badAuth = await PostgresRuntimeProvider.CheckStatusAsync(
            migrator, "wrong-secret-value");
        Check("61 سر خاطئ = AuthenticationFailed عربي بلا تسريب سر",
            badAuth.State == PostgresStatusState.AuthenticationFailed
            && !badAuth.ArabicMessage.Contains("wrong-secret"),
            badAuth.State.ToString());

        var noCa = migrator with { RootCertificatePath = null };
        var sslFail = await PostgresRuntimeProvider.CheckStatusAsync(
            noCa, "dummy-migrator-pw");
        Check("61 VerifyFull بلا CA يرفض الشهادة الذاتية (لا تجاوز)",
            sslFail.State == PostgresStatusState.SslFailed,
            sslFail.State.ToString());

        var down = await PostgresRuntimeProvider.CheckStatusAsync(
            Settings("device_a", port: 55499, timeout: 2),
            "dummy-device-a-pw");
        Check("61 خادم غائب = حالة عربية مصنفة لا استثناء خام",
            down.State is PostgresStatusState.Unreachable
                or PostgresStatusState.Timeout,
            down.State.ToString());

        var attempts = 0;
        var retried = await PostgresRuntimeProvider.ExecuteReadAsync(
            _ =>
            {
                attempts++;
                if (attempts < 3)
                    throw new SocketException(10061);
                return Task.FromResult(42);
            },
            new PostgresRetryOptions(3, 10, 50));
        Check("61 retry قراءة عابرة ينجح في المحاولة الثالثة",
            retried == 42 && attempts == 3, $"attempts={attempts}");

        var constraintAttempts = 0;
        try
        {
            await PostgresRuntimeProvider.ExecuteReadAsync<int>(_ =>
            {
                constraintAttempts++;
                throw new InvalidOperationException("قيد");
            }, new PostgresRetryOptions(3, 10, 50));
        }
        catch (InvalidOperationException) { }
        Check("61 خطأ غير عابر لا يُعاد",
            constraintAttempts == 1);

        var idemRefused = false;
        try
        {
            await PostgresRuntimeProvider.ExecuteIdempotentAsync(
                "", _ => Task.FromResult(1));
        }
        catch (ArgumentException) { idemRefused = true; }
        Check("61 idempotent بلا مفتاح مرفوض", idemRefused);

        var settingsPath = Path.Combine(work, "settings.json");
        PostgresDeviceSettingsStore.Save(migrator, settingsPath);
        var loaded = PostgresDeviceSettingsStore.Load(settingsPath);
        Check("61 إعدادات جهاز بلا سر في الملف وتُستعاد",
            loaded.Username == "migrator_login"
            && !File.ReadAllText(settingsPath)
                .Contains("dummy-migrator"));
        var dpapiRefused = false;
        try
        {
            PostgresDeviceSecretStore.Save(
                "x", Path.Combine(work, "secret.dpapi"));
        }
        catch (InvalidOperationException ex)
        {
            dpapiRefused = ex.Message.Contains("DPAPI");
        }
        Check("61 سر DPAPI على غير ويندوز يُرفض لا يُحفظ صريحًا",
            OperatingSystem.IsWindows() || dpapiRefused);

        // ---------- تجهيز SQLite وهمي ----------
        var sqlitePath = Path.Combine(work, "dummy-source.db");
        if (File.Exists(sqlitePath)) File.Delete(sqlitePath);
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
            Exec(@"CREATE TABLE ""Clients"" (
                ""Id"" INTEGER PRIMARY KEY, ""Name"" TEXT NOT NULL,
                ""Balance"" TEXT NOT NULL,
                ""IsActive"" INTEGER NOT NULL,
                ""CreatedAtUtc"" TEXT NOT NULL,
                ""RowVersion"" INTEGER NOT NULL)");
            Exec(@"CREATE TABLE ""JournalEntries"" (
                ""Id"" INTEGER PRIMARY KEY,
                ""ClientId"" INTEGER NOT NULL
                    REFERENCES ""Clients""(""Id""),
                ""Amount"" TEXT NOT NULL,
                ""Status"" TEXT NOT NULL,
                ""RowVersion"" INTEGER NOT NULL)");
            Exec(@"INSERT INTO ""Clients"" VALUES
                (10,'عميل وهمي أ','1234567.89',1,'2026-12-01T08:00:00.0000000Z',1),
                (20,'عميل وهمي ب','-250.25',0,'2026-12-02T09:30:00.0000000Z',3),
                (30,'عميل وهمي ج','100.50',1,'2026-12-03T10:00:00.0000000Z',1)");
            Exec(@"INSERT INTO ""JournalEntries"" VALUES
                (100,10,'5000.00','Posted',1),
                (101,10,'-1250.75','Draft',1),
                (102,20,'999.99','Posted',2)");
        }
        var attachSrc = Path.Combine(work, "attachments-src");
        var attachDst = Path.Combine(work, "attachments-dst");
        Directory.CreateDirectory(
            Path.Combine(attachSrc, "client-10"));
        File.WriteAllText(
            Path.Combine(attachSrc, "client-10", "contract.txt"),
            "مرفق وهمي للبروفة");
        File.WriteAllBytes(
            Path.Combine(attachSrc, "scan.bin"),
            new byte[] { 1, 2, 3, 4, 5 });

        var tables = new List<PgTableDescriptor>
        {
            new("JournalEntries", new[]
            {
                new PgColumnDescriptor("Id", PgClrKind.Int64,
                    "INTEGER", IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor("ClientId", PgClrKind.Int64,
                    "INTEGER"),
                new PgColumnDescriptor("Amount", PgClrKind.Decimal,
                    "TEXT", IsMoney: true, Precision: 18, Scale: 2),
                new PgColumnDescriptor("Status", PgClrKind.Text,
                    "TEXT"),
                new PgColumnDescriptor("RowVersion",
                    PgClrKind.Int64, "INTEGER",
                    IsConcurrencyToken: true)
            }, DependsOn: new[] { "Clients" },
            ForeignKeyList: new[]
            {
                new PgForeignKeyDescriptor(
                    "FK_JournalEntries_Clients_ClientId",
                    new[] { "ClientId" }, "Clients",
                    new[] { "Id" })
            }),
            new("Clients", new[]
            {
                new PgColumnDescriptor("Id", PgClrKind.Int64,
                    "INTEGER", IsPrimaryKey: true, IsIdentity: true),
                new PgColumnDescriptor("Name", PgClrKind.Text,
                    "TEXT"),
                new PgColumnDescriptor("Balance", PgClrKind.Decimal,
                    "TEXT", IsMoney: true, Precision: 18, Scale: 2),
                new PgColumnDescriptor("IsActive",
                    PgClrKind.Boolean, "INTEGER"),
                new PgColumnDescriptor("CreatedAtUtc",
                    PgClrKind.DateTime, "TEXT",
                    DateSemantics: PgDateSemantics.UtcInstant),
                new PgColumnDescriptor("RowVersion",
                    PgClrKind.Int64, "INTEGER",
                    IsConcurrencyToken: true)
            })
        };

        // ---------- 63+64: ترحيل فعلي بمطابقة ----------
        var migration = await PostgresMigrationExecutor.ExecuteAsync(
            new PostgresMigrationOptions(
                sqlitePath, migrator, "dummy-migrator-pw", tables,
                ConfirmDatabaseName: "triplea_dummy",
                BatchSize: 2,
                AttachmentSourceRoot: attachSrc,
                AttachmentTargetRoot: attachDst));
        Check("63 ترحيل COPY ملتزم بمطابقة كاملة",
            migration.Copy.Committed
            && migration.Copy.IsReconciled
            && migration.Copy.TotalRows == 6,
            $"rows={migration.Copy.TotalRows} "
            + $"order={string.Join(">", migration.OrderedTables)}");
        foreach (var outcome in migration.Copy.Tables)
            Check($"64 مطابقة {outcome.Table} عد/مجموع/بصمة",
                outcome.SourceSnapshot.RowCount
                    == outcome.TargetSnapshot!.RowCount
                && outcome.SourceSnapshot.Checksum
                    == outcome.TargetSnapshot.Checksum,
                $"rows={outcome.SourceSnapshot.RowCount} "
                + "sums=" + string.Join(",", outcome
                    .SourceSnapshot.MoneySums.Select(
                        p => $"{p.Key}={p.Value}"))
                + $" sha={outcome.SourceSnapshot.Checksum[..12]}…");
        Check("63 مرفقات لجذر خادم ببصمة مطابقة",
            migration.Attachments.FilesCopied == 2
            && File.ReadAllText(Path.Combine(
                   attachDst, "client-10", "contract.txt"))
               == "مرفق وهمي للبروفة");

        // ربط triggers 62 على الجداول المرحلة
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             migrator, "dummy-migrator-pw"))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                PostgresServerHardening.BuildAttachScript(tables),
                conn);
            await cmd.ExecuteNonQueryAsync();
        }
        Check("62 ربط triggers تدقيق/RowVersion/Posted بالجداول",
            true);

        // sequence + FK + صلاحيات جهاز
        var deviceA = Settings("device_a");
        long newId;
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             deviceA, "dummy-device-a-pw"))
        {
            await conn.OpenAsync();
            await using (var ctx = new NpgsqlCommand(
                PostgresServerHardening.BuildSessionContextScript(
                    "dummy-user", "device-a"), conn))
                await ctx.ExecuteNonQueryAsync();
            await using var insert = new NpgsqlCommand(
                "INSERT INTO triplea.\"Clients\" "
                + "(\"Name\",\"Balance\",\"IsActive\","
                + "\"CreatedAtUtc\",\"RowVersion\") VALUES "
                + "('عميل بعد الترحيل', 10.00, true, now(), 1) "
                + "RETURNING \"Id\"", conn);
            newId = (long)(await insert.ExecuteScalarAsync())!;
        }
        Check("63 sequence على MAX: أول إدخال بعد الترحيل = 31",
            newId == 31, $"newId={newId}");

        var fkBlocked = false;
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             deviceA, "dummy-device-a-pw"))
        {
            await conn.OpenAsync();
            try
            {
                await using var orphan = new NpgsqlCommand(
                    "INSERT INTO triplea.\"JournalEntries\" "
                    + "(\"ClientId\",\"Amount\",\"Status\","
                    + "\"RowVersion\") VALUES "
                    + "(99999, 1.00, 'Draft', 1)", conn);
                await orphan.ExecuteNonQueryAsync();
            }
            catch (PostgresException ex)
            {
                fkBlocked = ex.SqlState == "23503";
            }
        }
        Check("63 قيد FK فعلي يرفض يتيمًا (23503)", fkBlocked);

        // ---------- 65: تزامن جهازين عبر Npgsql ----------
        async Task<(NpgsqlConnection Conn, long Version)> ReadClient(
            PostgresDeviceSettings s, string pw)
        {
            var conn = PostgresRuntimeProvider.CreateConnection(s, pw);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "SELECT \"RowVersion\" FROM triplea.\"Clients\" "
                + "WHERE \"Id\"=10", conn);
            var v = (long)(await cmd.ExecuteScalarAsync())!;
            return (conn, v);
        }
        var (connA, verA) = await ReadClient(
            deviceA, "dummy-device-a-pw");
        var (connB, verB) = await ReadClient(
            Settings("device_b"), "dummy-device-b-pw");
        async Task<int> UpdateBalance(
            NpgsqlConnection conn, long version, decimal delta)
        {
            await using var cmd = new NpgsqlCommand(
                "UPDATE triplea.\"Clients\" SET "
                + "\"Balance\"=\"Balance\"+@d WHERE \"Id\"=10 "
                + "AND \"RowVersion\"=@v", conn);
            cmd.Parameters.AddWithValue("d", delta);
            cmd.Parameters.AddWithValue("v", version);
            return await cmd.ExecuteNonQueryAsync();
        }
        var first = await UpdateBalance(connA, verA, 100m);
        var second = await UpdateBalance(connB, verB, 100m);
        Check("65 تعارض متفائل: أول ينجح وثانٍ 0 صف لا دهس صامت",
            first == 1 && second == 0, $"A={first} B={second}");
        var (_, verB2) = await ReadClient(
            Settings("device_b"), "dummy-device-b-pw");
        var retry = await UpdateBalance(connB, verB2, 100m);
        await using (var verify = new NpgsqlCommand(
            "SELECT \"Balance\", \"RowVersion\" FROM "
            + "triplea.\"Clients\" WHERE \"Id\"=10", connA))
        await using (var reader = await verify.ExecuteReaderAsync())
        {
            await reader.ReadAsync();
            var balance = reader.GetDecimal(0);
            var version = reader.GetInt64(1);
            Check("65 إعادة محاولة بعد قراءة: لا فقد ولا ازدواج",
                retry == 1 && balance == 1234567.89m + 200m
                && version == verA + 2,
                $"balance={balance} version {verA}->{version}");
        }
        await connA.DisposeAsync();
        await connB.DisposeAsync();

        // Posted محمي + تدقيق
        var postedBlocked = false;
        await using (var conn = PostgresRuntimeProvider
                         .CreateConnection(
                             deviceA, "dummy-device-a-pw"))
        {
            await conn.OpenAsync();
            try
            {
                await using var cmd = new NpgsqlCommand(
                    "UPDATE triplea.\"JournalEntries\" SET "
                    + "\"Amount\"=1 WHERE \"Id\"=100", conn);
                await cmd.ExecuteNonQueryAsync();
            }
            catch (PostgresException ex)
            {
                postedBlocked = ex.SqlState == "42501";
            }
        }
        Check("62 قيد Posted لا يُعدَّل من جهاز التطبيق",
            postedBlocked);

        // ---------- 66: نسخ مشفر + استعادة ----------
        var backupDir = Path.Combine(work, "backups");
        var backupSettings = Settings("backup_login");
        var backup = await PostgresBackupRestore.BackupAsync(
            new PgBackupOptions(
                backupSettings, "dummy-backup-pw", backupDir,
                "dummy-passphrase-for-rehearsal"));
        Check("66 pg_dump بحساب backup مشفر + بيان بصمة",
            File.Exists(backup.EncryptedFile)
            && File.Exists(backup.ManifestFile)
            && backup.EncryptedBytes > 0,
            $"{backup.EncryptedBytes}B sha={backup.Sha256Hex[..12]}… "
            + $"{backup.Duration.TotalSeconds:F1}s");
        var plainLeak = Directory.EnumerateFiles(backupDir)
            .Any(f => f.EndsWith(".dump")
                      || f.Contains(".tmp-"));
        Check("66 لا ملف نسخة صريح متبقٍ بعد التشفير", !plainLeak);

        // قاعدة استعادة فارغة يملكها المرحل
        await AdminSql(
            "CREATE DATABASE triplea_restored "
            + "OWNER migrator_login");
        var restore = await PostgresBackupRestore.RestoreAsync(
            new PgRestoreOptions(
                Settings("migrator_login", "triplea_restored"),
                "dummy-migrator-pw", backup.EncryptedFile,
                "dummy-passphrase-for-rehearsal",
                ConfirmDatabaseName: "triplea_restored"));
        var restoredCount = await ScalarLong(
            Settings("migrator_login", "triplea_restored"),
            "dummy-migrator-pw",
            "SELECT count(*) FROM triplea.\"Clients\"");
        var restoredSum = await ScalarDecimal(
            Settings("migrator_login", "triplea_restored"),
            "dummy-migrator-pw",
            "SELECT sum(\"Balance\") FROM triplea.\"Clients\"");
        Check("66 استعادة مجربة: صفوف ومجموع مطابقان للأصل",
            restoredCount == 4
            && restoredSum == 1234567.89m + 200m - 250.25m
                               + 100.50m + 10.00m,
            $"rows={restoredCount} sum={restoredSum} "
            + $"entries={restore.ArchiveEntries} "
            + $"{restore.Duration.TotalSeconds:F1}s");

        var wrongPassRefused = false;
        try
        {
            await PostgresBackupRestore.RestoreAsync(
                new PgRestoreOptions(
                    Settings("migrator_login", "triplea_restored"),
                    "dummy-migrator-pw", backup.EncryptedFile,
                    "wrong-passphrase-value",
                    ConfirmDatabaseName: "triplea_restored"));
        }
        catch (InvalidOperationException ex)
        {
            wrongPassRefused = ex.Message.Contains("فك تشفير");
        }
        Check("66 عبارة خاطئة تُرفض قبل أي استعادة",
            wrongPassRefused);

        // عبث بالملف المشفر تكشفه البصمة
        var tampered = Path.Combine(backupDir, "tampered.enc");
        File.Copy(backup.EncryptedFile, tampered);
        File.Copy(backup.ManifestFile, tampered + ".manifest.json");
        var bytes = File.ReadAllBytes(tampered);
        bytes[^5] ^= 0xFF;
        File.WriteAllBytes(tampered, bytes);
        var tamperRefused = false;
        try
        {
            await PostgresBackupRestore.RestoreAsync(
                new PgRestoreOptions(
                    Settings("migrator_login", "triplea_restored"),
                    "dummy-migrator-pw", tampered,
                    "dummy-passphrase-for-rehearsal",
                    ConfirmDatabaseName: "triplea_restored"));
        }
        catch (InvalidOperationException ex)
        {
            tamperRefused = ex.Message.Contains("بصمة");
        }
        Check("66 عبث بملف النسخة تكشفه بصمة البيان",
            tamperRefused);

        // ---------- 67: لقطة مختومة + عكسي + حارس ----------
        var sealKey = SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(
                "dummy-device-seal-key-rehearsal"));
        var snapshotPath = Path.Combine(work, "offline-snapshot.db");
        var snapshot = await PostgresOfflineReverse.CopyToSqliteAsync(
            new PgReverseCopyOptions(
                backupSettings, "dummy-backup-pw", tables,
                snapshotPath, SealedSnapshot: true,
                SealKey: sealKey, OverwriteExisting: true));
        Check("67 لقطة أوفلاين مختومة من PG بمطابقة جداول",
            snapshot.TotalRows == 7
            && snapshot.ManifestPath != null
            && File.Exists(snapshot.ManifestPath),
            $"rows={snapshot.TotalRows}");
        var sealErrors = await PostgresOfflineReverse
            .VerifySealedSnapshotAsync(snapshotPath, sealKey);
        Check("67 تحقق ختم اللقطة سليم",
            sealErrors.Count == 0,
            string.Join("؛", sealErrors));

        // عبث ببيانات اللقطة بعد رفع القراءة فقط
        File.SetAttributes(snapshotPath, FileAttributes.Normal);
        using (var sqlite = new SqliteConnection(
                   new SqliteConnectionStringBuilder { DataSource = snapshotPath }.ConnectionString))
        {
            sqlite.Open();
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "UPDATE \"Clients\" SET "
                + "\"Balance\"='1.00' WHERE \"Id\"=10";
            cmd.ExecuteNonQuery();
        }
        var tamperErrors = await PostgresOfflineReverse
            .VerifySealedSnapshotAsync(snapshotPath, sealKey);
        Check("67 عبث ببيانات اللقطة تكشفه البصمة/المجموع",
            tamperErrors.Count > 0,
            string.Join("؛", tamperErrors.Take(2)));

        var reversePath = Path.Combine(work, "reverse-live.db");
        var reverse = await PostgresOfflineReverse.CopyToSqliteAsync(
            new PgReverseCopyOptions(
                backupSettings, "dummy-backup-pw", tables,
                reversePath, OverwriteExisting: true));
        long reverseClients;
        using (var sqlite = new SqliteConnection(
                   new SqliteConnectionStringBuilder { DataSource = reversePath, Mode = SqliteOpenMode.ReadOnly }.ConnectionString))
        {
            sqlite.Open();
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText =
                "SELECT count(*) FROM \"Clients\"";
            reverseClients = (long)cmd.ExecuteScalar()!;
        }
        Check("67 مصدر عكسي PG←SQLite حي بمفاتيح محفوظة",
            reverse.TotalRows == 7 && reverseClients == 4);

        var guardBlocked = false;
        try
        {
            PgOfflineGuard.RequireOnlineForFinancialPosting(
                PgOperatingMode.OfflineReadOnly, "ترحيل قيد");
        }
        catch (InvalidOperationException)
        {
            guardBlocked = true;
        }
        Check("67 ترحيل مالي أوفلاين محجوب صراحة", guardBlocked);

        var gate = new PgCutoverGate(
            "نقطة-لاعودة-وهمية",
            DateTimeOffset.UtcNow.AddDays(-3),
            BackupRestoreProven: true,
            ReverseSourceProven: true);
        Check("67 نقطة لاعودة محجوبة قبل اكتمال أسبوعي التثبيت",
            !gate.CanDeclareNoReturn(DateTimeOffset.UtcNow)
            && gate.Blockers(DateTimeOffset.UtcNow).Count == 1);

        // تدقيق: سلسلة سليمة وقيود موجودة
        var auditCount = await ScalarLong(
            Settings("auditor_login"), "dummy-auditor-pw",
            "SELECT count(*) FROM triplea_audit.audit_log");
        Check("62 تدقيق خادمي سجل كتابات الأجهزة",
            auditCount >= 3, $"audit={auditCount}");

        Console.WriteLine(
            $"== {_pass} PASS / {_fail} FAIL ==");
        return _fail == 0 ? 0 : 1;
    }

    private static async Task AdminSql(string sql)
    {
        // إدارة العنقود الوهمي عبر مقبس محلي trust (بروفة فقط)
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "psql",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in new[]
                 {
                     "-h", Root, "-p", "55441",
                     "-U", "postgres", "-d", "postgres",
                     "-v", "ON_ERROR_STOP=1", "-c", sql
                 })
            psi.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(psi)!;
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                await process.StandardError.ReadToEndAsync());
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

    private static async Task<decimal> ScalarDecimal(
        PostgresDeviceSettings settings, string pw, string sql)
    {
        await using var conn = PostgresRuntimeProvider
            .CreateConnection(settings, pw);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToDecimal(await cmd.ExecuteScalarAsync());
    }
}
