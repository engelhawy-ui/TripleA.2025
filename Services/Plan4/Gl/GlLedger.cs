
namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// دفتر أستاذ عام في الذاكرة فوق شجرة حسابات واحدة — أساس
    /// نقي بلا تخزين. المسودة لا تدخل الدفتر؛ المرحّل نهائي ولا
    /// يُعدَّل ولا يُحذف، وتصحيحه الوحيد قيد عكسي مرحّل مرتبط به
    /// من الجهتين (<see cref="GlJournalEntry.ReversalOfEntryId"/>
    /// و<see cref="GlJournalEntry.ReversedByEntryId"/>) فيصفران
    /// معًا في الأرصدة مع بقاء أثر التدقيق كاملًا.
    /// اصطلاح الإشارة: الرصيد الموقّع موجب = مدين، سالب = دائن.
    /// </summary>
    public sealed class GlLedger
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, GlJournalEntry> _entries =
            new(StringComparer.Ordinal);
        private readonly List<GlJournalEntry> _order = new();

        public GlChartOfAccounts Chart { get; }

        public GlLedger(GlChartOfAccounts chart) =>
            Chart = chart ?? throw new ArgumentNullException(nameof(chart));

        /// <summary>كل القيود المرحّلة (بما فيها المعكوسة وعكوسها) بترتيب الترحيل.</summary>
        public IReadOnlyList<GlJournalEntry> Entries
        {
            get { lock (_gate) return _order.ToList(); }
        }

        public GlJournalEntry? Find(string? entryId)
        {
            lock (_gate)
                return entryId is not null &&
                       _entries.TryGetValue(entryId, out var entry)
                    ? entry
                    : null;
        }

        /// <summary>
        /// ترحيل مسودة بعد التحقق الكامل. رقم القيد فريد داخل
        /// الدفتر؛ إعادة ترحيل رقم قائم مرفوضة ولا تستبدل شيئًا.
        /// </summary>
        public bool TryPost(
            GlJournalEntry draft,
            out GlJournalEntry? posted,
            out IReadOnlyList<string> errors)
        {
            posted = null;
            if (draft is null)
            {
                errors = new[] { "لا يوجد قيد لترحيله." };
                return false;
            }

            var problems = new List<string>();
            if (draft.Status != GlEntryStatus.Draft)
                problems.Add($"القيد {draft.Id} ليس مسودة؛ المرحّل لا يُرحَّل ثانية.");
            if (draft.IsReversal)
                problems.Add(
                    $"القيد {draft.Id} عكسي؛ العكس يولّده الدفتر مرتبطًا بأصله ولا يُرحَّل من الخارج.");
            problems.AddRange(draft.Validate(Chart));

            lock (_gate)
            {
                if (!string.IsNullOrWhiteSpace(draft.Id) &&
                    _entries.ContainsKey(draft.Id))
                    problems.Add($"رقم القيد {draft.Id} مستخدم من قبل في الدفتر.");

                errors = problems;
                if (problems.Count > 0) return false;

                posted = draft.AsPosted();
                _entries[posted.Id] = posted;
                _order.Add(posted);
                return true;
            }
        }

        /// <summary>
        /// إعادة بناء دفتر من قيود محفوظة مرحّلة/معكوسة كما هي
        /// (لا إعادة ترحيل): المسودة ترفض، والرقم المكرر يرفض،
        /// وكل قيد يمر بتحقق النطاق الكامل، وروابط العكس يجب
        /// أن تكون متسقة من الجهتين. أي خطأ = لا دفتر إطلاقًا،
        /// فلا إقفال على دفتر نصف مستعاد.
        /// </summary>
        public static bool TryRestoreSaved(
            GlChartOfAccounts chart,
            IEnumerable<GlJournalEntry> savedEntries,
            out GlLedger? ledger,
            out IReadOnlyList<string> errors)
        {
            ledger = null;
            var problems = new List<string>();
            if (chart is null)
            {
                errors = new[] { "شجرة الحسابات غير موجودة." };
                return false;
            }
            var entries = (savedEntries
                ?? Enumerable.Empty<GlJournalEntry>()).ToList();
            var byId = new Dictionary<string, GlJournalEntry>(
                StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry is null)
                {
                    problems.Add("قيد محفوظ فارغ في الاستعادة.");
                    continue;
                }
                if (entry.Status == GlEntryStatus.Draft)
                    problems.Add(
                        $"القيد المحفوظ {entry.Id} مسودة؛ " +
                        "المسودات لا تدخل دفتر الإقفال.");
                if (!byId.TryAdd(entry.Id, entry))
                    problems.Add(
                        $"رقم القيد المحفوظ {entry.Id} مكرر.");
                problems.AddRange(entry.ValidateSaved(chart)
                    .Select(e => entry.Id + ": " + e));
            }
            foreach (var entry in entries.Where(e => e is not null))
            {
                if (entry.IsReversal)
                {
                    if (entry.ReversalOfEntryId is null
                        || !byId.TryGetValue(
                            entry.ReversalOfEntryId, out var original)
                        || original.ReversedByEntryId != entry.Id
                        || original.Status != GlEntryStatus.Reversed)
                        problems.Add(
                            $"رابط عكس القيد {entry.Id} غير متسق " +
                            "مع أصله المحفوظ.");
                }
                if (entry.Status == GlEntryStatus.Reversed
                    && (entry.ReversedByEntryId is null
                        || !byId.TryGetValue(
                            entry.ReversedByEntryId, out var reversal)
                        || !reversal.IsReversal
                        || reversal.ReversalOfEntryId != entry.Id))
                    problems.Add(
                        $"القيد المعكوس {entry.Id} بلا عكس محفوظ " +
                        "مرتبط به.");
            }
            errors = problems;
            if (problems.Count > 0) return false;
            var restored = new GlLedger(chart);
            foreach (var entry in entries
                         .OrderBy(e => e.Date)
                         .ThenBy(e => e.Id, StringComparer.Ordinal))
            {
                restored._entries[entry.Id] = entry;
                restored._order.Add(entry);
            }
            ledger = restored;
            return true;
        }

        /// <summary>
        /// عكس قيد مرحّل بقيد عكسي مرحّل مرتبط به: نفس الحسابات
        /// والأبعاد والمبالغ بجانبين متبادلين، وتاريخ لا يسبق
        /// الأصل، وسبب مصرّح. الأصل يصير «معكوسًا» ويشير إلى
        /// عكسه، والعكس يشير إلى أصله. لا عكس لمسودة أو لغير
        /// موجود أو لمعكوس سلفًا أو لقيد عكسي نفسه (تصحيح العكس
        /// الخاطئ بقيد جديد لا بعكس العكس).
        /// </summary>
        public bool TryReverse(
            string originalEntryId,
            string reversalEntryId,
            DateOnly reversalDate,
            string reason,
            out GlJournalEntry? reversal,
            out IReadOnlyList<string> errors)
        {
            reversal = null;
            var problems = new List<string>();

            if (string.IsNullOrWhiteSpace(reversalEntryId))
                problems.Add("القيد العكسي بلا رقم.");
            if (string.IsNullOrWhiteSpace(reason))
                problems.Add("عكس القيد يحتاج سببًا مصرّحًا.");

            lock (_gate)
            {
                GlJournalEntry? original = null;
                if (string.IsNullOrWhiteSpace(originalEntryId) ||
                    !_entries.TryGetValue(originalEntryId, out original))
                    problems.Add($"القيد الأصلي {originalEntryId} غير مرحّل في الدفتر.");
                else
                {
                    if (original.IsReversal)
                        problems.Add(
                            $"القيد {original.Id} عكسي أصلًا؛ لا يُعكس العكس ويُصحَّح بقيد جديد.");
                    if (original.Status == GlEntryStatus.Reversed)
                        problems.Add(
                            $"القيد {original.Id} معكوس سلفًا بالقيد {original.ReversedByEntryId}.");
                    if (reversalDate < original.Date)
                        problems.Add(
                            $"تاريخ العكس قبل تاريخ القيد الأصلي {original.Id}.");
                }

                if (!string.IsNullOrWhiteSpace(reversalEntryId) &&
                    _entries.ContainsKey(reversalEntryId))
                    problems.Add($"رقم القيد العكسي {reversalEntryId} مستخدم من قبل في الدفتر.");

                errors = problems;
                if (problems.Count > 0 || original is null) return false;

                reversal = GlJournalEntry.CreateReversal(
                    original, reversalEntryId, reversalDate, reason.Trim());

                // العكس مرآة أصل صالح فهو صالح بنفس القواعد؛
                // نتحقق دفاعيًا قبل إثبات أي تغيير.
                var reversalProblems = reversal.Validate(Chart);
                if (reversalProblems.Count > 0)
                {
                    errors = reversalProblems;
                    reversal = null;
                    return false;
                }

                var reversedOriginal = original.AsReversedBy(reversal.Id);
                _entries[original.Id] = reversedOriginal;
                var index = _order.FindIndex(e => e.Id == original.Id);
                if (index >= 0) _order[index] = reversedOriginal;

                _entries[reversal.Id] = reversal;
                _order.Add(reversal);
                return true;
            }
        }

        /// <summary>
        /// الرصيد الموقّع لحساب حتى تاريخ (موجب مدين، سالب دائن).
        /// الحساب التجميعي يجمع أحفاده؛ المسودات لا وجود لها هنا
        /// أصلًا، والأصل المعكوس وعكسه يدخلان معًا فيصفران.
        /// </summary>
        public decimal SignedBalance(string accountCode, DateOnly? asOf = null)
        {
            var account = Chart.Find(accountCode)
                ?? throw new ArgumentException(
                    $"الحساب {accountCode} غير موجود في الشجرة.", nameof(accountCode));

            var codes = new HashSet<string>(StringComparer.Ordinal) { account.Code };
            foreach (var descendant in Chart.DescendantsOf(account.Code))
                codes.Add(descendant.Code);

            lock (_gate)
                return _order
                    .Where(e => asOf is null || e.Date <= asOf.Value)
                    .SelectMany(e => e.Lines)
                    .Where(l => codes.Contains(l.AccountCode))
                    .Sum(l => l.Debit - l.Credit);
        }

        /// <summary>
        /// ميزان مراجعة حتى تاريخ: رصيد موقّع لكل حساب قابل
        /// للترحيل له حركة، ومجموعه يجب أن يكون صفرًا دائمًا
        /// لأن كل قيد مرحّل متوازن.
        /// </summary>
        public IReadOnlyDictionary<string, decimal> TrialBalance(
            DateOnly? asOf = null)
        {
            lock (_gate)
            {
                var balances = new Dictionary<string, decimal>(StringComparer.Ordinal);
                foreach (var entry in _order)
                {
                    if (asOf is not null && entry.Date > asOf.Value) continue;
                    foreach (var line in entry.Lines)
                    {
                        balances.TryGetValue(line.AccountCode, out var current);
                        balances[line.AccountCode] =
                            current + line.Debit - line.Credit;
                    }
                }
                return balances;
            }
        }
    }
}
