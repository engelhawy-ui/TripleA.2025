using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Gl;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// نقطة Claude 4 مرحلة أولى: RowVersion توكن تزامن
    /// على الجداول المالية القديمة الخمسة. أرقام وهمية
    /// بالكامل في SQLite ذاكرة؛ جلستان = سياقان على
    /// القاعدة نفسها كجهازين على PostgreSQL مشتركة.
    /// </summary>
    public class ClaudePoint4LegacyFinancialConcurrencyTests
        : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<AppDbContext> _options;

        public ClaudePoint4LegacyFinancialConcurrencyTests()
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

        private AppDbContext NewContext() =>
            new AppDbContext(_options);

        private int SeedSupplier()
        {
            using var context = NewContext();
            var supplier = new SupplierOrContractor
            {
                Name = "مورد وهمي",
                Type = "مورد"
            };
            context.SuppliersOrContractors.Add(supplier);
            context.SaveChanges();
            return supplier.ID;
        }

        private int SeedTransaction(decimal amount = 10000m)
        {
            using var context = NewContext();
            var transaction = new Transaction
            {
                PaymentCode = "DUMMY-" +
                    Guid.NewGuid().ToString("N")[..8],
                Item = "وارد وهمي",
                Amount = amount,
                Date = new DateTime(2026, 12, 1),
                Type = TransactionType.Income,
                FromAccount = "عميل وهمي",
                ToAccount = "كاش"
            };
            context.Transactions.Add(transaction);
            context.SaveChanges();
            return transaction.ID;
        }

        [Fact]
        public void Model_TwelveTablesHaveToken_RegistryMatches()
        {
            using var context = NewContext();
            var protectedTables = ModelHygieneRegistries
                .LegacyFinancialVersionProtectedTables;
            Assert.Equal(12, protectedTables.Length);
            foreach (string table in protectedTables)
            {
                var entity = context.Model.GetEntityTypes()
                    .Single(e => e.GetTableName() == table);
                var token = entity.GetProperties()
                    .Single(p => p.Name == "RowVersion");
                Assert.True(token.IsConcurrencyToken, table);
                Assert.Equal(typeof(long), token.ClrType);
            }
            // لا ادعاء حماية لغير الاثني عشر: أي جدول قديم آخر
            // بلا توكن يبقى ظاهرًا كما هو حتى مرحلته.
            var legacyWithoutToken = context.Model
                .GetEntityTypes()
                .Where(e => !(e.GetTableName() ?? "")
                    .StartsWith("Plan4", StringComparison.Ordinal))
                .Where(e => !e.GetProperties().Any(p =>
                    p.Name == "RowVersion"
                    && p.IsConcurrencyToken))
                .Select(e => e.GetTableName())
                .ToList();
            Assert.DoesNotContain(legacyWithoutToken,
                t => protectedTables.Contains(t));
        }

        [Fact]
        public async Task ConcurrentEdits_SameRow_SecondRejectedArabic_FirstKept()
        {
            int id = SeedTransaction(10000m);
            using var first = NewContext();
            using var second = NewContext();
            var firstRow = first.Transactions.Find(id)!;
            var secondRow = second.Transactions.Find(id)!;

            firstRow.Amount = 9500m;
            ConcurrencyConflictPresenter
                .SaveChangesOrThrowArabic(first);

            secondRow.Amount = 10200m;
            var conflict = Assert.Throws<
                FinancialConcurrencyConflictException>(() =>
                ConcurrencyConflictPresenter
                    .SaveChangesOrThrowArabic(second));
            Assert.Contains("لم يُحفظ تعديلك", conflict.Message);
            Assert.Contains("10200.00", conflict.Message);
            Assert.Contains("9500.00", conflict.Message);
            Assert.Contains("لا يوجد حفظ قسري",
                conflict.Message);

            using (var verify = NewContext())
            {
                var kept = verify.Transactions.Find(id)!;
                Assert.Equal(9500m, kept.Amount);
                Assert.Equal(1, kept.RowVersion);
            }

            // إعادة التحميل تأخذ قيمة القاعدة وتوكنها،
            // والتعديل فوقها يمر ويرفع التوكن.
            await ConcurrencyConflictPresenter.ReloadAsync(
                second, conflict.Conflicts.Single());
            Assert.Equal(9500m, secondRow.Amount);
            Assert.Equal(1, secondRow.RowVersion);
            secondRow.Amount = 9600m;
            ConcurrencyConflictPresenter
                .SaveChangesOrThrowArabic(second);
            Assert.Equal(2, secondRow.RowVersion);
        }

        [Fact]
        public void ConcurrentEdits_DifferentRows_BothPass()
        {
            int firstId = SeedTransaction(10000m);
            int secondId = SeedTransaction(20000m);
            using var first = NewContext();
            using var second = NewContext();
            var firstRow = first.Transactions.Find(firstId)!;
            var secondRow = second.Transactions.Find(secondId)!;

            firstRow.Amount = 9500m;
            secondRow.Amount = 19500m;
            ConcurrencyConflictPresenter
                .SaveChangesOrThrowArabic(first);
            ConcurrencyConflictPresenter
                .SaveChangesOrThrowArabic(second);

            using var verify = NewContext();
            Assert.Equal(9500m,
                verify.Transactions.Find(firstId)!.Amount);
            Assert.Equal(19500m,
                verify.Transactions.Find(secondId)!.Amount);
        }

        [Fact]
        public void ConcurrentDelete_AfterEdit_RejectedArabic_RowKept()
        {
            int id;
            using (var seed = NewContext())
            {
                var expense = new OfficeExpense
                {
                    Description = "مصروف وهمي",
                    Amount = 5000m,
                    Date = new DateTime(2026, 12, 1),
                    Category = "إيجار",
                    PaymentMethod = "كاش"
                };
                seed.OfficeExpenses.Add(expense);
                seed.SaveChanges();
                id = expense.ID;
            }
            using var editor = NewContext();
            using var deleter = NewContext();
            var edited = editor.OfficeExpenses.Find(id)!;
            var toDelete = deleter.OfficeExpenses.Find(id)!;

            edited.Amount = 4500m;
            ConcurrencyConflictPresenter
                .SaveChangesOrThrowArabic(editor);

            // لا حذف نهائي لمصروف مسجل أصلًا (يُعكس بصف
            // مقابل): الحذف مرفوض عربيًا قبل أي سباق
            // تزامن، والصف باقٍ بقيمة التعديل الأول
            deleter.OfficeExpenses.Remove(toDelete);
            var deleteEx = Assert.Throws<InvalidOperationException>(() =>
                ConcurrencyConflictPresenter
                    .SaveChangesOrThrowArabic(deleter));
            Assert.Contains("لا حذف نهائي", deleteEx.Message);
            Assert.Contains("اعكسها بصف مقابل", deleteEx.Message);

            using var verify = NewContext();
            var kept = verify.OfficeExpenses.Find(id);
            Assert.NotNull(kept);
            Assert.Equal(4500m, kept!.Amount);
        }

        [Fact]
        public void EditAfterConcurrentDelete_RejectedArabic()
        {
            int id;
            using (var seed = NewContext())
            {
                var treasury = new TreasuryTransaction
                {
                    Type = TransactionType.Income,
                    Date = new DateTime(2026, 12, 1),
                    Amount = 7000m,
                    FromAccount = "عميل وهمي",
                    ToAccount = "كاش"
                };
                seed.TreasuryTransactions.Add(treasury);
                seed.SaveChanges();
                id = treasury.Id;
            }
            using var editor = NewContext();
            using var deleter = NewContext();
            var edited = editor.TreasuryTransactions.Find(id)!;
            var toDelete = deleter.TreasuryTransactions.Find(id)!;

            // حذف حركة خزينة مسجلة مرفوض نهائيًا (العكس
            // بصف مقابل هو المسار)، فلا «حذف متزامن»
            // يفاجئ المحرر: الصف باقٍ وتعديله يمر فوقه
            deleter.TreasuryTransactions.Remove(toDelete);
            var deleteEx = Assert.Throws<InvalidOperationException>(
                () => deleter.SaveChanges());
            Assert.Contains("لا حذف نهائي", deleteEx.Message);

            edited.Amount = 7100m;
            ConcurrencyConflictPresenter
                .SaveChangesOrThrowArabic(editor);
            using var verify = NewContext();
            Assert.Equal(7100m,
                verify.TreasuryTransactions.Find(id)!.Amount);
        }

        [Fact]
        public void AllFiveTables_ConcurrentEdit_SecondRejected()
        {
            int supplierId = SeedSupplier();
            int transactionId = SeedTransaction();
            int treasuryId, paymentId, expenseId, invoiceId;
            using (var seed = NewContext())
            {
                var treasury = new TreasuryTransaction
                {
                    Type = TransactionType.Income,
                    Date = new DateTime(2026, 12, 1),
                    Amount = 7000m,
                    FromAccount = "عميل وهمي",
                    ToAccount = "كاش"
                };
                var payment = new SupplierPayment
                {
                    SupplierOrContractorId = supplierId,
                    Amount = 5000m,
                    PaymentDate = new DateTime(2026, 12, 1),
                    PaymentMethod = "كاش",
                    TransactionNumber = "pay-dummy-1"
                };
                var expense = new OfficeExpense
                {
                    Description = "مصروف وهمي",
                    Amount = 3000m,
                    Date = new DateTime(2026, 12, 1),
                    Category = "إيجار",
                    PaymentMethod = "كاش"
                };
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = "PI-DUMMY-1",
                    InvoiceDate = new DateTime(2026, 12, 1),
                    SupplierOrContractorId = supplierId,
                    TotalAmount = 8000m
                };
                seed.TreasuryTransactions.Add(treasury);
                seed.SupplierPayments.Add(payment);
                seed.OfficeExpenses.Add(expense);
                seed.PurchaseInvoices.Add(invoice);
                seed.SaveChanges();
                treasuryId = treasury.Id;
                paymentId = payment.ID;
                expenseId = expense.ID;
                invoiceId = invoice.ID;
            }

            AssertSecondEditRejected<Transaction>(
                c => c.Transactions.Find(transactionId)!,
                t => t.Amount = 9000m);
            AssertSecondEditRejected<TreasuryTransaction>(
                c => c.TreasuryTransactions.Find(treasuryId)!,
                t => t.Amount = 6500m);
            AssertSecondEditRejected<SupplierPayment>(
                c => c.SupplierPayments.Find(paymentId)!,
                p => p.Amount = 4500m);
            AssertSecondEditRejected<OfficeExpense>(
                c => c.OfficeExpenses.Find(expenseId)!,
                e => e.Amount = 2500m);
            AssertSecondEditRejected<PurchaseInvoice>(
                c => c.PurchaseInvoices.Find(invoiceId)!,
                i => i.TotalAmount = 7500m);
        }

        private void AssertSecondEditRejected<T>(
            Func<AppDbContext, T> load, Action<T> edit)
            where T : class
        {
            using var first = NewContext();
            using var second = NewContext();
            var firstRow = load(first);
            var secondRow = load(second);
            edit(firstRow);
            ConcurrencyConflictPresenter
                .SaveChangesOrThrowArabic(first);
            edit(secondRow);
            var conflict = Assert.Throws<
                FinancialConcurrencyConflictException>(() =>
                ConcurrencyConflictPresenter
                    .SaveChangesOrThrowArabic(second));
            Assert.Contains("لم يُحفظ تعديلك",
                conflict.Message);
        }
    }
}
