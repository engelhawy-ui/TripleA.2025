// خطة 4 — مهمتا 27 و30: حفظ دائم لأقسام Plan4 التي لا
// كيان EF لها بعد (أكواد ضريبية، تسوية، رسومات مضبوطة،
// معاملات تراخيص، مسودة مسير رواتب، حزم إقفال مجمدة)
// داخل جدول AppMetaEntries القائم بلا Migration جديدة،
// على سابقة ModuleStateStore نفسها: مفتاح لكل قسم وقيمة
// JSON مقسّمة على صفوف لا تتجاوز حدّ العمود المعلن
// (500). تسافر مع ملف القاعدة في النسخ والمزامنة، فما
// يُحفظ هنا يبقى بعد إغلاق الصفحة والبرنامج وإعادة
// فتحهما. هذا المخزن ترميز وتخزين فقط؛ شكل كل قسم
// وصلاحيته مسؤولية صفحته وخدمته، ولا يُدّعى هنا أن
// JSON في جدول إعدادات بديل نهائي عن كيانات مخصصة —
// هو حفظ فعلي صادق حتى تُبنى تلك الكيانات، لا ذاكرة
// جلسة متنكرة في صورة حفظ.
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services.Plan4.Persistence
{
    public static class Plan4MetaJsonStore
    {
        /// <summary>بادئة مفاتيح أقسام Plan4 في AppMetaEntries.</summary>
        public const string KeyPrefix = "plan4.section.v1.";

        // حدّ AppMetaEntry.Value المعلن 500؛ هامش أمان للتقسيم.
        private const int ChunkLength = 480;

        /// <summary>قاعدة مفتاح قسم بعينه (بلا رقم الجزء).</summary>
        public static string KeyBase(string section)
        {
            string name = (section ?? string.Empty).Trim();
            if (name.Length == 0 || name.Length > 60
                || name.Any(c => !(char.IsLetterOrDigit(c)
                    || c == '-' || c == '_' || c == '.')))
                throw new ArgumentException(
                    "اسم قسم Plan4 غير صالح لمفتاح الحفظ.",
                    nameof(section));
            return KeyPrefix + name + ".";
        }

        /// <summary>
        /// تقسيم قيمة إلى أجزاء لا يتجاوز أيٌّ منها حدّ
        /// العمود؛ القيمة الفارغة جزء واحد فارغ.
        /// </summary>
        public static IReadOnlyList<string> EncodeChunks(
            string? payload)
        {
            string text = payload ?? string.Empty;
            var chunks = new List<string>();
            for (int i = 0; i < text.Length; i += ChunkLength)
                chunks.Add(text.Substring(
                    i, Math.Min(ChunkLength, text.Length - i)));
            if (chunks.Count == 0) chunks.Add(string.Empty);
            return chunks;
        }

        /// <summary>تجميع أجزاء EncodeChunks بترتيبها.</summary>
        public static string JoinChunks(
            IEnumerable<string> chunks) =>
            string.Concat(chunks);

        /// <summary>تسلسل قيمة قسم إلى JSON.</summary>
        public static string Serialize<T>(T value) =>
            JsonSerializer.Serialize(value);

        /// <summary>
        /// فكّ JSON قسم؛ الفارغ أو الفاسد يرجع false بسبب
        /// ظاهر ولا يُستبدل ببيانات بديلة.
        /// </summary>
        public static bool TryDeserialize<T>(
            string? payload, out T? value, out string? error)
        {
            value = default;
            error = null;
            if (string.IsNullOrWhiteSpace(payload))
            {
                error = "لا قيمة محفوظة لهذا القسم بعد.";
                return false;
            }
            try
            {
                value = JsonSerializer.Deserialize<T>(payload);
                if (value is null)
                {
                    error = "القيمة المحفوظة لهذا القسم فارغة.";
                    return false;
                }
                return true;
            }
            catch (JsonException ex)
            {
                error = "القيمة المحفوظة لهذا القسم غير "
                    + "قابلة للقراءة: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// حفظ قيمة قسم دائمًا وحذف الأجزاء الزائدة من حفظ
        /// سابق أطول. قيمة فارغة تعني حذف القسم كله.
        /// يعيد عدد الصفوف المكتوبة.
        /// </summary>
        public static int Save(
            AppDbContext db, string section, string? payload)
        {
            ArgumentNullException.ThrowIfNull(db);
            string keyBase = KeyBase(section);
            var existing = db.AppMetaEntries
                .Where(e => e.Key.StartsWith(keyBase)).ToList();
            if (string.IsNullOrEmpty(payload))
            {
                foreach (var stale in existing)
                    db.AppMetaEntries.Remove(stale);
                db.SaveChanges();
                return 0;
            }
            var chunks = EncodeChunks(payload);
            var now = DateTime.Now;
            for (int i = 0; i < chunks.Count; i++)
            {
                string key = keyBase + i;
                var row = existing.FirstOrDefault(
                    e => e.Key == key);
                if (row is null)
                    db.AppMetaEntries.Add(new AppMetaEntry
                    {
                        Key = key,
                        Value = chunks[i],
                        LastUpdated = now
                    });
                else
                {
                    row.Value = chunks[i];
                    row.LastUpdated = now;
                }
            }
            foreach (var stale in existing.Where(e =>
                         !chunks.Select((_, i) => keyBase + i)
                             .Contains(e.Key)))
                db.AppMetaEntries.Remove(stale);
            db.SaveChanges();
            return chunks.Count;
        }

        /// <summary>
        /// قراءة قيمة قسم محفوظة؛ null إن لم يُحفظ بعد.
        /// جزء ناقص أو مفتاح فاسد خطأ صريح لا قيمة ناقصة
        /// تُعرض كأنها كاملة.
        /// </summary>
        public static string? Load(AppDbContext db, string section)
        {
            ArgumentNullException.ThrowIfNull(db);
            string keyBase = KeyBase(section);
            var rows = db.AppMetaEntries.AsNoTracking()
                .Where(e => e.Key.StartsWith(keyBase)).ToList();
            if (rows.Count == 0) return null;
            var parts = new List<(int Index, string Value)>();
            foreach (var row in rows)
            {
                string suffix = row.Key.Substring(keyBase.Length);
                if (!int.TryParse(suffix, out int index)
                    || index < 0)
                    throw new InvalidOperationException(
                        "مفتاح حفظ فاسد لقسم Plan4: " + row.Key);
                parts.Add((index, row.Value));
            }
            parts.Sort((a, b) => a.Index.CompareTo(b.Index));
            for (int i = 0; i < parts.Count; i++)
                if (parts[i].Index != i)
                    throw new InvalidOperationException(
                        "حفظ قسم Plan4 ناقص الجزء " + i
                        + "؛ لا تُعرض قيمة جزئية كأنها كاملة.");
            return JoinChunks(parts.Select(p => p.Value));
        }
    }
}
