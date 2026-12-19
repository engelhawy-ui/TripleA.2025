using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاحات مراجعة التصدير: جدول تسوية/إجمالي بلا صفوف بيانات
    /// لا يختفي، أرقام CSV السالبة تبقى أرقامًا، رأس Word يتكرر
    /// وترويسته تحمل التواصل والفترة، وتكرار طباعة Excel لأول
    /// رأس جدول في الورقة لا آخره. بيانات اصطناعية فقط.
    /// </summary>
    public class ExportReviewFixesTests
    {
        private const string EmptyText = "لا حركات في الفترة المختارة.";

        /// <summary>جدول فيه رصيد افتتاحي (تسوية) وإجمالي، بلا أي صف بيانات.</summary>
        private static ReportDocument ReconOnlyDocument()
        {
            var doc = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = "مكتب تجريبي",
                    Title = "كشف حساب تجريبي",
                    EntityName = "جهة تجريبية",
                    PeriodText = "01/01/2026 - 31/01/2026",
                    OfficeWhatsApp = "01000000000",
                    IssuedAt = new DateTime(2026, 1, 31, 10, 30, 0)
                }
            };
            doc.Sections.Add(new TableSection
            {
                Title = "حركات الفترة",
                EmptyText = EmptyText,
                Columns = new List<ReportColumn>
                {
                    new("desc", "البيان", ReportValueKind.Text, 34),
                    new("amount", "المبلغ", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true)
                },
                Rows = new List<ReportRow>
                {
                    ReportRow.Reconciliation(
                        ReportValue.FromText("رصيد افتتاحي مرحّل"),
                        ReportValue.FromMoney(5000m)),
                    ReportRow.Total(
                        ReportValue.FromText("الإجمالي المستحق"),
                        ReportValue.FromMoney(5000m))
                }
            });
            return doc;
        }

        private static byte[] Generate(IReportWriter writer, ReportDocument doc)
        {
            using var stream = new MemoryStream();
            writer.Write(doc, stream);
            return stream.ToArray();
        }

        private static string DocxDocumentXml(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var entry = archive.GetEntry("word/document.xml");
            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        }

        [Fact]
        public void ReconAndTotalWithoutDataRows_SurviveInHtmlCsvExcelWord()
        {
            var doc = ReconOnlyDocument();

            var html = new HtmlReportWriter().BuildHtml(doc);
            Assert.Contains("رصيد افتتاحي مرحّل", html);
            Assert.Contains("الإجمالي المستحق", html);
            Assert.Contains("5,000.00", html);
            Assert.DoesNotContain(EmptyText, html);

            var csv = Encoding.UTF8.GetString(Generate(new CsvReportWriter(), doc));
            Assert.Contains("رصيد افتتاحي مرحّل", csv);
            Assert.Contains("الإجمالي المستحق", csv);
            Assert.Contains("5000.00", csv);
            Assert.DoesNotContain(EmptyText, csv);

            using (var stream = new MemoryStream(Generate(new ExcelReportWriter(), doc)))
            using (var workbook = new XLWorkbook(stream))
            {
                var cells = workbook.Worksheets.SelectMany(ws => ws.CellsUsed()).ToList();
                Assert.Contains(cells, c => c.GetString().Contains("رصيد افتتاحي مرحّل"));
                Assert.Contains(cells, c => c.GetString().Contains("الإجمالي المستحق"));
                Assert.Contains(cells, c => c.DataType == XLDataType.Number
                    && Math.Abs(c.GetDouble() - 5000d) < 0.001);
                Assert.DoesNotContain(cells, c => c.GetString().Contains(EmptyText));
            }

            var wordXml = DocxDocumentXml(Generate(new SiteWordReportWriter(), doc));
            Assert.Contains("رصيد افتتاحي مرحّل", wordXml);
            Assert.Contains("الإجمالي المستحق", wordXml);
            Assert.DoesNotContain(EmptyText, wordXml);
        }

        [Fact]
        public void ReconAndTotalWithoutDataRows_PdfDrawsTableNotEmptyText()
        {
            // لا مستخرج نص عربي في iTextSharp LGPL (الحروف بمعرفات
            // الخط)، فنقارن عمليات رسم النص Tj بمستند جدول فارغ
            // فعلًا بنفس الترويسة: الجدول المرسوم (رأس + تسوية +
            // إجمالي) يرسم نصوصًا أكثر من فقرة «لا توجد بيانات».
            var recon = Generate(new PdfReportWriter(), ReconOnlyDocument());
            Assert.Equal("%PDF", Encoding.ASCII.GetString(recon, 0, 4));

            var emptyDoc = ReconOnlyDocument();
            ((TableSection)emptyDoc.Sections[0]).Rows.Clear();
            var empty = Generate(new PdfReportWriter(), emptyDoc);

            Assert.True(CountTextDrawOps(recon) > CountTextDrawOps(empty),
                "PDF التسوية/الإجمالي لم يرسم نصوصًا أكثر من PDF الجدول الفارغ");
        }

        private static int CountTextDrawOps(byte[] pdf)
        {
            using var reader = new iTextSharp.text.pdf.PdfReader(pdf);
            var content = string.Join("\n", Enumerable.Range(1, reader.NumberOfPages)
                .Select(p => Encoding.Latin1.GetString(reader.GetPageContent(p))));
            return content.Split("Tj").Length - 1;
        }

        [Theory]
        [InlineData("-1500.00", "-1500.00")]       // رقم سالب كامل: يبقى رقمًا
        [InlineData("-12.50%", "-12.50%")]         // نسبة سالبة كاملة
        [InlineData("-0.00", "-0.00")]
        [InlineData("-1,234.56", "\"-1,234.56\"")] // فواصل آلاف: quoting فقط
        [InlineData("-2+3", "'-2+3")]              // تعبير: يبقى محميًا
        [InlineData("-abc", "'-abc")]
        [InlineData("-5%%", "'-5%%")]
        [InlineData("=SUM(A1:A2)", "'=SUM(A1:A2)")]
        [InlineData("+2+3", "'+2+3")]
        [InlineData("@cmd", "'@cmd")]
        public void CsvEscapeCell_NegativeNumbersPassFormulaInjectionStaysBlocked(
            string cell, string expected)
            => Assert.Equal(expected, CsvReportWriter.EscapeCell(cell));

        [Fact]
        public void Csv_NegativeMoneyAndPercentMetricsStayNumeric()
        {
            var doc = ReconOnlyDocument();
            doc.Sections.Insert(0, new SummarySection
            {
                Title = "ملخص",
                Metrics = new List<SummaryMetric>
                {
                    new("رصيد سالب", ReportValue.FromMoney(-1500m)),
                    new("نسبة سالبة", ReportValue.FromPercent(-0.125m))
                }
            });

            var csv = Encoding.UTF8.GetString(Generate(new CsvReportWriter(), doc));
            Assert.Contains(",-1500.00", csv);
            Assert.Contains(",-12.50%", csv);
            Assert.DoesNotContain("'-1500", csv);
            Assert.DoesNotContain("'-12.50", csv);
        }

        [Fact]
        public void Word_HeaderCarriesContactAndPeriodAndTableHeaderRepeats()
        {
            var xml = DocxDocumentXml(
                Generate(new SiteWordReportWriter(), ReconOnlyDocument()));
            Assert.Contains("واتساب: 01000000000", xml);
            Assert.Contains("الفترة: 01/01/2026 - 31/01/2026", xml);
            // صف رأس الجدول موسوم للتكرار أعلى كل صفحة.
            Assert.Contains("tblHeader", xml);
        }

        [Fact]
        public void Word_ContactLineAlreadyInFiltersIsNotDuplicated()
        {
            var doc = ReconOnlyDocument();
            doc.Header.AppliedFilters.Add(doc.Header.OfficeContactLine!);

            var xml = DocxDocumentXml(Generate(new SiteWordReportWriter(), doc));
            var occurrences = xml.Split("واتساب: 01000000000").Length - 1;
            Assert.Equal(1, occurrences);
        }

        [Fact]
        public void Excel_RepeatRowsAtTopIsFirstTableHeaderNotLast()
        {
            var doc = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = "مكتب تجريبي",
                    Title = "جدولان مكدسان",
                    IssuedAt = new DateTime(2026, 1, 31, 10, 30, 0)
                }
            };
            foreach (var name in new[] { "الأول", "الثاني" })
            {
                doc.Sections.Add(new TableSection
                {
                    Title = $"جدول {name}",
                    SheetName = "ورقة واحدة",
                    Columns = new List<ReportColumn>
                    {
                        new("desc", $"بيان {name}", ReportValueKind.Text, 30),
                        new("amount", "المبلغ", ReportValueKind.Money, 16,
                            isSummable: true)
                    },
                    Rows = new List<ReportRow>
                    {
                        ReportRow.Data(ReportValue.FromText($"بند {name}"),
                            ReportValue.FromMoney(100m))
                    }
                });
            }

            using var stream = new MemoryStream(Generate(new ExcelReportWriter(), doc));
            using var workbook = new XLWorkbook(stream);
            var sheet = workbook.Worksheet("ورقة واحدة");
            var firstHeaderRow = sheet.CellsUsed()
                .First(c => c.GetString() == "بيان الأول").Address.RowNumber;
            var secondHeaderRow = sheet.CellsUsed()
                .First(c => c.GetString() == "بيان الثاني").Address.RowNumber;
            Assert.True(secondHeaderRow > firstHeaderRow);
            Assert.Equal(firstHeaderRow, sheet.PageSetup.FirstRowToRepeatAtTop);
            Assert.Equal(firstHeaderRow, sheet.PageSetup.LastRowToRepeatAtTop);
        }
    }
}
