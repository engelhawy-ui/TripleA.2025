using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// صلاحية واحدة قابلة للفحص مركزيًا. الوجهات الحساسة (إعدادات/
    /// مستخدمون/نسخ/استعادة/سجل تدقيق/موظفون) صلاحيات مستقلة حتى
    /// لا تُستنتج من صلاحية عامة كالتصدير.
    /// </summary>
    public enum AppPermission
    {
        /// <summary>عرض الشاشات والبيانات (كل الأدوار).</summary>
        View,
        /// <summary>عرض شاشات السجلات المالية التشغيلية (حسابات/خزينة/عقود/موردون...).</summary>
        ViewFinancialRecords,
        /// <summary>عرض الملخصات ولوحة المعلومات ومركز التقارير وكشوف الحساب.</summary>
        ViewReports,
        /// <summary>إضافة سجلات جديدة.</summary>
        Create,
        /// <summary>تعديل سجلات قائمة.</summary>
        Edit,
        /// <summary>حذف سجلات.</summary>
        Delete,
        /// <summary>تصدير/حفظ ملفات خارج البرنامج (ومشاركة واتساب للكشوف).</summary>
        Export,
        /// <summary>الطباعة.</summary>
        Print,
        /// <summary>إدارة حسابات المستخدمين وأدوارهم وكلمات مرورهم.</summary>
        ManageUsers,
        /// <summary>إعدادات البرنامج وصفحاتها الفرعية (مهندسون/نماذج/تكاليف تراخيص/عناصر قوالب/مفتاح AI).</summary>
        ManageSettings,
        /// <summary>إدارة بيانات الموظفين.</summary>
        ManageEmployees,
        /// <summary>عرض مرفقات الموظفين داخل القاعدة (صورة/بطاقة/مؤهل/عقد) — مدير ومحاسب فقط، العارض والموظف لا يريانها.</summary>
        ViewEmployeeAttachments,
        /// <summary>إضافة مرفقات الموظفين وتنزيلها/فتحها — مدير ومحاسب فقط؛ الحذف يبقى بصلاحية Delete (مدير فقط).</summary>
        ManageEmployeeAttachments,
        /// <summary>إنشاء نسخة احتياطية.</summary>
        Backup,
        /// <summary>استعادة نسخة احتياطية فوق البيانات الحالية.</summary>
        Restore,
        /// <summary>عرض سجل تدقيق التصدير والطباعة.</summary>
        ViewExportAudit,
        /// <summary>الشركاء وتوزيع الأرباح — مدير فقط (أرقام حساسة).</summary>
        ManagePartners,
        /// <summary>اعتماد إغلاق بند تسليم Snag — مسؤول ومدير فقط (بند 10).</summary>
        ApproveSnagClosure,
        /// <summary>تسجيل اعتماد أمر تغيير وتأكيد أتعابه — مسؤول ومدير فقط (بند 7).</summary>
        ApproveChangeOrders,
        /// <summary>اعتماد اختيار عرض مورد — مسؤول ومدير فقط (بند 13).</summary>
        ApproveSupplierQuotes,
        /// <summary>اعتماد يومية موقع وإلغاء اعتمادها — مسؤول ومدير فقط، بمنع اعتماد الذات (بند 12).</summary>
        ApproveDailyLogs,
        /// <summary>اعتماد مستخلص مقاول BOQ وعكسه وإفراج احتجازه — مسؤول ومدير فقط (بند 8).</summary>
        ApproveCertificates,
        /// <summary>اعتمادات قسم اتحاد الملاك وجسر أتعاب إدارته الوحيد إلى إيراد المكتب — مسؤول ومدير فقط (خطة 4 مهمة 60).</summary>
        ApproveOwnersUnion,
        /// <summary>عرض قسم اتحاد الملاك لعضو مجلس مرتبط باتحاده وحده — قراءة مقيدة بالربط، لا سجلات مالية عامة (خطة 4 مهمة 60).</summary>
        ViewOwnersUnionBoard,
        /// <summary>إرسال ETA لبيئة ما قبل الإنتاج (preprod) واستعلام حالتها — مسؤول ومدير فقط؛ الإنتاج ليس بهذه الصلاحية ومقفل أصلًا في الخدمة (نقطة 10).</summary>
        SubmitEtaPreProduction,
        /// <summary>اعتماد تجاوز دفع مورد/سحب/تحويل فوق المتاح بسبب مكتوب وداخل الحد السالب الصلب — مسؤول ومدير فقط (نقطة 8)؛ ليست AdminOnly فالمدير يعتمد عمله اليومي، والمحاسب والموظف والعارض وعضو المجلس لا يملكونها.</summary>
        ApproveBalanceOverrun,
        /// <summary>إقفال فترة محاسبية مبدئيًا ونهائيًا — مسؤول ومدير فقط (نقطة Claude 1).</summary>
        CloseAccountingPeriod,
        /// <summary>إعادة فتح فترة مقفلة بسبب ومعتمِد آخر — مسؤول ومدير فقط (نقطة Claude 1).</summary>
        ReopenAccountingPeriod,
        /// <summary>عكس حركة مالية مسجلة بصف مقابل مرتبط بدل حذفها — مسؤول ومدير فقط (نقطة Claude 2).</summary>
        ReverseFinancialEntry
    }

    /// <summary>
    /// رفض صلاحية برسالة عربية جاهزة للعرض. يرث
    /// <see cref="UnauthorizedAccessException"/> حتى تلتقطه المسارات
    /// القائمة التي تعرض ex.Message، ويحمل الصلاحية المرفوضة لمن
    /// يحتاج تمييزها (مثل حارس الحفظ المركزي في AppDbContext).
    /// </summary>
    public sealed class PermissionDeniedException : UnauthorizedAccessException
    {
        public AppPermission Permission { get; }

        public PermissionDeniedException(AppPermission permission, string message)
            : base(message) => Permission = permission;
    }

    /// <summary>
    /// خدمة الصلاحيات المركزية الوحيدة — مصفوفة الأدوار بقرار
    /// المستخدم (2026-12-14) مع فصل Admin عن Manager (مسار
    /// الأمان 2026-12-26):
    ///   Admin: كل شيء.
    ///   Manager: كل التشغيلي والاعتمادات والنسخ الاحتياطي
    ///     والإعدادات، عدا صلاحيتين للمسؤول وحده: إدارة
    ///     المستخدمين (إنشاء مسؤول/تصفير كلمة مروره = تصعيد
    ///     كامل يلغي أي فصل آخر) واستعادة النسخ الاحتياطية
    ///     (كتابة فوق قاعدة البيانات كلها). من يحتاجهما يدخل
    ///     بحساب المسؤول؛ عمل المدير اليومي لا يمسهما.
    ///   Accountant: عرض وإضافة وتعديل وتصدير وطباعة — بلا حذف،
    ///     وبلا إعدادات/مستخدمين/نسخ/استعادة/إدارة موظفين/سجل
    ///     تدقيق؛ لكن مرفقات الموظفين عرضًا وإضافة وتنزيلًا له
    ///     (v02.15.02) وحذفها للمدير فقط.
    ///   Employee: عرض وإضافة وتعديل تشغيلي فقط — بلا حذف ولا
    ///     تصدير/طباعة ولا إعدادات/مستخدمين/نسخ/استعادة.
    ///     (افتراض موثق: لم يكن لـEmployee تعريف صلاحيات صريح قبل
    ///     هذا البند؛ هذا هو الحد الأدنى التشغيلي المتسق مع قرار
    ///     الأدوار، ويحتاج تأكيد المستخدم إن أراد أوسع/أضيق.)
    ///   Viewer: عرض فقط — لا إضافة/تعديل/حذف/تصدير/طباعة.
    /// إدارة المستخدمين والاستعادة Admin فقط؛ النسخ والإعدادات
    /// Admin/Manager. غياب الدور (لا جلسة) = لا صلاحية في الفحص النقي
    /// <see cref="Can(UserRole?, AppPermission)"/>.
    ///
    /// طبقتا إنفاذ:
    /// 1) واجهة: <see cref="RequireOrWarn"/> وحراس الفتح — ترفض
    ///    غياب الجلسة أيضًا وتعرض رسالة عربية.
    /// 2) خدمة: <see cref="IsDeniedForLoggedInUser"/> — ترفض فقط
    ///    مستخدمًا مسجلًا بلا صلاحية، وتسمح بغياب الجلسة لأن
    ///    مسارات داخلية مشروعة تعمل قبل تسجيل الدخول (النسخ
    ///    اليومي عند بدء التشغيل) ولأن اختبارات النواة تولّد دون
    ///    جلسة. داخل الواجهة الجلسة موجودة دائمًا بعد الدخول،
    ///    وحراس الواجهة يرفضون غيابها، فلا يفتح هذا بابًا للمستخدم.
    ///
    /// واجهة حارس الحفظ المركزي (AppDbContext.SaveChanges، يضيفه
    /// المنسق): <see cref="CanDeleteCurrentUser"/> و
    /// <see cref="CanEditCurrentUser"/> و<see cref="CanCreateCurrentUser"/>
    /// للفحص، و<see cref="RequireCurrentUser"/> للرمي برسالة عربية.
    /// تنبيه للمنسق: الحارس المركزي يجب أن يسمح بغياب الجلسة
    /// (تهيئة/بذر/اختبارات) أو يستثنيها صراحة، وإلا كسر بدء
    /// التشغيل قبل الدخول — القرار له، والواجهة هنا لا تفرضه.
    /// </summary>
    public static class PermissionService
    {
        /// <summary>
        /// صلاحيات المسؤول (Admin) وحده لا يملكها المدير:
        /// إدارة المستخدمين (تصعيد صلاحيات) واستعادة النسخ
        /// الاحتياطية (استبدال قاعدة البيانات). مصدر واحد
        /// للمصفوفة ورسالة الرفض والاختبارات.
        /// </summary>
        public static readonly IReadOnlyCollection<AppPermission>
            AdminOnlyPermissions = new HashSet<AppPermission>
            {
                AppPermission.ManageUsers,
                AppPermission.Restore
            };

        public static bool IsAdminOnlyPermission(AppPermission permission)
            => AdminOnlyPermissions.Contains(permission);

        private static readonly IReadOnlyDictionary<UserRole, HashSet<AppPermission>> Matrix =
            new Dictionary<UserRole, HashSet<AppPermission>>
            {
                [UserRole.Admin] = new(Enum.GetValues<AppPermission>()),
                // المدير: الكل عدا صلاحيات المسؤول وحده (انظر
                // AdminOnlyPermissions) — لا إدارة مستخدمين ولا
                // استعادة فوق القاعدة.
                [UserRole.Manager] = new(Enum.GetValues<AppPermission>()
                    .Where(p => !AdminOnlyPermissions.Contains(p))),
                [UserRole.Accountant] = new()
                {
                    AppPermission.View, AppPermission.ViewFinancialRecords,
                    AppPermission.ViewReports, AppPermission.Create,
                    AppPermission.Edit, AppPermission.Export, AppPermission.Print,
                    // مرفقات الموظفين: عرض وإضافة وتنزيل للمحاسب بقرار
                    // v02.15.02، والحذف للمدير فقط (Delete) وبيانات
                    // الموظف نفسها (ManageEmployees) لا تفتح للمحاسب.
                    AppPermission.ViewEmployeeAttachments,
                    AppPermission.ManageEmployeeAttachments
                },
                [UserRole.Employee] = new()
                {
                    AppPermission.View, AppPermission.Create, AppPermission.Edit
                },
                [UserRole.Viewer] = new()
                {
                    AppPermission.View, AppPermission.ViewReports
                },
                // عضو مجلس الاتحاد: قراءة اتحاده المرتبط وحده
                // عبر ViewOwnersUnionBoard؛ بلا ViewReports/
                // ViewFinancialRecords فلا تفتح له تقارير
                // المكتب ولا سجلاته المالية، وبلا أي كتابة.
                [UserRole.BoardMember] = new()
                {
                    AppPermission.View,
                    AppPermission.ViewOwnersUnionBoard
                }
            };

        // ---------- الفحص النقي (قابل للاختبار دون واجهة/جلسة) ----------

        /// <summary>هل للدور هذه الصلاحية؟ غياب الدور = لا.</summary>
        public static bool Can(UserRole? role, AppPermission permission)
            => role.HasValue
               && Matrix.TryGetValue(role.Value, out var set)
               && set.Contains(permission);

        /// <summary>كل صلاحيات الدور (للعرض/الاختبار).</summary>
        public static IReadOnlyCollection<AppPermission> PermissionsOf(UserRole role)
            => Matrix.TryGetValue(role, out var set)
                ? new List<AppPermission>(set)
                : Array.Empty<AppPermission>();

        public static string RoleDisplayName(UserRole? role) => role switch
        {
            UserRole.Admin => "المسؤول",
            UserRole.Manager => "المدير",
            UserRole.Accountant => "المحاسب",
            UserRole.Employee => "الموظف",
            UserRole.Viewer => "المشاهد",
            UserRole.BoardMember => "عضو مجلس اتحاد",
            _ => "غير مسجل الدخول"
        };

        /// <summary>اسم عربي قصير للفعل المحظور، لصياغة الرسائل.</summary>
        public static string PermissionDisplayName(AppPermission permission) => permission switch
        {
            AppPermission.View => "العرض",
            AppPermission.ViewFinancialRecords => "عرض السجلات المالية",
            AppPermission.ViewReports => "عرض التقارير والملخصات",
            AppPermission.Create => "الإضافة",
            AppPermission.Edit => "التعديل",
            AppPermission.Delete => "الحذف",
            AppPermission.Export => "التصدير",
            AppPermission.Print => "الطباعة",
            AppPermission.ManageUsers => "إدارة المستخدمين",
            AppPermission.ManageSettings => "تعديل الإعدادات",
            AppPermission.ManageEmployees => "إدارة الموظفين",
            AppPermission.ViewEmployeeAttachments => "عرض مرفقات الموظفين",
            AppPermission.ManageEmployeeAttachments => "إضافة وتنزيل مرفقات الموظفين",
            AppPermission.Backup => "النسخ الاحتياطي",
            AppPermission.Restore => "استعادة النسخ الاحتياطية",
            AppPermission.ViewExportAudit => "عرض سجل تدقيق التصدير والطباعة",
            AppPermission.ManagePartners => "الشركاء وتوزيع الأرباح",
            AppPermission.ApproveSnagClosure => "اعتماد إغلاق بنود التسليم",
            AppPermission.ApproveChangeOrders => "تسجيل اعتماد أوامر التغيير",
            AppPermission.ApproveSupplierQuotes => "اعتماد اختيار عروض الموردين",
            AppPermission.ApproveDailyLogs => "اعتماد يوميات الموقع",
            AppPermission.ApproveCertificates => "اعتماد مستخلصات المقاولين",
            AppPermission.ApproveOwnersUnion => "اعتماد قسم اتحاد الملاك وجسر أتعاب إدارته",
            AppPermission.ViewOwnersUnionBoard => "عرض اتحاد الملاك المرتبط بعضو المجلس",
            AppPermission.SubmitEtaPreProduction => "إرسال ETA لبيئة ما قبل الإنتاج",
            AppPermission.CloseAccountingPeriod => "إقفال فترة محاسبية",
            AppPermission.ReopenAccountingPeriod => "إعادة فتح فترة مقفلة",
            AppPermission.ReverseFinancialEntry => "عكس حركة مالية",
            AppPermission.ApproveBalanceOverrun => "اعتماد تجاوز الرصيد",
            _ => "هذا الإجراء"
        };

        /// <summary>رسالة رفض عربية موحدة جاهزة للعرض على المستخدم.</summary>
        public static string DeniedMessage(UserRole? role, AppPermission permission)
            => role.HasValue
                ? $"ليس لديك صلاحية {PermissionDisplayName(permission)} بدورك الحالي ({RoleDisplayName(role)}). " +
                  (IsAdminOnlyPermission(permission)
                      ? "هذا الإجراء للمسؤول وحده — ادخل بحساب المسؤول لتنفيذه."
                      : "إن احتجت هذا الإجراء فاطلبه من المسؤول أو المدير.")
                : $"يلزم تسجيل الدخول أولًا قبل {PermissionDisplayName(permission)}.";

        // ---------- المستخدم الحالي (CurrentUser.LoggedInUser) ----------

        public static UserRole? CurrentRole => CurrentUser.LoggedInUser?.Role;

        public static bool CanCurrentUser(AppPermission permission)
            => Can(CurrentRole, permission);

        // واجهة صريحة لحارس الحفظ المركزي وحراس الحذف الموضعية.
        public static bool CanCreateCurrentUser() => CanCurrentUser(AppPermission.Create);
        public static bool CanEditCurrentUser() => CanCurrentUser(AppPermission.Edit);
        public static bool CanDeleteCurrentUser() => CanCurrentUser(AppPermission.Delete);

        /// <summary>
        /// صلاحية إدارة الإعدادات لدور بعينه — كانت مكررة حرفيًا
        /// كخاصية CanManageSettings في صفحات الإعدادات الفرعية
        /// (نماذج عملاء/تكاليف تراخيص/أسعار خامات) وأزرارها.
        /// الدلالة نفسها: مصفوفة Can وحدها تحسم (Admin/Manager).
        /// </summary>
        public static bool CanManageSettings(UserRole? role)
            => Can(role, AppPermission.ManageSettings);

        public static bool CanManageSettingsCurrentUser()
            => CanManageSettings(CurrentRole);

        /// <summary>
        /// حارس أزرار صفحات الإعدادات الفرعية: كان مكررًا حرفيًا
        /// كـRequireManageSettings() في أربع صفحات. نفس
        /// RequireOrWarn ورسالته ومالكه تمامًا.
        /// </summary>
        public static bool RequireManageSettingsOrWarn(
            Window? owner = null)
            => RequireOrWarn(AppPermission.ManageSettings, owner);

        /// <summary>
        /// فحص خدمي: true فقط إن وُجدت جلسة ودورها بلا الصلاحية.
        /// غياب الجلسة لا يُرفض هنا (مسارات داخلية/اختبارات — انظر
        /// توثيق الصنف)؛ حراس الواجهة يرفضون غيابها.
        /// </summary>
        public static bool IsDeniedForLoggedInUser(AppPermission permission)
            => CurrentRole.HasValue && !Can(CurrentRole, permission);

        /// <summary>
        /// يرمي <see cref="PermissionDeniedException"/> برسالة عربية
        /// إن لم يملك المستخدم الحالي الصلاحية (بما فيه غياب الجلسة).
        /// للخدمات وحارس الحفظ المركزي حيث لا واجهة تعرض الرسالة.
        /// </summary>
        public static void RequireCurrentUser(AppPermission permission)
        {
            if (!CanCurrentUser(permission))
                throw new PermissionDeniedException(
                    permission, DeniedMessage(CurrentRole, permission));
        }

        // ---------- نطاق الحفظ النظامي الداخلي ----------

        private static readonly AsyncLocal<int> SystemSaveDepth = new();
        private static readonly AsyncLocal<string?> SystemSaveReason = new();

        /// <summary>
        /// هل قامت جلسة مستخدم في هذه العملية من قبل (بند 6)؟
        /// قبل أول دخول توجد مسارات تهيئة/بذر مشروعة بلا جلسة؛
        /// بعده أي تعديل مالي بلا مستخدم وبلا نطاق نظامي مسبب
        /// يُرفض، فلا يمر تعديل بعد خروج المستخدم بلا صاحب.
        /// </summary>
        public static bool SessionEstablishedInProcess { get; private set; }

        /// <summary>يُستدعى عند نجاح تسجيل الدخول.</summary>
        public static void MarkSessionEstablished() =>
            SessionEstablishedInProcess = true;

        internal static void ResetSessionEstablishedForTests() =>
            SessionEstablishedInProcess = false;

        /// <summary>سبب النطاق النظامي الحالي إن وُجد (لسجل التدقيق).</summary>
        public static string? CurrentSystemSaveReason =>
            SystemSaveDepth.Value > 0 ? SystemSaveReason.Value : null;

        /// <summary>
        /// هل الحفظ الحالي داخل نطاق نظامي داخلي (توليد إشعارات
        /// تلقائي، تنظيف عقود مكررة عند بدء التشغيل، تسوية مرايا
        /// محاسبية أثناء تعديل مشروع)؟ حارس AppDbContext يستثنيه
        /// حتى لا يكسر عمليات لا يباشرها المستخدم بنفسه. لا يُستخدم
        /// حول إجراء حذف يباشره المستخدم من الواجهة أبدًا.
        /// </summary>
        public static bool IsSystemSaveScope => SystemSaveDepth.Value > 0;

        /// <summary>يفتح نطاق حفظ نظامي داخلي حتى التخلص منه.</summary>
        public static IDisposable BeginSystemSaveScope() =>
            BeginSystemSaveScope(null);

        /// <summary>
        /// نطاق نظامي بسبب معلن يدخل سجل التدقيق (بند 6: رفض
        /// تعديل مالي بلا مستخدم أو مسار نظامي معرّف بسبب).
        /// غياب السبب يُسجَّل «مسار نظامي داخلي» صراحة لا فراغًا.
        /// </summary>
        public static IDisposable BeginSystemSaveScope(string? reason)
        {
            string? previousReason = SystemSaveReason.Value;
            SystemSaveDepth.Value++;
            if (!string.IsNullOrWhiteSpace(reason))
                SystemSaveReason.Value = reason.Trim();
            return new SystemSaveScope(previousReason);
        }

        private sealed class SystemSaveScope : IDisposable
        {
            private readonly string? _previousReason;
            private bool _disposed;
            public SystemSaveScope(string? previousReason) =>
                _previousReason = previousReason;
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                SystemSaveDepth.Value = Math.Max(0, SystemSaveDepth.Value - 1);
                SystemSaveReason.Value = _previousReason;
            }
        }

        // ---------- بوابة أزرار الحذف في الواجهة ----------

        /// <summary>
        /// أزرار حذف بنود مسودة محلية لم تُحفظ بعد (سلة AutoCAD
        /// وبند فاتورة في وضع التحرير ومرحلة قالب قيد التحرير):
        /// حذفها جزء من التعديل نفسه لا حذف سجل محفوظ، فلا تُبوَّب
        /// بصلاحية Delete وإلا تعذّر على المحاسب/الموظف تحرير
        /// مسودته. الحفظ نفسه ما زال محروسًا مركزيًا في
        /// AppDbContext إن مسّ الحذف سجلًا محفوظًا.
        /// </summary>
        private static readonly HashSet<string> LocalDraftDeleteButtonNames =
            new(StringComparer.Ordinal)
            {
                "btnDeleteBrickOpening",
                "btnDeleteBasketRow",
                "DeleteInvoiceItemButton",
                "DeleteTemplateStageButton"
            };

        /// <summary>هل يدل محتوى الزر الظاهر على حذف؟</summary>
        public static bool IsDeleteButtonContent(string? content)
            => !string.IsNullOrWhiteSpace(content)
               && (content.Contains("حذف") || content.Contains("🗑"));

        /// <summary>
        /// هل يُعطَّل زر الحذف هذا قبل أي تأكيد لأن الدور لا يملك
        /// Delete؟ منطق نقي للاختبار: غياب الدور (قبل الدخول) لا
        /// يُبوَّب هنا لأن الشاشات لا تُفتح قبل الدخول أصلًا،
        /// وحارس الضغط/الحفظ يرفض غياب الجلسة.
        /// </summary>
        public static bool ShouldGateDeleteButton(
            UserRole? role, string? content, string? buttonName)
            => role.HasValue
               && !Can(role, AppPermission.Delete)
               && IsDeleteButtonContent(content)
               && !(buttonName != null
                    && LocalDraftDeleteButtonNames.Contains(buttonName));

        /// <summary>
        /// يُستدعى مركزيًا عند تحميل كل زر (من
        /// DisabledButtonTooltips.Attach): زر حذف لا يملك الدور
        /// صلاحيته يُعطَّل فورًا وسببه العربي في تلميحه، فلا يصل
        /// المستخدم إلى تأكيد حذف ثم يفشل بعد «نعم».
        /// </summary>
        public static void GateDeleteButtonIfNeeded(Button button)
        {
            if (!ShouldGateDeleteButton(
                    CurrentRole, button.Content as string, button.Name))
                return;
            button.IsEnabled = false;
            DisabledButtonTooltips.SetReason(button,
                "غير متاح: " + DeniedMessage(CurrentRole, AppPermission.Delete));
        }

        // ---------- حراس الواجهة ----------

        /// <summary>
        /// حارس واجهة: true إن مسموح؛ وإلا يعرض رسالة الرفض العربية
        /// ويعيد false ليوقف المستدعي الإجراء فورًا.
        /// </summary>
        public static bool RequireOrWarn(AppPermission permission, Window? owner = null)
        {
            if (CanCurrentUser(permission))
                return true;
            var message = DeniedMessage(CurrentRole, permission);
            if (owner != null)
                MessageBox.Show(owner, message, "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show(message, "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        /// <summary>
        /// حارس فتح نافذة حساسة: عند أول تحميل، إن لم يملك المستخدم
        /// الصلاحية تُعرض الرسالة وتُغلق النافذة قبل أي تفاعل.
        /// يُستدعى من منشئ النافذة نفسها حتى يسري مهما كان مسار الفتح.
        /// </summary>
        public static void GuardWindowOnLoad(Window window, AppPermission permission)
        {
            window.Loaded += (_, _) =>
            {
                if (!RequireOrWarn(permission, window))
                    window.Close();
            };
        }

        /// <summary>
        /// حارس فتح صفحة حساسة داخل Frame: عند التحميل، إن لم يملك
        /// المستخدم الصلاحية يُستبدل محتوى الصفحة برسالة الرفض
        /// (لا عناصر قابلة للتفاعل) وتُعرض الرسالة مرة واحدة.
        /// </summary>
        public static void GuardPageOnLoad(Page page, AppPermission permission)
        {
            page.Loaded += (_, _) =>
            {
                if (CanCurrentUser(permission))
                    return;
                var message = DeniedMessage(CurrentRole, permission);
                page.Content = new TextBlock
                {
                    Text = message,
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(24),
                    FlowDirection = FlowDirection.RightToLeft
                };
                MessageBox.Show(message, "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            };
        }
    }
}
