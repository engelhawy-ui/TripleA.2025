using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>وجهة إشعار/تنبيه: نوع العنصر المرتبط ومعرفه (بند 17).</summary>
    public enum NotificationTargetKind
    {
        Client,
        LicenseContract,
        SupervisionContract,
        LegacyContract,
        LicenseWorkflow,
        SiteProject,
        Employee,
        Supplier,
        Treasury,
        WorkflowDashboard,
        /// <summary>سجل مستند مكتب/مهندس (بند 11) — بصلاحية العرض.</summary>
        DocumentExpiry,
        /// <summary>مستند موظف (بند 11) — بصلاحية مرفقات الموظفين (قرار 6).</summary>
        EmployeeDocumentExpiry,
        /// <summary>طلب عروض موردين (بند 13) — بصلاحية السجلات المالية.</summary>
        SupplierQuoteRequest,
        /// <summary>
        /// اتحاد ملاك يديره المكتب (إدارة مستمرة) — بصلاحية
        /// السجلات المالية كوجهته في Shell، ومعرفه رقم الاتحاد.
        /// </summary>
        OwnersAssociation
    }

    /// <summary>
    /// وجهة قابلة للفتح من إشعار مخزّن أو تنبيه ذكي حي. منطق نقي:
    /// الاستنتاج من بيانات الإشعار، الصلاحية اللازمة، وكشف ازدواج
    /// الإشعار المخزّن مع التنبيه الحي — كلها قابلة للاختبار دون
    /// واجهة. فتح النافذة فعليًا في NotificationsPage.
    /// </summary>
    public sealed record NotificationTarget(
        NotificationTargetKind Kind, int? Id, string OpenLabel)
    {
        /// <summary>هل الوجهة عنصر بعينه (لا مجرد قسم عام)؟</summary>
        public bool OpensExactItem => Id.HasValue &&
            Kind != NotificationTargetKind.Treasury &&
            Kind != NotificationTargetKind.WorkflowDashboard;

        /// <summary>
        /// الصلاحية اللازمة لفتح الوجهة بنفس صلاحية وجهتها في
        /// سجل Shell المركزي: المواقع بـCreate (فلا تُحجب
        /// تنبيهاتها عن الموظف الذي يفتح المواقع أصلًا)،
        /// والسجلات المالية بـViewFinancialRecords، والموظف
        /// له فحصه الخاص في الواجهة (إدارة أو مرفقات) فيعيد
        /// هنا ManageEmployees كحد أدنى اسمي.
        /// </summary>
        public AppPermission RequiredPermission => Kind switch
        {
            NotificationTargetKind.Employee =>
                AppPermission.ManageEmployees,
            NotificationTargetKind.SiteProject => AppPermission.Create,
            NotificationTargetKind.DocumentExpiry => AppPermission.View,
            NotificationTargetKind.EmployeeDocumentExpiry =>
                AppPermission.ViewEmployeeAttachments,
            _ => AppPermission.ViewFinancialRecords
        };

        /// <summary>
        /// استنتاج الوجهة من إشعار مخزّن: RelatedEntityType/Id
        /// أولًا كما كتبها NotificationService، ثم ActionUrl
        /// القديم احتياطًا. null إن لم يحمل الإشعار ارتباطًا
        /// معروفًا (إشعار عام/تذكير يدوي) فلا زر فتح مضلّل.
        /// </summary>
        /// <summary>
        /// هل يرى الدور هذا التنبيه أصلًا؟ بنفس صلاحية وجهته:
        /// ما لا يملك فتحه لا يظهر له في القائمة ولا الشارة
        /// (تسريب إشعارات). الموظف يكفيه إدارة أو مرفقات.
        /// </summary>
        public bool IsVisibleTo(UserRole? role) =>
            Kind == NotificationTargetKind.Employee
                ? PermissionService.Can(role, AppPermission.ManageEmployees)
                    || PermissionService.Can(
                        role, AppPermission.ViewEmployeeAttachments)
                : PermissionService.Can(role, RequiredPermission);

        public static NotificationTarget? FromStored(Notification notification)
        {
            if (notification == null)
                return null;

            string? type = notification.RelatedEntityType;
            int? id = notification.RelatedEntityId;
            string label = string.IsNullOrWhiteSpace(notification.ActionButtonText)
                ? DefaultLabel(type)
                : notification.ActionButtonText!;

            // مرحلة المشروع وبند سير العمل: RelatedEntityId هو
            // رقم المرحلة/البند لا المشروع/المعاملة، ورقم
            // المشروع/المعاملة في ActionUrl — يُقرأ منه حتى لا
            // يُفتح عنصر آخر برقم المرحلة/البند. إشعار بند قديم
            // برابط WorkflowStepDetails يبقى وجهته لوحة سير
            // العمل كما كان (لا رقم معاملة يحمله).
            if (type == "SiteProjectStage" || type == "WorkflowStep")
            {
                NotificationTarget? fromUrl = FromActionUrl(notification.ActionUrl, label);
                if (fromUrl != null)
                    return fromUrl;
            }

            NotificationTarget? target = (type, id) switch
            {
                ("Client", { } i) => new(NotificationTargetKind.Client, i, label),
                ("LicenseContract", { } i) => new(NotificationTargetKind.LicenseContract, i, label),
                ("SupervisionContract", { } i) => new(NotificationTargetKind.SupervisionContract, i, label),
                ("Contract", { } i) => new(NotificationTargetKind.LegacyContract, i, label),
                ("Employee", { } i) => new(NotificationTargetKind.Employee, i, label),
                ("SiteProject", { } i) => new(NotificationTargetKind.SiteProject, i, label),
                ("SupplierBalance", { } i) => new(NotificationTargetKind.Supplier, i, label),
                ("Supplier", { } i) => new(NotificationTargetKind.Supplier, i, label),
                ("Workflow", { } i) => new(NotificationTargetKind.LicenseWorkflow, i, label),
                ("WorkflowStep", _) => new(NotificationTargetKind.WorkflowDashboard, null, label),
                ("Transaction", _) => new(NotificationTargetKind.Client, null, "فتح حسابات العملاء"),
                ("OwnersAssociation", { } i) => new(NotificationTargetKind.OwnersAssociation, i, label),
                _ => null
            };
            if (target != null)
                return target;

            // عجز الخزينة بلا كيان مرتبط لكن وجهته واضحة من نوعه
            if (notification.Type == NotificationType.TreasuryShortage)
                return new NotificationTarget(
                    NotificationTargetKind.Treasury, null, "فتح الخزينة");

            return FromActionUrl(notification.ActionUrl, label);
        }

        private static string DefaultLabel(string? relatedEntityType) => relatedEntityType switch
        {
            "Client" => "فتح العميل",
            "LicenseContract" or "SupervisionContract" or "Contract" => "فتح العقد",
            "Employee" => "فتح الموظف",
            "SiteProject" or "SiteProjectStage" => "فتح المشروع",
            "SupplierBalance" or "Supplier" => "فتح المورد",
            "Workflow" or "WorkflowStep" => "فتح المعاملة",
            "OwnersAssociation" => "فتح اتحاد الملاك",
            _ => "فتح المرتبط"
        };

        /// <summary>تحليل ActionUrl القديم مثل ClientDetails?id=5.</summary>
        public static NotificationTarget? FromActionUrl(string? actionUrl, string? label = null)
        {
            if (string.IsNullOrWhiteSpace(actionUrl))
                return null;

            string url = actionUrl.Trim();
            int queryIndex = url.IndexOf('?');
            string page = queryIndex >= 0 ? url[..queryIndex] : url;
            int? id = null;
            if (queryIndex >= 0)
            {
                foreach (string pair in url[(queryIndex + 1)..].Split('&'))
                {
                    string[] parts = pair.Split('=', 2);
                    if (parts.Length == 2 &&
                        parts[0].Equals("id", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(parts[1], out int parsed))
                        id = parsed;
                }
            }

            string openLabel = string.IsNullOrWhiteSpace(label) ? "فتح المرتبط" : label!;
            return page switch
            {
                "ClientDetails" when id.HasValue =>
                    new NotificationTarget(NotificationTargetKind.Client, id, openLabel),
                "LicenseContractDetails" when id.HasValue =>
                    new NotificationTarget(NotificationTargetKind.LicenseContract, id, openLabel),
                "SupervisionContractDetails" when id.HasValue =>
                    new NotificationTarget(NotificationTargetKind.SupervisionContract, id, openLabel),
                "ContractDetails" when id.HasValue =>
                    new NotificationTarget(NotificationTargetKind.LegacyContract, id, openLabel),
                "EmployeeDetails" when id.HasValue =>
                    new NotificationTarget(NotificationTargetKind.Employee, id, openLabel),
                "ProjectDetails" when id.HasValue =>
                    new NotificationTarget(NotificationTargetKind.SiteProject, id, openLabel),
                "WorkflowDetails" when id.HasValue =>
                    new NotificationTarget(NotificationTargetKind.LicenseWorkflow, id, openLabel),
                "WorkflowStepDetails" =>
                    new NotificationTarget(NotificationTargetKind.WorkflowDashboard, null, openLabel),
                "TransactionDetails" =>
                    // لا شاشة معاملة بعينها؛ حسابات العملاء هي أقرب
                    // وجهة صادقة بلا ادعاء فتح العنصر نفسه.
                    new NotificationTarget(NotificationTargetKind.Client, null, "فتح حسابات العملاء"),
                _ => null
            };
        }

        /// <summary>
        /// هل هذا الإشعار المخزّن ازدواج لتنبيه حي قائم (بند 17)؟
        /// انتهاء العقد/الترخيص صار تنبيهًا حيًا في SmartAlerts،
        /// فالإشعار المخزّن غير المقروء لنفس العقد يُخفى من
        /// العرض لصالح الحي (الذي يختفي وحده عند التجديد) دون
        /// حذف الصف من القاعدة. المقروء تاريخ يُعرض كما هو.
        /// </summary>
        public static bool IsSupersededByLiveAlert(
            Notification notification, IEnumerable<SmartAlert> liveAlerts)
        {
            if (notification == null || notification.IsRead)
                return false;
            if (notification.Type != NotificationType.ContractExpiring)
                return false;

            NotificationTarget? stored = FromStored(notification);
            if (stored == null || !stored.Id.HasValue)
                return false;

            return liveAlerts.Any(alert =>
                alert.Kind == SmartAlertKind.ContractExpiring &&
                alert.Target != null &&
                alert.Target.Kind == stored.Kind &&
                alert.Target.Id == stored.Id);
        }

        /// <summary>
        /// فصل الإشعارات المعروضة عن المكررة المخفية، مع عدد
        /// المخفي لتصريحه في الواجهة لا إخفائه صامتًا.
        /// </summary>
        public static (List<Notification> Visible, int HiddenDuplicates) HideLiveDuplicates(
            IEnumerable<Notification> notifications, IEnumerable<SmartAlert> liveAlerts)
        {
            var live = liveAlerts as ICollection<SmartAlert> ?? liveAlerts.ToList();
            var visible = new List<Notification>();
            int hidden = 0;
            foreach (Notification notification in notifications)
            {
                if (IsSupersededByLiveAlert(notification, live))
                    hidden++;
                else
                    visible.Add(notification);
            }
            return (visible, hidden);
        }
    }
}
