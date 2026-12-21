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
    /// تقرير العميل الأساسي (7 صفحات) + الملحق الفني والتوثيقي
    /// بمكافئ قطعة 278: 18 مرحلة، 24 صورة مصنفة منها 12
    /// تاريخية قبل الفترة (2019 و2025) و12 داخلها، مقبوضات
    /// 4,836,784 وتكاليف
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
            void AddPhoto(string stage, DateTime captured, string? description = null)
                => photos.Add(new SiteReportPhoto
                {
                    FileName = $"photo-{photos.Count}.jpg",
                    UploadedAt = new DateTime(2026, 12, 20),
                    CapturedAt = captured,
                    StageName = stage,
                    StageStatus = "مكتملة",
                    ShowInClientReport = true,
                    ImageBytes = Png,
                    Description = description
                });
            for (int i = 0; i < 3; i++)
                AddPhoto(stageNames[0], new DateTime(2019, 6, 19),
                    "الحفر وتمهيد الموقع — 2019-06-19 — أكد المالك أنها قطعة 278");
            for (int i = 0; i < 6; i++)
                AddPhoto(stageNames[1 + i % 4], new DateTime(2025, 4, 3));
            for (int i = 0; i < 3; i++)
                AddPhoto(stageNames[2 + i], new DateTime(2025, 7, 7));
            for (int i = 0; i < 12; i++)
            {
                var stage = stages[5 + i];
                AddPhoto(stage.StageName, stage.ActualStartDate!.Value);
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
                    ByCategory = new()
                    {
                        ("فواتير شراء المكتب", 4561034.58m),
                        ("مصروفات موقع دفعها المكتب نيابة عن العميل", 63517.22m),
                        ("رسوم خطاب التعدين", 4000m)
                    },
                    ByStage = stageNames.Select((name, i) =>
                        (name, i == 0 ? 4628551.80m : 0m)).ToList()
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

            // الأساسي سبع صفحات: غلاف وملخص وموقف وحسابات
            // وسجل صور أول/ثانٍ وملاحظات واعتماد، كلها بكسر صفحة.
            var main = titles.Take(appendix).ToList();
            Assert.Contains("غلاف التقرير", main);
            Assert.Contains("صورة المشروع", main);
            Assert.Contains("الملخص التنفيذي", main);
            Assert.Contains("الموقف التنفيذي والزمني — أهم المحطات", main);
            Assert.Contains("حسابات المشروع", main);
            Assert.Contains("شريط توزيع المقبوضات", main);
            Assert.Contains("سجل الصور — الأول", main);
            Assert.Contains("سجل الصور — الثاني", main);
            Assert.Contains("بنود مفتوحة وملاحظات فنية", main);
            Assert.Contains("ملاحظات ختامية واعتماد", main);
            Assert.DoesNotContain("الجدول الزمني للمراحل", main);
            Assert.Equal("أُنشئ بواسطة TRIPLE.A", document.FooterText);
            foreach (var title in new[]
                     {
                         "الملخص التنفيذي",
                         "الموقف التنفيذي والزمني — أهم المحطات",
                         "حسابات المشروع", "سجل الصور — الأول",
                         "سجل الصور — الثاني",
                         "بنود مفتوحة وملاحظات فنية"
                     })
                Assert.True(document.Sections.Single(s => s.Title == title)
                    .PageBreakBefore, title);

            var milestones = document.Sections.OfType<TableSection>()
                .Single(t => t.Title.StartsWith("الموقف التنفيذي"));
            Assert.Equal(8, milestones.Rows.Count(r => r.Kind == ReportRowKind.Data));

            var representative = document.Sections
                .Where(s => s.Title.StartsWith("سجل الصور —")).ToList();
            Assert.Equal(2, representative.Count);
            Assert.All(representative, s =>
                Assert.Equal(2, ((GroupSection)s).Columns));
            var representativeImages = representative.SelectMany(Images).ToList();
            Assert.Equal(12, representativeImages.Count);
            Assert.All(representativeImages, i =>
            {
                Assert.DoesNotContain("2019", i.Title);
                Assert.DoesNotContain("2025-04-03", i.Title);
                Assert.DoesNotContain("2025-07-07", i.Title);
            });

            // الملحق: مراحل كاملة وشريط وصور كاملة وتفصيل تكاليف
            var tail = titles.Skip(appendix).ToList();
            Assert.Contains("الجدول الزمني للمراحل", tail);
            Assert.Contains("الشريط الزمني: مخطط مقابل فعلي", tail);
            Assert.Contains("السجل التاريخي للموقع — صور سابقة لفترة التقرير", tail);
            Assert.Contains("صور مراحل المشروع — فترة التقرير", tail);
            Assert.Contains("تفصيل تكاليف المشروع بالفئة", tail);
            Assert.Contains("تفصيل تكاليف المشروع بالمرحلة", tail);

            var timeline = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الجدول الزمني للمراحل");
            Assert.Equal(18, timeline.Rows.Count(r => r.Kind == ReportRowKind.Data));
            Assert.DoesNotContain(timeline.Columns,
                c => c.Title.Contains("الانحراف"));
            Assert.Contains(timeline.Rows, r =>
                r.Kind == ReportRowKind.Note
                && r.Cells[0].FormatForDisplay().Contains("مطابقة للفعلية"));

            var historical = document.Sections.Single(s =>
                s.Title.StartsWith("السجل التاريخي للموقع"));
            Assert.Equal(12, Images(historical).Count);
            Assert.All(Images(historical),
                i => Assert.StartsWith("تاريخي —", i.Title));
            Assert.Equal(3, Images(historical).Count(
                i => i.Title.Contains("2019-06-19")));
            Assert.Equal(6, Images(historical).Count(
                i => i.Title.Contains("2025-04-03")));
            Assert.Equal(3, Images(historical).Count(
                i => i.Title.Contains("2025-07-07")));
            var current = document.Sections.Single(s =>
                s.Title == "صور مراحل المشروع — فترة التقرير");
            Assert.Equal(12, Images(current).Count);
            Assert.Equal(24,
                Images(historical).Count + Images(current).Count);

            var closing = document.Sections.Single(s =>
                s.Title == "ملاحظات ختامية واعتماد");
            var signature = ((GroupSection)closing).Children
                .OfType<SignatureSection>().Single();
            Assert.Contains("توقيع المهندس المسؤول", signature.SignatureLabel);
            Assert.Equal("ختم المكتب", signature.StampLabel);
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
            var feeMetric = accounts.Metrics
                .Single(m => m.Label.Contains("أتعاب الإشراف"));
            Assert.Equal("أتعاب الإشراف والتنفيذ (4.5% من إجمالي التكلفة)",
                feeMetric.Label);
            Assert.Equal(-208284.82m, feeMetric.Value.Number);
            Assert.Equal(-4836836.62m, Metric("إجمالي التكاليف والأتعاب"));
            Assert.Equal(-52.62m, Metric("الرصيد مستحق على العميل"));
            Assert.Equal(Issued, accounts.Metrics
                .Single(m => m.Label == "تاريخ إقفال الحسابات").Value.Date);
            Assert.Contains("تكاليف تنفيذ",
                accounts.Metrics.Single(m => m.Label == "توزيع المقبوضات")
                    .Value.FormatForDisplay());
            var bar = document.Sections.OfType<ImageSection>()
                .Single(s => s.Title == "شريط توزيع المقبوضات");
            Assert.True(bar.HasImage);
            Assert.Contains("95.7%", bar.Caption);
            Assert.Contains("4.3%", bar.Caption);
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

            var closing = document.Sections.Single(s =>
                s.Title == "ملاحظات ختامية واعتماد");
            var closingText = ((GroupSection)closing).Children
                .OfType<TextSection>().Single();
            Assert.Contains("خلاصة المهندس المسؤول", closingText.Paragraphs[0]);
            Assert.Contains("18 من 18", closingText.Paragraphs[0]);
            Assert.Contains("مكتمل النطاق المسجل", closingText.Paragraphs[0]);
        }

        private static SiteReportData PhotosData(
            params (string Stage, int Count)[] stagePhotos)
        {
            var start = new DateTime(2026, 1, 1);
            var stages = stagePhotos.Select((sp, i) => new SiteReportStage
            {
                Id = i + 1,
                StageName = sp.Stage,
                Status = "مكتملة",
                ProgressPercentage = 100m,
                Weight = 1m,
                PlannedStartDate = start.AddDays(i * 30),
                PlannedEndDate = start.AddDays(i * 30 + 20),
                ActualStartDate = start.AddDays(i * 30),
                ActualEndDate = start.AddDays(i * 30 + 20)
            }).ToList();
            var photos = new List<SiteReportPhoto>();
            foreach (var (stage, count) in stagePhotos)
                for (int i = 0; i < count; i++)
                    photos.Add(new SiteReportPhoto
                    {
                        FileName = $"{stage}-{i}.jpg",
                        UploadedAt = Issued,
                        CapturedAt = start.AddDays(
                            stages.FindIndex(s => s.StageName == stage) * 30 + i),
                        StageName = stage,
                        StageStatus = "مكتملة",
                        ShowInClientReport = true,
                        ImageBytes = Png
                    });
            return new SiteReportData
            {
                ProjectName = "مشروع اختبار الصور",
                ProjectCode = "SP-TEST",
                Status = "متوقفة",
                ProgressPercentage = 100m,
                PlannedStartDate = start,
                PlannedEndDate = start.AddDays(300),
                Stages = stages,
                Photos = photos
            };
        }

        [Fact]
        public void Representative_MaxTwoPerStage_EarliestAndLatest()
        {
            // كمكافئ 278 داخل الفترة: مراحل بصورة وصورتين
            // وثلاث؛ الأساسي صورتان كحد أقصى لكل مرحلة.
            var data = PhotosData(
                ("أعمدة الأرضي", 2), ("سقف الأرضي", 1),
                ("مباني البدروم والسور", 2), ("أعمدة الأول علوي", 2),
                ("سقف الأول علوي", 3), ("عزل القواعد", 1),
                ("سقف الثاني علوي", 1));
            var picks = ClientProjectReportBuilder
                .SelectRepresentativePhotos(data, new DateTime(2025, 12, 1));
            Assert.Equal(11, picks.Count);
            Assert.All(picks.GroupBy(p => p.StageName),
                g => Assert.InRange(g.Count(), 1, 2));
            // من سقف الأول علوي أبكر صورة وأحدثها، لا الوسطى.
            var slab = picks.Where(p => p.StageName == "سقف الأول علوي")
                .Select(p => p.FileName).ToList();
            Assert.Equal(
                new[] { "سقف الأول علوي-0.jpg", "سقف الأول علوي-2.jpg" },
                slab);
        }

        [Fact]
        public void Representative_FewStagesManyPhotos_StaysLight()
        {
            var data = PhotosData(("أ", 10), ("ب", 10), ("ج", 10));
            var picks = ClientProjectReportBuilder
                .SelectRepresentativePhotos(data, new DateTime(2025, 12, 1));
            // صورتان لكل مرحلة فقط، لا ملء السقف من مرحلة واحدة.
            Assert.Equal(6, picks.Count);
            Assert.All(picks.GroupBy(p => p.StageName),
                g => Assert.Equal(2, g.Count()));
        }

        [Fact]
        public void Representative_ManyStages_OneEachSpreadAppendixComplete()
        {
            var stagePhotos = Enumerable.Range(1, 18)
                .Select(i => ($"مرحلة {i}", 2)).ToArray();
            var data = PhotosData(stagePhotos);
            var picks = ClientProjectReportBuilder
                .SelectRepresentativePhotos(data, new DateTime(2025, 12, 1));
            // سقف الأساسي 12 صورة (صفحتان)، واحدة لكل مرحلة
            // مختارة موزعة حتى آخر مرحلة، بلا تكديس ثوانٍ.
            Assert.Equal(12, picks.Count);
            Assert.All(picks.GroupBy(p => p.StageName),
                g => Assert.Single(g));
            Assert.Contains(picks, p => p.StageName == "مرحلة 1");
            Assert.Contains(picks, p => p.StageName == "مرحلة 18");

            // الملحق يبقى كاملًا: كل الصور المصنفة المفعّلة.
            var document = SiteReportDocumentBuilder.Build(
                SiteReportKind.Client, data,
                new SiteReportOptions
                {
                    IncludeAttachments = true,
                    IncludeNotes = true,
                    IncludeFinancial = true
                },
                officeName: "مكتب تريبل إيه للاستشارات الهندسية",
                issuedAt: Issued);
            var appendixCurrent = document.Sections.Single(s =>
                s.Title == "صور مراحل المشروع — فترة التقرير");
            Assert.Equal(36, Images(appendixCurrent).Count);
            var mainPhotos = document.Sections
                .Where(s => s.Title.StartsWith("سجل الصور —"))
                .SelectMany(Images).ToList();
            Assert.Equal(12, mainPhotos.Count);
        }

        [Fact]
        public void Pdf_MainSevenPages_AppendixAfterBreak()
        {
            var document = Build();
            using var stream = new MemoryStream();
            new PdfReportWriter().Write(document, stream);
            using var reader = new iTextSharp.text.pdf.PdfReader(stream.ToArray());
            // أساسي 7 صفحات + ملحق مراحل/شريط/24 صورة بشبكة
            // عمودين وتفصيل تكاليف: الإجمالي في نطاق معقول
            // بلا صفحة فارغة زائدة من كسر الملحق.
            Assert.InRange(reader.NumberOfPages, 13, 19);
        }
    }
}
