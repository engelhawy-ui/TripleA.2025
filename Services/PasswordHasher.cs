using System;
using System.Security.Cryptography;

namespace SimpleAccountingAppNew.Services
{
    public static class PasswordHasher
    {
        private const int SaltSize = 16; // 16 bytes for salt
        private const int KeySize = 32;  // 32 bytes for hash

        // عدد جولات PBKDF2 في التنسيق القديم (التنسيق القديم لا يخزّن عدد الجولات،
        // لذلك نفترض هذه القيمة عند التحقق من الهاشات القديمة)
        private const int LegacyIterations = 10000;

        // عدد الجولات الحالي للهاشات الجديدة (وفق توصيات OWASP لـ PBKDF2-SHA256)
        private const int CurrentIterations = 600000;

        // بادئة التنسيق الجديد: v2:{iterations}:{saltBase64}:{keyBase64}
        // ملحوظة: علامة ":" لا تظهر أبداً في نصوص Base64، لذلك يمكن تمييز التنسيقين بأمان
        private const string CurrentFormatPrefix = "v2";

        public static string HashPassword(string password)
        {
            // 💡 تم إضافة تحقق من null
            if (password == null) throw new ArgumentNullException(nameof(password));

            var salt = RandomNumberGenerator.GetBytes(SaltSize);

            using (var algorithm = new Rfc2898DeriveBytes(
                password,
                salt,
                CurrentIterations,
                HashAlgorithmName.SHA256))
            {
                var key = algorithm.GetBytes(KeySize);

                // تنسيق مُصدَّر بالإصدار: يخزّن عدد الجولات والملح والمفتاح معاً
                return $"{CurrentFormatPrefix}:{CurrentIterations}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(key)}";
            }
        }

        public static bool VerifyPassword(string password, string hashedPassword)
        {
            // 💡 تم إضافة تحقق من null
            if (password == null) throw new ArgumentNullException(nameof(password));
            if (hashedPassword == null) throw new ArgumentNullException(nameof(hashedPassword));

            // التنسيق الجديد (يبدأ بـ "v2:")
            if (hashedPassword.StartsWith(CurrentFormatPrefix + ":", StringComparison.Ordinal))
            {
                var parts = hashedPassword.Split(':');
                if (parts.Length != 4 || !int.TryParse(parts[1], out int iterations) || iterations <= 0)
                {
                    return false;
                }

                // fix6 (🔴-4): الهاش التالف يرجع false ولا يرمي FormatException أبداً.
                byte[] salt;
                byte[] expectedKey;
                try
                {
                    salt = Convert.FromBase64String(parts[2]);
                    expectedKey = Convert.FromBase64String(parts[3]);
                }
                catch (FormatException)
                {
                    return false;
                }

                using (var algorithm = new Rfc2898DeriveBytes(
                    password,
                    salt,
                    iterations,
                    HashAlgorithmName.SHA256))
                {
                    var key = algorithm.GetBytes(expectedKey.Length);

                    // مقارنة ثابتة الزمن لمنع هجمات التوقيت
                    return CryptographicOperations.FixedTimeEquals(key, expectedKey);
                }
            }

            // التنسيق القديم: Base64 لبيانات (ملح 16 بايت + مفتاح 32 بايت) بعدد جولات ثابت 10000
            // fix6 (🔴-4): الهاش التالف يرجع false ولا يرمي FormatException أبداً.
            byte[] hashBytes;
            try
            {
                hashBytes = Convert.FromBase64String(hashedPassword);
            }
            catch (FormatException)
            {
                return false;
            }
            if (hashBytes.Length != SaltSize + KeySize)
            {
                return false;
            }

            var legacySalt = new byte[SaltSize];
            Buffer.BlockCopy(hashBytes, 0, legacySalt, 0, SaltSize);

            var legacyExpectedKey = new byte[KeySize];
            Buffer.BlockCopy(hashBytes, SaltSize, legacyExpectedKey, 0, KeySize);

            using (var algorithm = new Rfc2898DeriveBytes(
                password,
                legacySalt,
                LegacyIterations,
                HashAlgorithmName.SHA256))
            {
                var key = algorithm.GetBytes(KeySize);

                // مقارنة ثابتة الزمن لمنع هجمات التوقيت
                return CryptographicOperations.FixedTimeEquals(key, legacyExpectedKey);
            }
        }

        /// <summary>
        /// هل يحتاج هذا الهاش إلى إعادة إنشاء بالتنسيق الحالي وعدد الجولات الحالي؟
        /// يُستخدم بعد تسجيل دخول ناجح لترقية الهاشات القديمة بشكل شفاف.
        /// </summary>
        public static bool NeedsRehash(string hashedPassword)
        {
            if (string.IsNullOrEmpty(hashedPassword)) return true;

            // التنسيق القديم (بدون بادئة الإصدار)
            if (!hashedPassword.StartsWith(CurrentFormatPrefix + ":", StringComparison.Ordinal))
            {
                return true;
            }

            var parts = hashedPassword.Split(':');
            if (parts.Length != 4 || !int.TryParse(parts[1], out int iterations))
            {
                return true;
            }

            return iterations < CurrentIterations;
        }
    }
}
