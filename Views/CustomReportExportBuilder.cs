// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من CustomReportWindow.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// حساب وبناء مستند التقرير المخصص عبر نواة التصدير الموحدة
    /// (Services/Export): لقطة واحدة من حركات الخزينة وفلاتر
    /// لحظة الضغط، ومستند واحد يغذي Excel/HTML/PDF/CSV والطباعة
    /// فلا تختلف الأرقام بين صيغة وأخرى ولا بين الشاشة والمخرج.
    ///
    /// التصنيف: إيراد = وارد/إيداع/دفع عميل. مصروف = مصروف/سحب/
    /// مصروف مكتب/دفع مورد/إصدار التزام/تكلفة مشتريات/صندوق
    /// عهدة/أخرى — «تكلفة مشتريات» و«صندوق عهدة» و«أخرى» مصروفات
    /// بتصنيفها الحقيقي وليست «تحويل». تحويل = تحويل/تحويل خزينة
    /// فقط، ولا يدخل في الإيرادات ولا المصروفات ولا صافي الحركة
    /// ولا يغيّر الرصيد الجاري. مرآة أتعاب الإشراف المستحقة
    /// (SupervisionFeeAccrual) قيد استحقاق على العميل وليست حركة
    /// خزينة أصلًا: مصنّفة صراحة خارج المجموعات الثلاث ولا تظهر
    /// في الكشف حتى لو وُجدت خطأً في جدول حركات الخزينة.
    ///
    /// الرصيد الافتتاحي والجاري حسب النوع (إيراد + / مصروف −)
    /// وبنفس فلاتر التقرير، من أول حركة مسجلة — ليس رصيد
    /// الخزينة الرسمي (كاش+بنك+محفظة+عهد) ولا رصيد حساب بعينه،
    /// ويُسمّى كذلك في المستند حتى لا يُقرأ على غير تعريفه.
    /// </summary>
    public static class CustomReportExportBuilder
    {
        public const string AllAccounts = "جميع الحسابات";
        public const string AllCategories = "جميع التصنيفات";
        public const string GeneralReportType = "كشف حساب عام";
        public const string AccountMovementsReportType = "تقرير حركات حساب";
        public const string SummaryReportType = "تقرير ملخص";

        public static bool IsSummaryReportType(CustomReportFilters filters) =>
            filters.ReportType == SummaryReportType;

        /// <summary>
        /// تسمية الرصيد صادقة بتعريفه: حساب بعينه = رصيده
        /// الحقيقي (داخل − خارج الحساب)، وجميع الحسابات =
        /// رصيد حسب نوع الحركة وبنفس الفلاتر لا رصيد خزينة.
        /// </summary>
        public static string BalanceLabel(CustomReportFilters filters)
        {
            if (string.IsNullOrWhiteSpace(filters.Account)
                || filters.Account == AllAccounts)
                return "حسب نوع الحركة وبنفس الفلاتر — ليس رصيد الخزينة الرسمي ولا حساب بعينه";
            bool filtered = filters.Category != AllCategories
                || filters.ReportType.Contains("إيرادات")
                || filters.ReportType.Contains("مصروفات");
            return $"رصيد حساب «{filters.Account}» الحقيقي (داخل − خارج الحساب" +
                   (filtered ? "، ضمن فلاتر التقرير" : string.Empty) + ")";
        }
        public const string IncomeLabel = "إيراد";
        public const string ExpenseLabel = "مصروف";
        public const string TransferLabel = "تحويل";

        /// <summary>مرآة أتعاب إشراف مستحقة: خارج الإيرادات
        /// والمصروفات والتحويلات، وليست حركة خزينة.</summary>
        public const string MirrorLabel = "مرآة أتعاب — خارج الإيرادات والمصروفات";

        // التعريف الموحّد من FinancialSummaryService (بند 6): دخل
        // واحد لكل التقارير، ومصروفات أساس الكشف المخصص الشامل
        // CustomStatement (التشغيلي + إصدار التزام + أخرى).
        public static bool IsIncomeType(TransactionType type) =>
            FinancialSummaryService.IsIncomeType(type);

        public static bool IsExpenseType(TransactionType type) =>
            FinancialSummaryService.IsExpenseType(type, FinancialBasis.CustomStatement);

        public static bool IsTransferType(TransactionType type) =>
            FinancialSummaryService.IsTransferType(type);

        /// <summary>هل النوع مرآة أتعاب إشراف مستحقة (خارج كل المجموعات)؟</summary>
        public static bool IsMirrorType(TransactionType type) =>
            FinancialSummaryService.IsSupervisionFeeMirrorType(type);

        /// <summary>
        /// اتجاه الحركة: إيراد/مصروف/تحويل/مرآة — كل نوع مصنّف
        /// صراحة، ولا نوع يسقط في «تحويل» افتراضيًا (مرآة أتعاب
        /// الإشراف Outside على كل أساس وليست تحويلًا).
        /// </summary>
        public static string DirectionOf(TransactionType type) =>
            IsIncomeType(type) ? IncomeLabel :
            IsExpenseType(type) ? ExpenseLabel :
            IsTransferType(type) ? TransferLabel :
            MirrorLabel;

        /// <summary>التصنيف الحقيقي للحركة: اسم نوعها بالعربي كما هو معرّف.</summary>
        public static string CategoryDisplayName(TransactionType type)
        {
            var field = typeof(TransactionType).GetField(type.ToString());
            var display = field?.GetCustomAttributes(
                    typeof(System.ComponentModel.DataAnnotations.DisplayAttribute), false)
                .FirstOrDefault() as System.ComponentModel.DataAnnotations.DisplayAttribute;
            return display?.Name ?? type.ToString();
        }

        /// <summary>
        /// مطابقة حساب لفلتر الحساب بنفس دلالة حسابات الخزينة
        /// الرسمية: «جميع الحسابات» يطابق الكل، و«عهدة» تطابق كل
        /// حسابات العهد («عهدة» أو «عهدة &lt;اسم&gt;»)، وغيرهما
        /// مطابقة اسم كاملة (كاش/حساب بنكي/محفظة).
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

        // فلاتر النوع/التصنيف/الحساب مجتمعة (تقاطع كما في الشاشة):
        // «تقرير الإيرادات»/«تقرير المصروفات» يقيّدان الاتجاه،
        // وباقي أنواع التقرير (عام/حركات حساب/ملخص) بلا تقييد.
        private static bool PassesFilters(TreasuryTransaction transaction, CustomReportFilters filters)
        {
            var direction = DirectionOf(transaction.Type);

            if (filters.ReportType.Contains("إيرادات") && direction != IncomeLabel)
                return false;
            if (filters.ReportType.Contains("مصروفات") && direction != ExpenseLabel)
                return false;

            if (filters.Category == "إيرادات" && direction != IncomeLabel)
                return false;
            if (filters.Category == "مصروفات" && direction != ExpenseLabel)
                return false;
            if (filters.Category == "تحويلات" && direction != TransferLabel)
                return false;

            return TouchesAccount(transaction, filters.Account);
        }

        private static decimal SignedDelta(
            TreasuryTransaction transaction, CustomReportFilters filters)
        {
            // حساب بعينه: الرصيد الحقيقي للحساب — داخل إليه
            // موجب وخارج منه سالب أيًا كان نوع الحركة (التحويل
            // بين حسابين ينقص المرسل ويزيد المستقبل)، وداخل
            // وخارج معًا (عهدة لعهدة) صافيه صفر.
            if (!string.IsNullOrWhiteSpace(filters.Account)
                && filters.Account != AllAccounts)
            {
                decimal delta = 0;
                if (AccountMatches(transaction.ToAccount, filters.Account))
                    delta += Math.Abs(transaction.Amount);
                if (AccountMatches(transaction.FromAccount, filters.Account))
                    delta -= Math.Abs(transaction.Amount);
                return delta;
            }
            return DirectionOf(transaction.Type) switch
            {
                IncomeLabel => Math.Abs(transaction.Amount),
                ExpenseLabel => -Math.Abs(transaction.Amount),
                _ => 0m
            };
        }

        /// <summary>
        /// حساب التقرير من لقطة واحدة: افتتاحي حقيقي قبل الفترة
        /// بنفس الفلاتر، وصفوف الفترة برصيد جارٍ صحيح الاتجاه
        /// (إيراد يزيد، مصروف ينقص، تحويل لا يغيّر)، وإجماليات
        /// من الصفوف المعروضة نفسها.
        /// </summary>
        public static CustomReportResult Compute(
            IReadOnlyList<TreasuryTransaction> snapshot, CustomReportFilters filters)
        {
            var from = filters.FromDate.Date;
            var to = filters.ToDate.Date;
            if (from > to)
                throw new InvalidOperationException(
                    $"تاريخ بداية الفترة ({from:yyyy-MM-dd}) بعد تاريخ نهايتها ({to:yyyy-MM-dd}) — " +
                    "صحّح الفترة أولًا، ولن يُنشأ تقرير بفترة معكوسة.");

            var ordered = snapshot.OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();
            // مرآة أتعاب الإشراف ليست حركة خزينة: تُستبعد قبل أي
            // فلتر أو رصيد حتى لو وُجدت خطأً في هذا الجدول (نفس
            // استبعاد GetTreasuryBasedSummary وTreasuryBalanceService).
            var matching = ordered
                .Where(t => !IsMirrorType(t.Type) && PassesFilters(t, filters))
                .ToList();

            var opening = matching.Where(t => t.Date.Date < from)
                .Sum(t => SignedDelta(t, filters));

            var rows = new List<CustomReportRow>();
            decimal running = opening;
            decimal totalIncome = 0, totalExpense = 0, totalTransfers = 0;
            decimal issueCommitmentTotal = 0, otherTotal = 0;
            var transferCount = 0;

            foreach (var transaction in matching.Where(t => t.Date.Date >= from && t.Date.Date <= to))
            {
                var direction = DirectionOf(transaction.Type);
                var amount = Math.Abs(transaction.Amount);
                running += SignedDelta(transaction, filters);

                if (direction == IncomeLabel)
                    totalIncome += amount;
                else if (direction == ExpenseLabel)
                    totalExpense += amount;
                else
                {
                    totalTransfers += amount;
                    transferCount++;
                }

                if (transaction.Type == TransactionType.IssueCommitment)
                    issueCommitmentTotal += amount;
                else if (transaction.Type == TransactionType.Other)
                    otherTotal += amount;

                rows.Add(new CustomReportRow
                {
                    Transaction = transaction,
                    Direction = direction,
                    Category = CategoryDisplayName(transaction.Type),
                    Amount = amount,
                    RunningBalance = running
                });
            }

            return new CustomReportResult
            {
                Rows = rows,
                OpeningBalance = opening,
                ClosingBalance = running,
                NetMovement = running - opening,
                TotalIncome = totalIncome,
                TotalExpense = totalExpense,
                TotalTransfers = totalTransfers,
                TransferCount = transferCount,
                IssueCommitmentTotal = issueCommitmentTotal,
                OtherTotal = otherTotal
            };
        }

        private static string DateText(DateTime date) =>
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string MoneyText(decimal value) =>
            value.ToString("N2", CultureInfo.InvariantCulture);

        /// <summary>
        /// بناء مستند التقرير: ترويسة بالفلاتر والفترة وعدد
        /// الصفوف (واسم الملف يحملها)، ملخص افتتاحي/إيرادات/
        /// مصروفات/تحويلات/صافي/ختامي، جدول بقيم مكتوبة النوع
        /// وإجماليات SUM حية تحت أعمدتها، وشرح صريح لتعريف
        /// الأرقام ومصدر أي فرق عن التقارير المتقدمة.
        /// </summary>
        public static ReportDocument BuildDocument(
            IReadOnlyList<TreasuryTransaction> snapshot, CustomReportFilters filters,
            DateTime issuedAt, string? officeName = null, string? logoPath = null)
        {
            var result = Compute(snapshot, filters);
            var from = filters.FromDate.Date;
            var to = filters.ToDate.Date;
            var periodText = $"{DateText(from)} إلى {DateText(to)}";
            var isUnfiltered =
                filters.Account == AllAccounts &&
                filters.Category == AllCategories &&
                !filters.ReportType.Contains("إيرادات") &&
                !filters.ReportType.Contains("مصروفات");

            var table = new TableSection
            {
                Title = "حركات التقرير",
                SheetName = "تقرير مخصص",
                EmptyText = "لا توجد حركات مطابقة للفترة والفلاتر المختارة — " +
                            "الرصيد الافتتاحي في الملخص هو نفسه الختامي لعدم وجود حركة.",
                Columns = new List<ReportColumn>
                {
                    new("date", "التاريخ", ReportValueKind.Date, 13, ReportAlignment.Center),
                    new("description", "الوصف", ReportValueKind.Text, 34),
                    new("from", "من حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("to", "إلى حساب", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("category", "التصنيف", ReportValueKind.Text, 16, ReportAlignment.Center),
                    new("direction", "الاتجاه", ReportValueKind.Text, 11, ReportAlignment.Center),
                    new("income", "وارد", ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("expense", "صادر", ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("transfer", "تحويلات", ReportValueKind.Money, 15, ReportAlignment.Center, isSummable: true),
                    new("balance", $"الرصيد الجاري — {BalanceLabel(filters)}",
                        ReportValueKind.Money, 16, ReportAlignment.Center)
                }
            };

            foreach (var row in result.Rows)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromDate(row.Transaction.Date),
                    ReportValue.FromText(row.Transaction.Description),
                    ReportValue.FromText(row.Transaction.FromAccount),
                    ReportValue.FromText(row.Transaction.ToAccount),
                    ReportValue.FromText(row.Category),
                    ReportValue.FromText(row.Direction),
                    // فارغ لا صفر في غير عمود الاتجاه، فتجمع SUM الحية كل عمود على حدة
                    row.Direction == IncomeLabel ? ReportValue.FromMoney(row.Amount) : ReportValue.Empty,
                    row.Direction == ExpenseLabel ? ReportValue.FromMoney(row.Amount) : ReportValue.Empty,
                    row.Direction == TransferLabel ? ReportValue.FromMoney(row.Amount) : ReportValue.Empty,
                    ReportValue.FromMoney(row.RunningBalance)));
            }

            // وارد/صادر/تحويلات فارغة في صف الإجمالي لتبني Excel
            // صيغ SUM حية، وباقي الصيغ تعرض مجموع الصفوف نفسه؛
            // والختامي صريح لأنه افتتاحي + صافي لا مجموع عمود.
            // فترة فارغة بلا صف إجمالي: نص الفراغ والملخص
            // (افتتاحي = ختامي) يكفيان، وصف إجمالي وحيد في
            // جدول فارغ يوهم بحركة.
            if (result.Rows.Count > 0)
                table.Rows.Add(ReportRow.Total(
                    ReportValue.Empty,
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty,
                    ReportValue.FromMoney(result.ClosingBalance)));

            var doc = new ReportDocument
            {
                Header = new ReportHeader
                {
                    OfficeName = officeName ?? string.Empty,
                    LogoPath = string.IsNullOrWhiteSpace(logoPath) ? null : logoPath,
                    // نوع التقرير والجهة والفترة تدخل اسم الملف عبر
                    // النواة، فتُحمل الفلاتر وعدد الصفوف فيه صراحة.
                    ReportType = $"تقرير_مخصص_{filters.ReportType}",
                    Title = $"تقرير مخصص — {filters.ReportType}",
                    EntityName = $"{filters.Account}_{filters.Category}_{result.Rows.Count}حركة",
                    PeriodText = periodText,
                    AppliedFilters = new List<string>
                    {
                        $"الفترة: {periodText}",
                        $"نوع التقرير: {filters.ReportType}",
                        $"الحساب: {filters.Account}",
                        $"التصنيف: {filters.Category}",
                        $"عدد الصفوف: {result.Rows.Count} حركة"
                    },
                    IssuedAt = issuedAt
                }
            };

            doc.Sections.Add(new SummarySection
            {
                Title = "ملخص الفترة",
                Metrics = new List<SummaryMetric>
                {
                    new($"الرصيد الافتتاحي قبل الفترة — {BalanceLabel(filters)}",
                        ReportValue.FromMoney(result.OpeningBalance)),
                    new("إجمالي الإيرادات", ReportValue.FromMoney(result.TotalIncome),
                        SummaryEmphasis.Income),
                    new("إجمالي المصروفات", ReportValue.FromMoney(result.TotalExpense),
                        SummaryEmphasis.Expense),
                    new($"تحويلات ({result.TransferCount} حركة) — لا تدخل في الصافي",
                        ReportValue.FromMoney(result.TotalTransfers)),
                    new("صافي حركة الفترة (الختامي − الافتتاحي بنفس تعريف الرصيد)",
                        ReportValue.FromMoney(result.NetMovement)),
                    new($"الرصيد الختامي — {BalanceLabel(filters)}",
                        ReportValue.FromMoney(result.ClosingBalance), SummaryEmphasis.Total),
                    new("عدد العمليات", ReportValue.FromNumber(result.Rows.Count))
                }
            });
            // ملخص فعلي: جدول تجميعي بالتصنيف والاتجاه بدل
            // تفصيل الحركات، والإجماليات في الملخص أعلاه.
            doc.Sections.Add(IsSummaryReportType(filters)
                ? BuildSummaryBreakdownTable(result)
                : table);
            doc.Sections.Add(new TextSection
            {
                Title = "تعريف الأرقام والمطابقة مع التقارير المتقدمة",
                Paragraphs = DefinitionParagraphs(result, filters, isUnfiltered, from)
            });
            return doc;
        }

        private static TableSection BuildSummaryBreakdownTable(CustomReportResult result)
        {
            var table = new TableSection
            {
                Title = "تجميع الفترة بالتصنيف والاتجاه (ملخص بلا تفصيل حركات)",
                SheetName = "تقرير مخصص",
                EmptyText = "لا توجد حركات مطابقة للفترة والفلاتر المختارة — " +
                            "الرصيد الافتتاحي في الملخص هو نفسه الختامي لعدم وجود حركة.",
                Columns = new List<ReportColumn>
                {
                    new("category", "التصنيف", ReportValueKind.Text, 24),
                    new("direction", "الاتجاه", ReportValueKind.Text, 14, ReportAlignment.Center),
                    new("count", "عدد الحركات", ReportValueKind.Number, 16,
                        ReportAlignment.Center, isSummable: true),
                    new("income", "وارد", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true),
                    new("expense", "صادر", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true),
                    new("transfer", "تحويلات", ReportValueKind.Money, 16,
                        ReportAlignment.Center, isSummable: true)
                }
            };
            foreach (var group in result.Rows
                         .GroupBy(r => (r.Category, r.Direction))
                         .OrderBy(g => g.Key.Direction).ThenBy(g => g.Key.Category))
            {
                decimal total = group.Sum(r => r.Amount);
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(group.Key.Category),
                    ReportValue.FromText(group.Key.Direction),
                    ReportValue.FromNumber(group.Count()),
                    group.Key.Direction == IncomeLabel
                        ? ReportValue.FromMoney(total) : ReportValue.Empty,
                    group.Key.Direction == ExpenseLabel
                        ? ReportValue.FromMoney(total) : ReportValue.Empty,
                    group.Key.Direction == TransferLabel
                        ? ReportValue.FromMoney(total) : ReportValue.Empty));
            }
            if (result.Rows.Count > 0)
                table.Rows.Add(ReportRow.Total(
                    ReportValue.FromText("الإجمالي"),
                    ReportValue.Empty, ReportValue.Empty,
                    ReportValue.Empty, ReportValue.Empty, ReportValue.Empty));
            return table;
        }

        private static List<string> DefinitionParagraphs(
            CustomReportResult result, CustomReportFilters filters, bool isUnfiltered, DateTime from)
        {
            var paragraphs = new List<string>
            {
                "التصنيف: الإيرادات هي وارد/إيداع/دفع عميل، والمصروفات هي مصروف/سحب/مصروف مكتب/" +
                "دفع مورد/إصدار التزام/تكلفة مشتريات/صندوق عهدة/أخرى — فـ«تكلفة مشتريات» و«صندوق عهدة» " +
                "و«أخرى» مصروفات بتصنيفها الحقيقي وليست تحويلات. التحويلات هي تحويل/تحويل خزينة فقط، " +
                "وتظهر بمبلغها وحسابَي من/إلى ولا تدخل في الإيرادات ولا المصروفات ولا صافي الحركة " +
                "ولا تغيّر الرصيد الجاري. مرآة أتعاب الإشراف المستحقة قيد على العميل وليست حركة " +
                "خزينة، فلا تظهر في هذا الكشف ولا تدخل أي إجمالي فيه.",
                $"الرصيد الافتتاحي والجاري والختامي بتعريف: {BalanceLabel(filters)}. " +
                $"الافتتاحي من كل الحركات المطابقة لنفس الفلاتر قبل {DateText(from)}، " +
                "والجاري يبدأ منه ويتحرك مع كل حركة؛ وعند اختيار حساب بعينه فهو رصيد " +
                "ذلك الحساب الحقيقي (داخل − خارج) لا مجموع حسب نوع الحركة."
            };

            var difference = result.IssueCommitmentTotal + result.OtherTotal;
            if (isUnfiltered)
            {
                paragraphs.Add(difference == 0
                    ? "المطابقة: بلا فلاتر، إجماليات هذا التقرير تطابق تعريف النظرة العامة في " +
                      "التقارير المتقدمة لنفس الفترة (نفس جدول حركات الخزينة ونفس مجموعات الأنواع)، " +
                      "ولا توجد في الفترة حركات «إصدار التزام» أو «أخرى» تفرّق بين التعريفين."
                    : "المطابقة: بلا فلاتر، إجمالي الإيرادات هنا يطابق تعريف النظرة العامة في " +
                      "التقارير المتقدمة لنفس الفترة، أما المصروفات فتزيد عنه بمبلغ " +
                      $"{MoneyText(difference)} ج.م، وهو مجموع «إصدار التزام» " +
                      $"({MoneyText(result.IssueCommitmentTotal)} ج.م) و«أخرى» " +
                      $"({MoneyText(result.OtherTotal)} ج.م) الداخلين هنا في المصروفات وغير " +
                      "الداخلين في تعريف التقارير المتقدمة الحالي؛ وبدونهما تتطابق المصروفات عند " +
                      $"{MoneyText(result.TotalExpense - difference)} ج.م. لم يُغيَّر تعريف أيٍّ " +
                      "من التقريرين صامتًا — الفرق مسمّى بمصدره ومبلغه.");
            }
            else
            {
                paragraphs.Add(
                    $"المطابقة: هذا التقرير مفلتر (نوع التقرير: {filters.ReportType}، الحساب: " +
                    $"{filters.Account}، التصنيف: {filters.Category})، فإجمالياته لجزء من حركات " +
                    "الفترة ولا تُقارن مباشرة بإجماليات النظرة العامة غير المفلترة في التقارير " +
                    "المتقدمة. وداخل المعروض يدخل «إصدار التزام» " +
                    $"({MoneyText(result.IssueCommitmentTotal)} ج.م) و«أخرى» " +
                    $"({MoneyText(result.OtherTotal)} ج.م) في المصروفات، وهما غير داخلين في " +
                    "تعريف التقارير المتقدمة الحالي — هذا مصدر الفرق التعريفي الوحيد بينهما.");
            }

            return paragraphs;
        }
    }
}
