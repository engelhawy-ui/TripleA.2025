using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات النسخ الاحتياطي المؤكدة: فترة النسخ التلقائي كانت
    /// ميتة (يومية كل بدء وإغلاق كل إغلاق مهما كان الاختيار)،
    /// واستعادة سحابة أول تشغيل تنقل فوق قاعدة حية بلا نسخة أمان
    /// ولا حذف WAL/SHM، ونسخة الإغلاق خارج حد آخر 10 تلقائية،
    /// وحوار موقع الاستعادة بلا ربط صريح بين الزر ومعناه.
    /// الفهارس كما في الواجهة: 0 يومي، 1 أسبوعي، 2 شهري، 3 عند الخروج.
    /// </summary>
    public class BackupIntervalAndRestoreFixesTests : IDisposable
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
        private static readonly DateTime Now = new DateTime(2026, 12, 20, 10, 0, 0);

        public BackupIntervalAndRestoreFixesTests()
        {
            _dir = Path.Combine(Path.GetTempPath(),
                "TripleA_BackupIntervalTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string P(params string[] parts) =>
            Path.Combine(new[] { _dir }.Concat(parts).ToArray());

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private static string Read(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

        private void CreateSqlite(string path, string marker = "x")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var connection = new SqliteConnection(
                $"Data Source={path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE t(v TEXT); INSERT INTO t(v) VALUES($v);";
            command.Parameters.AddWithValue("$v", marker);
            command.ExecuteNonQuery();
        }

        private string CreateDailyBackup(DateTime date, string marker = "x")
        {
            string path = P(BackupFileStore.DailyPrefix
                + date.ToString("yyyyMMdd") + ".db");
            CreateSqlite(path, marker);
            return path;
        }

        // ---------- بوابة الفترة: نسخة الإغلاق ----------

        [Theory]
        [InlineData(0, false)] // يومي
        [InlineData(1, false)] // أسبوعي
        [InlineData(2, false)] // شهري
        [InlineData(3, true)]  // عند الخروج وحده
        public void ExitBackup_OnlyForOnExitInterval(int index, bool expected) =>
            Assert.Equal(expected, BackupFileStore.ShouldRunExitBackup(index));

        // ---------- بوابة الفترة: النسخة المجدولة ----------

        [Fact]
        public void DailyBackup_OnExitInterval_NeverRunsScheduled()
        {
            // بلا أي نسخة سابقة أيضًا: «عند الخروج» لا مجدولة له
            Assert.False(BackupFileStore.ShouldRunDailyBackup(3, _dir, Now));
            Assert.False(BackupFileStore.ShouldRunDailyBackup(
                3, P("missing"), Now));
        }

        [Fact]
        public void DailyBackup_DailyInterval_AlwaysRuns()
        {
            CreateDailyBackup(Now);
            // منع التكرار في اليوم نفسه داخل EnsureDailyBackupAsync،
            // لا في البوابة
            Assert.True(BackupFileStore.ShouldRunDailyBackup(0, _dir, Now));
        }

        [Theory]
        [InlineData(1, 6, false)]  // أسبوعي: أصغر من 7 أيام تُتخطى
        [InlineData(1, 7, true)]   // بلغت 7 أيام تُنشأ
        [InlineData(2, 29, false)] // شهري: أصغر من 30 يومًا تُتخطى
        [InlineData(2, 30, true)]  // بلغت 30 يومًا تُنشأ
        public void DailyBackup_WeeklyMonthly_RespectPeriod(
            int index, int newestAgeDays, bool expected)
        {
            CreateDailyBackup(Now.AddDays(-newestAgeDays));
            Assert.Equal(expected,
                BackupFileStore.ShouldRunDailyBackup(index, _dir, Now));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void DailyBackup_WeeklyMonthly_NoPreviousBackup_Runs(int index)
        {
            Assert.True(BackupFileStore.ShouldRunDailyBackup(index, _dir, Now));
            Assert.True(BackupFileStore.ShouldRunDailyBackup(
                index, P("missing"), Now));
        }

        [Fact]
        public void DailyBackup_CorruptNewest_DoesNotBlockPeriod()
        {
            // أحدث ملف تالف ليس نسخة: لا يحجب أسبوعًا بلا نسخة صالحة
            File.WriteAllText(
                P(BackupFileStore.DailyPrefix
                    + Now.AddDays(-1).ToString("yyyyMMdd") + ".db"),
                "corrupt, not sqlite");
            Assert.True(BackupFileStore.ShouldRunDailyBackup(1, _dir, Now));

            // وإن وُجدت صالحة أقدم داخل الفترة فهي الحكم لا التالفة
            CreateDailyBackup(Now.AddDays(-3));
            Assert.False(BackupFileStore.ShouldRunDailyBackup(1, _dir, Now));
        }

        [Fact]
        public void DailyBackup_EncryptedDaily_CountsForPeriod()
        {
            string plain = CreateDailyBackup(Now.AddDays(-2));
            BackupFileEncryption.EncryptFile(
                plain, plain + BackupFileEncryption.EncryptedExtension,
                "test-password-123", 100_000);
            File.Delete(plain);
            Assert.False(BackupFileStore.ShouldRunDailyBackup(1, _dir, Now));
        }

        [Fact]
        public void DailyBackup_OtherFiles_DoNotCountForPeriod()
        {
            // تلقائية/يدوية/أسماء غير مطابقة ليست نسخة مجدولة
            CreateSqlite(P(BackupFileStore.AutoPrefix + "20261219_100000.db"));
            CreateSqlite(P(BackupFileStore.DailyPrefix + "notadate.db"));
            CreateSqlite(P("Backup_20261219_100000.db"));
            Assert.True(BackupFileStore.ShouldRunDailyBackup(1, _dir, Now));
        }

        [Fact]
        public void IntervalIndices_MatchBackupWindowUiOrder()
        {
            // ترتيب القائمة هو عقد الفهارس: أي إعادة ترتيب في
            // الواجهة دون البوابة تقلب معنى اختيار المستخدم
            string xaml = Read("Views", "BackupRestoreWindowContent.xaml");
            int daily = xaml.IndexOf("كل يوم", StringComparison.Ordinal);
            int weekly = xaml.IndexOf("كل أسبوع", StringComparison.Ordinal);
            int monthly = xaml.IndexOf("كل شهر", StringComparison.Ordinal);
            int onExit = xaml.IndexOf(
                "عند الخروج من البرنامج", StringComparison.Ordinal);
            Assert.True(daily >= 0 && daily < weekly
                && weekly < monthly && monthly < onExit,
                "ترتيب فهارس فترة النسخ في الواجهة تغيّر عن 0 يومي/1 أسبوعي/2 شهري/3 عند الخروج");
        }

        [Fact]
        public void App_GatesDailyAndExitBackupsByInterval()
        {
            string app = Read("App.xaml.cs");
            Assert.Contains("ShouldRunDailyBackup(", app);
            Assert.Contains("ShouldRunExitBackup(", app);
            Assert.Contains("settings.BackupIntervalIndex", app);
        }

        [Fact]
        public void App_FirstRunTempSettings_ParsedAsJsonDocumentNotDynamic()
        {
            // مثبت على Windows نظيف (Actions Run #4): Deserialize<dynamic>
            // يعيد JsonElement ومقارنته بـ null ترمي RuntimeBinderException
            // فلا يُنشأ مدير أول تشغيل وتتكرر شاشة الإعداد بلا دخول.
            string app = Read("App.xaml.cs");
            Assert.DoesNotContain("Deserialize<dynamic>(settingsJson)", app);
            Assert.Contains("JsonDocument.Parse(settingsJson)", app);
            Assert.Contains("Any(win => win.IsVisible)", app);
        }

        // ---------- نسخة الإغلاق وحد آخر 10 ----------

        [Fact]
        public void ExitBackup_EnforcesAutomaticRetentionAfterRotation()
        {
            string app = Read("App.xaml.cs");
            int rotation = app.IndexOf(
                "CleanupExitBackups(", StringComparison.Ordinal);
            int retention = app.IndexOf(
                "EnforceAutomaticBackupRetention()", StringComparison.Ordinal);
            Assert.True(rotation >= 0 && retention > rotation,
                "تنفيذ حد آخر 10 تلقائية يجب أن يلي تدوير نسخ الإغلاق");
        }

        // ---------- استعادة سحابة أول تشغيل ----------

        [Fact]
        public void FirstRunCloudRestore_UsesSafeRestoreWithExplicitReplaceConfirm()
        {
            string firstRun = Read("FirstRunSetupWindow.xaml.cs");
            Assert.Contains("BackupFileStore.RestoreSqliteBackup(", firstRun);
            Assert.Contains("SafeConfirm.Ask(", firstRun);
            Assert.Contains("استبدل الحالية بالسحابة", firstRun);
            Assert.Contains("سيستبدل قاعدة البيانات الحالية بالكامل", firstRun);
            // لا نقل مباشر فوق القاعدة الحية بعد اليوم
            Assert.DoesNotContain("File.Move(tempStagedPath", firstRun);
        }

        [Fact]
        public void RestoreOverLiveDb_CreatesSafetyAndRemovesStaleWalShm()
        {
            string live = P("live", "database.db");
            string staged = P("database_staged.db");
            string safetyDir = P("Backup");
            CreateSqlite(live, "current");
            CreateSqlite(staged, "cloud");
            File.WriteAllText(live + "-wal", "stale wal");
            File.WriteAllText(live + "-shm", "stale shm");

            string? safety = BackupFileStore.RestoreSqliteBackup(
                staged, live, safetyDir);

            Assert.NotNull(safety);
            Assert.True(File.Exists(safety));
            Assert.False(File.Exists(live + "-wal"));
            Assert.False(File.Exists(live + "-shm"));
            using var connection = new SqliteConnection(
                $"Data Source={live};Mode=ReadOnly;Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT v FROM t;";
            Assert.Equal("cloud", command.ExecuteScalar());
        }

        // ---------- حوار موقع الاستعادة ----------

        [Fact]
        public void RestoreLocationDialog_MapsEachButtonExplicitly()
        {
            string window = Read("Views", "BackupRestoreWindow.xaml.cs");
            Assert.Contains("• نعم: الموقع الحالي", window);
            Assert.Contains("• لا: موقع مخصص", window);
            Assert.Contains("• إلغاء: عدم الاستعادة", window);
        }
    }
}
