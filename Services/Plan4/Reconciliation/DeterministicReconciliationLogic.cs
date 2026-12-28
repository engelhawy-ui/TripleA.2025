using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Reconciliation
{
    /// <summary>
    /// مطابقة بنك وخزينة وعهد حتمية نقية (decimal وBCL فقط):
    /// كل زوج مرشح داخل النطاق الواحد يُرتَّب بدرجة ثابتة
    /// (حسم يدوي، ثم مرجع+مبلغ+تاريخ، ثم مرجع+مبلغ داخل سماح
    /// التاريخ، ثم مبلغ+تاريخ، ثم مبلغ داخل السماح — والأخيرتان
    /// بلا مرجع متعارض) ثم بفرق التاريخ ثم بالتاريخ والمعرّف،
    /// ويُسند جشعًا بهذا الترتيب. النتيجة إذن نفسها مهما كان
    /// ترتيب الإدخال. مرجعان مختلفان لا يتطابقان بالمبلغ وحده
    /// أبدًا، والتعادل التام يُوسم غامضًا ببدائله ولا يُخفى.
    /// لا قراءة قاعدة ولا تعديل بيانات؛ التجميع خطوة ربط لاحقة.
    /// </summary>
    public static class DeterministicReconciliationLogic
    {
        /// <summary>
        /// توحيد مرجع للمقارنة: أرقام عربية إلى لاتينية، بلا
        /// مسافات أو شرطات أو شرطات مائلة، حروف كبيرة، وتوحيد
        /// صور الألف والتاء المربوطة والألف المقصورة.
        /// </summary>
        public static string NormalizeReference(string? reference)
        {
            if (string.IsNullOrWhiteSpace(reference)) return string.Empty;
            var builder = new StringBuilder(reference.Length);
            foreach (char raw in reference.Trim())
            {
                char c = raw switch
                {
                    >= '\u0660' and <= '\u0669' => (char)('0' + (raw - '\u0660')),
                    >= '\u06F0' and <= '\u06F9' => (char)('0' + (raw - '\u06F0')),
                    'إ' or 'أ' or 'آ' => 'ا',
                    'ة' => 'ه',
                    'ى' => 'ي',
                    _ => raw
                };
                if (c is ' ' or '\t' or '-' or '_' or '/' or '#') continue;
                builder.Append(char.ToUpperInvariant(c));
            }
            return builder.ToString();
        }

        /// <summary>
        /// تسوية عدة نطاقات معًا (بنك وخزينة وعهد) مع عزل صارم
        /// بينها، وترتيب النتائج حتمي بالنوع ثم المعرّف.
        /// </summary>
        public static IReadOnlyList<ScopeReconciliationResult> ReconcileAll(
            IReadOnlyList<ScopeReconciliationRequest> requests,
            ReconciliationOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(requests);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ScopeReconciliationRequest request in requests)
            {
                ArgumentNullException.ThrowIfNull(request);
                ReconciliationScope scope = NormalizeScope(request.Scope);
                string key = $"{(int)scope.Kind}|{scope.ScopeId}";
                if (!seen.Add(key))
                    throw new ArgumentException(
                        $"طلب تسوية مكرر للنطاق {scope.LabelArabic}.",
                        nameof(requests));
            }

            return requests
                .Select(r => Reconcile(r, options))
                .OrderBy(r => (int)r.Scope.Kind)
                .ThenBy(r => r.Scope.ScopeId, StringComparer.Ordinal)
                .ToList();
        }

        public static ScopeReconciliationResult Reconcile(
            ScopeReconciliationRequest request,
            ReconciliationOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(request);
            options ??= new ReconciliationOptions();
            ValidateOptions(options);
            ReconciliationScope scope = NormalizeScope(request.Scope);
            if (request.PeriodFrom > request.PeriodTo)
                throw new ArgumentException(
                    "بداية فترة التسوية بعد نهايتها.", nameof(request));
            ArgumentNullException.ThrowIfNull(request.LedgerEntries);
            ArgumentNullException.ThrowIfNull(request.ExternalEntries);
            ValidateBalance(request.OpeningBalance, "رصيد الافتتاح");
            ValidateBalance(request.DeclaredClosingBalance, "رصيد الإقفال المعلن");

            List<ReconciliationEntry> ledgerAll =
                NormalizeEntries(request.LedgerEntries, "الدفتر");
            List<ReconciliationEntry> externalAll =
                NormalizeEntries(request.ExternalEntries, "الدليل");

            bool InPeriod(ReconciliationEntry e) =>
                e.Date >= request.PeriodFrom && e.Date <= request.PeriodTo;
            List<ReconciliationEntry> ledger = ledgerAll.Where(InPeriod).ToList();
            List<ReconciliationEntry> external = externalAll.Where(InPeriod).ToList();

            int tolerance = options.ToleranceFor(scope.Kind);
            var usedExternal = new HashSet<string>(StringComparer.Ordinal);
            var usedLedger = new HashSet<string>(StringComparer.Ordinal);
            var matches = new List<ReconciliationMatch>();

            ApplyManualPairs(request, external, ledger,
                usedExternal, usedLedger, matches);

            // مرشحون آليون مجمّعون بالمبلغ أولًا حتى لا تكون
            // المقارنة حاصل ضرب كاملًا بلا داعٍ.
            var ledgerByAmount = new Dictionary<decimal, List<ReconciliationEntry>>();
            foreach (ReconciliationEntry entry in ledger)
            {
                if (usedLedger.Contains(entry.Id)) continue;
                if (!ledgerByAmount.TryGetValue(entry.SignedAmount, out var list))
                    ledgerByAmount[entry.SignedAmount] =
                        list = new List<ReconciliationEntry>();
                list.Add(entry);
            }

            var candidates = new List<Candidate>();
            foreach (ReconciliationEntry ext in external)
            {
                if (usedExternal.Contains(ext.Id)) continue;
                if (!ledgerByAmount.TryGetValue(ext.SignedAmount, out var sameAmount))
                    continue;
                foreach (ReconciliationEntry led in sameAmount)
                {
                    int dateDiff = Math.Abs(ext.Date.DayNumber - led.Date.DayNumber);
                    string extRef = NormalizeReference(ext.Reference);
                    string ledRef = NormalizeReference(led.Reference);
                    bool bothRefs = extRef.Length > 0 && ledRef.Length > 0;
                    bool refsEqual = bothRefs && extRef == ledRef;

                    ReconciliationMatchTier? tier =
                        refsEqual && dateDiff == 0
                            ? ReconciliationMatchTier.ReferenceAmountDate :
                        refsEqual && dateDiff <= tolerance
                            ? ReconciliationMatchTier.ReferenceAmountWithinTolerance :
                        !bothRefs && dateDiff == 0
                            ? ReconciliationMatchTier.AmountDateNoConflictingReference :
                        !bothRefs && dateDiff <= tolerance
                            ? ReconciliationMatchTier
                                .AmountWithinToleranceNoConflictingReference :
                        null;
                    if (tier.HasValue)
                        candidates.Add(new Candidate(ext, led, tier.Value, dateDiff));
                }
            }

            var ordered = candidates
                .OrderBy(c => (int)c.Tier)
                .ThenBy(c => c.DateDiff)
                .ThenBy(c => c.External.Date)
                .ThenBy(c => c.External.Id, StringComparer.Ordinal)
                .ThenBy(c => c.Ledger.Date)
                .ThenBy(c => c.Ledger.Id, StringComparer.Ordinal)
                .ToList();

            foreach (Candidate candidate in ordered)
            {
                if (usedExternal.Contains(candidate.External.Id)
                    || usedLedger.Contains(candidate.Ledger.Id))
                    continue;
                usedExternal.Add(candidate.External.Id);
                usedLedger.Add(candidate.Ledger.Id);

                // غموض: مرشح آخر متعادل تمامًا (درجة وفرق تاريخ)
                // يشارك أيًا من الطرفين — البديل كان ممكنًا بنفس القوة.
                var alternativeLedgerIds = new SortedSet<string>(StringComparer.Ordinal);
                var alternativeExternalIds = new SortedSet<string>(StringComparer.Ordinal);
                foreach (Candidate other in candidates)
                {
                    if (ReferenceEquals(other, candidate)
                        || other.Tier != candidate.Tier
                        || other.DateDiff != candidate.DateDiff)
                        continue;
                    if (other.External.Id == candidate.External.Id)
                        alternativeLedgerIds.Add(other.Ledger.Id);
                    if (other.Ledger.Id == candidate.Ledger.Id)
                        alternativeExternalIds.Add(other.External.Id);
                }

                matches.Add(new ReconciliationMatch(
                    candidate.External, candidate.Ledger, candidate.Tier,
                    candidate.DateDiff, IsManual: false,
                    IsAmbiguous: alternativeLedgerIds.Count > 0
                                 || alternativeExternalIds.Count > 0,
                    alternativeExternalIds.ToList(),
                    alternativeLedgerIds.ToList(),
                    ReasonFor(candidate.Tier)));
            }

            var manualExternalIds = new HashSet<string>(
                matches.Where(m => m.IsManual).Select(m => m.External.Id),
                StringComparer.Ordinal);
            var manualLedgerIds = new HashSet<string>(
                matches.Where(m => m.IsManual).Select(m => m.Ledger.Id),
                StringComparer.Ordinal);

            List<UnmatchedReconciliationEntry> unmatchedExternal = externalAll
                .Where(e => !usedExternal.Contains(e.Id))
                .Select(e => ClassifyUnmatched(
                    e, ledger, InPeriod(e), tolerance, manualLedgerIds))
                .OrderBy(u => u.Entry.Date)
                .ThenBy(u => u.Entry.Id, StringComparer.Ordinal)
                .ToList();
            List<UnmatchedReconciliationEntry> unmatchedLedger = ledgerAll
                .Where(e => !usedLedger.Contains(e.Id))
                .Select(e => ClassifyUnmatched(
                    e, external, InPeriod(e), tolerance, manualExternalIds))
                .OrderBy(u => u.Entry.Date)
                .ThenBy(u => u.Entry.Id, StringComparer.Ordinal)
                .ToList();

            decimal externalTotal = external.Sum(e => e.SignedAmount);
            decimal ledgerTotal = ledger.Sum(e => e.SignedAmount);
            decimal? expectedClosing = request.OpeningBalance.HasValue
                ? request.OpeningBalance.Value + externalTotal
                : null;
            decimal? closingVariance =
                expectedClosing.HasValue && request.DeclaredClosingBalance.HasValue
                    ? request.DeclaredClosingBalance.Value - expectedClosing.Value
                    : null;

            return new ScopeReconciliationResult(
                scope, request.PeriodFrom, request.PeriodTo,
                request.ExternalEvidencePresent,
                request.EmptyPeriodConfirmed,
                matches
                    .OrderBy(m => m.External.Date)
                    .ThenBy(m => m.External.Id, StringComparer.Ordinal)
                    .ThenBy(m => m.Ledger.Id, StringComparer.Ordinal)
                    .ToList(),
                unmatchedExternal, unmatchedLedger,
                externalTotal, ledgerTotal, externalTotal - ledgerTotal,
                request.OpeningBalance, request.DeclaredClosingBalance,
                expectedClosing, closingVariance);
        }

        private static void ApplyManualPairs(
            ScopeReconciliationRequest request,
            List<ReconciliationEntry> external,
            List<ReconciliationEntry> ledger,
            HashSet<string> usedExternal,
            HashSet<string> usedLedger,
            List<ReconciliationMatch> matches)
        {
            if (request.ManualPairs == null) return;
            var externalById = external.ToDictionary(
                e => e.Id, StringComparer.Ordinal);
            var ledgerById = ledger.ToDictionary(
                e => e.Id, StringComparer.Ordinal);

            foreach (ManualReconciliationPair pair in request.ManualPairs)
            {
                ArgumentNullException.ThrowIfNull(pair);
                string externalId = (pair.ExternalEntryId ?? string.Empty).Trim();
                string ledgerId = (pair.LedgerEntryId ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(pair.ResolvedBy)
                    || string.IsNullOrWhiteSpace(pair.Reason))
                    throw new ArgumentException(
                        "الحسم اليدوي يتطلب حاسمًا معروفًا وسببًا مكتوبًا.",
                        nameof(request));
                if (!externalById.TryGetValue(externalId, out var ext)
                    || !ledgerById.TryGetValue(ledgerId, out var led))
                    throw new ArgumentException(
                        $"حسم يدوي يشير لحركة غير موجودة داخل الفترة " +
                        $"({externalId} / {ledgerId}).",
                        nameof(request));
                if (!usedExternal.Add(externalId) || !usedLedger.Add(ledgerId))
                    throw new ArgumentException(
                        "حركة مكررة في الحسم اليدوي — كل حركة تُحسم مرة واحدة.",
                        nameof(request));
                if (ext.SignedAmount != led.SignedAmount)
                    throw new ArgumentException(
                        $"حسم يدوي بمبلغين مختلفين ({externalId} / {ledgerId}) " +
                        "ممنوع — فرق المبلغ يُسجَّل قيدًا لا يُخفى بالحسم.",
                        nameof(request));
                string extRef = NormalizeReference(ext.Reference);
                string ledRef = NormalizeReference(led.Reference);
                if (extRef.Length > 0 && ledRef.Length > 0 && extRef != ledRef)
                    throw new ArgumentException(
                        $"حسم يدوي بمرجعين متعارضين ({externalId} / {ledgerId}) ممنوع.",
                        nameof(request));

                matches.Add(new ReconciliationMatch(
                    ext, led, ReconciliationMatchTier.Manual,
                    Math.Abs(ext.Date.DayNumber - led.Date.DayNumber),
                    IsManual: true, IsAmbiguous: false,
                    Array.Empty<string>(), Array.Empty<string>(),
                    $"حسم يدوي بواسطة {pair.ResolvedBy.Trim()}: {pair.Reason.Trim()}"));
            }
        }

        private static UnmatchedReconciliationEntry ClassifyUnmatched(
            ReconciliationEntry entry,
            List<ReconciliationEntry> oppositeInPeriod,
            bool inPeriod,
            int tolerance,
            HashSet<string> manualOppositeIds)
        {
            if (!inPeriod)
                return new UnmatchedReconciliationEntry(
                    entry, UnmatchedReason.OutOfPeriod,
                    "حركة خارج فترة التسوية — أعد تجميع النطاق بفترة صحيحة.");

            bool anySameAmount = false;
            bool anyConflictingReference = false;
            bool anyOutsideTolerance = false;
            bool anyConsumedCandidate = false;
            string entryRef = NormalizeReference(entry.Reference);

            foreach (ReconciliationEntry other in oppositeInPeriod)
            {
                if (other.SignedAmount != entry.SignedAmount) continue;
                anySameAmount = true;
                string otherRef = NormalizeReference(other.Reference);
                bool conflicting = entryRef.Length > 0 && otherRef.Length > 0
                                   && entryRef != otherRef;
                if (conflicting)
                {
                    anyConflictingReference = true;
                    continue;
                }
                int dateDiff = Math.Abs(entry.Date.DayNumber - other.Date.DayNumber);
                if (dateDiff <= tolerance || manualOppositeIds.Contains(other.Id))
                    anyConsumedCandidate = true;
                else
                    anyOutsideTolerance = true;
            }

            if (anyConsumedCandidate)
                return new UnmatchedReconciliationEntry(
                    entry,
                    UnmatchedReason.CandidateConsumedByEqualOrBetterMatch,
                    "كان مرشحًا صالحًا لكن الطرف الآخر أُسند لمطابقة " +
                    "مساوية أو أقوى — راجع التكرار أو الحسم اليدوي.");
            if (anyOutsideTolerance)
                return new UnmatchedReconciliationEntry(
                    entry, UnmatchedReason.OutsideDateTolerance,
                    "يوجد مبلغ مساوٍ بلا تعارض مرجع لكن فرق التاريخ " +
                    "خارج السماح — تحقق من تاريخ الظهور أو احسم يدويًا بسبب.");
            if (anyConflictingReference)
                return new UnmatchedReconciliationEntry(
                    entry, UnmatchedReason.ConflictingReference,
                    "يوجد مبلغ مساوٍ بمرجع مختلف — لا مطابقة بالمبلغ وحده.");
            return new UnmatchedReconciliationEntry(
                entry, UnmatchedReason.NoMatchingAmount,
                anySameAmount
                    ? "لا مرشح صالح في الطرف الآخر."
                    : "لا حركة بنفس المبلغ في الطرف الآخر — سجّلها أو علّلها.");
        }

        internal static ReconciliationScope NormalizeScope(
            ReconciliationScope scope)
        {
            if (!Enum.IsDefined(scope.Kind))
                throw new ArgumentException(
                    "نطاق تسوية غير معروف.", nameof(scope));
            string scopeId = (scope.ScopeId ?? string.Empty).Trim();
            if (scopeId.Length == 0)
                throw new ArgumentException(
                    "معرّف نطاق التسوية فارغ — حدّد الحساب أو الخزينة أو صاحب العهدة.",
                    nameof(scope));
            return new ReconciliationScope(scope.Kind, scopeId);
        }

        private static List<ReconciliationEntry> NormalizeEntries(
            IReadOnlyList<ReconciliationEntry> entries, string sideName)
        {
            var normalized = new List<ReconciliationEntry>(entries.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ReconciliationEntry entry in entries)
            {
                ArgumentNullException.ThrowIfNull(entry);
                string id = (entry.Id ?? string.Empty).Trim();
                if (id.Length == 0)
                    throw new ArgumentException(
                        $"حركة {sideName} بلا معرّف — المطابقة الحتمية تحتاج معرّفًا.",
                        nameof(entries));
                if (!seen.Add(id))
                    throw new ArgumentException(
                        $"معرّف حركة {sideName} مكرر «{id}».", nameof(entries));
                if (entry.SignedAmount == 0m)
                    throw new ArgumentException(
                        $"حركة {sideName} «{id}» بمبلغ صفر — لا تُسوَّى حركة صفرية.",
                        nameof(entries));
                if (entry.SignedAmount != Math.Round(entry.SignedAmount, 2))
                    throw new ArgumentException(
                        $"حركة {sideName} «{id}» بها كسر قرش — " +
                        "صحّح المبلغ ولا يُقرَّب صامتًا.",
                        nameof(entries));
                normalized.Add(entry with
                {
                    Id = id,
                    Reference = string.IsNullOrWhiteSpace(entry.Reference)
                        ? null
                        : entry.Reference.Trim(),
                    Description = string.IsNullOrWhiteSpace(entry.Description)
                        ? null
                        : entry.Description.Trim()
                });
            }
            return normalized;
        }

        private static void ValidateBalance(decimal? balance, string name)
        {
            if (balance.HasValue && balance.Value != Math.Round(balance.Value, 2))
                throw new ArgumentException(
                    $"{name} به كسر قرش — صحّحه ولا يُقرَّب صامتًا.");
        }

        private static void ValidateOptions(ReconciliationOptions options)
        {
            foreach (int tolerance in new[]
                     {
                         options.BankDateToleranceDays,
                         options.TreasuryDateToleranceDays,
                         options.CustodyDateToleranceDays
                     })
            {
                if (tolerance is < 0 or > 31)
                    throw new ArgumentOutOfRangeException(
                        nameof(options), "سماح فرق التاريخ بين 0 و31 يومًا.");
            }
        }

        private static string ReasonFor(ReconciliationMatchTier tier) => tier switch
        {
            ReconciliationMatchTier.ReferenceAmountDate =>
                "مرجع ومبلغ وتاريخ مطابقون",
            ReconciliationMatchTier.ReferenceAmountWithinTolerance =>
                "مرجع ومبلغ مطابقان وتاريخ داخل السماح",
            ReconciliationMatchTier.AmountDateNoConflictingReference =>
                "مبلغ وتاريخ مطابقان بلا مرجع متعارض",
            _ => "مبلغ مطابق وتاريخ داخل السماح بلا مرجع متعارض"
        };

        private sealed record Candidate(
            ReconciliationEntry External,
            ReconciliationEntry Ledger,
            ReconciliationMatchTier Tier,
            int DateDiff);
    }
}
