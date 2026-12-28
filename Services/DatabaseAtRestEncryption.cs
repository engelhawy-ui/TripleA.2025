using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خطة 4 — مهمة 80 (تشفير قاعدة وأسرار جهاز): ختم ملف قاعدة
    /// البيانات عند السكون بـAES-256-GCM بمفتاح جهاز عشوائي
    /// 256 بت محفوظ مشفرًا بـDPAPI لحساب ويندوز الحالي فقط
    /// (نفس نمط DeviceUpdateKeyStore)، فلا مفتاح في القاعدة
    /// ولا في الريبو ولا في ملف إعدادات صريح.
    ///
    /// حدود صريحة لا تُجمَّل: هذا ختم عند السكون (البرنامج
    /// مغلق/نسخة قاعدة منقولة)، وليس تشفير SQLCipher حيًا
    /// أثناء فتح SQLite — القاعدة المفتوحة في الذاكرة/الملف
    /// أثناء التشغيل ليست مشفرة بهذه الطبقة، وتفعيلها على
    /// القاعدة الحية عند الإغلاق/الفتح قرار تشغيل لاحق بعد
    /// تجربة ويندوز، لا يُفرض صامتًا على بيانات حقيقية.
    /// لذلك لا استدعاء تلقائي من بدء التشغيل هنا؛ الخدمة
    /// جاهزة ومختبرة ببيانات وهمية ومسارات مؤقتة فقط.
    ///
    /// سلامة التحويل: التشفير يكتب ملفًا مؤقتًا، يتحقق بفكّه
    /// ومطابقة بصمة SHA-256 للنص الصريح، ثم ينقل ذريًا.
    /// إزالة الصريح (SealAndRemovePlain) لا تحدث إلا بعد نسخة
    /// أمان ونجاح التحقق، وأي فشل في المنتصف يرجع بالصريح
    /// من نسخة الأمان ويحذف الختم الجزئي — لا حالة نصف
    /// مشفرة ولا فقدان صامت أبدًا.
    /// </summary>
    internal sealed class DatabaseEncryptionException : Exception
    {
        public DatabaseEncryptionException(string message)
            : base(message) { }
        public DatabaseEncryptionException(string message, Exception inner)
            : base(message, inner) { }
    }

    /// <summary>
    /// سر جهاز واحد (مفتاح ختم القاعدة): يُولَّد مرة، يُخزن
    /// DPAPI فقط، وبصمته وحدها قابلة للعرض/التسجيل. ملف تالف
    /// أو منقول من جهاز/حساب آخر خطأ صريح يوقف العملية —
    /// لا توليد صامت لمفتاح جديد، لأن الجديد ييتم كل قاعدة
    /// مختومة بالمفتاح القديم بلا سبيل فك.
    /// </summary>
    internal sealed class DeviceSecretStore
    {
        public const int KeyLengthBytes = 32;

        private readonly string _path;
        private readonly IDeviceKeyProtector _protector;

        internal DeviceSecretStore(string path,
            IDeviceKeyProtector protector)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _protector = protector
                ?? throw new ArgumentNullException(nameof(protector));
        }

        internal static DeviceSecretStore Default => new(
            Path.Combine(AppProfile.LocalRoot, "database-device-secret.json"),
            new DpapiDeviceKeyProtector());

        private sealed class StoredSecret
        {
            [JsonPropertyName("createdUtc")]
            public DateTime CreatedUtc { get; set; }
            [JsonPropertyName("protectedKey")]
            public string ProtectedKeyBase64 { get; set; } = "";
        }

        internal sealed record SecretState(
            DateTime CreatedUtc, string KeyFingerprintSha256);

        /// <summary>المفتاح القائم، أو توليد وحفظ أول مرة فقط.</summary>
        internal byte[] GetOrCreateKey()
        {
            if (File.Exists(_path)) return LoadKey();
            byte[] key = RandomNumberGenerator.GetBytes(KeyLengthBytes);
            Save(key);
            return key;
        }

        /// <summary>حالة للعرض: بصمة فقط، لا مفتاح أبدًا.</summary>
        internal SecretState? State()
        {
            if (!File.Exists(_path)) return null;
            byte[] key = LoadKey();
            var stored = ReadStored();
            return new SecretState(stored.CreatedUtc, Fingerprint(key));
        }

        internal static string Fingerprint(byte[] key)
            => Convert.ToHexString(SHA256.HashData(key))
                .ToLowerInvariant();

        /// <summary>
        /// تدوير: استبدال المفتاح بعد إعادة ختم القاعدة بالمفتاح
        /// الجديد من المستدعي. لا يُستدعى قبل نجاح إعادة الختم،
        /// وإلا يتّم الختم القائم.
        /// </summary>
        internal void ReplaceKey(byte[] newKey)
        {
            RequireKey(newKey);
            Save(newKey);
        }

        private byte[] LoadKey()
        {
            try
            {
                var stored = ReadStored();
                byte[] key = _protector.Unprotect(
                    Convert.FromBase64String(stored.ProtectedKeyBase64));
                RequireKey(key);
                return key;
            }
            catch (DatabaseEncryptionException) { throw; }
            catch (Exception ex)
            {
                throw new DatabaseEncryptionException(
                    "سر جهاز ختم القاعدة تالف أو منقول من جهاز/حساب آخر؛ "
                    + "توقفت العملية ولم يُولَّد مفتاح جديد حتى لا تضيع "
                    + "قاعدة مختومة بالمفتاح القديم.", ex);
            }
        }

        private StoredSecret ReadStored()
        {
            StoredSecret? stored;
            try
            {
                stored = JsonSerializer.Deserialize<StoredSecret>(
                    File.ReadAllText(_path));
            }
            catch (Exception ex)
            {
                throw new DatabaseEncryptionException(
                    "ملف سر جهاز ختم القاعدة غير مقروء؛ توقفت العملية.",
                    ex);
            }
            if (stored is null
                || string.IsNullOrWhiteSpace(stored.ProtectedKeyBase64))
                throw new DatabaseEncryptionException(
                    "ملف سر جهاز ختم القاعدة ناقص؛ توقفت العملية.");
            return stored;
        }

        private void Save(byte[] key)
        {
            var stored = new StoredSecret
            {
                CreatedUtc = DateTime.UtcNow,
                ProtectedKeyBase64 = Convert.ToBase64String(
                    _protector.Protect(key))
            };
            string? dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            SyncAtomicFile.WriteAllText(
                _path, JsonSerializer.Serialize(stored));
        }

        internal static void RequireKey(byte[]? key)
        {
            if (key is null || key.Length != KeyLengthBytes)
                throw new DatabaseEncryptionException(
                    "مفتاح ختم القاعدة يجب أن يكون 256 بت بالضبط.");
        }
    }

    /// <summary>ختم/فك ملف قاعدة عند السكون (AES-256-GCM).</summary>
    internal static class DatabaseAtRestEncryption
    {
        // ترويسة: سحر + nonce(12) + tag(16) + بصمة صريح(32)
        internal static readonly byte[] Magic =
            Encoding.ASCII.GetBytes("TRIPLEA-DBENC-V1\n");
        private const int NonceLength = 12;
        private const int TagLength = 16;
        private const int HashLength = 32;
        private static int HeaderLength =>
            Magic.Length + NonceLength + TagLength + HashLength;

        internal static bool IsSealedFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                using var stream = File.OpenRead(path);
                if (stream.Length < HeaderLength) return false;
                var head = new byte[Magic.Length];
                return stream.Read(head, 0, head.Length) == head.Length
                    && head.AsSpan().SequenceEqual(Magic);
            }
            catch { return false; }
        }

        /// <summary>
        /// تشفير ملف صريح إلى مختوم، مع تحقق فكّ وبصمة قبل
        /// النقل الذري. الصريح لا يُمسّ هنا أبدًا.
        /// </summary>
        internal static void SealFile(string plainPath,
            string sealedPath, byte[] key)
        {
            DeviceSecretStore.RequireKey(key);
            RequireDifferentPaths(plainPath, sealedPath);
            if (!File.Exists(plainPath))
                throw new DatabaseEncryptionException(
                    "ملف القاعدة الصريح غير موجود؛ لم يُختم شيء.");
            if (IsSealedFile(plainPath))
                throw new DatabaseEncryptionException(
                    "الملف مختوم أصلًا؛ رفض ختم مزدوج.");

            byte[] plain = File.ReadAllBytes(plainPath);
            byte[] sealedBytes = SealBytes(plain, key);
            // تحقق قبل أي نقل: فكّ الناتج ومطابقة الصريح ببصمته.
            byte[] roundTrip = UnsealBytes(sealedBytes, key);
            if (!CryptographicOperations.FixedTimeEquals(
                    SHA256.HashData(plain), SHA256.HashData(roundTrip)))
                throw new DatabaseEncryptionException(
                    "تحقق ختم القاعدة فشل قبل النقل؛ الصريح كما هو.");

            WriteAtomically(sealedPath, sealedBytes);
        }

        /// <summary>
        /// فك ملف مختوم إلى صريح، مع تحقق بصمة الصريح داخل
        /// الترويسة قبل النقل الذري. المختوم لا يُمسّ هنا.
        /// </summary>
        internal static void UnsealFile(string sealedPath,
            string plainPath, byte[] key)
        {
            DeviceSecretStore.RequireKey(key);
            RequireDifferentPaths(sealedPath, plainPath);
            if (!IsSealedFile(sealedPath))
                throw new DatabaseEncryptionException(
                    "الملف ليس قاعدة مختومة بصيغة البرنامج؛ لم يُفك شيء.");
            byte[] plain = UnsealBytes(
                File.ReadAllBytes(sealedPath), key);
            WriteAtomically(plainPath, plain);
        }

        /// <summary>
        /// ختم ثم إزالة الصريح بأمان: نسخة أمان صريحة أولًا،
        /// ختم متحقق، ثم إزالة؛ أي فشل يرجع بالصريح من نسخة
        /// الأمان ويحذف الختم الجزئي. نسخة الأمان تبقى بعد
        /// النجاح لمسؤولية المستدعي (حذفها قراره الصريح).
        /// beforeRemovePlain نقطة حقن فشل للاختبار الوهمي.
        /// </summary>
        internal static void SealAndRemovePlain(string plainPath,
            string sealedPath, string safetyBackupPath, byte[] key,
            Action? beforeRemovePlain = null)
        {
            RequireDifferentPaths(plainPath, sealedPath);
            RequireDifferentPaths(plainPath, safetyBackupPath);
            RequireDifferentPaths(sealedPath, safetyBackupPath);
            if (!File.Exists(plainPath))
                throw new DatabaseEncryptionException(
                    "ملف القاعدة الصريح غير موجود؛ لم يُختم شيء.");

            string? backupDir = Path.GetDirectoryName(safetyBackupPath);
            if (!string.IsNullOrEmpty(backupDir))
                Directory.CreateDirectory(backupDir);
            File.Copy(plainPath, safetyBackupPath, overwrite: true);
            try
            {
                SealFile(plainPath, sealedPath, key);
                beforeRemovePlain?.Invoke();
                File.Delete(plainPath);
            }
            catch (Exception ex)
            {
                // رجوع كامل: صريح من نسخة الأمان، ولا ختم جزئي.
                try
                {
                    if (!File.Exists(plainPath)
                        && File.Exists(safetyBackupPath))
                        File.Copy(safetyBackupPath, plainPath);
                    if (File.Exists(sealedPath)) File.Delete(sealedPath);
                }
                catch { /* نسخة الأمان باقية للاسترداد اليدوي */ }
                if (ex is DatabaseEncryptionException) throw;
                throw new DatabaseEncryptionException(
                    "فشل ختم القاعدة وإزالة الصريح؛ أُعيد الصريح من "
                    + "نسخة الأمان ولم تبقَ حالة نصف مشفرة.", ex);
            }
        }

        internal static byte[] SealBytes(byte[] plain, byte[] key)
        {
            DeviceSecretStore.RequireKey(key);
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceLength);
            var cipher = new byte[plain.Length];
            var tag = new byte[TagLength];
            using (var aes = new AesGcm(key, TagLength))
                aes.Encrypt(nonce, plain, cipher, tag, Magic);
            var result = new byte[HeaderLength + cipher.Length];
            int at = 0;
            void Put(byte[] part)
            {
                Buffer.BlockCopy(part, 0, result, at, part.Length);
                at += part.Length;
            }
            Put(Magic); Put(nonce); Put(tag);
            Put(SHA256.HashData(plain)); Put(cipher);
            return result;
        }

        internal static byte[] UnsealBytes(byte[] sealedBytes, byte[] key)
        {
            DeviceSecretStore.RequireKey(key);
            if (sealedBytes is null
                || sealedBytes.Length < HeaderLength
                || !sealedBytes.AsSpan(0, Magic.Length)
                    .SequenceEqual(Magic))
                throw new DatabaseEncryptionException(
                    "البيانات ليست قاعدة مختومة بصيغة البرنامج.");
            int at = Magic.Length;
            byte[] nonce = sealedBytes[at..(at + NonceLength)];
            at += NonceLength;
            byte[] tag = sealedBytes[at..(at + TagLength)];
            at += TagLength;
            byte[] expectedHash = sealedBytes[at..(at + HashLength)];
            at += HashLength;
            byte[] cipher = sealedBytes[at..];
            var plain = new byte[cipher.Length];
            try
            {
                using var aes = new AesGcm(key, TagLength);
                aes.Decrypt(nonce, cipher, tag, plain, Magic);
            }
            catch (CryptographicException ex)
            {
                throw new DatabaseEncryptionException(
                    "فك ختم القاعدة فشل: مفتاح جهاز غير صحيح أو "
                    + "الملف معبث به. لم يُكتب أي صريح.", ex);
            }
            if (!CryptographicOperations.FixedTimeEquals(
                    expectedHash, SHA256.HashData(plain)))
                throw new DatabaseEncryptionException(
                    "بصمة القاعدة بعد الفك لا تطابق ترويسة الختم؛ "
                    + "لم يُكتب أي صريح.");
            return plain;
        }

        private static void WriteAtomically(string path, byte[] bytes)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            SyncAtomicFile.WriteAllBytes(path, bytes);
        }

        private static void RequireDifferentPaths(string a, string b)
        {
            if (string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
                    StringComparison.OrdinalIgnoreCase))
                throw new DatabaseEncryptionException(
                    "مسار المصدر والهدف واحد؛ رفض الكتابة فوق الأصل.");
        }
    }
}
