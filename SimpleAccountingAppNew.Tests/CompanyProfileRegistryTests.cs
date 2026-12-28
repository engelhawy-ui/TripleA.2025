using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تعدد الشركات وعزل ما حول القاعدة: سجل JSON في ملف
    /// مؤقت فقط — لا سجل حقيقي ولا قاعدة حقيقية تُمس.
    /// التبديل يلتقط إعدادات الخارجة ويطبّق لقطة الداخلة
    /// (اسم/شعار/مجلدات/قوالب/سياسة نسخ) عبر واجهة ممرَّرة
    /// ويسري بعد إعادة التشغيل (لا تبديل حي)، ويرفض قاعدة
    /// غير مهيأة، والإضافة/الحذف لا ينشئان ولا يحذفان ملفات.
    /// </summary>
    public class CompanyProfileRegistryTests : IDisposable
    {
        private readonly string _root;
        private readonly string _registryPath;

        public CompanyProfileRegistryTests()
        {
            _root = Path.Combine(Path.GetTempPath(),
                "triplea-company-registry-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _registryPath = Path.Combine(_root, "company-profiles.json");
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch { /* ملفات مؤقتة للاختبار فقط */ }
        }

        private CompanyProfileRegistry NewRegistry() =>
            new(_registryPath);

        private string CompanyFolder(string name) =>
            Path.Combine(_root, name);

        private string CreateDatabaseFile(string folder)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "database.db");
            File.WriteAllText(path, "قاعدة مهيأة للاختبار");
            return path;
        }

        private sealed class FakeSettings : ICompanyDatabaseSettings
        {
            public AppSettings Settings { get; } = new()
            {
                DatabasePath = @"C:\OldOffice\database.db",
                AllowCustomDatabasePath = false,
            };
            public bool SaveResult { get; set; } = true;
            public int SaveCalls { get; private set; }
            public string? SavedDatabasePath { get; private set; }
            public bool? SavedAllowCustomDatabasePath { get; private set; }

            public bool TrySaveSettings(out string? error)
            {
                SaveCalls++;
                if (!SaveResult)
                {
                    error = "حفظ مرفوض في الاختبار";
                    return false;
                }
                error = null;
                SavedDatabasePath = Settings.DatabasePath;
                SavedAllowCustomDatabasePath =
                    Settings.AllowCustomDatabasePath;
                return true;
            }
        }

        // ---------- إضافة وقائمة وحفظ ----------

        [Fact]
        public void Add_List_PersistsAcrossInstances_WithDates()
        {
            DateTime before = DateTime.UtcNow;
            CompanyProfileRegistry registry = NewRegistry();
            CompanyProfile first = registry.Add(
                "  مكتب تريبل إيه  ", CompanyFolder("TripleA"));
            registry.Add("شركة ثانية", CompanyFolder("Second"));

            Assert.Equal("مكتب تريبل إيه", first.Name);
            Assert.Equal(CompanyFolder("TripleA"), first.DatabaseFolderPath);
            Assert.Equal(
                Path.Combine(CompanyFolder("TripleA"), "database.db"),
                first.DatabasePath);
            Assert.InRange(first.CreatedAtUtc, before, DateTime.UtcNow);
            Assert.Null(first.LastUsedAtUtc);
            Assert.True(Guid.TryParse(first.Id, out _));
            Assert.Equal("مكتب تريبل إيه", first.EffectiveOfficeName);
            Assert.Equal(Path.Combine(CompanyFolder("TripleA"), "Backup"),
                first.EffectiveBackupFolderPath);
            Assert.Equal(
                Path.Combine(CompanyFolder("TripleA"), "ClientFiles"),
                first.EffectiveClientFilesFolderPath);
            Assert.Equal(
                Path.Combine(CompanyFolder("TripleA"), "Contracts"),
                first.EffectiveContractsFolderPath);
            Assert.StartsWith(
                Path.Combine(_root, "company-sync") + Path.DirectorySeparatorChar,
                first.SyncFolderPath);
            Assert.StartsWith("TripleA-", first.RemoteFolderName);
            Assert.Null(registry.Current);
            Assert.True(File.Exists(_registryPath));

            CompanyProfileRegistry reloaded = NewRegistry();
            Assert.Equal(
                new[] { "مكتب تريبل إيه", "شركة ثانية" },
                reloaded.List().Select(c => c.Name).ToArray());
            Assert.Equal(first.CreatedAtUtc,
                reloaded.List()[0].CreatedAtUtc);
        }

        [Fact]
        public void List_ReturnsSnapshot()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("أولى", CompanyFolder("First"));
            var snapshot = registry.List();
            registry.Add("ثانية", CompanyFolder("Second"));
            Assert.Single(snapshot);
            Assert.Equal(2, registry.List().Count);
        }

        [Fact]
        public void DefaultRegistryPath_IsRoamingCompanyProfilesJson()
        {
            Assert.Equal(
                AppProfile.RoamingPath(
                    "SimpleAccountingAppNew", "company-profiles.json"),
                CompanyProfileRegistry.DefaultRegistryPath);
            Assert.Equal(Path.GetFullPath(_registryPath),
                NewRegistry().RegistryPath);
        }

        [Fact]
        public void Add_DoesNotCreateFolderOrDatabase()
        {
            string folder = CompanyFolder("NotCreatedYet");
            NewRegistry().Add("شركة جديدة", folder);
            Assert.False(Directory.Exists(folder));
        }

        // ---------- تحقق الاسم والمسار ----------

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Add_RejectsEmptyName(string? name)
        {
            Assert.Throws<ArgumentException>(() =>
                NewRegistry().Add(name!, CompanyFolder("Any")));
        }

        [Fact]
        public void Add_RejectsDuplicateName_CaseInsensitive()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("Triple A", CompanyFolder("One"));
            Assert.Throws<InvalidOperationException>(() =>
                registry.Add("  triple a  ", CompanyFolder("Two")));
            Assert.Single(registry.List());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(@"\\server\share\Company")]
        [InlineData("//server/share/Company")]
        [InlineData(@"relative\folder")]
        [InlineData(@"C:relative\folder")]
        public void Add_RejectsUncRelativeAndEmptyFolders(string? folder)
        {
            Assert.Throws<ArgumentException>(() =>
                NewRegistry().Add("شركة", folder!));
        }

        [Fact]
        public void Add_RejectsDriveRootAndExistingFileAsFolder()
        {
            CompanyProfileRegistry registry = NewRegistry();
            string root = Path.GetPathRoot(_root)!;
            Assert.Throws<ArgumentException>(() =>
                registry.Add("جذر", root));

            string file = Path.Combine(_root, "not-a-folder.txt");
            File.WriteAllText(file, "x");
            Assert.Throws<ArgumentException>(() =>
                registry.Add("ملف", file));
            Assert.Empty(registry.List());
        }

        [Fact]
        public void Add_RejectsFolderSharedWithAnotherCompany()
        {
            CompanyProfileRegistry registry = NewRegistry();
            string folder = CompanyFolder("Shared");
            registry.Add("أولى", folder);
            Assert.Throws<InvalidOperationException>(() =>
                registry.Add("ثانية",
                    folder + Path.DirectorySeparatorChar));
            Assert.Single(registry.List());
        }

        // رابط مجلد (junction على ويندوز، symlink غيره):
        // تعذّر إنشاؤه يلغي اختبار الرابط وحده
        private static bool TryCreateDirectoryLink(
            string link, string target)
        {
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
                                    + link + "\" \"" + target + "\"",
                                UseShellExecute = false,
                                CreateNoWindow = true,
                                RedirectStandardOutput = true,
                                RedirectStandardError = true,
                            });
                    if (process == null)
                        return false;
                    process.WaitForExit(15000);
                    return process.ExitCode == 0
                        && Directory.Exists(link);
                }
                Directory.CreateSymbolicLink(link, target);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void DeleteDirectoryLink(string link)
        {
            try { Directory.Delete(link, recursive: false); }
            catch { /* رابط اختبار مؤقت */ }
        }

        [Fact]
        public void Add_RejectsLinkIntoAnotherCompanyFolder()
        {
            CompanyProfileRegistry registry = NewRegistry();
            string firstFolder = CompanyFolder("FirstReal");
            Directory.CreateDirectory(firstFolder);
            registry.Add("أولى", firstFolder);

            // مجلد شكله مستقل وفعله مجلد الشركة الأولى:
            // المقارنة المعجمية وحدها كانت تقبله شركة ثانية
            string link = CompanyFolder("SecondLink");
            if (!TryCreateDirectoryLink(link, firstFolder))
                return;
            try
            {
                Assert.Throws<InvalidOperationException>(() =>
                    registry.Add("ثانية", link));
                Assert.Throws<InvalidOperationException>(() =>
                    registry.Add("ثانية",
                        Path.Combine(link, "Nested")));
                Assert.Single(registry.List());
            }
            finally
            {
                DeleteDirectoryLink(link);
            }
        }

        // ---------- حذف ----------

        [Fact]
        public void Remove_UnknownReturnsFalse_AndNonCurrentKeepsFiles()
        {
            CompanyProfileRegistry registry = NewRegistry();
            string removedFolder = CompanyFolder("Removed");
            Directory.CreateDirectory(removedFolder);
            string removedDb = Path.Combine(removedFolder, "database.db");
            File.WriteAllText(removedDb, "قاعدة الشركة");
            registry.Add("ستُحذف من السجل", removedFolder);
            registry.Add("الحالية", CompanyFolder("Current"));
            CreateDatabaseFile(CompanyFolder("Current"));
            registry.SelectCurrent("الحالية", new FakeSettings());

            Assert.False(registry.Remove("غير موجودة"));
            Assert.True(registry.Remove("ستُحذف من السجل"));
            Assert.Equal(new[] { "الحالية" },
                registry.List().Select(c => c.Name).ToArray());
            // الحذف من السجل وحده: مجلد الشركة وقاعدتها باقيان
            Assert.True(File.Exists(removedDb));
            Assert.Equal("الحالية", NewRegistry().CurrentCompanyName);
        }

        [Fact]
        public void Remove_Current_ThrowsAndKeepsIt()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("الحالية", CompanyFolder("Current"));
            registry.Add("أخرى", CompanyFolder("Other"));
            CreateDatabaseFile(CompanyFolder("Current"));
            registry.SelectCurrent("الحالية", new FakeSettings());

            Assert.Throws<InvalidOperationException>(() =>
                registry.Remove("الحالية"));
            Assert.Equal(2, registry.List().Count);
            Assert.Equal("الحالية", NewRegistry().CurrentCompanyName);
        }

        // ---------- تبديل الشركة الحالية ----------

        [Fact]
        public void SelectCurrent_UpdatesSettingsLastUsed_AndPersists()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("أولى", CompanyFolder("First"));
            CompanyProfile second =
                registry.Add("ثانية", CompanyFolder("Second"));
            CreateDatabaseFile(CompanyFolder("First"));
            CreateDatabaseFile(CompanyFolder("Second"));
            var settings = new FakeSettings();

            CompanyProfile selected =
                registry.SelectCurrent("  ثانية  ", settings);

            string expectedPath =
                Path.Combine(CompanyFolder("Second"), "database.db");
            Assert.Equal(expectedPath, settings.Settings.DatabasePath);
            Assert.True(settings.Settings.AllowCustomDatabasePath);
            Assert.Equal(expectedPath, settings.SavedDatabasePath);
            // لقطة الداخلة كلها: اسم ومجلدات معزولة لا إرث الخارجة
            Assert.Equal("ثانية", settings.Settings.CompanyName);
            Assert.Equal(Path.Combine(CompanyFolder("Second"), "Backup"),
                settings.Settings.BackupPath);
            Assert.Equal(
                Path.Combine(CompanyFolder("Second"), "ClientFiles"),
                settings.Settings.ClientFilesSavePath);
            Assert.Equal(
                Path.Combine(CompanyFolder("Second"), "Contracts"),
                settings.Settings.ContractsPath);
            Assert.Equal(string.Empty, settings.Settings.LogoPath);
            Assert.Equal(true, settings.SavedAllowCustomDatabasePath);
            Assert.Equal("ثانية", registry.CurrentCompanyName);
            Assert.NotNull(selected.LastUsedAtUtc);
            Assert.True(selected.LastUsedAtUtc >= second.CreatedAtUtc);

            CompanyProfileRegistry reloaded = NewRegistry();
            Assert.Equal("ثانية", reloaded.Current?.Name);
            Assert.Equal(selected.LastUsedAtUtc,
                reloaded.Current?.LastUsedAtUtc);
            Assert.Null(reloaded.List()
                .Single(c => c.Name == "أولى").LastUsedAtUtc);

            // التبديل لغيرها يغيّر الإعدادات والحالية معًا
            registry.SelectCurrent("أولى", settings);
            Assert.Equal(
                Path.Combine(CompanyFolder("First"), "database.db"),
                settings.Settings.DatabasePath);
            Assert.Equal("أولى", settings.Settings.CompanyName);
            Assert.Equal(Path.Combine(CompanyFolder("First"), "Backup"),
                settings.Settings.BackupPath);
            Assert.Equal("أولى", NewRegistry().CurrentCompanyName);
        }

        [Fact]
        public void SelectCurrent_DefaultFolder_IsNotCustomPath()
        {
            string defaultFolder =
                Path.GetDirectoryName(DataMigration.DefaultDatabasePath)!;
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("الافتراضية", defaultFolder);
            var settings = new FakeSettings
            {
                SaveResult = true,
            };
            settings.Settings.AllowCustomDatabasePath = true;

            registry.SelectCurrent("الافتراضية", settings,
                databaseExists: _ => true);

            Assert.Equal(DataMigration.DefaultDatabasePath,
                settings.Settings.DatabasePath);
            Assert.False(settings.Settings.AllowCustomDatabasePath);
        }

        [Fact]
        public void SelectCurrent_UninitializedDatabase_RefusesClosed()
        {
            string folder = CompanyFolder("SwitchTarget");
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("هدف", folder);
            var settings = new FakeSettings();
            string beforePath = settings.Settings.DatabasePath;

            // التهيئة قبل التبديل: لا قاعدة فارغة صامتة عند
            // إعادة التشغيل ولا إنشاء جانبي من التبديل نفسه
            Assert.Throws<InvalidOperationException>(() =>
                registry.SelectCurrent("هدف", settings));
            Assert.False(Directory.Exists(folder));
            Assert.Null(registry.Current);
            Assert.Equal(beforePath, settings.Settings.DatabasePath);
            Assert.Equal(0, settings.SaveCalls);
        }

        [Fact]
        public void SelectCurrent_SaveFailure_RollsBackEverything()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("أولى", CompanyFolder("First"));
            registry.Add("ثانية", CompanyFolder("Second"));
            CreateDatabaseFile(CompanyFolder("First"));
            CreateDatabaseFile(CompanyFolder("Second"));
            var settings = new FakeSettings();
            registry.SelectCurrent("أولى", settings);
            string firstPath = settings.Settings.DatabasePath;

            settings.SaveResult = false;
            Assert.Throws<InvalidOperationException>(() =>
                registry.SelectCurrent("ثانية", settings));

            Assert.Equal(firstPath, settings.Settings.DatabasePath);
            Assert.True(settings.Settings.AllowCustomDatabasePath);
            Assert.Equal("أولى", registry.CurrentCompanyName);
            Assert.Null(registry.List()
                .Single(c => c.Name == "ثانية").LastUsedAtUtc);
            Assert.Equal("أولى", NewRegistry().CurrentCompanyName);
        }

        [Fact]
        public void SelectCurrent_Unknown_ThrowsWithoutSaving()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("موجودة", CompanyFolder("Known"));
            var settings = new FakeSettings();
            Assert.Throws<InvalidOperationException>(() =>
                registry.SelectCurrent("مجهولة", settings));
            Assert.Equal(0, settings.SaveCalls);
            Assert.Null(registry.Current);
        }

        // ---------- ملف تالف: فشل مغلق ----------

        [Fact]
        public void CorruptJson_FailsClosedAndFileUntouched()
        {
            File.WriteAllText(_registryPath, "{ ليست JSON");
            Assert.Throws<InvalidDataException>(() => NewRegistry());
            Assert.Equal("{ ليست JSON", File.ReadAllText(_registryPath));
        }

        [Fact]
        public void HandEditedCurrentMissing_FailsClosed()
        {
            string json = JsonSerializer.Serialize(new
            {
                SchemaVersion = 1,
                CurrentCompanyName = "شبح",
                Companies = new[]
                {
                    new
                    {
                        Name = "موجودة",
                        DatabaseFolderPath = CompanyFolder("Known"),
                        CreatedAtUtc = DateTime.UtcNow,
                        LastUsedAtUtc = (DateTime?)null,
                    },
                },
            });
            File.WriteAllText(_registryPath, json);
            Assert.Throws<InvalidDataException>(() => NewRegistry());
            Assert.Equal(json, File.ReadAllText(_registryPath));
        }

        [Fact]
        public void HandEditedDuplicateNames_FailsClosed()
        {
            string json = JsonSerializer.Serialize(new
            {
                SchemaVersion = 1,
                CurrentCompanyName = (string?)null,
                Companies = new[]
                {
                    new
                    {
                        Name = "Triple A",
                        DatabaseFolderPath = CompanyFolder("One"),
                        CreatedAtUtc = DateTime.UtcNow,
                        LastUsedAtUtc = (DateTime?)null,
                    },
                    new
                    {
                        Name = "triple a",
                        DatabaseFolderPath = CompanyFolder("Two"),
                        CreatedAtUtc = DateTime.UtcNow,
                        LastUsedAtUtc = (DateTime?)null,
                    },
                },
            });
            File.WriteAllText(_registryPath, json);
            Assert.Throws<InvalidDataException>(() => NewRegistry());
        }
        // ---------- عزل متداخل ولقطات وربط ----------

        [Fact]
        public void Add_RejectsNestedAndSharedSpecialFolders()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("أولى", CompanyFolder("First"));

            // جذر داخل جذر شركة أخرى تداخل لا استقلال
            Assert.Throws<InvalidOperationException>(() =>
                registry.Add("داخلية",
                    Path.Combine(CompanyFolder("First"), "Nested")));
            // مجلد نسخ مشترك عبر لقطة أولية مرفوض كذلك
            Assert.Throws<InvalidOperationException>(() =>
                registry.Add("ثانية", CompanyFolder("Second"),
                    new CompanyProfile
                    {
                        BackupFolderPath = Path.Combine(
                            CompanyFolder("First"), "Backup"),
                    }));
            Assert.Single(registry.List());
        }

        [Fact]
        public void SelectCurrent_CapturesOutgoingIdentityLogoTemplates()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("أولى", CompanyFolder("First"));
            registry.Add("ثانية", CompanyFolder("Second"));
            CreateDatabaseFile(CompanyFolder("First"));
            CreateDatabaseFile(CompanyFolder("Second"));
            var settings = new FakeSettings();
            registry.SelectCurrent("أولى", settings);

            // تعديلات صفحة الإعدادات أثناء عمل الأولى
            settings.Settings.CompanyName = "مكتب الأولى المعدل";
            settings.Settings.LogoPath =
                Path.Combine(CompanyFolder("First"), "Logo", "logo.png");
            settings.Settings.ExcelFile1Path =
                Path.Combine(_root, "first-template.xlsx");
            settings.Settings.AutoBackup = false;
            settings.Settings.FullBackupDestinationPath =
                CompanyFolder("FirstFullBackup");

            registry.SelectCurrent("ثانية", settings);
            Assert.Equal("ثانية", settings.Settings.CompanyName);
            Assert.Equal(string.Empty, settings.Settings.LogoPath);
            Assert.Equal(string.Empty, settings.Settings.ExcelFile1Path);
            Assert.True(settings.Settings.AutoBackup);
            Assert.Equal(string.Empty,
                settings.Settings.FullBackupDestinationPath);

            registry.SelectCurrent("أولى", settings);
            Assert.Equal("مكتب الأولى المعدل",
                settings.Settings.CompanyName);
            Assert.Equal(
                Path.Combine(CompanyFolder("First"), "Logo", "logo.png"),
                settings.Settings.LogoPath);
            Assert.Equal(Path.Combine(_root, "first-template.xlsx"),
                settings.Settings.ExcelFile1Path);
            Assert.False(settings.Settings.AutoBackup);
            Assert.Equal(CompanyFolder("FirstFullBackup"),
                settings.Settings.FullBackupDestinationPath);
        }

        [Fact]
        public void EnsureCurrentOfficeRegistered_LegacyPathsIdempotent()
        {
            string liveFolder = CompanyFolder("LegacyOffice");
            string liveDb = CreateDatabaseFile(liveFolder);
            var settings = new FakeSettings();
            settings.Settings.CompanyName = "مكتب تريبل إيه";
            settings.Settings.DatabasePath = liveDb;
            settings.Settings.BackupPath = CompanyFolder("LegacyBackup");
            settings.Settings.ClientFilesSavePath =
                CompanyFolder("LegacyClientFiles");
            settings.Settings.ContractsPath =
                CompanyFolder("LegacyContracts");
            settings.Settings.LogoPath =
                Path.Combine(_root, "legacy-logo.png");

            CompanyProfileRegistry registry = NewRegistry();
            CompanyRegistrationResult result =
                registry.EnsureCurrentOfficeRegistered(settings, liveDb);

            Assert.True(result.Created);
            Assert.True(result.AdoptedAsCurrent);
            Assert.True(result.Profile.IsLegacyFirstCompany);
            Assert.Equal(liveFolder, result.Profile.DatabaseFolderPath);
            Assert.Equal(CompanyFolder("LegacyBackup"),
                result.Profile.EffectiveBackupFolderPath);
            Assert.Equal(CompanyFolder("LegacyClientFiles"),
                result.Profile.EffectiveClientFilesFolderPath);
            Assert.Equal("TripleA", result.Profile.RemoteFolderName);
            Assert.Equal(
                AppProfile.RoamingPath("TripleA"),
                result.Profile.SyncFolderPath);
            Assert.Equal("مكتب تريبل إيه", registry.CurrentCompanyName);
            // التسجيل لا يغيّر الإعدادات ولا يحفظها
            Assert.Equal(0, settings.SaveCalls);

            CompanyRegistrationResult again =
                NewRegistry().EnsureCurrentOfficeRegistered(
                    settings, liveDb);
            Assert.False(again.Created);
            Assert.Equal(result.Profile.Id, again.Profile.Id);

            // قاعدة حية أخرى غير حالية السجل: فشل مغلق
            string otherDb = CreateDatabaseFile(CompanyFolder("Other"));
            Assert.Throws<InvalidOperationException>(() =>
                NewRegistry().EnsureCurrentOfficeRegistered(
                    settings, otherDb));
        }

        [Fact]
        public void BindSyncAccount_UniqueAndNoSilentRebind()
        {
            CompanyProfileRegistry registry = NewRegistry();
            registry.Add("أولى", CompanyFolder("First"));
            registry.Add("ثانية", CompanyFolder("Second"));

            registry.BindSyncAccount(
                "أولى", "Office@Example.com", "db-first");
            Assert.Equal("office@example.com",
                registry.FindByName("أولى")!.BoundSyncAccountId);

            // حساب الأولى لا يُربط بالثانية
            Assert.Throws<InvalidOperationException>(() =>
                registry.BindSyncAccount("ثانية", "office@example.com"));
            // ولا تُنقل الأولى لحساب آخر صامتًا
            Assert.Throws<InvalidOperationException>(() =>
                registry.BindSyncAccount("أولى", "other@example.com"));
            // هوية قاعدة الأولى لا تُربط بالثانية
            Assert.Throws<InvalidOperationException>(() =>
                registry.SetBoundDatabaseId("ثانية", "db-first"));

            registry.ClearSyncBinding("أولى");
            registry.BindSyncAccount("أولى", "other@example.com");
            Assert.Equal("other@example.com",
                NewRegistry().FindByName("أولى")!.BoundSyncAccountId);
        }

        [Fact]
        public void Schema1Registry_LoadsDerivedIsolation_AndSavesV2()
        {
            string folder = CompanyFolder("SchemaOne");
            string json = JsonSerializer.Serialize(new
            {
                SchemaVersion = 1,
                CurrentCompanyName = (string?)null,
                Companies = new[]
                {
                    new
                    {
                        Name = "قديمة",
                        DatabaseFolderPath = folder,
                        CreatedAtUtc = DateTime.UtcNow,
                        LastUsedAtUtc = (DateTime?)null,
                    },
                },
            });
            File.WriteAllText(_registryPath, json);

            CompanyProfileRegistry registry = NewRegistry();
            CompanyProfile loaded = Assert.Single(registry.List());
            Assert.True(Guid.TryParse(loaded.Id, out _));
            Assert.Equal(Path.Combine(folder, "Backup"),
                loaded.EffectiveBackupFolderPath);
            Assert.StartsWith("TripleA-", loaded.RemoteFolderName);

            // أول حفظ يكتب schema 2 بالمعرف المستقر نفسه
            registry.Add("جديدة", CompanyFolder("SchemaTwo"));
            using JsonDocument saved = JsonDocument.Parse(
                File.ReadAllText(_registryPath));
            Assert.Equal(2, saved.RootElement
                .GetProperty("SchemaVersion").GetInt32());
            Assert.Equal(loaded.Id,
                NewRegistry().FindByName("قديمة")!.Id);
        }

    }
}
