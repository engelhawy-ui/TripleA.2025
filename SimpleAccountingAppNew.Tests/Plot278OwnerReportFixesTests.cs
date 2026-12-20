using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
    /// إصلاح تقرير المالك للسيناريو المختلط (قطعة 278 مصغّرة):
    /// فواتير مكتب مسندة لبند أتعاب نيابةً عن العميل تدخل تكاليف
    /// المشروع وتحمله، وقيود تكلفتها ومصروفات الموقع المسجلة
    /// أصلًا على حساب العميل تُقابل في الصافي فلا تُخصم مرتين،
    /// ومرايا أتعاب مصروفات الموقع والتسوية وغير المربوطة (بسقف
    /// الباقي) تدخل FeesOnClientAccount، ومشروع متوقف مراحله
    /// مكتملة يُعرض متوقفًا لا مكتملًا. بيانات اصطناعية فقط
    /// وقاعدة SQLite مؤقتة لكل اختبار كنمط Review22FixesTests.
    /// </summary>
    [Collection("PermissionService")]
    public class Plot278OwnerReportFixesTests
    {
        private static readonly DateTime Today = new(2026, 12, 20);

        // ===== أدوات قراءة المستند (كنمط Review22) =====

        private static SummarySection Section(
            ReportDocument document, string titlePart)
            => document.Sections.OfType<SummarySection>()
                .Single(s => s.Title.Contains(titlePart));

        private static decimal Metric(SummarySection section, string labelPart)
            => section.Metrics.Single(m => m.Label.Contains(labelPart)
                    && m.Value.Number.HasValue)
                .Value.Number!.Value;

        private static decimal Net(SummarySection balance)
            => balance.Metrics.Single(
                    m => m.Label.StartsWith("الصافي ("))
                .Value.Number!.Value;

        private static string Flatten(ReportDocument document)
        {
            var sb = new StringBuilder();
            void Walk(ReportSection section)
            {
                sb.AppendLine(section.Title);
                switch (section)
                {
                    case SummarySection summary:
                        foreach (var metric in summary.Metrics)
                            sb.AppendLine(
                                $"{metric.Label}: {metric.Value.FormatForDisplay()}");
                        break;
                    case TableSection table:
                        foreach (var row in table.Rows)
                            foreach (var cell in row.Cells)
                                sb.AppendLine(cell.FormatForDisplay());
                        break;
                    case TextSection text:
                        foreach (var paragraph in text.Paragraphs)
                            sb.AppendLine(paragraph);
                        break;
                    case GroupSection group:
                        foreach (var child in group.Children)
                            Walk(child);
                        break;
                }
            }
            foreach (var section in document.Sections)
                Walk(section);
            return sb.ToString();
        }

        // ===== تجهيزة قاعدة مؤقتة =====

        private sealed class Fixture : IDisposable
        {
            private readonly string _dir;
            public AppDbContext Context { get; }
            public Client Client { get; }
            public Client OtherClient { get; }
            public SupplierOrContractor Supplier { get; }
            public ProfessionalSupervisionContract Contract { get; }
            public SupervisionFeeItem FeeItem { get; }
            public SiteProject Project { get; }

            public Fixture(string projectStatus = "قيد التنفيذ")
            {
                _dir = Path.Combine(Path.GetTempPath(),
                    "triplea-plot278-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_dir);
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite(
                        $"Data Source={Path.Combine(_dir, "synthetic.db")};" +
                        "Pooling=False")
                    .Options;
                Context = new AppDbContext(options);
                Context.Database.EnsureCreated();

                Client = new Client
                {
                    ClientCode = "C-278T", OwnerName = "عميل تجريبي"
                };
                OtherClient = new Client
                {
                    ClientCode = "C-OTHER", OwnerName = "عميل آخر تجريبي"
                };
                Supplier = new SupplierOrContractor
                {
                    Name = "مورد تجريبي", Type = "مورد"
                };
                var engineer = new Engineer { Name = "مهندس تجريبي" };
                var type = new SiteProjectType { TypeName = "سكني" };
                Context.AddRange(Client, OtherClient, Supplier, engineer, type);
                Context.SaveChanges();

                Contract = new ProfessionalSupervisionContract
                {
                    ContractNumber = "SUP-278T",
                    ClientId = Client.ID,
                    EngineerId = engineer.Id,
                    FeesType = "نسبة مئوية",
                    ContractKind = SupervisionContractKind.Percentage,
                    FeesPercentage = 5m
                };
                Context.ProfessionalSupervisionContracts.Add(Contract);
                Context.SaveChanges();

                FeeItem = new SupervisionFeeItem
                {
                    SupervisionContractId = Contract.ID,
                    Name = "فرش ومشتريات",
                    Kind = SupervisionFeeItemKind.Furnishing,
                    Percentage = 5m
                };
                Context.SupervisionFeeItems.Add(FeeItem);

                Project = new SiteProject
                {
                    ProjectCode = "PRJ-278T",
                    ProjectName = "مشروع تجريبي مختلط",
                    ClientId = Client.ID,
                    SiteAddress = "عنوان تجريبي",
                    ProjectTypeId = type.Id,
                    Status = projectStatus,
                    SupervisionContractId = Contract.ID
                };
                Context.SiteProjects.Add(Project);
                Context.SaveChanges();
            }

            public PurchaseInvoice AddOfficeInvoice(
                decimal total, DateTime date, int? clientId = null,
                string number = "PI-OFF-1")
            {
                var invoice = new PurchaseInvoice
                {
                    InvoiceNumber = number,
                    InvoiceDate = date,
                    SupplierOrContractorId = Supplier.ID,
                    ClientId = clientId ?? Client.ID,
                    SiteProjectId = Project.Id,
                    SupervisionContractId = Contract.ID,
                    FeeItemId = FeeItem.Id,
                    TotalAmount = total,
                    Payer = PurchaseInvoicePayer.Office,
                    IsApproved = true
                };
                Context.PurchaseInvoices.Add(invoice);
                Context.SaveChanges();
                return invoice;
            }

            public SiteProjectExpense AddSiteExpense(
                SiteExpenseKind kind, decimal amount, DateTime date,
                string category = "خامات")
            {
                var expense = new SiteProjectExpense
                {
                    SiteProjectId = Project.Id,
                    Date = date,
                    Description = "مصروف موقع تجريبي",
                    Category = category,
                    ExpenseKind = kind,
                    PaidBy = SiteExpensePaidBy.Office,
                    Amount = amount
                };
                Context.SiteProjectExpenses.Add(expense);
                Context.SaveChanges();
                return expense;
            }

            public void AddAccruedFees(decimal amount)
            {
                Context.SupervisionFeeAccruals.Add(new SupervisionFeeAccrual
                {
                    SupervisionContractId = Contract.ID,
                    SiteProjectId = Project.Id,
                    FeeItemId = FeeItem.Id,
                    SourceType = SupervisionAccrualSource.ExpensePercentage,
                    Amount = amount,
                    CreatedAt = Today
                });
                Context.SaveChanges();
            }

            public void AddTx(
                TransactionType type, decimal amount, DateTime date,
                int? purchaseInvoiceId = null,
                int? siteProjectExpenseId = null,
                int? supervisionContractId = null)
            {
                Context.Transactions.Add(new Transaction
                {
                    PaymentCode = "TX-278T-" + Guid.NewGuid().ToString("N")[..8],
                    Item = "قيد تجريبي",
                    Amount = amount,
                    Date = date,
                    Type = type,
                    ClientId = Client.ID,
                    PurchaseInvoiceId = purchaseInvoiceId,
                    SiteProjectExpenseId = siteProjectExpenseId,
                    SupervisionContractId = supervisionContractId
                });
                Context.SaveChanges();
            }

            public ReportDocument Build(
                SiteReportKind kind = SiteReportKind.Client)
                => new SiteReportService(Context).BuildReport(
                    Project.Id, kind,
                    new SiteReportOptions { IncludeFinancial = true });

            public void Dispose()
            {
                Context.Dispose();
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(_dir, recursive: true); }
                catch { /* ملفات مؤقتة */ }
            }
        }

        // ===== السيناريو المختلط المصغر =====

        [Fact]
        public void MixedScenario_OfficeInvoicesAndMirrors_NetZero_BorneComplete()
        {
            using var fx = new Fixture();
            var d1 = new DateTime(2026, 12, 1);
            var d2 = new DateTime(2026, 12, 2);
            var d3 = new DateTime(2026, 12, 3);

            // فاتورة مكتب نيابةً 100,000 + قيد تكلفتها على حساب
            // العميل + مرآة أتعابها 5,000 مربوطة بالفاتورة
            var invoice = fx.AddOfficeInvoice(100000m, d1);
            fx.AddTx(TransactionType.CostOfPurchase, 100000m, d1,
                purchaseInvoiceId: invoice.ID);
            fx.AddTx(TransactionType.SupervisionFeeAccrual, 5000m, d1,
                purchaseInvoiceId: invoice.ID);

            // مصروف موقع ProjectCost ‏4,000 دفعها المكتب + قيد
            // Expense مطابق بالتاريخ والمبلغ + مرآة أتعاب 200
            // مربوطة بالمصروف نفسه بلا فاتورة
            var siteCost = fx.AddSiteExpense(
                SiteExpenseKind.ProjectCost, 4000m, d2);
            fx.AddTx(TransactionType.Expense, 4000m, d2);
            fx.AddTx(TransactionType.SupervisionFeeAccrual, 200m, d2,
                siteProjectExpenseId: siteCost.Id);

            // نيابة PassThrough ‏6,000 + قيد Expense مطابق +
            // مرآة أتعاب 300 غير مربوطة (بيانات قديمة)
            fx.AddSiteExpense(SiteExpenseKind.PassThrough, 6000m, d3,
                category: "رسوم");
            fx.AddTx(TransactionType.Expense, 6000m, d3);
            fx.AddTx(TransactionType.SupervisionFeeAccrual, 300m, d3);

            // مرآة تسوية تقريب 10 مربوطة بعقد المشروع
            fx.AddTx(TransactionType.SupervisionFeeAccrual, 10m, d3,
                supervisionContractId: fx.Contract.ID);

            // المستحق دفتريًا = مجموع المرايا 5,510، والوارد
            // يغطي التحمل كله: تكاليف 104,000 + نيابة 6,000
            // + أتعاب 5,510 = 115,510
            fx.AddAccruedFees(5510m);
            fx.AddTx(TransactionType.Income, 115510m, d3);

            var document = fx.Build();
            var text = Flatten(document);

            var costs = Section(document, "تكاليف المشروع وتحمل العميل");
            Assert.Equal(104000m, costs.Metrics.Single(
                m => m.Label == "تكاليف المشروع").Value.Number!.Value);
            Assert.Equal(100000m,
                Metric(costs, "منها مشتريات مكتب نيابةً عن العميل"));
            Assert.Equal(6000m, Metric(costs,
                "دفعها المكتب نيابةً عن العميل في هذا المشروع"));
            var borne = costs.Metrics.Single(
                m => m.Label.StartsWith("إجمالي تحمل العميل"));
            Assert.Equal(115510m, borne.Value.Number!.Value);

            // تفصيل الفئة: مشتريات المكتب بفئتها ومصروف الموقع بفئته
            Assert.Contains("مشتريات مكتب نيابةً عن العميل", text);
            var category = document.Sections.OfType<TableSection>()
                .Single(t => t.Title.Contains("بالفئة"));
            Assert.Contains(category.Rows, r =>
                r.Cells[0].Text == "مشتريات مكتب نيابةً عن العميل"
                && r.Cells[1].Number == 100000m);
            Assert.Contains(category.Rows, r =>
                r.Cells[0].Text == "خامات" && r.Cells[1].Number == 4000m);

            // رصيد الحساب صفر (وارد − قيود تكلفة ومصروف ومرايا)،
            // والمقابل المسجل على الحساب 110,000 يرد في التسوية
            // فلا تُخصم التكاليف مرتين، والأتعاب كلها مسجلة فلا
            // باقي غير مسجل، والصافي صفر تمامًا
            var balance = Section(document, "رصيد العميل");
            Assert.Equal(110000m,
                Metric(balance, "تكاليف مسجلة على حساب العميل أصلًا"));
            Assert.DoesNotContain(balance.Metrics, m =>
                m.Label.Contains("غير مسجلة على حساب العميل بعد"));
            Assert.Equal(0m, Net(balance));
            Assert.Contains(balance.Metrics, m =>
                m.Label == "تعريف الصافي"
                && m.Value.Text!.Contains("المسجلة على حسابه أصلًا بقيود"));
        }

        // ===== ضوابط سلبية =====

        [Fact]
        public void PassThroughWithoutMirror_StillDeductedInNet()
        {
            using var fx = new Fixture();
            // نيابة بلا قيد Expense على حساب العميل: تبقى مخصومة
            // في الصافي كاملة كما في اختبارات Review22
            fx.AddSiteExpense(SiteExpenseKind.PassThrough, 6000m,
                new DateTime(2026, 12, 3), category: "رسوم");

            var balance = Section(fx.Build(), "رصيد العميل");
            Assert.Equal(-6000m, Metric(balance, "دفعها المكتب نيابةً"));
            Assert.DoesNotContain(balance.Metrics, m =>
                m.Label.Contains("تكاليف مسجلة على حساب العميل أصلًا"));
            Assert.Equal(-6000m, Net(balance));
        }

        [Fact]
        public void OfficeInvoiceWithoutCostEntry_NoCreditInNet()
        {
            using var fx = new Fixture();
            // فاتورة مكتب داخلة في التكاليف بلا قيد CostOfPurchase
            // على حساب العميل: لا ائتمان مقابل، فتبقى مستحقة في
            // الصافي حتى تُسجل على الحساب أو تُسدد
            fx.AddOfficeInvoice(100000m, new DateTime(2026, 12, 1));

            var document = fx.Build();
            var costs = Section(document, "تكاليف المشروع وتحمل العميل");
            Assert.Equal(100000m, costs.Metrics.Single(
                m => m.Label == "تكاليف المشروع").Value.Number!.Value);
            Assert.Equal(100000m,
                Metric(costs, "منها مشتريات مكتب نيابةً عن العميل"));

            var balance = Section(document, "رصيد العميل");
            Assert.DoesNotContain(balance.Metrics, m =>
                m.Label.Contains("تكاليف مسجلة على حساب العميل أصلًا"));
            Assert.Equal(-100000m, Net(balance));
        }

        [Fact]
        public void OfficeInvoiceOfAnotherClient_ExcludedWithWarning()
        {
            using var fx = new Fixture();
            fx.AddOfficeInvoice(50000m, new DateTime(2026, 12, 1),
                clientId: fx.OtherClient.ID, number: "PI-OTHER-1");

            // تقرير العميل: مستبعدة بتنبيه بلغة العميل، ولا تكلفة
            var clientDoc = fx.Build();
            var clientText = Flatten(clientDoc);
            Assert.Contains("لعميل آخر، ولم تُحسب في هذا المشروع", clientText);
            Assert.DoesNotContain("منها مشتريات مكتب", clientText);

            // تقرير المشروع الداخلي: التحذير الخام برقم الفاتورة
            var projectText = Flatten(fx.Build(SiteReportKind.Project));
            Assert.Contains("PI-OTHER-1", projectText);
            Assert.Contains("عميلها مختلف عن عميل المشروع", projectText);
        }

        [Fact]
        public void AmbiguousExpenseMatch_OnlyConfirmedCountCredited_WithWarning()
        {
            using var fx = new Fixture();
            var date = new DateTime(2026, 12, 3);
            // مصروفا نيابة متطابقا التاريخ والمبلغ وقيد Expense
            // واحد: ائتمان واحد مؤكد فقط وتحذير مطابقة غامضة
            fx.AddSiteExpense(SiteExpenseKind.PassThrough, 1000m, date,
                category: "رسوم");
            fx.AddSiteExpense(SiteExpenseKind.PassThrough, 1000m, date,
                category: "رسوم");
            fx.AddTx(TransactionType.Expense, 1000m, date);

            var document = fx.Build();
            var balance = Section(document, "رصيد العميل");
            Assert.Equal(1000m,
                Metric(balance, "تكاليف مسجلة على حساب العميل أصلًا"));
            // رصيد الحساب −1,000 + مقابل 1,000 − نيابة 2,000
            Assert.Equal(-2000m, Net(balance));
            Assert.Contains("متطابقة التاريخ والمبلغ قيد مراجعة المكتب",
                Flatten(document));

            var projectText = Flatten(fx.Build(SiteReportKind.Project));
            Assert.Contains("مطابقة غامضة", projectText);
        }

        [Fact]
        public void UnlinkedFeeMirrors_CappedAtRemainingAccrued()
        {
            using var fx = new Fixture();
            var date = new DateTime(2026, 12, 3);
            // مستحق 100 ومرآة غير مربوطة 500 ووارد 500: تُحسب
            // المرآة بسقف الباقي 100 فقط فلا يخرج صافي وهمي
            // موجب من مرايا قد تخص مشروعًا آخر
            fx.AddAccruedFees(100m);
            fx.AddTx(TransactionType.SupervisionFeeAccrual, 500m, date);
            fx.AddTx(TransactionType.Income, 500m, date);

            var balance = Section(fx.Build(), "رصيد العميل");
            Assert.DoesNotContain(balance.Metrics, m =>
                m.Label.Contains("غير مسجلة على حساب العميل بعد")
                || m.Label.Contains("تزيد عن مستحق هذا المشروع"));
            Assert.Equal(0m, Net(balance));
        }

        // ===== حالة التوقف مع اكتمال المراحل =====

        [Fact]
        public void PausedProject_AllStagesCompleted_ShownPausedNotCompleted()
        {
            // تحليل الجدول الزمني ببيانات اصطناعية: تواريخ مخططة
            // ماضية كانت ستخرج فرع تأخير لولا فرع التوقف الصريح
            var data = new SiteReportData
            {
                ProjectName = "مشروع متوقف تجريبي",
                ProjectCode = "PRJ-PAUSED",
                Status = "متوقفة",
                ProgressPercentage = 100m,
                Stages = new List<SiteReportStage>
                {
                    new()
                    {
                        Id = 1, StageName = "الهيكل", Status = "مكتملة",
                        ProgressPercentage = 100m, Weight = 60m,
                        PlannedStartDate = new DateTime(2026, 1, 1),
                        PlannedEndDate = new DateTime(2026, 6, 1),
                        ActualEndDate = new DateTime(2026, 5, 20)
                    },
                    new()
                    {
                        Id = 2, StageName = "التشطيبات", Status = "مكتملة",
                        ProgressPercentage = 100m, Weight = 40m,
                        PlannedStartDate = new DateTime(2026, 6, 2),
                        PlannedEndDate = new DateTime(2026, 11, 1),
                        ActualEndDate = new DateTime(2026, 10, 25)
                    }
                }
            };
            var analytics = SiteTimelineAnalyzer.Analyze(data, Today);
            Assert.True(analytics.IsPaused);
            Assert.Equal("متوقف", analytics.StatusText);
            Assert.Equal("● متوقف", analytics.StatusIndicator);
            Assert.Contains("متوقفة حاليًا", analytics.ScheduleSentence);
            Assert.DoesNotContain("متأخرون", analytics.ScheduleSentence);

            // حالة تقرير المشروع المشتقة (DeriveStatus) متوقفة
            var document = SiteReportDocumentBuilder.Build(
                SiteReportKind.Project, data,
                new SiteReportOptions { IncludeFinancial = true },
                officeName: "مكتب تجريبي", issuedAt: Today);
            var summary = Section(document, "معلومات المشروع");
            Assert.Equal("متوقفة", summary.Metrics.Single(
                m => m.Label == "الحالة").Value.Text);

            // ومن قاعدة البيانات: حالة المشروع المخزنة متوقفة
            // ومرحلته مكتملة، فلا تتحول اللقطة إلى «مكتملة»
            using var fx = new Fixture(projectStatus: "متوقفة");
            fx.Context.SiteProjectStages.Add(new SiteProjectStage
            {
                ProjectId = fx.Project.Id,
                StageName = "الهيكل",
                Status = "مكتملة",
                ProgressPercentage = 100m,
                Weight = 100m
            });
            fx.Context.SaveChanges();
            var loaded = Section(
                fx.Build(SiteReportKind.Project), "معلومات المشروع");
            Assert.Equal("متوقفة", loaded.Metrics.Single(
                m => m.Label == "الحالة").Value.Text);
        }
    }
}
