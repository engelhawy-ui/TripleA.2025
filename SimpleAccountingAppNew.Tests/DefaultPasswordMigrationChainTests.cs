using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// سلسلة ترحيلات إعادة تعيين كلمات المرور لقيم ثابتة معروفة
    /// (UpdateAdminPasswordHash ثم UpdateUserPasswords /
    /// ForceUpdatePasswordsTo123 / UpdateAdminToAdmin123 /
    /// UpdatePasswordToAdmin) وزرع المستخدمين في InitialCreate:
    /// حُيّدت أجسامها وأُزيل الزرع مع بقاء معرّفات الترحيلات كما
    /// هي، فلا تُكسر قاعدة طبّقتها (EF يطابق السجل بالمعرّف
    /// فقط)، ولا تُدمَّر كلمة مرور مختارة عند ترقية قاعدة لم
    /// تطبّق السلسلة بعد، وتبدأ القاعدة الجديدة بلا مستخدمين
    /// حتى ينشئ صاحب البرنامج مدير أول تشغيل بكلمة يختارها.
    /// قاعدة طبّقت السلسلة تاريخيًا وما زال فيها هاش افتراضي
    /// معروف يبطله DefaultAccountGuard عند بدء التشغيل.
    /// لا قيم سرية هنا: الهاش التاريخي يُقرأ وقت التشغيل من
    /// ملف Designer قديم إن وُجدت شجرة المصدر.
    /// </summary>
    [Collection("PermissionService")]
    public class DefaultPasswordMigrationChainTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-default-password-chain-" + Guid.NewGuid().ToString("N"));

        public DefaultPasswordMigrationChainTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            return new AppDbContext(options);
        }

        private static string? FindMigrationsDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "Migrations");
                if (Directory.Exists(candidate)
                    && File.Exists(Path.Combine(candidate,
                        "20261025070741_UpdatePasswordToAdmin.cs")))
                    return candidate;
                dir = dir.Parent;
            }
            return null;
        }

        // هاش افتراضي تاريخي من HasData في Designer قديم (قيمة
        // موجودة أصلًا في التاريخ، لا تُنسخ هنا).
        private static string? ReadHistoricalSeededHash()
        {
            string? migrations = FindMigrationsDir();
            if (migrations == null) return null;
            string designer = Path.Combine(migrations,
                "20261214190000_AddClientProjectReportFields.Designer.cs");
            if (!File.Exists(designer)) return null;
            var match = Regex.Match(
                File.ReadAllText(designer), "\"(v2:[^\"]+)\"");
            return match.Success ? match.Groups[1].Value : null;
        }

        [Fact]
        public void FreshDatabase_MigratesWithNoUsers_ThenChosenFirstRunAdmin()
        {
            using var context = NewContext("fresh.db");
            context.Database.Migrate();

            Assert.Empty(context.Database.GetPendingMigrations());
            // لا حساب مزروع معروف كلمة المرور ينتظر تدقيقًا لاحقًا:
            // القاعدة الجديدة فارغة من المستخدمين فور الترحيل.
            Assert.Empty(context.Users.ToList());

            var result = FirstRunAdminService.ApplyFirstRunAdmin(
                context, "office.owner",
                PasswordHasher.HashPassword("Owner-Chosen-42"));
            Assert.Equal(FirstRunAdminResult.Created, result);

            var admin = Assert.Single(context.Users.ToList());
            Assert.Equal("office.owner", admin.Username);
            Assert.Equal(UserRole.Admin, admin.Role);
            Assert.True(admin.IsActive);
            Assert.False(admin.MustChangePassword);
            Assert.True(PasswordHasher.VerifyPassword(
                "Owner-Chosen-42", admin.PasswordHash));
            Assert.False(DefaultAccountGuard.IsKnownDefaultHash(
                admin.PasswordHash));
        }

        [Fact]
        public void ExistingDatabase_BeforeChain_UpgradePreservesUsernamesAndChosenPasswords()
        {
            using var context = NewContext("existing.db");
            var migrator = context.GetService<IMigrator>();

            // قاعدة موجودة قبل أول ترحيل في سلسلة إعادة التعيين
            // مباشرة (UpdateAdminPasswordHash)، فيها حسابات غيّر
            // أصحابها كلمات مرورهم أصلًا، فتمر الترقية بالسلسلة
            // كلها (فبراير ثم أكتوبر). Id=1 ليس اسمه admin ويوجد
            // مستخدم آخر بهذا الاسم: السلسلة القديمة كانت ستعيد
            // تسمية Id=1 (تصادم فهرس فريد أو تدمير هوية) وتعيد
            // تعيين كلمات المرور الثلاث.
            migrator.Migrate("20260209133539_CreateNewContractsTables");
            string ownerHash = PasswordHasher.HashPassword("Owner-Chosen-42");
            string adminHash = PasswordHasher.HashPassword("Admin-Chosen-42");
            string viewerHash = PasswordHasher.HashPassword("Viewer-Chosen-42");
            context.Database.ExecuteSqlRaw(
                "INSERT INTO Users (Id, EmployeeId, PasswordHash, Role, Username) VALUES " +
                "(1, NULL, {0}, 0, 'owner.one'), " +
                "(2, NULL, {1}, 2, 'admin'), " +
                "(3, NULL, {2}, 4, 'accountant')",
                ownerHash, adminHash, viewerHash);

            migrator.Migrate();

            Assert.Empty(context.Database.GetPendingMigrations());
            var users = context.Users.AsNoTracking()
                .OrderBy(u => u.Id).ToList();
            Assert.Equal(3, users.Count);
            Assert.Equal("owner.one", users[0].Username);
            Assert.Equal(ownerHash, users[0].PasswordHash);
            Assert.Equal("admin", users[1].Username);
            Assert.Equal(adminHash, users[1].PasswordHash);
            Assert.Equal("accountant", users[2].Username);
            Assert.Equal(viewerHash, users[2].PasswordHash);
            Assert.All(users, u =>
            {
                Assert.True(u.IsActive);
                Assert.False(u.MustChangePassword);
                Assert.False(
                    DefaultAccountGuard.IsKnownDefaultHash(u.PasswordHash));
            });
        }

        [Fact]
        public void AlreadyAppliedDefaultHashes_AreDisabledByGuardWhenUsableManagerExists()
        {
            // قاعدة طبّقت السلسلة تاريخيًا وبقيت حساباتها على
            // الهاش الافتراضي المعروف، مع مدير بكلمة خاصة:
            // التدقيق عند بدء التشغيل يعطّل الافتراضيين كلهم.
            string? seededHash = ReadHistoricalSeededHash();
            if (seededHash == null) return; // شجرة المصدر غير متاحة
            Assert.True(DefaultAccountGuard.IsKnownDefaultHash(seededHash));

            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(connection).Options);
            context.Database.EnsureCreated();
            context.Users.AddRange(
                new User
                {
                    Username = "office.owner", Role = UserRole.Admin,
                    PasswordHash = PasswordHasher.HashPassword("Owner-Chosen-42"),
                    IsActive = true,
                },
                new User
                {
                    Username = "admin", Role = UserRole.Admin,
                    PasswordHash = seededHash, IsActive = true,
                },
                new User
                {
                    Username = "accountant", Role = UserRole.Accountant,
                    PasswordHash = seededHash, IsActive = true,
                },
                new User
                {
                    Username = "viewer", Role = UserRole.Viewer,
                    PasswordHash = seededHash, IsActive = true,
                });
            context.SaveChanges();

            var result = DefaultAccountGuard.AuditAndSecure(context);

            Assert.Equal(3, result.DefaultAccountsFound);
            Assert.Equal(3, result.DisabledNow);
            Assert.False(result.SoleDefaultAdminKeptForRecovery);
            Assert.All(
                context.Users.Where(u => u.Username != "office.owner"),
                u =>
                {
                    Assert.False(u.IsActive);
                    Assert.True(u.MustChangePassword);
                });
            Assert.True(context.Users
                .Single(u => u.Username == "office.owner").IsActive);
        }

        [Fact]
        public void SoleDefaultAdminWithRealUsers_KeptOnlyWithForcedChange()
        {
            // لا مدير صالح غير الافتراضي: يُترك وحده مفعَّلًا مع
            // فرض التغيير عند الدخول حتى لا يُقفل صاحب البرنامج
            // خارجًا، وتُعطَّل بقية الافتراضيين. هذا هو المسار
            // المتبقي الوحيد لكلمة معروفة، ومقيّد بتغيير فوري.
            string? seededHash = ReadHistoricalSeededHash();
            if (seededHash == null) return;

            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(connection).Options);
            context.Database.EnsureCreated();
            context.Users.AddRange(
                new User
                {
                    Username = "admin", Role = UserRole.Admin,
                    PasswordHash = seededHash, IsActive = true,
                },
                new User
                {
                    Username = "viewer", Role = UserRole.Viewer,
                    PasswordHash = seededHash, IsActive = true,
                },
                new User
                {
                    Username = "real.viewer", Role = UserRole.Viewer,
                    PasswordHash = PasswordHasher.HashPassword("Viewer-Chosen-42"),
                    IsActive = true,
                });
            context.SaveChanges();

            var result = DefaultAccountGuard.AuditAndSecure(context);

            Assert.True(result.SoleDefaultAdminKeptForRecovery);
            var admin = context.Users.Single(u => u.Username == "admin");
            Assert.True(admin.IsActive);
            Assert.True(admin.MustChangePassword);
            Assert.True(DefaultAccountGuard.MustForcePasswordChange(admin));
            Assert.False(context.Users
                .Single(u => u.Username == "viewer").IsActive);
            Assert.True(context.Users
                .Single(u => u.Username == "real.viewer").IsActive);
        }

        [Fact]
        public void FirstRunAdmin_RejectsKnownDefaultHash()
        {
            string? seededHash = ReadHistoricalSeededHash();
            if (seededHash == null) return;

            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var context = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(connection).Options);
            context.Database.EnsureCreated();

            var result = FirstRunAdminService.ApplyFirstRunAdmin(
                context, "office.owner", seededHash);

            Assert.Equal(FirstRunAdminResult.InvalidPasswordHash, result);
            Assert.Empty(context.Users.ToList());
        }

        [Fact]
        public void MigrationBodies_DoNotSetPasswordHashLiterals_AndChainIdsPreserved()
        {
            string? migrations = FindMigrationsDir();
            if (migrations == null) return; // شجرة المصدر غير متاحة

            // أجسام الترحيلات المنفَّذة (لا Designer/اللقطة، وهي
            // بيانات نموذج هدف تاريخية لا تُنفَّذ عند Migrate):
            // لا هاش كلمة مرور حرفي، ولا إعادة تعيين SQL، ولا
            // زرع InsertData لجدول Users.
            foreach (string file in Directory.GetFiles(migrations, "*.cs"))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".Designer.cs", StringComparison.Ordinal)
                    || name == "AppDbContextModelSnapshot.cs")
                    continue;
                string text = File.ReadAllText(file);
                Assert.False(text.Contains("v2:600000"),
                    $"{name}: هاش كلمة مرور ثابت في جسم ترحيل منفَّذ");
                Assert.False(
                    Regex.IsMatch(text, @"UPDATE\s+Users\s+SET[^""]*PasswordHash"),
                    $"{name}: إعادة تعيين كلمة مرور بـ SQL");
                Assert.False(
                    Regex.IsMatch(text,
                        @"InsertData\(\s*table:\s*""Users"""),
                    $"{name}: زرع حسابات مستخدمين");
            }

            // معرّفات السلسلة المحيَّدة باقية كما هي في Designer
            // حتى تطابق سجل قواعد طبّقتها ولا يُعاد تشغيلها.
            string[] chainIds =
            {
                "20260209150149_UpdateAdminPasswordHash",
                "20261025065754_UpdateUserPasswords",
                "20261025070049_UpdateAllPasswordsTo123",
                "20261025070426_ForceUpdatePasswordsTo123",
                "20261025070515_UpdateAdminToAdmin123",
                "20261025070741_UpdatePasswordToAdmin",
            };
            foreach (string id in chainIds)
            {
                string designer = Path.Combine(migrations, id + ".Designer.cs");
                Assert.True(File.Exists(designer), $"{id}: Designer مفقود");
                Assert.Contains($"[Migration(\"{id}\")]",
                    File.ReadAllText(designer));
                Assert.True(File.Exists(Path.Combine(migrations, id + ".cs")),
                    $"{id}: جسم الترحيل مفقود");
            }
        }
    }
}
