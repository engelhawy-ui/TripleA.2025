using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مجموعة بدء التشغيل/الاستيراد/الإعدادات/التحديث: تعطيل
    /// --import-backup الجزئي، توقف صريح عند تلف الإعدادات، ترحيل
    /// مسار قديم بـWAL/SHM، مثبّت لا يُستبدل بعد التحقق، مدير
    /// افتراضي يُعطَّل بوجود Manager صالح، وإعدادات استعادة شاملة
    /// لا تكتبها ذاكرة بائتة. كلها على ملفات اصطناعية مؤقتة.
    /// </summary>
    [Collection("PermissionService")]
    public class StartupImportSettingsUpdateTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(),
            "triplea-startup-group-" + Guid.NewGuid().ToString("N"));

        public StartupImportSettingsUpdateTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(params string[] parts) =>
            Path.Combine(new[] { _dir }.Concat(parts).ToArray());

        // ---------- 2) --import-backup معطَّل صراحة ----------

        [Fact]
        public void ImportBackup_DisabledExplicitly_CreatesNothing()
        {
            string backup = P("backup.db");
            var ex = Assert.Throws<InvalidOperationException>(
                () => DatabaseImporter.ImportFromBackup(backup));
            Assert.Contains("معطَّل", ex.Message);
            Assert.Contains("النسخ الاحتياطي والاستعادة", ex.Message);
            Assert.False(File.Exists(backup));
            Assert.Empty(Directory.GetFiles(_dir));
        }

        // ---------- 9) تلف الإعدادات: توقف يسمي المسار ----------

        [Fact]
        public void CorruptCanonical_ValidLegacy_ThrowsNamingPath_Untouched()
        {
            string canonical = P("appsettings.json");
            string legacy = P("settings.json");
            File.WriteAllText(canonical, "{ليس json");
            File.WriteAllText(legacy, "{\"AutoBackup\":false}");

            var ex = Assert.Throws<CorruptSettingsException>(
                () => UnifiedSettingsStore.LoadFrom(canonical, legacy));
            Assert.Equal(canonical, ex.SettingsFilePath);
            Assert.Contains(canonical, ex.Message);
            // لا إعادة بناء صامتة من قديم بائت ولا كتابة فوق التالف
            Assert.Equal("{ليس json", File.ReadAllText(canonical));
            Assert.Equal("{\"AutoBackup\":false}", File.ReadAllText(legacy));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("null")]
        [InlineData("[1,2]")]
        public void EmptyOrNullCanonical_IsCorruptNotAbsent(string content)
        {
            string canonical = P("appsettings.json");
            File.WriteAllText(canonical, content);
            var ex = Assert.Throws<CorruptSettingsException>(
                () => UnifiedSettingsStore.LoadFrom(canonical, P("settings.json")));
            Assert.Contains(canonical, ex.Message);
            Assert.Equal(content, File.ReadAllText(canonical));
        }

        [Fact]
        public void CorruptLegacyOnly_ThrowsNamingLegacyPath()
        {
            string legacy = P("settings.json");
            File.WriteAllText(legacy, "{x");
            var ex = Assert.Throws<CorruptSettingsException>(
                () => UnifiedSettingsStore.LoadFrom(P("appsettings.json"), legacy));
            Assert.Equal(legacy, ex.SettingsFilePath);
        }

        [Fact]
        public void CorruptLegacy_ValidCanonical_CanonicalWins()
        {
            string canonical = P("appsettings.json");
            string legacy = P("settings.json");
            File.WriteAllText(canonical, "{\"CompanyName\":\"الحالي\"}");
            File.WriteAllText(legacy, "{x");
            Assert.Equal("الحالي",
                UnifiedSettingsStore.LoadFrom(canonical, legacy).CompanyName);
        }

        [Fact]
        public void SaveOverCorruptCanonical_Refused_Untouched()
        {
            string canonical = P("appsettings.json");
            File.WriteAllText(canonical, "{تالف");
            Assert.Throws<CorruptSettingsException>(() =>
                UnifiedSettingsStore.SaveTo(new AppSettings(), canonical));
            Assert.Equal("{تالف", File.ReadAllText(canonical));
        }

        [Fact]
        public void SettingsLoadErrorMessage_NoRawExceptionDetail()
        {
            // بوابة بدء التشغيل: غير التلف رسالة عربية تسمي
            // الملف المعتمد، بلا نص استثناء خام بلغة النظام
            string message = UnifiedSettingsStore
                .BuildLoadErrorMessage(new UnauthorizedAccessException(
                    "Access to the path 'secret-detail' is denied."));
            Assert.Contains(
                UnifiedSettingsStore.CanonicalPath, message);
            Assert.Contains("تعذر تحميل إعدادات البرنامج", message);
            Assert.DoesNotContain("secret-detail", message);
            Assert.DoesNotContain("Access to the path", message);

            // التلف رسالته المصممة كما هي: تسمي ملفه وطريق
            // إصلاحه
            var corrupt = new CorruptSettingsException(
                P("appsettings.json"), "تفصيل التلف");
            Assert.Equal(corrupt.Message,
                UnifiedSettingsStore.BuildLoadErrorMessage(corrupt));
        }

        // ---------- 9) ترحيل مسار قديم بـWAL/SHM ----------

        [Fact]
        public void MigrateLegacy_MovesWalAndShmToFinalNames_SourceIntact()
        {
            string source = P("old", "database.db");
            string target = P("new", "database.db");
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllText(source, "DB");
            File.WriteAllText(source + "-wal", "WAL-DATA");
            File.WriteAllText(source + "-shm", "SHM-DATA");

            DataMigration.MigrateLegacyDatabaseFile(source, target);

            Assert.Equal("DB", File.ReadAllText(target));
            Assert.Equal("WAL-DATA", File.ReadAllText(target + "-wal"));
            Assert.Equal("SHM-DATA", File.ReadAllText(target + "-shm"));
            // المصدر باقٍ للسلامة، ولا مؤقتات يتيمة باسم .tmp
            Assert.True(File.Exists(source));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp-*"));
        }

        [Fact]
        public void MigrateLegacy_ExistingNonEmptyTarget_Refused()
        {
            string source = P("old.db");
            string target = P("new.db");
            File.WriteAllText(source, "OLD");
            File.WriteAllText(target, "CURRENT");
            var ex = Assert.Throws<InvalidOperationException>(
                () => DataMigration.MigrateLegacyDatabaseFile(source, target));
            Assert.Contains(source, ex.Message);
            Assert.Contains(target, ex.Message);
            Assert.Equal("CURRENT", File.ReadAllText(target));
        }

        [Fact]
        public void MigrateLegacy_MissingSource_ThrowsNamingPaths_NoEmptyTarget()
        {
            string source = P("missing.db");
            string target = P("new", "database.db");
            Assert.Throws<InvalidOperationException>(
                () => DataMigration.MigrateLegacyDatabaseFile(source, target));
            Assert.False(File.Exists(target));
        }

        [Fact]
        public void CopyWithSidecars_ReplacesStaleWal_AndDeletesStaleWhenSourceHasNone()
        {
            string source = P("src.db");
            string target = P("dst.db");
            File.WriteAllText(source, "SRC");
            File.WriteAllText(source + "-wal", "SRC-WAL");
            File.WriteAllText(target, "DST");
            File.WriteAllText(target + "-wal", "STALE-WAL");
            File.WriteAllText(target + "-shm", "STALE-SHM");

            DataMigration.CopyDatabaseWithSidecars(source, target);
            Assert.Equal("SRC", File.ReadAllText(target));
            Assert.Equal("SRC-WAL", File.ReadAllText(target + "-wal"));
            Assert.False(File.Exists(target + "-shm"));

            File.Delete(source + "-wal");
            File.WriteAllText(source, "SRC2");
            DataMigration.CopyDatabaseWithSidecars(source, target);
            Assert.Equal("SRC2", File.ReadAllText(target));
            Assert.False(File.Exists(target + "-wal"));
        }

        [Fact]
        public void CopyConsistent_IncludesWalTransactions_RemovesStaleSidecars()
        {
            string source = P("live.db");
            string target = P("moved", "database.db");
            using (var connection = new SqliteConnection(
                       $"Data Source={source};Pooling=False"))
            {
                connection.Open();
                using var cmd = connection.CreateCommand();
                cmd.CommandText =
                    "PRAGMA journal_mode=WAL;" +
                    "CREATE TABLE T(V TEXT); INSERT INTO T VALUES('في WAL');";
                cmd.ExecuteNonQuery();
                // الاتصال مفتوح كما في جلسة البرنامج أثناء تغيير المسار
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target + "-wal", "STALE");
                DataMigration.CopyDatabaseConsistent(source, target);
            }
            SqliteConnection.ClearAllPools();
            Assert.False(File.Exists(target + "-wal"));
            using var read = new SqliteConnection(
                $"Data Source={target};Mode=ReadOnly;Pooling=False");
            read.Open();
            using var query = read.CreateCommand();
            query.CommandText = "SELECT V FROM T LIMIT 1;";
            Assert.Equal("في WAL", (string)query.ExecuteScalar()!);
        }

        // ---------- تحديث: لا استبدال بعد التحقق ----------

        private (string Root, string Installer, string Hash) StageInstaller(string content)
        {
            string root = P("Updates");
            string staging = UpdateService.CreateUpdateStagingDirectory(root);
            string installer = Path.Combine(staging, "triplea.v02.16.01.exe");
            File.WriteAllText(installer, content);
            return (root, installer, UpdateService.ComputeSha256Hex(installer));
        }

        [Fact]
        public void StagingDirectory_UniqueUnderRoot()
        {
            string root = P("Updates");
            string a = UpdateService.CreateUpdateStagingDirectory(root);
            string b = UpdateService.CreateUpdateStagingDirectory(root);
            Assert.NotEqual(a, b);
            Assert.True(UpdateService.IsPathUnderDirectory(a, root));
            Assert.False(UpdateService.IsPathUnderDirectory(P("elsewhere.exe"), root));
        }

        [Fact]
        public void LaunchVerified_TamperedAfterDownloadVerify_RefusedNotLaunched()
        {
            var (root, installer, hash) = StageInstaller("genuine");
            Assert.True(UpdateService.VerifySha256(installer, hash));
            File.WriteAllText(installer, "tampered"); // استبدال بعد التحقق الأول

            bool launched = false;
            bool ok = UpdateService.TryLaunchVerifiedInstaller(
                installer, hash, root, _ => launched = true, out string error);
            Assert.False(ok);
            Assert.False(launched);
            Assert.Contains("لحظة التشغيل", error);
        }

        [Fact]
        public void LaunchVerified_Genuine_LaunchesWhileFileHeldAgainstWrite()
        {
            var (root, installer, hash) = StageInstaller("genuine");
            bool writeBlockedDuringLaunch = false;
            bool ok = UpdateService.TryLaunchVerifiedInstaller(
                installer, hash, root,
                path =>
                {
                    try
                    {
                        using var _ = new FileStream(path, FileMode.Open,
                            FileAccess.Write, FileShare.ReadWrite);
                    }
                    catch (IOException)
                    {
                        writeBlockedDuringLaunch = true;
                    }
                },
                out string error);
            Assert.True(ok, error);
            Assert.True(writeBlockedDuringLaunch);
        }

        [Fact]
        public void LaunchVerified_OutsideStagingRoot_Refused()
        {
            string installer = P("triplea.v02.16.01.exe");
            File.WriteAllText(installer, "genuine");
            string hash = UpdateService.ComputeSha256Hex(installer);
            bool launched = false;
            Assert.False(UpdateService.TryLaunchVerifiedInstaller(
                installer, hash, P("Updates"), _ => launched = true, out _));
            Assert.False(launched);
        }

        [Fact]
        public void LauncherStartInfo_OwnExeVerifiedModeNotCmd()
        {
            var (root, installer, hash) = StageInstaller("genuine");
            var info = UpdateService.BuildVerifiedInstallerLauncherStartInfo(
                installer, hash, launcherExePath: P("TRIPLE.A.exe"));
            Assert.Equal(P("TRIPLE.A.exe"), info.FileName);
            Assert.Contains(UpdateService.VerifiedInstallerArgument, info.Arguments);
            Assert.Contains(hash, info.Arguments);
            Assert.Contains(installer, info.Arguments);
            Assert.DoesNotContain("cmd", info.FileName);
            _ = root;
        }

        // ---------- مدير افتراضي وآخر مدير ----------

        private static string? ReadHistoricalSeededHash()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Migrations",
                    "20261214190000_AddClientProjectReportFields.Designer.cs");
                if (File.Exists(candidate))
                {
                    var match = Regex.Match(File.ReadAllText(candidate),
                        "\"(v2:[^\"]+)\"");
                    return match.Success ? match.Groups[1].Value : null;
                }
                dir = dir.Parent;
            }
            return null;
        }

        private AppDbContext NewContext(SqliteConnection connection)
        {
            var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(connection).Options);
            context.Database.EnsureCreated();
            return context;
        }

        [Fact]
        public void Audit_UsableManager_DisablesDefaultAdmin()
        {
            string? seededHash = ReadHistoricalSeededHash();
            if (seededHash == null) return; // شجرة المصدر غير متاحة
            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = NewContext(connection);
            context.Users.AddRange(
                new User
                {
                    Username = "office.manager", Role = UserRole.Manager,
                    PasswordHash = PasswordHasher.HashPassword("Manager-Chosen-42"),
                    IsActive = true,
                },
                new User
                {
                    Username = "seeded.admin", Role = UserRole.Admin,
                    PasswordHash = seededHash, IsActive = true,
                });
            context.SaveChanges();

            var result = DefaultAccountGuard.AuditAndSecure(context);

            Assert.False(result.SoleDefaultAdminKeptForRecovery);
            Assert.False(context.Users.Single(u => u.Username == "seeded.admin").IsActive);
            Assert.True(context.Users.Single(u => u.Username == "office.manager").IsActive);
        }

        [Fact]
        public void Audit_DisabledManager_DoesNotCount_DefaultAdminKeptForRecovery()
        {
            string? seededHash = ReadHistoricalSeededHash();
            if (seededHash == null) return;
            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = NewContext(connection);
            context.Users.AddRange(
                new User
                {
                    Username = "disabled.manager", Role = UserRole.Manager,
                    PasswordHash = PasswordHasher.HashPassword("Manager-Chosen-42"),
                    IsActive = false,
                },
                new User
                {
                    Username = "seeded.admin", Role = UserRole.Admin,
                    PasswordHash = seededHash, IsActive = true,
                });
            context.SaveChanges();

            var result = DefaultAccountGuard.AuditAndSecure(context);

            Assert.True(result.SoleDefaultAdminKeptForRecovery);
            Assert.True(context.Users.Single(u => u.Username == "seeded.admin").IsActive);
        }

        [Fact]
        public void LastUsableManager_ExcludesDisabledAndDefault()
        {
            string hash = PasswordHasher.HashPassword("Chosen-42-Pass");
            var activeManager = new User
            {
                Id = 1, Username = "m1", Role = UserRole.Manager,
                PasswordHash = hash, IsActive = true,
            };
            var disabledAdmin = new User
            {
                Id = 2, Username = "a1", Role = UserRole.Admin,
                PasswordHash = hash, IsActive = false,
            };
            var users = new List<User> { activeManager, disabledAdmin };

            Assert.Equal(1, DefaultAccountGuard.CountUsableManagers(users));
            Assert.True(DefaultAccountGuard.IsLastUsableManager(users, activeManager));
            Assert.False(DefaultAccountGuard.IsLastUsableManager(users, disabledAdmin));

            var secondAdmin = new User
            {
                Id = 3, Username = "a2", Role = UserRole.Admin,
                PasswordHash = hash, IsActive = true,
            };
            users.Add(secondAdmin);
            Assert.Equal(2, DefaultAccountGuard.CountUsableManagers(users));
            Assert.False(DefaultAccountGuard.IsLastUsableManager(users, activeManager));
        }

        // ---------- استعادة شاملة وإعدادات الذاكرة ----------

        [Fact]
        public void SettingsRestoredToCanonical_OnlyForCanonicalRoot()
        {
            string canonical = P("appsettings.json");
            var production = new List<BackupFileStore.AttachmentRoot>
            {
                new("AppSettings", canonical),
            };
            var testRoots = new List<BackupFileStore.AttachmentRoot>
            {
                new("AppSettings", P("elsewhere", "appsettings.json")),
            };
            Assert.True(BackupService.SettingsRestoredToCanonical(production, canonical));
            Assert.False(BackupService.SettingsRestoredToCanonical(testRoots, canonical));
        }

        [Fact]
        public void RestoredSettings_ReloadedFromDisk_NotStaleMemory()
        {
            // محاكاة جوهر الإصلاح على مستوى المخزن: ملف مستعاد على
            // القرص يُقرأ من جديد فيحل محل قيم ذاكرة بائتة، ولا
            // يُكتب فوقه إلا بعد اعتماده
            string canonical = P("appsettings.json");
            string legacy = P("settings.json");
            var staleMemory = new AppSettings { CompanyName = "ذاكرة بائتة" };
            File.WriteAllText(canonical, "{\"CompanyName\":\"مستعادة\"}");

            AppSettings reloaded = UnifiedSettingsStore.LoadFrom(canonical, legacy);

            Assert.Equal("مستعادة", reloaded.CompanyName);
            Assert.NotEqual(staleMemory.CompanyName, reloaded.CompanyName);
            Assert.Contains("مستعادة", File.ReadAllText(canonical));
        }
    }
}
