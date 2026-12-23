using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بنود الأتعاب: تشطيب وفرش بنسبتين داخل عقد واحد (بيانات
    /// اصطناعية، SQLite مؤقتة). مثال عددي جامع: مصروف تشطيب
    /// 100,000 بنسبة 10% = 10,000، وفاتورة فرش 100,000 بنسبة 5%
    /// = 5,000 سواء اشتراها المكتب نيابة عن العميل (استرداد
    /// 100,000 + أتعاب 5,000 بلا ازدواج) أو دفعها العميل مباشرة
    /// (أتعاب 5,000 فقط). أساس نسبة الفرش: إجمالي الفاتورة كما
    /// هو مسجل.
    /// </summary>
    [Collection("PermissionService")]
    public class FeeItemsFinishingFurnishingTests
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

            public Fixture(decimal finishingPct = 10m, decimal furnishingPct = 5m)
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-fee-items-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(_dir, "synthetic.db")};Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();
                FeeService = new SupervisionFeeService(Context);
                ExpenseService = new SiteProjectExpenseService(Context);
                InvoiceService = new ClientDirectPurchaseService(Context);

                Client = new Client { ClientCode = "C-FEE", OwnerName = "عميل تجريبي" };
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
                    ContractNumber = "SUP-FEE-1",
                    ClientId = Client.ID,
                    EngineerId = engineer.Id,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = finishingPct
                };
                Context.ProfessionalSupervisionContracts.Add(Contract);
                Context.SaveChanges();

                Project = new SiteProject
                {
                    ProjectCode = "PRJ-FEE",
                    ProjectName = "مشروع تجريبي",
                    ClientId = Client.ID,
                    SiteAddress = "عنوان تجريبي",
                    ProjectTypeId = type.Id,
                    SupervisionContractId = Contract.ID,
                    Status = "جارٍ"
                };
                Context.SiteProjects.Add(Project);
                Context.SaveChanges();

                Stage = new SiteProjectStage
                {
                    ProjectId = Project.Id,
                    StageName = "تشطيبات",
                    Status = "جارٍ"
                };
                Context.SiteProjectStages.Add(Stage);
                Context.SaveChanges();

                var items = FeeService.SaveFeeItemsAsync(Contract, new[]
                {
                    new SupervisionFeeItemEdit(null, "تشطيب",
                        SupervisionFeeItemKind.Finishing, finishingPct, true),
                    new SupervisionFeeItemEdit(null, "فرش ومشتريات",
                        SupervisionFeeItemKind.Furnishing, furnishingPct, true)
                }).GetAwaiter().GetResult();
                Finishing = items.Single(i => i.Kind == SupervisionFeeItemKind.Finishing);
                Furnishing = items.Single(i => i.Kind == SupervisionFeeItemKind.Furnishing);
            }

            public async Task<SiteProjectExpense> AddExpenseAsync(
                decimal amount, SiteExpenseKind kind = SiteExpenseKind.ProjectCost,
                SiteExpensePaidBy paidBy = SiteExpensePaidBy.Office,
                int? feeItemId = null, DateTime? date = null,
                string description = "مصروف تجريبي")
            {
                return await ExpenseService.CreateExpenseAsync(new SiteProjectExpense
                {
                    SiteProjectId = Project.Id,
                    StageId = Stage.Id,
                    Date = date ?? new DateTime(2026, 1, 10),
                    Description = description,
                    Category = "خامات",
                    ExpenseKind = kind,
                    PaidBy = paidBy,
                    FeeItemId = feeItemId,
                    IncludeInFeeBase = true,
                    Amount = amount
                });
            }

            public PurchaseInvoice AddInvoice(
                PurchaseInvoicePayer payer, decimal total, string number,
                int? feeItemId = null, DateTime? date = null)
            {
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = number,
                    InvoiceDate = date ?? new DateTime(2026, 1, 12),
                    SupplierOrContractorId = Supplier.ID,
                    ClientId = Client.ID,
                    TotalAmount = total,
                    Payer = payer,
                    IsApproved = true,
                    ApprovedAt = date ?? new DateTime(2026, 1, 12),
                    SupervisionContractId = Contract.ID,
                    SiteProjectId = Project.Id,
                    FeeItemId = feeItemId
                };
                Context.PurchaseInvoices.Add(invoice);
                Context.SaveChanges();
                return invoice;
            }

            public decimal AccruedFor(int feeItemId)
                => Context.SupervisionFeeAccruals.AsNoTracking()
                    .Where(a => a.FeeItemId == feeItemId)
                    .Sum(a => a.Amount);

            public void Dispose()
            {
                Context.Dispose();
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        [Fact]
        public async Task TwoItems_DifferentPercentages_ExpenseFinishingInvoiceFurnishing()
        {
            using var fx = new Fixture();

            // مصروف موقع افتراضيًا على بند التشطيب 10%
            var expense = await fx.AddExpenseAsync(100000m);
            Assert.Equal(fx.Finishing.Id, expense.FeeItemId);
            Assert.Equal(10000m, fx.AccruedFor(fx.Finishing.Id));

            // فاتورة شراء افتراضيًا على بند الفرش 5% من إجماليها المسجل
            var invoice = fx.AddInvoice(
                PurchaseInvoicePayer.ClientDirectPaid, 100000m, "PI-FEE-1");
            decimal fee = await fx.InvoiceService.ReconcileInvoiceAsync(invoice);
            Assert.Equal(5000m, fee);
            Assert.Equal(fx.Furnishing.Id, invoice.FeeItemId);
            Assert.Equal(5000m, fx.AccruedFor(fx.Furnishing.Id));

            var summary = await fx.FeeService.GetContractFeeSummaryAsync(fx.Contract.ID);
            Assert.Equal(15000m, summary.AccruedFees);
            Assert.Equal(10000m, summary.Items.Single(
                i => i.Kind == SupervisionFeeItemKind.Finishing).AccruedFees);
            Assert.Equal(5000m, summary.Items.Single(
                i => i.Kind == SupervisionFeeItemKind.Furnishing).AccruedFees);
        }

        [Fact]
        public async Task OfficeOnBehalfInvoice_RecoveryPlusFee_NoDoubleCount()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice(PurchaseInvoicePayer.Office,
                100000m, "PI-FEE-ONBEHALF", feeItemId: fx.Furnishing.Id);

            // قيد استرداد الإجمالي الذي يملكه مسار المشتريات التاريخي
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

            decimal fee = await fx.InvoiceService.ReconcileInvoiceAsync(invoice);
            Assert.Equal(5000m, fee);

            // على العميل: استرداد 100,000 + أتعاب 5,000 فقط، بلا ازدواج
            var clientCharges = fx.Context.Transactions.AsNoTracking()
                .Where(t => t.PurchaseInvoiceId == invoice.ID)
                .ToList();
            Assert.Equal(105000m, clientCharges.Sum(t => t.Amount));
            Assert.Single(clientCharges,
                t => t.Type == TransactionType.CostOfPurchase);
            Assert.Single(clientCharges,
                t => t.Type == TransactionType.SupervisionFeeAccrual);

            var summary = await fx.FeeService.GetContractFeeSummaryAsync(fx.Contract.ID);
            Assert.Equal(100000m, summary.RecoverablePaid);
            Assert.Equal(5000m, summary.AccruedFees);
        }

        [Fact]
        public async Task ClientDirectInvoice_FeeOnly_NoRecoveryNoCost()
        {
            using var fx = new Fixture();
            var invoice = fx.AddInvoice(
                PurchaseInvoicePayer.ClientDirectPaid, 100000m, "PI-FEE-DIRECT");

            decimal fee = await fx.InvoiceService.ReconcileInvoiceAsync(invoice);

            Assert.Equal(5000m, fee);
            Assert.DoesNotContain(fx.Context.Transactions.AsNoTracking().ToList(),
                t => t.Type == TransactionType.CostOfPurchase);
            var summary = await fx.FeeService.GetContractFeeSummaryAsync(fx.Contract.ID);
            Assert.Equal(0m, summary.RecoverablePaid);
            Assert.Equal(5000m, summary.AccruedFees);
        }

        [Fact]
        public async Task PassThroughExpenseAssignedFurnishing_AccruesFeePlusRecoverable()
        {
            using var fx = new Fixture();

            // فرش اشتراه المكتب نيابة عن العميل وسجّله مصروف نيابة
            await fx.AddExpenseAsync(100000m,
                kind: SiteExpenseKind.PassThrough,
                feeItemId: fx.Furnishing.Id,
                description: "فرش نيابة عن العميل");

            Assert.Equal(5000m, fx.AccruedFor(fx.Furnishing.Id));
            var summary = await fx.FeeService.GetContractFeeSummaryAsync(fx.Contract.ID);
            Assert.Equal(100000m, summary.RecoverablePaid);
            Assert.Equal(5000m, summary.AccruedFees);

            // نيابة بلا بند تبقى بلا أتعاب كما كانت
            await fx.AddExpenseAsync(20000m,
                kind: SiteExpenseKind.PassThrough,
                description: "رسوم حكومية");
            Assert.Equal(5000m, summary.AccruedFees);
            var after = await fx.FeeService.GetContractFeeSummaryAsync(fx.Contract.ID);
            Assert.Equal(5000m, after.AccruedFees);
            Assert.Equal(120000m, after.RecoverablePaid);
        }

        [Fact]
        public async Task PercentageFreeze_ChangedItemRateAppliesForwardOnly()
        {
            using var fx = new Fixture();
            var expense = await fx.AddExpenseAsync(100000m);
            Assert.Equal(10000m, fx.AccruedFor(fx.Finishing.Id));

            // رفع بند التشطيب إلى 20% بعد أول استحقاق
            await fx.FeeService.SaveFeeItemsAsync(fx.Contract, new[]
            {
                new SupervisionFeeItemEdit(fx.Finishing.Id, "تشطيب",
                    SupervisionFeeItemKind.Finishing, 20m, true),
                new SupervisionFeeItemEdit(fx.Furnishing.Id, "فرش ومشتريات",
                    SupervisionFeeItemKind.Furnishing, 5m, true)
            });

            // تعديل المصروف القائم يبقى على نسبته المجمّدة 10%
            expense.Amount = 120000m;
            await fx.ExpenseService.UpdateExpenseAsync(expense);
            Assert.Equal(12000m, fx.AccruedFor(fx.Finishing.Id));

            // مصروف جديد يأخذ النسبة الجديدة 20%
            await fx.AddExpenseAsync(100000m, description: "مصروف جديد");
            Assert.Equal(32000m, fx.AccruedFor(fx.Finishing.Id));
        }

        [Fact]
        public async Task DuplicateWarning_MatchesExpenseAndInvoiceBothWays()
        {
            using var fx = new Fixture();
            var date = new DateTime(2026, 1, 15);
            await fx.AddExpenseAsync(70000m, date: date,
                description: "مشتريات فرش مسجلة مصروفًا");

            var dupExpenses = await fx.FeeService.FindPotentialDuplicateExpensesAsync(
                fx.Client.ID, fx.Project.Id, date, 70000m);
            Assert.Single(dupExpenses);

            var invoice = fx.AddInvoice(PurchaseInvoicePayer.Office,
                70000m, "PI-FEE-DUP", feeItemId: fx.Furnishing.Id, date: date);
            var dupInvoices = await fx.FeeService.FindPotentialDuplicateInvoicesAsync(
                fx.Client.ID, fx.Project.Id, date, 70000m);
            Assert.Single(dupInvoices);
            Assert.Equal(invoice.ID, dupInvoices[0].ID);

            // مبلغ أو تاريخ مختلف: لا تحذير
            Assert.Empty(await fx.FeeService.FindPotentialDuplicateExpensesAsync(
                fx.Client.ID, fx.Project.Id, date, 70001m));
            Assert.Empty(await fx.FeeService.FindPotentialDuplicateInvoicesAsync(
                fx.Client.ID, fx.Project.Id, date.AddDays(1), 70000m));
        }

        [Fact]
        public async Task ClientStatement_DetailsBothItems()
        {
            using var fx = new Fixture();
            await fx.AddExpenseAsync(100000m);
            var invoice = fx.AddInvoice(
                PurchaseInvoicePayer.ClientDirectPaid, 100000m, "PI-FEE-STMT");
            await fx.InvoiceService.ReconcileInvoiceAsync(invoice);

            // تحصيل موسوم ببند الفرش
            var payment = new Transaction
            {
                PaymentCode = "PAY-FEE-1",
                Item = "دفعة أتعاب فرش",
                Amount = 5000m,
                Date = new DateTime(2026, 1, 20),
                Type = TransactionType.Income,
                ClientId = fx.Client.ID
            };
            fx.Context.Transactions.Add(payment);
            fx.Context.SaveChanges();
            await fx.FeeService.RecordCollectionAsync(fx.Contract.ID, payment.ID,
                SupervisionCollectionAllocation.Fees, 5000m, fx.Furnishing.Id);

            var summary = await fx.FeeService.GetContractFeeSummaryAsync(fx.Contract.ID);
            var furnishing = summary.Items.Single(
                i => i.Kind == SupervisionFeeItemKind.Furnishing);
            Assert.Equal(5000m, furnishing.CollectedFees);
            Assert.Equal(0m, furnishing.RemainingFees);
            Assert.Equal(10000m, summary.Items.Single(
                i => i.Kind == SupervisionFeeItemKind.Finishing).RemainingFees);

            var data = new SiteReportData
            {
                ProjectName = fx.Project.ProjectName,
                Fees = new SiteReportFees
                {
                    ContractNumber = fx.Contract.ContractNumber,
                    KindText = "بنود أتعاب بنسب",
                    AccruedFees = summary.AccruedFees,
                    CollectedFees = summary.CollectedFees,
                    RemainingFees = summary.RemainingFees,
                    ItemRows = summary.Items.Select(i => (
                        i.Name, i.Percentage, i.AccruedFees,
                        i.CollectedFees, i.RemainingFees)).ToList()
                }
            };
            var document = SiteReportDocumentBuilder.Build(SiteReportKind.Client, data,
                new SiteReportOptions { IncludeFinancial = true });
            // تفصيل التشطيب والفرش في الملحق الكامل فقط،
            // بلا تكرار في التقرير الأساسي قبل عنوان الملحق
            var appendixIndex = document.Sections
                .FindIndex(s => s.Title == "الملحق الفني والتوثيقي");
            Assert.True(appendixIndex >= 0);
            Assert.DoesNotContain(document.Sections.Take(appendixIndex),
                s => s.Title == "الأتعاب مفصّلة ببنودها");
            var table = document.Sections.Skip(appendixIndex)
                .OfType<TableSection>()
                .Single(t => t.Title == "الأتعاب مفصّلة ببنودها");
            var names = table.Rows.Select(r => r.Cells[0].Text).ToList();
            Assert.Contains("تشطيب", names);
            Assert.Contains("فرش ومشتريات", names);
        }

        [Fact]
        public async Task PartnerDistribution_FeesRevenueOnBehalfOutsideProfit()
        {
            using var fx = new Fixture();
            var partners = new PartnerProfitService(fx.Context);
            var partner = await partners.AddPartnerAsync(
                "شريك تجريبي", PartnerKind.Silent, 100m,
                new DateTime(2026, 1, 1), 0m, 0m);
            await partners.AddMembershipAsync(partner.Id, fx.Project.Id, 100m,
                new DateTime(2026, 1, 1));

            // فاتورة فرش نيابة 100,000 بأتعاب 5,000 محصلة، واستردادها
            // محصّل ومخصص استردادًا، وتكلفة موقع مكتب 2,000.
            var invoice = fx.AddInvoice(PurchaseInvoicePayer.Office,
                100000m, "PI-FEE-PARTNER", feeItemId: fx.Furnishing.Id,
                date: new DateTime(2026, 1, 12));
            await fx.InvoiceService.ReconcileInvoiceAsync(invoice);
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
            await fx.AddExpenseAsync(2000m, date: new DateTime(2026, 1, 13),
                description: "تكلفة موقع");
            // أتعاب المصروف 200 تزيد المستحق لا الإيراد المحصّل
            var feePayment = new Transaction
            {
                PaymentCode = "PAY-FEE-P",
                Item = "أتعاب فرش محصلة",
                Amount = 5000m,
                Date = new DateTime(2026, 1, 20),
                Type = TransactionType.Income,
                ClientId = fx.Client.ID
            };
            var recoveryPayment = new Transaction
            {
                PaymentCode = "PAY-REC-P",
                Item = "استرداد فرش نيابة",
                Amount = 100000m,
                Date = new DateTime(2026, 1, 21),
                Type = TransactionType.Income,
                ClientId = fx.Client.ID
            };
            fx.Context.Transactions.AddRange(feePayment, recoveryPayment);
            fx.Context.SaveChanges();
            await fx.FeeService.RecordCollectionAsync(fx.Contract.ID, feePayment.ID,
                SupervisionCollectionAllocation.Fees, 5000m, fx.Furnishing.Id);
            await fx.FeeService.RecordCollectionAsync(fx.Contract.ID, recoveryPayment.ID,
                SupervisionCollectionAllocation.PassThroughRecoverable, 100000m);

            var projectPreview = await partners.PreviewProjectAsync(
                fx.Project.Id, new DateTime(2026, 1, 1),
                new DateTime(2026, 1, 31), 0m);
            Assert.Equal(5000m, projectPreview.CollectedRevenue);
            Assert.Equal(2000m, projectPreview.DirectCosts);
            Assert.Equal(3000m, projectPreview.NetProfit);

            var periodPreview = await partners.PreviewPeriodAsync(
                new DateTime(2026, 1, 1), new DateTime(2026, 1, 31), 0m);
            Assert.Equal(5000m, periodPreview.CollectedRevenue);
            Assert.Equal(2000m, periodPreview.DirectCosts);
            Assert.Equal(3000m, periodPreview.NetProfit);
        }

        [Fact]
        public async Task Migration_LegacyContractBecomesOneItem_NumbersUnchanged()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-fee-migration-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(dir, "legacy.db")};Pooling=False")
                .Options;
            try
            {
                using (var ctx = new AppDbContext(options))
                {
                    var migrator = ctx.Database.GetService<IMigrator>();
                    await migrator.MigrateAsync(
                        "20261218020000_SeedOfficialLicenseCityPrices");

                    // عقد نسبة قائم 10% بأرقام قائمة قبل بنود
                    // الأتعاب، بآباء حقيقيين مزروعين أولًا (عميل
                    // ومهندس ونوع مشروع ومورد وقيد تحصيل) فلا
                    // حاجة لإطفاء المفاتيح الخارجية.
                    await ctx.Database.ExecuteSqlRawAsync(@"
INSERT INTO Clients
    (ID, ClientCode, OwnerName, GroundFloor, HasMezzanineFloor,
     HasWaterTank, SyncId, UpdatedAtUtc)
VALUES (1, 'C-LEGACY', 'عميل قائم تجريبي', 0, 0, 0,
        'legacy-client-1', '2026-01-01');
INSERT INTO Engineers
    (Id, Name, EngineeringRegistry, SyndicateRegistration)
VALUES (1, 'مهندس قائم تجريبي', '5/1', '50/1');
-- نوع المشروع Id=1 مزروع أصلًا بهجرة SeedSiteProjectTypes
-- قبل هذه النقطة، فـOR IGNORE يبقي المزروع ولا يكسر UNIQUE،
-- والمشروع أدناه يشير إلى Id=1 القائم فعلًا.
INSERT OR IGNORE INTO SiteProjectTypes (Id, TypeName, IsActive, SortOrder)
VALUES (1, 'سكني', 1, 1);
INSERT INTO SuppliersOrContractors
    (ID, Name, Type, CreatedDate, LastModifiedDate)
VALUES (1, 'مورد قائم تجريبي', 'مورد', '2026-01-01', '2026-01-01');
INSERT INTO Transactions
    (ID, PaymentCode, Item, Amount, Date, Type, ClientId,
     FromAccount, ToAccount, Operation, IsArchived, SyncId,
     UpdatedAtUtc)
VALUES (1, 'PAY-LEGACY-1', 'دفعة أتعاب قائمة', '5000',
        '2026-01-15', 0, 1, 'خارجي', 'كاش', 'وارد', 0,
        'legacy-tx-1', '2026-01-15');
INSERT INTO ProfessionalSupervisionContracts
    (ID, ClientId, EngineerId, ContractDate, ContractNumber, FeesType,
     FeesPercentage, ContractKind, BuildingLicenseNumber, BuildingModel,
     ContractDuration, ContractEndDate, EngineerLicenseNumber,
     EngineerObligations, EngineerPhone, EngineerTaxId, FeeBasisDescription,
     Notes, OfficeAddress, OfficeLicenseNumber, OfficeName, OfficePhone,
     OfficeTaxNumber, OwnerObligations, PaymentMethod, PaymentSchedule,
     PlotArea, PlotDistrict, PlotLocation, PlotNeighborhood, PlotNumber,
     ProjectName, ScopeOtherWork, VisitSchedule, CreatedAt,
     ScopeConcreteWorks, ScopeElectricalWorks, ScopeFinishingWorks,
     ScopeFlooringWorks, ScopeInsulationWorks, ScopeMasonryWorks,
     ScopePaintingWorks, ScopePlasterWorks, ScopePlumbingWorks)
VALUES (1, 1, 1, '2026-01-01', 'SUP-LEGACY', 'نسبة مئوية',
        '10', 1, '', '', '', '', '', '', '', '', '',
        '', '', '', '', '', '', '', '', '', '', '', '', '', '', '', '', '',
        '2026-01-01', 0, 0, 0, 0, 0, 0, 0, 0, 0);
INSERT INTO SiteProjects
    (Id, ProjectCode, ProjectName, ClientId, SiteAddress, ProjectTypeId,
     SupervisionContractId, Status, ProgressPercentage, CreatedAt, IsArchived)
VALUES (1, 'PRJ-LEGACY', 'مشروع قائم', 1, 'عنوان', 1, 1, 'جارٍ', '0',
        '2026-01-01', 0);
INSERT INTO SiteProjectStages
    (Id, ProjectId, StageName, Status, ProgressPercentage, Weight,
     SortOrder, IsInContractScope)
VALUES (1, 1, 'هيكل قائم', 'جارٍ', '0', '100', 1, 1);
INSERT INTO SiteProjectExpenses
    (Id, SiteProjectId, StageId, Date, Description, Category, ExpenseKind,
     IncludeInFeeBase, PaidBy, Amount, PaymentMethod, UpdatedAtUtc, SyncId)
VALUES (1, 1, 1, '2026-01-10', 'تكلفة قائمة', 'خامات', 0, 1, 0,
        '100000', 'كاش', '2026-01-10', 'legacy-expense-1'),
       (2, 1, 1, '2026-01-11', 'رسوم نيابة قائمة', 'رسوم حكومية', 1, 0, 0,
        '50000', 'كاش', '2026-01-11', 'legacy-expense-2');
INSERT INTO PurchaseInvoices
    (ID, InvoiceNumber, InvoiceDate, SupplierOrContractorId, ClientId,
     TotalAmount, IsPaid, Payer, IsApproved, SupervisionContractId,
     SiteProjectId, CreatedDate, LastModifiedDate, UpdatedAtUtc, SyncId)
VALUES (1, 'PI-LEGACY-DIRECT', '2026-01-12', 1, 1, '80000', 1, 1, 1, 1, 1,
        '2026-01-12', '2026-01-12', '2026-01-12', 'legacy-invoice-1'),
       (2, 'PI-LEGACY-OFFICE', '2026-01-13', 1, 1, '60000', 0, 0, 1, 1, 1,
        '2026-01-13', '2026-01-13', '2026-01-13', 'legacy-invoice-2');
INSERT INTO SupervisionFeeAccruals
    (Id, SupervisionContractId, SiteProjectId, StageId, SourceType, SourceId,
     Amount, BasisAmount, AppliedPercentage, CreatedAt, UpdatedAtUtc, SyncId)
VALUES (1, 1, 1, 1, 1, 1, '10000', '100000', '10',
        '2026-01-10', '2026-01-10', 'legacy-accrual-1'),
       (2, 1, 1, NULL, 5, 1, '8000', '80000', '10',
        '2026-01-12', '2026-01-12', 'legacy-accrual-2');
INSERT INTO SupervisionFeeCollections
    (Id, SupervisionContractId, TransactionId, AllocatedTo, Amount,
     UpdatedAtUtc, SyncId)
VALUES (1, 1, 1, 0, '5000', '2026-01-15', 'legacy-collection-1');");

                    await migrator.MigrateAsync();
                }

                using var fresh = new AppDbContext(options);
                var items = await fresh.SupervisionFeeItems.AsNoTracking().ToListAsync();
                var legacy = Assert.Single(items);
                Assert.Equal(SupervisionFeeItemKind.Legacy, legacy.Kind);
                Assert.Equal(10m, legacy.Percentage);

                var expenses = await fresh.SiteProjectExpenses.AsNoTracking()
                    .OrderBy(e => e.Id).ToListAsync();
                Assert.Equal(legacy.Id, expenses[0].FeeItemId);
                Assert.Null(expenses[1].FeeItemId);

                var invoices = await fresh.PurchaseInvoices.AsNoTracking()
                    .OrderBy(i => i.ID).ToListAsync();
                Assert.Equal(legacy.Id, invoices[0].FeeItemId);
                Assert.Null(invoices[1].FeeItemId);

                Assert.Equal(18000m, await fresh.SupervisionFeeAccruals
                    .SumAsync(a => a.Amount));
                Assert.All(await fresh.SupervisionFeeAccruals.AsNoTracking().ToListAsync(),
                    a => Assert.Equal(legacy.Id, a.FeeItemId));
                Assert.Equal(legacy.Id, (await fresh.SupervisionFeeCollections
                    .AsNoTracking().SingleAsync()).FeeItemId);

                var summary = await new SupervisionFeeService(fresh)
                    .GetContractFeeSummaryAsync(1);
                Assert.Equal(18000m, summary.AccruedFees);
                Assert.Equal(5000m, summary.CollectedFees);
                // نيابة قائمة 50,000 فقط؛ فاتورة المكتب القديمة بلا بند خارجة
                Assert.Equal(50000m, summary.RecoverablePaid);
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }
    }
}
