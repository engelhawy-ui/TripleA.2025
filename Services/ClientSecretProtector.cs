using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace SimpleAccountingAppNew.Services
{
    public enum ClientSecretReadStatus
    {
        Empty,
        /// <summary>قيمة مشفرة وفُكّت بنجاح.</summary>
        Decrypted,
        /// <summary>قيمة قديمة بنص صريح (قبل التشفير) — تُشفَّر عند أول حفظ/تشغيل.</summary>
        LegacyPlaintext,
        /// <summary>قيمة بصيغة مشفرة لكن تعذّر فكّها (مفتاح مختلف/تلف). لا تُستبدل صامتاً.</summary>
        Undecryptable,
    }

    /// <summary>
    /// تشفير كلمة مرور بوابة العميل (UrbanPassword) عند الحفظ وفكّها عند
    /// العرض المصرّح، بـ AES-256-GCM ومفتاح ينتقل مع ملف القاعدة نفسه.
    ///
    /// المقايضة بصراحة: لا يوجد مفتاح مستخدم منفصل، فالمفتاح مشتق من
    /// هوية سلالة القاعدة (_SyncMeta.DatabaseId) إن وُجدت — وبذلك يعمل
    /// الفك على أي جهاز تصل إليه القاعدة وبعد الدمج بين نسخ السلالة
    /// نفسها — أو من سر عشوائي محفوظ في _SyncMeta عند غياب الهوية.
    /// هذا يمنع القراءة العابرة (تصدير عمود، لقطة، تسرب جزئي، إرسال
    /// للذكاء الاصطناعي) لكنه ليس حماية من مالك ملف القاعدة الكامل،
    /// إذ يستطيع اشتقاق المفتاح من الملف نفسه. البديل DPAPI كان سيكسر
    /// نقل القاعدة لجهاز آخر بصمت، فلم يُختر. مسار الاسترداد عند تعذر
    /// الفك: القيمة الأصلية محفوظة كما هي ولا تُمسح، ويعيد المدير
    /// إدخال كلمة المرور من صفحة العميل فتُشفَّر بالمفتاح الحالي.
    /// </summary>
    public static class ClientSecretProtector
    {
        public const string ProtectedPrefix = "enc:v1:";
        private const string MetaTable = "_SyncMeta";
        private const string DatabaseIdKey = "DatabaseId";
        private const string StoredKeyKey = "ClientSecretKeyV1";
        private const int NonceSize = 12;
        private const int TagSize = 16;
        private const int KeySize = 32;

        public static bool IsProtected(string? stored) =>
            stored != null && stored.StartsWith(ProtectedPrefix, StringComparison.Ordinal);

        /// <summary>تشفير قيمة صريحة. الفارغ يبقى فارغاً (null).</summary>
        public static string? Protect(AppDbContext context, string? plaintext)
        {
            if (string.IsNullOrEmpty(plaintext)) return null;
            var key = GetPrimaryKey(context);
            return ProtectWithKey(key, plaintext);
        }

        internal static string ProtectWithKey(byte[] key, string plaintext)
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var plainBytes = Encoding.UTF8.GetBytes(plaintext);
            var cipher = new byte[plainBytes.Length];
            var tag = new byte[TagSize];
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plainBytes, cipher, tag);
            var payload = new byte[NonceSize + TagSize + cipher.Length];
            Buffer.BlockCopy(nonce, 0, payload, 0, NonceSize);
            Buffer.BlockCopy(tag, 0, payload, NonceSize, TagSize);
            Buffer.BlockCopy(cipher, 0, payload, NonceSize + TagSize, cipher.Length);
            return ProtectedPrefix + Convert.ToBase64String(payload);
        }

        /// <summary>قراءة قيمة مخزنة: فك المشفر، وتمييز القديم الصريح والمتعذر فكّه.</summary>
        public static (string? Value, ClientSecretReadStatus Status) Unprotect(
            AppDbContext context, string? stored)
        {
            if (string.IsNullOrEmpty(stored))
                return (null, ClientSecretReadStatus.Empty);
            if (!IsProtected(stored))
                return (stored, ClientSecretReadStatus.LegacyPlaintext);

            foreach (var key in GetCandidateKeys(context))
            {
                if (TryDecryptWithKey(key, stored, out var value))
                    return (value, ClientSecretReadStatus.Decrypted);
            }
            return (null, ClientSecretReadStatus.Undecryptable);
        }

        internal static bool TryDecryptWithKey(byte[] key, string stored, out string? value)
        {
            value = null;
            try
            {
                var payload = Convert.FromBase64String(stored.Substring(ProtectedPrefix.Length));
                if (payload.Length < NonceSize + TagSize) return false;
                var nonce = payload.AsSpan(0, NonceSize);
                var tag = payload.AsSpan(NonceSize, TagSize);
                var cipher = payload.AsSpan(NonceSize + TagSize);
                var plain = new byte[cipher.Length];
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, plain);
                value = Encoding.UTF8.GetString(plain);
                return true;
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                return false;
            }
        }

        /// <summary>
        /// تشفير كل القيم القديمة الصريحة في Clients.UrbanPassword.
        /// يُستدعى عند بدء التشغيل بعد الترحيلات؛ آمن للتكرار ولا يمس
        /// القيم المشفرة أو المتعذر فكّها. يرجع عدد ما شُفّر.
        /// </summary>
        public static int MigrateLegacyValues(AppDbContext context)
        {
            var legacy = context.Clients
                .Where(c => c.UrbanPassword != null && c.UrbanPassword != "")
                .ToList()
                .Where(c => !IsProtected(c.UrbanPassword))
                .ToList();
            if (legacy.Count == 0) return 0;

            var key = GetPrimaryKey(context);
            foreach (var client in legacy)
                client.UrbanPassword = ProtectWithKey(key, client.UrbanPassword!);
            context.SaveChanges();
            return legacy.Count;
        }

        // المفتاح الأساسي للتشفير: مشتق من هوية السلالة إن وُجدت (ثابت
        // عبر نسخ القاعدة والدمج)، وإلا سر عشوائي محفوظ مع القاعدة.
        private static byte[] GetPrimaryKey(AppDbContext context)
        {
            var databaseId = ReadMeta(context, DatabaseIdKey);
            if (!string.IsNullOrEmpty(databaseId))
                return DeriveKeyFromDatabaseId(databaseId);
            return GetOrCreateStoredKey(context);
        }

        // مفاتيح مرشحة للفك: الأساسي والبديل معاً حتى تنجو القيم المشفرة
        // قبل اعتماد هوية السلالة أو بعده.
        private static IEnumerable<byte[]> GetCandidateKeys(AppDbContext context)
        {
            var databaseId = ReadMeta(context, DatabaseIdKey);
            if (!string.IsNullOrEmpty(databaseId))
                yield return DeriveKeyFromDatabaseId(databaseId);
            var stored = ReadMeta(context, StoredKeyKey);
            if (!string.IsNullOrEmpty(stored))
            {
                byte[]? key = null;
                try { key = Convert.FromBase64String(stored); }
                catch (FormatException) { /* سر تالف: يُتجاهل ولا يُستبدل صامتاً */ }
                if (key is { Length: KeySize }) yield return key;
            }
        }

        internal static byte[] DeriveKeyFromDatabaseId(string databaseId)
        {
            // HKDF-SHA256 بملح/سياق ثابتين خاصين بهذا الاستخدام فقط.
            return HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                Encoding.UTF8.GetBytes(databaseId),
                KeySize,
                salt: Encoding.UTF8.GetBytes("TRIPLE.A client-secret v1"),
                info: Encoding.UTF8.GetBytes("UrbanPassword"));
        }

        private static byte[] GetOrCreateStoredKey(AppDbContext context)
        {
            var existing = ReadMeta(context, StoredKeyKey);
            if (!string.IsNullOrEmpty(existing))
            {
                try
                {
                    var key = Convert.FromBase64String(existing);
                    if (key.Length == KeySize) return key;
                }
                catch (FormatException) { /* يُنشأ بديل أدناه */ }
            }

            var newKey = RandomNumberGenerator.GetBytes(KeySize);
            WriteMeta(context, StoredKeyKey, Convert.ToBase64String(newKey));
            // إعادة قراءة ما استقر فعلاً تحسباً لسباق كتابة.
            var settled = ReadMeta(context, StoredKeyKey);
            if (!string.IsNullOrEmpty(settled))
            {
                try
                {
                    var key = Convert.FromBase64String(settled);
                    if (key.Length == KeySize) return key;
                }
                catch (FormatException) { }
            }
            return newKey;
        }

        private static bool IsPostgres(AppDbContext context) =>
            (context.Database.ProviderName ?? string.Empty)
                .Contains("Npgsql", StringComparison.OrdinalIgnoreCase);

        private static string MetaTableSql(AppDbContext context) =>
            IsPostgres(context)
                ? "triplea.\"" + MetaTable + "\""
                : "\"" + MetaTable + "\"";

        private static string? ReadMeta(AppDbContext context, string key)
        {
            var connection = context.Database.GetDbConnection();
            bool openedHere = connection.State != System.Data.ConnectionState.Open;
            if (openedHere) connection.Open();
            try
            {
                using var check = connection.CreateCommand();
                check.CommandText = IsPostgres(context)
                    ? "SELECT COUNT(*) FROM information_schema.tables "
                      + "WHERE table_schema='triplea' AND table_name=@name"
                    : "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
                var p = check.CreateParameter();
                p.ParameterName = "@name";
                p.Value = MetaTable;
                check.Parameters.Add(p);
                if (Convert.ToInt64(check.ExecuteScalar()) == 0) return null;

                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT \"Value\" FROM {MetaTableSql(context)} WHERE \"Key\" = @key";
                var kp = command.CreateParameter();
                kp.ParameterName = "@key";
                kp.Value = key;
                command.Parameters.Add(kp);
                return command.ExecuteScalar() as string;
            }
            finally
            {
                if (openedHere) connection.Close();
            }
        }

        private static void WriteMeta(AppDbContext context, string key, string value)
        {
            var connection = context.Database.GetDbConnection();
            bool openedHere = connection.State != System.Data.ConnectionState.Open;
            if (openedHere) connection.Open();
            try
            {
                if (!IsPostgres(context))
                {
                    using var create = connection.CreateCommand();
                    create.CommandText =
                        $"CREATE TABLE IF NOT EXISTS \"{MetaTable}\" (\"Key\" TEXT PRIMARY KEY, \"Value\" TEXT)";
                    create.ExecuteNonQuery();
                }
                // PostgreSQL: الجدول يُنشأ إداريًا مع ترقية المخطط
                // على السيرفر المُدار؛ جهاز العميل لا يملك DDL.

                using var insert = connection.CreateCommand();
                insert.CommandText = IsPostgres(context)
                    ? $"INSERT INTO {MetaTableSql(context)} (\"Key\", \"Value\") VALUES (@key, @value) ON CONFLICT (\"Key\") DO NOTHING"
                    : $"INSERT OR IGNORE INTO \"{MetaTable}\" (\"Key\", \"Value\") VALUES (@key, @value)";
                var kp = insert.CreateParameter();
                kp.ParameterName = "@key";
                kp.Value = key;
                insert.Parameters.Add(kp);
                var vp = insert.CreateParameter();
                vp.ParameterName = "@value";
                vp.Value = value;
                insert.Parameters.Add(vp);
                insert.ExecuteNonQuery();
            }
            finally
            {
                if (openedHere) connection.Close();
            }
        }
    }
}
