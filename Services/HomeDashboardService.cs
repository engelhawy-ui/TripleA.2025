using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// عقد التنقل بين محتوى الرئيسية المستضاف (W2) وهيكل Shell (W1):
    /// المفاتيح والبارامترات هنا موحّدة حرفيًا مع سجل W1 القانوني
    /// (client-balances, cashflow-forecast, workflow,
    /// reports-center, workflowId, intent=add/add-payment...)،
    /// والهيكل يترجم RouteRequested إلى
    /// ShellWindow.NavigateRouteAsync بها. الرئيسية لا تفتح نوافذ
    /// بنفسها ولا تبني تنقلًا موازيًا؛ حتى يدمج W1، الغلاف
    /// الكلاسيكي وحده يقدّم ترجمة احتياطية (HomePage.OpenHomeRoute).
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

    /// <summary>
    /// لقطة جسم الرئيسية كما في الصورة المعتمدة: 4 مؤشرات فقط،
    /// انتباه اليوم (العدد الحقيقي + 3 ظاهرة كحد أقصى)، وشارة
    /// إشعارات تساوي البنود القابلة للتنفيذ فعلًا.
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
    /// </summary>
    public static class HomeDashboardBuilder
    {
        public const int AttentionVisibleMax = 3;
        public const int DuePaymentsWindowDays = 7;

        public static HomeDashboardSnapshot Build(
            MorningBoardSnapshot board,
            IReadOnlyList<CashFlowPlanItem>? cashFlowItems,
            int licensesInProgress,
            int unreadStoredNotifications,
            UserRole? role,
            DateTime today)
        {
            var day = today.Date;
            var kpis = new List<HomeKpi>
            {
                TreasuryKpi(board, role),
                ReceivablesKpi(board, role),
                DuePaymentsKpi(cashFlowItems, role, day),
                LicensesKpi(board, licensesInProgress, role)
            };

            var attention = BuildAttention(board.Alerts, role);
            return new HomeDashboardSnapshot
            {
                Date = day,
                Kpis = kpis,
                AttentionVisible = attention.Take(AttentionVisibleMax).ToList(),
                AttentionTotal = attention.Count,
                NotificationBadgeCount =
                    attention.Count + Math.Max(0, unreadStoredNotifications)
            };
        }

        private static string Money(decimal v) =>
            v.ToString("N0", CultureInfo.InvariantCulture) + " ج.م";

        private static HomeKpi Locked(string key, string title, string route) =>
            new(key, title, "—", "لا صلاحية لعرض هذا المؤشر بدورك الحالي",
                route, HomeKpiState.Locked);

        private static HomeKpi TreasuryKpi(MorningBoardSnapshot board, UserRole? role)
        {
            if (!PermissionService.Can(role, AppPermission.ViewReports))
                return Locked("treasury", "الخزينة والبنوك", HomeRouteKeys.Treasury);
            var t = board.Treasury;
            decimal available = t.Cash + t.Bank + t.Wallet;
            string support = t.Custody != 0
                ? $"متاح الآن — عهد لدى الأفراد {Money(t.Custody)} خارج الرقم"
                : "متاح الآن (كاش + بنك + محفظة)";
            return new HomeKpi("treasury", "الخزينة والبنوك",
                Money(available), support, HomeRouteKeys.Treasury);
        }

        private static HomeKpi ReceivablesKpi(MorningBoardSnapshot board, UserRole? role)
        {
            if (!PermissionService.Can(role, AppPermission.ViewReports))
                return Locked("receivables", "مستحقات العملاء", HomeRouteKeys.ClientsSummary);
            string support = board.ClientReceivablesCount > 0
                ? $"على {board.ClientReceivablesCount} عميل"
                : "لا مستحقات على العملاء حاليًا";
            return new HomeKpi("receivables", "مستحقات العملاء",
                Money(board.ClientReceivablesTotal), support,
                HomeRouteKeys.ClientsSummary);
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

        private static HomeKpi DuePaymentsKpi(
            IReadOnlyList<CashFlowPlanItem>? items, UserRole? role, DateTime day)
        {
            // نفس بوابة التدفق النقدي: سجلات مالية + تقارير معًا.
            if (!CashFlowForecastService.CanView(role) || items == null)
                return Locked("due-payments", "دفعات مستحقة هذا الأسبوع",
                    HomeRouteKeys.CashFlow);
            var (total, count, overdue) = DuePayments(items, day);
            string support = count > 0
                ? $"{count} دفعة مؤكدة التاريخ قادمة"
                  + (overdue > 0 ? $" • و{overdue} متأخرة مؤرخة" : string.Empty)
                : overdue > 0
                    ? $"لا دفعات هذا الأسبوع • {overdue} متأخرة مؤرخة تحتاج إعادة تأريخ"
                    : "لا دفعات مؤكدة التاريخ هذا الأسبوع (غير المؤرخة في التدفق النقدي)";
            return new HomeKpi("due-payments", "دفعات مستحقة هذا الأسبوع",
                Money(total), support, HomeRouteKeys.CashFlow);
        }

        private static HomeKpi LicensesKpi(
            MorningBoardSnapshot board, int inProgress, UserRole? role)
        {
            if (!PermissionService.Can(role, AppPermission.ViewFinancialRecords))
                return Locked("licenses", "تراخيص قيد التنفيذ",
                    HomeRouteKeys.LicensesWorkflow);
            int expiringSoon = board.Alerts.Count(
                a => a.Kind == SmartAlertKind.LicenseExpiring);
            string support =
                expiringSoon > 0 ? $"{expiringSoon} رخصة تنتهي قريبًا"
                : board.StalledLicensesCount > 0
                    ? $"منها {board.StalledLicensesCount} متوقفة تحتاج متابعة"
                    : inProgress > 0 ? "كلها تتحرك بلا توقف"
                    : "لا طلبات ترخيص نشطة حاليًا";
            return new HomeKpi("licenses", "تراخيص قيد التنفيذ",
                inProgress == 1 ? "ترخيص واحد" : $"{inProgress} تراخيص",
                support, HomeRouteKeys.LicensesWorkflow);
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
                NotificationTargetKind.WorkflowDashboard => new(
                    HomeRouteKeys.LicensesWorkflow),
                _ => new(HomeRouteKeys.Contracts, Param(HomeRouteKeys.ParamContractId))
            };
        }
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

                int licensesInProgress = context.Workflows
                    .AsNoTracking()
                    .Include(w => w.WorkflowType)
                    .Include(w => w.LicenseDetail)
                    .Where(w => !w.IsArchived && w.Status == "نشطة"
                                && w.ProgressPercentage < 100m)
                    .ToList()
                    .Count(w => w.WorkflowType?.Name == "ترخيص"
                                || w.LicenseDetail != null);

                int unread = new NotificationService(context).GetUnreadCount();
                cancellationToken.ThrowIfCancellationRequested();

                return HomeDashboardBuilder.Build(
                    board, cashFlowItems, licensesInProgress, unread, role, today);
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
