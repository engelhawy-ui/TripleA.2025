using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات تقرير متابعة المشروع للعميل v02.15.00 — بيانات اصطناعية:
    /// جدول زمني وتأخير وتسليم متوقع، فلترة ظهور، صور مختارة،
    /// مقارنة بالتقرير السابق، وملخص واتساب.
    /// </summary>
    public class ClientProjectReportTests
    {
        private static readonly DateTime Today = new(2026, 12, 14);

        private static SiteReportData Sample()
        {
            var data = new SiteReportData
            {
                ProjectName = "مشروع تجريبي",
                ProjectCode = "PRJ-1",
                Status = "قيد التنفيذ",
                ProgressPercentage = 40m,
                PlannedStartDate = new DateTime(2026, 10, 1),
                PlannedEndDate = new DateTime(2027, 2, 1),
                ResponsibleEngineerName = "مهندس تجريبي",
                Client = new SiteReportClientInfo
                {
                    OwnerName = "عميل تجريبي",
                    PieceNumber = "10",
                    NeighborhoodNumber = "33",
                    DistrictNumber = "1",
                    Balance = 5000m,
                    PhoneNumber = "01000000000"
                },
                Stages = new List<SiteReportStage>
                {
                    new()
                    {
                        Id = 1, StageName = "الحفر", Status = "مكتملة",
                        ProgressPercentage = 100m, Weight = 20m,
                        PlannedStartDate = new DateTime(2026, 10, 1),
                        PlannedEndDate = new DateTime(2026, 10, 20),
                        ActualStartDate = new DateTime(2026, 10, 1),
                        ActualEndDate = new DateTime(2026, 10, 25)
                    },
                    new()
                    {
                        Id = 2, StageName = "الخرسانات", Status = "قيد التنفيذ",
                        ProgressPercentage = 50m, Weight = 50m,
                        PlannedStartDate = new DateTime(2026, 10, 21),
                        PlannedEndDate = new DateTime(2026, 12, 4),
                        ActualStartDate = new DateTime(2026, 10, 26)
                    },
                    new()
                    {
                        Id = 3, StageName = "التشطيبات", Status = "لم تبدأ",
                        ProgressPercentage = 0m, Weight = 30m,
                        PlannedStartDate = new DateTime(2026, 12, 5),
                        PlannedEndDate = new DateTime(2027, 2, 1)
                    }
                },
                Pauses = new List<SiteReportPause>
                {
                    new()
                    {
                        StageName = "الخرسانات",
                        PauseStartTime = new DateTime(2026, 11, 1),
                        ResumeTime = new DateTime(2026, 11, 6),
                        PauseReason = "انتظار خامات",
                        ShowReasonToClient = true
                    },
                    new()
                    {
                        StageName = "الخرسانات",
                        PauseStartTime = new DateTime(2026, 11, 10),
                        ResumeTime = new DateTime(2026, 11, 12),
                        PauseReason = "سبب حساس سري",
                        ShowReasonToClient = false
                    }
                },
                Notes = new List<SiteReportNote>
                {
                    new()
                    {
                        Title = "اعتماد لون الواجهة", Details = "تفاصيل",
                        CreatedAt = Today.AddDays(-3), Status = "مفتوحة",
                        IsClientVisible = true,
                        Category = SiteNoteCategories.ClientDecision,
                        DueDate = Today.AddDays(5)
                    },
                    new()
                    {
                        Title = "ملاحظة داخلية", Details = "سرية",
                        CreatedAt = Today, Status = "مفتوحة",
                        IsClientVisible = false,
                        Category = SiteNoteCategories.Obstacle
                    }
                },
                DailyLogs = new List<SiteReportDailyLog>
                {
                    new()
                    {
                        LogDate = Today.AddDays(-1),
                        WorksCompleted = "صب أعمدة الدور الأرضي",
                        Problems = "مشكلة داخلية سرية",
                        TechnicalNotes = "ملاحظة فنية سرية",
                        RequiredActions = "إجراء داخلي سري",
                        LogStatus = "معتمدة",
                        StageName = "الخرسانات"
                    },
                    new()
                    {
                        LogDate = Today,
                        WorksCompleted = "عمل مسودة لا يظهر",
                        LogStatus = "مسودة",
                        StageName = "الخرسانات"
                    }
                },
                ProjectCosts = new SiteReportProjectCosts
                {
                    ProjectCosts = 100000m,
                    ClientDirectCosts = 30000m,
                    AccruedFees = 10000m,
                    HasSupervisionContract = true,
                    ByCategory = new() { ("خامات", 70000m), ("مصنعيات", 30000m) },
                    ByStage = new() { ("الحفر", 20000m), ("الخرسانات", 80000m) },
                    CostsSinceLastReport = 25000m,
                    FeesAccruedSinceLastReport = 2500m
                },
                LastClientReportIssuedAt = Today.AddDays(-14)
            };
            return data;
        }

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
                            sb.AppendLine($"{metric.Label}: {metric.Value.FormatForDisplay()}");
                        break;
                    case TableSection table:
                        foreach (var row in table.Rows)
                            foreach (var cell in row.Cells)
                                sb.AppendLine(cell.FormatForDisplay());
                        if (table.Rows.Count == 0)
                            sb.AppendLine(table.EmptyText);
                        break;
                    case TextSection text:
                        foreach (var paragraph in text.Paragraphs)
                            sb.AppendLine(paragraph);
                        break;
                    case ImageSection image:
                        sb.AppendLine(image.Caption);
                        sb.AppendLine(image.EmptyText);
                        break;
                    case GroupSection group:
                        sb.AppendLine(group.Subtitle);
                        foreach (var child in group.Children)
                            Walk(child);
                        break;
                }
            }
            foreach (var section in document.Sections)
                Walk(section);
            return sb.ToString();
        }

        private static ReportDocument Build(SiteReportData? data = null)
            => SiteReportDocumentBuilder.Build(
                SiteReportKind.Client, data ?? Sample(),
                new SiteReportOptions
                {
                    IncludeAttachments = true,
                    IncludeNotes = true,
                    IncludeDailyLogs = true,
                    IncludeFinancial = true
                },
                officeName: "مكتب تجريبي", issuedAt: Today);

        [Fact]
        public void Timeline_ActualVsPlanned_DelayAndExpectedDelivery()
        {
            var a = SiteTimelineAnalyzer.Analyze(Sample(), Today);

            // فعلي موزون: (20×100 + 50×50 + 30×0)/100 = 45
            Assert.Equal(45m, a.ActualProgress);
            // مخطط: الحفر 100، الخرسانات 100 (انتهى مخططها)،
            // التشطيبات 9/58 ≈ 15.5 → (2000+5000+465)/100 ≈ 74.7
            Assert.InRange(a.PlannedProgress, 73m, 76m);
            Assert.Equal(10, a.DelayDays); // 14 ديسمبر − 4 ديسمبر
            Assert.Equal(7, a.PauseDays);  // 5 + 2
            Assert.Equal(new DateTime(2027, 2, 18), a.ExpectedDelivery);
            Assert.Contains("متأخر", a.StatusIndicator);
            Assert.Contains("متأخرون 10", a.ScheduleSentence);
            Assert.Equal("الخرسانات", a.CurrentStage?.StageName);
            Assert.Equal("التشطيبات", a.NextStage?.StageName);
        }

        [Fact]
        public void Report_HidesInternalAndRawDailyLogContent()
        {
            var text = Flatten(Build());
            Assert.DoesNotContain("ملاحظة داخلية", text);
            Assert.DoesNotContain("مشكلة داخلية سرية", text);
            Assert.DoesNotContain("ملاحظة فنية سرية", text);
            Assert.DoesNotContain("إجراء داخلي سري", text);
            Assert.DoesNotContain("عمل مسودة لا يظهر", text);
            Assert.DoesNotContain("سبب حساس سري", text);
            Assert.Contains("صب أعمدة الدور الأرضي", text);
            Assert.Contains("انتظار خامات", text);
            Assert.Contains("سبب غير مُعلن في التقرير", text);
        }

        [Fact]
        public void Report_SectionsInApprovedOrder_WithReportNumberAndComparison()
        {
            var document = Build();
            var titles = document.Sections.Select(s => s.Title).ToList();
            Assert.Equal("غلاف التقرير", titles[0]);
            Assert.Contains("الملخص التنفيذي", titles);
            Assert.Contains("بيانات المشروع", titles);
            Assert.Contains("الجدول الزمني للمراحل", titles);
            Assert.Contains("الشريط الزمني: مخطط مقابل فعلي", titles);
            Assert.Contains("ما تم إنجازه", titles);
            Assert.Contains("الوضع الحالي والنظرة القادمة", titles);
            Assert.Contains("التوقفات والمعوقات", titles);
            Assert.Contains("المقارنة بالتقرير السابق", titles);
            Assert.True(titles.IndexOf("الملخص التنفيذي")
                        < titles.IndexOf("الجدول الزمني للمراحل"));

            var text = Flatten(document);
            Assert.Contains("PRJ-1-20261214", text);
            Assert.Contains("تكاليف المشروع منذ التقرير السابق", text);
            Assert.Contains("25,000.00", text);
            Assert.Contains("اعتماد لون الواجهة", text);
            // لا أوامر تغيير في البيانات فلا قسم مخترع.
            Assert.DoesNotContain("تغييرات وأوامر تغيير", text);
        }

        [Fact]
        public void Excel_OnlyStagesAndAccountsSections()
        {
            var document = Build();
            var excelSections = document.Sections.Where(s => s.IncludeInExcel).ToList();
            Assert.Contains(excelSections, s => s.Title == "الجدول الزمني للمراحل");
            Assert.Contains(excelSections, s => s.Title == "رصيد العميل");
            Assert.DoesNotContain(excelSections, s => s.Title == "الملخص التنفيذي");
            Assert.DoesNotContain(excelSections, s => s.Title == "صور مراحل المشروع");
        }

        [Fact]
        public void PhotoSelection_AutoByStage_ExplicitOverrides_Capped()
        {
            var data = Sample();
            data.Photos = new List<SiteReportPhoto>
            {
                new() { FileName = "a.jpg", UploadedAt = Today.AddDays(-9),
                    StageName = "الحفر", StageStatus = "مكتملة" },
                new() { FileName = "b.jpg", UploadedAt = Today.AddDays(-8),
                    StageName = "التشطيبات", StageStatus = "لم تبدأ" },
                new() { FileName = "c.jpg", UploadedAt = Today.AddDays(-7),
                    StageName = "التشطيبات", StageStatus = "لم تبدأ",
                    ShowInClientReport = true },
                new() { FileName = "d.jpg", UploadedAt = Today.AddDays(-6),
                    StageName = "الحفر", StageStatus = "مكتملة",
                    ShowInClientReport = false }
            };
            var selected = ClientProjectReportBuilder.SelectPhotos(data);
            Assert.Equal(new[] { "a.jpg", "c.jpg" },
                selected.Select(p => p.FileName).ToArray());
        }

        [Fact]
        public void TimelinePng_IsValidPng()
        {
            var png = TimelinePng.Render(Sample(), Today);
            Assert.NotNull(png);
            Assert.True(png!.Length > 1000);
            Assert.Equal(137, png[0]);
            Assert.Equal((byte)'P', png[1]);
            Assert.Equal((byte)'N', png[2]);
            Assert.Equal((byte)'G', png[3]);
        }

        [Fact]
        public void WhatsAppSummary_ShortWithDecisionAndNoSecrets()
        {
            var summary = ClientProjectReportBuilder.BuildWhatsAppSummary(Sample(), Today);
            Assert.Contains("مشروع تجريبي", summary);
            Assert.Contains("فعلي 45.0%", summary);
            Assert.Contains("الخرسانات", summary);
            Assert.Contains("التشطيبات", summary);
            Assert.Contains("اعتماد لون الواجهة", summary);
            Assert.DoesNotContain("سرية", summary);
            Assert.DoesNotContain("سبب حساس", summary);
        }
    }
}
