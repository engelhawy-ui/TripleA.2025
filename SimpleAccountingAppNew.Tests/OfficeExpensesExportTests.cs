using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات بناء كشف مصروفات المكتب/الشخصي لنواة التصدير الموحدة.
    /// بيانات اصطناعية فقط — لا قاعدة حقيقية ولا Drive.
    /// </summary>
    public class OfficeExpensesExportTests
    {
        private static OfficeExpense Expense(
            int id, string type, string category, string description,
            decimal amount, DateTime date, string? receiver = null,
            string payment = "كاش", string? notes = null) => new()
            {
                ID = id,
                ExpenseType = type,
                Category = category,
                Description = description,
                Amount = amount,
                Date = date,
                Receiver = receiver,
                PaymentMethod = payment,
                Notes = notes
            };

        private static List<OfficeExpense> Sample() => new()
        {
            Expense(1, "مكتب", "إيجار", "إيجار المكتب", 10000m, new DateTime(2026, 1, 5)),
            Expense(2, "مكتب", "لوازم مكتبية", "ورق وحبر طابعة", 500m, new DateTime(2026, 1, 10),
                receiver: "مكتبة النور", payment: "من العهدة"),
            Expense(3, "شخصي", "أكل", "مطعم مع الأسرة", 800m, new DateTime(2026, 1, 12)),
            Expense(4, "شخصي", "أخرى", "هدية", 300m, new DateTime(2026, 2, 2)),
            Expense(5, "مكتب", "أخرى", "صيانة طارئة", 1200m, new DateTime(2026, 2, 3)),
            Expense(6, "مكتب", "إيجار", "إيجار سنة سابقة", 9000m, new DateTime(2025, 12, 5))
        };

        private static OfficeExpensesFilterSnapshot Snapshot(
            string type = "الكل", string category = "الكل", string search = "",
            int year = 2026, int monthIndex = 0, string monthName = "الكل") => new()
            {
                Year = year,
                MonthIndex = monthIndex,
                MonthName = monthName,
                ExpenseTypeFilter = type,
                CategoryFilter = category,
                Search = search,
                IssuedAt = new DateTime(2026, 3, 1, 10, 0, 0),
                OfficeName = "مكتب تجريبي",
                UserName = "مستخدم تجريبي"
            };

        private static TableSection Details(ReportDocument doc) =>
            doc.Sections.OfType<TableSection>().Single(t => t.Title == "تفاصيل المصروفات");

        private static List<ReportRow> DataRows(TableSection table) =>
            table.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();

        private static SummarySection Summary(ReportDocument doc) =>
            doc.Sections.OfType<SummarySection>().Single();

        [Fact]
        public void SearchText_IsRespected_NotIgnored()
        {
            // العيب المعروف: التصدير كان يتجاهل نص بحث الشاشة
            var doc = OfficeExpensesReportBuilder.BuildDocument(
                Sample(), new Dictionary<int, string>(), Snapshot(search: "طابعة"));

            var rows = DataRows(Details(doc));
            Assert.Single(rows);
            Assert.Equal("ورق وحبر طابعة", rows[0].Cells[4].Text);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("طابعة"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("عدد الصفوف: 1"));
            Assert.Contains("طابعة", doc.Header.EntityName);
            Assert.Contains("الصفوف 1", doc.Header.EntityName);
        }

        [Fact]
        public void Search_MatchesCategoryAndReceiver_LikeScreen()
        {
            var byCategory = OfficeExpensesReportBuilder.ApplyFilters(Sample(), Snapshot(search: "إيجار"));
            Assert.Single(byCategory); // إيجار 2026 فقط؛ 2025 خارج السنة
            Assert.Equal(1, byCategory[0].ID);

            var byReceiver = OfficeExpensesReportBuilder.ApplyFilters(Sample(), Snapshot(search: "النور"));
            Assert.Single(byReceiver);
            Assert.Equal(2, byReceiver[0].ID);
        }

        [Fact]
        public void AllFilter_SeparatesOfficeAndPersonal_InSummaryAndRows()
        {
            var doc = OfficeExpensesReportBuilder.BuildDocument(
                Sample(), new Dictionary<int, string>(), Snapshot());

            // الافتراضي «الكل» موسوم صراحة، لا يُقرأ كمكتب فقط
            Assert.Equal("كشف المصروفات (مكتب + شخصي)", doc.Header.Title);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("الكل (مكتب + شخصي)"));

            var metrics = Summary(doc).Metrics;
            Assert.Equal(5m, metrics.Single(m => m.Label == "عدد الصفوف").Value.Number);
            Assert.Equal(11700m, metrics.Single(m => m.Label.StartsWith("إجمالي مصروفات المكتب")).Value.Number);
            Assert.Equal(1100m, metrics.Single(m => m.Label.StartsWith("إجمالي المصروفات الشخصية")).Value.Number);
            Assert.Equal(12800m, metrics.Single(m => m.Label == "الإجمالي الكلي").Value.Number);

            var types = DataRows(Details(doc)).Select(r => r.Cells[2].Text).ToList();
            Assert.Equal(3, types.Count(t => t == "مكتب"));
            Assert.Equal(2, types.Count(t => t == "شخصي"));
        }

        [Fact]
        public void CategorySummary_SplitsSameCategoryByType_WithSubtotals()
        {
            var doc = OfficeExpensesReportBuilder.BuildDocument(
                Sample(), new Dictionary<int, string>(), Snapshot());
            var table = doc.Sections.OfType<TableSection>()
                .Single(t => t.Title == "ملخص المصروفات حسب النوع والفئة");

            // «أخرى» مكتب (1200) لا تختلط بـ«أخرى» شخصي (300)
            var otherRows = DataRows(table).Where(r => r.Cells[1].Text == "أخرى").ToList();
            Assert.Equal(2, otherRows.Count);
            Assert.Contains(otherRows, r => r.Cells[0].Text == "مكتب" && r.Cells[3].Number == 1200m);
            Assert.Contains(otherRows, r => r.Cells[0].Text == "شخصي" && r.Cells[3].Number == 300m);

            var subtotals = table.Rows.Where(r => r.Kind == ReportRowKind.Subtotal).ToList();
            Assert.Equal(11700m, subtotals.Single(r => r.Cells[0].Text == "مكتب").Cells[3].Number);
            Assert.Equal(1100m, subtotals.Single(r => r.Cells[0].Text == "شخصي").Cells[3].Number);

            // صف الإجمالي: خلية المبلغ فارغة ليبني Excel صيغة SUM حية
            var total = table.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(ReportValueKind.Empty, total.Cells[3].Kind);
            Assert.Equal(12800m, table.SumDataRows(3));
        }

        [Fact]
        public void TypeAndCategoryAndMonthFilters_AllApply()
        {
            var doc = OfficeExpensesReportBuilder.BuildDocument(
                Sample(), new Dictionary<int, string>(),
                Snapshot(type: "شخصي", category: "أكل", monthIndex: 1, monthName: "يناير"));

            var rows = DataRows(Details(doc));
            Assert.Single(rows);
            Assert.Equal("شخصي", rows[0].Cells[2].Text);
            Assert.Equal("يناير 2026", doc.Header.PeriodText);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("شخصي فقط"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("الفئة: أكل"));

            // النوع الآخر يظهر صفرًا صراحة لا يختفي
            var metrics = Summary(doc).Metrics;
            Assert.Equal(0m, metrics.Single(m => m.Label.StartsWith("إجمالي مصروفات المكتب")).Value.Number);
            Assert.Equal(800m, metrics.Single(m => m.Label == "الإجمالي الكلي").Value.Number);
        }

        [Fact]
        public void CustodyOwner_FromMirrorAccount_ShownPerRow()
        {
            Assert.Equal("محمود", OfficeExpensesReportBuilder.CustodyOwnerFromAccount("عهدة محمود"));
            Assert.Null(OfficeExpensesReportBuilder.CustodyOwnerFromAccount("كاش"));
            Assert.Null(OfficeExpensesReportBuilder.CustodyOwnerFromAccount(null));
            Assert.Null(OfficeExpensesReportBuilder.CustodyOwnerFromAccount("عهدة "));

            var doc = OfficeExpensesReportBuilder.BuildDocument(
                Sample(), new Dictionary<int, string> { [2] = "محمود" }, Snapshot());
            var custodyRow = DataRows(Details(doc)).Single(r => r.Cells[4].Text == "ورق وحبر طابعة");
            Assert.Equal("محمود", custodyRow.Cells[8].Text);
            var cashRow = DataRows(Details(doc)).Single(r => r.Cells[4].Text == "إيجار المكتب");
            Assert.Equal(ReportValueKind.Empty, cashRow.Cells[8].Kind);
        }

        [Fact]
        public void CustodyWithoutMirror_IsFlaggedInNotes()
        {
            var doc = OfficeExpensesReportBuilder.BuildDocument(
                Sample(), new Dictionary<int, string>(), Snapshot());
            var notes = doc.Sections.OfType<TextSection>().Single();
            Assert.Contains(notes.Paragraphs, p => p.Contains("بلا حركة مرآة"));
        }

        [Fact]
        public void UnknownType_IsNotSwallowedIntoOfficeOrPersonal()
        {
            var data = Sample();
            data.Add(Expense(7, "", "أخرى", "قيد قديم بلا نوع", 250m, new DateTime(2026, 1, 20)));
            var doc = OfficeExpensesReportBuilder.BuildDocument(
                data, new Dictionary<int, string>(), Snapshot());

            var metrics = Summary(doc).Metrics;
            Assert.Equal(250m, metrics.Single(m => m.Label.StartsWith("إجمالي غير محدد النوع")).Value.Number);
            Assert.Equal(11700m, metrics.Single(m => m.Label.StartsWith("إجمالي مصروفات المكتب")).Value.Number);
            Assert.Equal(13050m, metrics.Single(m => m.Label == "الإجمالي الكلي").Value.Number);
        }

        [Fact]
        public void EmptyResult_ValidDocumentWithExplicitEmptyTextAndZeroTotals()
        {
            var doc = OfficeExpensesReportBuilder.BuildDocument(
                Sample(), new Dictionary<int, string>(), Snapshot(search: "لا يوجد هذا النص"));

            Assert.Empty(doc.Validate());
            Assert.Empty(DataRows(Details(doc)));
            Assert.False(string.IsNullOrWhiteSpace(Details(doc).EmptyText));
            Assert.DoesNotContain(Details(doc).Rows, r => r.Kind == ReportRowKind.Total);
            var metrics = Summary(doc).Metrics;
            Assert.Equal(0m, metrics.Single(m => m.Label == "عدد الصفوف").Value.Number);
            Assert.Equal(0m, metrics.Single(m => m.Label == "الإجمالي الكلي").Value.Number);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("عدد الصفوف: 0"));
        }

        [Fact]
        public void FileName_CarriesTypeCategorySearchAndRowCount()
        {
            var doc = OfficeExpensesReportBuilder.BuildDocument(
                Sample(), new Dictionary<int, string>(),
                Snapshot(type: "مكتب", category: "إيجار", search: "المكتب"));
            var name = new ExportService().BuildFileName(doc, ExportFormat.Excel);

            Assert.EndsWith(".xlsx", name);
            Assert.Contains("مكتب_فقط", name);
            Assert.Contains("إيجار", name);
            Assert.Contains("المكتب", name);
            Assert.Contains("الصفوف_1", name);
            Assert.Contains("2026", name);
        }
    }
}
