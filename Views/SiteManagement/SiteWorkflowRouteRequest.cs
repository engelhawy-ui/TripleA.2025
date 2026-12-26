// SiteWorkflowRouteRequest.cs — عقد طلب مسار W4 (مواقع/معاملات/مهام).
//
// المحتوى المستضاف لا يفتح نافذة رئيسية كلاسيكية بنفسه عند وجود
// مضيف Shell مشترك: يرفع RouteRequested بمفتاح مسار ومعاملات
// نصية بسيطة (projectId/workflowId/intent)، والمضيف (W1) يترجمها
// لسجل مساراته ويضبط Handled=true. عند غياب مشترك أو عدم
// المعالجة يبقى السلوك الكلاسيكي القائم حرفيًا (ShowDialog/
// WindowStateService.Navigate) حتى لا ينكسر أي مدخل قائم.
// الحوارات المركزة (إنشاء/تعديل/حذف/تأكيد/منتقي ملفات) تبقى
// نوافذ ShowDialog كما هي ولا تمر بهذا العقد.
// التوثيق الكامل للمدير العام/W1 في docs/shell-w4-wire-contract.md.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>
    /// مفاتيح المسارات التي يطلبها محتوى W4. المفاتيح القائمة في
    /// سجل W1 كما هي (sites/workflow/todo/site-reports/home/
    /// partners/reports-center/logout/exit)، والجديدة للربط:
    /// sites/project وsites/templates وworkflow/details.
    /// </summary>
    public static class W4RouteKeys
    {
        public const string Sites = "sites";
        public const string SiteProject = "sites/project";
        public const string SiteTemplates = "sites/templates";
        public const string SiteReports = "site-reports";
        public const string Workflow = "workflow";
        public const string WorkflowDetails = "workflow/details";
        public const string Todo = "todo";
        public const string Home = "home";
        public const string Partners = "partners";
        public const string ReportsCenter = "reports-center";
        public const string Logout = "logout";
        public const string Exit = "exit";
    }

    /// <summary>مفاتيح معاملات طلب المسار وتهيئة المحتوى (نفس مفاتيح W1).</summary>
    public static class W4RouteParameterKeys
    {
        public const string ProjectId = "projectId";
        public const string WorkflowId = "workflowId";
        public const string Intent = "intent";
    }

    /// <summary>قيم نية الإجراء عند الفتح.</summary>
    public static class W4RouteIntents
    {
        /// <summary>فتح حوار/تركيز إضافة فور ظهور المحتوى، محروسًا بصلاحية الإضافة.</summary>
        public const string Add = "add";
    }

    /// <summary>
    /// وسائط طلب مسار من محتوى W4. المشترك (W1) يضبط
    /// <see cref="Handled"/> عند تولّيه التنقل؛ بقاؤها false
    /// يعني تنفيذ السلوك الكلاسيكي القائم في المحتوى نفسه.
    /// </summary>
    public sealed class W4RouteRequestedEventArgs : EventArgs
    {
        public W4RouteRequestedEventArgs(
            string routeKey,
            IReadOnlyDictionary<string, string>? parameters = null)
        {
            RouteKey = routeKey;
            Parameters = parameters == null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string>(
                    parameters, StringComparer.Ordinal);
        }

        public string RouteKey { get; }

        public IReadOnlyDictionary<string, string> Parameters { get; }

        /// <summary>يضبطها المشترك عند تولّي التنقل فلا يعمل الاحتياطي الكلاسيكي.</summary>
        public bool Handled { get; set; }

        public int? GetInt(string key) =>
            Parameters.TryGetValue(key, out string? value)
            && int.TryParse(value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : null;

        public static W4RouteRequestedEventArgs ForProject(
            string routeKey, int projectId) =>
            new(routeKey, new Dictionary<string, string>
            {
                [W4RouteParameterKeys.ProjectId] =
                    projectId.ToString(CultureInfo.InvariantCulture)
            });

        public static W4RouteRequestedEventArgs ForWorkflow(
            string routeKey, int workflowId) =>
            new(routeKey, new Dictionary<string, string>
            {
                [W4RouteParameterKeys.WorkflowId] =
                    workflowId.ToString(CultureInfo.InvariantCulture)
            });
    }

    /// <summary>
    /// منطق نقي لنية الإضافة: تُنفَّذ فقط لنية add الصريحة وبصلاحية
    /// إضافة فعلية — نية مجهولة أو دور بلا إضافة لا تفتح شيئًا.
    /// </summary>
    public static class W4IntentLogic
    {
        public static bool ShouldRunAddIntent(
            string? intent, bool canCreate) =>
            canCreate
            && string.Equals(intent, W4RouteIntents.Add,
                StringComparison.Ordinal);
    }

    /// <summary>
    /// بوابة واجهة لأزرار تحرير/حذف/إضافة W4 حسب
    /// <see cref="PermissionService"/> القائم دون تغيير دلالاته:
    /// الزر المعطَّل يحمل سبب الرفض العربي، وحارس المعالج
    /// (RequireOrWarn) وحارس SaveChanges المركزي يبقيان كما هما.
    /// </summary>
    public static class W4PermissionGate
    {
        /// <summary>منطق نقي: هل يبقى زر هذا الإجراء مفعَّلًا لهذا الدور؟</summary>
        public static bool IsEnabledFor(
            Models.UserRole? role, AppPermission permission) =>
            PermissionService.Can(role, permission);

        public static void Apply(Button button, AppPermission permission)
        {
            if (PermissionService.CanCurrentUser(permission))
            {
                button.IsEnabled = true;
                return;
            }
            button.IsEnabled = false;
            DisabledButtonTooltips.SetReason(button,
                "غير متاح: " + PermissionService.DeniedMessage(
                    PermissionService.CurrentRole, permission));
        }
    }

    /// <summary>
    /// تأكيد مغادرة محتوى W4 دون تسجيله على نافذة ليست مالكته:
    /// يقرأ <see cref="IUnsavedChangesSource"/> مباشرة ويعرض حوار
    /// الحارس المركزي نفسه بمالك هو المضيف الحالي. W1 يستطيع
    /// الاعتماد على هذا أو على قراءته المصدر في محوّله — لا
    /// الاثنين معًا حتى لا يتكرر السؤال.
    /// </summary>
    public static class W4LeaveGuard
    {
        public static async Task<bool> ConfirmAsync(
            IUnsavedChangesSource source, Window? owner)
        {
            if (!source.HasUnsavedChanges)
                return true;
            if (owner == null)
                return false; // مسودة بلا مالك يعرض السؤال: البقاء أسلم
            UnsavedChangesChoice choice =
                UnsavedChangesGuard.ShowChoiceDialog(
                    owner, source.UnsavedChangesTitle);
            return choice switch
            {
                UnsavedChangesChoice.Discard =>
                    Discard(source),
                UnsavedChangesChoice.Save =>
                    UnsavedChangesLogic.AllowLeave(
                        choice,
                        await source.SaveUnsavedChangesAsync(),
                        source.HasUnsavedChanges),
                _ => false
            };
        }

        private static bool Discard(IUnsavedChangesSource source)
        {
            source.DiscardUnsavedChanges();
            return UnsavedChangesLogic.AllowLeave(
                UnsavedChangesChoice.Discard,
                saveSucceeded: false,
                source.HasUnsavedChanges);
        }
    }
}
