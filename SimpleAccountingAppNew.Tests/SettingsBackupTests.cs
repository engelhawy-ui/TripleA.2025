using System;
using System.IO;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاح الإعدادات المزدوجة والنسخ الاحتياطي (2026-12-13):
    /// مصدر إعدادات واحد مع ترحيل، ونسخ .db صادقة قابلة للاستعادة.
    /// كل الاختبارات على ملفات اصطناعية في مجلدات مؤقتة.
    /// </summary>
    public class SettingsBackupTests : IDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "triplea-settings-backup-" + Guid.NewGuid().ToString("N"));

        public SettingsBackupTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string Canonical => Path.Combine(_dir, "appsettings.json");
        private string Legacy => Path.Combine(_dir, "settings.json");

        [Fact]
        public void LegacyOnly_MigratesToCanonical_AndLegacyUntouched()
        {
            File.WriteAllText(Legacy,
                "{\"DatabasePath\":\"C:\\\\custom\\\\live.db\",\"AutoBackup\":false,\"CompanyName\":\"مكتب قديم\"}");
            string legacyBefore = File.ReadAllText(Legacy);

            AppSettings loaded = UnifiedSettingsStore.LoadFrom(Canonical, Legacy);

            Assert.Equal(@"C:\custom\live.db", loaded.DatabasePath);
            Assert.False(loaded.AutoBackup);
            Assert.True(File.Exists(Canonical));
            Assert.Equal(legacyBefore, File.ReadAllText(Legacy));
        }

        [Fact]
        public void CanonicalPresentProperty_Wins_LegacyFillsMissingOnly()
        {
            // AutoBackup حاضر في المعتمد (true) فيفوز على قديم false،
            // وBackupPath غائب من المعتمد فيُرحَّل من القديم
            File.WriteAllText(Canonical, "{\"AutoBackup\":true,\"CompanyName\":\"الحالي\"}");
            File.WriteAllText(Legacy,
                "{\"AutoBackup\":false,\"CompanyName\":\"القديم\",\"BackupPath\":\"D:\\\\Backups\"}");

            AppSettings loaded = UnifiedSettingsStore.LoadFrom(Canonical, Legacy);

            Assert.True(loaded.AutoBackup);
            Assert.Equal("الحالي", loaded.CompanyName);
            Assert.Equal(@"D:\Backups", loaded.BackupPath);
        }

        [Fact]
        public void CorruptCanonical_ValidLegacy_StopsExplicitlyNamingPath()
        {
            // تغيّر مقصود: إعادة البناء الصامتة من قديم بائت قد تفتح
            // قاعدة افتراضية فارغة وتكتب فوق التالف القابل للإصلاح؛
            // الآن توقف صريح يسمي المسار ولا يُستبدل أي ملف
            File.WriteAllText(Canonical, "{ليس json");
            File.WriteAllText(Legacy, "{\"AutoBackup\":false}");

            var ex = Assert.Throws<CorruptSettingsException>(
                () => UnifiedSettingsStore.LoadFrom(Canonical, Legacy));
            Assert.Contains(Canonical, ex.Message);
            Assert.Equal("{ليس json", File.ReadAllText(Canonical));
        }

        [Fact]
        public void BothCorrupt_Throws_WithoutOverwriting()
        {
            File.WriteAllText(Canonical, "{x");
            File.WriteAllText(Legacy, "{y");

            // النوع المعتمد لتلف الإعدادات هو CorruptSettingsException
            // (يسمي مسار الملف التالف) كما في باقي حالات التلف؛ توقّع
            // InvalidDataException القديم لم يعد يطابق المنتج.
            var ex = Assert.Throws<CorruptSettingsException>(
                () => UnifiedSettingsStore.LoadFrom(Canonical, Legacy));
            Assert.Equal(Canonical, ex.SettingsFilePath);
            Assert.Contains(Canonical, ex.Message);
            // لا كتابة فوق أيٍّ من الملفين التالفين
            Assert.Equal("{x", File.ReadAllText(Canonical));
            Assert.Equal("{y", File.ReadAllText(Legacy));
        }

        private string CreateDb(string name, string marker)
        {
            string path = Path.Combine(_dir, name);
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText =
                "CREATE TABLE T (V TEXT); INSERT INTO T VALUES ($v);" +
                "CREATE TABLE Pad (B BLOB); INSERT INTO Pad VALUES (zeroblob(4096));";
            cmd.Parameters.AddWithValue("$v", marker);
            cmd.ExecuteNonQuery();
            return path;
        }

        private static string ReadMarker(string path)
        {
            using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT V FROM T LIMIT 1;";
            return (string)cmd.ExecuteScalar()!;
        }

        [Fact]
        public void Backup_RoundTrip_RestoresContent_AndSafetyCreated()
        {
            string live = CreateDb("live.db", "الأصلية");
            string backupDir = Path.Combine(_dir, "Backup");
            string backup = Path.Combine(backupDir, "Backup_20261213_120000.db");

            BackupFileStore.CreateSqliteBackup(live, backup);
            Assert.Equal("الأصلية", ReadMarker(backup));

            // تغيير الحية ثم الاستعادة فوقها
            using (var connection = new SqliteConnection($"Data Source={live};Pooling=False"))
            {
                connection.Open();
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "UPDATE T SET V='معدّلة';";
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();

            string? safety = BackupFileStore.RestoreSqliteBackup(backup, live, backupDir);

            Assert.Equal("الأصلية", ReadMarker(live));
            Assert.NotNull(safety);
            Assert.True(File.Exists(safety));
            Assert.Equal("معدّلة", ReadMarker(safety!));
        }

        [Fact]
        public void CorruptBackup_Rejected_LiveUntouched()
        {
            string live = CreateDb("live2.db", "سليمة");
            string corrupt = Path.Combine(_dir, "corrupt.db");
            File.WriteAllText(corrupt, new string('x', 500));

            Assert.Throws<InvalidDataException>(() =>
                BackupFileStore.RestoreSqliteBackup(corrupt, live, Path.Combine(_dir, "B")));
            Assert.Equal("سليمة", ReadMarker(live));
        }

        [Fact]
        public void NonDbDestination_Rejected()
        {
            string live = CreateDb("live3.db", "x");
            Assert.Throws<ArgumentException>(() =>
                BackupFileStore.CreateSqliteBackup(live, Path.Combine(_dir, "b.abk")));
        }

        [Fact]
        public void List_ShowsManualDailyAuto_CleanupNeverTouchesManual()
        {
            string backupDir = Path.Combine(_dir, "ListBackup");
            Directory.CreateDirectory(backupDir);
            foreach (string name in new[]
                     {
                         "Backup_20260101_010101.db",      // يدوية
                         "DailyBackup_20260101.db",          // يومية
                         "AutoBackup_20260101_010101.db",    // تلقائية قديمة
                         "AutoBackup_20260102_010101.db",    // تلقائية أحدث
                         "notes.txt"
                     })
            {
                File.WriteAllText(Path.Combine(backupDir, name), "x");
            }
            File.SetLastWriteTime(Path.Combine(backupDir, "AutoBackup_20260101_010101.db"),
                DateTime.Now.AddDays(-2));

            var listed = BackupFileStore.ListBackupFiles(backupDir);
            Assert.Equal(4, listed.Count);
            Assert.Contains("Backup_20260101_010101.db", listed);
            Assert.Contains("DailyBackup_20260101.db", listed);

            int deleted = BackupFileStore.CleanupPattern(
                backupDir, BackupFileStore.AutoPrefix, keep: 1);

            Assert.Equal(1, deleted);
            Assert.True(File.Exists(Path.Combine(backupDir, "Backup_20260101_010101.db")));
            Assert.True(File.Exists(Path.Combine(backupDir, "DailyBackup_20260101.db")));
            Assert.True(File.Exists(Path.Combine(backupDir, "AutoBackup_20260102_010101.db")));
        }
    }
}
