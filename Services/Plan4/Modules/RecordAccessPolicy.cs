// خطة 4 — مهمة 39 (تقدم): صلاحيات على مستوى السجل تُفرض
// في الخدمة، لا إخفاء أزرار في الواجهة.
//
// اليوم صلاحيات البرنامج على مستوى الصفحة/الفعل
// (PermissionService) مع شذوذات موضعية. هذه السياسة هي
// نقطة الإنفاذ الموحدة التي تستدعيها خدمة كل مديول قبل
// قراءة سجل أو تعديله أو اعتماده أو تصديره: فاعل (مستخدم
// ومكتب وصلاحيات ونطاق وحد مبلغ) × سجل (مديول ومكتب
// ومالك ومسند وصانع ومبلغ) × فعل، والقرار رفض افتراضي
// بسبب عربي ورمز سبب قابل للتدقيق والاختبار.
//
// ترتيب الفحص مقصود ولا يتغير بلا قرار: مديول معطّل
// للمكتب أولًا (مهمة 34)، ثم عزل المكتب، ثم صلاحية
// الفعل، ثم نطاق السجل، ثم حد المبلغ، ثم منع اعتماد
// الذات. خدمة لا تستدعي Require/Filter لا تحصل على
// الحماية — الربط الفعلي عبر RecordAccessGate ممتد الآن
// لخدمات العملاء والحسابات والمواقع والتقارير والإدارة
// والإعدادات وبقية نقاط اتحاد الملاك (نقاط Require
// الداخلية لخدمات الفاعل الصريح وOwnersSectionAccess
// نقاط ربط موحدة)، واختبار رفض لكل مديول في
// Plan4Tasks39_40Wave3Tests. ما يبقى: خدمات منطق نقي
// بلا قاعدة/ملف (لا سجل لها) ومسارات داخلية بلا جلسة
// بعقد PermissionService القائم، ومالك/مسند/حد مبلغ
// لسجلات قديمة لا تحملها حتى تُسند صراحة.

namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    /// <summary>فعل على سجل واحد تفرضه الخدمة.</summary>
    public enum RecordAction
    {
        View,
        Create,
        Edit,
        Delete,
        Approve,
        Export
    }

    /// <summary>نطاق سجلات الفاعل داخل مكتبه.</summary>
    public enum RecordScope
    {
        /// <summary>لا سجلات: رفض كل فعل على سجل قائم.</summary>
        None,
        /// <summary>سجلاته وحده (مالك أو صانع).</summary>
        Own,
        /// <summary>المسندة إليه أو التي يملكها/صنعها.</summary>
        Assigned,
        /// <summary>كل سجلات مكتبه.</summary>
        Office,
        /// <summary>كل المكاتب (مسؤول عام)؛ شرط المديول باقٍ.</summary>
        All
    }

    /// <summary>رمز سبب قرار صلاحية السجل، للتدقيق والاختبار.</summary>
    public enum RecordAccessReason
    {
        Allowed,
        ModuleDisabled,
        OtherOffice,
        MissingPermission,
        OutOfScope,
        AmountLimitExceeded,
        SelfApproval
    }

    /// <summary>
    /// فاعل يطلب فعلًا على سجل. الصلاحيات مجموعة AppPermission
    /// الفعلية (من PermissionService.PermissionsOf أو منح
    /// أضيق)، وحد المبلغ null يعني بلا حد، واعتماد الذات
    /// ممنوع افتراضيًا ولا يُفتح إلا صراحة.
    /// </summary>
    public sealed record RecordSubject(
        string UserId,
        string OfficeId,
        IReadOnlyCollection<AppPermission> Permissions,
        RecordScope Scope,
        decimal? AmountLimit = null,
        bool CanApproveOwn = false)
    {
        /// <summary>فاعل من دور قائم: صلاحيات الدور كما هي.</summary>
        public static RecordSubject FromRole(
            string userId, string officeId, Models.UserRole role,
            RecordScope scope, decimal? amountLimit = null,
            bool canApproveOwn = false) =>
            new(userId, officeId,
                PermissionService.PermissionsOf(role).ToArray(),
                scope, amountLimit, canApproveOwn);
    }

    /// <summary>
    /// سجل واحد كما تراه السياسة: مديوله ومكتبه ومالكه
    /// والمسند إليه وصانعه ومبلغه إن كان ماليًا. المعرّفات
    /// نصية حتى تصلح لكل مديول بلا ربط بكياناته.
    /// </summary>
    public sealed record RecordDescriptor(
        string ModuleKey,
        string RecordId,
        string OfficeId,
        string? OwnerUserId = null,
        string? AssigneeUserId = null,
        string? CreatedByUserId = null,
        decimal? Amount = null);

    /// <summary>قرار صلاحية سجل: سماح أو رفض برمز وسبب عربي.</summary>
    public sealed record RecordAccessDecision(
        bool Allowed, RecordAccessReason Reason, string ArabicReason)
    {
        public static RecordAccessDecision Allow() =>
            new(true, RecordAccessReason.Allowed, string.Empty);

        public static RecordAccessDecision Deny(
            RecordAccessReason reason, string arabicReason) =>
            new(false, reason, arabicReason);
    }

    /// <summary>
    /// رفض صلاحية سجل برسالة عربية جاهزة للعرض؛ يرث
    /// UnauthorizedAccessException كرفض الصلاحية القائم
    /// حتى تلتقطه المسارات التي تعرض ex.Message.
    /// </summary>
    public sealed class RecordAccessDeniedException
        : UnauthorizedAccessException
    {
        public RecordAccessDecision Decision { get; }

        public RecordAccessDeniedException(RecordAccessDecision decision)
            : base(decision.ArabicReason) => Decision = decision;
    }

    public static class RecordAccessPolicy
    {
        /// <summary>
        /// صلاحية البرنامج اللازمة لفعل سجل. الاعتماد بلا
        /// صلاحية عامة واحدة (لكل مديول صلاحية اعتماده):
        /// الخدمة تمرّر صلاحية اعتمادها في requiredPermission،
        /// وغيابها يعني اشتراط Edit كحد أدنى لا سماحًا مفتوحًا.
        /// </summary>
        public static AppPermission PermissionFor(
            RecordAction action, AppPermission? requiredPermission = null) =>
            requiredPermission ?? action switch
            {
                RecordAction.View => AppPermission.View,
                RecordAction.Create => AppPermission.Create,
                RecordAction.Edit => AppPermission.Edit,
                RecordAction.Delete => AppPermission.Delete,
                RecordAction.Export => AppPermission.Export,
                RecordAction.Approve => AppPermission.Edit,
                _ => AppPermission.View
            };

        /// <summary>
        /// تقييم فعل على سجل مع فحص تفعيل مديوله لمكتب
        /// الفاعل عبر بوابة مهمة 34. هذه الصورة هي التي
        /// تستدعيها الخدمات في الإنتاج.
        /// </summary>
        public static RecordAccessDecision Evaluate(
            RecordSubject subject, RecordDescriptor record,
            RecordAction action,
            AppPermission? requiredPermission = null)
        {
            ArgumentNullException.ThrowIfNull(subject);
            ArgumentNullException.ThrowIfNull(record);
            bool moduleEnabled = ModuleShellGate.IsModuleEnabled(
                subject.OfficeId, record.ModuleKey);
            return Evaluate(subject, record, action,
                moduleEnabled, requiredPermission);
        }

        /// <summary>
        /// تقييم نقي بحالة مديول معطاة صراحة (اختبار وخدمة
        /// تعرف حالة مديولها). الرفض افتراضي عند أي نقص.
        /// </summary>
        public static RecordAccessDecision Evaluate(
            RecordSubject subject, RecordDescriptor record,
            RecordAction action, bool moduleEnabled,
            AppPermission? requiredPermission = null)
        {
            ArgumentNullException.ThrowIfNull(subject);
            ArgumentNullException.ThrowIfNull(record);
            if (string.IsNullOrWhiteSpace(subject.UserId)
                || string.IsNullOrWhiteSpace(subject.OfficeId)
                || string.IsNullOrWhiteSpace(record.ModuleKey)
                || string.IsNullOrWhiteSpace(record.OfficeId))
                return RecordAccessDecision.Deny(
                    RecordAccessReason.OutOfScope,
                    "بيانات صلاحية السجل ناقصة؛ رُفض الفعل احتياطًا.");

            if (!moduleEnabled)
                return RecordAccessDecision.Deny(
                    RecordAccessReason.ModuleDisabled,
                    $"قسم «{record.ModuleKey}» معطّل لهذا المكتب؛ " +
                    "لا تُقرأ سجلاته ولا تُعدَّل حتى يُعاد تفعيله.");

            if (subject.Scope != RecordScope.All
                && !Same(subject.OfficeId, record.OfficeId))
                return RecordAccessDecision.Deny(
                    RecordAccessReason.OtherOffice,
                    "هذا السجل يخص مكتبًا آخر؛ لا يظهر ولا يُعدَّل من هنا.");

            var permission = PermissionFor(action, requiredPermission);
            if (subject.Permissions is null
                || !subject.Permissions.Contains(permission))
                return RecordAccessDecision.Deny(
                    RecordAccessReason.MissingPermission,
                    $"ليس لديك صلاحية " +
                    $"{PermissionService.PermissionDisplayName(permission)} " +
                    "على هذا السجل؛ اطلبها من المسؤول أو المدير.");

            if (!InScope(subject, record, action))
                return RecordAccessDecision.Deny(
                    RecordAccessReason.OutOfScope,
                    "هذا السجل خارج نطاق سجلاتك؛ اطلب إسناده إليك " +
                    "أو راجع المسؤول أو المدير.");

            if (subject.AmountLimit is { } limit
                && record.Amount is { } amount
                && amount > limit
                && action is RecordAction.Edit
                    or RecordAction.Delete or RecordAction.Approve)
                return RecordAccessDecision.Deny(
                    RecordAccessReason.AmountLimitExceeded,
                    $"مبلغ السجل فوق حد صلاحيتك ({limit:0.00})؛ " +
                    "الاعتماد أو التعديل لمن حدّه أعلى.");

            if (action == RecordAction.Approve
                && !subject.CanApproveOwn
                && Same(subject.UserId, record.CreatedByUserId))
                return RecordAccessDecision.Deny(
                    RecordAccessReason.SelfApproval,
                    "لا تعتمد سجلًا صنعته بنفسك؛ الاعتماد لشخص آخر " +
                    "حتى يبقى فصل الصانع عن المعتمد.");

            return RecordAccessDecision.Allow();
        }

        private static bool InScope(
            RecordSubject subject, RecordDescriptor record,
            RecordAction action)
        {
            // الإنشاء لا سجل قائمًا له بعد: عزل المكتب وصلاحية
            // Create والمديول كافية، والنطاق يحكم القائم وحده.
            if (action == RecordAction.Create)
                return subject.Scope != RecordScope.None;
            bool own = Same(subject.UserId, record.OwnerUserId)
                       || Same(subject.UserId, record.CreatedByUserId);
            return subject.Scope switch
            {
                RecordScope.None => false,
                RecordScope.Own => own,
                RecordScope.Assigned => own
                    || Same(subject.UserId, record.AssigneeUserId),
                RecordScope.Office => Same(
                    subject.OfficeId, record.OfficeId),
                RecordScope.All => true,
                _ => false
            };
        }

        private static bool Same(string? left, string? right) =>
            !string.IsNullOrWhiteSpace(left)
            && !string.IsNullOrWhiteSpace(right)
            && string.Equals(left.Trim(), right.Trim(),
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// نقطة إنفاذ الخدمة: سماح صامت أو رمي رفض عربي.
        /// تستدعيها الخدمة قبل أي قراءة/كتابة سجل بعينه.
        /// </summary>
        public static void Require(
            RecordSubject subject, RecordDescriptor record,
            RecordAction action,
            AppPermission? requiredPermission = null)
        {
            var decision = Evaluate(
                subject, record, action, requiredPermission);
            if (!decision.Allowed)
                throw new RecordAccessDeniedException(decision);
        }

        /// <summary>
        /// ترشيح قائمة سجلات لما يسمح به الفعل وحده، حتى لا
        /// تتسرب سجلات خارج النطاق في قوائم الخدمة وبحثها.
        /// </summary>
        public static IReadOnlyList<RecordDescriptor> Filter(
            RecordSubject subject,
            IEnumerable<RecordDescriptor> records,
            RecordAction action = RecordAction.View,
            AppPermission? requiredPermission = null)
        {
            ArgumentNullException.ThrowIfNull(records);
            return records
                .Where(r => Evaluate(subject, r, action,
                    requiredPermission).Allowed)
                .ToArray();
        }
    }
}
