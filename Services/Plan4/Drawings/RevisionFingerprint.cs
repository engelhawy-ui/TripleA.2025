using System.IO;
using System.Security.Cryptography;

namespace SimpleAccountingAppNew.Services.Plan4.Drawings
{
    /// <summary>
    /// بصمة SHA-256 لمحتوى رسم أو مستند: 64 حرفًا ست عشريًا
    /// صغيرًا. البصمة تثبت أن النسخة المقدَّمة للتنفيذ هي عين
    /// النسخة المعتمدة، وأي تعديل ولو بايتًا واحدًا يغيّرها.
    /// </summary>
    public static class RevisionFingerprint
    {
        public const int Sha256HexLength = 64;

        public static string ComputeSha256Hex(byte[] content)
        {
            ArgumentNullException.ThrowIfNull(content);
            return Convert.ToHexString(SHA256.HashData(content))
                .ToLowerInvariant();
        }

        /// <summary>بصمة تيار دون تحميله كله في الذاكرة (ملفات DWG كبيرة).</summary>
        public static string ComputeSha256Hex(Stream content)
        {
            ArgumentNullException.ThrowIfNull(content);
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(content))
                .ToLowerInvariant();
        }

        /// <summary>صيغة بصمة صالحة: 64 حرفًا ست عشريًا، بأي حالة أحرف.</summary>
        public static bool IsValidSha256Hex(string? value)
        {
            if (value is null || value.Trim().Length != Sha256HexLength)
                return false;
            foreach (char c in value.Trim())
            {
                bool hex = c is >= '0' and <= '9'
                    or >= 'a' and <= 'f'
                    or >= 'A' and <= 'F';
                if (!hex) return false;
            }
            return true;
        }

        /// <summary>تطبيع بصمة صالحة إلى الصيغة الموحدة، أو null إن فسدت.</summary>
        public static string? NormalizeSha256Hex(string? value) =>
            IsValidSha256Hex(value)
                ? value!.Trim().ToLowerInvariant()
                : null;

        /// <summary>
        /// هل محتوى مقدَّم يطابق بصمة مسجلة؟ المقارنة بزمن ثابت
        /// حتى لا يتسرب موضع أول اختلاف.
        /// </summary>
        public static bool Matches(string? expectedSha256Hex, byte[] content)
        {
            ArgumentNullException.ThrowIfNull(content);
            string? expected = NormalizeSha256Hex(expectedSha256Hex);
            if (expected is null) return false;
            byte[] expectedBytes = Convert.FromHexString(expected);
            byte[] actualBytes = SHA256.HashData(content);
            return CryptographicOperations.FixedTimeEquals(
                expectedBytes, actualBytes);
        }
    }
}
