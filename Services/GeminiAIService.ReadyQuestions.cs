// إجابات محلية وأسئلة جاهزة بـSQL ثابت.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    public partial class GeminiAIService
    {
        private static bool ContainsFinancialKeywords(string question)
        {
            var financialKeywords = new[] { "رصيد", "مبلغ", "مصروف", "إيراد", "دفع", "سداد", "فلوس", "جنيه", "ج.م", "دولار", "عملة", "كاش", "بنك", "حساب", "فاتورة", "مستحقات", "ديون", "خزين", "دخلت", "خرجت", "وارد", "منصرف" };
            return financialKeywords.Any(k => question.Contains(k, StringComparison.OrdinalIgnoreCase));
        }

        private static string FormatLocalAnswer(DataTable? data, string question) =>
            AiSpeedPolicy.LocalAnswer(data, ContainsFinancialKeywords(question),
                possiblyTruncated: data != null && data.Rows.Count >= MaxRows);

        private static bool IsSmallTalk(string q)
        {
            q = q.Trim();
            if (q.Length > 30 || q.Any(char.IsDigit)) return false;
            string[] words = { "هاي", "هلا", "مرحبا", "أهلا", "اهلا", "السلام", "صباح", "مساء", "شكرا", "شكراً", "تقدر", "تساعدني", "مين انت", "انت مين" };
            return words.Any(w => q.Contains(w, StringComparison.OrdinalIgnoreCase));
        }

        // دوال مساعدة للاستعلامات الجاهزة — كلها بتعريف الخزينة
        // الرسمي (TreasuryBalanceService): كاش + حساب بنكي +
        // محفظة + عهد (أي حساب يحمل «عهدة»)، ومرآة أتعاب
        // الإشراف مستبعدة دائمًا. لا مجموع كل حسابات
        // TreasuryAccounts (قد تحمل حسابات غير رسمية) ولا
        // أسماء بديلة للبنك («بنك»/«رصيد البنك» ليست حسابات
        // رسمية فلا تُجمع في رصيده).
        private static string SqlQuote(string value) =>
            "'" + value.Replace("'", "''") + "'";

        private static string MirrorExclusionSql =>
            "Type NOT IN (" + string.Join(",",
                FinancialSummaryService.NonCashMirrorTypes
                    .Select(t => ((int)t).ToString(
                        System.Globalization.CultureInfo.InvariantCulture)))
            + ")";

        private static string OfficialAccountCondSql(string column) =>
            $"({column} IN ({SqlQuote(TreasuryBalanceService.CashAccount)}," +
            $"{SqlQuote(TreasuryBalanceService.BankAccount)}," +
            $"{SqlQuote(TreasuryBalanceService.WalletAccount)}) " +
            $"OR {column} LIKE '%{TreasuryBalanceService.CustodyMarker}%')";

        private static string AccountBalanceSql(string label, string toCond, string fromCond) =>
            $"SELECT ROUND(COALESCE(SUM(CASE WHEN {toCond} THEN CAST(Amount AS REAL) ELSE 0 END),0) " +
            $"- COALESCE(SUM(CASE WHEN {fromCond} THEN CAST(Amount AS REAL) ELSE 0 END),0),2) AS \"{label}\" " +
            $"FROM TreasuryTransactions WHERE {MirrorExclusionSql}";


        // أرصدة الخزينة الرسمية بتفصيلها: كاش/بنك/محفظة/عهد
        internal static string AllAccountsSql =>
            "SELECT \"الحساب\", \"الرصيد\" FROM (" +
            string.Join(" UNION ALL ", new[]
            {
                (TreasuryBalanceService.CashAccount,
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.CashAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.CashAccount)}"),
                (TreasuryBalanceService.BankAccount,
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.BankAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.BankAccount)}"),
                (TreasuryBalanceService.WalletAccount,
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.WalletAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.WalletAccount)}"),
                ("عهد لدى الأفراد",
                    $"ToAccount LIKE '%{TreasuryBalanceService.CustodyMarker}%'",
                    $"FromAccount LIKE '%{TreasuryBalanceService.CustodyMarker}%'")
            }.Select(x =>
                $"SELECT {SqlQuote(x.Item1)} AS \"الحساب\", ROUND(" +
                $"COALESCE(SUM(CASE WHEN {x.Item2} THEN CAST(Amount AS REAL) ELSE 0 END),0) - " +
                $"COALESCE(SUM(CASE WHEN {x.Item3} THEN CAST(Amount AS REAL) ELSE 0 END),0),2) AS \"الرصيد\" " +
                $"FROM TreasuryTransactions WHERE {MirrorExclusionSql}"))
            + ")";

        // إجمالي الخزينة الرسمي = كاش+بنك+محفظة+عهد (داخل − خارج
        // الحسابات الرسمية) — لا مجموع كل حسابات TreasuryAccounts.
        internal static string TotalTreasurySql =>
            "SELECT ROUND(COALESCE(SUM(CASE WHEN " +
            OfficialAccountCondSql("ToAccount") +
            " THEN CAST(Amount AS REAL) ELSE 0 END),0) - " +
            "COALESCE(SUM(CASE WHEN " +
            OfficialAccountCondSql("FromAccount") +
            " THEN CAST(Amount AS REAL) ELSE 0 END),0),2) " +
            $"AS \"رصيد الخزينة الرسمي (كاش+بنك+محفظة+عهد)\" " +
            $"FROM TreasuryTransactions WHERE {MirrorExclusionSql}";

        // وارد/منصرف يوم معين من خارج الخزينة الرسمية (التحويلات
        // الداخلية بين الحسابات الرسمية — ومنها صرف العهدة
        // وتصفيتها — مستبعدة، والمرآة مستبعدة)
        private static string FlowSql(string label, bool inflow, string dateExpr)
        {
            var cond = inflow
                ? $"{OfficialAccountCondSql("ToAccount")} AND NOT {OfficialAccountCondSql("COALESCE(FromAccount,'')")}"
                : $"{OfficialAccountCondSql("FromAccount")} AND NOT {OfficialAccountCondSql("COALESCE(ToAccount,'')")}";
            return $"SELECT ROUND(COALESCE(SUM(CAST(Amount AS REAL)),0),2) AS \"{label}\" " +
                   $"FROM TreasuryTransactions WHERE date(Date) = {dateExpr} " +
                   $"AND {MirrorExclusionSql} AND {cond}";
        }

        // توحيد صيغة السؤال: يشيل ؟ والمسافات، ويوحّد ة/ه وأ/إ/آ/ا وى/ي
        private static string NormalizeQ(string q)
        {
            q = (q ?? "").Trim().TrimEnd('؟', '?', '.', '!', ' ');
            var sb = new System.Text.StringBuilder(q.Length);
            foreach (var ch in q)
                sb.Append(ch switch { 'أ' or 'إ' or 'آ' => 'ا', 'ة' => 'ه', 'ى' => 'ي', _ => ch });
            return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ");
        }

        private static string TypeList(IEnumerable<TransactionType> types) =>
            string.Join(",", types.Select(t => ((int)t).ToString(CultureInfo.InvariantCulture)));

        // عدد العقود من جداولها الثلاثة الحقيقية (المؤرشف خارج).
        internal static string ContractsCountSql =>
            "SELECT (SELECT COUNT(*) FROM ProfessionalLicenseContracts WHERE IsArchived = 0) " +
            "+ (SELECT COUNT(*) FROM ProfessionalSupervisionContracts WHERE IsArchived = 0) " +
            "+ (SELECT COUNT(*) FROM NewContracts) AS \"عدد العقود غير المؤرشفة\"";

        // مستحقات العملاء بتعريف ملخص الأرصدة/لوحة الصباح:
        // رصيد سالب لكل عميل (وارد − (مصروف + تكلفة مشتريات +
        // مرآة أتعاب إشراف))، يُجمع سالب كل عميل على حدة.
        internal static string ClientReceivablesSql =>
            "SELECT COUNT(*) AS \"عدد العملاء برصيد سالب (مستحق عليهم)\", " +
            "ROUND(COALESCE(SUM(-Balance),0),2) AS \"إجمالي مستحقات العملاء\" FROM (" +
            "SELECT ClientId, SUM(CASE WHEN Type IN (" +
            TypeList(FinancialSummaryService.ClientBalanceCreditTypes) +
            ") THEN CAST(Amount AS REAL) ELSE -CAST(Amount AS REAL) END) AS Balance " +
            "FROM Transactions WHERE ClientId IS NOT NULL AND Type IN (" +
            TypeList(FinancialSummaryService.ClientBalanceCreditTypes
                .Concat(FinancialSummaryService.ClientBalanceDebitTypes)) +
            ") AND NOT (Type = " +
            ((int)TransactionType.SupervisionFeeAccrual)
                .ToString(CultureInfo.InvariantCulture) +
            " AND ChangeOrderId IS NOT NULL AND EXISTS (" +
            "SELECT 1 FROM Transactions d " +
            "WHERE d.ChangeOrderId = Transactions.ChangeOrderId " +
            "AND d.Type = Transactions.Type " +
            "AND (d.Date < Transactions.Date " +
            "OR (d.Date = Transactions.Date " +
            "AND d.ID < Transactions.ID)))) " +
            "GROUP BY ClientId HAVING Balance < 0)";

        // المستحق للموردين بتعريف كشف المورد/لوحة الصباح:
        // فواتير دافعها المكتب فقط ناقص دفعات رصيد المورد
        // (بلا فاتورة أو مرتبطة بفاتورة مكتب)، موجب كل مورد.
        internal static string SuppliersDueSql =>
            "SELECT s.Name AS \"المورد\", ROUND(" +
            "COALESCE((SELECT SUM(CAST(i.TotalAmount AS REAL)) FROM PurchaseInvoices i " +
            "WHERE i.SupplierOrContractorId = s.ID AND i.Payer = " +
            ((int)FinancialSummaryService.SupplierDebtPayer).ToString(CultureInfo.InvariantCulture) +
            "),0) - COALESCE((SELECT SUM(CAST(p.Amount AS REAL)) FROM SupplierPayments p " +
            "LEFT JOIN PurchaseInvoices pi ON pi.ID = p.PurchaseInvoiceId " +
            "WHERE p.SupplierOrContractorId = s.ID AND (p.PurchaseInvoiceId IS NULL OR pi.Payer = " +
            ((int)FinancialSummaryService.SupplierDebtPayer).ToString(CultureInfo.InvariantCulture) +
            ")),0),2) AS \"المستحق للمورد\" " +
            "FROM SuppliersOrContractors s WHERE \"المستحق للمورد\" > 0 " +
            "ORDER BY \"المستحق للمورد\" DESC";

        // عقود تنتهي خلال 3 أشهر من تاريخ نهاية حقيقي في
        // جداولها الثلاثة، والمؤرشف خارج.
        internal static string ContractsExpiringSql =>
            "SELECT \"النوع\", \"رقم العقد\", \"العميل\", \"تاريخ الانتهاء\" FROM (" +
            "SELECT 'عقد ترخيص' AS \"النوع\", c.ContractNumber AS \"رقم العقد\", " +
            "cl.OwnerName AS \"العميل\", date(c.EndDate) AS \"تاريخ الانتهاء\" " +
            "FROM ProfessionalLicenseContracts c LEFT JOIN Clients cl ON cl.ID = c.ClientId " +
            "WHERE c.IsArchived = 0 AND c.EndDate IS NOT NULL " +
            "AND date(c.EndDate) BETWEEN date('now','localtime') AND date('now','localtime','+3 months') " +
            "UNION ALL " +
            "SELECT 'عقد إشراف', c.ContractNumber, cl.OwnerName, date(c.EndDate) " +
            "FROM ProfessionalSupervisionContracts c LEFT JOIN Clients cl ON cl.ID = c.ClientId " +
            "WHERE c.IsArchived = 0 AND c.EndDate IS NOT NULL " +
            "AND date(c.EndDate) BETWEEN date('now','localtime') AND date('now','localtime','+3 months') " +
            "UNION ALL " +
            "SELECT 'عقد قديم', c.ContractNumber, cl.OwnerName, date(c.EndDate) " +
            "FROM NewContracts c LEFT JOIN Clients cl ON cl.ID = c.ClientId " +
            "WHERE c.EndDate IS NOT NULL " +
            "AND date(c.EndDate) BETWEEN date('now','localtime') AND date('now','localtime','+3 months')" +
            ") ORDER BY \"تاريخ الانتهاء\"";

        // إيرادات/مصروفات الشهر من حركات الخزينة بتعريف
        // التقارير المتقدمة: دخل موحّد، ومصروفات تشغيلية
        // بلا شخصي/مسحوبات شركاء (غير التشغيلي خارج).
        private static string MonthFlowSql(bool income)
        {
            string types = TypeList(income
                ? FinancialSummaryService.IncomeTypes
                : FinancialSummaryService.OperatingExpenseTypes);
            string nonOperating = income ? string.Empty :
                " AND NOT ((Type = " +
                ((int)TransactionType.OfficeExpense).ToString(CultureInfo.InvariantCulture) +
                " AND RelatedAccountId IN (SELECT ID FROM OfficeExpenses WHERE ExpenseType = 'شخصي')) " +
                "OR (Type = " +
                ((int)TransactionType.Withdrawal).ToString(CultureInfo.InvariantCulture) +
                " AND (ToAccount LIKE '" +
                FinancialSummaryService.PartnerWithdrawalAccountPrefix + "%' " +
                "OR Id IN (SELECT TreasuryTransactionId FROM PartnerCurrentEntries " +
                "WHERE Kind = " +
                ((int)PartnerCurrentEntryKind.Withdrawal).ToString(CultureInfo.InvariantCulture) +
                " AND TreasuryTransactionId IS NOT NULL))))";
            string label = income
                ? "إجمالي إيرادات هذا الشهر (حركات الخزينة)"
                : "إجمالي المصروفات التشغيلية هذا الشهر (حركات الخزينة، بلا شخصي/مسحوبات شركاء)";
            return $"SELECT ROUND(COALESCE(SUM(CAST(Amount AS REAL)),0),2) AS \"{label}\" " +
                   "FROM TreasuryTransactions " +
                   "WHERE strftime('%Y-%m', Date) = strftime('%Y-%m','now','localtime') " +
                   $"AND Type IN ({types}){nonOperating}";
        }

        internal static string ClientsFirstMovementThisMonthSql =>
            "SELECT COUNT(*) AS \"عملاء أول حركة مسجلة لهم هذا الشهر (لا تاريخ إنشاء للعميل)\" " +
            "FROM (SELECT ClientId, MIN(date(Date)) AS FirstDate FROM Transactions " +
            "WHERE ClientId IS NOT NULL GROUP BY ClientId) " +
            "WHERE strftime('%Y-%m', FirstDate) = strftime('%Y-%m','now','localtime')";

        /// <summary>SQL السؤال الجاهز إن وُجد — للاختبار والواجهة.</summary>
        internal static string? ReadySqlFor(string? question) =>
            question != null && ReadyQuestions.TryGetValue(NormalizeQ(question), out var sql)
                ? sql : null;

        /// <summary>كل الأسئلة الجاهزة بمفاتيحها المطبّعة — للاختبار.</summary>
        internal static IReadOnlyDictionary<string, string> ReadyQuestionSql => ReadyQuestions;

        /// <summary>
        /// رسالة خطأ عربية موحدة لتنفيذ سؤال جاهز: التفاصيل
        /// التقنية (إنجليزية SQLite) للسجل فقط لا للمستخدم.
        /// </summary>
        internal const string ReadyQuestionErrorMessage =
            "تعذّر تنفيذ هذا السؤال الجاهز على قاعدة البيانات الآن. " +
            "ما تفعل: حدّث الشاشة وحاول مرة أخرى، وإن تكرر الخطأ أعد تشغيل البرنامج.";

        // الأسئلة الجاهزة مع SQL ثابت
        private static readonly Dictionary<string, string> ReadyQuestions = BuildReadyQuestions();

        private static Dictionary<string, string> BuildReadyQuestions()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Add(string sql, params string[] qs) { foreach (var q in qs) d[NormalizeQ(q)] = sql; }

            Add(AccountBalanceSql("رصيد الكاش",
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.CashAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.CashAccount)}"),
                "كم رصيد الكاش", "رصيد الكاش", "كم رصيد كاش", "ما رصيد كاش", "رصيد كاش");
            // البنك حسابه الرسمي «حساب بنكي» وحده — «بنك» و«رصيد
            // البنك» أسماء غير رسمية لا تُجمع في رصيده.
            Add(AccountBalanceSql("رصيد الحساب البنكي",
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.BankAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.BankAccount)}"),
                "كم رصيد البنك", "رصيد البنك", "ما رصيد البنك", "رصيد البنك");
            Add(AccountBalanceSql("رصيد المحفظة",
                    $"ToAccount = {SqlQuote(TreasuryBalanceService.WalletAccount)}",
                    $"FromAccount = {SqlQuote(TreasuryBalanceService.WalletAccount)}"),
                "كم رصيد المحفظة", "رصيد المحفظة", "ما رصيد المحفظة");
            Add(AccountBalanceSql("رصيد العهد لدى الأفراد",
                    $"ToAccount LIKE '%{TreasuryBalanceService.CustodyMarker}%'",
                    $"FromAccount LIKE '%{TreasuryBalanceService.CustodyMarker}%'"),
                "كم رصيد العهدة", "رصيد العهدة", "ما رصيد العهدة");

            Add(TotalTreasurySql, "كم في الخزينة الآن", "كم في الخزينة", "رصيد الخزينة", "كم رصيد الخزينة");
            Add(AllAccountsSql, "ارصدة الخزينة", "أرصدة الخزينة", "ارصدة الحسابات", "كم ارصدة الخزينة");

            Add(FlowSql("وارد اليوم", true,  "date('now','localtime')"),
                "هل دخلت فلوس اليوم", "كم دخل اليوم", "وارد اليوم", "في فلوس دخلت اليوم");
            Add(FlowSql("منصرف اليوم", false, "date('now','localtime')"),
                "هل خرجت فلوس اليوم", "كم خرج اليوم", "منصرف اليوم", "في فلوس خرجت اليوم");
            Add(FlowSql("وارد امس", true,  "date('now','localtime','-1 day')"),
                "في فلوس دخلت بالامس", "كم دخل امس", "وارد امس");
            Add(FlowSql("منصرف امس", false, "date('now','localtime','-1 day')"),
                "في فلوس خرجت بالامس", "كم خرج امس", "منصرف امس");

            // أسئلة العدّ والأزرار السريعة: جداول حقيقية فقط
            // (SuppliersOrContractors لا Suppliers، وعقود
            // Professional*/NewContracts لا Contracts، ومشاريع
            // SiteProjects بحالة «قيد التنفيذ» لا Projects/«نشط»).
            Add("SELECT COUNT(*) AS \"عدد العملاء\" FROM Clients", "كم عدد العملاء", "عدد العملاء");
            Add("SELECT COUNT(*) AS \"عدد الموظفين النشطين\" FROM Employees WHERE Status IN (0, 1)",
                "كم عدد الموظفين", "عدد الموظفين النشطين", "كم عدد الموظفين في المكتب");
            Add("SELECT COUNT(*) AS \"عدد الموردين\" FROM SuppliersOrContractors",
                "كم عدد الموردين", "عدد الموردين");
            Add(ContractsCountSql, "كم عدد العقود", "عدد العقود");
            Add("SELECT COUNT(*) AS \"المشاريع قيد التنفيذ\" FROM SiteProjects " +
                "WHERE Status = 'قيد التنفيذ'",
                "كم عدد المشاريع النشطة", "عدد المشاريع النشطة",
                "كم عدد المشاريع النشطة حالياً", "كم عدد المشاريع قيد التنفيذ");

            // أزرار الأسئلة السريعة في الواجهة — كل زر له SQL جاهز
            // بتعريف الشاشات نفسها، لا يذهب للنموذج ليخمّن جدولًا.
            Add(ClientReceivablesSql, "كم رصيد العملاء", "رصيد العملاء",
                "كم مستحقات العملاء", "مستحقات العملاء");
            Add(SuppliersDueSql, "من هم الموردين الذين لهم حسابات مدينة",
                "من هم الموردين المدينين", "الموردين المدينين",
                "من هم الموردون المستحق لهم");
            Add(ContractsExpiringSql, "كم العقد المنتهية في الـ 3 أشهر القادمة",
                "كم العقد المنتهية", "العقود المنتهية قريباً",
                "العقود المنتهية في 3 أشهر القادمة");
            Add(MonthFlowSql(income: true), "ما إجمالي الإيرادات هذا الشهر",
                "إجمالي الإيرادات هذا الشهر", "إيرادات هذا الشهر");
            Add(MonthFlowSql(income: false), "ما إجمالي المصاريف هذا الشهر",
                "إجمالي المصاريف هذا الشهر", "مصاريف هذا الشهر",
                "ما إجمالي المصروفات هذا الشهر");
            // لا تاريخ إنشاء للعميل في Clients (UpdatedAtUtc للمزامنة
            // فقط) فلا «عملاء جدد» صادقة؛ السؤال الجاهز بأول حركة
            // مسجلة للعميل في الشهر ومسمّى بذلك صراحة.
            Add(ClientsFirstMovementThisMonthSql,
                "كم عدد العملاء الجدد هذا الشهر", "كم عدد العملاء الجدد",
                "عملاء بدأت حركتهم هذا الشهر");
            return d;
        }
    }
}
