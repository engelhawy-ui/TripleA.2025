using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختيار مكان قاعدة البيانات: أول تثبيت يسأل حتى في
    /// البرتابل، والاختيار يُحفظ في الإعدادات الموحدة فيقرأه
    /// البرنامج كله من DataMigration وحده، وتغييره من
    /// الإعدادات يغيّر المصدر نفسه. لا مكان مربوط سلفًا.
    /// </summary>
    public class DatabaseLocationTests
    {

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
        }
        private static string Root(params string[] parts) =>
            Path.Combine(new[] { Path.GetPathRoot(Path.GetTempPath())! }
                .Concat(parts).ToArray());

        // ---------- تحويل المجلد المختار لمسار قاعدة ----------

        [Fact]
        public void ResolveFolderChoice_JoinsDatabaseFileName()
        {
            string folder = Root("OfficeData", "TripleA");
            Assert.True(DatabaseLocationService.TryResolveFolderChoice(
                folder, Root("Programs", "TRIPLE.A"),
                out string path, out string error), error);
            Assert.Equal(Path.Combine(folder, "database.db"), path);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(@"\\server\share\TripleA")]
        [InlineData("//server/share/TripleA")]
        [InlineData("relative\\folder")]
        public void ResolveFolderChoice_RejectsUnusableFolders(string? folder)
        {
            Assert.False(DatabaseLocationService.TryResolveFolderChoice(
                folder, Root("Programs", "TRIPLE.A"),
                out string path, out string error));
            Assert.Equal(string.Empty, path);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void ResolveFolderChoice_RejectsInsideInstallFolder_ForInstalled()
        {
            string install = Root("Programs", "TRIPLE.A");
            Assert.False(DatabaseLocationService.TryResolveFolderChoice(
                Path.Combine(install, "Data"), install,
                out _, out string error));
            Assert.Contains("مجلد تثبيت البرنامج", error);
            Assert.False(DatabaseLocationService.TryResolveFolderChoice(
                install, install, out _, out _));
        }

        [Fact]
        public void ResolveFolderChoice_RejectsLinkIntoInstallFolder()
        {
            string root = Path.Combine(Path.GetTempPath(),
                "triplea-install-link-" + Guid.NewGuid().ToString("N"));
            string install = Path.Combine(root, "Programs", "TRIPLE.A");
            Directory.CreateDirectory(install);
            string link = Path.Combine(root, "ChosenData");
            try
            {
                // junction ويندوز / symlink غيره: مجلد شكله
                // خارج التثبيت وفعله داخله كان يتسلل معجميًا
                bool created;
                try
                {
                    if (OperatingSystem.IsWindows())
                    {
                        using var process =
                            System.Diagnostics.Process.Start(
                                new System.Diagnostics.ProcessStartInfo
                                {
                                    FileName = "cmd.exe",
                                    Arguments = "/c mklink /J \""
                                        + link + "\" \"" + install + "\"",
                                    UseShellExecute = false,
                                    CreateNoWindow = true,
                                    RedirectStandardOutput = true,
                                    RedirectStandardError = true,
                                });
                        created = process != null
                            && process.WaitForExit(15000)
                            && process.ExitCode == 0;
                    }
                    else
                    {
                        Directory.CreateSymbolicLink(link, install);
                        created = true;
                    }
                }
                catch
                {
                    created = false;
                }
                if (!created)
                    return;

                Assert.False(
                    DatabaseLocationService.TryResolveFolderChoice(
                        link, install, out _, out string error));
                Assert.Contains("مجلد تثبيت البرنامج", error);
                Assert.False(
                    DatabaseLocationService.TryResolveFolderChoice(
                        Path.Combine(link, "Data"), install,
                        out _, out _));
            }
            finally
            {
                try { Directory.Delete(link, recursive: false); }
                catch { /* رابط اختبار مؤقت */ }
                try { Directory.Delete(root, recursive: true); }
                catch { /* ملفات اختبار مؤقتة */ }
            }
        }

        [Fact]
        public void ResolveFolderChoice_AllowsPortableProgramFolder()
        {
            // البرتابل: مجلد برنامجه مجلد المستخدم المحمول،
            // وافتراضيه TrialData داخله — لا رفض له
            string portable = Root("USB", "TRIPLE.A-Portable");
            Assert.True(DatabaseLocationService.TryResolveFolderChoice(
                Path.Combine(portable, "TrialData"), portable,
                allowInsideInstallFolder: true,
                out string path, out string error), error);
            Assert.Equal(
                Path.Combine(portable, "TrialData", "database.db"), path);
        }

        [Fact]
        public void EnsureWritableFolder_CreatesAndProbes()
        {
            string folder = Path.Combine(Path.GetTempPath(),
                "triplea-location-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.True(DatabaseLocationService
                    .TryEnsureWritableFolder(folder, out string error), error);
                Assert.True(Directory.Exists(folder));
                Assert.Empty(Directory.GetFiles(folder));
            }
            finally
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, true);
            }
        }

        // ---------- اعتماد الاختيار في الإعدادات ----------

        [Fact]
        public void ApplyChoice_CustomFolder_SavesAndVerifies()
        {
            string defaultPath = Root("LocalAppData", "TripleA_UserData", "database.db");
            string chosen = Root("D-Drive", "Office", "database.db");
            var settings = new AppSettings
            {
                DatabasePath = defaultPath,
                AllowCustomDatabasePath = false,
            };
            AppSettings? stored = null;

            bool applied = DatabaseLocationService.ApplyChoiceToSettings(
                settings, chosen, defaultPath,
                save: () =>
                {
                    stored = new AppSettings
                    {
                        DatabasePath = settings.DatabasePath,
                        AllowCustomDatabasePath =
                            settings.AllowCustomDatabasePath,
                    };
                    return true;
                },
                reload: () => stored,
                out string error);

            Assert.True(applied, error);
            Assert.Equal(chosen, settings.DatabasePath);
            Assert.True(settings.AllowCustomDatabasePath);
            Assert.Equal(chosen,
                DatabaseLocationService.EffectivePath(settings));
        }

        [Fact]
        public void ApplyChoice_DefaultFolder_IsNotCustom()
        {
            // الافتراضي الحقيقي لبيئة التشغيل: EffectivePath
            // يقارن به هو لا بمسار افتراضي مفترض في الاختبار
            string defaultPath = DataMigration.DefaultDatabasePath;
            var settings = new AppSettings
            {
                DatabasePath = Root("Elsewhere", "database.db"),
                AllowCustomDatabasePath = true,
            };
            AppSettings? stored = null;

            bool applied = DatabaseLocationService.ApplyChoiceToSettings(
                settings, defaultPath, defaultPath,
                save: () =>
                {
                    stored = new AppSettings
                    {
                        DatabasePath = settings.DatabasePath,
                        AllowCustomDatabasePath =
                            settings.AllowCustomDatabasePath,
                    };
                    return true;
                },
                reload: () => stored,
                out string error);

            Assert.True(applied, error);
            Assert.False(settings.AllowCustomDatabasePath);
            Assert.Equal(defaultPath,
                DatabaseLocationService.EffectivePath(settings));
        }

        [Fact]
        public void ApplyChoice_SaveFailure_RollsBackMemory()
        {
            string defaultPath = Root("LocalAppData", "TripleA_UserData", "database.db");
            var settings = new AppSettings
            {
                DatabasePath = defaultPath,
                AllowCustomDatabasePath = false,
            };

            bool applied = DatabaseLocationService.ApplyChoiceToSettings(
                settings, Root("Elsewhere", "database.db"), defaultPath,
                save: () => false,
                reload: () => settings,
                out string error);

            Assert.False(applied);
            Assert.False(string.IsNullOrWhiteSpace(error));
            Assert.Equal(defaultPath, settings.DatabasePath);
            Assert.False(settings.AllowCustomDatabasePath);
        }

        [Fact]
        public void ApplyChoice_StoredMismatch_RollsBackMemory()
        {
            // حفظ «ناجح» لكن المخزون على القرص غير الاختيار:
            // لا نجاح معلن ولا اعتماد صامت لمكان آخر
            string defaultPath = Root("LocalAppData", "TripleA_UserData", "database.db");
            var settings = new AppSettings
            {
                DatabasePath = defaultPath,
                AllowCustomDatabasePath = false,
            };

            bool applied = DatabaseLocationService.ApplyChoiceToSettings(
                settings, Root("Elsewhere", "database.db"), defaultPath,
                save: () => true,
                reload: () => new AppSettings
                {
                    DatabasePath = defaultPath,
                    AllowCustomDatabasePath = false,
                },
                out _);

            Assert.False(applied);
            Assert.Equal(defaultPath, settings.DatabasePath);
            Assert.False(settings.AllowCustomDatabasePath);
        }

        [Fact]
        public void EffectivePath_IgnoresStoredCustomWhenNotAllowed()
        {
            var settings = new AppSettings
            {
                DatabasePath = Root("Elsewhere", "database.db"),
                AllowCustomDatabasePath = false,
            };
            Assert.Equal(DataMigration.DefaultDatabasePath,
                DatabaseLocationService.EffectivePath(settings));
        }

        // ---------- حارس القاعدة المفقودة ----------

        [Theory]
        // إعداد مكتمل وقاعدة اختفت: توقف صريح
        [InlineData(true, false, true, false, true)]
        // أول تشغيل لم يكتمل (إلغاء/فشل تنزيل): عودة لشاشة الإعداد
        [InlineData(true, false, false, false, false)]
        // تثبيت جديد بلا إعدادات سابقة: شاشة الإعداد
        [InlineData(false, false, false, false, false)]
        // قاعدة موجودة: لا حارس
        [InlineData(true, true, true, false, false)]
        // تنزيل مرحّل قد يعيد الملف: يُطبَّق أولًا
        [InlineData(true, false, true, true, false)]
        public void ShouldBlockForMissingDatabase_Cases(
            bool settingsExisted, bool databaseExists,
            bool setupCompleted, bool hasPending, bool expected)
        {
            Assert.Equal(expected,
                DatabaseLocationService.ShouldBlockForMissingDatabase(
                    settingsExisted, databaseExists,
                    setupCompleted, hasPending));
        }

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, false, false)]
        [InlineData(true, true, false)]
        public void ShouldBlockForMissingCustomDatabase_Cases(
            bool setupCompleted, bool hasPending, bool expected)
        {
            Assert.Equal(expected,
                DatabaseLocationService.ShouldBlockForMissingCustomDatabase(
                    Root("Elsewhere", "database.db"),
                    setupCompleted, hasPending));
            Assert.False(
                DatabaseLocationService.ShouldBlockForMissingCustomDatabase(
                    null, setupCompleted, hasPending));
        }

        [Fact]
        public void MarkSetupCompleted_SaveFailure_RollsBackFlag()
        {
            var settings = new AppSettings();
            Assert.False(DatabaseLocationService.MarkSetupCompleted(
                settings, () => false));
            Assert.False(settings.FirstRunSetupCompleted);
            Assert.True(DatabaseLocationService.MarkSetupCompleted(
                settings, () => true));
            Assert.True(settings.FirstRunSetupCompleted);
        }

        // ---------- خيوط المسار في الكود ----------

        private static string Read(params string[] parts)
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null
                   && !File.Exists(Path.Combine(dir, "SimpleAccountingAppNew.csproj")))
                dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            return ReadPartialAware(dir!, parts);
        }

        private static string ReadGeminiPartials()
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null
                   && !File.Exists(Path.Combine(dir, "SimpleAccountingAppNew.csproj")))
                dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            return string.Concat(Directory
                .GetFiles(Path.Combine(dir!, "Services"),
                    "GeminiAIService*.cs")
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(File.ReadAllText));
        }

        [Fact]
        public void FirstInstall_AsksLocation_EvenPortable()
        {
            string app = Read("App.xaml.cs");
            // شاشة أول تشغيل للتثبيت الجديد بلا استثناء برتابل/تجريبي
            Assert.Contains("if (isNewInstall)", app);
            Assert.DoesNotContain("isNewInstall && !AppProfile.IsTrial", app);

            string window = Read("FirstRunSetupWindow.xaml.cs");
            Assert.Contains("btnChooseDatabaseFolder_Click", window);
            Assert.Contains("TryApplyDatabaseLocationChoice", window);
            // الاختيار يُحفظ قبل إنشاء القاعدة وقبل تنزيل السحابة
            Assert.True(window.IndexOf(
                    "TryApplyDatabaseLocationChoice(cloudMode: false)",
                    StringComparison.Ordinal)
                < window.IndexOf("CreateNewDatabase(username, password)",
                    StringComparison.Ordinal));
            Assert.True(window.IndexOf(
                    "TryApplyDatabaseLocationChoice(cloudMode: true)",
                    StringComparison.Ordinal)
                < window.IndexOf("AdoptCloudDatabaseAsync(",
                    StringComparison.Ordinal));

            string xaml = Read("FirstRunSetupWindow.xaml");
            Assert.Contains("مكان قاعدة البيانات", xaml);
            Assert.Contains("FirstRun.ChooseDatabaseFolder", xaml);
            Assert.Contains("FirstRun.DefaultDatabaseFolder", xaml);
        }

        [Fact]
        public void ChosenLocation_IsSingleSource_ForWholeProgram()
        {
            // محلّل واحد: لا قفل تجريبي على جذر، ولا تنقية تعيد
            // المختار قسرًا، وكل المستهلكين يمرّون به
            string migration = Read("DataMigration.cs");
            Assert.DoesNotContain(
                "مسار قاعدة النسخة التجريبية خارج جذر التجربة", migration);

            string store = Read("UnifiedSettingsStore.cs");
            Assert.Contains("IsUsableChosenDatabasePath", store);

            Assert.Contains("DataMigration.GetDatabasePath()",
                Read("AppDbContext.cs"));
            Assert.Contains("DataMigration.GetDatabasePath()",
                Read("Services", "GoogleDriveSyncService.cs"));
            Assert.Contains("DataMigration.GetDatabasePath()",
                Read("Services", "BackupService.cs"));
            // GeminiAIService مفككة partials: التأكيد على مجموع
            // أجزائها لا على ملف واحد بعينه
            Assert.Contains("DataMigration.GetDatabasePath()",
                ReadGeminiPartials());
            Assert.Contains("DataMigration.GetDatabasePath()",
                Read("Services", "WorkflowProgressService.cs"));
            Assert.Contains("DataMigration.GetDatabasePath()",
                Read("Services", "DataAuditService.cs"));
            Assert.Contains("GetLiveDatabasePath()",
                Read("Views", "BackupRestoreWindow.xaml.cs"));
            Assert.Contains("DataMigration.GetDatabasePath()",
                Read("AboutWindow.xaml.cs"));
        }

        [Fact]
        public void SettingsChange_ReflectsWholeProgram_NoTrialLock()
        {
            string manager = Read("SettingsManager.cs");
            Assert.Contains("CopyDatabaseConsistent(oldPath, newPath)", manager);
            Assert.DoesNotContain(
                "قاعدة البيانات ثابتة في مجلد بيانات التجربة", manager);

            string page = Read("SettingsPage.xaml.cs");
            Assert.Contains("ChangeDatabasePath(newPath)", page);
            Assert.Contains("DatabaseLocationService", page);
            Assert.DoesNotContain(
                "قاعدة البيانات ثابتة في مجلد بيانات التجربة", page);
        }
    }
}

