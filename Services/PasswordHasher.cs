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

        // حدود قبول هاش مخزّن عند التحقق: هاش معدّل في القاعدة
        // بجولات فلكية كان يعلّق تسجيل الدخول دقائق (DoS)،
        // ومفتاح فارغ/قصير كان يجعل المقارنة تنجح لأي كلمة سر
        // (GetBytes(0) يساوي مفتاحًا فارغًا دائمًا). خارج
        // الحدود = هاش تالف يرجع false ولا يُحسب أصلًا.
        internal const int MaxIterations = 5_000_000;
        internal const int MinSaltSize = 8;
        internal const int MaxSaltSize = 128;
        internal const int MinKeySize = 16;
        internal const int MaxKeySize = 128;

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

            // تنسيق ASP.NET Core Identity v3 (قواعد أُنشئت بترحيلات قديمة):
            // يُتحقق منه كما هو بدل إعادة تعيينه لقيمة معروفة، ثم يُرقّى
            // لهاش v2 بعد دخول ناجح عبر NeedsRehash.
            if (IsIdentityV3Format(hashedPassword))
            {
                return VerifyIdentityV3(password, hashedPassword);
            }

            // التنسيق الجديد (يبدأ بـ "v2:")
            if (hashedPassword.StartsWith(CurrentFormatPrefix + ":", StringComparison.Ordinal))
            {
                var parts = hashedPassword.Split(':');
                if (parts.Length != 4 || !int.TryParse(parts[1], out int iterations)
                    || iterations <= 0 || iterations > MaxIterations)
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
                if (salt.Length < MinSaltSize || salt.Length > MaxSaltSize
                    || expectedKey.Length < MinKeySize
                    || expectedKey.Length > MaxKeySize)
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


        /// <summary>هل الهاش بتنسيق Identity v3 (بايت ترويسة 0x01 بعد فك Base64)؟</summary>
        public static bool IsIdentityV3Format(string? hashedPassword)
        {
            if (string.IsNullOrEmpty(hashedPassword)) return false;
            if (hashedPassword.StartsWith(CurrentFormatPrefix + ":", StringComparison.Ordinal)) return false;
            try
            {
                var bytes = Convert.FromBase64String(hashedPassword);
                // 1 ترويسة + 4 PRF + 4 جولات + 4 طول ملح + ملح + مفتاح
                return bytes.Length >= 13 + 16 && bytes[0] == 0x01;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>هل الهاش بالتنسيق القديم قبل v2 (ملح+مفتاح Base64 أو Identity)؟</summary>
        public static bool IsLegacyFormat(string? hashedPassword)
        {
            if (string.IsNullOrEmpty(hashedPassword)) return false;
            return !hashedPassword.StartsWith(CurrentFormatPrefix + ":", StringComparison.Ordinal);
        }

        // تحقق Identity v3: PBKDF2 بالترويسة (PRF/جولات/طول ملح) بصيغة
        // big-endian. أي تلف يرجع false ولا يرمي أبداً.
        private static bool VerifyIdentityV3(string password, string hashedPassword)
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(hashedPassword); }
            catch (FormatException) { return false; }
            if (bytes.Length < 13 || bytes[0] != 0x01) return false;

            uint ReadUInt32BE(int offset) =>
                ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) |
                ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];

            uint prf = ReadUInt32BE(1);
            uint iterations = ReadUInt32BE(5);
            uint saltLength = ReadUInt32BE(9);
            if (iterations == 0 || iterations > MaxIterations) return false;
            if (saltLength < MinSaltSize || saltLength > MaxSaltSize
                || 13 + saltLength >= bytes.Length) return false;
            int identityKeyLength = bytes.Length - 13 - (int)saltLength;
            if (identityKeyLength < MinKeySize
                || identityKeyLength > MaxKeySize) return false;

            var algorithm = prf switch
            {
                0 => HashAlgorithmName.SHA1,
                1 => HashAlgorithmName.SHA256,
                2 => HashAlgorithmName.SHA512,
                _ => default(HashAlgorithmName?)
            };
            if (algorithm == null) return false;

            var salt = new byte[saltLength];
            Buffer.BlockCopy(bytes, 13, salt, 0, (int)saltLength);
            int keyLength = bytes.Length - 13 - (int)saltLength;
            var expectedKey = new byte[keyLength];
            Buffer.BlockCopy(bytes, 13 + (int)saltLength, expectedKey, 0, keyLength);

            using var derive = new Rfc2898DeriveBytes(
                password, salt, (int)iterations, algorithm.Value);
            var key = derive.GetBytes(keyLength);
            return CryptographicOperations.FixedTimeEquals(key, expectedKey);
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

            return iterations < CurrentIterations || iterations > MaxIterations;
        }
    }
}
