
namespace SimpleAccountingAppNew.Services.OfficeOperations
{
    // ================= HR مصري: إجازات ورواتب =================
    // تنبيه تصميمي: لا نسبة تأمينات ولا شريحة ضريبة ولا حد أجر
    // تأميني ولا إعفاء شخصي ولا استحقاق إجازة مكتوب هنا كقيمة
    // «رسمية». كلها إعداد صريح يُدخله المسؤول عن الرواتب من
    // مصدره الرسمي الساري، وغياب أي عنصر خطأ يوقف الحساب
    // بدل اختراع رقم. أرقام الاختبارات اصطناعية للتحقق الحسابي.

    public enum LeaveAccrualMethod
    {
        MonthlyAccrual = 0, // استحقاق شهري: السنوي/12 عن كل شهر خدمة
        DailyProRata = 1    // تناسب يومي داخل السنة
    }

    /// <summary>إعداد نوع إجازة واحد — الاستحقاق السنوي صريح.</summary>
    public sealed record LeaveTypeConfig(
        string Code,
        string Name,
        decimal AnnualEntitlementDays,
        decimal CarryOverMaxDays,
        LeaveAccrualMethod AccrualMethod);

    public sealed record LeaveBalanceResult(
        OfficeValidation Validation,
        decimal Entitlement,
        decimal CarriedOver,
        decimal Taken,
        decimal Balance)
    {
        public bool IsValid => Validation.IsValid;
    }

    /// <summary>
    /// شريحة ضريبة كسب عمل سنوية كما تُعدّ: من/إلى (إلى فارغة =
    /// بلا سقف، للأخيرة فقط) ونسبة صريحة.
    /// </summary>
    public sealed record IncomeTaxBracket(
        decimal FromAnnual,
        decimal? ToAnnual,
        decimal RatePercent);

    /// <summary>
    /// إعداد الرواتب الكامل. كل الحقول القانونية قابلة للفراغ
    /// قصدًا: الفراغ يعني «غير مُعدّ» ويوقف الحساب برسالة عربية،
    /// فلا تُستخدم نسبة من ذاكرة الكود أبدًا. حدا الأجر التأميني
    /// اختياريان فعلًا (غيابهما = بلا حد بقرار المُعدّ).
    /// </summary>
    public sealed record EgyptianPayrollConfig(
        decimal? SocialInsuranceEmployeeRatePercent,
        decimal? SocialInsuranceEmployerRatePercent,
        decimal? PersonalExemptionAnnual,
        IReadOnlyList<IncomeTaxBracket> IncomeTaxBrackets,
        decimal? InsuranceWageFloorMonthly = null,
        decimal? InsuranceWageCeilingMonthly = null);

    /// <summary>بند مبلغ صريح (بدل/استقطاع) باسم ومبلغ.</summary>
    public sealed record PayrollAmountLine(string Name, decimal Amount);

    /// <summary>
    /// مدخلات راتب شهر لموظف: الأجر التأميني صريح مستقل عن
    /// الإجمالي (قد يختلف عنه)، والإعفاءات الشهرية الأخرى صريحة.
    /// </summary>
    public sealed record PayrollInput(
        decimal BasicSalary,
        IReadOnlyList<PayrollAmountLine> Allowances,
        decimal InsurableWage,
        IReadOnlyList<PayrollAmountLine> OtherDeductions,
        decimal OtherMonthlyExemptions = 0m);

    public sealed record PayrollResult(
        OfficeValidation Validation,
        decimal Gross,
        decimal InsuranceWageApplied,
        decimal EmployeeInsurance,
        decimal EmployerInsurance,
        decimal TaxableAnnual,
        decimal IncomeTaxAnnual,
        decimal IncomeTaxMonthly,
        decimal OtherDeductionsTotal,
        decimal NetPay,
        decimal EmployerTotalCost)
    {
        public bool IsValid => Validation.IsValid;
    }

    /// <summary>
    /// إجازات ورواتب نقية بجداول قابلة للإعداد. الضريبة: يُسنَّد
    /// الوعاء الشهري (إجمالي − تأمينات الموظف − إعفاءات صريحة)
    /// ×12 ناقص الإعفاء الشخصي السنوي المُعدّ، ثم شرائح تصاعدية
    /// مُعدّة، والقسط الشهري = السنوية/12. تأمينات صاحب العمل
    /// تكلفة عليه لا استقطاع من الموظف.
    /// </summary>
    public static class EgyptianHrLogic
    {
        // ---------- الإجازات ----------

        public static OfficeValidation ValidateLeaveConfig(LeaveTypeConfig config)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(config.Code))
                errors.Add("الإجازة: كود النوع مطلوب.");
            if (config.AnnualEntitlementDays < 0m)
                errors.Add("الإجازة: الاستحقاق السنوي لا يكون سالبًا.");
            if (config.CarryOverMaxDays < 0m)
                errors.Add("الإجازة: حد الترحيل لا يكون سالبًا.");
            return OfficeValidation.From(errors);
        }

        /// <summary>
        /// استحقاق فترة خدمة داخل سنة: شهريًا بعدد شهور الخدمة
        /// الصريح، أو يوميًا بنسبة أيام الخدمة داخل السنة (من
        /// الأحدث بين أول السنة وتاريخ التعيين إلى نهاية الفترة).
        /// </summary>
        public static decimal AccruedEntitlement(
            LeaveTypeConfig config,
            DateOnly hireDate,
            DateOnly periodEnd,
            int? completedServiceMonthsInYear = null)
        {
            if (config.AnnualEntitlementDays <= 0m) return 0m;
            if (config.AccrualMethod == LeaveAccrualMethod.MonthlyAccrual)
            {
                int months = completedServiceMonthsInYear
                    ?? FullMonthsBetween(
                        Max(hireDate, new DateOnly(periodEnd.Year, 1, 1)),
                        periodEnd);
                months = Math.Clamp(months, 0, 12);
                return OfficeMoney.Round2(
                    config.AnnualEntitlementDays * months / 12m);
            }
            var yearStart = new DateOnly(periodEnd.Year, 1, 1);
            var from = Max(hireDate, yearStart);
            if (periodEnd < from) return 0m;
            int daysInYear = DateTime.IsLeapYear(periodEnd.Year) ? 366 : 365;
            int servedDays = periodEnd.DayNumber - from.DayNumber + 1;
            servedDays = Math.Min(servedDays, daysInYear);
            return OfficeMoney.Round2(
                config.AnnualEntitlementDays * servedDays / daysInYear);
        }

        /// <summary>
        /// رصيد إجازة: استحقاق + مرحّل مقصوص بحد الترحيل المُعدّ
        /// − مأخوذ. الرصيد السالب يُعرض كما هو (لا يُخفى بصفر)
        /// ليظهر التجاوز، وطلب الإجازة هو ما يُمنع عند عدم الكفاية.
        /// </summary>
        public static LeaveBalanceResult LeaveBalance(
            LeaveTypeConfig config,
            decimal entitlement,
            decimal carriedFromPreviousYear,
            decimal takenDays)
        {
            var errors = new List<string>();
            errors.AddRange(ValidateLeaveConfig(config).Errors);
            if (entitlement < 0m || carriedFromPreviousYear < 0m || takenDays < 0m)
                errors.Add("رصيد الإجازة: القيم لا تكون سالبة.");
            if (errors.Count > 0)
                return new LeaveBalanceResult(
                    OfficeValidation.From(errors), 0m, 0m, 0m, 0m);
            decimal carried = Math.Min(
                carriedFromPreviousYear, config.CarryOverMaxDays);
            return new LeaveBalanceResult(
                OfficeValidation.Ok(),
                OfficeMoney.Round2(entitlement),
                OfficeMoney.Round2(carried),
                OfficeMoney.Round2(takenDays),
                OfficeMoney.Round2(entitlement + carried - takenDays));
        }

        /// <summary>
        /// أيام عمل فترة إجازة شاملة الطرفين: تُستبعد أيام العطلة
        /// الأسبوعية والعطلات الرسمية كما تُمرَّر صراحة — لا افتراض
        /// جمعة/سبت ولا قائمة عطلات مدمجة.
        /// </summary>
        public static (OfficeValidation, int) WorkingDays(
            DateOnly from,
            DateOnly to,
            IReadOnlyCollection<DayOfWeek> weekendDays,
            IReadOnlyCollection<DateOnly>? holidays = null)
        {
            if (to < from)
                return (OfficeValidation.Fail(
                    "الإجازة: تاريخ النهاية قبل البداية."), 0);
            int count = 0;
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                if (weekendDays.Contains(d.DayOfWeek)) continue;
                if (holidays != null && holidays.Contains(d)) continue;
                count++;
            }
            return (OfficeValidation.Ok(), count);
        }

        public static OfficeValidation ValidateLeaveRequest(
            decimal currentBalance, decimal requestedDays,
            bool allowNegativeBalance = false)
        {
            if (requestedDays <= 0m)
                return OfficeValidation.Fail(
                    "طلب الإجازة: الأيام المطلوبة يجب أن تكون أكبر من صفر.");
            if (!allowNegativeBalance && requestedDays > currentBalance)
                return OfficeValidation.Fail(
                    $"طلب الإجازة: المطلوب {requestedDays} يوم والرصيد " +
                    $"{currentBalance} — لا يكفي.");
            return OfficeValidation.Ok();
        }

        private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

        private static int FullMonthsBetween(DateOnly from, DateOnly to)
        {
            if (to < from) return 0;
            int months = (to.Year - from.Year) * 12 + (to.Month - from.Month);
            if (to.Day < from.Day) months--;
            return Math.Max(0, months);
        }

        // ---------- الرواتب ----------

        public static OfficeValidation ValidatePayrollConfig(
            EgyptianPayrollConfig config)
        {
            var errors = new List<string>();
            OfficeMoney.RequirePercent(errors,
                config.SocialInsuranceEmployeeRatePercent,
                "تأمينات الموظف");
            OfficeMoney.RequirePercent(errors,
                config.SocialInsuranceEmployerRatePercent,
                "تأمينات صاحب العمل");
            if (!config.PersonalExemptionAnnual.HasValue)
                errors.Add("الإعفاء الشخصي السنوي: غير مُعدّ — يُدخل صراحة ولا يُفترض.");
            else if (config.PersonalExemptionAnnual.Value < 0m)
                errors.Add("الإعفاء الشخصي السنوي: لا يكون سالبًا.");
            if (config.InsuranceWageFloorMonthly is < 0m)
                errors.Add("الحد الأدنى للأجر التأميني: لا يكون سالبًا.");
            if (config.InsuranceWageCeilingMonthly is < 0m)
                errors.Add("الحد الأقصى للأجر التأميني: لا يكون سالبًا.");
            if (config.InsuranceWageFloorMonthly.HasValue
                && config.InsuranceWageCeilingMonthly.HasValue
                && config.InsuranceWageFloorMonthly.Value
                   > config.InsuranceWageCeilingMonthly.Value)
                errors.Add("الأجر التأميني: الحد الأدنى أكبر من الحد الأقصى.");

            if (config.IncomeTaxBrackets.Count == 0)
            {
                errors.Add("جدول شرائح ضريبة كسب العمل: غير مُعدّ — تُدخل الشرائح صراحة.");
            }
            else
            {
                var sorted = config.IncomeTaxBrackets
                    .OrderBy(b => b.FromAnnual).ToList();
                for (int i = 0; i < sorted.Count; i++)
                {
                    var b = sorted[i];
                    OfficeMoney.RequirePercent(errors, b.RatePercent,
                        $"شريحة ضريبة تبدأ {b.FromAnnual}");
                    if (b.FromAnnual < 0m)
                        errors.Add("شرائح الضريبة: بداية شريحة سالبة.");
                    if (b.ToAnnual.HasValue && b.ToAnnual.Value <= b.FromAnnual)
                        errors.Add(
                            $"شرائح الضريبة: نهاية الشريحة {b.FromAnnual} لا تتجاوز بدايتها.");
                    if (!b.ToAnnual.HasValue && i != sorted.Count - 1)
                        errors.Add("شرائح الضريبة: الشريحة بلا سقف يجب أن تكون الأخيرة.");
                    if (i > 0)
                    {
                        var prev = sorted[i - 1];
                        if (prev.ToAnnual.HasValue
                            && b.FromAnnual < prev.ToAnnual.Value)
                            errors.Add("شرائح الضريبة: تداخل بين شريحتين.");
                        if (prev.ToAnnual.HasValue
                            && b.FromAnnual > prev.ToAnnual.Value)
                            errors.Add("شرائح الضريبة: فجوة بين شريحتين.");
                    }
                }
            }
            return OfficeValidation.From(errors);
        }

        /// <summary>ضريبة سنوية تصاعدية على وعاء سنوي بجدول مُعدّ.</summary>
        public static decimal AnnualIncomeTax(
            decimal taxableAnnual,
            IReadOnlyList<IncomeTaxBracket> brackets)
        {
            if (taxableAnnual <= 0m) return 0m;
            decimal tax = 0m;
            foreach (var b in brackets.OrderBy(x => x.FromAnnual))
            {
                if (taxableAnnual <= b.FromAnnual) break;
                decimal top = b.ToAnnual.HasValue
                    ? Math.Min(taxableAnnual, b.ToAnnual.Value)
                    : taxableAnnual;
                decimal inBracket = top - b.FromAnnual;
                if (inBracket > 0m)
                    tax += inBracket * b.RatePercent / 100m;
            }
            return OfficeMoney.Round2(tax);
        }

        public static PayrollResult CalculatePayroll(
            EgyptianPayrollConfig config, PayrollInput input)
        {
            var errors = new List<string>();
            errors.AddRange(ValidatePayrollConfig(config).Errors);
            if (input.BasicSalary < 0m)
                errors.Add("الراتب: الأساسي لا يكون سالبًا.");
            if (input.InsurableWage < 0m)
                errors.Add("الراتب: الأجر التأميني لا يكون سالبًا.");
            if (input.OtherMonthlyExemptions < 0m)
                errors.Add("الراتب: الإعفاءات الشهرية لا تكون سالبة.");
            foreach (var line in input.Allowances.Concat(input.OtherDeductions))
                if (line.Amount < 0m)
                    errors.Add($"الراتب: بند «{line.Name}» سالب — الاتجاه من نوع البند.");
            if (errors.Count > 0)
                return new PayrollResult(
                    OfficeValidation.From(errors),
                    0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m);

            decimal gross = OfficeMoney.Round2(
                input.BasicSalary + input.Allowances.Sum(a => a.Amount));

            decimal insuranceWage = input.InsurableWage;
            if (config.InsuranceWageFloorMonthly.HasValue)
                insuranceWage = Math.Max(
                    insuranceWage, config.InsuranceWageFloorMonthly.Value);
            if (config.InsuranceWageCeilingMonthly.HasValue)
                insuranceWage = Math.Min(
                    insuranceWage, config.InsuranceWageCeilingMonthly.Value);
            insuranceWage = OfficeMoney.Round2(insuranceWage);

            decimal employeeInsurance = OfficeMoney.PercentOf(
                insuranceWage, config.SocialInsuranceEmployeeRatePercent!.Value);
            decimal employerInsurance = OfficeMoney.PercentOf(
                insuranceWage, config.SocialInsuranceEmployerRatePercent!.Value);

            decimal taxableMonthly = gross - employeeInsurance
                - input.OtherMonthlyExemptions;
            decimal taxableAnnual = OfficeMoney.Round2(
                Math.Max(0m, taxableMonthly * 12m
                    - config.PersonalExemptionAnnual!.Value));
            decimal taxAnnual = AnnualIncomeTax(
                taxableAnnual, config.IncomeTaxBrackets);
            decimal taxMonthly = OfficeMoney.Round2(taxAnnual / 12m);

            decimal otherDeductions = OfficeMoney.Round2(
                input.OtherDeductions.Sum(d => d.Amount));
            decimal net = OfficeMoney.Round2(
                gross - employeeInsurance - taxMonthly - otherDeductions);
            decimal employerCost = OfficeMoney.Round2(gross + employerInsurance);

            return new PayrollResult(
                OfficeValidation.Ok(), gross, insuranceWage,
                employeeInsurance, employerInsurance,
                taxableAnnual, taxAnnual, taxMonthly,
                otherDeductions, net, employerCost);
        }
    }
}
