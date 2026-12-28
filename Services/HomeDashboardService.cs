using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Activities;
using SimpleAccountingAppNew.Services.Plan4.Foundations;
using SimpleAccountingAppNew.Services.Plan4.Reports;
using SimpleAccountingAppNew.Services.SiteManagement;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// عقد التنقل بين محتوى الرئيسية المستضاف (W2) وهيكل Shell (W1):
    /// المفاتيح والبارامترات هنا موحّدة حرفيًا مع سجل W1 القانوني
    /// (client-balances, cashflow-forecast, workflow,
    /// reports-center, workflowId, intent=add/add-payment...)،
    /// والهيكل يترجم RouteRequested إلى
    /// ShellWindow.NavigateRouteAsync بها. الرئيسية لا تفتح نوافذ
    /// بنفسها ولا تبني تنقلًا موازيًا؛ كل انتقال يمر بمسار Shell.
    /// </summary>
    public static class HomeRouteKeys
    {
        public const string Home = "home";
        public const string Treasury = "treasury";
        public const string ClientsSummary = "client-balances";
        public const string CashFlow = "cashflow-forecast";
        public const string LicensesWorkflow = "workflow";
        public const string Notifications = "notifications";
        public const string Clients = "clients";
        public const string ClientAccounts = "client-accounts";
        public const string PurchaseInvoices = "purchase-invoices";
        public const string Sites = "sites";
        public const string Suppliers = "suppliers";
        public const string SupplierPayments = "supplier-payments";
        public const string Contracts = "contracts";
        public const string Reports = "reports-center";
        public const string Todo = "todo";
        public const string GlobalSearch = "global-search";
        public const string Employees = "employees";
        public const string OfficeExpenses = "office-expenses";
        public const string DocumentExpiries = "document-expiries";
        public const string SupplierQuotes = "supplier-quotes";
        public const string OwnersUnion = "owners-union";

        /// <summary>معاملات الربط العميق الموحدة (قيم نصية قابلة للتسلسل).</summary>
        public const string ParamClientId = "clientId";
        public const string ParamProjectId = "projectId";
        public const string ParamWorkflowId = "workflowId";
        public const string ParamContractId = "contractId";
        public const string ParamContractSource = "contractSource";
        public const string ParamSupplierId = "supplierId";
        public const string ParamInvoiceId = "invoiceId";
        public const string ParamEmployeeId = "employeeId";
        public const string ParamExpenseId = "expenseId";
        public const string ParamDocumentId = "documentId";
        public const string ParamQuoteRequestId = "quoteRequestId";
        public const string ParamAssociationId = "associationId";
        public const string ParamIntent = "intent";
    }

    /// <summary>طلب تنقل واحد من الرئيسية: مفتاح وجهة + معاملات.</summary>
    public sealed record HomeRouteRequest(
        string RouteKey,
        IReadOnlyDictionary<string, string>? Parameters = null)
    {
        public string? Parameter(string name) =>
            Parameters != null && Parameters.TryGetValue(name, out var v) ? v : null;
    }

    /// <summary>حالة مؤشر واحد: قيمة حقيقية، أو مقفول بصلاحية، أو خطأ عربي.</summary>
    public enum HomeKpiState { Ready, Locked, Error }

    public sealed record HomeKpi(
        string Key,
        string Title,
        string ValueText,
        string SupportText,
        string RouteKey,
        HomeKpiState State = HomeKpiState.Ready);

    /// <summary>بند «يحتاج انتباهك اليوم» واحد قابل للتنفيذ بزر حقيقي.</summary>
    public sealed record HomeAttentionItem(
        string Title,
        string Detail,
        string ActionLabel,
        HomeRouteRequest Route,
        NotificationPriority Priority,
        DateTime? DueDate);

    /// <summary>نوع صف في جدول «مشروعات وتراخيص قيد التنفيذ».</summary>
    public enum HomeWorkKind { SiteProject, LicenseWorkflow }

    /// <summary>
    /// مدخل خام لصف جدول الرئيسية قبل فلترة الصلاحية والترتيب.
    /// ProgressPercentage null تعني: لا أساس لقاعدة التقدم
    /// القائمة (لا مراحل نهائية للمشروع / لا خطوات نشطة
    /// للترخيص) فيُعرض «—» ولا تُخترع نسبة.
    /// </summary>
    public sealed record HomeWorkInput(
        HomeWorkKind Kind,
        int Id,
        string Title,
        string ClientName,
        string StageOrStatus,
        decimal? ProgressPercentage,
        DateTime LastActivity);

    /// <summary>صف ظاهر في جدول الرئيسية مع وجهة رابطه العميق.</summary>
    public sealed record HomeWorkRow(
        HomeWorkKind Kind,
        int Id,
        string Title,
        string ClientName,
        string StageOrStatus,
        decimal? ProgressPercentage,
        string ProgressText,
        HomeRouteRequest Route);

    /// <summary>رابط «عرض الكل» واحد لنوع عمل واحد.</summary>
    public sealed record HomeWorkViewAll(string Label, HomeRouteRequest Route);

    /// <summary>
    /// جدول «مشروعات وتراخيص قيد التنفيذ»: 4 صفوف ظاهرة كحد
    /// أقصى، العدد الكلي بعد فلترة الصلاحية ومنع التكرار،
    /// ونص فراغ عربي صادق عند غياب الصفوف (null عند وجودها).
    /// </summary>
    public sealed record HomeWorkTable(
        IReadOnlyList<HomeWorkRow> Rows,
        int Total,
        string? EmptyText,
        IReadOnlyList<HomeWorkViewAll> ViewAll);

    /// <summary>
    /// لقطة جسم الرئيسية كما في الصورة المعتمدة: 4 مؤشرات فقط،
    /// انتباه اليوم (العدد الحقيقي + 3 ظاهرة كحد أقصى)، وشارة
    /// إشعارات تساوي البنود القابلة للتنفيذ فعلًا، وجدول
    /// «مشروعات وتراخيص قيد التنفيذ» آخر بلوك (4 صفوف كحد أقصى).
    /// </summary>
    public sealed class HomeDashboardSnapshot
    {
        public DateTime Date { get; init; }
        public IReadOnlyList<HomeKpi> Kpis { get; init; } = Array.Empty<HomeKpi>();
        public IReadOnlyList<HomeAttentionItem> AttentionVisible { get; init; } =
            Array.Empty<HomeAttentionItem>();
        public int AttentionTotal { get; init; }

        /// <summary>
        /// شارة جرس الإشعارات: تنبيهات حية قابلة للتنفيذ (نفس مصدر
        /// «يحتاج انتباهك اليوم» بعد منع التكرار وفلترة الصلاحية)
        /// + إشعارات مخزّنة غير مقروءة ظاهرة فعلًا في صفحة
        /// الإشعارات (GetUnreadCount يستبعد ازدواج انتهاء العقد
        /// المخفي). لا عدّ لصفوف انتهى سببها ولا ازدواج.
        /// </summary>
        public int NotificationBadgeCount { get; init; }

        /// <summary>
        /// لقطة محرك المقاييس الموحد (خطة 4 مهمة 37) التي اشتُقت
        /// منها بطاقات الرئيسية — مركز التقارير يقيّم المحرك نفسه
        /// فيعرض الأرقام والتعريفات ذاتها، لا حسابًا موازيًا.
        /// </summary>
        public MetricSnapshot? Metrics { get; init; }

        /// <summary>
        /// أنشطة اليوم (خطة 4 مهمة 38): أحدث أسطر سجل الأنشطة
        /// النواة مدموجة بسجل التدقيق القائم بلا ازدواج، وعددها
        /// الكلي اليوم. فارغة عند البناء النقي بلا أنشطة ممررة.
        /// </summary>
        public IReadOnlyList<RecordActivityEntry> ActivitiesToday { get; init; } =
            Array.Empty<RecordActivityEntry>();
        public int ActivitiesTodayTotal { get; init; }

        /// <summary>
        /// قائمة اليوم الواحدة من نواة السجل (خطة 4 مهمة
        /// 38): مهام مفتوحة مستحقة وإشعارات/تنبيهات
        /// مفتوحة وأنشطة اليوم في خط واحد مرتب، كل بند
        /// مربوط بسجله — الشاشة التي تمتص شاشات اليوم
        /// المتداخلة بدل أربع قوائم منفصلة.
        /// </summary>
        public IReadOnlyList<RecordKernelItem> KernelToday
            { get; init; } = Array.Empty<RecordKernelItem>();

        /// <summary>جدول المشروعات والتراخيص قيد التنفيذ (مفلتر بالصلاحية).</summary>
        public HomeWorkTable WorkTable { get; init; } =
            new(Array.Empty<HomeWorkRow>(), 0, null,
                Array.Empty<HomeWorkViewAll>());
    }

    /// <summary>
    /// بناء لقطة الرئيسية من مصادر موثوقة قائمة — لا تعريف حسابي
    /// جديد ولا أرقام وهمية:
    ///  - الخزينة والبنوك: كاش+بنك+محفظة من TreasuryBalanceService
    ///    عبر MorningBoardService (نفس «النقد الحر» في افتتاحي
    ///    التدفق النقدي؛ العهد لدى الأفراد خارج الرقم ومذكورة في
    ///    سطر الدعم، والرصيد الرسمي الشامل العهد في شاشة الخزينة).
    ///  - مستحقات العملاء: MorningBoardSnapshot.ClientReceivables
    ///    (أرصدة سالبة بتعريف ملخص الأرصدة، تشمل مرآة أتعاب الإشراف).
    ///  - دفعات مستحقة هذا الأسبوع: بنود CashFlowPlanItems الصادرة
    ///    ذات تاريخ مؤكد من المستخدم (لا مقترح) خلال اليوم..+6،
    ///    يقين مؤكد/متوقع، غير مستبعدة، مع فك التكرار الشهري بنفس
    ///    CashFlowForecastLogic. لا مصدر أقساط مؤرخ آخر في البرنامج؛
    ///    المستحقات غير المؤرخة لا تُخترع لها تواريخ ولا تدخل الرقم،
    ///    وسطر الدعم يصرّح بذلك. المتأخرة المؤرخة تُعدّ منفصلة.
    ///  - تراخيص قيد التنفيذ: طلبات Workflow نوعها «ترخيص» أو لها
    ///    LicenseDetail، غير مؤرشفة، حالتها «نشطة»، إنجازها &lt;100
    ///    (نفس تعريف SmartAlertsService.LoadLicenseWorkflows)،
    ///    وسطر الدعم منها المتوقفة/المنتهية قريبًا من التنبيهات الحية.
    ///  - الانتباه: SmartAlertsService الحي (يختفي بزوال سببه)،
    ///    مرتب بالأولوية ثم الأقرب تاريخًا ثم الأكبر مبلغًا (ترتيب
    ///    الباني القائم)، بعد منع تكرار (نوع+وجهة+عنوان) وفلترة
    ///    صلاحية وجهة كل بند. بلا وجهة صادقة = بلا زر = لا يُعرض.
    ///  - جدول المشروعات والتراخيص: مشروعات مواقع غير مؤرشفة
    ///    حالتها «قيد التنفيذ» أو «متوقفة»، وطلبات ترخيص بنفس
    ///    تعريف مؤشر التراخيص أعلاه. التقدم بقاعدتي البرنامج
    ///    القائمتين فقط: للمشروع نسبة المراحل النهائية الموزونة
    ///    (SiteProjectService.CalculateLeafProgress)، وللترخيص
    ///    ProgressPercentage المخزنة المحسوبة بخطواته الموزونة
    ///    (WorkflowProgressService)؛ بلا مراحل/خطوات = «—».
    ///    الترتيب: الأحدث نشاطًا أولًا، وعند التعادل النوع ثم
    ///    المعرف تصاعديًا (ثابت وقابل للاختبار).
    /// </summary>
    public static class HomeDashboardBuilder
    {
        public const int AttentionVisibleMax = 3;
        public const int DuePaymentsWindowDays = 7;
        public const int WorkRowsVisibleMax = 4;

        public static HomeDashboardSnapshot Build(
            MorningBoardSnapshot board,
            IReadOnlyList<CashFlowPlanItem>? cashFlowItems,
            int licensesInProgress,
            int unreadStoredNotifications,
            UserRole? role,
            DateTime today,
            IReadOnlyList<HomeWorkInput>? workInputs = null,
            IReadOnlyList<RecordActivityEntry>? activitiesToday = null,
            int activitiesTodayTotal = 0,
            FoundationContext? foundation = null,
            IReadOnlyList<RecordKernelItem>? kernelItems = null)
        {
            var day = today.Date;
            // خطة 4 مهام 37/38: البطاقات من لقطة محرك المقاييس
            // الموحد (HomeMetricWiring) لا من حسابات الشاشة؛
            // البوابات ونصوص الدعم نفسها حرفيًا داخل المزوّد.
            var metrics = HomeMetricWiring.Evaluate(
                board, cashFlowItems, licensesInProgress, role,
                day, foundation);
            var kpis = HomeMetricWiring.ToHomeCards(metrics);

            var kernelToday = RecordKernel.TodayQueue(
                kernelItems
                ?? (activitiesToday
                    ?? Array.Empty<RecordActivityEntry>())
                    .Select(RecordKernel.FromActivity)
                    .ToArray(),
                day);
            // مهمة 38 (موجة ثانية): انتباه الرئيسية من نواة
            // اليوم الواحدة نفسها (مهام وإشعارات مفتوحة
            // بروابط عميقة لسجلاتها) مدموجًا بتنبيهات اللوحة
            // الحية بلا ازدواج عنوان/وجهة، وبنفس سقف
            // الصفوف الظاهرة فلا تتغير ميزانية الصورة.
            var attention = BuildKernelAttention(kernelToday, role)
                .Concat(BuildAttention(board.Alerts, role))
                .GroupBy(a => a.Title.Trim() + "|" + a.Route.RouteKey,
                    StringComparer.Ordinal)
                .Select(g => g.First())
                .ToList();
            return new HomeDashboardSnapshot
            {
                Date = day,
                Kpis = kpis,
                Metrics = metrics,
                ActivitiesToday = activitiesToday
                    ?? Array.Empty<RecordActivityEntry>(),
                ActivitiesTodayTotal = activitiesTodayTotal,
                KernelToday = kernelToday,
                AttentionVisible = attention.Take(AttentionVisibleMax).ToList(),
                AttentionTotal = attention.Count,
                NotificationBadgeCount =
                    attention.Count + Math.Max(0, unreadStoredNotifications),
                WorkTable = BuildWorkTable(
                    workInputs ?? Array.Empty<HomeWorkInput>(), role)
            };
        }

        /// <summary>
        /// صلاحية وجهة كل نوع عمل بنفس توزيع سجل Shell المركزي:
        /// المواقع Create (فيصلها الموظف) ومتابعة المعاملات/
        /// التراخيص ViewFinancialRecords (لا يصلها الموظف ولا
        /// المشاهد). الفلترة هنا قبل بناء أي صف، فلا يصل اسم أو
        /// رقم لنوع محجوب إلى اللقطة أصلًا.
        /// </summary>
        public static AppPermission RequiredPermission(HomeWorkKind kind) =>
            kind == HomeWorkKind.SiteProject
                ? AppPermission.Create
                : AppPermission.ViewFinancialRecords;

        /// <summary>
        /// بناء جدول المشروعات والتراخيص: فلترة صلاحية أولًا،
        /// منع تكرار (نوع+معرف) بإبقاء الأحدث نشاطًا، ترتيب
        /// الأحدث نشاطًا ثم النوع ثم المعرف، و4 صفوف ظاهرة كحد
        /// أقصى. «عرض الكل» رابط واحد إن ظهر نوع واحد، ورابطان
        /// موسومان إن ظهر النوعان (لا وجهة مجمعة في السجل).
        /// نقية للاختبار.
        /// </summary>
        public static HomeWorkTable BuildWorkTable(
            IEnumerable<HomeWorkInput> inputs, UserRole? role)
        {
            bool canSites = PermissionService.Can(
                role, RequiredPermission(HomeWorkKind.SiteProject));
            bool canLicenses = PermissionService.Can(
                role, RequiredPermission(HomeWorkKind.LicenseWorkflow));

            var permitted = inputs
                .Where(i => PermissionService.Can(
                    role, RequiredPermission(i.Kind)))
                .GroupBy(i => (i.Kind, i.Id))
                .Select(g => g
                    .OrderByDescending(i => i.LastActivity)
                    .First())
                .OrderByDescending(i => i.LastActivity)
                .ThenBy(i => i.Kind)
                .ThenBy(i => i.Id)
                .ToList();

            var rows = permitted.Take(WorkRowsVisibleMax)
                .Select(ToWorkRow).ToList();

            string? emptyText = rows.Count > 0 ? null
                : !canSites && !canLicenses
                    ? "لا صلاحية لعرض المشروعات والتراخيص بدورك الحالي."
                    : "لا مشروعات أو تراخيص قيد التنفيذ حاليًا ضمن صلاحياتك.";

            var kindsPresent = permitted.Select(i => i.Kind)
                .Distinct().ToList();
            var viewAll = kindsPresent.Select(kind => new HomeWorkViewAll(
                kindsPresent.Count == 1
                    ? "عرض الكل ‹"
                    : kind == HomeWorkKind.SiteProject
                        ? "كل المشروعات ‹" : "كل التراخيص ‹",
                new HomeRouteRequest(kind == HomeWorkKind.SiteProject
                    ? HomeRouteKeys.Sites
                    : HomeRouteKeys.LicensesWorkflow))).ToList();

            return new HomeWorkTable(
                rows, permitted.Count, emptyText, viewAll);
        }

        private static HomeWorkRow ToWorkRow(HomeWorkInput input)
        {
            decimal? progress = input.ProgressPercentage.HasValue
                ? Math.Clamp(input.ProgressPercentage.Value, 0m, 100m)
                : null;
            string progressText = progress.HasValue
                ? progress.Value.ToString("0", CultureInfo.InvariantCulture)
                    + "٪"
                : "—";
            string id = input.Id.ToString(CultureInfo.InvariantCulture);
            var route = input.Kind == HomeWorkKind.SiteProject
                ? new HomeRouteRequest(HomeRouteKeys.Sites,
                    new Dictionary<string, string>
                        { [HomeRouteKeys.ParamProjectId] = id })
                : new HomeRouteRequest(HomeRouteKeys.LicensesWorkflow,
                    new Dictionary<string, string>
                        { [HomeRouteKeys.ParamWorkflowId] = id });
            return new HomeWorkRow(
                input.Kind, input.Id,
                string.IsNullOrWhiteSpace(input.Title) ? "—" : input.Title,
                string.IsNullOrWhiteSpace(input.ClientName)
                    ? "—" : input.ClientName,
                string.IsNullOrWhiteSpace(input.StageOrStatus)
                    ? "—" : input.StageOrStatus,
                progress, progressText, route);
        }

        /// <summary>
        /// دفعات صادرة مؤكدة التاريخ داخل [اليوم، اليوم+6] وعددها،
        /// والمتأخرة المؤرخة قبل اليوم منفصلة. نقية للاختبار.
        /// </summary>
        public static (decimal Total, int Count, int OverdueCount) DuePayments(
            IEnumerable<CashFlowPlanItem> items, DateTime today)
        {
            var day = today.Date;
            var end = day.AddDays(DuePaymentsWindowDays - 1);
            decimal total = 0;
            int count = 0, overdue = 0;
            foreach (var item in items)
            {
                if (item.IsExcluded
                    || item.Direction != CashFlowDirection.Outflow
                    || item.Certainty == CashFlowCertainty.Possible
                    || item.ExpectedDate == null
                    || item.IsSuggestedDate)
                    continue;
                var first = item.ExpectedDate.Value.Date;
                if (first < day && item.RecurrenceMonths is not > 0)
                {
                    overdue++;
                    continue;
                }
                foreach (var _ in CashFlowForecastLogic.ExpandDates(
                             first, item.RecurrenceMonths, day, end))
                {
                    total += item.Amount;
                    count++;
                }
            }
            return (total, count, overdue);
        }

        /// <summary>
        /// بنود الانتباه القابلة للتنفيذ فقط: لها وجهة، ودور
        /// المستخدم يملك صلاحية وجهتها، بلا تكرار. الترتيب ترتيب
        /// SmartAlertsBuilder القائم (أولوية/تاريخ/مبلغ) محفوظ.
        /// </summary>
        public static IReadOnlyList<HomeAttentionItem> BuildAttention(
            IEnumerable<SmartAlert> alerts, UserRole? role)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<HomeAttentionItem>();
            foreach (var alert in alerts)
            {
                if (alert.Target == null)
                    continue;
                if (!PermissionService.Can(role, alert.Target.RequiredPermission))
                    continue;
                string dedupeKey =
                    $"{alert.Kind}|{alert.Target.Kind}|{alert.Target.Id}|{alert.Title}";
                if (!seen.Add(dedupeKey))
                    continue;
                result.Add(new HomeAttentionItem(
                    alert.Title,
                    alert.Detail,
                    alert.OpenLabel,
                    RouteFor(alert.Target),
                    alert.Priority,
                    alert.DueDate));
            }
            return result;
        }

        /// <summary>
        /// بنود انتباه من نواة اليوم الواحدة (مهمة 38):
        /// مهام وإشعارات مفتوحة فقط (النشاط تاريخ لا
        /// انتباه)، كل بند برابطه العميق لسجله بعينه،
        /// ومفلتر بصلاحية وجهته في سجل Shell فلا يظهر
        /// عنوان سجل لا يملك الدور فتحه. ترتيب قائمة
        /// اليوم نفسه محفوظ.
        /// </summary>
        public static IReadOnlyList<HomeAttentionItem>
            BuildKernelAttention(
                IEnumerable<RecordKernelItem> kernelToday,
                UserRole? role)
        {
            var result = new List<HomeAttentionItem>();
            foreach (var item in kernelToday)
            {
                if (!item.IsOpen
                    || item.Kind == RecordKernelKind.Activity)
                    continue;
                var link = RecordKernelDeepLink.For(item);
                if (!ShellRouteRegistry.CanAccess(
                        role, link.RouteKey))
                    continue;
                result.Add(new HomeAttentionItem(
                    item.Title,
                    item.KindText
                        + (string.IsNullOrWhiteSpace(item.Detail)
                            ? string.Empty
                            : " — " + item.Detail),
                    item.Kind == RecordKernelKind.Task
                        ? "فتح المهمة"
                        : "فتح الإشعار",
                    new HomeRouteRequest(
                        link.RouteKey,
                        link.Parameters.IsEmpty
                            ? null
                            : new Dictionary<string, string>(
                                link.Parameters.Values)),
                    item.Priority switch
                    {
                        >= 3 => NotificationPriority.Critical,
                        2 => NotificationPriority.High,
                        1 => NotificationPriority.Medium,
                        _ => NotificationPriority.Low
                    },
                    item.DueAt));
            }
            return result;
        }

        /// <summary>ترجمة وجهة تنبيه إلى مفتاح وجهة Shell + معاملات.</summary>
        public static HomeRouteRequest RouteFor(NotificationTarget target)
        {
            string? id = target.Id?.ToString(CultureInfo.InvariantCulture);
            Dictionary<string, string>? Param(string name) =>
                id == null ? null : new Dictionary<string, string> { [name] = id };
            return target.Kind switch
            {
                NotificationTargetKind.Client => new(
                    HomeRouteKeys.ClientAccounts, Param(HomeRouteKeys.ParamClientId)),
                NotificationTargetKind.LicenseWorkflow => new(
                    HomeRouteKeys.LicensesWorkflow,
                    Param(HomeRouteKeys.ParamWorkflowId)),
                NotificationTargetKind.SiteProject => new(
                    HomeRouteKeys.Sites, Param(HomeRouteKeys.ParamProjectId)),
                NotificationTargetKind.Supplier => new(
                    HomeRouteKeys.Suppliers, Param(HomeRouteKeys.ParamSupplierId)),
                NotificationTargetKind.Employee => new(
                    HomeRouteKeys.Treasury, Param(HomeRouteKeys.ParamEmployeeId)),
                NotificationTargetKind.Treasury => new(HomeRouteKeys.Treasury),
                NotificationTargetKind.DocumentExpiry => new(
                    HomeRouteKeys.DocumentExpiries,
                    Param(HomeRouteKeys.ParamDocumentId)),
                NotificationTargetKind.EmployeeDocumentExpiry => new(
                    HomeRouteKeys.DocumentExpiries,
                    Param(HomeRouteKeys.ParamDocumentId)),
                NotificationTargetKind.SupplierQuoteRequest => new(
                    HomeRouteKeys.SupplierQuotes,
                    Param(HomeRouteKeys.ParamQuoteRequestId)),
                NotificationTargetKind.WorkflowDashboard => new(
                    HomeRouteKeys.LicensesWorkflow),
                NotificationTargetKind.OwnersAssociation => new(
                    HomeRouteKeys.OwnersUnion,
                    Param(HomeRouteKeys.ParamAssociationId)),
                _ => new(HomeRouteKeys.Contracts, Param(HomeRouteKeys.ParamContractId))
            };
        }
    }

    /// <summary>
    /// مطابقة صلاحية العرض/النقر في الرئيسية لصلاحية الوجهة في
    /// سجل Shell المركزي (W1) قراءةً فقط — لا قائمة صلاحيات
    /// موازية هنا. المؤشرات بوابتها داخل الباني أعلاه بنفس
    /// صلاحية وجهتها (خزينة ViewFinancialRecords، أرصدة
    /// ViewReports، تدفق ViewReports+ViewFinancialRecords،
    /// تراخيص ViewFinancialRecords) واختبار يثبت التطابق لكل
    /// دور. الإجراءات المثبتة صلاحية كتالوجها (Create لإجراءات
    /// الإضافة) لا تكفي وحدها: إضافة عميل/تسجيل دفعة/فاتورة
    /// شراء/دفع لمورد وجهاتها ViewFinancialRecords في السجل،
    /// فالموظف (Create بلا ViewFinancialRecords) كان يراها
    /// وينقر فيُرفض. الفلترة هنا تفرض الشرطين معًا: صلاحية
    /// الإجراء وصلاحية وجهته.
    /// </summary>
    public static class HomeRouteAccess
    {
        /// <summary>هل للدور فتح وجهة Shell هذه؟ (سجل W1 وحده).</summary>
        public static bool CanOpen(UserRole? role, string routeKey) =>
            ShellRouteRegistry.CanAccess(role, routeKey);

        /// <summary>
        /// إجراءات مثبتة قابلة للعرض والنقر فعلًا: صلاحية
        /// الكتالوج وصلاحية الوجهة معًا، بالترتيب نفسه.
        /// </summary>
        public static IReadOnlyList<HomeAction> FilterPinned(
            IEnumerable<HomeAction> actions, UserRole? role) =>
            actions
                .Where(a => PermissionService.Can(role, a.Permission)
                            && CanOpen(role, a.RouteKey))
                .ToList();
    }

    /// <summary>
    /// ميزانية ارتفاع الرئيسية عند نافذة 1429×804 (DIP) في
    /// الحالة الممتلئة: تحية + 4 مؤشرات + 3 انتباه + 4 مثبتة +
    /// جدول 4 صفوف، بلا سكرول وبلا قصّ.
    ///
    /// المتاح = ارتفاع النافذة − كروم النافذة غير العميل
    /// (عنوان وحدود، افتراض متحفظ 40) − شريط قوائم Shell
    /// (حشو القائمة 8 + حشو العنصر 16 + سطر خط 15 ≈ 20)
    /// − ترويسة Shell (حشو 20 + حد 1 + أزرار 38)
    /// = 804 − 40 − 44 − 59 = 661.
    ///
    /// البلوكات (ارتفاعات ثابتة للصفوف/البطاقات في XAML
    /// والكود من هذه الثوابت نفسها، ونصوص بسطر واحد مقصوص
    /// بعلامة حذف وتلميح كامل فلا التفاف يفاجئ الميزانية):
    /// هوامش الصفحة 20 + تحية 60 + مؤشرات 92 + انتباه 193
    /// + عنوان مثبتة 25 + بطاقات مثبتة 74 + جدول 183 = 647
    /// ≤ 661 بهامش أمان 14 حتى بافتراض الكروم المتحفظ.
    /// قبل إعادة التوزيع كان المجموع بنفس طريقة الحساب
    /// ≈729 بسطور مفردة و≈795 عند التفاف سطر الدعم/التفصيل
    /// لسطرين، أي عجز 68–134 عن المتاح.
    ///
    /// حالتا التحميل/الخطأ ولوحة تعديل التثبيت خارج الحالة
    /// الممتلئة: مؤشر التحميل داخل صف التحية فلا يضيف
    /// ارتفاعًا، ولوحة التعديل/الخطأ قد تفعّل السكرول
    /// مؤقتًا أثناء وجودها فقط.
    /// </summary>
    public static class HomeLayoutBudget
    {
        public const double WindowHeight = 804;
        public const double NonClientChrome = 40;
        public const double ShellTopMenu = 44;
        public const double ShellHeader = 59;

        /// <summary>الارتفاع المتاح لمحتوى الرئيسية داخل Shell.</summary>
        public const double AvailableContentHeight =
            WindowHeight - NonClientChrome - ShellTopMenu - ShellHeader;

        public const double PageVerticalMargins = 20;
        public const double GreetingBlock = 60;
        public const double KpiCellHeight = 76;
        public const double KpiBlock = 92;
        public const double AttentionRowHeight = 50;
        public const double AttentionBlock = 193;
        public const double PinnedHeaderBlock = 25;
        public const double PinnedCardHeight = 74;
        public const double WorkRowHeight = 30;
        public const double WorkTableBlock = 183;

        /// <summary>مجموع البلوكات في الحالة الممتلئة.</summary>
        public const double FullStateTotal =
            PageVerticalMargins + GreetingBlock + KpiBlock
            + AttentionBlock + PinnedHeaderBlock + PinnedCardHeight
            + WorkTableBlock;
    }

    /// <summary>
    /// تحميل لقطة الرئيسية خارج خيط الواجهة مع إلغاء. قراءة فقط.
    /// كل مصدر يُقرأ مرة واحدة في اللقطة؛ التحديث عند التفعيل
    /// مسؤولية المحتوى المستضاف (لا تحميل ثقيل متكرر بلا سبب).
    /// </summary>
    public static class HomeDashboardService
    {
        public static async Task<HomeDashboardSnapshot> LoadAsync(
            UserRole? role, DateTime today, CancellationToken cancellationToken)
        {
            return await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var context = new AppDbContext();
                var board = MorningBoardService.Load(context, today);
                cancellationToken.ThrowIfCancellationRequested();

                IReadOnlyList<CashFlowPlanItem>? cashFlowItems = null;
                if (CashFlowForecastService.CanView(role))
                {
                    // LoadItems يفرض بوابة الدور الحالي في الخدمة؛
                    // الدور هنا هو دور الجلسة نفسه في مسار الواجهة.
                    try { cashFlowItems = CashFlowForecastService.LoadItems(context); }
                    catch (PermissionDeniedException) { cashFlowItems = null; }
                }
                cancellationToken.ThrowIfCancellationRequested();

                // جدول المشروعات والتراخيص: لا يُستعلم أصلًا عن
                // نوع لا يملك الدور صلاحية وجهته، فلا تصل أسماؤه
                // إلى الذاكرة ولا إلى اللقطة (فلترة قبل البناء).
                var workInputs = new List<HomeWorkInput>();
                int licensesInProgress = 0;
                if (PermissionService.Can(role,
                        HomeDashboardBuilder.RequiredPermission(
                            HomeWorkKind.LicenseWorkflow)))
                {
                    var workflows = context.Workflows
                        .AsNoTracking()
                        .Include(w => w.Client)
                        .Include(w => w.WorkflowType)
                        .Include(w => w.LicenseDetail)
                        .Include(w => w.Stages)
                        .ThenInclude(s => s.Steps)
                        .Where(w => !w.IsArchived && w.Status == "نشطة"
                                    && w.ProgressPercentage < 100m)
                        .ToList()
                        .Where(w => w.WorkflowType?.Name == "ترخيص"
                                    || w.LicenseDetail != null)
                        .ToList();
                    licensesInProgress = workflows.Count;
                    workInputs.AddRange(LicenseWorkInputs(context, workflows));
                }
                cancellationToken.ThrowIfCancellationRequested();

                if (PermissionService.Can(role,
                        HomeDashboardBuilder.RequiredPermission(
                            HomeWorkKind.SiteProject)))
                {
                    var projects = context.SiteProjects
                        .AsNoTracking()
                        .Include(p => p.Client)
                        .Include(p => p.Stages)
                        .Where(p => !p.IsArchived
                                    && (p.Status == "قيد التنفيذ"
                                        || p.Status == "متوقفة"))
                        .ToList();
                    workInputs.AddRange(projects.Select(p =>
                    {
                        var stages = p.Stages.ToList();
                        var leaves = SiteProjectService.LeafStages(stages);
                        var current = leaves
                            .Where(s => s.Status == "قيد التنفيذ")
                            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                            .FirstOrDefault();
                        return new HomeWorkInput(
                            HomeWorkKind.SiteProject, p.Id,
                            string.IsNullOrWhiteSpace(p.ProjectName)
                                ? p.ProjectCode : p.ProjectName,
                            p.Client?.OwnerName ?? string.Empty,
                            current?.StageName ?? p.Status,
                            leaves.Count > 0
                                ? SiteProjectService
                                    .CalculateLeafProgress(stages)
                                : null,
                            p.UpdatedAt ?? p.CreatedAt);
                    }));
                }
                cancellationToken.ThrowIfCancellationRequested();

                int unread = new NotificationService(context).GetUnreadCount();
                cancellationToken.ThrowIfCancellationRequested();

                // خطة 4 مهمة 38: أنشطة اليوم من سجل التدقيق القائم
                // (AuditEntries) محوّلة لأسطر نواة بمعرّفات حتمية —
                // بلا هجرة تاريخية وبلا ازدواج. حدود اليوم المحلي
                // تُحوَّل UTC صراحة فلا افتراض توقيت داخل الدمج.
                // أنشطة التدقيق حساسة: لا تُقرأ أصلًا إلا لمن يرى
                // السجلات المالية، فلا تصل أسماء/ملخصات لمحجوب.
                var activitiesToday =
                    new List<RecordActivityEntry>();
                int activitiesTodayTotal = 0;
                if (PermissionService.Can(role,
                        AppPermission.ViewFinancialRecords))
                {
                    var dayStartUtc = DateTime.SpecifyKind(
                        today.Date, DateTimeKind.Local).ToUniversalTime();
                    var dayEndUtc = dayStartUtc.AddDays(1);
                    var auditToday = context.AuditEntries.AsNoTracking()
                        .Where(a => a.OccurredAtUtc >= dayStartUtc
                            && a.OccurredAtUtc < dayEndUtc)
                        .OrderByDescending(a => a.OccurredAtUtc)
                        .Take(500)
                        .ToList();
                    activitiesTodayTotal = context.AuditEntries
                        .AsNoTracking()
                        .Count(a => a.OccurredAtUtc >= dayStartUtc
                            && a.OccurredAtUtc < dayEndUtc);
                    activitiesToday = RecordActivityTimeline.Merge(
                        Array.Empty<RecordActivityEntry>(),
                        auditToday.Select(
                            RecordActivityTimeline.FromAuditEntry),
                        TodayBoard.ActivitiesVisibleMax).ToList();
                }
                cancellationToken.ThrowIfCancellationRequested();

                // خطة 4 مهمة 38: نواة اليوم من مصادرها
                // القائمة وحدها — مهام مفتوحة مستحقة اليوم
                // أو قبله، إشعارات مخزّنة غير مقروءة يراها
                // الدور، تنبيهات حية وجهتها مرئية للدور،
                // وأنشطة اليوم أعلاه. تذكير مهمة حاضرها لا
                // يتكرر بندًا ثانيًا (RecordKernel.Merge).
                var kernelItems = new List<RecordKernelItem>();
                var storedNotifications = new List<Notification>();
                if (PermissionService.Can(role, AppPermission.View))
                {
                    var dueBeforeTomorrow = today.Date.AddDays(1);
                    kernelItems.AddRange(context.TodoItems
                        .AsNoTracking()
                        .Where(t => !t.IsCompleted
                            && t.DueDate < dueBeforeTomorrow)
                        .OrderBy(t => t.DueDate)
                        .ThenByDescending(t => t.Priority)
                        .Take(100)
                        .ToList()
                        .Select(RecordKernel.FromTodo));
                    storedNotifications = new NotificationService(
                            context)
                        .GetRecentForRole(role, 50)
                        .Where(n => !n.IsRead)
                        .ToList();
                    kernelItems.AddRange(storedNotifications
                        .Select(RecordKernel.FromNotification));
                }
                kernelItems.AddRange(board.Alerts
                    .Where(a => a.Target != null
                        && a.Target.IsVisibleTo(role))
                    .Select(RecordKernel.FromSmartAlert));
                kernelItems.AddRange(activitiesToday
                    .Select(RecordKernel.FromActivity));
                var mergedKernel = RecordKernel.Merge(
                    kernelItems, storedNotifications);
                cancellationToken.ThrowIfCancellationRequested();

                return HomeDashboardBuilder.Build(
                    board, cashFlowItems, licensesInProgress, unread,
                    role, today, workInputs,
                    activitiesToday, activitiesTodayTotal,
                    kernelItems: mergedKernel);
            }, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// مداخل صفوف التراخيص: المرحلة هي الخطوة الحالية
        /// المشتقة بقاعدة البرنامج القائمة (وإلا الحالة)،
        /// والتقدم المخزن المحسوب بالخطوات الموزونة إن وُجدت
        /// خطوات نشطة وإلا null فيظهر «—»، وآخر نشاط أحدث
        /// إنشاء/سجل/حركة كما في تنبيهات التراخيص القائمة.
        /// </summary>
        private static IEnumerable<HomeWorkInput> LicenseWorkInputs(
            AppDbContext context,
            IReadOnlyList<Models.Workflow.Workflow> workflows)
        {
            if (workflows.Count == 0)
                return Array.Empty<HomeWorkInput>();
            var ids = workflows.Select(w => w.Id).ToList();
            var lastHistory = context.WorkflowHistory.AsNoTracking()
                .Where(h => ids.Contains(h.WorkflowId))
                .GroupBy(h => h.WorkflowId)
                .Select(g => new { WorkflowId = g.Key, Last = g.Max(h => h.CreatedAt) })
                .ToList().ToDictionary(x => x.WorkflowId, x => x.Last);
            var lastMovement = context.WorkflowMovements.AsNoTracking()
                .Where(m => ids.Contains(m.WorkflowId))
                .GroupBy(m => m.WorkflowId)
                .Select(g => new { WorkflowId = g.Key, Last = g.Max(m => m.OccurredAt) })
                .ToList().ToDictionary(x => x.WorkflowId, x => x.Last);

            return workflows.Select(w =>
            {
                var currentStep = WorkflowCurrentStepLogic.DeriveCurrentStep(w);
                bool hasActiveSteps = w.Stages
                    .SelectMany(s => s.Steps)
                    .Any(s => !s.IsCancelled && s.Status != "متخطاة");
                var last = w.CreatedAt;
                if (lastHistory.TryGetValue(w.Id, out var h) && h > last)
                    last = h;
                if (lastMovement.TryGetValue(w.Id, out var m) && m > last)
                    last = m;
                return new HomeWorkInput(
                    HomeWorkKind.LicenseWorkflow, w.Id, w.Title,
                    w.Client?.OwnerName ?? string.Empty,
                    currentStep?.Name ?? w.Status,
                    hasActiveSteps ? w.ProgressPercentage : null,
                    last);
            }).ToList();
        }
    }
}
