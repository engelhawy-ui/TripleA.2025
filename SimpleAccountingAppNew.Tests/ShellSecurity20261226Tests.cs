using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مسار أمان Shell (2026-12-26): «تذكّرني» اسم مستخدم فقط،
    /// فصل Admin عن Manager مع حماية آخر مسؤول صالح وترقية
    /// مدير قاعدة بلا مسؤول، وقائمة سماح سطح SQL الذكاء
    /// الاصطناعي (جداول ودوال)، وتشفير النسخ افتراضيًا
    /// للتثبيت الجديد. بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class ShellSecurity20261226Tests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(
                new[] { RepoRoot() }.Concat(parts).ToArray()));

        [Fact]
        public void AiReadSql_UsesTrulyReadOnlyUnpooledConnection()
        {
            string prompts = Read("Services", "GeminiAIService.Prompts.cs");
            // وضع فتح ReadOnly وبلا تجميع في المخطط والتنفيذ
            // معًا، لا اتصال قراءة/كتابة يحرسه النص وحده
            Assert.Equal(2, prompts.Split(
                "SqliteConnectionStrings.ReadOnlyNoPooling(").Length - 1);
            Assert.DoesNotContain(
                "SqliteConnectionStrings.ForPath(", prompts);
            Assert.Contains("PRAGMA query_only = ON;", prompts);
            Assert.Contains(@"REPLACE\s+INTO", prompts);
        }

        // ---------- تذكّرني: اسم فقط ----------

        [Fact]
        public void RememberMe_SavesUsernameOnly_NeverPassword()
        {
            string login = Read("LoginPage.xaml.cs");
            // لا حفظ ولا قراءة ولا تعبئة لكلمة مرور محفوظة
            Assert.DoesNotContain("ProtectPassword", login);
            Assert.DoesNotContain("UnprotectPassword", login);
            Assert.DoesNotContain("DpapiPrefix", login);
            Assert.DoesNotContain("SetValue(\"Password\"", login);
            Assert.DoesNotContain("GetValue(\"Password\"", login);
            // الحفظ بالاسم وحده، وأي قيمة قديمة تُمسح
            Assert.Contains("SaveRememberedUsername(username)", login);
            Assert.Contains(
                "DeleteValue(\"Password\", throwOnMissingValue: false)",
                login);
            Assert.Contains("UsernameTextBox.Text = username", login);

            string xaml = Read("LoginPage.xaml");
            Assert.Contains("تذكّر اسم المستخدم فقط", xaml);
        }

        // ---------- آخر مسؤول صالح ----------

        private static User MakeUser(
            int id, UserRole role, bool active = true,
            string hash = "خاص-ليس-افتراضيًا") => new User
            {
                Id = id,
                Username = "u" + id,
                Role = role,
                IsActive = active,
                PasswordHash = hash
            };

        [Fact]
        public void LastUsableAdmin_ManagerDoesNotCountAsAdmin()
        {
            var admin = MakeUser(1, UserRole.Admin);
            var manager = MakeUser(2, UserRole.Manager);
            var users = new List<User> { admin, manager };

            // وجود مدير صالح لا يغني عن المسؤول وحده
            Assert.True(DefaultAccountGuard.IsLastUsableAdmin(users, admin));
            Assert.False(DefaultAccountGuard.IsLastUsableAdmin(users, manager));
            // ولا يُقفل المدير بوجود مسؤول صالح
            Assert.False(DefaultAccountGuard.IsLastUsableManager(users, manager));

            var secondAdmin = MakeUser(3, UserRole.Admin);
            users.Add(secondAdmin);
            Assert.False(DefaultAccountGuard.IsLastUsableAdmin(users, admin));

            // مسؤول معطَّل لا يُحسب بديلًا
            secondAdmin.IsActive = false;
            Assert.True(DefaultAccountGuard.IsLastUsableAdmin(users, admin));
            Assert.False(DefaultAccountGuard.IsUsableAdmin(secondAdmin));
        }

        [Fact]
        public void UserManagement_GuardsLastAdminOnDemoteDeleteDisable()
        {
            string page = Read("UserManagementPage.xaml.cs");
            int occurrences = page.Split(
                "IsLastUsableAdmin").Length - 1;
            Assert.True(occurrences >= 3,
                "تخفيض وحذف وتعطيل آخر مسؤول يجب أن تُحرس كلها");
        }

        // ---------- سطح SQL الذكاء الاصطناعي ----------

        [Theory]
        // كتابة/قراءة ملفات الجهاز من داخل SELECT «للقراءة فقط»
        [InlineData("SELECT writefile('x.txt', OwnerName) FROM Clients")]
        [InlineData("SELECT readfile('database.db') FROM Clients")]
        [InlineData("SELECT load_extension('evil') FROM Clients")]
        [InlineData("SELECT \"writefile\"('x', 'y') FROM Clients")]
        // تضخيم ذاكرة وحلقة لا نهائية
        [InlineData("SELECT zeroblob(1000000000) FROM Clients")]
        [InlineData("SELECT printf('%100000000c', 'x') FROM Clients")]
        [InlineData("WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM c) SELECT x FROM c")]
        // بنية داخلية بأي اسم sqlite_
        [InlineData("SELECT * FROM sqlite_sequence")]
        [InlineData("SELECT * FROM sqlite_stat1")]
        // جداول تدقيق/ميتا/مرفقات/تواقيع
        [InlineData("SELECT * FROM AuditEntries")]
        [InlineData("SELECT * FROM AppMetaEntries")]
        [InlineData("SELECT FilePath FROM SiteAttachments")]
        [InlineData("SELECT * FROM WorkflowAttachments")]
        [InlineData("SELECT * FROM SnagReportSignatures")]
        // وكتابة AI لا تتجاوز الحارس نفسه
        [InlineData("UPDATE Clients SET OwnerName = readfile('x') WHERE Id = 1")]
        public void AiGuard_RejectsDangerousSqlSurface(string sql)
        {
            Assert.True(
                AiSensitiveDataGuard.SqlReferencesSensitive(sql, out _),
                sql);
        }

        [Theory]
        [InlineData("SELECT OwnerName, COUNT(*) FROM Clients GROUP BY OwnerName")]
        [InlineData("SELECT ROUND(SUM(Amount), 2) FROM TreasuryTransactions WHERE Date >= date('now', '-30 day')")]
        [InlineData("SELECT Name FROM Clients WHERE Name LIKE '%format%'")]
        public void AiGuard_StillAllowsOrdinaryBusinessSql(string sql)
        {
            Assert.False(
                AiSensitiveDataGuard.SqlReferencesSensitive(sql, out _),
                sql);
        }

        // ---------- قائمة سماح SQL: جداول ودوال ----------

        [Theory]
        // جدول خارج القائمة ولو لم يكن حساسًا بالاسم
        [InlineData("SELECT * FROM NotificationDismissals")]
        [InlineData("SELECT * FROM ClientModelConfigurations")]
        [InlineData("SELECT * FROM SomeFutureTable")]
        // فواصل FROM واقتباس وبادئة مخطط لا تتجاوز القائمة
        [InlineData("SELECT * FROM Clients, NotificationDismissals")]
        [InlineData("SELECT * FROM [SomeFutureTable]")]
        [InlineData("SELECT * FROM main.SomeFutureTable")]
        [InlineData("SELECT * FROM Clients JOIN SomeFutureTable ON 1 = 1")]
        // كتابة لجدول خارج القائمة
        [InlineData("INSERT INTO SomeFutureTable (Name) VALUES ('x')")]
        [InlineData("DELETE FROM SomeFutureTable WHERE Id = 1")]
        // دوال خارج قائمة السماح ولو لم تكن في قائمة الخطر
        [InlineData("SELECT json_extract(Data, '$.x') FROM Clients")]
        [InlineData("SELECT hex(OwnerName) FROM Clients")]
        [InlineData("SELECT quote(OwnerName) FROM Clients")]
        [InlineData("SELECT * FROM pragma_table_info('Clients')")]
        public void AiAllowlist_RejectsOutsideSurface(string sql)
        {
            Assert.True(
                AiSensitiveDataGuard.SqlReferencesSensitive(sql, out _),
                sql);
        }

        [Theory]
        [InlineData("SELECT c.OwnerName, COUNT(*) FROM Clients c LEFT JOIN Transactions t ON t.ClientId = c.Id GROUP BY c.OwnerName")]
        [InlineData("SELECT * FROM Clients, Transactions WHERE Transactions.ClientId = Clients.Id")]
        [InlineData("WITH totals AS (SELECT ClientId, SUM(Amount) AS s FROM Transactions GROUP BY ClientId) SELECT * FROM totals JOIN Clients ON Clients.Id = totals.ClientId")]
        [InlineData("SELECT strftime('%Y-%m', Date), ROUND(SUM(CAST(Amount AS REAL)), 2) FROM TreasuryTransactions GROUP BY 1")]
        [InlineData("INSERT INTO TodoItems (Title) VALUES ('مهمة')")]
        [InlineData("UPDATE TodoItems SET Title = 'x' WHERE Id IN (SELECT Id FROM TodoItems WHERE Id = 1)")]
        [InlineData("SELECT OwnerName FROM main.Clients WHERE EXISTS (SELECT 1 FROM Transactions WHERE Transactions.ClientId = Clients.Id)")]
        public void AiAllowlist_AllowsBusinessSurface(string sql)
        {
            Assert.False(
                AiSensitiveDataGuard.SqlReferencesSensitive(sql, out _),
                sql);
        }

        [Fact]
        public void AiAllowlist_SchemaBuiltFromAllowlistOnly()
        {
            Assert.True(AiSensitiveDataGuard.IsAllowedAiTable("Clients"));
            Assert.False(AiSensitiveDataGuard.IsAllowedAiTable("Users"));
            Assert.False(AiSensitiveDataGuard.IsAllowedAiTable("AuditEntries"));
            Assert.False(AiSensitiveDataGuard.IsAllowedAiTable("BrandNewTable"));
            // لا تقاطع بين قائمتي السماح والحظر
            Assert.Empty(AiSensitiveDataGuard.AllowedAiTables
                .Intersect(AiSensitiveDataGuard.SensitiveTables,
                    StringComparer.OrdinalIgnoreCase));
            // GeminiAIService مفككة partials: التأكيد على مجموع أجزائها
            string gemini = string.Concat(Directory
                .GetFiles(Path.Combine(RepoRoot(), "Services"),
                    "GeminiAIService*.cs")
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(File.ReadAllText));
            Assert.Contains(
                "AiSensitiveDataGuard.IsAllowedAiTable(t)", gemini);
        }

        [Fact]
        public void AiAllowlist_ReadyQuestionsStillPass()
        {
            // أسئلة جاهزة مكتوبة في الكود: كلها داخل قائمة
            // السماح عدا سؤال مصروفات الشهر الذي يمر أصلًا
            // بجدول شركاء محظور قبل هذه القائمة (عيب قائم
            // موثق للمنسق، لا تزيده القائمة سوءًا).
            var blocked = GeminiAIService.ReadyQuestionSql.Values
                .Distinct()
                .Where(sql => AiSensitiveDataGuard
                    .SqlReferencesSensitiveForRole(
                        sql, UserRole.Admin, out _))
                .ToList();
            Assert.All(blocked, sql =>
                Assert.Contains("PartnerCurrentEntries", sql));
            Assert.True(blocked.Count <= 1,
                string.Join("\n", blocked));
        }

        // ---------- ترقية مدير قاعدة بلا مسؤول صالح ----------

        private static AppDbContext NewMemoryContext(
            SqliteConnection connection)
        {
            var context = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(connection).Options);
            context.Database.EnsureCreated();
            return context;
        }

        [Fact]
        public void Audit_ManagerOnlyDatabase_PromotesToAdminOnce()
        {
            using var connection =
                new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = NewMemoryContext(connection);
            context.Users.AddRange(
                new User
                {
                    Username = "office.manager",
                    Role = UserRole.Manager,
                    PasswordHash =
                        PasswordHasher.HashPassword("Manager-Chosen-42"),
                    IsActive = true,
                },
                new User
                {
                    Username = "office.viewer",
                    Role = UserRole.Viewer,
                    PasswordHash =
                        PasswordHasher.HashPassword("Viewer-Chosen-42"),
                    IsActive = true,
                });
            context.SaveChanges();

            var result = DefaultAccountGuard.AuditAndSecure(context);

            Assert.Equal(1, result.ManagersPromotedToAdmin);
            Assert.True(result.NeedsAdminNotice);
            Assert.Contains("رُقّي",
                DefaultAccountGuard.BuildAdminNotice(result));
            Assert.Equal(UserRole.Admin, context.Users
                .Single(u => u.Username == "office.manager").Role);
            Assert.Equal(UserRole.Viewer, context.Users
                .Single(u => u.Username == "office.viewer").Role);

            // مرة واحدة: تدقيق ثانٍ لا يرقّي ولا ينبّه
            var second = DefaultAccountGuard.AuditAndSecure(context);
            Assert.Equal(0, second.ManagersPromotedToAdmin);
        }

        [Fact]
        public void Audit_TwoManagers_PromotesOnlyOldest()
        {
            using var connection =
                new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = NewMemoryContext(connection);
            context.Users.AddRange(
                new User
                {
                    Username = "first.manager",
                    Role = UserRole.Manager,
                    PasswordHash =
                        PasswordHasher.HashPassword("Manager-Chosen-42"),
                    IsActive = true,
                },
                new User
                {
                    Username = "second.manager",
                    Role = UserRole.Manager,
                    PasswordHash =
                        PasswordHasher.HashPassword("Manager-Chosen-43"),
                    IsActive = true,
                });
            context.SaveChanges();

            var result = DefaultAccountGuard.AuditAndSecure(context);

            // فك قفل الإدارة يحتاج مسؤولًا واحدًا: الأقدم
            // وحده يُرقّى والثاني يبقى Manager كما قصد الفصل
            Assert.Equal(1, result.ManagersPromotedToAdmin);
            Assert.Equal(UserRole.Admin, context.Users
                .Single(u => u.Username == "first.manager").Role);
            Assert.Equal(UserRole.Manager, context.Users
                .Single(u => u.Username == "second.manager").Role);
            Assert.Contains("وحده",
                DefaultAccountGuard.BuildAdminNotice(result));
        }

        [Fact]
        public void Audit_UsableAdminExists_ManagerStaysManager()
        {
            using var connection =
                new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = NewMemoryContext(connection);
            context.Users.AddRange(
                new User
                {
                    Username = "office.admin",
                    Role = UserRole.Admin,
                    PasswordHash =
                        PasswordHasher.HashPassword("Admin-Chosen-42"),
                    IsActive = true,
                },
                new User
                {
                    Username = "office.manager",
                    Role = UserRole.Manager,
                    PasswordHash =
                        PasswordHasher.HashPassword("Manager-Chosen-42"),
                    IsActive = true,
                });
            context.SaveChanges();

            var result = DefaultAccountGuard.AuditAndSecure(context);

            Assert.Equal(0, result.ManagersPromotedToAdmin);
            Assert.Equal(UserRole.Manager, context.Users
                .Single(u => u.Username == "office.manager").Role);
            // والفصل نفسه: المدير بلا إدارة مستخدمين/استعادة
            Assert.False(PermissionService.Can(
                UserRole.Manager, AppPermission.ManageUsers));
            Assert.False(PermissionService.Can(
                UserRole.Manager, AppPermission.Restore));
        }

        // ---------- تشفير النسخ افتراضيًا للجديد فقط ----------

        [Fact]
        public void BackupEncryption_DefaultOnForFreshInstallOnly()
        {
            // لا ملف إعدادات أصلًا = تثبيت جديد: مفعَّل افتراضيًا
            var fresh = UnifiedSettingsStore.Merge(
                null, null, out bool freshMigrated);
            Assert.True(freshMigrated);
            Assert.True(fresh.BackupEncryptionEnabled);

            // ملف قائم غاب منه الحقل (أقدم من الميزة): لا قلب
            // صامت لقرار قائم، يبقى معطَّلًا كما كان
            var existing = UnifiedSettingsStore.Merge(
                "{}", null, out _);
            Assert.False(existing.BackupEncryptionEnabled);

            // ملف قديم وحده قائم: كذلك لا قلب
            var legacyOnly = UnifiedSettingsStore.Merge(
                null, "{}", out _);
            Assert.False(legacyOnly.BackupEncryptionEnabled);

            // قرار صريح في ملف قائم يفوز في الاتجاهين
            Assert.True(UnifiedSettingsStore.Merge(
                "{\"BackupEncryptionEnabled\":true}", null, out _)
                .BackupEncryptionEnabled);
            Assert.False(UnifiedSettingsStore.Merge(
                "{\"BackupEncryptionEnabled\":false}", null, out _)
                .BackupEncryptionEnabled);
        }
    }
}
