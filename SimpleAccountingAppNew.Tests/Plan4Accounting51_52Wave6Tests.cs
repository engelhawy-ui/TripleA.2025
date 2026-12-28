using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.PeriodClose;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 6، مهمتا 51/52: آلية التفعيل الرسمي
    /// معطّلة افتراضيًا ومفروضة عند اكتمال بواباتها
    /// (ترقيم بلا فجوات عند الترحيل لا يحرق رقمًا عند
    /// الفشل، صانع ≠ معتمد، حارس فترة كل كتابة، عكس
    /// مرتبط لا يُعكس، مرحّل لا يُعدَّل ولا يُحذف، قطع
    /// افتتاحي ذرّي ببصمة تلزم الأبعاد والبوابات)، وحراس
    /// روابط العكس وإعادة فتح الفترة في المستودع.
    /// كل البيانات وهمية؛ لا بناء/تشغيل في مهمة الكتابة.
    /// </summary>
    public class Plan4Accounting51_52Wave6Tests : IDisposable
    {
        private static readonly DateOnly Jan1 = new(2026, 1, 1);
        private static readonly DateOnly Jan10 = new(2026, 1, 10);
        private static GlChartOfAccounts Chart =>
            GlChartOfAccounts.DefaultProposedChart();

        private static OfficialActivationGates AllGates => new(
            3, true, true, true, true, true, true, "الباشمهندس");

        private static GlJournalEntry Draft(
            string id, DateOnly? date = null, decimal amount = 100m) =>
            GlJournalEntry.CreateManual(
                id, date ?? Jan10, "قيد رسمي وهمي", new[]
                {
                    GlJournalLine.DebitLine("1101", amount),
                    GlJournalLine.CreditLine("4104", amount),
                });

        // ---------- معطّل افتراضيًا ----------

        [Fact]
        public void Official_DisabledByDefault_EveryWriteRefused()
        {
            var service = new OfficialGlPostingService(Chart);
            Assert.False(service.IsOfficiallyEnabled);
            Assert.NotEmpty(service.MissingActivationGates);

            Assert.False(service.TryPostOfficial(
                Draft("D1"), "محاسب-1", "مدير-1",
                out var posted, out var number, out var errors));
            Assert.Null(posted);
            Assert.Null(number);
            Assert.Contains(errors,
                e => e.Contains("غير مفعّل رسميًا"));
            Assert.False(service.TryClosePeriod(
                2026, 1, "محاسب-1", "مدير-1", out _));
            Assert.Empty(service.Entries);
            Assert.Empty(service.Audit);
        }

        // ---------- ترقيم/صانع/فترة/عكس/تعديل ----------

        [Fact]
        public void Official_GaplessAtPosting_FailureBurnsNoNumber()
        {
            var service = new OfficialGlPostingService(
                Chart, AllGates, null);

            // صانع = معتمد: رفض بلا رقم محروق.
            Assert.False(service.TryPostOfficial(
                Draft("D1"), "محاسب-1", "محاسب-1",
                out _, out var burned, out var sameErrors));
            Assert.Null(burned);
            Assert.Contains(sameErrors,
                e => e.Contains("فصل الواجبات"));

            Assert.True(service.TryPostOfficial(
                Draft("D1"), "محاسب-1", "مدير-1",
                out var first, out var firstNumber, out var errors),
                string.Join("؛ ", errors));
            Assert.Equal(1, firstNumber);
            Assert.Equal("JE-2026-000001", first!.Id);

            // نفس المسودة ثانية: رفض، ولا رقم ثانٍ.
            Assert.False(service.TryPostOfficial(
                Draft("D1"), "محاسب-1", "مدير-1",
                out _, out _, out var againErrors));
            Assert.Contains(againErrors,
                e => e.Contains("رُحّلت رسميًا سلفًا"));

            Assert.True(service.TryPostOfficial(
                Draft("D2"), "محاسب-1", "مدير-1",
                out var second, out var secondNumber, out errors),
                string.Join("؛ ", errors));
            Assert.Equal(2, secondNumber);
            Assert.Equal("JE-2026-000002", second!.Id);

            // سنة جديدة تبدأ تسلسلها من 1.
            Assert.True(service.TryPostOfficial(
                Draft("D3", new DateOnly(2027, 1, 5)),
                "محاسب-1", "مدير-1",
                out var nextYear, out var nextYearNumber, out errors),
                string.Join("؛ ", errors));
            Assert.Equal(1, nextYearNumber);
            Assert.Equal("JE-2027-000001", nextYear!.Id);
        }

        [Fact]
        public void Official_PeriodGuardEveryWrite_AndReopenGuards()
        {
            var service = new OfficialGlPostingService(
                Chart, AllGates, new[] { (2026, 1) });

            // ترحيل بتاريخ في مقفلة مرفوض ولو اكتملت البوابات.
            Assert.False(service.TryPostOfficial(
                Draft("D1"), "محاسب-1", "مدير-1",
                out _, out _, out var errors));
            Assert.Contains(errors, e => e.Contains("مقفلة"));

            // إعادة فتح بلا سبب أو بصانع = معتمد مرفوضة.
            Assert.False(service.TryReopenPeriod(
                2026, 1, null, "محاسب-1", "مدير-1", out _));
            Assert.False(service.TryReopenPeriod(
                2026, 1, "قيد متأخر", "محاسب-1", "محاسب-1",
                out _));
            Assert.True(service.TryReopenPeriod(
                2026, 1, "قيد متأخر موثق", "محاسب-1", "مدير-1",
                out errors), string.Join("؛ ", errors));

            Assert.True(service.TryPostOfficial(
                Draft("D1"), "محاسب-1", "مدير-1",
                out var posted, out _, out errors),
                string.Join("؛ ", errors));

            // إقفال ثم عكس بتاريخ داخل المقفلة مرفوض.
            Assert.True(service.TryClosePeriod(
                2026, 1, "محاسب-1", "مدير-1", out errors),
                string.Join("؛ ", errors));
            Assert.False(service.TryReverseOfficial(
                posted!.Id, new DateOnly(2026, 1, 20),
                "خطأ وهمي", "محاسب-1", "مدير-1",
                out _, out _, out var reverseErrors));
            Assert.Contains(reverseErrors,
                e => e.Contains("مقفلة"));
            // عكس بتاريخ في فترة مفتوحة يمر برقم تالٍ.
            Assert.True(service.TryReverseOfficial(
                posted.Id, new DateOnly(2026, 2, 1),
                "خطأ وهمي", "محاسب-1", "مدير-1",
                out var reversal, out var reversalNumber,
                out errors), string.Join("؛ ", errors));
            Assert.Equal(2, reversalNumber);
            Assert.Equal(posted.Id, reversal!.ReversalOfEntryId);
        }

        [Fact]
        public void Official_ReversalNotReversible_PostedImmutable()
        {
            var service = new OfficialGlPostingService(
                Chart, AllGates, null);
            Assert.True(service.TryPostOfficial(
                Draft("D1"), "محاسب-1", "مدير-1",
                out var posted, out _, out var errors),
                string.Join("؛ ", errors));
            Assert.True(service.TryReverseOfficial(
                posted!.Id, new DateOnly(2026, 1, 12),
                "خطأ مبلغ وهمي", "محاسب-2", "مدير-1",
                out var reversal, out _, out errors),
                string.Join("؛ ", errors));

            // لا عكس للعكس، ولا عكس ثانٍ للأصل.
            Assert.False(service.TryReverseOfficial(
                reversal!.Id, new DateOnly(2026, 1, 13),
                "عكس العكس", "محاسب-1", "مدير-1",
                out _, out _, out var errors2));
            Assert.Contains(errors2,
                e => e.Contains("لا يُعكس العكس"));
            Assert.False(service.TryReverseOfficial(
                posted.Id, new DateOnly(2026, 1, 13),
                "عكس ثانٍ", "محاسب-1", "مدير-1",
                out _, out _, out errors2));
            Assert.Contains(errors2,
                e => e.Contains("معكوس سلفًا"));

            // المرحّل والعكسي لا يُعدَّلان ولا يُحذفان.
            Assert.False(service.TryEditOfficial(
                posted.Id, out var editErrors));
            Assert.Contains(editErrors,
                e => e.Contains("لا يُعدَّل"));
            Assert.False(service.TryDeleteOfficial(
                reversal.Id, out var deleteErrors));
            Assert.Contains(deleteErrors,
                e => e.Contains("لا يُحذف"));

            // الأصل وعكسه يصفران في الميزان.
            Assert.Equal(0m, service.TrialBalance()
                .Values.Sum());
        }

        // ---------- 51: قطع ذرّي وبصمة ----------

        private static OpeningCutoverResult Cutover(
            string clientRef = "C-TEST")
        {
            var gates = new OpeningCutoverGates(
                true, true, true, "الباشمهندس", true,
                PreparedBy: "محاسب-1");
            var result = OpeningCutover.Build(
                Chart, Jan1, new[]
                {
                    new OpeningBalanceLine(
                        "1101", 5000m, "محضر جرد وهمي"),
                    new OpeningBalanceLine(
                        "1103", 4000m, "كشف عميل وهمي",
                        new GlDimensions(
                            ProjectRef: "P-TEST",
                            ClientRef: clientRef)),
                    new OpeningBalanceLine(
                        "2101", -3000m, "كشف مورد وهمي",
                        new GlDimensions(
                            ProjectRef: "P-TEST",
                            SupplierRef: "S-TEST")),
                }, gates, approvedRetainedPlug: -6000m);
            Assert.True(result.Success,
                string.Join("؛ ", result.Errors));
            return result;
        }

        [Fact]
        public void Cutover_PostsAtomically_IdempotentByFingerprint()
        {
            var service = new OfficialGlPostingService(
                Chart, AllGates, null);
            var cutover = Cutover();

            // صانع = معتمد يوقف المجموعة كلها بلا أي ترحيل.
            Assert.False(service.TryPostOpeningCutover(
                cutover, "محاسب-1", "محاسب-1",
                out var none, out _));
            Assert.Empty(none);
            Assert.Empty(service.Entries);

            Assert.True(service.TryPostOpeningCutover(
                cutover, "محاسب-1", "مدير-1",
                out var posted, out var errors),
                string.Join("؛ ", errors));
            Assert.Equal(cutover.Entries.Count, posted.Count);
            Assert.All(posted, e => Assert.True(e.IsBalanced));
            // أرقام متتالية من 1 ووسيط صفر في الدفتر.
            Assert.Equal(
                Enumerable.Range(1, posted.Count)
                    .Select(n => OfficialGlPostingService
                        .OfficialEntryId(2026, n)),
                posted.Select(e => e.Id));
            Assert.Equal(0m, service.TrialBalance()
                .GetValueOrDefault(OpeningCutover.SuspenseAccount));

            // إعادة نفس البصمة: بلا أثر ولا أرقام جديدة.
            int auditCount = service.Audit.Count;
            Assert.True(service.TryPostOpeningCutover(
                Cutover(), "محاسب-1", "مدير-1",
                out var again, out errors),
                string.Join("؛ ", errors));
            Assert.Equal(posted.Select(e => e.Id),
                again.Select(e => e.Id));
            Assert.Equal(auditCount, service.Audit.Count);

            // بصمة مختلفة (طرف آخر) لا قطع ثانٍ لها.
            Assert.False(service.TryPostOpeningCutover(
                Cutover("C-OTHER"), "محاسب-1", "مدير-1",
                out _, out var otherErrors));
            Assert.Contains(otherErrors,
                e => e.Contains("لا قطع ثانٍ"));
        }

        [Fact]
        public void Cutover_FingerprintBindsDimensionsAndPreparer()
        {
            Assert.NotEqual(
                Cutover("C-TEST").Fingerprint,
                Cutover("C-OTHER").Fingerprint);

            // معدّ = موقّع: بوابة ناقصة والقطع مرفوض.
            var samePerson = OpeningCutover.Build(
                Chart, Jan1, new[]
                {
                    new OpeningBalanceLine(
                        "1101", 100m, "محضر وهمي"),
                    new OpeningBalanceLine(
                        "3102", -100m, "محضر وهمي"),
                },
                new OpeningCutoverGates(
                    true, true, true, "محاسب-1", true,
                    PreparedBy: "محاسب-1"));
            Assert.False(samePerson.Success);
            Assert.Contains(samePerson.Errors,
                e => e.Contains("فصل واجبات القطع"));
        }

        // ---------- حراس المستودع ----------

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

        public Plan4Accounting51_52Wave6Tests()
        {
            _connection = new SqliteConnection(
                "Data Source=:memory:");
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

        [Fact]
        public async Task Repository_NonMirrorReversalRejected()
        {
            await _repository.SaveChartAsync(1, Chart);
            var office = new GlDimensions(CostCenterRef: "المكتب");
            GlJournalEntry Rent(string id, decimal amount) =>
                GlJournalEntry.CreateManual(
                    id, Jan10, "إيجار وهمي", new[]
                    {
                        GlJournalLine.DebitLine(
                            "5102", amount, office),
                        GlJournalLine.CreditLine("1101", amount),
                    });

            // أصل محفوظ 7000 وعكس مولّد مرآة أصل 5000:
            // ليس مرآة المحفوظ فيُرفض ولا يُحفظ.
            var ledgerA = new GlLedger(Chart);
            Assert.True(ledgerA.TryPost(
                Rent("E1", 7000m), out var saved, out var errors),
                string.Join("؛ ", errors));
            await _repository.SaveEntryAsync(1, saved!);

            var ledgerB = new GlLedger(Chart);
            Assert.True(ledgerB.TryPost(
                Rent("E1", 5000m), out _, out errors),
                string.Join("؛ ", errors));
            Assert.True(ledgerB.TryReverse(
                "E1", "R1", new DateOnly(2026, 1, 12),
                "خطأ مبلغ", out var reversal, out errors),
                string.Join("؛ ", errors));
            var ex = await Assert.ThrowsAsync<
                InvalidOperationException>(() =>
                _repository.SaveEntryAsync(1, reversal!));
            Assert.Contains("مرآة", ex.Message);
            Assert.Null(await _repository.LoadEntryAsync(1, "R1"));
        }

        [Fact]
        public async Task Repository_PeriodReopenNeedsDistinctApprover()
        {
            await _repository.SavePeriodAsync(new GlPeriodEntity
            {
                CompanyId = 1,
                Year = 2026,
                Month = 1,
                Status = Plan4GlPeriodStatus.Closed,
                CloseCount = 1,
                ClosedByRef = "user-1",
            });

            // إعادة فتح بلا معتمد مختلف مرفوضة والفترة باقية.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => _repository.SavePeriodAsync(
                    new GlPeriodEntity
                    {
                        CompanyId = 1,
                        Year = 2026,
                        Month = 1,
                        Status = Plan4GlPeriodStatus.Reopened,
                        CloseCount = 1,
                        ReopenCount = 1,
                        LastReopenReason = "قيد متأخر",
                        LastReopenRequestedBy = "user-1",
                        LastReopenApprovedBy = "user-1",
                    }));
            var still = await _repository.LoadPeriodAsync(
                1, new Plan4PeriodId(2026, 1));
            Assert.Equal(
                Plan4GlPeriodStatus.Closed, still!.Status);

            // عداد ينقص مرفوض ولو بقيت مقفلة.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => _repository.SavePeriodAsync(
                    new GlPeriodEntity
                    {
                        CompanyId = 1,
                        Year = 2026,
                        Month = 1,
                        Status = Plan4GlPeriodStatus.Closed,
                        CloseCount = 0,
                        ClosedByRef = "user-1",
                    }));
        }
    }
}
