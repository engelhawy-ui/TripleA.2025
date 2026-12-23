using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ClosedXML.Excel;
using OxyPlot.Series;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات توصيل «التقارير المتقدمة» بنواة التصدير الموحدة —
    /// بيانات اصطناعية فقط، بلا قاعدة حقيقية ولا واجهة.
    /// الفترة التجريبية: 2026-01-01 إلى 2026-04-30 (فبراير وأبريل
    /// بلا معاملات عمدًا)، مع صفوف خارج الفترة يجب ألا تتسلل لأي قسم.
    /// </summary>
    public class AdvancedReportsExportTests
    {
        // PNG صالح 1×1 — بديل اصطناعي عن صورة الرسم في اختبارات المستند.
        private static readonly byte[] FakePng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

        private static AdvancedReportsSnapshot SampleSnapshot() => new()
        {
            FromDate = new DateTime(2026, 1, 1),
            ToDate = new DateTime(2026, 4, 30),
            TreasuryRows = new List<AdvancedTreasuryRow>
            {
                new() { Date = new DateTime(2026, 1, 5), Type = TransactionType.Income, Amount = 10000m, Description = "وارد تجريبي" },
                new() { Date = new DateTime(2026, 1, 6), Type = TransactionType.Expense, Amount = 3000m, Description = "مصروف تجريبي" },
                new() { Date = new DateTime(2026, 3, 10), Type = TransactionType.CustomerPayment, Amount = 5000m },
                new() { Date = new DateTime(2026, 3, 11), Type = TransactionType.PaySupplier, Amount = 2000m },
                // خارج الفترة — فترة ثانية يجب ألا تختلط بالملف
                new() { Date = new DateTime(2026, 5, 1), Type = TransactionType.Income, Amount = 99999m },
                new() { Date = new DateTime(2025, 12, 31), Type = TransactionType.Expense, Amount = 8888m },
            },
            TransactionRows = new List<AdvancedTransactionRow>
            {
                new() { Date = new DateTime(2026, 1, 15), Type = TransactionType.Income, Amount = 8000m, ClientId = 1, ClientName = "عميل تجريبي أول" },
                new() { Date = new DateTime(2026, 1, 16), Type = TransactionType.OfficeExpense, Amount = 1000m },
                new() { Date = new DateTime(2026, 3, 20), Type = TransactionType.Deposit, Amount = 4000m, ClientId = 2, ClientName = "عميل تجريبي ثانٍ" },
                new() { Date = new DateTime(2026, 3, 21), Type = TransactionType.Expense, Amount = 500m },
                new() { Date = new DateTime(2026, 3, 22), Type = TransactionType.CostOfPurchase, Amount = 1500m },
                new() { Date = new DateTime(2026, 5, 2), Type = TransactionType.Income, Amount = 7777m, ClientId = 1, ClientName = "عميل تجريبي أول" },
            },
            InvoiceRows = new List<AdvancedInvoiceRow>
            {
                new() { Date = new DateTime(2026, 1, 20), InvoiceNumber = "PI-T1", SupplierId = 1, SupplierName = "مورد تجريبي أول", IsPaid = true, TotalAmount = 6000m },
                new() { Date = new DateTime(2026, 3, 25), InvoiceNumber = "PI-T2", SupplierId = 1, SupplierName = "مورد تجريبي أول", IsPaid = false, TotalAmount = 2000m },
                new() { Date = new DateTime(2026, 3, 26), InvoiceNumber = "PI-T3", SupplierId = 2, SupplierName = "مورد تجريبي ثانٍ", IsPaid = false, TotalAmount = 9000m },
                new() { Date = new DateTime(2026, 5, 3), InvoiceNumber = "PI-T4", SupplierId = 2, SupplierName = "مورد تجريبي ثانٍ", IsPaid = false, TotalAmount = 5555m },
            }
        };

        private static (AdvancedReportsSnapshot Snapshot, AdvancedReportsAnalytics Analytics) Sample()
        {
            var snapshot = SampleSnapshot();
            return (snapshot, AdvancedReportsReportBuilder.Compute(snapshot));
        }

        private static ReportDocument BuildSample(bool withCharts = true)
        {
            var (snapshot, analytics) = Sample();
            return AdvancedReportsReportBuilder.Build(
                snapshot, analytics,
                officeName: "مكتب تجريبي", logoPath: null,
                issuedAt: new DateTime(2026, 12, 13, 18, 30, 0),
                monthlyChartPng: withCharts ? FakePng : null,
                categoryChartPng: withCharts ? FakePng : null);
        }

        [Fact]
        public void Compute_SourcesStaySeparate_AndOutsidePeriodRowsNeverLeak()
        {
            var (_, a) = Sample();

            // البطاقات من حركات الخزينة فقط: 10000+5000 / 3000+2000
            Assert.Equal(15000m, a.SummaryIncome);
            Assert.Equal(5000m, a.SummaryExpense);
            Assert.Equal(10000m, a.SummaryNet);
            Assert.Equal(4, a.SummaryTransactionCount);

            // التحليلات من المعاملات فقط — أرقام مختلفة عمدًا عن البطاقات
            Assert.Equal(5, a.TransactionCount);
            Assert.Equal(12000m, a.Monthly.Sum(m => m.Income));
            Assert.Equal(3000m, a.Monthly.Sum(m => m.Expense));

            // الفواتير للعلم: 6000+2000+9000، لا تُضاف لأي مصروفات
            Assert.Equal(17000m, a.PurchaseInvoicesTotal);
            Assert.Equal(3, a.InvoiceCount);
            Assert.Equal(5000m, a.SummaryExpense);

            // لا أثر لصفوف الفترة الثانية في أي تفصيل
            Assert.DoesNotContain(a.TreasuryDetail, r => r.Amount is 99999m or 8888m);
            Assert.DoesNotContain(a.InvoiceDetail, r => r.InvoiceNumber == "PI-T4");
            Assert.Equal(8000m, a.TopClients[0].TotalIncome); // بلا 7777 الخارجية
        }

        [Fact]
        public void Compute_MissingMonthsAppearAsZeros_InCompleteSeries()
        {
            var (_, a) = Sample();

            Assert.Equal(4, a.Monthly.Count);
            Assert.Equal(new[] { "يناير 2026", "فبراير 2026", "مارس 2026", "أبريل 2026" },
                a.Monthly.Select(m => m.Month).ToArray());

            var february = a.Monthly[1];
            Assert.Equal(0m, february.Income);
            Assert.Equal(0m, february.Expense);
            Assert.Equal(0m, february.NetProfit);
            Assert.Equal(0, february.TransactionCount);

            Assert.Equal(7000m, a.Monthly[0].NetProfit);
            Assert.Equal(87.5, a.Monthly[0].ProfitPercentage);
            Assert.Equal(2000m, a.Monthly[2].NetProfit);
            Assert.Equal(50, a.Monthly[2].ProfitPercentage);

            // الرسم الشهري يأخذ الأشهر الأربعة بنقطة صفرية لفبراير
            var model = AdvancedReportsReportBuilder.CreateMonthlyPlotModel(a.Monthly);
            var income = model.Series.OfType<LineSeries>().First();
            Assert.Equal(4, income.Points.Count);
            Assert.Equal(0, income.Points[1].Y);
        }

        [Fact]
        public void Compute_CategoryPercentages_AndPieLabelUsesShareNotAmount()
        {
            var (_, a) = Sample();

            Assert.Equal(3000m, a.CategoryTotal);
            Assert.Equal(3, a.Categories.Count);
            Assert.Equal("تكلفة المشتريات", a.Categories[0].Category);
            Assert.Equal(1500m, a.Categories[0].Amount);
            Assert.Equal(0.5, a.Categories[0].Percentage, precision: 10);
            Assert.Contains(a.Categories, c => c.Category == "مصروفات عامة" && c.Amount == 500m);
            Assert.Equal(1.0, a.Categories.Sum(c => c.Percentage), precision: 10);

            // {0} قيمة، {1} تسمية، {2} نسبة — القديم {0:P1} كان يعرض
            // المبلغ نفسه كنسبة مئوية خاطئة.
            var model = AdvancedReportsReportBuilder.CreateCategoryPlotModel(a.Categories);
            var pie = model.Series.OfType<PieSeries>().Single();
            Assert.Equal("{1} - {2:P1}", pie.OutsideLabelFormat);
            Assert.Equal(3, pie.Slices.Count);
            Assert.Equal(1500, pie.Slices[0].Value);
        }

        [Fact]
        public void Compute_TopClientsAndSuppliers_RankedWithTotalsBeforeLimit()
        {
            var (_, a) = Sample();

            // تعريف v02.16.02: إيراد العميل المحصّل (وارد + دفع عميل
            // فقط) وذوو الإيراد الموجب وحدهم — العميل الثاني حركته
            // إيداع 4,000 فقط فلا يظهر، رغم بقاء إيداعه في دخل
            // التحليل الشهري العام.
            Assert.Equal(1, a.TopClientsTotalCount);
            Assert.Single(a.TopClients);
            Assert.Equal("عميل تجريبي أول", a.TopClients[0].ClientName);
            Assert.Equal(8000m, a.TopClients[0].TotalIncome);
            Assert.Equal(8000m, a.TopClients[0].TotalAmount);
            Assert.DoesNotContain(a.TopClients,
                c => c.ClientName == "عميل تجريبي ثانٍ");

            // دفع عميل محصّل يدخله الترتيب ويقدّمه على الأول
            var withPayment = SampleSnapshot();
            withPayment.TransactionRows.Add(new AdvancedTransactionRow
            {
                Date = new DateTime(2026, 3, 23),
                Type = TransactionType.CustomerPayment,
                Amount = 9000m,
                ClientId = 2,
                ClientName = "عميل تجريبي ثانٍ"
            });
            var ranked = AdvancedReportsReportBuilder.Compute(withPayment);
            Assert.Equal(2, ranked.TopClientsTotalCount);
            Assert.Equal("عميل تجريبي ثانٍ", ranked.TopClients[0].ClientName);
            Assert.Equal(9000m, ranked.TopClients[0].TotalIncome);
            Assert.Equal("عميل تجريبي أول", ranked.TopClients[1].ClientName);

            Assert.Equal(2, a.TopSuppliersTotalCount);
            Assert.Equal("مورد تجريبي ثانٍ", a.TopSuppliers[0].SupplierName);
            Assert.Equal(9000m, a.TopSuppliers[0].TotalAmount);
            Assert.Equal(2, a.TopSuppliers[1].PaymentCount);
            Assert.Equal(8000m, a.TopSuppliers[1].TotalAmount);

            // قصّ أعلى 10 مع بقاء العدد الكلي
            var many = SampleSnapshot();
            many.TransactionRows = Enumerable.Range(1, 12)
                .Select(i => new AdvancedTransactionRow
                {
                    Date = new DateTime(2026, 2, 1),
                    Type = TransactionType.Income,
                    Amount = i * 100m,
                    ClientId = i,
                    ClientName = $"عميل {i}"
                }).ToList();
            var limited = AdvancedReportsReportBuilder.Compute(many);
            Assert.Equal(10, limited.TopClients.Count);
            Assert.Equal(12, limited.TopClientsTotalCount);
            Assert.Equal(1200m, limited.TopClients[0].TotalIncome);
        }

        [Fact]
        public void Build_AllScreenSectionsPresent_WithSourcesPeriodAndCountsInHeaderAndFileName()
        {
            var doc = BuildSample();
            Assert.Empty(doc.Validate());

            var titles = doc.Sections.Select(s => s.Title).ToList();
            Assert.Contains(titles, t => t.Contains("نظرة عامة"));
            Assert.Contains(titles, t => t.Contains("مصادر الأرقام"));
            Assert.Contains(titles, t => t.Contains("رسم التحليل المالي الشهري"));
            Assert.Contains(titles, t => t.Contains("التحليل الشهري المفصل"));
            Assert.Contains(titles, t => t.Contains("رسم توزيع المصروفات"));
            Assert.Contains(titles, t => t.Contains("ملخص الفئات"));
            Assert.Contains(titles, t => t.Contains("أهم العملاء"));
            Assert.Contains(titles, t => t.Contains("أهم الموردين"));
            Assert.Contains(titles, t => t.Contains("تفاصيل حركات الخزينة"));
            Assert.Contains(titles, t => t.Contains("تفاصيل فواتير المشتريات"));
            Assert.Equal(2, doc.Sections.OfType<ImageSection>().Count(i => i.HasImage));

            Assert.Equal("2026-01-01 إلى 2026-04-30", doc.Header.PeriodText);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("4 حركة خزينة"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("5 معاملة"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("3 فاتورة"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("حركات الخزينة"));

            var fileName = new ExportService().BuildFileName(doc, ExportFormat.Excel);
            Assert.Contains("2026-01-01", fileName);
            Assert.Contains("2026-04-30", fileName);
            Assert.Contains("4_حركة_خزينة", fileName);
            Assert.EndsWith(".xlsx", fileName);

            // كل رقم ملخص مسمّى المصدر صراحة
            var summary = doc.Sections.OfType<SummarySection>().Single();
            Assert.All(summary.Metrics.Take(4),
                m => Assert.Contains("حركات الخزينة", m.Label));
            Assert.Contains(summary.Metrics,
                m => m.Label.Contains("غير مضاف للمصروفات") && m.Value.Number == 17000m);
        }

        [Fact]
        public async Task EmptyPeriod_NoCrash_AllFormatsCarryEmptySections()
        {
            var snapshot = new AdvancedReportsSnapshot
            {
                FromDate = new DateTime(2026, 2, 1),
                ToDate = new DateTime(2026, 3, 31)
            };
            var analytics = AdvancedReportsReportBuilder.Compute(snapshot);
            Assert.Equal(0m, analytics.SummaryIncome);
            Assert.Equal(2, analytics.Monthly.Count); // فبراير ومارس بأصفار
            Assert.All(analytics.Monthly, m => Assert.Equal(0m, m.Income));
            Assert.Empty(analytics.Categories);
            Assert.Empty(analytics.TopClients);
            Assert.Empty(analytics.TopSuppliers);

            var doc = AdvancedReportsReportBuilder.Build(
                snapshot, analytics, "مكتب تجريبي", null,
                new DateTime(2026, 12, 13), monthlyChartPng: null, categoryChartPng: null);
            Assert.Empty(doc.Validate());

            var dir = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), $"adv-empty-{Guid.NewGuid():N}"));
            try
            {
                var service = new ExportService();
                string? htmlPath = null;
                foreach (var format in ExportService.TabularFormats)
                {
                    var result = await service.GenerateAsync(
                        doc, format, Path.Combine(dir.FullName, $"empty-{format}"));
                    Assert.True(result.Success, result.ErrorMessage);
                    Assert.True(new FileInfo(result.FilePath!).Length > 0);
                    if (format == ExportFormat.Html)
                        htmlPath = result.FilePath;
                }

                var html = await File.ReadAllTextAsync(htmlPath!);
                Assert.Contains("لا توجد مصروفات تشغيلية في المعاملات في الفترة المختارة", html);
                Assert.Contains("لا يوجد عملاء بإيراد محصّل", html);
                // بعد فصل فواتير العميل المباشرة (حزمة العميل المباشر)
                // قسم التفاصيل لفواتير المكتب وحدها ونص فراغه باسمه.
                Assert.Contains("لا توجد فواتير مكتب في الفترة المختارة", html);
                Assert.Contains("فبراير 2026", html);
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }

        [Fact]
        public async Task Excel_TypedValues_LiveFormulasMatchAnalytics_ChartDataTablesPresent()
        {
            var doc = BuildSample();
            var dir = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), $"adv-xlsx-{Guid.NewGuid():N}"));
            try
            {
                var result = await new ExportService().GenerateAsync(
                    doc, ExportFormat.Excel, Path.Combine(dir.FullName, "report.xlsx"));
                Assert.True(result.Success, result.ErrorMessage);

                using var workbook = new XLWorkbook(result.FilePath!);
                // جداول بيانات الرسمين موجودة في Excel (لا الصورتان)
                var monthlySheet = workbook.Worksheet("التحليل الشهري");
                var categorySheet = workbook.Worksheet("ملخص الفئات");
                Assert.Contains(monthlySheet.CellsUsed(),
                    c => c.GetString().Contains("يظهر صورةً في PDF وHTML"));
                Assert.Contains(categorySheet.CellsUsed(),
                    c => c.GetString().Contains("جدول بياناته"));

                // قيمة مكتوبة النوع: إيراد يناير رقم حقيقي لا نص
                var january = monthlySheet.CellsUsed()
                    .First(c => c.GetString() == "يناير 2026");
                var incomeCell = monthlySheet.Cell(january.Address.RowNumber, 2);
                Assert.Equal(8000, incomeCell.GetValue<double>());
                Assert.Equal(XLDataType.Number, incomeCell.DataType);

                // صيغة حية في صف الإجمالي تساوي مجموع التحليلات
                var totalRow = monthlySheet.CellsUsed()
                    .First(c => c.GetString().Contains("الإجمالي (4 شهر)"))
                    .Address.RowNumber;
                var formulaCell = monthlySheet.Cell(totalRow, 2);
                Assert.True(formulaCell.HasFormula);
                Assert.StartsWith("SUM(", formulaCell.FormulaA1);
                Assert.Equal(12000m, SumFormulaReferences(monthlySheet, formulaCell.FormulaA1));

                var invoiceSheet = workbook.Worksheet("فواتير المشتريات");
                // التسمية بعد فصل فواتير العميل المباشرة: «فاتورة مكتب»
                var invoiceTotalRow = invoiceSheet.CellsUsed()
                    .First(c => c.GetString().Contains("الإجمالي (3 فاتورة مكتب)"))
                    .Address.RowNumber;
                var invoiceFormula = invoiceSheet.Cell(invoiceTotalRow, 6);
                Assert.True(invoiceFormula.HasFormula);
                Assert.Equal(17000m, SumFormulaReferences(invoiceSheet, invoiceFormula.FormulaA1));

                // نسبة فئة ككسر مكتوب النوع (0.5 لا «50%» نصية)
                var categoryRow = categorySheet.CellsUsed()
                    .First(c => c.GetString() == "تكلفة المشتريات")
                    .Address.RowNumber;
                Assert.Equal(0.5, categorySheet.Cell(categoryRow, 3).GetValue<double>(), precision: 10);
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }

        private static decimal SumFormulaReferences(IXLWorksheet sheet, string formula)
        {
            var refs = Regex.Matches(formula, @"[A-Z]+\d+")
                .Select(m => m.Value)
                .ToList();
            Assert.NotEmpty(refs);
            return refs.Sum(r => sheet.Cell(r).GetValue<decimal>());
        }

        [Fact]
        public async Task HtmlPdfCsv_CarryChartsSectionsAndCounts()
        {
            var doc = BuildSample();
            var dir = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), $"adv-all-{Guid.NewGuid():N}"));
            try
            {
                var service = new ExportService();

                var htmlResult = await service.GenerateAsync(
                    doc, ExportFormat.Html, Path.Combine(dir.FullName, "report.html"));
                Assert.True(htmlResult.Success, htmlResult.ErrorMessage);
                var html = await File.ReadAllTextAsync(htmlResult.FilePath!);
                Assert.Equal(2, Regex.Matches(html, "data:image/png;base64,").Count);
                Assert.Contains("نظرة عامة — ملخص حركات الخزينة", html);
                Assert.Contains("15,000.00", html);
                Assert.Contains("أهم الموردين", html);
                Assert.Contains("2026-01-01 إلى 2026-04-30", html);

                var pdfResult = await service.GenerateAsync(
                    doc, ExportFormat.Pdf, Path.Combine(dir.FullName, "report.pdf"));
                Assert.True(pdfResult.Success, pdfResult.ErrorMessage);
                var pdfBytes = await File.ReadAllBytesAsync(pdfResult.FilePath!);
                Assert.True(pdfBytes.Length > 4);
                Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdfBytes, 0, 4));

                var csvResult = await service.GenerateAsync(
                    doc, ExportFormat.Csv, Path.Combine(dir.FullName, "report.csv"));
                Assert.True(csvResult.Success, csvResult.ErrorMessage);
                var csv = await File.ReadAllTextAsync(csvResult.FilePath!);
                Assert.Contains("التحليل الشهري المفصل", csv);
                Assert.Contains("ملخص الفئات", csv);
                Assert.Contains("رسم التحليل المالي الشهري", csv);
                Assert.Contains("PI-T3", csv);
                Assert.DoesNotContain("PI-T4", csv);
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }

        [Fact]
        public void ImageSection_EmptyBytesInvalid_NullMeansNoChartData()
        {
            var doc = BuildSample(withCharts: false);
            Assert.Empty(doc.Validate()); // null = لا بيانات رسم، قسم بنص فراغ

            var broken = BuildSample();
            broken.Sections.OfType<ImageSection>().First().PngBytes = Array.Empty<byte>();
            Assert.NotEmpty(broken.Validate());
        }
    }
}
