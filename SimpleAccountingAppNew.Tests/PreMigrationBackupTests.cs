using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// نسخة ما قبل الترحيل شرط فشل مغلق (2026-12-26): كانت
    /// نسخة بدء التشغيل عند فشلها تعرض «تابع دون نسخة» فيُرحَّل
    /// فوق بيانات حية بلا رجوع، ونسخة تهيئة الشركة بلا فحص
    /// سلامة وبلا تشفير سياسة وباسم يتصادم في نفس الثانية.
    /// الآن خدمة واحدة مفحوصة، وفشلها يوقف الترحيل.
    /// </summary>
    public class PreMigrationBackupTests : IDisposable
    {

        // صنف مفكك إلى partials (موجة الشاشات الكبيرة 2026-12-26):
        // مصدره مجموع أجزائه بترتيبها الأصلي، النواة أولًا،
        // لا ملف واحد بعينه — كما ReadGeminiPartials قبلها
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? pattern = name switch
            {
                "AccountsContent.xaml.cs" => "AccountsContent*.cs",
                "AIChatPage.xaml.cs" => "AIChatPage*.cs",
                "PurchaseInvoicesContent.xaml.cs" =>
                    "PurchaseInvoicesContent*.cs",
                "BackupRestoreWindow.xaml.cs" =>
                    "BackupRestoreWindow*.cs",
                "App.xaml.cs" => "App.*.cs",
                "AppDbContext.cs" => "AppDbContext*.cs",
                "ExcelFilesPage.xaml.cs" => "ExcelFilesPage*.cs",
                "OfficeAccountsContent.xaml.cs" =>
                    "OfficeAccountsContent*.cs",
                "ProfessionalContractsPage.xaml.cs" =>
                    "ProfessionalContractsPage*.cs",
                _ => null
            };
            if (pattern == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            return string.Concat(Directory
                .GetFiles(Path.GetDirectoryName(path)!, pattern)
                .OrderBy(f => f == path ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private readonly string _dir;

        public PreMigrationBackupTests()
        {
            _dir = Path.Combine(Path.GetTempPath(),
                "TripleA_PreMigrationBackupTests_"
                + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private string CreateSourceDatabase()
        {
            string path = Path.Combine(_dir, "database.db");
            using var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadWriteNoPooling(path));
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE Clients (Id INTEGER PRIMARY KEY, Name TEXT);"
                + "INSERT INTO Clients (Name) VALUES ('عميل اختبار');";
            command.ExecuteNonQuery();
            return path;
        }

        [Fact]
        public void CreateVerified_BackupIsReadableAndSourceUntouched()
        {
            string source = CreateSourceDatabase();
            string backupDir = Path.Combine(_dir, "Backup");
            using (BackupEncryptionPolicy.UseEncryptionForTests(
                       false, null))
            {
                string backup = PreMigrationBackup.CreateVerified(
                    source, backupDir, "backup_v3.1.5_to_pending_");

                Assert.True(File.Exists(backup));
                Assert.StartsWith("backup_v3.1.5_to_pending_",
                    Path.GetFileName(backup));
                Assert.EndsWith(".db", backup);
                using var connection = new SqliteConnection(
                    SqliteConnectionStrings.ReadOnlyNoPooling(backup));
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT Name FROM Clients WHERE Id = 1;";
                Assert.Equal("عميل اختبار",
                    command.ExecuteScalar() as string);
            }
            Assert.True(File.Exists(source));
        }

        [Fact]
        public void CreateVerified_TwoCallsInSameSecond_DoNotOverwrite()
        {
            string source = CreateSourceDatabase();
            string backupDir = Path.Combine(_dir, "Backup");
            using (BackupEncryptionPolicy.UseEncryptionForTests(
                       false, null))
            {
                string first = PreMigrationBackup.CreateVerified(
                    source, backupDir, "pre-company-migration_");
                string second = PreMigrationBackup.CreateVerified(
                    source, backupDir, "pre-company-migration_");
                Assert.NotEqual(first, second);
                Assert.True(File.Exists(first));
                Assert.True(File.Exists(second));
            }
        }

        [Fact]
        public void CreateVerified_MissingSource_ThrowsAndCreatesNothing()
        {
            string backupDir = Path.Combine(_dir, "Backup");
            Assert.Throws<InvalidOperationException>(() =>
                PreMigrationBackup.CreateVerified(
                    Path.Combine(_dir, "missing.db"),
                    backupDir, "backup_v3.1.5_to_pending_"));
            Assert.False(Directory.Exists(backupDir)
                && Directory.GetFiles(backupDir).Any());
        }

        [Fact]
        public void CreateVerified_CorruptSource_ThrowsAndDeletesPartial()
        {
            string source = Path.Combine(_dir, "database.db");
            File.WriteAllBytes(source,
                Enumerable.Repeat((byte)0xAB, 4096).ToArray());
            string backupDir = Path.Combine(_dir, "Backup");
            using (BackupEncryptionPolicy.UseEncryptionForTests(
                       false, null))
            {
                Assert.ThrowsAny<Exception>(() =>
                    PreMigrationBackup.CreateVerified(
                        source, backupDir,
                        "backup_v3.1.5_to_pending_"));
            }
            // لا جزئي يُترك ليُستعاد يدويًا بالخطأ
            Assert.False(Directory.Exists(backupDir)
                && Directory.GetFiles(backupDir).Any());
        }

        [Fact]
        public void CreateVerified_EncryptionEnabledWithoutPassword_Throws()
        {
            // سياسة التشفير: مفعَّل بلا كلمة سر = فشل صريح،
            // لا رجوع صامت لنسخة صريحة قبل الترحيل.
            string source = CreateSourceDatabase();
            string backupDir = Path.Combine(_dir, "Backup");
            using (BackupEncryptionPolicy.UseEncryptionForTests(
                       true, null))
            {
                Assert.ThrowsAny<Exception>(() =>
                    PreMigrationBackup.CreateVerified(
                        source, backupDir,
                        "backup_v3.1.5_to_pending_"));
            }
            Assert.False(Directory.Exists(backupDir)
                && Directory.GetFiles(backupDir).Any());
        }

        private static string ReadRepoFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(
                       Path.Combine(dir.FullName, "release.ps1")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return ReadPartialAware(dir!.FullName, relativePath);
        }

        [Fact]
        public void StartupMigrationBackup_FailsClosed_NoProceedWithoutBackup()
        {
            string app = ReadRepoFile("App.xaml.cs");
            Assert.Contains(
                "PreMigrationBackup.CreateVerified(", app);
            Assert.DoesNotContain("تابع دون نسخة", app);
            Assert.DoesNotContain(
                "هل تريد متابعة التحديث دون نسخة احتياطية؟", app);
        }

        [Fact]
        public void CompanyMigrationBackup_UsesSameVerifiedService()
        {
            string initializer = ReadRepoFile(
                Path.Combine("Services",
                    "CompanyDatabaseInitializer.cs"));
            Assert.Contains(
                "PreMigrationBackup.CreateVerified(", initializer);
        }

        [Fact]
        public void UpdateSigning_NotArmedIsLoggedNotSilent()
        {
            string updateService = ReadRepoFile(
                Path.Combine("Services", "UpdateService.cs"));
            Assert.Contains("Update signing NOT armed", updateService);
            // التفعيل ينتظر مراسم مفاتيح الإنتاج بيد الباشمهندس:
            // لا مفاتيح مخترعة في الكود.
            Assert.Empty(UpdateSignature.ProductionRootKeys);
        }
    }
}
