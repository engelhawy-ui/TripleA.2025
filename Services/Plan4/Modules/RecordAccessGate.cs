// خطة 4 — مهمة 39: ربط RecordAccessPolicy بخدمات فعلية.
//
// السياسة وحدها لا تحمي شيئًا ما لم تستدعها خدمة. هذه البوابة
// هي نقطة الربط الموحدة لخدمات كل مديول (RequireForRoute
// من مسار Shell): تبني الفاعل من جلسة الدخول القائمة ومكتب الـShell
// الحالي، وتبني واصف السجل من مالك مساره في كتالوج المديولات
// (لا مفاتيح مديول مخترعة: اتحاد الملاك وجهته في مجموعة
// الحسابات فمديوله "accounts" كما يقرره ModuleShellGate)،
// ثم تمرّر القرار إلى RecordAccessPolicy.Require/Filter.
//
// حدود صريحة:
// - سجلات القاعدة القائمة لا تحمل مكتبًا ولا مالكًا ولا
//   مسندًا ولا صانعًا، فهي سجلات مكتب الـShell الحالي
//   ونطاق الفاعل المسجّل "مكتبي" — كما هو سلوك البرنامج
//   اليوم. ما يُفرض فعليًا الآن: مديول معطّل لهذا المكتب
//   يرفض سجلاته في الخدمة، وصلاحية الدور للفعل، وحد مبلغ
//   واعتماد ذات ونطاق أضيق متى مرّرت خدمة فاعلًا صريحًا
//   بهما (اختبار أو منح أضيق مستقبلي) — بلا اختراع مالك
//   لسجل قديم لا مالك له.
// - غياب جلسة الدخول في المسار الضمني لا يُرفض: مسارات
//   داخلية مشروعة تعمل قبل الدخول واختبارات النواة تولّد
//   دون جلسة، وهو نفس عقد PermissionService.
//   IsDeniedForLoggedInUser، وحراس الواجهة يرفضون غياب
//   الجلسة قبل فتح أي شاشة. الفاعل الصريح يُفرض دائمًا
//   ولو بلا جلسة — هو قرار منح بعينه لا مسار داخلي.
using System.Globalization;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Services.Plan4.Modules
{
    public static class RecordAccessGate
    {
        /// <summary>مديول سجلات العملاء كما يملكه مسارهم في الكتالوج.</summary>
        public static string ClientsModuleKey =>
            ModuleShellGate.OwnerModuleKeyOf(ShellRoutes.Clients)
            ?? throw new InvalidOperationException(
                "مسار العملاء بلا مديول مالك في كتالوج المديولات.");

        /// <summary>مديول سجلات الحسابات كما يملكه مسار حسابات العملاء.</summary>
        public static string AccountsModuleKey =>
            ModuleShellGate.OwnerModuleKeyOf(ShellRoutes.ClientAccounts)
            ?? throw new InvalidOperationException(
                "مسار حسابات العملاء بلا مديول مالك في كتالوج المديولات.");

        /// <summary>
        /// مديول سجلات اتحاد الملاك: مالك وجهته في الكتالوج
        /// (مجموعة الحسابات اليوم)، فتعطيله يعطّل سجلات
        /// الاتحاد في الخدمة كما يعطّل وجهته في التنقّل.
        /// </summary>
        public static string OwnersUnionModuleKey =>
            ModuleShellGate.OwnerModuleKeyOf(ShellRoutes.OwnersUnion)
            ?? throw new InvalidOperationException(
                "مسار اتحاد الملاك بلا مديول مالك في كتالوج المديولات.");

        /// <summary>
        /// فاعل جلسة الدخول الحالية بمكتب الـShell ونطاق
        /// مكتبي، أو null إن لا جلسة (مسار داخلي/اختبار نواة).
        /// </summary>
        public static RecordSubject? CurrentSubject()
        {
            var user = CurrentUser.LoggedInUser;
            if (user is null) return null;
            return RecordSubject.FromRole(
                user.Id.ToString(CultureInfo.InvariantCulture),
                ModuleShellGate.CurrentOfficeId,
                user.Role,
                RecordScope.Office);
        }

        /// <summary>واصف سجل عميل في مكتب الـShell الحالي.</summary>
        public static RecordDescriptor ClientRecord(int clientId) =>
            new(ClientsModuleKey,
                "client:" + clientId.ToString(
                    CultureInfo.InvariantCulture),
                ModuleShellGate.CurrentOfficeId);

        /// <summary>واصف سجل حسابات (فاتورة/حركة) بمبلغه إن وُجد.</summary>
        public static RecordDescriptor AccountRecord(
            string kind, int recordId, decimal? amount = null) =>
            new(AccountsModuleKey,
                kind + ":" + recordId.ToString(
                    CultureInfo.InvariantCulture),
                ModuleShellGate.CurrentOfficeId,
                Amount: amount);

        /// <summary>واصف سجل اتحاد ملاك (اتحاد/وحدة/سداد) بمبلغه إن وُجد.</summary>
        public static RecordDescriptor OwnersUnionRecord(
            string kind, int recordId, decimal? amount = null) =>
            new(OwnersUnionModuleKey,
                kind + ":" + recordId.ToString(
                    CultureInfo.InvariantCulture),
                ModuleShellGate.CurrentOfficeId,
                Amount: amount);

        /// <summary>
        /// مديول أي مسار Shell من كتالوج المديولات نفسه —
        /// نقطة الربط العامة لمهمة 39: خدمة كل مديول
        /// (نواة/عملاء/مواقع/حسابات/تقارير/إدارة/إعدادات/
        /// خطة 4) تفرض على سجلاتها بنفس السياسة بلا
        /// مفاتيح مخترعة ولا نسخ منطق.
        /// </summary>
        public static string ModuleKeyForRoute(string routeKey) =>
            ModuleShellGate.OwnerModuleKeyOf(routeKey)
            ?? throw new InvalidOperationException(
                $"المسار {routeKey} بلا مديول مالك في كتالوج المديولات.");

        /// <summary>
        /// واصف سجل أي مديول من مساره: النوع والمعرف
        /// والمبلغ والمالك/المسند/الصانع متى عرفتها
        /// الخدمة، ومكتب الـShell الحالي افتراضيًا كما
        /// سجلات القاعدة القائمة.
        /// </summary>
        public static RecordDescriptor RecordForRoute(
            string routeKey, string kind, string recordId,
            decimal? amount = null, string? ownerUserId = null,
            string? assigneeUserId = null,
            string? createdByUserId = null,
            string? officeId = null) =>
            new(ModuleKeyForRoute(routeKey),
                kind + ":" + recordId,
                officeId ?? ModuleShellGate.CurrentOfficeId,
                ownerUserId, assigneeUserId, createdByUserId,
                amount);

        /// <summary>
        /// إنفاذ خدمة مديول على سجل من مساره في خطوة
        /// واحدة، بنفس عقد الفاعل الصريح/الجلسة/الداخلي
        /// في Require أدناه.
        /// </summary>
        public static void RequireForRoute(
            RecordSubject? subject, string routeKey, string kind,
            string recordId, RecordAction action,
            AppPermission? requiredPermission = null,
            decimal? amount = null, string? ownerUserId = null,
            string? assigneeUserId = null,
            string? createdByUserId = null)
        {
            // مهمة 60 (إكمال): عضو مجلس الاتحاد يقرأ قسم
            // اتحاده بصلاحيته المقيدة ViewOwnersUnionBoard
            // لا بسجلات المكتب المالية العامة التي لا
            // يملكها — الاستبدال هنا وحده ولعرض قسم
            // الاتحاد وحده، ونطاق الاتحاد بعينه تفرضه
            // خدمة القسم (OwnersBoardAccess) قبل القراءة.
            if (action == RecordAction.View
                && requiredPermission
                    == AppPermission.ViewFinancialRecords
                && (routeKey == ShellRoutes.Plan4OwnersUnion
                    || routeKey == ShellRoutes.OwnersUnion)
                && CurrentUser.LoggedInUser?.Role
                    == Models.UserRole.BoardMember)
                requiredPermission =
                    AppPermission.ViewOwnersUnionBoard;
            Require(subject,
                RecordForRoute(routeKey, kind, recordId, amount,
                    ownerUserId, assigneeUserId, createdByUserId),
                action, requiredPermission);
        }

        /// <summary>
        /// إنفاذ على سجل بعينه: فاعل صريح يُفرض دائمًا،
        /// وغيابه يعني فاعل الجلسة الحالية، وغياب الجلسة
        /// مسار داخلي لا يُرفض (انظر رأس الملف).
        /// </summary>
        /// <summary>
        /// فعل السجل المقابل لصلاحية خدمة قائمة، حتى تمر
        /// نقاط Require الداخلية في خدمات الفاعل الصريح
        /// (أوامر تغيير/مستخلصات/تسليم/عروض/مستندات) على
        /// السياسة نفسها بلا نسخ خريطة في كل خدمة.
        /// </summary>
        public static RecordAction ActionForPermission(
            AppPermission permission) => permission switch
            {
                AppPermission.Create => RecordAction.Create,
                AppPermission.Edit => RecordAction.Edit,
                AppPermission.Delete => RecordAction.Delete,
                AppPermission.Export => RecordAction.Export,
                AppPermission.ApproveSnagClosure
                    or AppPermission.ApproveChangeOrders
                    or AppPermission.ApproveSupplierQuotes
                    or AppPermission.ApproveDailyLogs
                    or AppPermission.ApproveCertificates
                    or AppPermission.ApproveOwnersUnion =>
                    RecordAction.Approve,
                AppPermission.View
                    or AppPermission.ViewFinancialRecords
                    or AppPermission.ViewReports
                    or AppPermission.ViewEmployeeAttachments
                    or AppPermission.ViewExportAudit
                    or AppPermission.ViewOwnersUnionBoard =>
                    RecordAction.View,
                // إدارات (إعدادات/موظفون/مرفقات/شركاء/مستخدمون)
                // ونسخ/استعادة/طباعة: كتابة على سجل مديولها
                // بصلاحيتها الخاصة نفسها شرطًا.
                _ => RecordAction.Edit
            };

        /// <summary>
        /// إنفاذ خدمة فاعل صريح (مفتاح/اسم/دور كما في
        /// ChangeOrderActor وOfficeActor): الدور الحاضر
        /// يُفرض دائمًا ولو خالفت الجلسة، وغياب الدور مسار
        /// داخلي كما عقد Require القائم في تلك الخدمات
        /// (اعتمادها بلا دور مرفوض هناك قبل الوصول هنا).
        /// </summary>
        public static void RequireForActor(
            string routeKey, string kind, string recordId,
            AppPermission permission, int? userKey,
            string? username, Models.UserRole? role,
            decimal? amount = null)
        {
            if (!role.HasValue) return;
            var subject = RecordSubject.FromRole(
                userKey?.ToString(
                    CultureInfo.InvariantCulture)
                ?? (string.IsNullOrWhiteSpace(username)
                    ? "actor" : username.Trim()),
                ModuleShellGate.CurrentOfficeId,
                role.Value, RecordScope.Office);
            Require(subject,
                RecordForRoute(routeKey, kind, recordId, amount),
                ActionForPermission(permission), permission);
        }

        public static void Require(
            RecordSubject? subject, RecordDescriptor record,
            RecordAction action,
            AppPermission? requiredPermission = null)
        {
            var effective = subject ?? CurrentSubject();
            if (effective is null) return;
            RecordAccessPolicy.Require(
                effective, record, action, requiredPermission);
        }

        /// <summary>
        /// ترشيح قائمة سجلات خدمة لما يسمح به الفعل وحده،
        /// بنفس عقد الفاعل الصريح/الجلسة/الداخلي في Require.
        /// الترتيب الأصلي محفوظ والمرفوض لا يظهر أصلًا.
        /// </summary>
        public static IReadOnlyList<T> Filter<T>(
            RecordSubject? subject, IEnumerable<T> items,
            Func<T, RecordDescriptor> descriptorOf,
            RecordAction action = RecordAction.View,
            AppPermission? requiredPermission = null)
        {
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(descriptorOf);
            var list = items.ToList();
            var effective = subject ?? CurrentSubject();
            if (effective is null) return list;
            var descriptors = list.Select(descriptorOf).ToList();
            var allowed = new HashSet<RecordDescriptor>(
                RecordAccessPolicy.Filter(
                    effective, descriptors, action,
                    requiredPermission));
            return list
                .Where((_, i) => allowed.Contains(descriptors[i]))
                .ToArray();
        }
    }
}
