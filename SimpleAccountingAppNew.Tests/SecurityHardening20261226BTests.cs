using System;
using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// رفع الأمان (2026-12-26): تشفير نسخ الشركة الجديدة
    /// افتراضيًا، تضييق أعمدة/مخطط/هوية SQL المساعد، صلاحيات
    /// كيانات حساسة عند الحفظ، ترميز تجزئة تدقيق v2 مع قبول
    /// القديم، وحالة توقيع تحديثات صريحة. بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class SecurityHardening20261226BTests
    {
        // ---------- AI SQL ----------

        [Theory]
        [InlineData("EvidenceBytes")]
        [InlineData("DocumentPdfBytes")]
        [InlineData("PdfBytes")]
        [InlineData("DrawingFilePath")]
        [InlineData("DocumentNumber")]
        [InlineData("SyncId")]
        [InlineData("Content")]
        public void AiGuard_BlobPathDocumentAndSyncColumnsSensitive(
            string column)
        {
            Assert.True(AiSensitiveDataGuard.IsSensitiveColumnForRole(
                column, UserRole.Admin));
        }

        [Fact]
        public void AiGuard_AttachedSchemaRejected_MainAllowed()
        {
            Assert.True(AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                "SELECT Name FROM other.Clients", UserRole.Admin,
                out _));
            Assert.False(AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                "SELECT Name FROM main.Clients", UserRole.Admin,
                out _));
            Assert.True(AiSensitiveDataGuard.SqlReferencesSensitiveForRole(
                "SELECT c.Name FROM Clients c, other.Clients o",
                UserRole.Admin, out _));
        }

        [Theory]
        [InlineData("UPDATE Clients SET Id = 9 WHERE Id = 1")]
        [InlineData("UPDATE Clients SET Name = 'x', rowid = 9 WHERE Id = 1")]
        [InlineData("INSERT INTO Clients (Id, Name) VALUES (9, 'x')")]
        [InlineData("INSERT INTO Clients VALUES (9, 'x')")]
        public void AiWrite_IdentityColumnsNeverWritten(string sql)
        {
            Assert.False(GeminiAIService.IsSafeNonQuery(sql, out _));
        }

        [Fact]
        public void AiWrite_OrdinaryUpdateStillAllowed()
        {
            Assert.True(GeminiAIService.IsSafeNonQuery(
                "UPDATE Clients SET Name = 'x' WHERE Id = 1", out _));
        }

        // ---------- تدقيق التجزئة v2 ----------

        [Fact]
        public void AuditHash_V2HasNoFieldBoundaryAmbiguity()
        {
            // الترميز القديم كان يطابق هذين؛ v2 يميزهما
            Assert.Equal(
                AuditHashChain.ComputeLegacy("a\u001fb", "c"),
                AuditHashChain.ComputeLegacy("a", "b\u001fc"));
            Assert.NotEqual(
                AuditHashChain.Compute("D", "a\u001fb", "c"),
                AuditHashChain.Compute("D", "a", "b\u001fc"));
            // null مميز عن النص الفارغ، والنطاق يفصل السلاسل
            Assert.NotEqual(
                AuditHashChain.Compute("D", (string?)null),
                AuditHashChain.Compute("D", string.Empty));
            Assert.NotEqual(
                AuditHashChain.Compute("D1", "x"),
                AuditHashChain.Compute("D2", "x"));
        }

        [Fact]
        public void AuditHash_LegacyEntriesStillVerify()
        {
            string legacy = AuditHashChain.ComputeLegacy("p", "x");
            Assert.True(AuditHashChain.Matches(legacy, "D", "p", "x"));
            Assert.False(AuditHashChain.Matches(legacy, "D", "p", "y"));
        }

        [Fact]
        public void AiWriteAuditHash_CoversChainFields()
        {
            var entry = new AiWriteAuditEntry
            {
                Id = "abc", Sequence = 2, PrevHash = "prev",
                Username = "u", Role = "Admin",
                Operation = "UPDATE", Sql = "UPDATE Clients SET Name='x'",
                Outcome = "Started",
            };
            entry.Hash = GeminiAIService.ComputeAiWriteAuditHash(entry);
            Assert.True(GeminiAIService.AiWriteAuditHashMatches(entry));
            entry.Sql += " ";
            Assert.False(GeminiAIService.AiWriteAuditHashMatches(entry));
        }

        // ---------- حالة توقيع التحديثات ----------

        [Fact]
        public void UpdateSigning_ProductionNotArmedAndSaidPlainly()
        {
            Assert.Empty(UpdateSignature.ProductionRootKeys);
            Assert.Equal(UpdateSignature.SigningState.NotArmed,
                UpdateSignature.ProductionState);
            Assert.Contains("غير مفعَّل بعد",
                UpdateSignature.ProductionStatusText);
            Assert.Contains("لا هوية ناشره",
                UpdateSignature.ProductionStatusText);
        }

        // ---------- صلاحيات الكيانات الحساسة عند الحفظ ----------

        private static AppDbContext SyntheticContext(string dir)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(dir, "synthetic.db")};Pooling=False")
                .Options;
            var ctx = new AppDbContext(options);
            ctx.Database.EnsureCreated();
            return ctx;
        }

        [Fact]
        public void SaveGuard_AccountantCannotTouchSensitiveEntities()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                $"perm-entity-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            var previous = CurrentUser.LoggedInUser;
            try
            {
                // المحاسب يملك Create/Edit العامين؛ الكيانات
                // الحساسة تطلب صلاحيتها الخاصة فوقهما
                CurrentUser.LoggedInUser = new User
                {
                    Id = 99, Username = "test",
                    Role = UserRole.Accountant,
                };
                using var ctx = SyntheticContext(dir);

                ctx.Users.Add(new User { Username = "x" });
                var ex = Assert.Throws<PermissionDeniedException>(
                    () => ctx.SaveChanges());
                Assert.Equal(AppPermission.ManageUsers, ex.Permission);
                ctx.ChangeTracker.Clear();

                ctx.Partners.Add(new Partner { Name = "شريك" });
                ex = Assert.Throws<PermissionDeniedException>(
                    () => ctx.SaveChanges());
                Assert.Equal(AppPermission.ManagePartners, ex.Permission);
                ctx.ChangeTracker.Clear();

                ctx.Employees.Add(new Employee { Name = "موظف" });
                ex = Assert.Throws<PermissionDeniedException>(
                    () => ctx.SaveChanges());
                Assert.Equal(AppPermission.ManageEmployees, ex.Permission);
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        // ---------- تشفير نسخ الشركة الجديدة ----------

        private sealed class FakeSettings : ICompanyDatabaseSettings
        {
            public AppSettings Settings { get; } = new();
            public bool TrySaveSettings(out string? error)
            {
                error = null;
                return true;
            }
        }

        [Fact]
        public void NewCompany_StartsWithBackupEncryptionOn()
        {
            string root = Path.Combine(Path.GetTempPath(),
                "triplea-sec-company-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var registry = new CompanyProfileRegistry(
                    Path.Combine(root, "company-profiles.json"));
                var settings = new FakeSettings();
                var workspace = new CompanyWorkspaceService(
                    registry, settings,
                    liveDatabasePath: () => settings.Settings.DatabasePath);

                CompanyProfile created = workspace.CreateCompany(
                    "شركة أمان", Path.Combine(root, "SecureOffice"),
                    "secure.admin", "SecurePass123");

                Assert.True(created.BackupEncryptionEnabled);
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(root, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }
    }
}
