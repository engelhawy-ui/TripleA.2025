using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// الترميز القانوني لبصمات سلاسل التدقيق (v2): نطاق مفصول
    /// وعدد حقول، وكل حقل بطول بايتاته الصريح و-1 للفارغ
    /// الحقيقي (null) مميزًا عن النص الفارغ. الترميز القديم
    /// كان يصل الحقول بفاصل واحد فتتداخل الحدود إن حمل حقل
    /// الفاصل نفسه؛ يبقى مقبولًا عند التحقق من قيود قديمة
    /// فقط ولا يُكتب به جديد.
    /// </summary>
    internal static class AuditHashChain
    {
        public static string Compute(
            string domain, params string?[] fields)
        {
            using var stream = new MemoryStream();
            WriteField(stream, domain);
            WriteInt32(stream, fields.Length);
            foreach (string? field in fields)
                WriteField(stream, field);
            return Convert.ToHexString(
                SHA256.HashData(stream.ToArray()))
                .ToLowerInvariant();
        }

        /// <summary>
        /// بصمة الترميز القديم (وصل بفاصل \u001f وnull كنص
        /// فارغ) للتحقق من قيود كُتبت قبل v2 فقط.
        /// </summary>
        public static string ComputeLegacy(params string?[] fields)
        {
            string canonical = string.Join("\u001f",
                Array.ConvertAll(fields, f => f ?? string.Empty));
            return Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(canonical)))
                .ToLowerInvariant();
        }

        /// <summary>هل تطابق البصمة المخزنة v2 أو الترميز القديم؟</summary>
        public static bool Matches(
            string? storedHash, string domain,
            params string?[] fields)
        {
            if (string.IsNullOrWhiteSpace(storedHash)) return false;
            return string.Equals(storedHash,
                       Compute(domain, fields),
                       StringComparison.OrdinalIgnoreCase)
                   || string.Equals(storedHash,
                       ComputeLegacy(fields),
                       StringComparison.OrdinalIgnoreCase);
        }

        private static void WriteField(Stream stream, string? value)
        {
            if (value == null)
            {
                WriteInt32(stream, -1);
                return;
            }
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            WriteInt32(stream, bytes.Length);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static void WriteInt32(Stream stream, int value)
        {
            // ترتيب بايتات ثابت عبر الأجهزة (little-endian صريح)
            stream.WriteByte((byte)value);
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)(value >> 16));
            stream.WriteByte((byte)(value >> 24));
        }
    }
}
