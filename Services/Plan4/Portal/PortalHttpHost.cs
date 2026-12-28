// خطة 4 — مهمتا 76 و77 (موجة ثانية): مضيف API منفصل فعلي
// HTTP فوق PortalApiService، بمصادقة جلسة/رمز وحد معدل
// واستبدال تذكرة المستند بملف آمن.
//
// حدود صريحة:
// - المعالج (PortalHttpHandler) لا يرى DbContext ولا جدولًا:
//   يعرف PortalApiService ومخزن جلسات ومتحقق هوية ومصدر منح
//   ومخزن ملفات فقط. الوصول لقاعدة البيانات محصور في
//   EfPortalStore وخدمة التشغيل ومتحقق مستخدمي المكتب،
//   وكلها خلف واجهات الخدمة لا في مسار الطلب نفسه.
// - المصادقة: موظف المكتب باسم مستخدم وكلمة مرور من جدول
//   Users القائم (PasswordHasher نفسه، والمعطَّل أو المجبَر
//   على تغيير كلمة مروره لا يدخل من البوابة)، والعميل وعضو
//   الاتحاد برمز جلسة معتم يصدره مكتب مخوّل بإدارة الوصول
//   بعد وجود منحة محفوظة له. الرمز الخام لا يُحفظ أبدًا:
//   بصمته SHA-256 فقط في ذاكرة عملية المضيف، وعمره ≤12
//   ساعة، وإلغاؤه فوري، والمنح تُعاد قراءتها في كل طلب فلا
//   تعيش صلاحية سُحبت بعد إصدار الرمز.
// - لا كلمات مرور عملاء في النموذج أصلًا، فلا اختراع جدول
//   أسرار جديد هنا؛ إصدار الرمز للعميل مسار مكتبي موثق،
//   وتسجيل دخول ذاتي بكلمة مرور للعميل قرار لاحق منفصل.
// - الربط الافتراضي Loopback فقط؛ التعريض الخارجي وTLS
//   قرار نشر لاحق (وكيل عكسي)، ولا يُفتح منفذ من هنا
//   تلقائيًا عند بدء البرنامج المكتبي.
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>طلب HTTP كما يراه المعالج، بلا أنواع خادم بعينه.</summary>
    public sealed record PortalHttpRequest(
        string Method, string Path,
        IReadOnlyDictionary<string, string> Query,
        IReadOnlyDictionary<string, string> Headers,
        string? Body)
    {
        public string? Header(string name) =>
            Headers.TryGetValue(name, out string? value)
                ? value
                : null;
    }

    /// <summary>رد HTTP: حالة ونوع محتوى وجسم بايتات أو تدفق ملف.</summary>
    public sealed class PortalHttpResponse : IDisposable
    {
        public int StatusCode { get; init; }
        public string ContentType { get; init; } =
            "application/json; charset=utf-8";
        public byte[] BodyBytes { get; init; } = Array.Empty<byte>();
        public Stream? BodyStream { get; init; }
        public Dictionary<string, string> Headers { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public string BodyText => Encoding.UTF8.GetString(BodyBytes);

        public void Dispose() => BodyStream?.Dispose();
    }

    /// <summary>هوية متحقق منها قبل إصدار جلسة.</summary>
    public sealed record PortalAuthenticatedIdentity(
        string PrincipalId, PortalPrincipalKind Kind,
        PortalOfficeRole OfficeRole, string DisplayName);

    /// <summary>تحقق هوية دخول (مكتب حاليًا) بلا جلسات هنا.</summary>
    public interface IPortalCredentialVerifier
    {
        Task<PortalAuthenticatedIdentity?> VerifyAsync(
            string username, string password,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// تحقق موظف المكتب من جدول Users القائم وPasswordHasher
    /// نفسه. عضو مجلس الاتحاد لا يدخل بدور مكتبي (قراءة أي
    /// عميل/اتحاد تسريب)؛ طريقه منحة اتحاد ورمز جلسة.
    /// </summary>
    public sealed class EfOfficeCredentialVerifier
        : IPortalCredentialVerifier
    {
        private readonly Func<DbContext> _contextFactory;

        public EfOfficeCredentialVerifier(
            Func<DbContext> contextFactory) =>
            _contextFactory = contextFactory
                ?? throw new ArgumentNullException(
                    nameof(contextFactory));

        public async Task<PortalAuthenticatedIdentity?> VerifyAsync(
            string username, string password,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(username)
                || string.IsNullOrEmpty(password))
                return null;
            string name = username.Trim();
            using DbContext db = _contextFactory();
            User? user = await db.Set<User>()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    u => u.Username == name, cancellationToken)
                .ConfigureAwait(false);
            if (user == null || !user.IsActive
                || user.MustChangePassword)
                return null;
            bool ok;
            try
            {
                ok = PasswordHasher.VerifyPassword(
                    password, user.PasswordHash);
            }
            catch
            {
                return null;
            }
            if (!ok) return null;
            PortalOfficeRole? role = user.Role switch
            {
                UserRole.Admin => PortalOfficeRole.Admin,
                UserRole.Manager => PortalOfficeRole.Manager,
                UserRole.Accountant => PortalOfficeRole.Accountant,
                UserRole.Employee => PortalOfficeRole.Viewer,
                UserRole.Viewer => PortalOfficeRole.Viewer,
                _ => null
            };
            if (role == null) return null;
            return new PortalAuthenticatedIdentity(
                "office:" + user.Id.ToString(
                    CultureInfo.InvariantCulture),
                PortalPrincipalKind.OfficeUser, role.Value,
                user.Username);
        }
    }

    /// <summary>مصدر منح الفاعل كما تُقرأ في كل طلب.</summary>
    public interface IPortalGrantSource
    {
        Task<IReadOnlyList<PortalGrant>> ListGrantsAsync(
            string tenantKey, string principalId,
            CancellationToken cancellationToken = default);
    }

    /// <summary>منح من مخزن البوابة EF نفسه.</summary>
    public sealed class EfPortalGrantSource : IPortalGrantSource
    {
        private readonly EfPortalStore _store;

        public EfPortalGrantSource(EfPortalStore store) =>
            _store = store
                ?? throw new ArgumentNullException(nameof(store));

        public Task<IReadOnlyList<PortalGrant>> ListGrantsAsync(
            string tenantKey, string principalId,
            CancellationToken cancellationToken = default) =>
            _store.ListGrantsAsync(
                tenantKey, principalId, cancellationToken);
    }

    /// <summary>جلسة محفوظة ببصمة رمزها فقط.</summary>
    public sealed record PortalSessionRecord(
        string PrincipalId, string TenantKey,
        PortalPrincipalKind Kind, PortalOfficeRole OfficeRole,
        string DisplayName, string SessionId,
        DateTime AuthenticatedAtUtc, DateTime ExpiresAtUtc,
        int RevocationVersion);

    /// <summary>
    /// جلسات رموز معتمة في ذاكرة المضيف: إصدار وتحقق وإلغاء
    /// فوري وإبطال كل جلسات فاعل برقم إلغاء. إعادة تشغيل
    /// المضيف تنهي الجلسات (دخول جديد) ولا تمس البيانات.
    /// </summary>
    public sealed class PortalSessionStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, PortalSessionRecord>
            _byTokenHash = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _revocation =
            new(StringComparer.Ordinal);

        private static string Hash(string token) =>
            PortalIdempotency.ComputeFingerprint(token.Trim());

        private static string Key(string tenantKey, string principalId) =>
            tenantKey.Trim() + "|" + principalId.Trim();

        public (string Token, PortalSessionRecord Session) Issue(
            string tenantKey, PortalAuthenticatedIdentity identity,
            DateTime nowUtc, TimeSpan? lifetime = null)
        {
            TimeSpan life = lifetime ?? TimeSpan.FromHours(8);
            if (life <= TimeSpan.Zero
                || life > PortalSessionClaims.MaxLifetime)
                life = PortalSessionClaims.MaxLifetime;
            string token = Convert.ToHexString(
                RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            lock (_sync)
            {
                string key = Key(tenantKey, identity.PrincipalId);
                int version = _revocation.GetValueOrDefault(key);
                var session = new PortalSessionRecord(
                    identity.PrincipalId, tenantKey.Trim(),
                    identity.Kind, identity.OfficeRole,
                    identity.DisplayName,
                    Guid.NewGuid().ToString("N"),
                    nowUtc, nowUtc.Add(life), version);
                _byTokenHash[Hash(token)] = session;
                return (token, session);
            }
        }

        public PortalSessionRecord? TryGet(
            string? token, DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            lock (_sync)
            {
                if (!_byTokenHash.TryGetValue(
                        Hash(token), out PortalSessionRecord? session))
                    return null;
                int current = _revocation.GetValueOrDefault(
                    Key(session.TenantKey, session.PrincipalId));
                if (session.ExpiresAtUtc <= nowUtc
                    || session.RevocationVersion != current)
                {
                    _byTokenHash.Remove(Hash(token));
                    return null;
                }
                return session;
            }
        }

        public void Revoke(string? token)
        {
            if (string.IsNullOrWhiteSpace(token)) return;
            lock (_sync) _byTokenHash.Remove(Hash(token));
        }

        /// <summary>إبطال كل جلسات فاعل دفعة واحدة.</summary>
        public void RevokePrincipal(
            string tenantKey, string principalId)
        {
            lock (_sync)
            {
                string key = Key(tenantKey, principalId);
                _revocation[key] =
                    _revocation.GetValueOrDefault(key) + 1;
                foreach (string hash in _byTokenHash
                    .Where(x => Key(
                        x.Value.TenantKey, x.Value.PrincipalId)
                        == key)
                    .Select(x => x.Key).ToList())
                    _byTokenHash.Remove(hash);
            }
        }
    }

    /// <summary>
    /// مخزن ملفات مستندات البوابة على قرص الخادم: مفتاح
    /// التخزين اسم ملف معتم واحد بلا فواصل مسار ولا صعود
    /// مجلدات، والمسار المحسوب يجب أن يبقى داخل الجذر.
    /// </summary>
    public sealed class SafePortalDocumentFileStore
    {
        private readonly string _root;

        public SafePortalDocumentFileStore(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException(
                    "جذر ملفات مستندات البوابة مطلوب.",
                    nameof(rootDirectory));
            _root = Path.GetFullPath(rootDirectory.Trim());
        }

        public Stream? OpenRead(string? storageKey)
        {
            if (string.IsNullOrWhiteSpace(storageKey)) return null;
            string key = storageKey.Trim();
            if (key.Length > 256 || key.Contains(".."))
                return null;
            foreach (char c in key)
            {
                bool allowed = c >= 'a' && c <= 'z'
                    || c >= 'A' && c <= 'Z'
                    || c >= '0' && c <= '9'
                    || c == '-' || c == '_' || c == '.';
                if (!allowed) return null;
            }
            string full = Path.GetFullPath(
                Path.Combine(_root, key));
            string rootPrefix = _root.EndsWith(
                    Path.DirectorySeparatorChar.ToString(),
                    StringComparison.Ordinal)
                ? _root
                : _root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(
                    rootPrefix, StringComparison.OrdinalIgnoreCase))
                return null;
            return File.Exists(full)
                ? new FileStream(
                    full, FileMode.Open, FileAccess.Read,
                    FileShare.Read)
                : null;
        }
    }
}
