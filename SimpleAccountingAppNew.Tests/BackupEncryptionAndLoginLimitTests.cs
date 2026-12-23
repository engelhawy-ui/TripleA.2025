using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 22: تشفير النسخ (AES-GCM + PBKDF2) وفكها وكلمة خاطئة
    /// وعبث، ومخزن كلمة السر مع السابقة، وحد محاولات الدخول
    /// المتدرج، وتكامل BackupService إنشاءً واستعادةً مشفرة.
    /// جولات PBKDF2 في اختبارات الصيغة عند الحد الأدنى المقبول
    /// (100 ألف) لسرعة التشغيل؛ الإنتاج 600 ألف.
    /// </summary>
    [Collection("PermissionService")]
    public class BackupEncryptionAndLoginLimitTests : IDisposable
    {
        private const int TestIterations = 100_000;
        private const string Password = "كلمة-سر-اختبار-طويلة-123";
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(), "triplea-enc-" + Guid.NewGuid().ToString("N"));

        public BackupEncryptionAndLoginLimitTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(string name) => Path.Combine(_dir, name);

        private static byte[] EncryptBytes(byte[] plain, string password = Password)
        {
            using var input = new MemoryStream(plain);
            using var output = new MemoryStream();
            BackupFileEncryption.EncryptStream(input, output, password, TestIterations);
            return output.ToArray();
        }

        private static byte[] DecryptBytes(byte[] cipher, string password = Password)
        {
            using var input = new MemoryStream(cipher);
            using var output = new MemoryStream();
            BackupFileEncryption.DecryptStream(input, output, password);
            return output.ToArray();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(100_000)]
        public void EncryptDecrypt_RoundTrips(int size)
        {
            byte[] plain = RandomNumberGenerator.GetBytes(size);
            byte[] cipher = EncryptBytes(plain);
            Assert.Equal(plain, DecryptBytes(cipher));
            // ملح وnonce عشوائيان: تشفير المحتوى نفسه مرتين يختلف
            Assert.NotEqual(cipher, EncryptBytes(plain));
        }

        [Fact]
        public void EncryptDecrypt_MultiChunkRoundTrips()
        {
            // أكبر من قطعة 1 MiB: حدود القطع وعلم الأخيرة
            byte[] plain = RandomNumberGenerator.GetBytes(2 * 1024 * 1024 + 12345);
            Assert.Equal(plain, DecryptBytes(EncryptBytes(plain)));
        }

        [Fact]
        public void Decrypt_WrongPasswordThrows()
        {
            byte[] cipher = EncryptBytes(Encoding.UTF8.GetBytes("بيانات سرية"));
            Assert.Throws<WrongBackupPasswordException>(
                () => DecryptBytes(cipher, "كلمة-سر-خاطئة-تمامًا"));
        }

        [Fact]
        public void Decrypt_TamperedOrTruncatedThrows()
        {
            byte[] cipher = EncryptBytes(RandomNumberGenerator.GetBytes(5000));

            byte[] tampered = (byte[])cipher.Clone();
            tampered[^5] ^= 0xFF;
            Assert.Throws<WrongBackupPasswordException>(() => DecryptBytes(tampered));

            byte[] truncated = cipher[..^100];
            Assert.Throws<WrongBackupPasswordException>(() => DecryptBytes(truncated));

            byte[] appended = cipher.Concat(new byte[] { 1, 2, 3 }).ToArray();
            Assert.Throws<WrongBackupPasswordException>(() => DecryptBytes(appended));
        }

        [Fact]
        public void EncryptFile_DetectableAndNoPlaintextMarker()
        {
            string plainPath = P("backup.db");
            string encPath = P("backup.db.enc");
            string outPath = P("restored.db");
            File.WriteAllText(plainPath, "MARKER-SECRET-CONTENT-" + new string('x', 5000));

            BackupFileEncryption.EncryptFile(plainPath, encPath, Password, TestIterations);
            Assert.True(BackupFileEncryption.IsEncryptedFile(encPath));
            Assert.False(BackupFileEncryption.IsEncryptedFile(plainPath));
            Assert.DoesNotContain("MARKER-SECRET-CONTENT",
                Encoding.ASCII.GetString(File.ReadAllBytes(encPath)));

            Assert.Throws<WrongBackupPasswordException>(() =>
                BackupFileEncryption.DecryptFile(encPath, outPath, "wrong-password-123"));
            Assert.False(File.Exists(outPath)); // لا ناتج جزئي عند الخطأ

            BackupFileEncryption.DecryptFile(encPath, outPath, Password);
            Assert.Equal(File.ReadAllText(plainPath), File.ReadAllText(outPath));
        }

        [Fact]
        public void SecretStore_RotatesPreviousForDecryptOnly()
        {
            string path = P("secret.bin");
            // حماية اصطناعية قابلة للعكس (DPAPI ويندوز فقط في الإنتاج)
            static byte[] Xor(byte[] b) => b.Select(x => (byte)(x ^ 0x5A)).ToArray();
            var store = new BackupEncryptionSecretStore(path, Xor, Xor);

            Assert.False(store.HasPassword);
            store.SavePassword("first-password-1");
            Assert.Equal("first-password-1", store.TryGetPassword());
            Assert.Equal(new[] { "first-password-1" }, store.TryGetDecryptPasswords());

            store.SavePassword("second-password-2");
            Assert.Equal("second-password-2", store.TryGetPassword());
            Assert.Equal(new[] { "second-password-2", "first-password-1" },
                store.TryGetDecryptPasswords());
            // المحفوظ على القرص ليس كلمة السر صريحة
            Assert.DoesNotContain("second-password-2",
                Encoding.ASCII.GetString(File.ReadAllBytes(path)));

            Assert.Throws<BackupEncryptionException>(() => store.SavePassword("short"));
            store.DeletePassword();
            Assert.False(store.HasPassword);
            Assert.Empty(store.TryGetDecryptPasswords());
        }

        [Fact]
        public void LoginLimiter_LocksProgressivelyAndSuccessResets()
        {
            DateTime now = new(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);
            var limiter = new LoginAttemptLimiter(P("attempts.json"), () => now);

            for (int i = 0; i < 4; i++)
            {
                LoginLockState s = limiter.RecordFailure("admin", 5);
                Assert.False(s.IsLocked);
            }
            LoginLockState locked = limiter.RecordFailure("admin", 5);
            Assert.True(locked.IsLocked);
            Assert.Equal(TimeSpan.FromMinutes(1), locked.RemainingLock);

            // محاولات أثناء القفل لا تمدّده
            now += TimeSpan.FromSeconds(30);
            LoginLockState during = limiter.RecordFailure("admin", 5);
            Assert.True(during.IsLocked);
            Assert.Equal(TimeSpan.FromSeconds(30), during.RemainingLock);

            // بعد الانتهاء: دفعة فشل جديدة تقفل ضعف المدة
            now += TimeSpan.FromSeconds(31);
            Assert.False(limiter.Check("admin", 5).IsLocked);
            for (int i = 0; i < 5; i++)
                locked = limiter.RecordFailure("admin", 5);
            Assert.True(locked.IsLocked);
            Assert.Equal(TimeSpan.FromMinutes(2), locked.RemainingLock);

            // نجاح بعد الانتهاء يصفّر التدرج: القفل التالي دقيقة من جديد
            now += TimeSpan.FromMinutes(3);
            limiter.RecordSuccess("admin");
            for (int i = 0; i < 5; i++)
                locked = limiter.RecordFailure("admin", 5);
            Assert.Equal(TimeSpan.FromMinutes(1), locked.RemainingLock);
        }

        [Fact]
        public void LoginLimiter_PersistsAcrossInstancesAndPerUser()
        {
            DateTime now = DateTime.UtcNow;
            string path = P("attempts2.json");
            var first = new LoginAttemptLimiter(path, () => now);
            for (int i = 0; i < 5; i++)
                first.RecordFailure("admin", 5);

            var second = new LoginAttemptLimiter(path, () => now);
            Assert.True(second.Check("admin", 5).IsLocked);
            Assert.False(second.Check("other", 5).IsLocked);
            // اسم المستخدم لا يُحفظ صريحًا في ملف العداد
            Assert.DoesNotContain("admin", File.ReadAllText(path));
        }

        [Fact]
        public void LoginLimiter_DisabledAtZeroAndCappedDuration()
        {
            var limiter = new LoginAttemptLimiter(P("attempts3.json"), () => DateTime.UtcNow);
            for (int i = 0; i < 30; i++)
                Assert.False(limiter.RecordFailure("admin", 0).IsLocked);
            Assert.Equal(TimeSpan.FromMinutes(60),
                LoginAttemptLimiter.LockDurationForLevel(20));
            Assert.Equal(0, LoginAttemptLimiter.NormalizeMaxAttempts(0));
            Assert.Equal(20, LoginAttemptLimiter.NormalizeMaxAttempts(999));
        }

        private static void MakeDb(string path, string marker)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE T(v TEXT); INSERT INTO T VALUES($v);";
            command.Parameters.AddWithValue("$v", marker);
            command.ExecuteNonQuery();
        }

        private static string ReadMarker(string path)
        {
            using var connection = new SqliteConnection(
                $"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT v FROM T";
            return (string)command.ExecuteScalar()!;
        }

        [Fact]
        public async Task BackupService_EncryptedCreateAndRestore()
        {
            string live = P("live.db");
            string backupDir = P("backups");
            MakeDb(live, "ORIGINAL");
            var service = new BackupService(null, backupDir, live);

            using (BackupEncryptionPolicy.UseEncryptionForTests(true, Password))
            {
                string destination = Path.Combine(backupDir, "Backup_test.db");
                string? actual = await service.CreateDirectBackupWithPathAsync(destination);
                Assert.Equal(destination + ".enc", actual);
                Assert.True(File.Exists(actual));
                Assert.False(File.Exists(destination)); // لا صريح بجانب المشفر
                Assert.True(BackupFileEncryption.IsEncryptedFile(actual!));

                var entries = service.GetBackupEntries();
                Assert.Contains(entries, e => e.IsEncrypted &&
                    e.Kind == BackupFileStore.BackupKind.DatabaseOnly);

                // غيّر الحي ثم استعد بكلمة خاطئة: رفض دون مساس
                SqliteConnection.ClearAllPools();
                File.Delete(live);
                MakeDb(live, "CHANGED");
                await Assert.ThrowsAsync<WrongBackupPasswordException>(() =>
                    service.RestoreBackupAsync(actual!, "wrong-password-123"));
                Assert.Equal("CHANGED", ReadMarker(live));

                // كلمة صحيحة مُدخلة: استعادة، ونسخة أمان ما قبلها مشفرة
                Assert.True(await service.RestoreBackupAsync(actual!, Password));
                Assert.Equal("ORIGINAL", ReadMarker(live));
                Assert.Contains(Directory.GetFiles(backupDir),
                    f => Path.GetFileName(f).StartsWith("PreRestore_") &&
                         f.EndsWith(".db.enc", StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(Directory.GetFiles(backupDir),
                    f => Path.GetFileName(f).StartsWith("PreRestore_") &&
                         f.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
            }
        }

        [Fact]
        public async Task BackupService_EncryptionEnabledWithoutPasswordFailsClosed()
        {
            string live = P("live2.db");
            string backupDir = P("backups2");
            MakeDb(live, "ORIGINAL");
            var service = new BackupService(null, backupDir, live);

            using (BackupEncryptionPolicy.UseEncryptionForTests(true, null))
            {
                string destination = Path.Combine(backupDir, "Backup_test.db");
                Assert.Null(await service.CreateDirectBackupWithPathAsync(destination));
                Assert.NotNull(service.LastError);
                Assert.False(File.Exists(destination));
                Assert.False(File.Exists(destination + ".enc"));
            }
        }

        [Fact]
        public async Task BackupService_EncryptedFullBackupAndRestore()
        {
            string live = P("live3.db");
            string backupDir = P("backups3");
            string attachments = P("attachments");
            Directory.CreateDirectory(attachments);
            File.WriteAllText(Path.Combine(attachments, "note.txt"), "مرفق");
            MakeDb(live, "FULL-ORIGINAL");
            var roots = new[] { new BackupFileStore.AttachmentRoot("SiteAttachments", attachments) };
            var service = new BackupService(null, backupDir, live, roots);

            using (BackupEncryptionPolicy.UseEncryptionForTests(true, Password))
            {
                string destination = Path.Combine(backupDir, "FullBackup_test.zip");
                BackupFileStore.FullBackupInfo info =
                    await service.CreateFullBackupAsync(destination);
                Assert.Equal(destination + ".enc", info.ArchivePath);
                Assert.True(BackupFileEncryption.IsEncryptedFile(info.ArchivePath));
                Assert.False(File.Exists(destination));

                File.WriteAllText(Path.Combine(attachments, "note.txt"), "معدَّل");
                await Assert.ThrowsAsync<WrongBackupPasswordException>(() =>
                    service.RestoreFullBackupAsync(info.ArchivePath, "wrong-password-123"));
                Assert.Equal("معدَّل",
                    File.ReadAllText(Path.Combine(attachments, "note.txt")));

                await service.RestoreFullBackupAsync(info.ArchivePath, Password);
                Assert.Equal("مرفق",
                    File.ReadAllText(Path.Combine(attachments, "note.txt")));
                Assert.Equal("FULL-ORIGINAL", ReadMarker(live));
            }
        }

        [Fact]
        public void CleanupPattern_RotatesEncryptedWithPlain()
        {
            string dir = P("cleanup");
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 4; i++)
            {
                string name = Path.Combine(dir,
                    $"AutoBackup_2026121{i}_000000.db" + (i % 2 == 0 ? ".enc" : string.Empty));
                File.WriteAllText(name, "x");
                File.SetLastWriteTime(name, DateTime.Now.AddDays(i));
            }
            File.WriteAllText(Path.Combine(dir, "Backup_manual.db"), "x");

            int deleted = BackupFileStore.CleanupPattern(
                dir, BackupFileStore.AutoPrefix, keep: 2);
            Assert.Equal(2, deleted);
            Assert.Equal(2, Directory.GetFiles(dir, "AutoBackup_*").Length);
            Assert.True(File.Exists(Path.Combine(dir, "Backup_manual.db")));
        }
    }
}
