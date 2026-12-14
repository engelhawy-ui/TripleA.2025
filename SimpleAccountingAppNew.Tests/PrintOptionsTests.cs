using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خيارات الطباعة والتدرج الرمادي: تحقق نقي بلا طابعة، تحويل
    /// ألوان بالإضاءة، اختيار طابعة افتراضية، وإيصال/HTML رمادي
    /// وملون من بيانات تجريبية دون قاعدة بيانات.
    /// </summary>
    public class PrintOptionsTests
    {
        private static ReceiptData SupplierData()
            => new(ReceiptKind.SupplierPayment, "مكتب تجريبي", null, "PAY-9",
                new DateTime(2026, 1, 21), "مورد تجريبي", "SUP-3", 1250.50m,
                "بنك", "حساب بنكي", "دفعة مقابل فاتورة", "PI-42", 0m,
                "المتبقي للمورد بعد هذه الدفعة", new DateTime(2026, 12, 14, 16, 0, 0));

        // ---------- التحقق من الخيارات ----------

        [Fact]
        public void Defaults_ArePortraitA4OneCopyFitColor()
        {
            var options = new PrintJobOptions();
            Assert.Null(options.PrinterName);
            Assert.Equal(1, options.Copies);
            Assert.Equal(PrintOrientationChoice.Portrait, options.Orientation);
            Assert.Equal(PrintPaperChoice.A4, options.Paper);
            Assert.True(options.FitToPage);
            Assert.Equal(PrintColorMode.Color, options.ColorMode);
        }

        [Fact]
        public void Validate_WithoutPrinter_ReportsArabicError()
        {
            var errors = new PrintJobOptions().Validate();
            Assert.Contains(errors, e => e.Contains("طابعة"));
            Assert.False(new PrintJobOptions().IsValid);
        }

        [Fact]
        public void Validate_WithPrinterAndDefaults_IsValid()
        {
            var options = new PrintJobOptions { PrinterName = "طابعة المكتب" };
            Assert.Empty(options.Validate());
            Assert.True(options.IsValid);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(100)]
        public void Validate_CopiesOutOfRange_ReportsError(int copies)
        {
            var options = new PrintJobOptions
            {
                PrinterName = "طابعة المكتب",
                Copies = copies
            };
            Assert.Contains(options.Validate(), e => e.Contains("النسخ"));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(99)]
        public void Validate_CopiesAtBounds_IsValid(int copies)
        {
            var options = new PrintJobOptions
            {
                PrinterName = "طابعة المكتب",
                Copies = copies
            };
            Assert.Empty(options.Validate());
        }

        [Fact]
        public void Validate_UnknownEnumValues_ReportErrors()
        {
            var options = new PrintJobOptions
            {
                PrinterName = "طابعة المكتب",
                Orientation = (PrintOrientationChoice)99,
                Paper = (PrintPaperChoice)99,
                ColorMode = (PrintColorMode)99
            };
            Assert.Equal(3, options.Validate().Count);
        }

        // ---------- أبعاد الورق ----------

        [Fact]
        public void PaperSizes_PointsAndInches()
        {
            Assert.Equal(595.28, PrintPaperChoice.A4.WidthPoints(), 2);
            Assert.Equal(841.89, PrintPaperChoice.A4.HeightPoints(), 2);
            Assert.Equal(8.27, PrintPaperChoice.A4.WidthInches(), 2);
            Assert.Equal(11.69, PrintPaperChoice.A4.HeightInches(), 2);

            Assert.Equal(419.53, PrintPaperChoice.A5.WidthPoints(), 2);
            Assert.Equal(595.28, PrintPaperChoice.A5.HeightPoints(), 2);

            Assert.Equal(612, PrintPaperChoice.Letter.WidthPoints());
            Assert.Equal(792, PrintPaperChoice.Letter.HeightPoints());
            Assert.Equal(8.5, PrintPaperChoice.Letter.WidthInches());
            Assert.Equal(11, PrintPaperChoice.Letter.HeightInches());
        }

        [Fact]
        public void PaperSize_LandscapeSwapsDimensions()
        {
            var portrait = PrintPaperChoice.A4.SizePoints(PrintOrientationChoice.Portrait);
            var landscape = PrintPaperChoice.A4.SizePoints(PrintOrientationChoice.Landscape);
            Assert.Equal(portrait.WidthPoints, landscape.HeightPoints);
            Assert.Equal(portrait.HeightPoints, landscape.WidthPoints);

            var landscapeInches =
                PrintPaperChoice.Letter.SizeInches(PrintOrientationChoice.Landscape);
            Assert.Equal(11, landscapeInches.WidthInches);
            Assert.Equal(8.5, landscapeInches.HeightInches);
        }

        // ---------- التدرج الرمادي ----------

        [Theory]
        [InlineData("#FFFFFF", "#FFFFFF")] // الأبيض يبقى
        [InlineData("#000000", "#000000")] // الأسود يبقى
        [InlineData("#2C3E50", "#3B3B3B")] // كحلي الهوية
        [InlineData("#FF0000", "#4C4C4C")]
        [InlineData("#00FF00", "#969696")]
        [InlineData("#FFF", "#FFFFFF")]
        [InlineData("2c3e50", "#3B3B3B")]
        public void GrayscaleHex_ConvertsByLuminance(string input, string expected)
            => Assert.Equal(expected, PrintOptions.GrayscaleHex(input));

        [Fact]
        public void GrayscaleHex_ChannelsAreEqual()
        {
            var gray = PrintOptions.GrayscaleHex(ReportTheme.TotalFillHex);
            Assert.Equal(gray.Substring(1, 2), gray.Substring(3, 2));
            Assert.Equal(gray.Substring(3, 2), gray.Substring(5, 2));
        }

        [Theory]
        [InlineData("")]
        [InlineData("ليس لونًا")]
        [InlineData("#12345")]
        public void GrayscaleHex_Unparseable_ReturnedUnchanged(string input)
            => Assert.Equal(input, PrintOptions.GrayscaleHex(input));

        [Fact]
        public void ApplyColorMode_ColorKeepsHex()
        {
            Assert.Equal(ReportTheme.NavyHex,
                PrintOptions.ApplyColorMode(ReportTheme.NavyHex, PrintColorMode.Color));
            Assert.Equal("#3B3B3B",
                PrintOptions.ApplyColorMode(ReportTheme.NavyHex, PrintColorMode.Grayscale));
        }

        // ---------- اختيار الطابعة الافتراضية ----------

        [Fact]
        public void ChooseDefaultPrinter_PrefersSystemDefault()
        {
            var printers = new[] { "طابعة أولى", "طابعة ثانية" };
            Assert.Equal("طابعة ثانية",
                PrintOptions.ChooseDefaultPrinter(printers, "طابعة ثانية"));
            // مطابقة بلا حساسية لحالة الحروف، والاسم بصيغة القائمة.
            Assert.Equal("HP LaserJet",
                PrintOptions.ChooseDefaultPrinter(
                    new[] { "Canon", "HP LaserJet" }, "hp laserjet"));
        }

        [Fact]
        public void ChooseDefaultPrinter_FallsBackToFirst()
        {
            var printers = new[] { "طابعة أولى", "طابعة ثانية" };
            Assert.Equal("طابعة أولى",
                PrintOptions.ChooseDefaultPrinter(printers, "طابعة غير موجودة"));
            Assert.Equal("طابعة أولى",
                PrintOptions.ChooseDefaultPrinter(printers, null));
            Assert.Equal("طابعة ثانية",
                PrintOptions.ChooseDefaultPrinter(
                    new[] { "  ", "طابعة ثانية" }, null));
        }

        [Fact]
        public void ChooseDefaultPrinter_EmptyList_ReturnsNull()
        {
            Assert.Null(PrintOptions.ChooseDefaultPrinter(
                Array.Empty<string>(), "طابعة"));
            Assert.Null(PrintOptions.ChooseDefaultPrinter(
                new[] { " ", "" }, null));
        }

        // ---------- إخراج رمادي وملون ----------

        [Fact]
        public void ReceiptPdf_GrayscaleAndColor_BothPdfAndDiffer()
        {
            using var colorStream = new MemoryStream();
            ReceiptPdfWriter.Write(SupplierData(), colorStream);
            using var grayStream = new MemoryStream();
            ReceiptPdfWriter.Write(SupplierData(), grayStream, grayscale: true);

            var color = colorStream.ToArray();
            var gray = grayStream.ToArray();
            Assert.True(color.Length > 1000);
            Assert.True(gray.Length > 1000);
            Assert.Equal("%PDF", Encoding.ASCII.GetString(color, 0, 4));
            Assert.Equal("%PDF", Encoding.ASCII.GetString(gray, 0, 4));
            Assert.False(color.SequenceEqual(gray));
        }

        [Fact]
        public void PdfReportWriter_GrayscaleAndColor_Differ()
        {
            var document = ReceiptDocumentBuilder.Build(SupplierData());
            using var colorStream = new MemoryStream();
            new PdfReportWriter().Write(document, colorStream);
            using var grayStream = new MemoryStream();
            new PdfReportWriter(new PdfReportOptions { Grayscale = true })
                .Write(document, grayStream);

            Assert.Equal("%PDF",
                Encoding.ASCII.GetString(grayStream.ToArray(), 0, 4));
            Assert.False(colorStream.ToArray().SequenceEqual(grayStream.ToArray()));
        }

        [Fact]
        public void HtmlReportWriter_Grayscale_AddsFilterKeepsPrintColorAdjust()
        {
            var document = ReceiptDocumentBuilder.Build(SupplierData());

            var gray = new HtmlReportWriter(grayscale: true).BuildHtml(document);
            Assert.Contains("body { filter: grayscale(1); }", gray);
            Assert.Contains("print-color-adjust: exact", gray);

            var color = new HtmlReportWriter().BuildHtml(document);
            Assert.DoesNotContain("grayscale(1)", color);
            Assert.Contains("print-color-adjust: exact", color);
        }

        [Fact]
        public async Task ExportService_Grayscale_PassesToHtmlAndPdfWriters()
        {
            var directory = Path.Combine(Path.GetTempPath(),
                "triplea-printoptions-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var service = new ExportService(
                    auditSink: NullExportAuditSink.Instance,
                    officeContactProvider: () => (null, null),
                    grayscale: true);
                var document = ReceiptDocumentBuilder.Build(SupplierData());

                var htmlResult = await service.GenerateAsync(document,
                    ExportFormat.Html, Path.Combine(directory, "receipt.html"));
                Assert.True(htmlResult.Success, htmlResult.ErrorMessage);
                Assert.Contains("filter: grayscale(1)",
                    File.ReadAllText(htmlResult.FilePath!));

                var pdfResult = await service.GenerateAsync(document,
                    ExportFormat.Pdf, Path.Combine(directory, "receipt.pdf"));
                Assert.True(pdfResult.Success, pdfResult.ErrorMessage);
                var pdfBytes = File.ReadAllBytes(pdfResult.FilePath!);
                Assert.Equal("%PDF", Encoding.ASCII.GetString(pdfBytes, 0, 4));
            }
            finally
            {
                try { Directory.Delete(directory, recursive: true); }
                catch { /* تنظيف اختبار فقط */ }
            }
        }
    }
}
