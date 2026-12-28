
namespace SimpleAccountingAppNew.Services.CommercialOperations
{
    /// <summary>
    /// سجل ساعات عمل يومي (بيانات فقط): ساعات كلية ومنها قابلة
    /// للفوترة، وتكلفة الساعة على المكتب وسعر فوترتها اختياريًا.
    /// </summary>
    public sealed record TimesheetEntry(
        string Id,
        string EmployeeName,
        DateOnly Date,
        string ProjectName,
        decimal Hours,
        decimal BillableHours,
        decimal HourlyCost,
        decimal? BillingRate = null)
    {
        public decimal NonBillableHours => Hours - BillableHours;

        /// <summary>تكلفة الساعات على المكتب.</summary>
        public decimal Cost =>
            CommercialMoney.Round(Hours * HourlyCost);

        /// <summary>قيمة الساعات القابلة للفوترة إن عُرف سعرها.</summary>
        public decimal BillableValue => BillingRate is { } rate
            ? CommercialMoney.Round(BillableHours * rate)
            : 0m;
    }

    /// <summary>ملخص ساعات موظف ونسبة استغلاله وتكلفة ساعته.</summary>
    public sealed record EmployeeTimesheetSummary(
        string EmployeeName,
        decimal TotalHours,
        decimal BillableHours,
        decimal NonBillableHours,
        decimal UtilizationPercent,
        decimal TotalCost,
        decimal BillableValue,
        decimal? AverageHourlyCost,
        decimal? CostPerBillableHour);

    /// <summary>ملخص ساعات مشروع وتكلفته.</summary>
    public sealed record ProjectTimesheetSummary(
        string ProjectName,
        decimal TotalHours,
        decimal BillableHours,
        decimal UtilizationPercent,
        decimal TotalCost,
        decimal BillableValue,
        int EmployeeCount);

    /// <summary>
    /// منطق جداول الساعات النقي: تجميع بالموظف والمشروع، نسبة
    /// استغلال (قابل للفوترة ÷ الكلي)، وتكلفة ساعة متوسطة
    /// وتكلفة الساعة القابلة للفوترة. كل القيم decimal.
    /// </summary>
    public static class TimesheetLogic
    {
        /// <summary>نسبة الاستغلال، وصفر إن لا ساعات.</summary>
        public static decimal UtilizationPercent(
            decimal totalHours, decimal billableHours) =>
            totalHours <= 0m
                ? 0m
                : CommercialMoney.Round(billableHours / totalHours * 100m);

        /// <summary>وصف عربي لمستوى الاستغلال.</summary>
        public static string UtilizationLabel(decimal percent) =>
            percent switch
            {
                < 50m => "منخفض",
                < 75m => "متوسط",
                <= 90m => "جيد",
                _ => "مرتفع جدًا"
            };

        /// <summary>
        /// أخطاء التحقق بالعربية: كل سجل على حدة، ثم مجموع ساعات
        /// الموظف في اليوم الواحد لا يتجاوز 24 ساعة.
        /// </summary>
        public static IReadOnlyList<string> Validate(
            IEnumerable<TimesheetEntry> entries)
        {
            var list = entries.ToList();
            var errors = new List<string>();
            foreach (var entry in list)
            {
                if (string.IsNullOrWhiteSpace(entry.Id))
                    errors.Add("معرف سجل الساعات مطلوب.");
                if (string.IsNullOrWhiteSpace(entry.EmployeeName))
                    errors.Add("اسم الموظف مطلوب.");
                if (string.IsNullOrWhiteSpace(entry.ProjectName))
                    errors.Add("اسم المشروع مطلوب.");
                if (entry.Hours <= 0m || entry.Hours > 24m)
                    errors.Add(
                        $"ساعات السجل بين صفر و24 ({entry.Id}).");
                if (entry.BillableHours < 0m
                    || entry.BillableHours > entry.Hours)
                    errors.Add(
                        "الساعات القابلة للفوترة لا تتجاوز الكلية "
                        + $"({entry.Id}).");
                if (entry.HourlyCost < 0m)
                    errors.Add(
                        $"تكلفة الساعة لا تكون سالبة ({entry.Id}).");
                if (entry.BillingRate is < 0m)
                    errors.Add(
                        $"سعر فوترة الساعة لا يكون سالبًا ({entry.Id}).");
            }
            foreach (var day in list.GroupBy(
                e => (e.EmployeeName, e.Date)))
            {
                if (day.Sum(e => e.Hours) > 24m)
                    errors.Add(
                        $"ساعات {day.Key.EmployeeName} في "
                        + $"{day.Key.Date:yyyy-MM-dd} تتجاوز 24 ساعة.");
            }
            return errors;
        }

        /// <summary>السجلات داخل فترة شاملة الطرفين.</summary>
        public static IReadOnlyList<TimesheetEntry> InPeriod(
            IEnumerable<TimesheetEntry> entries,
            DateOnly from, DateOnly to) =>
            entries
                .Where(e => e.Date >= from && e.Date <= to)
                .OrderBy(e => e.Date)
                .ThenBy(e => e.EmployeeName)
                .ToList();

        /// <summary>
        /// ملخص كل موظف مرتبًا بالأعلى استغلالًا ثم الأكثر ساعات.
        /// تكلفة الساعة القابلة للفوترة فارغة إن لا ساعات مفوترة.
        /// </summary>
        public static IReadOnlyList<EmployeeTimesheetSummary>
            SummarizeByEmployee(IEnumerable<TimesheetEntry> entries) =>
            entries
                .GroupBy(e => e.EmployeeName)
                .Select(group =>
                {
                    var total = group.Sum(e => e.Hours);
                    var billable = group.Sum(e => e.BillableHours);
                    var cost = CommercialMoney.Round(
                        group.Sum(e => e.Cost));
                    return new EmployeeTimesheetSummary(
                        group.Key,
                        total,
                        billable,
                        total - billable,
                        UtilizationPercent(total, billable),
                        cost,
                        CommercialMoney.Round(
                            group.Sum(e => e.BillableValue)),
                        total > 0m
                            ? CommercialMoney.Round(cost / total)
                            : null,
                        billable > 0m
                            ? CommercialMoney.Round(cost / billable)
                            : null);
                })
                .OrderByDescending(s => s.UtilizationPercent)
                .ThenByDescending(s => s.TotalHours)
                .ToList();

        /// <summary>ملخص كل مشروع مرتبًا بالأعلى تكلفة.</summary>
        public static IReadOnlyList<ProjectTimesheetSummary>
            SummarizeByProject(IEnumerable<TimesheetEntry> entries) =>
            entries
                .GroupBy(e => e.ProjectName)
                .Select(group =>
                {
                    var total = group.Sum(e => e.Hours);
                    var billable = group.Sum(e => e.BillableHours);
                    return new ProjectTimesheetSummary(
                        group.Key,
                        total,
                        billable,
                        UtilizationPercent(total, billable),
                        CommercialMoney.Round(group.Sum(e => e.Cost)),
                        CommercialMoney.Round(
                            group.Sum(e => e.BillableValue)),
                        group.Select(e => e.EmployeeName)
                            .Distinct().Count());
                })
                .OrderByDescending(s => s.TotalCost)
                .ToList();
    }
}
