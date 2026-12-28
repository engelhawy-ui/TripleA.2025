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
    /// <summary>
    /// باني مستندات تقارير الخزينة عبر نواة التصدير الموحدة
    /// (Services/Export): كل دالة تأخذ لقطة واحدة مادية من الحركات
    /// وتبني ReportDocument واحدًا يغذي Excel/HTML/PDF/CSV والطباعة،
    /// فلا تختلف الأرقام بين صيغة وأخرى ولا بين الملخص والتفاصيل.
    /// تعريفات الأرقام هي تعريفات الشاشة الحالية دون تغيير:
    /// رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) من
    /// TreasuryBalanceService، وتحليل الفترة حسب نوع الحركة حيث
    /// كان كذلك. التحويل الداخلي بين حسابين رسميين يظهر بمبلغه
    /// وحسابَي من/إلى موسومًا «تحويل داخلي» ولا يظهر 0/0.
    /// </summary>
    public static partial class TreasuryExportBuilder
    {
        public const string AllAccounts = "الكل";

        public const string InternalTransferTag = "تحويل داخلي";

        // أسماء عربية لأنواع الحركات (العرض والفلترة والتصدير)
        private static readonly Dictionary<TransactionType, string> TypeNames = new()
        {
            [TransactionType.Income] = "وارد",
            [TransactionType.Expense] = "مصروف",
            [TransactionType.CostOfPurchase] = "تكلفة مشتريات",
            [TransactionType.TreasuryTransfer] = "تحويل خزينة",
            [TransactionType.PettyCash] = "صندوق عهدة",
            [TransactionType.Deposit] = "إيداع",
            [TransactionType.Withdrawal] = "سحب",
            [TransactionType.Transfer] = "تحويل",
            [TransactionType.IssueCommitment] = "إصدار عهدة",
            [TransactionType.PaySupplier] = "دفع مورد",
            [TransactionType.CustomerPayment] = "دفعة عميل",
            [TransactionType.Other] = "أخرى",
            [TransactionType.OfficeExpense] = "مصروفات مكتب",
            [TransactionType.SupervisionFeeAccrual] =
                "أتعاب إشراف مستحقة (مرآة — ليست حركة خزينة)",
        };

        public static string TypeDisplayName(TransactionType type) =>
            TypeNames.TryGetValue(type, out var name) ? name : type.ToString();

        // التعريف الموحّد من FinancialSummaryService (بند 6): دخل
        // واحد لكل التقارير، ومصروفات أساس الخزينة حسب النوع
        // TreasuryByType — لتحليل إيرادات/مصروفات الفترة فقط؛
        // رصيد الخزينة الرسمي تعريفه حسابي لا نوعي.
        public static bool IsIncomeType(TransactionType type) =>
            FinancialSummaryService.IsIncomeType(type);

        public static bool IsExpenseType(TransactionType type) =>
            FinancialSummaryService.IsExpenseType(type, FinancialBasis.TreasuryByType);

        /// <summary>
        /// صادر غير تشغيلي (شخصي/مسحوبات شركاء) — خارج مصروفات
        /// التشغيل في هذه المستندات، ويبقى صادرًا نقديًا في
        /// الدفتر والرصيد الرسمي. بلا مجموعتي تصنيف تُعرَّف
        /// مسحوبات الشركاء ببادئة حسابها وحدها.
        /// </summary>
        public static bool IsNonOperatingOutflow(
            TreasuryTransaction transaction,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null) =>
            FinancialSummaryService.IsNonOperatingTreasuryOutflow(
                transaction, personalExpenseIds,
                partnerTreasuryTransactionIds);

        /// <summary>تحويل بين حسابين من حسابات الخزينة الرسمية: لا يغيّر الرصيد الرسمي.</summary>
        public static bool IsInternalTransfer(TreasuryTransaction transaction) =>
            TreasuryBalanceService.IsOfficialAccount(transaction.FromAccount) &&
            TreasuryBalanceService.IsOfficialAccount(transaction.ToAccount);

        /// <summary>
        /// مطابقة حساب لفلتر الحساب: «الكل» يطابق أي حساب، و«عهدة»
        /// تطابق كل حسابات العهد («عهدة» أو «عهدة &lt;اسم&gt;»)،
        /// وغيرهما مطابقة اسم كاملة.
        /// </summary>
        public static bool AccountMatches(string? account, string? accountFilter)
        {
            if (string.IsNullOrWhiteSpace(accountFilter) || accountFilter == AllAccounts)
                return true;
            if (accountFilter == TreasuryBalanceService.CustodyMarker)
                return TreasuryBalanceService.IsCustodyAccount(account);
            return string.Equals(account, accountFilter, StringComparison.Ordinal);
        }

        private static bool TouchesAccount(TreasuryTransaction transaction, string accountFilter) =>
            AccountMatches(transaction.FromAccount, accountFilter) ||
            AccountMatches(transaction.ToAccount, accountFilter);

        /// <summary>نص خلية النوع: النوع الأصلي مع وسم التحويل الداخلي عند انطباقه.</summary>
        public static string TypeCellText(TreasuryTransaction transaction)
        {
            var name = TypeDisplayName(transaction.Type);
            if (FinancialSummaryService.IsSupervisionFeeMirrorType(transaction.Type))
                return name;
            if (IsInternalTransfer(transaction))
                return $"{name} — {InternalTransferTag}";
            if (!TreasuryBalanceService.IsOfficialAccount(transaction.FromAccount) &&
                !TreasuryBalanceService.IsOfficialAccount(transaction.ToAccount))
                return $"{name} — خارج حسابات الخزينة";
            return name;
        }

        private static string DateText(DateTime date) =>
            date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        private static string PeriodText(DateTime from, DateTime to) =>
            $"{DateText(from)} إلى {DateText(to)}";

        private static ReportHeader MakeHeader(string reportType, string title, string entityName,
            string periodText, IEnumerable<string> appliedFilters, DateTime issuedAt, string? officeName) =>
            new()
            {
                OfficeName = officeName ?? string.Empty,
                ReportType = reportType,
                Title = title,
                EntityName = entityName,
                PeriodText = periodText,
                AppliedFilters = appliedFilters.ToList(),
                IssuedAt = issuedAt
            };

        // مرآة أتعاب الإشراف (SupervisionFeeAccrual) قيد استحقاق على
        // العميل في جدول المعاملات، ليست دخلًا ولا مصروف مكتب ولا
        // حركة خزينة: تُستبعد من كل مستندات الخزينة حتى لو مرّرها
        // مستدعٍ خطأً ضمن حركات الخزينة، فأثرها في الرصيد صفر.
        // وفواتير دفعها العميل مباشرة لا تولّد حركة خزينة أصلًا.
        private static List<TreasuryTransaction> Ordered(IEnumerable<TreasuryTransaction> snapshot) =>
            snapshot
                .Where(t => !FinancialSummaryService.IsSupervisionFeeMirrorType(t.Type))
                .OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();

        /// <summary>
        /// دفتر حركات الخزينة الكامل للفترة برصيد جارٍ، من لقطة واحدة
        /// لكل الحركات (الافتتاحي والفترة والختامي من نفس اللقطة).
        /// بلا فلتر حساب: الرصيد هو الرسمي (كاش+بنك+محفظة+عهد)
        /// والوارد/الصادر دخول/خروج الحسابات الرسمية. بفلتر حساب:
        /// الحركات الماسة للحساب فقط والرصيد رصيد ذلك الحساب وحده،
        /// ويُذكر ذلك في الترويسة واسم الملف.
        /// </summary>
        public static ReportDocument BuildLedgerDocument(
            IReadOnlyList<TreasuryTransaction> snapshot,
            DateTime fromDate, DateTime toDate, string? accountFilter,
            DateTime issuedAt, string? officeName = null,
            string reportType = "كشف_حركات_الخزينة", string? title = null)
        {
            var from = fromDate.Date;
            var to = toDate.Date;
            var account = string.IsNullOrWhiteSpace(accountFilter) ? AllAccounts : accountFilter.Trim();
            var filtered = account != AllAccounts;
            var ordered = Ordered(snapshot);

            decimal Delta(TreasuryTransaction t)
            {
                if (!filtered)
                    return TreasuryBalanceService.OfficialDelta(t);
                decimal delta = 0;
                if (AccountMatches(t.ToAccount, account))
                    delta += t.Amount;
                if (AccountMatches(t.FromAccount, account))
                    delta -= t.Amount;
                return delta;
            }

            var opening = ordered.Where(t => t.Date.Date < from).Sum(Delta);
            var periodRows = ordered
                .Where(t => t.Date.Date >= from && t.Date.Date <= to &&
                            (!filtered || TouchesAccount(t, account)))
                .ToList();

            var balanceLabel = filtered
                ? $"رصيد حساب {account}"
                : "رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)";
            var table = new TableSection
            {
                Title = "دفتر الحركات",
                SheetName = "دفتر الحركات",
                EmptyText = "لا توجد حركات في الفترة/الحساب المختار.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("type", "النوع", ReportValueKind.Text, 20, ReportAlignment.Center),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 15, ReportAlignment.Center),
                    new("income", filtered ? "وارد للحساب" : "وارد للخزينة",
                        ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("expense", filtered ? "صادر من الحساب" : "صادر من الخزينة",
                        ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("balance", "الرصيد الجاري", ReportValueKind.Money, 16, ReportAlignment.Center)
                }
            };

            decimal running = opening;
            decimal totalIncome = 0, totalExpense = 0, internalTotal = 0;
            var internalCount = 0;
            foreach (var t in periodRows)
            {
                var delta = Delta(t);
                running += delta;
                var income = delta > 0 ? delta : 0;
                var expense = delta < 0 ? -delta : 0;
                totalIncome += income;
                totalExpense += expense;
                if (IsInternalTransfer(t))
                {
                    internalCount++;
                    internalTotal += t.Amount;
                }

                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(t.Date),
                    ReportValue.FromText(t.Description),
                    ReportValue.FromText(TypeCellText(t)),
                    ReportValue.FromText(t.FromAccount),
                    ReportValue.FromText(t.ToAccount),
                    ReportValue.FromMoney(t.Amount),
                    // فارغ لا صفر: التحويل الداخلي لا وارد ولا صادر، ومبلغه في عمود المبلغ
                    income > 0 ? ReportValue.FromMoney(income) : ReportValue.Empty,
                    expense > 0 ? ReportValue.FromMoney(expense) : ReportValue.Empty,
                    ReportValue.FromMoney(running)));
            }

            // الإجماليات تصل لكل مخرج: وارد/صادر بصيغة SUM حية في
            // Excel ومحسوبة من الصفوف في باقي الصيغ، والختامي صريح.
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty,
                ReportValue.FromText("الإجمالي"),
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromMoney(running)));

            var doc = new ReportDocument
            {
                Header = MakeHeader(reportType,
                    title ?? (filtered ? $"كشف حركات حساب {account}" : "كشف حركات الخزينة"),
                    filtered ? account : "الخزينة",
                    PeriodText(from, to),
                    new[]
                    {
                        $"الفترة: {PeriodText(from, to)}",
                        filtered
                            ? $"الحساب: {account} (الرصيد الجاري رصيد هذا الحساب وحده)"
                            : "الحساب: الكل (الرصيد الجاري هو رصيد الخزينة الرسمي كاش+بنك+محفظة+عهد)"
                    },
                    issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new($"{balanceLabel} — افتتاحي", ReportValue.FromMoney(opening)),
                    new(filtered ? "إجمالي الوارد للحساب" : "إجمالي الوارد للخزينة",
                        ReportValue.FromMoney(totalIncome), SummaryEmphasis.Income),
                    new(filtered ? "إجمالي الصادر من الحساب" : "إجمالي الصادر من الخزينة",
                        ReportValue.FromMoney(totalExpense), SummaryEmphasis.Expense),
                    new($"تحويلات داخلية ({internalCount} حركة) — لا تغيّر الرصيد الرسمي",
                        ReportValue.FromMoney(internalTotal)),
                    new("صافي حركة الفترة", ReportValue.FromMoney(totalIncome - totalExpense)),
                    new($"{balanceLabel} — ختامي", ReportValue.FromMoney(running), SummaryEmphasis.Total)
                }
            });
            doc.Sections.Add(table);
            doc.Sections.Add(new TextSection
            {
                Title = "تعريف الرصيد",
                Paragraphs = new List<string>
                {
                    filtered
                        ? $"الرصيد الجاري هو رصيد حساب {account} وحده (إلى − من) من بداية الحركات، والافتتاحي رصيده قبل {DateText(from)}."
                        : "الرصيد الجاري هو رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) — العهد لدى الأفراد داخله — والافتتاحي رصيده قبل بداية الفترة. التحويل الداخلي بين حسابين رسميين يظهر بمبلغه وحسابَي من/إلى ولا يغيّر الرصيد. مرآة أتعاب الإشراف المستحقة وفواتير دفعها العميل مباشرة ليستا حركات خزينة وأثرهما هنا صفر."
                }
            });
            return doc;
        }

        /// <summary>
        /// سجل حركات الخزينة كما هو معروض بعد الفلاتر المطبقة فعلًا:
        /// الصفوف لقطة واحدة من المعروض، والإجمالي تحت عموده الصحيح
        /// (مجموع عمود المبلغ)، وإيرادات/مصروفات الفترة حسب النوع
        /// والرصيد الرسمي في قسم الملخص لا مكدسة في خلية وصف.
        /// </summary>
        public static ReportDocument BuildHistoryDocument(
            IReadOnlyList<TreasuryTransaction> filteredRows,
            IReadOnlyList<string> appliedFilters,
            string periodText, string entityName,
            decimal finalOfficialBalance, decimal custodyBalance,
            DateTime issuedAt, string? officeName = null,
            IReadOnlySet<int>? personalExpenseIds = null,
            IReadOnlySet<int>? partnerTreasuryTransactionIds = null)
        {
            var rows = Ordered(filteredRows);
            var periodTotals = FinancialSummaryService.SummarizeTreasury(
                rows, personalExpenseIds, partnerTreasuryTransactionIds);
            var totalDeposits = periodTotals.Operating.Income;
            var totalWithdrawals = periodTotals.Operating.Expense;

            var table = new TableSection
            {
                Title = "سجل الحركات",
                SheetName = "سجل حركات الخزينة",
                EmptyText = "لا توجد حركات مطابقة للفلاتر المطبقة.",
                Columns = new List<ReportColumn>
                {
                    new("id", "ID", ReportValueKind.Number, 9, ReportAlignment.Center),
                    new("datetime", "التاريخ والوقت", ReportValueKind.Text, 17, ReportAlignment.Center),
                    new("type", "نوع العملية", ReportValueKind.Text, 20, ReportAlignment.Center),
                    new("amount", "المبلغ", ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("description", "الوصف/الملاحظات", ReportValueKind.Text, 34),
                    new("employee", "الموظف", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("balance", "رصيد الخزينة الرسمي بعد الحركة",
                        ReportValueKind.Money, 18, ReportAlignment.Center)
                }
            };

            foreach (var t in rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromNumber(t.Id),
                    ReportValue.FromText(t.Date.ToString("yyyy-MM-dd HH:mm",
                        System.Globalization.CultureInfo.InvariantCulture)),
                    ReportValue.FromText(TypeCellText(t)),
                    ReportValue.FromMoney(t.Amount),
                    ReportValue.FromText(t.FromAccount),
                    ReportValue.FromText(t.ToAccount),
                    ReportValue.FromText(t.Description),
                    ReportValue.FromText(t.Employee?.Name),
                    ReportValue.FromMoney(t.BalanceAfterTransaction)));
            }

            // الإجمالي تحت عمود المبلغ نفسه (SUM حية في Excel)،
            // والرصيد الرسمي الحالي سطر تسوية تحت عمود الرصيد.
            table.Rows.Add(ReportRow.Total(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("الإجمالي"),
                ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty));
            table.Rows.Add(ReportRow.Reconciliation(
                ReportValue.Empty, ReportValue.Empty,
                ReportValue.FromText("رصيد الخزينة الرسمي الحالي (كل الحركات)"),
                ReportValue.Empty,
                ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                ReportValue.Empty,
                ReportValue.FromMoney(finalOfficialBalance)));

            var doc = new ReportDocument
            {
                Header = MakeHeader("سجل_حركات_الخزينة", "سجل حركات الخزينة الكامل",
                    entityName, periodText, appliedFilters, issuedAt, officeName)
            };
            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص المعروض",
                Metrics = new List<SummaryMetric>
                {
                    new("عدد الحركات المعروضة", ReportValue.FromNumber(rows.Count)),
                    new("إيرادات الفترة (حسب النوع)", ReportValue.FromMoney(totalDeposits),
                        SummaryEmphasis.Income),
                    new("مصروفات تشغيلية بالفترة (حسب النوع، بلا شخصي/مسحوبات شركاء)",
                        ReportValue.FromMoney(totalWithdrawals),
                        SummaryEmphasis.Expense),
                    new("صادر غير تشغيلي بالفترة (شخصي + مسحوبات شركاء — نقدي لا مصروف تشغيل)",
                        ReportValue.FromMoney(periodTotals.NonOperatingOutflow)),
                    new("صافي الفترة التشغيلي (حسب النوع)",
                        ReportValue.FromMoney(totalDeposits - totalWithdrawals)),
                    new("رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد) — كل الحركات",
                        ReportValue.FromMoney(finalOfficialBalance), SummaryEmphasis.Total),
                    new("منها عهد لدى الأفراد", ReportValue.FromMoney(custodyBalance))
                }
            });
            doc.Sections.Add(table);
            return doc;
        }
    }
}
