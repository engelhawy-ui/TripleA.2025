using System.Globalization;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Plan4.Foundations;

namespace SimpleAccountingAppNew.Services.Plan4.Reports
{
    /// <summary>
    /// خطة 4 — مهمة 37 (ربط سطحين على الأقل): سطحا قراءة
    /// لنفس MetricSnapshot — بطاقات الرئيسية (HomeKpi كما
    /// تعرضها الشاشة اليوم) ومستند التصدير/الطباعة
    /// (ReportDocument القائم بكل مخرجاته). السطحان لا
    /// يحسبان شيئًا؛ التنسيق وحده هنا، والقيمة والتعريف من
    /// اللقطة والسجل، فيستحيل اختلاف الرقم بينهما.
    /// الربط الفعلي (مهام 37/38): الرئيسية ومركز التقارير
    /// يقيّمان عبر HomeMetricWiring، والمركز يعرض اللقطة
    /// ويطبعها من هنا بتعريفاتها.
    /// </summary>
    public static class MetricSurfaces
    {
        /// <summary>
        /// بطاقات رئيسية من اللقطة بالمفاتيح المطلوبة وبترتيبها.
        /// المال بصيغة بطاقات الرئيسية القائمة (N0 + ج.م)،
        /// وحالات NoData/Locked/Error تظهر «—» مع سببها صراحة.
        /// </summary>
        public static IReadOnlyList<HomeKpi> ToHomeKpis(
            MetricSnapshot snapshot, MetricRegistry registry,
            IEnumerable<string> keys)
        {
            Require(snapshot, registry, keys);
            var cards = new List<HomeKpi>();
            foreach (var key in keys)
            {
                var definition = registry.Get(key);
                var value = snapshot.Get(definition.Key);
                cards.Add(new HomeKpi(
                    definition.Key,
                    definition.Title,
                    FormatCardValue(definition, value),
                    SupportOf(value),
                    definition.RouteKey ?? HomeRouteKeys.Reports,
                    value.State switch
                    {
                        MetricState.Ready => HomeKpiState.Ready,
                        MetricState.Locked => HomeKpiState.Locked,
                        _ => HomeKpiState.Error
                    }));
            }
            return cards;
        }

        /// <summary>
        /// مستند تقرير من اللقطة نفسها: قسم مؤشرات بالقيم،
        /// وجدول تعريفات (صيغة/مصدر/وحدة/إصدار) حتى يخرج كل
        /// رقم بتعريفه المعلن في كل صيغة تصدير.
        /// </summary>
        public static ReportDocument ToReportDocument(
            MetricSnapshot snapshot, MetricRegistry registry,
            FoundationContext foundation, string title,
            string reportType, DateTime issuedAt,
            IEnumerable<string>? keys = null)
        {
            if (foundation is null)
                throw new ArgumentNullException(nameof(foundation));
            Require(snapshot, registry,
                keys ?? snapshot.Values.Select(v => v.Key));

            var definitions = (keys is null
                ? snapshot.Values.Select(v => registry.Get(v.Key))
                : keys.Select(k => registry.Get(k))).ToList();

            var document = new ReportDocument
            {
                Header = foundation.ToReportHeader(
                    title, reportType, issuedAt,
                    periodText: "حالة لحظية حتى " +
                        snapshot.AsOf.ToString(
                            foundation.Settings.DateFormat,
                            CultureInfo.InvariantCulture))
            };

            var summary = new SummarySection
            {
                Title = "المؤشرات",
                SheetName = "المؤشرات"
            };
            foreach (var definition in definitions)
            {
                var value = snapshot.Get(definition.Key);
                summary.Metrics.Add(new SummaryMetric(
                    LabelOf(definition, value),
                    ReportValueOf(definition, value),
                    EmphasisOf(definition, value)));
            }
            document.Sections.Add(summary);

            var table = new TableSection
            {
                Title = "تعريفات المقاييس",
                SheetName = "تعريفات المقاييس",
                Columns = new List<ReportColumn>
                {
                    new("metric", "المقياس", ReportValueKind.Text, 26),
                    new("formula", "الصيغة", ReportValueKind.Text, 44),
                    new("source", "المصدر", ReportValueKind.Text, 44),
                    new("unit", "الوحدة", ReportValueKind.Text, 10,
                        ReportAlignment.Center),
                    new("version", "إصدار التعريف", ReportValueKind.Number,
                        12, ReportAlignment.Center)
                }
            };
            foreach (var definition in definitions)
            {
                table.Rows.Add(ReportRow.Data(
                    ReportValue.FromText(definition.Title),
                    ReportValue.FromText(definition.Formula),
                    ReportValue.FromText(definition.Source),
                    ReportValue.FromText(definition.Unit),
                    ReportValue.FromNumber(definition.Version)));
            }
            document.Sections.Add(table);
            return document;
        }

        private static void Require(MetricSnapshot snapshot,
            MetricRegistry registry, IEnumerable<string> keys)
        {
            if (snapshot is null)
                throw new ArgumentNullException(nameof(snapshot));
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));
            if (keys is null)
                throw new ArgumentNullException(nameof(keys));
        }

        private static string SupportOf(MetricValue value) =>
            value.State == MetricState.Error
                ? value.ErrorText ?? "تعذر حساب المقياس."
                : value.SupportText;

        private static string LabelOf(MetricDefinition definition,
            MetricValue value)
        {
            var support = SupportOf(value);
            return string.IsNullOrWhiteSpace(support)
                ? definition.Title
                : definition.Title + " (" + support + ")";
        }

        private static string FormatCardValue(MetricDefinition definition,
            MetricValue value)
        {
            if (value.State != MetricState.Ready || value.Value is null)
                return "—";
            var inv = CultureInfo.InvariantCulture;
            return definition.Kind switch
            {
                MetricKind.Money =>
                    value.Value.Value.ToString("N0", inv) + " ج.م",
                MetricKind.Count =>
                    value.Value.Value.ToString("N0", inv),
                MetricKind.Percent =>
                    (value.Value.Value * 100m).ToString("0.0", inv) + "%",
                _ => value.Value.Value.ToString("N2", inv)
            };
        }

        private static ReportValue ReportValueOf(
            MetricDefinition definition, MetricValue value)
        {
            if (value.State != MetricState.Ready || value.Value is null)
                return ReportValue.Empty;
            return definition.Kind switch
            {
                MetricKind.Money => ReportValue.FromMoney(value.Value.Value),
                MetricKind.Percent =>
                    ReportValue.FromPercent(value.Value.Value),
                MetricKind.Count => ReportValue.FromNumber(value.Value.Value),
                _ => ReportValue.FromNumber(value.Value.Value)
            };
        }

        private static SummaryEmphasis EmphasisOf(
            MetricDefinition definition, MetricValue value)
        {
            if (value.State != MetricState.Ready || value.Value is null
                || definition.HigherIsBetter is null)
                return SummaryEmphasis.Neutral;
            if (value.Value.Value == 0m) return SummaryEmphasis.Neutral;
            var favourable = definition.HigherIsBetter.Value
                ? value.Value.Value > 0m
                : value.Value.Value <= 0m;
            return favourable
                ? SummaryEmphasis.Income : SummaryEmphasis.Expense;
        }
    }
}
