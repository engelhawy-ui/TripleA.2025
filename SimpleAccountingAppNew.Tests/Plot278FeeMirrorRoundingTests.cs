using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحا اختبار قطعة 278: مرآة أتعاب مصروف الموقع على حساب
    /// العميل تلقائيًا (إنشاء/تعديل/حذف/استبعاد بلا ازدواج)، وضبط
    /// إجمالي أتعاب العقد على النسبة من إجمالي الأساس بسطر تسوية
    /// تقريب صريح ومرآته الموقّعة.
    /// </summary>
    [Collection("PermissionService")]
    public class Plot278FeeMirrorRoundingTests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public AppDbContext Context { get; }
            public Client Client { get; }
            public SupplierOrContractor Supplier { get; }
            public ProfessionalSupervisionContract Contract { get; }
            public SiteProject Project { get; }
            public SiteProjectStage Stage { get; }
            public SupervisionFeeService FeeService { get; }
            public SiteProjectExpenseService ExpenseService { get; }
            public ClientDirectPurchaseService InvoiceService { get; }
            public SupervisionFeeItem Finishing { get; private set; } = null!;
            public SupervisionFeeItem Furnishing { get; private set; } = null!;

            public Fixture(decimal pct = 4.5m)
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-278-mirror-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();
                FeeService = new SupervisionFeeService(Context);
                ExpenseService = new SiteProjectExpenseService(Context);
                InvoiceService = new ClientDirectPurchaseService(Context);

                Client = new Client { ClientCode = "C-278", OwnerName = "مالك تجريبي" };
                Supplier = new SupplierOrContractor { Name = "مورد تجريبي", Type = "مورد" };
                var engineer = new Engineer { Name = "مهندس تجريبي" };
                var type = new SiteProjectType { TypeName = "سكني" };
                Context.Clients.Add(Client);
                Context.SuppliersOrContractors.Add(Supplier);
                Context.Engineers.Add(engineer);
                Context.SiteProjectTypes.Add(type);
                Context.SaveChanges();

                Contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = "SUP-278",
                    ClientId = Client.ID,
                    EngineerId = engineer.Id,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = pct
                };
                Context.ProfessionalSupervisionContracts.Add(Contract);
                Context.SaveChanges();

                Project = new SiteProject
                {
                    ProjectCode = "SP-278",
                    ProjectName = "مشروع قطعة تجريبية",
                    ClientId = Client.ID,
                    SiteAddress = "عنوان تجريبي",
                    ProjectTypeId = type.Id,
                    SupervisionContractId = Contract.ID,
                    Status = "متوقفة"
                };
                Context.SiteProjects.Add(Project);
                Context.SaveChanges();

                Stage = new SiteProjectStage
                {
                    ProjectId = Project.Id,
                    StageName = "هيكل خرساني",
                    Status = "مكتملة",
                    ProgressPercentage = 100m
                };
                Context.SiteProjectStages.Add(Stage);
                Context.SaveChanges();

                var items = FeeService.SaveFeeItemsAsync(Contract, new[]
                {
                    new SupervisionFeeItemEdit(null, "أتعاب الإشراف والتنفيذ",
                        SupervisionFeeItemKind.Finishing, pct, true),
                    new SupervisionFeeItemEdit(null, "فرش ومشتريات",
                        SupervisionFeeItemKind.Furnishing, pct, true)
                }).GetAwaiter().GetResult();
                Finishing = items.Single(i => i.Kind == SupervisionFeeItemKind.Finishing);
                Furnishing = items.Single(i => i.Kind == SupervisionFeeItemKind.Furnishing);
            }

            public async Task<SiteProjectExpense> AddExpenseAsync(
                decimal amount, bool includeInFeeBase = true)
                => await ExpenseService.CreateExpenseAsync(new SiteProjectExpense
                {
                    SiteProjectId = Project.Id,
                    StageId = Stage.Id,
                    Date = new DateTime(2026, 3, 1),
                    Description = "مصروف موقع تجريبي",
                    Category = "خامات",
                    ExpenseKind = SiteExpenseKind.ProjectCost,
                    PaidBy = SiteExpensePaidBy.Office,
                    FeeItemId = Finishing.Id,
                    IncludeInFeeBase = includeInFeeBase,
                    Amount = amount
                });

            public PurchaseInvoice AddInvoice(decimal total, string number)
            {
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = number,
                    InvoiceDate = new DateTime(2026, 3, 2),
                    SupplierOrContractorId = Supplier.ID,
                    ClientId = Client.ID,
                    TotalAmount = total,
                    Payer = PurchaseInvoicePayer.Office,
                    IsApproved = true,
                    ApprovedAt = new DateTime(2026, 3, 2),
                    SupervisionContractId = Contract.ID,
                    SiteProjectId = Project.Id,
                    FeeItemId = Finishing.Id
                };
                Context.PurchaseInvoices.Add(invoice);
                Context.SaveChanges();
                return invoice;
            }

            public Transaction? ExpenseMirror(int expenseId)
                => Context.Transactions.AsNoTracking().SingleOrDefault(t =>
                    t.Type == TransactionType.SupervisionFeeAccrual
                    && t.SiteProjectExpenseId == expenseId);

            public Transaction? RoundingMirror()
                => Context.Transactions.AsNoTracking().SingleOrDefault(t =>
                    t.Type == TransactionType.SupervisionFeeAccrual
                    && t.SupervisionContractId == Contract.ID
                    && t.SiteProjectExpenseId == null
                    && t.PurchaseInvoiceId == null);

            public decimal AccruedTotal()
                => Context.SupervisionFeeAccruals.AsNoTracking()
                    .Where(a => a.SupervisionContractId == Contract.ID)
                    .Sum(a => a.Amount);

            public decimal ClientFeeMirrorsTotal()
                => Context.Transactions.AsNoTracking()
                    .Where(t => t.ClientId == Client.ID
                                && t.Type == TransactionType.SupervisionFeeAccrual)
                    .Sum(t => t.Amount);

            public void Dispose()
            {
                Context.Dispose();
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        [Fact]
        public async Task Expense_CreateEditExcludeDelete_MirrorFollowsWithoutDuplication()
        {
            using var fx = new Fixture();

            var expense = await fx.AddExpenseAsync(100000m);
            var mirror = fx.ExpenseMirror(expense.Id);
            Assert.NotNull(mirror);
            Assert.Equal(4500m, mirror!.Amount);
            Assert.Equal(fx.Client.ID, mirror.ClientId);
            Assert.Equal(4500m, fx.ClientFeeMirrorsTotal());

            // إعادة حفظ بلا تغيير: مرآة واحدة بنفس الرقم
            await fx.ExpenseService.UpdateExpenseAsync(expense);
            Assert.Equal(mirror.ID, fx.ExpenseMirror(expense.Id)!.ID);
            Assert.Single(fx.Context.Transactions.AsNoTracking().Where(t =>
                t.Type == TransactionType.SupervisionFeeAccrual
                && t.SiteProjectExpenseId == expense.Id));

            // تعديل المبلغ: المرآة تتحدث في مكانها بالصافي الجديد
            expense.Amount = 200000m;
            await fx.ExpenseService.UpdateExpenseAsync(expense);
            mirror = fx.ExpenseMirror(expense.Id);
            Assert.Equal(9000m, mirror!.Amount);

            // الاستبعاد من الأساس: الدفتر صفر والمرآة محذوفة
            expense.IncludeInFeeBase = false;
            await fx.ExpenseService.UpdateExpenseAsync(expense);
            Assert.Null(fx.ExpenseMirror(expense.Id));
            Assert.Equal(0m, fx.AccruedTotal());

            // إعادة الإدخال ثم الحذف: لا مرآة يتيمة
            expense.IncludeInFeeBase = true;
            await fx.ExpenseService.UpdateExpenseAsync(expense);
            Assert.NotNull(fx.ExpenseMirror(expense.Id));
            await fx.ExpenseService.DeleteExpenseAsync(expense.Id);
            Assert.Null(fx.ExpenseMirror(expense.Id));
            Assert.Equal(0m, fx.AccruedTotal());
            Assert.Equal(0m, fx.ClientFeeMirrorsTotal());
        }

        [Fact]
        public async Task Rounding_MixedSources_TotalMatchesPercentageOfBasis()
        {
            using var fx = new Fixture();

            // مصدران مختلطان (مصروف موقع + فاتورة مكتب) بنفس البند
            // والنسبة: تقريب كلٍّ وحده 0.02+0.02=0.04، ونسبة
            // المجموع 1.10×4.5%=0.05، فالتسوية +0.01.
            await fx.AddExpenseAsync(0.55m);
            var invoice = fx.AddInvoice(0.55m, "PI-278-1");
            await fx.InvoiceService.ReconcileInvoiceAsync(invoice);

            decimal basis = 1.10m;
            decimal expected = Math.Round(basis * 4.5m / 100m, 2);
            Assert.Equal(expected, fx.AccruedTotal());
            Assert.Equal(expected, fx.ClientFeeMirrorsTotal());

            var summary = await fx.FeeService
                .GetContractFeeSummaryAsync(fx.Contract.ID);
            Assert.Equal(expected, summary.AccruedFees);
            Assert.Equal(expected, summary.Items.Sum(i => i.AccruedFees));
        }

        [Fact]
        public async Task Rounding_ExplicitOnExistingContract_AndReversesOnDelete()
        {
            using var fx = new Fixture();

            // مصدران تقريب كلٍّ منهما وحده أقل بقرش من نسبة المجموع:
            // 1.11×4.5%=0.04995→0.05 و1.11 أخرى، المجموع 2.22×4.5%
            // =0.0999→0.10 فلا فرق؛ نستخدم أساسًا يصنع فرقًا فعليًا:
            // 0.55×4.5%=0.02475→0.02 مرتين =0.04، والمجموع
            // 1.10×4.5%=0.0495→0.05 (ToEven) فالتسوية +0.01.
            var first = await fx.AddExpenseAsync(0.55m);
            var second = await fx.AddExpenseAsync(0.55m);

            Assert.Equal(0.05m, fx.AccruedTotal());
            var rounding = fx.RoundingMirror();
            Assert.NotNull(rounding);
            Assert.Equal(0.01m, rounding!.Amount);
            Assert.Equal(0.05m, fx.ClientFeeMirrorsTotal());

            // حذف مصدر يعيد ضبط التسوية ومرآتها
            await fx.ExpenseService.DeleteExpenseAsync(second.Id);
            Assert.Equal(0.02m, fx.AccruedTotal());
            Assert.Null(fx.RoundingMirror());
            Assert.Equal(0.02m, fx.ClientFeeMirrorsTotal());
            Assert.NotNull(fx.ExpenseMirror(first.Id));
        }
    }
}
