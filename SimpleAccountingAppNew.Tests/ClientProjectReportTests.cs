using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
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
                    // كما في شاشة الإدخال: الحي DistrictNumber=33
                    // والمجاورة NeighborhoodNumber=1
                    DistrictNumber = "33",
                    NeighborhoodNumber = "1",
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
            Assert.Contains(excelSections, s => s.Title == "حسابات المشروع");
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
            // الاتجاه نفسه: حي=1 ومجاورة=33 (معكوسان) لا يطابقان
            // عقد حيّه 33 ومجاورته 1
            Assert.Null(SiteReportService.SelectLicenseForPlot(
                candidates, "10", "1", "33"));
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
        public void Cover_DistrictIsHay_NeighborhoodIsMogawara_HeaderNotDuplicated()
        {
            var document = Build();
            var text = Flatten(document);
            // قطعة 141 حي 33 مجاورة 1 كما في شاشة الإدخال، لا معكوسة
            Assert.Contains("الحي: 33", text);
            Assert.Contains("المجاورة: 1", text);
            Assert.DoesNotContain("الحي: 1", text);
            Assert.DoesNotContain("المجاورة: 33", text);
            // الفترة في الترويسة مرة، ورقم التقرير في الغلاف مرة:
            // لا أسطر ترويسة مكررة ولا خيارات تضمين داخلية
            Assert.Empty(document.Header.AppliedFilters);
            Assert.Contains("إلى", document.Header.PeriodText);
            // لا سطر ترويسة فترة مكرر في الغلاف ولا في الجسم
            // بصيغة «فترة التقرير: ...»؛ عبارة «نهاية فترة
            // التقرير هي تاريخ إصداره» في ملاحظة آخر مرحلة
            // منفذة شرح مشروع لا ترويسة، وتظهر مرة واحدة فقط.
            var cover = document.Sections.OfType<SummarySection>()
                .Single(s => s.Title == "غلاف التقرير");
            Assert.DoesNotContain(cover.Metrics,
                m => m.Label.Contains("فترة")
                     || m.Value.FormatForDisplay()
                         .Contains(document.Header.PeriodText!));
            Assert.DoesNotContain("فترة التقرير:", text);
            Assert.Equal(1, text.Split(
                "نهاية فترة التقرير هي تاريخ إصداره").Length - 1);
            Assert.Equal(1, text.Split("PRJ-1-20261214").Length - 1);

            var project = Flatten(SiteReportDocumentBuilder.Build(
                SiteReportKind.Project, Sample(), issuedAt: Today));
            Assert.Contains("الحي: 33", project);
            Assert.Contains("المجاورة: 1", project);
        }

        [Fact]
        public void GlobalSearch_ClientSummary_DistrictIsHay_NeighborhoodIsMogawara()
        {
            var data = new GlobalSearchData
            {
                Clients = new[]
                {
                    // Neighborhood=المجاورة 1، District=الحي 33
                    new ClientSearchEntry(9, "C-09", "خالد حسني",
                        null, "141", Neighborhood: "1", District: "33")
                }
            };
            var hit = Assert.Single(
                GlobalSearchService.Search(data, "خالد", role: UserRole.Admin).Hits);
            Assert.Contains("قطعة 141", hit.Summary);
            Assert.Contains("حي 33", hit.Summary);
            Assert.Contains("مجاورة 1", hit.Summary);
            Assert.DoesNotContain("حي 1", hit.Summary);
        }

        [Fact]
        public void NoPlannedSchedule_NoInventedPlannedPercent_NoOnPlan_ZeroFinanceExplained()
        {
            var data = new SiteReportData
            {
                ProjectName = "مشروع بلا خطة",
                ProjectCode = "PRJ-141",
                Status = "قيد التنفيذ",
                Client = new SiteReportClientInfo
                {
                    OwnerName = "عميل", PieceNumber = "141",
                    DistrictNumber = "33", NeighborhoodNumber = "1",
                    Balance = 0m
                },
                Stages = new List<SiteReportStage>
                {
                    new()
                    {
                        Id = 1, StageName = "الهيكل", Status = "قيد التنفيذ",
                        ProgressPercentage = 87.5m, Weight = 100m
                        // لا تواريخ مخططة إطلاقًا
                    }
                },
                ProjectCosts = new SiteReportProjectCosts(),
                Fees = new SiteReportFees
                {
                    ContractNumber = "SUP-1", KindText = "نسبة مئوية"
                }
            };

            var a = SiteTimelineAnalyzer.Analyze(data, Today);
            Assert.False(a.HasPlannedSchedule);
            Assert.Equal(87.5m, a.ActualProgress);
            Assert.Contains("لا توجد خطة زمنية مسجلة", a.StatusIndicator);
            Assert.DoesNotContain("وفق الخطة", a.StatusIndicator);
            Assert.Contains("لا توجد خطة زمنية مسجلة", a.ScheduleSentence);
            Assert.Null(a.ExpectedDelivery);
            Assert.Null(a.PlannedDelivery);

            var document = Build(data);
            var text = Flatten(document);
            Assert.Contains("لا توجد خطة زمنية مسجلة", text);
            Assert.DoesNotContain("وفق الخطة", text);
            Assert.DoesNotContain("الإنجاز المخطط", text);
            Assert.DoesNotContain("التسليم المتوقع", text);
            // أصفار مالية مشروحة، لا 0.00 متتالية متناقضة
            Assert.Contains("لا رصيد قائم", text);
            Assert.Contains("لا توجد تكاليف مشروع أو أتعاب إشراف مستحقة مسجلة", text);
            Assert.Contains("لا أتعاب إشراف مستحقة أو محصّلة مسجلة", text);
            Assert.DoesNotContain("0.00", text);
            // لا صور مختارة: لا قسم صور ولا تعليمات داخلية
            Assert.DoesNotContain("صور مراحل المشروع", text);
            Assert.DoesNotContain("علّم الصور", text);
            Assert.DoesNotContain("تظهر في تقرير العميل", text);
            // أول تقرير وبلا معوقات/قرارات: لا أقسام فارغة
            var titles = document.Sections.Select(s => s.Title).ToList();
            Assert.DoesNotContain("المقارنة بالتقرير السابق", titles);
            Assert.DoesNotContain("التوقفات والمعوقات", titles);
            Assert.DoesNotContain("قرارات ومخاطر وجودة", titles);
            Assert.DoesNotContain("ما تم إنجازه", titles);

            var whatsApp = ClientProjectReportBuilder.BuildWhatsAppSummary(data, Today);
            Assert.Contains("87.5%", whatsApp);
            Assert.Contains("لا توجد خطة زمنية مسجلة", whatsApp);
            Assert.DoesNotContain("مقابل مخطط", whatsApp);
            Assert.DoesNotContain("وفق الخطة", whatsApp);
        }

        [Fact]
        public void EmptyAndUnspecifiedSections_DoNotEnterDocument()
        {
            var data = new SiteReportData
            {
                ProjectName = "مشروع فارغ",
                Status = "قيد التنفيذ",
                ProgressPercentage = 10m
            };
            var document = Build(data);
            var titles = document.Sections.Select(s => s.Title).ToList();
            Assert.DoesNotContain("بيانات المشروع", titles);
            Assert.DoesNotContain("الجدول الزمني للمراحل", titles);
            Assert.DoesNotContain("ما تم إنجازه", titles);
            Assert.DoesNotContain("الوضع الحالي والنظرة القادمة", titles);
            Assert.DoesNotContain("صور مراحل المشروع", titles);
            Assert.DoesNotContain("غير محدد", Flatten(document));
            Assert.Empty(document.Validate());
        }

        [Fact]
        public void OfficeSettings_PlaceholdersHidden_RealValuesShown_MissingNamed()
        {
            var missing = SiteReportDocumentBuilder.Build(
                SiteReportKind.Client, Sample(),
                new SiteReportOptions { IncludeFinancial = true },
                officeName: "اسم المكتب الافتراضي", issuedAt: Today,
                officeAddress: "Default Address", officePhone: "");
            Assert.Equal(string.Empty, missing.Header.OfficeName);
            Assert.DoesNotContain(missing.Header.AppliedFilters,
                f => f.Contains("Default Address"));
            Assert.Equal(
                new[] { "اسم المكتب", "عنوان المكتب", "هاتف المكتب" },
                SiteReportDocumentBuilder.MissingOfficeFields(
                    "اسم المكتب الافتراضي", "Default Address", ""));

            var real = SiteReportDocumentBuilder.Build(
                SiteReportKind.Client, Sample(),
                new SiteReportOptions { IncludeFinancial = true },
                officeName: "مكتب تجريبي", issuedAt: Today,
                officeAddress: "العاشر من رمضان", officePhone: "01000000000");
            Assert.Equal("مكتب تجريبي", real.Header.OfficeName);
            Assert.Contains(real.Header.AppliedFilters,
                f => f.Contains("عنوان المكتب: العاشر من رمضان")
                     && f.Contains("هاتف المكتب: 01000000000"));
            Assert.Empty(SiteReportDocumentBuilder.MissingOfficeFields(
                "مكتب تجريبي", "العاشر من رمضان", "01000000000"));
        }

        [Fact]
        public void ClientBalance_TrialNumbers_NetAfterCostsAndFees_FeeZeroExplained()
        {
            // أرقام المشروع التجريبي PRJ003: دفعات 750,000 ورصيد
            // حساب 750,016 (شامل 16 أصلية)، تكاليف 803,000،
            // أتعاب 80,300 بلا تحصيل مخصّص.
            var data = Sample();
            data.Client!.Balance = 750016m;
            data.Client.IncomeTotal = 750016m;
            data.Client.ExpenseTotal = 0m;
            data.Client.FeeAccrualMirrorTotal = 0m;
            data.ProjectCosts = new SiteReportProjectCosts
            {
                ProjectCosts = 803000m,
                AccruedFees = 80300m,
                HasSupervisionContract = true,
                ByCategory = new() { ("غير مصنفة", 803000m) },
                ByStage = new() { ("الأعمدة المتكررة", 803000m) }
            };
            data.Fees = new SiteReportFees
            {
                ContractNumber = "SUP-TRIAL",
                KindText = SiteReportService.PercentageKindText(
                    new[]
                    {
                        ("تشطيب", 10m, 80300m, 0m),
                        ("فرش ومشتريات", 10m, 0m, 0m)
                    }, 10m),
                AccruedFees = 80300m,
                CollectedFees = 0m,
                RemainingFees = 80300m,
                ItemRows = new()
                {
                    ("تشطيب", 10m, 80300m, 0m, 80300m),
                    ("فرش ومشتريات", 10m, 0m, 0m, 0m)
                }
            };

            var document = Build(data);
            var balance = document.Sections
                .OfType<SummarySection>().Single(x => x.Title == "حسابات المشروع");
            decimal Metric(string part) => balance.Metrics
                .Single(m => m.Label.Contains(part)).Value.Number!.Value;
            Assert.Equal(750016m, Metric("مقبوضات العميل"));
            Assert.Equal(-803000m, Metric("تكاليف المشروع"));
            Assert.Equal(-80300m, Metric("أتعاب الإشراف"));
            Assert.Equal(-133284m, Metric("الرصيد"));
            Assert.Contains(balance.Metrics,
                m => m.Label.Contains("مستحق على العميل"));

            // تفصيل بنود الأتعاب في الملحق الكامل فقط: الأساسي
            // قبل عنوان الملحق بلا جدول بنود ولا شرح تحصيل،
            // والملحق يفصّل بند التشطيب ذا الحركة وحده وبند
            // الفرش الصفري غائب كليًا.
            var appendixIndex = document.Sections
                .FindIndex(s => s.Title == "الملحق الفني والتوثيقي");
            Assert.True(appendixIndex >= 0);
            var basic = new ReportDocument();
            basic.Sections.AddRange(
                document.Sections.Take(appendixIndex));
            var basicText = Flatten(basic);
            Assert.DoesNotContain("الأتعاب مفصّلة ببنودها", basicText);
            Assert.DoesNotContain("لماذا المحصّل صفر؟", basicText);
            var appendix = new ReportDocument();
            appendix.Sections.AddRange(
                document.Sections.Skip(appendixIndex));
            var appendixText = Flatten(appendix);
            Assert.Contains("الأتعاب مفصّلة ببنودها", appendixText);
            Assert.Contains("تشطيب", appendixText);
            Assert.Contains("لماذا المحصّل صفر؟", appendixText);
            Assert.DoesNotContain("فرش ومشتريات", Flatten(document));
        }

        [Fact]
        public void ClientBalance_FeeMirrorAndDirectCosts_NotCountedTwice()
        {
            var data = Sample();
            // وارد 100,000 ومرآة أتعاب 5,000 مخصومة من الحساب أصلًا
            data.Client!.IncomeTotal = 100000m;
            data.Client.FeeAccrualMirrorTotal = 5000m;
            data.Client.Balance = 95000m;
            data.ProjectCosts = new SiteReportProjectCosts
            {
                ProjectCosts = 50000m,
                ClientDirectCosts = 10000m,
                AccruedFees = 8000m,
                FeesOnClientAccount = 5000m,
                HasSupervisionContract = true
            };
            var balance = ClientProjectReportBuilder.ClientBalanceSection(data);
            decimal Metric(string part) => balance.Metrics
                .Single(m => m.Label.Contains(part)).Value.Number!.Value;
            Assert.Equal(-50000m, Metric("تكاليف المشروع"));
            Assert.Equal(-8000m, Metric("أتعاب الإشراف"));
            Assert.Equal(52000m, Metric("الرصيد"));
        }

        [Fact]
        public void ClientBalance_PassThroughAndOtherProjects_NetExplainedOnce()
        {
            var data = Sample();
            // وارد 100,000 منه 30,000 مسترد من نيابة 100,000:
            // الصافي يخصم النيابة كاملة فيبقى أثرها -70,000 مرة واحدة.
            data.Client!.IncomeTotal = 100000m;
            data.Client.Balance = 100000m;
            data.Client.HasOtherSiteProjects = true;
            data.ProjectCosts = new SiteReportProjectCosts
            {
                ProjectCosts = 10000m,
                PassThroughPaidByOffice = 100000m,
                AccruedFees = 5000m,
                HasSupervisionContract = true
            };
            var balance = ClientProjectReportBuilder.ClientBalanceSection(data);
            decimal Metric(string part) => balance.Metrics
                .Single(m => m.Label.Contains(part)).Value.Number!.Value;
            Assert.Equal(-110000m, Metric("تكاليف المشروع"));
            Assert.Equal(-15000m, Metric("الرصيد"));
        }

        [Fact]
        public void ClientBalance_FeesLoadFailed_NoNetClaimed()
        {
            var data = Sample();
            data.Client!.Balance = 100000m;
            data.Client.IncomeTotal = 100000m;
            data.ProjectCosts = new SiteReportProjectCosts
            {
                ProjectCosts = 10000m,
                FeesLoadFailed = true,
                HasSupervisionContract = true
            };
            var balance = ClientProjectReportBuilder.ClientBalanceSection(data);
            Assert.Contains(balance.Metrics, m =>
                m.Label == "أتعاب الإشراف"
                && m.Value.Text!.Contains("تعذّر تحميلها"));
        }

        [Fact]
        public void Photos_BasicMax2PerStageCap12_FullAppendixAll24()
        {
            var data = Sample();
            // بداية فترة قبل الصور كلها حتى لا تُصنف تاريخية:
            // الأساسي ممثل والملحق كامل داخل الفترة.
            data.LastClientReportIssuedAt = new DateTime(2025, 12, 1);
            data.Stages = Enumerable.Range(1, 8).Select(i => new SiteReportStage
            {
                Id = i,
                StageName = i == 8 ? "الأسقف الجارية" : $"مرحلة {i}",
                Status = i == 8 ? "قيد التنفيذ" : "مكتملة",
                ProgressPercentage = i == 8 ? 60m : 100m,
                Weight = 12.5m
            }).ToList();
            data.Photos = data.Stages.SelectMany(stage =>
                Enumerable.Range(1, 3).Select(n => new SiteReportPhoto
                {
                    FileName = $"{stage.Id}-{n}.jpg",
                    UploadedAt = Today,
                    // صورة واحدة بلا تاريخ التقاط: يظهر تاريخ رفعها باسمه
                    CapturedAt = stage.Id == 8 && n == 3
                        ? null
                        : new DateTime(2026, stage.Id, n * 5),
                    StageName = stage.StageName,
                    StageStatus = stage.Status,
                    ImageBytes = new byte[] { 1, 2, 3 }
                })).ToList();

            var selected = ClientProjectReportBuilder.SelectPhotos(data);
            Assert.Equal(24, selected.Count);
            Assert.Contains(selected, p => p.StageName == "الأسقف الجارية");

            var document = Build(data);

            // الأساسي: صورتان كحد أقصى لكل مرحلة وبسقف 12
            // إجمالًا (8 مراحل × 3 صور = 12 ممثلة)، والملحق
            // الكامل: الصور الأربع والعشرون كلها بلا حذف.
            var basicGroups = document.Sections.OfType<GroupSection>()
                .Where(g => g.Title.StartsWith("سجل الصور")).ToList();
            var basicPhotos = basicGroups
                .SelectMany(g => g.Children.OfType<ImageSection>()).ToList();
            Assert.Equal(12, basicPhotos.Count);
            Assert.All(basicPhotos.GroupBy(i => i.Title.Split(" — ")[0]),
                stage => Assert.True(stage.Count() <= 2,
                    $"مرحلة {stage.Key} لها {stage.Count()} صور في الأساسي"));
            var appendixGroup = document.Sections.OfType<GroupSection>()
                .Single(g => g.Title == "صور مراحل المشروع — فترة التقرير");
            var appendixPhotos = appendixGroup.Children
                .OfType<ImageSection>().ToList();
            Assert.Equal(24, appendixPhotos.Count);
            Assert.All(appendixPhotos, i =>
            {
                Assert.True(i.KeepWithNext);
                Assert.Equal(150, i.MaxHeightPt);
                Assert.Equal(8.5, i.TitleFontSizePt);
                // صور تلقائية بلا وصف: لا تعليق تحت الصورة
                Assert.Null(i.Caption);
            });
            var text = Flatten(document);
            Assert.Contains("12 صورة ممثلة لمراحل التنفيذ", text);
            Assert.Contains("بحد أقصى صورتين لكل مرحلة", text);
            Assert.Contains("السجل المصور الكامل (24 صورة مصنفة) في الملحق", text);
            Assert.Contains("السجل المصور الكامل داخل الفترة: 24 صورة", text);
            Assert.Contains("الأسقف الجارية — 2026-08-10", text);
            // صورة بلا تاريخ التقاط تُوسم بتاريخ رفعها صراحة
            Assert.Contains("الأسقف الجارية — 2026-12-14 (رفع)", text);
        }

        [Fact]
        public void PreviewPhotoHeight_ConvertsPointsToDip()
        {
            // 115 نقطة في PDF = 153.33 DIP في معاينة WPF؛ بلا
            // تحويل كانت المعاينة 8 صفحات وPDF ‏11 لقطعة 278.
            Assert.Equal(115 * 96.0 / 72.0,
                ReceiptFlowDocumentBuilder.PtToDip(115), precision: 10);
        }

        [Fact]
        public void ClientReportPhotos_PdfFitsFourPerPage_24PhotosSixPages()
        {
            // مكافئ صور 278: 24 صورة في 8 مراحل، ارتفاع 115
            // وخط وصف 9. بحشوة خلايا PDF العامة كانت الصفحة
            // تسع 3 صور (8 صفحات) بينما المعاينة تسع 4
            // (6 صفحات)، فاختلف الإجمالي 9 مقابل 11.
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = "مكتب تجريبي",
                    Title = "تقرير عميل",
                    EntityName = "مشروع قطعة 278",
                    OfficeWhatsApp = "01000000000"
                }
            };
            var photosGroup = new GroupSection
            {
                Title = "صور مراحل المشروع",
                Subtitle = "صور مختارة: 24 صورة في 8 مرحلة",
                KeepWithNext = true
            };
            for (int stage = 1; stage <= 8; stage++)
            {
                var stageGroup = new GroupSection
                {
                    Title = $"صور مرحلة: مرحلة {stage} (3)",
                    KeepWithNext = true
                };
                for (int i = 1; i <= 3; i++)
                    stageGroup.Children.Add(new ImageSection
                    {
                        Title = $"مرحلة {stage} — تاريخ الالتقاط: 2026-01-0{i}",
                        KeepWithNext = true,
                        MaxHeightPt = 115,
                        TitleFontSizePt = 9,
                        PngBytes = png
                    });
                photosGroup.Children.Add(stageGroup);
            }
            document.Sections.Add(photosGroup);

            using var stream = new System.IO.MemoryStream();
            new PdfReportWriter().Write(document, stream);
            using var reader = new iTextSharp.text.pdf.PdfReader(stream.ToArray());
            Assert.Equal(6, reader.NumberOfPages);
        }

        [Fact]
        public void ClientReportPhotos_Actual278Groups_AfterTables_NoOrphanPage()
        {
            // مكافئ حي لقطعة 278 بعد v02.18.47: معاينة 9
            // صفحات وPDF ‏10، الصور 24 أربعًا بكل صفحة من
            // 4 إلى 9، وسطرا التوقيع والختم وحدهما في صفحة
            // أخيرة شبه فارغة بفراغات أقسام ما بعد الصور
            // العامة. محتوى قبل الصور يملأ 3 صفحات كما حيًا،
            // والتوزيع الفعلي 24 صورة في 12 مرحلة، وبعدها
            // قرارات وجودة وختام وتوقيع: الإجمالي 9 صفحات
            // بلا صفحة زائدة.
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = "مكتب تريبل إيه للاستشارات الهندسية",
                    Title = "تقرير متابعة مشروع",
                    EntityName = "مشروع قطعة 278 — مجاورة 1 — حي 33",
                    OfficeWhatsApp = "01000843041",
                    PeriodText = "2025-12-01 إلى 2026-12-20"
                }
            };
            var summary = new SummarySection { Title = "ملخص تنفيذي" };
            for (int i = 0; i < 8; i++)
                summary.Metrics.Add(new SummaryMetric(
                    $"بند ملخص رقم {i + 1} في تقرير قطعة 278",
                    ReportValue.FromText("قيمة البند كما في التقرير")));
            document.Sections.Add(summary);
            var table = new TableSection { Title = "الجدول الزمني للمراحل" };
            table.Columns.Add(new ReportColumn { Key = "a", Title = "المرحلة", Width = 30 });
            table.Columns.Add(new ReportColumn { Key = "b", Title = "الحالة", Width = 16 });
            table.Columns.Add(new ReportColumn { Key = "c", Title = "النسبة", Width = 12 });
            table.Columns.Add(new ReportColumn { Key = "d", Title = "التاريخ", Width = 16 });
            for (int i = 0; i < 18; i++)
                table.Rows.Add(new ReportRow(ReportRowKind.Data,
                    ReportValue.FromText($"مرحلة تنفيذ رقم {i + 1} من مراحل المشروع"),
                    ReportValue.FromText("مكتملة"),
                    ReportValue.FromText("100%"),
                    ReportValue.FromText("2026-01-01")));
            document.Sections.Add(table);
            // محتوى ما قبل الصور في التقرير الحي يملأ ثلاث
            // صفحات، فتبدأ الصور من الصفحة الرابعة.
            for (int f = 0; f < 2; f++)
            {
                var filler = new SummarySection
                {
                    Title = $"قسم محتوى {f + 1}"
                };
                for (int i = 0; i < 34; i++)
                    filler.Metrics.Add(new SummaryMetric(
                        $"بند محتوى {i + 1}", ReportValue.FromText("قيمة")));
                document.Sections.Add(filler);
            }

            var groups = new (string Stage, int Count, string Date)[]
            {
                ("الحفر وتمهيد الموقع", 3, "2019-06-19"),
                ("القواعد العادية", 2, "2025-04-03"),
                ("القواعد المسلحة", 5, "2025-04-03"),
                ("أعمدة وحوائط البدروم", 1, "2025-04-03"),
                ("سقف البدروم والردود", 1, "2025-07-07"),
                ("أعمدة الأرضي وجزء من أعمدة السور", 2, "2026-03-02"),
                ("سقف الأرضي", 1, "2026-03-11"),
                ("مباني البدروم والسور", 2, "2026-04-11"),
                ("أعمدة الأول علوي", 2, "2026-03-12"),
                ("سقف الأول علوي", 3, "2026-03-29"),
                ("عزل القواعد المسلحة", 1, "2026-04-11"),
                ("سقف الثاني علوي", 1, "2026-05-10"),
            };
            var photosGroup = new GroupSection
            {
                Title = "صور مراحل المشروع",
                Subtitle = "صور مختارة: 24 صورة في 12 مرحلة — كل الصور المرفقة المختارة",
                KeepWithNext = true
            };
            int photoCount = 0;
            foreach (var (stage, count, date) in groups)
            {
                var stageGroup = new GroupSection
                {
                    Title = $"صور مرحلة: {stage} ({count})",
                    KeepWithNext = true
                };
                for (int i = 0; i < count; i++)
                {
                    photoCount++;
                    var label = count > 1 && i == 0 ? "قبل — "
                        : count > 1 && i == count - 1 ? "بعد — " : string.Empty;
                    stageGroup.Children.Add(new ImageSection
                    {
                        Title = $"{label}صورة موقع قطعة 278 — مرحلة {stage} — تاريخ الصورة {date}",
                        KeepWithNext = true,
                        MaxHeightPt = 115,
                        TitleFontSizePt = 9,
                        PngBytes = png
                    });
                }
                photosGroup.Children.Add(stageGroup);
            }
            Assert.Equal(24, photoCount);
            document.Sections.Add(photosGroup);

            var decisions = new GroupSection
            {
                Title = "قرارات ومخاطر وجودة"
            };
            decisions.Children.Add(new TextSection
            {
                Title = "السلامة والجودة والاعتمادات",
                Paragraphs = new List<string>
                {
                    "مراحل منتهية ومستلمة: 18 من 18 مرحلة مسجلة."
                }
            });
            document.Sections.Add(decisions);
            document.Sections.Add(new TextSection
            {
                Title = "ملاحظات ختامية وتوقيع",
                Paragraphs = new List<string>
                {
                    "هذا التقرير ملخص متابعة حتى تاريخ إصداره، " +
                    "والأرقام المالية فيه بنفس تعريفات كشف حساب العميل.",
                    "المهندس المسؤول: ........................    " +
                    "التوقيع: ........................",
                    "ختم المكتب: ........................"
                }
            });

            using var stream = new System.IO.MemoryStream();
            new PdfReportWriter().Write(document, stream);
            using var reader = new iTextSharp.text.pdf.PdfReader(stream.ToArray());
            Assert.Equal(9, reader.NumberOfPages);
        }

        [Fact]
        public void ExtractCaptureDate_JpegExifOriginal_AndAbsentIsNull()
        {
            // JPEG ‏APP1 ‏Exif: ‏TIFF صغير النهاية، IFD0 فيه مؤشر
            // ExifIFD ‏(0x8769) وداخله DateTimeOriginal ‏(0x9003).
            var bytes = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1 };
            var exif = new List<byte>();
            exif.AddRange(Encoding.ASCII.GetBytes("Exif\0\0"));
            var tiffStart = exif.Count;
            exif.AddRange(new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 });
            // IFD0 عند 8: مدخل واحد (مؤشر ExifIFD إلى 26) ثم next=0
            exif.AddRange(new byte[] { 1, 0 });
            exif.AddRange(new byte[] { 0x69, 0x87, 4, 0, 1, 0, 0, 0, 26, 0, 0, 0 });
            exif.AddRange(new byte[] { 0, 0, 0, 0 });
            // ExifIFD عند 26: مدخل DateTimeOriginal، قيمة ASCII عند 44
            exif.AddRange(new byte[] { 1, 0 });
            exif.AddRange(new byte[] { 0x03, 0x90, 2, 0, 20, 0, 0, 0, 44, 0, 0, 0 });
            exif.AddRange(new byte[] { 0, 0, 0, 0 });
            exif.AddRange(Encoding.ASCII.GetBytes("2026:11:03 09:30:00\0"));
            var length = exif.Count + 2;
            bytes.Add((byte)(length >> 8));
            bytes.Add((byte)length);
            bytes.AddRange(exif);
            bytes.AddRange(new byte[] { 0xFF, 0xDA, 0, 2, 1, 0xFF, 0xD9 });
            Assert.Equal(tiffStart, 6);
            Assert.Equal(new DateTime(2026, 11, 3, 9, 30, 0),
                SiteReportService.ExtractCaptureDate(bytes.ToArray()));
            Assert.Null(SiteReportService.ExtractCaptureDate(
                new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0, 2, 1 }));
            Assert.Null(SiteReportService.ExtractCaptureDate(
                Encoding.ASCII.GetBytes("not jpeg")));
        }

        [Fact]
        public void Timeline_AxisTicks_CaptionNamesAndLegend_PngSize()
        {
            Assert.Equal(
                new[]
                {
                    new DateTime(2026, 2, 1), new DateTime(2026, 3, 1),
                    new DateTime(2026, 4, 1)
                },
                TimelinePng.AxisTickDates(
                    new DateTime(2026, 1, 15), new DateTime(2026, 4, 20)));
            // مدى سنة: شهرية مقروءة على عرض الرسم
            Assert.Equal(
                Enumerable.Range(0, 13)
                    .Select(i => new DateTime(2026, 1, 1).AddMonths(i)).ToArray(),
                TimelinePng.AxisTickDates(
                    new DateTime(2026, 1, 1), new DateTime(2027, 1, 15)));

            var caption = ClientProjectReportBuilder.TimelineCaption(Sample(), Today);
            Assert.Contains("مفتاح الألوان", caption);
            Assert.Contains("المحور العلوي", caption);
            Assert.Contains("1 الحفر", caption);
            Assert.Contains("2 الخرسانات", caption);
            Assert.Contains("3 التشطيبات", caption);

            var png = TimelinePng.Render(Sample(), Today)!;
            int BigEndian(int offset) => (png[offset] << 24) | (png[offset + 1] << 16)
                                         | (png[offset + 2] << 8) | png[offset + 3];
            Assert.Equal(1200, BigEndian(16));
            // محور علوي 46 + سفلي 18 + 3 صفوف × 44
            Assert.Equal(196, BigEndian(20));
        }

        [Fact]
        public void Status_StartedProject_NeverNotStarted()
        {
            var data = Sample();
            data.Status = "لم تبدأ"; // حالة مخزنة قديمة
            data.Stages = Enumerable.Range(1, 8).Select(i => new SiteReportStage
            {
                Id = i, StageName = $"مرحلة {i}",
                Status = i <= 7 ? "مكتملة" : "لم تبدأ",
                ProgressPercentage = i <= 7 ? 100m : 0m,
                Weight = 12.5m
            }).ToList();
            var a = SiteTimelineAnalyzer.Analyze(data, Today);
            Assert.Equal(87.5m, a.ActualProgress);
            Assert.Equal("جارٍ", a.StatusText);
            Assert.Equal("قيد التنفيذ",
                SiteProjectService.DeriveDisplayStatus(8, 0, 0, 7, "لم تبدأ"));
            Assert.Equal("لم تبدأ",
                SiteProjectService.DeriveDisplayStatus(8, 0, 0, 0, "لم تبدأ"));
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
