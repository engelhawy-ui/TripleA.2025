using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>
    /// خطة 4 — نقطة 3: التسلسل القانوني الرسمي لمستند ETA
    /// (sdk.invoicing.eta.gov.eg/document-serialization-approach):
    /// أسماء الخصائص بأحرف كبيرة داخل علامتي تنصيص، والقيم
    /// البسيطة بنصها كما كُتبت (114.0 تبقى 114.0)، واسم
    /// المصفوفة يُكتب مرة للمصفوفة كلها ثم قبل كل عنصر منها
    /// (مصفوفة بعنصرين = الاسم ثلاث مرات). خاصية signatures
    /// في الجذر تُستبعد: التوقيع يُحسب قبل إدخاله.
    ///
    /// تنبيه موثق في docs/PLAN4-ETA-ACTUAL.md: المسلسل الأقدم
    /// EtaCanonicalSerializer يكتب اسم المصفوفة قبل كل عنصر
    /// فقط بلا بادئة المصفوفة، فبصمته تختلف عن الرسمي لأي
    /// مستند فيه مصفوفة. هذا الملف هو المرجع للإرسال الفعلي،
    /// وتوحيد القديم عليه خطوة منفصلة خارج ملكية هذه النقطة.
    /// </summary>
    public static class EtaOfficialCanonicalSerializer
    {
        public static string Serialize(string documentJson)
        {
            if (string.IsNullOrWhiteSpace(documentJson))
                throw new ArgumentException(
                    "حمولة مستند ETA فارغة.", nameof(documentJson));
            using var doc = JsonDocument.Parse(documentJson);
            return Serialize(doc.RootElement);
        }

        public static string Serialize(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException(
                    "مستند ETA يجب أن يكون كائن JSON.", nameof(root));
            var builder = new StringBuilder();
            AppendObject(builder, root, isRoot: true);
            return builder.ToString();
        }

        /// <summary>بصمة SHA-256 للنص القانوني (messageDigest).</summary>
        public static string HashHex(string documentJson)
        {
            var bytes = Encoding.UTF8.GetBytes(Serialize(documentJson));
            return Convert.ToHexString(SHA256.HashData(bytes))
                .ToLowerInvariant();
        }

        private static void AppendObject(
            StringBuilder builder, JsonElement obj, bool isRoot)
        {
            foreach (var property in obj.EnumerateObject())
            {
                if (isRoot && string.Equals(
                        property.Name, "signatures",
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                AppendNamedValue(builder, property.Name, property.Value);
            }
        }

        private static void AppendNamedValue(
            StringBuilder builder, string name, JsonElement value)
        {
            var quotedName = Quote(name.ToUpperInvariant());
            builder.Append(quotedName);
            if (value.ValueKind == JsonValueKind.Array)
            {
                // بادئة المصفوفة كُتبت أعلاه؛ والاسم يتكرر
                // قبل كل عنصر كما في المثال الرسمي.
                foreach (var item in value.EnumerateArray())
                {
                    builder.Append(quotedName);
                    AppendValue(builder, item);
                }
                return;
            }
            AppendValue(builder, value);
        }

        private static void AppendValue(
            StringBuilder builder, JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    AppendObject(builder, value, isRoot: false);
                    break;
                case JsonValueKind.Array:
                    foreach (var item in value.EnumerateArray())
                        AppendValue(builder, item);
                    break;
                case JsonValueKind.String:
                    builder.Append(Quote(value.GetString() ?? string.Empty));
                    break;
                case JsonValueKind.Number:
                    builder.Append(Quote(value.GetRawText()));
                    break;
                case JsonValueKind.True:
                    builder.Append(Quote("true"));
                    break;
                case JsonValueKind.False:
                    builder.Append(Quote("false"));
                    break;
                default:
                    builder.Append(Quote(string.Empty));
                    break;
            }
        }

        private static string Quote(string text) =>
            JsonSerializer.Serialize(text);
    }
}
