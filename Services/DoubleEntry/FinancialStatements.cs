
namespace SimpleAccountingAppNew.Services.DoubleEntry
{
    /// <summary>سطر قائمة مالية: المبلغ موجب في اتجاه القسم الطبيعي.</summary>
    public sealed record StatementLine(Account Account, decimal Amount);

    /// <summary>
    /// قائمة دخل لفترة شاملة الطرفين: الإيرادات (دائنة الطبيعة)
    /// ناقص المصروفات (مدينة الطبيعة) = صافي ربح (أو خسارة بالسالب).
    /// الحسابات المقابلة تظهر بإشارتها الحقيقية ولا تُخفى.
    /// </summary>
    public sealed record IncomeStatement(
        DateTime From,
        DateTime To,
        IReadOnlyList<StatementLine> Revenues,
        IReadOnlyList<StatementLine> Expenses,
        decimal TotalRevenue,
        decimal TotalExpense)
    {
        public decimal NetProfit => TotalRevenue - TotalExpense;
        public bool IsProfit => NetProfit >= 0m;
    }

    /// <summary>
    /// قائمة مركز مالي (ميزانية) حتى تاريخ: الأصول في مقابل
    /// الالتزامات + حقوق الملكية + نتيجة الفترة غير المقفلة بعد.
    /// بعد ترحيل قيد الإقفال تصفر النتيجة وتنتقل للأرباح المرحّلة،
    /// وتظل القائمة متوازنة في الحالتين.
    /// </summary>
    public sealed record BalanceSheet(
        DateTime AsOf,
        IReadOnlyList<StatementLine> Assets,
        IReadOnlyList<StatementLine> Liabilities,
        IReadOnlyList<StatementLine> Equity,
        decimal TotalAssets,
        decimal TotalLiabilities,
        decimal TotalEquity,
        decimal UnclosedPeriodResult)
    {
        public decimal TotalLiabilitiesAndEquity =>
            TotalLiabilities + TotalEquity + UnclosedPeriodResult;
        public bool IsBalanced => TotalAssets == TotalLiabilitiesAndEquity;
        public decimal Difference => TotalAssets - TotalLiabilitiesAndEquity;
    }

    public static class FinancialStatementsLogic
    {
        private static List<StatementLine> LinesFor(
            ChartOfAccounts chart, List<JournalEntry> entries,
            AccountType type, DateTime? from, DateTime to)
        {
            var lines = new List<StatementLine>();
            foreach (var account in chart.Accounts
                         .Where(a => a.IsPostable && a.Type == type)
                         .OrderBy(a => a.Code, StringComparer.Ordinal))
            {
                var netDebit = LedgerMath.NetDebit(
                    entries, new HashSet<string> { account.Code }, from, to);
                // العرض باتجاه طبيعة النوع لا الحساب: المقابل يظهر سالبًا
                // داخل قسمه (مجمع الإهلاك يخصم من الأصول، وهكذا).
                var amount = type is AccountType.Asset or AccountType.Expense
                    ? netDebit
                    : -netDebit;
                if (amount != 0m)
                    lines.Add(new StatementLine(account, amount));
            }
            return lines;
        }

        public static IncomeStatement BuildIncomeStatement(
            ChartOfAccounts chart, IEnumerable<JournalEntry> entries,
            DateTime from, DateTime to)
        {
            var list = entries.ToList();
            var revenues = LinesFor(chart, list, AccountType.Revenue, from, to);
            var expenses = LinesFor(chart, list, AccountType.Expense, from, to);
            return new IncomeStatement(
                from.Date, to.Date, revenues, expenses,
                revenues.Sum(l => l.Amount), expenses.Sum(l => l.Amount));
        }

        public static BalanceSheet BuildBalanceSheet(
            ChartOfAccounts chart, IEnumerable<JournalEntry> entries, DateTime asOf)
        {
            var list = entries.ToList();
            var assets = LinesFor(chart, list, AccountType.Asset, null, asOf);
            var liabilities = LinesFor(chart, list, AccountType.Liability, null, asOf);
            var equity = LinesFor(chart, list, AccountType.Equity, null, asOf);
            var result =
                LinesFor(chart, list, AccountType.Revenue, null, asOf).Sum(l => l.Amount) -
                LinesFor(chart, list, AccountType.Expense, null, asOf).Sum(l => l.Amount);
            return new BalanceSheet(
                asOf.Date, assets, liabilities, equity,
                assets.Sum(l => l.Amount), liabilities.Sum(l => l.Amount),
                equity.Sum(l => l.Amount), result);
        }

        /// <summary>
        /// توليد قيد إقفال (مسودة) حتى تاريخ: يصفّر أرصدة الإيرادات
        /// والمصروفات وينقل صافي النتيجة لحساب أرباح مرحّلة.
        /// لا يُرحَّل تلقائيًا — اعتماد الإقفال قرار بشري (صلاحيات/فترة).
        /// </summary>
        public static bool TryBuildClosingEntry(
            ChartOfAccounts chart, IEnumerable<JournalEntry> entries,
            string entryId, DateTime closingDate, string retainedEarningsCode,
            out JournalEntry? closingEntry, out IReadOnlyList<string> errors)
        {
            closingEntry = null;
            var retained = chart.Find(retainedEarningsCode);
            if (retained is null || !retained.IsPostable ||
                retained.Type != AccountType.Equity)
            {
                errors = new[]
                {
                    $"حساب الأرباح المرحّلة {retainedEarningsCode} غير صالح (يجب أن يكون حساب حقوق ملكية قابلًا للترحيل)."
                };
                return false;
            }

            var list = entries.ToList();
            var lines = new List<JournalLine>();
            foreach (var account in chart.Accounts
                         .Where(a => a.IsPostable &&
                                     a.Type is AccountType.Revenue or AccountType.Expense)
                         .OrderBy(a => a.Code, StringComparer.Ordinal))
            {
                var netDebit = LedgerMath.NetDebit(
                    list, new HashSet<string> { account.Code }, to: closingDate);
                if (netDebit == 0m) continue;
                // إقفال الرصيد بعكس جانبه الحالي أيًّا كان.
                lines.Add(netDebit > 0m
                    ? JournalLine.CreditLine(account.Code, netDebit, "إقفال")
                    : JournalLine.DebitLine(account.Code, -netDebit, "إقفال"));
            }

            if (lines.Count == 0)
            {
                errors = new[] { "لا توجد أرصدة إيرادات/مصروفات للإقفال حتى هذا التاريخ." };
                return false;
            }

            var net = lines.Sum(l => l.Debit) - lines.Sum(l => l.Credit);
            if (net > 0m)
                lines.Add(JournalLine.CreditLine(
                    retainedEarningsCode, net, "صافي ربح الفترة"));
            else if (net < 0m)
                lines.Add(JournalLine.DebitLine(
                    retainedEarningsCode, -net, "صافي خسارة الفترة"));

            var candidate = new JournalEntry(
                entryId, closingDate,
                $"قيد إقفال الإيرادات والمصروفات حتى {closingDate:yyyy-MM-dd}",
                lines);
            errors = JournalEntryLogic.Validate(candidate, chart);
            if (errors.Count > 0) return false;
            closingEntry = candidate;
            return true;
        }
    }
}
