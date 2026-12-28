
namespace SimpleAccountingAppNew.Services.Plan4.Finance
{
    /// <summary>
    /// بند احتجاز (ضمان أعمال) واحد: محتجز لنا لدى العميل
    /// (Receivable) أو محتجز من المقاول لدينا (Payable).
    /// المبالغ مجاميع مرحّلة: المحتجز والمفرج عنه والمصادر
    /// نهائيًا (خصم لا يعود)، وتاريخ استحقاق الإفراج المتفق
    /// عليه (نهاية فترة الضمان غالبًا).
    /// </summary>
    public sealed class Plan4RetentionInput
    {
        public string Id { get; init; } = string.Empty;
        public string PartyId { get; init; } = string.Empty;
        public string PartyName { get; init; } = string.Empty;
        public Plan4FinanceDirection Direction { get; init; }
        public string Currency { get; init; } = string.Empty;
        public decimal WithheldAmount { get; init; }
        public decimal ReleasedAmount { get; init; }

        /// <summary>المخصوم نهائيًا من الاحتجاز ولا يُفرج عنه أبدًا.</summary>
        public decimal ForfeitedAmount { get; init; }

        public DateOnly ReleaseDueDate { get; init; }
    }

    /// <summary>حالة بند الاحتجاز عند تاريخ القياس.</summary>
    public enum Plan4RetentionStatus
    {
        Empty = 0,
        Held = 1,
        PartiallyReleased = 2,
        OverdueForRelease = 3,
        Closed = 4,
        OverReleased = 5
    }

    /// <summary>
    /// سطر احتجاز محسوب. المستحق للإفراج اليوم هو المتبقي
    /// كله إذا حلّ تاريخ الإفراج (اليوم نفسه مستحق لا متأخر)،
    /// وصفر قبله — لا إفراج جزئي مفترض بلا اتفاق صريح.
    /// </summary>
    public sealed class Plan4RetentionLine
    {
        public string Id { get; init; } = string.Empty;
        public string PartyId { get; init; } = string.Empty;
        public string PartyName { get; init; } = string.Empty;
        public Plan4FinanceDirection Direction { get; init; }
        public string Currency { get; init; } = string.Empty;
        public decimal WithheldAmount { get; init; }
        public decimal ReleasedAmount { get; init; }
        public decimal ForfeitedAmount { get; init; }

        /// <summary>المتبقي محتجزًا: max(0, Withheld-Released-Forfeited).</summary>
        public decimal OutstandingAmount { get; init; }

        /// <summary>المفرج عنه والمصادر فوق المحتجز أصلًا.</summary>
        public decimal OverReleasedAmount { get; init; }

        /// <summary>المستحق للإفراج عند تاريخ القياس أو قبله.</summary>
        public decimal ReleasableNowAmount { get; init; }

        /// <summary>المتبقي الذي لم يحلّ تاريخ إفراجه بعد.</summary>
        public decimal NotYetReleasableAmount { get; init; }

        public DateOnly ReleaseDueDate { get; init; }

        /// <summary>أيام تجاوز تاريخ الإفراج والمبلغ ما زال محتجزًا.</summary>
        public int DaysOverdueForRelease { get; init; }

        public Plan4RetentionStatus Status { get; init; }
    }

    /// <summary>مجاميع احتجاز اتجاه واحد وعملة واحدة.</summary>
    public sealed class Plan4RetentionSummary
    {
        public Plan4FinanceDirection Direction { get; init; }
        public string Currency { get; init; } = string.Empty;
        public DateOnly AsOf { get; init; }
        public int Count { get; init; }
        public decimal TotalWithheld { get; init; }
        public decimal TotalReleased { get; init; }
        public decimal TotalForfeited { get; init; }
        public decimal TotalOutstanding { get; init; }
        public decimal TotalReleasableNow { get; init; }
        public decimal TotalNotYetReleasable { get; init; }

        /// <summary>المستحق إفراجه وفات تاريخه وما زال محتجزًا.</summary>
        public decimal TotalOverdueForRelease { get; init; }
        public int OverdueForReleaseCount { get; init; }
        public decimal TotalOverReleased { get; init; }

        /// <summary>أقرب تاريخ إفراج قادم لمبلغ ما زال محتجزًا.</summary>
        public DateOnly? NextReleaseDate { get; init; }

        public IReadOnlyList<Plan4RetentionLine> Lines { get; init; }
            = Array.Empty<Plan4RetentionLine>();
    }

    /// <summary>نتيجة الاحتجاز كاملة مع تنبيهات صريحة.</summary>
    public sealed class Plan4RetentionResult
    {
        public IReadOnlyList<Plan4RetentionSummary> Summaries { get; init; }
            = Array.Empty<Plan4RetentionSummary>();
        public IReadOnlyList<string> Warnings { get; init; }
            = Array.Empty<string>();
    }

    /// <summary>شريحة إفراج متفق عليها: نسبة وتاريخ ووصف.</summary>
    public sealed record Plan4RetentionTranche(
        decimal Percent, DateOnly DueDate, string Label);

    /// <summary>شريحة إفراج محسوبة بمبلغها.</summary>
    public sealed record Plan4RetentionTrancheAmount(
        string Label, DateOnly DueDate, decimal Percent, decimal Amount);

    /// <summary>
    /// منطق نقي للاحتجاز: حساب المحتجز من مستخلص بنسبة وسقف
    /// تراكمي، وجدولة الإفراج على شرائح مجموعها يساوي المبلغ
    /// تمامًا، وتلخيص المحتجز/المفرج/المستحق/المتأخر إفراجه.
    /// </summary>
    public static class Plan4RetentionLedger
    {
        /// <summary>
        /// محتجز مستخلص واحد: نسبة من قيمة الأعمال المعتمدة،
        /// مقيدة بسقف تراكمي اختياري (مثل 5% من قيمة العقد)
        /// بعد خصم ما احتُجز قبلًا. لا نتيجة سالبة أبدًا.
        /// </summary>
        public static decimal ComputeWithholding(
            decimal certifiedGrossAmount,
            decimal retentionPercent,
            decimal alreadyWithheldAmount = 0m,
            decimal? cumulativeCapAmount = null)
        {
            Plan4FinanceGuard.RequireNonNegative(
                certifiedGrossAmount, nameof(certifiedGrossAmount));
            Plan4FinanceGuard.RequirePercent(
                retentionPercent, nameof(retentionPercent));
            Plan4FinanceGuard.RequireNonNegative(
                alreadyWithheldAmount, nameof(alreadyWithheldAmount));
            if (cumulativeCapAmount.HasValue)
                Plan4FinanceGuard.RequireNonNegative(
                    cumulativeCapAmount.Value, nameof(cumulativeCapAmount));

            var raw = Plan4FinanceGuard.RoundMoney(
                certifiedGrossAmount * retentionPercent / 100m);
            if (!cumulativeCapAmount.HasValue)
                return raw;
            var headroom = Math.Max(
                0m, cumulativeCapAmount.Value - alreadyWithheldAmount);
            return Math.Min(raw, headroom);
        }

        /// <summary>
        /// توزيع مبلغ احتجاز على شرائح إفراج مرتبة بالتاريخ:
        /// كل شريحة مقربة لخانتين عدا الأخيرة زمنيًا فتحمل
        /// باقي التقريب، فيساوي المجموع المبلغ تمامًا.
        /// النسب يجب أن تجمع 100 بالضبط.
        /// </summary>
        public static IReadOnlyList<Plan4RetentionTrancheAmount>
            BuildReleaseSchedule(
                decimal outstandingAmount,
                IEnumerable<Plan4RetentionTranche> tranches)
        {
            ArgumentNullException.ThrowIfNull(tranches);
            Plan4FinanceGuard.RequireNonNegative(
                outstandingAmount, nameof(outstandingAmount));
            var ordered = tranches
                .OrderBy(t => t.DueDate)
                .ToList();
            if (ordered.Count == 0)
                throw new ArgumentException(
                    "شرائح الإفراج لا تكون فارغة.", nameof(tranches));
            foreach (var tranche in ordered)
            {
                if (tranche.Percent <= 0m || tranche.Percent > 100m)
                    throw new ArgumentOutOfRangeException(
                        nameof(tranches), tranche.Percent,
                        "نسبة شريحة الإفراج أكبر من صفر وحتى 100.");
            }
            if (ordered.Sum(t => t.Percent) != 100m)
                throw new ArgumentException(
                    "نسب شرائح الإفراج يجب أن تجمع 100 بالضبط.",
                    nameof(tranches));

            var result = new List<Plan4RetentionTrancheAmount>(ordered.Count);
            var allocated = 0m;
            for (var i = 0; i < ordered.Count; i++)
            {
                var tranche = ordered[i];
                var amount = i == ordered.Count - 1
                    ? outstandingAmount - allocated
                    : Plan4FinanceGuard.RoundMoney(
                        outstandingAmount * tranche.Percent / 100m);
                allocated += amount;
                result.Add(new Plan4RetentionTrancheAmount(
                    (tranche.Label ?? string.Empty).Trim(),
                    tranche.DueDate,
                    tranche.Percent,
                    amount));
            }
            return result;
        }

        public static Plan4RetentionLine Calculate(
            Plan4RetentionInput input, DateOnly asOf)
        {
            ArgumentNullException.ThrowIfNull(input);
            var id = Plan4FinanceGuard.RequireId(input.Id, nameof(input.Id));
            var currency = Plan4FinanceGuard.RequireCurrency(input.Currency);
            Plan4FinanceGuard.RequireNonNegative(
                input.WithheldAmount, nameof(input.WithheldAmount));
            Plan4FinanceGuard.RequireNonNegative(
                input.ReleasedAmount, nameof(input.ReleasedAmount));
            Plan4FinanceGuard.RequireNonNegative(
                input.ForfeitedAmount, nameof(input.ForfeitedAmount));

            var rawOutstanding = input.WithheldAmount
                - input.ReleasedAmount - input.ForfeitedAmount;
            var outstanding = Math.Max(0m, rawOutstanding);
            var due = input.ReleaseDueDate <= asOf;
            var daysOverdue = outstanding > 0m && input.ReleaseDueDate < asOf
                ? asOf.DayNumber - input.ReleaseDueDate.DayNumber
                : 0;

            return new Plan4RetentionLine
            {
                Id = id,
                PartyId = (input.PartyId ?? string.Empty).Trim(),
                PartyName = (input.PartyName ?? string.Empty).Trim(),
                Direction = input.Direction,
                Currency = currency,
                WithheldAmount = input.WithheldAmount,
                ReleasedAmount = input.ReleasedAmount,
                ForfeitedAmount = input.ForfeitedAmount,
                OutstandingAmount = outstanding,
                OverReleasedAmount = Math.Max(0m, -rawOutstanding),
                ReleasableNowAmount = due ? outstanding : 0m,
                NotYetReleasableAmount = due ? 0m : outstanding,
                ReleaseDueDate = input.ReleaseDueDate,
                DaysOverdueForRelease = daysOverdue,
                Status = DeriveStatus(input, rawOutstanding, outstanding,
                    daysOverdue)
            };
        }

        public static Plan4RetentionResult Summarize(
            IEnumerable<Plan4RetentionInput> inputs, DateOnly asOf)
        {
            ArgumentNullException.ThrowIfNull(inputs);
            var lines = inputs.Select(i => Calculate(i, asOf)).ToList();

            var duplicate = lines
                .GroupBy(l => (l.Direction, l.Id))
                .FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
                throw new ArgumentException(
                    $"معرّف بند احتجاز مكرر داخل الاتجاه الواحد: {duplicate.Key.Id}",
                    nameof(inputs));

            var warnings = new List<string>();
            foreach (var line in lines)
            {
                if (line.OverReleasedAmount > 0m)
                    warnings.Add(
                        $"الاحتجاز {line.Id}: المفرج عنه والمصادر يتجاوزان " +
                        $"المحتجز بمبلغ {line.OverReleasedAmount:0.00} " +
                        $"{line.Currency}.");
                if (line.Status == Plan4RetentionStatus.Empty)
                    warnings.Add(
                        $"الاحتجاز {line.Id}: كل المبالغ صفر، لا احتجاز فعليًا.");
            }

            var summaries = lines
                .GroupBy(l => (l.Direction, l.Currency))
                .OrderBy(g => g.Key.Direction)
                .ThenBy(g => g.Key.Currency, StringComparer.Ordinal)
                .Select(g =>
                {
                    var group = g.ToList();
                    var future = group
                        .Where(l => l.OutstandingAmount > 0m
                            && l.ReleaseDueDate > asOf)
                        .Select(l => (DateOnly?)l.ReleaseDueDate)
                        .OrderBy(d => d)
                        .FirstOrDefault();
                    return new Plan4RetentionSummary
                    {
                        Direction = g.Key.Direction,
                        Currency = g.Key.Currency,
                        AsOf = asOf,
                        Count = group.Count,
                        TotalWithheld = group.Sum(l => l.WithheldAmount),
                        TotalReleased = group.Sum(l => l.ReleasedAmount),
                        TotalForfeited = group.Sum(l => l.ForfeitedAmount),
                        TotalOutstanding =
                            group.Sum(l => l.OutstandingAmount),
                        TotalReleasableNow =
                            group.Sum(l => l.ReleasableNowAmount),
                        TotalNotYetReleasable =
                            group.Sum(l => l.NotYetReleasableAmount),
                        TotalOverdueForRelease = group
                            .Where(l => l.DaysOverdueForRelease > 0)
                            .Sum(l => l.OutstandingAmount),
                        OverdueForReleaseCount = group.Count(
                            l => l.DaysOverdueForRelease > 0),
                        TotalOverReleased =
                            group.Sum(l => l.OverReleasedAmount),
                        NextReleaseDate = future,
                        Lines = group
                            .OrderBy(l => l.ReleaseDueDate)
                            .ThenBy(l => l.Id, StringComparer.Ordinal)
                            .ToList()
                    };
                })
                .ToList();

            return new Plan4RetentionResult
            {
                Summaries = summaries,
                Warnings = warnings
            };
        }

        private static Plan4RetentionStatus DeriveStatus(
            Plan4RetentionInput input,
            decimal rawOutstanding,
            decimal outstanding,
            int daysOverdue)
        {
            if (input.WithheldAmount == 0m
                && input.ReleasedAmount == 0m
                && input.ForfeitedAmount == 0m)
                return Plan4RetentionStatus.Empty;
            if (rawOutstanding < 0m)
                return Plan4RetentionStatus.OverReleased;
            if (outstanding == 0m)
                return Plan4RetentionStatus.Closed;
            if (daysOverdue > 0)
                return Plan4RetentionStatus.OverdueForRelease;
            if (input.ReleasedAmount > 0m || input.ForfeitedAmount > 0m)
                return Plan4RetentionStatus.PartiallyReleased;
            return Plan4RetentionStatus.Held;
        }
    }
}
