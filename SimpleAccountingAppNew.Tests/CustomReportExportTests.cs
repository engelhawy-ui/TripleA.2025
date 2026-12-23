using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات توصيل التقرير المخصص بنواة التصدير (مرحلة 3) على
    /// بيانات اصطناعية فقط: رصيد افتتاحي حقيقي قبل الفترة، تصنيف
    /// تكلفة المشتريات/صندوق العهدة/أخرى مصروفات لا تحويلات،
    /// مطابقة تعريف التقارير المتقدمة مع تسمية مصدر الفرق، حالة
    /// فارغة وفترة معكوسة، وتطابق الصيغ الأربع من مستند واحد.
    /// </summary>
    public class CustomReportExportTests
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

        // لقطة اصطناعية: قبل الفترة إيداع ومصروف وتكلفة مشتريات،
        // وداخلها إيراد وكل أنواع المصروفات محل التصنيف وتحويل خزينة
        private static List<TreasuryTransaction> Snapshot() => new()
        {
            Tx(1, 1, TransactionType.Deposit, 10000m, "عميل تجريبي", "كاش", "إيداع قبل الفترة"),
            Tx(2, 2, TransactionType.Expense, 2000m, "كاش", "مورد تجريبي", "مصروف قبل الفترة"),
            Tx(3, 3, TransactionType.CostOfPurchase, 1000m, "كاش", "مورد تجريبي", "مشتريات قبل الفترة"),
            Tx(4, 10, TransactionType.CustomerPayment, 5000m, "عميل تجريبي", "كاش", "دفعة عميل"),
            Tx(5, 11, TransactionType.CostOfPurchase, 1500m, "كاش", "مورد تجريبي", "تكلفة مشتريات"),
            Tx(6, 12, TransactionType.PettyCash, 400m, "كاش", "عهدة مشرف تجريبي", "صندوق عهدة"),
            Tx(7, 13, TransactionType.Other, 250m, "كاش", "جهة تجريبية", "أخرى"),
            Tx(8, 14, TransactionType.IssueCommitment, 800m, "كاش", "عهدة مشرف تجريبي", "إصدار التزام"),
            Tx(9, 15, TransactionType.TreasuryTransfer, 3000m, "كاش", "حساب بنكي", "تحويل للبنك"),
            Tx(10, 16, TransactionType.PaySupplier, 1200m, "حساب بنكي", "مورد تجريبي", "دفع مورد")
        };

        private static CustomReportFilters Filters(
            string reportType = CustomReportExportBuilder.GeneralReportType,
            string account = CustomReportExportBuilder.AllAccounts,
            string category = CustomReportExportBuilder.AllCategories,
            int fromDay = 5, int toDay = 31) => new()
        {
            FromDate = new DateTime(2026, 1, fromDay),
            ToDate = new DateTime(2026, 1, toDay),
            ReportType = reportType,
            Account = account,
            Category = category
        };

        private static TableSection Table(ReportDocument doc) =>
            doc.Sections.OfType<TableSection>().First();

        private static decimal Metric(ReportDocument doc, string labelPart) =>
            doc.Sections.OfType<SummarySection>().First().Metrics
                .First(m => m.Label.Contains(labelPart)).Value.Number ?? -999999m;

        [Fact]
        public void Classification_CostPettyOtherAreExpensesWithTrueCategory()
        {
            // كل نوع مصنّف صراحة في مجموعة واحدة من أربع، ولا نوع
            // يسقط في «تحويل» افتراضيًا: مرآة أتعاب الإشراف المستحقة
            // (حزمة العميل المباشر) مجموعة رابعة خارج الإيرادات
            // والمصروفات والتحويلات، وليست حركة خزينة.
            foreach (var type in Enum.GetValues<TransactionType>())
            {
                var classified = CustomReportExportBuilder.IsIncomeType(type) ? 1 : 0;
                classified += CustomReportExportBuilder.IsExpenseType(type) ? 1 : 0;
                classified += CustomReportExportBuilder.IsTransferType(type) ? 1 : 0;
                classified += CustomReportExportBuilder.IsMirrorType(type) ? 1 : 0;
                Assert.Equal(1, classified);
            }

            Assert.Equal(CustomReportExportBuilder.MirrorLabel,
                CustomReportExportBuilder.DirectionOf(TransactionType.SupervisionFeeAccrual));

            // ولو وُجدت المرآة خطأً في لقطة حركات الخزينة لا تظهر
            // في الكشف ولا تحرّك أي إجمالي أو رصيد (قبل الفترة وداخلها)
            var withMirror = Snapshot();
            withMirror.Add(Tx(90, 2, TransactionType.SupervisionFeeAccrual,
                7777m, "عميل تجريبي", "كاش", "مرآة قبل الفترة"));
            withMirror.Add(Tx(91, 20, TransactionType.SupervisionFeeAccrual,
                6666m, "عميل تجريبي", "كاش", "مرآة داخل الفترة"));
            var mirrorResult = CustomReportExportBuilder.Compute(withMirror, Filters());
            Assert.Equal(7, mirrorResult.Rows.Count);
            Assert.Equal(7000m, mirrorResult.OpeningBalance);
            Assert.Equal(5000m, mirrorResult.TotalIncome);
            Assert.Equal(4150m, mirrorResult.TotalExpense);
            Assert.Equal(3000m, mirrorResult.TotalTransfers);
            Assert.Equal(1, mirrorResult.TransferCount);
            Assert.Equal(7850m, mirrorResult.ClosingBalance);

            Assert.Equal("مصروف", CustomReportExportBuilder.DirectionOf(TransactionType.CostOfPurchase));
            Assert.Equal("مصروف", CustomReportExportBuilder.DirectionOf(TransactionType.PettyCash));
            Assert.Equal("مصروف", CustomReportExportBuilder.DirectionOf(TransactionType.Other));
            Assert.Equal("تحويل", CustomReportExportBuilder.DirectionOf(TransactionType.Transfer));
            Assert.Equal("تحويل", CustomReportExportBuilder.DirectionOf(TransactionType.TreasuryTransfer));

            // التصنيف المعروض هو الاسم الحقيقي لا «تحويل»
            Assert.Equal("تكلفة مشتريات",
                CustomReportExportBuilder.CategoryDisplayName(TransactionType.CostOfPurchase));
            Assert.Equal("صندوق عهدة",
                CustomReportExportBuilder.CategoryDisplayName(TransactionType.PettyCash));
            Assert.Equal("أخرى",
                CustomReportExportBuilder.CategoryDisplayName(TransactionType.Other));

            // وتدخل في المصروفات فعلًا: 1500+400+250 ضمن إجمالي 4150
            var result = CustomReportExportBuilder.Compute(Snapshot(), Filters());
            Assert.Equal(4150m, result.TotalExpense);
            Assert.Equal(3000m, result.TotalTransfers);
            Assert.Equal(1, result.TransferCount);
        }

        [Fact]
        public void OpeningBalanceIsRealAndRunningBalanceDirectionIsCorrect()
        {
            var result = CustomReportExportBuilder.Compute(Snapshot(), Filters());

            // افتتاحي حقيقي قبل الفترة: 10000 − 2000 − 1000، لا صفر
            Assert.Equal(7000m, result.OpeningBalance);
            Assert.Equal(7, result.Rows.Count);
            Assert.Equal(5000m, result.TotalIncome);
            Assert.Equal(850m, result.NetMovement);
            Assert.Equal(7850m, result.ClosingBalance);

            // الجاري: إيراد يزيد، كل مصروف ينقص بمقداره، تحويل لا يغيّر
            var balances = result.Rows.Select(r => r.RunningBalance).ToArray();
            Assert.Equal(
                new[] { 12000m, 10500m, 10100m, 9850m, 9050m, 9050m, 7850m },
                balances);
            // صف التحويل موسوم تحويلًا وبتصنيفه الحقيقي
            var transfer = result.Rows[5];
            Assert.Equal("تحويل", transfer.Direction);
            Assert.Equal("تحويل خزينة", transfer.Category);
        }

        [Fact]
        public void TotalsMatchAdvancedDefinitionExceptNamedDifference()
        {
            var snapshot = Snapshot();
            var from = new DateTime(2026, 1, 5);
            var to = new DateTime(2026, 1, 31);

            // تعريف النظرة العامة في التقارير المتقدمة (نفس الجدول):
            // إيراد وارد/إيداع/دفع عميل، مصروف مصروف/سحب/دفع مورد/
            // مصروف مكتب/تكلفة مشتريات/صندوق عهدة
            var period = snapshot.Where(t => t.Date >= from && t.Date <= to).ToList();
            var advancedIncome = period
                .Where(t => t.Type is TransactionType.Income or TransactionType.Deposit
                    or TransactionType.CustomerPayment)
                .Sum(t => t.Amount);
            var advancedExpense = period
                .Where(t => t.Type is TransactionType.Expense or TransactionType.Withdrawal
                    or TransactionType.PaySupplier or TransactionType.OfficeExpense
                    or TransactionType.CostOfPurchase or TransactionType.PettyCash)
                .Sum(t => t.Amount);

            var doc = CustomReportExportBuilder.BuildDocument(
                snapshot, Filters(), IssuedAt, "مكتب تجريبي");
            Assert.Empty(doc.Validate());

            // الإيرادات تطابق، والمصروفات تزيد فقط بمصدر الفرق المسمّى
            Assert.Equal(advancedIncome, Metric(doc, "إجمالي الإيرادات"));
            Assert.Equal(advancedExpense + 800m + 250m, Metric(doc, "إجمالي المصروفات"));

            var note = string.Join("\n", doc.Sections.OfType<TextSection>()
                .SelectMany(s => s.Paragraphs));
            Assert.Contains("إصدار التزام", note);
            Assert.Contains("800.00", note);
            Assert.Contains("أخرى", note);
            Assert.Contains("250.00", note);
            Assert.Contains("1,050.00", note);
            Assert.Contains("3,100.00", note);

            // الفلاتر والفترة وعدد الصفوف في الترويسة واسم الملف
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("2026-01-05"));
            Assert.Contains(doc.Header.AppliedFilters, f => f.Contains("عدد الصفوف: 7"));
            var fileName = new ExportService().BuildFileName(doc, ExportFormat.Excel);
            Assert.Contains("تقرير_مخصص", fileName);
            Assert.Contains("جميع_الحسابات", fileName);
            Assert.Contains("7حركة", fileName);
            Assert.Contains("2026-01-05", fileName);
            Assert.Contains("2026-01-31", fileName);
            Assert.EndsWith(".xlsx", fileName);
        }

        [Fact]
        public void AccountAndCategoryFiltersApplyToOpeningAndRows()
        {
            // عهدة تطابق حسابات العهد: صندوق عهدة + إصدار التزام فقط،
            // ورصيدها الحقيقي داخل إليها موجب (لا حسب نوع الحركة)
            var custody = CustomReportExportBuilder.Compute(
                Snapshot(), Filters(account: "عهدة"));
            Assert.Equal(2, custody.Rows.Count);
            Assert.Equal(0m, custody.OpeningBalance);
            Assert.Equal(1200m, custody.TotalExpense);
            Assert.Equal(1200m, custody.ClosingBalance);

            // كاش بمطابقة اسم كاملة: كل الفترة عدا دفع المورد البنكي،
            // والافتتاحي بنفس الفلتر
            var cash = CustomReportExportBuilder.Compute(
                Snapshot(), Filters(account: "كاش"));
            Assert.Equal(6, cash.Rows.Count);
            Assert.Equal(7000m, cash.OpeningBalance);
            Assert.False(CustomReportExportBuilder.AccountMatches("كاش المشروع", "كاش"));
            Assert.True(CustomReportExportBuilder.AccountMatches("عهدة مشرف", "عهدة"));

            // تصنيف تحويلات: صف واحد ولا حركة في الرصيد
            var transfers = CustomReportExportBuilder.Compute(
                Snapshot(), Filters(category: "تحويلات"));
            Assert.Single(transfers.Rows);
            Assert.Equal(0m, transfers.OpeningBalance);
            Assert.Equal(0m, transfers.ClosingBalance);
            Assert.Equal(3000m, transfers.TotalTransfers);
        }

        [Fact]
        public void EmptyPeriodKeepsOpeningEqualsClosingInAllFormats()
        {
            var doc = CustomReportExportBuilder.BuildDocument(
                Snapshot(), Filters(fromDay: 20, toDay: 31), IssuedAt, "مكتب تجريبي");

            Assert.Empty(doc.Validate());
            // افتتاحي الفترة الفارغة هو ختامي ما قبلها: 7000 + 850.
            // البحث بالوسم الكامل «الرصيد الافتتاحي/الختامي» لا
            // بـ«الختامي» وحده: سطر «صافي حركة الفترة (الختامي −
            // الافتتاحي...)» يسبق سطر الرصيد الختامي وقيمته صفر
            // لفراغ الفترة، فكان يُقرأ خطأً على أنه الختامي.
            Assert.Equal(7850m, Metric(doc, "الرصيد الافتتاحي"));
            Assert.Equal(7850m, Metric(doc, "الرصيد الختامي"));
            Assert.Equal(0m, Metric(doc, "صافي حركة الفترة"));
            Assert.Equal(0m, Metric(doc, "عدد العمليات"));

            var table = Table(doc);
            Assert.DoesNotContain(table.Rows, r => r.Kind == ReportRowKind.Data);
            // فترة فارغة بلا صف إجمالي وحيد يوهم بحركة
            Assert.DoesNotContain(table.Rows, r => r.Kind == ReportRowKind.Total);
            Assert.Empty(table.Rows);
            Assert.Contains("لا توجد حركات مطابقة", table.EmptyText);

            foreach (var writer in new IReportWriter[]
                     { new ExcelReportWriter(), new HtmlReportWriter(),
                       new PdfReportWriter(), new CsvReportWriter() })
            {
                using var stream = new MemoryStream();
                writer.Write(doc, stream);
                Assert.True(stream.Length > 0, writer.DisplayName);
            }

            // الافتتاحي = الختامي يصل الصيغ نفسها لا المستند
            // فقط، مع رسالة الفراغ الصريحة وعدد صفوف صفر.
            using (var stream = new MemoryStream())
            {
                new CsvReportWriter().Write(doc, stream);
                var csv = Encoding.UTF8.GetString(stream.ToArray());
                Assert.Contains("لا توجد حركات مطابقة", csv);
                Assert.Contains("عدد الصفوف: 0", csv);
                Assert.Contains("7850.00", csv);
            }

            using (var stream = new MemoryStream())
            {
                new HtmlReportWriter().Write(doc, stream);
                var html = Encoding.UTF8.GetString(stream.ToArray());
                Assert.Contains("لا توجد حركات مطابقة", html);
                Assert.Contains("7,850.00", html);
            }

            using (var stream = new MemoryStream())
            {
                new ExcelReportWriter().Write(doc, stream);
                stream.Position = 0;
                using var workbook = new XLWorkbook(stream);
                var cells = workbook.Worksheets
                    .SelectMany(s => s.CellsUsed()).ToList();
                Assert.Contains(cells,
                    c => c.DataType == XLDataType.Number
                         && c.GetValue<decimal>() == 7850m);
                Assert.Contains(cells,
                    c => c.GetString().Contains("لا توجد حركات مطابقة"));
            }

            // بلا أي رصيد افتتاحي أصلًا: صفر = صفر ورسالة
            // الفراغ الصريحة حاضرة، لا جدول صامت ولا رقم مخترع.
            var emptyDoc = CustomReportExportBuilder.BuildDocument(
                new List<TreasuryTransaction>(),
                Filters(fromDay: 20, toDay: 31), IssuedAt, "مكتب تجريبي");
            Assert.Empty(emptyDoc.Validate());
            Assert.Equal(0m, Metric(emptyDoc, "الرصيد الافتتاحي"));
            Assert.Equal(0m, Metric(emptyDoc, "الرصيد الختامي"));
            Assert.Empty(Table(emptyDoc).Rows);
            Assert.Contains("لا توجد حركات مطابقة",
                Table(emptyDoc).EmptyText);
            using (var stream = new MemoryStream())
            {
                new CsvReportWriter().Write(emptyDoc, stream);
                var csv = Encoding.UTF8.GetString(stream.ToArray());
                Assert.Contains("لا توجد حركات مطابقة", csv);
                Assert.Contains("عدد الصفوف: 0", csv);
            }
        }

        [Fact]
        public void ReversedPeriodIsRejectedWithArabicMessage()
        {
            var filters = Filters(fromDay: 31, toDay: 5);
            var ex = Assert.Throws<InvalidOperationException>(
                () => CustomReportExportBuilder.BuildDocument(
                    Snapshot(), filters, IssuedAt, "مكتب تجريبي"));
            Assert.Contains("فترة معكوسة", ex.Message);
        }

        [Fact]
        public async Task AllFormatsCarrySameTotalsFromOneDocument()
        {
            var doc = CustomReportExportBuilder.BuildDocument(
                Snapshot(), Filters(), IssuedAt, "مكتب تجريبي");
            var table = Table(doc);

            // أعمدة وارد/صادر/تحويلات قابلة للجمع ومجموع صفوفها
            // يطابق الملخص، وصف الإجمالي فارغ فيها لصيغ SUM الحية
            var incomeIndex = table.Columns.FindIndex(c => c.Key == "income");
            var expenseIndex = table.Columns.FindIndex(c => c.Key == "expense");
            var transferIndex = table.Columns.FindIndex(c => c.Key == "transfer");
            Assert.Equal(5000m, table.SumDataRows(incomeIndex));
            Assert.Equal(4150m, table.SumDataRows(expenseIndex));
            Assert.Equal(3000m, table.SumDataRows(transferIndex));
            var total = table.Rows.Last();
            Assert.Equal(ReportRowKind.Total, total.Kind);
            Assert.Equal(ReportValueKind.Empty, total.Cells[incomeIndex].Kind);
            Assert.Equal(7850m, total.Cells[^1].Number);
            // قيم مكتوبة النوع: تاريخ ومبلغ لا نصوص
            var firstData = table.Rows.First(r => r.Kind == ReportRowKind.Data);
            Assert.Equal(ReportValueKind.Date, firstData.Cells[0].Kind);
            Assert.Equal(ReportValueKind.Money, firstData.Cells[incomeIndex].Kind);

            // Excel: صيغ SUM حية وخلايا رقمية/تاريخية حقيقية
            using (var stream = new MemoryStream())
            {
                new ExcelReportWriter().Write(doc, stream);
                stream.Position = 0;
                using var workbook = new XLWorkbook(stream);
                var sheet = workbook.Worksheet("تقرير مخصص");
                Assert.True(sheet.CellsUsed().Count(
                    c => c.HasFormula && c.FormulaA1.Contains("SUM")) >= 3);
                Assert.Contains(sheet.CellsUsed(),
                    c => c.DataType == XLDataType.DateTime);
                Assert.Contains(sheet.CellsUsed(),
                    c => c.DataType == XLDataType.Number && c.GetValue<decimal>() == 7850m);
            }

            // HTML وCSV يحملان نفس الإجماليات والفلاتر
            using (var stream = new MemoryStream())
            {
                new HtmlReportWriter().Write(doc, stream);
                var html = Encoding.UTF8.GetString(stream.ToArray());
                Assert.Contains("7,850.00", html);
                Assert.Contains("عدد الصفوف: 7", html);
                Assert.Contains("تكلفة مشتريات", html);
            }

            using (var stream = new MemoryStream())
            {
                new CsvReportWriter().Write(doc, stream);
                var csv = Encoding.UTF8.GetString(stream.ToArray());
                Assert.Contains("7850.00", csv);
                Assert.Contains("عدد الصفوف: 7", csv);
            }

            // PDF من نفس المستند، والتصدير عبر الخدمة يفرض الامتداد
            var dir = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), $"custom-report-{Guid.NewGuid():N}"));
            try
            {
                var service = new ExportService();
                foreach (var format in ExportService.TabularFormats)
                {
                    var result = await service.GenerateAsync(
                        doc, format, Path.Combine(dir.FullName, "تقرير.txt"));
                    Assert.True(result.Success, result.ErrorMessage);
                    Assert.True(File.Exists(result.FilePath));
                    if (format == ExportFormat.Pdf)
                    {
                        var bytes = await File.ReadAllBytesAsync(result.FilePath!);
                        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
                    }
                }
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }
    }
}
