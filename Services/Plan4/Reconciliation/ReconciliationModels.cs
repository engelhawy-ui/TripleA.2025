
namespace SimpleAccountingAppNew.Services.Plan4.Reconciliation
{
    /// <summary>
    /// نطاق التسوية: بنك أو خزينة أو عهدة. لا تتطابق حركة من نطاق
    /// مع حركة من نطاق آخر أبدًا ولو تساوى المبلغ والتاريخ والمرجع،
    /// فكل نطاق يُسوَّى وحده وبمعرّفه (حساب بنكي/خزينة/صاحب عهدة).
    /// </summary>
    public enum ReconciliationScopeKind
    {
        Bank,
        Treasury,
        Custody
    }

    /// <summary>هوية نطاق تسوية واحد.</summary>
    public readonly record struct ReconciliationScope(
        ReconciliationScopeKind Kind, string ScopeId)
    {
        public string KindNameArabic => Kind switch
        {
            ReconciliationScopeKind.Bank => "البنك",
            ReconciliationScopeKind.Treasury => "الخزينة",
            ReconciliationScopeKind.Custody => "العهدة",
            _ => "نطاق غير معروف"
        };

        public string LabelArabic =>
            $"{KindNameArabic} «{(ScopeId ?? string.Empty).Trim()}»";
    }

    /// <summary>
    /// حركة واحدة في أي طرف. اتفاقية الإشارة موحدة: الموجب وارد
    /// يزيد رصيد النطاق، والسالب منصرف ينقصه. المبلغ decimal
    /// مضبوط للقرش؛ أي كسر قرش يُرفض ولا يُقرَّب صامتًا.
    /// </summary>
    public sealed record ReconciliationEntry(
        string Id,
        DateOnly Date,
        decimal SignedAmount,
        string? Reference = null,
        string? Description = null);

    /// <summary>
    /// حسم يدوي لمطابقة غامضة: يربط حركة دليل بحركة دفتر بعينهما
    /// بسبب مكتوب وحاسم معروف. الحسم لا يتجاوز المبلغ ولا تعارض
    /// المرجع؛ يتجاوز فقط تعادل المرشحين وسماح التاريخ.
    /// </summary>
    public sealed record ManualReconciliationPair(
        string ExternalEntryId,
        string LedgerEntryId,
        string ResolvedBy,
        string Reason);

    /// <summary>
    /// طلب تسوية نطاق واحد عن فترة واحدة.
    /// LedgerEntries هي الدفتر، وExternalEntries هي الدليل الخارجي:
    /// كشف البنك، أو محضر/كشف جرد الخزينة، أو إقرار صاحب العهدة
    /// ومستنداتها. DeclaredClosingBalance هو الرصيد المعلن في
    /// الدليل (رصيد إقفال الكشف/النقدية المجرودة/العهدة المؤكدة)،
    /// وOpeningBalance رصيد الافتتاح المتفق عليه للطرفين.
    /// غياب الدليل أو الرصيدين لا يعني التسوية؛ بوابة الإقفال تمنع.
    /// </summary>
    public sealed record ScopeReconciliationRequest(
        ReconciliationScope Scope,
        DateOnly PeriodFrom,
        DateOnly PeriodTo,
        IReadOnlyList<ReconciliationEntry> LedgerEntries,
        IReadOnlyList<ReconciliationEntry> ExternalEntries,
        bool ExternalEvidencePresent,
        decimal? OpeningBalance,
        decimal? DeclaredClosingBalance,
        bool EmptyPeriodConfirmed = false,
        IReadOnlyList<ManualReconciliationPair>? ManualPairs = null);

    /// <summary>
    /// سماح فرق التاريخ لكل نطاق. المبلغ لا سماح فيه إطلاقًا:
    /// التطابق للقرش، والسماح في تاريخ الظهور/الجرد/الإقرار فقط.
    /// الخزينة بلا سماح افتراضيًا لأن جردها في يوم الحركة نفسه.
    /// </summary>
    public sealed record ReconciliationOptions(
        int BankDateToleranceDays = 3,
        int TreasuryDateToleranceDays = 0,
        int CustodyDateToleranceDays = 2)
    {
        public int ToleranceFor(ReconciliationScopeKind kind) => kind switch
        {
            ReconciliationScopeKind.Bank => BankDateToleranceDays,
            ReconciliationScopeKind.Treasury => TreasuryDateToleranceDays,
            ReconciliationScopeKind.Custody => CustodyDateToleranceDays,
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind), "نطاق تسوية غير معروف.")
        };
    }

    /// <summary>درجة المطابقة؛ الأصغر أقوى ويُسند أولًا.</summary>
    public enum ReconciliationMatchTier
    {
        Manual = 0,
        ReferenceAmountDate = 1,
        ReferenceAmountWithinTolerance = 2,
        AmountDateNoConflictingReference = 3,
        AmountWithinToleranceNoConflictingReference = 4
    }

    /// <summary>
    /// مطابقة واحدة. الغامضة موسومة صراحة مع بدائلها المتعادلة
    /// (نفس الدرجة ونفس فرق التاريخ) حتى تُحسم يدويًا؛ لا يُخفى
    /// التعادل خلف الحسم الحتمي بالمعرّف.
    /// </summary>
    public sealed record ReconciliationMatch(
        ReconciliationEntry External,
        ReconciliationEntry Ledger,
        ReconciliationMatchTier Tier,
        int DateDifferenceDays,
        bool IsManual,
        bool IsAmbiguous,
        IReadOnlyList<string> AlternativeExternalIds,
        IReadOnlyList<string> AlternativeLedgerIds,
        string ReasonArabic);

    /// <summary>سبب بقاء حركة بلا مطابقة.</summary>
    public enum UnmatchedReason
    {
        NoMatchingAmount,
        ConflictingReference,
        OutsideDateTolerance,
        CandidateConsumedByEqualOrBetterMatch,
        OutOfPeriod
    }

    /// <summary>حركة غير مطابقة مع سببها المصنّف بالعربية.</summary>
    public sealed record UnmatchedReconciliationEntry(
        ReconciliationEntry Entry,
        UnmatchedReason Reason,
        string ReasonArabic);

    /// <summary>
    /// حصيلة تسوية نطاق واحد. Difference = مجموع الدليل − مجموع
    /// الدفتر داخل الفترة، وClosingVariance = الرصيد المعلن −
    /// (الافتتاحي + مجموع الدليل). IsReconciled لا تتحقق إلا
    /// بدليل حاضر، وبلا غير مطابق أو غامض، ورصيد إقفال مُتحقق
    /// منه بلا فرق، وفترة فارغة مؤكدة صراحة إن خلت من الحركات.
    /// </summary>
    public sealed record ScopeReconciliationResult(
        ReconciliationScope Scope,
        DateOnly PeriodFrom,
        DateOnly PeriodTo,
        bool ExternalEvidencePresent,
        bool EmptyPeriodConfirmed,
        IReadOnlyList<ReconciliationMatch> Matches,
        IReadOnlyList<UnmatchedReconciliationEntry> UnmatchedExternal,
        IReadOnlyList<UnmatchedReconciliationEntry> UnmatchedLedger,
        decimal ExternalTotal,
        decimal LedgerTotal,
        decimal Difference,
        decimal? OpeningBalance,
        decimal? DeclaredClosingBalance,
        decimal? ExpectedClosingBalance,
        decimal? ClosingVariance)
    {
        public bool BalanceVerified =>
            OpeningBalance.HasValue && DeclaredClosingBalance.HasValue;

        public int AmbiguousCount
        {
            get
            {
                int count = 0;
                foreach (ReconciliationMatch match in Matches)
                    if (match.IsAmbiguous) count++;
                return count;
            }
        }

        public bool HasEntries =>
            Matches.Count > 0
            || UnmatchedExternal.Count > 0
            || UnmatchedLedger.Count > 0;

        public bool IsReconciled =>
            ExternalEvidencePresent
            && (HasEntries || EmptyPeriodConfirmed)
            && UnmatchedExternal.Count == 0
            && UnmatchedLedger.Count == 0
            && AmbiguousCount == 0
            && Difference == 0m
            && BalanceVerified
            && (ClosingVariance ?? 0m) == 0m
            && !(Scope.Kind != ReconciliationScopeKind.Bank
                 && (DeclaredClosingBalance ?? 0m) < 0m);
    }

    /// <summary>مانع إقفال واحد مصنّف، بنطاقه وعدده ومبلغه إن وجد.</summary>
    public sealed record ReconciliationCloseBlocker(
        string Code,
        ReconciliationScope? Scope,
        string MessageArabic,
        int Count = 0,
        decimal? Amount = null);

    /// <summary>قرار إقفال الفترة من جهة التسوية وحدها.</summary>
    public sealed record ReconciliationCloseDecision(
        bool Allowed,
        IReadOnlyList<ReconciliationCloseBlocker> Blockers)
    {
        public IReadOnlyList<string> ReasonsArabic
        {
            get
            {
                var reasons = new List<string>(Blockers.Count);
                foreach (ReconciliationCloseBlocker blocker in Blockers)
                    reasons.Add(blocker.MessageArabic);
                return reasons;
            }
        }
    }
}
