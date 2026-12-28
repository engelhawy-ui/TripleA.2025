// PortalContracts.cs
// [خطة 4 — موجة 3] عقود بوابة العميل واتحاد الملاك وواجهة
// برمجة متعددة المستخدمين (API): عقود ومنطق قبول نقي فقط.
//
// حدود هذه الموجة صريحة:
// - لا خادم شبكي ولا HTTP ولا مصادقة منفذة هنا: لا توقيع رموز
//   ولا كلمات مرور ولا جلسات مخزنة. المضيف المستقبلي يتحقق من
//   الهوية ثم يبني PortalPrincipal ويمرره صراحة في كل طلب.
// - لا اعتماد مشترك: BCL فقط، بلا كيانات قاعدة بيانات ولا
//   أنواع واجهة ولا نماذج مكتب داخلية، فتصلح العقود نفسها
//   لمضيف ويب لاحق وللاختبارات ولأي عميل آخر.
// - الصلاحية نطاق قبل أن تكون زرًا: عميل لا يرى إلا ملفه،
//   وعضو اتحاد لا يرى إلا وحدته وإعلانات اتحاده واجتماعاته،
//   ومجلس الاتحاد يدير اتحاده فقط، وموظف المكتب يعمل بدوره
//   داخل شركته فقط. الرفض افتراضي، ونطاق غيرك يُردّ «غير
//   موجود» حتى لا يتسرب وجود السجل أصلًا.
// - كل كتابة تحمل مفتاح عدم تكرار (Idempotency) من العميل:
//   إعادة الإرسال بعد انقطاع تعيد نتيجة التنفيذ الأول ولا
//   تنشئ طلبًا أو إشعار دفع أو صوتًا ثانيًا. تنفيذ الحفظ
//   ذريًا داخل معاملة الكتابة نفسها مسؤولية المضيف لاحقًا.
// - إشعار الدفع من العميل إشعار فقط: لا يرحّل قيدًا ولا يغيّر
//   رصيدًا حتى يتحقق المكتب منه. والتصويت فعل العضو نفسه:
//   لا موظف مكتب ولا مدير يصوّت نيابة عن وحدة.
using System.Security.Cryptography;
using System.Text;

namespace SimpleAccountingAppNew.Services.Plan4.Portal
{
    /// <summary>من يطلب عبر البوابة/الواجهة.</summary>
    public enum PortalPrincipalKind
    {
        OfficeUser,
        Client,
        UnionMember
    }

    /// <summary>
    /// دور موظف المكتب داخل البوابة. None لغير الموظفين،
    /// ولا يُشتق منه أي صلاحية عميل أو عضو اتحاد.
    /// </summary>
    public enum PortalOfficeRole
    {
        None,
        Viewer,
        Accountant,
        Manager,
        Admin
    }

    /// <summary>
    /// صلاحيات دقيقة قابلة للجمع في منحة وصول. الصلاحيات
    /// الشخصية (إشعار دفع، تصويت، طلب صيانة لوحدتك) لا تدخل
    /// في أي دور مكتبي مهما علا، حتى لا ينتحل المكتب العميل.
    /// </summary>
    [Flags]
    public enum PortalPermission : long
    {
        None = 0,
        ReadOwnClientFile = 1L << 0,
        ReadOwnStatement = 1L << 1,
        DownloadOwnDocuments = 1L << 2,
        SubmitClientRequest = 1L << 3,
        NotifyPayment = 1L << 4,
        ReadOwnUnit = 1L << 5,
        ReadUnionAnnouncements = 1L << 6,
        ReadUnionMeetings = 1L << 7,
        CastVote = 1L << 8,
        SubmitMaintenanceRequest = 1L << 9,
        ManageUnion = 1L << 10,
        ReadAnyClient = 1L << 11,
        ReadAnyUnion = 1L << 12,
        PublishPortalContent = 1L << 13,
        ManagePortalAccess = 1L << 14
    }

    /// <summary>نوع المورد المطلوب، به يتحدد النطاق والصلاحية.</summary>
    public enum PortalResourceKind
    {
        ClientFile,
        ClientStatement,
        ClientDocument,
        ClientRequest,
        PaymentNotification,
        UnionAnnouncement,
        UnionMeeting,
        UnionResolution,
        UnionUnit,
        MaintenanceRequest,
        PortalAccess
    }

    /// <summary>الفعل المطلوب على المورد.</summary>
    public enum PortalAction
    {
        Read,
        Download,
        Create,
        Update,
        Vote,
        Manage
    }

    /// <summary>
    /// رموز خطأ ثابتة تترجمها الواجهات. الاستثناءات الداخلية
    /// ونصوصها لا تعبر هذه الحدود أبدًا.
    /// </summary>
    public enum PortalErrorCode
    {
        None = 0,
        Validation,
        Unauthorized,
        Forbidden,
        NotFound,
        Conflict,
        DuplicateRequest,
        InProgress,
        UnsupportedVersion,
        RateLimited,
        Internal
    }

    /// <summary>رسائل عربية جاهزة للعرض لكل رمز خطأ.</summary>
    public static class PortalErrorMessages
    {
        public static string For(PortalErrorCode code)
        {
            switch (code)
            {
                case PortalErrorCode.None:
                    return string.Empty;
                case PortalErrorCode.Validation:
                    return "بيانات الطلب غير مكتملة أو غير صحيحة.";
                case PortalErrorCode.Unauthorized:
                    return "انتهت الجلسة أو لم يتم التحقق من الهوية.";
                case PortalErrorCode.Forbidden:
                    return "ليست لديك صلاحية تنفيذ هذا الإجراء.";
                case PortalErrorCode.NotFound:
                    return "العنصر المطلوب غير موجود.";
                case PortalErrorCode.Conflict:
                    return "تغيّر السجل منذ قراءته، حدّث الصفحة وحاول مجددًا.";
                case PortalErrorCode.DuplicateRequest:
                    return "هذا الطلب أُرسل من قبل بمحتوى مختلف.";
                case PortalErrorCode.InProgress:
                    return "طلبك قيد التنفيذ، انتظر لحظة ثم حدّث الصفحة.";
                case PortalErrorCode.UnsupportedVersion:
                    return "إصدار الواجهة غير مدعوم، حدّث التطبيق.";
                case PortalErrorCode.RateLimited:
                    return "طلبات كثيرة في وقت قصير، حاول بعد قليل.";
                default:
                    return "حدث خطأ غير متوقع، حاول مجددًا.";
            }
        }
    }

    /// <summary>إصدار عقد الواجهة الحالي وما يقبله المضيف.</summary>
    public static class PortalApiVersion
    {
        public const string Current = "1";

        public static bool IsSupported(string? version) =>
            string.Equals(version?.Trim(), Current,
                StringComparison.Ordinal);
    }

    /// <summary>
    /// منحة وصول واحدة: تربط فاعلًا خارجيًا بنطاق واحد
    /// (عميل بعينه، أو اتحاد ووحدة بعينهما) وصلاحيات محددة
    /// ومدة. المنحة المنتهية أو الملغاة لا تمنح شيئًا، وتعدد
    /// المنح هو طريق من يملك وحدتين أو يمثل عميلين.
    /// </summary>
    public sealed record PortalGrant
    {
        public string GrantId { get; init; } = string.Empty;
        public string TenantKey { get; init; } = string.Empty;
        public string PrincipalId { get; init; } = string.Empty;
        public PortalPrincipalKind PrincipalKind { get; init; }
        public string? ClientId { get; init; }
        public string? UnionId { get; init; }
        public string? UnitId { get; init; }
        public PortalPermission Permissions { get; init; }
        public DateTime IssuedAtUtc { get; init; }
        public DateTime? ExpiresAtUtc { get; init; }
        public DateTime? RevokedAtUtc { get; init; }

        public bool IsActiveAt(DateTime nowUtc) =>
            !string.IsNullOrWhiteSpace(GrantId)
            && !string.IsNullOrWhiteSpace(TenantKey)
            && !string.IsNullOrWhiteSpace(PrincipalId)
            && IssuedAtUtc <= nowUtc
            && (ExpiresAtUtc == null || ExpiresAtUtc.Value > nowUtc)
            && (RevokedAtUtc == null || RevokedAtUtc.Value > nowUtc);
    }

    /// <summary>
    /// فاعل الطلب كما تحقق منه المضيف: هوية وشركة ونوع
    /// وجلسة ومنح. لا حالة عالمية ولا «مستخدم حالي» خفي؛
    /// تعدد المستخدمين والشركات يبدأ من تمرير هذا صراحة.
    /// </summary>
    public sealed record PortalPrincipal
    {
        public string PrincipalId { get; init; } = string.Empty;
        public string TenantKey { get; init; } = string.Empty;
        public PortalPrincipalKind Kind { get; init; }
        public PortalOfficeRole OfficeRole { get; init; } =
            PortalOfficeRole.None;
        public string DisplayName { get; init; } = string.Empty;
        public string SessionId { get; init; } = string.Empty;
        public DateTime AuthenticatedAtUtc { get; init; }
        public DateTime SessionExpiresAtUtc { get; init; }
        public int RevocationVersion { get; init; }
        public IReadOnlyList<PortalGrant>? Grants { get; init; }

        public bool IsSessionValidAt(DateTime nowUtc) =>
            !string.IsNullOrWhiteSpace(PrincipalId)
            && !string.IsNullOrWhiteSpace(TenantKey)
            && !string.IsNullOrWhiteSpace(SessionId)
            && AuthenticatedAtUtc <= nowUtc
            && SessionExpiresAtUtc > nowUtc
            && (Kind != PortalPrincipalKind.OfficeUser
                || OfficeRole != PortalOfficeRole.None);
    }

    /// <summary>
    /// نطاق المورد المطلوب كما يعرفه المضيف من السجل نفسه،
    /// لا كما يدّعيه العميل في الطلب: بهذا لا يكفي تغيير
    /// معرّف في الرابط للوصول إلى ملف غيرك.
    /// </summary>
    public sealed record PortalResourceScope
    {
        public string TenantKey { get; init; } = string.Empty;
        public string? ClientId { get; init; }
        public string? UnionId { get; init; }
        public string? UnitId { get; init; }
    }

    /// <summary>قرار صلاحية: مسموح، أو رمز خطأ وسبب عربي.</summary>
    public sealed record PortalAccessDecision(
        bool Allowed, PortalErrorCode ErrorCode, string ReasonArabic)
    {
        public static PortalAccessDecision Allow() =>
            new(true, PortalErrorCode.None, string.Empty);

        public static PortalAccessDecision Deny(PortalErrorCode code) =>
            new(false, code, PortalErrorMessages.For(code));
    }

    /// <summary>
    /// مصفوفة صلاحيات البوابة الواحدة: كل واجهة (ويب، جوال،
    /// سطح مكتب) تسأل هنا، والإنفاذ في الخدمة لا في إخفاء زر.
    /// </summary>
    public static class PortalAuthorization
    {
        /// <summary>صلاحيات دور مكتبي. الأفعال الشخصية غائبة عمدًا.</summary>
        public static PortalPermission PermissionsOf(PortalOfficeRole role)
        {
            switch (role)
            {
                case PortalOfficeRole.Viewer:
                    return PortalPermission.ReadAnyClient
                        | PortalPermission.ReadAnyUnion;
                case PortalOfficeRole.Accountant:
                    return PortalPermission.ReadAnyClient
                        | PortalPermission.ReadAnyUnion
                        | PortalPermission.PublishPortalContent;
                case PortalOfficeRole.Manager:
                    return PortalPermission.ReadAnyClient
                        | PortalPermission.ReadAnyUnion
                        | PortalPermission.PublishPortalContent
                        | PortalPermission.ManageUnion
                        | PortalPermission.ManagePortalAccess;
                case PortalOfficeRole.Admin:
                    return PortalPermission.ReadAnyClient
                        | PortalPermission.ReadAnyUnion
                        | PortalPermission.PublishPortalContent
                        | PortalPermission.ManageUnion
                        | PortalPermission.ManagePortalAccess;
                default:
                    return PortalPermission.None;
            }
        }

        /// <summary>
        /// الصلاحية اللازمة لفعل على مورد، أو null إن كان
        /// التركيب غير موجود أصلًا (تنزيل إعلان مثلًا).
        /// </summary>
        public static PortalPermission? RequiredPermission(
            PortalAction action, PortalResourceKind kind)
        {
            switch (kind)
            {
                case PortalResourceKind.ClientFile:
                    return action == PortalAction.Read
                        ? PortalPermission.ReadOwnClientFile
                        : (PortalPermission?)null;
                case PortalResourceKind.ClientStatement:
                    return action == PortalAction.Read
                        ? PortalPermission.ReadOwnStatement
                        : (PortalPermission?)null;
                case PortalResourceKind.ClientDocument:
                    return action == PortalAction.Download
                        || action == PortalAction.Read
                        ? PortalPermission.DownloadOwnDocuments
                        : (PortalPermission?)null;
                case PortalResourceKind.ClientRequest:
                    return action == PortalAction.Create
                        || action == PortalAction.Read
                        ? PortalPermission.SubmitClientRequest
                        : (PortalPermission?)null;
                case PortalResourceKind.PaymentNotification:
                    return action == PortalAction.Create
                        || action == PortalAction.Read
                        ? PortalPermission.NotifyPayment
                        : (PortalPermission?)null;
                case PortalResourceKind.UnionAnnouncement:
                    return action == PortalAction.Read
                        ? PortalPermission.ReadUnionAnnouncements
                        : (PortalPermission?)null;
                case PortalResourceKind.UnionMeeting:
                    return action == PortalAction.Read
                        ? PortalPermission.ReadUnionMeetings
                        : (PortalPermission?)null;
                case PortalResourceKind.UnionResolution:
                    if (action == PortalAction.Vote)
                        return PortalPermission.CastVote;
                    return action == PortalAction.Read
                        ? PortalPermission.ReadUnionMeetings
                        : (PortalPermission?)null;
                case PortalResourceKind.UnionUnit:
                    return action == PortalAction.Read
                        ? PortalPermission.ReadOwnUnit
                        : (PortalPermission?)null;
                case PortalResourceKind.MaintenanceRequest:
                    return action == PortalAction.Create
                        || action == PortalAction.Read
                        ? PortalPermission.SubmitMaintenanceRequest
                        : (PortalPermission?)null;
                case PortalResourceKind.PortalAccess:
                    return action == PortalAction.Manage
                        || action == PortalAction.Read
                        ? PortalPermission.ManagePortalAccess
                        : (PortalPermission?)null;
                default:
                    return null;
            }
        }

        private static bool IsClientResource(PortalResourceKind kind) =>
            kind == PortalResourceKind.ClientFile
            || kind == PortalResourceKind.ClientStatement
            || kind == PortalResourceKind.ClientDocument
            || kind == PortalResourceKind.ClientRequest
            || kind == PortalResourceKind.PaymentNotification;

        private static bool IsUnionResource(PortalResourceKind kind) =>
            kind == PortalResourceKind.UnionAnnouncement
            || kind == PortalResourceKind.UnionMeeting
            || kind == PortalResourceKind.UnionResolution
            || kind == PortalResourceKind.UnionUnit
            || kind == PortalResourceKind.MaintenanceRequest;

        /// <summary>
        /// موارد مربوطة بوحدة بعينها: موقف الوحدة وطلبات
        /// صيانتها والتصويت باسمها. الإعلانات والاجتماعات
        /// على مستوى الاتحاد كله.
        /// </summary>
        private static bool IsUnitScoped(
            PortalAction action, PortalResourceKind kind) =>
            kind == PortalResourceKind.UnionUnit
            || kind == PortalResourceKind.MaintenanceRequest
            || (kind == PortalResourceKind.UnionResolution
                && action == PortalAction.Vote);

        private static bool SameId(string? left, string? right) =>
            !string.IsNullOrWhiteSpace(left)
            && !string.IsNullOrWhiteSpace(right)
            && string.Equals(left.Trim(), right.Trim(),
                StringComparison.Ordinal);

        /// <summary>
        /// هل تقع المنحة على نطاق المورد؟ مجلس الاتحاد
        /// (ManageUnion في منحته) يصل إلى وحدات اتحاده كلها
        /// لإدارته، ولا يصل إلى اتحاد آخر أبدًا.
        /// </summary>
        private static bool GrantMatchesScope(
            PortalGrant grant, PortalAction action,
            PortalResourceKind kind, PortalResourceScope scope)
        {
            if (IsClientResource(kind))
                return grant.PrincipalKind == PortalPrincipalKind.Client
                    && SameId(grant.ClientId, scope.ClientId);
            if (IsUnionResource(kind))
            {
                if (grant.PrincipalKind != PortalPrincipalKind.UnionMember
                    || !SameId(grant.UnionId, scope.UnionId))
                    return false;
                if (!IsUnitScoped(action, kind))
                    return true;
                if (SameId(grant.UnitId, scope.UnitId))
                    return true;
                return (grant.Permissions
                        & PortalPermission.ManageUnion) != 0
                    && kind != PortalResourceKind.UnionResolution;
            }
            return false;
        }

        /// <summary>
        /// قرار الوصول الكامل. الترتيب مقصود: جلسة، ثم شركة،
        /// ثم تركيب الفعل، ثم النطاق (غير موجود)، ثم الصلاحية
        /// داخل النطاق (ممنوع). هكذا لا يعرف الغريب أن السجل
        /// موجود، ويعرف صاحب النطاق لماذا رُفض.
        /// </summary>
        public static PortalAccessDecision Evaluate(
            PortalPrincipal? principal, PortalAction action,
            PortalResourceKind kind, PortalResourceScope? scope,
            DateTime nowUtc)
        {
            if (principal == null || !principal.IsSessionValidAt(nowUtc))
                return PortalAccessDecision.Deny(
                    PortalErrorCode.Unauthorized);
            if (scope == null
                || !SameId(principal.TenantKey, scope.TenantKey))
                return PortalAccessDecision.Deny(
                    PortalErrorCode.NotFound);

            PortalPermission? required = RequiredPermission(action, kind);
            if (required == null)
                return PortalAccessDecision.Deny(
                    PortalErrorCode.Forbidden);

            if (principal.Kind == PortalPrincipalKind.OfficeUser)
            {
                PortalPermission rolePermissions =
                    PermissionsOf(principal.OfficeRole);
                if (kind == PortalResourceKind.PortalAccess)
                    return (rolePermissions & required.Value) != 0
                        ? PortalAccessDecision.Allow()
                        : PortalAccessDecision.Deny(
                            PortalErrorCode.Forbidden);
                // المكتب يقرأ وينشر ويدير، ولا ينتحل فعلًا شخصيًا.
                bool personalAction =
                    required.Value == PortalPermission.NotifyPayment
                    || required.Value == PortalPermission.CastVote
                    || required.Value
                        == PortalPermission.SubmitClientRequest
                    || required.Value
                        == PortalPermission.SubmitMaintenanceRequest;
                if (personalAction && action != PortalAction.Read)
                    return PortalAccessDecision.Deny(
                        PortalErrorCode.Forbidden);
                PortalPermission officeEquivalent = IsClientResource(kind)
                    ? PortalPermission.ReadAnyClient
                    : PortalPermission.ReadAnyUnion;
                bool canRead = (rolePermissions & officeEquivalent) != 0;
                if (action == PortalAction.Read
                    || action == PortalAction.Download)
                    return canRead
                        ? PortalAccessDecision.Allow()
                        : PortalAccessDecision.Deny(
                            PortalErrorCode.Forbidden);
                bool canManage =
                    (rolePermissions
                        & PortalPermission.PublishPortalContent) != 0
                    || (rolePermissions
                        & PortalPermission.ManageUnion) != 0;
                return canManage
                    ? PortalAccessDecision.Allow()
                    : PortalAccessDecision.Deny(
                        PortalErrorCode.Forbidden);
            }

            bool scopeMatched = false;
            bool inactiveScopeMatched = false;
            if (principal.Grants != null)
            {
                foreach (PortalGrant grant in principal.Grants)
                {
                    if (!SameId(grant.TenantKey, principal.TenantKey)
                        || !SameId(grant.PrincipalId,
                            principal.PrincipalId)
                        || grant.PrincipalKind != principal.Kind)
                        continue;
                    if (!GrantMatchesScope(grant, action, kind, scope))
                        continue;
                    if (!grant.IsActiveAt(nowUtc))
                    {
                        inactiveScopeMatched = true;
                        continue;
                    }
                    scopeMatched = true;
                    if ((grant.Permissions & required.Value) != 0)
                        return PortalAccessDecision.Allow();
                    // مجلس الاتحاد يدير طلبات صيانة وحدات اتحاده
                    // ومواقفها بصلاحية الإدارة نفسها.
                    if ((grant.Permissions
                            & PortalPermission.ManageUnion) != 0
                        && (kind == PortalResourceKind.UnionUnit
                            || kind
                                == PortalResourceKind.MaintenanceRequest))
                        return PortalAccessDecision.Allow();
                }
            }
            if (scopeMatched)
                return PortalAccessDecision.Deny(
                    PortalErrorCode.Forbidden);
            if (inactiveScopeMatched)
                return PortalAccessDecision.Deny(
                    PortalErrorCode.Forbidden);
            return PortalAccessDecision.Deny(PortalErrorCode.NotFound);
        }
    }

    // ---------- عدم التكرار (Idempotency) ----------

    /// <summary>حالة تنفيذ محفوظ لمفتاح عدم تكرار.</summary>
    public enum PortalIdempotencyState
    {
        InProgress,
        Completed,
        Failed
    }

    /// <summary>قرار المضيف عند وصول طلب كاتب بمفتاحه.</summary>
    public enum PortalIdempotencyDecision
    {
        Execute,
        Replay,
        ConflictDifferentPayload,
        WaitInProgress,
        RetryAfterFailure
    }

    /// <summary>
    /// نطاق مفتاح عدم التكرار: شركة × فاعل × عملية × مفتاح
    /// العميل، فلا تتسرب نتيجة مستخدم أو شركة لغيره ولا
    /// يتصادم مفتاحان متطابقان في عمليتين مختلفتين.
    /// </summary>
    public sealed record PortalIdempotencyScope
    {
        public string TenantKey { get; init; } = string.Empty;
        public string PrincipalId { get; init; } = string.Empty;
        public string Operation { get; init; } = string.Empty;
        public string Key { get; init; } = string.Empty;

        public bool IsValid =>
            !string.IsNullOrWhiteSpace(TenantKey)
            && !string.IsNullOrWhiteSpace(PrincipalId)
            && !string.IsNullOrWhiteSpace(Operation)
            && PortalIdempotency.IsValidKey(Key);

        /// <summary>مفتاح تخزين واحد مهرب الأجزاء فلا يلتبس فاصل بمحتوى.</summary>
        public string StorageKey() => string.Join("|",
            Uri.EscapeDataString(TenantKey.Trim()),
            Uri.EscapeDataString(PrincipalId.Trim()),
            Uri.EscapeDataString(Operation.Trim()),
            Uri.EscapeDataString(Key.Trim()));
    }

    /// <summary>
    /// سجل تنفيذ محفوظ: بصمة الحمولة ونتيجته المرجعية فقط،
    /// بلا حمولة خام ولا بيانات حساسة. الحفظ ذريًا مع الكتابة
    /// نفسها التزام على المضيف؛ هذا العقد يحدد القرار فقط.
    /// </summary>
    public sealed record PortalIdempotencyRecord
    {
        public PortalIdempotencyScope Scope { get; init; } = new();
        public string Fingerprint { get; init; } = string.Empty;
        public PortalIdempotencyState State { get; init; }
        public string? ResultReference { get; init; }
        public DateTime CreatedAtUtc { get; init; }
        public DateTime? CompletedAtUtc { get; init; }
        public DateTime ExpiresAtUtc { get; init; }
    }

    /// <summary>قواعد مفتاح عدم التكرار وبصمته وقرار إعادة الإرسال.</summary>
    public static class PortalIdempotency
    {
        public const int MinKeyLength = 8;
        public const int MaxKeyLength = 128;

        /// <summary>مدة حفظ نتيجة التنفيذ لإعادة الإرسال الآمنة.</summary>
        public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

        public static bool IsValidKey(string? key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return false;
            string trimmed = key.Trim();
            if (trimmed.Length < MinKeyLength
                || trimmed.Length > MaxKeyLength)
                return false;
            foreach (char c in trimmed)
            {
                bool allowed = c >= 'a' && c <= 'z'
                    || c >= 'A' && c <= 'Z'
                    || c >= '0' && c <= '9'
                    || c == '-' || c == '_' || c == ':' || c == '.';
                if (!allowed)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// بصمة SHA-256 لحمولة قياسية يبنيها المضيف بترتيب
        /// حقول ثابت، فتتطابق إعادة الإرسال الحرفية وتختلف
        /// أي حمولة معدّلة ولو بالمفتاح نفسه.
        /// </summary>
        public static string ComputeFingerprint(string canonicalPayload)
        {
            if (canonicalPayload == null)
                throw new ArgumentNullException(nameof(canonicalPayload));
            byte[] hash = SHA256.HashData(
                Encoding.UTF8.GetBytes(canonicalPayload));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        public static bool IsValidFingerprint(string? fingerprint)
        {
            if (fingerprint == null || fingerprint.Length != 64)
                return false;
            foreach (char c in fingerprint)
            {
                bool hex = c >= '0' && c <= '9'
                    || c >= 'a' && c <= 'f';
                if (!hex)
                    return false;
            }
            return true;
        }

        public static DateTime ExpiryFrom(DateTime createdAtUtc) =>
            createdAtUtc.Add(Retention);

        /// <summary>
        /// قرار وصول طلب بمفتاح سبق رؤيته: نجاح محفوظ بالحمولة
        /// نفسها يُعاد كما هو، حمولة مختلفة بالمفتاح نفسه
        /// تعارض يُرفض بلا تنفيذ، تنفيذ جارٍ ينتظر، فشل سابق
        /// يُعاد تنفيذه بعد إصلاح سببه، ومنتهي الحفظ يبدأ جديدًا.
        /// الصلاحية تُفحص قبل استدعاء هذا القرار أصلًا، فمن
        /// خُفّضت صلاحيته لا يستلم نتيجة تنفيذ سابق.
        /// </summary>
        public static PortalIdempotencyDecision Decide(
            PortalIdempotencyRecord? existing,
            PortalIdempotencyScope scope, string fingerprint,
            DateTime nowUtc)
        {
            if (scope == null || !scope.IsValid
                || !IsValidFingerprint(fingerprint))
                return PortalIdempotencyDecision.ConflictDifferentPayload;
            if (existing == null
                || existing.ExpiresAtUtc <= nowUtc
                || !string.Equals(existing.Scope.StorageKey(),
                    scope.StorageKey(), StringComparison.Ordinal))
                return PortalIdempotencyDecision.Execute;
            if (existing.State == PortalIdempotencyState.Failed)
                return PortalIdempotencyDecision.RetryAfterFailure;
            if (!string.Equals(existing.Fingerprint, fingerprint,
                    StringComparison.Ordinal))
                return PortalIdempotencyDecision.ConflictDifferentPayload;
            return existing.State == PortalIdempotencyState.Completed
                ? PortalIdempotencyDecision.Replay
                : PortalIdempotencyDecision.WaitInProgress;
        }
    }

    // ---------- أوامر كتابة البوابة ----------

    /// <summary>نتيجة تحقق أمر: أخطاء عربية جاهزة للعرض.</summary>
    public sealed record PortalValidationResult(
        IReadOnlyList<string> Errors)
    {
        public bool IsValid => Errors.Count == 0;

        public static PortalValidationResult Ok() =>
            new(Array.Empty<string>());
    }

    /// <summary>
    /// أساس كل أمر كاتب عبر البوابة: إصدار عقد ومفتاح عدم
    /// تكرار ومفتاح تتبع ووقت طلب. بلا هذه الأربعة لا قبول.
    /// </summary>
    public abstract record PortalCommand
    {
        public string ApiVersion { get; init; } =
            PortalApiVersion.Current;
        public string IdempotencyKey { get; init; } = string.Empty;
        public string CorrelationId { get; init; } = string.Empty;
        public DateTime RequestedAtUtc { get; init; }

        public virtual PortalValidationResult Validate() =>
            ValidateBase();

        protected PortalValidationResult ValidateBase()
        {
            var errors = new List<string>();
            if (!PortalApiVersion.IsSupported(ApiVersion))
                errors.Add(PortalErrorMessages.For(
                    PortalErrorCode.UnsupportedVersion));
            if (!PortalIdempotency.IsValidKey(IdempotencyKey))
                errors.Add("مفتاح عدم التكرار غير صالح.");
            if (string.IsNullOrWhiteSpace(CorrelationId)
                || CorrelationId.Trim().Length > 128)
                errors.Add("مفتاح التتبع غير صالح.");
            if (RequestedAtUtc == default)
                errors.Add("وقت الطلب غير صالح.");
            return new PortalValidationResult(errors);
        }

        protected static void RequireText(
            List<string> errors, string? value, int maxLength,
            string message)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Trim().Length > maxLength)
                errors.Add(message);
        }

        protected PortalValidationResult Merge(
            List<string> ownErrors)
        {
            var errors = new List<string>(ValidateBase().Errors);
            errors.AddRange(ownErrors);
            return new PortalValidationResult(errors);
        }
    }

    /// <summary>تصنيف طلب عميل للمكتب.</summary>
    public enum PortalClientRequestCategory
    {
        General,
        DocumentRequest,
        StatementQuestion,
        Appointment,
        Complaint
    }

    /// <summary>طلب يرسله العميل من بوابته إلى المكتب.</summary>
    public sealed record SubmitClientRequestCommand : PortalCommand
    {
        public string ClientId { get; init; } = string.Empty;
        public PortalClientRequestCategory Category { get; init; }
        public string Subject { get; init; } = string.Empty;
        public string Body { get; init; } = string.Empty;

        public override PortalValidationResult Validate()
        {
            var errors = new List<string>();
            RequireText(errors, ClientId, 64, "معرّف العميل غير صالح.");
            RequireText(errors, Subject, 200, "موضوع الطلب غير صالح.");
            RequireText(errors, Body, 4000, "نص الطلب غير صالح.");
            return Merge(errors);
        }
    }

    /// <summary>
    /// إشعار العميل بأنه دفع: إشعار للتحقق فقط، لا قيد ولا
    /// تغيير رصيد حتى يعتمده المكتب. المبلغ موجب والعملة
    /// رمز ثلاثي صريح، فلا مبلغ سالب ملتبس عبر الواجهة.
    /// </summary>
    public sealed record NotifyClientPaymentCommand : PortalCommand
    {
        public string ClientId { get; init; } = string.Empty;
        public decimal Amount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public DateTime PaidOn { get; init; }
        public string Method { get; init; } = string.Empty;
        public string? Reference { get; init; }

        public override PortalValidationResult Validate()
        {
            var errors = new List<string>();
            RequireText(errors, ClientId, 64, "معرّف العميل غير صالح.");
            if (Amount <= 0m)
                errors.Add("مبلغ الدفع يجب أن يكون أكبر من صفر.");
            if (Currency == null || Currency.Trim().Length != 3)
                errors.Add("عملة الدفع غير صالحة.");
            if (PaidOn == default
                || PaidOn.Date > RequestedAtUtc.Date)
                errors.Add("تاريخ الدفع غير صالح.");
            RequireText(errors, Method, 100, "وسيلة الدفع غير صالحة.");
            if (Reference != null && Reference.Trim().Length > 100)
                errors.Add("مرجع الدفع أطول من المسموح.");
            return Merge(errors);
        }
    }

    /// <summary>أولوية طلب صيانة في اتحاد الملاك.</summary>
    public enum PortalMaintenancePriority
    {
        Low,
        Normal,
        High,
        Urgent
    }

    /// <summary>طلب صيانة من عضو اتحاد لوحدته أو لمنطقة مشتركة.</summary>
    public sealed record SubmitMaintenanceRequestCommand
        : PortalCommand
    {
        public string UnionId { get; init; } = string.Empty;
        public string UnitId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public PortalMaintenancePriority Priority { get; init; } =
            PortalMaintenancePriority.Normal;

        public override PortalValidationResult Validate()
        {
            var errors = new List<string>();
            RequireText(errors, UnionId, 64, "معرّف الاتحاد غير صالح.");
            RequireText(errors, UnitId, 64, "معرّف الوحدة غير صالح.");
            RequireText(errors, Title, 200, "عنوان الطلب غير صالح.");
            RequireText(errors, Description, 4000,
                "وصف طلب الصيانة غير صالح.");
            return Merge(errors);
        }
    }

    /// <summary>اختيار عضو الاتحاد في قرار مطروح للتصويت.</summary>
    public enum PortalVoteChoice
    {
        Approve,
        Reject,
        Abstain
    }

    /// <summary>
    /// صوت وحدة في قرار اتحاد. رمز نسخة القرار يمنع التصويت
    /// على صياغة تغيّرت بعد قراءتها، ومفتاح عدم التكرار يمنع
    /// صوتين من إعادة إرسال واحدة؛ صوت ثانٍ مقصود بمفتاح
    /// جديد تحكمه قواعد الاتحاد لا هذا العقد.
    /// </summary>
    public sealed record CastUnionVoteCommand : PortalCommand
    {
        public string UnionId { get; init; } = string.Empty;
        public string UnitId { get; init; } = string.Empty;
        public string ResolutionId { get; init; } = string.Empty;
        public PortalVoteChoice Choice { get; init; }
        public string ConcurrencyToken { get; init; } = string.Empty;

        public override PortalValidationResult Validate()
        {
            var errors = new List<string>();
            RequireText(errors, UnionId, 64, "معرّف الاتحاد غير صالح.");
            RequireText(errors, UnitId, 64, "معرّف الوحدة غير صالح.");
            RequireText(errors, ResolutionId, 64,
                "معرّف القرار غير صالح.");
            RequireText(errors, ConcurrencyToken, 128,
                "رمز نسخة القرار غير صالح.");
            return Merge(errors);
        }
    }

    /// <summary>
    /// تحديث حالة طلب صيانة من مجلس الاتحاد أو المكتب، برمز
    /// نسخة حتى لا يكتب محدّثان فوق بعضهما بصمت.
    /// </summary>
    public sealed record UpdateMaintenanceRequestCommand
        : PortalCommand
    {
        public string UnionId { get; init; } = string.Empty;
        public string MaintenanceRequestId { get; init; } =
            string.Empty;
        public PortalMaintenanceStatus Status { get; init; }
        public string? Note { get; init; }
        public string ConcurrencyToken { get; init; } = string.Empty;

        public override PortalValidationResult Validate()
        {
            var errors = new List<string>();
            RequireText(errors, UnionId, 64, "معرّف الاتحاد غير صالح.");
            RequireText(errors, MaintenanceRequestId, 64,
                "معرّف طلب الصيانة غير صالح.");
            RequireText(errors, ConcurrencyToken, 128,
                "رمز نسخة الطلب غير صالح.");
            if (Note != null && Note.Trim().Length > 2000)
                errors.Add("ملاحظة التحديث أطول من المسموح.");
            return Merge(errors);
        }
    }

    // ---------- DTOs قراءة: بوابة العميل ----------
    // لا حقول حساسة تعبر الحدود: لا كلمة مرور ولا رقم قومي
    // ولا حساب بنكي ولا مسار ملف على الخادم. المستند بمعرّف
    // معتم يبدّله المضيف برابط تنزيل قصير العمر بعد الصلاحية.

    /// <summary>حالة طلب عميل كما يراها في بوابته.</summary>
    public enum PortalClientRequestStatus
    {
        Open,
        InProgress,
        WaitingClient,
        Closed
    }

    /// <summary>
    /// حالة إشعار دفع: معلّق للتحقق حتى يعتمده المكتب أو
    /// يرفضه، ولا أثر ماليًا له قبل الاعتماد.
    /// </summary>
    public enum PortalPaymentNotificationStatus
    {
        PendingVerification,
        Verified,
        Rejected
    }

    /// <summary>
    /// رأس بوابة العميل. الرصيد بإشارة صريحة: الموجب مستحق
    /// على العميل والسالب رصيد لصالحه، والعملة كما هي بلا
    /// اختراع إن غابت.
    /// </summary>
    public sealed record PortalClientHomeDto
    {
        public string ClientId { get; init; } = string.Empty;
        public string ClientCode { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public decimal SignedBalance { get; init; }
        public string Currency { get; init; } = string.Empty;
        public decimal OutstandingDue { get; init; }
        public DateTime? NextDueDate { get; init; }
        public int OpenRequestsCount { get; init; }
        public int UnreadAnnouncementsCount { get; init; }
        public DateTime AsOfUtc { get; init; }
    }

    /// <summary>سطر كشف حساب عميل: المبلغ موجب والنوع يحدد الاتجاه.</summary>
    public sealed record PortalStatementLineDto
    {
        public string LineId { get; init; } = string.Empty;
        public DateTime Date { get; init; }
        public string Kind { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public decimal Amount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public decimal SignedBalanceAfter { get; init; }
    }

    /// <summary>مستحق مجدول على العميل بتاريخه وباقيه.</summary>
    public sealed record PortalDueItemDto
    {
        public string DueItemId { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public DateTime DueDate { get; init; }
        public decimal Amount { get; init; }
        public decimal PaidAmount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public decimal RemainingAmount => Amount - PaidAmount;
    }

    /// <summary>مستند متاح للعميل بمعرّف معتم فقط، بلا مسار ولا رابط دائم.</summary>
    public sealed record PortalDocumentDto
    {
        public string DocumentId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public string ContentType { get; init; } = string.Empty;
        public long SizeBytes { get; init; }
        public DateTime UploadedAtUtc { get; init; }
        public DateTime? ExpiresAtUtc { get; init; }
    }

    /// <summary>طلب عميل وحالته ورد المكتب إن وجد.</summary>
    public sealed record PortalClientRequestDto
    {
        public string RequestId { get; init; } = string.Empty;
        public PortalClientRequestCategory Category { get; init; }
        public string Subject { get; init; } = string.Empty;
        public string Body { get; init; } = string.Empty;
        public PortalClientRequestStatus Status { get; init; }
        public string? OfficeReply { get; init; }
        public DateTime CreatedAtUtc { get; init; }
        public DateTime UpdatedAtUtc { get; init; }
    }

    /// <summary>إشعار دفع أرسله العميل وحالة تحقق المكتب منه.</summary>
    public sealed record PortalPaymentNotificationDto
    {
        public string NotificationId { get; init; } = string.Empty;
        public decimal Amount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public DateTime PaidOn { get; init; }
        public string Method { get; init; } = string.Empty;
        public string? Reference { get; init; }
        public PortalPaymentNotificationStatus Status { get; init; }
        public DateTime CreatedAtUtc { get; init; }
    }

    // ---------- DTOs قراءة: بوابة اتحاد الملاك ----------

    /// <summary>حالة طلب صيانة في اتحاد الملاك.</summary>
    public enum PortalMaintenanceStatus
    {
        Open,
        InProgress,
        WaitingParts,
        Done,
        Rejected
    }

    /// <summary>
    /// رأس بوابة عضو الاتحاد لوحدته: رصيد بإشارة صريحة
    /// (الموجب مستحق على الوحدة) ومتأخرات وأقرب اجتماع.
    /// </summary>
    public sealed record PortalUnionHomeDto
    {
        public string UnionId { get; init; } = string.Empty;
        public string UnionName { get; init; } = string.Empty;
        public string UnitId { get; init; } = string.Empty;
        public string UnitLabel { get; init; } = string.Empty;
        public decimal SignedBalance { get; init; }
        public decimal ArrearsAmount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public DateTime? NextMeetingAtUtc { get; init; }
        public int OpenMaintenanceCount { get; init; }
        public DateTime AsOfUtc { get; init; }
    }

    /// <summary>مطالبة على وحدة: أصلها ومدفوعها وباقيها وتاريخها.</summary>
    public sealed record PortalUnitClaimDto
    {
        public string ClaimId { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public string FundKind { get; init; } = string.Empty;
        public DateTime DueDate { get; init; }
        public decimal Amount { get; init; }
        public decimal PaidAmount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public decimal RemainingAmount => Amount - PaidAmount;
    }

    /// <summary>إيصال تحصيل لوحدة برقمه ومبلغه وتاريخه.</summary>
    public sealed record PortalUnionReceiptDto
    {
        public string ReceiptId { get; init; } = string.Empty;
        public string ReceiptNumber { get; init; } = string.Empty;
        public DateTime IssuedOn { get; init; }
        public decimal Amount { get; init; }
        public string Currency { get; init; } = string.Empty;
        public string FundKind { get; init; } = string.Empty;
    }

    /// <summary>إعلان اتحاد لأعضائه.</summary>
    public sealed record PortalAnnouncementDto
    {
        public string AnnouncementId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Body { get; init; } = string.Empty;
        public DateTime PublishedAtUtc { get; init; }
        public DateTime? ExpiresAtUtc { get; init; }
    }

    /// <summary>اجتماع اتحاد: موعده ومكانه وجدول أعماله المعلن.</summary>
    public sealed record PortalMeetingDto
    {
        public string MeetingId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public DateTime StartsAtUtc { get; init; }
        public string? Location { get; init; }
        public string? Agenda { get; init; }
    }

    /// <summary>
    /// قرار مطروح للتصويت كما يراه العضو: نصه وموعد إغلاقه
    /// وهل صوّتت وحدته، بلا كشف أصوات الوحدات الأخرى قبل
    /// إعلان النتيجة بقواعد الاتحاد.
    /// </summary>
    public sealed record PortalResolutionDto
    {
        public string ResolutionId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Text { get; init; } = string.Empty;
        public DateTime VotingClosesAtUtc { get; init; }
        public bool UnitHasVoted { get; init; }
        public string ConcurrencyToken { get; init; } = string.Empty;
    }

    /// <summary>طلب صيانة وحالته وآخر ملاحظة عليه.</summary>
    public sealed record PortalMaintenanceRequestDto
    {
        public string MaintenanceRequestId { get; init; } =
            string.Empty;
        public string UnitId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public PortalMaintenancePriority Priority { get; init; }
        public PortalMaintenanceStatus Status { get; init; }
        public string? LatestNote { get; init; }
        public DateTime CreatedAtUtc { get; init; }
        public DateTime UpdatedAtUtc { get; init; }
        public string ConcurrencyToken { get; init; } = string.Empty;
    }

    // ---------- مغلف النتيجة والترقيم والجلسة والحدود ----------

    /// <summary>
    /// مغلف نتيجة واحد لكل عمليات الواجهة: نجاح أو رمز خطأ
    /// ثابت ورسالة عربية ومفتاح تتبع، وعلم إعادة يخبر العميل
    /// أن هذه نتيجة تنفيذ سابق أعيدت لا تنفيذًا جديدًا.
    /// </summary>
    public sealed record PortalResult<T>
    {
        public bool Success { get; init; }
        public T? Value { get; init; }
        public PortalErrorCode ErrorCode { get; init; }
        public string? ErrorMessageArabic { get; init; }
        public string CorrelationId { get; init; } = string.Empty;
        public bool IsIdempotentReplay { get; init; }

        public static PortalResult<T> Ok(
            T value, string correlationId, bool isReplay = false) =>
            new()
            {
                Success = true,
                Value = value,
                ErrorCode = PortalErrorCode.None,
                CorrelationId = correlationId,
                IsIdempotentReplay = isReplay
            };

        public static PortalResult<T> Fail(
            PortalErrorCode code, string correlationId) =>
            new()
            {
                Success = false,
                ErrorCode = code,
                ErrorMessageArabic = PortalErrorMessages.For(code),
                CorrelationId = correlationId
            };
    }

    /// <summary>
    /// طلب صفحة بسقف حجم في العقد نفسه يحمي المضيف والعميل،
    /// فلا قائمة بلا نهاية عبر الواجهة.
    /// </summary>
    public sealed record PortalPageRequest(int Page, int PageSize)
    {
        public const int MaxPageSize = 100;

        public PortalPageRequest Normalized() => new(
            Math.Max(1, Page),
            Math.Clamp(PageSize, 1, MaxPageSize));

        public int Skip
        {
            get
            {
                PortalPageRequest normalized = Normalized();
                return (normalized.Page - 1) * normalized.PageSize;
            }
        }
    }

    /// <summary>صفحة نتائج بإجماليها لعرض الترقيم في أي واجهة.</summary>
    public sealed record PortalPageResult<T>(
        IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);

    /// <summary>
    /// مطالبات جلسة كما يصدرها المضيف بعد التحقق من الهوية:
    /// عقد شكل وصلاحية زمنية فقط، بلا توقيع ولا تشفير هنا.
    /// رقم الإلغاء يسمح بإبطال كل جلسات فاعل دفعة واحدة عند
    /// تغيير كلمة مروره أو سحب وصوله.
    /// </summary>
    public sealed record PortalSessionClaims
    {
        public string PrincipalId { get; init; } = string.Empty;
        public string TenantKey { get; init; } = string.Empty;
        public PortalPrincipalKind Kind { get; init; }
        public string SessionId { get; init; } = string.Empty;
        public string? DeviceId { get; init; }
        public DateTime IssuedAtUtc { get; init; }
        public DateTime ExpiresAtUtc { get; init; }
        public int RevocationVersion { get; init; }

        /// <summary>أقصى عمر جلسة بوابة خارجية قبل إعادة تحقق.</summary>
        public static readonly TimeSpan MaxLifetime =
            TimeSpan.FromHours(12);

        public bool IsValidAt(
            DateTime nowUtc, int currentRevocationVersion) =>
            !string.IsNullOrWhiteSpace(PrincipalId)
            && !string.IsNullOrWhiteSpace(TenantKey)
            && !string.IsNullOrWhiteSpace(SessionId)
            && IssuedAtUtc <= nowUtc
            && ExpiresAtUtc > nowUtc
            && ExpiresAtUtc - IssuedAtUtc <= MaxLifetime
            && RevocationVersion == currentRevocationVersion;
    }

    /// <summary>
    /// حد معدل طلبات لكل فاعل كما يفرضه المضيف لاحقًا:
    /// عقد أرقام فقط، بلا عدّاد ولا حالة هنا.
    /// </summary>
    public sealed record PortalRateLimitPolicy(
        int PermitLimit, int WindowSeconds)
    {
        public bool IsValid => PermitLimit > 0 && WindowSeconds > 0;

        public static PortalRateLimitPolicy DefaultFor(
            PortalPrincipalKind kind, bool isWrite)
        {
            if (isWrite)
                return new PortalRateLimitPolicy(30, 60);
            return kind == PortalPrincipalKind.OfficeUser
                ? new PortalRateLimitPolicy(600, 60)
                : new PortalRateLimitPolicy(120, 60);
        }
    }
}
