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
    /// عزل ما حول قاعدة كل شركة: محول إعدادات، حارس مزامنة
    /// فشل مغلق، تهيئة قاعدة جديدة بمدير خاص قبل التبديل،
    /// وتنسيق إنشاء/تبديل شركتين في مجلدات مؤقتة فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class CompanyIsolationTests : IDisposable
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
        private readonly string _root;
        private readonly string _registryPath;

        public CompanyIsolationTests()
        {
            _root = Path.Combine(Path.GetTempPath(),
                "triplea-company-isolation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _registryPath = Path.Combine(_root, "company-profiles.json");
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_root, recursive: true); }
            catch { /* ملفات مؤقتة للاختبار فقط */ }
        }

        private string Folder(string name) => Path.Combine(_root, name);

        private sealed class FakeSettings : ICompanyDatabaseSettings
        {
            public AppSettings Settings { get; } = new();
            public int SaveCalls { get; private set; }

            public bool TrySaveSettings(out string? error)
            {
                SaveCalls++;
                error = null;
                return true;
            }
        }

        // ---------- محول الإعدادات ----------

        [Fact]
        public void SettingsAdapter_DelegatesAndFailsClosed()
        {
            var appSettings = new AppSettings { CompanyName = "مكتب" };
            var adapter = new CompanySettingsAdapter(
                () => appSettings,
                () => (true, null));
            Assert.Same(appSettings, adapter.Settings);
            Assert.True(adapter.TrySaveSettings(out string? error));
            Assert.Null(error);

            var failing = new CompanySettingsAdapter(
                () => appSettings,
                () => throw new IOException("قرص ممتلئ"));
            Assert.False(failing.TrySaveSettings(out string? failError));
            Assert.Equal("قرص ممتلئ", failError);
        }

        // ---------- حارس المزامنة ----------

        private (CompanyProfileRegistry Registry, CompanyProfile First,
            CompanyProfile Second) TwoBoundCompanies()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            registry.Add("أولى", Folder("First"),
                new CompanyProfile
                {
                    BoundSyncAccountId = "first@example.com",
                    BoundDatabaseId = "db-first",
                });
            registry.Add("ثانية", Folder("Second"),
                new CompanyProfile
                {
                    BoundSyncAccountId = "second@example.com",
                    BoundDatabaseId = "db-second",
                });
            return (registry, registry.FindByName("أولى")!,
                registry.FindByName("ثانية")!);
        }

        private CompanySyncDecision Evaluate(
            CompanyProfileRegistry registry, CompanyProfile current,
            string? processId, string? livePath, string? liveId,
            string? account, string? stateId,
            CompanySyncOperation operation =
                CompanySyncOperation.Use,
            string? remoteFolder = null) =>
            CompanySyncGuard.Evaluate(
                registry.List(), current, processId, livePath, liveId,
                account, stateId, operation, remoteFolder);

        [Fact]
        public void SyncGuard_AllowsOnlyBoundAccountIdentityFolder()
        {
            var (registry, first, _) = TwoBoundCompanies();

            CompanySyncDecision allowed = Evaluate(
                registry, first, first.Id, first.DatabasePath,
                "db-first", "FIRST@example.com", "db-first",
                remoteFolder: first.RemoteFolderName);
            Assert.True(allowed.Allowed);
            Assert.False(allowed.RequiresBinding);

            // حساب الشركة الثانية لا يزامن قاعدة الأولى
            Assert.False(Evaluate(registry, first, first.Id,
                first.DatabasePath, "db-first",
                "second@example.com", "db-first").Allowed);
            // هوية حساب مجهولة: فشل مغلق
            Assert.False(Evaluate(registry, first, first.Id,
                first.DatabasePath, "db-first",
                null, "db-first").Allowed);
            // تبديل بانتظار إعادة تشغيل (عملية على شركة أخرى)
            Assert.False(Evaluate(registry, first,
                registry.FindByName("ثانية")!.Id, first.DatabasePath,
                "db-first", "first@example.com", "db-first").Allowed);
            // قاعدة حية ليست قاعدة الحالية
            Assert.False(Evaluate(registry, first, first.Id,
                Folder("Elsewhere") + "\\database.db",
                "db-first", "first@example.com", "db-first").Allowed);
            // حالة مزامنة بهوية سلالة أخرى
            Assert.False(Evaluate(registry, first, first.Id,
                first.DatabasePath, "db-first",
                "first@example.com", "db-second").Allowed);
            // مجلد Drive غير مجلد الشركة
            Assert.False(Evaluate(registry, first, first.Id,
                first.DatabasePath, "db-first",
                "first@example.com", "db-first",
                remoteFolder: "TripleA-other").Allowed);
        }

        [Fact]
        public void SyncGuard_UnboundCompany_BindsOnlyOnExplicitConnect()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            registry.Add("جديدة", Folder("New"),
                new CompanyProfile { BoundDatabaseId = "db-new" });
            CompanyProfile company = registry.FindByName("جديدة")!;

            CompanySyncDecision use = Evaluate(
                registry, company, company.Id, company.DatabasePath,
                "db-new", "new@example.com", null);
            Assert.False(use.Allowed);
            Assert.True(use.RequiresBinding);

            CompanySyncDecision connect = Evaluate(
                registry, company, company.Id, company.DatabasePath,
                "db-new", "new@example.com", null,
                CompanySyncOperation.Connect);
            Assert.True(connect.Allowed);
            Assert.True(connect.RequiresBinding);

            // لا شركة حالية: رفض مغلق
            Assert.False(CompanySyncGuard.Evaluate(
                registry.List(), null, company.Id, company.DatabasePath,
                "db-new", "new@example.com", null,
                CompanySyncOperation.Use).Allowed);
        }

        [Fact]
        public void SyncPaths_ArePerCompanyWithLegacyNames()
        {
            var (registry, first, second) = TwoBoundCompanies();
            var firstPaths = new CompanySyncPaths(first);
            var secondPaths = new CompanySyncPaths(second);

            Assert.NotEqual(firstPaths.SyncStatePath,
                secondPaths.SyncStatePath);
            Assert.NotEqual(firstPaths.TokenFolder,
                secondPaths.TokenFolder);
            Assert.NotEqual(firstPaths.AncestorPath,
                secondPaths.AncestorPath);
            Assert.EndsWith("sync-state.json", firstPaths.SyncStatePath);
            Assert.EndsWith("pending-download.db",
                firstPaths.PendingDownloadPath);
            Assert.NotEqual(firstPaths.RemoteFolderName,
                secondPaths.RemoteFolderName);
            Assert.Equal(2, registry.List().Count);
        }

        // ---------- تهيئة قاعدة جديدة ----------

        [Fact]
        public void Initializer_CreatesIsolatedDatabaseWithOwnAdmin()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            CompanyProfile company = registry.Add(
                "جديدة", Folder("NewCompany"));
            var initializer = new CompanyDatabaseInitializer();
            string hash = PasswordHasher.HashPassword("CompanyPass123");

            CompanyDatabaseInitializationResult result =
                initializer.EnsureInitialized(
                    company, "company.admin", hash);

            Assert.True(result.CreatedNew);
            Assert.True(result.AdminCreated);
            Assert.True(result.HasUsers);
            Assert.True(File.Exists(company.DatabasePath));
            Assert.True(Directory.Exists(
                company.EffectiveBackupFolderPath));
            Assert.True(Directory.Exists(
                company.EffectiveClientFilesFolderPath));
            Assert.True(Directory.Exists(
                company.EffectiveContractsFolderPath));
            Assert.True(Directory.Exists(company.SyncFolderPath));
            Assert.Equal(result.DatabaseId,
                CompanyDatabaseInitializer.TryReadDatabaseIdentity(
                    company.DatabasePath));

            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    company.DatabasePath, pooling: false))
                .Options;
            using (var context = new AppDbContext(options))
            {
                var admin = Assert.Single(context.Users.ToList());
                Assert.Equal("company.admin", admin.Username);
                Assert.True(PasswordHasher.VerifyPassword(
                    "CompanyPass123", admin.PasswordHash));
            }

            // إعادة التهيئة بلا مدير: نفس الهوية، لا مدير ثانٍ
            CompanyDatabaseInitializationResult again =
                initializer.EnsureInitialized(company);
            Assert.False(again.CreatedNew);
            Assert.False(again.AdminCreated);
            Assert.Equal(result.DatabaseId, again.DatabaseId);

            // مدير فوق مستخدمين قائمين مرفوض
            Assert.Throws<InvalidOperationException>(() =>
                initializer.EnsureInitialized(
                    company, "another.admin", hash));
        }

        [Fact]
        public void Initializer_InvalidAdminOrCorruptDb_CreatesNothing()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            CompanyProfile company = registry.Add(
                "مرفوضة", Folder("Rejected"));
            var initializer = new CompanyDatabaseInitializer();

            Assert.Throws<ArgumentException>(() =>
                initializer.EnsureInitialized(company, "bad name", "x"));
            Assert.False(File.Exists(company.DatabasePath));

            Directory.CreateDirectory(company.DatabaseFolderPath);
            File.WriteAllText(company.DatabasePath,
                new string('x', 200));
            Assert.Throws<InvalidOperationException>(() =>
                initializer.EnsureInitialized(
                    company, "valid.admin",
                    PasswordHasher.HashPassword("CompanyPass123")));
        }

        [Fact]
        public void LogoCopy_GoesToCompanyFolderOnly()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            CompanyProfile company = registry.Add(
                "شعار", Folder("LogoCompany"));
            string source = Path.Combine(_root, "picked.png");
            File.WriteAllBytes(source, new byte[] { 1, 2, 3 });

            string copied = CompanyDatabaseInitializer
                .CopyLogoIntoCompany(company, source);
            Assert.Equal(
                Path.Combine(company.DatabaseFolderPath,
                    "Logo", "logo.png"),
                copied);
            Assert.True(File.Exists(copied));
            Assert.True(File.Exists(source));

            string bad = Path.Combine(_root, "picked.txt");
            File.WriteAllText(bad, "x");
            Assert.Throws<ArgumentException>(() =>
                CompanyDatabaseInitializer.CopyLogoIntoCompany(
                    company, bad));
        }

        // ---------- إنشاء وتبديل شركتين ----------

        [Fact]
        public void Workspace_CreateSwitchBack_RestoresEachSnapshot()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            var settings = new FakeSettings();
            string firstFolder = Folder("FirstOffice");
            settings.Settings.DatabasePath =
                Path.Combine(firstFolder, "database.db");
            var workspace = new CompanyWorkspaceService(
                registry, settings,
                liveDatabasePath: () => settings.Settings.DatabasePath);

            CompanyProfile first = workspace.CreateCompany(
                "المكتب الأول", firstFolder,
                "first.admin", "FirstPass123");
            CompanyRegistrationResult ensured =
                workspace.EnsureCurrentOfficeRegistered();
            Assert.False(ensured.Created);
            Assert.True(ensured.AdoptedAsCurrent);
            Assert.Equal(first.Id, ensured.Profile.Id);

            // إعدادات الأولى الحية قبل إنشاء الثانية
            settings.Settings.CompanyName = "المكتب الأول";
            settings.Settings.BackupPath =
                first.EffectiveBackupFolderPath;
            settings.Settings.ClientFilesSavePath =
                first.EffectiveClientFilesFolderPath;
            settings.Settings.ContractsPath =
                first.EffectiveContractsFolderPath;

            CompanyProfile second = workspace.CreateCompany(
                "الشركة الثانية", Folder("SecondCompany"),
                "second.admin", "SecondPass123");
            Assert.NotEqual(first.BoundDatabaseId,
                second.BoundDatabaseId);
            Assert.NotEqual(first.SyncFolderPath, second.SyncFolderPath);
            Assert.Equal("المكتب الأول", registry.CurrentCompanyName);

            workspace.SwitchTo("الشركة الثانية");
            Assert.Equal(second.DatabasePath,
                settings.Settings.DatabasePath);
            Assert.Equal("الشركة الثانية",
                settings.Settings.CompanyName);
            Assert.Equal(second.EffectiveBackupFolderPath,
                settings.Settings.BackupPath);
            Assert.Equal(second.EffectiveClientFilesFolderPath,
                settings.Settings.ClientFilesSavePath);

            // تعديل هوية الثانية أثناء عملها يُلتقط عند الرجوع
            settings.Settings.CompanyName = "الشركة الثانية المعدلة";
            workspace.SwitchTo("المكتب الأول");
            Assert.Equal(first.DatabasePath,
                settings.Settings.DatabasePath);
            Assert.Equal("المكتب الأول", settings.Settings.CompanyName);
            Assert.Equal(first.EffectiveBackupFolderPath,
                settings.Settings.BackupPath);

            workspace.SwitchTo("الشركة الثانية");
            Assert.Equal("الشركة الثانية المعدلة",
                settings.Settings.CompanyName);
        }

        [Fact]
        public void Workspace_CreateInsideExistingCompany_RefusedBeforeFiles()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            var settings = new FakeSettings();
            var workspace = new CompanyWorkspaceService(
                registry, settings,
                liveDatabasePath: () => settings.Settings.DatabasePath);
            registry.Add("قائمة", Folder("Existing"));

            string nested = Path.Combine(Folder("Existing"), "Nested");
            Assert.Throws<InvalidOperationException>(() =>
                workspace.CreateCompany(
                    "داخلية", nested, "nested.admin", "NestedPass123"));
            Assert.False(Directory.Exists(nested));
            Assert.Single(registry.List());
        }

        [Fact]
        public void Workspace_CreateSyncOverlap_RefusedBeforeFiles()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            var settings = new FakeSettings();
            var workspace = new CompanyWorkspaceService(
                registry, settings,
                liveDatabasePath: () => settings.Settings.DatabasePath);
            // جذر الشركة القائمة هو مجلد مزامنة الشركات
            // نفسه (ومزامنتها هي في مكان آخر): مزامنة أي
            // شركة جديدة ستقع داخل جذرها
            registry.Add("قائمة", Folder("company-sync"),
                new CompanyProfile
                {
                    SyncFolderPath = Folder("ExistingSync"),
                });

            string candidate = Folder("Candidate");
            Assert.Throws<InvalidOperationException>(() =>
                workspace.CreateCompany(
                    "مرشحة", candidate,
                    "candidate.admin", "CandidatePass123"));
            // الرفض قبل التهيئة: لا مجلد ولا قاعدة أُنشئا
            Assert.False(Directory.Exists(candidate));
            Assert.Single(registry.List());
        }

        [Fact]
        public void Workspace_SwitchIsolationBreak_RefusedBeforeInit()
        {
            var registry = new CompanyProfileRegistry(_registryPath);
            var settings = new FakeSettings();
            string firstFolder = Folder("FirstOffice");
            settings.Settings.DatabasePath =
                Path.Combine(firstFolder, "database.db");
            var workspace = new CompanyWorkspaceService(
                registry, settings,
                liveDatabasePath: () => settings.Settings.DatabasePath);
            CompanyProfile first = workspace.CreateCompany(
                "المكتب الأول", firstFolder,
                "first.admin", "FirstPass123");
            workspace.EnsureCurrentOfficeRegistered();
            settings.Settings.CompanyName = "المكتب الأول";
            settings.Settings.BackupPath =
                first.EffectiveBackupFolderPath;
            settings.Settings.ClientFilesSavePath =
                first.EffectiveClientFilesFolderPath;
            settings.Settings.ContractsPath =
                first.EffectiveContractsFolderPath;
            CompanyProfile second = workspace.CreateCompany(
                "الشركة الثانية", Folder("SecondCompany"),
                "second.admin", "SecondPass123");

            // مجلد من مجلدات الثانية غائب: التهيئة كانت
            // ستعيد إنشاءه لو جرت قبل رفض العزل
            Directory.Delete(second.LogoFolderPath, recursive: true);
            // إعدادات الخارجة الحية صارت تشير لنسخ داخل
            // الثانية: التقاطها عند التبديل يكسر العزل
            settings.Settings.BackupPath =
                second.EffectiveBackupFolderPath;

            Assert.Throws<InvalidOperationException>(() =>
                workspace.SwitchTo("الشركة الثانية"));
            Assert.False(Directory.Exists(second.LogoFolderPath));
            Assert.Equal("المكتب الأول", registry.CurrentCompanyName);
        }

        // ---------- واجهة الشركات (فحص مصدر) ----------

        [Fact]
        public void CompaniesPage_ExposesCreateSwitchLogoRemove()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root,
                       "SimpleAccountingAppNew.csproj")))
            {
                DirectoryInfo? parent = Directory.GetParent(root);
                Assert.NotNull(parent);
                root = parent!.FullName;
            }
            string xaml = File.ReadAllText(Path.Combine(
                root, "Views", "CompaniesPage.xaml"));
            string code = File.ReadAllText(Path.Combine(
                root, "Views", "CompaniesPage.xaml.cs"));

            foreach (string id in new[]
                     {
                         "CompaniesPage.CompaniesDataGrid",
                         "CompaniesPage.SwitchButton",
                         "CompaniesPage.CreateButton",
                         "CompaniesPage.SelectLogoButton",
                         "CompaniesPage.RemoveButton",
                         "CompaniesPage.AdminPassword",
                     })
                Assert.Contains(id, xaml);
            Assert.Contains("إعادة تشغيل البرنامج", xaml);
            Assert.Contains("EnsureCurrentOfficeRegistered", code);
            Assert.Contains("CreateCompany", code);
            Assert.Contains("SwitchTo", code);
            Assert.Contains("RestartApplication", code);
            Assert.Contains("RequireManageSettingsOrWarn", code);

            // حارس التجريبي في مهيئ الشركة قبل إنشاء
            // مجلداتها، وفي بدء التشغيل قبل إنشاء مجلدات
            // الإعدادات، وتنبيه الترقية لا يحجبه علم قديم
            string initializer = File.ReadAllText(Path.Combine(
                root, "Services", "CompanyDatabaseInitializer.cs"));
            Assert.True(
                initializer.IndexOf("GuardTrialIsolation(company)",
                    StringComparison.Ordinal)
                < initializer.IndexOf(
                    "Directory.CreateDirectory(folder)",
                    StringComparison.Ordinal));
            string app = ReadPartialAware(root, "App.xaml.cs");
            Assert.True(
                app.IndexOf("IsRealOfficeDatabasePath(\n                        startupLiveDatabasePath)",
                    StringComparison.Ordinal)
                < app.IndexOf(
                    "Directory.CreateDirectory(startupSettings.ContractsPath)",
                    StringComparison.Ordinal));
            Assert.Contains(
                "accountAudit.ManagersPromotedToAdmin > 0", app);
            Assert.Contains("BuildLoadErrorMessage(ex)", app);
            Assert.DoesNotContain(
                "MessageBox.Show(ex.Message, \"إعدادات البرنامج\"",
                app);
        }
    }
}
