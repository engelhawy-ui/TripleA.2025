using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Statements;
using SimpleAccountingAppNew.Services.Plan4.Tax;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 3 مهام 47/48/50/53: تصنيف كيانات
    /// الاتحاد/البوابة اللاحقة (غير مصنّف = 0)، قواعد ممتدة
    /// بحساباتها المؤرخة ورفض التوجيه الصامت، أعمار FIFO
    /// وفصل نقد صناديق الاتحاد ومطابقة ضريبية بلا مقاصة
    /// مفترضة في قوائم GL، وفرق عملة جانب الالتزام وضريبة
    /// على ذمة رقابية تنعكسان قيدًا محفوظًا ببوابة قرار.
    /// كل البيانات وهمية؛ لا بناء/تشغيل في مهمة الكتابة.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Accounting47_48_50_53Wave3Tests : IDisposable
    {
        private static readonly DateOnly Jan1 = new(2026, 1, 1);
        private static readonly DateOnly Jan31 = new(2026, 1, 31);
        private static GlChartOfAccounts Chart =>
            GlChartOfAccounts.DefaultProposedChart();

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-wave3-" + Guid.NewGuid().ToString("N"));

        public Plan4Accounting47_48_50_53Wave3Tests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private AppDbContext NewContext(string name = "wave3.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    Path.Combine(_dir, name), pooling: false))
                .Options;
            return new AppDbContext(options);
        }

        private static List<GlJournalEntry> Post(
            params GlJournalEntry[] drafts)
        {
            var ledger = new GlLedger(Chart);
            return drafts.Select(draft =>
            {
                Assert.True(ledger.TryPost(
                    draft, out var posted, out var errors),
                    string.Join("؛ ", errors));
                return posted!;
            }).ToList();
        }

        // ---------- 48: تغطية المصادر اللاحقة ----------

        [Fact]
        public void Coverage_NewOwnersPortalEntitiesClassified()
        {
            var entityNames = typeof(AppDbContext)
                .GetProperties(
                    BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType.IsGenericType
                    && p.PropertyType.GetGenericTypeDefinition()
                        == typeof(DbSet<>))
                .Select(p => p.PropertyType
                    .GetGenericArguments()[0].Name)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            Assert.Empty(
                ShadowSourceCoverage.Unclassified(entityNames));

            Assert.Equal(
                ShadowSourceDisposition.PendingDecision,
                ShadowSourceCoverage.Find(
                    "Plan4OwnersFundOpeningRecord")!.Disposition);
            Assert.Equal(
                ShadowSourceDisposition.MirrorOrComponent,
                ShadowSourceCoverage.Find(
                    "Plan4OwnersFeeCorrectionNotice")!.Disposition);
            Assert.Equal(
                ShadowSourceDisposition.TermsOnly,
                ShadowSourceCoverage.Find(
                    "Plan4PortalPaymentNotificationEntity")!
                    .Disposition);
            Assert.Equal(
                ShadowSourceDisposition.TermsOnly,
                ShadowSourceCoverage.Find(
                    "Plan4OwnersFeePlanVersion")!.Disposition);
        }

        // ---------- 47: قواعد ممتدة مؤرخة بلا صمت ----------

        [Fact]
        public void Extended_PayrollUsesRuleDeductionsAccount()
        {
            var rules = ExtendedShadowPostingRules.Create(
                Chart,
                new[]
                {
                    new ExtendedShadowRule(
                        ExtendedShadowKind.PayrollAccrual, Jan1,
                        "5101", "2103",
                        PayrollDeductionsAccountCode: "2108")
                });
            var result = rules.Convert(
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PayrollAccrual, "PAY-1",
                    new DateOnly(2026, 1, 31), 10_000m,
                    Dimensions: new GlDimensions(
                        EmployeeRef: "EMP-1",
                        CostCenterRef: "المكتب"),
                    PayrollNet: 8_500m,
                    PayrollDeductions: 1_500m));
            Assert.True(result.Success,
                string.Join("؛ ", result.Errors));
            Assert.Contains(result.Entry!.Lines,
                l => l.AccountCode == "2103" && l.Credit == 8_500m);
            Assert.Contains(result.Entry.Lines,
                l => l.AccountCode == "2108" && l.Credit == 1_500m);
            Assert.DoesNotContain(result.Entry.Lines,
                l => l.AccountCode == "2107");
        }

        [Fact]
        public void Extended_SilentRoutingRejected()
        {
            var rules = ExtendedShadowPostingRules
                .DefaultProposed(Jan1);
            var dims = new GlDimensions(
                ProjectRef: "P-1", ClientRef: "C-1",
                EmployeeRef: "EMP-1", CostCenterRef: "المكتب");

            // حساب مقابل لنوع لا يقبله: رفض لا تجاهل.
            var counter = rules.Convert(
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PassThroughReceipt, "PT-9",
                    Jan1, 100m, Dimensions: dims,
                    CounterAccountCode: "4104"));
            Assert.False(counter.Success);

            // قناة بنك لاستحقاق بلا جانب نقد: رفض لا تجاهل.
            var channel = rules.Convert(
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PayrollAccrual, "PAY-9",
                    Jan1, 100m,
                    Channel: ShadowCashChannel.Bank,
                    Dimensions: dims,
                    PayrollNet: 100m, PayrollDeductions: 0m));
            Assert.False(channel.Success);

            // رقابي دفتر آخر في قاعدة عهدة: إنشاء مرفوض.
            Assert.Throws<InvalidOperationException>(() =>
                ExtendedShadowPostingRules.Create(
                    Chart,
                    new[]
                    {
                        new ExtendedShadowRule(
                            ExtendedShadowKind.CustodyIssue, Jan1,
                            "1103", "1101")
                    }));
        }

        // ---------- 53: عملة التزام وضريبة على ذمة رقابية ----------

        [Fact]
        public void Fx_LiabilitySide_RateUpIsLoss()
        {
            var dims = new GlDimensions(
                SupplierRef: "SUP-1", ProjectRef: "P-1");
            var realized = ForeignCurrencyTaxPosting
                .RealizedDifference(
                    Chart, "SUP-USD-1", Jan31, "USD",
                    1_000m, 48m, 50m, "2101", dims,
                    side: FxMonetarySide.Liability);
            Assert.True(realized.Success,
                string.Join("؛ ", realized.Errors));
            Assert.Equal(2_000m, realized.DifferenceEgp);
            Assert.Contains(realized.Entry!.Lines,
                l => l.AccountCode == "5111" && l.Debit == 2_000m);
            Assert.Contains(realized.Entry.Lines,
                l => l.AccountCode == "2101" && l.Credit == 2_000m);
            Assert.DoesNotContain(realized.Entry.Lines,
                l => l.AccountCode == "4106");

            var reval = ForeignCurrencyTaxPosting
                .MonthEndRevaluation(
                    Chart, "SUP-USD-2", Jan31, "USD",
                    1_000m, 48_000m, 49m, "2101", dims,
                    side: FxMonetarySide.Liability);
            Assert.True(reval.Success,
                string.Join("؛ ", reval.Errors));
            Assert.Contains(reval.Entry!.Lines,
                l => l.AccountCode == "5111" && l.Debit == 1_000m);
            Assert.Contains(reval.Entry.Lines,
                l => l.AccountCode == "2101" && l.Credit == 1_000m);
        }

        [Fact]
        public void Tax_OnControlParty_PostsAsSubledgerEntry()
        {
            var catalog = new TaxCodeCatalog(new[]
            {
                new DatedTaxCode(
                    "VAT-TEST", "قيمة مضافة وهمية",
                    Plan4TaxKind.Vat, 10m, Jan1,
                    SourceReference: "نسبة اختبار لا قانونية")
            });
            var result = ForeignCurrencyTaxPosting.TaxEntry(
                Chart, catalog, "VAT-TEST", "FEE-USD-1",
                Jan31, 10_000m, TaxPostingDirection.VatOutput,
                "1103",
                new GlDimensions(
                    ClientRef: "C-1", ProjectRef: "P-1"));
            Assert.True(result.Success,
                string.Join("؛ ", result.Errors));
            Assert.Equal(
                GlEntrySource.Subledger, result.Entry!.Source);
            Assert.Equal(
                GlSubledgerModule.Customers,
                result.Entry.SourceModule);
            Assert.Contains(result.Entry.Lines,
                l => l.AccountCode == "1103" && l.Debit == 1_000m);
            Assert.Contains(result.Entry.Lines,
                l => l.AccountCode == "2109" && l.Credit == 1_000m);
        }

        [Fact]
        public async Task FxTaxSave_DecisionGated_Idempotent()
        {
            using (var seed = NewContext())
                DatabaseMigrationService.Migrate(seed);
            var repository = new GlRepository(() => NewContext());
            await repository.SaveChartAsync(1, Chart);
            var fx = ForeignCurrencyTaxPosting.RealizedDifference(
                Chart, "BANK-USD-1", Jan31, "USD",
                100m, 48m, 50m, "1102");
            Assert.True(fx.Success,
                string.Join("؛ ", fx.Errors));

            var blocked = await ShadowAutoSaveService
                .SaveFxTaxAsync(
                    repository, 1, new[] { fx.Entry! }, null);
            Assert.Equal(0, blocked.SavedNew);
            Assert.Single(blocked.BlockedNoSignedDecision);
            Assert.Empty(await repository.ListEntriesAsync(1));

            var saved = await ShadowAutoSaveService.SaveFxTaxAsync(
                repository, 1, new[] { fx.Entry! },
                "قرار-عملات-وهمي-1");
            Assert.Equal(1, saved.SavedNew);
            var rerun = await ShadowAutoSaveService.SaveFxTaxAsync(
                repository, 1, new[] { fx.Entry! },
                "قرار-عملات-وهمي-1");
            Assert.Equal(0, rerun.SavedNew);
            Assert.Equal(1, rerun.AlreadySaved);
            Assert.Single(await repository.ListEntriesAsync(1));
        }

        // ---------- 50: قوائم GL ----------

        [Fact]
        public void Aging_Fifo_OldSettledInvoiceNotOver90()
        {
            var dims = new GlDimensions(
                ClientRef: "C-1", ProjectRef: "P-1");
            var posted = Post(
                GlJournalEntry.CreateFromSubledger(
                    "AGE-1", new DateOnly(2025, 12, 1),
                    "أتعاب قديمة وهمية",
                    GlSubledgerModule.Customers, "AGE-1",
                    new[]
                    {
                        GlJournalLine.DebitLine(
                            "1103", 1_000m, dims),
                        GlJournalLine.CreditLine(
                            "4102", 1_000m, dims)
                    }),
                GlJournalEntry.CreateFromSubledger(
                    "AGE-2", new DateOnly(2026, 3, 20),
                    "أتعاب حديثة وهمية",
                    GlSubledgerModule.Customers, "AGE-2",
                    new[]
                    {
                        GlJournalLine.DebitLine(
                            "1103", 500m, dims),
                        GlJournalLine.CreditLine(
                            "4102", 500m, dims)
                    }),
                GlJournalEntry.CreateFromSubledger(
                    "AGE-3", new DateOnly(2026, 4, 10),
                    "تحصيل القديمة وهمي",
                    GlSubledgerModule.Customers, "AGE-3",
                    new[]
                    {
                        GlJournalLine.DebitLine("1101", 1_000m),
                        GlJournalLine.CreditLine(
                            "1103", 1_000m, dims)
                    }));

            var package = SavedLedgerStatements.Build(
                Chart, posted, Jan1, new DateOnly(2026, 4, 15));
            var aging = Assert.Single(package.PartyAging,
                a => a.AccountCode == "1103");
            Assert.Equal(500m, aging.Total);
            Assert.Equal(500m, aging.Current);
            Assert.Equal(0m, aging.Over90);
        }

        [Fact]
        public void CashFlow_OwnersFundCashSeparateFromOffice()
        {
            var fundDims = new GlDimensions(
                AssociationRef: "ASSOC-1", FundRef: "تشغيل");
            var posted = Post(
                GlJournalEntry.CreateFromSubledger(
                    "OWN-1", new DateOnly(2026, 1, 10),
                    "إيصال صندوق اتحاد وهمي",
                    GlSubledgerModule.OwnersUnion, "OWN-1",
                    new[]
                    {
                        GlJournalLine.DebitLine(
                            "1111", 700m, fundDims),
                        GlJournalLine.CreditLine(
                            "1110", 700m, fundDims)
                    }),
                GlJournalEntry.CreateManual(
                    "OFF-1", new DateOnly(2026, 1, 11),
                    "إيراد مكتب وهمي",
                    new[]
                    {
                        GlJournalLine.DebitLine("1101", 300m),
                        GlJournalLine.CreditLine("4104", 300m)
                    }));

            var package = SavedLedgerStatements.Build(
                Chart, posted, Jan1, Jan31);
            Assert.Equal(300m, package.CashFlow.ClosingCash);
            Assert.Equal(300m, package.CashFlow.Operating);
            Assert.True(package.CashFlow.IsExplained);
            Assert.Equal(
                700m, package.CashFlow.OwnersFundNetChange);
            Assert.Equal(
                700m, package.CashFlow.OwnersFundClosingCash);
        }

        [Fact]
        public void TaxReconciliation_NoAssumedOffset()
        {
            var office = new GlDimensions(
                CostCenterRef: "المكتب");
            var posted = Post(
                GlJournalEntry.CreateManual(
                    "TXO-1", Jan1, "مخرجات وهمية",
                    new[]
                    {
                        GlJournalLine.DebitLine("1101", 140m),
                        GlJournalLine.CreditLine("2109", 140m)
                    }),
                GlJournalEntry.CreateManual(
                    "TXI-1", Jan1, "مدخلات وهمية",
                    new[]
                    {
                        GlJournalLine.DebitLine("1112", 200m),
                        GlJournalLine.CreditLine("1101", 200m)
                    }),
                GlJournalEntry.CreateManual(
                    "TXW-1", Jan1, "خصم منبع وهمي",
                    new[]
                    {
                        GlJournalLine.DebitLine(
                            "5107", 30m, office),
                        GlJournalLine.CreditLine("2110", 30m)
                    }));

            var package = SavedLedgerStatements.Build(
                Chart, posted, Jan1, Jan31);
            Assert.Equal(-60m, package.Tax.VatNetPayable);
            Assert.Equal(30m, package.Tax.WithholdingCredit);
            // جبريًا -30، لكن بلا مقاصة مفترضة المستحق 30
            // ورصيد المدخلات 60 يبقى ظاهرًا منفصلًا.
            Assert.Equal(-30m, package.Tax.NetPayable);
            Assert.Equal(30m, package.Tax.PayableWithoutOffset);
        }
    }
}
