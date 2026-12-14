using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 5: حقلا واتساب وموقع المكتب في الإعدادات الموحدة — فارغان
    /// افتراضيًا بلا قيمة مخترعة، يظهران في الإيصال وترويسات مخرجات
    /// النواة عند وجود قيمة فقط، وغيابهما من ملف قديم لا يكسر الترحيل.
    /// كل القيم هنا اصطناعية صراحة.
    /// </summary>
    public class OfficeContactSettingsTests : IDisposable
    {
        private const string FakeWhatsApp = "00000000000";
        private const string FakeWebsite = "https://example.invalid/office";

        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), "triplea-office-contact-" + Guid.NewGuid().ToString("N"));

        public OfficeContactSettingsTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private string Canonical => Path.Combine(_dir, "appsettings.json");
        private string Legacy => Path.Combine(_dir, "settings.json");

        // ---------- الإعدادات والترحيل ----------

        [Fact]
        public void Defaults_AreEmpty_NotInvented()
        {
            var settings = new AppSettings();
            Assert.Equal(string.Empty, settings.OfficeWhatsApp);
            Assert.Equal(string.Empty, settings.OfficeWebsite);
        }

        [Fact]
        public void OldFilesWithoutFields_LoadAsEmpty()
        {
            // ملف معتمد قديم لا يعرف الحقلين أصلًا
            File.WriteAllText(Canonical, "{\"CompanyName\":\"مكتب قديم\"}");
            var loaded = UnifiedSettingsStore.LoadFrom(Canonical, Legacy);
            Assert.Equal(string.Empty, loaded.OfficeWhatsApp);
            Assert.Equal(string.Empty, loaded.OfficeWebsite);

            // وملف قديم وحده بلا الحقلين: الترحيل لا يكسر شيئًا
            File.Delete(Canonical);
            File.WriteAllText(Legacy, "{\"CompanyName\":\"مكتب أقدم\"}");
            loaded = UnifiedSettingsStore.LoadFrom(Canonical, Legacy);
            Assert.Equal(string.Empty, loaded.OfficeWhatsApp);
            Assert.Equal(string.Empty, loaded.OfficeWebsite);
        }

        [Fact]
        public void LegacyFields_Migrate_CanonicalPresentWins()
        {
            File.WriteAllText(Legacy,
                "{\"OfficeWhatsApp\":\"" + FakeWhatsApp + "\",\"OfficeWebsite\":\"" + FakeWebsite + "\"}");
            var loaded = UnifiedSettingsStore.LoadFrom(Canonical, Legacy);
            Assert.Equal(FakeWhatsApp, loaded.OfficeWhatsApp);
            Assert.Equal(FakeWebsite, loaded.OfficeWebsite);

            // الحاضر في المعتمد (حتى لو فارغًا بقرار المستخدم) يفوز
            File.WriteAllText(Canonical, "{\"OfficeWhatsApp\":\"\"}");
            loaded = UnifiedSettingsStore.LoadFrom(Canonical, Legacy);
            Assert.Equal(string.Empty, loaded.OfficeWhatsApp);
            Assert.Equal(FakeWebsite, loaded.OfficeWebsite); // الغائب يُرحَّل
        }

        [Fact]
        public void SaveLoad_RoundTrip_PreservesFields()
        {
            var settings = new AppSettings
            {
                OfficeWhatsApp = FakeWhatsApp,
                OfficeWebsite = FakeWebsite
            };
            UnifiedSettingsStore.SaveTo(settings, Canonical);

            var loaded = UnifiedSettingsStore.LoadFrom(Canonical, Legacy);
            Assert.Equal(FakeWhatsApp, loaded.OfficeWhatsApp);
            Assert.Equal(FakeWebsite, loaded.OfficeWebsite);
        }

        // ---------- سطر التواصل في الترويسة ----------

        [Theory]
        [InlineData(null, null, null)]
        [InlineData("", "  ", null)]
        [InlineData(FakeWhatsApp, null, "واتساب: " + FakeWhatsApp)]
        [InlineData(null, FakeWebsite, "الموقع: " + FakeWebsite)]
        [InlineData(" " + FakeWhatsApp + " ", FakeWebsite,
            "واتساب: " + FakeWhatsApp + " — الموقع: " + FakeWebsite)]
        public void ContactLine_OnlyPresentParts(string? whatsApp, string? website, string? expected)
        {
            var header = new ReportHeader { OfficeWhatsApp = whatsApp, OfficeWebsite = website };
            Assert.Equal(expected, header.OfficeContactLine);
        }

        private static ReportDocument SampleDocument(string? whatsApp = null, string? website = null)
            => new()
            {
                Header = new ReportHeader
                {
                    OfficeName = "مكتب تجريبي",
                    ReportType = "كشف_تجريبي",
                    Title = "كشف تجريبي",
                    OfficeWhatsApp = whatsApp,
                    OfficeWebsite = website,
                    IssuedAt = new DateTime(2026, 12, 13, 20, 0, 0)
                },
                Sections = new List<ReportSection>
                {
                    new TableSection
                    {
                        Title = "بيانات",
                        Columns = new List<ReportColumn> { new("a", "البند") },
                        Rows = new List<ReportRow> { ReportRow.Data(ReportValue.FromText("قيمة")) }
                    }
                }
            };

        [Fact]
        public void Writers_ShowContactOnlyWhenSet()
        {
            var withContact = SampleDocument(FakeWhatsApp, FakeWebsite);
            var without = SampleDocument();

            string htmlWith = new HtmlReportWriter().BuildHtml(withContact);
            Assert.Contains("واتساب: " + FakeWhatsApp, htmlWith);
            Assert.Contains("الموقع: " + FakeWebsite, htmlWith);
            string htmlWithout = new HtmlReportWriter().BuildHtml(without);
            Assert.DoesNotContain("واتساب:", htmlWithout);
            Assert.DoesNotContain("الموقع:", htmlWithout);

            Assert.Contains(FakeWhatsApp, CsvText(withContact));
            Assert.DoesNotContain("واتساب:", CsvText(without));

            Assert.Contains(FakeWebsite, ExcelText(withContact));
            Assert.DoesNotContain("واتساب:", ExcelText(without));

            // PDF يتولد سليمًا بالحقلين وبدونهما (استخراج النص غير متاح)
            foreach (var doc in new[] { withContact, without })
            {
                using var pdf = new MemoryStream();
                new PdfReportWriter().Write(doc, pdf);
                Assert.True(pdf.Length > 1000);
            }
        }

        private static string CsvText(ReportDocument doc)
        {
            using var stream = new MemoryStream();
            new CsvReportWriter().Write(doc, stream);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static string ExcelText(ReportDocument doc)
        {
            using var stream = new MemoryStream();
            new ExcelReportWriter().Write(doc, stream);
            stream.Position = 0;
            using var workbook = new XLWorkbook(stream);
            return string.Join("\n", workbook.Worksheets
                .SelectMany(ws => ws.CellsUsed())
                .Select(c => c.GetString()));
        }

        // ---------- الإثراء المركزي في ExportService ----------

        [Fact]
        public async Task Generate_EnrichesFromProvider_EmptyStaysAbsent()
        {
            var service = new ExportService(
                auditSink: NullExportAuditSink.Instance,
                officeContactProvider: () => (FakeWhatsApp, FakeWebsite));
            string path = Path.Combine(_dir, "enriched.html");
            var result = await service.GenerateAsync(SampleDocument(), ExportFormat.Html, path);
            Assert.True(result.Success, result.ErrorMessage);
            string html = await File.ReadAllTextAsync(result.FilePath!);
            Assert.Contains("واتساب: " + FakeWhatsApp, html);
            Assert.Contains("الموقع: " + FakeWebsite, html);

            var emptyService = new ExportService(
                auditSink: NullExportAuditSink.Instance,
                officeContactProvider: () => (string.Empty, "  "));
            string emptyPath = Path.Combine(_dir, "empty.html");
            result = await emptyService.GenerateAsync(SampleDocument(), ExportFormat.Html, emptyPath);
            Assert.True(result.Success, result.ErrorMessage);
            html = await File.ReadAllTextAsync(result.FilePath!);
            Assert.DoesNotContain("واتساب:", html);
            Assert.DoesNotContain("الموقع:", html);
        }

        [Fact]
        public async Task Generate_BuilderExplicitContact_NotOverwrittenOrDuplicated()
        {
            var service = new ExportService(
                auditSink: NullExportAuditSink.Instance,
                officeContactProvider: () => ("11111111111", "https://other.invalid"));

            // الباني عبّأ الترويسة صراحة: قيمته تفوز
            var explicitDoc = SampleDocument(FakeWhatsApp, FakeWebsite);
            var result = await service.GenerateAsync(
                explicitDoc, ExportFormat.Html, Path.Combine(_dir, "explicit.html"));
            string html = await File.ReadAllTextAsync(result.FilePath!);
            Assert.Contains(FakeWhatsApp, html);
            Assert.DoesNotContain("11111111111", html);

            // الباني وضع التواصل في أسطر الترويسة (كالإيصال): لا تكرار
            var receiptLike = SampleDocument();
            receiptLike.Header.AppliedFilters.Add(
                "هاتف: 222 — واتساب: " + FakeWhatsApp);
            receiptLike.Header.AppliedFilters.Add("الموقع: " + FakeWebsite);
            result = await service.GenerateAsync(
                receiptLike, ExportFormat.Html, Path.Combine(_dir, "receipt-like.html"));
            html = await File.ReadAllTextAsync(result.FilePath!);
            Assert.Equal(1, CountOccurrences(html, "واتساب:"));
            Assert.Equal(1, CountOccurrences(html, "الموقع:"));
            Assert.DoesNotContain("11111111111", html);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0, index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }

        // ---------- الإيصال ----------

        private static ReceiptData SampleReceipt()
            => new(ReceiptKind.ClientReceipt, "مكتب تجريبي", null, "REC-1",
                new DateTime(2026, 12, 13), "عميل تجريبي", "C-1", 1000m,
                "كاش", "كاش", "دفعة", null, null, null,
                new DateTime(2026, 12, 13, 20, 0, 0));

        [Fact]
        public void Receipt_ContactFromSettings_OnlyWhenSet()
        {
            var enriched = ReceiptPrintHelper.WithOfficeContact(
                SampleReceipt(), " " + FakeWhatsApp + " ", FakeWebsite);
            var doc = ReceiptDocumentBuilder.Build(enriched);
            string filters = string.Join("\n", doc.Header.AppliedFilters);
            Assert.Contains("واتساب: " + FakeWhatsApp, filters);
            Assert.Contains("الموقع: " + FakeWebsite, filters);

            // فارغ في الإعدادات: لا سطر تواصل، والشكل المعتمد كما هو
            var plain = ReceiptPrintHelper.WithOfficeContact(SampleReceipt(), "", null);
            filters = string.Join("\n",
                ReceiptDocumentBuilder.Build(plain).Header.AppliedFilters);
            Assert.DoesNotContain("واتساب:", filters);
            Assert.DoesNotContain("الموقع:", filters);

            // قيمة صريحة من المستدعي لا تُستبدل
            var explicitData = SampleReceipt() with { OfficeWhatsApp = FakeWhatsApp };
            var kept = ReceiptPrintHelper.WithOfficeContact(explicitData, "111", null);
            Assert.Equal(FakeWhatsApp, kept.OfficeWhatsApp);
        }

        [Fact]
        public void ReceiptPdf_WithContact_StillOneA4Page()
        {
            var data = ReceiptPrintHelper.WithOfficeContact(
                SampleReceipt(), FakeWhatsApp, FakeWebsite);
            using var stream = new MemoryStream();
            ReceiptPdfWriter.Write(data, stream);
            var reader = new iTextSharp.text.pdf.PdfReader(stream.ToArray());
            Assert.Equal(1, reader.NumberOfPages);
            var size = reader.GetPageSize(1);
            Assert.InRange(size.Width, 594, 596);
            Assert.InRange(size.Height, 841, 843);
        }
    }
}
