using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات توحيد تقارير الموقع (مرحلة 4) — بيانات اصطناعية فقط،
    /// بلا قاعدة حقيقية ولا واجهة: الباني النقي + توليد الصيغ من المستند نفسه.
    /// </summary>
    public class SiteReportsExportTests
    {
        private const string InternalNoteTitle = "ملاحظة داخلية سرية للاختبار";
        private const string LongLogText =
            "أعمال منجزة طويلة تتجاوز ستين حرفًا بكثير حتى نتأكد أن النص الكامل يصل " +
            "إلى كل الصيغ دون قصّ صامت كما كانت الطباعة القديمة تقصّ عند ستين حرفًا.";

        // PNG صالحة 1×1 للاختبار.
        private static readonly byte[] TinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

        private static SiteReportData SampleData()
        {
            var data = new SiteReportData
            {
                ProjectName = "مشروع تجريبي للاختبار",
                ProjectCode = "SITE-TEST-1",
                Status = "قيد التنفيذ",
                ProgressPercentage = 45m,
                ProjectTypeName = "عمارة سكنية",
                SiteAddress = "عنوان تجريبي",
                City = "العاشر من رمضان",
                PieceNumber = "297",
                WorkNature = "إنشاء",
                ContractDate = new DateTime(2026, 1, 10),
                PlannedStartDate = new DateTime(2026, 2, 1),
                PlannedEndDate = new DateTime(2026, 12, 1),
                ResponsibleEngineerName = "مهندس تجريبي",
                ContractorName = "مقاول تجريبي",
                Description = "وصف تجريبي للمشروع",
                GeneralNotes = "ملاحظات عامة تجريبية",
                Client = new SiteReportClientInfo
                {
                    OwnerName = "عميل تجريبي",
                    PieceNumber = "297",
                    // كما في شاشة الإدخال: الحي DistrictNumber=33
                    // والمجاورة NeighborhoodNumber=1
                    DistrictNumber = "33",
                    NeighborhoodNumber = "1",
                    PieceCity = "العاشر من رمضان",
                    PieceGovernorate = "الشرقية",
                    Address = "عنوان العميل التجريبي",
                    Balance = 12345.67m
                },
                Contract = new SiteReportContractInfo
                {
                    ContractNumber = "LIC-TEST-1",
                    ContractDate = new DateTime(2026, 1, 10),
                    EngineerName = "مهندس تجريبي"
                },
                ContractorContact = new SiteReportContractorInfo
                {
                    Name = "مقاول تجريبي",
                    PhoneNumber = "01000000000"
                },
                Stages = new List<SiteReportStage>
                {
                    new()
                    {
                        Id = 1, StageName = "الحفر", Status = "مكتملة",
                        ProgressPercentage = 100m, Weight = 10m,
                        PlannedStartDate = new DateTime(2026, 2, 1),
                        PlannedDurationDays = 15,
                        ActualStartDate = new DateTime(2026, 2, 2),
                        ActualEndDate = new DateTime(2026, 2, 16)
                    },
                    new()
                    {
                        Id = 2, StageName = "الخرسانات", Status = "قيد التنفيذ",
                        ProgressPercentage = 50m, Weight = 40m,
                        PlannedStartDate = new DateTime(2026, 2, 17),
                        PlannedDurationDays = 90
                    },
                    new()
                    {
                        Id = 3, StageName = "التشطيبات", Status = "لم تبدأ",
                        ProgressPercentage = 0m, Weight = 50m
                    }
                },
                Fees = new SiteReportFees
                {
                    ContractNumber = "LIC-TEST-1",
                    KindText = "نسبة مئوية (5%)",
                    StageRows = new List<(string, decimal)> { ("الحفر", 5000m), ("الخرسانات", 20000m) },
                    AccruedFees = 25000m,
                    CollectedFees = 10000m,
                    RemainingFees = 15000m,
                    HasRecoverable = true,
                    RecoverablePaid = 3000m,
                    RecoverableCollected = 1000m,
                    RecoverableRemaining = 2000m
                }
            };

            // 8 ملاحظات ظاهرة للعميل (>5) + واحدة داخلية يجب ألا تظهر أبدًا.
            for (var i = 1; i <= 8; i++)
            {
                data.Notes.Add(new SiteReportNote
                {
                    Title = $"ملاحظة عميل رقم {i}",
                    Details = $"تفاصيل ملاحظة العميل {i}",
                    CreatedAt = new DateTime(2026, 3, i),
                    Status = "مفتوحة",
                    IsClientVisible = true,
                    Category = "معوق"
                });
            }
            data.Notes.Add(new SiteReportNote
            {
                Title = InternalNoteTitle,
                Details = "تفاصيل داخلية لا تصل للعميل",
                CreatedAt = new DateTime(2026, 3, 20),
                Status = "مفتوحة",
                IsClientVisible = false
            });

            // 7 صور (>4): واحدة ببايتات حقيقية والباقي ملفاتها غائبة.
            for (var i = 1; i <= 7; i++)
            {
                data.Photos.Add(new SiteReportPhoto
                {
                    FileName = $"photo-{i}.png",
                    UploadedAt = new DateTime(2026, 4, i),
                    Description = $"وصف الصورة {i}",
                    StageName = "الخرسانات",
                    StageStatus = "قيد التنفيذ",
                    ImageBytes = i == 1 ? TinyPng : null
                });
            }

            for (var i = 1; i <= 3; i++)
            {
                data.DailyLogs.Add(new SiteReportDailyLog
                {
                    LogDate = new DateTime(2026, 5, i),
                    WorksCompleted = LongLogText,
                    WorksInProgress = $"أعمال جارية {i}",
                    LaborTeams = "فريق نجارة",
                    Equipment = "ونش",
                    Materials = "أسمنت",
                    RequiredActions = "إجراء داخلي سري",
                    TechnicalNotes = "ملاحظة فنية سرية",
                    Problems = "مشكلة داخلية سرية",
                    LogStatus = "معتمدة",
                    StageName = "الخرسانات",
                    RecordedByUser = "مسجل تجريبي"
                });
            }

            return data;
        }

        private static ReportDocument Build(
            SiteReportKind kind, SiteReportOptions? options = null, SiteReportData? data = null)
            => SiteReportDocumentBuilder.Build(
                kind, data ?? SampleData(), options,
                officeName: "مكتب تجريبي", logoPath: null,
                issuedAt: new DateTime(2026, 12, 13, 20, 0, 0));

        private static SiteReportOptions AllOptions() => new()
        {
            IncludeAttachments = true,
            IncludeNotes = true,
            IncludeDailyLogs = true,
            IncludeFinancial = true
        };

        /// <summary>كل نصوص المستند مسطّحة (عناوين/ملخصات/جداول/نصوص/صور).</summary>
        private static string Flatten(ReportDocument document)
        {
            var sb = new StringBuilder();
            sb.AppendLine(document.Header.Title);
            sb.AppendLine(document.Header.EntityName);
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
                        foreach (var column in table.Columns)
                            sb.AppendLine(column.DisplayTitle);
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

        [Theory]
        [InlineData(SiteReportKind.Client)]
        [InlineData(SiteReportKind.Project)]
        [InlineData(SiteReportKind.Stages)]
        [InlineData(SiteReportKind.DailyLogs)]
        public void Build_EachKind_ProducesValidDocument(SiteReportKind kind)
        {
            var document = Build(kind, AllOptions());
            Assert.Empty(document.Validate());
            Assert.Equal("مشروع تجريبي للاختبار", document.Header.EntityName);
            Assert.Contains("مشروع تجريبي للاختبار", Flatten(document));
            if (kind != SiteReportKind.DailyLogs)
                Assert.Contains("الخرسانات", Flatten(document));
        }

        [Fact]
        public void ClientReport_ExcludesInternalNote_KeepsAllVisibleNotes()
        {
            var document = Build(SiteReportKind.Client, AllOptions());
            var text = Flatten(document);

            Assert.DoesNotContain(InternalNoteTitle, text);
            Assert.DoesNotContain("تفاصيل داخلية لا تصل للعميل", text);
            // أكثر من 5: كل الملاحظات الظاهرة الثماني موجودة بلا قصّ.
            for (var i = 1; i <= 8; i++)
                Assert.Contains($"ملاحظة عميل رقم {i}", text);
        }

        [Fact]
        public void ClientReport_BasicPhotosCapped_AppendixKeepsAllBeyondFour()
        {
            var document = Build(SiteReportKind.Client, AllOptions());
            var text = Flatten(document);

            // الأساسي ممثل: مرحلة واحدة بسبع صور = صورتان كحد
            // أقصى (وبسقف 12 إجمالًا)، والملحق الكامل يحفظ
            // السبع كلها؛ واسم الملف الداخلي لا يظهر للعميل.
            var basicPhotos = document.Sections.OfType<GroupSection>()
                .Where(g => g.Title.StartsWith("سجل الصور"))
                .SelectMany(g => g.Children.OfType<ImageSection>())
                .ToList();
            Assert.Equal(2, basicPhotos.Count);
            var appendixPhotos = document.Sections.OfType<GroupSection>()
                .Single(g => g.Title == "صور مراحل المشروع — فترة التقرير")
                .Children.OfType<ImageSection>().ToList();
            Assert.Equal(7, appendixPhotos.Count);
            Assert.Contains("السجل المصور الكامل (7 صورة مصنفة) في الملحق", text);
            Assert.DoesNotContain("photo-7.png", text);
            // صورة ملفها غائب تُصرَّح ولا تختفي صامتًا.
            Assert.Contains("غير متوفرة على هذا الجهاز", text);
        }

        [Fact]
        public void ClientReport_OptionFlags_ControlSections()
        {
            var none = Flatten(Build(SiteReportKind.Client, new SiteReportOptions
            {
                IncludeAttachments = false,
                IncludeNotes = false,
                IncludeDailyLogs = false,
                IncludeFinancial = false
            }));
            Assert.DoesNotContain("صور مراحل المشروع — فترة التقرير", none);
            Assert.DoesNotContain("سجل الصور", none);
            // إطفاء الصور يطفئ صورة الغلاف أيضًا
            Assert.DoesNotContain("صورة المشروع", none);
            Assert.DoesNotContain("ملاحظة عميل رقم 1", none);
            Assert.DoesNotContain(LongLogText, none);
            Assert.DoesNotContain("حسابات المشروع", none);

            var all = Flatten(Build(SiteReportKind.Client, AllOptions()));
            Assert.Contains("صور مراحل المشروع — فترة التقرير", all);
            Assert.Contains("ملاحظة عميل رقم 1", all);
            Assert.Contains(LongLogText, all); // أعمال منجزة ملخصة من يوميات معتمدة
            Assert.DoesNotContain("مشكلة داخلية سرية", all);
            Assert.DoesNotContain("ملاحظة فنية سرية", all);
            Assert.DoesNotContain("إجراء داخلي سري", all);
            Assert.Contains("حسابات المشروع", all);
            Assert.Contains("أتعاب الإشراف", all);
        }

        [Fact]
        public void DailyLogsReport_KeepsFullTextWithoutTruncation()
        {
            var text = Flatten(Build(SiteReportKind.DailyLogs));
            Assert.Contains(LongLogText, text);
            Assert.Contains("ملاحظة فنية", text);
            Assert.Contains("إجراءات مطلوبة", text);
        }

        [Fact]
        public void ProjectReport_WithNoStages_DoesNotClaimCompleted()
        {
            var data = SampleData();
            data.Stages.Clear();
            data.Status = "لم تبدأ";
            var text = Flatten(Build(SiteReportKind.Project, data: data));
            Assert.Contains("الحالة: لم تبدأ", text);
            Assert.Contains("لا توجد مراحل مسجلة", text);
        }

        [Fact]
        public async Task ClientReport_AllFormats_CarrySameContent()
        {
            var document = Build(SiteReportKind.Client, AllOptions());
            var export = new ExportService();
            export.RegisterWriter(new SiteWordReportWriter());
            Assert.True(export.Supports(ExportFormat.Word));

            var dir = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), $"site-reports-tests-{Guid.NewGuid():N}"));
            try
            {
                // HTML: محتوى كامل، والداخلية غائبة.
                var htmlPath = Path.Combine(dir.FullName, "client.html");
                var html = await export.GenerateAsync(document, ExportFormat.Html, htmlPath);
                Assert.True(html.Success, html.ErrorMessage);
                var htmlText = await File.ReadAllTextAsync(html.FilePath!);
                Assert.Contains("ملاحظة عميل رقم 8", htmlText);
                Assert.Contains("صور مراحل المشروع — فترة التقرير", htmlText);
                Assert.DoesNotContain("photo-7.png", htmlText);
                Assert.Contains(LongLogText, htmlText);
                Assert.DoesNotContain("مشكلة داخلية سرية", htmlText);
                Assert.DoesNotContain(InternalNoteTitle, htmlText);

                // Excel: نفس المحتوى في أوراقه.
                var excelPath = Path.Combine(dir.FullName, "client.xlsx");
                var excel = await export.GenerateAsync(document, ExportFormat.Excel, excelPath);
                Assert.True(excel.Success, excel.ErrorMessage);
                using (var workbook = new XLWorkbook(excel.FilePath!))
                {
                    var cells = workbook.Worksheets
                        .SelectMany(ws => ws.CellsUsed())
                        .Select(c => c.GetString())
                        .ToList();
                    // Excel: جداول المراحل والحسابات فقط، بلا سرد ولا صور.
                    Assert.Contains(cells, c => c.Contains("الخرسانات"));
                    Assert.Contains(cells, c => c.Contains("حسابات المشروع"));
                    Assert.DoesNotContain(cells, c => c.Contains("ملاحظة عميل رقم 8"));
                    Assert.DoesNotContain(cells, c => c.Contains("photo-7.png"));
                    Assert.DoesNotContain(cells, c => c.Contains(InternalNoteTitle));
                }

                // Word: جداول حقيقية ونفس المحتوى.
                var wordPath = Path.Combine(dir.FullName, "client.docx");
                var word = await export.GenerateAsync(document, ExportFormat.Word, wordPath);
                Assert.True(word.Success, word.ErrorMessage);
                var wordXml = ReadDocxDocumentXml(word.FilePath!);
                Assert.Contains("<w:tbl>", wordXml);
                Assert.Contains("ملاحظة عميل رقم 8", wordXml);
                Assert.Contains("صور مراحل المشروع — فترة التقرير", wordXml);
                Assert.DoesNotContain("photo-7.png", wordXml);
                Assert.Contains("الخرسانات", wordXml);
                Assert.DoesNotContain(InternalNoteTitle, wordXml);

                // PDF: ملف PDF حقيقي من المستند نفسه.
                var pdfPath = Path.Combine(dir.FullName, "client.pdf");
                var pdf = await export.GenerateAsync(document, ExportFormat.Pdf, pdfPath);
                Assert.True(pdf.Success, pdf.ErrorMessage);
                var pdfBytes = await File.ReadAllBytesAsync(pdf.FilePath!);
                Assert.True(pdfBytes.Length > 1000);
                Assert.Equal("%PDF", Encoding.ASCII.GetString(pdfBytes, 0, 4));
            }
            finally
            {
                try { dir.Delete(recursive: true); } catch { /* تنظيف اختبار */ }
            }
        }

        [Theory]
        [InlineData(SiteReportKind.Project)]
        [InlineData(SiteReportKind.Stages)]
        [InlineData(SiteReportKind.DailyLogs)]
        public async Task NonClientReports_ExportExcelHtmlPdf(SiteReportKind kind)
        {
            var document = Build(kind);
            var export = new ExportService();
            var dir = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), $"site-reports-tests-{Guid.NewGuid():N}"));
            try
            {
                foreach (var format in new[] { ExportFormat.Excel, ExportFormat.Html, ExportFormat.Pdf })
                {
                    var result = await export.GenerateAsync(
                        document, format, Path.Combine(dir.FullName, $"{kind}.{format}"));
                    Assert.True(result.Success, $"{kind}/{format}: {result.ErrorMessage}");
                    Assert.True(new FileInfo(result.FilePath!).Length > 0);
                }
            }
            finally
            {
                try { dir.Delete(recursive: true); } catch { /* تنظيف اختبار */ }
            }
        }

        private static string ReadDocxDocumentXml(string path)
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry("word/document.xml");
            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        }
    }
}
