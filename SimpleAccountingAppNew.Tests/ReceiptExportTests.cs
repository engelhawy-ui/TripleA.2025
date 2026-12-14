using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إيصالات الاستلام/الدفع: تفقيط وحقول ومتبقٍّ وبيانات ناقصة مصرَّحة،
    /// على باني النواة نفسه دون قاعدة بيانات.
    /// </summary>
    public class ReceiptExportTests
    {
        private static ReceiptData ClientData(decimal amount = 5000m, decimal? remaining = 22350m)
            => new(ReceiptKind.ClientReceipt, "مكتب تجريبي", null, "REC-5",
                new DateTime(2026, 1, 20), "عميل تجريبي", "C-999", amount,
                "كاش", "كاش", "دفعة ثانية", null, remaining,
                "الرصيد المتبقي للعميل بعد هذه الحركة", new DateTime(2026, 12, 13, 20, 0, 0));

        private static string AllText(ReportDocument doc)
            => string.Join("\n", doc.Sections.SelectMany(s => s switch
            {
                SummarySection sum => sum.Metrics.Select(m => m.Label + " " + m.Value.FormatForDisplay()),
                TableSection table => table.Rows.Select(r =>
                    string.Join(" ", r.Cells.Select(c => c.FormatForDisplay()))),
                TextSection text => text.Paragraphs,
                _ => Enumerable.Empty<string>()
            }));

        [Fact]
        public void ClientReceipt_HasTitleAmountWordsAndRemaining()
        {
            var doc = ReceiptDocumentBuilder.Build(ClientData());
            var text = AllText(doc);
            Assert.Equal("إيصال استلام", doc.Header.Title);
            Assert.Contains("خمسة آلاف جنيه مصري فقط لا غير", text);
            Assert.Contains("5,000.00", text);
            Assert.Contains("REC-5", text);
            Assert.Contains("C-999", text);
            Assert.Contains("22,350.00", text);
            Assert.Contains("نسخة للعميل", string.Join(" ", doc.Header.AppliedFilters));
            Assert.Contains("توقيع المستلم", text);
            Assert.Empty(doc.Validate());
        }

        [Fact]
        public void SupplierPayment_HasTitleAndCopyLabel()
        {
            var doc = ReceiptDocumentBuilder.Build(new ReceiptData(
                ReceiptKind.SupplierPayment, "مكتب تجريبي", null, "PAY-9",
                new DateTime(2026, 1, 21), "مورد تجريبي", "SUP-3", 1250.50m,
                "بنك", "حساب بنكي", null, "فاتورة PI-42", 0m,
                "المتبقي للمورد بعد هذه الدفعة", DateTime.Now));
            var text = AllText(doc);
            Assert.Equal("إيصال دفع", doc.Header.Title);
            Assert.Contains("ألف ومائتان وخمسون جنيهًا مصريًا وخمسون قرشًا فقط لا غير", text);
            Assert.Contains("فاتورة PI-42", text);
            Assert.Contains("غير مسجل", text); // البيان ناقص فيُصرَّح
            Assert.Contains("نسخة للمورد", string.Join(" ", doc.Header.AppliedFilters));
            Assert.Contains("توقيع الدافع", text);
        }

        [Fact]
        public void RemainingNull_OmitsRemainingRow()
        {
            var doc = ReceiptDocumentBuilder.Build(ClientData(remaining: null));
            Assert.DoesNotContain("المتبقي للعميل بعد", AllText(doc));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-100)]
        public void NonPositiveAmount_Throws(decimal amount)
            => Assert.Throws<ArgumentOutOfRangeException>(
                () => ReceiptDocumentBuilder.Build(ClientData(amount)));

        [Fact]
        public void ReceiptPdfAndHtml_GenerateWithArabicText()
        {
            var doc = ReceiptDocumentBuilder.Build(ClientData());
            using var pdf = new MemoryStream();
            new PdfReportWriter().Write(doc, pdf);
            Assert.True(pdf.Length > 1000);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.ToArray(), 0, 4));

            using var receiptPdf = new MemoryStream();
            ReceiptPdfWriter.Write(ClientData(), receiptPdf);
            var reader = new iTextSharp.text.pdf.PdfReader(receiptPdf.ToArray());
            Assert.Equal(1, reader.NumberOfPages);
            var size = reader.GetPageSize(1);
            Assert.InRange(size.Width, 594, 596);   // A4
            Assert.InRange(size.Height, 841, 843);  // A4

            var html = new HtmlReportWriter().BuildHtml(doc);
            Assert.Contains("dir=\"rtl\"", html);
            Assert.Contains("إيصال استلام", html);
            Assert.Contains("خمسة آلاف", html);
        }
    }
}
