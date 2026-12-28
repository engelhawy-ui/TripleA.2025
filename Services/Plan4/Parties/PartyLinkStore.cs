// خطة 4 — مهمة 35: حفظ روابط دمج الأطراف دائمًا بلا
// Migration جديدة، في جدول AppMetaEntries القائم (مفتاح/
// قيمة، يسافر مع ملف القاعدة في النسخ والمزامنة) بنفس
// نمط ModuleStateStore (مهمة 34): قيمة مقسّمة على صفوف
// لا تتجاوز حدّ العمود المعلن (500).
//
// المحفوظ هنا روابط العرض فقط (ممتص ← ناجٍ وسبب ومعتمِد
// وتاريخ). لا سجل مصدر يُعدَّل أو يُحذف، ولا مرجعية
// مالية تُعاد توجيهها؛ حذف رابط يعيد عرض الطرفين
// منفصلين كما كانا قبل الدمج حرفيًا.
using System.Globalization;

namespace SimpleAccountingAppNew.Services.Plan4.Parties
{
    /// <summary>حصيلة تحميل الروابط المحفوظة ومشاكلها إن وجدت.</summary>
    public sealed record PartyLinkLoadResult(
        IReadOnlyList<PartyLink> Links,
        IReadOnlyList<string> Problems);

    public static class PartyLinkStore
    {
        /// <summary>بادئة مفاتيح روابط الأطراف في AppMetaEntries.</summary>
        public const string KeyPrefix = "plan4.party-links.v1.";

        // حدّ AppMetaEntry.Value المعلن 500؛ هامش أمان للتقسيم.
        private const int ChunkLength = 480;

        /// <summary>
        /// ترميز الروابط إلى أجزاء قيمة لا يتجاوز أيٌّ منها
        /// حدّ العمود. الصيغة: v1 ثم سطر لكل رابط
        /// (ممتص، ناجٍ، تاريخ ISO، معتمِد، سبب) مفصولة
        /// بعلامات جدولة بعد تهريب النصوص الحرة، بترتيب
        /// الممتص الثابت حتى لا يتغير الترميز بلا تغيير معنى.
        /// </summary>
        public static IReadOnlyList<string> Encode(
            IReadOnlyList<PartyLink> links)
        {
            ArgumentNullException.ThrowIfNull(links);
            var lines = new List<string> { "v1" };
            foreach (var link in links.OrderBy(
                         l => l.AbsorbedKey, StringComparer.Ordinal))
            {
                lines.Add(string.Join("\t",
                    link.AbsorbedKey,
                    link.SurvivorKey,
                    link.ApprovedAt.ToString(
                        "o", CultureInfo.InvariantCulture),
                    Uri.EscapeDataString(link.ApprovedBy ?? string.Empty),
                    Uri.EscapeDataString(link.Reason ?? string.Empty)));
            }
            var payload = string.Join("\n", lines);
            var chunks = new List<string>();
            for (var i = 0; i < payload.Length; i += ChunkLength)
                chunks.Add(payload.Substring(
                    i, Math.Min(ChunkLength, payload.Length - i)));
            if (chunks.Count == 0) chunks.Add(string.Empty);
            return chunks;
        }

        /// <summary>فكّ ترميز Encode بعد تجميع الأجزاء؛ false لصيغة تالفة.</summary>
        public static bool TryDecode(
            string? payload, out IReadOnlyList<PartyLink> links)
        {
            links = Array.Empty<PartyLink>();
            if (string.IsNullOrEmpty(payload)) return false;
            var lines = payload.Split('\n');
            if (lines.Length == 0 || lines[0] != "v1") return false;
            var parsed = new List<PartyLink>();
            for (var i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                var parts = lines[i].Split('\t');
                if (parts.Length != 5
                    || !PartySourceKinds.TryParseKey(
                        parts[0], out _, out _)
                    || !PartySourceKinds.TryParseKey(
                        parts[1], out _, out _)
                    || !DateTimeOffset.TryParseExact(
                        parts[2], "o", CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var approvedAt))
                    return false;
                parsed.Add(new PartyLink(
                    parts[0], parts[1],
                    Uri.UnescapeDataString(parts[4]),
                    Uri.UnescapeDataString(parts[3]),
                    approvedAt));
            }
            links = parsed;
            return true;
        }

        /// <summary>
        /// تحميل الروابط المحفوظة. غياب الصفوف يعني لا
        /// روابط بعد (كل سجل طرف وحده كما اليوم)، وتلف
        /// الترميز مشكلة معلنة بلا روابط مطبقة — لا انهيار
        /// ولا دمج صامت ببيانات مشكوك فيها.
        /// </summary>
        public static PartyLinkLoadResult Load(AppDbContext db)
        {
            ArgumentNullException.ThrowIfNull(db);
            var rows = db.AppMetaEntries
                .Where(e => e.Key.StartsWith(KeyPrefix)).ToList()
                .Select(e => (Index: ChunkIndex(e.Key), e.Value))
                .Where(r => r.Index >= 0)
                .OrderBy(r => r.Index).ToList();
            if (rows.Count == 0)
                return new PartyLinkLoadResult(
                    Array.Empty<PartyLink>(), Array.Empty<string>());
            var payload = string.Concat(rows.Select(r => r.Value));
            return TryDecode(payload, out var links)
                ? new PartyLinkLoadResult(links, Array.Empty<string>())
                : new PartyLinkLoadResult(
                    Array.Empty<PartyLink>(),
                    new[]
                    {
                        "روابط دمج الأطراف المحفوظة تالفة الصيغة؛ "
                        + "لم يُطبق أي رابط، والسجلات المصدر كما هي."
                    });
        }

        /// <summary>
        /// حفظ مجموعة الروابط كاملة وحذف الأجزاء الزائدة من
        /// حفظ سابق أطول. يعيد عدد الصفوف المكتوبة.
        /// </summary>
        public static int Save(
            AppDbContext db, IReadOnlyList<PartyLink> links)
        {
            ArgumentNullException.ThrowIfNull(db);
            var chunks = Encode(links);
            var existing = db.AppMetaEntries
                .Where(e => e.Key.StartsWith(KeyPrefix)).ToList();
            var now = DateTime.Now;
            for (var i = 0; i < chunks.Count; i++)
            {
                var key = KeyPrefix + i;
                var row = existing.FirstOrDefault(e => e.Key == key);
                if (row is null)
                    db.AppMetaEntries.Add(new AppMetaEntry
                    {
                        Key = key, Value = chunks[i], LastUpdated = now
                    });
                else
                {
                    row.Value = chunks[i];
                    row.LastUpdated = now;
                }
            }
            var wanted = new HashSet<string>(
                chunks.Select((_, i) => KeyPrefix + i),
                StringComparer.Ordinal);
            foreach (var stale in existing.Where(
                         e => !wanted.Contains(e.Key)))
                db.AppMetaEntries.Remove(stale);
            db.SaveChanges();
            return chunks.Count;
        }

        /// <summary>
        /// إضافة رابط أو استبدال رابط الممتص نفسه برابط
        /// أحدث (إعادة توجيه صريحة)، مع إبقاء بقية الروابط.
        /// </summary>
        public static IReadOnlyList<PartyLink> AddLink(
            AppDbContext db, PartyLink link)
        {
            ArgumentNullException.ThrowIfNull(link);
            var current = Load(db).Links
                .Where(l => !string.Equals(
                    l.AbsorbedKey, link.AbsorbedKey,
                    StringComparison.Ordinal))
                .ToList();
            current.Add(link);
            Save(db, current);
            return current;
        }

        /// <summary>
        /// فكّ رابط ممتص بعينه؛ true إن وُجد وفُكّ. فكّ
        /// الرابط هو التراجع الكامل عن الدمج لأن السجلات
        /// المصدر لم تتغير أصلًا.
        /// </summary>
        public static bool RemoveLink(AppDbContext db, string absorbedKey)
        {
            var current = Load(db).Links.ToList();
            var removed = current.RemoveAll(l => string.Equals(
                l.AbsorbedKey, absorbedKey, StringComparison.Ordinal));
            if (removed == 0) return false;
            Save(db, current);
            return true;
        }

        private static int ChunkIndex(string key) =>
            key.StartsWith(KeyPrefix, StringComparison.Ordinal)
            && int.TryParse(key.Substring(KeyPrefix.Length),
                out var index)
                ? index
                : -1;
    }
}
