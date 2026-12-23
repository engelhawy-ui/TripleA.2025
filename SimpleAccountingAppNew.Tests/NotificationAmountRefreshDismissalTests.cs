using System;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحا الإشعارات: مبلغ الإشعار القائم غير المقروء
    /// يُحدَّث في مكانه، وحذف إشعار مبلغ يخفي سببه بنفس
    /// المبلغ حتى يتغيّر أو يزول. بيانات اصطناعية فقط.
    /// </summary>
    [Collection("PermissionService")]
    public class NotificationAmountRefreshDismissalTests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public AppDbContext Context { get; }
            private int _seq;

            public Fixture()
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-notif-amount-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();
                // خزينة سليمة حتى لا يتداخل إشعار عجزها
                Context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Type = TransactionType.Deposit,
                    Date = DateTime.Today,
                    Amount = 100000m,
                    FromAccount = "جهة خارجية",
                    ToAccount = TreasuryBalanceService.CashAccount
                });
                Context.SaveChanges();
            }

            public NotificationService Service => new(Context);

            public SupplierOrContractor AddSupplier(decimal invoiceTotal)
            {
                var supplier = new SupplierOrContractor
                {
                    Name = "مورد مبلغ " + (++_seq),
                    Type = "مورد"
                };
                Context.SuppliersOrContractors.Add(supplier);
                Context.SaveChanges();
                AddInvoice(supplier.ID, invoiceTotal);
                return supplier;
            }

            public PurchaseInvoice AddInvoice(int supplierId, decimal total)
            {
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = "PI-A" + (++_seq),
                    InvoiceDate = DateTime.Today,
                    SupplierOrContractorId = supplierId,
                    TotalAmount = total,
                    Payer = PurchaseInvoicePayer.Office
                };
                Context.PurchaseInvoices.Add(invoice);
                Context.SaveChanges();
                return invoice;
            }

            public void PaySupplier(int supplierId, decimal amount)
            {
                Context.SupplierPayments.Add(new SupplierPayment
                {
                    SupplierOrContractorId = supplierId,
                    Amount = amount,
                    PaymentDate = DateTime.Today,
                    PaymentMethod = "كاش"
                });
                Context.SaveChanges();
            }

            public Notification SupplierNotification(int supplierId) =>
                Context.Notifications.AsNoTracking().Single(n =>
                    n.Type == NotificationType.SupplierOverdue &&
                    n.RelatedEntityId == supplierId);

            public int SupplierNotificationCount(int supplierId) =>
                Context.Notifications.Count(n =>
                    n.Type == NotificationType.SupplierOverdue &&
                    n.RelatedEntityId == supplierId);

            public void Dispose()
            {
                Context.Dispose();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملف مؤقت */ }
            }
        }

        [Fact]
        public void ExistingUnread_AmountChanges_UpdatedInPlaceNoDuplicate()
        {
            using var fx = new Fixture();
            var supplier = fx.AddSupplier(14120m);
            fx.Service.CheckAndGenerateNotifications();
            var before = fx.SupplierNotification(supplier.ID);
            Assert.Contains("14,120.00", before.Message);
            Assert.False(before.IsRead);

            // سداد جزئي يغيّر المستحق: نفس الصف يُحدَّث
            fx.PaySupplier(supplier.ID, 9900m);
            fx.Service.CheckAndGenerateNotifications();

            var after = fx.SupplierNotification(supplier.ID);
            Assert.Equal(before.Id, after.Id);
            Assert.Equal(before.CreatedAt, after.CreatedAt);
            Assert.False(after.IsRead);
            Assert.Contains("4,220.00", after.Message);
            Assert.DoesNotContain("14,120", after.Message);
            Assert.Equal(1, fx.SupplierNotificationCount(supplier.ID));
        }

        [Fact]
        public void Deleted_SameAmount_DoesNotReturnOnNextCheck()
        {
            using var fx = new Fixture();
            var supplier = fx.AddSupplier(8287m);
            fx.Service.CheckAndGenerateNotifications();
            var notification = fx.SupplierNotification(supplier.ID);

            fx.Service.DeleteNotification(notification.Id);
            Assert.Equal(0, fx.SupplierNotificationCount(supplier.ID));
            Assert.Single(fx.Context.NotificationDismissals.AsNoTracking());

            fx.Service.CheckAndGenerateNotifications();
            fx.Service.CheckAndGenerateNotifications();
            Assert.Equal(0, fx.SupplierNotificationCount(supplier.ID));
        }

        [Fact]
        public void Deleted_AmountChanges_NewNotificationAppears()
        {
            using var fx = new Fixture();
            var supplier = fx.AddSupplier(10600m);
            fx.Service.CheckAndGenerateNotifications();
            fx.Service.DeleteNotification(
                fx.SupplierNotification(supplier.ID).Id);

            fx.PaySupplier(supplier.ID, 600m);
            fx.Service.CheckAndGenerateNotifications();

            var notification = fx.SupplierNotification(supplier.ID);
            Assert.False(notification.IsRead);
            Assert.Contains("10,000.00", notification.Message);
            Assert.Empty(fx.Context.NotificationDismissals.AsNoTracking());
        }

        [Fact]
        public void CauseResolved_UnreadMarkedRead_AndDismissalCleared()
        {
            using var fx = new Fixture();
            var supplier = fx.AddSupplier(7270m);
            fx.Service.CheckAndGenerateNotifications();
            Assert.False(fx.SupplierNotification(supplier.ID).IsRead);

            // زوال السبب: سداد كامل يعلّم القائم مقروءًا
            fx.PaySupplier(supplier.ID, 7270m);
            fx.Service.CheckAndGenerateNotifications();
            Assert.True(fx.SupplierNotification(supplier.ID).IsRead);

            // وحذف ثم زوال ثم عودة بنفس المبلغ: يظهر من جديد
            var second = fx.AddSupplier(5000m);
            fx.Service.CheckAndGenerateNotifications();
            fx.Service.DeleteNotification(
                fx.SupplierNotification(second.ID).Id);
            fx.PaySupplier(second.ID, 5000m);
            fx.Service.CheckAndGenerateNotifications();
            Assert.Empty(fx.Context.NotificationDismissals.AsNoTracking());
            fx.AddInvoice(second.ID, 5000m);
            fx.Service.CheckAndGenerateNotifications();
            Assert.False(fx.SupplierNotification(second.ID).IsRead);
        }

        [Fact]
        public void DeleteAll_AmountCausesStayHiddenAtSameAmounts()
        {
            using var fx = new Fixture();
            var first = fx.AddSupplier(3000m);
            var second = fx.AddSupplier(4000m);
            fx.Service.CheckAndGenerateNotifications();
            Assert.Equal(2, fx.Context.Notifications.Count());

            fx.Service.DeleteAllNotifications();
            Assert.Equal(0, fx.Context.Notifications.Count());
            Assert.Equal(2, fx.Context.NotificationDismissals.Count());

            fx.Service.CheckAndGenerateNotifications();
            Assert.Equal(0, fx.Context.Notifications.Count());
            Assert.Equal(0, fx.SupplierNotificationCount(first.ID));
            Assert.Equal(0, fx.SupplierNotificationCount(second.ID));
        }

        [Fact]
        public void LegacyNotificationWithoutAmountData_DeleteStillHides()
        {
            using var fx = new Fixture();
            var supplier = fx.AddSupplier(4220m);
            // صف قبل الإصلاح: المبلغ في النص وحده
            var legacy = new Notification
            {
                Title = "رصيد مستحق للمورد",
                Message = $"المورد {supplier.Name} لديه رصيد مستحق قدره 4,220.00 ج.م - يرجى الدفع",
                Type = NotificationType.SupplierOverdue,
                Priority = NotificationPriority.Medium,
                IsRead = false,
                CreatedAt = DateTime.Now.AddDays(-10),
                RelatedEntityId = supplier.ID,
                RelatedEntityType = "SupplierBalance"
            };
            fx.Context.Notifications.Add(legacy);
            fx.Context.SaveChanges();

            fx.Service.DeleteNotification(legacy.Id);
            fx.Service.CheckAndGenerateNotifications();
            Assert.Equal(0, fx.SupplierNotificationCount(supplier.ID));
        }
    }
}
