using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.AccountingPeriod;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// نقطتا Claude 1+2: قفل فترات فعلي على الحركات
    /// الفعلية وعكس بصف مقابل بدل حذف نهائي. أرقام وهمية
    /// بالكامل وقاعدة SQLite مؤقتة من النموذج
    /// (EnsureCreated) — الترحيل اليدوي يراجعه المنسق مع
    /// توليد اللقطات بعد كل المسارات.
    /// </summary>
    public class ClaudePoints1And2PeriodLockReversalTests
        : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-period-reversal-" + Guid.NewGuid().ToString("N"));

        public ClaudePoints1And2PeriodLockReversalTests()
        {
            Directory.CreateDirectory(_dir);
            CurrentUser.LoggedInUser = null;
            using var context = NewContext();
            context.Database.EnsureCreated();
        }

        public void Dispose()
        {
            CurrentUser.LoggedInUser = null;
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, "test.db")};" +
                    "Pooling=False")
                .Options;
            return new AppDbContext(options);
        }

        private int SeedNovemberIncome(decimal amount = 10000m)
        {
            using var context = NewContext();
            var tx = new Transaction
            {
                PaymentCode = "DUMMY-1",
                Item = "وارد وهمي",
                Amount = amount,
                Date = new DateTime(2026, 11, 15),
                Type = TransactionType.Income,
                FromAccount = "عميل وهمي",
                ToAccount = "كاش"
            };
            context.Transactions.Add(tx);
            context.SaveChanges();
            return tx.ID;
        }

        private void CloseNovember()
        {
            using var context = NewContext();
            var service = new AccountingPeriodService(context);
            var period = new PeriodKey(2026, 11);
            service.SoftClose(period, "مدير وهمي");
            service.Close(period, "مدير وهمي",
                reconciliationCanClose: true);
        }

        [Fact]
        public void ClosedPeriod_EditCreateDelete_AllRejected()
        {
            int id = SeedNovemberIncome();
            CloseNovember();

            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(id)!;
                tx.Amount = 9000m;
                var ex = Assert.Throws<InvalidOperationException>(
                    () => context.SaveChanges());
                Assert.Contains("2026-11", ex.Message);
            }

            using (var context = NewContext())
            {
                context.Transactions.Add(new Transaction
                {
                    PaymentCode = "DUMMY-2",
                    Amount = 500m,
                    Date = new DateTime(2026, 11, 20),
                    Type = TransactionType.Income
                });
                Assert.Throws<InvalidOperationException>(
                    () => context.SaveChanges());
            }

            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(id)!;
                context.Transactions.Remove(tx);
                Assert.Throws<InvalidOperationException>(
                    () => context.SaveChanges());
            }

            using var verify = NewContext();
            Assert.Equal(10000m,
                verify.Transactions.Find(id)!.Amount);
            Assert.Single(verify.Transactions);
        }

        [Fact]
        public void MovingEntry_OpenToClosed_AndClosedToOpen_Rejected()
        {
            int novemberId = SeedNovemberIncome();
            int decemberId;
            using (var context = NewContext())
            {
                var tx = new Transaction
                {
                    PaymentCode = "DUMMY-DEC",
                    Amount = 2000m,
                    Date = new DateTime(2026, 12, 2),
                    Type = TransactionType.Income
                };
                context.Transactions.Add(tx);
                context.SaveChanges();
                decemberId = tx.ID;
            }
            CloseNovember();

            // من مفتوحة إلى مقفلة
            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(decemberId)!;
                tx.Date = new DateTime(2026, 11, 30);
                Assert.Throws<InvalidOperationException>(
                    () => context.SaveChanges());
            }

            // من مقفلة إلى مفتوحة (التاريخ الأصلي يحرس)
            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(novemberId)!;
                tx.Date = new DateTime(2026, 12, 1);
                Assert.Throws<InvalidOperationException>(
                    () => context.SaveChanges());
            }

            // تعديل داخل المفتوحة ينجح
            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(decemberId)!;
                tx.Amount = 2100m;
                context.SaveChanges();
                Assert.Equal(2100m, tx.Amount);
            }
        }

        [Fact]
        public void Reversal_LinkedCounterpart_SumZero_EvenFromClosedPeriod()
        {
            int id = SeedNovemberIncome();
            CloseNovember();

            int reversalId;
            using (var context = NewContext())
            {
                var service = new FinancialReversalService(context);
                var reversal = service.ReverseTransaction(
                    id, "إدخال مكرر", "مدير وهمي",
                    new DateTime(2026, 12, 15));
                reversalId = reversal.ID;
                Assert.Equal(id, reversal.ReversalOfId);
                Assert.Equal(-10000m, reversal.Amount);
                Assert.Equal(new DateTime(2026, 12, 15),
                    reversal.Date);
            }

            using var verify = NewContext();
            var original = verify.Transactions.Find(id)!;
            Assert.Equal(reversalId, original.ReversedById);
            Assert.Equal("إدخال مكرر", original.ReversalReason);
            Assert.Equal(0m, verify.Transactions
                .Where(t => t.Type == TransactionType.Income)
                .Sum(t => t.Amount));
        }

        [Fact]
        public void DuplicateReversal_AndReversingReversal_Rejected()
        {
            int id = SeedNovemberIncome();
            int reversalId;
            using (var context = NewContext())
            {
                reversalId = new FinancialReversalService(context)
                    .ReverseTransaction(id, "مكرر", "مدير وهمي",
                        new DateTime(2026, 12, 15)).ID;
            }

            using (var context = NewContext())
            {
                Assert.Throws<InvalidOperationException>(() =>
                    new FinancialReversalService(context)
                        .ReverseTransaction(id, "ثانية", "مدير وهمي",
                            new DateTime(2026, 12, 16)));
            }

            using (var context = NewContext())
            {
                Assert.Throws<InvalidOperationException>(() =>
                    new FinancialReversalService(context)
                        .ReverseTransaction(reversalId, "عكس العكس",
                            "مدير وهمي", new DateTime(2026, 12, 16)));
            }

            // تعديل المعكوسة وحذفها مرفوضان أيضًا
            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(id)!;
                tx.Amount = 1m;
                Assert.Throws<InvalidOperationException>(
                    () => context.SaveChanges());
            }
            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(id)!;
                context.Transactions.Remove(tx);
                Assert.Throws<InvalidOperationException>(
                    () => context.SaveChanges());
            }
        }

        [Fact]
        public void PhysicalDelete_OpenPeriod_AlsoRejected()
        {
            int id = SeedNovemberIncome();
            using var context = NewContext();
            var tx = context.Transactions.Find(id)!;
            context.Transactions.Remove(tx);
            var ex = Assert.Throws<InvalidOperationException>(
                () => context.SaveChanges());
            Assert.Contains("اعكسها", ex.Message);
        }

        [Fact]
        public void SupplierPaymentReversal_RestoresInvoiceBalance()
        {
            int paymentId;
            using (var context = NewContext())
            {
                var supplier = new SupplierOrContractor
                {
                    Name = "مورد وهمي", Type = "مورد"
                };
                context.SuppliersOrContractors.Add(supplier);
                context.SaveChanges();
                var payment = new SupplierPayment
                {
                    SupplierOrContractorId = supplier.ID,
                    Amount = 5000m,
                    PaymentDate = new DateTime(2026, 12, 3),
                    PaymentMethod = "كاش",
                    TransactionNumber = "DUMMY-PAY-1",
                    OfficeFeeAmount = 250m
                };
                context.SupplierPayments.Add(payment);
                context.SaveChanges();
                paymentId = payment.ID;
            }

            using (var context = NewContext())
            {
                var reversal = new FinancialReversalService(context)
                    .ReverseSupplierPayment(paymentId, "دفعة مكررة",
                        "مدير وهمي", new DateTime(2026, 12, 10));
                Assert.Equal(-5000m, reversal.Amount);
                Assert.Equal(-250m, reversal.OfficeFeeAmount);
            }

            using var verify = NewContext();
            Assert.Equal(0m, verify.SupplierPayments
                .Sum(p => p.Amount));
        }

        [Fact]
        public void InsufficientPermission_AccountantCannotCloseOrReverse()
        {
            int id = SeedNovemberIncome();
            CurrentUser.LoggedInUser = new User
            {
                Username = "محاسب وهمي",
                Role = UserRole.Accountant
            };
            try
            {
                using (var context = NewContext())
                {
                    Assert.Throws<PermissionDeniedException>(() =>
                        new AccountingPeriodService(context)
                            .SoftClose(new PeriodKey(2026, 11),
                                "محاسب وهمي"));
                }
                using (var context = NewContext())
                {
                    Assert.Throws<PermissionDeniedException>(() =>
                        new FinancialReversalService(context)
                            .ReverseTransaction(id, "سبب",
                                "محاسب وهمي",
                                new DateTime(2026, 12, 15)));
                }
            }
            finally
            {
                CurrentUser.LoggedInUser = null;
            }

            Assert.False(PermissionService.Can(
                UserRole.Accountant,
                AppPermission.CloseAccountingPeriod));
            Assert.False(PermissionService.Can(
                UserRole.Accountant,
                AppPermission.ReverseFinancialEntry));
            Assert.True(PermissionService.Can(
                UserRole.Manager,
                AppPermission.CloseAccountingPeriod));
            Assert.True(PermissionService.Can(
                UserRole.Manager,
                AppPermission.ReopenAccountingPeriod));
            Assert.True(PermissionService.Can(
                UserRole.Manager,
                AppPermission.ReverseFinancialEntry));
        }

        [Fact]
        public void Reopen_RequiresReasonAndDifferentApprover_ReturnsToSoftClosed()
        {
            SeedNovemberIncome();
            CloseNovember();

            using (var context = NewContext())
            {
                Assert.Throws<InvalidOperationException>(() =>
                    new AccountingPeriodService(context).Reopen(
                        new PeriodKey(2026, 11),
                        "طالب وهمي", "طالب وهمي", "سبب"));
            }
            using (var context = NewContext())
            {
                Assert.Throws<InvalidOperationException>(() =>
                    new AccountingPeriodService(context).Reopen(
                        new PeriodKey(2026, 11),
                        "طالب وهمي", "معتمد وهمي", " "));
            }

            using (var context = NewContext())
            {
                var row = new AccountingPeriodService(context)
                    .Reopen(new PeriodKey(2026, 11),
                        "طالب وهمي", "معتمد وهمي", "تصحيح فاتورة");
                Assert.Equal(AccountingPeriodState.SoftClosed,
                    row.Status);
                Assert.Equal(1, row.ReopenCount);
            }

            using var verify = NewContext();
            // قفل مبدئي + نهائي + إعادة فتح = 3 أحداث إلحاقية
            Assert.Equal(3, verify.AccountingPeriodEvents.Count());
        }

        [Fact]
        public void SoftClosed_OnlyApprovedAdjustmentScope()
        {
            int id = SeedNovemberIncome();
            using (var context = NewContext())
            {
                new AccountingPeriodService(context)
                    .SoftClose(new PeriodKey(2026, 11), "مدير وهمي");
            }

            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(id)!;
                tx.Amount = 9900m;
                Assert.Throws<InvalidOperationException>(
                    () => context.SaveChanges());
            }

            using (ApprovedPeriodAdjustmentScope.Begin(
                       "تسوية معتمدة وهمية"))
            using (var context = NewContext())
            {
                var tx = context.Transactions.Find(id)!;
                tx.Amount = 9900m;
                context.SaveChanges();
                Assert.Equal(9900m, tx.Amount);
            }
        }

        [Fact]
        public void Registry_PhaseOneClassificationPinned()
        {
            var names = PeriodGuardRegistry.Guarded
                .Select(g => g.EntityType.Name)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[]
            {
                "ContractPayment", "OfficeExpense",
                "PartnerCurrentEntry", "PurchaseInvoice",
                "SupplierPayment", "Transaction",
                "TreasuryTransaction"
            }, names);
            foreach (var guarded in PeriodGuardRegistry.Guarded)
            {
                var property = guarded.EntityType
                    .GetProperty(guarded.DatePropertyName);
                Assert.NotNull(property);
                Assert.Equal(typeof(DateTime), property!.PropertyType);
            }
        }
    }
}
