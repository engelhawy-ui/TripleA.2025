
namespace SimpleAccountingAppNew.Services.OfficeOperations
{
    // ================= المعدات والصيانة الدورية =================

    public enum MaintenanceDueState
    {
        Ok = 0,        // غير مستحقة
        DueSoon = 1,   // داخل مهلة التنبيه الصريحة
        Overdue = 2    // مستحقة/متأخرة
    }

    public enum MaintenanceWorkOrderStatus
    {
        Open = 0,        // مفتوح
        InProgress = 1,  // جارٍ
        Completed = 2,   // منجز
        Cancelled = 3    // ملغي
    }

    /// <summary>
    /// خطة صيانة دورية لمعدة: فاصل بالأيام و/أو بعدّاد التشغيل
    /// (ساعات/كيلومترات كما تُدخل) — أحدهما على الأقل، وأيهما
    /// يتحقق أولًا يستحق. مهلة التنبيه بالأيام وبوحدات العدّاد
    /// صريحة (صفر = لا تنبيه مبكر بقرار المُعدّ).
    /// </summary>
    public sealed record MaintenancePlan(
        string EquipmentCode,
        string TaskName,
        int? IntervalDays,
        decimal? IntervalMeterUnits,
        DateOnly LastDoneDate,
        decimal? LastDoneMeter,
        int LeadDays = 0,
        decimal LeadMeterUnits = 0m);

    public sealed record MaintenanceDueResult(
        OfficeValidation Validation,
        MaintenanceDueState State,
        DateOnly? NextDueDate,
        decimal? NextDueMeter,
        int? DaysRemaining,
        decimal? MeterRemaining,
        string Reason)
    {
        public bool IsValid => Validation.IsValid;
        public bool IsDue => State == MaintenanceDueState.Overdue;
    }

    /// <summary>سجل صيانة منجزة: تكلفة وتوقف كما أُدخلا.</summary>
    public sealed record MaintenanceRecord(
        string EquipmentCode,
        DateOnly Date,
        decimal Cost,
        decimal DowntimeHours,
        decimal? MeterReading = null);

    public sealed record EquipmentMaintenanceSummary(
        string EquipmentCode,
        int RecordCount,
        decimal TotalCost,
        decimal TotalDowntimeHours,
        DateOnly? LastDate);

    /// <summary>
    /// استحقاق الصيانة الدورية النقي: بالأيام وبالعدّاد معًا،
    /// وإنجاز يعيد ضبط آخر مرة، وملخص تكلفة/توقف، ونسبة إتاحة
    /// بمدخلات صريحة. لا تقويم عطلات ولا افتراضات تشغيل.
    /// </summary>
    public static class EquipmentMaintenanceLogic
    {
        public static OfficeValidation ValidatePlan(MaintenancePlan plan)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(plan.EquipmentCode))
                errors.Add("خطة الصيانة: كود المعدة مطلوب.");
            if (string.IsNullOrWhiteSpace(plan.TaskName))
                errors.Add("خطة الصيانة: اسم المهمة مطلوب.");
            if (!plan.IntervalDays.HasValue && !plan.IntervalMeterUnits.HasValue)
                errors.Add("خطة الصيانة: يلزم فاصل بالأيام أو بعدّاد التشغيل على الأقل.");
            if (plan.IntervalDays is <= 0)
                errors.Add("خطة الصيانة: فاصل الأيام يجب أن يكون أكبر من صفر.");
            if (plan.IntervalMeterUnits is <= 0m)
                errors.Add("خطة الصيانة: فاصل العدّاد يجب أن يكون أكبر من صفر.");
            if (plan.IntervalMeterUnits.HasValue && !plan.LastDoneMeter.HasValue)
                errors.Add("خطة الصيانة: فاصل العدّاد يحتاج قراءة عدّاد آخر صيانة.");
            if (plan.LeadDays < 0 || plan.LeadMeterUnits < 0m)
                errors.Add("خطة الصيانة: مهلة التنبيه لا تكون سالبة.");
            return OfficeValidation.From(errors);
        }

        public static MaintenanceDueResult EvaluateDue(
            MaintenancePlan plan, DateOnly asOf, decimal? currentMeter = null)
        {
            var validation = ValidatePlan(plan);
            if (!validation.IsValid)
                return new MaintenanceDueResult(
                    validation, MaintenanceDueState.Ok,
                    null, null, null, null, "خطة غير صالحة.");

            DateOnly? nextDate = plan.IntervalDays.HasValue
                ? plan.LastDoneDate.AddDays(plan.IntervalDays.Value)
                : null;
            decimal? nextMeter = plan.IntervalMeterUnits.HasValue
                ? plan.LastDoneMeter!.Value + plan.IntervalMeterUnits.Value
                : null;
            int? daysRemaining = nextDate.HasValue
                ? nextDate.Value.DayNumber - asOf.DayNumber
                : null;
            decimal? meterRemaining = nextMeter.HasValue && currentMeter.HasValue
                ? nextMeter.Value - currentMeter.Value
                : null;

            bool overdueByDate = daysRemaining is <= 0;
            bool overdueByMeter = meterRemaining is <= 0m;
            bool soonByDate = daysRemaining.HasValue
                && daysRemaining.Value > 0
                && daysRemaining.Value <= plan.LeadDays;
            bool soonByMeter = meterRemaining.HasValue
                && meterRemaining.Value > 0m
                && meterRemaining.Value <= plan.LeadMeterUnits;

            var state = overdueByDate || overdueByMeter
                ? MaintenanceDueState.Overdue
                : soonByDate || soonByMeter
                    ? MaintenanceDueState.DueSoon
                    : MaintenanceDueState.Ok;
            string reason = state switch
            {
                MaintenanceDueState.Overdue when overdueByDate && overdueByMeter
                    => "مستحقة بالأيام وبالعدّاد معًا.",
                MaintenanceDueState.Overdue when overdueByDate
                    => "مستحقة بمرور فاصل الأيام.",
                MaintenanceDueState.Overdue
                    => "مستحقة ببلوغ عدّاد التشغيل.",
                MaintenanceDueState.DueSoon
                    => "داخل مهلة التنبيه قبل الاستحقاق.",
                _ => "غير مستحقة بعد."
            };
            return new MaintenanceDueResult(
                OfficeValidation.Ok(), state, nextDate, nextMeter,
                daysRemaining, meterRemaining, reason);
        }

        /// <summary>
        /// إنجاز الصيانة يعيد ضبط آخر مرة. قراءة العدّاد لا تقل عن
        /// السابقة (عدّاد لا يرجع)، وتاريخ الإنجاز لا يتجاوز اليوم
        /// المرجعي المُمرَّر صراحة.
        /// </summary>
        public static (OfficeValidation, MaintenancePlan) Complete(
            MaintenancePlan plan,
            DateOnly doneDate,
            decimal? doneMeter,
            DateOnly asOf)
        {
            var errors = new List<string>();
            errors.AddRange(ValidatePlan(plan).Errors);
            if (doneDate > asOf)
                errors.Add("إنجاز الصيانة: التاريخ في المستقبل.");
            if (doneDate < plan.LastDoneDate)
                errors.Add("إنجاز الصيانة: التاريخ قبل آخر صيانة مسجلة.");
            if (plan.IntervalMeterUnits.HasValue)
            {
                if (!doneMeter.HasValue)
                    errors.Add("إنجاز الصيانة: قراءة العدّاد مطلوبة لهذه الخطة.");
                else if (plan.LastDoneMeter.HasValue
                         && doneMeter.Value < plan.LastDoneMeter.Value)
                    errors.Add("إنجاز الصيانة: قراءة العدّاد أقل من السابقة.");
            }
            if (errors.Count > 0)
                return (OfficeValidation.From(errors), plan);
            return (OfficeValidation.Ok(), plan with
            {
                LastDoneDate = doneDate,
                LastDoneMeter = doneMeter ?? plan.LastDoneMeter
            });
        }

        /// <summary>المواعيد القادمة بالأيام فقط لعدد مرات صريح.</summary>
        public static IReadOnlyList<DateOnly> NextDueDates(
            MaintenancePlan plan, int count)
        {
            if (!plan.IntervalDays.HasValue || count <= 0)
                return Array.Empty<DateOnly>();
            var dates = new List<DateOnly>();
            var next = plan.LastDoneDate;
            for (int i = 0; i < count; i++)
            {
                next = next.AddDays(plan.IntervalDays.Value);
                dates.Add(next);
            }
            return dates;
        }

        public static (OfficeValidation, MaintenanceWorkOrderStatus) TransitionWorkOrder(
            MaintenanceWorkOrderStatus current, MaintenanceWorkOrderStatus target)
        {
            bool allowed = (current, target) switch
            {
                (MaintenanceWorkOrderStatus.Open,
                    MaintenanceWorkOrderStatus.InProgress) => true,
                (MaintenanceWorkOrderStatus.Open,
                    MaintenanceWorkOrderStatus.Cancelled) => true,
                (MaintenanceWorkOrderStatus.InProgress,
                    MaintenanceWorkOrderStatus.Completed) => true,
                (MaintenanceWorkOrderStatus.InProgress,
                    MaintenanceWorkOrderStatus.Cancelled) => true,
                _ => false
            };
            return allowed
                ? (OfficeValidation.Ok(), target)
                : (OfficeValidation.Fail(
                    $"أمر الصيانة: انتقال غير مسموح من {current} إلى {target}."),
                   current);
        }

        public static EquipmentMaintenanceSummary Summarize(
            string equipmentCode, IReadOnlyList<MaintenanceRecord> records)
        {
            var mine = records
                .Where(r => r.EquipmentCode == equipmentCode)
                .ToList();
            return new EquipmentMaintenanceSummary(
                equipmentCode,
                mine.Count,
                OfficeMoney.Round2(mine.Sum(r => r.Cost)),
                mine.Sum(r => r.DowntimeHours),
                mine.Count == 0 ? null : mine.Max(r => r.Date));
        }

        /// <summary>
        /// نسبة الإتاحة % = (ساعات الفترة − التوقف)/ساعات الفترة،
        /// كلاهما صريح؛ فترة صفرية أو توقف أكبر منها خطأ إدخال.
        /// </summary>
        public static (OfficeValidation, decimal) AvailabilityPercent(
            decimal periodHours, decimal downtimeHours)
        {
            if (periodHours <= 0m)
                return (OfficeValidation.Fail("الإتاحة: ساعات الفترة يجب أن تكون أكبر من صفر."), 0m);
            if (downtimeHours < 0m || downtimeHours > periodHours)
                return (OfficeValidation.Fail("الإتاحة: التوقف خارج حدود الفترة."), 0m);
            return (OfficeValidation.Ok(),
                OfficeMoney.Round2((periodHours - downtimeHours) / periodHours * 100m));
        }
    }
}
