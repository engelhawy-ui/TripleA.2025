using System;
using System.Buffers.Binary;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>خطأ تشفير/فك نسخة احتياطية برسالة عربية جاهزة للعرض.</summary>
    public class BackupEncryptionException : Exception
    {
        public BackupEncryptionException(string message) : base(message) { }
        public BackupEncryptionException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// كلمة سر خاطئة أو ملف مشفر تالف/معدَّل — AES-GCM لا يفرّق بينهما
    /// (فشل وسم المصادقة في الحالتين)، والرسالة تقول ذلك صراحة.
    /// </summary>
    public sealed class WrongBackupPasswordException : BackupEncryptionException
    {
        public WrongBackupPasswordException()
            : base("كلمة سر النسخة الاحتياطية غير صحيحة، أو الملف المشفر تالف/معدَّل. " +
                   "لم يتم استبدال أي شيء. تأكد من كلمة السر وحاول مرة أخرى.")
        {
        }
    }

    /// <summary>التشفير مفعَّل لكن لا توجد كلمة سر محفوظة على هذا الجهاز.</summary>
    public sealed class BackupPasswordMissingException : BackupEncryptionException
    {
        public BackupPasswordMissingException()
            : base("تشفير النسخ الاحتياطية مفعَّل، لكن لا توجد كلمة سر محفوظة " +
                   "على هذا الجهاز (ربما نُقلت الإعدادات من جهاز آخر). لم يتم إنشاء نسخة " +
                   "غير مشفرة بدلًا منها. أدخل كلمة السر من صفحة النسخ الاحتياطي ← أمان النسخ والمزامنة، " +
                   "أو عطّل التشفير من هناك إن لم ترده.")
        {
        }
    }

    /// <summary>
    /// تشفير ملفات النسخ الاحتياطية وملف Google Drive بكلمة سر المستخدم
    /// (بند 22) — مكتبة .NET المدمجة فقط، بلا أي حزمة خارجية.
    ///
    /// الصيغة (حاوية TRPLENC1):
    ///   ترويسة: magic ‏"TRPLENC1"‏ + إصدار(1) + جولات PBKDF2 ‏(int32 BE)‏
    ///           + ملح 16 بايت + nonce أساسي 12 بايت + حجم القطعة (int32 BE)
    ///   ثم قطع متتابعة: [طول النص المشفر int32 BE][نص مشفر][وسم GCM ‏16 بايت]
    /// المفتاح: PBKDF2-HMAC-SHA256 ‏(600 ألف جولة افتراضيًا) ← AES-256-GCM.
    /// القطع (1 MiB) حتى تُشفَّر النسخ الشاملة الكبيرة بثًّا دون تحميلها
    /// كلها في الذاكرة. nonce كل قطعة = الأساسي مع XOR لرقم القطعة في
    /// آخر 4 بايتات (لا يتكرر داخل الملف)، وبيانات المصادقة الإضافية
    /// (AAD) = الترويسة كلها + رقم القطعة + علم «أخيرة» — فتعديل
    /// الترويسة أو إعادة ترتيب القطع أو حذف الأخيرة يُكشف بفشل الوسم.
    ///
    /// الامتداد صادق: الملف المشفر ينتهي بـ ‎.enc‎ بعد امتداده الأصلي
    /// (‎.db.enc‎ / ‎.zip.enc‎)، والكشف عن التشفير بالمحتوى (magic)
    /// لا بالامتداد وحده. القاعدة الحية لا تُشفَّر أبدًا بهذه الآلية.
    ///
    /// نسيان كلمة السر = فقدان النسخة المشفرة نهائيًا: لا مفتاح احتياطي
    /// ولا مسار استرداد عندنا — انظر docs/SECURITY-BACKUP-ENCRYPTION.md.
    /// </summary>
    public static class BackupFileEncryption
    {
        public const string EncryptedExtension = ".enc";
        public const int DefaultIterations = 600_000;
        public const int MinPasswordLength = 8;

        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("TRPLENC1");
        private const byte FormatVersion = 1;
        private const int SaltSize = 16;
        private const int NonceSize = 12;
        private const int TagSize = 16;
        private const int KeySize = 32;
        private const int ChunkSize = 1024 * 1024;
        // حدود قبول الترويسة عند الفك: ترويسة معدَّلة بقيم متطرفة
        // (جولات مليارات/قطعة عملاقة) تُرفض قبل أي حساب أو تخصيص.
        private const int MinAcceptedIterations = 100_000;
        private const int MaxAcceptedIterations = 5_000_000;
        private const int MaxAcceptedChunkSize = 16 * 1024 * 1024;
        private static int HeaderSize => Magic.Length + 1 + 4 + SaltSize + NonceSize + 4;

        public static bool HasEncryptedExtension(string? path) =>
            !string.IsNullOrEmpty(path) &&
            path.EndsWith(EncryptedExtension, StringComparison.OrdinalIgnoreCase);

        /// <summary>المسار الفعلي للنسخة المشفرة: إلحاق ‎.enc‎ إن لم يكن موجودًا.</summary>
        public static string EncryptedPathFor(string destinationPath) =>
            HasEncryptedExtension(destinationPath)
                ? destinationPath
                : destinationPath + EncryptedExtension;

        /// <summary>هل محتوى الملف حاوية مشفرة منا؟ (فحص magic فقط، بلا كلمة سر)</summary>
        public static bool IsEncryptedFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return false;
                using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.Read);
                byte[] head = new byte[Magic.Length + 1];
                if (stream.Read(head, 0, head.Length) < head.Length)
                    return false;
                for (int i = 0; i < Magic.Length; i++)
                    if (head[i] != Magic[i])
                        return false;
                return head[Magic.Length] == FormatVersion;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// تشفير ملف إلى وجهة (ذرّيًا عبر ملف مؤقت في مجلد الوجهة نفسه):
        /// فشل التشفير لا يترك ملفًا مشفرًا ناقصًا باسم النسخة.
        /// </summary>
        public static void EncryptFile(string sourcePath, string destinationPath, string password,
            int iterations = DefaultIterations)
        {
            if (string.IsNullOrEmpty(password))
                throw new BackupEncryptionException("كلمة سر التشفير فارغة؛ لم يتم إنشاء أي نسخة.");
            if (iterations < MinAcceptedIterations || iterations > MaxAcceptedIterations)
                throw new ArgumentOutOfRangeException(nameof(iterations));

            string destFull = Path.GetFullPath(destinationPath);
            string? destDir = Path.GetDirectoryName(destFull);
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);
            string tempPath = destFull + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var input = new FileStream(
                           sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var output = new FileStream(
                           tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    EncryptStream(input, output, password, iterations);
                    output.Flush(flushToDisk: true);
                }
                File.Move(tempPath, destFull, overwrite: true);
            }
            finally
            {
                DeleteQuietly(tempPath);
            }
        }

        /// <summary>
        /// فك ملف مشفر إلى وجهة (ذرّيًا). كلمة خاطئة/تلف يرمي
        /// <see cref="WrongBackupPasswordException"/> دون ترك ناتج جزئي.
        /// </summary>
        public static void DecryptFile(string sourcePath, string destinationPath, string password)
        {
            if (string.IsNullOrEmpty(password))
                throw new BackupEncryptionException("كلمة سر فك التشفير فارغة؛ لم يتم فك أي شيء.");

            string destFull = Path.GetFullPath(destinationPath);
            string? destDir = Path.GetDirectoryName(destFull);
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);
            string tempPath = destFull + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var input = new FileStream(
                           sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var output = new FileStream(
                           tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    DecryptStream(input, output, password);
                    output.Flush(flushToDisk: true);
                }
                File.Move(tempPath, destFull, overwrite: true);
            }
            finally
            {
                DeleteQuietly(tempPath);
            }
        }

        /// <summary>تشفير بث إلى بث (قلب الصيغة؛ قابل للاختبار دون قرص).</summary>
        public static void EncryptStream(Stream input, Stream output, string password,
            int iterations = DefaultIterations)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] baseNonce = RandomNumberGenerator.GetBytes(NonceSize);
            byte[] header = BuildHeader(iterations, salt, baseNonce, ChunkSize);
            output.Write(header, 0, header.Length);

            byte[] key = DeriveKey(password, salt, iterations);
            try
            {
                using var aes = new AesGcm(key, TagSize);
                byte[] current = new byte[ChunkSize];
                byte[] next = new byte[ChunkSize];
                byte[] lengthBytes = new byte[4];
                int currentLength = ReadFully(input, current);
                long chunkIndex = 0;
                while (true)
                {
                    // نظرة للأمام قطعة واحدة لمعرفة «أخيرة» قبل كتابتها:
                    // علم الأخيرة داخل AAD فيُكشف حذف ذيل الملف.
                    int nextLength = currentLength == ChunkSize
                        ? ReadFully(input, next)
                        : 0;
                    bool isFinal = nextLength == 0;

                    byte[] cipher = new byte[currentLength];
                    byte[] tag = new byte[TagSize];
                    aes.Encrypt(
                        ChunkNonce(baseNonce, chunkIndex),
                        current.AsSpan(0, currentLength),
                        cipher,
                        tag,
                        ChunkAad(header, chunkIndex, isFinal));

                    BinaryPrimitives.WriteInt32BigEndian(lengthBytes, cipher.Length);
                    output.Write(lengthBytes, 0, lengthBytes.Length);
                    output.Write(cipher, 0, cipher.Length);
                    output.Write(tag, 0, tag.Length);

                    if (isFinal)
                        break;
                    (current, next) = (next, current);
                    currentLength = nextLength;
                    chunkIndex++;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        /// <summary>فك بث مشفر إلى بث؛ أي عبث/قطع/كلمة خاطئة يرمي دون ناتج معتمد.</summary>
        public static void DecryptStream(Stream input, Stream output, string password)
        {
            byte[] header = new byte[HeaderSize];
            if (ReadFully(input, header) < header.Length)
                throw new WrongBackupPasswordException();
            ParseHeader(header, out int iterations, out byte[] salt,
                out byte[] baseNonce, out int chunkSize);

            byte[] key = DeriveKey(password, salt, iterations);
            try
            {
                using var aes = new AesGcm(key, TagSize);
                long chunkIndex = 0;
                // نظرة للأمام 4 بايتات (طول القطعة التالية) لمعرفة
                // «أخيرة» دون افتراض بث قابل للبحث: الأخيرة هي التي
                // لا يليها شيء، وأي ذيل زائد بعدها يغيّر علمها فيفشل
                // وسمها — فلا يمر عبث ولا قطع.
                byte[] lengthBytes = new byte[4];
                if (ReadFully(input, lengthBytes) < 4)
                    throw new WrongBackupPasswordException(); // لا قطع أصلًا
                while (true)
                {
                    int cipherLength = BinaryPrimitives.ReadInt32BigEndian(lengthBytes);
                    if (cipherLength < 0 || cipherLength > chunkSize)
                        throw new WrongBackupPasswordException();

                    byte[] cipher = new byte[cipherLength];
                    byte[] tag = new byte[TagSize];
                    if (ReadFully(input, cipher) < cipherLength ||
                        ReadFully(input, tag) < TagSize)
                        throw new WrongBackupPasswordException();

                    byte[] nextLengthBytes = new byte[4];
                    int nextRead = ReadFully(input, nextLengthBytes);
                    bool isFinal = nextRead == 0;
                    if (!isFinal && nextRead < 4)
                        throw new WrongBackupPasswordException();

                    byte[] plain = new byte[cipherLength];
                    try
                    {
                        aes.Decrypt(
                            ChunkNonce(baseNonce, chunkIndex),
                            cipher,
                            tag,
                            plain,
                            ChunkAad(header, chunkIndex, isFinal));
                    }
                    catch (CryptographicException)
                    {
                        throw new WrongBackupPasswordException();
                    }
                    output.Write(plain, 0, plain.Length);
                    CryptographicOperations.ZeroMemory(plain);

                    if (isFinal)
                        break;
                    // قطعة غير أخيرة يجب أن تكون كاملة الحجم كما كتبناها
                    if (cipherLength != chunkSize)
                        throw new WrongBackupPasswordException();
                    lengthBytes = nextLengthBytes;
                    chunkIndex++;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        private static byte[] BuildHeader(int iterations, byte[] salt, byte[] baseNonce, int chunkSize)
        {
            byte[] header = new byte[HeaderSize];
            int offset = 0;
            Magic.CopyTo(header, offset);
            offset += Magic.Length;
            header[offset++] = FormatVersion;
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(offset, 4), iterations);
            offset += 4;
            salt.CopyTo(header, offset);
            offset += SaltSize;
            baseNonce.CopyTo(header, offset);
            offset += NonceSize;
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(offset, 4), chunkSize);
            return header;
        }

        private static void ParseHeader(byte[] header, out int iterations,
            out byte[] salt, out byte[] baseNonce, out int chunkSize)
        {
            for (int i = 0; i < Magic.Length; i++)
                if (header[i] != Magic[i])
                    throw new BackupEncryptionException(
                        "الملف ليس نسخة مشفرة بصيغة TRIPLE.A المعروفة، ولم يتم فك أي شيء.");
            if (header[Magic.Length] != FormatVersion)
                throw new BackupEncryptionException(
                    "إصدار صيغة التشفير في الملف غير مدعوم في هذا الإصدار من البرنامج، " +
                    "ولم يتم فك أي شيء.");

            int offset = Magic.Length + 1;
            iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(offset, 4));
            offset += 4;
            salt = header.AsSpan(offset, SaltSize).ToArray();
            offset += SaltSize;
            baseNonce = header.AsSpan(offset, NonceSize).ToArray();
            offset += NonceSize;
            chunkSize = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(offset, 4));

            if (iterations < MinAcceptedIterations || iterations > MaxAcceptedIterations ||
                chunkSize <= 0 || chunkSize > MaxAcceptedChunkSize)
                throw new WrongBackupPasswordException();
        }

        private static byte[] DeriveKey(string password, byte[] salt, int iterations)
        {
            byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
            try
            {
                return Rfc2898DeriveBytes.Pbkdf2(
                    passwordBytes, salt, iterations, HashAlgorithmName.SHA256, KeySize);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(passwordBytes);
            }
        }

        private static byte[] ChunkNonce(byte[] baseNonce, long chunkIndex)
        {
            byte[] nonce = (byte[])baseNonce.Clone();
            uint tail = BinaryPrimitives.ReadUInt32BigEndian(nonce.AsSpan(NonceSize - 4, 4));
            BinaryPrimitives.WriteUInt32BigEndian(
                nonce.AsSpan(NonceSize - 4, 4), tail ^ (uint)chunkIndex);
            return nonce;
        }

        private static byte[] ChunkAad(byte[] header, long chunkIndex, bool isFinal)
        {
            byte[] aad = new byte[header.Length + 8 + 1];
            header.CopyTo(aad, 0);
            BinaryPrimitives.WriteInt64BigEndian(aad.AsSpan(header.Length, 8), chunkIndex);
            aad[^1] = isFinal ? (byte)1 : (byte)0;
            return aad;
        }

        private static int ReadFully(Stream stream, byte[] buffer)
        {
            int total = 0;
            while (total < buffer.Length)
            {
                int read = stream.Read(buffer, total, buffer.Length - total);
                if (read <= 0)
                    break;
                total += read;
            }
            return total;
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // تنظيف مؤقت لا يجب أن يفشل العملية الأصلية
            }
        }
    }

    /// <summary>
    /// كلمة سر تشفير النسخ المحفوظة على هذا الجهاز: مشفرة بـ DPAPI
    /// (نطاق المستخدم الحالي) في ملف مستقل خارج ملف الإعدادات —
    /// لأن ملف الإعدادات نفسه يدخل النسخة الشاملة بالمرفقات، ولو
    /// حُملت كلمة السر فيه لسافرت مع كل نسخة. الملف هنا ليس من جذور
    /// مرفقات النسخ الشامل فلا يدخلها أبدًا.
    ///
    /// يُحفظ مع الحالية «السابقة» أيضًا للفك فقط: تغيير كلمة السر
    /// بينما نسخة Drive والنسخ القديمة ما زالت بالقديمة كان سيوقف
    /// المزامنة (تنزيل المقارنة يفشل فكه بالجديدة) — الفك يجرب
    /// الحالية ثم السابقة، والإنشاء/الرفع بالحالية وحدها دائمًا.
    ///
    /// لماذا تُحفظ أصلًا؟ النسخ التلقائية/اليومية/المجدولة ومزامنة
    /// Drive التلقائية تعمل بلا مستخدم حاضر يطلب منه كلمة سر كل مرة.
    /// المقايضة بصراحة: من يسيطر على حساب ويندوز نفسه يستطيع فك
    /// DPAPI والحصول على كلمة السر — التشفير يحمي ملف النسخة/Drive
    /// إذا تسرّب وحده، ولا يحمي جهازًا مخترقًا بحسابه. انظر
    /// docs/SECURITY-BACKUP-ENCRYPTION.md.
    /// </summary>
    public sealed class BackupEncryptionSecretStore
    {
        private readonly string _path;
        private readonly Func<byte[], byte[]> _protect;
        private readonly Func<byte[], byte[]> _unprotect;

        public BackupEncryptionSecretStore()
            : this(DefaultPath, DpapiProtect, DpapiUnprotect)
        {
        }

        /// <summary>منشئ قابل للاختبار بمسار وحماية اصطناعيين.</summary>
        public BackupEncryptionSecretStore(
            string path, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
        {
            _path = path;
            _protect = protect;
            _unprotect = unprotect;
        }

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppProfile.LocalRootName, "backup-encryption.secret");

        public bool HasPassword => TryGetPassword() != null;

        private sealed class StoredSecrets
        {
            public string? Current { get; set; }
            public string? Previous { get; set; }
        }

        public void SavePassword(string password)
        {
            if (string.IsNullOrEmpty(password) ||
                password.Length < BackupFileEncryption.MinPasswordLength)
                throw new BackupEncryptionException(
                    $"كلمة سر تشفير النسخ يجب أن تكون {BackupFileEncryption.MinPasswordLength} " +
                    "أحرف على الأقل.");
            // الحالية تصبح «السابقة» للفك فقط حتى تُستبدل نسخة
            // Drive والنسخ القديمة تدريجيًا بالجديدة.
            StoredSecrets existing = LoadSecrets();
            var secrets = new StoredSecrets
            {
                Current = password,
                Previous = string.Equals(existing.Current, password, StringComparison.Ordinal)
                    ? existing.Previous
                    : existing.Current
            };
            string? dir = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string tempPath = _path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(tempPath,
                    _protect(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(secrets))));
                File.Move(tempPath, _path, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }

        private StoredSecrets LoadSecrets()
        {
            try
            {
                if (!File.Exists(_path))
                    return new StoredSecrets();
                byte[] plain = _unprotect(File.ReadAllBytes(_path));
                string text = Encoding.UTF8.GetString(plain);
                CryptographicOperations.ZeroMemory(plain);
                if (text.TrimStart().StartsWith("{", StringComparison.Ordinal))
                    return JsonSerializer.Deserialize<StoredSecrets>(text)
                           ?? new StoredSecrets();
                // صيغة أولى: كلمة السر وحدها نصًا
                return new StoredSecrets { Current = text };
            }
            catch
            {
                // DPAPI مرتبط بالجهاز والحساب: ملف منقول/تالف = لا كلمة
                // سر، وتفشل النسخ المشفرة صراحة بدل الرجوع لغير مشفر.
                return new StoredSecrets();
            }
        }

        /// <summary>كلمة السر الحالية المحفوظة أو null.</summary>
        public string? TryGetPassword()
        {
            string? current = LoadSecrets().Current;
            return string.IsNullOrEmpty(current) ? null : current;
        }

        /// <summary>
        /// كلمات سر الفك بالترتيب: الحالية ثم السابقة (بلا تكرار).
        /// للإنشاء لا تُستخدم إلا الحالية أبدًا.
        /// </summary>
        public IReadOnlyList<string> TryGetDecryptPasswords()
        {
            StoredSecrets secrets = LoadSecrets();
            return new[] { secrets.Current, secrets.Previous }
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p => p!)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        public void DeletePassword()
        {
            try
            {
                if (File.Exists(_path))
                    File.Delete(_path);
            }
            catch (Exception ex)
            {
                throw new BackupEncryptionException(
                    "تعذر حذف كلمة سر التشفير المحفوظة: " + ex.Message, ex);
            }
        }

        private static byte[] DpapiProtect(byte[] plain) =>
            ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);

        private static byte[] DpapiUnprotect(byte[] encrypted) =>
            ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
    }

    /// <summary>
    /// سياسة التشفير من الإعدادات الموحدة (تُضبط من صفحة النسخ الاحتياطي): هل هو مفعَّل، وما كلمة سره،
    /// وما المسار الفعلي لنسخة جديدة. نقطة القرار الوحيدة حتى لا
    /// يختلف مسار نسخ عن آخر (يدوي/تلقائي/يومي/مجدول/Drive).
    /// </summary>
    public static class BackupEncryptionPolicy
    {
        private static BackupEncryptionSecretStore _store = new();

        /// <summary>لاستبدال مخزن السر في الاختبارات فقط.</summary>
        internal static void UseSecretStoreForTests(BackupEncryptionSecretStore store) =>
            _store = store;

        // تجاوز اختبار معزول بـ AsyncLocal: تفعيل التشفير في
        // الإعدادات العالمية أثناء اختبار كان سيتسرب لاختبارات
        // متوازية تنشئ نسخًا. لا يُستخدم في الإنتاج أبدًا.
        private static readonly AsyncLocal<(bool Enabled, string? Password, string? Previous)?>
            TestOverride = new();

        internal static IDisposable UseEncryptionForTests(
            bool enabled, string? password, string? previousPassword = null)
        {
            var previous = TestOverride.Value;
            TestOverride.Value = (enabled, password, previousPassword);
            return new TestOverrideScope(previous);
        }

        private sealed class TestOverrideScope : IDisposable
        {
            private readonly (bool, string?, string?)? _previous;
            public TestOverrideScope((bool, string?, string?)? previous) =>
                _previous = previous;
            public void Dispose() => TestOverride.Value = _previous;
        }

        public static bool IsEnabled =>
            TestOverride.Value?.Enabled ??
            SettingsManager.CurrentSettings?.BackupEncryptionEnabled == true;

        public static bool HasStoredPassword =>
            TestOverride.Value is { } o ? o.Password != null : _store.HasPassword;

        public static string? TryGetStoredPassword() =>
            TestOverride.Value is { } o ? o.Password : _store.TryGetPassword();

        /// <summary>كلمات سر الفك المحفوظة: الحالية ثم السابقة.</summary>
        public static IReadOnlyList<string> TryGetDecryptPasswords() =>
            TestOverride.Value is { } o
                ? new[] { o.Password, o.Previous }
                    .Where(p => !string.IsNullOrEmpty(p))
                    .Select(p => p!)
                    .Distinct(StringComparer.Ordinal)
                    .ToList()
                : _store.TryGetDecryptPasswords();

        /// <summary>
        /// كلمة سر إنشاء نسخة مشفرة جديدة: null إن كان التشفير معطلًا
        /// (نسخة عادية كما كانت)، وترمي إن كان مفعَّلًا بلا كلمة سر —
        /// لا رجوع صامت لنسخة غير مشفرة أبدًا.
        /// </summary>
        public static string? PasswordForNewBackup() =>
            IsEnabled
                ? TryGetStoredPassword() ?? throw new BackupPasswordMissingException()
                : null;

        /// <summary>حفظ/تغيير كلمة السر (إعدادات Admin/Manager فقط).</summary>
        public static void SavePassword(string password)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.ManageSettings))
                throw new PermissionDeniedException(AppPermission.ManageSettings,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.ManageSettings));
            _store.SavePassword(password);
        }

        /// <summary>حذف كلمة السر المحفوظة (إعدادات Admin/Manager فقط).</summary>
        public static void DeleteStoredPassword()
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.ManageSettings))
                throw new PermissionDeniedException(AppPermission.ManageSettings,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.ManageSettings));
            _store.DeletePassword();
        }

        /// <summary>
        /// المسار الفعلي الذي ستُكتب فيه نسخة جديدة لوجهة مقصودة:
        /// ‎.enc‎ ملحق إن كان التشفير مفعَّلًا. وجهة ‎.enc‎ مع تشفير
        /// معطَّل تُرفض لاحقًا في الخدمة حتى لا يُكتب صريح باسم مشفر.
        /// </summary>
        public static string ActualDestinationPath(string destinationPath) =>
            IsEnabled
                ? BackupFileEncryption.EncryptedPathFor(destinationPath)
                : destinationPath;

        /// <summary>
        /// تشفير ملف نسخة صريح أُنشئ للتو في مكانه إن كان التشفير
        /// مفعَّلًا (نسخ أمان قبل ترحيل/تنزيل سحابي): يعيد المسار
        /// الفعلي (.enc) ويحذف الصريح، أو المسار كما هو إن كان معطلًا.
        /// </summary>
        public static string EncryptInPlaceIfEnabled(string plainBackupPath)
        {
            string? password = PasswordForNewBackup();
            if (password == null)
                return plainBackupPath;
            string encryptedPath = BackupFileEncryption.EncryptedPathFor(plainBackupPath);
            BackupFileEncryption.EncryptFile(plainBackupPath, encryptedPath, password);
            File.Delete(plainBackupPath);
            return encryptedPath;
        }
    }
}
