using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 6: أمان كتابة الذكاء الاصطناعي (حصر بالمدير، رفض شرط
    /// تافه/كتابة جماعية، نسخة أمان، معاملة بحد صفوف وتراجع، سجل
    /// تدقيق) وأمان التحديث (بصمة SHA-256 منشورة مرافقة تُتحقق قبل
    /// تشغيل المثبّت). كلها بقواعد/ملفات مؤقتة — لا قاعدة حقيقية
    /// ولا Drive ولا شبكة.
    /// </summary>
    public class AiWriteAndUpdateSecurityTests : IDisposable
    {
        private readonly string _tempDir;
        private readonly string _dbPath;
        private readonly string _backupPath;
        private readonly List<AiWriteAuditEntry> _audit = new();
        private int _backupCalls;

        public AiWriteAndUpdateSecurityTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(),
                "triplea-aiwrite-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _dbPath = Path.Combine(_tempDir, "test.db");
            _backupPath = Path.Combine(_tempDir, "AiWriteBackup_test.db");
            SeedItems(150);
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }

        private SqliteConnection OpenDb()
        {
            var connection = new SqliteConnection(
                $"Data Source={_dbPath};Pooling=False");
            connection.Open();
            return connection;
        }

        private void SeedItems(int count)
        {
            using var connection = OpenDb();
            using var create = connection.CreateCommand();
            create.CommandText =
                "CREATE TABLE TodoItems (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL);";
            create.ExecuteNonQuery();
            using var transaction = connection.BeginTransaction();
            for (int i = 1; i <= count; i++)
            {
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = $"INSERT INTO TodoItems (Id, Name) VALUES ({i}, 'item-{i}');";
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        private long CountItems(string where = "")
        {
            using var connection = OpenDb();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM TodoItems " + where;
            return (long)command.ExecuteScalar()!;
        }

        private string? NameOf(int id)
        {
            using var connection = OpenDb();
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT Name FROM TodoItems WHERE Id = {id}";
            return command.ExecuteScalar() as string;
        }

        private Task<AiWriteResult> RunCore(
            string sql, UserRole? role,
            Func<Task<string?>>? backup = null,
            Action<AiWriteAuditEntry>? audit = null)
        {
            return GeminiAIService.ExecuteWriteCoreAsync(
                sql, "tester", role,
                backup ?? (() =>
                {
                    _backupCalls++;
                    File.WriteAllBytes(_backupPath, new byte[] { 1, 2, 3 });
                    return Task.FromResult<string?>(_backupPath);
                }),
                () => new SqliteConnection($"Data Source={_dbPath};Pooling=False"),
                audit ?? (entry => _audit.Add(entry)));
        }

        // ---------- حصر الكتابة بالمدير ----------

        [Theory]
        [InlineData(UserRole.Admin, true)]
        [InlineData(UserRole.Manager, true)]
        [InlineData(UserRole.Accountant, false)]
        [InlineData(UserRole.Employee, false)]
        [InlineData(UserRole.Viewer, false)]
        public void CanRoleWriteViaAi_OnlyAdminAndManager(UserRole role, bool expected)
            => Assert.Equal(expected, GeminiAIService.CanRoleWriteViaAi(role));

        [Fact]
        public void CanRoleWriteViaAi_NoSessionIsDenied()
            => Assert.False(GeminiAIService.CanRoleWriteViaAi(null));

        [Fact]
        public async Task ExecuteWrite_AccountantRejectedBeforeBackupAndExecution()
        {
            var result = await RunCore(
                "UPDATE TodoItems SET Name = 'x' WHERE Id = 1", UserRole.Accountant);

            Assert.False(result.Success);
            Assert.Contains("محصورة بالمسؤول والمدير", result.Message);
            Assert.Equal(0, _backupCalls);
            Assert.Equal("item-1", NameOf(1));
            Assert.Contains(_audit, e => e.Outcome == "Rejected"
                && e.Role == nameof(UserRole.Accountant));
        }

        [Fact]
        public async Task ExecuteWrite_NoSessionRejected()
        {
            var result = await RunCore(
                "DELETE FROM TodoItems WHERE Id = 1", null);

            Assert.False(result.Success);
            Assert.Equal(150, CountItems());
        }

        // ---------- رفض الشروط التافهة والكتابة الجماعية ----------

        [Theory]
        [InlineData("UPDATE TodoItems SET Name = 'x'")]
        [InlineData("DELETE FROM TodoItems")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE 1=1")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE 1 = 1")]
        [InlineData("DELETE FROM TodoItems WHERE 1")]
        [InlineData("DELETE FROM TodoItems WHERE TRUE")]
        [InlineData("DELETE FROM TodoItems WHERE 'a' = 'a'")]
        [InlineData("DELETE FROM TodoItems WHERE 2 > 1")]
        [InlineData("DELETE FROM TodoItems WHERE 1 <> 0")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE (1=1)")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE Id = Id")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE TodoItems.Id >= TodoItems.Id")]
        [InlineData("DELETE FROM TodoItems WHERE Id IS NOT NULL")]
        [InlineData("DELETE FROM TodoItems WHERE Name LIKE '%'")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE Id = 1 OR 1=1")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE Id = 1 OR TRUE")]
        [InlineData("DELETE FROM TodoItems WHERE 1=1 LIMIT 5")]
        // WHERE مختبئ في تعليق أو قيمة أو استعلام فرعي لا يكفي
        [InlineData("UPDATE TodoItems SET Name = 'x' /* WHERE Id = 1 */")]
        [InlineData("UPDATE TodoItems SET Name = 'WHERE Id = 1'")]
        [InlineData("UPDATE TodoItems SET Name = (SELECT Name FROM TodoItems WHERE Id = 1)")]
        // صيغ كتابة خطرة/غير قابلة لعدّ الصفوف
        [InlineData("INSERT OR REPLACE INTO TodoItems (Id, Name) VALUES (1, 'x')")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE Id = 1 RETURNING Id")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE Id = 1; DELETE FROM TodoItems WHERE Id = 2")]
        [InlineData("DROP TABLE TodoItems")]
        [InlineData("UPDATE \"Users\" SET Name = 'x' WHERE Id = 1")]
        public void IsSafeNonQuery_RejectsTrivialOrDangerousWrites(string sql)
        {
            Assert.False(GeminiAIService.IsSafeNonQuery(sql, out string reason),
                $"كان يجب رفض: {sql}");
            Assert.False(string.IsNullOrWhiteSpace(reason));
        }

        [Theory]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE Id = 5")]
        [InlineData("DELETE FROM TodoItems WHERE Id IN (1, 2, 3)")]
        [InlineData("UPDATE TodoItems SET Name = 'x' WHERE Id = 5 AND 1=1")]
        [InlineData("UPDATE TodoItems SET Name = 'a;b' WHERE Id = 5")]
        [InlineData("UPDATE TodoItems SET Name = 'WHERE 1=1' WHERE Id = 5")]
        [InlineData("DELETE FROM TodoItems WHERE Id BETWEEN 1 AND 3")]
        [InlineData("INSERT INTO TodoItems (Name) VALUES ('جديد')")]
        [InlineData("INSERT INTO TodoItems (Name) VALUES ('x'), ('y')")]
        public void IsSafeNonQuery_AllowsSelectiveWrites(string sql)
        {
            Assert.True(GeminiAIService.IsSafeNonQuery(sql, out string reason),
                $"كان يجب قبول: {sql} — السبب: {reason}");
        }

        // ---------- نسخة أمان + معاملة + حد صفوف + تدقيق ----------

        [Fact]
        public async Task ExecuteWrite_AdminSelectiveUpdateCommitsWithBackupAndAudit()
        {
            var result = await RunCore(
                "UPDATE TodoItems SET Name = 'updated' WHERE Id = 7", UserRole.Manager);

            Assert.True(result.Success, result.Message);
            Assert.Equal(1, result.RowsAffected);
            Assert.Equal(_backupPath, result.SafetyBackupPath);
            Assert.Equal(1, _backupCalls);
            Assert.Equal("updated", NameOf(7));
            Assert.Equal(new[] { "Started", "Committed" },
                _audit.Select(e => e.Outcome).ToArray());
            Assert.Equal(_backupPath, _audit[1].SafetyBackupPath);
            Assert.Equal(1, _audit[1].RowsAffected);
        }

        [Fact]
        public async Task ExecuteWrite_OverRowLimitRollsBackCompletely()
        {
            // شرط يبدو انتقائيًا لكنه يطابق 150 صفًا فوق الحد (100)
            var result = await RunCore(
                "UPDATE TodoItems SET Name = 'bulk' WHERE Id > 0", UserRole.Admin);

            Assert.False(result.Success);
            Assert.Contains("أُلغيت كاملة", result.Message);
            Assert.Equal(150, result.RowsAffected);
            Assert.Equal(0, CountItems("WHERE Name = 'bulk'"));
            Assert.Equal("item-1", NameOf(1));
            Assert.Contains(_audit, e => e.Outcome == "RolledBack"
                && e.RowsAffected == 150);
        }

        [Fact]
        public async Task ExecuteWrite_BackupFailureAbortsBeforeExecution()
        {
            var result = await RunCore(
                "DELETE FROM TodoItems WHERE Id = 1", UserRole.Admin,
                backup: () => Task.FromResult<string?>(null));

            Assert.False(result.Success);
            Assert.Contains("نسخة الأمان", result.Message);
            Assert.Equal(150, CountItems());
            Assert.Contains(_audit, e => e.Outcome == "BackupFailed");
        }

        [Fact]
        public async Task ExecuteWrite_AuditFailureAbortsBeforeBackupAndExecution()
        {
            var result = await RunCore(
                "DELETE FROM TodoItems WHERE Id = 1", UserRole.Admin,
                audit: _ => throw new IOException("audit unavailable"));

            Assert.False(result.Success);
            Assert.Contains("سجل تدقيق", result.Message);
            Assert.Equal(0, _backupCalls);
            Assert.Equal(150, CountItems());
        }

        [Fact]
        public async Task ExecuteWrite_SqlErrorRollsBackAndAuditsFailure()
        {
            var result = await RunCore(
                "UPDATE TodoItems SET NoSuchColumn = 'x' WHERE Id = 1", UserRole.Admin);

            Assert.False(result.Success);
            Assert.Equal("item-1", NameOf(1));
            Assert.Contains(_audit, e => e.Outcome == "Failed");
        }

        // ---------- بصمة التحديث ----------

        private string WriteTempFile(string name, string content)
        {
            string path = Path.Combine(_tempDir, name);
            File.WriteAllText(path, content);
            return path;
        }

        [Fact]
        public void Sha256_KnownVectorAndVerification()
        {
            // بصمة "abc" المعروفة قياسيًا
            const string abcSha256 =
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            string path = WriteTempFile("installer.bin", "abc");

            Assert.Equal(abcSha256, UpdateService.ComputeSha256Hex(path));
            Assert.True(UpdateService.VerifySha256(path, abcSha256));
            Assert.True(UpdateService.VerifySha256(path, abcSha256.ToUpperInvariant()));
            Assert.False(UpdateService.VerifySha256(path,
                "000016bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
            Assert.False(UpdateService.VerifySha256(path, "not-a-hash"));
            Assert.False(UpdateService.VerifySha256(path, ""));
        }

        [Theory]
        [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  triplea.v02.15.03.exe")]
        [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad *triplea.v02.15.03.exe")]
        [InlineData("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
        [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  triplea.v02.15.03.exe\r\n")]
        public void TryParseSha256File_AcceptsStandardForms(string content)
        {
            Assert.True(UpdateService.TryParseSha256File(
                content, "triplea.v02.15.03.exe", out string hash, out string error),
                error);
            Assert.Equal(
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                hash);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("xyz")]
        [InlineData("ba7816bf  triplea.v02.15.03.exe")]
        // بصمة تخص ملفًا آخر لا تُقبل للمثبّت المنزَّل
        [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  other.exe")]
        public void TryParseSha256File_RejectsMalformedOrForeign(string content)
        {
            Assert.False(UpdateService.TryParseSha256File(
                content, "triplea.v02.15.03.exe", out _, out string error));
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void FindAssets_SetupAndItsChecksumCompanion()
        {
            var release = new GitHubRelease
            {
                TagName = "v02.15.03",
                Assets = new[]
                {
                    new GitHubAsset { Name = "notes.txt" },
                    new GitHubAsset { Name = "triplea.v02.15.03.exe", Size = 123 },
                    new GitHubAsset { Name = "triplea.v02.15.03.exe.sha256", Size = 90 },
                    new GitHubAsset { Name = "triplea.v02.15.02.exe.sha256", Size = 90 },
                }
            };

            var setup = UpdateService.FindSetupAsset(release);
            Assert.NotNull(setup);
            Assert.Equal("triplea.v02.15.03.exe", setup!.Name);

            var checksum = UpdateService.FindChecksumAsset(release, setup.Name);
            Assert.NotNull(checksum);
            Assert.Equal("triplea.v02.15.03.exe.sha256", checksum!.Name);

            // إصدار بلا بصمة مرافقة: لا أصل بصمة (والخدمة ترفض صراحة)
            var withoutChecksum = new GitHubRelease
            {
                Assets = new[] { new GitHubAsset { Name = "triplea.v02.15.03.exe" } }
            };
            Assert.Null(UpdateService.FindChecksumAsset(
                withoutChecksum, "triplea.v02.15.03.exe"));
        }

        [Fact]
        public void VerifiedInstallerLauncher_OwnExeReverifiesAtLaunchNotCmd()
        {
            // تغيّر مقصود: cmd المؤجل كان يشغّل ملف Temp تُحقق منه
            // قبل ثوانٍ وقابلًا للاستبدال؛ الآن عملية البرنامج نفسه
            // تعيد التحقق لحظة التشغيل وتمسك الملف حتى انتهاء المثبّت
            const string hash =
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            var startInfo = UpdateService.BuildVerifiedInstallerLauncherStartInfo(
                @"C:\Users\Test User\AppData\Local\TripleA_UserData\Updates\abc\triplea.v02.15.03.exe",
                hash, launcherExePath: @"C:\Program Files\TRIPLE.A\TRIPLE.A.exe");

            Assert.Equal(@"C:\Program Files\TRIPLE.A\TRIPLE.A.exe", startInfo.FileName);
            Assert.Contains(UpdateService.VerifiedInstallerArgument, startInfo.Arguments);
            Assert.Contains(hash, startInfo.Arguments);
            Assert.Contains(
                UpdateService.InstallerStartDelaySeconds.ToString(),
                startInfo.Arguments);
            Assert.False(startInfo.UseShellExecute);
        }
    }
}
