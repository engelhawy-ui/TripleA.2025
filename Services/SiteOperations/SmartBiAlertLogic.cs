using System.Globalization;

namespace SimpleAccountingAppNew.Services.SiteOperations
{
    /// <summary>خطورة تنبيه ذكاء أعمال.</summary>
    public enum BiAlertSeverity
    {
        Info,
        Warning,
        Critical
    }

    /// <summary>
    /// مؤشرات مُدخلة جاهزة لحظة الحساب، يجمعها الربط لاحقًا من أي
    /// مصدر. هذه الوحدة لا تقرأ قاعدة ولا تحسب المؤشرات من قيود؛
    /// قواعد تنبيه فقط على أرقام معطاة، حتى تُختبر بمعزل تام.
    /// النسب المئوية بصيغة 0..100 لا كسور.
    /// </summary>
    public sealed record BiIndicators(
        decimal CashBalance,
        decimal OverdueReceivables,
        decimal TotalReceivables,
        decimal PayablesDueWithin7Days,
        decimal PlannedCostToDate,
        decimal ActualCostToDate,
        double PlannedProgressPercent,
        double ActualProgressPercent,
        int OverdueRfiCount,
        int OverdueSubmittalCount,
        int FailedSafetyInspections,
        int CriticalPunchOpen,
        int DocumentsExpiringWithin30Days);

    /// <summary>عتبات قواعد التنبيه، قابلة للضبط من الربط لاحقًا دون تغيير المنطق.</summary>
    public sealed record BiThresholds(
        double CostOverrunWarningPercent = 5,
        double ScheduleLagWarningPercent = 5,
        double OverdueReceivablesWarningPercent = 20,
        int OverdueCorrespondenceCriticalCount = 5)
    {
        public static BiThresholds Default => new();
    }

    /// <summary>تنبيه واحد: كود ثابت للربط، وعنوان وتفصيل وإجراء مقترح بالعربية.</summary>
    public sealed record BiAlert(
        string Code,
        BiAlertSeverity Severity,
        string TitleAr,
        string DetailAr,
        string SuggestedActionAr,
        double? MetricValue = null);

    /// <summary>
    /// تنبيهات BI ذكية بقواعد صريحة قابلة للشرح (لا نموذج أسود):
    /// سيولة، مستحقات متأخرة، تجاوز تكلفة، تأخر تقدم، مراسلات
    /// متأخرة، سلامة، ملاحظات حرجة، ومستندات قاربت الانتهاء.
    /// </summary>
    public static class SmartBiAlertLogic
    {
        public static string SeverityAr(BiAlertSeverity severity) => severity switch
        {
            BiAlertSeverity.Critical => "حرج",
            BiAlertSeverity.Warning => "تحذير",
            _ => "للعلم"
        };

        public static SiteDecision ValidateIndicators(BiIndicators ind)
        {
            var reasons = new List<string>();
            if (ind.OverdueReceivables < 0 || ind.TotalReceivables < 0)
                reasons.Add("المستحقات لا تكون سالبة.");
            if (ind.OverdueReceivables > ind.TotalReceivables)
                reasons.Add("المستحقات المتأخرة لا تتجاوز إجمالي المستحقات.");
            if (ind.PayablesDueWithin7Days < 0)
                reasons.Add("الالتزامات المستحقة قريبًا لا تكون سالبة.");
            if (ind.PlannedCostToDate < 0 || ind.ActualCostToDate < 0)
                reasons.Add("التكلفة المخططة والفعلية لا تكونان سالبتين.");
            if (ind.PlannedProgressPercent is < 0 or > 100 ||
                ind.ActualProgressPercent is < 0 or > 100)
                reasons.Add("نسب التقدم بين صفر ومئة.");
            if (ind.OverdueRfiCount < 0 || ind.OverdueSubmittalCount < 0 ||
                ind.FailedSafetyInspections < 0 || ind.CriticalPunchOpen < 0 ||
                ind.DocumentsExpiringWithin30Days < 0)
                reasons.Add("عدادات البنود المفتوحة لا تكون سالبة.");
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>
        /// تقييم القواعد على مؤشرات مدخلة. يرجع false بأسباب عربية إذا
        /// كانت المؤشرات نفسها غير منطقية، فلا تنبيهات على أرقام فاسدة.
        /// التنبيهات مرتبة: الحرج أولًا ثم التحذير ثم للعلم.
        /// </summary>
        public static bool TryEvaluate(
            BiIndicators ind, BiThresholds? thresholds,
            out IReadOnlyList<BiAlert> alerts, out IReadOnlyList<string> reasons)
        {
            thresholds ??= BiThresholds.Default;
            var validation = ValidateIndicators(ind);
            if (!validation.Allowed)
            {
                alerts = Array.Empty<BiAlert>();
                reasons = validation.Reasons;
                return false;
            }
            reasons = Array.Empty<string>();
            var list = new List<BiAlert>();

            // السيولة
            if (ind.CashBalance < 0)
                list.Add(new BiAlert("CASH_NEGATIVE", BiAlertSeverity.Critical,
                    "رصيد نقدية سالب",
                    $"الرصيد الحالي {Money(ind.CashBalance)}.",
                    "راجع الحسابات المتداخلة والالتزامات الفورية قبل أي صرف جديد.",
                    (double)ind.CashBalance));
            else if (ind.PayablesDueWithin7Days > 0 && ind.CashBalance < ind.PayablesDueWithin7Days)
                list.Add(new BiAlert("CASH_COVER_LOW", BiAlertSeverity.Warning,
                    "النقدية لا تغطي التزامات الأسبوع",
                    $"النقدية {Money(ind.CashBalance)} مقابل التزامات مستحقة خلال 7 أيام {Money(ind.PayablesDueWithin7Days)}.",
                    "رتّب أولويات السداد أو عجّل تحصيلًا مستحقًا قبل مواعيد الالتزامات.",
                    (double)(ind.CashBalance - ind.PayablesDueWithin7Days)));

            // مستحقات متأخرة
            if (ind.TotalReceivables > 0 && ind.OverdueReceivables > 0)
            {
                double pct = 100.0 * (double)ind.OverdueReceivables / (double)ind.TotalReceivables;
                if (pct > thresholds.OverdueReceivablesWarningPercent)
                    list.Add(new BiAlert("RECEIVABLES_OVERDUE",
                        pct > 2 * thresholds.OverdueReceivablesWarningPercent
                            ? BiAlertSeverity.Critical : BiAlertSeverity.Warning,
                        "نسبة مستحقات متأخرة مرتفعة",
                        $"المتأخر {Money(ind.OverdueReceivables)} من إجمالي {Money(ind.TotalReceivables)} ({Pct(pct)}).",
                        "تابع أكبر المتأخرات أولًا ووثّق وعود السداد.",
                        Math.Round(pct, 1)));
            }

            // تجاوز تكلفة
            if (ind.PlannedCostToDate > 0 && ind.ActualCostToDate > ind.PlannedCostToDate)
            {
                double pct = 100.0 * (double)(ind.ActualCostToDate - ind.PlannedCostToDate)
                             / (double)ind.PlannedCostToDate;
                if (pct > thresholds.CostOverrunWarningPercent)
                    list.Add(new BiAlert("COST_OVERRUN",
                        pct > 2 * thresholds.CostOverrunWarningPercent
                            ? BiAlertSeverity.Critical : BiAlertSeverity.Warning,
                        "تجاوز تكلفة عن المخطط حتى اليوم",
                        $"الفعلي {Money(ind.ActualCostToDate)} مقابل مخطط {Money(ind.PlannedCostToDate)} بزيادة {Pct(pct)}.",
                        "راجع بنود الزيادة الأكبر وقارنها بتقدم التنفيذ قبل اعتماد صرف إضافي.",
                        Math.Round(pct, 1)));
            }

            // تأخر تقدم
            double lag = ind.PlannedProgressPercent - ind.ActualProgressPercent;
            if (lag > thresholds.ScheduleLagWarningPercent)
                list.Add(new BiAlert("SCHEDULE_LAG",
                    lag > 2 * thresholds.ScheduleLagWarningPercent
                        ? BiAlertSeverity.Critical : BiAlertSeverity.Warning,
                    "تقدم التنفيذ متأخر عن المخطط",
                    $"المخطط {Pct(ind.PlannedProgressPercent)} والفعلي {Pct(ind.ActualProgressPercent)} بفارق {Pct(lag)}.",
                    "حدد البنود الحرجة المسببة للتأخر وخطة تعويض بمواعيد ومسؤولين.",
                    Math.Round(lag, 1)));

            // مراسلات موقع متأخرة
            AddCorrespondenceAlert(list, "RFI_OVERDUE", "طلبات معلومات متأخرة الرد",
                ind.OverdueRfiCount, thresholds,
                "صعّد الطلبات الأقدم تأخيرًا لمسؤوليها؛ تأخر الرد يوقف بنود تنفيذ.");
            AddCorrespondenceAlert(list, "SUBMITTAL_OVERDUE", "اعتمادات متأخرة القرار",
                ind.OverdueSubmittalCount, thresholds,
                "تابع المراجعين المسؤولين؛ تأخر الاعتماد يؤخر التوريد والتنفيذ.");

            // سلامة وتسليم ومستندات
            if (ind.FailedSafetyInspections > 0)
                list.Add(new BiAlert("SAFETY_FAILED", BiAlertSeverity.Critical,
                    "فحوصات سلامة راسبة مفتوحة",
                    $"يوجد {ind.FailedSafetyInspections} فحص سلامة راسب.",
                    "أوقف العمل المتأثر وعالج سبب الرسوب ثم أعد الفحص قبل الاستئناف.",
                    ind.FailedSafetyInspections));
            if (ind.CriticalPunchOpen > 0)
                list.Add(new BiAlert("PUNCH_CRITICAL_OPEN", BiAlertSeverity.Warning,
                    "ملاحظات تسليم حرجة مفتوحة",
                    $"يوجد {ind.CriticalPunchOpen} ملاحظة حرجة تمنع التسليم.",
                    "رتّب إصلاح الحرج أولًا بمواعيد ومسؤولين وتحقق مستقل.",
                    ind.CriticalPunchOpen));
            if (ind.DocumentsExpiringWithin30Days > 0)
                list.Add(new BiAlert("DOCUMENTS_EXPIRING", BiAlertSeverity.Info,
                    "مستندات تنتهي خلال 30 يومًا",
                    $"يوجد {ind.DocumentsExpiringWithin30Days} مستند قارب الانتهاء.",
                    "ابدأ التجديد مبكرًا حتى لا يتعطل اعتماد أو ترخيص.",
                    ind.DocumentsExpiringWithin30Days));

            alerts = list
                .OrderByDescending(a => a.Severity)
                .ThenBy(a => a.Code, StringComparer.Ordinal)
                .ToArray();
            return true;
        }

        private static void AddCorrespondenceAlert(
            List<BiAlert> list, string code, string titleAr, int count,
            BiThresholds thresholds, string actionAr)
        {
            if (count <= 0) return;
            list.Add(new BiAlert(code,
                count >= thresholds.OverdueCorrespondenceCriticalCount
                    ? BiAlertSeverity.Critical : BiAlertSeverity.Warning,
                titleAr, $"العدد المتأخر {count}.", actionAr, count));
        }

        /// <summary>درجة صحة مبسطة 0..100 من التنبيهات وحدها: حرج ‎-25، تحذير ‎-10، للعلم ‎-3.</summary>
        public static int HealthScore(IEnumerable<BiAlert> alerts)
        {
            int score = 100;
            foreach (var alert in alerts)
                score -= alert.Severity switch
                {
                    BiAlertSeverity.Critical => 25,
                    BiAlertSeverity.Warning => 10,
                    _ => 3
                };
            return Math.Max(0, score);
        }

        public static string HealthGradeAr(int score) => score switch
        {
            >= 90 => "ممتاز",
            >= 75 => "جيد",
            >= 50 => "يحتاج متابعة",
            _ => "خطر"
        };

        private static string Money(decimal value) =>
            value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        private static string Pct(double value) =>
            value.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }
}
