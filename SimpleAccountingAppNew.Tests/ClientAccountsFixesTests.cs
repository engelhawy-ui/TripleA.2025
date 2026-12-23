using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات حسابات العملاء (بيانات اصطناعية فقط، قاعدة SQLite مؤقتة):
    /// تطبيع رقم/رابط واتساب كدالة نقية، قرار الرجوع بعد المشتريات،
    /// حل عقد النسبة/مشروع الموقع تلقائيًا والسؤال عند التعدد فقط،
    /// وإنشاء إضافة سريعة لخامات دفعها العميل: أتعاب صحيحة عبر خدمة
    /// الدفع المباشر، بلا خزينة ولا مديونية مورد ولا CostOfPurchase،
    /// ومورد نظامي واحد «غير معروف» للاسم الحر/غير المعروف.
    /// </summary>
    [Collection("PermissionService")]
    public class ClientAccountsFixesTests
    {
        // ---------------- واتساب: تطبيع ورابط ----------------

        [Theory]
        [InlineData("01001234567", "201001234567")]
        [InlineData("0100 123 4567", "201001234567")]
        [InlineData("+20 100 123 4567", "201001234567")]
        [InlineData("00201001234567", "201001234567")]
        [InlineData("201001234567", "201001234567")]
        [InlineData("1001234567", "201001234567")]          // بلا صفر البداية
        [InlineData("٠١٠٠١٢٣٤٥٦٧", "201001234567")]        // أرقام عربية
        [InlineData("01551234567", "201551234567")]
        [InlineData("+966512345678", "966512345678")]       // دولي
        [InlineData("00966512345678", "966512345678")]
        [InlineData("971501234567", "971501234567")]        // دولي بلا +
        public void WhatsAppNormalize_ValidForms(string raw, string expected)
        {
            var result = WhatsAppPhoneNormalizer.Normalize(raw);
            Assert.True(result.IsValid, result.ErrorMessage);
            Assert.Equal(expected, result.InternationalDigits);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("0100123")]              // محمول ناقص
        [InlineData("01301234567")]          // بادئة محمول غير موجودة
        [InlineData("12345")]                // قصير بلا كود دولة
        [InlineData("0100-ABC-4567")]        // حروف
        [InlineData("+20100123")]            // دولي مصري ناقص
        public void WhatsAppNormalize_InvalidForms_ArabicError(string? raw)
        {
            var result = WhatsAppPhoneNormalizer.Normalize(raw);
            Assert.False(result.IsValid);
            Assert.Null(result.InternationalDigits);
            Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        }

        [Fact]
        public void WhatsAppUrl_OfficialWaMe_TextEncoded()
        {
            string url = WhatsAppPhoneNormalizer.BuildWaMeUrl(
                "201001234567", "كشف حساب\nالرصيد: 1,000 ج.م");
            Assert.StartsWith("https://wa.me/201001234567?text=", url);
            Assert.Contains(Uri.EscapeDataString("كشف حساب\nالرصيد: 1,000 ج.م"), url);
            Assert.DoesNotContain("web.whatsapp.com", url);
            Assert.Equal("https://wa.me/201001234567",
                WhatsAppPhoneNormalizer.BuildWaMeUrl("201001234567", ""));
        }

        [Theory]
        [InlineData("50000", 50000)]
        [InlineData("٥٠٠٠٠", 50000)]
        [InlineData("50,000", 50000)]
        [InlineData("12.5", 12.5)]
        [InlineData("12,5", 12.5)]
        [InlineData("١٢٫٥", 12.5)]
        public void MoneyParser_ArabicAndWesternDigits(string text, decimal expected)
            => Assert.Equal(expected, MoneyTextParser.TryParse(text));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        public void MoneyParser_EmptyOrText_Null(string? text)
            => Assert.Null(MoneyTextParser.TryParse(text));

        // ---------------- التنقل منطقيًا ----------------

        [Theory]
        [InlineData(false, 0, true)]    // أُغلقت المشتريات ولا وجهة أخرى: ارجع
        [InlineData(false, 1, false)]   // تنقّل بنفسه لوجهة مفتوحة: لا نافذة ثانية
        [InlineData(true, 0, false)]    // رجعنا مرة: لا تكرار
        public void Navigation_ReturnDecision(bool returned, int others, bool expected)
            => Assert.Equal(expected,
                ClientAccountsNavigationLogic.ShouldReturnToAccounts(returned, others));

        // ---------------- حل العقد/المشروع ----------------

        private static QuickContractOption Contract(int id, decimal pct = 10m)
            => new(id, $"عقد {id}", pct);

        private static QuickProjectOption Project(int id, int? contractId = null)
            => new(id, $"مشروع {id}", contractId);

        [Fact]
        public void ResolveLinks_NoContract_ArabicError()
        {
            var r = QuickClientDirectMaterialService.ResolveLinks(
                Array.Empty<QuickContractOption>(), Array.Empty<QuickProjectOption>());
            Assert.False(string.IsNullOrWhiteSpace(r.ErrorMessage));
            Assert.Null(r.ContractId);
        }

        [Fact]
        public void ResolveLinks_SingleContractAndProject_AutoBoth()
        {
            var r = QuickClientDirectMaterialService.ResolveLinks(
                new[] { Contract(1) }, new[] { Project(7, 1) });
            Assert.Equal(1, r.ContractId);
            Assert.False(r.ContractNeedsChoice);
            Assert.Equal(7, r.ProjectId);
            Assert.False(r.ProjectNeedsChoice);
        }

        [Fact]
        public void ResolveLinks_MultipleContracts_ProjectDeterminesContract()
        {
            var r = QuickClientDirectMaterialService.ResolveLinks(
                new[] { Contract(1), Contract(2) }, new[] { Project(7, 2) });
            Assert.Equal(2, r.ContractId);
            Assert.False(r.ContractNeedsChoice);
            Assert.Equal(7, r.ProjectId);
        }

        [Fact]
        public void ResolveLinks_MultipleContractsNoProject_AskContractOnly()
        {
            var r = QuickClientDirectMaterialService.ResolveLinks(
                new[] { Contract(1), Contract(2) },
                Array.Empty<QuickProjectOption>());
            Assert.True(r.ContractNeedsChoice);
            Assert.Null(r.ContractId);
            Assert.False(r.ProjectNeedsChoice);
            Assert.Null(r.ProjectId);
        }

        [Fact]
        public void ResolveLinks_MultipleProjects_AskProjectOnly()
        {
            var r = QuickClientDirectMaterialService.ResolveLinks(
                new[] { Contract(1) },
                new[] { Project(7, 1), Project(8, null) });
            Assert.Equal(1, r.ContractId);
            Assert.True(r.ProjectNeedsChoice);
            Assert.Null(r.ProjectId);
        }

        [Fact]
        public void ResolveLinks_ProjectLinkedToOtherContract_DroppedWithFlag()
        {
            var r = QuickClientDirectMaterialService.ResolveLinks(
                new[] { Contract(1) }, new[] { Project(7, 99) });
            Assert.Equal(1, r.ContractId);
            Assert.Null(r.ProjectId);
            Assert.True(r.ProjectDroppedForConflict);
            Assert.False(r.ProjectNeedsChoice);
        }

        // ---------------- تحقق الإدخال ----------------

        private static QuickClientDirectMaterialInput Input(
            decimal? amount = 100000m, decimal? qty = null, decimal? price = null,
            QuickSupplierMode mode = QuickSupplierMode.Unknown,
            string? freeName = null, int? supplierId = null,
            DateTime? date = null, string? description = "حديد تسليح")
            => new(ClientId: 1, Description: description, Amount: amount,
                Quantity: qty, UnitPrice: price, Unit: "طن",
                Date: date ?? new DateTime(2026, 1, 10),
                SupplierMode: mode, RegisteredSupplierId: supplierId,
                FreeTextSupplierName: freeName,
                SupervisionContractId: 1, SiteProjectId: null, Notes: null);

        [Fact]
        public void Validate_AmountOrQuantityPrice()
        {
            var today = new DateTime(2026, 1, 31);
            Assert.Empty(QuickClientDirectMaterialService.Validate(Input(), today));
            Assert.Empty(QuickClientDirectMaterialService.Validate(
                Input(amount: null, qty: 2m, price: 50000m), today));
            // مبلغ وكمية×سعر متعارضان: خطأ توضيح لا اعتماد صامت
            Assert.NotEmpty(QuickClientDirectMaterialService.Validate(
                Input(amount: 90000m, qty: 2m, price: 50000m), today));
            Assert.NotEmpty(QuickClientDirectMaterialService.Validate(
                Input(amount: null, qty: 2m, price: null), today));
            Assert.NotEmpty(QuickClientDirectMaterialService.Validate(
                Input(amount: 0m), today));
            Assert.NotEmpty(QuickClientDirectMaterialService.Validate(
                Input(description: " "), today));
            Assert.NotEmpty(QuickClientDirectMaterialService.Validate(
                Input(date: new DateTime(2026, 2, 1)), today)); // مستقبل
            Assert.NotEmpty(QuickClientDirectMaterialService.Validate(
                Input(mode: QuickSupplierMode.FreeTextName, freeName: " "), today));
            Assert.NotEmpty(QuickClientDirectMaterialService.Validate(
                Input(mode: QuickSupplierMode.Registered, supplierId: null), today));
        }

        // ---------------- إنشاء فعلي على قاعدة تجريبية ----------------

        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public AppDbContext Context { get; }
            public QuickClientDirectMaterialService Service { get; }
            public Client Client { get; }
            public ProfessionalSupervisionContract Contract { get; }

            public Fixture()
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-client-accounts-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();
                Service = new QuickClientDirectMaterialService(Context);

                var engineer = new Engineer { Name = "مهندس تجريبي" };
                Client = new Client
                {
                    ClientCode = "C-TEST",
                    OwnerName = "عميل تجريبي",
                    PhoneNumber = "01001234567"
                };
                Context.Engineers.Add(engineer);
                Context.Clients.Add(Client);
                Context.SaveChanges();

                Contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = "SUP-TEST-1",
                    ClientId = Client.ID,
                    EngineerId = engineer.Id,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = 10m
                };
                Context.ProfessionalSupervisionContracts.Add(Contract);
                Context.SaveChanges();
            }

            public QuickClientDirectMaterialInput QuickInput(
                decimal? amount = 100000m, decimal? qty = null,
                decimal? price = null,
                QuickSupplierMode mode = QuickSupplierMode.Unknown,
                string? freeName = null, int? supplierId = null,
                int? contractId = null)
                => new(ClientId: Client.ID, Description: "حديد تسليح 16 مم",
                    Amount: amount, Quantity: qty, UnitPrice: price, Unit: "طن",
                    Date: new DateTime(2026, 1, 10),
                    SupplierMode: mode, RegisteredSupplierId: supplierId,
                    FreeTextSupplierName: freeName,
                    SupervisionContractId: contractId ?? Contract.ID,
                    SiteProjectId: null, Notes: null);

            public void Dispose()
            {
                Context.Dispose();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملف مؤقت */ }
            }
        }

        [Fact]
        public async Task QuickCreate_UnknownSupplier_FeeOnly_NoTreasuryNoDebt()
        {
            using var fx = new Fixture();

            var result = await fx.Service.CreateAsync(
                fx.QuickInput(), "مستخدم تجريبي");

            // أتعاب 10% من 100,000 فقط، والفاتورة معتمدة مسددة من العميل
            Assert.Equal(10000m, result.AccruedFee);
            Assert.Equal(PurchaseInvoicePayer.ClientDirectPaid, result.Invoice.Payer);
            Assert.True(result.Invoice.IsApproved);
            Assert.True(result.Invoice.IsPaid);
            Assert.Equal(100000m, result.Invoice.TotalAmount);
            Assert.StartsWith("PI-", result.Invoice.InvoiceNumber);
            Assert.Contains("المورد غير معروف", result.Invoice.Notes);

            // مورد نظامي واحد «غير معروف»
            var supplier = Assert.Single(
                fx.Context.SuppliersOrContractors.AsNoTracking().ToList());
            Assert.Equal("غير معروف", supplier.Name);
            Assert.Equal(supplier.ID, result.Invoice.SupplierOrContractorId);

            // لا خزينة، لا دفعة/مديونية مورد، لا CostOfPurchase
            Assert.Empty(fx.Context.TreasuryTransactions.AsNoTracking().ToList());
            Assert.Empty(fx.Context.SupplierPayments.AsNoTracking().ToList());
            Assert.False(fx.Context.Transactions.AsNoTracking().Any(t =>
                t.Type == TransactionType.CostOfPurchase));
            // مرآة أتعاب واحدة بمبلغ الأتعاب فقط
            var mirror = Assert.Single(fx.Context.Transactions.AsNoTracking()
                .Where(t => t.Type == TransactionType.SupervisionFeeAccrual).ToList());
            Assert.Equal(10000m, mirror.Amount);
            Assert.Equal(result.Invoice.ID, mirror.PurchaseInvoiceId);
        }

        [Fact]
        public async Task QuickCreate_FreeTextName_ReusesSingleSystemSupplier_NameInNotes()
        {
            using var fx = new Fixture();

            var first = await fx.Service.CreateAsync(fx.QuickInput(
                amount: 50000m, mode: QuickSupplierMode.FreeTextName,
                freeName: "محل حديد الحاج محمود"));
            var second = await fx.Service.CreateAsync(fx.QuickInput(
                amount: null, qty: 2m, price: 25000m,
                mode: QuickSupplierMode.Unknown));

            Assert.Equal(5000m, first.AccruedFee);
            Assert.Equal(5000m, second.AccruedFee);
            Assert.Equal(50000m, second.Invoice.TotalAmount); // 2 × 25,000
            Assert.Contains("المورد (اسم غير مسجل): محل حديد الحاج محمود",
                first.Invoice.Notes);
            // لا مورد وهمي لكل اسم: صف نظامي واحد يخدم الاثنتين
            Assert.Single(fx.Context.SuppliersOrContractors.AsNoTracking().ToList());
            Assert.Equal(first.Invoice.SupplierOrContractorId,
                second.Invoice.SupplierOrContractorId);
            Assert.NotEqual(first.Invoice.InvoiceNumber,
                second.Invoice.InvoiceNumber);

            // المورد النظامي لا يظهر في قائمة الموردين المسجلين بالحوار،
            // والعقد الوحيد يُربط تلقائيًا بلا سؤال
            var options = await fx.Service.LoadOptionsAsync(fx.Client.ID);
            Assert.Empty(options.Suppliers);
            Assert.Equal(fx.Contract.ID, options.Resolution.ContractId);
            Assert.False(options.Resolution.ContractNeedsChoice);
        }

        [Fact]
        public async Task QuickCreate_RegisteredSupplier_QuantityTimesPrice()
        {
            using var fx = new Fixture();
            var supplier = new SupplierOrContractor
            { Name = "مورد خامات تجريبي", Type = "Supplier" };
            fx.Context.SuppliersOrContractors.Add(supplier);
            fx.Context.SaveChanges();

            var result = await fx.Service.CreateAsync(fx.QuickInput(
                amount: null, qty: 3m, price: 20000m,
                mode: QuickSupplierMode.Registered, supplierId: supplier.ID));

            Assert.Equal(60000m, result.Invoice.TotalAmount);
            Assert.Equal(6000m, result.AccruedFee);
            Assert.Equal(supplier.ID, result.Invoice.SupplierOrContractorId);
            var item = Assert.Single(result.Invoice.Items);
            Assert.Equal(3m, item.Quantity);
            Assert.Equal(20000m, item.UnitPrice);
            Assert.Equal(60000m, item.LineTotal);
            Assert.Empty(fx.Context.TreasuryTransactions.AsNoTracking().ToList());
            Assert.Empty(fx.Context.SupplierPayments.AsNoTracking().ToList());
        }

        [Fact]
        public async Task QuickCreate_BadContract_RollsBackEverything()
        {
            using var fx = new Fixture();

            // عقد غير موجود: التسوية ترفض، فلا فاتورة ولا مورد نظامي يتيم
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                fx.Service.CreateAsync(fx.QuickInput(contractId: 99999)));

            Assert.Empty(fx.Context.PurchaseInvoices.AsNoTracking().ToList());
            Assert.Empty(fx.Context.SuppliersOrContractors.AsNoTracking().ToList());
            Assert.Empty(fx.Context.Transactions.AsNoTracking().ToList());
        }

        [Fact]
        public async Task DuplicateSiteExpense_SameDateAndAmount_Detected()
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
            fx.Context.SiteProjectExpenses.Add(new SiteProjectExpense
            {
                SiteProjectId = project.Id,
                Date = new DateTime(2026, 1, 10),
                Description = "حديد دفع العميل",
                ExpenseKind = SiteExpenseKind.ProjectCost,
                IncludeInFeeBase = true,
                PaidBy = SiteExpensePaidBy.ClientDirect,
                Amount = 100000m
            });
            fx.Context.SaveChanges();

            Assert.True(await fx.Service.HasPossibleDuplicateSiteExpenseAsync(
                fx.Client.ID, project.Id, new DateTime(2026, 1, 10), 100000m));
            Assert.False(await fx.Service.HasPossibleDuplicateSiteExpenseAsync(
                fx.Client.ID, project.Id, new DateTime(2026, 1, 10), 90000m));
        }
    }
}
