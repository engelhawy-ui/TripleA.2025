using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// مفتاح جهاز قابل للإلغاء لخادم التحديث الخاص (مرحلة ب،
    /// التصميم والعميل الآن والخادم لاحقًا — انظر
    /// docs/UPDATE-SECURITY-PHASE-A.md §4).
    ///
    /// كل جهاز يولّد مفتاحًا عشوائيًا 256 بت مرة واحدة، يُخزن
    /// محليًا مشفرًا بـDPAPI لحساب المستخدم الحالي فقط، ولا
    /// يغادر الجهاز إلا في ترويسة طلب لخادم التحديث الخاص
    /// المهيأ صراحة عبر HTTPS (UpdateDownloadPolicy يرفض أي
    /// مضيف عام). التسجيل عند الخادم ببصمة المفتاح
    /// (SHA-256) فقط: الخادم لا يخزن المفتاح الخام، فتسرب
    /// قاعدة الخادم لا يمنح مفاتيح أجهزة.
    ///
    /// الإلغاء خادميًا يمنع تنزيلًا جديدًا ولا يعطّل برنامجًا
    /// يعمل أبدًا: عند رد الخادم بالإلغاء يُعلَّم المفتاح محليًا
    /// ملغيًا فتتوقف محاولات التنزيل برسالة عربية، والبرنامج
    /// وبياناته كما هما. التدوير يولّد مفتاحًا جديدًا يبقى
    /// «بانتظار التسجيل» حتى يؤكد المسؤول تسجيل بصمته، فلا
    /// يُستخدم مفتاح لم يعرفه الخادم بعد.
    /// </summary>
    internal interface IDeviceKeyProtector
    {
        byte[] Protect(byte[] plain);
        byte[] Unprotect(byte[] protectedBytes);
    }

    /// <summary>تشفير DPAPI لحساب ويندوز الحالي (كبقية أسرار البرنامج).</summary>
    internal sealed class DpapiDeviceKeyProtector : IDeviceKeyProtector
    {
        public byte[] Protect(byte[] plain)
            => ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        public byte[] Unprotect(byte[] protectedBytes)
            => ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
    }

    internal sealed class DeviceUpdateKeyStore
    {
        public const string HeaderName = "X-TRIPLEA-Device-Key";
        private const int KeyLengthBytes = 32;

        private readonly string _path;
        private readonly IDeviceKeyProtector _protector;

        internal DeviceUpdateKeyStore(string path, IDeviceKeyProtector protector)
        {
            _path = path;
            _protector = protector;
        }

        internal static DeviceUpdateKeyStore Default => new(
            Path.Combine(AppProfile.LocalRoot, "update-device-key.json"),
            new DpapiDeviceKeyProtector());

        private sealed class StoredIdentity
        {
            [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = "";
            [JsonPropertyName("createdUtc")] public DateTime CreatedUtc { get; set; }
            [JsonPropertyName("protectedKey")]
            public string ProtectedKeyBase64 { get; set; } = "";
            [JsonPropertyName("revokedUtc")] public DateTime? RevokedUtc { get; set; }
            [JsonPropertyName("enrollmentPending")]
            public bool EnrollmentPending { get; set; }
        }

        /// <summary>ما يُسلَّم للمسؤول/الخادم عند التسجيل: بصمة فقط، لا مفتاح.</summary>
        internal sealed record EnrollmentRecord(
            string DeviceId, string KeyFingerprintSha256,
            DateTime CreatedUtc, string AppVersion);

        internal sealed record IdentityState(
            string DeviceId, string KeyFingerprintSha256,
            DateTime CreatedUtc, bool IsRevoked, bool EnrollmentPending);

        private StoredIdentity EnsureStored()
        {
            StoredIdentity? existing = TryLoad();
            if (existing != null) return existing;
            var created = new StoredIdentity
            {
                DeviceId = Guid.NewGuid().ToString("N"),
                CreatedUtc = DateTime.UtcNow,
                ProtectedKeyBase64 = Convert.ToBase64String(
                    _protector.Protect(RandomNumberGenerator.GetBytes(KeyLengthBytes))),
                // جهاز جديد لم يسجّله المسؤول بعد: لا تنزيل خاص
                // حتى التسجيل، والبرنامج يعمل طبيعيًا بدونه
                EnrollmentPending = true,
            };
            Save(created);
            return created;
        }

        private StoredIdentity? TryLoad()
        {
            try
            {
                if (!File.Exists(_path)) return null;
                StoredIdentity? parsed = JsonSerializer.Deserialize<StoredIdentity>(
                    File.ReadAllText(_path));
                if (parsed == null
                    || string.IsNullOrWhiteSpace(parsed.DeviceId)
                    || string.IsNullOrWhiteSpace(parsed.ProtectedKeyBase64))
                    return null;
                // فك التشفير هنا للتحقق أن المفتاح سليم لحساب
                // المستخدم الحالي؛ ملف منقول من جهاز/حساب آخر
                // يفشل فيُعامل كغياب ويُولَّد مفتاح جديد لهذا الجهاز
                byte[] key = _protector.Unprotect(
                    Convert.FromBase64String(parsed.ProtectedKeyBase64));
                return key.Length == KeyLengthBytes ? parsed : null;
            }
            catch
            {
                return null;
            }
        }

        private void Save(StoredIdentity identity)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp, JsonSerializer.Serialize(identity,
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _path, overwrite: true);
        }

        private byte[] RawKey(StoredIdentity identity)
            => _protector.Unprotect(
                Convert.FromBase64String(identity.ProtectedKeyBase64));

        internal static string FingerprintOf(byte[] rawKey)
            => Convert.ToHexString(SHA256.HashData(rawKey)).ToLowerInvariant();

        internal IdentityState State()
        {
            StoredIdentity identity = EnsureStored();
            return new IdentityState(
                identity.DeviceId, FingerprintOf(RawKey(identity)),
                identity.CreatedUtc, identity.RevokedUtc != null,
                identity.EnrollmentPending);
        }

        internal EnrollmentRecord Enrollment(string appVersion)
        {
            StoredIdentity identity = EnsureStored();
            return new EnrollmentRecord(
                identity.DeviceId, FingerprintOf(RawKey(identity)),
                identity.CreatedUtc, appVersion);
        }

        /// <summary>تأكيد المسؤول أن بصمة الجهاز سُجلت خادميًا.</summary>
        internal void MarkEnrolled()
        {
            StoredIdentity identity = EnsureStored();
            identity.EnrollmentPending = false;
            identity.RevokedUtc = null;
            Save(identity);
        }

        /// <summary>
        /// تعليم المفتاح ملغيًا (رد الخادم 401/403 بالإلغاء):
        /// تتوقف تنزيلات التحديث الخاص فقط، لا البرنامج.
        /// </summary>
        internal void MarkRevoked()
        {
            StoredIdentity identity = EnsureStored();
            identity.RevokedUtc = DateTime.UtcNow;
            Save(identity);
        }

        /// <summary>
        /// تدوير: مفتاح جديد بنفس هوية الجهاز، بانتظار تسجيل
        /// بصمته الجديدة (وإلغاء القديمة خادميًا) قبل أي استخدام.
        /// يعيد سجل التسجيل الجديد لتسليمه للمسؤول.
        /// </summary>
        internal EnrollmentRecord Rotate(string appVersion)
        {
            StoredIdentity identity = EnsureStored();
            identity.ProtectedKeyBase64 = Convert.ToBase64String(
                _protector.Protect(RandomNumberGenerator.GetBytes(KeyLengthBytes)));
            identity.CreatedUtc = DateTime.UtcNow;
            identity.RevokedUtc = null;
            identity.EnrollmentPending = true;
            Save(identity);
            return Enrollment(appVersion);
        }

        /// <summary>
        /// قيمة ترويسة مفتاح الجهاز لطلب خادم التحديث الخاص، أو
        /// رفض عربي: لا خادم مهيأ، أو رابط عام/غير HTTPS/مضيف
        /// مخالف، أو مفتاح ملغي/بانتظار التسجيل. المفتاح الخام
        /// لا يخرج إلا هنا وللمضيف الخاص المهيأ وحده.
        /// </summary>
        internal bool TryBuildHeaderValue(
            string? privateUpdateUrl, string? configuredHost,
            out string headerValue, out string error)
        {
            headerValue = string.Empty;
            if (!UpdateDownloadPolicy.IsAllowedPrivateUpdateUrl(
                    privateUpdateUrl, configuredHost, out error))
                return false;
            StoredIdentity identity = EnsureStored();
            if (identity.RevokedUtc != null)
            {
                error = "مفتاح هذا الجهاز ملغي عند خادم التحديث، فلن يُنزَّل تحديث خاص. البرنامج وبياناتك يعملان كما هما؛ راجع مسؤول المكتب لإعادة تسجيل الجهاز.";
                return false;
            }
            if (identity.EnrollmentPending)
            {
                error = "هذا الجهاز غير مسجل بعد عند خادم التحديث الخاص، فلن يُنزَّل تحديث خاص حتى يسجّله مسؤول المكتب. البرنامج يعمل كما هو.";
                return false;
            }
            headerValue = identity.DeviceId + "."
                + Base64Url(RawKey(identity));
            error = string.Empty;
            return true;
        }

        private static string Base64Url(byte[] bytes)
            => Convert.ToBase64String(bytes)
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>فك قيمة الترويسة (لاختبار العقد مع الخادم).</summary>
        internal static bool TryParseHeaderValue(
            string? headerValue, out string deviceId, out byte[] rawKey)
        {
            deviceId = string.Empty;
            rawKey = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(headerValue)) return false;
            string[] parts = headerValue.Trim().Split('.');
            if (parts.Length != 2 || parts[0].Length == 0) return false;
            try
            {
                string base64 = parts[1].Replace('-', '+').Replace('_', '/');
                base64 = base64.PadRight(
                    base64.Length + (4 - base64.Length % 4) % 4, '=');
                rawKey = Convert.FromBase64String(base64);
            }
            catch
            {
                return false;
            }
            if (rawKey.Length != KeyLengthBytes) return false;
            deviceId = parts[0];
            return true;
        }
    }
}
