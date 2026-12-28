using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>
    /// خطة 4 — مهمة 69: التسلسل القانوني (canonical serialization)
    /// لمستند ETA كما في SDK المنظومة (document-serialization-approach):
    /// أسماء الخصائص بأحرف كبيرة داخل علامتي تنصيص، والقيم البسيطة
    /// كما هي مكتوبة داخل علامتي تنصيص، بلا فواصل أو أقواس أو
    /// مسافات، واسم المصفوفة يُكتب قبل كل عنصر منها. الأرقام تُؤخذ
    /// بنصها الخام من JSON (114.0 تبقى 114.0 لا 114) لأن التوقيع
    /// يغطي هذا النص؛ إعادة كتابة الرقم بصيغة أخرى تُبطل التحقق.
    /// خاصية signatures في الجذر تُستبعد دائمًا: التوقيع يُحسب على
    /// المستند قبل إدخال التوقيع فيه.
    /// </summary>
    public static class EtaCanonicalSerializer
    {
        /// <summary>تسلسل مستند JSON كامل إلى نصه القانوني.</summary>
        public static string Serialize(string documentJson)
        {
            if (string.IsNullOrWhiteSpace(documentJson))
                throw new ArgumentException(
                    "حمولة مستند ETA فارغة.", nameof(documentJson));
            using var doc = JsonDocument.Parse(documentJson);
            return Serialize(doc.RootElement);
        }

        /// <summary>تسلسل عنصر JSON (يجب أن يكون كائن المستند).</summary>
        public static string Serialize(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException(
                    "مستند ETA يجب أن يكون كائن JSON.", nameof(root));
            var builder = new StringBuilder();
            AppendObject(builder, root, isRoot: true);
            return builder.ToString();
        }

        /// <summary>
        /// بصمة SHA-256 (hex صغيرة) للنص القانوني بترميز UTF-8:
        /// هي قيمة messageDigest داخل سمات التوقيع، وأساس بصمة
        /// الحمولة في سجل عدم التكرار.
        /// </summary>
        public static string CanonicalHashHex(string documentJson)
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
            if (value.ValueKind == JsonValueKind.Array)
            {
                // اسم المصفوفة يُكرَّر قبل كل عنصر، ولا يُكتب
                // مرة للمصفوفة كلها.
                foreach (var item in value.EnumerateArray())
                {
                    builder.Append(quotedName);
                    AppendValue(builder, item);
                }
                return;
            }
            builder.Append(quotedName);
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
                    // مصفوفة داخل مصفوفة بلا اسم: عناصرها متتالية.
                    foreach (var item in value.EnumerateArray())
                        AppendValue(builder, item);
                    break;
                case JsonValueKind.String:
                    builder.Append(Quote(value.GetString() ?? string.Empty));
                    break;
                case JsonValueKind.Number:
                    // النص الخام كما كُتب في الحمولة بالضبط.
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
