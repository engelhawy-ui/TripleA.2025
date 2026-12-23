using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// حراسة عدّ دفعة المورد مرة واحدة عبر كشوف العملاء (بيانات اصطناعية):
    /// فاتورة 1,000 على العميل أ ودفعة 400 مرتبطة بها مسجلة على العميل ب.
    /// قبل الإصلاح كان شرط OR في كشف المورد المفلتر بعميل يُظهر الدفعة
    /// دائنة في كشفَي أ وب معًا (دائن مجموع 800 ورصيد مجموع 200 بدل
    /// 400/600). القاعدة الآن: عميل الفاتورة مرجع، وإلا عميل الدفعة.
    /// </summary>
    [Collection("PermissionService")]
    public class SupplierPaymentClientAttributionTests
    {
        private static readonly Client ClientA = new() { ID = 1, OwnerName = "عميل أ التجريبي" };
        private static readonly Client ClientB = new() { ID = 2, OwnerName = "عميل ب التجريبي" };

        private static PurchaseInvoice Invoice(int? clientId, Client? client) => new()
        {
            ID = 10,
            InvoiceNumber = "PI-TEST-10",
            InvoiceDate = new DateTime(2026, 1, 10),
            SupplierOrContractorId = 3,
            ClientId = clientId,
            Client = client,
            TotalAmount = 1000m,
            Items = new List<PurchaseInvoiceItem>()
        };

        private static SupplierPayment Payment(
            PurchaseInvoice? invoice, int? customerId, Client? client, decimal amount = 400m) => new()
        {
            ID = 20,
            TransactionNumber = "pay-20",
            SupplierOrContractorId = 3,
            Amount = amount,
            PaymentDate = new DateTime(2026, 1, 20),
            PaymentMethod = "كاش",
            PurchaseInvoiceId = invoice?.ID,
            PurchaseInvoice = invoice,
            CustomerId = customerId,
            Client = client
        };

        [Fact]
        public void MismatchedPayment_CountsOnceOnInvoiceClient_WithExplicitLabel()
        {
            var invoice = Invoice(ClientA.ID, ClientA);
            var payment = Payment(invoice, ClientB.ID, ClientB);

            Assert.Equal(ClientA.ID,
                SupplierPaymentClientAttribution.EffectiveClientId(payment));
            Assert.True(SupplierPaymentClientAttribution.HasClientMismatch(payment));
            Assert.True(SupplierPaymentClientAttribution.ForClient(ClientA.ID)
                .Compile()(payment));
            Assert.False(SupplierPaymentClientAttribution.ForClient(ClientB.ID)
                .Compile()(payment));

            string display = SupplierPaymentClientAttribution.ClientDisplayName(payment);
            Assert.Contains(ClientA.OwnerName, display);
            Assert.Contains("تنبيه", display);
            Assert.Contains(ClientB.OwnerName, display);
            Assert.Contains("حُسبت على عميل الفاتورة فقط", display);

            // أرقام الكشفين: أ مدين 1,000 دائن 400 رصيد 600؛ ب صفر كليًا،
            // والمجموع عبر العميلين يساوي الواقع (لا 800/200 كما قبل)
            decimal CreditFor(int clientId) =>
                SupplierPaymentClientAttribution.ForClient(clientId).Compile()(payment)
                    ? payment.Amount : 0m;
            decimal DebitFor(int clientId) =>
                invoice.ClientId == clientId ? invoice.TotalAmount : 0m;
            Assert.Equal(600m, DebitFor(ClientA.ID) - CreditFor(ClientA.ID));
            Assert.Equal(0m, DebitFor(ClientB.ID) - CreditFor(ClientB.ID));
            Assert.Equal(400m, CreditFor(ClientA.ID) + CreditFor(ClientB.ID));
        }

        [Theory]
        // فاتورة بلا عميل + دفعة على ب: مرجعها عميل الدفعة، وتُسمّى صراحة
        [InlineData(null, 2, 2, false)]
        // دفعة بلا فاتورة على ب
        [InlineData(null, 2, 2, false)]
        // تطابق كامل
        [InlineData(1, 1, 1, false)]
        // دفعة بلا عميل مسجل مرتبطة بفاتورة أ
        [InlineData(1, null, 1, false)]
        // لا عميل أصلًا
        [InlineData(null, null, null, false)]
        public void EffectiveClient_FallbackCases(
            int? invoiceClientId, int? customerId, int? expected, bool mismatch)
        {
            var invoice = invoiceClientId == null && customerId == null && expected == null
                ? Invoice(null, null)
                : Invoice(invoiceClientId,
                    invoiceClientId == 1 ? ClientA : invoiceClientId == 2 ? ClientB : null);
            var payment = Payment(invoice, customerId,
                customerId == 1 ? ClientA : customerId == 2 ? ClientB : null);

            Assert.Equal(expected,
                SupplierPaymentClientAttribution.EffectiveClientId(payment));
            Assert.Equal(mismatch,
                SupplierPaymentClientAttribution.HasClientMismatch(payment));
        }

        [Fact]
        public void UnlinkedPayment_UsesRecordedCustomer()
        {
            var payment = Payment(null, ClientB.ID, ClientB);
            Assert.Equal(ClientB.ID,
                SupplierPaymentClientAttribution.EffectiveClientId(payment));
            Assert.Equal(ClientB.OwnerName,
                SupplierPaymentClientAttribution.ClientDisplayName(payment));
        }

        [Fact]
        public void InvoiceWithoutClient_PaymentLabelledAsRecordedCustomer()
        {
            var payment = Payment(Invoice(null, null), ClientB.ID, ClientB);
            string display = SupplierPaymentClientAttribution.ClientDisplayName(payment);
            Assert.Contains(ClientB.OwnerName, display);
            Assert.Contains("عميل الفاتورة غير محدد", display);
        }

        [Fact]
        public void SupplierStatementDocument_MismatchIsLabelledAndCountedOnce()
        {
            var invoice = Invoice(ClientA.ID, ClientA);
            var payment = Payment(invoice, ClientB.ID, ClientB);
            var document = SupplierStatementReportBuilder.Build(
                new SupplierStatementSnapshot
                {
                    OfficeName = "مكتب تجريبي",
                    SupplierName = "مورد تجريبي",
                    ClientFilterName = ClientA.OwnerName,
                    FromDate = new DateTime(2026, 1, 1),
                    ToDate = new DateTime(2026, 1, 31),
                    OpeningBalance = 0m,
                    Invoices = new List<PurchaseInvoice> { invoice },
                    Payments = new List<SupplierPayment> { payment },
                    IssuedAt = new DateTime(2026, 2, 1),
                    UserName = "مستخدم تجريبي"
                });

            Assert.Empty(document.Validate());
            var summary = Assert.IsType<SummarySection>(document.Sections[0]);
            // افتتاحي 0 + مدين 1,000 − دائن 400 = 600 (الدفعة مرة واحدة)
            Assert.Equal(new decimal?[] { 0m, 1000m, 400m, 600m },
                summary.Metrics.Select(m => m.Value.Number).ToArray());
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("تُحسب الدفعة مرة واحدة"));

            var paymentsTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "دفتر الحركات");
            var paymentRow = paymentsTable.Rows
                .Where(r => r.Kind == ReportRowKind.Data)
                .Single(r => r.Cells[5].Number == 400m);
            Assert.Contains("تنبيه", paymentRow.Cells[3].Text);
            Assert.Contains(ClientB.OwnerName, paymentRow.Cells[3].Text);

            var notes = document.Sections.OfType<TextSection>()
                .Single(t => t.Title == "تنبيهات إسناد العملاء");
            Assert.Contains("pay-20", notes.Paragraphs.Single());
            Assert.Contains("لم تُحسب على العميل المسجل بالدفعة",
                notes.Paragraphs.Single());
        }

        /// <summary>
        /// ترجمة شرط الإسناد في EF/SQLite فعليًا على قاعدة اصطناعية مؤقتة:
        /// الدفعة المختلفة لا تظهر إلا لعميل الفاتورة، والدفعة بلا فاتورة
        /// والدفعة على فاتورة بلا عميل تظهران لعميلهما المسجل.
        /// </summary>
        [Fact]
        public void ForClientQuery_TranslatesAndCountsOnceInSqlite()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-attribution-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string dbPath = Path.Combine(dir, "synthetic.db");
            try
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={dbPath};Pooling=False").Options;
                using (var ctx = new AppDbContext(options))
                {
                    ctx.Database.EnsureCreated();
                    ctx.Clients.AddRange(
                        new Client { ID = 1, OwnerName = "عميل أ التجريبي" },
                        new Client { ID = 2, OwnerName = "عميل ب التجريبي" });
                    ctx.SuppliersOrContractors.Add(new SupplierOrContractor
                    {
                        ID = 3, Name = "مورد تجريبي", Type = "مورد"
                    });
                    ctx.PurchaseInvoices.AddRange(
                        new PurchaseInvoice
                        {
                            ID = 10, InvoiceNumber = "PI-TEST-10",
                            InvoiceDate = new DateTime(2026, 1, 10),
                            SupplierOrContractorId = 3, ClientId = 1,
                            TotalAmount = 1000m
                        },
                        new PurchaseInvoice
                        {
                            ID = 11, InvoiceNumber = "PI-TEST-11",
                            InvoiceDate = new DateTime(2026, 1, 11),
                            SupplierOrContractorId = 3, ClientId = null,
                            TotalAmount = 500m
                        });
                    ctx.SupplierPayments.AddRange(
                        // مختلفة: فاتورة أ، مسجلة على ب، 400
                        new SupplierPayment
                        {
                            ID = 20, TransactionNumber = "pay-20",
                            SupplierOrContractorId = 3, Amount = 400m,
                            PaymentDate = new DateTime(2026, 1, 20),
                            PaymentMethod = "كاش",
                            PurchaseInvoiceId = 10, CustomerId = 2
                        },
                        // فاتورة بلا عميل، مسجلة على ب، 100
                        new SupplierPayment
                        {
                            ID = 21, TransactionNumber = "pay-21",
                            SupplierOrContractorId = 3, Amount = 100m,
                            PaymentDate = new DateTime(2026, 1, 21),
                            PaymentMethod = "كاش",
                            PurchaseInvoiceId = 11, CustomerId = 2
                        },
                        // بلا فاتورة، مسجلة على ب، 50
                        new SupplierPayment
                        {
                            ID = 22, TransactionNumber = "pay-22",
                            SupplierOrContractorId = 3, Amount = 50m,
                            PaymentDate = new DateTime(2026, 1, 22),
                            PaymentMethod = "كاش", CustomerId = 2
                        });
                    ctx.SaveChanges();
                }

                using var read = new AppDbContext(options);
                decimal CreditFor(int clientId) => read.SupplierPayments
                    .AsNoTracking()
                    .Where(SupplierPaymentClientAttribution.ForClient(clientId))
                    .Sum(sp => (decimal?)sp.Amount) ?? 0m;

                Assert.Equal(400m, CreditFor(1)); // المختلفة على عميل الفاتورة
                Assert.Equal(150m, CreditFor(2)); // 100 + 50 فقط، بلا الـ400
                Assert.Equal(550m, CreditFor(1) + CreditFor(2)); // كل دفعة مرة
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, true); } catch { /* مؤقت */ }
            }
        }
    }
}
