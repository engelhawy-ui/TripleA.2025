using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمة 46: تصنيف تواريخ النموذج كله بلا
    /// غامض، Version Plan4 بتوكن أو إعفاء مصنّف، فجوات
    /// القيود الفريدة مسجلة بنطاقها وبوابتها، وحجز
    /// الترقيم من Plan4NumberSequences بدل Max+1.
    /// بيانات وهمية في ذاكرة فقط.
    /// </summary>
    public class Plan4ModelHygiene46Tests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<AppDbContext> _options;

        public Plan4ModelHygiene46Tests()
        {
            _connection = new SqliteConnection(
                "Data Source=:memory:");
            _connection.Open();
            _options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options;
            using var context = new AppDbContext(_options);
            context.Database.EnsureCreated();
        }

        public void Dispose() => _connection.Dispose();

        private List<ModelPropertyDescriptor> Descriptors(
            AppDbContext context)
        {
            var list = new List<ModelPropertyDescriptor>();
            foreach (var entity in context.Model
                         .GetEntityTypes())
            {
                string table = entity.GetTableName() ?? "";
                var uniqueProps = entity.GetIndexes()
                    .Where(i => i.IsUnique)
                    .SelectMany(i => i.Properties
                        .Select(p => p.Name))
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var property in entity.GetProperties())
                    list.Add(new ModelPropertyDescriptor(
                        table, property.Name,
                        property.ClrType.Name,
                        property.IsConcurrencyToken,
                        uniqueProps.Contains(property.Name)));
            }
            return list;
        }

        [Fact]
        public void WholeModel_DatesClassified_NoAmbiguous()
        {
            using var context = new AppDbContext(_options);
            var summary = ModelHygieneAudit.Summarize(
                Descriptors(context));
            Assert.DoesNotContain(summary.Findings, f =>
                f.Kind == DatePropertyKind.AmbiguousDateTime);
            // أعداد النموذج الحالي (190 جدولًا، منها
            // ReminderTime وقت يوم مصنّف): أي عمود تاريخ
            // جديد يغيّرها قصدًا لا صامتًا. التقرير المولّد
            // docs/PLAN4-46-DATE-CLASSIFICATION-REPORT.md
            // يطابق هذه الأعداد من اللقطة نفسها.
            Assert.Equal(452, summary.Findings.Count);
            Assert.Equal(139, summary.CalendarDates);
            Assert.Equal(251, summary.InstantsUtc);
            Assert.Equal(1, summary.TextDates);
            Assert.Equal(26, summary.Findings.Count(f =>
                f.Kind == DatePropertyKind.InstantLocal));
            Assert.Equal(22, summary.Findings.Count(f =>
                f.Kind
                    == DatePropertyKind.InstantMixedWriters));
            Assert.Equal(8, summary.Findings.Count(f =>
                f.Kind
                    == DatePropertyKind.InstantUnknownWriter));
        }

        [Fact]
        public void PaidOn_IsCalendarDateOnly()
        {
            using var context = new AppDbContext(_options);
            var property = context.Model.GetEntityTypes()
                .Single(e => e.GetTableName()
                    == "Plan4PortalPaymentNotifications")
                .GetProperties()
                .Single(p => p.Name == "PaidOn");
            Assert.Equal(typeof(DateOnly), property.ClrType);
        }

        [Fact]
        public void Plan4Version_TokenOrClassifiedExemption()
        {
            using var context = new AppDbContext(_options);
            var plan4 = context.Model.GetEntityTypes()
                .Where(e => (e.GetTableName() ?? "")
                    .StartsWith("Plan4", StringComparison.Ordinal))
                .ToList();
            var withoutToken = plan4
                .Where(e => !e.GetProperties().Any(p =>
                    p.Name == "RowVersion"
                    && p.IsConcurrencyToken))
                .Select(e => e.GetTableName())
                .OrderBy(t => t, StringComparer.Ordinal)
                .ToList();
            var exemptions = ModelHygieneRegistries
                .VersionExemptions
                .Select(x => x.Table)
                .OrderBy(t => t, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(exemptions, withoutToken);
            Assert.Equal(57, plan4.Sum(e =>
                e.GetProperties().Count(p =>
                    p.Name == "RowVersion"
                    && p.IsConcurrencyToken)));
        }

        [Fact]
        public void UniqueGaps_ExactlyTheRegisteredDecisions()
        {
            using var context = new AppDbContext(_options);
            var summary = ModelHygieneAudit.Summarize(
                Descriptors(context));
            var registered = ModelHygieneRegistries
                .UniqueGapDecisions
                .Select(x => x.Table + "." + x.Property)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(registered,
                summary.UniqueGapCandidates
                    .OrderBy(x => x, StringComparer.Ordinal)
                    .ToList());
        }

        [Fact]
        public async Task Allocator_ReservesFromFloor_NeverReuses()
        {
            using var context = new AppDbContext(_options);
            long first = await NumberSequenceAllocator
                .ReserveAsync(context, 1,
                    "owners-receipt:9", 2026, floor: 41);
            long second = await NumberSequenceAllocator
                .ReserveAsync(context, 1,
                    "owners-receipt:9", 2026, floor: 41);
            Assert.Equal(41, first);
            Assert.Equal(42, second);
            await context.SaveChangesAsync();

            using var next = new AppDbContext(_options);
            long third = await NumberSequenceAllocator
                .ReserveAsync(next, 1,
                    "owners-receipt:9", 2026, floor: 10);
            Assert.Equal(43, third);
            await next.SaveChangesAsync();

            // أرضية أعلى من الصف (أرقام يدوية/مستوردة)
            // ترفع التسلسل فلا يُعاد رقم مستعمل.
            using var raised = new AppDbContext(_options);
            long jumped = await NumberSequenceAllocator
                .ReserveAsync(raised, 1,
                    "owners-receipt:9", 2026, floor: 100);
            Assert.Equal(100, jumped);
        }

        [Fact]
        public async Task Allocator_RacingReserves_SecondSaveConflicts()
        {
            using (var seed = new AppDbContext(_options))
            {
                await NumberSequenceAllocator.ReserveAsync(
                    seed, 0, "legacy:site-project", 0, 1);
                await seed.SaveChangesAsync();
            }
            using var a = new AppDbContext(_options);
            using var b = new AppDbContext(_options);
            long fromA = await NumberSequenceAllocator
                .ReserveAsync(a, 0, "legacy:site-project",
                    0, 1);
            long fromB = await NumberSequenceAllocator
                .ReserveAsync(b, 0, "legacy:site-project",
                    0, 1);
            Assert.Equal(fromA, fromB);
            await a.SaveChangesAsync();
            await Assert.ThrowsAsync<
                DbUpdateConcurrencyException>(
                () => b.SaveChangesAsync());
        }

        [Fact]
        public void SequenceTable_UniqueScopeAndChecks()
        {
            using var context = new AppDbContext(_options);
            var entity = context.GetService<IDesignTimeModel>()
                .Model.GetEntityTypes()
                .Single(e => e.GetTableName()
                    == "Plan4NumberSequences");
            var index = entity.GetIndexes().Single(i =>
                i.GetDatabaseName()
                    == "UX_Plan4NumberSequences_Company_Scope_Year");
            Assert.True(index.IsUnique);
            Assert.Equal(
                new[] { "CompanyId", "Scope", "SequenceYear" },
                index.Properties.Select(p => p.Name).ToArray());
            var checks = entity.GetCheckConstraints()
                .Select(c => c.Name).ToHashSet();
            Assert.Contains(
                "CK_Plan4NumberSequences_NextValue", checks);
            Assert.Contains(
                "CK_Plan4NumberSequences_Year", checks);
        }
    }
}
