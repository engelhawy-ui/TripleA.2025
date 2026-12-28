// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من TreasuryReportsPage.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    public static partial class TreasuryExportBuilder
    {
        // دخل/مصروفات الفترة حسب النوع مجمعة بالوصف — تعريف الشاشة الحالي.
        private static ReportDocument BuildGroupedByDescriptionDocument(
            IReadOnlyList<TreasuryTransaction> snapshot,
            DateTime fromDate, DateTime toDate, bool income,
            DateTime issuedAt, string? officeName,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            var from = fromDate.Date;
            var to = toDate.Date;
            var periodRows = Ordered(snapshot)
                .Where(t => t.Date.Date >= from && t.Date.Date <= to)
                .ToList();
            // تقرير المصروفات تشغيلي: الشخصي ومسحوبات الشركاء
            // خارج بنوده وإجماليه، ومبلغهما المستبعد معلن.
            decimal nonOperatingExcluded = income ? 0m : periodRows
                .Where(t => IsNonOperatingOutflow(
                    t, personalExpenseIds, partnerTreasuryTransactionIds))
                .Sum(t => t.Amount);
            var groups = periodRows
                .Where(t => income
                    ? IsIncomeType(t.Type)
                    : IsExpenseType(t.Type) && !IsNonOperatingOutflow(
                        t, personalExpenseIds, partnerTreasuryTransactionIds))
                .GroupBy(t => t.Description ?? "غير محدد")
                .Select(g => new { Item = g.Key, Amount = g.Sum(t => t.Amount), Count = g.Count() })
                .OrderByDescending(g => g.Amount)
                .ToList();
            var total = groups.Sum(g => g.Amount);
            var label = income ? "الدخل" : "المصروفات";

            var table = new TableSection
            {
                Title = $"تفاصيل {label} مجمعة بالوصف",
                SheetName = income ? "تقرير الدخل" : "تقرير المصروفات",
                EmptyText = $"لا توجد بنود {label} في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("description", "الوصف", ReportValueKind.Text, 40),
                    new("amount", "المبلغ", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true),
                    new("count", "عدد الحركات", ReportValueKind.Number, 14,
                        ReportAlignment.Center, isSummable: true),
                    new("percent", "النسبة", ReportValueKind.Percent, 13, ReportAlignment.Center)
                }
            };
            foreach (var g in groups)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(g.Item),
                    ReportValue.FromMoney(g.Amount),
                    ReportValue.FromNumber(g.Count),
                    ReportValue.FromPercent(total > 0 ? g.Amount / total : 0)));
            }
            table.Rows.Add(ReportRow.Total(
                ReportValue.FromText("الإجمالي"), ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromPercent(total > 0 ? 1 : 0)));

            var doc = new ReportDocument
            {
                Header = MakeHeader(income ? "تقرير_الدخل" : "تقرير_المصروفات",
                    $"تقرير {label} الفترة (حسب النوع)",
                    "الخزينة", PeriodText(from, to),
                    new[]
                    {
                        $"الفترة: {PeriodText(from, to)}",
                        income
                            ? "النوع: وارد + إيداع + دفعة عميل (حركات الخزينة)"
                            : "النوع: سحب + مصروف + مصروفات مكتب + دفع مورد + إصدار عهدة (حركات الخزينة) — مصروفات تشغيلية فقط: الشخصي ومسحوبات الشركاء خارجها",
                        "التجميع بالوصف كما هو مسجل"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new($"إجمالي {label}", ReportValue.FromMoney(total),
                        income ? SummaryEmphasis.Income : SummaryEmphasis.Expense),
                    new($"عدد بنود {label}", ReportValue.FromNumber(groups.Count)),
                    new($"متوسط البند", ReportValue.FromMoney(
                        groups.Count > 0 ? total / groups.Count : 0))
                }
            });
            if (!income && nonOperatingExcluded != 0)
                doc.Sections.Add(new TextSection
                {
                    Title = "صادر غير تشغيلي مستبعد",
                    Paragraphs = new List<string>
                    {
                        $"شخصي + مسحوبات شركاء بمبلغ {nonOperatingExcluded:0.00} ج.م " +
                        "صادر غير تشغيلي خرج نقديًا من الخزينة في الفترة ولم يدخل بنود المصروفات " +
                        "التشغيلية ولا إجماليها أعلاه — يظهر في دفتر الحركات والرصيد الرسمي."
                    }
                });
            doc.Sections.Add(table);
            return doc;
        }

        public static ReportDocument BuildIncomeDocument(
            IReadOnlyList<TreasuryTransaction> snapshot,
            DateTime fromDate, DateTime toDate,
            DateTime issuedAt, string? officeName = null) =>
            BuildGroupedByDescriptionDocument(snapshot, fromDate, toDate, true, issuedAt, officeName);

        public static ReportDocument BuildExpenseDocument(
            IReadOnlyList<TreasuryTransaction> snapshot,
            DateTime fromDate, DateTime toDate,
            DateTime issuedAt, string? officeName = null,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null) =>
            BuildGroupedByDescriptionDocument(snapshot, fromDate, toDate, false,
                issuedAt, officeName,
                personalExpenseIds, partnerTreasuryTransactionIds);

        /// <summary>
        /// تحليل الأداء: إيرادات الفترة (نوع وارد فقط) مقابل
        /// المصروفات (مصروف + تكلفة مشتريات) من جدول الحركات
        /// العامة، بنسبة المصروفات للإيرادات وتقييمها ومتوسطات
        /// الحركة — نفس تعريف الشاشة الحالي دون تغيير، وكان بلا
        /// أي إخراج (رسالة فقط) فأصبح مستندًا قابلًا للتصدير والطباعة.
        /// </summary>
        public static ReportDocument BuildPerformanceDocument(
            IReadOnlyList<Transaction> periodSnapshot,
            DateTime fromDate, DateTime toDate,
            DateTime issuedAt, string? officeName = null)
        {
            var from = fromDate.Date;
            var to = toDate.Date;
            var rows = periodSnapshot
                .Where(t => t.Date.Date >= from && t.Date.Date <= to)
                .ToList();

            // تعريف ضيق مسمّى في الخدمة الموحدة: وارد فقط مقابل مصروف + تكلفة مشتريات
            var incomeRows = rows.Where(t => FinancialSummaryService.IsPerformanceIncomeType(t.Type)).ToList();
            var expenseRows = rows.Where(t => t.Type == TransactionType.Expense).ToList();
            var costRows = rows.Where(t => t.Type == TransactionType.CostOfPurchase).ToList();
            var totalIncome = incomeRows.Sum(t => t.Amount);
            var totalExpenseOnly = expenseRows.Sum(t => t.Amount);
            var totalCost = costRows.Sum(t => t.Amount);
            var totalExpense = totalExpenseOnly + totalCost;
            var net = totalIncome - totalExpense;

            var metrics = new List<SummaryMetric>
            {
                new($"إجمالي الوارد ({incomeRows.Count} حركة)",
                    ReportValue.FromMoney(totalIncome), SummaryEmphasis.Income),
                new($"إجمالي الصادر ({expenseRows.Count + costRows.Count} حركة)",
                    ReportValue.FromMoney(totalExpense), SummaryEmphasis.Expense),
                new("صافي الفترة", ReportValue.FromMoney(net), SummaryEmphasis.Total)
            };
            string? rating = null;
            if (totalIncome > 0)
            {
                var ratio = totalExpense / totalIncome;
                metrics.Add(new SummaryMetric("نسبة المصروفات للإيرادات",
                    ReportValue.FromPercent(ratio)));
                rating = ratio <= 0.70m ? "ممتاز" : ratio <= 0.85m ? "جيد" : "يحتاج تحسين";
                metrics.Add(new SummaryMetric("الأداء المالي", ReportValue.FromText(rating)));
            }
            if (incomeRows.Count > 0)
                metrics.Add(new SummaryMetric("متوسط حركة الوارد",
                    ReportValue.FromMoney(totalIncome / incomeRows.Count)));
            if (expenseRows.Count + costRows.Count > 0)
                metrics.Add(new SummaryMetric("متوسط حركة الصادر",
                    ReportValue.FromMoney(totalExpense / (expenseRows.Count + costRows.Count))));

            var table = new TableSection
            {
                Title = "تفصيل الفترة حسب النوع",
                SheetName = "تحليل الأداء",
                EmptyText = "لا توجد حركات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("item", "البند", ReportValueKind.Text, 34),
                    new("count", "عدد الحركات", ReportValueKind.Number, 14, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 18, ReportAlignment.Center)
                }
            };
            table.Rows.Add(ReportRow.Data(
                ReportValue.FromText("إيرادات (وارد)"),
                ReportValue.FromNumber(incomeRows.Count),
                ReportValue.FromMoney(totalIncome)));
            table.Rows.Add(ReportRow.Data(
                ReportValue.FromText("مصروفات (مصروف)"),
                ReportValue.FromNumber(expenseRows.Count),
                ReportValue.FromMoney(totalExpenseOnly)));
            table.Rows.Add(ReportRow.Data(
                ReportValue.FromText("تكلفة مشتريات"),
                ReportValue.FromNumber(costRows.Count),
                ReportValue.FromMoney(totalCost)));
            table.Rows.Add(ReportRow.Subtotal(
                ReportValue.FromText("إجمالي المصروفات (مصروف + تكلفة مشتريات)"),
                ReportValue.FromNumber(expenseRows.Count + costRows.Count),
                ReportValue.FromMoney(totalExpense)));
            table.Rows.Add(ReportRow.Total(
                ReportValue.FromText("صافي الفترة (وارد − مصروفات)"),
                ReportValue.Empty,
                ReportValue.FromMoney(net)));

            var doc = new ReportDocument
            {
                Header = MakeHeader("تحليل_الأداء",
                    "تحليل الأداء (إيرادات/مصروفات الفترة حسب النوع)",
                    "الخزينة", PeriodText(from, to),
                    new[]
                    {
                        $"الفترة: {PeriodText(from, to)}",
                        "المصدر: جدول الحركات العامة — الوارد نوع «وارد» فقط (أتعاب محصّلة)، والصادر مصروف + تكلفة مشتريات؛ مرآة أتعاب الإشراف المستحقة خارج الدخل والمصروفات"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection { Title = "ملخص الأداء", Metrics = metrics });
            doc.Sections.Add(table);
            if (totalIncome <= 0)
            {
                doc.Sections.Add(new TextSection
                {
                    Title = "ملاحظة",
                    Paragraphs = new List<string>
                    {
                        "لا إيرادات (نوع وارد) في الفترة، فلا تُحسب نسبة المصروفات للإيرادات ولا تقييم الأداء."
                    }
                });
            }
            return doc;
        }
    }
}
