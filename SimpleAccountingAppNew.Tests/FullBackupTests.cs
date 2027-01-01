using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// النسخ الشامل بالمرفقات (.zip + manifest ببصمات SHA-256):
    /// إنشاء واستعادة على مجلدات مؤقتة اصطناعية، ورفض الأرشيف
    /// التالف/الناقص/الهارب المسار دون مساس بالحالي.
    /// </summary>
    [Collection("PermissionService")]
    public class FullBackupTests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "triplea-full-backup-" + Guid.NewGuid().ToString("N"));

        public FullBackupTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(params string[] parts) =>
            Path.Combine(new[] { _dir }.Concat(parts).ToArray());

        private static string Hash(string path) =>
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

        private static void MakeDb(string path, string marker, string? siteFilePath = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE T(v TEXT); INSERT INTO T VALUES($v);" +
                "CREATE TABLE SiteAttachments(Id INTEGER PRIMARY KEY, FilePath TEXT, ThumbnailPath TEXT);" +
                "CREATE TABLE Employees(Id INTEGER PRIMARY KEY, PhotoPath TEXT);";
            command.Parameters.AddWithValue("$v", marker);
            command.ExecuteNonQuery();
            if (siteFilePath != null)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText =
                    "INSERT INTO SiteAttachments(FilePath, ThumbnailPath) VALUES($p, $p)";
                insert.Parameters.AddWithValue("$p", siteFilePath);
                insert.ExecuteNonQuery();
            }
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

        /// <summary>جهاز مصدر اصطناعي: قاعدة + 3 جذور موجودة + جذر غائب.</summary>
        private (string Db, BackupFileStore.AttachmentRoot[] Roots, string Archive) CreateSourceArchive()
        {
            string db = P("src", "data", "database.db");
            string site = P("src", "roaming", "Attachments");
            string photos = P("src", "roaming", "EmployeePhotos");
            string clients = P("src", "docs", "ClientFiles");
            Directory.CreateDirectory(Path.Combine(site, "Site_P1"));
            Directory.CreateDirectory(photos);
            Directory.CreateDirectory(Path.Combine(clients, "عميل أ"));
            Directory.CreateDirectory(Path.Combine(clients, "مجلد فارغ"));
            File.WriteAllBytes(Path.Combine(site, "Site_P1", "photo1.jpg"),
                RandomNumberGenerator.GetBytes(5000));
            File.WriteAllText(Path.Combine(site, "Site_P1", "note.txt"), "ملاحظة موقع");
            File.WriteAllBytes(Path.Combine(photos, "emp.png"),
                RandomNumberGenerator.GetBytes(2000));
            File.WriteAllText(Path.Combine(clients, "عميل أ", "contract.pdf"), "%PDF-fake");
            MakeDb(db, "SOURCE", Path.Combine(site, "Site_P1", "photo1.jpg"));

            var roots = new[]
            {
                new BackupFileStore.AttachmentRoot("SiteAttachments", site),
                new BackupFileStore.AttachmentRoot("EmployeePhotos", photos),
                new BackupFileStore.AttachmentRoot("ClientFiles", clients),
                new BackupFileStore.AttachmentRoot("Contracts", P("src", "docs", "Contracts"))
            };
            string backupDir = P("backups");
            Directory.CreateDirectory(backupDir);
            string archive = Path.Combine(backupDir, "FullBackup_test.zip");
            BackupFileStore.FullBackupInfo info =
                BackupFileStore.CreateFullBackup(db, roots, archive, new[] { backupDir });
            Assert.Equal(4, info.AttachmentFileCount);
            return (db, roots, archive);
        }

        private (string Db, BackupFileStore.AttachmentRoot[] Roots) CreateCurrentTarget()
        {
            string db = P("dst", "data", "database.db");
            string site = P("dst", "roaming", "Attachments");
            string contracts = P("dst", "docs", "Contracts");
            Directory.CreateDirectory(site);
            File.WriteAllText(Path.Combine(site, "old.txt"), "OLD");
            Directory.CreateDirectory(contracts);
            File.WriteAllText(Path.Combine(contracts, "stale.txt"), "STALE");
            MakeDb(db, "CURRENT");
            var roots = new[]
            {
                new BackupFileStore.AttachmentRoot("SiteAttachments", site),
                new BackupFileStore.AttachmentRoot("EmployeePhotos", P("dst", "roaming", "EmployeePhotos")),
                new BackupFileStore.AttachmentRoot("ClientFiles", P("dst", "docs", "ClientFiles")),
                new BackupFileStore.AttachmentRoot("Contracts", contracts)
            };
            return (db, roots);
        }

        [Fact]
        public void CreateFullBackup_ArchiveHasManifestDatabaseAndAttachments()
        {
            var (_, _, archive) = CreateSourceArchive();

            Assert.True(BackupFileStore.IsFullBackupArchive(archive, out _));
            using var zip = ZipFile.OpenRead(archive);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("manifest.json", names);
            Assert.Contains("database/database.db", names);
            Assert.Equal(6, names.Count);

            using var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open());
            string json = reader.ReadToEnd();
            Assert.Contains("triplea-full-backup", json);
            Assert.Contains("\"sha256\"", json);
            Assert.Contains("\"createdUtc\"", json);
            Assert.Contains("\"appVersion\"", json);
        }

        [Fact]
        public void RestoreFullBackup_RestoresDbAndAttachments_WithSafetyAndPathRewrite()
        {
            var (_, srcRoots, archive) = CreateSourceArchive();
            var (dstDb, dstRoots) = CreateCurrentTarget();
            string backupDir = P("backups");

            BackupFileStore.FullRestoreInfo info = BackupFileStore.RestoreFullBackup(
                archive, dstDb, dstRoots, backupDir, new[] { backupDir });

            Assert.Equal("SOURCE", ReadMarker(dstDb));
            string dstSite = dstRoots[0].Path;
            Assert.Equal(
                Hash(Path.Combine(srcRoots[0].Path, "Site_P1", "photo1.jpg")),
                Hash(Path.Combine(dstSite, "Site_P1", "photo1.jpg")));
            Assert.True(File.Exists(Path.Combine(dstRoots[2].Path, "عميل أ", "contract.pdf")));
            Assert.True(Directory.Exists(Path.Combine(dstRoots[2].Path, "مجلد فارغ")));
            Assert.False(File.Exists(Path.Combine(dstSite, "old.txt")));
            // جذر غائب في الأرشيف يُصفّى في الهدف (مرآة الأرشيف)
            Assert.False(Directory.Exists(dstRoots[3].Path));

            // نسخة أمان شاملة من الحالي، قابلة للاستعادة بدورها
            Assert.NotNull(info.SafetyArchivePath);
            Assert.True(File.Exists(info.SafetyArchivePath));
            BackupFileStore.RestoreFullBackup(
                info.SafetyArchivePath!, dstDb, dstRoots, backupDir, new[] { backupDir });
            Assert.Equal("CURRENT", ReadMarker(dstDb));
            Assert.True(File.Exists(Path.Combine(dstSite, "old.txt")));
        }

        [Fact]
        public void RestoreFullBackup_RewritesAbsoluteAttachmentPathsInDb()
        {
            var (_, _, archive) = CreateSourceArchive();
            var (dstDb, dstRoots) = CreateCurrentTarget();
            string backupDir = P("backups");

            BackupFileStore.FullRestoreInfo info = BackupFileStore.RestoreFullBackup(
                archive, dstDb, dstRoots, backupDir, new[] { backupDir });

            Assert.Equal(2, info.RewrittenDbPaths); // FilePath + ThumbnailPath
            using var connection = new SqliteConnection(
                $"Data Source={dstDb};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT FilePath FROM SiteAttachments";
            string value = (string)command.ExecuteScalar()!;
            Assert.StartsWith(dstRoots[0].Path, value, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void RestoreFullBackup_CorruptArchive_RejectedAndCurrentIntact()
        {
            var (_, _, archive) = CreateSourceArchive();
            var (dstDb, dstRoots) = CreateCurrentTarget();
            string backupDir = P("backups");
            string corrupt = Path.Combine(backupDir, "corrupt.zip");
            File.Copy(archive, corrupt);
            byte[] bytes = File.ReadAllBytes(corrupt);
            for (int i = 200; i < 260 && i < bytes.Length; i++)
                bytes[i] ^= 0xFF;
            File.WriteAllBytes(corrupt, bytes);

            Assert.Throws<InvalidDataException>(() =>
                BackupFileStore.RestoreFullBackup(corrupt, dstDb, dstRoots, backupDir,
                    new[] { backupDir }));
            Assert.Equal("CURRENT", ReadMarker(dstDb));
            Assert.Equal("OLD", File.ReadAllText(Path.Combine(dstRoots[0].Path, "old.txt")));
        }

        [Fact]
        public void RestoreFullBackup_MissingEntry_RejectedAndCurrentIntact()
        {
            var (_, _, archive) = CreateSourceArchive();
            var (dstDb, dstRoots) = CreateCurrentTarget();
            string backupDir = P("backups");
            string missing = Path.Combine(backupDir, "missing.zip");
            using (var zin = ZipFile.OpenRead(archive))
            using (var zout = ZipFile.Open(missing, ZipArchiveMode.Create))
                foreach (ZipArchiveEntry entry in zin.Entries
                             .Where(e => !e.FullName.EndsWith("note.txt")))
                {
                    ZipArchiveEntry copy = zout.CreateEntry(entry.FullName);
                    using Stream input = entry.Open();
                    using Stream output = copy.Open();
                    input.CopyTo(output);
                }

            InvalidDataException ex = Assert.Throws<InvalidDataException>(() =>
                BackupFileStore.RestoreFullBackup(missing, dstDb, dstRoots, backupDir,
                    new[] { backupDir }));
            Assert.Contains("ناقص", ex.Message);
            Assert.Equal("CURRENT", ReadMarker(dstDb));
        }

        [Fact]
        public void RestoreFullBackup_ZipSlipEntry_RejectedAndCurrentIntact()
        {
            var (_, _, archive) = CreateSourceArchive();
            var (dstDb, dstRoots) = CreateCurrentTarget();
            string backupDir = P("backups");
            string slip = Path.Combine(backupDir, "slip.zip");
            using (var zin = ZipFile.OpenRead(archive))
            using (var zout = ZipFile.Open(slip, ZipArchiveMode.Create))
            {
                foreach (ZipArchiveEntry entry in zin.Entries)
                {
                    ZipArchiveEntry copy = zout.CreateEntry(entry.FullName);
                    using Stream input = entry.Open();
                    using Stream output = copy.Open();
                    input.CopyTo(output);
                }
                ZipArchiveEntry evil = zout.CreateEntry("../evil.txt");
                using var writer = new StreamWriter(evil.Open());
                writer.Write("evil");
            }

            Assert.Throws<InvalidDataException>(() =>
                BackupFileStore.RestoreFullBackup(slip, dstDb, dstRoots, backupDir,
                    new[] { backupDir }));
            Assert.Equal("CURRENT", ReadMarker(dstDb));
            Assert.False(File.Exists(P("evil.txt")));
        }

        [Fact]
        public void RestoreFullBackup_TamperedManifestHash_Rejected()
        {
            var (_, _, archive) = CreateSourceArchive();
            var (dstDb, dstRoots) = CreateCurrentTarget();
            string backupDir = P("backups");
            string tampered = Path.Combine(backupDir, "tampered.zip");
            using (var zin = ZipFile.OpenRead(archive))
            using (var zout = ZipFile.Open(tampered, ZipArchiveMode.Create))
                foreach (ZipArchiveEntry entry in zin.Entries)
                {
                    ZipArchiveEntry copy = zout.CreateEntry(entry.FullName);
                    using Stream input = entry.Open();
                    using Stream output = copy.Open();
                    if (entry.FullName == "manifest.json")
                    {
                        string json = new StreamReader(input).ReadToEnd();
                        int idx = json.IndexOf("\"sha256\": \"", StringComparison.Ordinal) + 11;
                        json = json[..idx] + (json[idx] == 'a' ? 'b' : 'a') + json[(idx + 1)..];
                        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(json);
                        output.Write(bytes, 0, bytes.Length);
                    }
                    else
                    {
                        input.CopyTo(output);
                    }
                }

            Assert.Throws<InvalidDataException>(() =>
                BackupFileStore.RestoreFullBackup(tampered, dstDb, dstRoots, backupDir,
                    new[] { backupDir }));
            Assert.Equal("CURRENT", ReadMarker(dstDb));
        }

        [Fact]
        public void ListBackupEntries_DistinguishesKinds_AndCleanupNeverTouchesZip()
        {
            var (srcDb, _, archive) = CreateSourceArchive();
            string backupDir = P("backups");
            BackupFileStore.CreateSqliteBackup(srcDb, Path.Combine(backupDir, "Backup_db.db"));
            File.WriteAllText(Path.Combine(backupDir, "random.zip"), "not a zip");

            var entries = BackupFileStore.ListBackupEntries(backupDir);
            Assert.Contains(entries, e => e.Name == "FullBackup_test.zip" &&
                e.Kind == BackupFileStore.BackupKind.FullWithAttachments);
            Assert.Contains(entries, e => e.Name == "Backup_db.db" &&
                e.Kind == BackupFileStore.BackupKind.DatabaseOnly);
            Assert.Contains(entries, e => e.Name == "random.zip" &&
                e.Kind == BackupFileStore.BackupKind.UnknownArchive);

            BackupFileStore.CleanupPattern(backupDir, BackupFileStore.AutoPrefix, keep: 0);
            Assert.True(File.Exists(archive));
        }

        [Fact]
        public void RestoreFullBackup_ArchiveInsideRoot_Rejected()
        {
            var (_, _, archive) = CreateSourceArchive();
            var (dstDb, dstRoots) = CreateCurrentTarget();
            string backupDir = P("backups");
            string inside = Path.Combine(dstRoots[0].Path, "inside.zip");
            File.Copy(archive, inside);

            Assert.Throws<InvalidDataException>(() =>
                BackupFileStore.RestoreFullBackup(inside, dstDb, dstRoots, backupDir,
                    new[] { backupDir }));
            Assert.Equal("CURRENT", ReadMarker(dstDb));
        }

        [Fact]
        public void CreateFullBackup_NestedRoots_Rejected()
        {
            var (srcDb, srcRoots, _) = CreateSourceArchive();
            Assert.Throws<ArgumentException>(() =>
                BackupFileStore.CreateFullBackup(srcDb, new[]
                {
                    new BackupFileStore.AttachmentRoot("A", srcRoots[0].Path),
                    new BackupFileStore.AttachmentRoot("B",
                        Path.Combine(srcRoots[0].Path, "Site_P1"))
                }, P("backups", "nested.zip")));
        }

        [Fact]
        public async Task BackupService_FullCreateAndRestoreViaRestoreBackupAsync()
        {
            var (srcDb, srcRoots, _) = CreateSourceArchive();
            string svcBackup = P("svc-backups");
            var service = new BackupService(null, svcBackup, srcDb, srcRoots);
            string svcArchive = Path.Combine(svcBackup, "FullBackup_svc.zip");

            // الحماية المقصودة: تشفير مفعَّل بلا كلمة سر يرفض
            // إنشاء نسخة صريحة بديلة (فشل مغلق) ولا يكتب شيئًا.
            using (BackupEncryptionPolicy.UseEncryptionForTests(true, null))
            {
                await Assert.ThrowsAsync<BackupPasswordMissingException>(
                    () => service.CreateFullBackupAsync(svcArchive));
                Assert.False(File.Exists(svcArchive));
                Assert.False(File.Exists(svcArchive + ".enc"));
            }

            BackupFileStore.FullBackupInfo info;
            bool ok;
            var (dstDb, dstRoots) = CreateCurrentTarget();
            var restoreService = new BackupService(null, svcBackup, dstDb, dstRoots);
            using (BackupEncryptionPolicy.UseEncryptionForTests(false, null))
            {
                info = await service.CreateFullBackupAsync(svcArchive);
                ok = await restoreService.RestoreBackupAsync(svcArchive);
            }
            Assert.Equal(4, info.AttachmentFileCount);
            Assert.True(ok);
            Assert.Equal("SOURCE", ReadMarker(dstDb));
            Assert.Contains(restoreService.GetBackupEntries(),
                e => e.Kind == BackupFileStore.BackupKind.FullWithAttachments);
        }
        // ---------- البند 5: جذور خارجة سابقًا + جدولة + مصغرات + تنظيف مؤقت ----------

        private static void MakeDbWithReferenced(
            string path, string marker, string workflowFile, string coverFile, string missingFile)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE T(v TEXT); INSERT INTO T VALUES($v);" +
                "CREATE TABLE WorkflowAttachments(Id INTEGER PRIMARY KEY, FilePath TEXT);" +
                "CREATE TABLE SiteProjects(Id INTEGER PRIMARY KEY, CoverImagePath TEXT);";
            command.Parameters.AddWithValue("$v", marker);
            command.ExecuteNonQuery();
            using var insert = connection.CreateCommand();
            insert.CommandText =
                "INSERT INTO WorkflowAttachments(FilePath) VALUES($w),($m);" +
                "INSERT INTO SiteProjects(CoverImagePath) VALUES($c);";
            insert.Parameters.AddWithValue("$w", workflowFile);
            insert.Parameters.AddWithValue("$m", missingFile);
            insert.Parameters.AddWithValue("$c", coverFile);
            insert.ExecuteNonQuery();
        }

        private static string ReadSingle(string db, string sql)
        {
            using var connection = new SqliteConnection(
                $"Data Source={db};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return (string)command.ExecuteScalar()!;
        }

        [Fact]
        public void FullBackup_IncludesWorkflowCoverAndPriceBook_RestoreRewritesPaths()
        {
            // ملفات خارجية خام خارج أي جذر يملكه البرنامج
            string external = P("external", "docs");
            Directory.CreateDirectory(external);
            string workflowFile = Path.Combine(external, "license.pdf");
            string coverFile = Path.Combine(external, "cover.jpg");
            File.WriteAllText(workflowFile, "%PDF-workflow");
            File.WriteAllBytes(coverFile, RandomNumberGenerator.GetBytes(3000));

            string srcDb = P("src5", "data", "database.db");
            MakeDbWithReferenced(srcDb, "SRC5", workflowFile, coverFile,
                Path.Combine(external, "gone.pdf"));
            string srcPriceBook = P("src5", "userdata", "price-book.json");
            Directory.CreateDirectory(Path.GetDirectoryName(srcPriceBook)!);
            File.WriteAllText(srcPriceBook, "{\"items\":[1]}");

            var srcRoots = new[]
            {
                new BackupFileStore.AttachmentRoot("WorkflowAttachments", P("src5", "userdata", "WorkflowAttachments")),
                new BackupFileStore.AttachmentRoot("ProjectCovers", P("src5", "userdata", "ProjectCovers")),
                new BackupFileStore.AttachmentRoot("PriceBook", srcPriceBook) { IsFile = true }
            };
            string backupDir = P("backups5");
            Directory.CreateDirectory(backupDir);
            string archive = Path.Combine(backupDir, "FullBackup_5.zip");
            BackupFileStore.FullBackupInfo info = BackupFileStore.CreateFullBackup(
                srcDb, srcRoots, archive, new[] { backupDir });

            Assert.Equal(3, info.AttachmentFileCount); // سير عمل + غلاف + دفتر أسعار
            Assert.Contains(info.Skipped, s => s.Contains("مفقود"));
            using (var zip = ZipFile.OpenRead(archive))
            {
                var names = zip.Entries.Select(e => e.FullName).ToList();
                Assert.Contains(names, n => n.StartsWith("attachments/WorkflowAttachments/") && n.EndsWith("license.pdf"));
                Assert.Contains(names, n => n.StartsWith("attachments/ProjectCovers/") && n.EndsWith("cover.jpg"));
                Assert.Contains("attachments/PriceBook/price-book.json", names);
            }

            // جهاز هدف بجذور مختلفة ودفتر أسعار قديم
            string dstDb = P("dst5", "data", "database.db");
            MakeDbWithReferenced(dstDb, "DST5", "x", "y", "z");
            string dstPriceBook = P("dst5", "userdata", "price-book.json");
            Directory.CreateDirectory(Path.GetDirectoryName(dstPriceBook)!);
            File.WriteAllText(dstPriceBook, "{\"items\":[old]}");
            var dstRoots = new[]
            {
                new BackupFileStore.AttachmentRoot("WorkflowAttachments", P("dst5", "userdata", "WorkflowAttachments")),
                new BackupFileStore.AttachmentRoot("ProjectCovers", P("dst5", "userdata", "ProjectCovers")),
                new BackupFileStore.AttachmentRoot("PriceBook", dstPriceBook) { IsFile = true }
            };

            BackupFileStore.FullRestoreInfo restore = BackupFileStore.RestoreFullBackup(
                archive, dstDb, dstRoots, backupDir, new[] { backupDir });

            Assert.Equal("SRC5", ReadMarker(dstDb));
            Assert.Equal("{\"items\":[1]}", File.ReadAllText(dstPriceBook));
            string restoredWorkflow = ReadSingle(dstDb,
                "SELECT FilePath FROM WorkflowAttachments WHERE FilePath LIKE '%license.pdf'");
            Assert.StartsWith(dstRoots[0].Path, restoredWorkflow, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("%PDF-workflow", File.ReadAllText(restoredWorkflow));
            string restoredCover = ReadSingle(dstDb, "SELECT CoverImagePath FROM SiteProjects");
            Assert.StartsWith(dstRoots[1].Path, restoredCover, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(restoredCover));
            Assert.True(restore.RewrittenDbPaths >= 2);
            // نسخة الأمان الشاملة من الهدف تحمل دفتر أسعاره القديم
            Assert.NotNull(restore.SafetyArchivePath);
            using var safety = ZipFile.OpenRead(restore.SafetyArchivePath!);
            Assert.Contains(safety.Entries,
                e => e.FullName == "attachments/PriceBook/price-book.json");
        }

        [Fact]
        public void ScheduleEvaluate_DisabledNoDestinationDueNotDue()
        {
            DateTime now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

            var disabled = BackupSchedulerService.Evaluate(false, null, 7, null, now);
            Assert.Equal(FullBackupScheduleState.Disabled, disabled.State);
            Assert.Null(disabled.WarningMessage);

            var noDestNever = BackupSchedulerService.Evaluate(true, "", 7, null, now);
            Assert.Equal(FullBackupScheduleState.NoDestination, noDestNever.State);
            Assert.True(noDestNever.IsStale);
            Assert.NotNull(noDestNever.WarningMessage);

            var noDestRecent = BackupSchedulerService.Evaluate(
                true, null, 7, now.AddDays(-2), now);
            Assert.Equal(FullBackupScheduleState.NoDestination, noDestRecent.State);
            Assert.False(noDestRecent.IsStale);
            Assert.Null(noDestRecent.WarningMessage);

            var due = BackupSchedulerService.Evaluate(
                true, P("dest"), 7, now.AddDays(-8), now);
            Assert.Equal(FullBackupScheduleState.Due, due.State);
            Assert.Equal(8, due.DaysSinceLastFullBackup);

            var notDue = BackupSchedulerService.Evaluate(
                true, P("dest"), 7, now.AddDays(-3), now);
            Assert.Equal(FullBackupScheduleState.NotDue, notDue.State);
            Assert.Equal(now.AddDays(4), notDue.NextDueUtc);
        }

        [Fact]
        public async Task EnsureScheduledFullBackup_CreatesRotatesAndThenNotDue()
        {
            var (srcDb, srcRoots, _) = CreateSourceArchive();
            string destination = P("scheduled-dest");
            Directory.CreateDirectory(destination);
            // مجدولة قديمة ×3 + يدوية لا تُمس أبدًا
            for (int i = 0; i < 3; i++)
            {
                string old = Path.Combine(destination,
                    BackupFileStore.FullAutoPrefix + $"2026010{i + 1}_000000.zip");
                File.WriteAllText(old, "old");
                File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30 + i));
            }
            string manual = Path.Combine(destination, "FullBackup_manual.zip");
            File.WriteAllText(manual, "manual");

            var service = new BackupService(null, P("svc5-backups"), srcDb, srcRoots);
            var settings = new AppSettings
            {
                FullBackupScheduleEnabled = true,
                FullBackupDestinationPath = destination,
                FullBackupIntervalDays = 7,
                FullBackupKeepCount = 2,
                LastFullBackupUtc = null
            };
            DateTime now = DateTime.UtcNow;
            // عزل التشفير عن إعدادات الجهاز: تثبيت جديد مفعَّل
            // بلا كلمة سر فيفشل مغلقًا قصدًا؛ الموضوع هنا
            // الإنشاء والتدوير والاستحقاق.
            using var plainBackup =
                BackupEncryptionPolicy.UseEncryptionForTests(false, null);
            var result = await service.EnsureScheduledFullBackupAsync(settings, null, now);

            Assert.Equal(BackupService.ScheduledFullBackupOutcome.Created, result.Outcome);
            Assert.NotNull(result.ArchivePath);
            Assert.True(File.Exists(result.ArchivePath));
            Assert.True(BackupFileStore.IsFullBackupArchive(result.ArchivePath!, out _));
            Assert.NotNull(settings.LastFullBackupUtc);
            Assert.True(File.Exists(manual));
            Assert.Equal(2, Directory.GetFiles(
                destination, BackupFileStore.FullAutoPrefix + "*.zip").Length);

            var again = await service.EnsureScheduledFullBackupAsync(
                settings, null, now.AddDays(1));
            Assert.Equal(BackupService.ScheduledFullBackupOutcome.NotDue, again.Outcome);

            var noDest = await service.EnsureScheduledFullBackupAsync(
                new AppSettings { FullBackupDestinationPath = "" }, null, now);
            Assert.Equal(BackupService.ScheduledFullBackupOutcome.NoDestination, noDest.Outcome);
            Assert.NotNull(noDest.Message);
        }

        [Fact]
        public void ValidateFullBackupDestination_InsideAttachmentRoot_Rejected()
        {
            var (srcDb, srcRoots, _) = CreateSourceArchive();
            var service = new BackupService(null, P("svc5b-backups"), srcDb, srcRoots);
            Assert.Throws<ArgumentException>(() =>
                service.ValidateFullBackupDestination(
                    Path.Combine(srcRoots[0].Path, "backups")));
            service.ValidateFullBackupDestination(P("outside-dest")); // لا يرمي
        }

        [Fact]
        public void CleanupTempCopies_DeletesOnlyEmployeeAttachmentTemp()
        {
            string tempRoot = P("temproot");
            string empTemp = Path.Combine(tempRoot,
                EmployeeAttachmentService.TempFolderName, "sub");
            Directory.CreateDirectory(empTemp);
            File.WriteAllText(Path.Combine(empTemp, "1_id.pdf"), "x");
            File.WriteAllText(Path.Combine(tempRoot,
                EmployeeAttachmentService.TempFolderName, "2_contract.pdf"), "y");
            string other = Path.Combine(tempRoot, "OtherApp");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "keep.txt"), "keep");

            int deleted = EmployeeAttachmentService.CleanupTempCopies(tempRoot);

            Assert.Equal(2, deleted);
            Assert.True(File.Exists(Path.Combine(other, "keep.txt")));
            Assert.Equal(0, EmployeeAttachmentService.CleanupTempCopies(P("no-such")));
        }

        private static byte[] MakePng(int width, int height)
        {
            var random = new Random(7);
            int stride = width * 4;
            var pixels = new byte[stride * height];
            random.NextBytes(pixels);
            for (int i = 3; i < pixels.Length; i += 4)
                pixels[i] = 255;
            var bitmap = BitmapSource.Create(
                width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }

        [Fact]
        public void CreateThumbnailBytes_RealDownscaleNotFullCopy()
        {
            byte[] original = MakePng(1600, 1200);
            byte[]? thumb = EmployeeAttachmentService.CreateThumbnailBytes(original);

            Assert.NotNull(thumb);
            Assert.True(thumb!.Length < original.Length);
            var decoded = new BitmapImage();
            using (var stream = new MemoryStream(thumb))
            {
                decoded.BeginInit();
                decoded.CacheOption = BitmapCacheOption.OnLoad;
                decoded.StreamSource = stream;
                decoded.EndInit();
            }
            Assert.True(Math.Max(decoded.PixelWidth, decoded.PixelHeight) <=
                        EmployeeAttachmentService.ThumbnailMaxDimension);
            Assert.Null(EmployeeAttachmentService.CreateThumbnailBytes(
                new byte[] { 1, 2, 3 }));
        }

    }
}
