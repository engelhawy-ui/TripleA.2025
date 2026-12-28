// خطة 4 — مهمة 34: حفظ حالة تفعيل المديولات لكل مكتب دائمًا
// بلا Migration جديدة، في جدول AppMetaEntries القائم
// (مفتاح/قيمة، يسافر مع ملف القاعدة في النسخ والمزامنة):
// مفتاح لكل مكتب مشتق ببصمة معرّفه، والقيمة ترميز مضغوط
// للاختيارات الصريحة وحدها (ExportOfficeState) مقسّمًا على
// صفوف لا تتجاوز حدّ القيمة المعلن (500) عند الحاجة.
//
// هذا المخزن في طبقة الخدمة لا في الصفحة: بوابة الإنفاذ
// (ModuleShellGate) وصفحة المديولات تقرآن وتكتبان من هنا
// وحده، فلا نسختان من الترميز ولا من قاعدة المفتاح.
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    /// <summary>حصيلة تحميل حالة محفوظة لمكتب إلى سجلّ مديولات.</summary>
    public sealed record ModuleStateLoadResult(
        bool Found, int Applied, int Ignored,
        IReadOnlyList<string> Problems);

    public static class ModuleStateStore
    {
        /// <summary>بادئة مفاتيح حالة المديولات في AppMetaEntries.</summary>
        public const string KeyPrefix = "plan4.modules.v1.";

        // حدّ AppMetaEntry.Value المعلن 500؛ هامش أمان للتقسيم.
        private const int ChunkLength = 480;

        /// <summary>
        /// قاعدة مفتاح مكتب: بصمة قصيرة لمعرّفه حتى لا يكسر طول
        /// المعرّف أو حروفه حدّ المفتاح (100) ولا يتصادم مكتبان
        /// بمعرّفين مختلفين في صف واحد عمليًا. المعرّف نفسه
        /// محفوظ داخل القيمة للمراجعة.
        /// </summary>
        public static string KeyBase(string officeId)
        {
            var office = (officeId ?? string.Empty).Trim();
            if (office.Length == 0)
                throw new ArgumentException(
                    "معرّف مكتب مطلوب غير فارغ.", nameof(officeId));
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(office));
            return KeyPrefix
                   + Convert.ToHexString(hash).Substring(0, 16)
                         .ToLowerInvariant() + ".";
        }

        /// <summary>
        /// ترميز حالة مكتب إلى أجزاء قيمة لا يتجاوز أيٌّ منها
        /// حدّ العمود. الصيغة: v1 ثم معرّف المكتب ثم
        /// key=1/key=0 مفصولة بـ؛ بترتيب المفاتيح.
        /// </summary>
        public static IReadOnlyList<string> Encode(
            string officeId, IReadOnlyDictionary<string, bool> state)
        {
            ArgumentNullException.ThrowIfNull(state);
            var entries = state
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Key + "=" + (pair.Value ? "1" : "0"));
            var payload = "v1\n" + (officeId ?? string.Empty).Trim()
                          + "\n" + string.Join(";", entries);
            var chunks = new List<string>();
            for (var i = 0; i < payload.Length; i += ChunkLength)
                chunks.Add(payload.Substring(
                    i, Math.Min(ChunkLength, payload.Length - i)));
            if (chunks.Count == 0) chunks.Add(string.Empty);
            return chunks;
        }

        /// <summary>فكّ ترميز Encode بعد تجميع الأجزاء.</summary>
        public static bool TryDecode(
            string? payload, out string officeId,
            out IReadOnlyDictionary<string, bool> state)
        {
            officeId = string.Empty;
            state = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(payload)) return false;
            var lines = payload.Split('\n');
            if (lines.Length != 3 || lines[0] != "v1"
                || lines[1].Trim().Length == 0)
                return false;
            var parsed = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (lines[2].Length > 0)
            {
                foreach (var entry in lines[2].Split(';'))
                {
                    var parts = entry.Split('=');
                    if (parts.Length != 2 || parts[0].Length == 0
                        || parts[1] is not ("0" or "1"))
                        return false;
                    parsed[parts[0]] = parts[1] == "1";
                }
            }
            officeId = lines[1].Trim();
            state = parsed;
            return true;
        }

        /// <summary>
        /// حفظ اختيارات مكتب الصريحة في AppMetaEntries وحذف
        /// الأجزاء الزائدة من حفظ سابق أطول. يعيد عدد الصفوف.
        /// </summary>
        public static int Save(
            AppDbContext db, string officeId, ModuleRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(registry);
            var keyBase = KeyBase(officeId);
            var chunks = Encode(
                officeId, registry.ExportOfficeState(officeId));
            var existing = db.AppMetaEntries
                .Where(e => e.Key.StartsWith(keyBase)).ToList();
            var now = DateTime.Now;
            for (var i = 0; i < chunks.Count; i++)
            {
                var key = keyBase + i;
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
            foreach (var stale in existing.Where(e =>
                         !chunks.Select((_, i) => keyBase + i)
                             .Contains(e.Key)))
                db.AppMetaEntries.Remove(stale);
            db.SaveChanges();
            return chunks.Count;
        }

        /// <summary>
        /// تحميل حالة مكتب محفوظة إلى السجلّ. مفاتيح مديولات
        /// لم تعد مسجلة (أو تعطيل أساسي محفوظ) تُتجاهل وتُعدّ
        /// بدل رفض الحالة كلها؛ الباقي يمرّ بحارس الاستيراد
        /// الذرّي نفسه فلا حالة متناقضة تدخل.
        /// </summary>
        public static ModuleStateLoadResult Load(
            AppDbContext db, string officeId, ModuleRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(registry);
            var keyBase = KeyBase(officeId);
            var rows = db.AppMetaEntries
                .Where(e => e.Key.StartsWith(keyBase)).ToList()
                .Select(e => (Index: ChunkIndex(keyBase, e.Key), e.Value))
                .Where(r => r.Index >= 0)
                .OrderBy(r => r.Index).ToList();
            if (rows.Count == 0)
                return new ModuleStateLoadResult(
                    false, 0, 0, Array.Empty<string>());
            var payload = string.Concat(rows.Select(r => r.Value));
            if (!TryDecode(payload, out var storedOffice,
                    out var stored)
                || !string.Equals(storedOffice, officeId.Trim(),
                    StringComparison.Ordinal))
                return new ModuleStateLoadResult(true, 0, 0,
                    new[] { "الحالة المحفوظة تالفة أو لمكتب آخر؛ لم تُطبق." });

            var applicable = new Dictionary<string, bool>(
                StringComparer.Ordinal);
            var ignored = 0;
            foreach (var pair in stored)
            {
                if (!registry.TryGetModule(pair.Key, out var module)
                    || module is null
                    || (module.IsCore && !pair.Value))
                    ignored++;
                else
                    applicable[pair.Key] = pair.Value;
            }
            var result = registry.ImportOfficeState(officeId, applicable);
            return result.Success
                ? new ModuleStateLoadResult(
                    true, applicable.Count, ignored,
                    Array.Empty<string>())
                : new ModuleStateLoadResult(true, 0, ignored,
                    result.Problems
                        .Select(DescribeEnablementProblem).ToList());
        }

        private static int ChunkIndex(string keyBase, string key) =>
            key.StartsWith(keyBase, StringComparison.Ordinal)
            && int.TryParse(key.Substring(keyBase.Length), out var index)
                ? index
                : -1;

        /// <summary>شرح عربي لسبب رفض تفعيل/تعطيل أو استيراد حالة.</summary>
        public static string DescribeEnablementProblem(
            (ModuleEnablementError Error, string RelatedModuleKey) problem) =>
            problem.Error switch
            {
                ModuleEnablementError.UnknownModule =>
                    $"المديول «{problem.RelatedModuleKey}» غير مسجل",
                ModuleEnablementError.CoreModuleCannotBeDisabled =>
                    $"«{problem.RelatedModuleKey}» أساسي لا يُعطَّل لأي مكتب",
                ModuleEnablementError.DependencyNotRegistered =>
                    $"التبعية «{problem.RelatedModuleKey}» غير مسجلة",
                ModuleEnablementError.DependencyNotEnabled =>
                    $"التبعية «{problem.RelatedModuleKey}» معطّلة لهذا المكتب — فعّلها أولًا",
                ModuleEnablementError.DependencyCycle =>
                    $"دورة تبعيات تشمل «{problem.RelatedModuleKey}»",
                ModuleEnablementError.HasEnabledDependents =>
                    $"«{problem.RelatedModuleKey}» مفعّل ويعتمد عليه — عطّله أولًا",
                _ => problem.Error.ToString(),
            };
    }
}
