using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات تصدير المساعد الذكي (مرحلة 3) على بيانات اصطناعية فقط:
    /// جدول النتائج داخل تصدير المحادثة، القيم مكتوبة النوع، تنبيه
    /// الاقتطاع، escaping، صحة الامتداد، وبقاء الجدول بعد الحفظ/إعادة الفتح.
    /// </summary>
    public class AIChatExportTests
    {
        private static readonly DateTime IssuedAt = new(2026, 1, 31, 10, 30, 0);

        /// <summary>جدول كما يبنيه المساعد فعليًا: أعمدة نصية وقيم منسقة وNULL حرفية.</summary>
        private static DataTable AssistantStyleTable()
        {
            var table = new DataTable();
            table.Columns.Add("العميل");
            table.Columns.Add("الرصيد");
            table.Columns.Add("التاريخ");
            table.Columns.Add("الكود");
            table.Columns.Add("ملاحظة");
            table.Rows.Add("عميل <script>alert(1)</script>", "1,234.50 ج.م",
                "2026-01-05", "01001234567", "=SUM(A1:A2)");
            table.Rows.Add("عميل ثانٍ", "NULL", "2026-02-01", "01009876543", "@cmd");
            table.Rows.Add("عميل ثالث", "-250.00 ج.م", "NULL", "01112223334", "عادية");
            return table;
        }

        private static List<ChatEntry> SampleEntries()
        {
            var table = AssistantStyleTable();
            return new List<ChatEntry>
            {
                new()
                {
                    IsUser = true,
                    Text = "ما أرصدة العملاء؟ <b>سؤال</b>",
                    Time = new DateTime(2026, 1, 31, 10, 0, 0)
                },
                new()
                {
                    IsUser = false,
                    Text = "إليك الأرصدة الحالية.",
                    Time = new DateTime(2026, 1, 31, 10, 1, 0),
                    Table = table,
                    TableData = AIChatExportBuilder.CaptureTable(table, "إليك الأرصدة الحالية."),
                    Sql = "SELECT OwnerName FROM Clients -- <script>"
                }
            };
        }

        private static byte[] Generate(IReportWriter writer, ReportDocument doc)
        {
            using var stream = new MemoryStream();
            writer.Write(doc, stream);
            return stream.ToArray();
        }

        [Fact]
        public void Capture_RestoresTypedValues_NullBecomesEmpty_PhoneStaysText()
        {
            var data = AIChatExportBuilder.CaptureTable(AssistantStyleTable())!;

            Assert.Equal(nameof(ReportValueKind.Money), data.Rows[0][1].Kind);
            Assert.Equal(1234.50m, data.Rows[0][1].Number);
            Assert.Equal(nameof(ReportValueKind.Empty), data.Rows[1][1].Kind); // NULL لا نص
            Assert.Equal(-250m, data.Rows[2][1].Number);

            Assert.Equal(nameof(ReportValueKind.Date), data.Rows[0][2].Kind);
            Assert.Equal(new DateTime(2026, 1, 5), data.Rows[0][2].Date);
            Assert.Equal(nameof(ReportValueKind.Empty), data.Rows[2][2].Kind);

            // صفر بادئ = كود/هاتف يبقى نصًا كما هو لا رقمًا يفقد صفره
            Assert.Equal(nameof(ReportValueKind.Text), data.Rows[0][3].Kind);
            Assert.Equal("01001234567", data.Rows[0][3].Text);

            // نص يبدأ بعلامة صيغة يبقى نصًا حرفيًا في الالتقاط
            Assert.Equal(nameof(ReportValueKind.Text), data.Rows[0][4].Kind);
            Assert.Equal("=SUM(A1:A2)", data.Rows[0][4].Text);
        }

        [Fact]
        public void Capture_TypedDataTable_KeepsRealTypes()
        {
            var table = new DataTable();
            table.Columns.Add("المبلغ", typeof(decimal));
            table.Columns.Add("التاريخ", typeof(DateTime));
            table.Columns.Add("العدد", typeof(int));
            table.Rows.Add(9876.54m, new DateTime(2026, 3, 2), 7);
            table.Rows.Add(DBNull.Value, DBNull.Value, DBNull.Value);

            var data = AIChatExportBuilder.CaptureTable(table)!;
            Assert.Equal(9876.54m, data.Rows[0][0].Number);
            Assert.Equal(new DateTime(2026, 3, 2), data.Rows[0][1].Date);
            Assert.Equal(7m, data.Rows[0][2].Number);
            Assert.All(data.Rows[1], cell =>
                Assert.Equal(nameof(ReportValueKind.Empty), cell.Kind));
        }

        [Fact]
        public void Capture_AssistantDateFormats_DdMmYyyyAndIso_BothTypedDates()
        {
            // العرض الموحد yyyy-MM-dd لا يلغي قبول صيغة dd/MM/yyyy من
            // المساعد: حذفها من صيغ التحليل كان يحوّل التاريخ إلى نص
            // فيفقد نوعه في Excel والفرز.
            var table = new DataTable();
            table.Columns.Add("التاريخ");
            table.Rows.Add("05/01/2026");
            table.Rows.Add("2026-02-01");
            table.Rows.Add("05/01/2026 10:30:00");

            var data = AIChatExportBuilder.CaptureTable(table)!;
            Assert.All(data.Rows, row =>
                Assert.Equal(nameof(ReportValueKind.Date), row[0].Kind));
            Assert.Equal(new DateTime(2026, 1, 5), data.Rows[0][0].Date);
            Assert.Equal(new DateTime(2026, 2, 1), data.Rows[1][0].Date);
            Assert.Equal(new DateTime(2026, 1, 5, 10, 30, 0), data.Rows[2][0].Date);
        }

        [Fact]
        public void ChatHtml_IncludesFullResultTable_Escaped_NoLiteralNull()
        {
            var doc = AIChatExportBuilder.BuildChatDocument(
                SampleEntries(), "مكتب تجريبي", null, IssuedAt);
            var html = new HtmlReportWriter().BuildHtml(doc);

            // الجدول كامل داخل المحادثة: أعمدة وصفوف وقيم
            Assert.Contains("جدول النتائج (3 صف)", html);
            Assert.Contains("العميل", html);
            Assert.Contains("1,234.50", html);
            // العرض الموحد yyyy-MM-dd منذ v02.16.02 (قصدًا، CHANGELOG)
            Assert.Contains("2026-01-05", html);
            Assert.Contains("عميل ثانٍ", html);
            Assert.Contains("01001234567", html);

            // escaping كامل: نص الرسالة والخلية والاستعلام
            Assert.Contains("&lt;script&gt;", html);
            Assert.DoesNotContain("<script>alert", html);
            Assert.DoesNotContain("<b>سؤال</b>", html);

            // NULL لا تظهر حرفية في أي مكان
            Assert.DoesNotContain("NULL", html);
        }

        [Fact]
        public void ChatPdf_ValidBytes_AndDocumentCarriesTableSection()
        {
            var doc = AIChatExportBuilder.BuildChatDocument(
                SampleEntries(), "مكتب تجريبي", null, IssuedAt);

            // بنية المستند تحمل الجدول نفسه الذي يرسمه كاتب PDF
            var table = doc.Sections.OfType<GroupSection>()
                .SelectMany(g => g.Children).OfType<TableSection>().Single();
            Assert.Equal(3, table.Rows.Count(r => r.Kind == ReportRowKind.Data));
            Assert.Equal(5, table.Columns.Count);

            var bytes = Generate(new PdfReportWriter(), doc);
            Assert.True(bytes.Length > 1000, $"PDF صغير جدًا: {bytes.Length} بايت");
            Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
            using var reader = new iTextSharp.text.pdf.PdfReader(bytes);
            Assert.True(reader.NumberOfPages >= 1);
        }

        [Fact]
        public void TableExcel_TypedCells_FormulaTextIsNotFormula_NullBlank()
        {
            var data = AIChatExportBuilder.CaptureTable(AssistantStyleTable())!;
            var doc = AIChatExportBuilder.BuildTableDocument(data, "مكتب تجريبي", null, IssuedAt);
            var bytes = Generate(new ExcelReportWriter(), doc);

            using var workbook = new XLWorkbook(new MemoryStream(bytes));
            var sheet = workbook.Worksheets.Single();
            var cells = sheet.CellsUsed().ToList();

            // مبلغ وتاريخ حقيقيان لا نصان
            Assert.Contains(cells, c => c.DataType == XLDataType.Number
                && Math.Abs(c.GetDouble() - 1234.50d) < 0.001);
            Assert.Contains(cells, c => c.DataType == XLDataType.DateTime
                && c.GetDateTime() == new DateTime(2026, 1, 5));
            // الهاتف نص بصفره البادئ
            Assert.Contains(cells, c => c.DataType == XLDataType.Text
                && c.GetString() == "01001234567");
            // حقن صيغة معالَج: نص حرفي بلا صيغة حية
            var formulaLike = cells.Single(c => c.GetString() == "=SUM(A1:A2)");
            Assert.False(formulaLike.HasFormula);
            Assert.Equal(XLDataType.Text, formulaLike.DataType);
            // NULL لا تظهر حرفية
            Assert.DoesNotContain(cells, c => c.GetString() == "NULL");
        }

        [Fact]
        public void TableCsv_FormulaInjectionNeutralized_RawTypedValues()
        {
            var data = AIChatExportBuilder.CaptureTable(AssistantStyleTable())!;
            var doc = AIChatExportBuilder.BuildTableDocument(data, "مكتب تجريبي", null, IssuedAt);
            var csv = Encoding.UTF8.GetString(Generate(new CsvReportWriter(), doc));

            Assert.Contains("'=SUM(A1:A2)", csv);
            Assert.Contains("'@cmd", csv);
            Assert.Contains("1234.50", csv);      // مبلغ خام بلا فواصل آلاف
            Assert.DoesNotContain("NULL", csv);
        }

        [Fact]
        public void Truncation_KnownTotal_WarnsInsideHtmlAndExcelWithCounts()
        {
            var data = AIChatExportBuilder.CaptureTable(
                AssistantStyleTable(), totalRows: 250)!;
            Assert.True(data.Truncated);
            var warning = AIChatExportBuilder.TruncationWarning(data);
            Assert.Contains("3", warning);
            Assert.Contains("250", warning);

            var doc = AIChatExportBuilder.BuildTableDocument(data, "مكتب تجريبي", null, IssuedAt);
            var html = new HtmlReportWriter().BuildHtml(doc);
            Assert.Contains("تنبيه اقتطاع", html);
            Assert.Contains("250", html);

            var bytes = Generate(new ExcelReportWriter(), doc);
            using var workbook = new XLWorkbook(new MemoryStream(bytes));
            var allText = string.Join("|", workbook.Worksheets
                .SelectMany(ws => ws.CellsUsed()).Select(c => c.GetString()));
            Assert.Contains("تنبيه اقتطاع", allText);
            Assert.Contains("250", allText);
        }

        [Fact]
        public void Truncation_AtAssistantRowCap_WarnsPossiblyTruncated_BelowCapSilent()
        {
            var atCap = new DataTable();
            atCap.Columns.Add("البيان");
            for (var i = 1; i <= AIChatExportBuilder.ResultRowCap; i++)
                atCap.Rows.Add($"صف {i}");
            var capped = AIChatExportBuilder.CaptureTable(atCap)!;
            var warning = AIChatExportBuilder.TruncationWarning(capped);
            Assert.NotNull(warning);
            Assert.Contains("100", warning);
            Assert.Contains("قد يكون مقتطعًا", warning);

            // علامة الاقتطاع في نص الإجابة = اقتطاع مؤكد حتى دون بلوغ الحد
            var marked = AIChatExportBuilder.CaptureTable(
                AssistantStyleTable(), "النتيجة:\n... (تم اقتطاع باقي النتائج)")!;
            Assert.True(marked.Truncated);
            Assert.Contains("مقتطعة", AIChatExportBuilder.TruncationWarning(marked));

            var small = AIChatExportBuilder.CaptureTable(AssistantStyleTable())!;
            Assert.Null(AIChatExportBuilder.TruncationWarning(small));
        }

        [Fact]
        public void Persistence_TableSurvivesJsonRoundTrip_AndRestoresForExport()
        {
            var entry = SampleEntries()[1];
            var json = JsonSerializer.Serialize(new List<ChatEntry> { entry });
            Assert.Contains("TableData", json); // النسخة القابلة للحفظ موجودة فعلًا

            var loaded = JsonSerializer.Deserialize<List<ChatEntry>>(json)!.Single();
            Assert.Null(loaded.Table);          // DataTable نفسها لا تُحفظ
            Assert.NotNull(loaded.TableData);   // لكن الجدول لا يضيع

            var restored = AIChatExportBuilder.RestoreTable(loaded.TableData)!;
            Assert.Equal(3, restored.Rows.Count);
            Assert.Equal(DBNull.Value, restored.Rows[1][1]); // NULL فارغة في العرض

            var doc = AIChatExportBuilder.BuildChatDocument(
                new List<ChatEntry> { loaded }, "مكتب تجريبي", null, IssuedAt);
            var html = new HtmlReportWriter().BuildHtml(doc);
            Assert.Contains("جدول النتائج (3 صف)", html);
            Assert.Contains("1,234.50", html);
        }

        [Fact]
        public void Persistence_OldJsonWithoutTableData_StillLoads()
        {
            const string oldJson = "[{\"IsUser\":false,\"Text\":\"إجابة قديمة\"," +
                "\"Time\":\"2026-01-01T10:00:00\",\"Sql\":null}]";
            var loaded = JsonSerializer.Deserialize<List<ChatEntry>>(oldJson)!.Single();
            Assert.Equal("إجابة قديمة", loaded.Text);
            Assert.Null(loaded.TableData);
        }

        [Fact]
        public void EmptyResultTable_StillExportedWithExplicitEmptyText()
        {
            var table = new DataTable();
            table.Columns.Add("العميل");
            table.Columns.Add("الرصيد");
            var entry = new ChatEntry
            {
                IsUser = false,
                Text = "لا توجد نتائج مطابقة.",
                Time = IssuedAt,
                Table = table,
                TableData = AIChatExportBuilder.CaptureTable(table)
            };
            var doc = AIChatExportBuilder.BuildChatDocument(
                new List<ChatEntry> { entry }, "مكتب تجريبي", null, IssuedAt);
            var html = new HtmlReportWriter().BuildHtml(doc);
            Assert.Contains("جدول النتائج (0 صف)", html);
            Assert.Contains("لا توجد صفوف في جدول النتائج", html);
        }

        [Theory]
        [InlineData("محادثة.txt", 1, "Txt", "محادثة.txt")]   // امتداد مكتوب يغلب الفلتر
        [InlineData("محادثة.html", 3, "Html", "محادثة.html")]
        [InlineData("محادثة.htm", 2, "Html", "محادثة.html")] // توحيد الامتداد
        [InlineData("محادثة.xlsx", 2, "Pdf", "محادثة.pdf")]  // لا امتداد كاذب
        [InlineData("محادثة", 3, "Txt", "محادثة.txt")]       // بلا امتداد: الفلتر يحسم
        [InlineData("محادثة", 1, "Html", "محادثة.html")]
        public void ResolveChatExport_ExtensionAlwaysMatchesContent(
            string fileName, int filterIndex, string expectedKind, string expectedPath)
        {
            var (kind, finalPath) = AIChatExportBuilder.ResolveChatExport(fileName, filterIndex);
            Assert.Equal(expectedKind, kind.ToString());
            Assert.Equal(expectedPath, finalPath);
        }

        [Fact]
        public async Task ChatHtmlGenerate_ForcesHtmlExtensionOverTxtName()
        {
            var dir = Path.Combine(Path.GetTempPath(),
                "TripleA_AIChatTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var doc = AIChatExportBuilder.BuildChatDocument(
                    SampleEntries(), "مكتب تجريبي", null, IssuedAt);
                var result = await new ExportService().GenerateAsync(
                    doc, ExportFormat.Html, Path.Combine(dir, "محادثة.txt"));
                Assert.True(result.Success, result.ErrorMessage);
                Assert.EndsWith(".html", result.FilePath);
                var content = File.ReadAllText(result.FilePath!);
                Assert.Contains("<!DOCTYPE html>", content);
                Assert.Contains("جدول النتائج", content);
                Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void Transcript_IncludesTableWarning_AndNeutralizesFormulaCells()
        {
            var table = AssistantStyleTable();
            var entry = new ChatEntry
            {
                IsUser = false,
                Text = "النتيجة جاهزة.",
                Time = IssuedAt,
                Table = table,
                TableData = AIChatExportBuilder.CaptureTable(table, totalRows: 250)
            };
            var transcript = AIChatExportBuilder.BuildTranscript(
                new List<ChatEntry> { entry });

            Assert.Contains("جدول النتائج (3 صف)", transcript);
            Assert.Contains("1,234.50 ج.م", transcript);
            Assert.Contains("تنبيه اقتطاع", transcript);
            Assert.Contains("250", transcript);
            Assert.Contains("'=SUM(A1:A2)", transcript); // لا صيغة حية عند اللصق
            Assert.DoesNotContain("\tNULL", transcript);
        }
    }
}
