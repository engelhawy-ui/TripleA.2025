
namespace SimpleAccountingAppNew.Services.Plan4.Hr
{
    /// <summary>
    /// نوع بند الراتب: استحقاق يضاف، أو استقطاع يخصم من
    /// الموظف، أو تكلفة على المكتب لا تمس صافي الموظف.
    /// </summary>
    public enum PayrollLineKind
    {
        Earning,
        Deduction,
        EmployerCost
    }

    /// <summary>
    /// بند راتب مدخل صراحة بالكامل: إما مبلغ ثابت، أو نسبة
    /// مئوية مدخلة من مبلغ أساس مدخل. لا يولّد النظام أي بند
    /// من عنده — لا تأمينات ولا ضرائب ولا أي نسبة مفترضة؛
    /// فإذا لم يُدخل بند لم يظهر ولم يؤثر.
    /// </summary>
    public sealed record PayrollLine(
        string Label,
        PayrollLineKind Kind,
        decimal? FixedAmount = null,
        decimal? Percent = null,
        decimal? PercentBaseAmount = null)
    {
        /// <summary>قيمة البند المحسوبة من مدخلاته الصريحة فقط.</summary>
        public decimal Amount => FixedAmount is { } fixedAmount
            ? HrMoney.Round(fixedAmount)
            : HrMoney.PercentOf(
                PercentBaseAmount ?? 0m, Percent ?? 0m);
    }

    /// <summary>مدخلات راتب موظف لفترة واحدة.</summary>
    public sealed record PayrollInput(
        string EmployeeId,
        string EmployeeName,
        string PeriodLabel,
        decimal BaseSalary,
        IReadOnlyList<PayrollLine> Lines);

    /// <summary>
    /// قسيمة راتب محسوبة: الإجمالي = الأساسي + الاستحقاقات،
    /// والصافي = الإجمالي − الاستقطاعات المدخلة فقط، وتكلفة
    /// المكتب الكلية = الإجمالي + تكاليف المكتب المدخلة.
    /// </summary>
    public sealed record Payslip(
        string EmployeeId,
        string EmployeeName,
        string PeriodLabel,
        decimal BaseSalary,
        IReadOnlyList<PayrollLine> Lines,
        decimal TotalEarnings,
        decimal GrossPay,
        decimal TotalDeductions,
        decimal NetPay,
        decimal TotalEmployerCosts,
        decimal TotalEmploymentCost,
        bool HasNegativeNet);

    /// <summary>إجماليات مسيّر رواتب فترة.</summary>
    public sealed record PayrollRunSummary(
        string PeriodLabel,
        int EmployeeCount,
        decimal TotalGross,
        decimal TotalDeductions,
        decimal TotalNet,
        decimal TotalEmployerCosts,
        decimal TotalEmploymentCost,
        decimal? AverageNet,
        int NegativeNetCount);

    /// <summary>
    /// منطق الرواتب النقي باستقطاعات مدخلة صريحة لا مخترعة.
    /// البنود المركّبة (إضافي، إجازة بدون أجر، تناسب فترة)
    /// تُبنى بمساعدات تأخذ كل معدلاتها ومقسماتها مدخلة،
    /// فلا يوجد معدل ساعة ولا مقسّم أيام ولا مضاعف افتراضي.
    /// </summary>
    public static class PayrollLogic
    {
        public static string KindLabel(PayrollLineKind kind) => kind switch
        {
            PayrollLineKind.Earning => "استحقاق",
            PayrollLineKind.Deduction => "استقطاع",
            _ => "تكلفة على المكتب"
        };

        // ---------- بنود صريحة ----------

        public static PayrollLine Fixed(
            string label, PayrollLineKind kind, decimal amount) =>
            new(label, kind, FixedAmount: amount);

        /// <summary>بند بنسبة مدخلة من أساس مدخل (كلاهما صريح).</summary>
        public static PayrollLine PercentOf(
            string label,
            PayrollLineKind kind,
            decimal percent,
            decimal baseAmount) =>
            new(label, kind,
                Percent: percent, PercentBaseAmount: baseAmount);

        /// <summary>
        /// بند ساعات إضافية بسعر ساعة مدخل صراحة. إن أراد
        /// المكتب مضاعفًا مرّره بنفسه عبر
        /// <see cref="OvertimeWithMultiplier"/>.
        /// </summary>
        public static PayrollLine Overtime(
            string label, decimal hours, decimal hourlyRate) =>
            Fixed(label, PayrollLineKind.Earning,
                HrMoney.Round(hours * hourlyRate));

        /// <summary>إضافي بمضاعف مدخل صراحة فوق سعر ساعة مدخل.</summary>
        public static PayrollLine OvertimeWithMultiplier(
            string label,
            decimal hours,
            decimal baseHourlyRate,
            decimal multiplier) =>
            Fixed(label, PayrollLineKind.Earning,
                HrMoney.Round(hours * baseHourlyRate * multiplier));

        /// <summary>
        /// استقطاع إجازة بدون أجر بسعر يوم مدخل صراحة. لا يُشتق
        /// سعر اليوم من الراتب إلا إذا مرّر المكتب المقسّم بنفسه
        /// عبر <see cref="UnpaidLeaveFromMonthly"/>.
        /// </summary>
        public static PayrollLine UnpaidLeave(
            string label, decimal unpaidDays, decimal dailyRate) =>
            Fixed(label, PayrollLineKind.Deduction,
                HrMoney.Round(unpaidDays * dailyRate));

        /// <summary>
        /// استقطاع إجازة بدون أجر من راتب شهري بمقسّم أيام
        /// مدخل صراحة (مثل 30 أو أيام عمل الفترة — قرار المكتب).
        /// </summary>
        public static PayrollLine UnpaidLeaveFromMonthly(
            string label,
            decimal unpaidDays,
            decimal monthlySalary,
            decimal divisorDays) =>
            Fixed(label, PayrollLineKind.Deduction,
                divisorDays <= 0m
                    ? 0m
                    : HrMoney.Round(
                        monthlySalary / divisorDays * unpaidDays));

        /// <summary>
        /// راتب أساسي متناسب مع أيام مستحقة من أيام فترة،
        /// وكلاهما مدخل (تعيين أو ترك في منتصف الفترة مثلًا).
        /// </summary>
        public static decimal ProratedBaseSalary(
            decimal fullPeriodSalary,
            decimal payableDays,
            decimal periodDays) =>
            periodDays <= 0m
                ? 0m
                : HrMoney.Round(
                    fullPeriodSalary * payableDays / periodDays);

        // ---------- الحساب ----------

        /// <summary>حساب قسيمة راتب من مدخلاتها الصريحة فقط.</summary>
        public static Payslip Calculate(PayrollInput input)
        {
            var earnings = HrMoney.Round(input.Lines
                .Where(l => l.Kind == PayrollLineKind.Earning)
                .Sum(l => l.Amount));
            var deductions = HrMoney.Round(input.Lines
                .Where(l => l.Kind == PayrollLineKind.Deduction)
                .Sum(l => l.Amount));
            var employerCosts = HrMoney.Round(input.Lines
                .Where(l => l.Kind == PayrollLineKind.EmployerCost)
                .Sum(l => l.Amount));
            var gross = HrMoney.Round(input.BaseSalary + earnings);
            var net = HrMoney.Round(gross - deductions);
            return new Payslip(
                input.EmployeeId,
                input.EmployeeName,
                input.PeriodLabel,
                HrMoney.Round(input.BaseSalary),
                input.Lines,
                earnings,
                gross,
                deductions,
                net,
                employerCosts,
                HrMoney.Round(gross + employerCosts),
                net < 0m);
        }

        /// <summary>إجماليات مسيّر فترة من قسائم محسوبة.</summary>
        public static PayrollRunSummary SummarizeRun(
            string periodLabel, IEnumerable<Payslip> payslips)
        {
            var list = payslips.ToList();
            var totalNet = HrMoney.Round(list.Sum(p => p.NetPay));
            return new PayrollRunSummary(
                periodLabel,
                list.Count,
                HrMoney.Round(list.Sum(p => p.GrossPay)),
                HrMoney.Round(list.Sum(p => p.TotalDeductions)),
                totalNet,
                HrMoney.Round(list.Sum(p => p.TotalEmployerCosts)),
                HrMoney.Round(list.Sum(p => p.TotalEmploymentCost)),
                list.Count > 0
                    ? HrMoney.Round(totalNet / list.Count)
                    : null,
                list.Count(p => p.HasNegativeNet));
        }

        /// <summary>
        /// أخطاء التحقق بالعربية. الصافي السالب خطأ يُعرض ولا
        /// يُخفى بالتقريب إلى صفر، لأن الاستقطاعات مدخلة ويجب
        /// أن يراجعها المكتب بنفسه.
        /// </summary>
        public static IReadOnlyList<string> Validate(
            IEnumerable<PayrollInput> inputs)
        {
            var errors = new List<string>();
            var list = inputs.ToList();
            foreach (var group in list
                         .GroupBy(i => (i.EmployeeId, i.PeriodLabel))
                         .Where(g => g.Count() > 1))
            {
                errors.Add(
                    $"راتب مكرر للموظف {group.Key.EmployeeId} "
                    + $"في فترة {group.Key.PeriodLabel}.");
            }
            foreach (var input in list)
            {
                if (string.IsNullOrWhiteSpace(input.EmployeeId))
                    errors.Add("معرف الموظف مطلوب في الراتب.");
                if (string.IsNullOrWhiteSpace(input.EmployeeName))
                    errors.Add(
                        $"اسم الموظف مطلوب ({input.EmployeeId}).");
                if (string.IsNullOrWhiteSpace(input.PeriodLabel))
                    errors.Add(
                        $"فترة الراتب مطلوبة ({input.EmployeeId}).");
                if (input.BaseSalary < 0m)
                    errors.Add(
                        $"الراتب الأساسي لا يكون سالبًا ({input.EmployeeId}).");

                foreach (var group in input.Lines
                             .GroupBy(l => (l.Label, l.Kind))
                             .Where(g => g.Count() > 1))
                {
                    errors.Add(
                        $"بند مكرر «{group.Key.Label}» "
                        + $"({input.EmployeeId}).");
                }
                foreach (var line in input.Lines)
                {
                    if (string.IsNullOrWhiteSpace(line.Label))
                        errors.Add(
                            $"اسم بند الراتب مطلوب ({input.EmployeeId}).");
                    var hasFixed = line.FixedAmount is not null;
                    var hasPercent = line.Percent is not null
                        || line.PercentBaseAmount is not null;
                    if (hasFixed == hasPercent)
                    {
                        errors.Add(
                            $"بند «{line.Label}» يحتاج مبلغًا ثابتًا "
                            + "أو نسبة بأساسها، لا الاثنين ولا لا شيء "
                            + $"({input.EmployeeId}).");
                        continue;
                    }
                    if (line.FixedAmount is < 0m)
                        errors.Add(
                            $"مبلغ بند «{line.Label}» لا يكون سالبًا "
                            + $"({input.EmployeeId}).");
                    if (hasPercent)
                    {
                        if (line.Percent is null
                            || line.PercentBaseAmount is null)
                        {
                            errors.Add(
                                $"بند «{line.Label}» بنسبة يحتاج النسبة "
                                + $"ومبلغ الأساس معًا ({input.EmployeeId}).");
                        }
                        else
                        {
                            if (!HrMoney.IsPercent(line.Percent.Value))
                                errors.Add(
                                    $"نسبة بند «{line.Label}» بين صفر "
                                    + $"و100 ({input.EmployeeId}).");
                            if (line.PercentBaseAmount.Value < 0m)
                                errors.Add(
                                    $"أساس نسبة بند «{line.Label}» "
                                    + $"لا يكون سالبًا ({input.EmployeeId}).");
                        }
                    }
                }

                if (Calculate(input).HasNegativeNet)
                {
                    errors.Add(
                        $"الاستقطاعات المدخلة تتجاوز الإجمالي فيصير "
                        + $"الصافي سالبًا ({input.EmployeeId}) — راجع البنود.");
                }
            }
            return errors;
        }
    }
}
