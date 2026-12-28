
namespace SimpleAccountingAppNew.Services.Plan4.Hr
{
    /// <summary>تصنيف ساعات المهندس في جدول الساعات.</summary>
    public enum HrTimeCategory
    {
        /// <summary>ساعات مشروع قابلة للفوترة.</summary>
        Billable,
        /// <summary>ساعات مشروع غير قابلة للفوترة.</summary>
        ProjectNonBillable,
        /// <summary>إدارة وأعمال داخلية.</summary>
        Internal,
        /// <summary>تدريب وتطوير.</summary>
        Training,
        /// <summary>إجازة ضمن ساعات الفترة.</summary>
        Leave
    }

    /// <summary>
    /// سجل ساعات مهندس: مشروع اختياري (إلزامي للقابل للفوترة)،
    /// وسعر فوترة ساعة اختياري مدخل صراحة — بلا سعر لا تُحسب
    /// قيمة فوترة ولا يُخترع سعر.
    /// </summary>
    public sealed record HrTimesheetEntry(
        string Id,
        string EmployeeId,
        DateOnly Date,
        string? ProjectId,
        HrTimeCategory Category,
        decimal Hours,
        decimal? BillingRate = null)
    {
        /// <summary>قيمة الفوترة إن أُدخل سعرها وكانت قابلة لها.</summary>
        public decimal BillableValue =>
            Category == HrTimeCategory.Billable
            && BillingRate is { } rate
                ? HrMoney.Round(Hours * rate)
                : 0m;
    }

    /// <summary>
    /// طاقة مهندس لفترة وتكلفته الكلية على المكتب، وكلاهما
    /// مدخل صراحة: لا افتراض لساعات يوم أو أيام فترة، وتكلفة
    /// التوظيف تأتي من قسيمة الراتب (إجمالي + تكاليف مكتب
    /// مدخلة) أو أي رقم يمرّره المكتب.
    /// </summary>
    public sealed record EngineerCapacity(
        string EmployeeId,
        string EmployeeName,
        decimal CapacityHours,
        decimal EmploymentCost);

    /// <summary>
    /// ملخص استغلال مهندس وتكلفة ساعته: الاستغلال = القابل
    /// للفوترة ÷ الطاقة المدخلة، وتكلفة الساعة على الطاقة،
    /// وتكلفة الساعة القابلة للفوترة (فارغة إن لا ساعات مفوترة).
    /// </summary>
    public sealed record EngineerUtilization(
        string EmployeeId,
        string EmployeeName,
        decimal CapacityHours,
        decimal LoggedHours,
        decimal BillableHours,
        decimal ProjectNonBillableHours,
        decimal InternalHours,
        decimal TrainingHours,
        decimal LeaveHours,
        decimal IdleHours,
        decimal UtilizationPercent,
        decimal LoggedPercent,
        decimal EmploymentCost,
        decimal? HourlyCostOnCapacity,
        decimal? CostPerBillableHour,
        decimal BillableValue,
        decimal? MarginOnBillableValue);

    /// <summary>حصة مشروع من تكلفة مهندس موزعة بالساعات.</summary>
    public sealed record ProjectCostAllocation(
        string ProjectId,
        decimal Hours,
        decimal AllocatedCost);

    /// <summary>
    /// منطق جداول ساعات المهندسين النقي: استغلال مقابل طاقة
    /// مدخلة، وتكلفة ساعة من تكلفة توظيف مدخلة، وتوزيع تكلفة
    /// المهندس على المشاريع بنسبة الساعات مع تسوية تقريب
    /// تجعل مجموع الحصص مساويًا للتكلفة تمامًا.
    /// </summary>
    public static class HrTimesheetLogic
    {
        /// <summary>مفتاح حصة الساعات بلا مشروع في التوزيع.</summary>
        public const string NoProjectKey = "(بلا مشروع)";

        public static string CategoryLabel(HrTimeCategory category) =>
            category switch
            {
                HrTimeCategory.Billable => "قابل للفوترة",
                HrTimeCategory.ProjectNonBillable =>
                    "مشروع غير قابل للفوترة",
                HrTimeCategory.Internal => "داخلي/إداري",
                HrTimeCategory.Training => "تدريب",
                _ => "إجازة"
            };

        /// <summary>السجلات داخل فترة شاملة الطرفين مرتبة بالتاريخ.</summary>
        public static IReadOnlyList<HrTimesheetEntry> InPeriod(
            IEnumerable<HrTimesheetEntry> entries,
            DateOnly from,
            DateOnly to) =>
            entries
                .Where(e => e.Date >= from && e.Date <= to)
                .OrderBy(e => e.Date)
                .ThenBy(e => e.EmployeeId)
                .ToList();

        private static decimal HoursOf(
            IEnumerable<HrTimesheetEntry> entries,
            HrTimeCategory category) =>
            entries.Where(e => e.Category == category).Sum(e => e.Hours);

        /// <summary>
        /// ملخص مهندس واحد من طاقته المدخلة وسجلاته. الساعات
        /// الخاملة = الطاقة − المسجّل، وسالبها يعني تجاوز
        /// الطاقة (إضافي) ويُعرض كما هو.
        /// </summary>
        public static EngineerUtilization SummarizeEngineer(
            EngineerCapacity capacity,
            IEnumerable<HrTimesheetEntry> entries)
        {
            var mine = entries
                .Where(e => e.EmployeeId == capacity.EmployeeId)
                .ToList();
            var logged = mine.Sum(e => e.Hours);
            var billable = HoursOf(mine, HrTimeCategory.Billable);
            var billableValue = HrMoney.Round(
                mine.Sum(e => e.BillableValue));
            // الهامش لا يُحسب إلا إذا كان لكل ساعة مفوترة سعر
            // مدخل، وإلا كان ناقصًا مضلّلًا.
            var billableEntries = mine
                .Where(e => e.Category == HrTimeCategory.Billable)
                .ToList();
            var hasBillingRate = billableEntries.Count > 0
                && billableEntries.All(e => e.BillingRate is not null);
            return new EngineerUtilization(
                capacity.EmployeeId,
                capacity.EmployeeName,
                capacity.CapacityHours,
                logged,
                billable,
                HoursOf(mine, HrTimeCategory.ProjectNonBillable),
                HoursOf(mine, HrTimeCategory.Internal),
                HoursOf(mine, HrTimeCategory.Training),
                HoursOf(mine, HrTimeCategory.Leave),
                capacity.CapacityHours - logged,
                capacity.CapacityHours > 0m
                    ? HrMoney.Round(
                        billable / capacity.CapacityHours * 100m)
                    : 0m,
                capacity.CapacityHours > 0m
                    ? HrMoney.Round(
                        logged / capacity.CapacityHours * 100m)
                    : 0m,
                HrMoney.Round(capacity.EmploymentCost),
                capacity.CapacityHours > 0m
                    ? HrMoney.Round(
                        capacity.EmploymentCost / capacity.CapacityHours)
                    : null,
                billable > 0m
                    ? HrMoney.Round(capacity.EmploymentCost / billable)
                    : null,
                billableValue,
                hasBillingRate
                    ? HrMoney.Round(
                        billableValue - capacity.EmploymentCost)
                    : null);
        }

        /// <summary>
        /// ملخصات كل المهندسين مرتبة بالأعلى استغلالًا ثم
        /// الأعلى تكلفة ساعة قابلة للفوترة.
        /// </summary>
        public static IReadOnlyList<EngineerUtilization> SummarizeAll(
            IEnumerable<EngineerCapacity> capacities,
            IEnumerable<HrTimesheetEntry> entries)
        {
            var list = entries.ToList();
            return capacities
                .Select(c => SummarizeEngineer(c, list))
                .OrderByDescending(s => s.UtilizationPercent)
                .ThenByDescending(s => s.CostPerBillableHour ?? 0m)
                .ToList();
        }

        /// <summary>
        /// توزيع تكلفة مهندس على المشاريع بنسبة ساعات كل مشروع
        /// من إجمالي ساعاته المسجلة (ساعات بلا مشروع حصة
        /// مستقلة). تُسوّى فروق التقريب على أكبر حصة حتى
        /// يساوي مجموع الحصص التكلفة تمامًا. بلا ساعات مسجلة
        /// لا توزيع.
        /// </summary>
        public static IReadOnlyList<ProjectCostAllocation>
            AllocateEmploymentCost(
                EngineerCapacity capacity,
                IEnumerable<HrTimesheetEntry> entries)
        {
            var mine = entries
                .Where(e => e.EmployeeId == capacity.EmployeeId)
                .ToList();
            var totalHours = mine.Sum(e => e.Hours);
            if (totalHours <= 0m)
                return Array.Empty<ProjectCostAllocation>();

            var totalCost = HrMoney.Round(capacity.EmploymentCost);
            var allocations = mine
                .GroupBy(e => string.IsNullOrWhiteSpace(e.ProjectId)
                    ? NoProjectKey
                    : e.ProjectId!)
                .Select(g => new ProjectCostAllocation(
                    g.Key,
                    g.Sum(e => e.Hours),
                    HrMoney.Round(
                        totalCost * g.Sum(e => e.Hours) / totalHours)))
                .OrderByDescending(a => a.AllocatedCost)
                .ThenBy(a => a.ProjectId)
                .ToList();

            var drift = HrMoney.Round(
                totalCost - allocations.Sum(a => a.AllocatedCost));
            if (drift != 0m && allocations.Count > 0)
            {
                var first = allocations[0];
                allocations[0] = first with
                {
                    AllocatedCost = HrMoney.Round(
                        first.AllocatedCost + drift)
                };
            }
            return allocations;
        }

        /// <summary>
        /// تكلفة ساعات مشروع لمهندس بسعر ساعة مدخل صراحة
        /// (مثل تكلفة الساعة المحسوبة من طاقته) — لا سعر ضمني.
        /// </summary>
        public static decimal ProjectHoursCost(
            IEnumerable<HrTimesheetEntry> entries,
            string employeeId,
            string projectId,
            decimal hourlyCost) =>
            HrMoney.Round(entries
                .Where(e => e.EmployeeId == employeeId
                    && e.ProjectId == projectId)
                .Sum(e => e.Hours) * hourlyCost);

        /// <summary>أخطاء التحقق بالعربية.</summary>
        public static IReadOnlyList<string> Validate(
            IEnumerable<EngineerCapacity> capacities,
            IEnumerable<HrTimesheetEntry> entries)
        {
            var errors = new List<string>();
            var capacityList = capacities.ToList();
            foreach (var group in capacityList
                         .GroupBy(c => c.EmployeeId)
                         .Where(g => g.Count() > 1))
                errors.Add($"طاقة مكررة للمهندس {group.Key}.");
            foreach (var capacity in capacityList)
            {
                if (string.IsNullOrWhiteSpace(capacity.EmployeeId))
                    errors.Add("معرف المهندس مطلوب في الطاقة.");
                if (capacity.CapacityHours <= 0m)
                    errors.Add(
                        "طاقة المهندس بالساعات يجب أن تكون موجبة "
                        + $"ومدخلة ({capacity.EmployeeId}).");
                if (capacity.EmploymentCost < 0m)
                    errors.Add(
                        $"تكلفة التوظيف لا تكون سالبة ({capacity.EmployeeId}).");
            }

            var list = entries.ToList();
            foreach (var group in list.GroupBy(e => e.Id)
                         .Where(g => g.Count() > 1))
                errors.Add($"معرف سجل ساعات مكرر ({group.Key}).");
            foreach (var entry in list)
            {
                if (string.IsNullOrWhiteSpace(entry.Id))
                    errors.Add("معرف سجل الساعات مطلوب.");
                if (string.IsNullOrWhiteSpace(entry.EmployeeId))
                    errors.Add($"معرف المهندس مطلوب ({entry.Id}).");
                if (entry.Hours <= 0m || entry.Hours > 24m)
                    errors.Add(
                        $"ساعات السجل بين صفر و24 ({entry.Id}).");
                if (entry.Category == HrTimeCategory.Billable
                    && string.IsNullOrWhiteSpace(entry.ProjectId))
                {
                    errors.Add(
                        "الساعات القابلة للفوترة تحتاج مشروعًا "
                        + $"({entry.Id}).");
                }
                if (entry.BillingRate is < 0m)
                    errors.Add(
                        $"سعر فوترة الساعة لا يكون سالبًا ({entry.Id}).");
                if (entry.BillingRate is not null
                    && entry.Category != HrTimeCategory.Billable)
                {
                    errors.Add(
                        "سعر الفوترة للساعات القابلة للفوترة فقط "
                        + $"({entry.Id}).");
                }
            }
            foreach (var day in list.GroupBy(
                         e => (e.EmployeeId, e.Date)))
            {
                if (day.Sum(e => e.Hours) > 24m)
                {
                    errors.Add(
                        $"ساعات {day.Key.EmployeeId} في "
                        + $"{day.Key.Date:yyyy-MM-dd} تتجاوز 24 ساعة.");
                }
            }
            return errors;
        }
    }
}
