using System.Security.Cryptography;
using System.Text;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نتيجة تدقيق الحسابات الافتراضية عند بدء التشغيل.</summary>
    public sealed class DefaultAccountAuditResult
    {
        /// <summary>عدد الحسابات التي ما زالت بهاش افتراضي معروف قبل هذا التدقيق.</summary>
        public int DefaultAccountsFound { get; init; }

        /// <summary>عدد الحسابات الافتراضية التي عُطّلت في هذا التدقيق.</summary>
        public int DisabledNow { get; init; }

        /// <summary>
        /// حساب افتراضي واحد تُرك مفعَّلاً مع فرض تغيير كلمة المرور لأنه
        /// الطريق الوحيد المتبقي للدخول (لا يوجد مدير آخر بكلمة مرور خاصة).
        /// </summary>
        public bool SoleDefaultAdminKeptForRecovery { get; init; }

        /// <summary>
        /// كل الحسابات كانت افتراضية معروفة فحُذفت كلها، وستظهر شاشة
        /// أول تشغيل لإنشاء مدير بكلمة مرور يختارها صاحب البرنامج.
        /// </summary>
        public bool SeededDefaultsRemovedForFirstRun { get; init; }

        /// <summary>حسابات مزروعة الاسم بهاش قديم التنسيق فُرض عليها التغيير.</summary>
        public int LegacySeededForcedChange { get; init; }

        /// <summary>
        /// مدير صالح واحد رُقّي إلى Admin في هذا التدقيق لأنه
        /// لم يوجد مسؤول صالح واحد (فصل الأدوار كان سيقفل
        /// إدارة المستخدمين والاستعادة) — واحد فقط، لا كل
        /// المديرين: فك القفل يحتاج مسؤولًا واحدًا، وترقية
        /// الباقين توسيع صلاحية بلا حاجة. مرة واحدة فقط:
        /// بعدها يوجد مسؤول صالح فلا ترقية في التالية.
        /// </summary>
        public int ManagersPromotedToAdmin { get; init; }

        // التنبيه عند إجراء جديد فقط حتى لا يتكرر كل تشغيل بعد معالجة الوضع
        public bool NeedsAdminNotice =>
            DisabledNow > 0 || SoleDefaultAdminKeptForRecovery
            || LegacySeededForcedChange > 0
            || ManagersPromotedToAdmin > 0;
    }

    /// <summary>
    /// إبطال الحسابات المزروعة بكلمات مرور معروفة تاريخياً دون قفل صاحب
    /// البرنامج خارجاً أبداً.
    ///
    /// الكشف ببصمة SHA-256 أحادية الاتجاه لنص الهاش نفسه: البصمة لا تكشف
    /// كلمة المرور ولا الهاش ولا تصلح للدخول، ولا توجد أي قيمة سرية أو
    /// كلمة مرور افتراضية في الكود الحالي. القيم التاريخية ما زالت في
    /// ترحيلات قديمة وفي تاريخ Git (لا تُعاد كتابتها) — الحل هو إبطالها
    /// هنا، لا محوها من التاريخ. انظر docs/SECURITY-DEFAULT-ACCOUNTS.md.
    ///
    /// مسار عدم القفل:
    /// 1) إن وُجد مدير صالح مفعَّل بكلمة مرور غير افتراضية تُعطَّل كل
    ///    الحسابات الافتراضية فوراً. إدارة المستخدمين للمسؤول
    ///    (Admin) وحده منذ فصل الأدوار، فإن لم يوجد مسؤول صالح
    ///    واحد رُقّي أقدم مدير صالح وحده إلى Admin مرة واحدة
    ///    مع تنبيه حتى لا تُقفل الإدارة والاستعادة، ويعيد المسؤول
    ///    تفعيل أي حساب معطَّل بتعيين كلمة مرور جديدة له.
    /// 2) إن لم يوجد: يُترك حساب مدير افتراضي واحد فقط مفعَّلاً مع
    ///    MustChangePassword، وتُعطَّل باقي الحسابات الافتراضية. الدخول
    ///    به يفرض تغيير كلمة المرور قبل فتح أي صفحة، وبعد التغيير يُعاد
    ///    التدقيق فيعطّل ما تبقى.
    /// 3) حساب مزروع الاسم بهاش قديم التنسيق (قبل v2) لا يمكن الجزم أنه
    ///    افتراضي (ملح عشوائي)، فيُفرض تغييره عند أول دخول ناجح بدل تعطيله.
    /// </summary>
    public static class DefaultAccountGuard
    {
        // بصمات SHA-256 (hex) لنصوص هاشات مزروعة معروفة تاريخياً.
        // ليست هاشات كلمات مرور ولا تصلح للتحقق من أي كلمة مرور.
        private static readonly HashSet<string> KnownDefaultHashFingerprints =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "23aa3dae1abbb982bad1e5fa153e3c2535b8f531d45562d5f5c45b8ae832b9b0",
                "06f68b6279d67139077a107a2864c32644394c74c8c302ef2ad909549bbfaa24",
                "fc3c743b3444aff61648e7659a3fe1416de7f4f0cb1bc3727b7d634f2ab681b2",
                "84e9c684c8ceeeb789f11748d08c5adb6ab2055fa833f507554f3ed7e20c3eed",
                "4875e4a3fbfe8477118cbafecf9358e5421c06bfe650b305762116cbc3ee1919",
                "4e2f558508dd6f17ae1a014f2269fc9c4c3d85ff43999798aab42d3d46a8f5b2",
            };

        private static readonly HashSet<string> SeededUsernames =
            new(StringComparer.OrdinalIgnoreCase) { "admin", "accountant", "viewer" };

        /// <summary>آخر نتيجة تدقيق في هذه الجلسة (لتنبيه المدير بعد دخوله).</summary>
        public static DefaultAccountAuditResult? LastAudit { get; private set; }

        public static bool IsKnownDefaultHash(string? passwordHash)
        {
            if (string.IsNullOrEmpty(passwordHash)) return false;
            var fingerprint = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)));
            return KnownDefaultHashFingerprints.Contains(fingerprint);
        }

        public static bool IsSeededUsername(string? username) =>
            username != null && SeededUsernames.Contains(username.Trim());

        /// <summary>
        /// هل يجب فرض تغيير كلمة المرور على هذا الحساب عند الدخول؟
        /// (علم صريح، أو هاش افتراضي معروف، أو اسم مزروع بهاش قديم التنسيق)
        /// </summary>
        public static bool MustForcePasswordChange(User user) =>
            user.MustChangePassword
            || IsKnownDefaultHash(user.PasswordHash)
            || (IsSeededUsername(user.Username)
                && PasswordHasher.IsLegacyFormat(user.PasswordHash));

        /// <summary>دور إداري تشغيلي (Admin أو Manager)؛ إدارة
        /// المستخدمين والاستعادة للمسؤول وحده منذ فصل الأدوار.</summary>
        public static bool IsManagerRole(UserRole role) =>
            role is UserRole.Admin or UserRole.Manager;

        /// <summary>
        /// مدير صالح للاعتماد عليه في إدارة الحسابات: دور مدير،
        /// مفعَّل، وبكلمة مرور خاصة غير افتراضية. المعطَّل لا يُحسب
        /// أبدًا — عدّه كان يسمح بتعطيل/حذف آخر مدير فعلي.
        /// </summary>
        public static bool IsUsableManager(User user) =>
            user.IsActive
            && IsManagerRole(user.Role)
            && !string.IsNullOrEmpty(user.PasswordHash)
            && !IsKnownDefaultHash(user.PasswordHash);

        /// <summary>عدد المديرين الصالحين المفعَّلين (المعطَّلون مستبعدون).</summary>
        public static int CountUsableManagers(IEnumerable<User> users) =>
            users.Count(IsUsableManager);

        /// <summary>
        /// هل هذا المستخدم آخر مدير صالح مفعَّل؟ تخفيض دوره أو حذفه
        /// أو تعطيله يقفل الإدارة. مستخدم غير صالح أصلًا (معطَّل/
        /// افتراضي) ليس «آخر مدير» ولو كان وحده في الجدول.
        /// </summary>
        public static bool IsLastUsableManager(IEnumerable<User> users, User candidate) =>
            IsUsableManager(candidate)
            && !users.Any(u => u.Id != candidate.Id && IsUsableManager(u));

        /// <summary>
        /// مسؤول (Admin) صالح: مفعَّل وبكلمة مرور خاصة. منذ فصل
        /// Admin عن Manager صارت إدارة المستخدمين والاستعادة
        /// للمسؤول وحده، فوجود Manager صالح لا يكفي وحده.
        /// </summary>
        public static bool IsUsableAdmin(User user) =>
            user.IsActive
            && user.Role == UserRole.Admin
            && !string.IsNullOrEmpty(user.PasswordHash)
            && !IsKnownDefaultHash(user.PasswordHash);

        /// <summary>
        /// هل هذا آخر مسؤول صالح مفعَّل؟ تخفيضه (ولو إلى Manager)
        /// أو حذفه أو تعطيله يقفل إدارة المستخدمين والاستعادة
        /// بلا طريق رجوع من داخل البرنامج.
        /// </summary>
        public static bool IsLastUsableAdmin(IEnumerable<User> users, User candidate) =>
            IsUsableAdmin(candidate)
            && !users.Any(u => u.Id != candidate.Id && IsUsableAdmin(u));

        /// <summary>
        /// تدقيق كل الحسابات وتأمينها. آمن للتكرار (idempotent) ويُستدعى
        /// عند بدء التشغيل وبعد كل تغيير كلمة مرور مفروض.
        /// </summary>
        public static DefaultAccountAuditResult AuditAndSecure(AppDbContext context)
        {
            // مسار نظامي معرّف بسبب لسجل التدقيق (بند 6): تأمين
            // حسابات افتراضية عند بدء التشغيل بلا جلسة بعد
            using var systemScope = PermissionService.BeginSystemSaveScope(
                "تدقيق وتأمين الحسابات الافتراضية عند بدء التشغيل");
            var users = context.Users.ToList();
            var defaults = users.Where(u => IsKnownDefaultHash(u.PasswordHash)).ToList();

            // قاعدة قديمة طبّقت سلسلة الترحيلات تاريخيًا قبل تحييدها
            // (2026-12-26) قد تحمل حسابات مزروعة فقط، فلا تظهر شاشة
            // أول تشغيل ويبقى الدخول بكلمة معروفة. قاعدة جديدة لا
            // تُزرع لها حسابات أصلًا. إن كانت كل الحسابات افتراضية
            // معروفة فلا صاحب حقيقي لها:
            // تُحذف كلها وتظهر شاشة أول تشغيل لإنشاء مدير بكلمة يختارها
            // صاحب البرنامج — لا قفل خارجًا لأن الإعداد الأول هو طريق
            // الدخول، وبيانات العمل لا تُمس.
            if (users.Count > 0 && defaults.Count == users.Count)
            {
                context.Users.RemoveRange(users);
                context.SaveChanges();
                var removedResult = new DefaultAccountAuditResult
                {
                    DefaultAccountsFound = defaults.Count,
                    DisabledNow = 0,
                    SoleDefaultAdminKeptForRecovery = false,
                    SeededDefaultsRemovedForFirstRun = true,
                    LegacySeededForcedChange = 0,
                };
                LastAudit = removedResult;
                return removedResult;
            }

            // فصل Admin عن Manager (إدارة المستخدمين والاستعادة
            // للمسؤول وحده) لا يجوز أن يقفل قاعدةً مديروها
            // الصالحون كلهم Manager — كانوا كاملي الصلاحية قبل
            // الفصل، ولا مسؤول صالح يعيد تفعيل حساب أو يستعيد
            // نسخة. الحل بلا باب كلمة معروفة: ترقية أقدم مدير
            // صالح وحده (أصغر معرف، حتميًا) إلى Admin مرة
            // واحدة (بعدها يوجد مسؤول صالح فلا تتكرر)، مع
            // تنبيه صريح — لا ترقية كل Manager، ففك القفل
            // يحتاج مسؤولًا واحدًا وباقي المديرين يبقون كما
            // قصد الفصل. إن وُجد مسؤول صالح أصلًا لا ترقية.
            // والافتراضيون يُعطَّلون بعدها كالمعتاد، فلا يُبقى
            // Admin بكلمة معروفة مفعَّلًا لوجود مدير.
            int promotedManagers = 0;
            if (!users.Any(IsUsableAdmin))
            {
                User? manager = users
                    .Where(u => u.Role == UserRole.Manager
                                && IsUsableManager(u))
                    .OrderBy(u => u.Id)
                    .FirstOrDefault();
                if (manager != null)
                {
                    manager.Role = UserRole.Admin;
                    promotedManagers = 1;
                }
            }

            bool hasUsableManager = users.Any(IsUsableManager);

            // الحساب الوحيد الذي قد يبقى مفعَّلاً من الافتراضيين: أول مدير
            // افتراضي (Admin ثم Manager)، وفقط عند غياب أي مدير صالح.
            User? recoveryAdmin = hasUsableManager
                ? null
                : defaults
                    .Where(u => IsManagerRole(u.Role))
                    .OrderBy(u => u.Role == UserRole.Admin ? 0 : 1)
                    .ThenBy(u => u.Id)
                    .FirstOrDefault();

            int disabledNow = 0;
            foreach (var user in defaults)
            {
                user.MustChangePassword = true;
                if (recoveryAdmin != null && user.Id == recoveryAdmin.Id)
                {
                    // طريق الدخول الوحيد: لا يُعطَّل قبل إنشاء/تغيير بديل،
                    // لكن الدخول به يفرض التغيير فوراً (LoginPage).
                    user.IsActive = true;
                }
                else if (user.IsActive)
                {
                    user.IsActive = false;
                    disabledNow++;
                }
            }

            int legacyForced = 0;
            foreach (var user in users)
            {
                if (IsKnownDefaultHash(user.PasswordHash)) continue;
                if (IsSeededUsername(user.Username)
                    && PasswordHasher.IsLegacyFormat(user.PasswordHash)
                    && !user.MustChangePassword)
                {
                    user.MustChangePassword = true;
                    legacyForced++;
                }
            }

            if (context.ChangeTracker.HasChanges())
                context.SaveChanges();

            var result = new DefaultAccountAuditResult
            {
                DefaultAccountsFound = defaults.Count,
                DisabledNow = disabledNow,
                SoleDefaultAdminKeptForRecovery = recoveryAdmin != null,
                LegacySeededForcedChange = legacyForced,
                ManagersPromotedToAdmin = promotedManagers,
            };
            LastAudit = result;
            return result;
        }

        /// <summary>نص تنبيه عربي للمدير بعدد الحسابات المتأثرة (بلا أسماء أو قيم).</summary>
        public static string BuildAdminNotice(DefaultAccountAuditResult result)
        {
            var lines = new List<string>();
            if (result.DefaultAccountsFound > 0)
            {
                lines.Add(
                    $"وجد البرنامج {result.DefaultAccountsFound} حساباً ما زال بكلمة مرور افتراضية معروفة تاريخياً.");
                if (result.DisabledNow > 0)
                    lines.Add($"عُطّل منها {result.DisabledNow} حساباً ولن يستطيع الدخول حتى تعيّن له كلمة مرور جديدة من صفحة إدارة المستخدمين.");
                if (result.SoleDefaultAdminKeptForRecovery)
                    lines.Add("تُرك حساب مدير واحد مفعَّلاً مع فرض تغيير كلمة مروره عند الدخول حتى لا تُقفل خارج البرنامج؛ غيّر كلمة مروره فوراً ثم عيّن كلمات مرور جديدة لباقي الحسابات من صفحة إدارة المستخدمين.");
            }
            if (result.ManagersPromotedToAdmin > 0)
                lines.Add("رُقّي أقدم حساب مدير صالح وحده إلى مسؤول نظام (Admin) لأنه لم يوجد مسؤول صالح واحد، وإدارة المستخدمين والاستعادة للمسؤول وحده منذ فصل الأدوار؛ باقي المديرين بقوا كما هم. راجع الأدوار من صفحة إدارة المستخدمين وخفّض من لا يحتاجها.");
            if (result.LegacySeededForcedChange > 0)
                lines.Add($"وفُرض تغيير كلمة المرور على {result.LegacySeededForcedChange} حساباً قديماً عند أول دخول ناجح له.");
            return string.Join("\n", lines);
        }
    }
}
