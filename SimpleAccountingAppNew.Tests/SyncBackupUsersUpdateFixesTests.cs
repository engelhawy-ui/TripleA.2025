using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات مزامنة/نسخ/مستخدمين/تحديث: قطع Drive والمصالحة
    /// تحت بوابة برفض انشغال، منع تزامن نسخ/استعادة، فشل فحص
    /// التحديث لا «محدّث»، صلاحية ToggleActive، تدوير بصيغ
    /// زمنية صارمة فقط، استخراج شامل بسقف حجم/بيان قبل كتابة،
    /// إعدادات نسخ بتحقق وتراجع ومسار إغلاق موحد، تنزيل تحديث
    /// بسقف بث، حدود هاش، اسم مستخدم موحد، نسخ وسيط يشمل
    /// .zip، وسلاسل اتصال SQLite بالبانِي.
    /// </summary>
    [Collection("PermissionService")]
    public class SyncBackupUsersUpdateFixesTests : IDisposable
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
        private readonly string _dir;

        public SyncBackupUsersUpdateFixesTests()
        {
            _dir = Path.Combine(Path.GetTempPath(),
                "TripleA_SyncBackupUsersTests_" + Guid.NewGuid().ToString("N"));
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
                SqliteConnectionStrings.ReadWriteNoPooling(path));
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE T (V TEXT); INSERT INTO T VALUES ($v);";
            command.Parameters.AddWithValue("$v", marker);
            command.ExecuteNonQuery();
        }

        // ---------- تدوير بصيغ زمنية صارمة فقط ----------

        [Theory]
        [InlineData("AutoBackup_20261220_120000.db", true)]
        [InlineData("AutoBackup_99999999_999999.db", false)]
        [InlineData("AutoBackup_20260230_120000.db", false)]
        [InlineData("AutoBackup_20261220_246000.db", false)]
        [InlineData("AutoBackup_ملاحظات.db", false)]
        [InlineData("ExitBackup_نسختي.db", false)]
        [InlineData("DailyBackup_20261301.db", false)]
        [InlineData("DailyBackup_20261220.db", true)]
        [InlineData("FullAutoBackup_20261220_120000.zip", true)]
        [InlineData("FullAutoBackup_20261220_120000.zip.enc", true)]
        [InlineData("autobackup_20261220_120000.db", false)]
        public void AutomaticBackupName_StrictValidTimestampOnly(
            string name, bool expected) =>
            Assert.Equal(expected,
                BackupFileStore.IsAutomaticBackupFileName(name));

        [Fact]
        public void CleanupPattern_NeverDeletesUserNamedOrInvalidDateFiles()
        {
            string[] keep =
            {
                "AutoBackup_ملاحظات.db",
                "AutoBackup_99999999_999999.db",
                "AutoBackup_20260230_120000.db",
            };
            foreach (string name in keep)
                File.WriteAllText(P(name), "x");
            File.WriteAllText(P("AutoBackup_20261220_120000.db"), "x");
            File.WriteAllText(P("AutoBackup_20261219_120000.db"), "x");

            int deleted = BackupFileStore.CleanupPattern(
                _dir, BackupFileStore.AutoPrefix, keep: 1);

            Assert.Equal(1, deleted);
            foreach (string name in keep)
                Assert.True(File.Exists(P(name)), name);
        }

        [Fact]
        public void CleanupExitBackups_StrictNamesOnly()
        {
            File.WriteAllText(P("ExitBackup_يدوية.db"), "x");
            File.WriteAllText(P("ExitBackup_20261220_120000.db"), "x");
            File.WriteAllText(P("ExitBackup_20261219_120000.db"), "x");

            int deleted = BackupFileStore.CleanupExitBackups(_dir, keep: 1);

            Assert.Equal(1, deleted);
            Assert.True(File.Exists(P("ExitBackup_يدوية.db")));
        }

        // ---------- حدود الهاش ----------

        [Fact]
        public void VerifyPassword_OutOfBoundsHashNeverVerifies()
        {
            string salt16 = Convert.ToBase64String(new byte[16]);
            string key32 = Convert.ToBase64String(new byte[32]);
            // مفتاح فارغ: كان يقبل أي كلمة سر
            Assert.False(PasswordHasher.VerifyPassword(
                "anything", $"v2:600000:{salt16}:"));
            // مفتاح قصير
            Assert.False(PasswordHasher.VerifyPassword(
                "anything",
                $"v2:600000:{salt16}:{Convert.ToBase64String(new byte[4])}"));
            // ملح قصير
            Assert.False(PasswordHasher.VerifyPassword(
                "anything",
                $"v2:600000:{Convert.ToBase64String(new byte[2])}:{key32}"));
            // جولات فلكية: رفض فوري لا تعليق
            Assert.False(PasswordHasher.VerifyPassword(
                "anything", $"v2:{int.MaxValue}:{salt16}:{key32}"));
            Assert.False(PasswordHasher.VerifyPassword(
                "anything",
                $"v2:{PasswordHasher.MaxIterations + 1}:{salt16}:{key32}"));
        }

        [Fact]
        public void VerifyPassword_ValidHashStillVerifies()
        {
            string hash = PasswordHasher.HashPassword("correct horse");
            Assert.True(PasswordHasher.VerifyPassword("correct horse", hash));
            Assert.False(PasswordHasher.VerifyPassword("wrong horse", hash));
        }

        // ---------- اسم مستخدم موحد ----------

        [Fact]
        public void UsernameRules_OneNormalizationAndValidity()
        {
            Assert.True(UsernameRules.Equals(" Ahmed ", "ahmed"));
            Assert.True(UsernameRules.Equals("AHMED", "ahmed"));
            Assert.False(UsernameRules.Equals("ahmed", "ahmed2"));
            Assert.Equal("ahmed", UsernameRules.Normalize("  ahmed "));
            Assert.True(UsernameRules.IsValidNew("ahmed"));
            Assert.False(UsernameRules.IsValidNew("ab"));
            Assert.False(UsernameRules.IsValidNew("ah med"));
            Assert.False(UsernameRules.IsValidNew(new string('a', 51)));
            Assert.False(UsernameRules.IsValidNew(""));
            Assert.False(UsernameRules.IsValidNew(null));
        }

        [Fact]
        public void UsernameWiring_LoginManagementFirstRunShareRules()
        {
            string login = Read("LoginPage.xaml.cs");
            Assert.Contains("UsernameRules.Equals(u.Username, username)", login);
            Assert.Contains("App.CurrentUsername = user.Username", login);
            string management = Read("UserManagementPage.xaml.cs");
            Assert.Contains("UsernameRules.IsValidNew(username)", management);
            string firstRun = Read("Services", "FirstRunAdminService.cs");
            Assert.Contains("UsernameRules.IsValidNew(name)", firstRun);
            string limiter = Read("Services", "LoginAttemptLimiter.cs");
            Assert.Contains("UsernameRules.Key(username)", limiter);
        }

        // ---------- ToggleActive صلاحية ----------

        [Fact]
        public void ToggleActive_RequiresManageUsersPermission()
        {
            string management = Read("UserManagementPage.xaml.cs");
            int toggle = management.IndexOf(
                "ToggleActiveUser_Click", StringComparison.Ordinal);
            int guard = management.IndexOf(
                "RequireOrWarn(AppPermission.ManageUsers", toggle,
                StringComparison.Ordinal);
            int mutate = management.IndexOf(
                "user.IsActive = false", toggle, StringComparison.Ordinal);
            Assert.True(toggle >= 0 && guard > toggle && guard < mutate,
                "فحص صلاحية ManageUsers يجب أن يسبق تبديل IsActive");
        }

        // ---------- قطع Drive ومصالحة تحت بوابة ----------

        [Fact]
        public void DisconnectAndReconcile_UnderSyncGateBusyReject()
        {
            // الخدمة مفككة partials (معمارية كاتب 1): النص الكامل
            // هو مجموع ملفاتها، وDisconnectAsync في FirstRun
            // والمصالحة في Restore — قراءة النواة وحدها لا تراهما
            string sync = string.Join("\n", Directory
                .GetFiles(Path.Combine(RepoRoot(), "Services"),
                    "GoogleDriveSyncService*.cs")
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => File.ReadAllText(p)
                    .Replace("\r\n", "\n")));
            Assert.Contains("TryEnterSyncGateBusyReject", sync);
            int disconnect = sync.IndexOf(
                "public async Task DisconnectAsync()", StringComparison.Ordinal);
            int gateAfterDisconnect = sync.IndexOf(
                "TryEnterSyncGateBusyReject()", disconnect,
                StringComparison.Ordinal);
            int revoke = sync.IndexOf(
                "oauth2.googleapis.com/revoke", disconnect,
                StringComparison.Ordinal);
            Assert.True(disconnect >= 0
                        && gateAfterDisconnect > disconnect
                        && gateAfterDisconnect < revoke,
                "قطع الاتصال يدخل البوابة قبل إبطال الرمز وحذف الحالة");

            int reconcile = sync.IndexOf(
                "public static RestoreReconciliationResult ReconcileRestoredDatabaseAsBaseline()",
                StringComparison.Ordinal);
            int gateAfterReconcile = sync.IndexOf(
                "TryEnterSyncGateBusyReject()", reconcile,
                StringComparison.Ordinal);
            int core = sync.IndexOf(
                "ReconcileRestoredAsBaselineCore(", reconcile,
                StringComparison.Ordinal);
            Assert.True(reconcile >= 0
                        && gateAfterReconcile > reconcile
                        && gateAfterReconcile < core,
                "المصالحة تدخل البوابة قبل ختم الجيل");
            Assert.Contains("SyncBusyMessage", sync);
        }

        // ---------- منع تزامن نسخ/استعادة ----------

        [Fact]
        public async Task ConcurrentDirectBackups_SerializedAndValid()
        {
            string live = P("live.db");
            CreateSqlite(live);
            var service = new BackupService(null, P("backups"), live);
            string destination = P("backups", "Backup_20261220_120000.db");

            // عزل التشفير عن إعدادات الجهاز (تثبيت جديد:
            // مفعَّل بلا كلمة سر فيفشل مغلقًا قصدًا)؛ الموضوع
            // هنا تسلسل البوابة وسلامة الناتج.
            bool[] results;
            using (BackupEncryptionPolicy.UseEncryptionForTests(false, null))
            {
                results = await Task.WhenAll(
                    Enumerable.Range(0, 6).Select(_ =>
                        service.CreateDirectBackupAsync(destination)));
            }

            Assert.All(results, Assert.True);
            Assert.True(BackupFileStore.ValidateSqliteFile(
                destination, out string error), error);
            Assert.False(BackupService.IsBackupOperationRunning);
        }

        [Fact]
        public void BackupGate_WrapsCreateAndRestorePaths()
        {
            string service = Read("Services", "BackupService.cs");
            Assert.Contains("WithBackupGateAsync(CreateBackupCoreAsync)", service);
            Assert.Contains("RestoreBackupCoreAsync(backupFilePath, password)", service);
            Assert.Contains("RestoreFullBackupCoreAsync(archivePath, password)", service);
            // الاستدعاء المتداخل يستخدم النواة فلا قفل ذاتي
            Assert.Contains(
                "await RestoreFullBackupCoreAsync(plainPath, password)", service);
        }

        // ---------- نسخ وسيط zip ----------

        [Theory]
        [InlineData("FullBackup_20261220_120000.zip", true)]
        [InlineData("FullBackup_20261220_120000.zip.enc", true)]
        [InlineData("Backup_20261220_120000.db", true)]
        [InlineData("Backup_20261220_120000.db.enc", true)]
        [InlineData("FullBackup_20261220_120000.zip.tmp-abc.zip", false)]
        [InlineData("x.db.plain-abc.db", false)]
        [InlineData("database.db-wal", false)]
        [InlineData("notes.txt", false)]
        public void IntermediateCopy_IncludesPlainZipExcludesTemps(
            string name, bool expected) =>
            Assert.Equal(expected,
                CloudSyncService.IsCopyableBackupFileName(name));

        // ---------- فحص تحديث وتنزيل بسقف ----------

        [Theory]
        [InlineData("v02.18.33", "02.18.32", true)]
        [InlineData("v02.18.32", "02.18.32", false)]
        [InlineData("not-a-version", "02.18.32", null)]
        [InlineData("v02.18.33", "garbage", null)]
        public void IsNewerVersion_UnparseableIsFailureNotUpToDate(
            string latest, string current, bool? expected) =>
            Assert.Equal(expected,
                UpdateService.IsNewerVersion(latest, current));

        [Fact]
        public async Task ReadContentCapped_RejectsOverCap()
        {
            using var content = new ByteArrayContent(new byte[2048]);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                UpdateService.ReadContentCappedAsync(content, maxBytes: 1024));
            using var small = new ByteArrayContent(
                Encoding.UTF8.GetBytes("ok"));
            Assert.Equal("ok",
                await UpdateService.ReadContentCappedAsync(small, 1024));
        }

        [Fact]
        public void UpdateCheckFailure_NeverShownAsUpToDate()
        {
            string settings = Read("SettingsPage.xaml.cs");
            Assert.Contains("CheckForUpdatesDetailedAsync", settings);
            Assert.Contains("UpdateCheckOutcome.Failed", settings);
            string service = Read("Services", "UpdateService.cs");
            Assert.Contains("enum UpdateCheckOutcome", service);
            // سقف بث التنزيل قبل الكتابة وأثناءها
            Assert.Contains("declaredLength > cap", service);
            Assert.Contains("bytesRead + read > cap", service);
        }

        [Fact]
        public void DeltaManifest_TotalSizeCap()
        {
            string sha = new string('a', 64);
            var files = new List<string>
            {
                "{\"path\":\"TRIPLE.A.exe\",\"size\":100,\"sha256\":\"" + sha + "\"}",
                "{\"path\":\"version.json\",\"size\":10,\"sha256\":\"" + sha + "\"}",
            };
            for (int i = 0; i < 20; i++)
                files.Add("{\"path\":\"f" + i + ".dll\",\"size\":"
                          + (512L * 1024 * 1024)
                          + ",\"sha256\":\"" + sha + "\"}");
            string json = "{\"version\":\"02.18.33\",\"deltaAsset\":\""
                          + DeltaUpdate.DeltaAssetNameFor("v02.18.33")
                          + "\",\"files\":[" + string.Join(",", files)
                          + "],\"deltaFiles\":[]}";
            Assert.False(DeltaUpdate.TryParseManifest(
                json, "v02.18.33", out _, out string error));
            Assert.Contains("مجموع أحجام", error);
        }

        // ---------- استخراج شامل بسقف قبل كتابة ----------

        [Fact]
        public void FullRestore_ManifestSizeMismatchRejectedBeforeTouchingTarget()
        {
            string live = P("live.db");
            CreateSqlite(live, "current");
            string source = P("source.db");
            CreateSqlite(source, "restored");
            string archive = P("FullBackup_20261220_120000.zip");
            BackupFileStore.CreateFullBackup(
                source, Array.Empty<BackupFileStore.AttachmentRoot>(), archive);

            // بيان معدّل: حجم قاعدة معلن لا يطابق مدخل الأرشيف
            string tampered = P("tampered.zip");
            using (var input = ZipFile.OpenRead(archive))
            using (var output = ZipFile.Open(tampered, ZipArchiveMode.Create))
            {
                foreach (ZipArchiveEntry entry in input.Entries)
                {
                    ZipArchiveEntry copy = output.CreateEntry(entry.FullName);
                    using Stream from = entry.Open();
                    using Stream to = copy.Open();
                    if (entry.FullName == "manifest.json")
                    {
                        using var reader = new StreamReader(from);
                        string json = reader.ReadToEnd();
                        json = new System.Text.RegularExpressions.Regex(
                                "\"size\":\\s*\\d+")
                            .Replace(json, "\"size\": 999999999", 1);
                        byte[] bytes = Encoding.UTF8.GetBytes(json);
                        to.Write(bytes, 0, bytes.Length);
                    }
                    else
                    {
                        from.CopyTo(to);
                    }
                }
            }

            Assert.Throws<InvalidDataException>(() =>
                BackupFileStore.RestoreFullBackup(
                    tampered, live,
                    Array.Empty<BackupFileStore.AttachmentRoot>(),
                    P("safety")));
            // الحالي لم يُلمس
            using var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadOnlyNoPooling(live));
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT V FROM T;";
            Assert.Equal("current", command.ExecuteScalar());
        }

        [Fact]
        public void FullArchive_OversizedManifestRejected()
        {
            string archive = P("bomb.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = zip.CreateEntry("manifest.json");
                using Stream stream = entry.Open();
                byte[] zeros = new byte[81920];
                long remaining = BackupFileStore.MaxManifestBytes + 1;
                while (remaining > 0)
                {
                    int chunk = (int)Math.Min(zeros.Length, remaining);
                    stream.Write(zeros, 0, chunk);
                    remaining -= chunk;
                }
            }
            Assert.False(BackupFileStore.IsFullBackupArchive(
                archive, out string error));
            Assert.Contains("الحد المسموح", error);
        }

        // ---------- إعدادات نسخ تحقق/تراجع وإغلاق موحد ----------

        [Fact]
        public void BackupSettings_ValidatedAndRolledBack_UnifiedClosePath()
        {
            // إعدادات النسخ انتقلت كلها لصفحة النسخ الاحتياطي
            // (توحيد 2026-12-26): التحقق قبل أي تعديل في
            // الذاكرة، ولقطة تراجع عند فشل كلمة السر أو الحفظ،
            // هناك لا في صفحة الإعدادات.
            string window = Read("Views", "BackupRestoreWindow.xaml.cs");
            Assert.Contains(
                "ValidateFullBackupDestinationBeforeSave", window);
            Assert.Contains("ValidateEncryptionBeforeSave", window);
            int saveAt = window.IndexOf(
                "private bool SaveBackupSettings()",
                StringComparison.Ordinal);
            Assert.True(saveAt >= 0);
            string saveBody = window.Substring(saveAt);
            int validateAt = saveBody.IndexOf(
                "ValidateFullBackupDestinationBeforeSave(",
                StringComparison.Ordinal);
            int snapshotAt = saveBody.IndexOf(
                "var snapshot = (", StringComparison.Ordinal);
            int mutateAt = saveBody.IndexOf(
                "CurrentSettings.FullBackupDestinationPath =",
                StringComparison.Ordinal);
            Assert.True(validateAt >= 0 && snapshotAt > validateAt
                && mutateAt > snapshotAt,
                "التحقق ثم اللقطة ثم التعديل، بهذا الترتيب");
            Assert.Contains("snapshot.FullDestination", saveBody);
            Assert.Contains("snapshot.EncryptionEnabled", saveBody);

            int closing = window.IndexOf(
                "public override void OnHostClosing()", StringComparison.Ordinal);
            string closingBody = window.Substring(closing, 900);
            Assert.DoesNotContain("CreateBackupAsync", closingBody);
            Assert.Contains("TrySaveSettings", window);
            Assert.Contains("_initializing", window);

            string app = Read("App.xaml.cs");
            Assert.Contains("backupService.GetBackupPath()", app);
            Assert.Contains("ExitPrefix", app);
        }

        // ---------- SqliteConnectionStringBuilder ----------

        [Fact]
        public void SqliteConnectionStrings_PathWithSemicolonCannotInjectOptions()
        {
            string evilPath = P("folder;Mode=ReadOnly;Pooling=True", "db.db");
            string cs = SqliteConnectionStrings.ReadWriteNoPooling(evilPath);
            var builder = new SqliteConnectionStringBuilder(cs);
            Assert.Equal(evilPath, builder.DataSource);
            Assert.Equal(SqliteOpenMode.ReadWriteCreate, builder.Mode);
            Assert.False(builder.Pooling);

            string ro = SqliteConnectionStrings.ReadOnlyNoPooling(evilPath);
            var roBuilder = new SqliteConnectionStringBuilder(ro);
            Assert.Equal(evilPath, roBuilder.DataSource);
            Assert.Equal(SqliteOpenMode.ReadOnly, roBuilder.Mode);
        }

        [Fact]
        public void SqliteBackup_PathWithSemicolonWorks()
        {
            string live = P("live.db");
            CreateSqlite(live);
            string destination = P("my;backups", "Backup_20261220_120000.db");
            BackupFileStore.CreateSqliteBackup(live, destination);
            Assert.True(BackupFileStore.ValidateSqliteFile(
                destination, out string error), error);
        }

        [Fact]
        public void NoInterpolatedSqliteConnectionStringsRemain()
        {
            string root = RepoRoot();
            var offenders = Directory
                .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains("SimpleAccountingAppNew.Tests")
                            && !f.Contains(Path.DirectorySeparatorChar + "obj"
                                           + Path.DirectorySeparatorChar)
                            && !f.Contains(Path.DirectorySeparatorChar + "bin"
                                           + Path.DirectorySeparatorChar))
                .Where(f => File.ReadAllText(f).Contains("$\"Data Source="))
                .ToList();
            Assert.True(offenders.Count == 0,
                string.Join("; ", offenders));
        }
    }
}
