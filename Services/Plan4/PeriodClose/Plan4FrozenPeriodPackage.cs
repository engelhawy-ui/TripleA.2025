using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.PeriodClose
{
    /// <summary>
    /// حزمة فترة مقفلة مجمدة: قائمة الفحص كما كانت لحظة الإقفال
    /// وأرصدة ميزان المراجعة، في نسخ ثابتة لا تتأثر بتعديل قوائم
    /// المستدعي بعدها، مع بصمة SHA-256 على صيغة قانونية حتمية
    /// (ترتيب ثابت، ترميز بطولات الحقول، أرقام ثابتة الثقافة).
    /// البصمة تربط أيضًا ببصمة الحزمة السابقة في السلسلة (آخر
    /// حدث إقفال قبل هذا، أيًا كانت فترته) فأي عبث بمحتوى حزمة
    /// أو بترتيب السلسلة يكسر التحقق.
    /// البصمة كشف عبث لا توقيع هوية: لا مفتاح سري هنا.
    /// </summary>
    public sealed class Plan4FrozenPeriodPackage
    {
        public const string CanonicalVersion = "PLAN4-PERIOD-CLOSE-V1";

        private Plan4FrozenPeriodPackage(
            Plan4PeriodId period,
            int closeSequence,
            string closedBy,
            DateTimeOffset closedAt,
            string? previousFingerprint,
            IReadOnlyList<Plan4ChecklistItem> checklist,
            IReadOnlyList<Plan4PeriodBalanceLine> balances,
            string canonicalContent,
            string fingerprint)
        {
            Period = period;
            CloseSequence = closeSequence;
            ClosedBy = closedBy;
            ClosedAt = closedAt;
            PreviousFingerprint = previousFingerprint;
            Checklist = checklist;
            Balances = balances;
            CanonicalContent = canonicalContent;
            Fingerprint = fingerprint;
            decimal debit = 0m, credit = 0m;
            foreach (Plan4PeriodBalanceLine line in balances)
            {
                debit += Plan4PeriodCloseChecklist.Round(line.Debit);
                credit += Plan4PeriodCloseChecklist.Round(line.Credit);
            }
            TotalDebit = debit;
            TotalCredit = credit;
        }

        public Plan4PeriodId Period { get; }

        /// <summary>رقم هذا الإقفال للفترة: 1 أول إقفال، 2 بعد إعادة فتح وإقفال، وهكذا.</summary>
        public int CloseSequence { get; }

        public string ClosedBy { get; }
        public DateTimeOffset ClosedAt { get; }

        /// <summary>بصمة الحزمة السابقة في السلسلة، أو null لأول حزمة على الإطلاق.</summary>
        public string? PreviousFingerprint { get; }

        public IReadOnlyList<Plan4ChecklistItem> Checklist { get; }
        public IReadOnlyList<Plan4PeriodBalanceLine> Balances { get; }
        public decimal TotalDebit { get; }
        public decimal TotalCredit { get; }

        /// <summary>النص القانوني الذي حُسبت عليه البصمة، محفوظ للتدقيق وإعادة الحساب.</summary>
        public string CanonicalContent { get; }

        /// <summary>بصمة SHA-256 سداسية صغيرة الحروف (64 حرفًا).</summary>
        public string Fingerprint { get; }

        /// <summary>إنشاء حزمة جديدة وبصمتها محسوبة من محتواها.</summary>
        public static Plan4FrozenPeriodPackage Create(
            Plan4PeriodId period,
            int closeSequence,
            string closedBy,
            DateTimeOffset closedAt,
            string? previousFingerprint,
            IReadOnlyList<Plan4ChecklistItem> checklist,
            IReadOnlyList<Plan4PeriodBalanceLine> balances)
        {
            (IReadOnlyList<Plan4ChecklistItem> frozenChecklist,
             IReadOnlyList<Plan4PeriodBalanceLine> frozenBalances) =
                Freeze(checklist, balances);
            string canonical = BuildCanonicalContent(
                period, closeSequence, closedBy, closedAt,
                previousFingerprint, frozenChecklist, frozenBalances);
            return new Plan4FrozenPeriodPackage(
                period, closeSequence, (closedBy ?? string.Empty).Trim(), closedAt,
                NormalizeFingerprint(previousFingerprint),
                frozenChecklist, frozenBalances, canonical,
                ComputeFingerprint(canonical));
        }

        /// <summary>
        /// استرجاع حزمة محفوظة (من قاعدة أو ملف) ببصمتها المخزنة كما
        /// هي، دون إعادة حسابها — ثم <see cref="Verify"/> يكشف أي
        /// اختلاف بين المحتوى المسترجع والبصمة المخزنة.
        /// </summary>
        public static Plan4FrozenPeriodPackage Restore(
            Plan4PeriodId period,
            int closeSequence,
            string closedBy,
            DateTimeOffset closedAt,
            string? previousFingerprint,
            IReadOnlyList<Plan4ChecklistItem> checklist,
            IReadOnlyList<Plan4PeriodBalanceLine> balances,
            string storedFingerprint)
        {
            (IReadOnlyList<Plan4ChecklistItem> frozenChecklist,
             IReadOnlyList<Plan4PeriodBalanceLine> frozenBalances) =
                Freeze(checklist, balances);
            string canonical = BuildCanonicalContent(
                period, closeSequence, closedBy, closedAt,
                previousFingerprint, frozenChecklist, frozenBalances);
            return new Plan4FrozenPeriodPackage(
                period, closeSequence, (closedBy ?? string.Empty).Trim(), closedAt,
                NormalizeFingerprint(previousFingerprint),
                frozenChecklist, frozenBalances, canonical,
                NormalizeFingerprint(storedFingerprint) ?? string.Empty);
        }

        /// <summary>
        /// التحقق من سلامة الحزمة: إعادة بناء الصيغة القانونية من
        /// المحتوى الحالي ومقارنة بصمتها بالبصمة المحفوظة مقارنة
        /// ثابتة الزمن. أي تعديل في بند أو رصيد أو فاعل أو وقت أو
        /// بصمة سابقة يجعلها false.
        /// </summary>
        public bool Verify()
        {
            string rebuilt = BuildCanonicalContent(
                Period, CloseSequence, ClosedBy, ClosedAt,
                PreviousFingerprint, Checklist, Balances);
            if (!string.Equals(rebuilt, CanonicalContent, StringComparison.Ordinal))
                return false;
            string expected = ComputeFingerprint(rebuilt);
            byte[] expectedBytes = Encoding.ASCII.GetBytes(expected);
            byte[] actualBytes = Encoding.ASCII.GetBytes(Fingerprint ?? string.Empty);
            return expectedBytes.Length == actualBytes.Length
                && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
        }

        public static string ComputeFingerprint(string canonicalContent)
        {
            ArgumentNullException.ThrowIfNull(canonicalContent);
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalContent));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        /// <summary>
        /// الصيغة القانونية الحتمية: حقول مرمزة بطولها حتى لا تتصادم
        /// حدود الحقول مهما احتوت النصوص من فواصل، وبنود وأرصدة
        /// مرتبة بكودها، ومبالغ مقربة لقرشين بصيغة ثابتة الثقافة.
        /// </summary>
        public static string BuildCanonicalContent(
            Plan4PeriodId period,
            int closeSequence,
            string closedBy,
            DateTimeOffset closedAt,
            string? previousFingerprint,
            IReadOnlyList<Plan4ChecklistItem> checklist,
            IReadOnlyList<Plan4PeriodBalanceLine> balances)
        {
            ArgumentNullException.ThrowIfNull(checklist);
            ArgumentNullException.ThrowIfNull(balances);
            var sb = new StringBuilder();
            Field(sb, CanonicalVersion);
            Field(sb, period.ToString());
            Field(sb, closeSequence.ToString(CultureInfo.InvariantCulture));
            Field(sb, (closedBy ?? string.Empty).Trim());
            Field(sb, closedAt.ToUniversalTime()
                .ToString("O", CultureInfo.InvariantCulture));
            Field(sb, NormalizeFingerprint(previousFingerprint) ?? "-");

            var items = new List<Plan4ChecklistItem>(checklist);
            items.Sort(static (a, b) => string.Compare(
                (a.Code ?? string.Empty).Trim(), (b.Code ?? string.Empty).Trim(),
                StringComparison.Ordinal));
            Field(sb, "CHECKLIST");
            Field(sb, items.Count.ToString(CultureInfo.InvariantCulture));
            foreach (Plan4ChecklistItem item in items)
            {
                Field(sb, (item.Code ?? string.Empty).Trim());
                Field(sb, (item.Title ?? string.Empty).Trim());
                Field(sb, item.Severity.ToString());
                Field(sb, item.Status.ToString());
                Field(sb, (item.Evidence ?? string.Empty).Trim());
                Field(sb, (item.Note ?? string.Empty).Trim());
                Field(sb, (item.CheckedBy ?? string.Empty).Trim());
                Field(sb, item.CheckedAt.HasValue
                    ? item.CheckedAt.Value.ToUniversalTime()
                        .ToString("O", CultureInfo.InvariantCulture)
                    : "-");
            }

            var lines = new List<Plan4PeriodBalanceLine>(balances);
            lines.Sort(static (a, b) => string.Compare(
                (a.AccountCode ?? string.Empty).Trim(),
                (b.AccountCode ?? string.Empty).Trim(),
                StringComparison.Ordinal));
            Field(sb, "BALANCES");
            Field(sb, lines.Count.ToString(CultureInfo.InvariantCulture));
            decimal totalDebit = 0m, totalCredit = 0m;
            foreach (Plan4PeriodBalanceLine line in lines)
            {
                decimal debit = Plan4PeriodCloseChecklist.Round(line.Debit);
                decimal credit = Plan4PeriodCloseChecklist.Round(line.Credit);
                totalDebit += debit;
                totalCredit += credit;
                Field(sb, (line.AccountCode ?? string.Empty).Trim());
                Field(sb, (line.AccountName ?? string.Empty).Trim());
                Field(sb, debit.ToString("0.00", CultureInfo.InvariantCulture));
                Field(sb, credit.ToString("0.00", CultureInfo.InvariantCulture));
            }
            Field(sb, totalDebit.ToString("0.00", CultureInfo.InvariantCulture));
            Field(sb, totalCredit.ToString("0.00", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static (IReadOnlyList<Plan4ChecklistItem>, IReadOnlyList<Plan4PeriodBalanceLine>)
            Freeze(
                IReadOnlyList<Plan4ChecklistItem> checklist,
                IReadOnlyList<Plan4PeriodBalanceLine> balances)
        {
            ArgumentNullException.ThrowIfNull(checklist);
            ArgumentNullException.ThrowIfNull(balances);
            // نسخ مرتبة ثابتة: تعديل قائمة المستدعي بعد الإقفال لا يمس الحزمة.
            var items = new List<Plan4ChecklistItem>(checklist);
            items.Sort(static (a, b) => string.Compare(
                (a.Code ?? string.Empty).Trim(), (b.Code ?? string.Empty).Trim(),
                StringComparison.Ordinal));
            var lines = new List<Plan4PeriodBalanceLine>(balances);
            lines.Sort(static (a, b) => string.Compare(
                (a.AccountCode ?? string.Empty).Trim(),
                (b.AccountCode ?? string.Empty).Trim(),
                StringComparison.Ordinal));
            return (new ReadOnlyCollection<Plan4ChecklistItem>(items),
                    new ReadOnlyCollection<Plan4PeriodBalanceLine>(lines));
        }

        private static void Field(StringBuilder sb, string value)
        {
            sb.Append(value.Length.ToString(CultureInfo.InvariantCulture));
            sb.Append(':');
            sb.Append(value);
            sb.Append('|');
        }

        private static string? NormalizeFingerprint(string? fingerprint)
        {
            string trimmed = (fingerprint ?? string.Empty).Trim().ToLowerInvariant();
            return trimmed.Length == 0 ? null : trimmed;
        }
    }
}
