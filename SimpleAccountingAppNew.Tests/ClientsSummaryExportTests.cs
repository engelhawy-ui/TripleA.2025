using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات توصيل «ملخص أرصدة العملاء» بنواة التصدير الموحدة —
    /// بيانات اصطناعية فقط، بلا قاعدة حقيقية ولا واجهة.
    /// </summary>
    public class ClientsSummaryExportTests
    {
        private static ClientsSummaryPage.ClientSummary Client(
            string name, string code, string piece, string neighborhood, string district,
            decimal income, decimal expense) => new()
            {
                OwnerName = name,
                ClientCode = code,
                PieceNumber = piece,
                NeighborhoodNumber = neighborhood,
                DistrictNumber = district,
                TotalIncome = income,
                TotalExpense = expense,
                Balance = income - expense
            };

        private static List<ClientsSummaryPage.ClientSummary> SampleRows() => new()
        {
            Client("عميل تجريبي أول", "C-901", "297", "33", "1", 100000m, 40000m),
            Client("عميل تجريبي ثانٍ", "C-902", "310", "29", "2", 5000m, 8000m), // رصيد سالب
            Client("عميل تجريبي ثالث", "C-903", "", "", "", 0m, 0m),
        };

        private static ReportDocument BuildSample(
            IReadOnlyList<ClientsSummaryPage.ClientSummary>? rows = null,
            string search = "", int total = 3, string sortText = "اسم العميل (تصاعدي)") =>
            ClientsSummaryReportBuilder.Build(
                rows ?? SampleRows(), total, search, sortText,
                officeName: "مكتب تجريبي", logoPath: null,
                issuedAt: new DateTime(2026, 12, 13, 18, 30, 0));

        private static TableSection Table(ReportDocument doc) =>
            doc.Sections.OfType<TableSection>().Single();

        [Fact]
        public void Build_IncludesCodePieceNeighborhoodDistrictColumnsAndValues()
        {
            var doc = BuildSample();
            var table = Table(doc);

            Assert.Equal(
                new[] { "اسم العميل", "الكود", "رقم القطعة", "الحي", "المجاورة", "الوارد", "المنصرف", "الرصيد الحالي" },
                table.Columns.Select(c => c.Title).ToArray());

            var first = table.Rows[0];
            Assert.Equal(ReportRowKind.Data, first.Kind);
            Assert.Equal("C-901", first.Cells[1].Text);
            Assert.Equal("297", first.Cells[2].Text);
            Assert.Equal("33", first.Cells[3].Text);
            Assert.Equal("1", first.Cells[4].Text);
            Assert.Equal(100000m, first.Cells[5].Number);
            Assert.Equal(40000m, first.Cells[6].Number);
            Assert.Equal(60000m, first.Cells[7].Number);
            Assert.Empty(doc.Validate());
        }

        [Fact]
        public void Build_HeaderAndFileNameCarrySearchCountPeriodAndIssueDate()
        {
            var doc = BuildSample(search: "C-90", total: 10, sortText: "الرصيد الحالي (تنازلي)");

            Assert.Equal("ملخص أرصدة العملاء", doc.Header.Title);
            Assert.Equal("مكتب تجريبي", doc.Header.OfficeName);
            Assert.Equal(ClientsSummaryReportBuilder.CumulativePeriodText, doc.Header.PeriodText);
            Assert.Equal(new DateTime(2026, 12, 13, 18, 30, 0), doc.Header.IssuedAt);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("C-90"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("3 من إجمالي 10"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("الرصيد الحالي (تنازلي)"));

            var fileName = new ExportService().BuildFileName(doc, ExportFormat.Excel);
            Assert.Contains("C-90", fileName);
            Assert.Contains("3_عميل", fileName);
            Assert.Contains("2026-12-13", fileName);
            Assert.EndsWith(".xlsx", fileName);
        }

        [Fact]
        public void Build_NoSearch_StatesAllClientsInHeader()
        {
            var doc = BuildSample(search: "  ");
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("بدون بحث"));
            Assert.DoesNotContain("بحث", new ExportService().BuildFileName(doc, ExportFormat.Pdf)
                .Replace("ملخص_أرصدة_العملاء", string.Empty));
        }

        [Fact]
        public void Build_TotalRowImmediatelyAfterData_WithEmptyMoneyCellsForLiveFormulas()
        {
            var table = Table(BuildSample());

            Assert.Equal(4, table.Rows.Count);
            var total = table.Rows[^1];
            Assert.Equal(ReportRowKind.Total, total.Kind);
            Assert.Contains("الإجمالي (3 عميل)", total.Cells[0].Text);
            // خلايا المال فارغة عمدًا: Excel يبني SUM حية، وباقي الصيغ
            // تعرض مجموع صفوف البيانات نفسه
            Assert.All(total.Cells.Skip(5), c => Assert.Equal(ReportValueKind.Empty, c.Kind));
            Assert.All(table.Columns.Skip(5), c => Assert.True(c.IsSummable));

            Assert.Equal(105000m, table.SumDataRows(5));
            Assert.Equal(48000m, table.SumDataRows(6));
            Assert.Equal(57000m, table.SumDataRows(7)); // يشمل الرصيد السالب
        }

        [Fact]
        public void Build_EmptyRows_NoTotalRow_AndExplicitEmptyText()
        {
            var doc = BuildSample(rows: new List<ClientsSummaryPage.ClientSummary>(),
                search: "غير موجود", total: 7);
            var table = Table(doc);

            Assert.Empty(table.Rows);
            Assert.Contains("غير موجود", table.EmptyText);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("0 من إجمالي 7"));
            Assert.Empty(doc.Validate());
        }

        [Theory]
        [InlineData("تجريبي أول", true)]   // الاسم
        [InlineData("c-901", true)]        // الكود بلا حساسية لحالة الأحرف
        [InlineData("297", true)]          // القطعة
        [InlineData("33", true)]           // الحي
        [InlineData("1", true)]            // المجاورة (وغيرها)
        [InlineData("غير موجود", false)]
        [InlineData("", true)]
        [InlineData("   ", true)]
        public void MatchesSearch_CoversScreenFields(string search, bool expected)
        {
            Assert.Equal(expected,
                ClientsSummaryReportBuilder.MatchesSearch(SampleRows()[0], search));
        }

        [Fact]
        public void ApplySort_ByBalanceDescending_AndDescribesSort()
        {
            var (ordered, sortText) = ClientsSummaryReportBuilder.ApplySort(
                SampleRows(), new List<(string, bool)> { ("Balance", true) });

            Assert.Equal(new[] { "C-901", "C-903", "C-902" },
                ordered.Select(c => c.ClientCode).ToArray());
            Assert.Equal("الرصيد الحالي (تنازلي)", sortText);
        }

        [Fact]
        public void ApplySort_NoGridSort_KeepsQueryOrderAndSaysNameAscending()
        {
            var rows = SampleRows();
            var (ordered, sortText) = ClientsSummaryReportBuilder.ApplySort(
                rows, new List<(string, bool)>());

            Assert.Equal(rows.Select(c => c.ClientCode), ordered.Select(c => c.ClientCode));
            Assert.Equal("اسم العميل (تصاعدي)", sortText);
        }

        [Fact]
        public async Task Export_Excel_TotalRowHasLiveSumFormulas_AndHeaderContext()
        {
            var path = Path.Combine(Path.GetTempPath(),
                $"clients-summary-test-{Guid.NewGuid():N}.xlsx");
            try
            {
                var result = await new ExportService().GenerateAsync(
                    BuildSample(search: "C-90", total: 10), ExportFormat.Excel, path);
                Assert.True(result.Success, result.ErrorMessage);

                using var workbook = new XLWorkbook(path);
                var sheet = workbook.Worksheets.Single();

                var formulaCells = sheet.CellsUsed()
                    .Where(c => c.HasFormula)
                    .Select(c => c.FormulaA1)
                    .ToList();
                Assert.Equal(3, formulaCells.Count); // وارد/منصرف/رصيد
                Assert.All(formulaCells, f => Assert.StartsWith("SUM(", f));

                var allText = string.Join("\n", sheet.CellsUsed()
                    .Select(c => c.GetString()));
                Assert.Contains("C-901", allText);       // الكود وصل Excel
                Assert.Contains("297", allText);         // القطعة
                Assert.Contains("C-90", allText);        // فلتر البحث في الترويسة
                Assert.Contains("تاريخ الإصدار", allText);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task Export_Csv_TotalRowCarriesComputedSums()
        {
            var path = Path.Combine(Path.GetTempPath(),
                $"clients-summary-test-{Guid.NewGuid():N}.csv");
            try
            {
                var result = await new ExportService().GenerateAsync(
                    BuildSample(), ExportFormat.Csv, path);
                Assert.True(result.Success, result.ErrorMessage);

                var text = await File.ReadAllTextAsync(path);
                Assert.Contains("C-902", text);
                Assert.Contains("105000.00", text);
                Assert.Contains("48000.00", text);
                Assert.Contains("57000.00", text);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
