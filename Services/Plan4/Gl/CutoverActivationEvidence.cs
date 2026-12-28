using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Gl
{
    /// <summary>
    /// خطة 4 — موجة 2، مهام 49/51/52/53: حزمة أدلة القطع
    /// والتفعيل. تجمع إقفالات الظلي المتتالية ونتيجة القطع
    /// الافتتاحي وبوابات التفعيل في حكم واحد ببصمة، وتشتق
    /// بوابات <see cref="OfficialActivationGates"/> من الأدلة
    /// نفسها لا من إقرارات منفصلة: عدد الشهور المتتالية من
    /// الإقفالات المقفلة فعلًا، والفروق الصفرية/المفسرة من
    /// سطورها، والوسيط الصفري من نتيجتي الإقفال والقطع.
    /// الحزمة لا تفعّل شيئًا أبدًا: <see cref="Activated"/>
    /// false دائمًا، والتفعيل قرار الباشمهندس بعد اكتمال
    /// البوابات ومراجعة سند. وفيها سياسة عكس إعادة تقييم
    /// العملة أول الشهر التالي كقيد مسودة مرتبط بمرجع أصله،
    /// لا تُرحَّل إلا باعتماد السياسة.
    /// </summary>
    public sealed record CutoverActivationEvidence(
        int ConsecutiveShadowMonths,
        bool DifferencesZeroOrExplainedSigned,
        bool SuspenseZeroEverywhere,
        IReadOnlyList<string> MissingGates,
        bool CanActivate,
        bool Activated,
        string Fingerprint);

    public static class CutoverActivationEvidenceBuilder
    {
        public static CutoverActivationEvidence Build(
            IEnumerable<ShadowMonthClose> shadowCloses,
            OpeningCutoverResult? cutover,
            bool chartApproved,
            bool accountingDecisionsSigned,
            bool sanadReviewed,
            bool backupRestoreTested,
            string? approvedBy)
        {
            var closes = (shadowCloses
                    ?? Enumerable.Empty<ShadowMonthClose>())
                .Where(c => c is not null && c.IsClosed)
                .OrderBy(c => c.Year).ThenBy(c => c.Month)
                .ToList();

            int consecutive = 0;
            for (int i = closes.Count - 1; i >= 0; i--)
            {
                if (i == closes.Count - 1)
                {
                    consecutive = 1;
                    continue;
                }
                var current = closes[i + 1];
                var previous = closes[i];
                var expected = previous.Month == 12
                    ? (previous.Year + 1, 1)
                    : (previous.Year, previous.Month + 1);
                if ((current.Year, current.Month) != expected)
                    break;
                consecutive++;
            }
            if (closes.Count == 0) consecutive = 0;

            bool differencesOk = closes.Count > 0 && closes.All(
                c => c.UnclassifiedDocuments == 0
                    && c.Lines.All(l => l.IsExplained));
            bool suspenseZero = closes.All(
                    c => c.SuspenseBalance == 0m)
                && cutover is not null && cutover.Success
                && cutover.SuspenseAfter == 0m;

            var gates = new OfficialActivationGates(
                consecutive,
                differencesOk,
                suspenseZero,
                chartApproved,
                accountingDecisionsSigned,
                sanadReviewed,
                backupRestoreTested,
                approvedBy);

            return new CutoverActivationEvidence(
                consecutive,
                differencesOk,
                suspenseZero,
                gates.Missing,
                gates.CanActivate,
                Activated: false,
                Fingerprint(closes, cutover, gates));
        }

        /// <summary>
        /// قيد عكس إعادة تقييم شهرية بتاريخ أول الشهر التالي:
        /// أسطر معكوسة بنفس الأبعاد، مرجعه قيد إعادة التقييم
        /// نفسه فلا عكس مكرر. مسودة فقط؛ ترحيلها باعتماد
        /// سياسة العكس قرارًا، وبدونها تبقى إعادة التقييم
        /// قائمة في القيمة الدفترية.
        /// </summary>
        public static GlJournalEntry? RevaluationReversalDraft(
            GlJournalEntry revaluationEntry)
        {
            if (revaluationEntry is null
                || !revaluationEntry.Id.StartsWith(
                    "FX-REVAL-", StringComparison.Ordinal)
                // عكس العكس ليس إعادة تقييم: يبدأ بالبادئة
                // نفسها وكان سيولّد عكسًا ثالثًا بتاريخ أبعد.
                || revaluationEntry.Id.StartsWith(
                    "FX-REVAL-REV-", StringComparison.Ordinal))
                return null;
            var firstNextMonth = new DateOnly(
                    revaluationEntry.Date.Year,
                    revaluationEntry.Date.Month, 1)
                .AddMonths(1);
            var mirrored = revaluationEntry.Lines
                .Select(l => new GlJournalLine(
                    l.AccountCode, l.Credit, l.Debit,
                    l.Dimensions, l.Memo))
                .ToList();
            // بلا تكرار البادئة: FX-REVAL-REV-<مرجع>-<شهر>
            // داخل حد EntryNumber (64) بدل مضاعفته.
            string id = "FX-REVAL-REV-"
                + revaluationEntry.Id["FX-REVAL-".Length..];
            if (id.Length > 64)
                return null;
            string description =
                "عكس إعادة تقييم " + revaluationEntry.Id
                + " أول الشهر التالي (سياسة معتمدة فقط)";
            return revaluationEntry.SourceModule
                    == GlSubledgerModule.None
                ? GlJournalEntry.CreateManual(
                    id, firstNextMonth, description, mirrored)
                : GlJournalEntry.CreateFromSubledger(
                    id, firstNextMonth, description,
                    revaluationEntry.SourceModule,
                    revaluationEntry.SourceDocumentRef
                        ?? revaluationEntry.Id,
                    mirrored);
        }

        private static string Fingerprint(
            IReadOnlyList<ShadowMonthClose> closes,
            OpeningCutoverResult? cutover,
            OfficialActivationGates gates)
        {
            var builder = new StringBuilder();
            foreach (var close in closes)
            {
                builder.Append('|')
                    .Append(close.Year.ToString(
                        CultureInfo.InvariantCulture))
                    .Append('-').Append(close.Month.ToString(
                        "00", CultureInfo.InvariantCulture))
                    .Append(':').Append(close.Fingerprint);
            }
            builder.Append("|cutover:")
                .Append(cutover?.Fingerprint ?? "none")
                .Append("|missing:")
                .Append(string.Join(",", gates.Missing));
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(builder.ToString()));
            return Convert.ToHexString(hash)[..16];
        }
    }
}
