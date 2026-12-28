using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 4: محول الحركات التشغيلية إلى الظلي —
    /// قراءة فقط من AppDbContext على قاعدة SQLite مؤقتة
    /// مهجّرة بالمigrations الفعلية (لا قاعدة حية)، تحويل عبر
    /// ShadowPostingBridge، ومطابقة ReconciliationProof مقابل
    /// لقطة مجمّعة مباشرة من الحركات. لا كتابة من المحول:
    /// الأعداد والمبالغ قبل التشغيل هي بعدها، وسياق القراءة
    /// بلا أي كيان متتبَّع.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4ShadowAdapterTests : IDisposable
    {
        private static readonly DateOnly Jan1 = new(2026, 1, 1);
        private static readonly DateOnly Jan31 = new(2026, 1, 31);

        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-plan4-shadow-adapter-" + Guid.NewGuid().ToString("N"));

        public Plan4ShadowAdapterTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { /* ملفات مؤقتة */ }
        }

        private AppDbContext NewContext(string name = "adapter.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(SqliteConnectionStrings.ForPath(
                    Path.Combine(_dir, name), pooling: false))
                .Options;
            return new AppDbContext(options);
        }

        /// <summary>
        /// بذر سيناريو مكتمل: أتعاب إشراف مستحقة 5,000، وارد
        /// عميل بنكي 2,000، فاتورة مورد مكتب 8,000، سداد مورد
        /// نقدي 3,000، إيجار مكتب نقدي 1,000 — كلها يناير 2026.
        /// </summary>
        private (int ClientId, int SupplierId) SeedCompleteScenario(
            AppDbContext db)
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
                Name = "مورد ظلي تجريبي",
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
            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                InvoiceNumber = "PI-1",
                InvoiceDate = new DateTime(2026, 1, 15),
                SupplierOrContractorId = supplier.ID,
                ClientId = client.ID,
                TotalAmount = 8_000m,
                Payer = PurchaseInvoicePayer.Office,
                IsApproved = true
            });
            db.SupplierPayments.Add(new SupplierPayment
            {
                SupplierOrContractorId = supplier.ID,
                Amount = 3_000m,
                PaymentDate = new DateTime(2026, 1, 20),
                PaymentMethod = "نقدي",
                CustomerId = client.ID,
                TransactionNumber = "PAY-1"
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
            return (client.ID, supplier.ID);
        }

        private static OperationalShadowOptions January() => new(Jan1, Jan31);

        // ---------- سيناريو مكتمل: إثبات تام واكتمال ----------

        [Fact]
        public void CompleteScenario_ConvertsAll_ProofProvenAndComplete()
        {
            using var db = NewContext();
            SeedCompleteScenario(db);

            var result = OperationalShadowAdapter.Run(db, January());

            Assert.Empty(result.FatalErrors);
            Assert.Empty(result.ErrorsBySourceRef);
            Assert.Empty(result.Skipped);
            Assert.Equal(5, result.MovementsRead);
            Assert.Equal(5, result.Entries.Count);
            Assert.All(result.Entries, entry =>
            {
                Assert.Equal(GlEntryStatus.Draft, entry.Status);
                Assert.True(entry.IsBalanced);
                Assert.StartsWith("SH-", entry.Id);
            });
            Assert.True(result.IsComplete);
            Assert.True(result.Proof.IsProven,
                result.Proof.BuildArabicReport());
            Assert.True(result.IsProvenAndComplete);
            Assert.All(result.Proof.Lines,
                line => Assert.Equal(0m, line.Difference));

            // اللقطة التشغيلية المجمّعة مباشرة، حسابًا بحساب:
            // عملاء 5,000−2,000، بنك +2,000، خزينة −3,000−1,000،
            // موردون −8,000+3,000، تكلفة مواقع +8,000،
            // إيراد إشراف −5,000، إيجار +1,000.
            var operational = result.OperationalBalances
                .ToDictionary(l => l.AccountCode, l => l.SignedBalance);
            Assert.Equal(3_000m, operational["1103"]);
            Assert.Equal(2_000m, operational["1102"]);
            Assert.Equal(-4_000m, operational["1101"]);
            Assert.Equal(-5_000m, operational["2101"]);
            Assert.Equal(8_000m, operational["5104"]);
            Assert.Equal(-5_000m, operational["4102"]);
            Assert.Equal(1_000m, operational["5102"]);
            Assert.Equal(0m, operational.Values.Sum());
        }

        [Fact]
        public void Adapter_IsReadOnly_NoTrackingNoWritesAmountsUnchanged()
        {
            using (var seed = NewContext())
                SeedCompleteScenario(seed);

            // سياق قراءة جديد كليًا: أي تتبع أو كتابة من
            // المحول يظهر هنا مباشرة.
            using var db = NewContext();
            var before = (
                Transactions: db.Transactions.Count(),
                Invoices: db.PurchaseInvoices.Count(),
                Payments: db.SupplierPayments.Count(),
                Expenses: db.OfficeExpenses.Count(),
                Treasury: db.TreasuryTransactions.Count(),
                TransactionTotal: db.Transactions.AsNoTracking()
                    .Select(t => t.Amount).ToList().Sum(),
                InvoiceTotal: db.PurchaseInvoices.AsNoTracking()
                    .Select(i => i.TotalAmount).ToList().Sum());
            db.ChangeTracker.Clear();

            var result = OperationalShadowAdapter.Run(db, January());
            Assert.True(result.IsProvenAndComplete,
                result.Proof.BuildArabicReport());

            Assert.Empty(db.ChangeTracker.Entries());
            var after = (
                Transactions: db.Transactions.Count(),
                Invoices: db.PurchaseInvoices.Count(),
                Payments: db.SupplierPayments.Count(),
                Expenses: db.OfficeExpenses.Count(),
                Treasury: db.TreasuryTransactions.Count(),
                TransactionTotal: db.Transactions.AsNoTracking()
                    .Select(t => t.Amount).ToList().Sum(),
                InvoiceTotal: db.PurchaseInvoices.AsNoTracking()
                    .Select(i => i.TotalAmount).ToList().Sum());
            Assert.Equal(before, after);
        }

        // ---------- تخطٍّ صريح: إثبات الجزء لا يُعتمد ----------

        [Fact]
        public void SkippedMovements_AreListedWithReasons_BlockCompleteness()
        {
            using var db = NewContext();
            var (clientId, supplierId) = SeedCompleteScenario(db);

            // دفع مباشر من العميل وحركة مؤرشفة: مستبعدان
            // بسبب (لا يمنعان الاكتمال). مصروف شخصي: محظور
            // بقرار معلّق. دفعة مورد بمحفظة: تُرحَّل على
            // حساب المحفظة في الدليل المقترح.
            db.PurchaseInvoices.Add(new PurchaseInvoice
            {
                InvoiceNumber = "PI-DIRECT",
                InvoiceDate = new DateTime(2026, 1, 16),
                SupplierOrContractorId = supplierId,
                ClientId = clientId,
                TotalAmount = 4_000m,
                Payer = PurchaseInvoicePayer.ClientDirectPaid,
                IsApproved = true
            });
            db.OfficeExpenses.Add(new OfficeExpense
            {
                Description = "مصروف شخصي",
                Amount = 500m,
                Date = new DateTime(2026, 1, 17),
                Category = "أخرى",
                PaymentMethod = "كاش",
                ExpenseType = "شخصي"
            });
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "OLD-1",
                Item = "وارد مؤرشف",
                Amount = 700m,
                Date = new DateTime(2026, 1, 18),
                Type = TransactionType.Income,
                ClientId = clientId,
                ToAccount = "بنك",
                IsArchived = true
            });
            db.SupplierPayments.Add(new SupplierPayment
            {
                SupplierOrContractorId = supplierId,
                Amount = 900m,
                PaymentDate = new DateTime(2026, 1, 21),
                PaymentMethod = "محفظة",
                CustomerId = clientId,
                TransactionNumber = "PAY-WALLET"
            });
            db.SaveChanges();
            db.ChangeTracker.Clear();

            var result = OperationalShadowAdapter.Run(db, January());

            Assert.Single(result.Skipped);
            Assert.Contains(result.Skipped,
                s => s.Reason.Contains("شخصي"));
            Assert.Contains(result.Excluded,
                s => s.Reason.Contains("مباشرة"));
            Assert.Contains(result.Excluded,
                s => s.Reason.Contains("مؤرشفة"));
            Assert.Contains(result.Entries,
                e => e.Lines.Any(l => l.AccountCode == "1108"));
            Assert.All(result.Coverage,
                c => Assert.Equal(0, c.Unclassified));
            // المقروء المحوّل يطابق نفسه، لكن الاكتمال ساقط
            // فلا اعتماد على جزء من الحركات.
            Assert.True(result.Proof.IsProven,
                result.Proof.BuildArabicReport());
            Assert.False(result.IsComplete);
            Assert.False(result.IsProvenAndComplete);
        }

        // ---------- رفض التحويل يظهر فرقًا في الإثبات ----------

        [Fact]
        public void InvoiceWithoutClient_RejectedAndShowsAsProofDifference()
        {
            using var db = NewContext();
            var (_, supplierId) = SeedCompleteScenario(db);
            var orphan = new PurchaseInvoice
            {
                InvoiceNumber = "PI-NOCLIENT",
                InvoiceDate = new DateTime(2026, 1, 22),
                SupplierOrContractorId = supplierId,
                ClientId = null,
                TotalAmount = 6_000m,
                Payer = PurchaseInvoicePayer.Office,
                IsApproved = true
            };
            db.PurchaseInvoices.Add(orphan);
            db.SaveChanges();
            db.ChangeTracker.Clear();

            var result = OperationalShadowAdapter.Run(db, January());

            // بلا مشروع/قطعة يرفض الجسر، وتبقى الفاتورة في
            // اللقطة التشغيلية فيظهر فرقها كاملًا لا مخفيًا.
            var sourceRef = $"PI-{orphan.ID}";
            Assert.Contains(sourceRef, result.ErrorsBySourceRef.Keys);
            Assert.Contains(result.ErrorsBySourceRef[sourceRef],
                e => e.Contains("المشروع"));
            Assert.False(result.Proof.IsProven);
            Assert.Equal(ReconciliationProofVerdict.DifferencesFound,
                result.Proof.Verdict);
            var suppliers = result.Proof.Lines
                .Single(l => l.AccountCode == "2101");
            Assert.Equal(6_000m, suppliers.Difference);
            Assert.False(result.IsProvenAndComplete);
        }

        // ---------- النطاق والإعداد ----------

        [Fact]
        public void DateRange_ExcludesOutsideMovementsEntirely()
        {
            using var db = NewContext();
            var (clientId, _) = SeedCompleteScenario(db);
            db.Transactions.Add(new Transaction
            {
                PaymentCode = "FEB-1",
                Item = "وارد فبراير",
                Amount = 9_999m,
                Date = new DateTime(2026, 2, 2),
                Type = TransactionType.Income,
                ClientId = clientId,
                ToAccount = "بنك"
            });
            db.SaveChanges();
            db.ChangeTracker.Clear();

            var result = OperationalShadowAdapter.Run(db, January());

            Assert.Equal(5, result.MovementsRead);
            Assert.Empty(result.Skipped);
            Assert.True(result.IsProvenAndComplete,
                result.Proof.BuildArabicReport());
        }

        [Fact]
        public void InvalidRulesOrReversedRange_FatalErrorsNoEntriesNoProof()
        {
            using var db = NewContext();
            SeedCompleteScenario(db);

            var badRules = ShadowPostingBridge.DefaultRules(Jan1)
                .Select(r => r.Kind == ShadowMovementKind.ExpensePayment
                    ? r with { DebitAccountCode = "9999" }
                    : r)
                .ToList();
            var bad = OperationalShadowAdapter.Run(db,
                GlChartOfAccounts.DefaultProposedChart(), badRules, January());
            Assert.NotEmpty(bad.FatalErrors);
            Assert.Contains(bad.FatalErrors, e => e.Contains("9999"));
            Assert.Empty(bad.Entries);
            Assert.False(bad.Proof.IsProven);
            Assert.False(bad.IsProvenAndComplete);

            var reversed = OperationalShadowAdapter.Run(db,
                new OperationalShadowOptions(Jan31, Jan1));
            Assert.NotEmpty(reversed.FatalErrors);
            Assert.Empty(reversed.Entries);
            Assert.False(reversed.IsProvenAndComplete);
        }

        [Fact]
        public void EmptyDatabase_EmptyProofIsNotProven()
        {
            using var db = NewContext("empty.db");
            DatabaseMigrationService.Migrate(db);
            db.ChangeTracker.Clear();

            var result = OperationalShadowAdapter.Run(db, January());

            Assert.Equal(0, result.MovementsRead);
            Assert.Empty(result.Entries);
            Assert.Equal(ReconciliationProofVerdict.InvalidInput,
                result.Proof.Verdict);
            Assert.False(result.IsProvenAndComplete);
        }
    }
}
