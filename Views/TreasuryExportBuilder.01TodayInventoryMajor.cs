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
        /// <summary>
        /// حركة اليوم: وارد/صادر اليوم حسب نوع الحركة كما في الشاشة،
        /// مع الرصيد الرسمي الحالي والعهد. عمودا الوصف والحساب
        /// منفصلان بعناوينهما الصحيحة (كان الحساب يطبع تحت «الوصف»).
        /// </summary>
        public static ReportDocument BuildTodayMovementDocument(
            IReadOnlyList<TreasuryTransaction> snapshot, DateTime today,
            DateTime issuedAt, string? officeName = null,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            var day = today.Date;
            var ordered = Ordered(snapshot);
            var rows = ordered.Where(t => t.Date.Date == day).ToList();
            var todayTotals = FinancialSummaryService.SummarizeTreasury(
                rows, personalExpenseIds, partnerTreasuryTransactionIds);
            var totalIn = todayTotals.Operating.Income;
            var totalOut = todayTotals.Operating.Expense;
            var officialBalance = TreasuryBalanceService.GetOfficialBalance(ordered);
            var custody = TreasuryBalanceService.GetCustodyBalance(ordered);

            var table = new TableSection
            {
                Title = "حركات اليوم",
                SheetName = "حركة اليوم",
                EmptyText = "لا توجد حركات اليوم.",
                Columns = new List<ReportColumn>
                {
                    new("time", "الوقت", ReportValueKind.Text, 10, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("type", "النوع", ReportValueKind.Text, 20, ReportAlignment.Center),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 15, ReportAlignment.Center),
                    new("income", "وارد (حسب النوع)", ReportValueKind.Money, 15,
                        ReportAlignment.Center, isSummable: true),
                    new("expense", "صادر (حسب النوع)", ReportValueKind.Money, 15,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var t in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(t.Date.ToString("HH:mm",
                        System.Globalization.CultureInfo.InvariantCulture)),
                    ReportValue.FromText(t.Description),
                    ReportValue.FromText(TypeCellText(t)),
                    ReportValue.FromText(t.FromAccount),
                    ReportValue.FromText(t.ToAccount),
                    ReportValue.FromMoney(t.Amount),
                    IsIncomeType(t.Type) ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty,
                    // الصادر هنا تشغيلي: غير التشغيلي (شخصي/شركاء)
                    // مبلغه في عمود المبلغ وملخصه سطر منفصل.
                    IsExpenseType(t.Type) && !IsNonOperatingOutflow(
                        t, personalExpenseIds, partnerTreasuryTransactionIds)
                        ? ReportValue.FromMoney(t.Amount) : ReportValue.Empty));
            }
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.FromText("الإجمالي"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));

            var doc = new ReportDocument
            {
                Header = MakeHeader("حركة_اليوم", $"حركة اليوم {DateText(day)}",
                    "الخزينة", DateText(day),
                    new[]
                    {
                        $"اليوم: {DateText(day)}",
                        "الحساب: الكل",
                        "الوارد/الصادر حسب نوع الحركة (تحليل فترة، لا تعريف الرصيد)"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص اليوم",
                Metrics = new List<SummaryMetric>
                {
                    new("إيرادات اليوم (حسب النوع)", ReportValue.FromMoney(totalIn),
                        SummaryEmphasis.Income),
                    new("مصروفات تشغيلية اليوم (حسب النوع، بلا شخصي/مسحوبات شركاء)",
                        ReportValue.FromMoney(totalOut),
                        SummaryEmphasis.Expense),
                    new("صادر غير تشغيلي اليوم (شخصي + مسحوبات شركاء — نقدي لا مصروف تشغيل)",
                        ReportValue.FromMoney(todayTotals.NonOperatingOutflow)),
                    new("صافي اليوم التشغيلي (حسب النوع)", ReportValue.FromMoney(totalIn - totalOut)),
                    new("رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)",
                        ReportValue.FromMoney(officialBalance), SummaryEmphasis.Total),
                    new("منها عهد لدى الأفراد", ReportValue.FromMoney(custody))
                }
            });
            doc.Sections.Add(table);
            return doc;
        }

        /// <summary>
        /// جرد الخزينة: الرصيد الرسمي بتفصيله (كاش/بنك/محفظة/عهد
        /// لكل شخص)، إيداعات/سحوبات اليوم حسب النوع، وأحدث 5 حركات
        /// — نفس أرقام الشاشة الحالية.
        /// </summary>
        public static ReportDocument BuildInventoryDocument(
            IReadOnlyList<TreasuryTransaction> snapshot, DateTime today,
            DateTime issuedAt, string? officeName = null,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            var day = today.Date;
            var ordered = Ordered(snapshot);
            var breakdown = TreasuryBalanceService.GetBreakdown(ordered);
            var todayRows = ordered.Where(t => t.Date.Date == day).ToList();
            var inventoryTotals = FinancialSummaryService.SummarizeTreasury(
                todayRows, personalExpenseIds, partnerTreasuryTransactionIds);
            var todayDeposits = inventoryTotals.Operating.Income;
            var todayWithdrawals = inventoryTotals.Operating.Expense;
            var recent = ordered.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
                .Take(5).ToList();

            var doc = new ReportDocument
            {
                Header = MakeHeader("جرد_الخزينة", "تقرير جرد الخزينة",
                    "الخزينة", $"حتى {DateText(day)}",
                    new[]
                    {
                        "الرصيد لحظي من كل الحركات المسجلة",
                        "الحساب: الكل (كاش+بنك+محفظة+عهد)",
                        "إيداعات/سحوبات اليوم تحليل حسب النوع"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)",
                Metrics = new List<SummaryMetric>
                {
                    new("كاش", ReportValue.FromMoney(breakdown.Cash)),
                    new("حساب بنكي", ReportValue.FromMoney(breakdown.Bank)),
                    new("محفظة", ReportValue.FromMoney(breakdown.Wallet)),
                    new("عهد لدى الأفراد", ReportValue.FromMoney(breakdown.Custody)),
                    new("إجمالي رصيد الخزينة الرسمي", ReportValue.FromMoney(breakdown.Total),
                        SummaryEmphasis.Total),
                    new("إيداعات اليوم (حسب النوع)", ReportValue.FromMoney(todayDeposits),
                        SummaryEmphasis.Income),
                    new("مصروفات تشغيلية اليوم (حسب النوع، بلا شخصي/مسحوبات شركاء)",
                        ReportValue.FromMoney(todayWithdrawals),
                        SummaryEmphasis.Expense),
                    new("صادر غير تشغيلي اليوم (شخصي + مسحوبات شركاء — نقدي لا مصروف تشغيل)",
                        ReportValue.FromMoney(inventoryTotals.NonOperatingOutflow)),
                    new("صافي اليوم التشغيلي (حسب النوع)",
                        ReportValue.FromMoney(todayDeposits - todayWithdrawals))
                }
            });

            var custodyTable = new TableSection
            {
                Title = "تفصيل العهد لدى الأفراد",
                SheetName = "جرد الخزينة",
                EmptyText = "لا توجد عهد قائمة.",
                Columns = new List<ReportColumn>
                {
                    new("person", "حساب العهدة", ReportValueKind.Text, 30),
                    new("balance", "رصيد العهدة", ReportValueKind.Money, 18,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var kv in breakdown.CustodyByPerson.OrderBy(kv => kv.Key))
            {
                custodyTable.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(kv.Key), ReportValue.FromMoney(kv.Value)));
            }
            custodyTable.Rows.Add(ReportRow.Total(
                ReportValue.FromText("إجمالي العهد"), ReportValue.Empty));
            doc.Sections.Add(custodyTable);

            var recentTable = new TableSection
            {
                Title = "أحدث 5 حركات",
                SheetName = "جرد الخزينة",
                EmptyText = "لا توجد حركات مسجلة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("direction", "الاتجاه (حسب النوع)", ReportValueKind.Text, 16,
                        ReportAlignment.Center),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 15, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 34)
                }
            };
            foreach (var t in recent)
            {
                var direction =
                    FinancialSummaryService.IsSupervisionFeeMirrorType(t.Type)
                        ? "مرآة أتعاب — ليست حركة خزينة"
                        : IsInternalTransfer(t) ? InternalTransferTag
                        : IsIncomeType(t.Type) ? "وارد"
                        : IsExpenseType(t.Type) ? "صادر" : "تحويل";
                recentTable.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(direction),
                    ReportValue.FromText(t.FromAccount),
                    ReportValue.FromText(t.ToAccount),
                    ReportValue.FromMoney(t.Amount),
                    ReportValue.FromText(t.Description)));
            }
            doc.Sections.Add(recentTable);
            return doc;
        }

        /// <summary>
        /// المصروفات الرئيسية: أكبر 10 بنود (مصروف + تكلفة مشتريات)
        /// من جدول الحركات العامة في الفترة، والنسبة من إجمالي
        /// العشرة المعروضة — نفس تعريف الشاشة الحالي دون تغيير.
        /// </summary>
        public static ReportDocument BuildMajorExpensesDocument(
            IReadOnlyList<Transaction> periodSnapshot,
            DateTime fromDate, DateTime toDate,
            DateTime issuedAt, string? officeName = null)
        {
            var from = fromDate.Date;
            var to = toDate.Date;
            var expenses = periodSnapshot
                // تعريف ضيق مسمّى في الخدمة الموحدة: مصروف + تكلفة مشتريات فقط
                .Where(t => FinancialSummaryService.IsPerformanceExpenseType(t.Type) &&
                            t.Date.Date >= from && t.Date.Date <= to)
                .OrderByDescending(t => t.Amount)
                .Take(10)
                .ToList();
            var total = expenses.Sum(t => t.Amount);

            var table = new TableSection
            {
                Title = "أهم المصروفات (أكبر 10 بنود)",
                SheetName = "المصروفات الرئيسية",
                EmptyText = "لا توجد مصروفات في الفترة المختارة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("item", "البند", ReportValueKind.Text, 34),
                    new("type", "النوع", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true),
                    new("percent", "النسبة من إجمالي العشرة", ReportValueKind.Percent, 16,
                        ReportAlignment.Center)
                }
            };
            foreach (var t in expenses)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(t.Item),
                    ReportValue.FromText(TypeDisplayName(t.Type)),
                    ReportValue.FromMoney(t.Amount),
                    ReportValue.FromPercent(total > 0 ? t.Amount / total : 0)));
            }
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.FromText("إجمالي العشرة المعروضة"),
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromPercent(total > 0 ? 1 : 0)));

            var doc = new ReportDocument
            {
                Header = MakeHeader("المصروفات_الرئيسية", "المصروفات الرئيسية",
                    "الخزينة", PeriodText(from, to),
                    new[]
                    {
                        $"الفترة: {PeriodText(from, to)}",
                        "النوع: مصروف + تكلفة مشتريات (جدول الحركات العامة) — مرآة أتعاب الإشراف خارج المصروفات",
                        "أكبر 10 بنود فقط — النسبة من إجمالي العشرة لا من كل مصروفات الفترة"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new("إجمالي أهم 10 بنود", ReportValue.FromMoney(total),
                        SummaryEmphasis.Total),
                    new("عدد البنود المعروضة", ReportValue.FromNumber(expenses.Count)),
                    new("أكبر بند", ReportValue.FromMoney(
                        expenses.Count > 0 ? expenses[0].Amount : 0))
                }
            });
            doc.Sections.Add(table);
            return doc;
        }
    }
}
