using System;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمتا 45/46: أعمدة decimal في Plan4 تخزينها
    /// TEXT مضبوط بدقة (decimal(p,s) المعلن في SQLite ألفته
    /// NUMERIC فيُخزن REAL فعليًا)، وقيود فحصها تقارن
    /// بـCAST AS NUMERIC، والفهارس الفريدة الآمنة موجودة،
    /// وRowVersion يزيد مركزيًا عند نسيان الزيادة اليدوية.
    /// البروفة الكاملة بالـdiffer على ملفات الترحيلات نفسها
    /// في tools/plan4-45-53/harness45-46.
    /// </summary>
    public class Plan4DecimalTextVersionTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<AppDbContext> _options;

        public Plan4DecimalTextVersionTests()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options;
            using var context = new AppDbContext(_options);
            context.Database.EnsureCreated();
            context.Database.ExecuteSqlRaw(
                "PRAGMA foreign_keys=OFF;");
        }

        public void Dispose() => _connection.Dispose();

        [Fact]
        public void Plan4Decimals_AreTextWithPrecision()
        {
            using var context = new AppDbContext(_options);
            var decimals = context.Model.GetEntityTypes()
                .Where(e => (e.GetTableName() ?? "")
                    .StartsWith("Plan4", StringComparison.Ordinal))
                .SelectMany(e => e.GetProperties()
                    .Where(p => p.ClrType == typeof(decimal)
                        || p.ClrType == typeof(decimal?))
                    .Select(p => new
                    {
                        Table = e.GetTableName(),
                        p.Name,
                        Type = p.GetColumnType(),
                        Precision = p.GetPrecision(),
                        Scale = p.GetScale()
                    }))
                .ToList();
            Assert.True(decimals.Count >= 85,
                $"أعمدة decimal قليلة: {decimals.Count}");
            Assert.All(decimals, d =>
            {
                Assert.Equal("TEXT", d.Type);
                Assert.NotNull(d.Precision);
                Assert.NotNull(d.Scale);
            });
        }

        [Fact]
        public void SafeUniqueIndexes_ExistFiltered()
        {
            using var context = new AppDbContext(_options);
            foreach (string name in new[]
            {
                "UX_Plan4OwnersResolutions_Meeting_Number",
                "UX_Plan4OwnersFundOpeningRecords_Root",
                "UX_Plan4OwnersFundOpeningRecords_Supersedes"
            })
            {
                var index = context.Model.GetEntityTypes()
                    .SelectMany(e => e.GetIndexes())
                    .Single(i => i.GetDatabaseName() == name);
                Assert.True(index.IsUnique, name);
                Assert.NotNull(index.GetFilter());
            }
        }

        [Fact]
        public void LargeDecimal_StoredAsExactText_AndCheckPasses()
        {
            using var context = new AppDbContext(_options);
            context.Add(new GlJournalLineEntity
            {
                EntryId = 1,
                AccountId = 1,
                LineNumber = 1,
                Debit = 123456789012345.67m,
                Credit = 0m
            });
            // قيد الجانب الواحد يقارن CAST AS NUMERIC فلا
            // ينكسر على الصفر النصي "0.00".
            context.SaveChanges();
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                "SELECT typeof(Debit) || ':' || Debit " +
                "FROM Plan4GlJournalLines";
            Assert.Equal("text:123456789012345.67",
                cmd.ExecuteScalar());
        }

        [Fact]
        public void RowVersion_BumpsCentrally_WithoutDoublingManual()
        {
            using var context = new AppDbContext(_options);
            var account = new GlAccountEntity
            {
                CompanyId = 1,
                Code = "1000",
                NameAr = "وهمي",
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            context.Add(account);
            context.SaveChanges();

            account.NameAr = "وهمي 2";
            context.SaveChanges();
            Assert.Equal(1, account.RowVersion);

            account.NameAr = "وهمي 3";
            account.RowVersion++;
            context.SaveChanges();
            Assert.Equal(2, account.RowVersion);
        }

        [Fact]
        public void RowVersionBump_IgnoresAddedAndUnchanged()
        {
            using var context = new AppDbContext(_options);
            var account = new GlAccountEntity
            {
                CompanyId = 1,
                Code = "2000",
                NameAr = "وهمي",
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            context.Add(account);
            Assert.Equal(0, RowVersionBump.BumpModified(context));
            context.SaveChanges();
            Assert.Equal(0,
                RowVersionBump.BumpModified(context));
        }
    }
}
