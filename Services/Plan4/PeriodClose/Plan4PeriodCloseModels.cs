using System.Globalization;

namespace SimpleAccountingAppNew.Services.Plan4.PeriodClose
{
    /// <summary>حالة فترة شهرية في مسار إقفال خطة 4.</summary>
    public enum Plan4PeriodStatus
    {
        /// <summary>مفتوحة للترحيل، ولم تُقفل بعد.</summary>
        Open,

        /// <summary>مقفلة؛ لا ترحيل فيها، ولها حزمة مجمدة سارية.</summary>
        Closed,

        /// <summary>أُعيد فتحها بعد إقفال موثق؛ تقبل الترحيل وتحتاج إعادة إقفال.</summary>
        Reopened
    }

    /// <summary>خطورة بند قائمة فحص الإقفال.</summary>
    public enum Plan4ChecklistSeverity
    {
        /// <summary>بند إلزامي: فشله أو بقاؤه معلقًا يمنع الإقفال.</summary>
        Required,

        /// <summary>بند تحذيري: يُسجل في الحزمة ولا يمنع الإقفال وحده.</summary>
        Warning
    }

    /// <summary>نتيجة فحص بند واحد من قائمة إقفال الفترة.</summary>
    public enum Plan4ChecklistItemStatus
    {
        Pending,
        Passed,
        Failed,
        NotApplicable
    }

    /// <summary>
    /// هوية فترة شهرية قابلة للترتيب والمقارنة. التسلسل الشهري
    /// المتجاور هو أساس قاعدة «لا إقفال قبل سابقته ولا إعادة فتح
    /// إلا بترتيب عكسي».
    /// </summary>
    public readonly record struct Plan4PeriodId(int Year, int Month)
        : IComparable<Plan4PeriodId>
    {
        public bool IsValid => Year is >= 2000 and <= 2100 && Month is >= 1 and <= 12;

        public DateOnly FirstDay => new(Year, Month, 1);

        public DateOnly LastDay => FirstDay.AddMonths(1).AddDays(-1);

        public Plan4PeriodId Next =>
            Month == 12 ? new Plan4PeriodId(Year + 1, 1) : new Plan4PeriodId(Year, Month + 1);

        public Plan4PeriodId Previous =>
            Month == 1 ? new Plan4PeriodId(Year - 1, 12) : new Plan4PeriodId(Year, Month - 1);

        public static Plan4PeriodId FromDate(DateOnly date) => new(date.Year, date.Month);

        public bool Contains(DateOnly date) => FromDate(date) == this;

        public int CompareTo(Plan4PeriodId other) =>
            Year != other.Year ? Year.CompareTo(other.Year) : Month.CompareTo(other.Month);

        public override string ToString() =>
            string.Create(CultureInfo.InvariantCulture, $"{Year:0000}-{Month:00}");

        public static bool TryParse(string? text, out Plan4PeriodId period)
        {
            period = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] parts = text.Trim().Split('-');
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int year))
                return false;
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int month))
                return false;
            period = new Plan4PeriodId(year, month);
            return period.IsValid;
        }

        public static bool operator <(Plan4PeriodId a, Plan4PeriodId b) => a.CompareTo(b) < 0;
        public static bool operator >(Plan4PeriodId a, Plan4PeriodId b) => a.CompareTo(b) > 0;
        public static bool operator <=(Plan4PeriodId a, Plan4PeriodId b) => a.CompareTo(b) <= 0;
        public static bool operator >=(Plan4PeriodId a, Plan4PeriodId b) => a.CompareTo(b) >= 0;
    }

    /// <summary>
    /// بند واحد في قائمة فحص الإقفال، مع دليله ومن فحصه ومتى.
    /// «غير منطبق» لبند إلزامي لا يُقبل إلا بملحوظة مكتوبة تبرره،
    /// حتى لا يتحول إلى ممر صامت لتجاوز فحص.
    /// </summary>
    public sealed record Plan4ChecklistItem(
        string Code,
        string Title,
        Plan4ChecklistSeverity Severity,
        Plan4ChecklistItemStatus Status,
        string? Evidence = null,
        string? Note = null,
        string? CheckedBy = null,
        DateTimeOffset? CheckedAt = null);

    /// <summary>حصيلة تقييم قائمة الفحص: موانع تمنع الإقفال وتحذيرات تُوثق فقط.</summary>
    public sealed record Plan4ChecklistEvaluation(
        bool IsComplete,
        IReadOnlyList<string> Blockers,
        IReadOnlyList<string> Warnings,
        int RequiredCount,
        int RequiredSatisfiedCount,
        int WarningCount);

    /// <summary>
    /// سطر رصيد حساب داخل الحزمة المجمدة (ميزان مراجعة الفترة).
    /// كل سطر مدين أو دائن، لا كلاهما، ولا سالب.
    /// </summary>
    public sealed record Plan4PeriodBalanceLine(
        string AccountCode,
        string AccountName,
        decimal Debit,
        decimal Credit);

    /// <summary>
    /// وقائع الفترة كما يجمعها المستدعي من مصادره، لبناء قائمة
    /// الفحص القياسية. الفرق null للبنك يعني «لا حساب بنكي»
    /// (غير منطبق موثق)، أما null للخزينة فيعني «لم تُجرد بعد»
    /// ويبقى بندًا معلقًا مانعًا — الجرد لا يُتجاوز صامتًا.
    /// </summary>
    public sealed record Plan4PeriodCloseFacts(
        decimal TrialBalanceDebit,
        decimal TrialBalanceCredit,
        decimal? TreasuryDifference,
        decimal? BankDifference,
        decimal ClientSubledgerDifference,
        decimal SupplierSubledgerDifference,
        int UnpostedDraftCount,
        int DuplicateDocumentNumberCount,
        int FutureDatedEntryCount,
        bool BackupTaken,
        int MissingAttachmentCount = 0,
        int NegativeCustodyCount = 0);

    /// <summary>حدث تدقيق واحد: تسجيل فترة، إقفال، أو إعادة فتح.</summary>
    public sealed record Plan4PeriodAuditEvent(
        long Sequence,
        string EventType,
        Plan4PeriodId Period,
        string Actor,
        DateTimeOffset At,
        string Detail,
        string? Approver = null);

    /// <summary>لقطة حالة فترة كما يراها المستدعي، بلا كشف الحالة الداخلية القابلة للتعديل.</summary>
    public sealed record Plan4PeriodSnapshot(
        Plan4PeriodId Period,
        Plan4PeriodStatus Status,
        int CloseCount,
        int ReopenCount,
        Plan4FrozenPeriodPackage? CurrentPackage,
        Plan4FrozenPeriodPackage? LastPackage,
        string? LastReopenReason,
        string? LastReopenRequestedBy,
        string? LastReopenApprovedBy);

    /// <summary>نتيجة عملية عامة: نجاح أو أخطاء عربية، مع تحذيرات موثقة.</summary>
    public sealed record Plan4PeriodOperationResult(
        bool Success,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings)
    {
        public static Plan4PeriodOperationResult Ok(IReadOnlyList<string>? warnings = null) =>
            new(true, Array.Empty<string>(), warnings ?? Array.Empty<string>());

        public static Plan4PeriodOperationResult Fail(
            IReadOnlyList<string> errors, IReadOnlyList<string>? warnings = null) =>
            new(false, errors, warnings ?? Array.Empty<string>());
    }

    /// <summary>نتيجة إقفال: الحزمة المجمدة عند النجاح فقط.</summary>
    public sealed record Plan4PeriodCloseResult(
        bool Success,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings,
        Plan4FrozenPeriodPackage? Package);

    /// <summary>نتيجة إعادة فتح: لقطة الفترة بعد العملية عند النجاح.</summary>
    public sealed record Plan4PeriodReopenResult(
        bool Success,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings,
        Plan4PeriodSnapshot? Snapshot);
}
