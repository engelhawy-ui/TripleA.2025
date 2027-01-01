using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.PeriodClose;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 3: حفظ GL عبر DbContext عام على SQLite في
    /// الذاكرة — شجرة/قيود/أسطر/فترات، بلا AppDbContext ولا
    /// Migration ولا بيانات حية. السياق الاختباري يستدعي
    /// ConfigurePlan4GlEntities كما سيفعل أي ربط لاحق.
    /// </summary>
    public class Plan4GlPersistenceTests : IDisposable
    {
        private const long Company = 1;
        private static readonly DateOnly Jan10 = new(2026, 1, 10);
        private static readonly GlDimensions Office =
            new(CostCenterRef: "المكتب");

        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<GlTestDbContext> _options;
        private readonly GlRepository _repository;

        private sealed class GlTestDbContext : DbContext
        {
            public GlTestDbContext(
                DbContextOptions<GlTestDbContext> options)
                : base(options)
            {
            }

            protected override void OnModelCreating(
                ModelBuilder modelBuilder) =>
                modelBuilder.ConfigurePlan4GlEntities();
        }

        public Plan4GlPersistenceTests()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _options = new DbContextOptionsBuilder<GlTestDbContext>()
                .UseSqlite(_connection)
                .Options;
            using (var context = new GlTestDbContext(_options))
                context.Database.EnsureCreated();
            _repository = new GlRepository(
                () => new GlTestDbContext(_options));
        }

        public void Dispose() => _connection.Dispose();

        private Task SaveDefaultChart(long companyId = Company) =>
            _repository.SaveChartAsync(
                companyId, GlChartOfAccounts.DefaultProposedChart());

        private static GlJournalEntry Draft(
            string id, decimal amount = 5_000m) =>
            GlJournalEntry.CreateManual(id, Jan10, "إيجار المكتب", new[]
            {
                GlJournalLine.DebitLine("5102", amount, Office),
                GlJournalLine.CreditLine("1101", amount)
            });

        private static GlJournalEntry Posted(
            GlLedger ledger, string id, decimal amount = 5_000m)
        {
            Assert.True(
                ledger.TryPost(Draft(id, amount), out var posted, out var errors),
                string.Join("؛ ", errors));
            return posted!;
        }

        private static GlLedger NewLedger() =>
            new(GlChartOfAccounts.DefaultProposedChart());

        // ---------- الشجرة ----------

        [Fact]
        public async Task Chart_RoundTrips_Upserts_AndIsolatesCompanies()
        {
            await SaveDefaultChart();

            var loaded = await _repository.LoadChartAsync(Company);
            Assert.NotNull(loaded);
            var customers = loaded!.Find("1103")!;
            Assert.True(customers.IsControl);
            Assert.Equal(GlSubledgerModule.Customers, customers.ControlModule);
            Assert.True(customers.RequiredDimensions
                .HasFlag(GlDimensionRequirement.Client));
            Assert.Equal("11", customers.ParentCode);
            Assert.False(loaded.Find("11")!.IsPostable);
            Assert.Contains(loaded.DescendantsOf("1"),
                a => a.Code == "1103");

            // شركة أخرى لا ترى شجرة الأولى، ولها شجرتها بنفس الأكواد.
            Assert.Null(await _repository.LoadChartAsync(2));
            await SaveDefaultChart(2);
            Assert.NotNull(await _repository.LoadChartAsync(2));

            // إعادة الحفظ Upsert بالكود: تعديل اسم بلا تكرار حساب.
            var renamed = loaded.Accounts
                .Select(a => a.Code == "1101"
                    ? a with { NameAr = "الخزينة الرئيسية" }
                    : a)
                .ToList();
            Assert.True(GlChartOfAccounts.TryCreate(
                renamed, out var chart, out var errors),
                string.Join("؛ ", errors));
            await _repository.SaveChartAsync(Company, chart!);

            var reloaded = await _repository.LoadChartAsync(Company);
            Assert.Equal(loaded.Accounts.Count, reloaded!.Accounts.Count);
            Assert.Equal("الخزينة الرئيسية", reloaded.Find("1101")!.NameAr);
            Assert.Equal("11", reloaded.Find("1101")!.ParentCode);
        }

        // ---------- القيود ----------

        [Fact]
        public async Task PostedEntry_RoundTrips_WithLinesAndDimensions()
        {
            await SaveDefaultChart();
            var ledger = NewLedger();
            var posted = Posted(ledger, "E1");

            var saved = await _repository.SaveEntryAsync(
                Company, posted,
                idempotencyKey: "doc-1", createdByRef: "user-1");
            Assert.True(saved.Id > 0);
            Assert.NotNull(saved.PostedAtUtc);
            Assert.Equal(2, saved.Lines.Count);
            Assert.Equal("5102",
                saved.Lines.OrderBy(l => l.LineNumber).First().Account.Code);

            var loaded = await _repository.LoadEntryAsync(Company, "E1");
            Assert.NotNull(loaded);
            Assert.Equal(GlEntryStatus.Posted, loaded!.Status);
            Assert.Equal("إيجار المكتب", loaded.Description);
            Assert.Equal(5_000m, loaded.TotalDebit);
            Assert.Equal(5_000m, loaded.TotalCredit);
            Assert.Equal("المكتب",
                loaded.Lines[0].EffectiveDimensions.CostCenterRef);

            Assert.Single(await _repository.ListEntriesAsync(
                Company, status: GlEntryStatus.Posted));
            Assert.Empty(await _repository.ListEntriesAsync(
                Company, status: GlEntryStatus.Draft));
            Assert.Empty(await _repository.ListEntriesAsync(
                Company, from: new DateOnly(2026, 2, 1)));
            Assert.Null(await _repository.LoadEntryAsync(2, "E1"));
        }

        [Fact]
        public async Task IdempotencyKey_AndIdenticalResave_DoNotDuplicate()
        {
            await SaveDefaultChart();
            var ledger = NewLedger();
            var first = await _repository.SaveEntryAsync(
                Company, Posted(ledger, "E1"), idempotencyKey: "doc-1");

            // إعادة حفظ المرحّل نفسه بمحتواه: بلا أثر وبنفس المعرّف.
            var again = await _repository.SaveEntryAsync(
                Company, Posted(NewLedger(), "E1"),
                idempotencyKey: "doc-1");
            Assert.Equal(first.Id, again.Id);

            // قيد آخر بنفس مفتاح عدم التكرار يرجع القائم ولا ينشئ.
            var duplicate = await _repository.SaveEntryAsync(
                Company, Posted(ledger, "E2"), idempotencyKey: "doc-1");
            Assert.Equal("E1", duplicate.EntryNumber);
            Assert.Single(await _repository.ListEntriesAsync(Company));
        }

        [Fact]
        public async Task Draft_UpdatesPosts_ThenPostedIsImmutable()
        {
            await SaveDefaultChart();
            await _repository.SaveEntryAsync(Company, Draft("D1"));
            await _repository.SaveEntryAsync(Company, Draft("D1", 6_000m));

            var draft = await _repository.LoadEntryAsync(Company, "D1");
            Assert.Equal(GlEntryStatus.Draft, draft!.Status);
            Assert.Equal(6_000m, draft.TotalDebit);

            await _repository.SaveEntryAsync(Company, Draft("D2"));
            Assert.True(await _repository.DeleteDraftEntryAsync(
                Company, "D2"));
            Assert.Null(await _repository.LoadEntryAsync(Company, "D2"));
            Assert.False(await _repository.DeleteDraftEntryAsync(
                Company, "D2"));

            var ledger = NewLedger();
            Assert.True(ledger.TryPost(
                Draft("D1", 6_000m), out var posted, out var errors),
                string.Join("؛ ", errors));
            await _repository.SaveEntryAsync(Company, posted!);
            Assert.Equal(GlEntryStatus.Posted,
                (await _repository.LoadEntryAsync(Company, "D1"))!.Status);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _repository.SaveEntryAsync(
                    Company, Posted(NewLedger(), "D1", 7_000m)));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _repository.DeleteDraftEntryAsync(Company, "D1"));
            Assert.Equal(6_000m,
                (await _repository.LoadEntryAsync(Company, "D1"))!.TotalDebit);
        }

        [Fact]
        public async Task ReversalPair_RoundTripsLinksAndMirroredLines()
        {
            await SaveDefaultChart();
            var ledger = NewLedger();
            var posted = Posted(ledger, "E1");
            Assert.True(ledger.TryReverse(
                "E1", "R1", new DateOnly(2026, 1, 12), "خطأ مبلغ",
                out var reversal, out var errors),
                string.Join("؛ ", errors));

            await _repository.SaveEntryAsync(Company, posted);
            await _repository.SaveEntryAsync(Company, reversal!);
            await _repository.SaveEntryAsync(Company, ledger.Find("E1")!);

            var loadedReversal =
                await _repository.LoadEntryAsync(Company, "R1");
            Assert.NotNull(loadedReversal);
            Assert.Equal(GlEntrySource.Reversal, loadedReversal!.Source);
            Assert.Equal("E1", loadedReversal.ReversalOfEntryId);
            Assert.Equal("خطأ مبلغ", loadedReversal.ReversalReason);
            Assert.Equal(reversal!.Description, loadedReversal.Description);
            Assert.Equal(GlEntryStatus.Posted, loadedReversal.Status);
            Assert.Equal(5_000m, loadedReversal.Lines
                .Single(l => l.AccountCode == "5102").Credit);
            Assert.Equal("المكتب", loadedReversal.Lines
                .Single(l => l.AccountCode == "5102")
                .EffectiveDimensions.CostCenterRef);

            var loadedOriginal =
                await _repository.LoadEntryAsync(Company, "E1");
            Assert.Equal(GlEntryStatus.Reversed, loadedOriginal!.Status);
            Assert.Equal("R1", loadedOriginal.ReversedByEntryId);
        }

        [Fact]
        public async Task SaveEntry_RejectsUnknownAccountAndTwoSidedDraftLine()
        {
            await SaveDefaultChart();

            var unknown = GlJournalEntry.CreateManual(
                "X1", Jan10, "حساب مجهول", new[]
                {
                    GlJournalLine.DebitLine("9999", 100m),
                    GlJournalLine.CreditLine("1101", 100m)
                });
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => _repository.SaveEntryAsync(Company, unknown));
            Assert.Contains("9999", ex.Message);

            var twoSided = GlJournalEntry.CreateManual(
                "X2", Jan10, "جانبان", new[]
                {
                    new GlJournalLine("5102", 100m, 100m, Office),
                    GlJournalLine.CreditLine("1101", 100m)
                });
            await Assert.ThrowsAsync<ArgumentException>(
                () => _repository.SaveEntryAsync(Company, twoSided));
            Assert.Empty(await _repository.ListEntriesAsync(Company));
        }

        // ---------- الفترات ----------

        [Fact]
        public async Task Period_RoundTrips_AndClosedPeriodBlocksPosting()
        {
            await SaveDefaultChart();
            var saved = await _repository.SavePeriodAsync(
                new GlPeriodEntity
                {
                    CompanyId = Company,
                    Year = 2026,
                    Month = 1,
                    Status = Plan4GlPeriodStatus.Closed,
                    CloseCount = 1,
                    ClosedByRef = "user-1"
                });
            Assert.True(saved.Id > 0);
            Assert.Equal(0, saved.RowVersion);

            var loaded = await _repository.LoadPeriodAsync(
                Company, new Plan4PeriodId(2026, 1));
            Assert.Equal(Plan4GlPeriodStatus.Closed, loaded!.Status);
            Assert.Single(await _repository.ListPeriodsAsync(Company));
            Assert.Null(await _repository.LoadPeriodAsync(
                Company, new Plan4PeriodId(2026, 2)));

            // المسودة تُحفظ في المقفلة، والترحيل ممنوع.
            await _repository.SaveEntryAsync(Company, Draft("E1"));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _repository.SaveEntryAsync(
                    Company, Posted(NewLedger(), "E1")));

            var reopened = await _repository.SavePeriodAsync(
                new GlPeriodEntity
                {
                    CompanyId = Company,
                    Year = 2026,
                    Month = 1,
                    Status = Plan4GlPeriodStatus.Reopened,
                    CloseCount = 1,
                    ReopenCount = 1,
                    LastReopenReason = "قيد متأخر",
                    LastReopenRequestedBy = "user-1",
                    LastReopenApprovedBy = "user-2"
                });
            Assert.Equal(saved.Id, reopened.Id);
            Assert.Equal(1, reopened.RowVersion);
            Assert.Single(await _repository.ListPeriodsAsync(Company));

            await _repository.SaveEntryAsync(
                Company, Posted(NewLedger(), "E1"));
            Assert.Equal(GlEntryStatus.Posted,
                (await _repository.LoadEntryAsync(Company, "E1"))!.Status);
        }

        // ---------- النموذج والتعدادات ----------

        [Fact]
        public void Model_HasPlanTablesIndexesChecksAndDeleteBehaviors()
        {
            using var context = new GlTestDbContext(_options);
            var model = context.GetService<IDesignTimeModel>().Model;
            var tables = model.GetEntityTypes()
                .Select(e => e.GetTableName())
                .ToList();
            Assert.Contains("Plan4GlAccounts", tables);
            Assert.Contains("Plan4GlJournalEntries", tables);
            Assert.Contains("Plan4GlJournalLines", tables);
            Assert.Contains("Plan4GlPeriods", tables);

            var accounts = model.FindEntityType(typeof(GlAccountEntity))!;
            Assert.Contains(accounts.GetIndexes(), i =>
                i.GetDatabaseName() == "UX_Plan4GlAccounts_Company_Code" &&
                i.IsUnique);
            Assert.Contains(accounts.GetCheckConstraints(), c =>
                c.Name == "CK_Plan4GlAccounts_ControlModule");

            var entries = model.FindEntityType(typeof(GlJournalEntryEntity))!;
            Assert.Contains(entries.GetIndexes(), i =>
                i.GetDatabaseName() ==
                    "UX_Plan4GlJournalEntries_Idempotency" && i.IsUnique);
            Assert.Contains(entries.GetCheckConstraints(), c =>
                c.Name == "CK_Plan4GlJournalEntries_ReversedStatus");

            var lines = model.FindEntityType(typeof(GlJournalLineEntity))!;
            Assert.Contains(lines.GetCheckConstraints(), c =>
                c.Name == "CK_Plan4GlJournalLines_OneSide");
            Assert.Equal(DeleteBehavior.Cascade, lines.GetForeignKeys()
                .Single(f => f.PrincipalEntityType.ClrType ==
                             typeof(GlJournalEntryEntity)).DeleteBehavior);
            Assert.Equal(DeleteBehavior.Restrict, lines.GetForeignKeys()
                .Single(f => f.PrincipalEntityType.ClrType ==
                             typeof(GlAccountEntity)).DeleteBehavior);
        }

        [Fact]
        public void EntityEnums_MatchDomainValues()
        {
            foreach (var value in Enum.GetValues<GlAccountType>())
                Assert.Equal((int)value, (int)Enum.Parse<Plan4GlAccountType>(
                    value.ToString()));
            foreach (var value in Enum.GetValues<GlSubledgerModule>())
                Assert.Equal((int)value,
                    (int)Enum.Parse<Plan4GlSubledgerModule>(
                        value.ToString()));
            foreach (var value in Enum.GetValues<GlDimensionRequirement>())
                Assert.Equal((int)value,
                    (int)Enum.Parse<Plan4GlDimensionRequirement>(
                        value.ToString()));
            foreach (var value in Enum.GetValues<GlEntrySource>())
                Assert.Equal((int)value, (int)Enum.Parse<Plan4GlEntrySource>(
                    value.ToString()));
            foreach (var value in Enum.GetValues<GlEntryStatus>())
                Assert.Equal((int)value, (int)Enum.Parse<Plan4GlEntryStatus>(
                    value.ToString()));
            foreach (var value in Enum.GetValues<Plan4PeriodStatus>())
                Assert.Equal((int)value,
                    (int)Enum.Parse<Plan4GlPeriodStatus>(value.ToString()));
        }
    }
}
