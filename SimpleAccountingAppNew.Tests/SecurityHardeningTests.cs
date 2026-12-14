using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات إبطال الحسابات الافتراضية وتشفير كلمة بوابة العميل وحارس
    /// البيانات الحساسة للذكاء الاصطناعي. لا تحتوي أي قيم سرية: الهاش
    /// الافتراضي التاريخي يُقرأ وقت التشغيل من ملف ترحيل قديم إن وُجد.
    /// </summary>
    public class SecurityHardeningTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly AppDbContext _context;

        public SecurityHardeningTests()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection).Options);
            _context.Database.EnsureCreated();
        }

        public void Dispose()
        {
            _context.Dispose();
            _connection.Dispose();
        }

        private User AddUser(string username, UserRole role, string passwordHash,
            bool isActive = true)
        {
            var user = new User
            {
                Username = username,
                Role = role,
                PasswordHash = passwordHash,
                IsActive = isActive,
            };
            _context.Users.Add(user);
            _context.SaveChanges();
            return user;
        }

        // هاش مزروع تاريخي من أول ترحيل (قيمة موجودة أصلاً في التاريخ،
        // لا تُنسخ هنا). null إن لم يُعثر على شجرة المصدر.
        private static string? ReadHistoricalSeededHash()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Migrations",
                    "20250813085150_InitialCreate.cs");
                if (File.Exists(candidate))
                {
                    var text = File.ReadAllText(candidate);
                    var match = Regex.Match(text, "\"(v2:[^\"]+)\"");
                    return match.Success ? match.Groups[1].Value : null;
                }
                dir = dir.Parent;
            }
            return null;
        }

        [Fact]
        public void FreshDatabase_HasNoSeededUsers()
        {
            Assert.Empty(_context.Users.ToList());
        }

        [Fact]
        public void FirstRunAdmin_AppliesChosenUsername()
        {
            var hash = PasswordHasher.HashPassword("Owner-Chosen-42");
            var result = FirstRunAdminService.ApplyFirstRunAdmin(
                _context, "  office.owner  ", hash);

            Assert.Equal(FirstRunAdminResult.Created, result);
            var admin = Assert.Single(_context.Users.ToList());
            Assert.Equal("office.owner", admin.Username);
            Assert.Equal(UserRole.Admin, admin.Role);
            Assert.True(admin.IsActive);
            Assert.False(admin.MustChangePassword);
            Assert.True(PasswordHasher.VerifyPassword("Owner-Chosen-42", admin.PasswordHash));
        }

        [Fact]
        public void FirstRunAdmin_RefusesWhenUsersExist()
        {
            AddUser("existing", UserRole.Admin, PasswordHasher.HashPassword("Existing-42"));
            var result = FirstRunAdminService.ApplyFirstRunAdmin(
                _context, "new.owner", PasswordHasher.HashPassword("New-Owner-42"));
            Assert.Equal(FirstRunAdminResult.AlreadyHasUsers, result);
            Assert.Single(_context.Users.ToList());
        }

        [Theory]
        [InlineData("")]
        [InlineData("ab")]
        [InlineData("has space")]
        public void FirstRunAdmin_RejectsInvalidUsername(string username)
        {
            var result = FirstRunAdminService.ApplyFirstRunAdmin(
                _context, username, PasswordHasher.HashPassword("Owner-Chosen-42"));
            Assert.Equal(FirstRunAdminResult.InvalidUsername, result);
            Assert.Empty(_context.Users.ToList());
        }

        [Fact]
        public void Audit_DisablesDefaultsWhenUsableAdminExists()
        {
            var seededHash = ReadHistoricalSeededHash();
            if (seededHash == null) return; // شجرة المصدر غير متاحة
            Assert.True(DefaultAccountGuard.IsKnownDefaultHash(seededHash));

            AddUser("owner", UserRole.Admin, PasswordHasher.HashPassword("Owner-Chosen-42"));
            var seeded = AddUser("seeded.admin", UserRole.Admin, seededHash);
            var seededViewer = AddUser("seeded.viewer", UserRole.Viewer, seededHash);

            var result = DefaultAccountGuard.AuditAndSecure(_context);

            Assert.Equal(2, result.DefaultAccountsFound);
            Assert.Equal(2, result.DisabledNow);
            Assert.False(result.SoleDefaultAdminKeptForRecovery);
            Assert.False(_context.Users.Find(seeded.Id)!.IsActive);
            Assert.True(_context.Users.Find(seeded.Id)!.MustChangePassword);
            Assert.False(_context.Users.Find(seededViewer.Id)!.IsActive);
            Assert.True(_context.Users.Single(u => u.Username == "owner").IsActive);
        }

        [Fact]
        public void Audit_KeepsSoleDefaultAdminForRecoveryButDisablesOthers()
        {
            var seededHash = ReadHistoricalSeededHash();
            if (seededHash == null) return;

            var seededAdmin = AddUser("seeded.admin", UserRole.Admin, seededHash);
            var seededViewer = AddUser("seeded.viewer", UserRole.Viewer, seededHash);

            var result = DefaultAccountGuard.AuditAndSecure(_context);

            Assert.True(result.SoleDefaultAdminKeptForRecovery);
            var admin = _context.Users.Find(seededAdmin.Id)!;
            Assert.True(admin.IsActive);               // لا قفل لصاحب البرنامج
            Assert.True(admin.MustChangePassword);     // لكن التغيير مفروض
            Assert.True(DefaultAccountGuard.MustForcePasswordChange(admin));
            Assert.False(_context.Users.Find(seededViewer.Id)!.IsActive);

            // بعد تغيير كلمة مرور المدير يُعاد التدقيق فيبقى الوضع آمناً
            admin.PasswordHash = PasswordHasher.HashPassword("Owner-Chosen-42");
            admin.MustChangePassword = false;
            _context.SaveChanges();
            var second = DefaultAccountGuard.AuditAndSecure(_context);
            Assert.Equal(1, second.DefaultAccountsFound);
            Assert.False(_context.Users.Find(seededViewer.Id)!.IsActive);
            Assert.True(_context.Users.Find(seededAdmin.Id)!.IsActive);
        }

        [Fact]
        public void Audit_ForcesChangeForSeededNameWithLegacyHash()
        {
            // هاش بتنسيق قديم (ملح+مفتاح) لحساب مزروع الاسم: لا تعطيل، فرض تغيير
            var legacy = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
            var user = AddUser("accountant", UserRole.Accountant, legacy);
            var other = AddUser("someone", UserRole.Accountant, legacy);

            var result = DefaultAccountGuard.AuditAndSecure(_context);

            Assert.Equal(1, result.LegacySeededForcedChange);
            Assert.True(_context.Users.Find(user.Id)!.MustChangePassword);
            Assert.True(_context.Users.Find(user.Id)!.IsActive);
            Assert.False(_context.Users.Find(other.Id)!.MustChangePassword);
        }

        [Fact]
        public void PasswordHasher_VerifiesIdentityV3Hash()
        {
            // بناء هاش Identity v3 بقيمة اختبارية خاصة بالاختبار
            var salt = RandomNumberGenerator.GetBytes(16);
            using var derive = new Rfc2898DeriveBytes(
                "Identity-Test-42", salt, 100_000, HashAlgorithmName.SHA256);
            var key = derive.GetBytes(32);
            var payload = new byte[13 + salt.Length + key.Length];
            payload[0] = 0x01;
            void WriteBE(int offset, uint value)
            {
                payload[offset] = (byte)(value >> 24);
                payload[offset + 1] = (byte)(value >> 16);
                payload[offset + 2] = (byte)(value >> 8);
                payload[offset + 3] = (byte)value;
            }
            WriteBE(1, 1);        // PRF = SHA256
            WriteBE(5, 100_000);  // iterations
            WriteBE(9, (uint)salt.Length);
            Buffer.BlockCopy(salt, 0, payload, 13, salt.Length);
            Buffer.BlockCopy(key, 0, payload, 13 + salt.Length, key.Length);
            var hash = Convert.ToBase64String(payload);

            Assert.True(PasswordHasher.IsIdentityV3Format(hash));
            Assert.True(PasswordHasher.VerifyPassword("Identity-Test-42", hash));
            Assert.False(PasswordHasher.VerifyPassword("wrong-password", hash));
            Assert.True(PasswordHasher.NeedsRehash(hash));
        }

        [Fact]
        public void ClientSecret_RoundTripsAndMigratesLegacyPlaintext()
        {
            var client = new Client
            {
                ClientCode = "C-99",
                OwnerName = "عميل اختبار",
                UrbanPassword = "portal-secret-42",
            };
            _context.Clients.Add(client);
            _context.SaveChanges();

            int migrated = ClientSecretProtector.MigrateLegacyValues(_context);
            Assert.Equal(1, migrated);

            var stored = _context.Clients.Find(client.ID)!.UrbanPassword;
            Assert.True(ClientSecretProtector.IsProtected(stored));
            Assert.DoesNotContain("portal-secret-42", stored);

            var (value, status) = ClientSecretProtector.Unprotect(_context, stored);
            Assert.Equal(ClientSecretReadStatus.Decrypted, status);
            Assert.Equal("portal-secret-42", value);

            // تكرار الترحيل لا يغيّر شيئاً
            Assert.Equal(0, ClientSecretProtector.MigrateLegacyValues(_context));
        }

        [Fact]
        public void ClientSecret_LegacyAndTamperedValuesAreDistinguished()
        {
            var (legacyValue, legacyStatus) =
                ClientSecretProtector.Unprotect(_context, "plain-old-value");
            Assert.Equal(ClientSecretReadStatus.LegacyPlaintext, legacyStatus);
            Assert.Equal("plain-old-value", legacyValue);

            var protectedValue = ClientSecretProtector.Protect(_context, "portal-secret-42")!;
            var tampered = protectedValue.Substring(0, protectedValue.Length - 4) + "AAAA";
            var (value, status) = ClientSecretProtector.Unprotect(_context, tampered);
            Assert.Equal(ClientSecretReadStatus.Undecryptable, status);
            Assert.Null(value);

            Assert.Null(ClientSecretProtector.Protect(_context, null));
            Assert.Null(ClientSecretProtector.Protect(_context, ""));
        }

        [Fact]
        public void AiGuard_RecognizesSensitiveColumns()
        {
            Assert.True(AiSensitiveDataGuard.IsSensitiveColumn("UrbanPassword"));
            Assert.True(AiSensitiveDataGuard.IsSensitiveColumn("c.IDCardNumber"));
            Assert.True(AiSensitiveDataGuard.IsSensitiveColumn("\"PasswordHash\""));
            Assert.True(AiSensitiveDataGuard.IsSensitiveColumn("الرقم القومي"));
            Assert.False(AiSensitiveDataGuard.IsSensitiveColumn("OwnerName"));
            Assert.False(AiSensitiveDataGuard.IsSensitiveColumn("UrbanUsername"));
        }

        [Theory]
        [InlineData("SELECT UrbanPassword FROM Clients")]
        [InlineData("SELECT c.\"IDCardNumber\" AS x FROM Clients c")]
        [InlineData("SELECT substr(UrbanPassword,1,3) FROM Clients")]
        [InlineData("SELECT * FROM Users")]
        [InlineData("SELECT * FROM _SyncMeta")]
        [InlineData("SELECT name FROM sqlite_master")]
        [InlineData("UPDATE Clients SET UrbanPassword='x' WHERE ID=1")]
        [InlineData("SELECT OwnerName FROM Clients WHERE IDCardNumber='1'")]
        public void AiGuard_RejectsSensitiveSql(string sql)
        {
            Assert.True(AiSensitiveDataGuard.SqlReferencesSensitive(sql, out _));
        }

        [Theory]
        [InlineData("SELECT OwnerName, PhoneNumber FROM Clients")]
        [InlineData("SELECT COUNT(*) FROM Clients WHERE OwnerName LIKE '%password%'")]
        [InlineData("SELECT * FROM Clients")]
        public void AiGuard_AllowsOrdinarySql(string sql)
        {
            // SELECT * يمر من حارس SQL لكن أعمدته الحساسة تُحذف من النتائج
            Assert.False(AiSensitiveDataGuard.SqlReferencesSensitive(sql, out _));
        }

        [Fact]
        public void AiGuard_SanitizesResultTableAndText()
        {
            var table = new DataTable();
            table.Columns.Add("OwnerName");
            table.Columns.Add("UrbanPassword");
            table.Columns.Add("IDCardNumber");
            table.Rows.Add("عميل", "secret", "123");

            var sanitized = AiSensitiveDataGuard.SanitizeTable(table)!;
            Assert.Single(sanitized.Columns.Cast<DataColumn>());
            Assert.Equal("OwnerName", sanitized.Columns[0].ColumnName);

            var text = AiSensitiveDataGuard.SanitizeResultText(
                "OwnerName | UrbanPassword\nعميل | secret");
            Assert.DoesNotContain("secret", text);
            Assert.Contains("عميل", text);
        }
    }
}
