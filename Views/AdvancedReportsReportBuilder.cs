// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من AdvancedReportsWindow.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// حساب أقسام التقارير المتقدمة وبناء مستندها الموحد — منطق خالص
    /// بلا واجهة ولا قاعدة بيانات حتى يُختبر ببيانات اصطناعية.
    /// التعريفات كما هي على الشاشة (لا توحيد صامت): البطاقات من
    /// حركات الخزينة، والتحليلات من المعاملات، والموردون من الفواتير.
    /// </summary>
    public static partial class AdvancedReportsReportBuilder
    {
        public const string ReportTitle = "التقارير والإحصائيات المتقدمة";

        public const int TopLimit = 10;

        /// <summary>
        /// تعريف «أعلى العملاء» المعلن في الواجهة والمستند:
        /// الترتيب بإيراد العميل المحصّل في الفترة (وارد + دفع
        /// عميل فقط — الإيداع ليس إيراد عميل ومرآة أتعاب
        /// الإشراف مستحقة لا محصّلة فخارجة)، وأعلى 10 من
        /// العملاء ذوي إيراد موجب. عمود المصروفات مصروفات
        /// تشغيلية مرتبطة بالعميل (مصروف/دفع مورد/مصروف
        /// مكتب/تكلفة مشتريات/صندوق عهدة — السحب خارج)،
        /// والصافي إيراد العميل ناقصها. عدد المعاملات كل
        /// معاملات العميل بالفترة.
        /// </summary>
        public const string TopClientsDefinition =
            "أعلى العملاء مرتبون بإيراد العميل المحصّل بالفترة " +
            "(وارد + دفع عميل فقط؛ الإيداع ومرآة أتعاب الإشراف خارجان)، " +
            "أعلى 10 من ذوي إيراد موجب. المصروفات تشغيلية مرتبطة " +
            "بالعميل بلا سحب، والصافي الإيراد ناقصها.";

        private static readonly string[] MonthNames =
        {
            "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
            "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
        };

        // التعريف الموحّد من FinancialSummaryService (بند 6): دخل
        // واحد لكل التقارير، ومصروفات الأساس التشغيلي Operating —
        // البطاقات من حركات الخزينة والتحليلات من المعاملات،
        // واختلاف مصدر الجدول مصرّح به في المخرجات.
        public static bool IsIncomeType(TransactionType type) =>
            FinancialSummaryService.IsIncomeType(type);

        public static bool IsExpenseType(TransactionType type) =>
            FinancialSummaryService.IsExpenseType(type, FinancialBasis.Operating);

        /// <summary>اسم فئة المصروف في الرسم الدائري وملخص الفئات.</summary>
        public static string CategoryName(TransactionType type) => type switch
        {
            TransactionType.PaySupplier => "مدفوعات الموردين",
            TransactionType.OfficeExpense => "مصروفات المكتب",
            TransactionType.CostOfPurchase => "تكلفة المشتريات",
            TransactionType.PettyCash => "الصندوق الصغير",
            TransactionType.Withdrawal => "سحوبات",
            // كان يظهر «غير مصنف» رغم أنه نوع مصروف صريح — تسمية فقط،
            // بلا تغيير في ما يُحسب.
            TransactionType.Expense => "مصروفات عامة",
            _ => "غير مصنف"
        };

        public static string ArabicTypeName(TransactionType type)
        {
            if (FinancialSummaryService.IsSupervisionFeeMirrorType(type))
                return "أتعاب إشراف مستحقة (مرآة — خارج الدخل والمصروفات)";
            var field = typeof(TransactionType).GetField(type.ToString());
            var display = field?
                .GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.DisplayAttribute), false)
                .FirstOrDefault() as System.ComponentModel.DataAnnotations.DisplayAttribute;
            return display?.Name ?? type.ToString();
        }

        public static AdvancedReportsAnalytics Compute(AdvancedReportsSnapshot snapshot)
        {
            var from = snapshot.FromInclusive;
            var toEnd = snapshot.ToInclusiveEnd;

            var treasury = snapshot.TreasuryRows
                .Where(t => t.Date >= from && t.Date <= toEnd)
                .OrderBy(t => t.Date)
                .ToList();
            var transactions = snapshot.TransactionRows
                .Where(t => t.Date >= from && t.Date <= toEnd)
                .OrderBy(t => t.Date)
                .ToList();
            var invoices = snapshot.InvoiceRows
                .Where(pi => pi.Date >= from && pi.Date <= toEnd)
                .OrderBy(pi => pi.Date)
                .ToList();

            var summary = FinancialSummaryService.Summarize(
                treasury.Where(t => !t.IsNonOperatingOutflow),
                FinancialBasis.Operating, t => t.Type, t => t.Amount);
            var analytics = new AdvancedReportsAnalytics
            {
                SummaryIncome = summary.Income,
                SummaryExpense = summary.Expense,
                SummaryNonOperatingOutflow = treasury
                    .Where(t => t.IsNonOperatingOutflow)
                    .Sum(t => t.Amount),
                SummaryTransactionCount = treasury.Count,
                PurchaseInvoicesTotal = invoices
                    .Where(pi => pi.Payer == PurchaseInvoicePayer.Office)
                    .Sum(pi => pi.TotalAmount),
                ClientDirectInvoicesTotal = invoices
                    .Where(pi => pi.Payer != PurchaseInvoicePayer.Office)
                    .Sum(pi => pi.TotalAmount),
                ClientDirectInvoiceCount = invoices
                    .Count(pi => pi.Payer != PurchaseInvoicePayer.Office),
                SupervisionFeeMirrorTotal = transactions
                    .Where(t => FinancialSummaryService.IsSupervisionFeeMirrorType(t.Type))
                    .Sum(t => t.Amount),
                InvoiceCount = invoices.Count,
                TransactionCount = transactions.Count,
                TreasuryDetail = treasury,
                InvoiceDetail = invoices
            };

            analytics.Monthly = ComputeMonthly(transactions, from, snapshot.ToDate.Date);
            (analytics.Categories, analytics.CategoryTotal) = ComputeCategories(transactions);
            (analytics.TopClients, analytics.TopClientsTotalCount) = ComputeTopClients(transactions);
            (analytics.TopSuppliers, analytics.TopSuppliersTotalCount) = ComputeTopSuppliers(invoices);
            return analytics;
        }

        /// <summary>
        /// سلسلة أشهر كاملة من شهر البداية لشهر النهاية: الشهر الغائب
        /// يظهر بأصفار بدل أن يقفز الرسم والجدول فوقه.
        /// </summary>
        private static List<MonthlyAnalysisData> ComputeMonthly(
            List<AdvancedTransactionRow> transactions, DateTime from, DateTime to)
        {
            var byMonth = transactions
                .GroupBy(t => new { t.Date.Year, t.Date.Month })
                .ToDictionary(g => (g.Key.Year, g.Key.Month), g => g.ToList());

            var result = new List<MonthlyAnalysisData>();
            var cursor = new DateTime(from.Year, from.Month, 1);
            var last = new DateTime(to.Year, to.Month, 1);
            while (cursor <= last)
            {
                byMonth.TryGetValue((cursor.Year, cursor.Month), out var rows);
                rows ??= new List<AdvancedTransactionRow>();
                var totals = FinancialSummaryService.Summarize(
                    rows, FinancialBasis.Operating, t => t.Type, t => t.Amount);
                var income = totals.Income;
                var expense = totals.Expense;
                result.Add(new MonthlyAnalysisData
                {
                    Month = $"{MonthNames[cursor.Month - 1]} {cursor.Year}",
                    Year = cursor.Year,
                    MonthNumber = cursor.Month,
                    Income = income,
                    Expense = expense,
                    NetProfit = income - expense,
                    // نقاط مئوية كما على الشاشة؛ 0 عند غياب الإيرادات
                    // (تعريف قائم مُصرَّح به في قسم التعريفات).
                    ProfitPercentage = income > 0
                        ? (double)((income - expense) / income) * 100 : 0,
                    TransactionCount = rows.Count
                });
                cursor = cursor.AddMonths(1);
            }
            return result;
        }

        private static (List<CategoryData> Categories, decimal Total) ComputeCategories(
            List<AdvancedTransactionRow> transactions)
        {
            var grouped = transactions
                .Where(t => IsExpenseType(t.Type))
                .GroupBy(t => CategoryName(t.Type))
                .Select(g => new { Category = g.Key, Amount = g.Sum(t => t.Amount) })
                .OrderByDescending(x => x.Amount)
                .ThenBy(x => x.Category, StringComparer.CurrentCulture)
                .ToList();

            // النسبة من إجمالي كل مصروفات المعاملات قبل أي قصّ لأعلى 10.
            var total = grouped.Sum(x => x.Amount);
            var categories = grouped.Take(TopLimit)
                .Select(x => new CategoryData
                {
                    Category = x.Category,
                    Amount = x.Amount,
                    Percentage = total > 0 ? (double)x.Amount / (double)total : 0
                })
                .ToList();
            return (categories, total);
        }

        /// <summary>أعلى العملاء بتعريف <see cref="TopClientsDefinition"/>.</summary>
        private static (List<TopClientData> Top, int TotalCount) ComputeTopClients(
            List<AdvancedTransactionRow> transactions)
        {
            var grouped = transactions
                .Where(t => t.ClientId.HasValue)
                .GroupBy(t => t.ClientId!.Value)
                .Select(g =>
                {
                    // إيراد عميل محصّل: وارد + دفع عميل فقط
                    // (IsClientRevenueType) — لا إيداع ولا مرآة.
                    var income = g
                        .Where(t => FinancialSummaryService
                            .IsClientRevenueType(t.Type))
                        .Sum(t => t.Amount);
                    // مصروفات تشغيلية مرتبطة بالعميل بلا سحب
                    // (السحب توزيع/شخصي لا تكلفة عميل).
                    var expense = g
                        .Where(t => FinancialSummaryService.IsExpenseType(
                                        t.Type, FinancialBasis.Operating)
                                    && t.Type != TransactionType.Withdrawal)
                        .Sum(t => t.Amount);
                    return new TopClientData
                    {
                        ClientName = g.Select(t => t.ClientName)
                            .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "غير معروف",
                        TransactionCount = g.Count(),
                        TotalIncome = income,
                        TotalExpense = expense,
                        TotalAmount = income - expense
                    };
                })
                .Where(c => c.TotalIncome > 0)
                .OrderByDescending(c => c.TotalIncome)
                .ThenByDescending(c => c.TotalAmount)
                .ThenBy(c => c.ClientName, StringComparer.CurrentCulture)
                .ToList();
            // لا بديل «كل العملاء بأصفار» عند الفراغ: القسم فارغ صراحة.
            return (grouped.Take(TopLimit).ToList(), grouped.Count);
        }

        private static (List<TopSupplierData> Top, int TotalCount) ComputeTopSuppliers(
            List<AdvancedInvoiceRow> invoices)
        {
            // أهم الموردين بفواتير المكتب فقط: فاتورة دفعها العميل
            // مباشرة لا تصنع مديونية مكتب ولا ترفع موردًا في الترتيب.
            var grouped = invoices
                .Where(pi => pi.Payer == PurchaseInvoicePayer.Office)
                .GroupBy(pi => pi.SupplierId)
                .Select(g => new TopSupplierData
                {
                    SupplierName = g.Select(pi => pi.SupplierName)
                        .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "غير معروف",
                    PaymentCount = g.Count(),
                    TotalAmount = g.Sum(pi => pi.TotalAmount)
                })
                .OrderByDescending(s => s.TotalAmount)
                .ThenBy(s => s.SupplierName, StringComparer.CurrentCulture)
                .ToList();
            return (grouped.Take(TopLimit).ToList(), grouped.Count);
        }

        // ---------- نماذج الرسوم (من بيانات اللقطة نفسها) ----------

        public static PlotModel CreateMonthlyPlotModel(IReadOnlyList<MonthlyAnalysisData> monthly)
        {
            var model = new PlotModel { Title = "التحليل المالي الشهري (المعاملات)", Background = OxyColors.White };
            var xAxis = new CategoryAxis { Position = AxisPosition.Bottom, Title = "الشهر" };
            var yAxis = new LinearAxis { Position = AxisPosition.Left, Title = "المبلغ (ج.م)" };
            var incomeSeries = new LineSeries
            {
                Title = "الإيرادات",
                Color = OxyColors.Green,
                StrokeThickness = 2,
                MarkerType = MarkerType.Circle,
                MarkerSize = 4
            };
            var expenseSeries = new LineSeries
            {
                Title = "المصروفات التشغيلية",
                Color = OxyColors.Red,
                StrokeThickness = 2,
                MarkerType = MarkerType.Circle,
                MarkerSize = 4
            };
            for (var i = 0; i < monthly.Count; i++)
            {
                xAxis.Labels.Add(monthly[i].Month);
                incomeSeries.Points.Add(new DataPoint(i, (double)monthly[i].Income));
                expenseSeries.Points.Add(new DataPoint(i, (double)monthly[i].Expense));
            }
            model.Axes.Add(xAxis);
            model.Axes.Add(yAxis);
            model.Series.Add(incomeSeries);
            model.Series.Add(expenseSeries);
            return model;
        }

        public static PlotModel CreateCategoryPlotModel(IReadOnlyList<CategoryData> categories)
        {
            var model = new PlotModel { Title = "توزيع المصروفات التشغيلية حسب الفئة (المعاملات)", Background = OxyColors.White };
            var pieSeries = new PieSeries
            {
                // وسائط OxyPlot: {0} القيمة، {1} التسمية، {2} النسبة.
                // كان الخارجي «{1} - {0:P1}» فيعرض مبلغ الفئة كنسبة
                // مئوية خاطئة؛ الصحيح نسبة الشريحة {2}.
                InsideLabelFormat = null,
                OutsideLabelFormat = "{1} - {2:P1}"
            };
            var colors = new[]
            {
                OxyColors.Blue, OxyColors.Orange, OxyColors.Green, OxyColors.Purple,
                OxyColors.Cyan, OxyColors.Magenta, OxyColors.Yellow, OxyColors.Gray
            };
            for (var i = 0; i < categories.Count; i++)
            {
                pieSeries.Slices.Add(new PieSlice(categories[i].Category, (double)categories[i].Amount)
                {
                    Fill = colors[i % colors.Length]
                });
            }
            model.Series.Add(pieSeries);
            return model;
        }

        // ---------- بناء المستند الموحد ----------

        public static ReportDocument Build(
            AdvancedReportsSnapshot snapshot,
            AdvancedReportsAnalytics analytics,
            string? officeName,
            string? logoPath,
            DateTime issuedAt,
            byte[]? monthlyChartPng,
            byte[]? categoryChartPng)
        {
            var periodText =
                $"{snapshot.FromDate.Date:yyyy-MM-dd} إلى {snapshot.ToDate.Date:yyyy-MM-dd}";
            var document = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    // عدد الصفوف في اسم الملف مع الفترة (عبر PeriodText)
                    ReportType =
                        $"تقرير متقدم - {analytics.SummaryTransactionCount} حركة خزينة " +
                        $"و{analytics.TransactionCount} معاملة و{analytics.InvoiceCount} فاتورة",
                    Title = ReportTitle,
                    PeriodText = periodText,
                    AppliedFilters = new List<string>
                    {
                        $"الفترة مطبقة على كل الأقسام من لقطة واحدة أعيد استعلامها لحظة الإخراج: {periodText}",
                        $"عدد الصفوف: {analytics.SummaryTransactionCount} حركة خزينة، " +
                        $"{analytics.TransactionCount} معاملة، {analytics.InvoiceCount} فاتورة مشتريات، " +
                        $"{analytics.Monthly.Count} شهر، {analytics.Categories.Count} فئة مصروف",
                        $"أهم العملاء: أعلى {analytics.TopClients.Count} من {analytics.TopClientsTotalCount} عميل " +
                        $"ذوي إيراد موجب — {TopClientsDefinition} أهم الموردين: أعلى {analytics.TopSuppliers.Count} " +
                        $"من {analytics.TopSuppliersTotalCount} مورد حسب إجمالي فواتير المكتب فقط " +
                        $"(فواتير العميل المباشرة التوثيقية: {analytics.ClientDirectInvoiceCount} " +
                        $"بإجمالي {analytics.ClientDirectInvoicesTotal:N2} ج.م خارج المديونية)",
                        "المصادر: النظرة العامة من حركات الخزينة؛ التحليل الشهري والفئات " +
                        "والعملاء والرسوم من المعاملات؛ الموردون والفواتير من فواتير المشتريات"
                    },
                    IssuedAt = issuedAt
                }
            };

            document.Sections.Add(BuildSummarySection(analytics));
            document.Sections.Add(BuildDefinitionsSection());
            document.Sections.Add(new ImageSection
            {
                Title = "رسم التحليل المالي الشهري (المعاملات)",
                SheetName = "التحليل الشهري",
                PngBytes = monthlyChartPng,
                Caption = "المصدر: المعاملات — الإيرادات والمصروفات شهريًا؛ " +
                          "الأشهر الغائبة بأصفار. جدول البيانات في قسم «التحليل الشهري المفصل».",
                EmptyText = "لا توجد بيانات لرسم التحليل الشهري في الفترة المختارة — " +
                            "جدول الأشهر بأصفار في قسم «التحليل الشهري المفصل».",
                DataTableNote = "رسم التحليل المالي الشهري — يظهر صورةً في PDF وHTML؛ " +
                                "جدول بياناته هو جدول «التحليل الشهري المفصل» التالي في هذه الورقة."
            });
            document.Sections.Add(BuildMonthlyTable(analytics));
            document.Sections.Add(new ImageSection
            {
                Title = "رسم توزيع المصروفات التشغيلية حسب الفئة (المعاملات)",
                SheetName = "ملخص الفئات",
                PngBytes = categoryChartPng,
                Caption = "المصدر: مصروفات تشغيلية في المعاملات مصنفة بالنوع؛ النسبة من إجمالي " +
                          "المصروفات التشغيلية. جدول البيانات في قسم «ملخص الفئات».",
                EmptyText = "لا توجد مصروفات تشغيلية في المعاملات في الفترة المختارة لرسم توزيع الفئات.",
                DataTableNote = "رسم توزيع المصروفات التشغيلية حسب الفئة — يظهر صورةً في PDF وHTML؛ " +
                                "جدول بياناته هو جدول «ملخص الفئات» التالي في هذه الورقة."
            });
            document.Sections.Add(BuildCategoryTable(analytics));
            document.Sections.Add(BuildTopClientsTable(analytics));
            document.Sections.Add(BuildTopSuppliersTable(analytics));
            document.Sections.Add(BuildTreasuryDetailTable(analytics));
            document.Sections.Add(BuildInvoiceDetailTable(analytics));
            if (analytics.ClientDirectInvoiceCount > 0)
                document.Sections.Add(BuildClientDirectInvoiceDetailTable(analytics));
            return document;
        }
    }
}
