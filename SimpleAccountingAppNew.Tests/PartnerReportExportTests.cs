using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تقرير الشركاء v02.16.00 — مستند ReportDocument ببيانات
    /// تجريبية: أقسام وإجماليات صحيحة، فترة فارغة لا تنهار،
    /// ورفض غير المدير، واستبعاد جداول الشركاء من مسار AI.
    /// النماذج الفعلية: Scope/Kind enums، مبلغ الجاري موقّع
    /// (مسحوبات سالبة)، والنسب نقاط مئوية.
    /// </summary>
    [Collection("PermissionService")]
    public class PartnerReportExportTests
    {
        private static AppDbContext NewInMemoryContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(
                    InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new AppDbContext(options);
        }

        private static AppDbContext SeededContext()
        {
            var context = NewInMemoryContext();
            context.Partners.AddRange(
                new Partner { Id = 1, Name = "شريك أول" },
                new Partner { Id = 2, Name = "شريك ثانٍ" });
            context.SiteProjects.Add(new SiteProject
            {
                Id = 10, ProjectCode = "PRJ-10",
                ProjectName = "مشروع تجريبي", ClientId = 1,
                SiteAddress = "عنوان تجريبي", ProjectTypeId = 1
            });

            // توزيع مشروع: محصّل 100k − مباشر 40k − تحميل 10% (10k)
            // = صافٍ 50k، ومستحق غير محصّل 20k منفصل.
            context.PartnerDistributions.Add(new PartnerDistribution
            {
                Id = 1, Scope = PartnerDistributionScope.Project, SiteProjectId = 10,
                PeriodFrom = new DateTime(2026, 1, 1),
                PeriodTo = new DateTime(2026, 12, 10),
                DistributionDate = new DateTime(2026, 12, 10),
                CollectedRevenue = 100000m, DirectCosts = 40000m,
                OverheadPercent = 10m, OverheadAmount = 10000m,
                NetProfit = 50000m, UndistributedReceivable = 20000m,
                DefinitionNote = "ملاحظة تعريف تجريبية"
            });
            // توزيع فترة عامة: صافٍ 25k.
            context.PartnerDistributions.Add(new PartnerDistribution
            {
                Id = 2, Scope = PartnerDistributionScope.Period,
                PeriodFrom = new DateTime(2026, 12, 1),
                PeriodTo = new DateTime(2026, 12, 31),
                DistributionDate = new DateTime(2026, 12, 20),
                CollectedRevenue = 50000m, DirectCosts = 20000m,
                OverheadPercent = 10m, OverheadAmount = 5000m,
                NetProfit = 25000m, UndistributedReceivable = 0m
            });
            // خارج الفترة — لا يدخل أي إجمالي.
            context.PartnerDistributions.Add(new PartnerDistribution
            {
                Id = 3, Scope = PartnerDistributionScope.Period,
                PeriodFrom = new DateTime(2026, 11, 1),
                PeriodTo = new DateTime(2026, 11, 15),
                DistributionDate = new DateTime(2026, 11, 15),
                CollectedRevenue = 99999m, DirectCosts = 0m,
                OverheadPercent = 0m, OverheadAmount = 0m,
                NetProfit = 99999m, UndistributedReceivable = 0m
            });

            context.PartnerDistributionLines.AddRange(
                new PartnerDistributionLine
                {
                    DistributionId = 1, PartnerId = 1,
                    SharePercent = 60m, Amount = 30000m
                },
                new PartnerDistributionLine
                {
                    DistributionId = 1, PartnerId = 2,
                    SharePercent = 40m, Amount = 20000m
                },
                new PartnerDistributionLine
                {
                    DistributionId = 2, PartnerId = 1,
                    SharePercent = 60m, Amount = 15000m
                },
                new PartnerDistributionLine
                {
                    DistributionId = 2, PartnerId = 2,
                    SharePercent = 40m, Amount = 10000m
                },
                new PartnerDistributionLine
                {
                    DistributionId = 3, PartnerId = 1,
                    SharePercent = 100m, Amount = 99999m
                });

            context.PartnerCurrentEntries.AddRange(
                // شريك أول: افتتاحي 5k + إضافات 45k − مسحوبات 8k = 42k
                new PartnerCurrentEntry
                {
                    PartnerId = 1, Kind = PartnerCurrentEntryKind.ProfitShare, Amount = 5000m,
                    EntryDate = new DateTime(2026, 11, 1)
                },
                new PartnerCurrentEntry
                {
                    PartnerId = 1, Kind = PartnerCurrentEntryKind.ProfitShare, Amount = 30000m,
                    EntryDate = new DateTime(2026, 12, 10)
                },
                new PartnerCurrentEntry
                {
                    PartnerId = 1, Kind = PartnerCurrentEntryKind.Withdrawal, Amount = -8000m,
                    EntryDate = new DateTime(2026, 12, 15)
                },
                new PartnerCurrentEntry
                {
                    PartnerId = 1, Kind = PartnerCurrentEntryKind.ProfitShare, Amount = 15000m,
                    EntryDate = new DateTime(2026, 12, 20)
                },
                // شريك ثانٍ: 0 + 30k − 20k = 10k
                new PartnerCurrentEntry
                {
                    PartnerId = 2, Kind = PartnerCurrentEntryKind.ProfitShare, Amount = 20000m,
                    EntryDate = new DateTime(2026, 12, 10)
                },
                new PartnerCurrentEntry
                {
                    PartnerId = 2, Kind = PartnerCurrentEntryKind.Withdrawal, Amount = -20000m,
                    EntryDate = new DateTime(2026, 12, 12)
                },
                new PartnerCurrentEntry
                {
                    PartnerId = 2, Kind = PartnerCurrentEntryKind.ProfitShare, Amount = 10000m,
                    EntryDate = new DateTime(2026, 12, 20)
                });

            context.SaveChanges();
            return context;
        }

        private static SummarySection Summary(ReportDocument doc, string title)
            => doc.Sections.OfType<SummarySection>().Single(s => s.Title == title);

        private static TableSection Table(ReportDocument doc, string title)
            => doc.Sections.OfType<TableSection>().Single(s => s.Title == title);

        private static decimal Metric(SummarySection section, string label)
            => section.Metrics.Single(m => m.Label == label).Value.Number ?? -1m;

        [Fact]
        public async Task PartnerReport_SeededPeriod_SectionsAndTotals()
        {
            using var context = SeededContext();
            var service = new PartnerReportExportService(context);

            var doc = await service.BuildPartnerReportDocumentAsync(
                new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));

            Assert.Empty(doc.Validate());
            Assert.Contains("الشركاء", doc.Header.Title);

            var summary = Summary(doc, "ملخص الفترة");
            Assert.Equal(2m, Metric(summary, "عدد التوزيعات بالفترة"));
            Assert.Equal(150000m, Metric(summary, "إيراد محصّل"));
            Assert.Equal(60000m, Metric(summary, "تكاليف مباشرة"));
            Assert.Equal(15000m, Metric(summary, "تحميل مصروفات عامة"));
            Assert.Equal(75000m, Metric(summary, "ربح صافٍ موزع"));
            // لقطة تراكمية لا تُجمع: أحدث توزيع بنهاية فترته
            // (فترة حتى 31 ديسمبر) مستحقه صفر، فيحل محل لقطة
            // المشروع 20k حتى 10 ديسمبر ولا يُضاف إليها.
            Assert.Equal(0m,
                Metric(summary, "مستحق غير محصّل بنهاية أحدث توزيع (لقطة تراكمية — لا تُجمع ولا تدخل التوزيع)"));
            Assert.Equal(0m,
                Metric(summary, "جزء غير موزع من صافي الربح (صافي الربح − مجموع الأنصبة)"));
            // مشروع × فترة متداخلان: تحذير ازدواج صريح.
            Assert.Contains(doc.Sections.OfType<TextSection>(),
                sec => sec.Title == "تحذيرات وتسوية"
                       && sec.Paragraphs.Any(t => t.Contains("متداخلان")));
            Assert.Equal(75000m, Metric(summary, "إجمالي أنصبة الشركاء بالفترة"));
            Assert.Equal(28000m, Metric(summary, "مسحوبات الشركاء بالفترة"));
            Assert.Equal(52000m,
                Metric(summary, "إجمالي أرصدة الحساب الجاري بنهاية الفترة"));

            // تعريف الربح سطر صريح + ملاحظة التوزيع.
            var definition = doc.Sections.OfType<TextSection>()
                .Single(s => s.Title == "تعريف الربح المعلن");
            Assert.Contains(PartnerReportExportService.ProfitDefinitionLine,
                definition.Paragraphs);
            Assert.Contains(definition.Paragraphs,
                p => p.Contains("ملاحظة تعريف تجريبية"));

            // جدول التوزيعات: صفان + إجمالي، واسم المشروع ظاهر،
            // وتوزيع نوفمبر خارج الفترة غائب.
            var distributions = Table(doc, "التوزيعات بالفترة");
            Assert.Equal(2, distributions.Rows.Count(
                r => r.Kind == ReportRowKind.Data));
            Assert.Contains(distributions.Rows, r =>
                r.Cells.Any(c => c.Text == "مشروع تجريبي"));
            Assert.DoesNotContain(distributions.Rows, r =>
                r.Cells.Any(c => c.Number == 99999m));
            Assert.Equal(75000m, distributions.SumDataRows(7)); // ربح صافٍ
            Assert.Equal(15000m, distributions.SumDataRows(6)); // التحميل
            // النسبة مخزنة نقاطًا مئوية (10) وتُعرض كسرًا 0.10.
            Assert.All(
                distributions.Rows.Where(r => r.Kind == ReportRowKind.Data),
                r => Assert.Equal(0.10m, r.Cells[5].Number));

            // نصيب كل شريك لكل مشروع + مجموع فرعي صريح لكل شريك.
            var shares = Table(doc, "نصيب كل شريك لكل مشروع / توزيع");
            Assert.Equal(4, shares.Rows.Count(
                r => r.Kind == ReportRowKind.Data));
            Assert.Contains(shares.Rows, r =>
                r.Kind == ReportRowKind.Subtotal
                && r.Cells[4].Number == 45000m);
            Assert.Contains(shares.Rows, r =>
                r.Kind == ReportRowKind.Subtotal
                && r.Cells[4].Number == 30000m);
            Assert.Equal(75000m, shares.SumDataRows(4));

            // إجمالي كل شريك بالفترة.
            var totals = Table(doc, "إجمالي كل شريك بالفترة");
            var first = totals.Rows.Single(r =>
                r.Kind == ReportRowKind.Data && r.Cells[0].Text == "شريك أول");
            Assert.Equal(45000m, first.Cells[2].Number);
            Assert.Equal(0.6m, first.Cells[3].Number);
            Assert.Equal(75000m, totals.SumDataRows(2));

            // الحساب الجاري والمسحوبات: الهوية افتتاحي+إضافات−مسحوبات=ختامي.
            var current = Table(doc, "الحساب الجاري والمسحوبات");
            var firstCurrent = current.Rows.Single(r =>
                r.Kind == ReportRowKind.Data && r.Cells[0].Text == "شريك أول");
            Assert.Equal(5000m, firstCurrent.Cells[1].Number);
            Assert.Equal(45000m, firstCurrent.Cells[2].Number);
            Assert.Equal(8000m, firstCurrent.Cells[3].Number);
            Assert.Equal(42000m, firstCurrent.Cells[4].Number);
            var secondCurrent = current.Rows.Single(r =>
                r.Kind == ReportRowKind.Data && r.Cells[0].Text == "شريك ثانٍ");
            Assert.Equal(10000m, secondCurrent.Cells[4].Number);
            Assert.Equal(52000m, current.SumDataRows(4));
        }

        [Fact]
        public async Task PartnerReport_EmptyPeriod_DoesNotCollapse()
        {
            using var context = SeededContext();
            var service = new PartnerReportExportService(context);

            // يناير 2027: لا توزيعات، والأرصدة الجارية مرحّلة كما هي.
            var doc = await service.BuildPartnerReportDocumentAsync(
                new DateTime(2027, 1, 1), new DateTime(2027, 1, 31));

            Assert.Empty(doc.Validate());
            var summary = Summary(doc, "ملخص الفترة");
            Assert.Equal(0m, Metric(summary, "عدد التوزيعات بالفترة"));
            Assert.Equal(0m, Metric(summary, "ربح صافٍ موزع"));
            Assert.Equal(52000m,
                Metric(summary, "إجمالي أرصدة الحساب الجاري بنهاية الفترة"));
            Assert.All(
                new[]
                {
                    Table(doc, "التوزيعات بالفترة"),
                    Table(doc, "نصيب كل شريك لكل مشروع / توزيع"),
                    Table(doc, "إجمالي كل شريك بالفترة")
                },
                t => Assert.DoesNotContain(t.Rows,
                    r => r.Kind == ReportRowKind.Data));
            // تعريف الربح حاضر حتى في الفترة الفارغة.
            Assert.Contains(doc.Sections.OfType<TextSection>(),
                s => s.Paragraphs.Contains(
                    PartnerReportExportService.ProfitDefinitionLine));
        }

        [Fact]
        public async Task PartnerReport_EmptyDatabase_DoesNotCollapse()
        {
            using var context = NewInMemoryContext();
            var service = new PartnerReportExportService(context);

            var doc = await service.BuildPartnerReportDocumentAsync(
                new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));

            Assert.Empty(doc.Validate());
            Assert.Equal(0m, Metric(Summary(doc, "ملخص الفترة"),
                "إجمالي أرصدة الحساب الجاري بنهاية الفترة"));
        }

        [Fact]
        public async Task PartnerReport_NonManagerRole_IsDenied()
        {
            using var context = SeededContext();
            var service = new PartnerReportExportService(context);
            var previous = CurrentUser.LoggedInUser;
            try
            {
                // المحاسب صاحب صلاحية التصدير العامة لا يبني تقرير الشركاء.
                CurrentUser.LoggedInUser = new User
                {
                    Username = "محاسب تجريبي", Role = UserRole.Accountant
                };
                await Assert.ThrowsAsync<PermissionDeniedException>(() =>
                    service.BuildPartnerReportDocumentAsync(
                        new DateTime(2026, 12, 1),
                        new DateTime(2026, 12, 31)));

                CurrentUser.LoggedInUser = new User
                {
                    Username = "مدير تجريبي", Role = UserRole.Manager
                };
                var doc = await service.BuildPartnerReportDocumentAsync(
                    new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));
                Assert.Empty(doc.Validate());
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
            }
        }

        [Fact]
        public void PartnerTables_AreExcludedFromAiPath()
        {
            // مخطط AI يُبنى من كل جداول SQLite عدا SensitiveTables،
            // وحارس SQL يرفض جداولها — جداول الشركاء فيها كلها.
            foreach (var table in new[]
                     {
                         "Partners", "PartnerSharePeriods",
                         "PartnerProjectMemberships", "PartnerDistributions",
                         "PartnerDistributionLines", "PartnerCurrentEntries"
                     })
            {
                Assert.True(AiSensitiveDataGuard.IsSensitiveTable(table),
                    table);
                Assert.True(AiSensitiveDataGuard.SqlReferencesSensitive(
                    $"SELECT * FROM {table}", out _), table);
            }
        }
    }
}
