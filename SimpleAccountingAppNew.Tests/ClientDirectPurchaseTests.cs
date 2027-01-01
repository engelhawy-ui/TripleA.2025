using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// النموذج الهجين لدفع العميل المباشر للمورد (بيانات اصطناعية فقط،
    /// قاعدة SQLite مؤقتة لكل اختبار — InMemory لا تصلح هنا لأن
    /// AppDbContext يستدعي SetCommandTimeout العلائقي في منشئه): فاتورة خامات 100,000 بنسبة إشراف 10% يدفعها العميل
    /// بنفسه، فتستحق أتعاب 10,000 فقط — بلا CostOfPurchase في حساب
    /// العميل، وبلا خزينة، وبلا SupplierPayment، لأن المكتب لم يمسّ
    /// قيمة الخامات. المستحق على العميل يزيد 10,000 (رصيده بالتعريف
    /// المعتمد وارد − منصرف = −10,000)، وقبض الأتعاب Income يصفّره.
    /// الاستحقاق Append-only بفروق Delta ومرآة Transaction واحدة.
    /// </summary>
    // مجموعة الصلاحيات (بلا توازٍ): حارس الحفظ المركزي في
    // AppDbContext يقرأ CurrentUser.LoggedInUser الثابت،
    // واختبارات أخرى تبدّل جلسته أثناء التوازي فتتسرب لدور
    // بلا حذف/تعديل إلى حفظ هذه الاختبارات متقطعًا.
    [Collection("PermissionService")]
    public class ClientDirectPurchaseTests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public DbContextOptions<AppDbContext> Options { get; }
            public AppDbContext Context { get; }
            public ClientDirectPurchaseService Service { get; }
            public Client Client { get; }
            public SupplierOrContractor Supplier { get; }
            public ProfessionalSupervisionContract Contract { get; }

            public Fixture(decimal contractPercentage = 10m)
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-client-direct-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                Options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(Options);
                Context.Database.EnsureCreated();
                Service = new ClientDirectPurchaseService(Context);

                Client = new Client
                {
                    ClientCode = "C-TEST",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01000000000"
                };
                Supplier = new SupplierOrContractor
                {
                    Name = "مورد خامات تجريبي",
                    Type = "مورد"
                };
                var engineer = new Engineer { Name = "مهندس تجريبي" };
                Context.Engineers.Add(engineer);
                Context.Clients.Add(Client);
                Context.SuppliersOrContractors.Add(Supplier);
                Context.SaveChanges();

                Contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = "SUP-TEST-1",
                    ClientId = Client.ID,
                    EngineerId = engineer.Id,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = contractPercentage
                };
                Context.ProfessionalSupervisionContracts.Add(Contract);
                Context.SaveChanges();
            }

            public PurchaseInvoice AddInvoice(
                PurchaseInvoicePayer payer = PurchaseInvoicePayer.ClientDirectPaid,
                bool approved = true,
                decimal total = 100000m,
                bool withContract = true,
                int? siteProjectId = null,
                string number = "PI-CD-1")
            {
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = number,
                    InvoiceDate = new DateTime(2026, 1, 10),
                    SupplierOrContractorId = Supplier.ID,
                    ClientId = Client.ID,
                    TotalAmount = total,
                    Payer = payer,
                    IsApproved = approved,
                    ApprovedAt = approved ? new DateTime(2026, 1, 11) : null,
                    SupervisionContractId = withContract ? Contract.ID : null,
                    SiteProjectId = siteProjectId,
                    Items = new List<PurchaseInvoiceItem>
                    {
                        new()
                        {
                            GeneralItem = "حديد تسليح",
                            ItemDescription = "حديد 16 مم",
                            Unit = "طن",
                            Quantity = 2m,
                            UnitPrice = total / 2m
                        }
                    }
                };
                Context.PurchaseInvoices.Add(invoice);
                Context.SaveChanges();
                return invoice;
            }

            public List<SupervisionFeeAccrual> AccrualRows(int invoiceId)
                => Context.SupervisionFeeAccruals.AsNoTracking()
                    .Where(a => a.SourceType
                                    == SupervisionAccrualSource.PurchaseInvoicePercentage
                                && a.SourceId == invoiceId)
                    .OrderBy(a => a.Id)
                    .ToList();

            public decimal AccrualNet(int invoiceId)
                => AccrualRows(invoiceId).Sum(a => a.Amount);

            public List<Transaction> Mirrors(int invoiceId)
                => Context.Transactions.AsNoTracking()
                    .Where(t => t.PurchaseInvoiceId == invoiceId
                                && t.Type == TransactionType.SupervisionFeeAccrual)
                    .OrderBy(t => t.ID)
                    .ToList();

            /// <summary>لا أثر نقدي عند المكتب: لا تكلفة، لا خزينة، لا دفعة مورد.</summary>
            public void AssertNoOfficeCashTrail(int invoiceId)
            {
                Assert.False(Context.Transactions.AsNoTracking().Any(t =>
                    t.PurchaseInvoiceId == invoiceId
                    && t.Type == TransactionType.CostOfPurchase),
                    "فاتورة العميل المباشر لا تولّد CostOfPurchase");
                Assert.Empty(Context.TreasuryTransactions.AsNoTracking().ToList());
                Assert.Empty(Context.SupplierPayments.AsNoTracking().ToList());
            }

            /// <summary>رصيد العميل من سياق جديد نظيف (تعريف وارد − منصرف).</summary>
            public decimal FreshClientBalance()
            {
                using var fresh = new AppDbContext(Options);
                var client = fresh.Clients
                    .Include(c => c.Transactions)
                    .Single(c => c.ID == Client.ID);
                return client.Balance;
            }

            public void Dispose()
            {
                Context.Dispose();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملف مؤقت؛ نظام التشغيل ينظفه لاحقًا */ }
            }
        }

        [Fact]
        public void CalculateFee_ExampleAndRounding()
        {
            // المثال المعتمد: 100,000 × 10% = 10,000 أتعاب فقط
            Assert.Equal(10000m, ClientDirectPurchaseService.CalculateFee(100000m, 10m));
            Assert.Equal(8000m, ClientDirectPurchaseService.CalculateFee(80000m, 10m));
            Assert.Equal(0m, ClientDirectPurchaseService.CalculateFee(100000m, 0m));
            // تقريب لقرشين
            Assert.Equal(3333.30m, ClientDirectPurchaseService.CalculateFee(33333m, 10m));
            var invoice = new PurchaseInvoice { TotalAmount = 100000m };
            Assert.Equal(10000m,
                ClientDirectPurchaseService.CalculateFee(invoice, 10m));
        }

        [Fact]
        public void ContractValues_AreStable()
        {
            // قيم مخزنة في القاعدة: لا يجوز أن تتزحزح
            Assert.Equal(0, (int)PurchaseInvoicePayer.Office);
            Assert.Equal(1, (int)PurchaseInvoicePayer.ClientDirectPaid);
            Assert.Equal(2, (int)PurchaseInvoicePayer.ClientDirectPayable);
            Assert.Equal(5, (int)SupervisionAccrualSource.PurchaseInvoicePercentage);
            // افتراضيات الفواتير القديمة: مكتب + معتمدة = السلوك التاريخي
            var legacy = new PurchaseInvoice();
            Assert.Equal(PurchaseInvoicePayer.Office, legacy.Payer);
            Assert.True(legacy.IsApproved);
            Assert.Null(legacy.AppliedFeePercentage);
        }

        [Fact]
        public async Task ApprovedClientDirectPaid_AccruesFeeOnly_NoOfficeCash()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice();

            decimal fee = await fx.Service.ReconcileInvoiceAsync(invoice, "مستخدم تجريبي");

            Assert.Equal(10000m, fee);
            var rows = fx.AccrualRows(invoice.ID);
            var row = Assert.Single(rows);
            Assert.Equal(10000m, row.Amount);
            Assert.Equal(100000m, row.BasisAmount);
            Assert.Equal(10m, row.AppliedPercentage);
            Assert.Equal(fx.Contract.ID, row.SupervisionContractId);
            Assert.Null(row.SiteProjectId);
            Assert.Equal(10000m, fx.AccrualNet(invoice.ID));

            var mirror = Assert.Single(fx.Mirrors(invoice.ID));
            Assert.Equal(10000m, mirror.Amount);
            Assert.Equal(fx.Client.ID, mirror.ClientId);

            fx.AssertNoOfficeCashTrail(invoice.ID);
            Assert.True(invoice.IsPaid);
            Assert.Equal(10m, invoice.AppliedFeePercentage);
            // المستحق على العميل +10,000؛ رصيده (وارد − منصرف) = −10,000
            Assert.Equal(-10000m, fx.FreshClientBalance());

            // التسوية مكررة بلا تغيير: لا صف جديد ولا مرآة ثانية
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));
            Assert.Single(fx.AccrualRows(invoice.ID));
            Assert.Single(fx.Mirrors(invoice.ID));
        }

        [Fact]
        public async Task ClientDirectPayable_SameFee_InvoiceUnpaid()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice(PurchaseInvoicePayer.ClientDirectPayable);

            decimal fee = await fx.Service.ReconcileInvoiceAsync(invoice);

            // الأتعاب نفسها؛ الفرق حالة السداد للمورد فقط
            Assert.Equal(10000m, fee);
            Assert.Equal(10000m, fx.AccrualNet(invoice.ID));
            Assert.Equal(10000m, Assert.Single(fx.Mirrors(invoice.ID)).Amount);
            Assert.False(invoice.IsPaid);
            fx.AssertNoOfficeCashTrail(invoice.ID);
            Assert.Equal(-10000m, fx.FreshClientBalance());
        }

        [Fact]
        public async Task Unapproved_Zero_ThenApprovalAccrues()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice(approved: false);

            Assert.Equal(0m, await fx.Service.ReconcileInvoiceAsync(invoice));
            Assert.Empty(fx.AccrualRows(invoice.ID));
            Assert.Empty(fx.Mirrors(invoice.ID));
            Assert.Null(invoice.ApprovedAt);
            Assert.Equal(0m, fx.FreshClientBalance());
            fx.AssertNoOfficeCashTrail(invoice.ID);

            invoice.IsApproved = true;
            invoice.ApprovedAt = new DateTime(2026, 1, 12);
            fx.Context.SaveChanges();

            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));
            Assert.Equal(10000m, fx.AccrualNet(invoice.ID));
            Assert.Equal(10000m, Assert.Single(fx.Mirrors(invoice.ID)).Amount);
            Assert.Equal(-10000m, fx.FreshClientBalance());
        }

        [Fact]
        public async Task EditReturnDiscount_To80000_DeltaMinus2000_Net8000()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice();
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));

            // تعديل/مرتجع/خصم ممثل في صافي الفاتورة المسجل: 100,000 ← 80,000
            invoice.TotalAmount = 80000m;
            fx.Context.SaveChanges();

            Assert.Equal(8000m, await fx.Service.ReconcileInvoiceAsync(invoice));
            var rows = fx.AccrualRows(invoice.ID);
            Assert.Equal(new[] { 10000m, -2000m },
                rows.Select(r => r.Amount).ToArray());
            Assert.Equal(8000m, fx.AccrualNet(invoice.ID));
            // مرآة واحدة محدثة بالصافي، لا مرآتان
            Assert.Equal(8000m, Assert.Single(fx.Mirrors(invoice.ID)).Amount);
            Assert.Equal(-8000m, fx.FreshClientBalance());
            fx.AssertNoOfficeCashTrail(invoice.ID);
        }

        [Fact]
        public async Task ContractPercentageChange_KeepsPast_InvoiceEditUsesFrozen()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice();
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));

            // رفع نسبة العقد بعد الاستحقاق لا يعيد تسعير الماضي
            fx.Contract.FeesPercentage = 15m;
            fx.Context.SaveChanges();
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));
            Assert.Single(fx.AccrualRows(invoice.ID));

            // وتعديل الفاتورة يستخدم النسبة المجمّدة 10% لا الحالية 15%
            invoice.TotalAmount = 80000m;
            fx.Context.SaveChanges();
            Assert.Equal(8000m, await fx.Service.ReconcileInvoiceAsync(invoice));
            var rows = fx.AccrualRows(invoice.ID);
            Assert.Equal(new[] { 10000m, -2000m },
                rows.Select(r => r.Amount).ToArray());
            Assert.All(rows, r => Assert.Equal(10m, r.AppliedPercentage));
            Assert.Equal(10m, invoice.AppliedFeePercentage);
        }

        [Fact]
        public async Task Unapprove_ReversesToZero_NoOrphanMirror()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice();
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));

            invoice.IsApproved = false;
            fx.Context.SaveChanges();

            Assert.Equal(0m, await fx.Service.ReconcileInvoiceAsync(invoice));
            Assert.Equal(new[] { 10000m, -10000m },
                fx.AccrualRows(invoice.ID).Select(r => r.Amount).ToArray());
            Assert.Equal(0m, fx.AccrualNet(invoice.ID));
            Assert.Empty(fx.Mirrors(invoice.ID));
            Assert.Equal(0m, fx.FreshClientBalance());
            fx.AssertNoOfficeCashTrail(invoice.ID);
        }

        [Fact]
        public async Task Delete_PrepareDeleteReversesToZero_NoOrphanMirror()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice();
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));
            int invoiceId = invoice.ID;

            Assert.Equal(0m, await fx.Service.PrepareDeleteAsync(invoice, "مستخدم تجريبي"));
            Assert.Equal(0m, fx.AccrualNet(invoiceId));
            Assert.Empty(fx.Mirrors(invoiceId));

            // لا حذف نهائي لفاتورة مسجلة: العكس لصفر هو
            // المسار، والحذف الفيزيائي مرفوض عربيًا والصف
            // باقٍ ظاهرًا في الكشف
            fx.Context.PurchaseInvoices.Remove(invoice);
            var deleteEx = Assert.Throws<InvalidOperationException>(
                () => fx.Context.SaveChanges());
            Assert.Contains("لا حذف نهائي", deleteEx.Message);
            Assert.True(fx.Context.PurchaseInvoices.AsNoTracking()
                .Any(i => i.ID == invoiceId));
            // لا مرآة يتيمة وسجل الاستحقاق صافي صفر بعد العكس
            Assert.Empty(fx.Mirrors(invoiceId));
            Assert.Equal(0m, fx.AccrualNet(invoiceId));
            Assert.Equal(0m, fx.FreshClientBalance());
            fx.AssertNoOfficeCashTrail(invoiceId);
        }

        [Fact]
        public async Task OfficeInvoice_NoFeeAccrual_LegacyBehaviorUnchanged()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice(PurchaseInvoicePayer.Office);
            // حركة التكلفة التاريخية التي يملكها مسار المشتريات
            fx.Context.Transactions.Add(new Transaction
            {
                PaymentCode = invoice.InvoiceNumber,
                Item = "تكلفة مشتريات",
                Amount = 100000m,
                Date = invoice.InvoiceDate,
                Type = TransactionType.CostOfPurchase,
                ClientId = fx.Client.ID,
                PurchaseInvoiceId = invoice.ID
            });
            fx.Context.SaveChanges();

            Assert.Equal(0m, await fx.Service.ReconcileInvoiceAsync(invoice));

            Assert.Empty(fx.AccrualRows(invoice.ID));
            Assert.Empty(fx.Mirrors(invoice.ID));
            // التكلفة التاريخية لم تُمس، وحالة السداد لم تُفرض
            var cost = Assert.Single(fx.Context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.CostOfPurchase).ToList());
            Assert.Equal(100000m, cost.Amount);
            Assert.False(invoice.IsPaid);
            Assert.Null(invoice.AppliedFeePercentage);
        }

        [Fact]
        public async Task FeeCollection_Income10000_Once_ZeroesReceivable()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice();
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));
            Assert.Equal(-10000m, fx.FreshClientBalance());

            // قبض الأتعاب وارد عادي مرة واحدة
            fx.Context.Transactions.Add(new Transaction
            {
                PaymentCode = "كاش",
                Item = "قبض أتعاب إشراف عن خامات دفعها العميل مباشرة",
                Amount = 10000m,
                Date = new DateTime(2026, 1, 20),
                Type = TransactionType.Income,
                ClientId = fx.Client.ID
            });
            fx.Context.SaveChanges();

            Assert.Equal(0m, fx.FreshClientBalance());

            // إعادة التسوية لا تكرر المرآة ولا القبض ولا تحرك الرصيد
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));
            Assert.Single(fx.Mirrors(invoice.ID));
            Assert.Single(fx.Context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.Income).ToList());
            Assert.Equal(0m, fx.FreshClientBalance());
        }

        [Fact]
        public async Task WithSiteProject_AccrualCarriesProjectAndContract()
        {
            using var fx = new Fixture();
            var projectType = new SiteProjectType { TypeName = "سكني تجريبي" };
            fx.Context.SiteProjectTypes.Add(projectType);
            fx.Context.SaveChanges();
            var project = new SiteProject
            {
                ProjectCode = "PRJ-TEST-1",
                ProjectName = "مشروع تجريبي",
                ClientId = fx.Client.ID,
                SiteAddress = "عنوان تجريبي",
                ProjectTypeId = projectType.Id,
                SupervisionContractId = fx.Contract.ID,
                Status = "جارٍ"
            };
            fx.Context.SiteProjects.Add(project);
            fx.Context.SaveChanges();

            var invoice = fx.AddInvoice(siteProjectId: project.Id);
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));

            var row = Assert.Single(fx.AccrualRows(invoice.ID));
            Assert.Equal(project.Id, row.SiteProjectId);
            Assert.Equal(fx.Contract.ID, row.SupervisionContractId);
        }

        [Fact]
        public async Task ClientStatement_FeeInBalance_MaterialsDocumentaryOnly()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice();
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(invoice));

            // لقطة الكشف كما يحمّلها التطبيق: حركات العميل + فواتيره المباشرة
            using var fresh = new AppDbContext(fx.Options);
            var client = fresh.Clients.AsNoTracking()
                .Single(c => c.ID == fx.Client.ID);
            var transactions = fresh.Transactions.AsNoTracking()
                .Where(t => t.ClientId == fx.Client.ID)
                .ToList();
            var directInvoices = fresh.PurchaseInvoices.AsNoTracking()
                .Where(pi => pi.ClientId == fx.Client.ID
                             && pi.Payer != PurchaseInvoicePayer.Office)
                .Include(pi => pi.Items)
                .Include(pi => pi.SupplierOrContractor)
                .ToList();

            var snapshot = new ClientStatementSnapshot(
                client, transactions, new DateTime(2026, 1, 31),
                "مكتب تجريبي", null, directInvoices,
                new Dictionary<int, string>
                    { [fx.Contract.ID] = fx.Contract.ContractNumber });

            var totals = ClientStatementReportBuilder.Totals(snapshot);
            Assert.Equal(0m, totals.Income);
            Assert.Equal(0m, totals.Expense);           // لا تكلفة مكتب
            Assert.Equal(10000m, totals.SupervisionFees);
            Assert.Equal(-10000m, totals.Remaining);    // الأتعاب فقط، لا 100,000

            var document = ClientStatementReportBuilder.Build(snapshot);
            Assert.Empty(document.Validate());
            var summary = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "ملخص الحساب");
            decimal Metric(string label) => summary.Metrics
                .Single(m => m.Label == label).Value.Number ?? -1m;
            Assert.Equal(10000m,
                Metric("أتعاب إشراف مستحقة (عن خامات دفعها العميل مباشرة)"));
            Assert.Equal(-10000m,
                Metric("الرصيد المتبقي (وارد − مصروفات مكتب − أتعاب مستحقة)"));
            Assert.Equal(100000m,
                Metric("تكاليف دفعها العميل مباشرة (خارج وارد/منصرف النقدي)"));
            Assert.Equal(110000m,
                Metric("إجمالي ما تحمله العميل عنها (التكاليف + الأتعاب المستحقة)"));
            // قسم توثيقي مستقل للخامات ببنودها
            Assert.Contains(document.Sections.OfType<GroupSection>(),
                g => g.Title == "تكاليف دفعها العميل مباشرة");
        }

        [Fact]
        public async Task SupplierStatement_ClientDirectDocumentary_OutsideOfficeBalance()
        {
            using var fx = new Fixture();
            var directPaid = fx.AddInvoice(number: "PI-CD-PAID");
            var directPayable = fx.AddInvoice(
                PurchaseInvoicePayer.ClientDirectPayable,
                total: 40000m, number: "PI-CD-PAYABLE");
            var office = fx.AddInvoice(PurchaseInvoicePayer.Office,
                total: 50000m, number: "PI-OFFICE");
            Assert.Equal(10000m, await fx.Service.ReconcileInvoiceAsync(directPaid));
            Assert.Equal(4000m, await fx.Service.ReconcileInvoiceAsync(directPayable));

            using var fresh = new AppDbContext(fx.Options);
            var invoices = fresh.PurchaseInvoices.AsNoTracking()
                .Include(pi => pi.Items)
                .Include(pi => pi.Client)
                .ToList();
            var document = SupplierStatementReportBuilder.Build(
                new SupplierStatementSnapshot
                {
                    OfficeName = "مكتب تجريبي",
                    SupplierName = fx.Supplier.Name,
                    FromDate = new DateTime(2026, 1, 1),
                    ToDate = new DateTime(2026, 1, 31),
                    OpeningBalance = 0m,
                    Invoices = invoices,
                    Payments = new List<SupplierPayment>(),
                    IssuedAt = new DateTime(2026, 2, 1),
                    UserName = "مستخدم تجريبي"
                });

            Assert.Empty(document.Validate());
            var summary = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "ملخص الحساب");
            decimal Metric(string label) => summary.Metrics
                .Single(m => m.Label == label).Value.Number ?? -1m;
            // مدين المكتب فاتورته وحده؛ فواتير العميل لا تصنع مديونية مكتب
            Assert.Equal(50000m,
                Metric("إجمالي المستحقات خلال الفترة (مدين — فواتير مكتب ومستخلصات مقاولين)"));
            Assert.Equal(0m, Metric("إجمالي المدفوعات خلال الفترة (دائن — مدفوعات وخصومات/إشعارات مستخلصات)"));
            Assert.Equal(50000m, Metric("الرصيد النهائي المستحق على المكتب"));
            Assert.Equal(140000m,
                Metric("فواتير دفعها العميل مباشرة — إجمالي توثيقي خارج الرصيد"));
            Assert.Equal(100000m, Metric("منها مسددة من العميل للمورد"));
            Assert.Equal(40000m,
                Metric("منها مستحقة على العميل للمورد (لا على المكتب)"));
            Assert.Contains(document.Sections.OfType<SummarySection>(),
                s => s.Title
                     == "فواتير دفعها العميل مباشرة (توثيقية — خارج رصيد المكتب)");
            _ = office;
        }
    }
}
