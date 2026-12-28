
namespace SimpleAccountingAppNew.Services.Plan4.Hr
{
    /// <summary>نوع الإجازة كما يصنّفه المكتب، بلا أثر مالي ضمني.</summary>
    public enum LeaveType
    {
        Annual,
        Sick,
        Unpaid,
        Emergency,
        Other
    }

    /// <summary>حالة طلب الإجازة.</summary>
    public enum LeaveStatus
    {
        Pending,
        Approved,
        Rejected,
        Cancelled
    }

    /// <summary>
    /// سياسة إجازة موظف لنوع واحد، وكل أرقامها مدخلة صراحة:
    /// الرصيد الافتتاحي، واستحقاق الفترة، والمرحّل من فترة سابقة
    /// وسقفه إن وُجد. لا يستنتج النظام أي استحقاق من القانون
    /// أو من نوع الإجازة.
    /// </summary>
    public sealed record LeavePolicy(
        string EmployeeId,
        LeaveType Type,
        decimal OpeningBalanceDays,
        decimal EntitlementDays,
        decimal CarriedOverDays = 0m,
        decimal? CarryOverCapDays = null,
        bool AllowNegativeBalance = false);

    /// <summary>
    /// طلب إجازة شامل الطرفين، مع نصف يوم اختياري في أول يوم
    /// و/أو آخر يوم (وإذا كان الطلب يومًا واحدًا فالنصفان معًا
    /// يعنيان يومًا كاملًا).
    /// </summary>
    public sealed record LeaveRequest(
        string Id,
        string EmployeeId,
        LeaveType Type,
        DateOnly From,
        DateOnly To,
        LeaveStatus Status = LeaveStatus.Pending,
        bool HalfDayAtStart = false,
        bool HalfDayAtEnd = false);

    /// <summary>رصيد إجازة محسوب من السياسة والطلبات.</summary>
    public sealed record LeaveBalance(
        string EmployeeId,
        LeaveType Type,
        decimal OpeningBalanceDays,
        decimal EntitlementDays,
        decimal CarriedOverAppliedDays,
        decimal CarriedOverForfeitedDays,
        decimal TakenApprovedDays,
        decimal PendingDays,
        decimal AvailableDays,
        decimal AvailableAfterPendingDays);

    /// <summary>نتيجة فحص إمكان اعتماد طلب إجازة.</summary>
    public sealed record LeaveApprovalCheck(
        bool CanApprove,
        decimal RequestedWorkingDays,
        decimal AvailableDays,
        IReadOnlyList<string> Errors);

    /// <summary>
    /// منطق الإجازات النقي: أيام عمل بحسب عطلة أسبوعية وعطلات
    /// رسمية مدخلة صراحة (لا افتراض لأيام الأسبوع)، ورصيد
    /// واستحقاق متراكم بمعدل مدخل، وتداخل واعتماد. بلا قاعدة
    /// بيانات ولا واجهة ولا أي أثر على الراتب هنا.
    /// </summary>
    public static class LeaveLogic
    {
        public static string TypeLabel(LeaveType type) => type switch
        {
            LeaveType.Annual => "اعتيادية",
            LeaveType.Sick => "مرضية",
            LeaveType.Unpaid => "بدون أجر",
            LeaveType.Emergency => "عارضة",
            _ => "أخرى"
        };

        public static string StatusLabel(LeaveStatus status) => status switch
        {
            LeaveStatus.Pending => "قيد الاعتماد",
            LeaveStatus.Approved => "معتمدة",
            LeaveStatus.Rejected => "مرفوضة",
            _ => "ملغاة"
        };

        /// <summary>
        /// أيام العمل في طلب: تُستبعد أيام العطلة الأسبوعية
        /// والعطلات الرسمية المدخلة، ويُحتسب نصف اليوم 0.5.
        /// </summary>
        public static decimal WorkingDays(
            LeaveRequest request,
            IReadOnlySet<DayOfWeek> weekendDays,
            IReadOnlySet<DateOnly>? holidays = null)
        {
            if (request.To < request.From)
                return 0m;
            var days = 0m;
            for (var date = request.From; date <= request.To;
                 date = date.AddDays(1))
            {
                if (weekendDays.Contains(date.DayOfWeek))
                    continue;
                if (holidays is not null && holidays.Contains(date))
                    continue;
                var value = 1m;
                if (date == request.From && request.HalfDayAtStart)
                    value -= 0.5m;
                if (date == request.To && request.HalfDayAtEnd)
                    value -= 0.5m;
                days += value;
            }
            return days;
        }

        /// <summary>هل يتداخل طلبان لنفس الموظف (شاملًا الطرفين)؟</summary>
        public static bool Overlaps(LeaveRequest a, LeaveRequest b) =>
            a.EmployeeId == b.EmployeeId
            && a.From <= b.To && b.From <= a.To;

        /// <summary>
        /// الاستحقاق المتراكم حتى تاريخ: أشهر مكتملة منذ التعيين
        /// × معدل أيام شهري مدخل صراحة، وبسقف مدخل إن وُجد.
        /// </summary>
        public static decimal AccruedDays(
            DateOnly hireDate,
            DateOnly asOf,
            decimal accrualDaysPerMonth,
            decimal? capDays = null)
        {
            if (asOf <= hireDate || accrualDaysPerMonth <= 0m)
                return 0m;
            var months = (asOf.Year - hireDate.Year) * 12
                + (asOf.Month - hireDate.Month);
            if (asOf.Day < hireDate.Day)
                months--;
            if (months <= 0)
                return 0m;
            var accrued = HrMoney.Round(months * accrualDaysPerMonth);
            return capDays is { } cap && accrued > cap ? cap : accrued;
        }

        /// <summary>
        /// رصيد نوع إجازة: افتتاحي + استحقاق + مرحّل (بسقفه
        /// المدخل، والزائد عنه يُعرض كساقط لا يُخفى) − معتمد.
        /// الطلبات المعلّقة لا تُخصم من المتاح لكن تُعرض منفصلة
        /// مع المتاح بعدها.
        /// </summary>
        public static LeaveBalance Balance(
            LeavePolicy policy,
            IEnumerable<LeaveRequest> requests,
            IReadOnlySet<DayOfWeek> weekendDays,
            IReadOnlySet<DateOnly>? holidays = null)
        {
            var carriedApplied = policy.CarryOverCapDays is { } cap
                ? Math.Min(policy.CarriedOverDays, cap)
                : policy.CarriedOverDays;
            var mine = requests
                .Where(r => r.EmployeeId == policy.EmployeeId
                    && r.Type == policy.Type)
                .ToList();
            var taken = mine
                .Where(r => r.Status == LeaveStatus.Approved)
                .Sum(r => WorkingDays(r, weekendDays, holidays));
            var pending = mine
                .Where(r => r.Status == LeaveStatus.Pending)
                .Sum(r => WorkingDays(r, weekendDays, holidays));
            var available = policy.OpeningBalanceDays
                + policy.EntitlementDays + carriedApplied - taken;
            return new LeaveBalance(
                policy.EmployeeId,
                policy.Type,
                policy.OpeningBalanceDays,
                policy.EntitlementDays,
                carriedApplied,
                policy.CarriedOverDays - carriedApplied,
                taken,
                pending,
                available,
                available - pending);
        }

        /// <summary>
        /// فحص اعتماد طلب معلّق: صلاحية التواريخ، وعدم التداخل
        /// مع إجازة معتمدة لنفس الموظف (أي نوع)، وكفاية الرصيد
        /// ما لم تسمح السياسة المدخلة برصيد سالب.
        /// </summary>
        public static LeaveApprovalCheck CheckApproval(
            LeavePolicy policy,
            LeaveRequest request,
            IEnumerable<LeaveRequest> existing,
            IReadOnlySet<DayOfWeek> weekendDays,
            IReadOnlySet<DateOnly>? holidays = null)
        {
            var errors = new List<string>();
            var others = existing
                .Where(r => r.Id != request.Id)
                .ToList();
            if (request.EmployeeId != policy.EmployeeId
                || request.Type != policy.Type)
                errors.Add("الطلب لا يطابق سياسة الإجازة.");
            if (request.To < request.From)
                errors.Add("نهاية الإجازة قبل بدايتها.");
            if (request.Status != LeaveStatus.Pending)
                errors.Add("لا يُعتمد إلا طلب قيد الاعتماد.");

            var requested = WorkingDays(request, weekendDays, holidays);
            if (requested <= 0m && request.To >= request.From)
                errors.Add("الطلب لا يضم أي يوم عمل.");

            foreach (var other in others.Where(
                r => r.Status == LeaveStatus.Approved
                    && Overlaps(request, r)))
            {
                errors.Add(
                    $"يتداخل مع إجازة معتمدة ({other.Id}) "
                    + $"من {other.From:yyyy-MM-dd} "
                    + $"إلى {other.To:yyyy-MM-dd}.");
            }

            var balance = Balance(policy, others, weekendDays, holidays);
            if (!policy.AllowNegativeBalance
                && requested > balance.AvailableDays)
            {
                errors.Add(
                    $"الرصيد المتاح {balance.AvailableDays} يوم "
                    + $"أقل من المطلوب {requested} يوم.");
            }

            return new LeaveApprovalCheck(
                errors.Count == 0,
                requested,
                balance.AvailableDays,
                errors);
        }

        /// <summary>أخطاء تحقق السياسات والطلبات بالعربية.</summary>
        public static IReadOnlyList<string> Validate(
            IEnumerable<LeavePolicy> policies,
            IEnumerable<LeaveRequest> requests)
        {
            var errors = new List<string>();
            foreach (var policy in policies)
            {
                if (string.IsNullOrWhiteSpace(policy.EmployeeId))
                    errors.Add("معرف الموظف مطلوب في سياسة الإجازة.");
                if (policy.EntitlementDays < 0m)
                    errors.Add(
                        $"استحقاق الإجازة لا يكون سالبًا ({policy.EmployeeId}).");
                if (policy.CarriedOverDays < 0m)
                    errors.Add(
                        $"المرحّل لا يكون سالبًا ({policy.EmployeeId}).");
                if (policy.CarryOverCapDays is < 0m)
                    errors.Add(
                        $"سقف الترحيل لا يكون سالبًا ({policy.EmployeeId}).");
            }
            var list = requests.ToList();
            foreach (var group in list.GroupBy(r => r.Id)
                         .Where(g => g.Count() > 1))
                errors.Add($"معرف طلب إجازة مكرر ({group.Key}).");
            foreach (var request in list)
            {
                if (string.IsNullOrWhiteSpace(request.Id))
                    errors.Add("معرف طلب الإجازة مطلوب.");
                if (string.IsNullOrWhiteSpace(request.EmployeeId))
                    errors.Add($"معرف الموظف مطلوب ({request.Id}).");
                if (request.To < request.From)
                    errors.Add(
                        $"نهاية الإجازة قبل بدايتها ({request.Id}).");
            }
            return errors;
        }
    }
}
