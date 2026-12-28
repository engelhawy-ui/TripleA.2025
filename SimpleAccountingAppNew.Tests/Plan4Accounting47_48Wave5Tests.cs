using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.Plan4;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 5 مهام 47/48: سد فجوات فقط فوق القائم.
    /// تماسك قواعد الترحيل المؤرخة ورفض التوجيه الصامت،
    /// تقسيم دفعة مورد مختلطة بمبلغ تخصيصها، عدّ مصادر مال
    /// لا يقرأها المحول محظورة معلنة (اتحاد جديد/ETA/رواتب)
    /// بدل غياب صامت، تغطية صادقة عند فشل التحويل، بصمة
    /// حفظ بمحتوى كامل، تعارض مفتاح عدم تكرار بمحتوى
    /// مختلف، ووسيط قطع = 0 وأمانات تمريرية تصفر باكتمالها.
    /// كل البيانات وهمية؛ لا بناء/تشغيل في مهمة الكتابة.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Accounting47_48Wave5Tests : IDisposable
    {
        private static readonly DateOnly Jan1 = new(2026, 1, 1);
        private static readonly DateOnly Jan31 = new(2026, 1, 31);
        private static GlChartOfAccounts Chart =>
            GlChartOfAccounts.DefaultProposedChart();

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-wave5-" + Guid.NewGuid().ToString("N"));

        public Plan4Accounting47_48Wave5Tests() =>
            Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private AppDbContext NewContext(string name = "wave5.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    Path.Combine(_dir, name), pooling: false))
                .Options;
            return new AppDbContext(options);
        }

        private static ShadowPostingBridge Bridge()
        {
            Assert.True(ShadowPostingBridge.TryCreate(
                Chart, ShadowPostingBridge.DefaultRules(Jan1),
                out var bridge, out var errors),
                string.Join("؛ ", errors));
            return bridge!;
        }

        // ---------- 47: تماسك القواعد ورفض الصمت ----------

        [Fact]
        public void Bridge_IncoherentRulesRejected()
        {
            // مدين = دائن.
            Assert.False(ShadowPostingBridge.TryCreate(
                Chart,
                new[]
                {
                    new ShadowPostingRule(
                        ShadowMovementKind.ExpensePayment, Jan1,
                        "5107", "5107")
                },
                out _, out _));
            // قنوات نقد غير متمايزة.
            Assert.False(ShadowPostingBridge.TryCreate(
                Chart,
                new[]
                {
                    new ShadowPostingRule(
                        ShadowMovementKind.ExpensePayment, Jan1,
                        "5107", "1101", BankAccountCode: "1101")
                },
                out _, out _));
            // نوع نقدي بلا جانب خزينة القاعدة: قناة المستند
            // كانت ستُتجاهل صامتًا.
            Assert.False(ShadowPostingBridge.TryCreate(
                Chart,
                new[]
                {
                    new ShadowPostingRule(
                        ShadowMovementKind.ClientReceipt, Jan1,
                        "1102", "1103")
                },
                out _, out _));
            // نوع بلا نقد يمس حساب نقد.
            Assert.False(ShadowPostingBridge.TryCreate(
                Chart,
                new[]
                {
                    new ShadowPostingRule(
                        ShadowMovementKind.SupplierInvoice, Jan1,
                        "1101", "2101")
                },
                out _, out _));
        }

        [Fact]
        public void Bridge_SilentCounterChannelAndLongRefRejected()
        {
            var bridge = Bridge();
            // حساب مقابل لتحصيل عميل لا يقبله.
            Assert.False(bridge.TryConvert(
                new ShadowOperationalMovement(
                    "TX-1", Jan1, ShadowMovementKind.ClientReceipt,
                    100m, ClientRef: "C-1", ProjectRef: "P-1",
                    CounterAccountCode: "4104"),
                out _, out _));
            // قناة بنك لاستحقاق أتعاب بلا جانب نقد.
            Assert.False(bridge.TryConvert(
                new ShadowOperationalMovement(
                    "TX-2", Jan1, ShadowMovementKind.ClientFeeAccrual,
                    100m, ClientRef: "C-1", ProjectRef: "P-1",
                    Channel: ShadowCashChannel.Bank),
                out _, out _));
            // مقابل نقدي لمصروف: نقد مقابل نقد مرفوض.
            Assert.False(bridge.TryConvert(
                new ShadowOperationalMovement(
                    "OE-1", Jan1, ShadowMovementKind.ExpensePayment,
                    100m, CostCenterRef: "المكتب",
                    CounterAccountCode: "1102"),
                out _, out _));
            // مرجع أطول من سعة رقم القيد: رفض لا قصّ مصادم.
            Assert.False(bridge.TryConvert(
                new ShadowOperationalMovement(
                    new string('X', 62), Jan1,
                    ShadowMovementKind.ExpensePayment, 100m,
                    CostCenterRef: "المكتب"),
                out _, out _));
        }

        [Fact]
        public void Extended_IncoherentCashSideRejected()
        {
            // قبض تمريري بلا جانب خزينة القاعدة.
            Assert.Throws<InvalidOperationException>(() =>
                ExtendedShadowPostingRules.Create(
                    Chart,
                    new[]
                    {
                        new ExtendedShadowRule(
                            ExtendedShadowKind.PassThroughReceipt,
                            Jan1, "4104", "2106")
                    }));
            // استحقاق رواتب يمس نقد مكتب.
            Assert.Throws<InvalidOperationException>(() =>
                ExtendedShadowPostingRules.Create(
                    Chart,
                    new[]
                    {
                        new ExtendedShadowRule(
                            ExtendedShadowKind.PayrollAccrual, Jan1,
                            "5101", "1101",
                            PayrollDeductionsAccountCode: "2107")
                    }));
            // مقابل نقدي لتسوية عهدة.
            var rules = ExtendedShadowPostingRules
                .DefaultProposed(Jan1);
            var result = rules.Convert(
                new ExtendedShadowDocument(
                    ExtendedShadowKind.CustodySettlement, "CU-1",
                    Jan1, 100m,
                    Dimensions: new GlDimensions(
                        EmployeeRef: "EMP-1",
                        CostCenterRef: "المكتب"),
                    CounterAccountCode: "1102"));
            Assert.False(result.Success);
        }

        // ---------- 48: دفعة مختلطة وتغطية صادقة ----------

        private (Client Client, SupplierOrContractor Supplier)
            SeedParties(AppDbContext db)
        {
            DatabaseMigrationService.Migrate(db);
            var client = new Client
            {
                ClientCode = "C-09",
                OwnerName = "عميل وهمي موجة 5",
                PieceNumber = "141"
            };
            var supplier = new SupplierOrContractor
            {
                Name = "مقاول وهمي موجة 5",
                Type = "مقاول"
            };
            db.Clients.Add(client);
            db.SuppliersOrContractors.Add(supplier);
            db.SaveChanges();
            return (client, supplier);
        }

        [Fact]
        public void Adapter_MixedSupplierPayment_SplitsByAllocationAmount()
        {
            using var db = NewContext();
            var (client, supplier) = SeedParties(db);
            var project = new SiteProject
            {
                ProjectCode = "P-141",
                ProjectName = "مشروع وهمي",
                ClientId = client.ID,
                PieceNumber = "141"
            };
            db.SiteProjects.Add(project);
            db.SaveChanges();
            var agreement = new ContractorAgreement
            {
                ProjectId = project.Id,
                SupplierOrContractorId = supplier.ID,
                Title = "اتفاق وهمي",
                PaidBy = SiteExpensePaidBy.Office
            };
            db.ContractorAgreements.Add(agreement);
            var payment = new SupplierPayment
            {
                SupplierOrContractorId = supplier.ID,
                Amount = 10_000m,
                PaymentDate = new DateTime(2026, 1, 20),
                PaymentMethod = "نقدي",
                CustomerId = client.ID,
                TransactionNumber = "PAY-MIX"
            };
            db.SupplierPayments.Add(payment);
            db.SaveChanges();
            // 4,000 مقدمة مخصصة، والباقي 6,000 سداد مستخلص.
            db.CertificatePaymentAllocations.Add(
                new CertificatePaymentAllocation
                {
                    AgreementId = agreement.Id,
                    SupplierPaymentId = payment.ID,
                    Kind = CertificatePaymentAllocationKinds
                        .AdvancePayment,
                    Amount = 4_000m
                });
            db.SaveChanges();
            db.ChangeTracker.Clear();

            var result = OperationalShadowAdapter.Run(
                db, new OperationalShadowOptions(Jan1, Jan31));

            Assert.Empty(result.ErrorsBySourceRef);
            Assert.Equal(2, result.Entries.Count);
            var advance = Assert.Single(result.Entries,
                e => e.Id == $"SH-SP-{payment.ID}-ADV");
            Assert.Contains(advance.Lines,
                l => l.AccountCode == "1107" && l.Debit == 4_000m);
            var settlement = Assert.Single(result.Entries,
                e => e.Id == $"SH-SP-{payment.ID}");
            Assert.Contains(settlement.Lines,
                l => l.AccountCode == "2101" && l.Debit == 6_000m);
            var line = Assert.Single(result.Coverage,
                c => c.EntityName == "SupplierPayment");
            Assert.Equal(1, line.Read);
            Assert.Equal(1, line.Converted);
            Assert.Equal(0, line.Unclassified);
            Assert.True(result.IsProvenAndComplete,
                result.Proof.BuildArabicReport());
        }

        [Fact]
        public void Adapter_FailedConversion_CoverageBlockedNotConverted()
        {
            using var db = NewContext();
            var (client, _) = SeedParties(db);
            // وارد بلا مشروع/قطعة للعميل؟ القطعة موجودة، فنستخدم
            // مبلغًا بثلاث منازل يرفضه الجسر بلا تقريب صامت.
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "RCPT-BAD",
                Item = "وارد وهمي بكسور",
                Amount = 100.001m,
                Date = new DateTime(2026, 1, 12),
                Type = TransactionType.Income,
                ClientId = client.ID,
                ToAccount = "بنك"
            });
            db.SaveChanges();
            db.ChangeTracker.Clear();

            var result = OperationalShadowAdapter.Run(
                db, new OperationalShadowOptions(Jan1, Jan31));

            Assert.NotEmpty(result.ErrorsBySourceRef);
            Assert.Empty(result.Entries);
            var line = Assert.Single(result.Coverage,
                c => c.EntityName == "Transaction");
            Assert.Equal(1, line.Read);
            Assert.Equal(0, line.Converted);
            Assert.Equal(1, line.Blocked);
            Assert.Equal(0, line.Unclassified);
            Assert.False(result.IsComplete);
        }

        [Fact]
        public void Adapter_UnreadMoneySources_BlockedDeclaredNotSilent()
        {
            using var db = NewContext();
            SeedParties(db);
            var association = new Plan4OwnersAssociation
            {
                CompanyId = 1,
                AssociationKey = "TOWER-W5",
                Name = "اتحاد وهمي",
                ReceiptPrefix = "OWN",
                FirstReceiptSequence = 1
            };
            db.Plan4OwnersAssociations.Add(association);
            db.SaveChanges();
            var unit = new Plan4OwnersUnit
            {
                AssociationId = association.Id,
                UnitCode = "U-1",
                UnitLabel = "وحدة 1",
                VotingWeight = 1m
            };
            db.Plan4OwnersUnits.Add(unit);
            db.SaveChanges();
            db.Plan4OwnersClaims.Add(new Plan4OwnersClaim
            {
                AssociationId = association.Id,
                ClaimId = "CLM-W5",
                UnitId = unit.Id,
                FundKind = Plan4OwnersFundKind.Operating,
                Title = "مطالبة وهمية",
                Amount = 300m,
                DueDate = new DateOnly(2026, 1, 15),
                IssuedDate = new DateOnly(2026, 1, 10)
            });
            db.Plan4EtaDocuments.Add(new Plan4EtaDocumentEntity
            {
                Id = Guid.NewGuid(),
                CompanyId = 1,
                InternalId = "ETA-W5",
                TotalAmount = 1_000m,
                CreatedAtUtc = new DateTime(2026, 1, 10),
                UpdatedAtUtc = new DateTime(2026, 1, 10)
            });
            db.Plan4HrPayrollRuns.Add(new Plan4HrPayrollRunEntity
            {
                CompanyId = 1,
                PeriodLabel = "2026-01",
                PeriodFrom = Jan1,
                PeriodTo = Jan31,
                CreatedAtUtc = new DateTime(2026, 1, 31),
                UpdatedAtUtc = new DateTime(2026, 1, 31)
            });
            db.SaveChanges();
            db.ChangeTracker.Clear();

            var result = OperationalShadowAdapter.Run(
                db, new OperationalShadowOptions(Jan1, Jan31));

            Assert.False(result.IsComplete);
            foreach (string entity in new[]
                     {
                         "Plan4OwnersClaim",
                         "Plan4EtaDocumentEntity",
                         "Plan4HrPayrollRunEntity"
                     })
            {
                var line = Assert.Single(result.Coverage,
                    c => c.EntityName == entity);
                Assert.Equal(1, line.Read);
                Assert.Equal(1, line.Blocked);
                Assert.Equal(0, line.Unclassified);
            }
            Assert.All(result.Coverage,
                c => Assert.Equal(0, c.Unclassified));
        }

        // ---------- Idempotency وبصمة ووسيط ----------

        [Fact]
        public void Fingerprint_RoutingChangeSameTotal_Changes()
        {
            OperationalShadowResult Result(string counter) => new(
                Jan1, Jan31, 1,
                new[]
                {
                    GlJournalEntry.CreateManual(
                        "SH-OE-1", Jan1, "مصروف وهمي",
                        new[]
                        {
                            GlJournalLine.DebitLine(counter, 100m,
                                new GlDimensions(
                                    CostCenterRef: "المكتب")),
                            GlJournalLine.CreditLine("1101", 100m)
                        })
                },
                new Dictionary<string, IReadOnlyList<string>>(),
                Array.Empty<OperationalShadowSkip>(),
                Array.Empty<OperationalBalanceLine>(),
                ReconciliationProof.Prove(
                    (GlLedger?)null,
                    Array.Empty<OperationalBalanceLine>(), Jan31),
                Array.Empty<string>());

            Assert.NotEqual(
                ShadowAutoSaveService.Fingerprint(Result("5102")),
                ShadowAutoSaveService.Fingerprint(Result("5103")));
        }

        [Fact]
        public async Task Repository_SameKeyDifferentContent_Conflict()
        {
            using (var seed = NewContext())
                DatabaseMigrationService.Migrate(seed);
            var repository = new GlRepository(() => NewContext());
            await repository.SaveChartAsync(1, Chart);
            GlJournalEntry Entry(string id, decimal amount)
            {
                var ledger = new GlLedger(Chart);
                var draft = GlJournalEntry.CreateManual(
                    id, Jan1, "إيجار وهمي",
                    new[]
                    {
                        GlJournalLine.DebitLine("5102", amount,
                            new GlDimensions(
                                CostCenterRef: "المكتب")),
                        GlJournalLine.CreditLine("1101", amount)
                    });
                Assert.True(ledger.TryPost(
                    draft, out var posted, out var errors),
                    string.Join("؛ ", errors));
                return posted!;
            }

            await repository.SaveEntryAsync(
                1, Entry("E1", 5_000m), idempotencyKey: "doc-w5");
            // إعادة محاولة بمحتوى مطابق ورقم آخر ترجع الأصل.
            var retry = await repository.SaveEntryAsync(
                1, Entry("E2", 5_000m), idempotencyKey: "doc-w5");
            Assert.Equal("E1", retry.EntryNumber);
            // نفس المفتاح بمبلغ مختلف تعارض معلن لا إخفاء.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => repository.SaveEntryAsync(
                    1, Entry("E3", 6_000m),
                    idempotencyKey: "doc-w5"));
            Assert.Single(await repository.ListEntriesAsync(1));
        }

        [Fact]
        public void Runner_PassThroughSettlesZero_SuspenseZero()
        {
            var rules = ExtendedShadowPostingRules
                .DefaultProposed(Jan1);
            var dims = new GlDimensions(
                ProjectRef: "P-1", ClientRef: "C-1");
            var receipt = rules.Convert(
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PassThroughReceipt, "PT-1",
                    Jan1, 700m, Dimensions: dims));
            var payment = rules.Convert(
                new ExtendedShadowDocument(
                    ExtendedShadowKind.PassThroughPayment, "PT-2",
                    new DateOnly(2026, 1, 20), 700m,
                    Dimensions: dims));
            Assert.True(receipt.Success,
                string.Join("؛ ", receipt.Errors));
            Assert.True(payment.Success,
                string.Join("؛ ", payment.Errors));

            var runner = new ShadowLedgerRunner(Chart);
            var first = runner.Ingest(
                new[] { receipt.Entry!, payment.Entry! });
            Assert.Equal(2, first.Posted);
            // إعادة الاستيعاب بلا ازدواج.
            var rerun = runner.Ingest(
                new[] { receipt.Entry!, payment.Entry! });
            Assert.Equal(0, rerun.Posted);
            Assert.Equal(2, rerun.SkippedIdentical);
            Assert.Equal(0m, runner.SuspenseBalance(Jan31));
            Assert.Equal(0m, runner.PassThroughBalance(Jan31));
        }
    }
}
