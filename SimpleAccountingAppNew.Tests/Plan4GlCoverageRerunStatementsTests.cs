using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using SimpleAccountingAppNew.Services.Plan4.Statements;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهام 47/48/50: تغطية كل مصادر التشغيل
    /// (غير مصنّف = 0 على مستوى جداول القاعدة ومستندات
    /// التشغيل)، قواعد مؤرخة لكل نوع مستند شاملة الخزينة
    /// المباشرة ومصروفات الموقع والمستخلصات، إعادة تشغيل
    /// Idempotent بلا ازدواج في الدفتر الظلي المحفوظ،
    /// وقوائم مبنية من قيود GL نفسها بمطابقات صفرية.
    /// قاعدة SQLite مؤقتة مهجّرة فعليًا، لا بيانات حية.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4GlCoverageRerunStatementsTests : IDisposable
    {
        private static readonly DateOnly Jan1 = new(2026, 1, 1);
        private static readonly DateOnly Jan31 = new(2026, 1, 31);

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-gl-coverage-" + Guid.NewGuid().ToString("N"));

        public Plan4GlCoverageRerunStatementsTests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private AppDbContext NewContext(string name = "coverage.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    Path.Combine(_dir, name), pooling: false))
                .Options;
            return new AppDbContext(options);
        }

        // ---------- بوابة التغطية على جداول القاعدة ----------

        [Fact]
        public void EveryDbSet_IsClassified_UnclassifiedZero()
        {
            var entityNames = typeof(AppDbContext)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType.IsGenericType &&
                            p.PropertyType.GetGenericTypeDefinition() ==
                                typeof(DbSet<>))
                .Select(p => p.PropertyType.GetGenericArguments()[0].Name)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            Assert.NotEmpty(entityNames);
            Assert.Empty(ShadowSourceCoverage.Unclassified(entityNames));

            // القرارات غير الموقّعة مذكورة لا مخترعة.
            var pending = ShadowSourceCoverage.PendingDecisions
                .Select(c => c.EntityName).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("OwnersPayment", pending);
            Assert.Contains("PartnerCurrentEntry", pending);
            Assert.Contains("ServiceProviderPayment", pending);
            Assert.All(ShadowSourceCoverage.PendingDecisions,
                c => Assert.False(string.IsNullOrWhiteSpace(c.NoteAr)));
        }

        // ---------- سيناريو موسّع: كل المصادر ----------

        private void SeedExpandedScenario(AppDbContext db, bool withPending)
        {
            DatabaseMigrationService.Migrate(db);
            var client = new Client
            {
                ClientCode = "C-09",
                OwnerName = "عميل ظلي تجريبي",
                PieceNumber = "141"
            };
            var supplier = new SupplierOrContractor
            {
                Name = "مقاول ظلي تجريبي",
                Type = "مقاول"
            };
            db.Clients.Add(client);
            db.SuppliersOrContractors.Add(supplier);
            db.SaveChanges();

            var project = new SiteProject
            {
                ProjectCode = "P-141",
                ProjectName = "مشروع قطعة 141",
                ClientId = client.ID,
                PieceNumber = "141"
            };
            db.SiteProjects.Add(project);
            db.SaveChanges();

            var agreement = new ContractorAgreement
            {
                ProjectId = project.Id,
                SupplierOrContractorId = supplier.ID,
                Title = "اتفاق أعمال خرسانة",
                PaidBy = SiteExpensePaidBy.Office,
                AdvanceAmount = 10_000m,
                State = ContractorAgreementStates.Active
            };
            db.ContractorAgreements.Add(agreement);
            db.SaveChanges();

            // خزينة مباشرة: رأس مال، مسحوبات مالك، تحويل
            // كاش→بنك، ومرآة وارد تُستبعد حتى لا تتضاعف.
            db.TreasuryTransactions.AddRange(
                new TreasuryTransaction
                {
                    Type = TransactionType.Deposit,
                    Date = new DateTime(2026, 1, 2),
                    Amount = 100_000m,
                    FromAccount = "رأس مال المالك",
                    ToAccount = "كاش",
                    Description = "رأس مال افتتاحي"
                },
                new TreasuryTransaction
                {
                    Type = TransactionType.Withdrawal,
                    Date = new DateTime(2026, 1, 3),
                    Amount = 4_000m,
                    FromAccount = "كاش",
                    ToAccount = "مصروفات شخصية للمالك",
                    Description = "مسحوبات"
                },
                new TreasuryTransaction
                {
                    Type = TransactionType.Transfer,
                    Date = new DateTime(2026, 1, 4),
                    Amount = 30_000m,
                    FromAccount = "كاش",
                    ToAccount = "حساب بنكي",
                    Description = "إيداع بنكي"
                },
                new TreasuryTransaction
                {
                    Type = TransactionType.Income,
                    Date = new DateTime(2026, 1, 12),
                    Amount = 2_000m,
                    FromAccount = "عميل",
                    ToAccount = "حساب بنكي",
                    Description = "مرآة وارد عميل"
                });

            // عميل: استحقاق أتعاب وتحصيل بنكي.
            db.Transactions.AddRange(
                new Transaction
                {
                    PaymentCode = "FEE-1",
                    Item = "أتعاب إشراف مستحقة",
                    Amount = 5_000m,
                    Date = new DateTime(2026, 1, 10),
                    Type = TransactionType.SupervisionFeeAccrual,
                    ClientId = client.ID
                },
                new Transaction
                {
                    PaymentCode = "RCPT-1",
                    Item = "وارد من العميل",
                    Amount = 2_000m,
                    Date = new DateTime(2026, 1, 12),
                    Type = TransactionType.Income,
                    ClientId = client.ID,
                    ToAccount = "بنك"
                });

            // مصروفا موقع: تكلفة مشروع ومسترد من العميل.
            db.SiteProjectExpenses.AddRange(
                new SiteProjectExpense
                {
                    SiteProjectId = project.Id,
                    Date = new DateTime(2026, 1, 14),
                    Description = "خامات موقع",
                    Category = "خامات",
                    ExpenseKind = SiteExpenseKind.ProjectCost,
                    PaidBy = SiteExpensePaidBy.Office,
                    Amount = 6_000m,
                    PaymentMethod = "كاش"
                },
                new SiteProjectExpense
                {
                    SiteProjectId = project.Id,
                    Date = new DateTime(2026, 1, 15),
                    Description = "رسوم نيابة عن العميل",
                    Category = "رسوم حكومية",
                    ExpenseKind = SiteExpenseKind.PassThrough,
                    PaidBy = SiteExpensePaidBy.Office,
                    Amount = 1_500m,
                    PaymentMethod = "محفظة"
                });

            // دفعة مقدمة للمقاول بتخصيصها، ثم مستخلص معتمد
            // يسترد جزءًا منها مع محتجز وخصومات.
            var advance = new SupplierPayment
            {
                SupplierOrContractorId = supplier.ID,
                Amount = 10_000m,
                PaymentDate = new DateTime(2026, 1, 16),
                PaymentMethod = "تحويل بنكي",
                CustomerId = client.ID,
                TransactionNumber = "ADV-1"
            };
            db.SupplierPayments.Add(advance);
            db.SaveChanges();
            db.CertificatePaymentAllocations.Add(
                new CertificatePaymentAllocation
                {
                    AgreementId = agreement.Id,
                    SupplierPaymentId = advance.ID,
                    Kind = CertificatePaymentAllocationKinds.AdvancePayment,
                    Amount = 10_000m,
                    OccurredAtUtc = new DateTime(2026, 1, 16)
                });
            db.ProgressCertificates.Add(new ProgressCertificate
            {
                AgreementId = agreement.Id,
                Number = 1,
                MeasurementDate = new DateTime(2026, 1, 20),
                State = ProgressCertificateStates.Approved,
                GrossPeriodAmount = 50_000m,
                CumulativeGrossAmount = 50_000m,
                RetentionAmount = 2_500m,
                AdvanceRecoveryAmount = 5_000m,
                DeductionsAmount = 500m,
                NetPayableAmount = 42_000m
            });

            if (withPending)
            {
                var partner = new Partner { Name = "شريك تجريبي" };
                db.Partners.Add(partner);
                db.SaveChanges();
                db.PartnerCurrentEntries.Add(new PartnerCurrentEntry
                {
                    PartnerId = partner.Id,
                    Kind = PartnerCurrentEntryKind.ProfitShare,
                    Amount = 3_000m,
                    EntryDate = new DateTime(2026, 1, 25),
                    Description = "نصيب ربح"
                });
            }
            db.SaveChanges();
            db.ChangeTracker.Clear();
        }

        [Fact]
        public void ExpandedSources_AllClassified_ProofProven_PendingBlocksCompleteness()
        {
            using var db = NewContext();
            SeedExpandedScenario(db, withPending: true);

            var result = OperationalShadowAdapter.Run(
                db, new OperationalShadowOptions(Jan1, Jan31));

            Assert.Empty(result.FatalErrors);
            Assert.Empty(result.ErrorsBySourceRef);
            Assert.All(result.Coverage,
                c => Assert.Equal(0, c.Unclassified));
            Assert.Equal(result.DocumentsRead,
                result.Coverage.Sum(c => c.Read));

            // الخزينة والموقع والمستخلص والدفعة المقدمة دخلت.
            var ids = result.Entries.Select(e => e.Id)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains(ids, id => id.StartsWith("SH-TR-"));
            Assert.Contains(ids, id => id.StartsWith("SH-SE-"));
            Assert.Contains(ids, id => id.StartsWith("SH-PC-"));
            Assert.Contains(ids, id => id.StartsWith("SH-SP-"));
            Assert.Contains(result.Entries,
                e => e.Lines.Any(l => l.AccountCode == "1107" && l.Debit > 0m));
            Assert.Contains(result.Entries,
                e => e.Lines.Any(l => l.AccountCode == "1108" && l.Credit > 0m));
            Assert.Contains(result.Entries,
                e => e.Lines.Any(l => l.AccountCode == "3101" && l.Credit > 0m));
            Assert.Contains(result.Entries,
                e => e.Lines.Any(l => l.AccountCode == "3103" && l.Debit > 0m));

            // مرآة الخزينة مستبعدة بسبب، والشريك محظور بقرار.
            Assert.Contains(result.Excluded,
                s => s.Reason.Contains("مرآة"));
            Assert.Contains(result.Skipped,
                s => s.SourceRef == "PartnerCurrentEntry" &&
                     s.Reason.Contains("غير موقّع"));

            // المطابقة مثبتة على المحوّل، والاكتمال ساقط
            // بالمعلّق وحده فلا اعتماد رسمي.
            Assert.True(result.Proof.IsProven,
                result.Proof.BuildArabicReport());
            Assert.False(result.IsComplete);
            Assert.False(result.IsProvenAndComplete);
        }

        [Fact]
        public void ExpandedSources_WithoutPending_ProvenAndComplete()
        {
            using var db = NewContext("complete.db");
            SeedExpandedScenario(db, withPending: false);

            var result = OperationalShadowAdapter.Run(
                db, new OperationalShadowOptions(Jan1, Jan31));

            Assert.True(result.IsProvenAndComplete,
                result.Proof.BuildArabicReport() + " | " +
                string.Join("؛ ", result.Skipped.Select(s => s.Reason)));
            Assert.All(result.Coverage,
                c => Assert.Equal(0, c.Unclassified));
        }

        // ---------- إعادة تشغيل Idempotent ----------

        [Fact]
        public async Task Rerun_SameInputs_NoDuplicateSavedEntries()
        {
            using var db = NewContext("rerun.db");
            SeedExpandedScenario(db, withPending: false);
            var chart = GlChartOfAccounts.DefaultProposedChart();
            var options = new OperationalShadowOptions(Jan1, Jan31);

            var first = OperationalShadowAdapter.Run(db, options);
            var second = OperationalShadowAdapter.Run(db, options);
            Assert.Equal(
                first.Entries.Select(e => e.Id).ToList(),
                second.Entries.Select(e => e.Id).ToList());
            Assert.All(first.Entries.Zip(second.Entries),
                pair => Assert.True(
                    ShadowRerunPlanner.SameContent(pair.First, pair.Second)));

            // ترحيل الأول في دفتر وحفظه، ثم إعادة التشغيل:
            // الخطة بلا جديد، والحفظ بنفس مفاتيح المستندات
            // لا ينشئ قيدًا ثانيًا.
            var ledger = new GlLedger(chart);
            var posted = new List<GlJournalEntry>();
            foreach (var draft in first.Entries)
            {
                Assert.True(ledger.TryPost(draft, out var entry, out var errors),
                    string.Join("؛ ", errors));
                posted.Add(entry!);
            }
            var plan = ShadowRerunPlanner.Plan(posted, second.Entries);
            Assert.True(plan.IsNoOp);
            Assert.Equal(posted.Count, plan.UnchangedEntries.Count);

            var repository = new GlRepository(() => NewContext("rerun.db"));
            await repository.SaveChartAsync(1, chart);
            foreach (var entry in posted)
                await repository.SaveEntryAsync(1, entry,
                    idempotencyKey: "shadow:" + entry.Id,
                    createdByRef: "plan4-gl-shadow");
            var savedOnce = await repository.ListEntriesAsync(1);
            foreach (var entry in posted)
                await repository.SaveEntryAsync(1, entry,
                    idempotencyKey: "shadow:" + entry.Id,
                    createdByRef: "plan4-gl-shadow");
            var savedTwice = await repository.ListEntriesAsync(1);
            Assert.Equal(posted.Count, savedOnce.Count);
            Assert.Equal(savedOnce.Count, savedTwice.Count);
        }

        [Fact]
        public void Rerun_ChangedOrOrphanedSaved_ConflictNotSilentReplace()
        {
            var chart = GlChartOfAccounts.DefaultProposedChart();
            Assert.True(ShadowPostingBridge.TryCreate(chart,
                ShadowPostingBridge.DefaultRules(Jan1),
                out var bridge, out var errors),
                string.Join("؛ ", errors));
            ShadowOperationalMovement Movement(decimal amount) => new(
                "TX-1", new DateOnly(2026, 1, 10),
                ShadowMovementKind.ClientReceipt, amount,
                ClientRef: "C-09", ProjectRef: "قطعة 141",
                Channel: ShadowCashChannel.Bank);

            Assert.True(bridge!.TryConvert(Movement(2_000m),
                out var saved, out _));
            Assert.True(bridge.TryConvert(Movement(2_500m),
                out var changed, out _));

            var plan = ShadowRerunPlanner.Plan(
                new[] { saved! }, new[] { changed! });
            Assert.Single(plan.ChangedSource);
            Assert.Empty(plan.NewEntries);

            var orphanPlan = ShadowRerunPlanner.Plan(
                new[] { saved! }, Array.Empty<GlJournalEntry>());
            Assert.Single(orphanPlan.OrphanedSaved);
        }

        // ---------- قوائم من GL ----------

        [Fact]
        public void Statements_FromGlLedger_PackageReconciles()
        {
            using var db = NewContext("statements.db");
            SeedExpandedScenario(db, withPending: false);
            var chart = GlChartOfAccounts.DefaultProposedChart();
            var result = OperationalShadowAdapter.Run(
                db, new OperationalShadowOptions(Jan1, Jan31));
            var ledger = new GlLedger(chart);
            foreach (var draft in result.Entries)
                Assert.True(ledger.TryPost(draft, out _, out var errors),
                    string.Join("؛ ", errors));

            var package = GlStatementAdapter.BuildPackageFromGl(
                chart, ledger.Entries,
                new StatementPeriod(
                    new DateTime(2026, 1, 1), new DateTime(2026, 1, 31)));

            Assert.True(package.TrialBalance.IsBalanced);
            Assert.True(package.FinancialPosition.IsBalanced);
            Assert.All(package.Reconciliation,
                check => Assert.True(check.IsPassed,
                    $"{check.NameAr}: {check.Left} != {check.Right}"));
            // إيراد الإشراف 5,000 وتكلفة المشروع 6,000+50,000.
            Assert.Equal(5_000m, package.IncomeStatement.TotalRevenue);
            Assert.Equal(56_000m, package.IncomeStatement.TotalProjectCost);
            Assert.Contains(package.ProjectGross.Projects,
                r => r.ProjectId == "قطعة 141");
        }
    }
}
