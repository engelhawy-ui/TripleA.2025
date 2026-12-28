using SimpleAccountingAppNew.Services.Plan4.Gl;
using SimpleAccountingAppNew.Services.Plan4.Persistence;

namespace SimpleAccountingAppNew.Services.Plan4.Statements
{
    /// <summary>
    /// خطة 4 — موجة 2، مهمة 50: القوائم من الدفتر المحفوظ نفسه.
    /// يقرأ الشجرة والقيود المرحّلة من <see cref="GlRepository"/>
    /// (لا من ذاكرة تشغيل ولا من جداول التشغيل) ويبني حزمة
    /// القوائم القائمة، مضافًا إليها ما كان ناقصًا: تدفقات نقدية
    /// مباشرة من أسطر النقد في GL، أعمار أطراف الحسابات
    /// الرقابية، ومطابقة ضريبية للفترة (مخرجات/مدخلات/خصم منبع)
    /// من أرصدة GL وحدها. تصنيف التدفق مقترح ظلي مصرّح:
    /// إيراد/مصروف ورأس مال عامل = تشغيلي، أصل غير نقدي 12xx =
    /// استثماري، حقوق ملكية والتزام 22xx = تمويلي؛ اعتماده
    /// قرار عرض منفصل. المسودات لا تدخل، والمعكوس يدخل مع عكسه.
    /// </summary>
    public sealed record CashFlowLine(
        string CategoryAr, string AccountCode, decimal Amount);

    public sealed record CashFlowStatement(
        decimal OpeningCash,
        decimal Operating,
        decimal Investing,
        decimal Financing,
        decimal NetChange,
        decimal ClosingCash,
        IReadOnlyList<CashFlowLine> Lines,
        decimal OwnersFundNetChange = 0m,
        decimal OwnersFundClosingCash = 0m)
    {
        /// <summary>التدفقات تفسر حركة نقد المكتب تمامًا أو الفرق ظاهر.</summary>
        public decimal Unexplained =>
            ClosingCash - OpeningCash - NetChange;
        public bool IsExplained => Unexplained == 0m;
    }

    public sealed record PartyAgingLine(
        string AccountCode,
        string PartyRef,
        decimal Current,
        decimal Days31To60,
        decimal Days61To90,
        decimal Over90)
    {
        public decimal Total =>
            Current + Days31To60 + Days61To90 + Over90;
    }

    public sealed record TaxPeriodReconciliation(
        decimal VatOutputCredit,
        decimal VatInputDebit,
        decimal WithholdingCredit,
        decimal NetPayable)
    {
        /// <summary>
        /// صافي القيمة المضافة وحده (سالب = رصيد مدخلات
        /// مرحّل)؛ لا يُصفّى صامتًا مع خصم المنبع، فمقاصتهما
        /// قرار محاسب/مصلحة لا افتراض عرض.
        /// </summary>
        public decimal VatNetPayable =>
            VatOutputCredit - VatInputDebit;

        /// <summary>المستحق نقدًا بلا مقاصة مفترضة بين الضريبتين.</summary>
        public decimal PayableWithoutOffset =>
            Math.Max(VatNetPayable, 0m) + WithholdingCredit;
    }

    public sealed record SavedLedgerPackage(
        StatementPackageDto Package,
        CashFlowStatement CashFlow,
        IReadOnlyList<PartyAgingLine> PartyAging,
        TaxPeriodReconciliation Tax,
        int PostedEntriesRead);

    public static class SavedLedgerStatements
    {
        // نقد المكتب وحده؛ نقدية صناديق الاتحاد (1111)
        // أمانة ملاك لا مال مكتب، فتُعرض حركتها منفصلة ولا
        // تدخل تدفق المكتب التشغيلي.
        private static readonly string[] CashAccounts =
            { "1101", "1102", "1108" };

        private static readonly string[] OwnersFundCashAccounts =
            { "1111" };

        /// <summary>
        /// حزمة فترة كاملة من المحفوظ. لا شجرة محفوظة = خطأ
        /// صريح؛ لا قوائم من فراغ ولا شجرة مخترعة.
        /// </summary>
        public static async Task<SavedLedgerPackage>
            BuildFromSavedAsync(
                GlRepository repository,
                long companyId,
                DateOnly from,
                DateOnly to,
                CancellationToken cancellationToken = default)
        {
            if (repository is null)
                throw new ArgumentNullException(nameof(repository));
            if (from > to)
                throw new ArgumentException(
                    "نطاق القوائم مقلوب: البداية بعد النهاية.");
            var chart = await repository.LoadChartAsync(
                companyId, cancellationToken)
                ?? throw new InvalidOperationException(
                    "لا شجرة حسابات محفوظة لهذه الشركة؛ " +
                    "القوائم لا تُبنى على شجرة مخترعة.");
            var entries = await repository.ListEntriesAsync(
                companyId, from: null, to: to,
                cancellationToken: cancellationToken);
            return Build(chart, entries, from, to);
        }

        /// <summary>نفس البناء من قيود مقروءة (للاختبار الوهمي).</summary>
        public static SavedLedgerPackage Build(
            GlChartOfAccounts chart,
            IReadOnlyList<GlJournalEntry> entries,
            DateOnly from,
            DateOnly to)
        {
            if (chart is null)
                throw new ArgumentNullException(nameof(chart));
            var all = (entries
                ?? Array.Empty<GlJournalEntry>()).ToList();
            var posted = all
                .Where(e => e.Status != GlEntryStatus.Draft)
                .ToList();
            var period = new StatementPeriod(
                from.ToDateTime(TimeOnly.MinValue),
                to.ToDateTime(TimeOnly.MinValue));
            var package = GlStatementAdapter.BuildPackageFromGl(
                chart, all, period);
            return new SavedLedgerPackage(
                package,
                BuildCashFlow(chart, posted, from, to),
                BuildPartyAging(chart, posted, to),
                BuildTaxReconciliation(posted, from, to),
                posted.Count);
        }

        private static CashFlowStatement BuildCashFlow(
            GlChartOfAccounts chart,
            IReadOnlyList<GlJournalEntry> posted,
            DateOnly from, DateOnly to)
        {
            decimal CashBalance(DateOnly asOf) => posted
                .Where(e => e.Date <= asOf)
                .SelectMany(e => e.Lines)
                .Where(l => CashAccounts.Contains(l.AccountCode))
                .Sum(l => l.Debit - l.Credit);

            decimal opening = CashBalance(from.AddDays(-1));
            decimal closing = CashBalance(to);
            var byCategoryAccount =
                new Dictionary<(string, string), decimal>();
            foreach (var entry in posted.Where(
                         e => e.Date >= from && e.Date <= to))
            {
                decimal cashDelta = entry.Lines
                    .Where(l => CashAccounts.Contains(l.AccountCode))
                    .Sum(l => l.Debit - l.Credit);
                if (cashDelta == 0m) continue;
                // التوزيع على الأسطر غير النقدية بنسبة صافي كل
                // سطر؛ مجموعها = -حركة النقد في قيد متوازن.
                foreach (var line in entry.Lines.Where(
                             l => !CashAccounts.Contains(
                                 l.AccountCode)))
                {
                    var account = chart.Find(line.AccountCode)
                        ?? throw new InvalidOperationException(
                            "سطر على حساب " + line.AccountCode
                            + " غير موجود في الشجرة المحفوظة.");
                    string category = Classify(account);
                    var key = (category, line.AccountCode);
                    byCategoryAccount[key] =
                        byCategoryAccount.GetValueOrDefault(key)
                        + (line.Credit - line.Debit);
                }
            }

            decimal Total(string category) => byCategoryAccount
                .Where(kv => kv.Key.Item1 == category)
                .Sum(kv => kv.Value);
            decimal operating = Total("تشغيلي");
            decimal investing = Total("استثماري");
            decimal financing = Total("تمويلي");
            var lines = byCategoryAccount
                .OrderBy(kv => kv.Key.Item1, StringComparer.Ordinal)
                .ThenBy(kv => kv.Key.Item2, StringComparer.Ordinal)
                .Select(kv => new CashFlowLine(
                    kv.Key.Item1, kv.Key.Item2, kv.Value))
                .ToList();
            decimal FundCashBalance(DateOnly asOf) => posted
                .Where(e => e.Date <= asOf)
                .SelectMany(e => e.Lines)
                .Where(l => OwnersFundCashAccounts
                    .Contains(l.AccountCode))
                .Sum(l => l.Debit - l.Credit);
            decimal fundOpening = FundCashBalance(from.AddDays(-1));
            decimal fundClosing = FundCashBalance(to);
            return new CashFlowStatement(
                opening, operating, investing, financing,
                operating + investing + financing, closing, lines,
                OwnersFundNetChange: fundClosing - fundOpening,
                OwnersFundClosingCash: fundClosing);
        }

        private static string Classify(GlAccount account)
        {
            if (account.Type == GlAccountType.Equity
                || account.Code.StartsWith(
                    "22", StringComparison.Ordinal))
                return "تمويلي";
            if (account.Type == GlAccountType.Asset
                && account.Code.StartsWith(
                    "12", StringComparison.Ordinal))
                return "استثماري";
            return "تشغيلي";
        }

        /// <summary>
        /// أعمار بنود مفتوحة بتخصيص FIFO: كل سطر معاكس
        /// الإشارة يغلق أقدم بند مفتوح للطرف نفسه أولًا،
        /// فالتحصيل اليوم لا يترك فاتورة قديمة مسددة ظاهرة
        /// فوق 90 يومًا ويخفي الحالية. الباقي وحده يُعمَّر
        /// بتاريخ بنده الأصلي، ومجموعه يساوي رصيد الرقابي
        /// للطرف تمامًا (مدينًا موجبًا ودائنًا سالبًا).
        /// </summary>
        private static IReadOnlyList<PartyAgingLine> BuildPartyAging(
            GlChartOfAccounts chart,
            IReadOnlyList<GlJournalEntry> posted,
            DateOnly asOf)
        {
            var openItems = new Dictionary<
                (string, string),
                List<(DateOnly Date, decimal Remaining)>>();
            foreach (var entry in posted
                         .Where(e => e.Date <= asOf)
                         .OrderBy(e => e.Date)
                         .ThenBy(e => e.Id, StringComparer.Ordinal))
            {
                foreach (var line in entry.Lines)
                {
                    var account = chart.Find(line.AccountCode);
                    if (account is null || !account.IsControl)
                        continue;
                    var dims = line.EffectiveDimensions;
                    string? party = dims.ClientRef
                        ?? dims.SupplierRef ?? dims.EmployeeRef
                        ?? dims.PartnerRef ?? dims.AssociationRef;
                    if (string.IsNullOrWhiteSpace(party)) continue;
                    decimal signed = line.Debit - line.Credit;
                    if (signed == 0m) continue;
                    var key = (line.AccountCode, party.Trim());
                    if (!openItems.TryGetValue(key, out var queue))
                        openItems[key] = queue =
                            new List<(DateOnly, decimal)>();
                    decimal remaining = signed;
                    for (int i = 0;
                         i < queue.Count && remaining != 0m;)
                    {
                        var item = queue[i];
                        bool opposite =
                            (item.Remaining > 0m && remaining < 0m)
                            || (item.Remaining < 0m
                                && remaining > 0m);
                        if (!opposite)
                        {
                            i++;
                            continue;
                        }
                        decimal offset = Math.Min(
                            Math.Abs(item.Remaining),
                            Math.Abs(remaining));
                        decimal itemLeft = item.Remaining
                            + Math.Sign(remaining) * offset;
                        remaining -= Math.Sign(remaining) * offset;
                        if (itemLeft == 0m)
                            queue.RemoveAt(i);
                        else
                        {
                            queue[i] = (item.Date, itemLeft);
                            i++;
                        }
                    }
                    if (remaining != 0m)
                        queue.Add((entry.Date, remaining));
                }
            }

            var result = new List<PartyAgingLine>();
            foreach (var pair in openItems
                         .OrderBy(kv => kv.Key.Item1,
                             StringComparer.Ordinal)
                         .ThenBy(kv => kv.Key.Item2,
                             StringComparer.Ordinal))
            {
                var values = new decimal[4];
                foreach (var item in pair.Value)
                {
                    int age = asOf.DayNumber
                        - item.Date.DayNumber;
                    int bucket = age <= 30 ? 0
                        : age <= 60 ? 1
                        : age <= 90 ? 2 : 3;
                    values[bucket] += item.Remaining;
                }
                if (values.Sum() != 0m)
                    result.Add(new PartyAgingLine(
                        pair.Key.Item1, pair.Key.Item2,
                        values[0], values[1],
                        values[2], values[3]));
            }
            return result;
        }

        private static TaxPeriodReconciliation
            BuildTaxReconciliation(
                IReadOnlyList<GlJournalEntry> posted,
                DateOnly from, DateOnly to)
        {
            decimal Signed(string code) => posted
                .Where(e => e.Date >= from && e.Date <= to)
                .SelectMany(e => e.Lines)
                .Where(l => l.AccountCode == code)
                .Sum(l => l.Debit - l.Credit);
            decimal output = -Signed(
                ForeignCurrencyTaxPosting.VatOutputAccount);
            decimal input = Signed(
                ForeignCurrencyTaxPosting.VatInputAccount);
            decimal withholding = -Signed(
                ForeignCurrencyTaxPosting.WithholdingAccount);
            return new TaxPeriodReconciliation(
                output, input, withholding,
                output - input + withholding);
        }
    }
}
