
namespace SimpleAccountingAppNew.Services.FinanceCompliance
{
    /// <summary>
    /// أساس الامتثال المالي والضريبي — منطق نقي معزول تمامًا: لا قاعدة
    /// بيانات، لا واجهة، لا شبكة، لا ترحيل. كل مبلغ decimal،
    /// وكل نسبة ضريبية مدخل صريح بلقطتها وقت الحركة (لا تُفترض
    /// نسبة قانونية هنا أبدًا)، وكل رسالة خطأ بالعربية جاهزة
    /// للعرض. الربط بالجداول والشاشات خطوة لاحقة منفصلة.
    /// </summary>
    public sealed class FinanceComplianceValidation
    {
        private FinanceComplianceValidation(IReadOnlyList<string> errors) =>
            Errors = errors;

        public IReadOnlyList<string> Errors { get; }
        public bool IsValid => Errors.Count == 0;

        public static FinanceComplianceValidation Ok() =>
            new(Array.Empty<string>());

        public static FinanceComplianceValidation Fail(params string[] errors) =>
            new(errors.Where(e => !string.IsNullOrWhiteSpace(e)).ToList());

        public static FinanceComplianceValidation From(IEnumerable<string> errors) =>
            new(errors.Where(e => !string.IsNullOrWhiteSpace(e)).ToList());
    }

    /// <summary>تقريب النقود المشترك: قرشان، نصف بعيدًا عن الصفر.</summary>
    public static class FinanceComplianceMoney
    {
        public static decimal Round2(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        /// <summary>هل المبلغ بقرشين بالضبط بلا كسر قرش؟</summary>
        public static bool IsExactPiastre(decimal value) =>
            Round2(value) == value;
    }

    /// <summary>
    /// فترة تقرير شاملة الطرفين (من–إلى) بتسمية عربية.
    /// الشهر للقيمة المضافة عادة، والربع لنموذج 41 عادة،
    /// لكن الاختيار للمستدعي — هذا النوع لا يفرض دورية قانونية.
    /// </summary>
    public readonly record struct TaxPeriodRange(
        DateOnly From, DateOnly To, string Label)
    {
        public bool IsValid => From <= To;

        public bool Contains(DateOnly date) => date >= From && date <= To;

        public static TaxPeriodRange ForMonth(int year, int month)
        {
            if (month is < 1 or > 12)
                throw new ArgumentOutOfRangeException(
                    nameof(month), "الشهر يجب أن يكون بين 1 و12.");
            var first = new DateOnly(year, month, 1);
            return new TaxPeriodRange(
                first, first.AddMonths(1).AddDays(-1),
                $"شهر {month:00} لسنة {year}");
        }

        public static TaxPeriodRange ForQuarter(int year, int quarter)
        {
            if (quarter is < 1 or > 4)
                throw new ArgumentOutOfRangeException(
                    nameof(quarter), "الربع يجب أن يكون بين 1 و4.");
            var first = new DateOnly(year, (quarter - 1) * 3 + 1, 1);
            string name = quarter switch
            {
                1 => "الأول",
                2 => "الثاني",
                3 => "الثالث",
                _ => "الرابع"
            };
            return new TaxPeriodRange(
                first, first.AddMonths(3).AddDays(-1),
                $"الربع {name} لسنة {year}");
        }

        public static TaxPeriodRange Custom(
            DateOnly from, DateOnly to, string? label = null) =>
            new(from, to,
                string.IsNullOrWhiteSpace(label)
                    ? $"من {from:yyyy-MM-dd} إلى {to:yyyy-MM-dd}"
                    : label.Trim());
    }
}
