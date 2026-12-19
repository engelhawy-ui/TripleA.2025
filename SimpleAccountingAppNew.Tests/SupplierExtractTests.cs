using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// مستخلص المقاول من صفحة كشف حساب المورد: اختيار بند
    /// (فاتورة ظاهرة في الكشف) واحد أو أكثر بالفترة والعميل/
    /// المشروع المختارين، ومستند عرض/اعتماد بقيمة كل بند
    /// والمدفوع منه والمتبقي وإجماليات المستخلص، بلا أي تغيير
    /// في البيانات المالية وبلا نموذج مستخلصات محفوظ في البرنامج.
    /// بيانات اصطناعية فقط.
    /// </summary>
    public class SupplierExtractTests
    {
        private static PurchaseInvoice Invoice(
            int id, decimal total,
            PurchaseInvoicePayer payer = PurchaseInvoicePayer.Office,
            string itemDescription = "أعمال خرسانة")
            => new()
            {
                ID = id,
                InvoiceNumber = $"PI-EXT-{id}",
                InvoiceDate = new DateTime(2026, 1, 10).AddDays(id),
                SupplierOrContractorId = 3,
                Client = new Client
                {
                    ID = 5,
                    OwnerName = "عميل تجريبي",
                    PieceNumber = "12",
                    ClientCode = "C-5"
                },
                TotalAmount = total,
                Payer = payer,
                Items = new List<PurchaseInvoiceItem>
                {
                    new()
                    {
                        ID = id * 10, GeneralItem = "خرسانة",
                        ItemDescription = itemDescription,
                        Unit = "م3", Quantity = 2m, UnitPrice = total / 2m
                    }
                }
            };

        private static SupplierPayment Payment(
            int id, decimal amount, int? invoiceId)
            => new()
            {
                ID = id,
                TransactionNumber = $"pay-{id}",
                SupplierOrContractorId = 3,
                Amount = amount,
                PaymentDate = new DateTime(2026, 1, 20),
                PaymentMethod = "كاش",
                PurchaseInvoiceId = invoiceId
            };

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private static string ReadSource(params string[] parts)
            => File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

        // ---------- المدفوع/المتبقي لكل بند ----------

        [Fact]
        public void Lines_PaidAndRemainingPerInvoice_FromLinkedPaymentsOnly()
        {
            var partial = Invoice(1, 1000m);
            var unpaid = Invoice(2, 500m);
            var overpaid = Invoice(3, 400m);
            var lines = SupplierExtractLogic.BuildLines(
                new[] { partial, unpaid, overpaid },
                new[]
                {
                    Payment(11, 300m, 1),
                    Payment(12, 200m, 1),   // دفعتان لنفس الفاتورة تجمعان
                    Payment(13, 450m, 3),   // دفع زائد يظهر متبقيًا سالبًا
                    Payment(14, 999m, null), // غير مرتبطة: لا تُوزَّع
                    Payment(15, 777m, 99)    // لفاتورة غير ظاهرة: لا تدخل
                });

            Assert.Equal(3, lines.Count);
            Assert.Equal((1000m, 500m, 500m),
                (lines[0].Value, lines[0].Paid, lines[0].Remaining));
            Assert.Equal("مسددة جزئيًا", lines[0].StatusText);
            Assert.Equal((500m, 0m, 500m),
                (lines[1].Value, lines[1].Paid, lines[1].Remaining));
            Assert.Equal("غير مسددة", lines[1].StatusText);
            Assert.Equal((400m, 450m, -50m),
                (lines[2].Value, lines[2].Paid, lines[2].Remaining));
            Assert.Equal("مسددة (دفع زائد)", lines[2].StatusText);
            // اسم عرض العميل بالقطعة، وبيان البند من بنود الفاتورة
            Assert.Contains("قطعة 12", lines[0].ClientName);
            Assert.Equal("أعمال خرسانة", lines[0].Description);
            // الافتراضي محدد حتى يكون الإصدار بأقل مدخلات
            Assert.All(lines, line => Assert.True(line.IsSelected));
        }

        [Fact]
        public void Lines_ClientDirectPaidAndPayable()
        {
            var paid = Invoice(1, 800m, PurchaseInvoicePayer.ClientDirectPaid);
            var payable = Invoice(2, 600m, PurchaseInvoicePayer.ClientDirectPayable);
            var lines = SupplierExtractLogic.BuildLines(
                new[] { paid, payable },
                // دفعة مورد مرتبطة بفاتورة عميل مباشرة لا تُحسب مدفوع مكتب
                new[] { Payment(11, 100m, 1), Payment(12, 100m, 2) });

            Assert.Equal((800m, 800m, 0m),
                (lines[0].Value, lines[0].Paid, lines[0].Remaining));
            Assert.Equal("مسددة من العميل مباشرة", lines[0].StatusText);
            Assert.Equal((600m, 0m, 600m),
                (lines[1].Value, lines[1].Paid, lines[1].Remaining));
            Assert.Equal("مستحقة على العميل للمورد", lines[1].StatusText);
        }

        [Fact]
        public void Totals_SelectedOnly_AndSelectAllClearAll()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[] { Invoice(1, 1000m), Invoice(2, 500m), Invoice(3, 250m) },
                new[] { Payment(11, 400m, 1), Payment(12, 500m, 2) });

            // بند واحد محدد
            SupplierExtractLogic.SetAllSelected(lines, false);
            Assert.Equal(new SupplierExtractTotals(0, 0m, 0m, 0m),
                SupplierExtractLogic.Totals(lines));
            lines[0].IsSelected = true;
            Assert.Equal(new SupplierExtractTotals(1, 1000m, 400m, 600m),
                SupplierExtractLogic.Totals(lines));

            // تحديد الكل
            SupplierExtractLogic.SetAllSelected(lines, true);
            Assert.Equal(new SupplierExtractTotals(3, 1750m, 900m, 850m),
                SupplierExtractLogic.Totals(lines));
        }

        // ---------- مستند المستخلص ----------

        [Fact]
        public void Document_HeaderTotalsRowsAndInvoiceItems()
        {
            var lines = SupplierExtractLogic.BuildLines(
                new[]
                {
                    Invoice(1, 1000m),
                    Invoice(2, 500m, PurchaseInvoicePayer.ClientDirectPayable),
                    Invoice(3, 250m) // غير مختار: لا يدخل المستخلص
                },
                new[] { Payment(11, 400m, 1) });
            lines[2].IsSelected = false;
            var selected = lines.Where(l => l.IsSelected).ToList();

            var document = SupplierExtractLogic.BuildDocument(
                "مكتب تجريبي", null, "مقاول تجريبي",
                "عميل تجريبي — قطعة 12 (C-5)",
                new DateTime(2026, 1, 1), new DateTime(2026, 1, 31),
                selected, new DateTime(2026, 2, 1, 9, 0, 0), "مستخدم تجريبي");

            Assert.Empty(document.Validate());
            Assert.Equal("مستخلص مقاول", document.Header.Title);
            Assert.Equal("مقاول تجريبي", document.Header.EntityName);
            Assert.Contains("2026-01-01", document.Header.PeriodText);
            Assert.Contains("2026-01-31", document.Header.PeriodText);
            Assert.Equal(new DateTime(2026, 2, 1, 9, 0, 0), document.Header.IssuedAt);
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("العميل/المشروع: عميل تجريبي"));
            Assert.Contains(document.Header.AppliedFilters,
                f => f.Contains("لا يرحّل قيودًا"));

            // إجماليات: قيمة 1500، مدفوع 400، متبقٍّ 1100
            var summary = Assert.IsType<SummarySection>(document.Sections[0]);
            Assert.Equal(1500m, summary.Metrics[1].Value.Number);
            Assert.Equal(400m, summary.Metrics[2].Value.Number);
            Assert.Equal(1100m, summary.Metrics[3].Value.Number);
            // فصل فواتير المكتب عن العميل المباشرة عند وجودها
            Assert.Contains(summary.Metrics,
                m => m.Label.Contains("دفعها/سيدفعها العميل مباشرة"));

            var table = document.Sections.OfType<TableSection>()
                .Single(t => t.Title == "بنود المستخلص");
            var rows = table.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, rows.Count);
            Assert.Equal("PI-EXT-1", rows[0].Cells[1].Text);
            Assert.Equal((1000m, 400m, 600m),
                (rows[0].Cells[5].Number, rows[0].Cells[6].Number, rows[0].Cells[7].Number));
            Assert.Equal((500m, 0m, 500m),
                (rows[1].Cells[5].Number, rows[1].Cells[6].Number, rows[1].Cells[7].Number));
            // صف إجمالي بخلايا قابلة للجمع فارغة (SUM حية في Excel)
            var total = table.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(ReportValueKind.Empty, total.Cells[5].Kind);
            Assert.Equal(1500m, table.SumDataRows(5));
            Assert.Equal(400m, table.SumDataRows(6));
            Assert.Equal(1100m, table.SumDataRows(7));

            // تفاصيل بنود كل فاتورة مختارة داخل المستخلص
            var groups = document.Sections.OfType<GroupSection>().ToList();
            Assert.Equal(2, groups.Count);
            Assert.Contains(groups, g => g.Title.Contains("PI-EXT-1"));

            // سطر اعتماد صريح بلا ترحيل
            var approval = document.Sections.OfType<TextSection>()
                .Single(s => s.Title == "الاعتماد");
            Assert.Contains(approval.Paragraphs, p => p.Contains("توقيع المقاول"));

            var html = new HtmlReportWriter().BuildHtml(document);
            Assert.Contains("مستخلص مقاول", html);
            Assert.Contains("مقاول تجريبي", html);
            var fileName = new ExportService().BuildFileName(document, ExportFormat.Excel);
            Assert.Contains("2_بند", fileName);
        }

        [Fact]
        public void Document_NoSelectedLineIsExplicitError()
        {
            Assert.Throws<InvalidOperationException>(() =>
                SupplierExtractLogic.BuildDocument(
                    "مكتب", null, "مقاول", null, null, null,
                    new List<SupplierExtractLine>(),
                    DateTime.Now, null));
        }

        // ---------- فحص مصدر: الزر والاختيار ومسار الطباعة/التصدير ----------

        [Fact]
        public void StatementPage_ExtractButtonAndSelectionWindowWiring()
        {
            string xaml = ReadSource("Supplier Account Statement Page XAML.xaml");
            Assert.Contains("x:Name=\"ExtractButton\"", xaml);
            Assert.Contains("Content=\"مستخلص\"", xaml);
            Assert.Contains("Click=\"ExtractButton_Click\"", xaml);
            // قائمة عملاء المورد فقط واسم العرض بالقطعة كما هما، بلا تراجع
            Assert.Contains("DisplayMemberPath=\"DisplayName\"", xaml);

            string page = ReadSource("Supplier Account Statement Page XAML.xaml.cs");
            Assert.Contains("ExtractButton_Click", page);
            // نفس لقطة الكشف لحظة الضغط (فترة وعميل/مشروع حاليان)
            Assert.Contains("var snapshot = CaptureSnapshot();", page);
            Assert.Contains("SupplierExtractSelectionWindow", page);
            Assert.Contains("SupplierExtractLogic.BuildDocument", page);
            // طباعة/تصدير بمسار نافذة الطباعة القائم وسياقَي التدقيق
            Assert.Contains("Views.PrintPreviewWindow", page);
            Assert.Contains("ExportAuditAction.Print", page);
            Assert.Contains("ExportAuditAction.Export", page);
            // قائمة عملاء المورد المتميزين باقية كما عدّلها الوكيل السابق
            Assert.Contains("DistinctStatementClientIds", page);

            string dialog = ReadSource(
                "Views", "SupplierExtractSelectionWindow.xaml");
            Assert.Contains("Content=\"تحديد الكل\"", dialog);
            Assert.Contains("Content=\"إلغاء التحديد\"", dialog);
            Assert.Contains("Binding=\"{Binding IsSelected", dialog);
            Assert.Contains("Content=\"إصدار المستخلص\"", dialog);

            // المستخلص عرض/اعتماد فقط: منطقُه بلا قاعدة بيانات ولا حفظ
            string logic = ReadSource("Services", "SupplierExtractLogic.cs");
            Assert.DoesNotContain("SaveChanges", logic);
            Assert.DoesNotContain("AppDbContext", logic);
        }
    }
}
