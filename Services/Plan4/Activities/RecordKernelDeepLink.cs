using System.Globalization;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Services.Plan4.Activities
{
    /// <summary>
    /// شاشة من شاشات «اليوم» الأربع بعد دمجها في النواة
    /// الواحدة (خطة 4 مهمة 38، موجة ثانية): الشاشة لم تعد
    /// مصدر بيانات مستقلًا بل مرشحًا معلنًا على بنود
    /// RecordKernel نفسها — الرئيسية قائمة اليوم كلها،
    /// لوحة المعلومات قائمة اليوم مع مؤشراتها، المهام
    /// بنود المهام المفتوحة، الإشعارات بنود الإشعارات
    /// المفتوحة. الشاشات تبقى بمساراتها وشريطها كما في
    /// الصورة المعتمدة؛ الدمج في النواة والرابط العميق
    /// لا في حذف شاشة يراها الباشمهندس.
    /// </summary>
    public sealed record TodayScreenDefinition(
        string Key,
        string Title,
        string RouteKey,
        RecordKernelKind? OnlyKind);

    public static class TodayScreens
    {
        public const string HomeKey = "home";
        public const string DashboardKey = "dashboard";
        public const string TodoKey = "todo";
        public const string NotificationsKey = "notifications";

        /// <summary>شاشات اليوم الأربع بترتيبها في الشريط/الرئيسية.</summary>
        public static IReadOnlyList<TodayScreenDefinition> All { get; } =
            new[]
            {
                new TodayScreenDefinition(HomeKey, "الرئيسية",
                    ShellRoutes.Home, OnlyKind: null),
                new TodayScreenDefinition(DashboardKey,
                    "لوحة المعلومات", ShellRoutes.Dashboard,
                    OnlyKind: null),
                new TodayScreenDefinition(TodoKey, "قائمة المهام",
                    ShellRoutes.Todo, RecordKernelKind.Task),
                new TodayScreenDefinition(NotificationsKey,
                    "الإشعارات", ShellRoutes.Notifications,
                    RecordKernelKind.Notification)
            };

        public static TodayScreenDefinition? Find(string? key) =>
            key is null
                ? null
                : All.FirstOrDefault(s => string.Equals(
                    s.Key, key, StringComparison.Ordinal));

        /// <summary>
        /// بنود شاشة يوم من النواة الواحدة: قائمة اليوم
        /// مرتبة بقاعدة RecordKernel.TodayQueue نفسها،
        /// مقصورة على نوع الشاشة إن كان لها نوع. نفس
        /// البند يظهر بنفس المعرّف والترتيب في كل شاشة
        /// تعرضه — لا نسخ ولا ترتيب موازٍ لكل شاشة.
        /// </summary>
        public static IReadOnlyList<RecordKernelItem> ItemsFor(
            string screenKey, IEnumerable<RecordKernelItem> items,
            DateTime today, int limit = 50)
        {
            var screen = Find(screenKey)
                ?? throw new ArgumentException(
                    "شاشة يوم غير معروفة: " + screenKey,
                    nameof(screenKey));
            var queue = RecordKernel.TodayQueue(items, today, limit);
            return screen.OnlyKind is { } kind
                ? queue.Where(i => i.Kind == kind).ToArray()
                : queue;
        }
    }

    /// <summary>
    /// رابط عميق لبند نواة: وجهة Shell ومعاملاتها حتى
    /// يفتح البند سجله بعينه لا قائمة عامة. مهمة تفتح
    /// قائمة المهام على تاريخها ومهمتها، وإشعار/تنبيه
    /// يفتح وجهة سجله بنفس خريطة وجهات الإشعارات
    /// القائمة، ونشاط يفتح سجله. ما لا وجهة صادقة له
    /// يفتح شاشة نوعه بمعرفه — لا وجهة مخترعة.
    /// </summary>
    public sealed record RecordKernelDeepLink(
        string RouteKey, NavigationParameters Parameters)
    {
        public static RecordKernelDeepLink For(RecordKernelItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            return item.Kind switch
            {
                RecordKernelKind.Task => ForTask(item),
                RecordKernelKind.Notification =>
                    ForRecord(item) ?? ForNotification(item),
                _ => ForRecord(item)
                    ?? new RecordKernelDeepLink(
                        ShellRoutes.Home, NavigationParameters.Empty)
            };
        }

        private static RecordKernelDeepLink ForTask(
            RecordKernelItem item)
        {
            var parameters = NavigationParameters.Empty;
            if (TrySourceId(item.Id, "task:", out int taskId))
                parameters = parameters.With(
                    ShellParameterKeys.TodoId,
                    taskId.ToString(CultureInfo.InvariantCulture));
            if (item.DueAt is { } due)
                parameters = parameters.With("date",
                    due.Date.ToString("yyyy-MM-dd",
                        CultureInfo.InvariantCulture));
            return new RecordKernelDeepLink(
                ShellRoutes.Todo, parameters);
        }

        private static RecordKernelDeepLink ForNotification(
            RecordKernelItem item)
        {
            var parameters = NavigationParameters.Empty;
            if (TrySourceId(item.Id, "notification:", out int id))
                parameters = parameters.With(
                    ShellParameterKeys.NotificationId,
                    id.ToString(CultureInfo.InvariantCulture));
            return new RecordKernelDeepLink(
                ShellRoutes.Notifications, parameters);
        }

        /// <summary>
        /// وجهة سجل البند بنفس توزيع وجهات الإشعارات في
        /// الـShell (عميل لحساباته، مشروع لتفاصيله، عقد
        /// لعقوده بمصدره...)؛ نوع غير معروف يعيد null
        /// فيقع البند لشاشة نوعه بلا ادعاء فتح سجل.
        /// </summary>
        private static RecordKernelDeepLink? ForRecord(
            RecordKernelItem item)
        {
            if (item.Record is not { } record
                || !int.TryParse(record.EntityKey,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int id))
                return null;
            return record.EntityType switch
            {
                "Client" => Link(ShellRoutes.ClientAccounts,
                    ShellParameterKeys.ClientId, id),
                "SiteProject" => Link(ShellRoutes.SiteProject,
                    ShellParameterKeys.ProjectId, id),
                "LicenseContract" => Contract(id, "License"),
                "SupervisionContract" =>
                    Contract(id, "Supervision"),
                "Employee" or "EmployeeDocumentExpiry" => Link(
                    ShellRoutes.Employees,
                    ShellParameterKeys.EmployeeId, id),
                "Supplier" or "SupplierBalance" => Link(
                    ShellRoutes.Suppliers,
                    ShellParameterKeys.SupplierId, id),
                "LicenseWorkflow" or "Workflow" => Link(
                    ShellRoutes.WorkflowDetails,
                    ShellParameterKeys.WorkflowId, id),
                "DocumentExpiry" => Link(
                    ShellRoutes.DocumentExpiries,
                    ShellParameterKeys.DocumentId, id),
                "SupplierQuoteRequest" => Link(
                    ShellRoutes.SupplierQuotes,
                    ShellParameterKeys.QuoteRequestId, id),
                "OwnersAssociation" => Link(
                    ShellRoutes.OwnersUnion,
                    ShellParameterKeys.AssociationId, id),
                _ => null
            };
        }

        private static RecordKernelDeepLink Link(
            string routeKey, string parameterKey, int id) =>
            new(routeKey,
                NavigationParameters.Of(parameterKey, id));

        private static RecordKernelDeepLink Contract(
            int id, string source) =>
            new(ShellRoutes.Contracts,
                NavigationParameters.Of(
                        ShellParameterKeys.ContractId, id)
                    .With(ShellParameterKeys.ContractSource, source));

        private static bool TrySourceId(
            string itemId, string prefix, out int id)
        {
            id = 0;
            return itemId.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(itemId[prefix.Length..],
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out id);
        }
    }
}
