using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند الأرقام الغلط — ثلاثة تعريفات كانت تنحرف عن مصدرها:
    ///  1) تنبيه مستحق المورد كان يجمع كل الفواتير والدفعات،
    ///     فيصنع مديونية من فواتير دفعها العميل مباشرة. الآن
    ///     بنفس تعريف كشف المورد: فواتير Office فقط، ودفعات بلا
    ///     فاتورة أو مرتبطة بفاتورة Office (المرتبطة خطأً بفاتورة
    ///     عميل مباشرة مستبعدة من الدائن كما في الكشف).
    ///  2) تنبيه عجز الخزينة كان بمجاميع الأنواع (دخل − مصروفات
    ///     حسب النوع)، لا بالرصيد الرسمي كاش+بنك+محفظة+عهد عبر
    ///     TreasuryBalanceService مع استبعاد مرآة أتعاب الإشراف.
    ///  3) ملاحظات/أمثلة AI المحاسبية كانت نصًا يدويًا متقادمًا
    ///     (رصيد عميل بلا مرآة، رصيد مورد بلا فلتر دافع، إيرادات
    ///     بوارد فقط). الآن مولّدة من ثوابت FinancialSummaryService
    ///     وأرقام التعدادات عبر AiAccountingNotes.
    /// بيانات اصطناعية فقط، قاعدة SQLite مؤقتة لكل سيناريو.
    /// </summary>
    [Collection("PermissionService")]
    public class WrongNumbersFixTests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public AppDbContext Context { get; }
            public SupplierOrContractor Supplier { get; }

            public Fixture()
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-wrong-numbers-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();

                Supplier = new SupplierOrContractor
                {
                    Name = "مورد تجريبي",
                    Type = "مورد"
                };
                Context.SuppliersOrContractors.Add(Supplier);
                Context.SaveChanges();
            }

            public PurchaseInvoice AddInvoice(
                string number, decimal total, PurchaseInvoicePayer payer)
            {
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = number,
                    InvoiceDate = DateTime.Today,
                    SupplierOrContractorId = Supplier.ID,
                    TotalAmount = total,
                    Payer = payer
                };
                Context.PurchaseInvoices.Add(invoice);
                Context.SaveChanges();
                return invoice;
            }

            public void AddPayment(
                string number, decimal amount, PurchaseInvoice? invoice = null)
            {
                Context.SupplierPayments.Add(new SupplierPayment
                {
                    TransactionNumber = number,
                    SupplierOrContractorId = Supplier.ID,
                    Amount = amount,
                    PaymentDate = DateTime.Today,
                    PaymentMethod = "كاش",
                    PurchaseInvoiceId = invoice?.ID,
                    PurchaseInvoice = invoice
                });
                Context.SaveChanges();
            }

            public void AddTreasury(
                TransactionType type, decimal amount,
                string? fromAccount, string? toAccount)
            {
                Context.TreasuryTransactions.Add(new TreasuryTransaction
                {
                    Type = type,
                    Date = DateTime.Today,
                    Amount = amount,
                    FromAccount = fromAccount,
                    ToAccount = toAccount
                });
                Context.SaveChanges();
            }

            /// <summary>خزينة رسمية فوق حد العجز حتى لا يتداخل تنبيهها مع تنبيه المورد.</summary>
            public void SeedHealthyTreasury() =>
                AddTreasury(TransactionType.Deposit, 100000m,
                    "جهة خارجية", TreasuryBalanceService.CashAccount);

            public List<Notification> RunChecks(NotificationType type)
            {
                new NotificationService(Context).CheckAndGenerateNotifications();
                return Context.Notifications.AsNoTracking()
                    .Where(n => n.Type == type)
                    .ToList();
            }

            public void Dispose()
            {
                Context.Dispose();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملف مؤقت — فشل الحذف لا يفشل الاختبار */ }
            }
        }

        // ---------- 1) مستحق المورد: فواتير العميل المباشرة خارجة ----------

        [Fact]
        public void SupplierAlert_ClientDirectInvoicesOnly_NoAlert()
        {
            using var fx = new Fixture();
            fx.SeedHealthyTreasury();
            // مسددة ومستحقة على العميل معًا: لا مديونية على المكتب
            fx.AddInvoice("PI-CD-PAID", 100000m, PurchaseInvoicePayer.ClientDirectPaid);
            fx.AddInvoice("PI-CD-PAYABLE", 50000m, PurchaseInvoicePayer.ClientDirectPayable);

            Assert.Empty(fx.RunChecks(NotificationType.SupplierOverdue));
        }

        [Fact]
        public void SupplierAlert_ErroneousPaymentOnClientDirectInvoice_NotCredited()
        {
            using var fx = new Fixture();
            fx.SeedHealthyTreasury();
            fx.AddInvoice("PI-OFFICE", 2000m, PurchaseInvoicePayer.Office);
            var direct = fx.AddInvoice(
                "PI-CD", 100000m, PurchaseInvoicePayer.ClientDirectPaid);
            // دفعة خاطئة مرتبطة بفاتورة العميل المباشرة: كشف المورد
            // يستبعدها من الدائن، فالمستحق يبقى 2000 ويُطلَق التنبيه
            // (لو حُسبت لصار الرصيد سالبًا وسكت التنبيه، ولو حُسبت
            // الفاتورة لصار المستحق 102000).
            fx.AddPayment("PAY-ERR", 5000m, direct);

            var alert = Assert.Single(fx.RunChecks(NotificationType.SupplierOverdue));
            Assert.Contains($"{2000m:N2}", alert.Message);
            Assert.Equal(fx.Supplier.ID, alert.RelatedEntityId);
        }

        [Fact]
        public void SupplierAlert_UnlinkedAndOfficeLinkedPayments_Credited()
        {
            using var fx = new Fixture();
            fx.SeedHealthyTreasury();
            var office = fx.AddInvoice("PI-OFFICE", 6000m, PurchaseInvoicePayer.Office);
            fx.AddInvoice("PI-CD", 100000m, PurchaseInvoicePayer.ClientDirectPayable);
            fx.AddPayment("PAY-UNLINKED", 3000m);
            fx.AddPayment("PAY-LINKED", 2500m, office);
            // المستحق بتعريف الكشف: 6000 − (3000+2500) = 500 ≤ الحد
            Assert.Empty(fx.RunChecks(NotificationType.SupplierOverdue));
        }

        [Fact]
        public void SupplierBalanceDefinitions_AreTheStatementOnes()
        {
            Assert.Equal(PurchaseInvoicePayer.Office,
                FinancialSummaryService.SupplierDebtPayer);

            var isCredited = FinancialSummaryService
                .SupplierBalancePaymentFilter.Compile();
            Assert.True(isCredited(new SupplierPayment()));
            Assert.True(isCredited(new SupplierPayment
            {
                PurchaseInvoice = new PurchaseInvoice
                { Payer = PurchaseInvoicePayer.Office }
            }));
            Assert.False(isCredited(new SupplierPayment
            {
                PurchaseInvoice = new PurchaseInvoice
                { Payer = PurchaseInvoicePayer.ClientDirectPaid }
            }));
            Assert.False(isCredited(new SupplierPayment
            {
                PurchaseInvoice = new PurchaseInvoice
                { Payer = PurchaseInvoicePayer.ClientDirectPayable }
            }));
        }

        // ---------- 2) عجز الخزينة: الرصيد الرسمي لا مجاميع الأنواع ----------

        [Fact]
        public void TreasuryAlert_OfficialBalanceHealthy_TypeSumsWouldAlert_NoAlert()
        {
            using var fx = new Fixture();
            // مال داخل حسابات رسمية (كاش + عهدة فرد) بنوع خارج
            // مجموعتي الدخل/المصروفات حسب النوع: مجاميع الأنواع
            // صفر فكانت تُطلق العجز، والرسمي 6000+4000 فوق الحد.
            fx.AddTreasury(TransactionType.Other, 6000m,
                "جهة خارجية", TreasuryBalanceService.CashAccount);
            fx.AddTreasury(TransactionType.Other, 4000m,
                "جهة خارجية", TreasuryBalanceService.CustodyMarker + " مشرف تجريبي");

            Assert.Empty(fx.RunChecks(NotificationType.TreasuryShortage));
        }

        [Fact]
        public void TreasuryAlert_TypeIncomeOutsideOfficialAccounts_Alerts()
        {
            using var fx = new Fixture();
            // وارد ضخم بين حسابين غير رسميين: مجاميع الأنواع تراه
            // دخلًا فتسكت، والرسمي صفر فيُطلَق العجز.
            fx.AddTreasury(TransactionType.Income, 100000m,
                "جهة خارجية", "حساب غير رسمي");

            var alert = Assert.Single(fx.RunChecks(NotificationType.TreasuryShortage));
            Assert.Contains("كاش+بنك+محفظة+عهد", alert.Message);
        }

        [Fact]
        public void TreasuryAlert_SupervisionMirrorRow_ExcludedFromOfficial()
        {
            using var fx = new Fixture();
            fx.AddTreasury(TransactionType.Deposit, 100m,
                "جهة خارجية", TreasuryBalanceService.CashAccount);
            // مرآة أتعاب ظهرت خطأً في حركات الخزينة نحو الكاش:
            // لا ترفع الرسمي فوق الحد (يبقى 100).
            fx.AddTreasury(TransactionType.SupervisionFeeAccrual, 100000m,
                "جهة خارجية", TreasuryBalanceService.CashAccount);

            Assert.Single(fx.RunChecks(NotificationType.TreasuryShortage));
        }

        // ---------- 3) ملاحظات/أمثلة AI من الثوابت ----------

        private static string SqlList(IEnumerable<TransactionType> types) =>
            string.Join(",", types.Select(
                t => ((int)t).ToString(CultureInfo.InvariantCulture)));

        [Fact]
        public void ClientBalanceConstants_IncludeMirrorAsDebit()
        {
            Assert.Equal(
                new[] { TransactionType.Income },
                FinancialSummaryService.ClientBalanceCreditTypes);
            Assert.Equal(
                new[]
                {
                    TransactionType.Expense,
                    TransactionType.CostOfPurchase,
                    TransactionType.SupervisionFeeAccrual
                },
                FinancialSummaryService.ClientBalanceDebitTypes);
            Assert.True(FinancialSummaryService.IsClientBalanceDebitType(
                TransactionType.SupervisionFeeAccrual));
            // مرآة الخصم على العميل ليست مصروف مكتب على أي أساس
            foreach (var basis in Enum.GetValues<FinancialBasis>())
            {
                Assert.Equal(FinancialDirection.Outside,
                    FinancialSummaryService.DirectionOf(
                        TransactionType.SupervisionFeeAccrual, basis));
            }
        }

        [Fact]
        public void AiNotes_ClientBalanceContainsMirrorDebit_AndSupplierPayerFilter()
        {
            var notes = AiAccountingNotes.BusinessNotes;
            var credit = SqlList(FinancialSummaryService.ClientBalanceCreditTypes);
            var debit = SqlList(FinancialSummaryService.ClientBalanceDebitTypes);
            var mirror = SqlList(FinancialSummaryService.NonCashMirrorTypes);
            var officePayer = ((int)FinancialSummaryService.SupplierDebtPayer)
                .ToString(CultureInfo.InvariantCulture);

            // رصيد عميل: وارد ناقص (مصروف/مشتريات/مرآة) والمرآة خصمًا
            Assert.Contains($"Type IN ({credit})", notes);
            Assert.Contains($"Type IN ({debit})", notes);
            Assert.Contains("مرآة أتعاب الإشراف تُخصم من رصيد العميل", notes);
            Assert.Contains(
                ((int)TransactionType.SupervisionFeeAccrual)
                    .ToString(CultureInfo.InvariantCulture),
                debit);

            // رصيد مورد: فلتر الدافع Office للفواتير والدفعات معًا
            Assert.Contains($"Payer = {officePayer}", notes);
            Assert.Contains("PurchaseInvoiceId IS NULL", notes);
            Assert.Contains("ليست مديونية على المكتب", notes);

            // دخل/مصروفات/مرآة بأرقام الثوابت، وكتالوج أنواع كامل
            Assert.Contains(
                $"Type IN ({SqlList(FinancialSummaryService.IncomeTypes)})", notes);
            Assert.Contains(
                $"Type IN ({SqlList(FinancialSummaryService.ExpenseTypes(FinancialBasis.Operating))})",
                notes);
            Assert.Contains(
                $"Type IN ({SqlList(FinancialSummaryService.ExpenseTypes(FinancialBasis.TreasuryByType))})",
                notes);
            Assert.Contains($"Type IN ({mirror})", notes);
            foreach (var type in Enum.GetValues<TransactionType>())
            {
                Assert.Contains(
                    $"{((int)type).ToString(CultureInfo.InvariantCulture)}=",
                    notes);
            }

            // لا الصيغ المتقادمة
            Assert.DoesNotContain("Type=0 ناقص مجموع Type=1 وType=2", notes);
            Assert.DoesNotContain(
                "مجموع فواتيره في PurchaseInvoices ناقص مجموع دفعاته في SupplierPayments.",
                notes);
        }

        [Fact]
        public void AiExamples_GeneratedFromSameConstants()
        {
            var examples = AiAccountingNotes.FewShotExamples;
            var credit = SqlList(FinancialSummaryService.ClientBalanceCreditTypes);
            var debit = SqlList(FinancialSummaryService.ClientBalanceDebitTypes);
            var income = SqlList(FinancialSummaryService.IncomeTypes);
            var mirror = SqlList(FinancialSummaryService.NonCashMirrorTypes);
            var officePayer = ((int)FinancialSummaryService.SupplierDebtPayer)
                .ToString(CultureInfo.InvariantCulture);

            // أكبر عميل رصيدًا: المرآة داخل قائمة الخصم
            Assert.Contains($"t.Type IN ({credit})", examples);
            Assert.Contains($"t.Type IN ({credit},{debit})", examples);
            // إيرادات الشهر بالدخل الموحّد لا بالوارد وحده
            Assert.Contains($"Type IN ({income})", examples);
            Assert.DoesNotContain("WHERE Type = 0", examples);
            Assert.DoesNotContain("t.Type IN (0,1,2)", examples);
            // مستحق المورد بفلتر الدافع في الفواتير والدفعات
            Assert.Contains($"pi.Payer = {officePayer}", examples);
            Assert.Contains($"lpi.Payer = {officePayer}", examples);
            Assert.Contains("sp.PurchaseInvoiceId IS NULL", examples);
            // رصيد الخزينة الرسمي بالحسابات مع استبعاد المرآة
            Assert.Contains(TreasuryBalanceService.CashAccount, examples);
            Assert.Contains(TreasuryBalanceService.BankAccount, examples);
            Assert.Contains(TreasuryBalanceService.WalletAccount, examples);
            Assert.Contains(TreasuryBalanceService.CustodyMarker, examples);
            Assert.Contains($"Type NOT IN ({mirror})", examples);
        }
    }
}
