// FormDraftStore.cs
// مسودات النماذج: حفظ ما كتبه المستخدم في نموذج
// لم يُحفظ بعد، واستعادته عند فتح النموذج نفسه من جديد —
// انقطاع كهرباء أو إغلاق بالخطأ لا يضيّع إدخالًا طويلًا.
//
// حدود صارمة مقصودة:
// - المسودة ليست سجلًا: لا تدخل قاعدة البيانات ولا المزامنة
//   ولا الخزينة، وتُحذف عند الحفظ الناجح أو التجاهل الصريح.
// - ملف محلي واحد لكل (مستخدم × نموذج × كيان) تحت مجلد بيانات
//   المستخدم، بكتابة ذرية (مؤقت ثم استبدال) فلا مسودة نصف
//   مكتوبة عند انقطاع.
// - حقول سرية ممنوعة بالاسم (كلمة مرور/رمز/مفتاح) — تُرفض
//   المسودة كلها إن حملت حقلًا كذلك، لا تُحفظ منقوصة بصمت.
// - انتهاء صلاحية: مسودة أقدم من الحد تُعدّ منتهية ولا تُستعاد
//   (بيانات قديمة أخطر من لا شيء)، وتُحذف عند اكتشافها.
// - الاستعادة لا تفرض شيئًا: الشاشة تسأل المستخدم أولًا
//   («وجدت مسودة من … استعدها؟») ثم تملأ الحقول، والحفظ
//   يمر بمسار الحفظ الأصلي بصلاحياته ومراياه كالمعتاد.
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services.Entry
{
    /// <summary>
    /// مسودة نموذج: حقول نصية كما كُتبت (النموذج يحوّل عند
    /// الاستعادة بمساره المعتاد)، مع صاحبها ووقتها وإصدار شكلها.
    /// </summary>
    public sealed record FormDraft(
        string FormKey,
        string EntityKey,
        int UserKey,
        DateTime SavedAtUtc,
        int ShapeVersion,
        IReadOnlyDictionary<string, string> Fields);

    /// <summary>نتيجة محاولة استعادة مسودة.</summary>
    public enum FormDraftLookup
    {
        /// <summary>لا مسودة محفوظة لهذا النموذج/الكيان/المستخدم.</summary>
        None,

        /// <summary>مسودة صالحة جاهزة لعرضها على المستخدم.</summary>
        Found,

        /// <summary>وُجدت لكنها منتهية الصلاحية وحُذفت.</summary>
        Expired,

        /// <summary>وُجدت لكنها تالفة/بشكل لا يُقرأ وحُذفت.</summary>
        Corrupt
    }

    public sealed record FormDraftResult(
        FormDraftLookup Lookup, FormDraft? Draft);

    /// <summary>
    /// مخزن مسودات ملفي محلي. المجلد يُحقن (الاختبارات تمرر
    /// مؤقتًا)، والافتراضي تحت LocalAppData بجانب بيانات
    /// المستخدم لا داخل مجلد التثبيت.
    /// </summary>
    public sealed class FormDraftStore
    {
        /// <summary>إصدار شكل المسودة الحالي؛ رفعه يُبطل القديم بأمان.</summary>
        public const int CurrentShapeVersion = 1;

        /// <summary>أقصى عمر مسودة قبل اعتبارها منتهية.</summary>
        public static readonly TimeSpan DefaultMaxAge =
            TimeSpan.FromDays(7);

        private readonly string _directory;
        private readonly TimeSpan _maxAge;
        private readonly Func<DateTime> _utcNow;

        public FormDraftStore(
            string? directory = null,
            TimeSpan? maxAge = null,
            Func<DateTime>? utcNow = null)
        {
            _directory = directory ?? DefaultDirectory();
            _maxAge = maxAge ?? DefaultMaxAge;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        // عبر AppProfile وحده: الحقيقي يبقى في
        // TripleA_UserData\form-drafts حرفيًا، والتجريبي
        // (برتابل وغيره) داخل جذره المعزول — لا قراءة ولا
        // كتابة لمسودات المكتب من التجربة.
        public static string DefaultDirectory() =>
            AppProfile.LocalPath("form-drafts");

        /// <summary>
        /// حفظ مسودة (استبدال أي مسودة سابقة للنموذج نفسه).
        /// يرفض الحقول السرية بالاسم والمسودة الفارغة تمامًا،
        /// ويعيد المسودة كما حُفظت بوقتها.
        /// </summary>
        public FormDraft Save(
            string formKey, string entityKey, int userKey,
            IReadOnlyDictionary<string, string> fields)
        {
            ValidateKey(formKey, nameof(formKey));
            ValidateKey(entityKey, nameof(entityKey));
            if (userKey <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(userKey), "مسودة بلا مستخدم معروف لا تُحفظ.");
            if (fields == null || fields.Count == 0
                || fields.Values.All(string.IsNullOrWhiteSpace))
                throw new ArgumentException(
                    "مسودة فارغة لا تُحفظ — لا شيء لاستعادته.",
                    nameof(fields));
            string? secret = fields.Keys.FirstOrDefault(IsSecretFieldName);
            if (secret != null)
                throw new ArgumentException(
                    $"الحقل «{secret}» يبدو سريًا ولا يدخل مسودة محفوظة على القرص أبدًا.",
                    nameof(fields));

            var draft = new FormDraft(
                formKey.Trim(), entityKey.Trim(), userKey,
                _utcNow(), CurrentShapeVersion,
                new Dictionary<string, string>(fields));
            Directory.CreateDirectory(_directory);
            string path = PathFor(draft.FormKey, draft.EntityKey, userKey);
            string temp = path + ".tmp";
            File.WriteAllText(temp,
                JsonSerializer.Serialize(DraftFile.From(draft)),
                Encoding.UTF8);
            File.Move(temp, path, overwrite: true);
            return draft;
        }

        /// <summary>
        /// البحث عن مسودة صالحة: المنتهية والتالفة تُحذفان
        /// وتُبلَّغان بحالتهما، ولا تُستعاد مسودة مستخدم آخر
        /// أو شكل أقدم/أحدث من الحالي.
        /// </summary>
        public FormDraftResult TryLoad(
            string formKey, string entityKey, int userKey)
        {
            ValidateKey(formKey, nameof(formKey));
            ValidateKey(entityKey, nameof(entityKey));
            string path = PathFor(formKey.Trim(), entityKey.Trim(), userKey);
            if (!File.Exists(path))
                return new FormDraftResult(FormDraftLookup.None, null);

            FormDraft? draft;
            try
            {
                draft = JsonSerializer.Deserialize<DraftFile>(
                    File.ReadAllText(path, Encoding.UTF8))?.ToDraft();
            }
            catch (Exception ex) when (
                ex is JsonException or IOException
                or UnauthorizedAccessException)
            {
                TryDelete(path);
                return new FormDraftResult(FormDraftLookup.Corrupt, null);
            }

            if (draft == null
                || draft.ShapeVersion != CurrentShapeVersion
                || draft.UserKey != userKey
                || draft.Fields == null || draft.Fields.Count == 0)
            {
                TryDelete(path);
                return new FormDraftResult(FormDraftLookup.Corrupt, null);
            }
            if (_utcNow() - draft.SavedAtUtc > _maxAge
                || draft.SavedAtUtc > _utcNow().AddMinutes(5))
            {
                TryDelete(path);
                return new FormDraftResult(FormDraftLookup.Expired, null);
            }
            return new FormDraftResult(FormDraftLookup.Found, draft);
        }

        /// <summary>حذف مسودة (بعد حفظ ناجح أو تجاهل صريح). غيابها ليس خطأ.</summary>
        public void Delete(string formKey, string entityKey, int userKey)
        {
            ValidateKey(formKey, nameof(formKey));
            ValidateKey(entityKey, nameof(entityKey));
            TryDelete(PathFor(formKey.Trim(), entityKey.Trim(), userKey));
        }

        /// <summary>اسم حقل يبدو سريًا فلا يدخل مسودة أبدًا.</summary>
        public static bool IsSecretFieldName(string? fieldName)
        {
            if (string.IsNullOrWhiteSpace(fieldName))
                return false;
            string name = fieldName.Trim();
            return name.Contains("password", StringComparison.OrdinalIgnoreCase)
                || name.Contains("passwd", StringComparison.OrdinalIgnoreCase)
                || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
                || name.Contains("token", StringComparison.OrdinalIgnoreCase)
                || name.Contains("apikey", StringComparison.OrdinalIgnoreCase)
                || name.Contains("api_key", StringComparison.OrdinalIgnoreCase)
                || name.Contains("كلمة المرور")
                || name.Contains("كلمةالمرور")
                || name.Contains("رمز التحقق");
        }

        /// <summary>شكل الملف على القرص — منفصل عن عقد المسودة العام.</summary>
        private sealed class DraftFile
        {
            public string FormKey { get; set; } = string.Empty;
            public string EntityKey { get; set; } = string.Empty;
            public int UserKey { get; set; }
            public DateTime SavedAtUtc { get; set; }
            public int ShapeVersion { get; set; }
            public Dictionary<string, string> Fields { get; set; } = new();

            public static DraftFile From(FormDraft draft) => new()
            {
                FormKey = draft.FormKey,
                EntityKey = draft.EntityKey,
                UserKey = draft.UserKey,
                SavedAtUtc = draft.SavedAtUtc,
                ShapeVersion = draft.ShapeVersion,
                Fields = new Dictionary<string, string>(draft.Fields)
            };

            public FormDraft ToDraft() => new(
                FormKey, EntityKey, UserKey, SavedAtUtc,
                ShapeVersion, Fields);
        }

        private string PathFor(string formKey, string entityKey, int userKey)
        {
            // بصمة المفاتيح اسمًا للملف: لا مسارات من مدخلات
            // المستخدم ولا تصادم بين نماذج/كيانات متشابهة الأسماء.
            string material = $"{userKey}|{formKey}|{entityKey}";
            string hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(material)))
                .ToLowerInvariant();
            return Path.Combine(_directory, hash + ".draft.json");
        }

        private static void ValidateKey(string? key, string param)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException(
                    "مفتاح نموذج/كيان فارغ لا يصلح لمسودة.", param);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                // مسودة لا تُحذف الآن ستنتهي صلاحيتها وتُحذف
                // عند أول بحث لاحق — لا نُسقط فتح النموذج لأجلها.
            }
        }
    }
}
