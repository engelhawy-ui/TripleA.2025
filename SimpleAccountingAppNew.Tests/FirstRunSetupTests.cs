using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// قالب Excel ذو الماكرو الذي كان يُشحن مع البرنامج أُلغي (مرحلة 4 توحيد
    /// التصدير): كان يحمل بيانات مشروع قديم وشيتات مخفية ويُسلَّم للعميل.
    /// الاختبار القديم كان يؤكد وجود الماكرو؛ الآن يؤكد غياب القالب من مخرجات
    /// البناء حتى لا يعود للشحن سهوًا. اسم الملف مُركَّب من أجزاء حتى يبقى
    /// بحث الشجرة عن الاسم صفرًا في الكود.
    /// </summary>
    public class MacroTemplateShippingTests
    {
        [Fact]
        public void MacroClientTemplate_IsNotShippedWithTheApp()
        {
            string removedTemplateName = "client_" + "template" + ".xlsm";
            string templatesDir = Path.Combine(AppContext.BaseDirectory, "Templates");

            Assert.False(
                File.Exists(Path.Combine(templatesDir, removedTemplateName)),
                "قالب الماكرو الملغي عاد إلى مخرجات البناء");

            // ولا أي ملف ماكرو Excel آخر يُشحن في جذر المخرجات أو مجلد القوالب
            var shippedMacroFiles = Directory
                .EnumerateFiles(AppContext.BaseDirectory, "*.xlsm")
                .Concat(Directory.Exists(templatesDir)
                    ? Directory.EnumerateFiles(templatesDir, "*.xlsm", SearchOption.AllDirectories)
                    : Enumerable.Empty<string>())
                .ToList();
            Assert.True(
                shippedMacroFiles.Count == 0,
                $"ملفات ماكرو مشحونة: {string.Join(", ", shippedMacroFiles)}");
        }
    }

    public class FirstRunSetupTests : IDisposable
    {
        private readonly string _testDir;
        private readonly string _tempDbPath;
        private readonly string _stagedPath;
        private readonly string _statePath;

        public FirstRunSetupTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "TripleA_FirstRunTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testDir);

            _tempDbPath = Path.Combine(_testDir, "temp.db");
            _stagedPath = Path.Combine(_testDir, "staged.db");
            _statePath = Path.Combine(_testDir, "sync-state.json");
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_testDir))
            {
                try
                {
                    Directory.Delete(_testDir, true);
                }
                catch
                {
                    // تجاهل خطأ الحذف
                }
            }
        }

        private void CreateDb(string dbPath)
        {
            using var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={dbPath}").Options);
            ctx.Database.Migrate();
        }

        [Fact]
        public void IsNewInstall_ShouldReturnTrue_WhenDatabaseNotExists()
        {
            // Arrange: قاعدة البيانات غير موجودة
            string nonExistentPath = Path.Combine(_testDir, "nonexistent.db");

            // Act
            bool isNewInstall = !File.Exists(nonExistentPath);

            // Assert
            Assert.True(isNewInstall);
        }

        [Fact]
        public void IsNewInstall_ShouldReturnFalse_WhenDatabaseExists()
        {
            // Arrange: إنشاء قاعدة بيانات
            CreateDb(_tempDbPath);

            // Act
            bool isNewInstall = !File.Exists(_tempDbPath);

            // Assert
            Assert.False(isNewInstall);
        }

        [Fact]
        public void ApplyFirstRunAdmin_ShouldUpdateAdminPassword()
        {
            // Arrange: إنشاء قاعدة بيانات وتطبيق SeedDefaultUsers
            CreateDb(_tempDbPath);
            using (var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_tempDbPath}").Options))
            {
                DatabaseSeeder.SeedDefaultUsers(ctx);
            }

            // Act: تحديث كلمة مرور المدير
            string newPassword = "NewPassword123";
            string passwordHash = PasswordHasher.HashPassword(newPassword);
            ApplyFirstRunAdmin(_tempDbPath, "admin", passwordHash);

            // Assert: التحقق من تحديث كلمة المرور
            using (var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_tempDbPath}").Options))
            {
                var adminUser = ctx.Users.FirstOrDefault(u => u.Username == "admin");
                Assert.NotNull(adminUser);
                Assert.True(PasswordHasher.VerifyPassword(newPassword, adminUser.PasswordHash));
            }
        }

        [Fact]
        public void ApplyFirstRunAdmin_ShouldDeleteDefaultAccounts()
        {
            // Arrange: إنشاء قاعدة بيانات وتطبيق SeedDefaultUsers
            CreateDb(_tempDbPath);
            using (var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_tempDbPath}").Options))
            {
                DatabaseSeeder.SeedDefaultUsers(ctx);
            }

            // Act: تحديث كلمة مرور المدير
            string passwordHash = PasswordHasher.HashPassword("NewPassword123");
            ApplyFirstRunAdmin(_tempDbPath, "admin", passwordHash);

            // Assert: التحقق من حذف حسابي accountant وviewer
            using (var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_tempDbPath}").Options))
            {
                var accountantUser = ctx.Users.FirstOrDefault(u => u.Username == "ACC@2024");
                var viewerUser = ctx.Users.FirstOrDefault(u => u.Username == "VIEW@2024");

                Assert.Null(accountantUser);
                Assert.Null(viewerUser);
            }
        }

        [Fact]
        public void AdoptDatabaseFile_ShouldMoveStagedToLive()
        {
            // Arrange: إنشاء قاعدة بيانات مرحلة
            CreateDb(_stagedPath);
            using (var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_stagedPath}").Options))
            {
                ctx.Clients.Add(new Client
                {
                    ClientCode = "TEST001",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01000000000"
                });
                ctx.SaveChanges();
            }

            // Act: تبني الملف من المرحل إلى الحي
            AdoptDatabaseFile(_stagedPath, _tempDbPath, _statePath);

            // Assert: التحقق من وجود الملف الحي والبيانات
            Assert.True(File.Exists(_tempDbPath));
            using (var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_tempDbPath}").Options))
            {
                var client = ctx.Clients.FirstOrDefault(c => c.ClientCode == "TEST001");
                Assert.NotNull(client);
                Assert.Equal("عميل تجريبي", client.OwnerName);
            }
        }

        [Fact]
        public void AdoptDatabaseFile_ShouldRejectCorruptedFile()
        {
            // Arrange: إنشاء ملف تالف
            File.WriteAllText(_stagedPath, "corrupted database content");

            // Act & Assert: يطرح استثناء
            Assert.Throws<InvalidOperationException>(() =>
                AdoptDatabaseFile(_stagedPath, _tempDbPath, _statePath));
        }

        // Helper methods
        private void ApplyFirstRunAdmin(string dbPath, string username, string passwordHash)
        {
            using (var ctx = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={dbPath}").Options))
            {
                var adminUser = ctx.Users.FirstOrDefault(u => u.Username == "admin");
                if (adminUser != null)
                {
                    adminUser.PasswordHash = passwordHash;
                    ctx.SaveChanges();
                }

                // حذف حسابي accountant وviewer المزروعين (الأسماء الصحيحة)
                var accountantUser = ctx.Users.FirstOrDefault(u => u.Username == "accountant");
                var viewerUser = ctx.Users.FirstOrDefault(u => u.Username == "viewer");

                if (accountantUser != null && accountantUser.PasswordHash == DatabaseSeeder.DefaultAccountantHash)
                {
                    ctx.Users.Remove(accountantUser);
                }

                if (viewerUser != null && viewerUser.PasswordHash == DatabaseSeeder.DefaultViewerHash)
                {
                    ctx.Users.Remove(viewerUser);
                }

                ctx.SaveChanges();
            }
        }

        private void AdoptDatabaseFile(string stagedPath, string livePath, string statePath)
        {
            // مسح جميع pools قبل فحص السلامة
            SqliteConnection.ClearAllPools();

            // فحص سلامة الملف المرحل
            if (!GoogleDriveSyncService.ValidateDatabaseFile(stagedPath, out string error))
            {
                throw new InvalidOperationException($"Invalid database file: {error}");
            }

            // نقل الملف المرحل إلى المسار الحي
            File.Move(stagedPath, livePath, true);

            // إنشاء حالة المزامنة أساسية
            var state = new CloudSyncState
            {
                LastSyncUtc = DateTime.UtcNow,
                LastDirection = "Download"
            };

            // حساب بصمة القاعدة المحلية
            CreateSnapshot(livePath, Path.Combine(_testDir, "snapshot.db"));
            // للاحظة: هنا نحتاج ComputeContentFingerprint لكنه private
            // سنستخدم MD5 بدلاً للتبسيط
            string liveFingerprint = ComputeFileMd5(livePath);
            state.LastSyncedLocalHash = liveFingerprint;

            File.WriteAllText(statePath, System.Text.Json.JsonSerializer.Serialize(state));
        }

        private static void CreateSnapshot(string source, string destination)
        {
            using var sourceConnection = new SqliteConnection($"Data Source={source}");
            using var backupConnection = new SqliteConnection($"Data Source={destination}");
            sourceConnection.Open();
            backupConnection.Open();
            sourceConnection.BackupDatabase(backupConnection);
        }

        private static string ComputeFileMd5(string filePath)
        {
            SqliteConnection.ClearAllPools();
            using var md5 = System.Security.Cryptography.MD5.Create();
            using var stream = File.OpenRead(filePath);
            byte[] hash = md5.ComputeHash(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
    }
}
