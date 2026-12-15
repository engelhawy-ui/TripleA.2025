using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SimpleAccountingAppNew.Models;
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
            // التسليم = المخطط + الأكبر من التوقف(7)/التأخير(10)
            // لا مجموعهما، حتى لا يُحسب التوقف مرتين
            Assert.Equal(new DateTime(2027, 2, 11), a.ExpectedDelivery);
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
        public void PauseDays_UnionNotSum_ExcludedIgnored()
        {
            var data = Sample();
            data.Pauses = new List<SiteReportPause>
            {
                // متداخلان: 1→11 و5→15 نوفمبر = اتحاد 14 يومًا لا 20
                new() { StageName = "أ", PauseStartTime = new DateTime(2026, 11, 1),
                        ResumeTime = new DateTime(2026, 11, 11) },
                new() { StageName = "ب", PauseStartTime = new DateTime(2026, 11, 5),
                        ResumeTime = new DateTime(2026, 11, 15) },
                // مستثنى من المدة: لا يُرحّل التسليم
                new() { StageName = "ج", PauseStartTime = new DateTime(2026, 11, 20),
                        ResumeTime = new DateTime(2026, 11, 30),
                        IsExcludedFromDuration = true }
            };
            var a = SiteTimelineAnalyzer.Analyze(data, Today);
            Assert.Equal(14, a.PauseDays);
            // الأكبر من التوقف(14)/التأخير(10) فوق المخطط 1 فبراير
            Assert.Equal(new DateTime(2027, 2, 15), a.ExpectedDelivery);
        }

        [Fact]
        public void DailyLogText_WithProblems_NotPrintedVerbatim()
        {
            var data = Sample();
            data.DailyLogs = new List<SiteReportDailyLog>
            {
                new()
                {
                    LogDate = Today.AddDays(-1), LogStatus = "معتمدة",
                    StageName = "الخرسانات",
                    WorksCompleted = "صب أعمدة الدور الأرضي. توقف العمل بسبب عطل الخلاطة وخلاف مع المقاول",
                    WorksInProgress = "معالجة شرخ خطير في الكمرة وتسريب مياه"
                }
            };
            var text = Flatten(Build(data));
            Assert.Contains("صب أعمدة الدور الأرضي", text);
            Assert.DoesNotContain("عطل الخلاطة", text);
            Assert.DoesNotContain("خلاف مع المقاول", text);
            Assert.DoesNotContain("شرخ خطير", text);
            Assert.DoesNotContain("تسريب", text);
            // نص كله حساس يُستبدل بتلخيص عام لا حرفي
            Assert.Contains("أعمال جارية مسجلة في اليومية المعتمدة", text);
        }

        [Fact]
        public void PauseReason_HiddenByDefault_ShownOnlyWithVisibilityFlag()
        {
            var data = Sample();
            data.Stages[1].Status = "متوقفة";
            data.Pauses = new List<SiteReportPause>
            {
                new()
                {
                    StageName = "الخرسانات",
                    PauseStartTime = Today.AddDays(-2),
                    PauseReason = "سبب داخلي كامل الوصف",
                    AdditionalDescription = "تفاصيل داخلية إضافية"
                    // ShowReasonToClient افتراضيًا false
                }
            };
            var hidden = Flatten(Build(data));
            Assert.DoesNotContain("سبب داخلي كامل الوصف", hidden);
            Assert.DoesNotContain("تفاصيل داخلية إضافية", hidden);
            Assert.Contains("سبب غير مُعلن في التقرير", hidden);

            data.Pauses[0].ShowReasonToClient = true;
            var shown = Flatten(Build(data));
            Assert.Contains("سبب داخلي كامل الوصف", shown);
        }

        [Fact]
        public void Photos_PausedStageNotAuto_AutoDescriptionHidden_ExplicitShown()
        {
            var data = Sample();
            data.Photos = new List<SiteReportPhoto>
            {
                new() { FileName = "auto.jpg", UploadedAt = Today.AddDays(-3),
                    StageName = "الحفر", StageStatus = "مكتملة",
                    Description = "ملاحظة داخلية على الصورة" },
                new() { FileName = "paused.jpg", UploadedAt = Today.AddDays(-2),
                    StageName = "الخرسانات", StageStatus = "متوقفة",
                    Description = "صورة سبب التوقف" },
                new() { FileName = "explicit.jpg", UploadedAt = Today.AddDays(-1),
                    StageName = "الخرسانات", StageStatus = "متوقفة",
                    ShowInClientReport = true,
                    Description = "واجهة بعد التشطيب" }
            };
            var selected = ClientProjectReportBuilder.SelectPhotos(data);
            Assert.Equal(new[] { "auto.jpg", "explicit.jpg" },
                selected.Select(p => p.FileName).ToArray());

            var text = Flatten(Build(data));
            Assert.DoesNotContain("ملاحظة داخلية على الصورة", text);
            Assert.DoesNotContain("صورة سبب التوقف", text);
            Assert.Contains("واجهة بعد التشطيب", text);
        }

        [Fact]
        public void License_ForProjectPlot_NotLatestClientContract()
        {
            var candidates = new List<ProfessionalLicenseContract>
            {
                new() { ContractNumber = "LIC-OLD-PLOT10", ClientId = 1,
                        PlotNumber = "10", PlotDistrict = "33", PlotNeighborhood = "1",
                        ContractDate = new DateTime(2026, 1, 1) },
                new() { ContractNumber = "LIC-NEW-OTHER", ClientId = 1,
                        PlotNumber = "99", PlotDistrict = "33", PlotNeighborhood = "1",
                        ContractDate = new DateTime(2026, 12, 1) }
            };
            var selected = SiteReportService.SelectLicenseForPlot(
                candidates, "٠١٠", "33", "1");
            Assert.Equal("LIC-OLD-PLOT10", selected?.ContractNumber);
            // قطعة بلا عقد مطابق أو بلا رقم قطعة: لا سطر ترخيص
            Assert.Null(SiteReportService.SelectLicenseForPlot(
                candidates, "55", "33", "1"));
            Assert.Null(SiteReportService.SelectLicenseForPlot(
                candidates, null, "33", "1"));
            // حي مختلف لنفس رقم القطعة لا يُنسب
            Assert.Null(SiteReportService.SelectLicenseForPlot(
                candidates, "10", "24", "1"));
        }

        [Fact]
        public void StripImageMetadata_JpegPngGifWebp_AndMalformedRejected()
        {
            // JPEG: APP1 ‏(EXIF) وCOM يُنزعان، JFIF وبيانات الصورة تبقى
            var jpeg = new List<byte> { 0xFF, 0xD8 };
            jpeg.AddRange(new byte[] { 0xFF, 0xE0, 0, 4, (byte)'J', (byte)'F' });
            jpeg.AddRange(new byte[] { 0xFF, 0xE1, 0, 8, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 });
            jpeg.AddRange(new byte[] { 0xFF, 0xFE, 0, 5, (byte)'G', (byte)'P', (byte)'S' });
            jpeg.AddRange(new byte[] { 0xFF, 0xDA, 0, 2, 1, 2, 3, 0xFF, 0xD9 });
            var jpegOut = SiteReportService.StripImageMetadata(jpeg.ToArray());
            Assert.NotNull(jpegOut);
            Assert.DoesNotContain("Exif", Encoding.ASCII.GetString(jpegOut!));
            Assert.DoesNotContain("GPS", Encoding.ASCII.GetString(jpegOut!));
            Assert.Contains("JF", Encoding.ASCII.GetString(jpegOut!));

            // PNG: eXIf وtEXt يُنزعان وIHDR/IEND يبقيان
            byte[] Chunk(string type, byte[] data)
            {
                var chunk = new List<byte>
                {
                    (byte)(data.Length >> 24), (byte)(data.Length >> 16),
                    (byte)(data.Length >> 8), (byte)data.Length
                };
                chunk.AddRange(Encoding.ASCII.GetBytes(type));
                chunk.AddRange(data);
                chunk.AddRange(new byte[4]); // CRC لا يُتحقق منه هنا
                return chunk.ToArray();
            }
            var png = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            png.AddRange(Chunk("IHDR", new byte[13]));
            png.AddRange(Chunk("eXIf", Encoding.ASCII.GetBytes("GPSDATA")));
            png.AddRange(Chunk("tEXt", Encoding.ASCII.GetBytes("Comment\0secret")));
            png.AddRange(Chunk("IDAT", new byte[] { 1, 2 }));
            png.AddRange(Chunk("IEND", Array.Empty<byte>()));
            var pngOut = SiteReportService.StripImageMetadata(png.ToArray());
            Assert.NotNull(pngOut);
            Assert.DoesNotContain("GPSDATA", Encoding.ASCII.GetString(pngOut!));
            Assert.DoesNotContain("secret", Encoding.ASCII.GetString(pngOut!));
            Assert.Contains("IHDR", Encoding.ASCII.GetString(pngOut!));

            // GIF: تعليق يُنزع
            var gif = new List<byte>();
            gif.AddRange(Encoding.ASCII.GetBytes("GIF89a"));
            gif.AddRange(new byte[] { 1, 0, 1, 0, 0, 0, 0 }); // بلا جدول ألوان
            gif.AddRange(new byte[] { 0x21, 0xFE, 3, (byte)'G', (byte)'P', (byte)'S', 0 });
            gif.Add(0x3B);
            var gifOut = SiteReportService.StripImageMetadata(gif.ToArray());
            Assert.NotNull(gifOut);
            Assert.DoesNotContain("GPS", Encoding.ASCII.GetString(gifOut!));

            // بنية تالفة/مجهولة: لا تخرج أصلًا
            Assert.Null(SiteReportService.StripImageMetadata(
                new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0, 100, 1 }));
            Assert.Null(SiteReportService.StripImageMetadata(
                Encoding.ASCII.GetBytes("not an image")));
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
