using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات تصدير أوتوكاد (تعرف/مقايسة/كميات مستوردة) وفاتورة الشراء
    /// عبر نواة التصدير الموحدة. بيانات اصطناعية فقط — لا قاعدة حقيقية
    /// ولا Drive ولا ملفات رسم.
    /// </summary>
    public class AutoCadPurchaseExportTests
    {
        private static readonly DateTime Issued = new(2026, 12, 13, 10, 0, 0);

        private static string TempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "triplea-autocad-export-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static async Task<string> Generate(ReportDocument doc, ExportFormat format, string dir)
        {
            var result = await new ExportService().GenerateAsync(
                doc, format, Path.Combine(dir, "out." + format.ToString().ToLowerInvariant()));
            Assert.True(result.Success, result.ErrorMessage);
            Assert.NotNull(result.FilePath);
            return result.FilePath!;
        }

        /// <summary>مجموع خلايا صيغة SUM(...) كما سيحسبها Excel.</summary>
        private static decimal SumFormulaReferences(IXLWorksheet sheet, string formula)
        {
            decimal sum = 0m;
            foreach (Match match in Regex.Matches(formula, @"([A-Z]+)(\d+)"))
                sum += (decimal)sheet.Cell(match.Value).GetDouble();
            return sum;
        }

        private static IXLCell SingleFormulaCell(XLWorkbook workbook, string sheetName)
        {
            var sheet = workbook.Worksheet(sheetName);
            return sheet.CellsUsed().Single(c => c.HasFormula);
        }

        // ---------- المقايسة/السلة ----------

        private static List<AutoCADImportPage.BasketLine> BasketLines() => new()
        {
            new() { Description = "طوب أحمر", Unit = "طوبة", Quantity = 1000, UnitPrice = 2.5,
                    Source = "مباني طوب", Explanation = "طوب صافي = 10 × 50 = 500" },
            new() { Description = "أسمنت", Unit = "شيكارة", Quantity = 10, UnitPrice = 300,
                    Source = "مباني طوب", Explanation = "أسمنت = 500 كجم = 10 شيكارة" },
        }; // الإجمالي: 2500 + 3000 = 5500

        private static ReportDocument BasketDoc() => AutoCadBasketReportBuilder.Build(
            BasketLines(), "عميل تجريبي", "C-1", "مورد تجريبي", "مشروع تجريبي",
            Issued, "مكتب تجريبي");

        [Fact]
        public async Task Basket_TypedValues_SourceExplanation_AndLiveSumFormula()
        {
            var doc = BasketDoc();
            Assert.Empty(doc.Validate());
            var table = doc.Sections.OfType<TableSection>().Single();
            var data = table.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(ReportValueKind.Quantity, data[0].Cells[3].Kind);
            Assert.Equal(1000m, data[0].Cells[3].Number);
            Assert.Equal(ReportValueKind.Money, data[0].Cells[5].Kind);
            Assert.Equal(2500m, data[0].Cells[5].Number);
            Assert.Equal("مباني طوب", data[0].Cells[6].Text);
            Assert.Contains("طوب صافي", data[0].Cells[7].Text);
            // خلية الإجمالي فارغة عمدًا ليبني Excel صيغة SUM حية
            var total = table.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(ReportValueKind.Empty, total.Cells[5].Kind);
            Assert.Equal(5500m, table.SumDataRows(5));

            var dir = TempDir();
            try
            {
                var xlsx = await Generate(doc, ExportFormat.Excel, dir);
                using var workbook = new XLWorkbook(xlsx);
                var formula = SingleFormulaCell(workbook, "المقايسة");
                Assert.StartsWith("SUM(", formula.FormulaA1);
                Assert.Equal(5500m, SumFormulaReferences(workbook.Worksheet("المقايسة"), formula.FormulaA1));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public async Task Basket_AllFormatsAgree()
        {
            var doc = BasketDoc();
            var dir = TempDir();
            try
            {
                var html = await File.ReadAllTextAsync(await Generate(doc, ExportFormat.Html, dir));
                Assert.Contains("مقايسة كميات", html);
                Assert.Contains("مباني طوب", html);
                Assert.Contains("5,500.00", html);

                var csv = await File.ReadAllTextAsync(await Generate(doc, ExportFormat.Csv, dir));
                Assert.Contains("طوب أحمر", csv);
                Assert.Contains("5500.00", csv);

                var pdf = await Generate(doc, ExportFormat.Pdf, dir);
                var bytes = await File.ReadAllBytesAsync(pdf);
                Assert.True(bytes.Length > 100);
                Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void Basket_RejectsNegativeAndFreeNames()
        {
            var negative = BasketLines();
            negative[0].Quantity = -5;
            Assert.Contains("بالسالب", AutoCadBasketReportBuilder.Validate(
                negative, "عميل تجريبي", true, "مورد تجريبي", true));

            var negativePrice = BasketLines();
            negativePrice[1].UnitPrice = -1;
            Assert.Contains("بالسالب", AutoCadBasketReportBuilder.Validate(
                negativePrice, "", false, "", false));

            Assert.Contains("لا يطابق عميلًا مسجلًا", AutoCadBasketReportBuilder.Validate(
                BasketLines(), "اسم حر", false, "", false));
            Assert.Contains("لا يطابق موردًا مسجلًا", AutoCadBasketReportBuilder.Validate(
                BasketLines(), "", false, "اسم حر", false));
            Assert.Null(AutoCadBasketReportBuilder.Validate(
                BasketLines(), "عميل تجريبي", true, "مورد تجريبي", true));
            Assert.Null(AutoCadBasketReportBuilder.Validate(
                BasketLines(), "", false, "", false)); // بلا عميل/مورد مسموح
        }

        // ---------- الكميات المستوردة X/Y/Z ----------

        private static List<AutoCADImportService.QuantityItem> Quantities() => new()
        {
            new() { Layer = "DOORS", BlockName = "D1", Description = "باب", Count = 1,
                    X = 1.5, Y = 2.25, Z = 0, Handle = "A1",
                    Attributes = new Dictionary<string, string> { ["TAG"] = "D-01" } },
            new() { Layer = "DOORS", BlockName = "D1", Description = "باب", Count = 1,
                    X = 4.5, Y = 2.25, Z = 3, Handle = "A2" },
            new() { Layer = "WINDOWS", BlockName = "W1", Description = "شباك", Count = 2,
                    X = -1, Y = 7.75, Z = 1.2, Handle = "B1" },
        }; // إجمالي العدد 4، مجموعتان

        [Fact]
        public async Task Quantities_XyzDetail_Grouping_AndLiveTotals()
        {
            var doc = AutoCadQuantitiesReportBuilder.Build(
                Quantities(), "مشروع تجريبي", Issued, "مكتب تجريبي");
            Assert.Empty(doc.Validate());

            var detail = doc.Sections.OfType<TableSection>()
                .Single(t => t.SheetName == "الكميات المستوردة");
            var first = detail.Rows.First(r => r.Kind == ReportRowKind.Data);
            Assert.Equal(1.5m, first.Cells[5].Number);  // X
            Assert.Equal(2.25m, first.Cells[6].Number); // Y
            Assert.Equal(0m, first.Cells[7].Number);    // Z
            Assert.Equal(4m, detail.SumDataRows(4));

            var grouped = doc.Sections.OfType<TableSection>()
                .Single(t => t.SheetName == "تجميع الكميات");
            var groups = grouped.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal(2, groups.Count);
            Assert.Equal(2m, groups.Single(g => g.Cells[0].Text == "DOORS").Cells[4].Number);
            Assert.Equal(4m, grouped.SumDataRows(4));

            var dir = TempDir();
            try
            {
                var xlsx = await Generate(doc, ExportFormat.Excel, dir);
                using var workbook = new XLWorkbook(xlsx);
                Assert.Contains("الكميات المستوردة", workbook.Worksheets.Select(w => w.Name));
                Assert.Contains("تجميع الكميات", workbook.Worksheets.Select(w => w.Name));
                var formula = SingleFormulaCell(workbook, "الكميات المستوردة");
                Assert.Equal(4m, SumFormulaReferences(
                    workbook.Worksheet("الكميات المستوردة"), formula.FormulaA1));

                var html = await File.ReadAllTextAsync(await Generate(doc, ExportFormat.Html, dir));
                Assert.Contains("تجميع الكميات", html);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        // ---------- التعرف متعدد الأوراق ----------

        private static CadRecognitionService.RecognitionResult Recognition() => new()
        {
            FileName = "plan.dxf", UnitsName = "متر", ScaleToMeters = 1,
            BoundsWidthM = 20, BoundsHeightM = 15, TotalEntities = 500,
            Layers = new List<CadRecognitionService.LayerInfo>
            {
                new() { Name = "COLUMNS", EntityCount = 12, EntityTypes = "LINE",
                        Category = CadRecognitionService.CadCategory.Column, Confidence = 90 },
            },
            Columns = new List<CadRecognitionService.DetectedElement>
            {
                new() { Include = true, Name = "C1", Width = 0.3, Depth = 0.6, Count = 8,
                        Source = "طبقة COLUMNS", Confidence = 85 },
                new() { Include = false, Name = "C2", Width = 0.25, Depth = 0.5, Count = 2,
                        Source = "طبقة COLUMNS", Confidence = 70 },
            },
            Walls = new List<CadRecognitionService.WallGroup>
            {
                new() { Include = true, ThicknessCm = 25, Classification = "طوبة",
                        Wythes = 2, TotalLength = 40.5, Segments = 6,
                        Source = "هندسة", Confidence = 80 },
            },
            Schedules = new List<CadRecognitionService.ScheduleTable>
            {
                new() { Title = "جدول أعمدة", Kind = "أعمدة", Confidence = 95,
                        Headers = new List<string> { "الرمز", "العدد" },
                        Rows = new List<List<string>> { new() { "C1", "8" } } },
                new() { Title = "جدول أعمدة آخر", Kind = "أعمدة", Confidence = 90,
                        Headers = new List<string> { "الرمز", "العدد" },
                        Rows = new List<List<string>> { new() { "C2", "2" } } },
            },
        };

        [Fact]
        public async Task Recognition_IncludeColumn_TypedValues_UniqueSheets_AndEstimate()
        {
            var calc = new QuantityCalculatorService.CalcResult();
            calc.Breakdown.Add("حجم خرسانة الأعمدة = 8 × 0.3 × 0.6 × 3 = 4.32 م³");
            calc.Lines.Add(new QuantityCalculatorService.EstimateLine
                { Description = "خرسانة أعمدة", Unit = "م³", Quantity = 4.32, UnitPrice = 3000 });

            var prices = new List<PriceBookService.PriceBookItem>
            {
                new() { Key = "concrete", NameAr = "خرسانة", UnitAr = "م³", LastPrice = 3000 },
            };
            var doc = AutoCadRecognitionReportBuilder.Build(
                Recognition(), prices, calc,
                new List<string> { "ارتفاع العمود: 3 م" }, Issued, "مكتب تجريبي");
            Assert.Empty(doc.Validate());

            var columns = doc.Sections.OfType<TableSection>().Single(t => t.Title == "الأعمدة");
            var rows = columns.Rows.Where(r => r.Kind == ReportRowKind.Data).ToList();
            Assert.Equal("تضمين", columns.Columns[0].Title);
            Assert.Equal("نعم", rows[0].Cells[0].Text);
            Assert.Equal("لا", rows[1].Cells[0].Text);
            Assert.Equal(ReportValueKind.Quantity, rows[0].Cells[2].Kind);
            Assert.Equal(0.3m, rows[0].Cells[2].Number);
            Assert.Equal(ReportValueKind.Percent, rows[0].Cells[^2].Kind);

            var estimate = doc.Sections.OfType<TableSection>()
                .Single(t => t.SheetName == "المقايسة");
            Assert.Equal(12960m, estimate.SumDataRows(5));

            var dir = TempDir();
            try
            {
                var xlsx = await Generate(doc, ExportFormat.Excel, dir);
                using var workbook = new XLWorkbook(xlsx);
                var names = workbook.Worksheets.Select(w => w.Name).ToList();
                Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
                Assert.Contains("الأعمدة", names);
                Assert.Contains("المقايسة", names);
                // جدولان مكتشفان من نفس النوع لا ينهاران ولا يتكدسان في ورقة واحدة
                Assert.Equal(2, names.Count(n => n.StartsWith("جدول أعمدة")));
                var formula = workbook.Worksheet("المقايسة").CellsUsed()
                    .Single(c => c.HasFormula);
                Assert.Equal(12960m, SumFormulaReferences(workbook.Worksheet("المقايسة"), formula.FormulaA1));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void Recognition_StaleCalc_ExportsWithoutEstimate_ButSaysSo()
        {
            // بصمة مرحلة 0: بلا نتيجة حالية يمرّر المعالج calc=null
            var doc = AutoCadRecognitionReportBuilder.Build(
                Recognition(), new List<PriceBookService.PriceBookItem>(), null,
                new List<string>(), Issued, "مكتب تجريبي");
            Assert.Empty(doc.Validate());
            Assert.DoesNotContain(doc.Sections.OfType<TableSection>(),
                t => t.SheetName == "المقايسة");
            var note = doc.Sections.OfType<TextSection>()
                .Single(t => t.Title == "المقايسة غير مشمولة");
            Assert.Contains("لم تُصدَّر أي مقايسة", note.Paragraphs[0]);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("غير مشمولة"));
        }

        // ---------- فاتورة الشراء ----------

        private static PurchaseInvoice InvoiceWithItems() => new()
        {
            ID = 7, InvoiceNumber = "PI-7", InvoiceDate = new DateTime(2026, 12, 1),
            TotalAmount = 950m, IsPaid = false, Notes = "تسليم للموقع",
            Items = new List<PurchaseInvoiceItem>
            {
                new() { GeneralItem = "حديد", ItemDescription = "حديد 12 مم", Unit = "طن",
                        Quantity = 0.5m, UnitPrice = 1000m },   // 500
                new() { GeneralItem = "أسمنت", ItemDescription = "أسمنت 50 كجم", Unit = "شيكارة",
                        Quantity = 10m, UnitPrice = 50m },       // 500
            }
        }; // مجموع البنود 1000، الإجمالي 950 → تسوية -50

        [Fact]
        public async Task PurchaseInvoice_Items_Reconciliation_AndPaymentStatus()
        {
            var doc = PurchaseInvoiceReportBuilder.Build(
                InvoiceWithItems(), "مورد تجريبي", "عميل تجريبي", paidAmount: 400m,
                Issued, "مكتب تجريبي");
            Assert.Empty(doc.Validate());
            // الترويسة عنوان فقط: لا جهة/فترة/فلاتر تكرر جدول
            // البيانات؛ رقم الفاتورة مرجع تدقيق لا يُرسم وحده.
            Assert.True(string.IsNullOrEmpty(doc.Header.EntityName));
            Assert.True(string.IsNullOrEmpty(doc.Header.PeriodText));
            Assert.Empty(doc.Header.AppliedFilters);
            Assert.Equal("PI-7", doc.Header.EntityCode);

            var summary = doc.Sections.OfType<SummarySection>().Single();
            Assert.Equal("مدفوعة جزئيًا",
                summary.Metrics.Single(m => m.Label == "حالة الدفع").Value.Text);
            Assert.Equal(550m, summary.Metrics.Single(m => m.Label == "المتبقي").Value.Number);
            Assert.Equal(-50m, summary.Metrics
                .Single(m => m.Label.StartsWith("تسوية")).Value.Number);

            var table = doc.Sections.OfType<TableSection>().Single();
            Assert.Equal(1000m, table.SumDataRows(6));
            var subtotal = table.Rows.Single(r => r.Kind == ReportRowKind.Subtotal);
            Assert.Equal(ReportValueKind.Empty, subtotal.Cells[6].Kind); // SUM حية
            var recon = table.Rows.Single(r => r.Kind == ReportRowKind.Reconciliation);
            Assert.Equal(-50m, recon.Cells[6].Number);
            var total = table.Rows.Single(r => r.Kind == ReportRowKind.Total);
            Assert.Equal(950m, total.Cells[6].Number);
            // مجموع البنود + التسوية = إجمالي الفاتورة
            Assert.Equal(total.Cells[6].Number, table.SumDataRows(6) + recon.Cells[6].Number);

            var dir = TempDir();
            try
            {
                var xlsx = await Generate(doc, ExportFormat.Excel, dir);
                using var workbook = new XLWorkbook(xlsx);
                var formula = SingleFormulaCell(workbook, "فاتورة الشراء");
                Assert.Equal(1000m, SumFormulaReferences(
                    workbook.Worksheet("فاتورة الشراء"), formula.FormulaA1));

                var html = await File.ReadAllTextAsync(await Generate(doc, ExportFormat.Html, dir));
                Assert.Contains("فاتورة شراء PI-7", html);
                Assert.Contains("تسوية", html);
                Assert.Contains("950.00", html);

                var pdf = await Generate(doc, ExportFormat.Pdf, dir);
                Assert.True(new FileInfo(pdf).Length > 100);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void PurchaseInvoice_ExactTotal_HasNoReconciliationRow()
        {
            var invoice = InvoiceWithItems();
            invoice.TotalAmount = 1000m;
            invoice.IsPaid = true;
            var doc = PurchaseInvoiceReportBuilder.Build(
                invoice, "مورد تجريبي", null, paidAmount: 1000m, Issued, "مكتب تجريبي");
            var table = doc.Sections.OfType<TableSection>().Single();
            Assert.DoesNotContain(table.Rows, r => r.Kind == ReportRowKind.Reconciliation);
            var summary = doc.Sections.OfType<SummarySection>().Single();
            Assert.Equal("مدفوعة بالكامل",
                summary.Metrics.Single(m => m.Label == "حالة الدفع").Value.Text);
            Assert.Equal(0m, summary.Metrics.Single(m => m.Label == "المتبقي").Value.Number);
        }

        [Fact]
        public async Task PurchaseInvoice_NoItems_ShowsExplicitTotalAndNote()
        {
            var invoice = new PurchaseInvoice
            {
                ID = 8, InvoiceNumber = "PI-8", InvoiceDate = new DateTime(2026, 12, 2),
                TotalAmount = 5000m, IsPaid = false,
                Items = new List<PurchaseInvoiceItem>()
            };
            var doc = PurchaseInvoiceReportBuilder.Build(
                invoice, "مورد تجريبي", null, paidAmount: 0m, Issued, "مكتب تجريبي");
            Assert.Empty(doc.Validate());
            var table = doc.Sections.OfType<TableSection>().Single();
            Assert.DoesNotContain(table.Rows, r => r.Kind == ReportRowKind.Data);
            Assert.Contains(table.Rows, r => r.Kind == ReportRowKind.Note);
            Assert.Equal(5000m,
                table.Rows.Single(r => r.Kind == ReportRowKind.Total).Cells[6].Number);
            Assert.Contains("لا توجد بنود مسجلة", table.EmptyText);

            var dir = TempDir();
            try
            {
                var html = await File.ReadAllTextAsync(await Generate(doc, ExportFormat.Html, dir));
                Assert.Contains("لا توجد بنود مسجلة", html);
                Assert.Contains("5,000.00", html);
                var xlsx = await Generate(doc, ExportFormat.Excel, dir);
                Assert.True(new FileInfo(xlsx).Length > 0);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public async Task PurchaseInvoice_HeaderTitleOnly_DataOnce_AndNoDeepFreeze()
        {
            var doc = PurchaseInvoiceReportBuilder.Build(
                InvoiceWithItems(), "مورد تجريبي", "عميل تجريبي", paidAmount: 400m,
                Issued, "مكتب تجريبي", userName: "مستخدم تجريبي",
                hasUnsavedChanges: true);
            Assert.Empty(doc.Validate());

            // الترويسة: عنوان + إصدار/مستخدم فقط، وتنبيه غير
            // المحفوظ وحده في الأسطر لأنه غير مكرر في الجدول.
            Assert.Equal("فاتورة شراء PI-7", doc.Header.Title);
            Assert.True(string.IsNullOrEmpty(doc.Header.EntityName));
            Assert.True(string.IsNullOrEmpty(doc.Header.PeriodText));
            var warning = Assert.Single(doc.Header.AppliedFilters);
            Assert.Contains("غير محفوظة", warning);
            Assert.Equal(Issued, doc.Header.IssuedAt);
            Assert.Equal("مستخدم تجريبي", doc.Header.UserName);

            // كل بيان مرة واحدة في جدول «بيانات الفاتورة»، وعدد
            // البنود انتقل إليه بدل حذفه مع أسطر الترويسة.
            var summary = doc.Sections.OfType<SummarySection>().Single();
            Assert.Equal("بيانات الفاتورة", summary.Title);
            Assert.Equal(2m, summary.Metrics
                .Single(m => m.Label == "عدد البنود").Value.Number);
            Assert.Equal("مورد تجريبي", summary.Metrics
                .Single(m => m.Label == "المورد").Value.Text);

            var dir = TempDir();
            try
            {
                // HTML (نفس مستند الطباعة/التصدير): المورد والتاريخ
                // مرة واحدة، بلا سطرَي «الجهة/الفترة» المكررين،
                // وتاريخ الإصدار/المستخدم باقيان في الترويسة.
                var html = await File.ReadAllTextAsync(
                    await Generate(doc, ExportFormat.Html, dir));
                Assert.Equal(1, Regex.Matches(html, "مورد تجريبي").Count);
                // صيغة التاريخ الموحدة في كل المخرجات yyyy-MM-dd
                Assert.Equal(1, Regex.Matches(html, "2026-12-01").Count);
                Assert.DoesNotContain("الجهة:", html);
                Assert.DoesNotContain("الفترة:", html);
                Assert.Contains("تاريخ الإصدار:", html);
                Assert.Contains("مستخدم تجريبي", html);

                // Excel: ورقة مكدسة (ملخص فوق جدول البنود) بلا
                // تجميد عميق يحرّك العرض مع الأسهم، والتنسيق
                // والفلتر والصيغة الحية كما هي.
                var xlsx = await Generate(doc, ExportFormat.Excel, dir);
                using var workbook = new XLWorkbook(xlsx);
                var sheet = workbook.Worksheet("فاتورة الشراء");
                Assert.Equal(0, sheet.SheetView.SplitRow);
                Assert.NotNull(sheet.AutoFilter);
                Assert.Contains(sheet.CellsUsed(), c => c.HasFormula);
                var allText = string.Join("|",
                    sheet.CellsUsed().Select(c => c.GetString()));
                Assert.Equal(1, Regex.Matches(allText, "مورد تجريبي").Count);
                Assert.Contains("عدد البنود", allText);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }
    }
}
