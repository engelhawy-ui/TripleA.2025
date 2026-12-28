
namespace SimpleAccountingAppNew.Services.Plan4.Finance
{
    /// <summary>أساس حساب عمر البند المفتوح.</summary>
    public enum Plan4AgingBasis
    {
        /// <summary>من تاريخ الاستحقاق: العمر = أيام التأخر (الأصل في AR/AP).</summary>
        DueDate = 0,

        /// <summary>من تاريخ الفاتورة: عمر الدين نفسه ولو لم يستحق بعد.</summary>
        InvoiceDate = 1
    }

    /// <summary>
    /// بند مفتوح واحد (فاتورة/مستخلص) في أعمار المدينين أو
    /// الدائنين. PaidAmount هو المخصّص لهذا البند تحديدًا من
    /// السدادات، لا إجمالي سدادات الطرف.
    /// </summary>
    public sealed class Plan4OpenItemInput
    {
        public string Id { get; init; } = string.Empty;
        public string PartyId { get; init; } = string.Empty;
        public string PartyName { get; init; } = string.Empty;
        public Plan4FinanceDirection Direction { get; init; }
        public string Currency { get; init; } = string.Empty;
        public DateOnly InvoiceDate { get; init; }
        public DateOnly DueDate { get; init; }
        public decimal OriginalAmount { get; init; }
        public decimal PaidAmount { get; init; }
    }

    /// <summary>
    /// شريحة عمر واحدة. الشريحة الأولى دائمًا «غير مستحق بعد»
    /// (أيام التأخر ≤ صفر، والمستحق اليوم ليس متأخرًا)، ثم
    /// شرائح بحدود عليا شاملة، وآخر شريحة مفتوحة من فوق.
    /// </summary>
    public sealed class Plan4AgingBucket
    {
        public int Index { get; init; }
        public string Label { get; init; } = string.Empty;

        /// <summary>أدنى أيام تأخر في الشريحة، null لشريحة غير المستحق.</summary>
        public int? MinDaysPastDue { get; init; }

        /// <summary>أعلى أيام تأخر شاملة، null للشريحة المفتوحة الأخيرة.</summary>
        public int? MaxDaysPastDue { get; init; }

        public decimal Amount { get; init; }
        public int Count { get; init; }

        /// <summary>حصة الشريحة من إجمالي المفتوح، بخانتين.</summary>
        public decimal PercentOfOutstanding { get; init; }
    }

    /// <summary>
    /// تفصيل طرف واحد داخل الملخص: إجماليه ومتأخره ومبالغه
    /// موزعة على الشرائح بنفس ترتيب شرائح الملخص تمامًا.
    /// </summary>
    public sealed class Plan4AgingParty
    {
        public string PartyId { get; init; } = string.Empty;
        public string PartyName { get; init; } = string.Empty;
        public decimal TotalOutstanding { get; init; }
        public decimal OverdueAmount { get; init; }
        public int OpenCount { get; init; }
        public IReadOnlyList<decimal> BucketAmounts { get; init; }
            = Array.Empty<decimal>();
    }

    /// <summary>أعمار اتجاه واحد وعملة واحدة عند تاريخ قياس واحد.</summary>
    public sealed class Plan4AgingSummary
    {
        public Plan4FinanceDirection Direction { get; init; }
        public string Currency { get; init; } = string.Empty;
        public DateOnly AsOf { get; init; }
        public Plan4AgingBasis Basis { get; init; }

        /// <summary>إجمالي المفتوح غير المسدد (مجموع الشرائح).</summary>
        public decimal TotalOutstanding { get; init; }

        /// <summary>المفتوح غير المستحق بعد (الشريحة الأولى).</summary>
        public decimal NotYetDueAmount { get; init; }

        /// <summary>المفتوح المتأخر فعلًا (كل الشرائح بعد الأولى).</summary>
        public decimal OverdueAmount { get; init; }

        public int OpenCount { get; init; }

        /// <summary>بنود سُددت بالكامل: خارج الشرائح لكنها معدودة.</summary>
        public int SettledCount { get; init; }

        /// <summary>رصيد دائن من سداد زائد عن قيمة البند، خارج الشرائح.</summary>
        public decimal CreditBalanceAmount { get; init; }
        public int CreditBalanceCount { get; init; }

        /// <summary>
        /// متوسط أيام التأخر مرجحًا بالمبلغ على كل المفتوح
        /// (غير المستحق بصفر يوم)، بخانتين.
        /// </summary>
        public decimal WeightedAverageDaysPastDue { get; init; }

        /// <summary>أكبر تأخر بين البنود المفتوحة، صفر إن لا متأخر.</summary>
        public int OldestDaysPastDue { get; init; }

        public IReadOnlyList<Plan4AgingBucket> Buckets { get; init; }
            = Array.Empty<Plan4AgingBucket>();

        /// <summary>الأطراف مرتبة تنازليًا بالإجمالي المفتوح.</summary>
        public IReadOnlyList<Plan4AgingParty> Parties { get; init; }
            = Array.Empty<Plan4AgingParty>();
    }

    /// <summary>نتيجة الأعمار كاملة مع تنبيهات جودة البيانات.</summary>
    public sealed class Plan4AgingResult
    {
        public IReadOnlyList<Plan4AgingSummary> Summaries { get; init; }
            = Array.Empty<Plan4AgingSummary>();
        public IReadOnlyList<string> Warnings { get; init; }
            = Array.Empty<string>();
    }

    /// <summary>
    /// منطق نقي لأعمار AR/AP بشرائح عمر. الحدود الافتراضية
    /// 30/60/90/180 يوم تأخر، وقابلة للضبط بحدود عليا موجبة
    /// متصاعدة بصرامة. البند المسدد أو الزائد سداده لا يدخل
    /// الشرائح صامتًا: يُعدّ ويظهر رصيدًا دائنًا عند الزيادة.
    /// </summary>
    public static class Plan4AgingReport
    {
        public static readonly IReadOnlyList<int> DefaultBucketUpperBounds =
            new[] { 30, 60, 90, 180 };

        private sealed class OpenLine
        {
            public Plan4OpenItemInput Input = null!;
            public string Currency = string.Empty;
            public decimal Outstanding;
            public int DaysPastDue;
            public int BucketIndex;
        }

        public static Plan4AgingResult Build(
            IEnumerable<Plan4OpenItemInput> inputs,
            DateOnly asOf,
            Plan4AgingBasis basis = Plan4AgingBasis.DueDate,
            IReadOnlyList<int>? bucketUpperBounds = null)
        {
            ArgumentNullException.ThrowIfNull(inputs);
            var bounds = ValidateBounds(
                bucketUpperBounds ?? DefaultBucketUpperBounds);
            var items = inputs.ToList();

            var seen = new HashSet<(Plan4FinanceDirection, string)>();
            foreach (var item in items)
            {
                ArgumentNullException.ThrowIfNull(item);
                var id = Plan4FinanceGuard.RequireId(item.Id, nameof(item.Id));
                Plan4FinanceGuard.RequireCurrency(item.Currency);
                Plan4FinanceGuard.RequireNonNegative(
                    item.OriginalAmount, nameof(item.OriginalAmount));
                Plan4FinanceGuard.RequireNonNegative(
                    item.PaidAmount, nameof(item.PaidAmount));
                if (!seen.Add((item.Direction, id)))
                    throw new ArgumentException(
                        $"معرّف بند مفتوح مكرر داخل الاتجاه الواحد: {id}",
                        nameof(inputs));
            }

            var warnings = new List<string>();
            foreach (var item in items)
            {
                if (item.InvoiceDate > asOf)
                    warnings.Add(
                        $"البند {item.Id.Trim()}: تاريخ الفاتورة بعد تاريخ " +
                        "القياس، راجع التاريخ قبل الاعتماد على عمره.");
                if (item.DueDate < item.InvoiceDate)
                    warnings.Add(
                        $"البند {item.Id.Trim()}: تاريخ الاستحقاق قبل " +
                        "تاريخ الفاتورة.");
                if (item.OriginalAmount == 0m)
                    warnings.Add(
                        $"البند {item.Id.Trim()}: قيمته الأصلية صفر.");
            }

            var summaries = items
                .GroupBy(i => (
                    i.Direction,
                    Currency: Plan4FinanceGuard.RequireCurrency(i.Currency)))
                .OrderBy(g => g.Key.Direction)
                .ThenBy(g => g.Key.Currency, StringComparer.Ordinal)
                .Select(g => BuildSummary(
                    g.ToList(), g.Key.Direction, g.Key.Currency,
                    asOf, basis, bounds))
                .ToList();

            return new Plan4AgingResult
            {
                Summaries = summaries,
                Warnings = warnings
            };
        }

        private static Plan4AgingSummary BuildSummary(
            List<Plan4OpenItemInput> items,
            Plan4FinanceDirection direction,
            string currency,
            DateOnly asOf,
            Plan4AgingBasis basis,
            IReadOnlyList<int> bounds)
        {
            var bucketCount = bounds.Count + 2;
            var open = new List<OpenLine>();
            var settledCount = 0;
            var creditAmount = 0m;
            var creditCount = 0;

            foreach (var item in items)
            {
                var outstanding = item.OriginalAmount - item.PaidAmount;
                if (outstanding < 0m)
                {
                    creditAmount += -outstanding;
                    creditCount++;
                    continue;
                }
                if (outstanding == 0m)
                {
                    if (item.OriginalAmount > 0m)
                        settledCount++;
                    continue;
                }

                var basisDate = basis == Plan4AgingBasis.DueDate
                    ? item.DueDate
                    : item.InvoiceDate;
                var days = asOf.DayNumber - basisDate.DayNumber;
                open.Add(new OpenLine
                {
                    Input = item,
                    Currency = currency,
                    Outstanding = outstanding,
                    DaysPastDue = days,
                    BucketIndex = BucketIndexFor(days, bounds)
                });
            }

            var total = open.Sum(l => l.Outstanding);
            var buckets = new List<Plan4AgingBucket>(bucketCount);
            for (var i = 0; i < bucketCount; i++)
            {
                var inBucket = open.Where(l => l.BucketIndex == i).ToList();
                var amount = inBucket.Sum(l => l.Outstanding);
                buckets.Add(new Plan4AgingBucket
                {
                    Index = i,
                    Label = BucketLabel(i, bounds),
                    MinDaysPastDue = i == 0
                        ? null
                        : i == 1 ? 1 : bounds[i - 2] + 1,
                    MaxDaysPastDue = i == 0 || i == bucketCount - 1
                        ? null
                        : bounds[i - 1],
                    Amount = amount,
                    Count = inBucket.Count,
                    PercentOfOutstanding =
                        Plan4FinanceGuard.Percent(amount, total) ?? 0m
                });
            }

            var parties = open
                .GroupBy(l => (
                    PartyId: (l.Input.PartyId ?? string.Empty).Trim(),
                    PartyName: (l.Input.PartyName ?? string.Empty).Trim()))
                .Select(g =>
                {
                    var amounts = new decimal[bucketCount];
                    foreach (var line in g)
                        amounts[line.BucketIndex] += line.Outstanding;
                    return new Plan4AgingParty
                    {
                        PartyId = g.Key.PartyId,
                        PartyName = g.Key.PartyName,
                        TotalOutstanding = g.Sum(l => l.Outstanding),
                        OverdueAmount = g
                            .Where(l => l.BucketIndex > 0)
                            .Sum(l => l.Outstanding),
                        OpenCount = g.Count(),
                        BucketAmounts = amounts
                    };
                })
                .OrderByDescending(p => p.TotalOutstanding)
                .ThenBy(p => p.PartyId, StringComparer.Ordinal)
                .ToList();

            return new Plan4AgingSummary
            {
                Direction = direction,
                Currency = currency,
                AsOf = asOf,
                Basis = basis,
                TotalOutstanding = total,
                NotYetDueAmount = buckets[0].Amount,
                OverdueAmount = total - buckets[0].Amount,
                OpenCount = open.Count,
                SettledCount = settledCount,
                CreditBalanceAmount = creditAmount,
                CreditBalanceCount = creditCount,
                WeightedAverageDaysPastDue = total == 0m
                    ? 0m
                    : Plan4FinanceGuard.RoundMoney(
                        open.Sum(l =>
                            l.Outstanding * Math.Max(0, l.DaysPastDue))
                        / total),
                OldestDaysPastDue = open.Count == 0
                    ? 0
                    : Math.Max(0, open.Max(l => l.DaysPastDue)),
                Buckets = buckets,
                Parties = parties
            };
        }

        private static int BucketIndexFor(int daysPastDue, IReadOnlyList<int> bounds)
        {
            if (daysPastDue <= 0)
                return 0;
            for (var i = 0; i < bounds.Count; i++)
            {
                if (daysPastDue <= bounds[i])
                    return i + 1;
            }
            return bounds.Count + 1;
        }

        private static string BucketLabel(int index, IReadOnlyList<int> bounds)
        {
            if (index == 0)
                return "غير مستحق بعد";
            if (index == bounds.Count + 1)
                return $"أكثر من {bounds[bounds.Count - 1]} يوم";
            var from = index == 1 ? 1 : bounds[index - 2] + 1;
            return $"{from}–{bounds[index - 1]} يوم";
        }

        private static IReadOnlyList<int> ValidateBounds(
            IReadOnlyList<int> bounds)
        {
            if (bounds.Count == 0)
                throw new ArgumentException(
                    "حدود شرائح العمر لا تكون فارغة.",
                    nameof(bounds));
            for (var i = 0; i < bounds.Count; i++)
            {
                if (bounds[i] <= 0)
                    throw new ArgumentOutOfRangeException(
                        nameof(bounds), bounds[i],
                        "حد شريحة العمر موجب.");
                if (i > 0 && bounds[i] <= bounds[i - 1])
                    throw new ArgumentException(
                        "حدود شرائح العمر متصاعدة بصرامة.",
                        nameof(bounds));
            }
            return bounds.ToList();
        }
    }
}
