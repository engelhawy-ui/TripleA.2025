using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات كشف حساب العميل (مرحلة 2): بناء المستند ورسالة واتساب من
    /// لقطة واحدة ببيانات اصطناعية فقط — فاتورة ببنود وتسوية، فاتورة بلا
    /// بنود، عميل فارغ، رصيد جارٍ، وأنواع أخرى خارج تعريف الرصيد.
    /// </summary>
    public class ClientStatementExportTests
    {
        private static Client SyntheticClient() => new()
        {
            ID = 7,
            ClientCode = "C-999",
            OwnerName = "عميل تجريبي",
            PhoneNumber = "01000000000",
            PieceNumber = "101",
            DistrictNumber = "33",
            NeighborhoodNumber = "1",
            CityAndGovernorate = "العاشر من رمضان"
        };

        private static Transaction Tx(int id, TransactionType type, decimal amount,
            DateTime date, string item, PurchaseInvoice? invoice = null) => new()
        {
            ID = id,
            ClientId = 7,
            Type = type,
            Amount = amount,
            Date = date,
            Item = item,
            PaymentCode = type == TransactionType.Income ? "كاش" : "فاتورة مشتريات",
            PurchaseInvoiceId = invoice?.ID,
            PurchaseInvoice = invoice
        };

        private static PurchaseInvoice InvoiceWithItems() => new()
        {
            ID = 42,
            InvoiceNumber = "PI-42",
            InvoiceDate = new DateTime(2026, 1, 10),
            TotalAmount = 1250m,
            SupplierOrContractor = new SupplierOrContractor { ID = 3, Name = "مورد تجريبي" },
            Items = new List<PurchaseInvoiceItem>
            {
                new()
                {
                    ID = 1, PurchaseInvoiceId = 42, GeneralItem = "مواد بناء",
                    ItemDescription = "أسمنت", Unit = "طن",
                    Quantity = 2m, UnitPrice = 400m, Notes = "دفعة أولى"
                },
                new()
                {
                    ID = 2, PurchaseInvoiceId = 42, GeneralItem = "مواد بناء",
                    ItemDescription = "رمل", Unit = "م3",
                    Quantity = 3m, UnitPrice = 100m
                }
            }
        };

        // وارد 20,000 − مصروف 500 − فاتورة معتمدة 1,250 (بنودها 1,100 وتسوية 150)
        private static ClientStatementSnapshot SampleSnapshot()
        {
            var invoice = InvoiceWithItems();
            var transactions = new List<Transaction>
            {
                Tx(3, TransactionType.CostOfPurchase, 1250m, new DateTime(2026, 1, 10), "فاتورة أسمنت ورمل", invoice),
                Tx(1, TransactionType.Income, 20000m, new DateTime(2026, 1, 5), "دفعة واردة"),
                Tx(2, TransactionType.Expense, 500m, new DateTime(2026, 1, 7), "مصروف موقع")
            };
            return new ClientStatementSnapshot(SyntheticClient(), transactions,
                new DateTime(2026, 1, 31, 10, 30, 0), "مكتب تجريبي");
        }

        private static SummarySection Summary(ReportDocument doc)
            => doc.Sections.OfType<SummarySection>().Single();

        private static TableSection Ledger(ReportDocument doc)
            => doc.Sections.OfType<TableSection>().Single(t => t.Title == "دفتر الحركات");

        private static decimal Metric(ReportDocument doc, string label)
            => Summary(doc).Metrics.Single(m => m.Label == label).Value.Number ?? -1m;

        [Fact]
        public void Build_InvoiceWithItems_ReconciliationAndRunningBalance()
        {
            var doc = ClientStatementReportBuilder.Build(SampleSnapshot());

            Assert.Empty(doc.Validate());
            Assert.Equal(20000m, Metric(doc, "إجمالي الواردات"));
            Assert.Equal(1750m, Metric(doc, "إجمالي مصروفات/تكاليف المكتب (مصروفات + تكلفة مشتريات)"));
            Assert.Equal(18250m, Metric(doc, "الرصيد المتبقي (وارد − مصروفات مكتب − أتعاب مستحقة)"));

            // ترويسة: فترة وفلاتر وعدد صفوف
            // تواريخ yyyy-MM-dd منذ v02.16.02 (قصدًا، CHANGELOG)
            Assert.Contains("2026-01-05", doc.Header.PeriodText);
            Assert.Contains("2026-01-10", doc.Header.PeriodText);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("عدد صفوف دفتر الحركات: 3"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("لا فلاتر"));

            // دفتر زمني برصيد جارٍ رغم إدخال الحركات بغير ترتيبها
            var ledger = Ledger(doc);
            var data = ledger.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(3, data.Count);
            Assert.Equal(new[] { 20000m, 19500m, 18250m },
                data.Select(r => r.Cells[8].Number ?? -1m).ToArray());
            Assert.Equal("PI-42", data[2].Cells[4].Text);
            Assert.Equal(20000m, ledger.SumDataRows(6));
            Assert.Equal(1750m, ledger.SumDataRows(7));
            var total = ledger.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(ReportValueKind.Empty, total.Cells[6].Kind); // SUM حية في Excel
            Assert.Equal(ReportValueKind.Empty, total.Cells[7].Kind);
            Assert.Equal(18250m, total.Cells[8].Number);

            // قسم الفاتورة: بنود ومجموع فرعي وتسوية صريحة 150
            var group = doc.Sections.OfType<GroupSection>().Single();
            Assert.Contains("PI-42", group.Title);
            Assert.Contains("مورد تجريبي", group.Title);
            var items = group.Children.OfType<TableSection>().Single();
            var itemRows = items.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, itemRows.Count);
            Assert.Equal("مواد بناء", itemRows[0].Cells[1].Text);
            Assert.Equal("أسمنت", itemRows[0].Cells[2].Text);
            Assert.Equal(800m, itemRows[0].Cells[6].Number);
            Assert.Equal(1100m, items.SumDataRows(6));
            var subtotal = items.Rows.Single(r => r.Kind == ReportRowKind.Subtotal);
            Assert.Equal(ReportValueKind.Empty, subtotal.Cells[6].Kind);
            var recon = items.Rows.Single(r => r.Kind == ReportRowKind.Reconciliation);
            Assert.Equal(150m, recon.Cells[6].Number);
            var invoiceTotal = items.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(1250m, invoiceTotal.Cells[6].Number);
        }

        [Fact]
        public void Build_EmptyClient_ZeroSummaryAndEmptyLedgerText()
        {
            var snapshot = new ClientStatementSnapshot(SyntheticClient(),
                new List<Transaction>(), new DateTime(2026, 1, 31), "مكتب تجريبي");
            var doc = ClientStatementReportBuilder.Build(snapshot);

            Assert.Empty(doc.Validate());
            Assert.Equal(0m, Metric(doc, "إجمالي الواردات"));
            Assert.Equal(0m, Metric(doc, "الرصيد المتبقي (وارد − مصروفات مكتب − أتعاب مستحقة)"));
            var ledger = Ledger(doc);
            Assert.DoesNotContain(ledger.Rows, r => r.Kind == ReportRowKind.Data);
            Assert.Contains("لا توجد حركات", ledger.EmptyText);
            Assert.Empty(doc.Sections.OfType<GroupSection>());
            Assert.Contains("لا حركات مسجلة", doc.Header.PeriodText);
        }

        [Fact]
        public void Build_InvoiceWithoutItems_AmountAndNoteAndApprovedDifference()
        {
            var invoice = new PurchaseInvoice
            {
                ID = 9,
                InvoiceNumber = "PI-9",
                InvoiceDate = new DateTime(2026, 2, 1),
                TotalAmount = 1000m,
                Notes = "فاتورة قديمة بلا تفصيل",
                SupplierOrContractor = new SupplierOrContractor { ID = 4, Name = "مورد آخر" },
                Items = new List<PurchaseInvoiceItem>()
            };
            var snapshot = new ClientStatementSnapshot(SyntheticClient(),
                new List<Transaction>
                {
                    Tx(1, TransactionType.Income, 5000m, new DateTime(2026, 1, 20), "دفعة"),
                    Tx(2, TransactionType.CostOfPurchase, 900m, new DateTime(2026, 2, 1), "مشتريات", invoice)
                },
                new DateTime(2026, 2, 2), "مكتب تجريبي");

            var doc = ClientStatementReportBuilder.Build(snapshot);
            Assert.Empty(doc.Validate());
            // المنصرف يعتمد مبلغ الحركة 900 لا إجمالي الفاتورة 1,000
            Assert.Equal(900m, Metric(doc, "إجمالي مصروفات/تكاليف المكتب (مصروفات + تكلفة مشتريات)"));
            Assert.Equal(4100m, Metric(doc, "الرصيد المتبقي (وارد − مصروفات مكتب − أتعاب مستحقة)"));

            var items = doc.Sections.OfType<GroupSection>().Single()
                .Children.OfType<TableSection>().Single();
            Assert.DoesNotContain(items.Rows, r => r.Kind == ReportRowKind.Data);
            // نص الفراغ يحمل المبلغين والملاحظة (يظهر وحده في HTML/PDF)
            Assert.Contains("لا توجد بنود مسجلة", items.EmptyText);
            Assert.Contains("1,000.00", items.EmptyText);
            Assert.Contains("900.00", items.EmptyText);
            Assert.Contains("فاتورة قديمة بلا تفصيل", items.EmptyText);
            var recon = items.Rows.Single(r => r.Kind == ReportRowKind.Reconciliation);
            Assert.Equal(-100m, recon.Cells[6].Number);
            Assert.Equal(1000m,
                items.Rows.Single(r => r.Kind == ReportRowKind.Total).Cells[6].Number);
        }

        [Fact]
        public void Build_OtherType_ShownInLedgerButOutsideBalanceDefinition()
        {
            var snapshot = new ClientStatementSnapshot(SyntheticClient(),
                new List<Transaction>
                {
                    Tx(1, TransactionType.Income, 1000m, new DateTime(2026, 1, 5), "دفعة"),
                    Tx(2, TransactionType.TreasuryTransfer, 300m, new DateTime(2026, 1, 6), "تحويل")
                },
                new DateTime(2026, 1, 31), "مكتب تجريبي");

            var doc = ClientStatementReportBuilder.Build(snapshot);
            Assert.Equal(1000m, Metric(doc, "الرصيد المتبقي (وارد − مصروفات مكتب − أتعاب مستحقة)"));
            var data = Ledger(doc).Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, data.Count);
            Assert.Equal(1000m, data[1].Cells[8].Number); // الرصيد الجاري لم يتغير
            Assert.Contains("غير داخل في تعريف رصيد العميل", data[1].Cells[9].Text);
            var notes = doc.Sections.OfType<TextSection>().Single();
            Assert.Contains(notes.Paragraphs, p => p.Contains("أنواع أخرى"));
        }

        [Fact]
        public void WhatsApp_TotalsAndSignsMatchDocument()
        {
            var snapshot = SampleSnapshot();
            var doc = ClientStatementReportBuilder.Build(snapshot);
            string message = ClientStatementReportBuilder.BuildWhatsAppMessage(snapshot);

            Assert.Contains("إجمالي الواردات: *20,000.00 ج.م*", message);
            Assert.Contains("مصروفات/تكاليف المكتب: *1,750.00 ج.م*", message);
            Assert.Contains("الرصيد المتبقي: *18,250.00 ج.م*", message);
            Assert.Contains("+20,000.00 ج.م", message);
            Assert.Contains("-500.00 ج.م", message);
            Assert.Contains("-1,250.00 ج.م", message);
            Assert.Contains("فاتورة PI-42", message);
            // نفس إجماليات المستند بالضبط
            Assert.Equal(Metric(doc, "إجمالي الواردات"),
                ClientStatementReportBuilder.Totals(snapshot).Income);
        }

        [Fact]
        public async Task Generate_HtmlCsvExcel_SameContentAndLiveFormulas()
        {
            var doc = ClientStatementReportBuilder.Build(SampleSnapshot());
            var service = new ExportService();
            string dir = Path.Combine(Path.GetTempPath(),
                "client-statement-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string fileName = service.BuildFileName(doc, ExportFormat.Excel);
                Assert.Contains("عميل_تجريبي", fileName);
                Assert.Contains("2026-01-31", fileName);

                var html = await service.GenerateAsync(doc, ExportFormat.Html,
                    Path.Combine(dir, "statement.html"));
                Assert.True(html.Success, html.ErrorMessage);
                string htmlText = await File.ReadAllTextAsync(html.FilePath!);
                Assert.Contains("PI-42", htmlText);
                Assert.Contains("تسوية: فرق بين مجموع البنود", htmlText);
                Assert.Contains("18,250.00", htmlText);
                Assert.Contains("عدد صفوف دفتر الحركات: 3", htmlText);

                var csv = await service.GenerateAsync(doc, ExportFormat.Csv,
                    Path.Combine(dir, "statement.csv"));
                Assert.True(csv.Success, csv.ErrorMessage);
                string csvText = await File.ReadAllTextAsync(csv.FilePath!);
                Assert.Contains("PI-42", csvText);
                Assert.Contains("18250.00", csvText);

                var excel = await service.GenerateAsync(doc, ExportFormat.Excel,
                    Path.Combine(dir, "statement.xlsx"));
                Assert.True(excel.Success, excel.ErrorMessage);
                using var workbook = new XLWorkbook(excel.FilePath!);
                Assert.NotNull(workbook.Worksheets.FirstOrDefault(w => w.Name == "ملخص الحساب"));
                Assert.NotNull(workbook.Worksheets.FirstOrDefault(w => w.Name == "دفتر الحركات"));
                Assert.NotNull(workbook.Worksheets.FirstOrDefault(w => w.Name == "بنود الفواتير"));
                bool hasLiveSum = workbook.Worksheets
                    .SelectMany(w => w.CellsUsed())
                    .Any(c => c.HasFormula &&
                              c.FormulaA1.Contains("SUM", StringComparison.OrdinalIgnoreCase));
                Assert.True(hasLiveSum, "إجماليات Excel يجب أن تكون صيغ SUM حية");
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
