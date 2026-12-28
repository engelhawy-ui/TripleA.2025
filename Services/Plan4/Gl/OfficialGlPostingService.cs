using System.Globalization;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>نوع كتابة رسمية في سجل تدقيق الترحيل الرسمي.</summary>
    public enum OfficialWriteKind
    {
        Post,
        Reversal,
        OpeningCutover,
        ClosePeriod,
        ReopenPeriod
    }

    /// <summary>
    /// سطر تدقيق كتابة رسمية: الرقم الرسمي (إن وُجد)، القيد،
    /// الصانع والمعتمد المختلفان، والتاريخ. لا كتابة رسمية
    /// بلا سطر هنا، ولا سطر بلا كتابة ناجحة.
    /// </summary>
    public sealed record OfficialWriteAudit(
        OfficialWriteKind Kind,
        int? OfficialNumber,
        string? OfficialEntryId,
        string? DraftEntryId,
        DateOnly Date,
        string MakerRef,
        string ApproverRef,
        string? Note);

    /// <summary>
    /// خطة 4 — مهمتا 51/52: آلية الترحيل الرسمي نفسها،
    /// معطّلة افتراضيًا. الإنشاء بلا بوابات تفعيل مكتملة
    /// (<see cref="OfficialActivationGates.Disabled"/> ضمنيًا)
    /// يرفض كل كتابة ويعدّد البوابات الناقصة؛ ولا يوجد أي
    /// ربط ببدء التطبيق أو قاعدة حقيقية هنا — التفعيل قرار
    /// الباشمهندس بعد شهور ظلية وقطع موقّع وتوقيع القرارات
    /// ومراجعة سند ونسخة مجربة، وتمرير البوابات المكتملة
    /// لهذه الخدمة هو لحظة التفعيل لا قبلها.
    ///
    /// كل كتابة رسمية (ترحيل/عكس/قطع افتتاحي/إقفال فترة/
    /// إعادة فتحها) تمر بنفس الحراس معًا، لا حارسًا واحدًا
    /// بحسب المسار:
    /// - صانع ≠ معتمد، وكلاهما مصرّح به.
    /// - حارس فترة من حالة الخدمة نفسها لا من إقرار
    ///   المستدعي: تاريخ الكتابة في فترة مقفلة = رفض.
    /// - الترقيم بلا فجوات عند الترحيل لا عند المسودة:
    ///   الرقم الرسمي JE-yyyy-NNNNNN يُسند لحظة نجاح
    ///   الترحيل داخل سنته، والمحاولة الفاشلة لا تحرق
    ///   رقمًا، وأي فجوة/تكرار مكتشف في التسلسل يوقف
    ///   الترحيل الجديد حتى يُفسَّر.
    /// - المرحّل لا يُعدَّل ولا يُحذف (TryEdit/TryDelete
    ///   يرفضان دائمًا)، وتصحيحه عكس مرتبط يولّده الدفتر
    ///   برقم رسمي جديد، والعكس نفسه لا يُعكس ولا يُعكس
    ///   الأصل مرتين.
    /// - القطع الافتتاحي يُرحَّل مجموعة واحدة ذرّيًا
    ///   (الكل أو لا شيء) بأرقام متتالية، وإعادة تقديم
    ///   نفس البصمة بلا أثر ولا أرقام جديدة، وبصمة مختلفة
    ///   لنفس تاريخ القطع مرفوضة.
    /// الحالة ذاكرية قصدًا في هذه الموجة: الحفظ الدائم
    /// الرسمي (رقم/صانع/معتمد أعمدةً) يحتاج هجرة بقرار
    /// وبناء ويندوز، ولا يُدّعى هنا.
    /// </summary>
    public sealed class OfficialGlPostingService
    {
        private readonly object _gate = new();
        private readonly GlLedger _ledger;
        private readonly OfficialActivationGates _activation;
        private readonly HashSet<(int Year, int Month)> _closedPeriods;
        private readonly List<OfficialWriteAudit> _audit = new();
        private readonly Dictionary<string, string> _officialIdByDraftId =
            new(StringComparer.Ordinal);
        private string? _cutoverFingerprint;
        private IReadOnlyList<string> _cutoverOfficialIds =
            Array.Empty<string>();

        /// <summary>إنشاء معطّل افتراضيًا: كل كتابة مرفوضة.</summary>
        public OfficialGlPostingService(GlChartOfAccounts chart)
            : this(chart, OfficialActivationGates.Disabled, null)
        {
        }

        public OfficialGlPostingService(
            GlChartOfAccounts chart,
            OfficialActivationGates activation,
            IEnumerable<(int Year, int Month)>? closedPeriods)
        {
            if (chart is null)
                throw new ArgumentNullException(nameof(chart));
            _ledger = new GlLedger(chart);
            _activation = activation
                ?? OfficialActivationGates.Disabled;
            _closedPeriods = new HashSet<(int, int)>(
                (closedPeriods
                    ?? Enumerable.Empty<(int, int)>())
                .Where(p => p.Month is >= 1 and <= 12));
        }

        public bool IsOfficiallyEnabled => _activation.CanActivate;

        public IReadOnlyList<string> MissingActivationGates =>
            _activation.Missing;

        public IReadOnlyList<GlJournalEntry> Entries => _ledger.Entries;

        public IReadOnlyList<OfficialWriteAudit> Audit
        {
            get { lock (_gate) return _audit.ToList(); }
        }

        public IReadOnlyList<(int Year, int Month)> ClosedPeriods
        {
            get
            {
                lock (_gate)
                    return _closedPeriods
                        .OrderBy(p => p.Year).ThenBy(p => p.Month)
                        .ToList();
            }
        }

        public GlJournalEntry? Find(string? officialEntryId) =>
            _ledger.Find(officialEntryId);

        public IReadOnlyDictionary<string, decimal> TrialBalance(
            DateOnly? asOf = null) => _ledger.TrialBalance(asOf);

        public static string OfficialEntryId(int year, int number) =>
            "JE-" + year.ToString("0000", CultureInfo.InvariantCulture)
            + "-" + number.ToString("000000",
                CultureInfo.InvariantCulture);

        /// <summary>
        /// ترحيل رسمي لمسودة: الرقم الرسمي يُسند هنا لا قبل،
        /// والمسودة نفسها لا تُرحَّل مرتين ولا تحرق رقمًا
        /// عند الفشل.
        /// </summary>
        public bool TryPostOfficial(
            GlJournalEntry draft,
            string? makerRef,
            string? approverRef,
            out GlJournalEntry? posted,
            out int? officialNumber,
            out IReadOnlyList<string> errors)
        {
            posted = null;
            officialNumber = null;
            lock (_gate)
            {
                var problems = CommonWriteGuards(
                    makerRef, approverRef);
                if (draft is null)
                {
                    problems.Add("لا قيد للترحيل الرسمي.");
                    errors = problems;
                    return false;
                }
                if (draft.Status != GlEntryStatus.Draft)
                    problems.Add(
                        $"القيد {draft.Id} ليس مسودة؛ المرحّل " +
                        "لا يُرحَّل ثانية.");
                if (draft.IsReversal)
                    problems.Add(
                        "قيد عكسي لا يُرحَّل من الخارج؛ العكس " +
                        "يولّده الدفتر مرتبطًا بأصله ولا يُعكس.");
                if (!string.IsNullOrWhiteSpace(draft.Id)
                    && _officialIdByDraftId.TryGetValue(
                        draft.Id, out var alreadyId))
                    problems.Add(
                        $"المسودة {draft.Id} رُحّلت رسميًا سلفًا " +
                        $"بالقيد {alreadyId}؛ لا ترحيل ثانٍ ولا " +
                        "رقم جديد.");
                problems.AddRange(PeriodGuard(draft.Date));
                problems.AddRange(draft.Validate(_ledger.Chart));
                if (!TryNextNumber(
                        draft.Date.Year, out int next,
                        out string? numberError))
                    problems.Add(numberError!);
                else if (_ledger.Find(OfficialEntryId(
                        draft.Date.Year, next)) is not null)
                    problems.Add(
                        "الرقم الرسمي التالي مستخدم في الدفتر؛ " +
                        "تسلسل مختل يوقف الترحيل.");
                errors = problems;
                if (problems.Count > 0) return false;

                string officialId = OfficialEntryId(
                    draft.Date.Year, next);
                var officialDraft = draft.Source
                        == GlEntrySource.Manual
                    ? GlJournalEntry.CreateManual(
                        officialId, draft.Date, draft.Description,
                        draft.Lines)
                    : GlJournalEntry.CreateFromSubledger(
                        officialId, draft.Date, draft.Description,
                        draft.SourceModule,
                        draft.SourceDocumentRef ?? draft.Id,
                        draft.Lines);
                if (!_ledger.TryPost(
                        officialDraft, out posted, out var postErrors))
                {
                    // لا رقم يُحرق: الرقم لا يدخل التدقيق إلا
                    // بعد نجاح الترحيل فعلًا.
                    errors = postErrors;
                    posted = null;
                    return false;
                }
                officialNumber = next;
                _officialIdByDraftId[draft.Id] = officialId;
                _audit.Add(new OfficialWriteAudit(
                    OfficialWriteKind.Post, next, officialId,
                    draft.Id, draft.Date,
                    makerRef!.Trim(), approverRef!.Trim(), null));
                errors = Array.Empty<string>();
                return true;
            }
        }

        /// <summary>
        /// عكس رسمي مرتبط: رقم رسمي جديد في سنة العكس،
        /// فترة تاريخ العكس مفتوحة، الأصل مرحّل غير عكسي
        /// وغير معكوس سلفًا، وسبب مصرّح.
        /// </summary>
        public bool TryReverseOfficial(
            string? originalOfficialEntryId,
            DateOnly reversalDate,
            string? reason,
            string? makerRef,
            string? approverRef,
            out GlJournalEntry? reversal,
            out int? officialNumber,
            out IReadOnlyList<string> errors)
        {
            reversal = null;
            officialNumber = null;
            lock (_gate)
            {
                var problems = CommonWriteGuards(
                    makerRef, approverRef);
                if (string.IsNullOrWhiteSpace(reason))
                    problems.Add("عكس القيد يحتاج سببًا مصرّحًا.");
                problems.AddRange(PeriodGuard(reversalDate));
                var original = _ledger.Find(
                    originalOfficialEntryId?.Trim());
                if (original is null)
                    problems.Add(
                        $"القيد الأصلي {originalOfficialEntryId} " +
                        "غير مرحّل رسميًا في الدفتر.");
                else
                {
                    if (original.IsReversal)
                        problems.Add(
                            $"القيد {original.Id} عكسي أصلًا؛ " +
                            "لا يُعكس العكس ويُصحَّح بقيد جديد.");
                    if (original.Status == GlEntryStatus.Reversed)
                        problems.Add(
                            $"القيد {original.Id} معكوس سلفًا " +
                            $"بالقيد {original.ReversedByEntryId}.");
                    if (reversalDate < original.Date)
                        problems.Add(
                            "تاريخ العكس قبل تاريخ القيد الأصلي " +
                            original.Id + ".");
                }
                if (!TryNextNumber(
                        reversalDate.Year, out int next,
                        out string? numberError))
                    problems.Add(numberError!);
                else if (_ledger.Find(OfficialEntryId(
                        reversalDate.Year, next)) is not null)
                    problems.Add(
                        "الرقم الرسمي التالي مستخدم في الدفتر؛ " +
                        "تسلسل مختل يوقف الترحيل.");
                errors = problems;
                if (problems.Count > 0 || original is null)
                    return false;

                string officialId = OfficialEntryId(
                    reversalDate.Year, next);
                if (!_ledger.TryReverse(
                        original.Id, officialId, reversalDate,
                        reason!.Trim(), out reversal,
                        out var reverseErrors))
                {
                    errors = reverseErrors;
                    reversal = null;
                    return false;
                }
                officialNumber = next;
                _audit.Add(new OfficialWriteAudit(
                    OfficialWriteKind.Reversal, next, officialId,
                    original.Id, reversalDate,
                    makerRef!.Trim(), approverRef!.Trim(),
                    reason.Trim()));
                errors = Array.Empty<string>();
                return true;
            }
        }

        /// <summary>
        /// ترحيل القطع الافتتاحي مجموعة ذرّية بأرقام رسمية
        /// متتالية: تحقق كامل قبل أي ترحيل فلا مجموعة نصف
        /// مرحّلة بوسيط غير صفري، وإعادة نفس البصمة بلا أثر.
        /// </summary>
        public bool TryPostOpeningCutover(
            OpeningCutoverResult cutover,
            string? makerRef,
            string? approverRef,
            out IReadOnlyList<GlJournalEntry> posted,
            out IReadOnlyList<string> errors)
        {
            posted = Array.Empty<GlJournalEntry>();
            lock (_gate)
            {
                var problems = CommonWriteGuards(
                    makerRef, approverRef);
                if (cutover is null || !cutover.Success)
                {
                    problems.Add(
                        "قطع افتتاحي غير ناجح البناء لا يُرحَّل: "
                        + (cutover is null
                            ? "غير موجود"
                            : string.Join("؛ ", cutover.Errors)));
                    errors = problems;
                    return false;
                }
                if (cutover.SuspenseAfter != 0m)
                    problems.Add(
                        "وسيط القطع بعد البناء " +
                        cutover.SuspenseAfter +
                        " لا صفر؛ لا ترحيل لقطع غير مكتمل.");
                if (_cutoverFingerprint is not null)
                {
                    if (_cutoverFingerprint == cutover.Fingerprint
                        && problems.Count == 0)
                    {
                        // إعادة تقديم نفس القطع الموقّع: بلا
                        // أثر ولا أرقام جديدة.
                        posted = _cutoverOfficialIds
                            .Select(id => _ledger.Find(id)!)
                            .ToList();
                        errors = Array.Empty<string>();
                        return true;
                    }
                    problems.Add(
                        "قطع افتتاحي آخر رُحّل رسميًا سلفًا " +
                        "ببصمة مختلفة؛ لا قطع ثانٍ.");
                }

                var entries = cutover.Entries;
                if (entries.Count == 0)
                    problems.Add("القطع بلا قيود.");
                var dates = entries.Select(e => e.Date)
                    .Distinct().ToList();
                if (dates.Count > 1)
                    problems.Add(
                        "قيود القطع بتواريخ مختلفة؛ القطع " +
                        "بتاريخ واحد.");
                foreach (var entry in entries)
                {
                    if (entry.Status != GlEntryStatus.Draft
                        || entry.IsReversal)
                        problems.Add(
                            $"قيد القطع {entry.Id} ليس مسودة " +
                            "عادية.");
                    if (_ledger.Find(entry.Id) is not null
                        || _officialIdByDraftId.ContainsKey(
                            entry.Id))
                        problems.Add(
                            $"قيد القطع {entry.Id} موجود سلفًا؛ " +
                            "مجموعة نصف مرحّلة لا تُستكمل صامتًا.");
                    problems.AddRange(
                        entry.Validate(_ledger.Chart));
                }
                if (dates.Count == 1)
                    problems.AddRange(PeriodGuard(dates[0]));
                // الوسيط عبر المجموعة كما ستُرحَّل فعلًا.
                decimal suspense = entries
                    .SelectMany(e => e.Lines)
                    .Where(l => l.AccountCode
                        == OpeningCutover.SuspenseAccount)
                    .Sum(l => l.Debit - l.Credit);
                if (suspense != 0m)
                    problems.Add(
                        "مجموع أسطر وسيط القطع " + suspense +
                        " لا صفر.");
                int year = dates.Count == 1
                    ? dates[0].Year : 0;
                int next = 0;
                if (year > 0 && !TryNextNumber(
                        year, out next, out string? numberError))
                    problems.Add(numberError!);
                else if (year > 0)
                    for (int i = 0; i < entries.Count; i++)
                        if (_ledger.Find(OfficialEntryId(
                                year, next + i)) is not null)
                            problems.Add(
                                "رقم رسمي من أرقام القطع مستخدم " +
                                "في الدفتر؛ تسلسل مختل يوقف القطع.");
                errors = problems;
                if (problems.Count > 0) return false;

                // كل الفحوص نجحت؛ الترحيل الآن لا يفشل إلا
                // بخلل داخلي، وعندها لا رقم يدخل التدقيق.
                var result = new List<GlJournalEntry>();
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    string officialId = OfficialEntryId(
                        year, next + i);
                    var officialDraft = entry.Source
                            == GlEntrySource.Manual
                        ? GlJournalEntry.CreateManual(
                            officialId, entry.Date,
                            entry.Description, entry.Lines)
                        : GlJournalEntry.CreateFromSubledger(
                            officialId, entry.Date,
                            entry.Description, entry.SourceModule,
                            entry.SourceDocumentRef ?? entry.Id,
                            entry.Lines);
                    if (!_ledger.TryPost(
                            officialDraft, out var one,
                            out var postErrors))
                    {
                        errors = postErrors;
                        posted = result;
                        return false;
                    }
                    result.Add(one!);
                    _officialIdByDraftId[entry.Id] = officialId;
                    _audit.Add(new OfficialWriteAudit(
                        OfficialWriteKind.OpeningCutover,
                        next + i, officialId, entry.Id,
                        entry.Date, makerRef!.Trim(),
                        approverRef!.Trim(),
                        "بصمة القطع " + cutover.Fingerprint));
                }
                _cutoverFingerprint = cutover.Fingerprint;
                _cutoverOfficialIds = result
                    .Select(e => e.Id).ToList();
                posted = result;
                errors = Array.Empty<string>();
                return true;
            }
        }

        /// <summary>إقفال فترة رسميًا بصانع ≠ معتمد.</summary>
        public bool TryClosePeriod(
            int year, int month,
            string? makerRef, string? approverRef,
            out IReadOnlyList<string> errors)
        {
            lock (_gate)
            {
                var problems = CommonWriteGuards(
                    makerRef, approverRef);
                if (month is < 1 or > 12 || year < 1)
                    problems.Add(
                        $"فترة غير صالحة: {year}-{month}.");
                else if (_closedPeriods.Contains((year, month)))
                    problems.Add(
                        $"الفترة {year:0000}-{month:00} مقفلة " +
                        "سلفًا.");
                errors = problems;
                if (problems.Count > 0) return false;
                _closedPeriods.Add((year, month));
                _audit.Add(new OfficialWriteAudit(
                    OfficialWriteKind.ClosePeriod, null, null,
                    null, new DateOnly(year, month, 1),
                    makerRef!.Trim(), approverRef!.Trim(), null));
                errors = Array.Empty<string>();
                return true;
            }
        }

        /// <summary>
        /// إعادة فتح فترة مقفلة: سبب مصرّح وصانع ≠ معتمد،
        /// فلا فتح صامت لفترة أُقفلت.
        /// </summary>
        public bool TryReopenPeriod(
            int year, int month, string? reason,
            string? makerRef, string? approverRef,
            out IReadOnlyList<string> errors)
        {
            lock (_gate)
            {
                var problems = CommonWriteGuards(
                    makerRef, approverRef);
                if (string.IsNullOrWhiteSpace(reason))
                    problems.Add(
                        "إعادة فتح فترة مقفلة تحتاج سببًا مصرّحًا.");
                if (month is < 1 or > 12 || year < 1)
                    problems.Add(
                        $"فترة غير صالحة: {year}-{month}.");
                else if (!_closedPeriods.Contains((year, month)))
                    problems.Add(
                        $"الفترة {year:0000}-{month:00} غير " +
                        "مقفلة؛ لا إعادة فتح لها.");
                errors = problems;
                if (problems.Count > 0) return false;
                _closedPeriods.Remove((year, month));
                _audit.Add(new OfficialWriteAudit(
                    OfficialWriteKind.ReopenPeriod, null, null,
                    null, new DateOnly(year, month, 1),
                    makerRef!.Trim(), approverRef!.Trim(),
                    reason!.Trim()));
                errors = Array.Empty<string>();
                return true;
            }
        }

        /// <summary>المرحّل رسميًا لا يُعدَّل أبدًا؛ تصحيحه عكس.</summary>
        public bool TryEditOfficial(
            string? officialEntryId,
            out IReadOnlyList<string> errors)
        {
            var entry = _ledger.Find(officialEntryId?.Trim());
            errors = new[]
            {
                entry is null
                    ? $"القيد {officialEntryId} غير مرحّل رسميًا."
                    : $"القيد {entry.Id} مرحّل رسمي نهائي " +
                      "لا يُعدَّل؛ تصحيحه قيد عكسي مرتبط به."
            };
            return false;
        }

        /// <summary>المرحّل رسميًا لا يُحذف أبدًا؛ تصحيحه عكس.</summary>
        public bool TryDeleteOfficial(
            string? officialEntryId,
            out IReadOnlyList<string> errors)
        {
            var entry = _ledger.Find(officialEntryId?.Trim());
            errors = new[]
            {
                entry is null
                    ? $"القيد {officialEntryId} غير مرحّل رسميًا."
                    : $"القيد {entry.Id} مرحّل رسمي نهائي " +
                      "لا يُحذف؛ تصحيحه قيد عكسي مرتبط به."
            };
            return false;
        }

        private List<string> CommonWriteGuards(
            string? makerRef, string? approverRef)
        {
            var problems = new List<string>();
            if (!_activation.CanActivate)
                problems.Add(
                    "GL غير مفعّل رسميًا (معطّل افتراضيًا)؛ " +
                    "بوابات ناقصة: "
                    + string.Join("؛ ", _activation.Missing)
                    + ".");
            if (string.IsNullOrWhiteSpace(makerRef)
                || string.IsNullOrWhiteSpace(approverRef))
                problems.Add(
                    "صانع الكتابة الرسمية ومعتمدها يجب أن " +
                    "يُصرَّح بهما.");
            else if (string.Equals(
                    makerRef.Trim(), approverRef.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                problems.Add(
                    "صانع الكتابة الرسمية هو معتمدها؛ فصل " +
                    "الواجبات يمنعها.");
            return problems;
        }

        private IReadOnlyList<string> PeriodGuard(DateOnly date) =>
            _closedPeriods.Contains((date.Year, date.Month))
                ? new[]
                {
                    $"الفترة {date.Year:0000}-{date.Month:00} " +
                    "مقفلة؛ حارس الفترة يمنع كل كتابة رسمية " +
                    "بتاريخ فيها."
                }
                : Array.Empty<string>();

        /// <summary>
        /// الرقم التالي من سجل التدقيق نفسه: أرقام السنة
        /// يجب أن تكون 1..N متصلة، وإلا توقف الترحيل.
        /// </summary>
        private bool TryNextNumber(
            int year, out int next, out string? error)
        {
            var numbers = _audit
                .Where(a => a.OfficialNumber is not null
                    && a.Date.Year == year)
                .Select(a => a.OfficialNumber!.Value);
            return OfficialActivationGate.TryNextGaplessNumber(
                numbers, out next, out error);
        }
    }
}
