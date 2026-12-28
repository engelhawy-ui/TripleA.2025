using System.Globalization;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Plan4.Foundations;

namespace SimpleAccountingAppNew.Services.Plan4.Reports
{
    /// <summary>
    /// خطة 4 — مهام 37/38 (الربط الفعلي): شاشة «اليوم»
    /// (رئيسية Shell) ومركز التقارير يقرآن أرقامهما من محرك
    /// المقاييس الموحد نفسه، لا من حسابات موازية في كل شاشة.
    ///
    /// السجل = كتالوج لوحة الصباح (10 مقاييس) + مقياسا بطاقتي
    /// الرئيسية الباقيتين (دفعات مستحقة/تراخيص قيد التنفيذ)
    /// بتعريفين موثقين كالبقية. المزوّد يقرأ من المصادر القائمة
    /// وحدها (MorningBoardSnapshot وHomeDashboardBuilder.
    /// DuePayments) ويفرض بوابات الصلاحية نفسها التي كانت في
    /// بطاقات الرئيسية حرفيًا: قيمة مقفولة صريحة بدل الرقم،
    /// فلا يتسرب رقم مالي لدور محجوب عبر سطح التقارير.
    ///
    /// بطاقات الرئيسية تحتفظ بمفاتيحها وعناوينها ونصوص دعمها
    /// المعتمدة كما هي (الصورة المعتمدة واختباراتها)؛ الجديد
    /// أن القيمة تأتي من MetricSnapshot، ومركز التقارير يعرض
    /// اللقطة نفسها ويطبعها بتعريفاتها، فيستحيل اختلاف الرقم
    /// أو تعريفه بين الشاشتين.
    /// </summary>
    public static class HomeMetricWiring
    {
        public const string DuePaymentsWeek = "cashflow.due-payments-week";
        public const string LicensesInProgress = "licenses.in-progress";

        internal const string LockedSupport =
            "لا صلاحية لعرض هذا المؤشر بدورك الحالي";

        /// <summary>مفاتيح بطاقات الرئيسية الأربع بترتيب العرض المعتمد.</summary>
        public static readonly IReadOnlyList<string> HomeCardMetricKeys =
            new[]
            {
                MorningMetricCatalog.TreasuryAvailable,
                MorningMetricCatalog.ClientsReceivables,
                DuePaymentsWeek,
                LicensesInProgress
            };

        public static IReadOnlyList<MetricDefinition> ExtraDefinitions
            { get; } = new List<MetricDefinition>
            {
                new(DuePaymentsWeek, "دفعات مستحقة هذا الأسبوع",
                    MetricKind.Money, "ج.م",
                    "دفعات صادرة مؤكدة التاريخ من المستخدم (لا مقترح) " +
                    "يقينها مؤكد/متوقع وغير مستبعدة، خلال اليوم..+6 " +
                    "مع فك التكرار الشهري؛ المتأخرة المؤرخة خارج الرقم",
                    "HomeDashboardBuilder.DuePayments فوق CashFlowPlanItems",
                    HomeRouteKeys.CashFlow, order: 23,
                    higherIsBetter: false),
                new(LicensesInProgress, "تراخيص قيد التنفيذ",
                    MetricKind.Count, "ترخيص",
                    "طلبات Workflow نوعها «ترخيص» أو لها LicenseDetail، " +
                    "غير مؤرشفة، حالتها «نشطة»، إنجازها أقل من 100",
                    "HomeDashboardService.LoadAsync (نفس تعريف " +
                    "SmartAlertsService.LoadLicenseWorkflows)",
                    HomeRouteKeys.LicensesWorkflow, order: 33,
                    higherIsBetter: false)
            };

        /// <summary>سجل الشاشتين الكامل: 12 مقياسًا بتعريف واحد لكل رقم.</summary>
        public static MetricRegistry CreateRegistry() =>
            MorningMetricCatalog.CreateRegistry()
                .RegisterRange(ExtraDefinitions);

        /// <summary>
        /// خطة 4 مهمة 40: أسس الشركة من الشركة الحالية
        /// المسجلة فوق الإعدادات الحية (CurrentFoundationService)
        /// — لا معرّف ثابت ولا اسم مخترع، والشركات اليتيمة
        /// بلا حالية لا تُعتمد صامتًا.
        /// </summary>
        public static FoundationContext CurrentFoundation() =>
            CurrentFoundationService.Current().Context;

        /// <summary>حصيلة ربط الأسس بمصدرها وملحوظة حسمها.</summary>
        public static FoundationResolution
            CurrentFoundationResolution() =>
            CurrentFoundationService.Current();

        /// <summary>
        /// تقييم لقطة واحدة لليوم/التقارير من مصادر قائمة.
        /// cashFlowItems null (لا صلاحية/تعذر تحميل) = مقياس
        /// الدفعات مقفول صراحة كما كانت البطاقة، لا صفر مخترع.
        /// </summary>
        public static MetricSnapshot Evaluate(
            MorningBoardSnapshot board,
            IReadOnlyList<CashFlowPlanItem>? cashFlowItems,
            int licensesInProgress,
            UserRole? role,
            DateTime asOf,
            FoundationContext? foundation = null)
        {
            if (board is null)
                throw new ArgumentNullException(nameof(board));
            var registry = CreateRegistry();
            return MetricEngine.Evaluate(registry,
                new IMetricProvider[]
                {
                    new GatedHomeMetricProvider(board, cashFlowItems,
                        licensesInProgress, role, asOf.Date)
                },
                new MetricContext(
                    foundation ?? CurrentFoundation(), asOf));
        }

        /// <summary>
        /// بطاقات الرئيسية الأربع من اللقطة، بنفس المفاتيح
        /// والعناوين ونصوص القيم المعتمدة قبل الربط حرفيًا.
        /// </summary>
        public static IReadOnlyList<HomeKpi> ToHomeCards(
            MetricSnapshot snapshot)
        {
            if (snapshot is null)
                throw new ArgumentNullException(nameof(snapshot));
            return new[]
            {
                Card(snapshot, MorningMetricCatalog.TreasuryAvailable,
                    "treasury", "الخزينة والبنوك", HomeRouteKeys.Treasury,
                    money: true),
                Card(snapshot, MorningMetricCatalog.ClientsReceivables,
                    "receivables", "مستحقات العملاء",
                    HomeRouteKeys.ClientsSummary, money: true),
                Card(snapshot, DuePaymentsWeek,
                    "due-payments", "دفعات مستحقة هذا الأسبوع",
                    HomeRouteKeys.CashFlow, money: true),
                Card(snapshot, LicensesInProgress,
                    "licenses", "تراخيص قيد التنفيذ",
                    HomeRouteKeys.LicensesWorkflow, money: false)
            };
        }

        private static HomeKpi Card(MetricSnapshot snapshot,
            string metricKey, string cardKey, string title,
            string route, bool money)
        {
            var value = snapshot.Get(metricKey);
            if (value.State != MetricState.Ready || value.Value is null)
            {
                return new HomeKpi(cardKey, title, "—",
                    value.State == MetricState.Error
                        ? value.ErrorText ?? "تعذر حساب المقياس."
                        : value.SupportText,
                    route,
                    value.State == MetricState.Locked
                        ? HomeKpiState.Locked : HomeKpiState.Error);
            }
            string valueText = money
                ? value.Value.Value.ToString("N0",
                    CultureInfo.InvariantCulture) + " ج.م"
                : value.Value.Value == 1m
                    ? "ترخيص واحد"
                    : value.Value.Value.ToString("N0",
                        CultureInfo.InvariantCulture) + " تراخيص";
            return new HomeKpi(cardKey, title, valueText,
                value.SupportText, route);
        }

        /// <summary>
        /// مزوّد الشاشتين: قيم الصباح من مزوّد الكتالوج القائم،
        /// وبوابات صلاحية البطاقات نفسها على كل مقياس مالي،
        /// ومقياسا الدفعات/التراخيص من مصدريهما القائمين.
        /// </summary>
        private sealed class GatedHomeMetricProvider : IMetricProvider
        {
            private readonly MorningBoardSnapshot _board;
            private readonly IMetricProvider _morning;
            private readonly IReadOnlyList<CashFlowPlanItem>? _cashFlow;
            private readonly int _licensesInProgress;
            private readonly UserRole? _role;
            private readonly DateTime _day;

            public GatedHomeMetricProvider(MorningBoardSnapshot board,
                IReadOnlyList<CashFlowPlanItem>? cashFlowItems,
                int licensesInProgress, UserRole? role, DateTime day)
            {
                _board = board;
                _morning = MorningMetricCatalog.CreateProvider(board);
                _cashFlow = cashFlowItems;
                _licensesInProgress = licensesInProgress;
                _role = role;
                _day = day;
            }

            public IReadOnlyCollection<string> Keys { get; } =
                MorningMetricCatalog.Definitions.Select(d => d.Key)
                    .Concat(new[] { DuePaymentsWeek, LicensesInProgress })
                    .ToArray();

            public MetricValue Compute(string key, MetricContext context)
            {
                switch (key)
                {
                    case DuePaymentsWeek:
                        return DuePayments(key);
                    case LicensesInProgress:
                        return Licenses(key);
                    case MorningMetricCatalog.ClientsReceivables:
                        // بوابة بطاقة المستحقات القائمة: ViewReports.
                        return PermissionService.Can(_role,
                                AppPermission.ViewReports)
                            ? _morning.Compute(key, context)
                            : MetricValue.Locked(key, LockedSupport);
                    default:
                        // بقية مقاييس الصباح مالية/تشغيلية حساسة:
                        // بوابة وجهاتها في Shell (سجلات مالية).
                        return PermissionService.Can(_role,
                                AppPermission.ViewFinancialRecords)
                            ? _morning.Compute(key, context)
                            : MetricValue.Locked(key, LockedSupport);
                }
            }

            private MetricValue DuePayments(string key)
            {
                // نفس بوابة التدفق النقدي: سجلات مالية + تقارير معًا،
                // وغياب البنود (تعذر تحميل) قفل صريح لا صفر.
                if (!CashFlowForecastService.CanView(_role)
                    || _cashFlow is null)
                    return MetricValue.Locked(key, LockedSupport);
                var (total, count, overdue) =
                    HomeDashboardBuilder.DuePayments(_cashFlow, _day);
                string support = count > 0
                    ? $"{count} دفعة صادرة مؤكدة التاريخ خلال 7 أيام"
                      + (overdue > 0
                          ? $" • و{overdue} متأخرة مؤرخة" : string.Empty)
                    : overdue > 0
                        ? $"لا دفعات صادرة خلال 7 أيام • {overdue} متأخرة مؤرخة تحتاج إعادة تأريخ"
                        : "لا دفعات صادرة مؤكدة التاريخ خلال 7 أيام (غير المؤرخة في التدفق النقدي)";
                return MetricValue.Ready(key, total, support);
            }

            private MetricValue Licenses(string key)
            {
                if (!PermissionService.Can(_role,
                        AppPermission.ViewFinancialRecords))
                    return MetricValue.Locked(key, LockedSupport);
                int expiringSoon = _board.Alerts.Count(
                    a => a.Kind == SmartAlertKind.LicenseExpiring);
                string support =
                    expiringSoon > 0
                        ? $"{expiringSoon} رخصة تنتهي قريبًا"
                    : _board.StalledLicensesCount > 0
                        ? $"منها {_board.StalledLicensesCount} متوقفة تحتاج متابعة"
                    : _licensesInProgress > 0 ? "كلها تتحرك بلا توقف"
                    : "لا طلبات ترخيص نشطة حاليًا";
                return MetricValue.Ready(key, _licensesInProgress, support);
            }
        }
    }
}
