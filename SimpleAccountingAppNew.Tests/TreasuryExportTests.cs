using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات توصيل الخزينة بنواة التصدير (مرحلة 2) على بيانات
    /// اصطناعية فقط: تحويل داخلي لا يظهر 0/0، رصيد جارٍ من لقطة
    /// واحدة، حالة فارغة، حقن صيغ في CSV/Excel، إجماليات تصل
    /// للمخرج، وفلاتر مطبقة في الترويسة واسم الملف.
    /// </summary>
    public class TreasuryExportTests
    {
        private static readonly DateTime IssuedAt = new(2026, 2, 1, 10, 0, 0);

        private static TreasuryTransaction Tx(int id, int day, TransactionType type,
            decimal amount, string? from, string? to, string? description = null) =>
            new()
            {
                Id = id,
                Date = new DateTime(2026, 1, day),
                Type = type,
                Amount = amount,
                FromAccount = from,
                ToAccount = to,
                Description = description
            };

        // لقطة اصطناعية: افتتاحي قبل الفترة، وارد، تحويل داخلي
        // كاش→بنك، صادر، وصرف عهدة للخارج
        private static List<TreasuryTransaction> Snapshot() => new()
        {
            Tx(1, 1, TransactionType.Deposit, 10000m, "عميل تجريبي", "كاش", "رصيد قبل الفترة"),
            Tx(2, 10, TransactionType.CustomerPayment, 5000m, "عميل تجريبي", "كاش", "دفعة عميل"),
            Tx(3, 11, TransactionType.TreasuryTransfer, 3000m, "كاش", "حساب بنكي", "تحويل للبنك"),
            Tx(4, 12, TransactionType.Expense, 1200m, "كاش", "مورد تجريبي", "مصروف"),
            Tx(5, 13, TransactionType.IssueCommitment, 800m, "كاش", "عهدة مشرف تجريبي", "صرف عهدة"),
            Tx(6, 14, TransactionType.Expense, 300m, "عهدة مشرف تجريبي", "صنايعي تجريبي", "أجور من العهدة")
        };

        private static TableSection LedgerTable(ReportDocument doc) =>
            doc.Sections.OfType<TableSection>().First(t => t.Title == "دفتر الحركات");

        private static SummarySection Summary(ReportDocument doc) =>
            doc.Sections.OfType<SummarySection>().First();

        private static decimal Metric(ReportDocument doc, string labelPart) =>
            Summary(doc).Metrics.First(m => m.Label.Contains(labelPart)).Value.Number ?? -999999m;

        [Fact]
        public void Ledger_RunningBalanceInternalTransferAndTotals()
        {
            var doc = TreasuryExportBuilder.BuildLedgerDocument(
                Snapshot(), new DateTime(2026, 1, 5), new DateTime(2026, 1, 31),
                TreasuryExportBuilder.AllAccounts, IssuedAt, "مكتب تجريبي");

            Assert.Empty(doc.Validate());
            // افتتاحي 10000، وارد 5000، صادر 1200+300، ختامي 13500
            Assert.Equal(10000m, Metric(doc, "افتتاحي"));
            Assert.Equal(5000m, Metric(doc, "إجمالي الوارد"));
            Assert.Equal(1500m, Metric(doc, "إجمالي الصادر"));
            Assert.Equal(13500m, Metric(doc, "ختامي"));
            // تحويلان داخليان: كاش→بنك 3000 وكاش→عهدة 800
            Assert.Equal(3800m, Metric(doc, "تحويلات داخلية"));

            var table = LedgerTable(doc);
            // عناوين الوصف/الحساب غير متبدلة ولكل حساب عموده
            Assert.Equal(
                new[] { "التاريخ", "الوصف", "النوع", "من حساب", "إلى حساب", "المبلغ",
                        "وارد للخزينة", "صادر من الخزينة", "الرصيد الجاري" },
                table.Columns.Select(c => c.Title).ToArray());

            var data = table.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(5, data.Count);

            // صف التحويل الداخلي: مبلغه وحساباه ظاهرون، موسوم، ولا 0/0
            var transfer = data[1];
            Assert.Equal("تحويل للبنك", transfer.Cells[1].Text);
            Assert.Contains(TreasuryExportBuilder.InternalTransferTag, transfer.Cells[2].Text);
            Assert.Equal("كاش", transfer.Cells[3].Text);
            Assert.Equal("حساب بنكي", transfer.Cells[4].Text);
            Assert.Equal(3000m, transfer.Cells[5].Number);
            Assert.Equal(ReportValueKind.Empty, transfer.Cells[6].Kind);
            Assert.Equal(ReportValueKind.Empty, transfer.Cells[7].Kind);
            // الرصيد الجاري لم يتغير بالتحويل الداخلي
            Assert.Equal(data[0].Cells[8].Number, transfer.Cells[8].Number);
            Assert.Equal(15000m, transfer.Cells[8].Number);

            // صرف العهدة للخارج يخصم من الرسمي
            Assert.Equal(13500m, data[^1].Cells[8].Number);
            Assert.Equal(300m, data[^1].Cells[7].Number);

            // صف الإجمالي: وارد/صادر فارغان لقابلية الجمع (SUM حية)
            // ومجموعهما من الصفوف يطابق الملخص، والختامي صريح
            var total = table.Rows.Last();
            Assert.Equal(ReportRowKind.Total, total.Kind);
            Assert.Equal(ReportValueKind.Empty, total.Cells[6].Kind);
            Assert.Equal(ReportValueKind.Empty, total.Cells[7].Kind);
            Assert.Equal(5000m, table.SumDataRows(6));
            Assert.Equal(1500m, table.SumDataRows(7));
            Assert.Equal(13500m, total.Cells[8].Number);
        }

        [Fact]
        public void Ledger_AccountFilterUsesAccountBalanceAndNamesIt()
        {
            var doc = TreasuryExportBuilder.BuildLedgerDocument(
                Snapshot(), new DateTime(2026, 1, 5), new DateTime(2026, 1, 31),
                "كاش", IssuedAt, "مكتب تجريبي");

            // رصيد الكاش وحده: افتتاحي 10000، وارد 5000،
            // صادر 3000+1200+800، ختامي 10000
            Assert.Equal(10000m, Metric(doc, "افتتاحي"));
            Assert.Equal(5000m, Metric(doc, "إجمالي الوارد للحساب"));
            Assert.Equal(5000m, Metric(doc, "إجمالي الصادر من الحساب"));
            Assert.Equal(10000m, Metric(doc, "ختامي"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("الحساب: كاش"));
            Assert.Equal("كاش", doc.Header.EntityName);

            // اسم الملف يحمل الحساب والفترة
            var fileName = new ExportService().BuildFileName(doc, ExportFormat.Excel);
            Assert.Contains("كاش", fileName);
            Assert.Contains("2026-01-05", fileName);
            Assert.Contains("2026-01-31", fileName);
            Assert.EndsWith(".xlsx", fileName);

            // حركة العهدة→صنايعي لا تمس الكاش فلا تظهر في دفتره
            var data = LedgerTable(doc).Rows
                .Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(4, data.Count);
            Assert.DoesNotContain(data, r => r.Cells[1].Text == "أجور من العهدة");
        }

        [Fact]
        public void Ledger_EmptyPeriodKeepsOpeningEqualsClosing()
        {
            var doc = TreasuryExportBuilder.BuildLedgerDocument(
                Snapshot(), new DateTime(2026, 3, 1), new DateTime(2026, 3, 31),
                TreasuryExportBuilder.AllAccounts, IssuedAt, "مكتب تجريبي");

            Assert.Empty(doc.Validate());
            Assert.Equal(Metric(doc, "افتتاحي"), Metric(doc, "ختامي"));
            var table = LedgerTable(doc);
            Assert.DoesNotContain(table.Rows, r => r.Kind == ReportRowKind.Data);
            Assert.Contains("لا توجد حركات", table.EmptyText);
            // الإجماليات تصل رغم الفراغ
            Assert.Equal(0m, table.SumDataRows(6));
            Assert.Equal(0m, Metric(doc, "إجمالي الوارد"));

            // وكل الصيغ تولّد دون انهيار
            foreach (var writer in new IReportWriter[]
                     { new ExcelReportWriter(), new HtmlReportWriter(),
                       new PdfReportWriter(), new CsvReportWriter() })
            {
                using var stream = new MemoryStream();
                writer.Write(doc, stream);
                Assert.True(stream.Length > 0, writer.DisplayName);
            }
        }

        [Fact]
        public void Ledger_FormulaInjectionNeutralizedInCsvAndExcel()
        {
            var snapshot = new List<TreasuryTransaction>
            {
                Tx(1, 10, TransactionType.Income, 100m, "عميل تجريبي", "كاش", "=2+2"),
                Tx(2, 11, TransactionType.Expense, 50m, "كاش", "مورد تجريبي", "@SUM(A1:A9)")
            };
            var doc = TreasuryExportBuilder.BuildLedgerDocument(
                snapshot, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31),
                TreasuryExportBuilder.AllAccounts, IssuedAt, "مكتب تجريبي");

            using (var stream = new MemoryStream())
            {
                new CsvReportWriter().Write(doc, stream);
                var csv = Encoding.UTF8.GetString(stream.ToArray());
                Assert.Contains("'=2+2", csv);
                Assert.Contains("'@SUM(A1:A9)", csv);
                Assert.DoesNotContain("\n=2+2", csv);
            }

            using (var stream = new MemoryStream())
            {
                new ExcelReportWriter().Write(doc, stream);
                stream.Position = 0;
                using var workbook = new XLWorkbook(stream);
                var ledger = workbook.Worksheet("دفتر الحركات");
                // الوصف النصي لا يتحول صيغة، وإجمالي الوارد SUM حية
                Assert.DoesNotContain(ledger.CellsUsed(),
                    c => c.HasFormula && c.FormulaA1.Contains("2+2"));
                Assert.Contains(ledger.CellsUsed(),
                    c => c.HasFormula && c.FormulaA1.Contains("SUM"));
                var allText = string.Join("|", ledger.CellsUsed().Select(c => c.GetString()));
                Assert.Contains("=2+2", allText);
            }
        }

        [Fact]
        public void History_TotalUnderAmountColumnAndFiltersInHeader()
        {
            var rows = Snapshot().Skip(1).Take(3).ToList();
            rows[0].BalanceAfterTransaction = 15000m;
            rows[1].BalanceAfterTransaction = 15000m;
            rows[2].BalanceAfterTransaction = 13800m;

            var doc = TreasuryExportBuilder.BuildHistoryDocument(
                rows,
                new List<string>
                {
                    "الفترة: 2026-01-05 إلى 2026-01-31",
                    "نوع العملية: الكل",
                    "الحساب: كاش",
                    "الموظف: الكل",
                    "بحث بالوصف: «تجريبي»"
                },
                "2026-01-05 إلى 2026-01-31", "كاش",
                finalOfficialBalance: 13500m, custodyBalance: 500m,
                IssuedAt, "مكتب تجريبي");

            Assert.Empty(doc.Validate());
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("بحث بالوصف"));
            var fileName = new ExportService().BuildFileName(doc, ExportFormat.Pdf);
            Assert.Contains("كاش", fileName);
            Assert.Contains("2026-01-31", fileName);

            var table = doc.Sections.OfType<TableSection>().First();
            var amountIndex = table.Columns.FindIndex(c => c.Key == "amount");
            // الإجمالي مجموع عمود المبلغ نفسه لا صافي الفترة تحته
            Assert.Equal(5000m + 3000m + 1200m, table.SumDataRows(amountIndex));
            var total = table.Rows.First(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(ReportValueKind.Empty, total.Cells[amountIndex].Kind);
            Assert.True(table.Columns[amountIndex].IsSummable);

            // صافي الفترة حسب النوع في الملخص: وارد 5000 − مصروف 1200
            Assert.Equal(3800m, Metric(doc, "صافي الفترة"));
            Assert.Equal(13500m, Metric(doc, "رصيد الخزينة الرسمي"));

            // التحويل الداخلي موسوم في السجل أيضًا
            var data = table.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Contains(data, r =>
                (r.Cells[2].Text ?? string.Empty)
                    .Contains(TreasuryExportBuilder.InternalTransferTag));
        }

        [Fact]
        public void QuickReports_KeepCurrentDefinitions()
        {
            var snapshot = Snapshot();
            var from = new DateTime(2026, 1, 5);
            var to = new DateTime(2026, 1, 31);

            // الدخل حسب النوع مجمعًا بالوصف: دفعة عميل 5000 فقط
            var income = TreasuryExportBuilder.BuildIncomeDocument(
                snapshot, from, to, IssuedAt, "مكتب تجريبي");
            Assert.Equal(5000m, Metric(income, "إجمالي الدخل"));

            // المصروفات حسب النوع: مصروف 1200 + أجور 300 + إصدار عهدة 800
            var expense = TreasuryExportBuilder.BuildExpenseDocument(
                snapshot, from, to, IssuedAt, "مكتب تجريبي");
            Assert.Equal(2300m, Metric(expense, "إجمالي المصروفات"));

            // حركة اليوم 2026-01-10: وارد حسب النوع 5000
            var today = TreasuryExportBuilder.BuildTodayMovementDocument(
                snapshot, new DateTime(2026, 1, 10), IssuedAt, "مكتب تجريبي");
            Assert.Equal(5000m, Metric(today, "إيرادات اليوم"));
            Assert.Equal(13500m, Metric(today, "رصيد الخزينة الرسمي"));

            // الجرد: رسمي 13500 = كاش 10000 + بنك 3000 + محفظة 0 + عهد 500
            var inventory = TreasuryExportBuilder.BuildInventoryDocument(
                snapshot, new DateTime(2026, 1, 31), IssuedAt, "مكتب تجريبي");
            Assert.Equal(13500m, Metric(inventory, "إجمالي رصيد الخزينة الرسمي"));
            Assert.Equal(10000m, Metric(inventory, "كاش"));
            Assert.Equal(3000m, Metric(inventory, "حساب بنكي"));
            Assert.Equal(500m, Metric(inventory, "عهد لدى الأفراد"));

            // الأداء والمصروفات الرئيسية من جدول الحركات العامة
            var general = new List<Transaction>
            {
                new() { ID = 1, Date = new DateTime(2026, 1, 10), Type = TransactionType.Income,
                        Amount = 10000m, Item = "إيراد تجريبي" },
                new() { ID = 2, Date = new DateTime(2026, 1, 11), Type = TransactionType.Expense,
                        Amount = 2000m, Item = "مصروف تجريبي" },
                new() { ID = 3, Date = new DateTime(2026, 1, 12), Type = TransactionType.CostOfPurchase,
                        Amount = 3000m, Item = "مشتريات تجريبية" },
                new() { ID = 4, Date = new DateTime(2026, 1, 13), Type = TransactionType.Deposit,
                        Amount = 99999m, Item = "إيداع لا يدخل الأداء" }
            };

            var performance = TreasuryExportBuilder.BuildPerformanceDocument(
                general, from, to, IssuedAt, "مكتب تجريبي");
            Assert.Empty(performance.Validate());
            Assert.Equal(10000m, Metric(performance, "إجمالي الوارد"));
            Assert.Equal(5000m, Metric(performance, "إجمالي الصادر"));
            Assert.Equal(5000m, Metric(performance, "صافي الفترة"));
            Assert.Equal(0.5m, Metric(performance, "نسبة المصروفات"));

            var major = TreasuryExportBuilder.BuildMajorExpensesDocument(
                general, from, to, IssuedAt, "مكتب تجريبي");
            Assert.Equal(5000m, Metric(major, "إجمالي أهم 10"));
        }

        [Fact]
        public void Performance_EmptyPeriodHasNoRatioButValidDocument()
        {
            var doc = TreasuryExportBuilder.BuildPerformanceDocument(
                new List<Transaction>(), new DateTime(2026, 1, 1),
                new DateTime(2026, 1, 31), IssuedAt, "مكتب تجريبي");

            Assert.Empty(doc.Validate());
            Assert.DoesNotContain(Summary(doc).Metrics,
                m => m.Label.Contains("نسبة المصروفات"));
            Assert.Contains(doc.Sections.OfType<TextSection>(),
                s => s.Paragraphs.Any(p => p.Contains("لا إيرادات")));
        }
    }
}
