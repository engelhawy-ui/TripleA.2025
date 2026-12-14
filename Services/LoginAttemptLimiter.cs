using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>حالة حد محاولات الدخول لحساب واحد عند لحظة الفحص.</summary>
    public sealed record LoginLockState(
        bool IsLocked,
        TimeSpan RemainingLock,
        int FailedAttempts,
        int AttemptsRemainingBeforeLock);

    /// <summary>
    /// حد محاولات تسجيل الدخول الفاشلة (بند 22): قفل مؤقت متدرج لا
    /// دائم أبدًا، حتى لا يُقفل صاحب البرنامج خارج حسابه بلا مسار
    /// استرداد — الانتظار وحده يعيد المحاولة، والدخول الناجح يصفّر
    /// كل شيء (العدد ومستوى التدرج).
    ///
    /// القاعدة: عند بلوغ الحد المضبوط في الإعدادات (افتراضي 5، و0
    /// يعني معطَّلًا بقرار صريح من المدير) يُقفل الحساب دقيقة، وكل
    /// دفعة فشل تالية بعد انتهاء القفل تضاعف المدة (2، 4، 8… حتى
    /// سقف 60 دقيقة). أثناء القفل لا تُفحص كلمة المرور أصلًا حتى لو
    /// كانت صحيحة — وإلا كان القفل شكليًا لمن يخمّن.
    ///
    /// الحالة محفوظة في ملف محلي (login-attempts.json) بمفاتيح هي
    /// بصمة SHA-256 لاسم المستخدم لا الاسم نفسه، فتبقى عبر إعادة
    /// تشغيل البرنامج (إغلاقه وفتحه لا يصفّر العداد). بصراحة: من
    /// يملك حساب ويندوز نفسه يستطيع حذف الملف وتجاوز الحد — هذا
    /// حدٌّ ضد التخمين من شاشة الدخول، لا ضد مالك الجهاز؛ انظر
    /// docs/SECURITY-BACKUP-ENCRYPTION.md.
    /// </summary>
    public sealed class LoginAttemptLimiter
    {
        public const int DefaultMaxAttempts = 5;
        public const int MaxConfigurableAttempts = 20;
        private static readonly TimeSpan BaseLock = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan MaxLock = TimeSpan.FromMinutes(60);

        private readonly string _statePath;
        private readonly Func<DateTime> _utcNow;
        private readonly object _gate = new();

        public LoginAttemptLimiter()
            : this(DefaultStatePath, () => DateTime.UtcNow)
        {
        }

        /// <summary>منشئ قابل للاختبار بمسار وساعة اصطناعيين.</summary>
        public LoginAttemptLimiter(string statePath, Func<DateTime> utcNow)
        {
            _statePath = statePath;
            _utcNow = utcNow;
        }

        public static string DefaultStatePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TripleA_UserData", "login-attempts.json");

        /// <summary>تطبيع الحد من الإعدادات: 0 = معطَّل، والسقف 20.</summary>
        public static int NormalizeMaxAttempts(int configured) =>
            configured <= 0 ? 0 : Math.Min(configured, MaxConfigurableAttempts);

        /// <summary>مدة قفل مستوى معين (0=دقيقة، ثم مضاعفة حتى 60).</summary>
        public static TimeSpan LockDurationForLevel(int level)
        {
            double minutes = BaseLock.TotalMinutes * Math.Pow(2, Math.Max(0, level));
            return TimeSpan.FromMinutes(Math.Min(minutes, MaxLock.TotalMinutes));
        }

        /// <summary>هل الحساب مقفل الآن؟ (لا يغيّر الحالة)</summary>
        public LoginLockState Check(string username, int maxAttempts)
        {
            maxAttempts = NormalizeMaxAttempts(maxAttempts);
            if (maxAttempts == 0 || string.IsNullOrWhiteSpace(username))
                return new LoginLockState(false, TimeSpan.Zero, 0, int.MaxValue);
            lock (_gate)
            {
                Entry entry = Load().TryGetValue(KeyFor(username), out Entry? found)
                    ? found
                    : new Entry();
                return ToState(entry, maxAttempts, _utcNow());
            }
        }

        /// <summary>
        /// تسجيل محاولة فاشلة: يعيد الحالة بعدها (مقفل الآن إن بلغ
        /// الحد، أو كم محاولة تبقت قبل القفل).
        /// </summary>
        public LoginLockState RecordFailure(string username, int maxAttempts)
        {
            maxAttempts = NormalizeMaxAttempts(maxAttempts);
            if (maxAttempts == 0 || string.IsNullOrWhiteSpace(username))
                return new LoginLockState(false, TimeSpan.Zero, 0, int.MaxValue);
            lock (_gate)
            {
                Dictionary<string, Entry> state = Load();
                string key = KeyFor(username);
                Entry entry = state.TryGetValue(key, out Entry? found) ? found : new Entry();
                DateTime now = _utcNow();

                // محاولة أثناء قفل قائم لا تمدّده ولا تُحسب: القفل
                // مؤقت معلوم النهاية، وتمديده بالتخمين المستمر كان
                // سيحوّله عمليًا لقفل دائم بيد المهاجم ضد صاحب الحساب.
                if (entry.LockedUntilUtc is { } until && until > now)
                    return ToState(entry, maxAttempts, now);

                entry.FailedAttempts++;
                if (entry.FailedAttempts >= maxAttempts)
                {
                    entry.LockedUntilUtc = now + LockDurationForLevel(entry.LockLevel);
                    entry.LockLevel++;
                    entry.FailedAttempts = 0;
                }
                state[key] = entry;
                Save(state);
                return ToState(entry, maxAttempts, now);
            }
        }

        /// <summary>دخول ناجح: تصفير العدد ومستوى التدرج والقفل.</summary>
        public void RecordSuccess(string username)
        {
            if (string.IsNullOrWhiteSpace(username))
                return;
            lock (_gate)
            {
                Dictionary<string, Entry> state = Load();
                if (state.Remove(KeyFor(username)))
                    Save(state);
            }
        }

        private static LoginLockState ToState(Entry entry, int maxAttempts, DateTime now)
        {
            if (entry.LockedUntilUtc is { } until && until > now)
                return new LoginLockState(true, until - now, 0, 0);
            int remaining = Math.Max(0, maxAttempts - entry.FailedAttempts);
            return new LoginLockState(false, TimeSpan.Zero, entry.FailedAttempts, remaining);
        }

        private static string KeyFor(string username)
        {
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(username.Trim().ToLowerInvariant()));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private sealed class Entry
        {
            public int FailedAttempts { get; set; }
            public int LockLevel { get; set; }
            public DateTime? LockedUntilUtc { get; set; }
        }

        private Dictionary<string, Entry> Load()
        {
            try
            {
                if (!File.Exists(_statePath))
                    return new Dictionary<string, Entry>();
                return JsonSerializer.Deserialize<Dictionary<string, Entry>>(
                           File.ReadAllText(_statePath))
                       ?? new Dictionary<string, Entry>();
            }
            catch
            {
                // ملف تالف لا يقفل أحدًا ولا يعطل الدخول: يبدأ العداد
                // من الصفر (الحد ضد التخمين، لا بوابة إغلاق).
                return new Dictionary<string, Entry>();
            }
        }

        private void Save(Dictionary<string, Entry> state)
        {
            try
            {
                string? dir = Path.GetDirectoryName(Path.GetFullPath(_statePath));
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                string tempPath = _statePath + ".tmp-" + Guid.NewGuid().ToString("N");
                File.WriteAllText(tempPath, JsonSerializer.Serialize(state));
                File.Move(tempPath, _statePath, overwrite: true);
            }
            catch
            {
                // فشل الحفظ لا يعطل تسجيل الدخول؛ الحد يبقى في الذاكرة
                // لهذه المحاولة على الأقل عبر الحالة المعادة.
            }
        }
    }
}
