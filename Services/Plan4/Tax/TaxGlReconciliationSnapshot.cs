using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services.Plan4.Tax
{
    /// <summary>
    /// خطة 4 — مهمة 70 (حفظ فعلي): لقطة مطابقة ضرائب
    /// الفترة مع GL كما حُسبت لحظة المطابقة، محفوظة
    /// دائمًا (قسم AppMetaEntries عبر Plan4MetaJsonStore
    /// من الصفحة) لا نتيجة جلسة تختفي بإغلاقها: الفترة،
    /// ربط الحسابات الصريح، قيود التسوية المستبعدة،
    /// الدلاء الأربعة بمبالغها وفروقها وقيودها، الموانع
    /// والمسودات المعلقة، صافي القيمة المضافة، الفاعل
    /// والوقت، وبصمة SHA-256 لمحتواها. إعادة التحميل
    /// تتحقق من البصمة ومن اتساق الفروق/الصافي/الربط،
    /// فالمعدَّل أو الفاسد يُرفض بأسبابه ولا يُعرض
    /// كمطابقة سليمة ولا يُستبدل بفارغ صامتًا.
    /// </summary>
    public sealed record TaxGlReconciliationSnapshot(
        DateTime SavedAtUtc,
        string SavedBy,
        DateOnly From,
        DateOnly To,
        TaxGlAccountMapping Mapping,
        IReadOnlyList<string> SettlementEntryIds,
        IReadOnlyList<TaxGlBucketResult> Buckets,
        IReadOnlyList<string> Blockers,
        IReadOnlyList<string> PendingDraftEntryIds,
        int ExcludedOutsidePeriodCount,
        decimal NetVatReport,
        decimal NetVatGlMovement,
        decimal NetVatVariance,
        string Fingerprint)
    {
        public bool IsAmountMatched =>
            Blockers.Count == 0 && Buckets.All(b => b.IsMatched);

        public bool IsFullyReconciled =>
            IsAmountMatched && PendingDraftEntryIds.Count == 0;
    }

    public static class TaxGlReconciliationSnapshotStore
    {
        /// <summary>قسم الحفظ الدائم في AppMetaEntries.</summary>
        public const string SectionName =
            "tax-gl-reconciliation-snapshot";

        private static readonly JsonSerializerOptions JsonOptions =
            new();

        /// <summary>بناء لقطة من نتيجة مطابقة محسوبة وربطها.</summary>
        public static TaxGlReconciliationSnapshot Capture(
            TaxGlReconciliationResult result,
            TaxGlAccountMapping mapping,
            IReadOnlyList<string> settlementEntryIds,
            string savedBy, DateTime savedAtUtc)
        {
            ArgumentNullException.ThrowIfNull(result);
            ArgumentNullException.ThrowIfNull(mapping);
            if (string.IsNullOrWhiteSpace(savedBy))
                throw new ArgumentException(
                    "فاعل حفظ لقطة المطابقة مطلوب صراحة.",
                    nameof(savedBy));
            var snapshot = new TaxGlReconciliationSnapshot(
                savedAtUtc, savedBy.Trim(), result.From, result.To,
                mapping,
                (settlementEntryIds ?? Array.Empty<string>())
                    .ToList(),
                result.Buckets.ToList(), result.Blockers.ToList(),
                result.PendingDraftEntryIds.ToList(),
                result.ExcludedOutsidePeriodCount,
                result.NetVatReport, result.NetVatGlMovement,
                result.NetVatVariance, string.Empty);
            return snapshot with
            {
                Fingerprint = ComputeFingerprint(snapshot)
            };
        }

        public static string Serialize(
            TaxGlReconciliationSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            return JsonSerializer.Serialize(snapshot, JsonOptions);
        }

        /// <summary>
        /// فكّ لقطة محفوظة والتحقق منها كاملة؛ الفارغة أو
        /// الفاسدة أو المعدَّلة ترجع false بأسباب عربية
        /// ظاهرة ولا قيمة بديلة.
        /// </summary>
        public static bool TryDeserialize(
            string? payload,
            out TaxGlReconciliationSnapshot? snapshot,
            out IReadOnlyList<string> errors)
        {
            snapshot = null;
            var problems = new List<string>();
            errors = problems;
            if (string.IsNullOrWhiteSpace(payload))
            {
                problems.Add(
                    "لا لقطة مطابقة ضرائب/GL محفوظة بعد.");
                return false;
            }
            TaxGlReconciliationSnapshot? parsed;
            try
            {
                parsed = JsonSerializer
                    .Deserialize<TaxGlReconciliationSnapshot>(
                        payload, JsonOptions);
            }
            catch (JsonException ex)
            {
                problems.Add(
                    "لقطة المطابقة المحفوظة غير قابلة للقراءة: "
                    + ex.Message);
                return false;
            }
            if (parsed is null || parsed.Mapping is null
                || parsed.Buckets is null
                || parsed.Blockers is null
                || parsed.PendingDraftEntryIds is null
                || parsed.SettlementEntryIds is null)
            {
                problems.Add(
                    "لقطة المطابقة المحفوظة ناقصة الأقسام.");
                return false;
            }
            if (string.IsNullOrWhiteSpace(parsed.SavedBy))
                problems.Add("لقطة المطابقة بلا فاعل حفظ.");
            if (parsed.From > parsed.To)
                problems.Add(
                    "فترة لقطة المطابقة معكوسة (من بعد إلى).");
            var bucketKinds = parsed.Buckets
                .Select(b => b.Bucket).ToList();
            if (bucketKinds.Count != 4
                || bucketKinds.Distinct().Count() != 4
                || bucketKinds.Any(b =>
                    !Enum.IsDefined(typeof(TaxGlBucket), b)))
                problems.Add(
                    "لقطة المطابقة لا تحمل الدلاء الضريبية "
                    + "الأربعة كلها مرة واحدة.");
            foreach (var bucket in parsed.Buckets)
            {
                if (bucket.Variance
                    != bucket.ReportAmount - bucket.GlMovement)
                    problems.Add(
                        "فرق دلو «" + bucket.BucketNameArabic
                        + "» في اللقطة لا يساوي التقرير ناقص GL.");
                string? mapped =
                    parsed.Mapping.AccountCodeOf(bucket.Bucket);
                if (!string.Equals(mapped, bucket.AccountCode,
                        StringComparison.Ordinal))
                    problems.Add(
                        "حساب دلو «" + bucket.BucketNameArabic
                        + "» في اللقطة لا يطابق ربطها المحفوظ.");
            }
            if (parsed.NetVatVariance
                != parsed.NetVatReport - parsed.NetVatGlMovement)
                problems.Add(
                    "فرق صافي القيمة المضافة في اللقطة لا "
                    + "يساوي التقرير ناقص GL.");
            if (!string.Equals(parsed.Fingerprint,
                    ComputeFingerprint(parsed),
                    StringComparison.Ordinal))
                problems.Add(
                    "بصمة لقطة المطابقة لا تطابق محتواها؛ "
                    + "عُدّلت بعد حفظها أو تلفت.");
            if (problems.Count > 0)
                return false;
            snapshot = parsed;
            return true;
        }

        /// <summary>
        /// بصمة محتوى اللقطة كله عدا البصمة نفسها، بترتيب
        /// ثابت؛ أي تعديل لاحق على مبلغ/ربط/فترة/فاعل
        /// يغيّرها فيُكشف عند التحميل.
        /// </summary>
        public static string ComputeFingerprint(
            TaxGlReconciliationSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            var canonical = snapshot with
            {
                Fingerprint = string.Empty
            };
            string json = JsonSerializer.Serialize(
                canonical, JsonOptions);
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(json));
            return Convert.ToHexString(hash);
        }
    }
}
