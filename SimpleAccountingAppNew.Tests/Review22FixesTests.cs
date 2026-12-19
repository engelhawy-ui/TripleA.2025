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
    /// إصلاحات مراجعة v02.18.22 (M1/M4) في تقرير المالك:
    /// متبقي الأتعاب والنيابة موسومان بنطاقهما وداخل الصافي فلا
    /// يُضافان إليه، إجمالي التحمل يشمل نيابة هذا المشروع،
    /// وفاتورة «سيدفعها العميل» غير المسددة لا تُعرض مدفوعة
    /// مع بقاء الصافي محايدًا. بيانات اصطناعية فقط، ومجموعة
    /// الصلاحيات لأن اختبار المحمّل يحفظ في قاعدة مؤقتة.
    /// </summary>
    [Collection("PermissionService")]
    public class Review22FixesTests
    {
        private static readonly DateTime Today = new(2026, 12, 20);

        private static SiteReportData Sample()
            => new()
            {
                ProjectName = "مشروع تجريبي",
                ProjectCode = "PRJ-R22",
                Status = "قيد التنفيذ",
                ProgressPercentage = 50m,
                Client = new SiteReportClientInfo
                {
                    OwnerName = "عميل تجريبي",
                    Balance = 100000m,
                    IncomeTotal = 100000m
                },
                ProjectCosts = new SiteReportProjectCosts
                {
                    ProjectCosts = 100000m,
                    ClientDirectCosts = 10000m,
                    ClientDirectPayableCosts = 20000m,
                    PassThroughPaidByOffice = 30000m,
                    AccruedFees = 8000m,
                    HasSupervisionContract = true
                },
                Fees = new SiteReportFees
                {
                    ContractNumber = "SUP-R22",
                    KindText = "نسبة مئوية",
                    AccruedFees = 8000m,
                    CollectedFees = 3000m,
                    RemainingFees = 5000m,
                    HasRecoverable = true,
                    RecoverablePaid = 90000m,
                    RecoverableCollected = 10000m,
                    RecoverableRemaining = 80000m
                }
            };

        private static ReportDocument Build(
            SiteReportData data, SiteReportKind kind = SiteReportKind.Client)
            => SiteReportDocumentBuilder.Build(
                kind, data,
                new SiteReportOptions { IncludeFinancial = true },
                officeName: "مكتب تجريبي", issuedAt: Today);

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

        [Fact]
        public void OwnerReport_RemainingFeesAndRecoverable_InsideNetNotAddedAgain()
        {
            var document = Build(Sample());
            var text = Flatten(document);

            // الصافي كما كان قبل الفصل: 100,000 + 10,000 مدفوعة
            // + 20,000 غير مسددة مقابلةً − 100,000 تكاليف
            // − 30,000 نيابة هذا المشروع − 8,000 أتعاب = −8,000
            var balance = Section(document, "رصيد العميل");
            Assert.Equal(-8000m, Net(balance));

            // متبقي الأتعاب: داخل الصافي صراحة فلا يُضاف إليه
            var fees = Section(document, "أتعاب الإشراف");
            Assert.Equal(5000m, Metric(fees, "المتبقي"));
            Assert.Contains(fees.Metrics, m =>
                m.Label == "المتبقي والصافي"
                && m.Value.Text!.Contains("داخل تسوية «الصافي»")
                && m.Value.Text.Contains("فلا يُضاف المتبقي إلى الصافي"));

            // النيابة: نطاقها إجمالي العقد موسوم في العنوان
            // والأسطر، مقابل نيابة هذا المشروع وحدها في الصافي
            var recoverable = Section(document, "مدفوعة نيابةً");
            Assert.Contains("إجمالي عقد الإشراف", recoverable.Title);
            Assert.Equal(80000m, Metric(recoverable, "المتبقي (إجمالي العقد)"));
            Assert.Contains(recoverable.Metrics, m =>
                m.Label == "نطاق هذا القسم والصافي"
                && m.Value.Text!.Contains("إجمالي عقد الإشراف كله")
                && m.Value.Text.Contains("يحتسب نيابة هذا المشروع فقط")
                && m.Value.Text.Contains("فلا يُضاف «المتبقي» هنا إلى الصافي"));
            Assert.Contains("نيابة هذا المشروع", text);
        }

        [Fact]
        public void OwnerReport_TotalClientBorne_IncludesThisProjectPassThrough()
        {
            var document = Build(Sample());
            var costs = Section(document, "تكاليف المشروع وتحمل العميل");

            Assert.Equal(10000m, Metric(costs, "منها دفعها العميل مباشرة"));
            Assert.Equal(20000m,
                Metric(costs, "منها سيدفعها العميل مباشرة للمورد"));
            Assert.Equal(30000m,
                Metric(costs, "دفعها المكتب نيابةً عن العميل في هذا المشروع"));
            // 100,000 تكاليف + 30,000 نيابة هذا المشروع + 8,000 أتعاب
            var total = costs.Metrics.Single(
                m => m.Label.StartsWith("إجمالي تحمل العميل"));
            Assert.Equal(138000m, total.Value.Number!.Value);
            Assert.Contains("تكاليف المشروع", total.Label);
            Assert.Contains("نيابةً عنه في هذا المشروع", total.Label);
            Assert.Contains("الأتعاب المستحقة", total.Label);
        }

        [Fact]
        public void OwnerReport_ClientDirectPayable_NotShownAsPaid_NetNeutral()
        {
            var document = Build(Sample());
            var balance = Section(document, "رصيد العميل");

            // المدفوعة فعلًا وحدها «دفعها»؛ غير المسددة باسمها
            Assert.Equal(10000m,
                Metric(balance, "دفعها العميل مباشرة ضمن تكاليف المشروع"));
            var payable = balance.Metrics.Single(
                m => m.Label.Contains("سيدفعها العميل مباشرة للمورد"));
            Assert.Equal(20000m, payable.Value.Number!.Value);
            Assert.Contains("غير مسددة بعد", payable.Label);
            Assert.Contains("لا تظهر مستحقة للمكتب", payable.Label);
            Assert.DoesNotContain(balance.Metrics, m =>
                m.Label.StartsWith("دفعها العميل مباشرة")
                && m.Value.Number == 20000m);
            // تعريف الصافي يشرح مقابلتها، والصافي محايد كما أعلاه
            Assert.Contains(balance.Metrics, m =>
                m.Label == "تعريف الصافي"
                && m.Value.Text!.Contains("ما سيدفعه مباشرة للمورد غير المسدد"));
            Assert.Equal(-8000m, Net(balance));
        }

        [Fact]
        public void ProjectReport_NoNetAbove_NotesDoNotClaimOne_ScopeStillLabelled()
        {
            // تقرير المشروع الداخلي بلا قسم رصيد/صافي: لا ادعاء
            // «الصافي أعلاه»، ونطاق النيابة يبقى موسومًا.
            var document = Build(Sample(), SiteReportKind.Project);
            var text = Flatten(document);
            Assert.DoesNotContain("المتبقي والصافي", text);
            Assert.DoesNotContain("نطاق هذا القسم والصافي", text);
            Assert.Contains("تعريف المتبقي", text);
            Assert.Contains("إجمالي عقد الإشراف كله", text);
            Assert.Contains("منها سيدفعها العميل مباشرة للمورد", text);
        }

        [Fact]
        public void Loader_ApprovedPayableInvoice_SeparatedFromPaid_NetNeutral()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-review22-" + Guid.NewGuid().ToString("N"));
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
                    ClientCode = "C-R22", OwnerName = "عميل تجريبي"
                };
                var supplier = new SupplierOrContractor
                {
                    Name = "مورد تجريبي", Type = "مورد"
                };
                var type = new SiteProjectType { TypeName = "سكني" };
                context.AddRange(client, supplier, type);
                context.SaveChanges();
                var project = new SiteProject
                {
                    ProjectCode = "PRJ-R22",
                    ProjectName = "مشروع تجريبي",
                    ClientId = client.ID,
                    SiteAddress = "عنوان",
                    ProjectTypeId = type.Id,
                    Status = "قيد التنفيذ"
                };
                context.SiteProjects.Add(project);
                context.SaveChanges();
                context.PurchaseInvoices.AddRange(
                    new PurchaseInvoice
                    {
                        InvoiceNumber = "PI-PAID",
                        InvoiceDate = new DateTime(2026, 12, 1),
                        SupplierOrContractorId = supplier.ID,
                        ClientId = client.ID,
                        SiteProjectId = project.Id,
                        TotalAmount = 30000m,
                        Payer = PurchaseInvoicePayer.ClientDirectPaid,
                        IsApproved = true
                    },
                    new PurchaseInvoice
                    {
                        InvoiceNumber = "PI-PAYABLE",
                        InvoiceDate = new DateTime(2026, 12, 2),
                        SupplierOrContractorId = supplier.ID,
                        ClientId = client.ID,
                        SiteProjectId = project.Id,
                        TotalAmount = 50000m,
                        Payer = PurchaseInvoicePayer.ClientDirectPayable,
                        IsApproved = true
                    });
                context.SaveChanges();

                var document = new SiteReportService(context).BuildReport(
                    project.Id, SiteReportKind.Client,
                    new SiteReportOptions { IncludeFinancial = true });
                var text = Flatten(document);

                var costs = Section(document, "تكاليف المشروع وتحمل العميل");
                Assert.Equal(80000m, costs.Metrics.Single(
                    m => m.Label == "تكاليف المشروع").Value.Number!.Value);
                Assert.Equal(30000m,
                    Metric(costs, "منها دفعها العميل مباشرة"));
                Assert.Equal(50000m,
                    Metric(costs, "منها سيدفعها العميل مباشرة للمورد"));
                // تفصيل الفئة يفصلهما أيضًا
                Assert.Contains("خامات دفعها العميل مباشرة", text);
                Assert.Contains(
                    "خامات سيدفعها العميل مباشرة (غير مسددة بعد)", text);

                // الصافي محايد: 0 + 30,000 + 50,000 مقابلةً
                // − 80,000 تكاليف = 0، وغير المسددة ليست للمكتب
                var balance = Section(document, "رصيد العميل");
                Assert.Equal(0m, Net(balance));
                Assert.DoesNotContain(balance.Metrics, m =>
                    m.Label.StartsWith("دفعها العميل مباشرة")
                    && m.Value.Number == 50000m);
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
