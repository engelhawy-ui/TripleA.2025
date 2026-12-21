using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// عيب تفصيل تكاليف تقرير العميل (278): إجمالي التكاليف
    /// المعروض يشمل مصروفات النيابة التي دفعها المكتب، بينما
    /// جدولا التفصيل بالفئة والمرحلة كانا يعرضان فواتير
    /// المشتريات فقط وبندًا واحدًا «غير مرتبطة بمرحلة»، فظهر
    /// فرق وهمي 67,517.22. الإصلاح: النيابة في التفصيل بفئتها
    /// ومرحلتها، وتوزيع الفواتير على المراحل من أساس
    /// استحقاقات أتعابها المسجل، وحارس يمنع إصدار تقرير لا
    /// يساوي مجموع تفصيله إجمالي تكاليفه.
    /// </summary>
    [Collection("PermissionService")]
    public class CostBreakdownTotalsGuardTests
    {
        [Fact]
        public void Breakdown_PassThroughAndInvoiceStageAllocation_SumsToTotal()
        {
            var dir = Path.Combine(Path.GetTempPath(),
                "triplea-breakdown-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(
                        $"Data Source={Path.Combine(dir, "synthetic.db")};" +
                        "Pooling=False")
                    .Options;
                using var context = new AppDbContext(options);
                context.Database.EnsureCreated();

                var client = new Client
                {
                    ClientCode = "C-BRK", OwnerName = "عميل تجريبي"
                };
                var supplier = new SupplierOrContractor
                {
                    Name = "مورد تجريبي", Type = "مورد"
                };
                var engineer = new Engineer { Name = "مهندس تجريبي" };
                var type = new SiteProjectType { TypeName = "سكني" };
                context.AddRange(client, supplier, engineer, type);
                context.SaveChanges();

                var contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = "SUP-BRK",
                    ClientId = client.ID,
                    EngineerId = engineer.Id,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = 4.5m
                };
                context.ProfessionalSupervisionContracts.Add(contract);
                context.SaveChanges();

                var feeItem = new SupervisionFeeItem
                {
                    SupervisionContractId = contract.ID,
                    Name = "أتعاب الإشراف والتنفيذ",
                    Kind = SupervisionFeeItemKind.Finishing,
                    Percentage = 4.5m
                };
                context.SupervisionFeeItems.Add(feeItem);

                var project = new SiteProject
                {
                    ProjectCode = "SP-BRK",
                    ProjectName = "مشروع تجريبي",
                    ClientId = client.ID,
                    ProjectTypeId = type.Id,
                    Status = "قيد التنفيذ",
                    SupervisionContractId = contract.ID
                };
                context.SiteProjects.Add(project);
                context.SaveChanges();

                var footings = new SiteProjectStage
                {
                    ProjectId = project.Id,
                    StageName = "القواعد المسلحة",
                    Status = "مكتملة",
                    ProgressPercentage = 100m
                };
                var roof = new SiteProjectStage
                {
                    ProjectId = project.Id,
                    StageName = "سقف الروف",
                    Status = "مكتملة",
                    ProgressPercentage = 100m
                };
                context.SiteProjectStages.AddRange(footings, roof);
                context.SaveChanges();

                var date = new DateTime(2026, 12, 20);

                // فاتورة مشتريات مكتب نيابةً 4,561,034.58 موزعة
                // على مرحلتين بأساس استحقاقاتها المسجل.
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = "PI-BRK-1",
                    InvoiceDate = date,
                    SupplierOrContractorId = supplier.ID,
                    ClientId = client.ID,
                    SiteProjectId = project.Id,
                    SupervisionContractId = contract.ID,
                    FeeItemId = feeItem.Id,
                    TotalAmount = 4561034.58m,
                    Payer = PurchaseInvoicePayer.Office,
                    IsApproved = true
                };
                context.PurchaseInvoices.Add(invoice);
                context.SaveChanges();

                context.SupervisionFeeAccruals.AddRange(
                    new SupervisionFeeAccrual
                    {
                        SupervisionContractId = contract.ID,
                        SiteProjectId = project.Id,
                        StageId = footings.Id,
                        FeeItemId = feeItem.Id,
                        SourceType = SupervisionAccrualSource
                            .PurchaseInvoicePercentage,
                        SourceId = invoice.ID,
                        BasisAmount = 4000000m,
                        AppliedPercentage = 4.5m,
                        Amount = 180000m,
                        CreatedAt = date
                    },
                    new SupervisionFeeAccrual
                    {
                        SupervisionContractId = contract.ID,
                        SiteProjectId = project.Id,
                        StageId = roof.Id,
                        FeeItemId = feeItem.Id,
                        SourceType = SupervisionAccrualSource
                            .PurchaseInvoicePercentage,
                        SourceId = invoice.ID,
                        BasisAmount = 561034.58m,
                        AppliedPercentage = 4.5m,
                        Amount = 25246.56m,
                        CreatedAt = date
                    });

                // مصروفات نيابة دفعها المكتب 67,517.22 بفئتيها
                // ومرحلتيها كما في 278.
                context.SiteProjectExpenses.AddRange(
                    new SiteProjectExpense
                    {
                        SiteProjectId = project.Id,
                        StageId = footings.Id,
                        Date = date,
                        Description = "رسوم جواب التعدين",
                        Category = "رسوم حكومية",
                        ExpenseKind = SiteExpenseKind.PassThrough,
                        PaidBy = SiteExpensePaidBy.Office,
                        FeeItemId = feeItem.Id,
                        Amount = 4000m
                    },
                    new SiteProjectExpense
                    {
                        SiteProjectId = project.Id,
                        StageId = roof.Id,
                        Date = date,
                        Description = "نثريات موقع سقف الروف",
                        Category = "نثريات موقع",
                        ExpenseKind = SiteExpenseKind.PassThrough,
                        PaidBy = SiteExpensePaidBy.Office,
                        FeeItemId = feeItem.Id,
                        Amount = 63517.22m
                    });
                context.SaveChanges();

                var document = new SiteReportService(context).BuildReport(
                    project.Id, SiteReportKind.Client,
                    new SiteReportOptions { IncludeFinancial = true });

                var tables = document.Sections.OfType<TableSection>()
                    .Where(t => t.Title.Contains("تفصيل تكاليف المشروع"))
                    .ToList();
                Assert.Equal(2, tables.Count);

                foreach (var table in tables)
                {
                    var sum = table.Rows
                        .SelectMany(r => r.Cells)
                        .Where(c => c.Number.HasValue)
                        .Sum(c => c.Number!.Value);
                    Assert.Equal(4628551.80m, sum);
                }

                var byCategory = tables.Single(
                    t => t.Title.Contains("بالفئة"));
                var categoryText = string.Join("\n", byCategory.Rows
                    .SelectMany(r => r.Cells)
                    .Select(c => c.FormatForDisplay()));
                Assert.Contains("مشتريات مكتب نيابةً عن العميل", categoryText);
                Assert.Contains("رسوم حكومية", categoryText);
                Assert.Contains("نثريات موقع", categoryText);

                var byStage = tables.Single(
                    t => t.Title.Contains("بالمرحلة"));
                var stageText = string.Join("\n", byStage.Rows
                    .SelectMany(r => r.Cells)
                    .Select(c => c.FormatForDisplay()));
                Assert.Contains("القواعد المسلحة", stageText);
                Assert.Contains("سقف الروف", stageText);
                Assert.DoesNotContain("غير مرتبطة بمرحلة", stageText);
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        [Fact]
        public void Guard_BreakdownMismatch_ThrowsArabicMessage()
        {
            var costs = new SiteReportProjectCosts
            {
                ProjectCosts = 4561034.58m,
                PassThroughPaidByOffice = 67517.22m,
                ByCategory = new()
                {
                    ("مشتريات مكتب نيابةً عن العميل", 4561034.58m)
                },
                ByStage = new()
                {
                    ("غير مرتبطة بمرحلة", 4561034.58m)
                }
            };

            var ex = Assert.Throws<InvalidOperationException>(
                () => SiteReportService.ValidateCostBreakdownTotals(costs));
            Assert.Contains("لا يساوي إجمالي تكاليف المشروع", ex.Message);
        }

        [Fact]
        public void Guard_BreakdownMatches_Passes()
        {
            var costs = new SiteReportProjectCosts
            {
                ProjectCosts = 4561034.58m,
                PassThroughPaidByOffice = 67517.22m,
                ByCategory = new()
                {
                    ("مشتريات مكتب نيابةً عن العميل", 4561034.58m),
                    ("رسوم حكومية", 4000m),
                    ("نثريات موقع", 63517.22m)
                },
                ByStage = new()
                {
                    ("القواعد المسلحة", 4004000m),
                    ("سقف الروف", 624551.80m)
                }
            };

            SiteReportService.ValidateCostBreakdownTotals(costs);
        }
    }
}
