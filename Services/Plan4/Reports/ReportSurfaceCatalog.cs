using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Services.Plan4.Reports
{
    /// <summary>
    /// خطة 4 — مهمة 37: تبويب تقرير واحد داخل مركز التقارير.
    /// كل سطح تقارير قائم (ملخص أرصدة/مدفوعات موردين/كشف
    /// مورد/تقارير خزينة وسجلها/تدفق/متقدمة/مخصص/مواقع/
    /// تدقيق/لوحة) له تعريف موثق واحد هنا: صيغته ومصدره
    /// ومقاييس المحرك المرتبطة به، ومساره القائم في سجل
    /// Shell هو مصدر صلاحيته ومديوله — لا صلاحية مخترعة
    /// ولا حساب موازٍ. التبويب يستضيف محتوى السطح نفسه
    /// داخل المركز، فلا صفحات شريط منفصلة للتقارير.
    /// </summary>
    public sealed record ReportTabDefinition(
        string Key,
        string Title,
        string RouteKey,
        string Group,
        string Definition,
        string Source,
        IReadOnlyList<string> MetricKeys);

    /// <summary>
    /// حسم بقاء سطح التقرير (خطة 4 مهمة 37، موجة ثانية):
    /// أين يعيش السطح بعد الدمج — في الشريط الجانبي كما في
    /// الصورة المعتمدة، أم تبويبًا داخل المركز وحده يُفتح
    /// برابط عميق. القرار مكتوب هنا بمبرره ويفرضه Validate
    /// على سجل Shell، فلا يعود سطح للشريط ولا يختفي منه
    /// صامتًا ويكسر الصورة المعتمدة.
    /// </summary>
    public enum ReportSurfacePlacement
    {
        /// <summary>يبقى في الشريط كما اعتُمد، وتبويب في المركز أيضًا.</summary>
        SidebarAndTab,

        /// <summary>تبويب داخل المركز وحده؛ مساره رابط عميق لتبويبه.</summary>
        TabOnly
    }

    public sealed record ReportSurfaceDecision(
        string RouteKey,
        ReportSurfacePlacement Placement,
        string Reason);

    public static class ReportSurfaceCatalog
    {
        public const string MetricsTabKey = "metrics-today";

        /// <summary>
        /// قرار البقاء لكل سطح تقرير: أربعة تبقى في الشريط
        /// لأن الصورة المعتمدة وتجربة الباشمهندس أبقتاها
        /// ظاهرة (مركز التقارير ولوحة المعلومات في مجموعة
        /// التقارير، ملخص أرصدة العملاء في العملاء، مدفوعات
        /// الموردين في الحسابات بقرار تجربة 2026-12-26)،
        /// وبقية الأسطح تبويبات مركز وحده بلا ظهور في
        /// الشريط. لا سطح يُحذف: التبويبي يُفتح برابط عميق
        /// لتبويبه داخل المركز (ResolveNavigation).
        /// </summary>
        public static IReadOnlyList<ReportSurfaceDecision>
            PlacementDecisions { get; } = new[]
            {
                new ReportSurfaceDecision(ShellRoutes.ReportsCenter,
                    ReportSurfacePlacement.SidebarAndTab,
                    "باب التقارير الواحد في الشريط كما في الصورة المعتمدة."),
                new ReportSurfaceDecision(ShellRoutes.Dashboard,
                    ReportSurfacePlacement.SidebarAndTab,
                    "لوحة صباح المكتب ظاهرة في مجموعة التقارير بالصورة المعتمدة."),
                new ReportSurfaceDecision(ShellRoutes.ClientBalances,
                    ReportSurfacePlacement.SidebarAndTab,
                    "ملخص الأرصدة في مجموعة العملاء وبطاقة رئيسية قائمة."),
                new ReportSurfaceDecision(ShellRoutes.SupplierPayments,
                    ReportSurfacePlacement.SidebarAndTab,
                    "أظهرها الباشمهندس في الشريط بتجربة 2026-12-26 فتبقى."),
                new ReportSurfaceDecision(ShellRoutes.AdvancedReports,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب مالي داخل المركز؛ لا مدخل شريط منفصل."),
                new ReportSurfaceDecision(ShellRoutes.CustomReport,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب مالي داخل المركز بقوالبه؛ لا مدخل شريط منفصل."),
                new ReportSurfaceDecision(ShellRoutes.TreasuryReports,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب خزينة داخل المركز؛ الخزينة نفسها في الشريط."),
                new ReportSurfaceDecision(ShellRoutes.TreasuryHistory,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب خزينة داخل المركز؛ لا مدخل شريط منفصل."),
                new ReportSurfaceDecision(ShellRoutes.SupplierStatement,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب عملاء وموردين؛ يُفتح برابط عميق لمورد بعينه."),
                new ReportSurfaceDecision(ShellRoutes.CashFlowForecast,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب سيولة بصلاحيتيه؛ لا مدخل شريط منفصل."),
                new ReportSurfaceDecision(ShellRoutes.SiteReports,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب مواقع؛ يُفتح برابط عميق لمشروع بعينه."),
                new ReportSurfaceDecision(ShellRoutes.AuditTrail,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب تدقيق للمسؤول والمدير؛ لا مدخل شريط منفصل."),
                new ReportSurfaceDecision(ShellRoutes.ExportAudit,
                    ReportSurfacePlacement.TabOnly,
                    "تبويب تدقيق للمسؤول والمدير؛ لا مدخل شريط منفصل.")
            };

        /// <summary>قرار بقاء سطح بمساره، أو null لغير أسطح التقارير.</summary>
        public static ReportSurfaceDecision? DecisionForRoute(
            string? routeKey) =>
            routeKey is null
                ? null
                : PlacementDecisions.FirstOrDefault(d =>
                    string.Equals(d.RouteKey, routeKey,
                        StringComparison.Ordinal));

        /// <summary>تبويب سطح بمساره، أو null لغير أسطح التقارير.</summary>
        public static ReportTabDefinition? TabForRoute(
            string? routeKey) =>
            routeKey is null
                ? null
                : All.FirstOrDefault(t => string.Equals(
                    t.RouteKey, routeKey, StringComparison.Ordinal));

        /// <summary>
        /// حلّ تنقّل سطح تقرير: الباقي في الشريط يفتح مساره
        /// كما هو، والتبويبي يتحول لمركز التقارير على
        /// تبويبه (reportTab) مع حفظ بقية معاملات الرابط
        /// العميق (مورد/مشروع بعينه) حتى لا تضيع بالدمج.
        /// غير أسطح التقارير يمر كما هو بلا لمس.
        /// </summary>
        public static (string RouteKey, NavigationParameters Parameters)
            ResolveNavigation(
                string routeKey, NavigationParameters? parameters)
        {
            var parametersOrEmpty =
                parameters ?? NavigationParameters.Empty;
            var decision = DecisionForRoute(routeKey);
            var tab = TabForRoute(routeKey);
            if (decision is null || tab is null
                || decision.Placement
                    != ReportSurfacePlacement.TabOnly)
                return (routeKey, parametersOrEmpty);
            return (ShellRoutes.ReportsCenter,
                parametersOrEmpty.With(
                    ShellParameterKeys.ReportTab, tab.Key));
        }

        private static ReportTabDefinition Tab(
            string key, string title, string routeKey, string group,
            string definition, string source,
            params string[] metricKeys) =>
            new(key, title, routeKey, group, definition, source,
                metricKeys);

        /// <summary>
        /// كل أسطح التقارير بترتيب تبويبات المركز. أولها
        /// مؤشرات اليوم من محرك المقاييس نفسه، وبقيتها
        /// الأسطح العشرة المسماة في الخطة مضافًا إليها
        /// تقارير المواقع وسجلا التدقيق كما يعرضهما المركز
        /// اليوم — لا سطح يختفي بالدمج.
        /// </summary>
        public static IReadOnlyList<ReportTabDefinition> All { get; } =
            new[]
            {
                Tab(MetricsTabKey, "مؤشرات اليوم",
                    ShellRoutes.ReportsCenter, "المحرك",
                    "لقطة محرك المقاييس الموحد نفسها التي تبني " +
                    "بطاقات الرئيسية: تعريف موثق وصيغة ومصدر " +
                    "وإصدار لكل رقم، والمقفول بصلاحية يظهر " +
                    "«—» بسبب صريح لا صفرًا مضللًا.",
                    "HomeMetricWiring فوق MorningBoardSnapshot " +
                    "وHomeDashboardBuilder.DuePayments",
                    MorningMetricCatalog.TreasuryAvailable,
                    MorningMetricCatalog.ClientsReceivables,
                    HomeMetricWiring.DuePaymentsWeek,
                    HomeMetricWiring.LicensesInProgress),
                Tab("dashboard", "لوحة المعلومات",
                    ShellRoutes.Dashboard, "المحرك",
                    "لوحة صباح المكتب: بطاقات وتنبيهات حية من " +
                    "لقطة لوحة الصباح نفسها التي يقرأها محرك " +
                    "المقاييس، بلا تعريف حسابي ثانٍ.",
                    "MorningBoardService وSmartAlertsService",
                    MorningMetricCatalog.TreasuryTotal,
                    MorningMetricCatalog.SuppliersDue,
                    MorningMetricCatalog.LicensesStalled),
                Tab("advanced", "التقارير المتقدمة",
                    ShellRoutes.AdvancedReports, "مالي",
                    "نظرة عامة من حركات الخزينة بمصروفات " +
                    "تشغيلية وصادر غير تشغيلي بسطر مستقل، " +
                    "وتحليل شهري وفئات ورسوم من المعاملات، " +
                    "وأهم العملاء والموردين؛ فواتير المشتريات " +
                    "للعلم ولا تُضاف فوق مدفوعاتها.",
                    "حركات الخزينة ومعاملات العملاء والموردين",
                    MorningMetricCatalog.TreasuryTotal,
                    MorningMetricCatalog.ClientsReceivables,
                    MorningMetricCatalog.SuppliersDue),
                Tab("custom", "التقرير المخصص",
                    ShellRoutes.CustomReport, "مالي",
                    "كشف حركات خزينة حسب نوع التقرير والفترة " +
                    "والحساب والتصنيف برصيد افتتاحي/جاري/" +
                    "ختامي، و«تقرير ملخص» تجميع بالتصنيف " +
                    "بلا تفصيل حركات، وقوالب فلاتر محفوظة.",
                    "TreasuryTransactions بفلاتر المستخدم",
                    MorningMetricCatalog.TreasuryTotal),
                Tab("treasury-reports", "تقارير الخزينة",
                    ShellRoutes.TreasuryReports, "خزينة",
                    "بطاقات ملخص الخزينة والتقارير السريعة: " +
                    "حركات الخزينة فقط — إجمالي كل الفترات " +
                    "للرصيد وأرقام اليوم للحركة.",
                    "TreasuryBalanceService وحركات الخزينة",
                    MorningMetricCatalog.TreasuryTotal,
                    MorningMetricCatalog.TreasuryAvailable,
                    MorningMetricCatalog.TreasuryCustody),
                Tab("treasury-history", "سجل حركة الخزينة",
                    ShellRoutes.TreasuryHistory, "خزينة",
                    "السجل الكامل لحركات الخزينة بفلاتره، " +
                    "مصدر أرقام الخزينة في المحرك لا نسخة منه.",
                    "TreasuryTransactions",
                    MorningMetricCatalog.TreasuryTotal),
                Tab("client-balances", "ملخص أرصدة العملاء",
                    ShellRoutes.ClientBalances, "عملاء وموردون",
                    "أرصدة جميع العملاء بتعريف ملخص الأرصدة: " +
                    "وارد − (مصروف + تكلفة مشتريات + أتعاب " +
                    "إشراف مستحقة مرآة).",
                    "معاملات العملاء بنفس QueryAllSummaries",
                    MorningMetricCatalog.ClientsReceivables),
                Tab("supplier-payments", "مدفوعات الموردين",
                    ShellRoutes.SupplierPayments, "عملاء وموردون",
                    "دفعات الموردين والمقاولين المسددة من " +
                    "رصيدهم، وهي ما يقابل مستحقات الموردين " +
                    "في مقياس المحرك.",
                    "SupplierPayments وفواتير الشراء",
                    MorningMetricCatalog.SuppliersDue),
                Tab("supplier-statement", "كشف حساب مورد",
                    ShellRoutes.SupplierStatement, "عملاء وموردون",
                    "كشف تفصيلي لمورد/مقاول: فواتير دفعها " +
                    "المكتب ناقص دفعات رصيد المورد، وفواتير " +
                    "العميل المباشرة توثيقية خارج الرصيد.",
                    "فواتير الشراء ودفعات المورد",
                    MorningMetricCatalog.SuppliersDue),
                Tab("cashflow", "التدفق النقدي المتوقع",
                    ShellRoutes.CashFlowForecast, "سيولة",
                    "وارد وصادر متوقعان 30/60/90 بتواريخ " +
                    "مؤكدة من المستخدم وسيناريوهين، وغير " +
                    "المؤرخ بسطر مستقل؛ تخطيط وقراءة فقط.",
                    "CashFlowPlanItems وCashFlowForecastLogic",
                    HomeMetricWiring.DuePaymentsWeek,
                    MorningMetricCatalog.TreasuryAvailable),
                Tab("site-reports", "تقارير المواقع",
                    ShellRoutes.SiteReports, "مواقع ومشاريع",
                    "تقارير العميل والمشروع والمراحل واليوميات " +
                    "لكل مشروع موقع من بيانات المشروع نفسه.",
                    "SiteProjects ومراحلها ويومياتها"),
                Tab("audit-trail", "سجل التدقيق الموحد",
                    ShellRoutes.AuditTrail, "تدقيق",
                    "من غيّر ماذا ومتى بقيم قبل وبعد، والدخول " +
                    "والنسخ والمزامنة، بتحقق سلاسل البصمات؛ " +
                    "للمسؤول والمدير فقط.",
                    "AuditEntries بسلسلة بصماتها"),
                Tab("export-audit", "تدقيق التصدير والطباعة",
                    ShellRoutes.ExportAudit, "تدقيق",
                    "من صدّر أو طبع ماذا ومتى وبأي صيغة وإلى " +
                    "أين ونجح أم فشل؛ سجل محلي بسلسلة " +
                    "بصمات، للمسؤول والمدير فقط.",
                    "سجل تدقيق التصدير المحلي")
            };

        /// <summary>
        /// التبويبات التي يراها دور في مكتب بعينه: صلاحية
        /// مسار كل سطح ومديوله من سجل Shell وبوابة
        /// المديولات نفسيهما، فتبويب معطّل المديول أو
        /// محجوب الصلاحية لا يظهر أصلًا ولا يُستضاف.
        /// </summary>
        public static IReadOnlyList<ReportTabDefinition> VisibleFor(
            UserRole? role, string officeId) =>
            All.Where(tab => ShellRouteRegistry.CanAccess(
                    role, tab.RouteKey, officeId))
                .ToArray();

        /// <summary>
        /// سلامة الكتالوج: مفاتيح ومسارات فريدة، كل مسار
        /// موجود في سجل Shell، تعريف ومصدر غير فارغين،
        /// وكل مقياس مرتبط معرّف في سجل المحرك. ترجع
        /// المشاكل نصًا بدل رميها حتى يختبرها اختبار.
        /// </summary>
        public static IReadOnlyList<string> Validate(
            MetricRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(registry);
            var problems = new List<string>();
            foreach (var group in All.GroupBy(
                         t => t.Key, StringComparer.Ordinal)
                     .Where(g => g.Count() > 1))
                problems.Add("مفتاح تبويب مكرر: " + group.Key);
            foreach (var group in All.GroupBy(
                         t => t.RouteKey, StringComparer.Ordinal)
                     .Where(g => g.Count() > 1))
                problems.Add("مسار تقرير في تبويبين: " + group.Key);
            foreach (var tab in All)
            {
                if (ShellRouteRegistry.Find(tab.RouteKey) is null)
                    problems.Add(
                        $"تبويب {tab.Key} بمسار غير مسجل: {tab.RouteKey}");
                if (string.IsNullOrWhiteSpace(tab.Definition)
                    || string.IsNullOrWhiteSpace(tab.Source))
                    problems.Add(
                        $"تبويب {tab.Key} بلا تعريف أو مصدر موثق.");
                foreach (var metricKey in tab.MetricKeys)
                    if (!registry.TryGet(metricKey, out _))
                        problems.Add(
                            $"تبويب {tab.Key} يرتبط بمقياس غير معرّف: "
                            + metricKey);
            }

            // حسم البقاء (مهمة 37 موجة ثانية): كل سطح له
            // قرار واحد بمبرر، وظهوره في الشريط مطابق
            // لقراره حرفيًا — باقٍ ظاهر وتبويبي مخفي — فلا
            // تتغير الصورة المعتمدة بتعديل صامت في السجل.
            foreach (var group in PlacementDecisions.GroupBy(
                         d => d.RouteKey, StringComparer.Ordinal)
                     .Where(g => g.Count() > 1))
                problems.Add(
                    "قرار بقاء مكرر لسطح: " + group.Key);
            foreach (var tab in All)
            {
                var decision = DecisionForRoute(tab.RouteKey);
                if (decision is null)
                {
                    problems.Add(
                        $"سطح {tab.Key} بلا قرار بقاء محسوم.");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(decision.Reason))
                    problems.Add(
                        $"قرار بقاء {tab.Key} بلا مبرر موثق.");
                var route = ShellRouteRegistry.Find(tab.RouteKey);
                if (route is null)
                    continue;
                bool shouldShow = decision.Placement
                    == ReportSurfacePlacement.SidebarAndTab;
                if (route.ShowInSidebar != shouldShow)
                    problems.Add(
                        $"سطح {tab.Key} ظهوره في الشريط "
                        + $"({route.ShowInSidebar}) يخالف قرار "
                        + $"بقائه ({decision.Placement}).");
            }
            foreach (var decision in PlacementDecisions)
                if (TabForRoute(decision.RouteKey) is null)
                    problems.Add(
                        "قرار بقاء بلا سطح تقرير: "
                        + decision.RouteKey);
            return problems;
        }
    }
}
