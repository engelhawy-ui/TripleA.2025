using SimpleAccountingAppNew.Services.Plan4.Reports;

namespace SimpleAccountingAppNew.Services.Plan4.Activities
{
    /// <summary>
    /// خطة 4 — مهمة 38: شاشة «اليوم» واحدة بدل شاشات متفرقة.
    /// اليوم = لقطة مقاييس موحدة (مهمة 37) + بنود انتباه
    /// الرئيسية + جدول العمل + أنشطة اليوم من سجل النواة،
    /// كلها من مصادرها القائمة بلا حساب جديد: الأرقام من
    /// MetricSnapshot، والانتباه والعمل من HomeDashboardSnapshot،
    /// والأنشطة من IRecordActivityStore. الدمج نقي وقابل
    /// للاختبار، والرئيسية الفعلية تعرض بطاقاته وأنشطة اليوم
    /// عبر HomeDashboardService (مهام 37/38).
    /// </summary>
    public sealed class TodaySnapshot
    {
        internal TodaySnapshot(DateTime date, MetricSnapshot metrics,
            IReadOnlyList<HomeKpi> cards,
            IReadOnlyList<HomeAttentionItem> attentionVisible,
            int attentionTotal, HomeWorkTable workTable,
            IReadOnlyList<RecordActivityEntry> activitiesToday,
            int activitiesTodayTotal)
        {
            Date = date;
            Metrics = metrics;
            Cards = cards;
            AttentionVisible = attentionVisible;
            AttentionTotal = attentionTotal;
            WorkTable = workTable;
            ActivitiesToday = activitiesToday;
            ActivitiesTodayTotal = activitiesTodayTotal;
        }

        public DateTime Date { get; }
        public MetricSnapshot Metrics { get; }

        /// <summary>بطاقات اليوم من نفس لقطة المقاييس (سطح الرئيسية).</summary>
        public IReadOnlyList<HomeKpi> Cards { get; }
        public IReadOnlyList<HomeAttentionItem> AttentionVisible { get; }
        public int AttentionTotal { get; }
        public HomeWorkTable WorkTable { get; }

        /// <summary>أحدث أنشطة اليوم (الأحدث أولًا) وعددها الكلي.</summary>
        public IReadOnlyList<RecordActivityEntry> ActivitiesToday { get; }
        public int ActivitiesTodayTotal { get; }
    }

    public static class TodayBoard
    {
        public const int ActivitiesVisibleMax = 20;

        /// <summary>مفاتيح بطاقات اليوم الافتراضية بترتيب العرض.</summary>
        public static readonly IReadOnlyList<string> DefaultCardKeys =
            new[]
            {
                MorningMetricCatalog.TreasuryAvailable,
                MorningMetricCatalog.ClientsReceivables,
                MorningMetricCatalog.SuppliersDue,
                MorningMetricCatalog.LicensesStalled
            };

        /// <summary>
        /// بناء لقطة اليوم من مصادر قائمة. أنشطة اليوم تُصفّى
        /// بيوم محلي معلن: المستدعي يمرر حدود اليوم UTC
        /// المحسوبة من توقيته، فلا افتراض توقيت داخل الدمج.
        /// </summary>
        public static TodaySnapshot Build(
            MetricSnapshot metrics, MetricRegistry registry,
            HomeDashboardSnapshot home,
            IEnumerable<RecordActivityEntry> activities,
            DateTime dayStartUtc, DateTime dayEndUtc,
            IEnumerable<string>? cardKeys = null)
        {
            if (metrics is null)
                throw new ArgumentNullException(nameof(metrics));
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));
            if (home is null)
                throw new ArgumentNullException(nameof(home));
            if (activities is null)
                throw new ArgumentNullException(nameof(activities));
            RecordActivityTimeline.RequirePeriod(dayStartUtc, dayEndUtc);

            var today = activities
                .Where(a => a.OccurredAtUtc >= dayStartUtc
                    && a.OccurredAtUtc < dayEndUtc)
                .ToList();

            return new TodaySnapshot(
                home.Date,
                metrics,
                MetricSurfaces.ToHomeKpis(
                    metrics, registry, cardKeys ?? DefaultCardKeys),
                home.AttentionVisible,
                home.AttentionTotal,
                home.WorkTable,
                RecordActivityTimeline.SortNewestFirst(
                    today, ActivitiesVisibleMax),
                today.Count);
        }
    }
}
