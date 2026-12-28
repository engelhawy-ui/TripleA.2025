// AuditExternalAnchor.cs
// مرساة تدقيق خارجية: لقطة رؤوس سلاسل التدقيق الثلاث
// (بيانات/أحداث جهاز/طباعة وتصدير) في ملف JSON صغير
// يحفظه المستخدم خارج الجهاز (فلاشة/بريد/سحابة شخصية)،
// ثم يتحقق به لاحقًا أن أي سلسلة لم ترجع للخلف ولم
// تُستبدل ولو عُبث بملفات الجهاز ومرجع رأسه المحلي معًا.
//
// حدود صادقة: المرساة ليست توقيعًا رقميًا بمفتاح؛ بصمتها
// الداخلية تكشف تعديلًا عارضًا في الملف، وقيمتها الأمنية
// في نسختها المحفوظة خارج الجهاز لا في الملف نفسه — من
// يملك الجهاز والمرساة معًا يستطيع صنع مرساة جديدة، لذلك
// يُنصح بحفظها خارجيًا وتجديدها دوريًا. لا أسرار ولا
// محتوى سجلات فيها: رؤوس (تسلسل+بصمة) وعدّادات فقط.
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>رأس سلسلة واحدة داخل المرساة.</summary>
    public sealed record AuditAnchorHead(
        string Chain,
        string DeviceId,
        string SegmentId,
        long Sequence,
        string Hash,
        long Count);

    /// <summary>وثيقة المرساة كما تُحفظ في الملف الخارجي.</summary>
    public sealed record AuditAnchorDocument(
        int Version,
        DateTime CreatedAtUtc,
        string MachineName,
        IReadOnlyList<AuditAnchorHead> Heads,
        string Digest);

    /// <summary>
    /// لقطة سلسلة حالية للتحقق: بصمة كل تسلسل (لإثبات أن
    /// رأس المرساة ما زال كما هو ولو تقدمت السلسلة بعده).
    /// </summary>
    public sealed record AuditChainSnapshot(
        string Chain,
        string DeviceId,
        string SegmentId,
        IReadOnlyDictionary<long, string> HashBySequence,
        long HeadSequence,
        string HeadHash);

    public sealed record AuditAnchorVerification(
        bool Ok, IReadOnlyList<string> LinesArabic);

    public static class AuditExternalAnchor
    {
        public const int CurrentVersion = 1;
        public const string ChainData = "data";
        public const string ChainDevice = "device";
        public const string ChainExport = "export";

        private const string DigestDomain = "TRIPLEA-AUDIT-ANCHOR-V1";

        /// <summary>بناء مرساة من لقطات حالية (رؤوسها فقط تُحفظ).</summary>
        public static AuditAnchorDocument Build(
            IEnumerable<AuditChainSnapshot> snapshots,
            DateTime? createdAtUtc = null,
            string? machineName = null)
        {
            var heads = snapshots
                .Where(s => s.HeadSequence > 0
                            && !string.IsNullOrWhiteSpace(s.HeadHash))
                .Select(s => new AuditAnchorHead(
                    s.Chain, s.DeviceId, s.SegmentId,
                    s.HeadSequence, s.HeadHash,
                    s.HashBySequence.Count))
                .OrderBy(h => h.Chain, StringComparer.Ordinal)
                .ThenBy(h => h.DeviceId, StringComparer.Ordinal)
                .ThenBy(h => h.SegmentId, StringComparer.Ordinal)
                .ToList();
            var created = createdAtUtc ?? DateTime.UtcNow;
            string machine = machineName ?? Environment.MachineName;
            return new AuditAnchorDocument(
                CurrentVersion, created, machine, heads,
                ComputeDigest(CurrentVersion, created, machine, heads));
        }

        public static string Serialize(AuditAnchorDocument document) =>
            JsonSerializer.Serialize(document, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder
                    .UnsafeRelaxedJsonEscaping
            });

        /// <summary>
        /// قراءة مرساة من نص ملف مع تحقق كامل: إصدار معروف،
        /// رؤوس غير مكررة، بصمات سداسية عشرية، وبصمة وثيقة
        /// مطابقة — أي خلل خطأ عربي صريح لا مرساة نصف صالحة.
        /// </summary>
        public static bool TryParse(
            string? json, out AuditAnchorDocument? document,
            out string errorArabic)
        {
            document = null;
            errorArabic = string.Empty;
            if (string.IsNullOrWhiteSpace(json))
            {
                errorArabic = "ملف المرساة فارغ.";
                return false;
            }
            AuditAnchorDocument? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<AuditAnchorDocument>(json);
            }
            catch (JsonException)
            {
                errorArabic = "ملف المرساة ليس JSON صالحًا أو شكله مختلف.";
                return false;
            }
            if (parsed is null || parsed.Heads is null)
            {
                errorArabic = "ملف المرساة بلا رؤوس سلاسل.";
                return false;
            }
            if (parsed.Version != CurrentVersion)
            {
                errorArabic =
                    $"إصدار المرساة {parsed.Version} غير معروف لهذا البرنامج.";
                return false;
            }
            if (parsed.Heads.Count == 0)
            {
                errorArabic = "المرساة لا تحمل أي رأس سلسلة — لا تصلح مرجعًا.";
                return false;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var head in parsed.Heads)
            {
                string key = $"{head.Chain}|{head.DeviceId}|{head.SegmentId}";
                if (!seen.Add(key))
                {
                    errorArabic = $"رأس مكرر في المرساة: {Describe(head)}.";
                    return false;
                }
                if (head.Sequence <= 0 || head.Count <= 0
                    || !IsHexHash(head.Hash))
                {
                    errorArabic = $"رأس غير صالح في المرساة: {Describe(head)}.";
                    return false;
                }
            }
            string expected = ComputeDigest(
                parsed.Version, parsed.CreatedAtUtc,
                parsed.MachineName ?? string.Empty, parsed.Heads);
            if (!string.Equals(expected, parsed.Digest,
                    StringComparison.OrdinalIgnoreCase))
            {
                errorArabic =
                    "بصمة وثيقة المرساة لا تطابق محتواها — عُدّل الملف بعد إنشائه أو تلف.";
                return false;
            }
            document = parsed;
            return true;
        }

        /// <summary>
        /// التحقق من مرساة مقابل لقطات حالية: كل رأس مرساة
        /// يجب أن يوجد بنفس بصمته عند تسلسله؛ التقدم بعده
        /// طبيعي، والغياب/الرجوع/اختلاف البصمة فشل مسمى.
        /// سلاسل حالية غير موجودة في المرساة (مقطع جديد بعد
        /// استعادة مثلًا) تُعلن ولا تُفشل وحدها.
        /// </summary>
        public static AuditAnchorVerification Verify(
            AuditAnchorDocument anchor,
            IEnumerable<AuditChainSnapshot> current)
        {
            var snapshots = current.ToList();
            var lines = new List<string>();
            bool ok = true;
            foreach (var head in anchor.Heads)
            {
                var snapshot = snapshots.FirstOrDefault(s =>
                    s.Chain == head.Chain
                    && s.DeviceId == head.DeviceId
                    && s.SegmentId == head.SegmentId);
                if (snapshot is null)
                {
                    ok = false;
                    lines.Add(
                        $"✗ {Describe(head)}: السلسلة غائبة كليًا الآن — رجوع للخلف أو حذف.");
                    continue;
                }
                if (snapshot.HeadSequence < head.Sequence)
                {
                    ok = false;
                    lines.Add(
                        $"✗ {Describe(head)}: الحالية عند التسلسل " +
                        $"{snapshot.HeadSequence} فقط — رجعت للخلف عن المرساة.");
                    continue;
                }
                if (!snapshot.HashBySequence.TryGetValue(
                        head.Sequence, out string? hashAt)
                    || !string.Equals(hashAt, head.Hash,
                        StringComparison.OrdinalIgnoreCase))
                {
                    ok = false;
                    lines.Add(
                        $"✗ {Describe(head)}: بصمة التسلسل {head.Sequence} " +
                        "الحالية مختلفة — استُبدلت السلسلة أو عُبث بها.");
                    continue;
                }
                lines.Add(snapshot.HeadSequence == head.Sequence
                    ? $"✓ {Describe(head)}: مطابقة تمامًا."
                    : $"✓ {Describe(head)}: رأس المرساة ثابت، والسلسلة تقدمت إلى {snapshot.HeadSequence}.");
            }
            foreach (var snapshot in snapshots.Where(s =>
                         s.HeadSequence > 0 && !anchor.Heads.Any(h =>
                             h.Chain == s.Chain
                             && h.DeviceId == s.DeviceId
                             && h.SegmentId == s.SegmentId)))
            {
                lines.Add(
                    $"ℹ سلسلة {ChainNameArabic(snapshot.Chain)} " +
                    $"({Short(snapshot.DeviceId)}/{Short(snapshot.SegmentId)}) " +
                    $"عند التسلسل {snapshot.HeadSequence} ليست في المرساة " +
                    "(بدأت بعدها غالبًا) — جدّد المرساة لتشملها.");
            }
            lines.Add(ok
                ? "المرساة الخارجية مطابقة: لم ترجع أي سلسلة مرساة للخلف ولم تُستبدل."
                : "المرساة الخارجية غير مطابقة — راجع الأسطر ✗ قبل أي اعتماد على السجل.");
            return new AuditAnchorVerification(ok, lines);
        }

        /// <summary>
        /// لقطات السلاسل الثلاث الحالية قراءة فقط: بيانات من
        /// القاعدة، وأحداث جهاز وتصدير من ملفيهما. سجل
        /// التصدير بلا تسلسل داخلي فيُرقَّم بترتيب الملف
        /// (تسلسل المرساة = عدد الأسطر عند رأسها).
        /// </summary>
        public static IReadOnlyList<AuditChainSnapshot> CollectCurrent(
            AppDbContext? context,
            DeviceAuditLog? deviceLog = null,
            ExportAuditLog? exportLog = null)
        {
            var snapshots = new List<AuditChainSnapshot>();
            if (context is not null)
            {
                var entries = context.AuditEntries.AsNoTracking().ToList();
                foreach (var segment in entries.GroupBy(
                             e => (e.DeviceId, e.SegmentId)))
                {
                    var bySequence = segment
                        .GroupBy(e => e.Sequence)
                        .ToDictionary(g => g.Key, g => g.First().Hash);
                    long head = bySequence.Count == 0
                        ? 0 : bySequence.Keys.Max();
                    snapshots.Add(new AuditChainSnapshot(
                        ChainData, segment.Key.DeviceId,
                        segment.Key.SegmentId, bySequence, head,
                        head > 0 ? bySequence[head] : string.Empty));
                }
            }
            var deviceEntries = (deviceLog ?? DeviceAuditLog.Default)
                .ReadAll(out _);
            foreach (var segment in deviceEntries.GroupBy(
                         e => (e.DeviceId, e.SegmentId)))
            {
                var bySequence = segment
                    .GroupBy(e => e.Sequence)
                    .ToDictionary(g => g.Key, g => g.First().Hash);
                long head = bySequence.Count == 0
                    ? 0 : bySequence.Keys.Max();
                snapshots.Add(new AuditChainSnapshot(
                    ChainDevice, segment.Key.DeviceId,
                    segment.Key.SegmentId, bySequence, head,
                    head > 0 ? bySequence[head] : string.Empty));
            }
            var exportEntries = (exportLog ?? ExportAuditLog.Default)
                .ReadAll(out _);
            if (exportEntries.Count > 0)
            {
                var bySequence = new Dictionary<long, string>();
                for (int i = 0; i < exportEntries.Count; i++)
                    bySequence[i + 1L] = exportEntries[i].Hash;
                snapshots.Add(new AuditChainSnapshot(
                    ChainExport, string.Empty, string.Empty,
                    bySequence, exportEntries.Count,
                    exportEntries[^1].Hash));
            }
            return snapshots;
        }

        public static string ChainNameArabic(string chain) => chain switch
        {
            ChainData => "تغييرات البيانات",
            ChainDevice => "أحداث الجهاز",
            ChainExport => "الطباعة والتصدير",
            _ => chain
        };

        private static string Describe(AuditAnchorHead head) =>
            $"سلسلة {ChainNameArabic(head.Chain)}" +
            (string.IsNullOrEmpty(head.DeviceId)
                ? string.Empty
                : $" ({Short(head.DeviceId)}/{Short(head.SegmentId)})") +
            $" عند التسلسل {head.Sequence}";

        private static string Short(string id) =>
            id.Length > 8 ? id[..8] : id;

        private static bool IsHexHash(string? hash) =>
            !string.IsNullOrWhiteSpace(hash)
            && hash.Length == 64
            && hash.All(c => c is >= '0' and <= '9'
                             or >= 'a' and <= 'f'
                             or >= 'A' and <= 'F');

        private static string ComputeDigest(
            int version, DateTime createdAtUtc, string machineName,
            IReadOnlyList<AuditAnchorHead> heads)
        {
            var fields = new List<string?>
            {
                version.ToString(CultureInfo.InvariantCulture),
                createdAtUtc.ToUniversalTime()
                    .ToString("o", CultureInfo.InvariantCulture),
                machineName
            };
            foreach (var head in heads
                         .OrderBy(h => h.Chain, StringComparer.Ordinal)
                         .ThenBy(h => h.DeviceId, StringComparer.Ordinal)
                         .ThenBy(h => h.SegmentId, StringComparer.Ordinal))
            {
                fields.Add(head.Chain);
                fields.Add(head.DeviceId);
                fields.Add(head.SegmentId);
                fields.Add(head.Sequence.ToString(
                    CultureInfo.InvariantCulture));
                fields.Add(head.Hash.ToLowerInvariant());
                fields.Add(head.Count.ToString(
                    CultureInfo.InvariantCulture));
            }
            return AuditHashChain.Compute(DigestDomain, fields.ToArray());
        }
    }
}
