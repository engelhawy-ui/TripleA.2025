
namespace SimpleAccountingAppNew.Services.DoubleEntry
{
    /// <summary>
    /// اصطلاح الإشارة الموحّد في الوحدة كلها: الرصيد الموقّع موجب =
    /// مدين، سالب = دائن. العرض بطبيعة الحساب يشتق منه ولا يغيّره.
    /// القيود الداخلة في أي تقرير: المرحّلة والمعكوسة معًا (الأصل
    /// المعكوس يقابله قيدُه العكسي فيصفران، ويبقى أثر التدقيق).
    /// المسودات لا تدخل أبدًا.
    /// </summary>
    internal static class LedgerMath
    {
        public static bool Counts(JournalEntry e) =>
            e.Status is JournalEntryStatus.Posted or JournalEntryStatus.Reversed;

        public static IEnumerable<(JournalEntry Entry, JournalLine Line)> LinesOf(
            IEnumerable<JournalEntry> entries, ISet<string> accountCodes) =>
            entries.Where(Counts)
                .SelectMany(e => e.Lines
                    .Where(l => accountCodes.Contains(l.AccountCode))
                    .Select(l => (e, l)));

        /// <summary>صافي مدين (مدين − دائن) لحسابات في فترة شاملة الطرفين؛ null = بلا حد.</summary>
        public static decimal NetDebit(
            IEnumerable<JournalEntry> entries, ISet<string> accountCodes,
            DateTime? from = null, DateTime? to = null) =>
            LinesOf(entries, accountCodes)
                .Where(x => (from is null || x.Entry.Date.Date >= from.Value.Date) &&
                            (to is null || x.Entry.Date.Date <= to.Value.Date))
                .Sum(x => x.Line.Debit - x.Line.Credit);
    }

    /// <summary>سطر دفتر أستاذ مع الرصيد الجاري الموقّع (موجب = مدين).</summary>
    public sealed record LedgerLine(
        DateTime Date,
        string EntryId,
        string Description,
        string? Reference,
        string AccountCode,
        decimal Debit,
        decimal Credit,
        decimal RunningBalance,
        string? ProjectRef);

    /// <summary>
    /// دفتر أستاذ حساب (أو حساب تجميعي فيشمل أحفاده) لفترة شاملة الطرفين.
    /// الرصيد الافتتاحي = كل ما قبل الفترة، والختامي = الافتتاحي + حركة الفترة.
    /// </summary>
    public sealed record AccountLedger(
        Account Account,
        DateTime From,
        DateTime To,
        decimal OpeningBalance,
        IReadOnlyList<LedgerLine> Lines,
        decimal TotalDebit,
        decimal TotalCredit,
        decimal ClosingBalance)
    {
        /// <summary>الختامي بطبيعة الحساب: موجب = في جانبه الطبيعي.</summary>
        public decimal ClosingInNormalSide =>
            Account.NormalSide == BalanceSide.Debit ? ClosingBalance : -ClosingBalance;

        /// <summary>رصيد عكس طبيعة الحساب (يستحق التنبيه، لا يُخفى).</summary>
        public bool HasAbnormalBalance => ClosingInNormalSide < 0m;
    }

    /// <summary>سطر ميزان مراجعة: حركة الحساب ورصيده في عمود واحد.</summary>
    public sealed record TrialBalanceRow(
        Account Account,
        decimal TotalDebit,
        decimal TotalCredit,
        decimal DebitBalance,
        decimal CreditBalance);

    /// <summary>
    /// ميزان مراجعة حتى تاريخ: مجموع أرصدة المدين يجب أن يساوي
    /// مجموع أرصدة الدائن ما دامت كل القيود متوازنة — أي فرق يعني
    /// قيدًا غير متوازن دخل من خارج التحقق، ويظهر ولا يُسوّى صامتًا.
    /// </summary>
    public sealed record TrialBalance(
        DateTime AsOf,
        IReadOnlyList<TrialBalanceRow> Rows,
        decimal TotalDebitBalances,
        decimal TotalCreditBalances)
    {
        public bool IsBalanced => TotalDebitBalances == TotalCreditBalances;
        public decimal Difference => TotalDebitBalances - TotalCreditBalances;
    }

    public static class GeneralLedgerLogic
    {
        public static AccountLedger BuildLedger(
            ChartOfAccounts chart, IEnumerable<JournalEntry> entries,
            string accountCode, DateTime from, DateTime to)
        {
            var account = chart.Find(accountCode)
                ?? throw new ArgumentException(
                    $"الحساب {accountCode} غير موجود في الشجرة.", nameof(accountCode));
            var entryList = entries.ToList();
            var codes = chart.SelfAndDescendants(accountCode)
                .Select(a => a.Code).ToHashSet(StringComparer.Ordinal);

            var opening = LedgerMath.NetDebit(entryList, codes, to: from.Date.AddDays(-1));

            var ordered = LedgerMath.LinesOf(entryList, codes)
                .Where(x => x.Entry.Date.Date >= from.Date &&
                            x.Entry.Date.Date <= to.Date)
                .OrderBy(x => x.Entry.Date)
                .ThenBy(x => x.Entry.Id, StringComparer.Ordinal)
                .ToList();

            var lines = new List<LedgerLine>();
            var running = opening;
            foreach (var (entry, line) in ordered)
            {
                running += line.Debit - line.Credit;
                lines.Add(new LedgerLine(
                    entry.Date, entry.Id, entry.Description, entry.Reference,
                    line.AccountCode, line.Debit, line.Credit, running,
                    line.ProjectRef));
            }

            return new AccountLedger(
                account, from.Date, to.Date, opening, lines,
                lines.Sum(l => l.Debit), lines.Sum(l => l.Credit), running);
        }

        public static TrialBalance BuildTrialBalance(
            ChartOfAccounts chart, IEnumerable<JournalEntry> entries,
            DateTime asOf, bool includeZeroBalanceAccounts = false)
        {
            var entryList = entries.ToList();
            var rows = new List<TrialBalanceRow>();

            foreach (var account in chart.Accounts
                         .Where(a => a.IsPostable)
                         .OrderBy(a => a.Code, StringComparer.Ordinal))
            {
                var codes = new HashSet<string> { account.Code };
                var movements = LedgerMath.LinesOf(entryList, codes)
                    .Where(x => x.Entry.Date.Date <= asOf.Date)
                    .ToList();
                var totalDebit = movements.Sum(x => x.Line.Debit);
                var totalCredit = movements.Sum(x => x.Line.Credit);
                var net = totalDebit - totalCredit;
                if (net == 0m && totalDebit == 0m && !includeZeroBalanceAccounts)
                    continue;
                rows.Add(new TrialBalanceRow(
                    account, totalDebit, totalCredit,
                    net > 0m ? net : 0m, net < 0m ? -net : 0m));
            }

            return new TrialBalance(
                asOf.Date, rows,
                rows.Sum(r => r.DebitBalance),
                rows.Sum(r => r.CreditBalance));
        }
    }
}
