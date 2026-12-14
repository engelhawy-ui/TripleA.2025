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
    /// اختبارات توصيل «لوحة التحكم» بنواة التصدير الموحدة — بيانات
    /// اصطناعية فقط، بلا قاعدة حقيقية ولا واجهة: مؤشرات مكتوبة النوع،
    /// جدول مستقل لكل قسم في الشاشة، حالة فارغة، وصيغ Excel الحية
    /// مطابقة للمؤشرات المحسوبة من نفس اللقطة.
    /// </summary>
    public class DashboardExportTests
    {
        private static readonly DateTime From = new(2026, 1, 1);
        private static readonly DateTime To = new(2026, 3, 31);
        private static readonly DateTime IssuedAt = new(2026, 12, 13, 18, 30, 0);

        private static Transaction Tx(int month, int day, TransactionType type,
            decimal amount, int? clientId = null, string item = "بند تجريبي",
            string? paymentStatus = null) => new()
            {
                Date = new DateTime(2026, month, day),
                Type = type,
                Amount = amount,
                ClientId = clientId,
                Item = item,
                PaymentStatus = paymentStatus
            };

        // فترة اصطناعية: دخل 160000، مصروفات 60000، صافي 100000،
        // 9 معاملات (منها «أخرى» تُحسب عددًا لا دخلًا ولا مصروفًا)
        private static List<Transaction> PeriodTransactions() => new()
        {
            Tx(1, 5, TransactionType.Income, 100000m, clientId: 1),
            Tx(1, 20, TransactionType.CustomerPayment, 50000m, clientId: 2),
            Tx(2, 3, TransactionType.Deposit, 10000m),
            Tx(2, 10, TransactionType.OfficeExpense, 20000m),
            Tx(2, 15, TransactionType.CostOfPurchase, 30000m),
            Tx(3, 2, TransactionType.PaySupplier, 5000m),
            Tx(3, 8, TransactionType.PettyCash, 1000m),
            Tx(3, 12, TransactionType.Expense, 4000m),
            Tx(3, 25, TransactionType.Other, 9999m, item: "حركة أخرى تجريبية")
        };

        private static Dictionary<int, string> ClientNames() => new()
        {
            [1] = "عميل تجريبي أول",
            [2] = "عميل تجريبي ثانٍ"
        };

        private static DashboardSnapshot SampleSnapshot() =>
            DashboardReportBuilder.Compute(
                From, To, PeriodTransactions(),
                previousIncome: 80000m, previousExpense: 40000m,
                clientNames: ClientNames(),
                unpaidIncomeTransactions: new List<Transaction>
                {
                    Tx(1, 1, TransactionType.Income, 4000m, clientId: 1, paymentStatus: "Unpaid"),
                    Tx(1, 2, TransactionType.Income, 3000m, clientId: 1, paymentStatus: "Unpaid"),
                    Tx(1, 3, TransactionType.Income, 2000m, clientId: 2, paymentStatus: "Unpaid")
                },
                treasuryBalance: -2500m,
                lastMonthExpenses: 150000m);

        private static ReportDocument BuildSample(DashboardSnapshot? snapshot = null) =>
            DashboardReportBuilder.Build(snapshot ?? SampleSnapshot(),
                officeName: "مكتب تجريبي", logoPath: null, issuedAt: IssuedAt);

        private static TableSection Table(ReportDocument doc, string title) =>
            doc.Sections.OfType<TableSection>().Single(t => t.Title == title);

        private static SummarySection Summary(ReportDocument doc) =>
            doc.Sections.OfType<SummarySection>().Single();

        private static ReportValue Metric(ReportDocument doc, string label) =>
            Summary(doc).Metrics.Single(m => m.Label == label).Value;

        [Fact]
        public void Compute_KpisChangesMonthlyCategoriesTopRecentAlerts()
        {
            var s = SampleSnapshot();

            Assert.Equal(160000m, s.TotalIncome);
            Assert.Equal(60000m, s.TotalExpense);
            Assert.Equal(100000m, s.NetProfit);
            Assert.Equal(9, s.TotalTransactions);
            Assert.Equal(40000m, s.PreviousNetProfit);
            Assert.Equal(1m, s.IncomeChangeFraction);        // +100%
            Assert.Equal(0.5m, s.ExpenseChangeFraction);     // +50%
            Assert.Equal(1.5m, s.ProfitChangeFraction);      // +150%

            Assert.Equal(3, s.Monthly.Count);
            Assert.Equal((150000m, 0m, 150000m),
                (s.Monthly[0].Income, s.Monthly[0].Expense, s.Monthly[0].NetProfit));
            Assert.Equal((10000m, 50000m, -40000m),
                (s.Monthly[1].Income, s.Monthly[1].Expense, s.Monthly[1].NetProfit));
            Assert.Equal((0m, 10000m, -10000m),
                (s.Monthly[2].Income, s.Monthly[2].Expense, s.Monthly[2].NetProfit));

            Assert.Equal(new[] { "مصروفات المكتب", "المشتريات", "مدفوعات الموردين", "أخرى" },
                s.Categories.Select(c => c.Category).ToArray());
            Assert.Equal(new[] { 20000m, 30000m, 5000m, 5000m },
                s.Categories.Select(c => c.Amount).ToArray());
            Assert.Equal(0.5m, s.Categories[1].Percentage);

            // الإيداع لا يدخل أعلى العملاء؛ وارد + دفعات عميل فقط
            Assert.Equal(new[] { "عميل تجريبي أول", "عميل تجريبي ثانٍ" },
                s.TopClients.Select(c => c.ClientName).ToArray());
            Assert.Equal(new[] { 100000m, 50000m },
                s.TopClients.Select(c => c.Amount).ToArray());

            Assert.Equal(9, s.RecentTransactions.Count);
            Assert.Equal(new DateTime(2026, 3, 25), s.RecentTransactions[0].Date);
            Assert.Equal("أخرى", s.RecentTransactions[0].Type);

            // متأخرات مجمعة لكل عميل + خزينة سالبة + مصروفات شهر مرتفعة
            Assert.Equal(4, s.Alerts.Count);
            Assert.Equal(new decimal?[] { 7000m, 2000m, -2500m, 150000m },
                s.Alerts.Select(a => a.Amount).ToArray());
        }

        [Fact]
        public void Build_AllIndicatorsTyped_AndSeparateTablePerScreenSection()
        {
            var doc = BuildSample();

            Assert.Empty(doc.Validate());
            // 11 مؤشرًا: العشرة الأصلية + سطر مرآة أتعاب الإشراف
            // التوثيقي (حزمة العميل المباشر) خارج الدخل والمصروفات.
            Assert.Equal(11, Summary(doc).Metrics.Count);
            Assert.Equal((ReportValueKind.Money, 0m),
                (Metric(doc, "أتعاب إشراف مستحقة — مرآة توثيقية خارج الدخل والمصروفات والخزينة (0 قيد)").Kind,
                 Metric(doc, "أتعاب إشراف مستحقة — مرآة توثيقية خارج الدخل والمصروفات والخزينة (0 قيد)").Number));
            Assert.Equal((ReportValueKind.Money, 160000m),
                (Metric(doc, "إجمالي الدخل").Kind, Metric(doc, "إجمالي الدخل").Number));
            Assert.Equal((ReportValueKind.Money, 60000m),
                (Metric(doc, "إجمالي المصروفات").Kind, Metric(doc, "إجمالي المصروفات").Number));
            Assert.Equal(100000m, Metric(doc, "صافي الربح").Number);
            Assert.Equal((ReportValueKind.Number, 9m),
                (Metric(doc, "إجمالي المعاملات").Kind, Metric(doc, "إجمالي المعاملات").Number));
            Assert.Equal((ReportValueKind.Percent, 1m),
                (Metric(doc, "تغير الدخل عن الفترة السابقة").Kind,
                 Metric(doc, "تغير الدخل عن الفترة السابقة").Number));
            Assert.Equal(0.5m, Metric(doc, "تغير المصروفات عن الفترة السابقة").Number);
            Assert.Equal(1.5m, Metric(doc, "تغير صافي الربح عن الفترة السابقة").Number);
            Assert.Equal(80000m, Metric(doc, "دخل الفترة السابقة").Number);
            Assert.Equal(40000m, Metric(doc, "مصروفات الفترة السابقة").Number);
            Assert.Equal(40000m, Metric(doc, "صافي ربح الفترة السابقة").Number);

            // خمسة جداول منفصلة — لا دمج جداول الشاشة في جدول واحد
            var tables = doc.Sections.OfType<TableSection>().ToList();
            Assert.Equal(
                new[] { "التحليل المالي الشهري", "توزيع المصروفات حسب الفئة",
                        "أعلى العملاء", "أحدث المعاملات", "التنبيهات والملاحظات" },
                tables.Select(t => t.Title).ToArray());
            Assert.Equal(5, tables.Select(t => t.SheetName).Distinct().Count());

            // قيم مكتوبة النوع في الجداول: تاريخ حقيقي ونسبة كسرية
            var recentFirst = Table(doc, "أحدث المعاملات").Rows[0];
            Assert.Equal(ReportValueKind.Date, recentFirst.Cells[0].Kind);
            Assert.Equal(new DateTime(2026, 3, 25), recentFirst.Cells[0].Date);
            var purchaseCategory = Table(doc, "توزيع المصروفات حسب الفئة").Rows[1];
            Assert.Equal((ReportValueKind.Percent, 0.5m),
                (purchaseCategory.Cells[2].Kind, purchaseCategory.Cells[2].Number));
        }

        [Fact]
        public void Build_HeaderAndFileNameCarryPeriodComparisonAndAlertScope()
        {
            var doc = BuildSample();

            Assert.Equal("لوحة التحكم والإحصائيات", doc.Header.Title);
            Assert.Equal("مكتب تجريبي", doc.Header.OfficeName);
            Assert.Equal("من 2026-01-01 إلى 2026-03-31", doc.Header.PeriodText);
            Assert.Equal(IssuedAt, doc.Header.IssuedAt);
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("2026/01/01"));
            Assert.Contains(doc.Header.AppliedFilters,
                f => f.Contains("قبل 6 أشهر") && f.Contains("2025/07/01"));
            Assert.Contains(doc.Header.AppliedFilters,
                f => f.Contains("التنبيهات") && f.Contains("ليست مقيدة بفترة التقرير"));

            var fileName = new ExportService().BuildFileName(doc, ExportFormat.Excel);
            Assert.Contains("لوحة_التحكم", fileName);
            Assert.Contains("2026-01-01", fileName);
            Assert.Contains("2026-03-31", fileName);
            Assert.EndsWith(".xlsx", fileName);
        }

        [Fact]
        public void Build_TotalRowsEmptySummableCells_AndSumsReconcileWithKpis()
        {
            var doc = BuildSample();

            var monthly = Table(doc, "التحليل المالي الشهري");
            var monthlyTotal = monthly.Rows[^1];
            Assert.Equal(ReportRowKind.Total, monthlyTotal.Kind);
            Assert.All(monthlyTotal.Cells.Skip(1),
                c => Assert.Equal(ReportValueKind.Empty, c.Kind));
            Assert.All(monthly.Columns.Skip(1), c => Assert.True(c.IsSummable));
            // إجمالي الشهري يطابق مؤشرات الفترة من نفس اللقطة
            Assert.Equal(Metric(doc, "إجمالي الدخل").Number, monthly.SumDataRows(1));
            Assert.Equal(Metric(doc, "إجمالي المصروفات").Number, monthly.SumDataRows(2));
            Assert.Equal(Metric(doc, "صافي الربح").Number, monthly.SumDataRows(3));

            var categories = Table(doc, "توزيع المصروفات حسب الفئة");
            Assert.Equal(ReportValueKind.Empty, categories.Rows[^1].Cells[1].Kind);
            Assert.Equal(1m, categories.Rows[^1].Cells[2].Number); // 100%
            Assert.Equal(Metric(doc, "إجمالي المصروفات").Number, categories.SumDataRows(1));

            var topClients = Table(doc, "أعلى العملاء");
            Assert.Equal(ReportValueKind.Empty, topClients.Rows[^1].Cells[1].Kind);
            Assert.Equal(150000m, topClients.SumDataRows(1));

            // أحدث المعاملات والتنبيهات بلا صف إجمالي مضلل
            Assert.DoesNotContain(Table(doc, "أحدث المعاملات").Rows,
                r => r.Kind == ReportRowKind.Total);
            Assert.DoesNotContain(Table(doc, "التنبيهات والملاحظات").Rows,
                r => r.Kind == ReportRowKind.Total);
        }

        [Fact]
        public void Compute_TopClientsAndRecentAreLimited()
        {
            var transactions = Enumerable.Range(1, 12)
                .Select(i => Tx(1, i, TransactionType.Income, i * 1000m, clientId: i))
                .ToList();
            var names = Enumerable.Range(1, 12)
                .ToDictionary(i => i, i => $"عميل تجريبي {i}");

            var s = DashboardReportBuilder.Compute(
                From, To, transactions, 0m, 0m, names,
                new List<Transaction>(), treasuryBalance: 0m, lastMonthExpenses: 0m);

            Assert.Equal(DashboardReportBuilder.TopClientsLimit, s.TopClients.Count);
            Assert.Equal(12000m, s.TopClients[0].Amount);
            Assert.Equal(DashboardReportBuilder.RecentTransactionsLimit,
                s.RecentTransactions.Count);
            Assert.Equal(new DateTime(2026, 1, 12), s.RecentTransactions[0].Date);
            Assert.Empty(s.Alerts);
        }

        [Fact]
        public void Compute_NoPositivePreviousBase_ChangeIsZero()
        {
            var s = DashboardReportBuilder.Compute(
                From, To, PeriodTransactions(),
                previousIncome: 0m, previousExpense: 90000m, // صافي سابق سالب
                clientNames: ClientNames(),
                unpaidIncomeTransactions: new List<Transaction>(),
                treasuryBalance: 100m, lastMonthExpenses: 1000m);

            Assert.Equal(0m, s.IncomeChangeFraction);
            Assert.Equal(0m, s.ProfitChangeFraction);
            Assert.True(s.ExpenseChangeFraction < 0);
        }

        [Fact]
        public void Build_EmptyPeriod_ZeroMetricsEmptyTablesWithExplicitText()
        {
            var snapshot = DashboardReportBuilder.Compute(
                From, To, new List<Transaction>(), 0m, 0m,
                new Dictionary<int, string>(), new List<Transaction>(),
                treasuryBalance: 0m, lastMonthExpenses: 0m);
            var doc = BuildSample(snapshot);

            Assert.Empty(doc.Validate());
            Assert.Equal(0m, Metric(doc, "إجمالي الدخل").Number);
            Assert.Equal(0m, Metric(doc, "صافي الربح").Number);
            Assert.Equal(0m, Metric(doc, "إجمالي المعاملات").Number);
            Assert.Equal(0m, Metric(doc, "تغير الدخل عن الفترة السابقة").Number);

            foreach (var title in new[] { "التحليل المالي الشهري", "أعلى العملاء",
                                          "أحدث المعاملات", "التنبيهات والملاحظات" })
            {
                var table = Table(doc, title);
                Assert.Empty(table.Rows);
                Assert.False(string.IsNullOrWhiteSpace(table.EmptyText));
            }
            Assert.Contains("لا توجد تنبيهات", Table(doc, "التنبيهات والملاحظات").EmptyText);

            // الفئات الأربع تظهر صفرًا كما في الشاشة، وإجماليها صفر بلا نسبة
            var categories = Table(doc, "توزيع المصروفات حسب الفئة");
            Assert.Equal(4, categories.Rows.Count(r => r.Kind == ReportRowKind.Data));
            Assert.Equal(0m, categories.SumDataRows(1));
            Assert.Equal(0m, categories.Rows[^1].Cells[2].Number);
        }

        [Fact]
        public async Task Export_Excel_SeparateSheetsLiveSumFormulasTypedValues()
        {
            var path = Path.Combine(Path.GetTempPath(),
                $"dashboard-test-{Guid.NewGuid():N}.xlsx");
            try
            {
                var result = await new ExportService().GenerateAsync(
                    BuildSample(), ExportFormat.Excel, path);
                Assert.True(result.Success, result.ErrorMessage);

                using var workbook = new XLWorkbook(path);
                Assert.Equal(
                    new[] { "المؤشرات", "التحليل الشهري", "توزيع المصروفات",
                            "أعلى العملاء", "أحدث المعاملات", "التنبيهات" },
                    workbook.Worksheets.Select(w => w.Name).ToArray());

                // صيغ SUM حية: شهري 3 + فئات 1 + أعلى عملاء 1
                var formulas = workbook.Worksheets
                    .SelectMany(w => w.CellsUsed())
                    .Where(c => c.HasFormula)
                    .Select(c => c.FormulaA1)
                    .ToList();
                Assert.Equal(5, formulas.Count);
                Assert.All(formulas, f => Assert.StartsWith("SUM(", f));

                // المؤشرات أرقام حقيقية لا نصوص، والنسبة كسر منسق %
                var metricsSheet = workbook.Worksheet("المؤشرات");
                var incomeCell = metricsSheet.CellsUsed()
                    .Single(c => c.GetString() == "إجمالي الدخل");
                var incomeValue = metricsSheet.Cell(incomeCell.Address.RowNumber, 2);
                Assert.Equal(XLDataType.Number, incomeValue.DataType);
                Assert.Equal(160000d, incomeValue.GetDouble());

                var changeCell = metricsSheet.CellsUsed()
                    .Single(c => c.GetString() == "تغير الدخل عن الفترة السابقة");
                var changeValue = metricsSheet.Cell(changeCell.Address.RowNumber, 2);
                Assert.Equal(1d, changeValue.GetDouble());
                Assert.Contains("%", changeValue.Style.NumberFormat.Format);

                var allText = string.Join("\n", workbook.Worksheets
                    .SelectMany(w => w.CellsUsed()).Select(c => c.GetString()));
                Assert.Contains("2026-01-01", allText);   // الفترة في الترويسة
                Assert.Contains("قبل 6 أشهر", allText);   // أساس المقارنة
                Assert.Contains("تاريخ الإصدار", allText);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Theory]
        [InlineData(ExportFormat.Html)]
        [InlineData(ExportFormat.Pdf)]
        [InlineData(ExportFormat.Csv)]
        public async Task Export_OtherFormats_SucceedWithSameSnapshotContent(
            ExportFormat format)
        {
            var extension = format.ToString().ToLowerInvariant();
            var path = Path.Combine(Path.GetTempPath(),
                $"dashboard-test-{Guid.NewGuid():N}.{extension}");
            try
            {
                var result = await new ExportService().GenerateAsync(
                    BuildSample(), format, path);
                Assert.True(result.Success, result.ErrorMessage);
                Assert.True(new FileInfo(path).Length > 0);

                if (format == ExportFormat.Pdf)
                {
                    var header = await File.ReadAllBytesAsync(path);
                    Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(header, 0, 4));
                }
                else
                {
                    var text = await File.ReadAllTextAsync(path);
                    Assert.Contains("لوحة التحكم والإحصائيات", text);
                    Assert.Contains("التحليل المالي الشهري", text);
                    Assert.Contains("أعلى العملاء", text);
                    Assert.Contains("التنبيهات والملاحظات", text);
                    if (format == ExportFormat.Csv)
                    {
                        // إجماليات CSV محسوبة من صفوف البيانات نفسها
                        Assert.Contains("160000.00", text);
                        Assert.Contains("60000.00", text);
                    }
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public async Task Export_EmptyPeriod_ExcelAndCsvCarryEmptyText()
        {
            var snapshot = DashboardReportBuilder.Compute(
                From, To, new List<Transaction>(), 0m, 0m,
                new Dictionary<int, string>(), new List<Transaction>(),
                treasuryBalance: 0m, lastMonthExpenses: 0m);
            var doc = BuildSample(snapshot);

            foreach (var format in new[] { ExportFormat.Excel, ExportFormat.Csv })
            {
                var path = Path.Combine(Path.GetTempPath(),
                    $"dashboard-empty-test-{Guid.NewGuid():N}.tmp");
                try
                {
                    var result = await new ExportService().GenerateAsync(doc, format, path);
                    Assert.True(result.Success, result.ErrorMessage);

                    if (format == ExportFormat.Csv)
                    {
                        var text = await File.ReadAllTextAsync(result.FilePath!);
                        Assert.Contains("لا توجد معاملات في الفترة المختارة.", text);
                        Assert.Contains("لا توجد تنبيهات حاليًا.", text);
                    }
                    else
                    {
                        using var workbook = new XLWorkbook(result.FilePath);
                        var allText = string.Join("\n", workbook.Worksheets
                            .SelectMany(w => w.CellsUsed()).Select(c => c.GetString()));
                        Assert.Contains("لا توجد معاملات في الفترة المختارة.", allText);
                        Assert.Contains("لا توجد تنبيهات حاليًا.", allText);
                        // بلا صفوف بيانات لا صيغ إجمالي في الشهري/العملاء،
                        // وتبقى صيغة إجمالي الفئات على صفوفها الصفرية
                        var formulas = workbook.Worksheets
                            .SelectMany(w => w.CellsUsed())
                            .Count(c => c.HasFormula);
                        Assert.Equal(1, formulas);
                    }
                }
                finally
                {
                    var generated = Path.ChangeExtension(path,
                        format == ExportFormat.Excel ? "xlsx" : "csv");
                    if (File.Exists(generated)) File.Delete(generated);
                }
            }
        }
    }
}
