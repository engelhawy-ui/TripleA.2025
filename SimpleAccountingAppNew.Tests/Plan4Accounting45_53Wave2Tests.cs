using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Statements;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 2 مهام 45-53: حفظ ظلي تلقائي من كل مصادر
    /// التشغيل بلا ازدواج، قواعد ممتدة لا تُحفظ بلا قرار موقّع،
    /// قوائم وتدفق نقدي وأعمار ومطابقة ضريبية من الدفتر
    /// المحفوظ، حزمة أدلة قطع/تفعيل لا تفعّل شيئًا، وعكس
    /// إعادة تقييم عملة. كل البيانات وهمية على قاعدة مؤقتة؛
    /// لا بناء/تشغيل في مهمة الكتابة.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Accounting45_53Wave2Tests : IDisposable
    {
        private static readonly DateOnly Jan1 = new(2026, 1, 1);
        private static readonly DateOnly Jan31 = new(2026, 1, 31);
        private static GlChartOfAccounts Chart =>
            GlChartOfAccounts.DefaultProposedChart();

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-wave2-" + Guid.NewGuid().ToString("N"));

        public Plan4Accounting45_53Wave2Tests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private AppDbContext NewContext(string name = "wave2.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    Path.Combine(_dir, name), pooling: false))
                .Options;
            return new AppDbContext(options);
        }

        private void SeedJanuary(AppDbContext db)
        {
            DatabaseMigrationService.Migrate(db);
            var client = new Client
            {
                ClientCode = "C-TEST",
                OwnerName = "عميل وهمي",
                PieceNumber = "1"
            };
            var supplier = new SupplierOrContractor
            {
                Name = "مورد وهمي",
                Type = "مورد"
            };
            db.Clients.Add(client);
            db.SuppliersOrContractors.Add(supplier);
            db.SaveChanges();
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "FEE-1",
                Item = "أتعاب إشراف مستحقة",
                Amount = 5_000m,
                Date = new DateTime(2026, 1, 10),
                Type = TransactionType.SupervisionFeeAccrual,
                ClientId = client.ID
            });
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "RCPT-1",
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
            db.SaveChanges();
            db.ChangeTracker.Clear();
        }

        // ---------- 47/48: حفظ ظلي تلقائي بلا ازدواج ----------

        [Fact]
        public async Task AutoSave_SavesAllSources_RerunNoDuplicates()
        {
            using (var seed = NewContext())
                SeedJanuary(seed);
            var repository = new GlRepository(() => NewContext());
            var options = new ShadowAutoSaveOptions(
                1, Jan1, Jan31, CreatedByRef: "shadow-auto");

            var first = await ShadowAutoSaveService.RunAsync(
                () => NewContext(), repository, options);
            Assert.Empty(first.FatalErrors);
            Assert.Empty(first.SaveErrors);
            Assert.Equal(3, first.EntriesConverted);
            Assert.Equal(3, first.SavedNew);
            Assert.Equal(0, first.AlreadySaved);
            Assert.True(first.ProofIsProven);
            Assert.True(first.IsComplete);

            var second = await ShadowAutoSaveService.RunAsync(
                () => NewContext(), repository, options);
            Assert.Equal(0, second.SavedNew);
            Assert.Equal(3, second.AlreadySaved);
            Assert.Equal(first.Fingerprint, second.Fingerprint);

            var saved = await repository.ListEntriesAsync(1);
            Assert.Equal(3, saved.Count);
            Assert.All(saved, e =>
                Assert.Equal(GlEntryStatus.Posted, e.Status));
        }

        [Fact]
        public async Task ExtendedSave_RequiresSignedDecisionPerKind()
        {
            using (var seed = NewContext())
                DatabaseMigrationService.Migrate(seed);
            var repository = new GlRepository(() => NewContext());
            await repository.SaveChartAsync(1, Chart);
            var rules = ExtendedShadowPostingRules
                .DefaultProposed(Jan1);
            var documents = new[]
            {
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PassThroughReceipt, "PT-1",
                    new DateOnly(2026, 1, 5), 2_000m,
                    Dimensions: new GlDimensions(
                        ProjectRef: "P-TEST",
                        ClientRef: "C-TEST")),
            };

            var blocked = await ShadowAutoSaveService
                .SaveExtendedAsync(
                    repository, 1, rules, documents,
                    new Dictionary<ExtendedShadowKind, string>());
            Assert.Equal(0, blocked.SavedNew);
            Assert.Single(blocked.BlockedNoSignedDecision);
            Assert.Empty(await repository.ListEntriesAsync(1));

            var signed = new Dictionary<ExtendedShadowKind, string>
            {
                [ExtendedShadowKind.PassThroughReceipt] =
                    "قرار-تمريري-وهمي-1"
            };
            var saved = await ShadowAutoSaveService
                .SaveExtendedAsync(
                    repository, 1, rules, documents, signed);
            Assert.Equal(1, saved.SavedNew);
            var rerun = await ShadowAutoSaveService
                .SaveExtendedAsync(
                    repository, 1, rules, documents, signed);
            Assert.Equal(0, rerun.SavedNew);
            Assert.Equal(1, rerun.AlreadySaved);
            Assert.Single(await repository.ListEntriesAsync(1));
        }

        [Fact]
        public void ScheduleDecision_FingerprintAndInterval()
        {
            var now = new DateTime(2026, 1, 31, 12, 0, 0,
                DateTimeKind.Utc);
            Assert.True(ShadowAutoSaveService.ScheduleDecision(
                null, "abc", null, now, TimeSpan.FromHours(24)).Due);
            Assert.True(ShadowAutoSaveService.ScheduleDecision(
                "abc", "xyz", now, now, TimeSpan.FromHours(24)).Due);
            Assert.False(ShadowAutoSaveService.ScheduleDecision(
                "abc", "abc", now.AddHours(-1), now,
                TimeSpan.FromHours(24)).Due);
            Assert.True(ShadowAutoSaveService.ScheduleDecision(
                "abc", "abc", now.AddHours(-25), now,
                TimeSpan.FromHours(24)).Due);
        }

        // ---------- 50/53: قوائم من المحفوظ + تدفق + أعمار + ضريبة ----------

        [Fact]
        public async Task SavedStatements_CashFlowAgingTaxFromLedger()
        {
            using (var seed = NewContext())
                SeedJanuary(seed);
            var repository = new GlRepository(() => NewContext());
            await ShadowAutoSaveService.RunAsync(
                () => NewContext(), repository,
                new ShadowAutoSaveOptions(1, Jan1, Jan31));

            var package = await SavedLedgerStatements
                .BuildFromSavedAsync(repository, 1, Jan1, Jan31);
            Assert.Equal(3, package.PostedEntriesRead);
            Assert.True(package.Package.IsReconciled);
            // نقد: بنك +2,000 وخزينة -1,000.
            Assert.Equal(0m, package.CashFlow.OpeningCash);
            Assert.Equal(1_000m, package.CashFlow.ClosingCash);
            Assert.Equal(1_000m, package.CashFlow.Operating);
            Assert.True(package.CashFlow.IsExplained);
            // عميل مستحق 3,000 في الحالي.
            var aging = Assert.Single(package.PartyAging,
                a => a.AccountCode == "1103");
            Assert.Equal(3_000m, aging.Total);
            Assert.Equal(3_000m, aging.Current);
            Assert.Equal(0m, package.Tax.NetPayable);
        }

        [Fact]
        public void TaxReconciliation_FromPostedLinesOnly()
        {
            var ledger = new GlLedger(Chart);
            var office = new GlDimensions(CostCenterRef: "المكتب");
            var entries = new[]
            {
                GlJournalEntry.CreateManual(
                    "T-1", new DateOnly(2026, 1, 10),
                    "ضريبة مخرجات وهمية", new[]
                    {
                        GlJournalLine.DebitLine("1101", 140m),
                        GlJournalLine.CreditLine("2109", 140m),
                    }),
                GlJournalEntry.CreateManual(
                    "T-2", new DateOnly(2026, 1, 11),
                    "ضريبة مدخلات وهمية", new[]
                    {
                        GlJournalLine.DebitLine("1112", 70m),
                        GlJournalLine.CreditLine("1101", 70m),
                    }),
                GlJournalEntry.CreateManual(
                    "T-3", new DateOnly(2026, 1, 12),
                    "خصم منبع وهمي", new[]
                    {
                        GlJournalLine.DebitLine(
                            "5107", 30m, office),
                        GlJournalLine.CreditLine("2110", 30m),
                    }),
            };
            var posted = entries.Select(e =>
            {
                Assert.True(ledger.TryPost(
                    e, out var p, out var errors),
                    string.Join("؛ ", errors));
                return p!;
            }).ToList();

            var package = SavedLedgerStatements.Build(
                Chart, posted, Jan1, Jan31);
            Assert.Equal(140m, package.Tax.VatOutputCredit);
            Assert.Equal(70m, package.Tax.VatInputDebit);
            Assert.Equal(30m, package.Tax.WithholdingCredit);
            Assert.Equal(100m, package.Tax.NetPayable);
            Assert.True(package.CashFlow.IsExplained);
        }

        // ---------- 49/51/52: حزمة أدلة لا تفعّل ----------

        private static ShadowMonthClose Close(
            int year, int month, bool explained = true) =>
            new(year, month,
                new[]
                {
                    new ShadowMonthCloseLine(
                        "1101", 100m, 100m, 0m, explained)
                },
                SuspenseBalance: 0m,
                UnclassifiedDocuments: 0,
                Fingerprint: "fp-" + year + "-" + month,
                IsClosed: true,
                Blockers: Array.Empty<string>());

        private static OpeningCutoverResult Cutover() => new(
            new[]
            {
                GlJournalEntry.CreateManual(
                    "OPENING-20260101", Jan1, "قطع وهمي", new[]
                    {
                        GlJournalLine.DebitLine("1101", 100m),
                        GlJournalLine.CreditLine("3102", 100m),
                    })
            },
            "OPENING-20260101", 100m, 100m, 0m, "cut-fp",
            Array.Empty<string>());

        [Fact]
        public void Evidence_DerivesGates_NeverActivates()
        {
            var ready = CutoverActivationEvidenceBuilder.Build(
                new[] { Close(2026, 1), Close(2026, 2) },
                Cutover(),
                chartApproved: true,
                accountingDecisionsSigned: true,
                sanadReviewed: true,
                backupRestoreTested: true,
                approvedBy: "الباشمهندس");
            Assert.Equal(2, ready.ConsecutiveShadowMonths);
            Assert.True(ready.DifferencesZeroOrExplainedSigned);
            Assert.True(ready.SuspenseZeroEverywhere);
            Assert.True(ready.CanActivate);
            Assert.False(ready.Activated);
            Assert.Empty(ready.MissingGates);

            // شهر واحد وفجوة: لا تفعيل.
            var gapped = CutoverActivationEvidenceBuilder.Build(
                new[] { Close(2026, 1), Close(2026, 3) },
                Cutover(), true, true, true, true, "الباشمهندس");
            Assert.Equal(1, gapped.ConsecutiveShadowMonths);
            Assert.False(gapped.CanActivate);
            Assert.False(gapped.Activated);

            // بلا قطع: الوسيط غير مثبت صفرًا.
            var noCutover = CutoverActivationEvidenceBuilder.Build(
                new[] { Close(2026, 1), Close(2026, 2) },
                null, true, true, true, true, "الباشمهندس");
            Assert.False(noCutover.SuspenseZeroEverywhere);
            Assert.False(noCutover.CanActivate);
        }

        // ---------- 53: عكس إعادة تقييم العملة ----------

        [Fact]
        public void FxRevaluationReversal_FirstOfNextMonthMirrored()
        {
            var revaluation = ForeignCurrencyTaxPosting
                .MonthEndRevaluation(
                    Chart, "USD-1", Jan31, "USD",
                    foreignAmount: 100m, carryingEgp: 4_800m,
                    closingRateToEgp: 50m,
                    monetaryAccountCode: "1101");
            Assert.True(revaluation.Success,
                string.Join("؛ ", revaluation.Errors));
            var entry = revaluation.Entry!;
            Assert.Equal(200m, entry.TotalDebit);

            var reversal = CutoverActivationEvidenceBuilder
                .RevaluationReversalDraft(entry);
            Assert.NotNull(reversal);
            Assert.Equal(new DateOnly(2026, 2, 1), reversal!.Date);
            Assert.Equal(GlEntryStatus.Draft, reversal.Status);
            Assert.Equal(entry.TotalDebit, reversal.TotalCredit);
            Assert.Empty(reversal.Validate(Chart));

            Assert.Null(CutoverActivationEvidenceBuilder
                .RevaluationReversalDraft(
                    GlJournalEntry.CreateManual(
                        "M-1", Jan31, "يدوي", new[]
                        {
                            GlJournalLine.DebitLine("1101", 1m),
                            GlJournalLine.CreditLine("4101", 1m),
                        })));
        }
    }
}
