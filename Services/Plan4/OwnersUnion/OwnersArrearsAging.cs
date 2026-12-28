
namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// شرائح أعمار متأخرات: غير مستحق بعد، ومتأخر 1–30،
    /// 31–60، 61–90، وأكثر من 90 يومًا. مجموع الشرائح =
    /// إجمالي المتبقي دائمًا، ومجموع شرائح التأخر =
    /// إجمالي المتأخر — لا قرش خارج شريحة.
    /// </summary>
    public sealed record OwnersArrearsBuckets(
        decimal NotYetDue, decimal Days1To30, decimal Days31To60,
        decimal Days61To90, decimal Over90Days)
    {
        public decimal OverdueTotal =>
            Days1To30 + Days31To60 + Days61To90 + Over90Days;
        public decimal Total => NotYetDue + OverdueTotal;

        public static OwnersArrearsBuckets Zero =>
            new(0m, 0m, 0m, 0m, 0m);

        public OwnersArrearsBuckets Plus(OwnersArrearsBuckets other) =>
            new(NotYetDue + other.NotYetDue,
                Days1To30 + other.Days1To30,
                Days31To60 + other.Days31To60,
                Days61To90 + other.Days61To90,
                Over90Days + other.Over90Days);
    }

    /// <summary>أعمار متأخرات وحدة واحدة في تاريخ.</summary>
    public sealed record OwnersUnitArrearsRow(
        string UnitId, string? UnitLabel, OwnersArrearsBuckets Buckets,
        int OpenClaimCount, int OverdueClaimCount,
        DateTime? OldestDueDate, int MaxDaysOverdue);

    /// <summary>
    /// تقرير أعمار متأخرات اتحاد في تاريخ: سطر لكل وحدة
    /// عليها متبقٍ، وإجماليات الشرائح، وعدد المطالبات
    /// المتأخرة وأقدم استحقاق. المطالبة المستحقة اليوم
    /// ليست متأخرة (التأخر يبدأ من الغد)، والملغاة والمسددة
    /// كليًا خارج التقرير أصلًا.
    /// </summary>
    public sealed record OwnersArrearsAging(
        DateTime AsOf, IReadOnlyList<OwnersUnitArrearsRow> Rows,
        OwnersArrearsBuckets Totals, int OverdueClaimCount,
        DateTime? OldestDueDate)
    {
        public decimal TotalRemaining => Totals.Total;
        public decimal TotalOverdue => Totals.OverdueTotal;
    }

    /// <summary>
    /// بناء أعمار المتأخرات من لقطات مطالبات — نقي وقابل
    /// للاختبار وحده، ويعمل على أي مصدر لقطات لا على الدفتر
    /// فقط. عمر التأخر = أيام التاريخ ناقص تاريخ الاستحقاق.
    /// </summary>
    public static class OwnersArrearsAgingBuilder
    {
        public static OwnersArrearsAging Build(
            IReadOnlyList<OwnersClaimSnapshot> claims, DateTime asOf)
        {
            if (claims == null)
                throw new OwnersUnionFundException(
                    "قائمة مطالبات أعمار المتأخرات مطلوبة.");
            if (asOf == default)
                throw new OwnersUnionFundException(
                    "تاريخ أعمار المتأخرات مطلوب — لا تاريخ افتراضي صامت.");
            var day = asOf.Date;

            var open = claims
                .Where(c => c.Status != OwnersClaimStatus.Cancelled
                            && c.Remaining > 0m)
                .ToList();

            var rows = new List<OwnersUnitArrearsRow>();
            foreach (var group in open
                         .GroupBy(c => c.UnitId)
                         .OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var buckets = OwnersArrearsBuckets.Zero;
                int overdueCount = 0;
                int maxDays = 0;
                foreach (var claim in group)
                {
                    int days = (day - claim.DueDate.Date).Days;
                    buckets = buckets.Plus(BucketFor(days, claim.Remaining));
                    if (days > 0)
                    {
                        overdueCount++;
                        if (days > maxDays) maxDays = days;
                    }
                }
                rows.Add(new OwnersUnitArrearsRow(
                    group.Key,
                    group.Select(c => c.UnitLabel)
                        .FirstOrDefault(label => label != null),
                    buckets, group.Count(), overdueCount,
                    group.Min(c => c.DueDate.Date), maxDays));
            }

            var totals = rows.Aggregate(OwnersArrearsBuckets.Zero,
                (sum, row) => sum.Plus(row.Buckets));
            var overdue = open.Where(c => c.DueDate.Date < day).ToList();
            return new OwnersArrearsAging(day, rows, totals,
                overdue.Count,
                overdue.Count == 0
                    ? null
                    : overdue.Min(c => c.DueDate.Date));
        }

        private static OwnersArrearsBuckets BucketFor(
            int daysOverdue, decimal remaining) => daysOverdue switch
        {
            <= 0 => new(remaining, 0m, 0m, 0m, 0m),
            <= 30 => new(0m, remaining, 0m, 0m, 0m),
            <= 60 => new(0m, 0m, remaining, 0m, 0m),
            <= 90 => new(0m, 0m, 0m, remaining, 0m),
            _ => new(0m, 0m, 0m, 0m, remaining)
        };
    }
}
