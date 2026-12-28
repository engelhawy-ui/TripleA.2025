using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — مهام 48/49/50: مشغّل الدفتر الظلي المحفوظ
    /// وإقفاله الشهري المتتالي وقوائمه من GL وحده.
    ///
    /// - الاستيعاب Idempotent: قيد بنفس الرقم والمحتوى
    ///   يُتخطى، وبنفس الرقم ومحتوى مختلف تعارض معلن لا
    ///   استبدال صامت، وقيد في شهر مقفل ظليًا مرفوض.
    /// - «غير مربوط = 0 ووسيط = 0»: رصيد حساب القطع
    ///   الوسيط 3107 يجب أن يكون صفرًا، وعدد المستندات غير
    ///   المصنّفة يأتي من تغطية المحول
    ///   (OperationalShadowAdapter/ShadowSourceCoverage)
    ///   ويمنع الإقفال إن لم يكن صفرًا.
    /// - الإقفال متتالٍ شهرًا بعد شهر: لا قفز ولا إعادة
    ///   إقفال، وكل حساب رقابي وكل حساب نقد/بنك/محفظة
    ///   يُقارن باللقطة التشغيلية؛ الفرق صفر تمامًا أو
    ///   مفسَّر بمبلغه وموقّع باسمه، وإلا لا إقفال.
    /// - الحزمة المجمدة بصمة محتوى حتمية؛ تغيير قرش يغيّرها.
    /// الحفظ الفعلي عبر GlRepository القائم (مفتاح عدم
    /// تكرار لكل مستند)؛ هذا المشغّل منطق الحكم نفسه فوق
    /// GlLedger فيُختبر ببيانات وهمية بلا قاعدة.
    /// </summary>
    public sealed record ShadowIngestResult(
        int Posted,
        int SkippedIdentical,
        IReadOnlyList<string> Conflicts,
        IReadOnlyList<string> Rejected)
    {
        public bool IsClean =>
            Conflicts.Count == 0 && Rejected.Count == 0;
    }

    /// <summary>فرق مفسَّر موقّع لحساب واحد عند الإقفال.</summary>
    public sealed record ExplainedDifference(
        string AccountCode,
        decimal Amount,
        string Explanation,
        string SignedBy);

    public sealed record ShadowMonthCloseLine(
        string AccountCode,
        decimal ShadowBalance,
        decimal OperationalBalance,
        decimal Difference,
        bool IsExplained);

    public sealed record ShadowMonthClose(
        int Year,
        int Month,
        IReadOnlyList<ShadowMonthCloseLine> Lines,
        decimal SuspenseBalance,
        int UnclassifiedDocuments,
        string Fingerprint,
        bool IsClosed,
        IReadOnlyList<string> Blockers);

    /// <summary>ربحية مشروع من أسطر GL وحدها ببُعد المشروع.</summary>
    public sealed record ProjectProfitabilityLine(
        string ProjectRef,
        decimal Revenue,
        decimal DirectCost,
        decimal GrossProfit);

    /// <summary>رصيد طرف من حساب رقابي ببُعده (أساس الأعمار).</summary>
    public sealed record ControlPartyBalance(
        string AccountCode,
        string PartyRef,
        decimal SignedBalance);

    public sealed class ShadowLedgerRunner
    {
        private static readonly string[] CashAccounts =
            { "1101", "1102", "1108", "1111" };

        private readonly GlLedger _ledger;
        private readonly List<(int Year, int Month)> _closed = new();
        private readonly List<ShadowMonthClose> _closes = new();

        public ShadowLedgerRunner(GlChartOfAccounts chart) =>
            _ledger = new GlLedger(chart
                ?? throw new ArgumentNullException(nameof(chart)));

        private ShadowLedgerRunner(GlLedger ledger) =>
            _ledger = ledger;

        /// <summary>
        /// مشغّل مستعاد من الدفتر المحفوظ وفتراته المقفلة،
        /// فيستمر التسلسل الشهري عبر إعادة التشغيل بدل أن
        /// يبدأ من صفر ذاكري. الشهور المقفلة يجب أن تكون
        /// متتالية بلا فجوة ولا تكرار؛ بصمات إقفالاتها
        /// السابقة ليست في جدول الفترة فلا تُخترع هنا.
        /// </summary>
        public static bool TryFromSaved(
            GlChartOfAccounts chart,
            IEnumerable<GlJournalEntry> savedEntries,
            IEnumerable<(int Year, int Month)> closedMonths,
            out ShadowLedgerRunner? runner,
            out IReadOnlyList<string> errors)
        {
            runner = null;
            var problems = new List<string>();
            var closed = (closedMonths
                    ?? Enumerable.Empty<(int, int)>())
                .OrderBy(m => m.Year).ThenBy(m => m.Month)
                .ToList();
            for (int i = 0; i < closed.Count; i++)
            {
                var (y, m) = closed[i];
                if (m is < 1 or > 12 || y is < 2000 or > 2100)
                    problems.Add(
                        $"شهر مقفل محفوظ غير صالح: {y}-{m}.");
                if (i == 0) continue;
                var prev = closed[i - 1];
                var expected = prev.Month == 12
                    ? (prev.Year + 1, 1)
                    : (prev.Year, prev.Month + 1);
                if ((y, m) != expected)
                    problems.Add(
                        "الشهور المقفلة المحفوظة غير متتالية: " +
                        $"{prev.Year}-{prev.Month:00} ثم " +
                        $"{y}-{m:00}؛ لا إقفال فوق فجوة.");
            }
            if (!GlLedger.TryRestoreSaved(
                    chart, savedEntries, out var ledger,
                    out var restoreErrors))
                problems.AddRange(restoreErrors);
            errors = problems;
            if (problems.Count > 0 || ledger is null)
                return false;
            runner = new ShadowLedgerRunner(ledger);
            runner._closed.AddRange(closed);
            return true;
        }

        public GlChartOfAccounts Chart => _ledger.Chart;
        public IReadOnlyList<GlJournalEntry> Entries =>
            _ledger.Entries;
        public IReadOnlyList<ShadowMonthClose> Closes => _closes;

        public bool IsMonthClosed(int year, int month) =>
            _closed.Contains((year, month));

        /// <summary>استيعاب قيود ظلية مسودة بلا ازدواج.</summary>
        public ShadowIngestResult Ingest(
            IEnumerable<GlJournalEntry> drafts)
        {
            int posted = 0, skipped = 0;
            var conflicts = new List<string>();
            var rejected = new List<string>();
            foreach (var draft in drafts
                ?? Enumerable.Empty<GlJournalEntry>())
            {
                if (draft is null)
                {
                    rejected.Add("قيد فارغ في دفعة الظلي.");
                    continue;
                }
                var existing = _ledger.Find(draft.Id);
                if (existing is not null)
                {
                    if (ShadowRerunPlanner.SameContent(
                            existing, draft))
                        skipped++;
                    else
                        conflicts.Add(
                            $"القيد {draft.Id} محفوظ بمحتوى مختلف؛ " +
                            "المحفوظ باقٍ والمتغيّر معلن لا مستبدَل.");
                    continue;
                }
                if (IsMonthClosed(draft.Date.Year, draft.Date.Month))
                {
                    rejected.Add(
                        $"القيد {draft.Id} بتاريخ في شهر مقفل " +
                        "ظليًا؛ لا ترحيل رجعي صامت.");
                    continue;
                }
                if (_ledger.TryPost(draft, out _, out var errors))
                    posted++;
                else
                    rejected.Add(
                        draft.Id + ": " + string.Join("؛ ", errors));
            }
            return new ShadowIngestResult(
                posted, skipped, conflicts, rejected);
        }

        /// <summary>رصيد الوسيط؛ يجب أن يكون صفرًا دائمًا.</summary>
        public decimal SuspenseBalance(DateOnly? asOf = null) =>
            _ledger.SignedBalance("3107", asOf);

        /// <summary>
        /// رصيد الأمانات التمريرية 2106 (موجة 5) تقريرًا
        /// منفصلًا عن وسيط القطع: قبض لم يُصرف لصاحبه بعد
        /// التزام قائم مشروع عند الإقفال، فلا يُفرض صفره
        /// شرطَ إقفال بلا قرار محاسبي موقّع؛ يُعرض ليُفسَّر
        /// بمستنداته، ويصفر عند اكتمال القبض والصرف.
        /// </summary>
        public decimal PassThroughBalance(DateOnly? asOf = null) =>
            _ledger.SignedBalance("2106", asOf);

        public IReadOnlyDictionary<string, decimal> TrialBalance(
            DateOnly asOf) => _ledger.TrialBalance(asOf);

        /// <summary>
        /// إقفال شهر ظلي واحد مقابل لقطة تشغيلية موقّعة
        /// الإشارة (موجب مدين). لا إقفال مع غير مصنّف، ولا
        /// وسيط غير صفري، ولا فرق غير مفسَّر موقّع، ولا
        /// خارج التسلسل الشهري.
        /// </summary>
        public ShadowMonthClose CloseMonth(
            int year, int month,
            IReadOnlyDictionary<string, decimal> operationalSnapshot,
            int unclassifiedDocuments = 0,
            IEnumerable<ExplainedDifference>? explained = null)
        {
            var blockers = new List<string>();
            if (month is < 1 or > 12 || year is < 2000 or > 2100)
                blockers.Add("سنة/شهر الإقفال غير صالحين.");
            if (IsMonthClosed(year, month))
                blockers.Add("الشهر مقفل ظليًا من قبل؛ لا إعادة إقفال.");
            if (_closed.Count > 0 && blockers.Count == 0)
            {
                var last = _closed[^1];
                var expected = last.Month == 12
                    ? (last.Year + 1, 1)
                    : (last.Year, last.Month + 1);
                if ((year, month) != expected)
                    blockers.Add(
                        "إقفال خارج التسلسل: المتوقع " +
                        $"{expected.Item1}-{expected.Item2:00} " +
                        "بعد آخر شهر مقفل.");
            }
            if (unclassifiedDocuments != 0)
                blockers.Add(
                    $"مستندات غير مصنّفة = {unclassifiedDocuments}؛ " +
                    "شرط الإقفال غير مربوط = 0.");
            if (blockers.Count > 0
                && (month is < 1 or > 12
                    || year is < 2000 or > 2100))
                return new ShadowMonthClose(
                    year, month,
                    Array.Empty<ShadowMonthCloseLine>(),
                    0m, unclassifiedDocuments,
                    Fingerprint(year, month,
                        Array.Empty<ShadowMonthCloseLine>(), 0m),
                    false, blockers);

            var monthEnd = new DateOnly(year, month, 1)
                .AddMonths(1).AddDays(-1);
            decimal suspense = SuspenseBalance(monthEnd);
            if (suspense != 0m)
                blockers.Add(
                    $"رصيد الوسيط 3107 = {suspense}؛ شرط الإقفال " +
                    "وسيط = 0.");

            var trial = _ledger.TrialBalance(monthEnd);
            var snapshot = new Dictionary<string, decimal>(
                StringComparer.Ordinal);
            foreach (var pair in operationalSnapshot
                         ?? new Dictionary<string, decimal>())
            {
                string code = pair.Key?.Trim() ?? string.Empty;
                if (code.Length == 0
                    || !snapshot.TryAdd(code, pair.Value))
                    blockers.Add(
                        "لقطة تشغيلية بحساب فارغ/مكرر بعد " +
                        "التطبيع؛ لا تُجمع صامتًا.");
            }
            var explainedMap = new Dictionary<
                string, ExplainedDifference>(StringComparer.Ordinal);
            foreach (var item in explained
                         ?? Enumerable.Empty<ExplainedDifference>())
            {
                if (item is null
                    || string.IsNullOrWhiteSpace(item.AccountCode))
                {
                    blockers.Add(
                        "فرق مفسَّر بلا حساب؛ لا يُقبل تفسير مجهول.");
                    continue;
                }
                string code = item.AccountCode.Trim();
                if (explainedMap.TryGetValue(code, out var prior)
                    && prior != item)
                    blockers.Add(
                        $"تفسيران متعارضان لحساب {code}؛ " +
                        "يُحسم التوقيع قبل الإقفال.");
                else
                    explainedMap[code] = item;
            }
            foreach (string code in snapshot.Keys)
            {
                var account = Chart.Find(code);
                if (account is null || !account.IsPostable)
                    blockers.Add(
                        $"اللقطة التشغيلية تحمل حسابًا {code} " +
                        "غير موجود/غير قابل للترحيل في الشجرة؛ " +
                        "لا مقارنة مع حساب وهمي.");
            }

            var codes = Chart.Accounts
                .Where(a => a.IsPostable
                    && (a.IsControl
                        || CashAccounts.Contains(a.Code)))
                .Select(a => a.Code)
                .Union(snapshot.Keys, StringComparer.Ordinal)
                .OrderBy(c => c, StringComparer.Ordinal)
                .ToList();

            var lines = new List<ShadowMonthCloseLine>();
            foreach (string code in codes)
            {
                decimal shadow = trial.TryGetValue(code, out var s)
                    ? s : 0m;
                decimal operational =
                    snapshot.TryGetValue(code, out var o) ? o : 0m;
                decimal difference = shadow - operational;
                bool isExplained = difference == 0m;
                if (!isExplained
                    && explainedMap.TryGetValue(code, out var exp)
                    && exp.Amount == difference
                    && !string.IsNullOrWhiteSpace(exp.Explanation)
                    && !string.IsNullOrWhiteSpace(exp.SignedBy))
                    isExplained = true;
                if (!isExplained)
                    blockers.Add(
                        $"حساب {code}: فرق {difference} غير مفسَّر " +
                        "موقّع (ظلي " + shadow + " / تشغيلي "
                        + operational + ").");
                lines.Add(new ShadowMonthCloseLine(
                    code, shadow, operational, difference,
                    isExplained));
            }

            bool closed = blockers.Count == 0;
            var close = new ShadowMonthClose(
                year, month, lines, suspense,
                unclassifiedDocuments,
                Fingerprint(year, month, lines, suspense),
                closed, blockers);
            if (closed)
            {
                _closed.Add((year, month));
                _closes.Add(close);
            }
            return close;
        }

        /// <summary>
        /// ربحية كل مشروع من GL وحده: إيراد ببُعد مشروع
        /// ناقص تكلفة مباشرة (5104/5105/5108) بنفس البُعد.
        /// </summary>
        public IReadOnlyList<ProjectProfitabilityLine>
            ProjectProfitability(DateOnly from, DateOnly to)
        {
            var revenue = new Dictionary<string, decimal>(
                StringComparer.Ordinal);
            var cost = new Dictionary<string, decimal>(
                StringComparer.Ordinal);
            foreach (var entry in _ledger.Entries)
            {
                if (entry.Date < from || entry.Date > to) continue;
                foreach (var line in entry.Lines)
                {
                    string? project =
                        line.EffectiveDimensions.ProjectRef;
                    if (string.IsNullOrWhiteSpace(project)) continue;
                    project = project.Trim();
                    var account = Chart.Find(line.AccountCode);
                    if (account is null) continue;
                    if (account.Type == GlAccountType.Revenue)
                        revenue[project] =
                            revenue.GetValueOrDefault(project)
                            + line.Credit - line.Debit;
                    else if (line.AccountCode
                        is "5104" or "5105" or "5108")
                        cost[project] =
                            cost.GetValueOrDefault(project)
                            + line.Debit - line.Credit;
                }
            }
            return revenue.Keys.Union(cost.Keys)
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p =>
                {
                    decimal rev = revenue.GetValueOrDefault(p);
                    decimal cst = cost.GetValueOrDefault(p);
                    return new ProjectProfitabilityLine(
                        p, rev, cst, rev - cst);
                })
                .ToList();
        }

        /// <summary>
        /// أرصدة أطراف حساب رقابي ببُعد الطرف حتى تاريخ —
        /// أساس أعمار العملاء/الموردين من GL وحده؛ الصفري
        /// يُحذف من العرض لا من الدفتر.
        /// </summary>
        public IReadOnlyList<ControlPartyBalance> ControlBalances(
            string accountCode, DateOnly asOf)
        {
            var balances = new Dictionary<string, decimal>(
                StringComparer.Ordinal);
            foreach (var entry in _ledger.Entries)
            {
                if (entry.Date > asOf) continue;
                foreach (var line in entry.Lines)
                {
                    if (line.AccountCode != accountCode) continue;
                    var dims = line.EffectiveDimensions;
                    string? party = dims.ClientRef
                        ?? dims.SupplierRef ?? dims.EmployeeRef
                        ?? dims.PartnerRef ?? dims.AssociationRef;
                    if (string.IsNullOrWhiteSpace(party)) continue;
                    party = party.Trim();
                    balances[party] =
                        balances.GetValueOrDefault(party)
                        + line.Debit - line.Credit;
                }
            }
            return balances
                .Where(kv => kv.Value != 0m)
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new ControlPartyBalance(
                    accountCode, kv.Key, kv.Value))
                .ToList();
        }

        private static string Fingerprint(
            int year, int month,
            IReadOnlyList<ShadowMonthCloseLine> lines,
            decimal suspense)
        {
            var builder = new StringBuilder();
            builder.Append(year).Append('-')
                .Append(month.ToString("00",
                    CultureInfo.InvariantCulture));
            foreach (var line in lines)
                builder.Append('|').Append(line.AccountCode)
                    .Append(':').Append(line.ShadowBalance
                        .ToString("F2", CultureInfo.InvariantCulture))
                    .Append(':').Append(line.OperationalBalance
                        .ToString("F2", CultureInfo.InvariantCulture));
            builder.Append("|3107:").Append(suspense.ToString(
                "F2", CultureInfo.InvariantCulture));
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(builder.ToString()));
            return Convert.ToHexString(hash)[..16];
        }
    }
}
