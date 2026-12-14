using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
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

            BackupFileStore.FullBackupInfo info =
                await service.CreateFullBackupAsync(svcArchive);
            Assert.Equal(4, info.AttachmentFileCount);

            var (dstDb, dstRoots) = CreateCurrentTarget();
            var restoreService = new BackupService(null, svcBackup, dstDb, dstRoots);
            bool ok = await restoreService.RestoreBackupAsync(svcArchive);
            Assert.True(ok);
            Assert.Equal("SOURCE", ReadMarker(dstDb));
            Assert.Contains(restoreService.GetBackupEntries(),
                e => e.Kind == BackupFileStore.BackupKind.FullWithAttachments);
        }
    }
}
