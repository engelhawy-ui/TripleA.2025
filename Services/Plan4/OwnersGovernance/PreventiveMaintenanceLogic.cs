
namespace SimpleAccountingAppNew.Services.Plan4.OwnersGovernance
{
    /// <summary>
    /// منطق الصيانة الوقائية النقي لمرافق الاتحاد المشتركة.
    ///
    /// - الجدول الثابت يُحسب من تاريخ الإرساء مباشرة
    ///   (Anchor + n×الدورية) فلا ينزاح موعد 31 يناير شهريًا
    ///   إلى 28 ثم يبقى 28؛ AddMonths من الأصل يعيد 31 مارس.
    /// - سياسة «من التنفيذ» تُرسّي الدورية على آخر تنفيذ فعلي.
    /// - الاستحقاق التالي هو أول موعد بعد آخر تنفيذ مسجل؛
    ///   فالتنفيذ المتأخر عن موعدين لا «يغطي» الموعدين صامتًا
    ///   إلا إن سجّله المستدعي تنفيذًا بتاريخه — ويظهر
    ///   التأخر في الحالة حتى يُسجَّل.
    /// - توليد المواعيد في فترة محددة بسقف صريح حتى لا تدور
    ///   دورية يومية لسنوات بلا نهاية.
    /// </summary>
    public static class PreventiveMaintenanceLogic
    {
        /// <summary>سقف مواعيد مولّدة في استدعاء واحد.</summary>
        public const int MaxOccurrencesPerCall = 1000;

        public static void ValidatePlan(PreventiveMaintenancePlan plan)
        {
            ArgumentNullException.ThrowIfNull(plan);
            if (string.IsNullOrWhiteSpace(plan.AssetName))
                throw new ArgumentException("اسم الأصل/المرفق مطلوب.");
            if (string.IsNullOrWhiteSpace(plan.TaskTitle))
                throw new ArgumentException("عنوان مهمة الصيانة مطلوب.");
            if (plan.IntervalCount < 1)
                throw new ArgumentException(
                    "عدد وحدات الدورية يجب أن يكون 1 فأكثر.");
            if (plan.GraceDays < 0)
                throw new ArgumentException(
                    "فترة السماح لا تكون سالبة.");
            if (plan.LeadAlertDays < 0)
                throw new ArgumentException(
                    "مهلة التنبيه المسبق لا تكون سالبة.");
            if (plan.EstimatedCost is < 0m)
                throw new ArgumentException(
                    "التكلفة التقديرية لا تكون سالبة.");
        }

        /// <summary>إضافة دورية واحدة إلى تاريخ.</summary>
        public static DateOnly AddInterval(
            DateOnly date, MaintenanceFrequencyUnit unit, int count) =>
            unit switch
            {
                MaintenanceFrequencyUnit.Days => date.AddDays(count),
                MaintenanceFrequencyUnit.Weeks => date.AddDays(count * 7),
                MaintenanceFrequencyUnit.Months => date.AddMonths(count),
                MaintenanceFrequencyUnit.Years => date.AddYears(count),
                _ => throw new ArgumentOutOfRangeException(nameof(unit))
            };

        /// <summary>
        /// تاريخ الاستحقاق التالي لخطة: أول موعد جدول بعد آخر
        /// تنفيذ (أو تاريخ الإرساء نفسه إن لم تُنفَّذ بعد في
        /// الجدول الثابت؛ ومن آخر تنفيذ + دورية في سياسة
        /// «من التنفيذ»).
        /// </summary>
        public static DateOnly NextDueOn(PreventiveMaintenancePlan plan)
        {
            ValidatePlan(plan);

            if (plan.Policy == MaintenanceReschedulePolicy.FromCompletion)
            {
                return plan.LastCompletedOn.HasValue
                    ? AddInterval(plan.LastCompletedOn.Value,
                        plan.FrequencyUnit, plan.IntervalCount)
                    : plan.AnchorDate;
            }

            // جدول ثابت: المواعيد Anchor + n×الدورية، n >= 0.
            if (!plan.LastCompletedOn.HasValue)
                return plan.AnchorDate;

            var last = plan.LastCompletedOn.Value;
            if (last < plan.AnchorDate)
                return plan.AnchorDate;

            // تقدير n ثم ضبطه بدقة حوله (الشهور/السنوات غير منتظمة).
            int n = EstimateSteps(plan, last);
            while (OccurrenceAt(plan, n) <= last) n++;
            while (n > 0 && OccurrenceAt(plan, n - 1) > last) n--;
            return OccurrenceAt(plan, n);
        }

        private static DateOnly OccurrenceAt(
            PreventiveMaintenancePlan plan, int n) =>
            AddInterval(plan.AnchorDate, plan.FrequencyUnit,
                plan.IntervalCount * n);

        private static int EstimateSteps(
            PreventiveMaintenancePlan plan, DateOnly last)
        {
            int days = last.DayNumber - plan.AnchorDate.DayNumber;
            int approxDaysPerStep = plan.FrequencyUnit switch
            {
                MaintenanceFrequencyUnit.Days => plan.IntervalCount,
                MaintenanceFrequencyUnit.Weeks => plan.IntervalCount * 7,
                MaintenanceFrequencyUnit.Months => plan.IntervalCount * 30,
                MaintenanceFrequencyUnit.Years => plan.IntervalCount * 365,
                _ => plan.IntervalCount
            };
            return Math.Max(0, days / Math.Max(1, approxDaysPerStep));
        }

        /// <summary>تصنيف استحقاق خطة في تاريخ فحص.</summary>
        public static MaintenanceOccurrence Evaluate(
            PreventiveMaintenancePlan plan, DateOnly asOf)
        {
            ValidatePlan(plan);
            DateOnly due = NextDueOn(plan);
            int daysUntil = due.DayNumber - asOf.DayNumber;
            int daysOverdue = Math.Max(0, -daysUntil);

            MaintenanceDueStatus status;
            if (!plan.IsActive)
                status = MaintenanceDueStatus.Inactive;
            else if (daysUntil > plan.LeadAlertDays)
                status = MaintenanceDueStatus.Upcoming;
            else if (daysUntil > 0)
                status = MaintenanceDueStatus.DueSoon;
            else if (daysUntil == 0)
                status = MaintenanceDueStatus.DueToday;
            else if (daysOverdue <= plan.GraceDays)
                status = MaintenanceDueStatus.InGracePeriod;
            else
                status = MaintenanceDueStatus.Overdue;

            return new MaintenanceOccurrence(
                plan.Id, due, status, daysUntil, daysOverdue);
        }

        /// <summary>
        /// مواعيد الجدول الثابت الواقعة في [from, to] شاملة
        /// الطرفين، مرتبة. لسياسة «من التنفيذ» لا جدول مستقبلي
        /// مؤكدًا بعد أول موعد، فيُعاد الموعد التالي وحده إن وقع
        /// في الفترة — بصراحة، لا مواعيد متخيلة.
        /// </summary>
        public static IReadOnlyList<DateOnly> OccurrencesBetween(
            PreventiveMaintenancePlan plan, DateOnly from, DateOnly to)
        {
            ValidatePlan(plan);
            if (to < from)
                throw new ArgumentException(
                    "نهاية الفترة قبل بدايتها.", nameof(to));

            var result = new List<DateOnly>();
            if (!plan.IsActive)
                return result;

            if (plan.Policy == MaintenanceReschedulePolicy.FromCompletion)
            {
                DateOnly next = NextDueOn(plan);
                if (next >= from && next <= to)
                    result.Add(next);
                return result;
            }

            // أول n موعده >= from (تقدير ثم ضبط).
            int n = 0;
            if (from > plan.AnchorDate)
            {
                n = EstimateSteps(plan, from);
                while (OccurrenceAt(plan, n) < from) n++;
                while (n > 0 && OccurrenceAt(plan, n - 1) >= from) n--;
            }

            while (true)
            {
                DateOnly due = OccurrenceAt(plan, n);
                if (due > to)
                    break;
                result.Add(due);
                if (result.Count > MaxOccurrencesPerCall)
                    throw new OwnersGovernanceException(
                        "عدد مواعيد الصيانة في الفترة يتجاوز السقف " +
                        $"{MaxOccurrencesPerCall}؛ ضيّق الفترة أو " +
                        "راجع دورية الخطة.");
                n++;
            }
            return result;
        }

        /// <summary>
        /// فحص تسجيل تنفيذ: لا تنفيذ مستقبلي بالنسبة لتاريخ
        /// الفحص، ولا تكلفة سالبة، وبنود قائمة الفحص الإلزامية
        /// كلها منجزة (مقارنة بلا حساسية لحالة الأحرف/المسافات).
        /// </summary>
        public static IReadOnlyList<GovernanceIssue> ValidateCompletion(
            PreventiveMaintenancePlan plan,
            MaintenanceCompletion completion,
            DateOnly asOf)
        {
            ValidatePlan(plan);
            ArgumentNullException.ThrowIfNull(completion);
            var issues = new List<GovernanceIssue>();

            if (completion.PlanId != plan.Id)
                issues.Add(new("MAINTENANCE_PLAN_MISMATCH",
                    "التنفيذ مرتبط بخطة صيانة أخرى."));
            if (completion.CompletedOn > asOf)
                issues.Add(new("MAINTENANCE_COMPLETION_FUTURE",
                    "تاريخ تنفيذ الصيانة في المستقبل."));
            if (completion.ActualCost is < 0m)
                issues.Add(new("MAINTENANCE_COST_NEGATIVE",
                    "التكلفة الفعلية للصيانة لا تكون سالبة."));

            var required = (plan.ChecklistItems ??
                            Array.Empty<string>())
                .Where(i => !string.IsNullOrWhiteSpace(i))
                .Select(i => i.Trim())
                .ToList();
            var done = new HashSet<string>(
                (completion.CompletedChecklistItems ??
                 Array.Empty<string>())
                    .Where(i => !string.IsNullOrWhiteSpace(i))
                    .Select(i => i.Trim()),
                StringComparer.OrdinalIgnoreCase);
            foreach (string item in required.Where(i => !done.Contains(i)))
                issues.Add(new("MAINTENANCE_CHECKLIST_INCOMPLETE",
                    $"بند فحص إلزامي غير منجز: {item}"));

            return issues;
        }

        /// <summary>
        /// انحراف تكلفة تنفيذ عن تقدير الخطة: الفعلي ناقص
        /// التقديري ونسبته، أو null إن غاب أحدهما — لا صفر
        /// متخيل يخفي غياب البيانات.
        /// </summary>
        public static (decimal Difference, decimal? Percent)?
            CostVariance(PreventiveMaintenancePlan plan,
                MaintenanceCompletion completion)
        {
            ArgumentNullException.ThrowIfNull(plan);
            ArgumentNullException.ThrowIfNull(completion);
            if (!plan.EstimatedCost.HasValue ||
                !completion.ActualCost.HasValue)
                return null;
            decimal difference =
                completion.ActualCost.Value - plan.EstimatedCost.Value;
            decimal? percent = plan.EstimatedCost.Value != 0m
                ? difference / plan.EstimatedCost.Value
                : null;
            return (difference, percent);
        }

        /// <summary>
        /// الخطط المستحقة/المتأخرة (شاملة داخل السماح وقريبة
        /// الاستحقاق بحسب مهلة التنبيه) مرتبة بالأشد تأخرًا ثم
        /// الأقرب موعدًا — قائمة عمل الصيانة لليوم.
        /// </summary>
        public static IReadOnlyList<MaintenanceOccurrence> DueWorklist(
            IEnumerable<PreventiveMaintenancePlan> plans, DateOnly asOf)
        {
            ArgumentNullException.ThrowIfNull(plans);
            return plans
                .Select(p => Evaluate(p, asOf))
                .Where(o => o.Status is MaintenanceDueStatus.Overdue
                    or MaintenanceDueStatus.InGracePeriod
                    or MaintenanceDueStatus.DueToday
                    or MaintenanceDueStatus.DueSoon)
                .OrderByDescending(o => o.DaysOverdue)
                .ThenBy(o => o.DueOn)
                .ThenBy(o => o.PlanId)
                .ToList();
        }
    }
}
