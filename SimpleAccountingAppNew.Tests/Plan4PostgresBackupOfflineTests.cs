using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services.Plan4.Postgres;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمتا 66/67 + قيود FK في 63 وشهادة CA في 61:
    /// قواعد نقية وتشفير/ختم على ملفات مؤقتة بلا خادم؛ الدليل
    /// التنفيذي على PG 16 معزول (SSL/scram/COPY/نسخ/PITR/
    /// أوفلاين) موثق في docs/PLAN4-61-67-POSTGRES.md.
    /// </summary>
    public class Plan4PostgresBackupOfflineTests
    {
        private static PostgresDeviceSettings Settings() => new(
            Enabled: true, Host: "192.168.1.50", Port: 5432,
            Database: "triplea", Username: "backup_login",
            SslMode: PgSslModePlan.VerifyFull,
            SearchPath: "triplea",
            RootCertificatePath: null);

        // ---------- 61: شهادة CA خاصة ----------

        [Fact]
        public void ConnectionString_MissingRootCert_Refused()
        {
            var settings = Settings() with
            {
                RootCertificatePath =
                    Path.Combine(Path.GetTempPath(),
                        "no-such-ca-" + Guid.NewGuid() + ".crt")
            };
            var ex = Assert.Throws<InvalidOperationException>(
                () => PostgresRuntimeProvider
                    .BuildConnectionString(settings, "secret"));
            Assert.Contains("شهادة CA", ex.Message);
        }

        [Fact]
        public void ConnectionString_ExistingRootCert_Included()
        {
            var cert = Path.GetTempFileName();
            try
            {
                var settings = Settings() with
                { RootCertificatePath = cert };
                var cs = PostgresRuntimeProvider
                    .BuildConnectionString(settings, "secret");
                Assert.Contains("Root Certificate", cs);
                Assert.Contains("SSL Mode=VerifyFull", cs);
            }
            finally
            {
                File.Delete(cert);
            }
        }

        // ---------- 63: قيود FK ----------

        [Fact]
        public void ForeignKeySql_QuotesAndReferences()
        {
            var table = new PgTableDescriptor(
                "JournalEntries",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true),
                    new PgColumnDescriptor(
                        "ClientId", PgClrKind.Int64, "INTEGER")
                });
            var sql = NpgsqlCopyTarget
                .BuildCreateForeignKeySql(
                    table,
                    new PgForeignKeyDescriptor(
                        "FK_JournalEntries_Clients",
                        new[] { "ClientId" }, "Clients",
                        new[] { "Id" }));
            Assert.Equal(
                "ALTER TABLE \"JournalEntries\" ADD CONSTRAINT "
                + "\"FK_JournalEntries_Clients\" FOREIGN KEY "
                + "(\"ClientId\") REFERENCES \"Clients\" (\"Id\") "
                + "DEFERRABLE INITIALLY DEFERRED",
                sql);
        }

        [Fact]
        public void LongConstraintNames_ShortenedWithoutCollision()
        {
            // بروفة 64 الأوسع: اسما FK طويلان يختلفان بعد
            // البايت 63 كانا يتصادمان باقتطاع PostgreSQL.
            var parent = PgIdentifier.Shorten(
                "FK_Plan4OwnersMaintenanceCompletionItems_"
                + "Plan4OwnersMaintenance_ParentId");
            var self = PgIdentifier.Shorten(
                "FK_Plan4OwnersMaintenanceCompletionItems_"
                + "Plan4OwnersMaintenanceCompletionItems_"
                + "SelfParentId");
            Assert.NotEqual(parent, self);
            Assert.True(parent.Length <= 63);
            Assert.True(self.Length <= 63);
            // حتمي: نفس الاسم يعطي نفس التقصير دائمًا،
            // والقصير لا يُمس.
            Assert.Equal(parent, PgIdentifier.Shorten(
                "FK_Plan4OwnersMaintenanceCompletionItems_"
                + "Plan4OwnersMaintenance_ParentId"));
            Assert.Equal("FK_Short_Name",
                PgIdentifier.Shorten("FK_Short_Name"));
        }

        [Fact]
        public void SqliteDescriptorBuilder_ReadsForeignKeys()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "pg-fk-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                using (var sqlite =
                       new Microsoft.Data.Sqlite
                           .SqliteConnection(
                               // بلا تجميع: الاتصال المجمّع يبقي
                               // الملف مقفولًا بعد Dispose على
                               // ويندوز فيفشل حذف finally.
                               $"Data Source={path};Pooling=False"))
                {
                    sqlite.Open();
                    using var cmd = sqlite.CreateCommand();
                    cmd.CommandText =
                        "CREATE TABLE \"Clients\" (\"Id\" INTEGER "
                        + "PRIMARY KEY);"
                        + "CREATE TABLE \"JournalEntries\" ("
                        + "\"Id\" INTEGER PRIMARY KEY, "
                        + "\"ClientId\" INTEGER NOT NULL "
                        + "REFERENCES \"Clients\"(\"Id\"))";
                    cmd.ExecuteNonQuery();
                }
                var tables = SqliteSchemaDescriptorBuilder
                    .Build(path);
                var journal = tables.Single(
                    t => t.Name == "JournalEntries");
                var fk = Assert.Single(journal.ForeignKeys);
                Assert.Equal("Clients", fk.PrincipalTable);
                Assert.Equal(
                    new[] { "ClientId" }, fk.Columns);
                Assert.Equal(new[] { "Id" }, fk.PrincipalColumns);
                Assert.Contains("Clients", journal.Dependencies);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // ---------- 66: تشفير النسخة ----------

        [Fact]
        public void BackupEncryption_RoundTripAndTamperRefused()
        {
            var dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(),
                "pg-backup-" + Guid.NewGuid().ToString("N")));
            try
            {
                var plain = Path.Combine(dir.FullName, "a.dump");
                var encrypted = plain + ".enc";
                var restored = plain + ".out";
                var data = new byte[2_500_000];
                RandomNumberGenerator.Fill(data);
                File.WriteAllBytes(plain, data);
                PostgresBackupRestore.EncryptFile(
                    plain, encrypted, "passphrase-long-enough");
                Assert.NotEqual(
                    data.Length,
                    new FileInfo(encrypted).Length);
                PostgresBackupRestore.DecryptFile(
                    encrypted, restored,
                    "passphrase-long-enough");
                Assert.Equal(data, File.ReadAllBytes(restored));

                Assert.Throws<InvalidOperationException>(() =>
                    PostgresBackupRestore.DecryptFile(
                        encrypted, restored, "wrong-passphrase"));

                var bytes = File.ReadAllBytes(encrypted);
                bytes[100] ^= 0xFF;
                File.WriteAllBytes(encrypted, bytes);
                Assert.Throws<InvalidOperationException>(() =>
                    PostgresBackupRestore.DecryptFile(
                        encrypted, restored,
                        "passphrase-long-enough"));
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }

        [Fact]
        public async Task Backup_ShortPassphrase_Refused()
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                PostgresBackupRestore.BackupAsync(
                    new PgBackupOptions(
                        Settings(), "secret",
                        Path.GetTempPath(), "short")));
        }

        [Fact]
        public void WalConfig_NeverOverwritesArchive()
        {
            var config = PostgresBackupRestore
                .BuildWalArchiveConfig("/srv/triplea/wal");
            Assert.Contains("archive_mode = on", config);
            Assert.Contains(
                "test ! -f /srv/triplea/wal/%f", config);
            Assert.Throws<ArgumentException>(() =>
                PostgresBackupRestore.BuildWalArchiveConfig(
                    "/srv/wal'; rm -rf /"));
        }

        [Fact]
        public void PitrConfig_TargetUtcAndPromote()
        {
            var config = PostgresBackupRestore
                .BuildPitrRecoveryConfig(
                    "/srv/triplea/wal",
                    new DateTimeOffset(
                        2026, 12, 28, 10, 0, 0,
                        TimeSpan.FromHours(2)));
            Assert.Contains(
                "recovery_target_time = "
                + "'2026-12-28 08:00:00.000000+00'", config);
            Assert.Contains(
                "recovery_target_action = 'promote'", config);
            Assert.Contains(
                "restore_command = 'cp /srv/triplea/wal/%f %p'",
                config);
        }

        [Fact]
        public void PruneBackups_KeepsMinimumAndRecent()
        {
            var dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(),
                "pg-prune-" + Guid.NewGuid().ToString("N")));
            try
            {
                var now = DateTimeOffset.UtcNow;
                for (var i = 0; i < 5; i++)
                {
                    var file = Path.Combine(
                        dir.FullName,
                        $"triplea-db-2026120{i}.dump.enc");
                    File.WriteAllText(file, "x");
                    File.SetLastWriteTimeUtc(
                        file, now.UtcDateTime.AddDays(-30 - i));
                }
                var unrelated = Path.Combine(
                    dir.FullName, "keep-me.txt");
                File.WriteAllText(unrelated, "x");
                var deleted = PostgresBackupRestore.PruneBackups(
                    dir.FullName, keepDays: 14, keepAtLeast: 2,
                    nowUtc: now);
                Assert.Equal(3, deleted.Count);
                Assert.Equal(
                    2, Directory.EnumerateFiles(
                        dir.FullName, "triplea-*.dump.enc")
                        .Count());
                Assert.True(File.Exists(unrelated));
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }

        // ---------- 67: أوفلاين/ختم/بوابة ----------

        [Fact]
        public void OfflineGuard_BlocksPostingAllowsReading()
        {
            Assert.True(PgOfflineGuard.CanRead(
                PgOperatingMode.OfflineReadOnly));
            var ex = Assert.Throws<InvalidOperationException>(
                () => PgOfflineGuard
                    .RequireOnlineForFinancialPosting(
                        PgOperatingMode.OfflineReadOnly,
                        "ترحيل قيد"));
            Assert.Contains("لا تُحجز أرقام", ex.Message);
            PgOfflineGuard.RequireOnlineForFinancialPosting(
                PgOperatingMode.Online, "ترحيل قيد");
        }

        [Fact]
        public void CutoverGate_RequiresAllConditions()
        {
            var now = new DateTimeOffset(
                2027, 1, 20, 0, 0, 0, TimeSpan.Zero);
            var ready = new PgCutoverGate(
                "لاعودة-2027-01-20",
                now.AddDays(-14),
                BackupRestoreProven: true,
                ReverseSourceProven: true);
            Assert.True(ready.CanDeclareNoReturn(now));
            Assert.False((ready with
            {
                StabilizationStartedUtc = now.AddDays(-13)
            }).CanDeclareNoReturn(now));
            Assert.False((ready with
            {
                BackupRestoreProven = false
            }).CanDeclareNoReturn(now));
            Assert.False((ready with
            {
                NoReturnPointName = null
            }).CanDeclareNoReturn(now));
        }

        [Fact]
        public void Seal_DeterministicAndKeySensitive()
        {
            var key = SHA256.HashData(
                Encoding.UTF8.GetBytes("device-key"));
            var other = SHA256.HashData(
                Encoding.UTF8.GetBytes("other-key"));
            var seal = PostgresOfflineReverse.Seal(
                "{\"rows\":3}", key);
            Assert.Equal(seal, PostgresOfflineReverse.Seal(
                "{\"rows\":3}", key));
            Assert.NotEqual(seal, PostgresOfflineReverse.Seal(
                "{\"rows\":3}", other));
            Assert.NotEqual(seal, PostgresOfflineReverse.Seal(
                "{\"rows\":4}", key));
        }

        [Fact]
        public async Task SealedSnapshot_ShortKey_Refused()
        {
            var tables = new[]
            {
                new PgTableDescriptor(
                    "Clients",
                    new[]
                    {
                        new PgColumnDescriptor(
                            "Id", PgClrKind.Int64, "INTEGER",
                            IsPrimaryKey: true)
                    })
            };
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => PostgresOfflineReverse.CopyToSqliteAsync(
                    new PgReverseCopyOptions(
                        Settings(), "secret", tables,
                        Path.Combine(
                            Path.GetTempPath(), "snap.db"),
                        SealedSnapshot: true,
                        SealKey: new byte[16])));
        }

        [Fact]
        public void SqliteCreateTable_TypesAndKey()
        {
            var table = new PgTableDescriptor(
                "Clients",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true),
                    new PgColumnDescriptor(
                        "Balance", PgClrKind.Decimal, "TEXT",
                        IsMoney: true),
                    new PgColumnDescriptor(
                        "IsActive", PgClrKind.Boolean, "INTEGER")
                });
            var sql = PostgresOfflineReverse
                .BuildCreateSqliteTable(table);
            Assert.Contains("\"Id\" INTEGER NOT NULL PRIMARY KEY", sql);
            Assert.Contains("\"Balance\" TEXT NOT NULL", sql);
            Assert.Contains("\"IsActive\" INTEGER NOT NULL", sql);
        }

        // ---------- 67 موجة 2026-12-29: سد ثغرات ----------

        [Fact]
        public void CutoverGate_StabilizationFloorNotShortenable()
        {
            var now = new DateTimeOffset(
                2027, 1, 20, 0, 0, 0, TimeSpan.Zero);
            // تمرير 1 بدل 14 كان يفتح البوابة بعد يوم واحد.
            var shortcut = new PgCutoverGate(
                "لاعودة-مختصرة", now.AddDays(-2),
                RequiredStabilizationDays: 1,
                BackupRestoreProven: true,
                ReverseSourceProven: true);
            Assert.False(shortcut.CanDeclareNoReturn(now));
            Assert.Contains(shortcut.Blockers(now),
                b => b.Contains("الأرضية"));
            // بداية تثبيت مستقبلية تاريخ غير موثوق.
            var future = shortcut with
            {
                RequiredStabilizationDays = 14,
                StabilizationStartedUtc = now.AddDays(1)
            };
            Assert.False(future.CanDeclareNoReturn(now));
            Assert.Contains(future.Blockers(now),
                b => b.Contains("المستقبل"));
        }

        private static (string Dir, string Db, byte[] Key)
            MakeSealedSnapshot(
                DateTimeOffset createdUtc, bool extraTable)
        {
            var dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(),
                "triplea-snap-" + Guid.NewGuid().ToString("N")));
            var db = Path.Combine(dir.FullName, "snap.db");
            using (var sqlite = new SqliteConnection(
                       $"Data Source={db};Pooling=False"))
            {
                sqlite.Open();
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText =
                    "CREATE TABLE \"Clients\" "
                    + "(\"Id\" INTEGER NOT NULL PRIMARY KEY);"
                    + (extraTable
                        ? "CREATE TABLE \"Smuggled\" "
                          + "(\"Id\" INTEGER);"
                        : "");
                cmd.ExecuteNonQuery();
            }
            var table = new PgTableDescriptor(
                "Clients",
                new[]
                {
                    new PgColumnDescriptor(
                        "Id", PgClrKind.Int64, "INTEGER",
                        IsPrimaryKey: true)
                });
            var checksum =
                new PgCopyChecksumBuilder(table).Digest();
            var body = "{"
                + "\"sourceDatabase\":\"dummy\","
                + "\"createdUtc\":\""
                + createdUtc.ToString("o") + "\","
                + "\"mode\":\"offline-read-only\","
                + "\"tables\":[{"
                + "\"name\":\"Clients\",\"rows\":0,"
                + "\"checksum\":\"" + checksum + "\","
                + "\"minKey\":null,\"maxKey\":null,"
                + "\"minKeyText\":null,\"maxKeyText\":null,"
                + "\"moneySums\":{},"
                + "\"columns\":[{\"name\":\"Id\","
                + "\"kind\":\"Int64\",\"isPrimaryKey\":true,"
                + "\"primaryKeyOrdinal\":0,\"isMoney\":false,"
                + "\"isNullable\":false,"
                + "\"dateSemantics\":\"None\"}],"
                + "\"dependsOn\":[]}]}";
            var key = SHA256.HashData(
                Encoding.UTF8.GetBytes("dummy-device-key"));
            var seal = PostgresOfflineReverse.Seal(body, key);
            File.WriteAllText(db + ".seal.json",
                "{\"format\":\"triplea-offline-snapshot-v1\","
                + "\"bodyJson\":"
                + System.Text.Json.JsonSerializer
                    .Serialize(body)
                + ",\"sealHmacSha256\":\"" + seal + "\"}",
                Encoding.UTF8);
            return (dir.FullName, db, key);
        }

        [Fact]
        public async Task SealedSnapshot_FreshValid_Verifies()
        {
            var now = DateTimeOffset.UtcNow;
            var (dir, db, key) = MakeSealedSnapshot(
                now.AddHours(-1), extraTable: false);
            try
            {
                var errors = await PostgresOfflineReverse
                    .VerifySealedSnapshotAsync(
                        db, key, default, now,
                        TimeSpan.FromHours(24));
                Assert.Empty(errors);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public async Task SealedSnapshot_ExtraTableOutsideManifest_Refused()
        {
            var now = DateTimeOffset.UtcNow;
            var (dir, db, key) = MakeSealedSnapshot(
                now.AddHours(-1), extraTable: true);
            try
            {
                var errors = await PostgresOfflineReverse
                    .VerifySealedSnapshotAsync(
                        db, key, default, now,
                        TimeSpan.FromHours(24));
                Assert.Contains(errors,
                    e => e.Contains("خارج بيان الختم"));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public async Task SealedSnapshot_FutureOrStale_Refused()
        {
            var now = DateTimeOffset.UtcNow;
            var (dirF, dbF, keyF) = MakeSealedSnapshot(
                now.AddDays(1), extraTable: false);
            var (dirS, dbS, keyS) = MakeSealedSnapshot(
                now.AddDays(-3), extraTable: false);
            try
            {
                var future = await PostgresOfflineReverse
                    .VerifySealedSnapshotAsync(
                        dbF, keyF, default, now,
                        TimeSpan.FromHours(24));
                Assert.Contains(future,
                    e => e.Contains("المستقبل"));
                var stale = await PostgresOfflineReverse
                    .VerifySealedSnapshotAsync(
                        dbS, keyS, default, now,
                        TimeSpan.FromHours(24));
                Assert.Contains(stale,
                    e => e.Contains("أقدم من الحد"));
            }
            finally
            {
                Directory.Delete(dirF, true);
                Directory.Delete(dirS, true);
            }
        }

        [Fact]
        public async Task SealedSnapshot_MalformedManifest_ErrorsNotThrow()
        {
            var now = DateTimeOffset.UtcNow;
            var (dir, db, key) = MakeSealedSnapshot(
                now, extraTable: false);
            try
            {
                File.WriteAllText(
                    db + ".seal.json", "{not json",
                    Encoding.UTF8);
                var errors = await PostgresOfflineReverse
                    .VerifySealedSnapshotAsync(db, key);
                Assert.Contains(errors,
                    e => e.Contains("تالف"));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
