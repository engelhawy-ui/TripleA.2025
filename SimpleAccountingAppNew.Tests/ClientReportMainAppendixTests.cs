using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تقرير العميل الأساسي المختصر + الملحق الفني والتوثيقي
    /// بمكافئ قطعة 278: 18 مرحلة، 24 صورة مصنفة منها 3 حفر
    /// تاريخية 2019 مؤكدة، مقبوضات 4,836,784 وتكاليف
    /// 4,628,551.80 وأتعاب 208,284.82 ورصيد -52.62 مستحق
    /// على العميل.
    /// </summary>
    public class ClientReportMainAppendixTests
    {
        private static readonly DateTime Issued = new(2026, 12, 20);
        private static readonly byte[] Png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

        private static SiteReportData Plot278Equivalent()
        {
            var stageNames = new[]
            {
                "الحفر وتمهيد الموقع", "القواعد العادية", "القواعد المسلحة",
                "أعمدة وحوائط البدروم", "سقف البدروم", "أعمدة الأرضي",
                "سقف الأرضي", "ردم القواعد والرامبات", "مباني البدروم والسور",
                "أعمدة الأول علوي", "سقف الأول علوي", "عزل القواعد المسلحة",
                "أعمدة الثاني علوي", "سقف الثاني علوي", "أعمدة الثالث علوي",
                "سقف الثالث علوي", "أعمدة السطح", "سقف السطح"
            };
            var stages = stageNames.Select((name, i) => new SiteReportStage
            {
                Id = i + 1,
                StageName = name,
                Status = "مكتملة",
                ProgressPercentage = 100m,
                Weight = 1m,
                PlannedStartDate = new DateTime(2025, 12, 1).AddDays(i * 14),
                PlannedEndDate = new DateTime(2025, 12, 14).AddDays(i * 14),
                ActualStartDate = new DateTime(2025, 12, 1).AddDays(i * 14),
                ActualEndDate = new DateTime(2025, 12, 14).AddDays(i * 14)
            }).ToList();

            var photos = new List<SiteReportPhoto>();
            for (int i = 0; i < 3; i++)
                photos.Add(new SiteReportPhoto
                {
                    FileName = $"excavation-{i}.jpg",
                    UploadedAt = new DateTime(2026, 12, 20),
                    CapturedAt = new DateTime(2019, 6, 19),
                    StageName = stageNames[0],
                    StageStatus = "مكتملة",
                    ShowInClientReport = true,
                    ImageBytes = Png,
                    Description =
                        "الحفر وتمهيد الموقع — 2019-06-19 — أكد المهندس أنها قطعة 278"
                });
            for (int i = 0; i < 21; i++)
            {
                var stage = stages[1 + i % 17];
                photos.Add(new SiteReportPhoto
                {
                    FileName = $"photo-{i}.jpg",
                    UploadedAt = new DateTime(2026, 12, 20),
                    CapturedAt = stage.ActualStartDate,
                    StageName = stage.StageName,
                    StageStatus = "مكتملة",
                    ShowInClientReport = true,
                    ImageBytes = Png
                });
            }

            return new SiteReportData
            {
                ProjectName = "مشروع قطعة 278 — مجاورة 1 — حي 33",
                ProjectCode = "SP-278-33",
                Status = "متوقفة",
                ProgressPercentage = 100m,
                PlannedStartDate = new DateTime(2025, 12, 1),
                PlannedEndDate = new DateTime(2026, 7, 30),
                WorkNature = "تنفيذ هيكل خرساني ومباني بدروم وسور",
                ResponsibleEngineerName = "مهندس تجريبي",
                Client = new SiteReportClientInfo
                {
                    OwnerName = "عميلة تجريبية",
                    PieceNumber = "278",
                    DistrictNumber = "33",
                    NeighborhoodNumber = "1",
                    FloorsText =
                        "البدروم + الدور الأرضي + ثلاثة أدوار متكررة + غرف السطح + الردود + السور",
                    IncomeTotal = 4836784m,
                    Balance = -52.62m
                },
                Fees = new SiteReportFees
                {
                    KindText = "نسبة 4.5%",
                    AccruedFees = 208284.82m
                },
                ProjectCosts = new SiteReportProjectCosts
                {
                    ProjectCosts = 4561034.58m,
                    PassThroughPaidByOffice = 67517.22m,
                    AccruedFees = 208284.82m,
                    FeesOnClientAccount = 208284.82m,
                    CostsOnClientAccount = 4628551.80m,
                    HasSupervisionContract = true,
                    ByCategory = new() { ("خامات", 3000000m), ("مصنعيات", 1628551.80m) },
                    ByStage = new() { ("الحفر وتمهيد الموقع", 100000m) }
                },
                Stages = stages,
                Photos = photos
            };
        }

        private static ReportDocument Build()
            => SiteReportDocumentBuilder.Build(
                SiteReportKind.Client, Plot278Equivalent(),
                new SiteReportOptions
                {
                    IncludeAttachments = true,
                    IncludeNotes = true,
                    IncludeDailyLogs = true,
                    IncludeFinancial = true
                },
                officeName: "مكتب تريبل إيه للاستشارات الهندسية",
                issuedAt: Issued);

        private static List<ImageSection> Images(ReportSection section)
        {
            var result = new List<ImageSection>();
            void Walk(ReportSection s)
            {
                if (s is ImageSection image) result.Add(image);
                if (s is GroupSection group)
                    foreach (var child in group.Children) Walk(child);
            }
            Walk(section);
            return result;
        }

        [Fact]
        public void MainThenAppendix_StructureAndCounts()
        {
            var document = Build();
            var titles = document.Sections.Select(s => s.Title).ToList();
            int appendix = titles.IndexOf("الملحق الفني والتوثيقي");
            Assert.True(appendix > 0);
            Assert.True(document.Sections[appendix].PageBreakBefore);

            // الأساسي: محطات وحسابات وصور ممثلة وبنود مفتوحة وختام
            var main = titles.Take(appendix).ToList();
            Assert.Contains("الموقف التنفيذي والزمني — أهم المحطات", main);
            Assert.Contains("حسابات المشروع", main);
            Assert.Contains("سجل مصور مختصر — صور ممثلة للمراحل", main);
            Assert.Contains("بنود مفتوحة وملاحظات فنية", main);
            Assert.Contains("ملاحظات ختامية وتوقيع", main);
            Assert.DoesNotContain("الجدول الزمني للمراحل", main);
            Assert.DoesNotContain("صور مراحل المشروع", main);

            var milestones = document.Sections.OfType<TableSection>()
                .Single(t => t.Title.StartsWith("الموقف التنفيذي"));
            Assert.Equal(8, milestones.Rows.Count(r => r.Kind == ReportRowKind.Data));

            var representative = document.Sections
                .Single(s => s.Title.StartsWith("سجل مصور مختصر"));
            Assert.Equal(8, Images(representative).Count);
            Assert.All(Images(representative),
                i => Assert.DoesNotContain("2019", i.Title));

            // الملحق: مراحل كاملة وشريط وصور كاملة وتفصيل تكاليف
            var tail = titles.Skip(appendix).ToList();
            Assert.Contains("الجدول الزمني للمراحل", tail);
            Assert.Contains("الشريط الزمني: مخطط مقابل فعلي", tail);
            Assert.Contains("صور مراحل المشروع", tail);
            Assert.Contains("تفصيل تكاليف المشروع بالفئة", tail);
            Assert.Contains("تفصيل تكاليف المشروع بالمرحلة", tail);

            var timeline = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الجدول الزمني للمراحل");
            Assert.Equal(18, timeline.Rows.Count(r => r.Kind == ReportRowKind.Data));

            var allPhotos = document.Sections
                .Single(s => s.Title == "صور مراحل المشروع");
            Assert.Equal(24, Images(allPhotos).Count);
            var firstGroup = ((GroupSection)allPhotos).Children
                .OfType<GroupSection>().First();
            Assert.StartsWith("توثيق تاريخي للموقع", firstGroup.Title);
            Assert.Contains("أكد المهندس", firstGroup.Title);
            Assert.Equal(3, Images(firstGroup).Count);
            Assert.All(Images(firstGroup),
                i => Assert.Contains("2019-06-19", i.Title));
        }

        [Fact]
        public void Accounts_Exact278Figures_DirectionClosingDistribution()
        {
            var document = Build();
            var accounts = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "حسابات المشروع");
            decimal Metric(string label) => accounts.Metrics
                .Single(m => m.Label == label).Value.Number!.Value;
            Assert.Equal(4836784m, Metric("مقبوضات العميل"));
            Assert.Equal(-4628551.80m, Metric("تكاليف المشروع"));
            Assert.Equal(-208284.82m, accounts.Metrics
                .Single(m => m.Label.Contains("أتعاب الإشراف")).Value.Number);
            Assert.Equal(-4836836.62m, Metric("إجمالي التكاليف والأتعاب"));
            Assert.Equal(-52.62m, Metric("الرصيد مستحق على العميل"));
            Assert.Equal(Issued, accounts.Metrics
                .Single(m => m.Label == "تاريخ إقفال الحسابات").Value.Date);
            Assert.Contains("تكاليف تنفيذ",
                accounts.Metrics.Single(m => m.Label == "توزيع المقبوضات")
                    .Value.FormatForDisplay());
        }

        [Fact]
        public void ScopeWarning_OpenItemsNone_ClosingSummary()
        {
            var document = Build();
            var exec = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "الملخص التنفيذي");
            Assert.Contains("لا تعني بالضرورة اكتمال جميع أعمال المبنى",
                exec.Metrics.Single(m => m.Label == "حدود نسبة الإنجاز")
                    .Value.FormatForDisplay());
            Assert.Equal("18 مكتملة من 18 مرحلة",
                exec.Metrics.Single(m => m.Label == "المراحل المسجلة")
                    .Value.FormatForDisplay());

            var open = document.Sections
                .Single(s => s.Title == "بنود مفتوحة وملاحظات فنية");
            var texts = ((GroupSection)open).Children
                .OfType<TextSection>().SelectMany(t => t.Paragraphs);
            Assert.Contains(texts, t => t.Contains("لا بنود مفتوحة مسجلة"));

            var closing = document.Sections.OfType<TextSection>()
                .Single(s => s.Title == "ملاحظات ختامية وتوقيع");
            Assert.Contains("خلاصة المهندس المسؤول", closing.Paragraphs[0]);
            Assert.Contains("18 من 18", closing.Paragraphs[0]);
        }

        [Fact]
        public void Pdf_MainAboutFivePages_AppendixAfterBreak()
        {
            var document = Build();
            using var stream = new MemoryStream();
            new PdfReportWriter().Write(document, stream);
            using var reader = new iTextSharp.text.pdf.PdfReader(stream.ToArray());
            // أساسي نحو 5 صفحات + ملحق مراحل/شريط/24 صورة بأربع
            // في الصفحة وتفصيل تكاليف: الإجمالي في نطاق معقول
            // بلا صفحة فارغة زائدة من كسر الملحق.
            Assert.InRange(reader.NumberOfPages, 11, 16);
        }
    }
}
