using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.PeriodClose;
using SimpleAccountingAppNew.Services.Plan4.Statements;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 4 مهام 49/50: إقفالان ظليان متتاليان
    /// من الدفتر المحفوظ على بيانات وهمية بفروق صفرية،
    /// قوائم GL مطابقة للتشغيلي ولنفسها، وجدولة حفظ ظلي
    /// (معطّلة افتراضيًا، مهلة، حارس تداخل، فشل مسجل).
    /// كل البيانات وهمية على قاعدة مؤقتة؛ لا بناء/تشغيل
    /// في مهمة الكتابة، ولا نشر ولا بيانات حقيقية.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Accounting49_50Wave4Tests : IDisposable
    {
        private static readonly DateOnly Jan1 = new(2026, 1, 1);
        private static readonly DateOnly Jan31 = new(2026, 1, 31);
        private static readonly DateOnly Feb1 = new(2026, 2, 1);
        private static readonly DateOnly Feb28 = new(2026, 2, 28);

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-wave4-" + Guid.NewGuid().ToString("N"));

        public Plan4Accounting49_50Wave4Tests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private AppDbContext NewContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    Path.Combine(_dir, "wave4.db"),
                    pooling: false))
                .Options;
            return new AppDbContext(options);
        }

        private void SeedTwoMonths()
        {
            using var db = NewContext();
            DatabaseMigrationService.Migrate(db);
            var client = new Client
            {
                ClientCode = "C-TEST",
                OwnerName = "عميل وهمي",
                PieceNumber = "1"
            };
            db.Clients.Add(client);
            db.SaveChanges();

            // يناير: أتعاب 5,000، وارد بنك 2,000، إيجار كاش 1,000.
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "FEE-JAN",
                Item = "أتعاب إشراف مستحقة",
                Amount = 5_000m,
                Date = new DateTime(2026, 1, 10),
                Type = TransactionType.SupervisionFeeAccrual,
                ClientId = client.ID
            });
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "RCPT-JAN",
                Item = "وارد من العميل",
                Amount = 2_000m,
                Date = new DateTime(2026, 1, 12),
                Type = TransactionType.Income,
                ClientId = client.ID,
                ToAccount = "بنك"
            });
            db.OfficeExpenses.Add(new OfficeExpense
            {
                Description = "إيجار المكتب",
                Amount = 1_000m,
                Date = new DateTime(2026, 1, 25),
                Category = "إيجار",
                PaymentMethod = "كاش",
                ExpenseType = "مكتب"
            });

            // فبراير: أتعاب 4,000، وارد كاش 3,000، مصروف بنك 500.
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "FEE-FEB",
                Item = "أتعاب إشراف مستحقة",
                Amount = 4_000m,
                Date = new DateTime(2026, 2, 10),
                Type = TransactionType.SupervisionFeeAccrual,
                ClientId = client.ID
            });
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "RCPT-FEB",
                Item = "وارد من العميل",
                Amount = 3_000m,
                Date = new DateTime(2026, 2, 12),
                Type = TransactionType.Income,
                ClientId = client.ID,
                ToAccount = "كاش"
            });
            db.OfficeExpenses.Add(new OfficeExpense
            {
                Description = "مصروف مكتبي",
                Amount = 500m,
                Date = new DateTime(2026, 2, 20),
                Category = "مكتبي",
                PaymentMethod = "بنك",
                ExpenseType = "مكتب"
            });
            db.SaveChanges();
        }

        private static Dictionary<string, decimal> JanuarySnapshot =>
            new()
            {
                ["1101"] = -1_000m,
                ["1102"] = 2_000m,
                ["1103"] = 3_000m,
            };

        private static Dictionary<string, decimal> FebruarySnapshot =>
            new()
            {
                ["1101"] = 2_000m,
                ["1102"] = 1_500m,
                ["1103"] = 4_000m,
            };

        [Fact]
        public async Task TwoConsecutiveSavedCloses_ZeroDifferences()
        {
            SeedTwoMonths();
            var repository = new GlRepository(() => NewContext());

            var janSave = await ShadowAutoSaveService.RunAsync(
                () => NewContext(), repository,
                new ShadowAutoSaveOptions(1, Jan1, Jan31));
            Assert.True(janSave.IsComplete,
                string.Join("؛ ", janSave.FatalErrors));

            // إقفال فبراير قبل يناير/قبل حفظه: ممنوع ولا تثبيت.
            var earlyFeb = await SavedShadowCloseService
                .CloseMonthAsync(
                    repository, 1, 2026, 2, FebruarySnapshot,
                    "shadow-close-test");
            Assert.False(earlyFeb.IsClosed);
            Assert.False(earlyFeb.PeriodPersisted);
            Assert.Null(await repository.LoadPeriodAsync(
                1, new Plan4PeriodId(2026, 2)));

            var jan = await SavedShadowCloseService.CloseMonthAsync(
                repository, 1, 2026, 1, JanuarySnapshot,
                "shadow-close-test",
                utcNow: () => new DateTime(
                    2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.True(jan.IsClosed,
                string.Join("؛ ", jan.Blockers));
            Assert.All(jan.Close.Lines,
                l => Assert.Equal(0m, l.Difference));
            Assert.Equal(0m, jan.Close.SuspenseBalance);
            Assert.All(jan.StatementChecks,
                c => Assert.Equal(0m, c.Difference));
            Assert.NotNull(jan.Statements);
            Assert.True(jan.Statements!.Package.IsReconciled);
            Assert.True(jan.Statements.CashFlow.IsExplained);
            Assert.Equal(1_000m,
                jan.Statements.CashFlow.ClosingCash);
            Assert.Equal(5_000m, jan.Statements.Package
                .IncomeStatement.TotalRevenue);
            Assert.Equal(4_000m, jan.Statements.Package
                .IncomeStatement.NetProfit);
            var janPeriod = await repository.LoadPeriodAsync(
                1, new Plan4PeriodId(2026, 1));
            Assert.Equal(Plan4GlPeriodStatus.Closed,
                janPeriod!.Status);
            Assert.Equal(1, janPeriod.CloseCount);

            // إعادة إقفال يناير: ممنوعة والعداد لا يزيد.
            var janAgain = await SavedShadowCloseService
                .CloseMonthAsync(
                    repository, 1, 2026, 1, JanuarySnapshot,
                    "shadow-close-test");
            Assert.False(janAgain.IsClosed);
            Assert.Equal(1, (await repository.LoadPeriodAsync(
                1, new Plan4PeriodId(2026, 1)))!.CloseCount);

            // قيد جديد في يناير المقفل يرفضه المستودع.
            var febSave = await ShadowAutoSaveService.RunAsync(
                () => NewContext(), repository,
                new ShadowAutoSaveOptions(1, Feb1, Feb28));
            Assert.True(febSave.IsComplete,
                string.Join("؛ ", febSave.FatalErrors));
            var janRerun = await ShadowAutoSaveService.RunAsync(
                () => NewContext(), repository,
                new ShadowAutoSaveOptions(1, Jan1, Jan31));
            Assert.Equal(0, janRerun.SavedNew);
            Assert.Empty(janRerun.SaveErrors);

            var feb = await SavedShadowCloseService.CloseMonthAsync(
                repository, 1, 2026, 2, FebruarySnapshot,
                "shadow-close-test",
                utcNow: () => new DateTime(
                    2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.True(feb.IsClosed,
                string.Join("؛ ", feb.Blockers));
            Assert.All(feb.Close.Lines,
                l => Assert.Equal(0m, l.Difference));
            Assert.All(feb.StatementChecks,
                c => Assert.Equal(0m, c.Difference));
            Assert.Equal(3_500m,
                feb.Statements!.CashFlow.ClosingCash);
            Assert.Equal(4_000m, feb.Statements.Package
                .IncomeStatement.TotalRevenue);
            Assert.Equal(3_500m, feb.Statements.Package
                .IncomeStatement.NetProfit);
            var aging = Assert.Single(
                feb.Statements.PartyAging,
                a => a.AccountCode == "1103");
            Assert.Equal(4_000m, aging.Total);
            Assert.NotEqual(jan.Close.Fingerprint,
                feb.Close.Fingerprint);

            // قفز مارس إلى أبريل: خارج التسلسل.
            var april = await SavedShadowCloseService
                .CloseMonthAsync(
                    repository, 1, 2026, 4, FebruarySnapshot,
                    "shadow-close-test");
            Assert.False(april.IsClosed);
            Assert.False(april.PeriodPersisted);

            var periods = await repository.ListPeriodsAsync(1);
            Assert.Equal(2, periods.Count(p =>
                p.Status == Plan4GlPeriodStatus.Closed));
        }

        [Fact]
        public async Task SavedClose_DifferenceBlocksPersist()
        {
            SeedTwoMonths();
            var repository = new GlRepository(() => NewContext());
            await ShadowAutoSaveService.RunAsync(
                () => NewContext(), repository,
                new ShadowAutoSaveOptions(1, Jan1, Jan31));

            var wrong = JanuarySnapshot;
            wrong["1103"] = 2_999m;
            var result = await SavedShadowCloseService
                .CloseMonthAsync(
                    repository, 1, 2026, 1, wrong,
                    "shadow-close-test");
            Assert.False(result.IsClosed);
            Assert.False(result.PeriodPersisted);
            Assert.Contains(result.Close.Lines,
                l => l.AccountCode == "1103"
                     && l.Difference == 1m);
            Assert.Null(await repository.LoadPeriodAsync(
                1, new Plan4PeriodId(2026, 1)));

            // شهر غير صالح: مانع معلن لا انهيار.
            var invalid = await SavedShadowCloseService
                .CloseMonthAsync(
                    repository, 1, 2026, 13, JanuarySnapshot,
                    "shadow-close-test");
            Assert.False(invalid.IsClosed);
            Assert.NotEmpty(invalid.Blockers);
        }

        // ---------- جدولة الحفظ الظلي ----------

        private static ShadowAutoSaveResult DummyRun(
            string fingerprint = "fp-1") =>
            new(3, 3, 0,
                new Dictionary<string, string>(),
                0, Array.Empty<ShadowCoverageLine>(),
                true, true, fingerprint,
                Array.Empty<string>());

        [Fact]
        public async Task Scheduler_DisabledNeverRuns_IntervalGates()
        {
            int runs = 0;
            var now = new DateTime(2026, 1, 31, 12, 0, 0,
                DateTimeKind.Utc);
            using var disabled = new ShadowSaveScheduler(
                enabled: false, TimeSpan.FromHours(6),
                _ =>
                {
                    runs++;
                    return Task.FromResult(DummyRun());
                });
            var off = await disabled.TickAsync(now);
            Assert.Equal(ShadowScheduleTickState.Disabled,
                off.State);
            Assert.Equal(0, runs);

            using var scheduler = new ShadowSaveScheduler(
                enabled: true, TimeSpan.FromHours(6),
                _ =>
                {
                    runs++;
                    return Task.FromResult(DummyRun());
                });
            var first = await scheduler.TickAsync(now);
            Assert.Equal(ShadowScheduleTickState.Ran, first.State);
            Assert.Equal(1, runs);
            Assert.Equal("fp-1", scheduler.LastFingerprint);
            Assert.Equal(now, scheduler.LastSuccessUtc);

            var early = await scheduler.TickAsync(
                now.AddHours(1));
            Assert.Equal(ShadowScheduleTickState.NotDue,
                early.State);
            Assert.Equal(1, runs);
            Assert.Equal(now.AddHours(6), early.NextDueUtc);

            var due = await scheduler.TickAsync(now.AddHours(6));
            Assert.Equal(ShadowScheduleTickState.Ran, due.State);
            Assert.Equal(2, runs);
        }

        [Fact]
        public async Task Scheduler_OverlapSkipped_FailureRecorded()
        {
            var now = new DateTime(2026, 1, 31, 12, 0, 0,
                DateTimeKind.Utc);
            var gate = new TaskCompletionSource<
                ShadowAutoSaveResult>();
            using var scheduler = new ShadowSaveScheduler(
                enabled: true, TimeSpan.FromHours(1),
                _ => gate.Task);
            var running = scheduler.TickAsync(now);
            var overlap = await scheduler.TickAsync(
                now.AddHours(2));
            Assert.Equal(
                ShadowScheduleTickState.AlreadyRunning,
                overlap.State);
            gate.SetResult(DummyRun());
            Assert.Equal(ShadowScheduleTickState.Ran,
                (await running).State);

            using var failing = new ShadowSaveScheduler(
                enabled: true, TimeSpan.FromHours(1),
                _ => throw new InvalidOperationException(
                    "فشل وهمي"));
            var failed = await failing.TickAsync(now);
            Assert.Equal(ShadowScheduleTickState.Failed,
                failed.State);
            Assert.Equal("فشل وهمي", failing.LastError);
            Assert.Null(failing.LastSuccessUtc);
            // لا حلقة إعادة فورية: النبضة التالية قبل المهلة.
            var retryEarly = await failing.TickAsync(
                now.AddMinutes(5));
            Assert.Equal(ShadowScheduleTickState.NotDue,
                retryEarly.State);
        }

        [Fact]
        public async Task Scheduler_ForAutoSave_RerunNoDuplicates()
        {
            SeedTwoMonths();
            var repository = new GlRepository(() => NewContext());
            var now = new DateTime(2026, 2, 1, 0, 0, 0,
                DateTimeKind.Utc);
            using var scheduler = ShadowSaveScheduler.ForAutoSave(
                enabled: true, TimeSpan.FromHours(6),
                () => NewContext(), repository,
                _ => new ShadowAutoSaveOptions(1, Jan1, Jan31),
                utcNow: () => now);

            var first = await scheduler.TickAsync(now);
            Assert.Equal(ShadowScheduleTickState.Ran, first.State);
            Assert.Equal(3, first.Run!.SavedNew);
            var second = await scheduler.TickAsync(
                now.AddHours(6));
            Assert.Equal(0, second.Run!.SavedNew);
            Assert.Equal(3, second.Run.AlreadySaved);
            Assert.Equal(3,
                (await repository.ListEntriesAsync(1)).Count);
        }
    }
}
