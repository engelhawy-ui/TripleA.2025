using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات بناء مستندات الموردين لنواة التصدير (مرحلة 2) على بيانات
    /// اصطناعية فقط: فاتورة ببنود وتسوية، افتتاحي ورصيد جارٍ، وحالة فارغة.
    /// </summary>
    public class SupplierStatementExportTests
    {
        private static PurchaseInvoice InvoiceWithItems(decimal totalAmount = 1250m)
        {
            return new PurchaseInvoice
            {
                ID = 7,
                InvoiceNumber = "PI-TEST-7",
                InvoiceDate = new DateTime(2026, 1, 10),
                SupplierOrContractorId = 3,
                Client = new Client { ID = 5, OwnerName = "عميل تجريبي" },
                TotalAmount = totalAmount,
                Items = new List<PurchaseInvoiceItem>
                {
                    new()
                    {
                        ID = 1, GeneralItem = "خرسانة", ItemDescription = "أسمنت",
                        Unit = "طن", Quantity = 2m, UnitPrice = 400m
                    },
                    new()
                    {
                        ID = 2, GeneralItem = "خرسانة", ItemDescription = "رمل",
                        Unit = "م3", Quantity = 3m, UnitPrice = 100m
                    }
                }
            };
        }

        private static SupplierStatementSnapshot StatementSnapshot(
            decimal opening = 500m,
            List<PurchaseInvoice>? invoices = null,
            List<SupplierPayment>? payments = null)
        {
            return new SupplierStatementSnapshot
            {
                OfficeName = "مكتب تجريبي",
                SupplierName = "مورد تجريبي",
                ClientFilterName = "عميل تجريبي",
                FromDate = new DateTime(2026, 1, 1),
                ToDate = new DateTime(2026, 1, 31),
                OpeningBalance = opening,
                Invoices = invoices ?? new List<PurchaseInvoice>(),
                Payments = payments ?? new List<SupplierPayment>(),
                IssuedAt = new DateTime(2026, 2, 1, 9, 0, 0),
                UserName = "مستخدم تجريبي"
            };
        }

        [Fact]
        public void Statement_InvoiceItemsSubtotalAndExplicitReconciliation()
        {
            var invoice = InvoiceWithItems(); // بنود 800+300=1100، إجمالي معتمد 1250
            var document = SupplierStatementReportBuilder.Build(
                StatementSnapshot(invoices: new List<PurchaseInvoice> { invoice }));

            Assert.Empty(document.Validate());
            var group = Assert.IsType<GroupSection>(
                document.Sections.Single(s => s is GroupSection));
            Assert.Equal("بنود الفواتير", group.SheetName);
            Assert.Contains("PI-TEST-7", group.Title);
            Assert.Contains("عميل تجريبي", group.Subtitle);
            Assert.Contains("10/01/2026", group.Subtitle);

            var table = Assert.IsType<TableSection>(group.Children.Single());
            var dataRows = table.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, dataRows.Count);
            Assert.Equal("أسمنت", dataRows[0].Cells[1].Text);
            Assert.Equal(2m, dataRows[0].Cells[3].Number);
            Assert.Equal(400m, dataRows[0].Cells[4].Number);
            Assert.Equal(800m, dataRows[0].Cells[5].Number);
            Assert.Equal(300m, dataRows[1].Cells[5].Number);

            // مجموع فرعي فارغ الخلية القابلة للجمع (صيغة SUM حية في Excel)
            var subtotal = table.Rows.Single(r => r.Kind == ReportRowKind.Subtotal);
            Assert.Equal(ReportValueKind.Empty, subtotal.Cells[5].Kind);
            Assert.Equal(1100m, table.SumDataRows(5));

            // تسوية صريحة بالفرق بين الإجمالي المعتمد ومجموع البنود
            var reconciliation = table.Rows.Single(r => r.Kind == ReportRowKind.Reconciliation);
            Assert.Contains("تسوية صريحة", reconciliation.Cells[4].Text);
            Assert.Equal(150m, reconciliation.Cells[5].Number);

            var total = table.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(1250m, total.Cells[5].Number);
        }

        [Fact]
        public void Statement_InvoiceWithoutItemsGetsNoteAndApprovedTotal()
        {
            var invoice = InvoiceWithItems(totalAmount: 900m);
            invoice.Items = new List<PurchaseInvoiceItem>();
            var document = SupplierStatementReportBuilder.Build(
                StatementSnapshot(invoices: new List<PurchaseInvoice> { invoice }));

            Assert.Empty(document.Validate());
            var group = Assert.IsType<GroupSection>(
                document.Sections.Single(s => s is GroupSection));
            var table = Assert.IsType<TableSection>(group.Children.Single());
            var note = table.Rows.Single(r => r.Kind == ReportRowKind.Note);
            Assert.Contains("لا توجد بنود مسجلة", note.Cells[0].Text);
            Assert.DoesNotContain(table.Rows, r => r.Kind == ReportRowKind.Reconciliation);
            Assert.Equal(900m,
                table.Rows.Single(r => r.Kind == ReportRowKind.Total).Cells[5].Number);
        }

        [Fact]
        public void Statement_OpeningDebitCreditAndRunningBalance()
        {
            var invoice = InvoiceWithItems(); // مدين 1250
            var payment = new SupplierPayment
            {
                ID = 11,
                TransactionNumber = "pay-11",
                SupplierOrContractorId = 3,
                Amount = 1000m,
                PaymentDate = new DateTime(2026, 1, 20),
                PaymentMethod = "كاش",
                PurchaseInvoice = invoice
            };
            var document = SupplierStatementReportBuilder.Build(StatementSnapshot(
                opening: 500m,
                invoices: new List<PurchaseInvoice> { invoice },
                payments: new List<SupplierPayment> { payment }));

            Assert.Empty(document.Validate());

            // ملخص: افتتاحي 500 + مدين 1250 − دائن 1000 = رصيد 750
            var summary = Assert.IsType<SummarySection>(document.Sections[0]);
            Assert.Equal(
                new decimal?[] { 500m, 1250m, 1000m, 750m },
                summary.Metrics.Select(m => m.Value.Number).ToArray());

            // قسما الفواتير المستحقة ثم الدفعات، برصيد جارٍ من الافتتاحي
            var invoicesTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الفواتير المستحقة");
            Assert.Equal(ReportRowKind.Reconciliation, invoicesTable.Rows[0].Kind);
            Assert.Equal(500m, invoicesTable.Rows[0].Cells[5].Number);
            var invoiceRow = invoicesTable.Rows.Single(r => r.Kind == ReportRowKind.Data);
            Assert.Equal(1250m, invoiceRow.Cells[4].Number);
            Assert.Equal(1750m, invoiceRow.Cells[5].Number); // 500+1250
            Assert.Equal(1250m, invoicesTable.SumDataRows(4));

            var paymentsTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الدفعات");
            var paymentRow = paymentsTable.Rows.Single(r => r.Kind == ReportRowKind.Data);
            Assert.Equal(1000m, paymentRow.Cells[4].Number);
            Assert.Equal(750m, paymentRow.Cells[5].Number); // 1750−1000
            var totalRow = paymentsTable.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(ReportValueKind.Empty, totalRow.Cells[4].Kind);
            Assert.Equal(750m, totalRow.Cells[5].Number);
            Assert.Equal(1000m, paymentsTable.SumDataRows(4));

            // الفلاتر وعدد الصفوف في الترويسة واسم الملف
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("المورد: مورد تجريبي"));
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("عدد صفوف الكشف: 2"));
            var fileName = new ExportService().BuildFileName(document, ExportFormat.Excel);
            Assert.Contains("2_حركة", fileName);
            Assert.EndsWith(".xlsx", fileName);
        }

        [Fact]
        public void Statement_EmptyPeriodIsExplicitNotSilent()
        {
            var document = SupplierStatementReportBuilder.Build(
                StatementSnapshot(opening: 0m));

            Assert.Empty(document.Validate());
            var summary = Assert.IsType<SummarySection>(document.Sections[0]);
            Assert.All(summary.Metrics, m => Assert.Equal(0m, m.Value.Number));

            var invoicesTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الفواتير المستحقة");
            Assert.Contains("لا توجد فواتير مستحقة", invoicesTable.EmptyText);
            var paymentsTable = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "الدفعات");
            Assert.Contains("لا توجد دفعات", paymentsTable.EmptyText);

            var invoiceSection = Assert.IsType<TextSection>(document.Sections[^1]);
            Assert.Contains("لا توجد فواتير", invoiceSection.Paragraphs.Single());
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("عدد صفوف الكشف: 0"));
        }

        [Fact]
        public void Statement_HtmlCarriesItemsReconciliationAndFilters()
        {
            var document = SupplierStatementReportBuilder.Build(StatementSnapshot(
                invoices: new List<PurchaseInvoice> { InvoiceWithItems() }));
            var html = new HtmlReportWriter().BuildHtml(document);
            Assert.Contains("كشف حساب المورد", html);
            Assert.Contains("أسمنت", html);
            Assert.Contains("تسوية صريحة", html);
            Assert.Contains("عدد صفوف الكشف: 1", html);
        }

        [Fact]
        public void Payments_TotalRowCountAndVisibleSummaryTotal()
        {
            var supplier = new SupplierOrContractor { ID = 3, Name = "مورد تجريبي" };
            var snapshot = new SupplierPaymentsSnapshot
            {
                OfficeName = "مكتب تجريبي",
                ScopeDescription = "المدفوعات المطابقة للفلاتر الحالية (من 01/01/2026 إلى 31/01/2026)",
                PeriodText = "من 01/01/2026 إلى 31/01/2026",
                TotalPaymentsCount = 5,
                IssuedAt = new DateTime(2026, 2, 1, 9, 0, 0),
                Payments = new List<SupplierPayment>
                {
                    new()
                    {
                        ID = 2, TransactionNumber = "pay-02", Amount = 700m,
                        PaymentDate = new DateTime(2026, 1, 20), PaymentMethod = "محفظة",
                        SupplierOrContractor = supplier,
                        Client = new Client { OwnerName = "عميل تجريبي" },
                        PurchaseInvoice = new PurchaseInvoice { InvoiceNumber = "PI-TEST-7" }
                    },
                    new()
                    {
                        ID = 1, TransactionNumber = "pay-01", Amount = 300m,
                        PaymentDate = new DateTime(2026, 1, 10), PaymentMethod = "كاش",
                        SupplierOrContractor = supplier
                    }
                }
            };

            var document = SupplierPaymentsReportBuilder.Build(snapshot);
            Assert.Empty(document.Validate());
            Assert.Equal("مورد تجريبي", document.Header.EntityName);
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("عدد الصفوف: 2 من 5"));

            var summary = Assert.IsType<SummarySection>(document.Sections[0]);
            Assert.Equal(1000m, summary.Metrics[^1].Value.Number);

            var table = document.Sections.OfType<TableSection>().Single();
            Assert.Equal(2, table.Rows.Count(r => r.Kind == ReportRowKind.Data));
            Assert.Equal("PI-TEST-7", table.Rows[0].Cells[3].Text);
            var totalRow = table.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(ReportValueKind.Empty, totalRow.Cells[4].Kind); // SUM حية
            Assert.Equal(1000m, table.SumDataRows(4));

            var fileName = new ExportService().BuildFileName(document, ExportFormat.Pdf);
            Assert.Contains("2_صف", fileName);
            Assert.EndsWith(".pdf", fileName);
        }

        [Fact]
        public void Payments_EmptyScopeIsExplicitNotSilent()
        {
            var document = SupplierPaymentsReportBuilder.Build(new SupplierPaymentsSnapshot
            {
                OfficeName = "مكتب تجريبي",
                ScopeDescription = "كل المدفوعات (بدون فلاتر)",
                PeriodText = "كل الفترات (بدون فلاتر)",
                TotalPaymentsCount = 0
            });

            Assert.Empty(document.Validate());
            var table = document.Sections.OfType<TableSection>().Single();
            Assert.Empty(table.Rows);
            Assert.Contains("لا توجد مدفوعات", table.EmptyText);
            var summary = Assert.IsType<SummarySection>(document.Sections[0]);
            Assert.Equal(0m, summary.Metrics[^1].Value.Number);
        }
    }
}
