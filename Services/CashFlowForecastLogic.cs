using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>بند موسّع بتاريخ فعلي داخل الأفق (بعد فك التكرار).</summary>
    public sealed record CashFlowOccurrence(
        CashFlowPlanItem Item, DateTime Date);

    /// <summary>فترة توقع واحدة 0-30 / 31-60 / 61-90.</summary>
    public sealed class CashFlowBucket
    {
        public string Label { get; init; } = string.Empty;
        public decimal Inflow { get; init; }
        public decimal Outflow { get; init; }
        public decimal Net => Inflow - Outflow;
        /// <summary>الرصيد التراكمي عند نهاية الفترة.</summary>
        public decimal ClosingBalance { get; init; }
        public IReadOnlyList<CashFlowOccurrence> Items { get; init; }
            = Array.Empty<CashFlowOccurrence>();
    }

    /// <summary>
    /// نتيجة توقع بسيناريو واحد. غير المؤرخ وفائت التاريخ
    /// سطران مستقلان لا يذوبان في الفترات تخمينًا.
    /// </summary>
    public sealed class CashFlowForecastResult
    {
        public DateTime GeneratedAt { get; init; }
        public decimal OpeningBalance { get; init; }
        public decimal CustodyBalance { get; init; }
        public IReadOnlyList<CashFlowBucket> Buckets { get; init; }
            = Array.Empty<CashFlowBucket>();
        public IReadOnlyList<CashFlowPlanItem> Undated { get; init; }
            = Array.Empty<CashFlowPlanItem>();
        public IReadOnlyList<CashFlowOccurrence> Overdue { get; init; }
            = Array.Empty<CashFlowOccurrence>();
        /// <summary>أدنى رصيد ختامي فترة وفترته — أهم من رصيد النهاية.</summary>
        public decimal LowestClosingBalance { get; init; }
        public string LowestBucketLabel { get; init; } = string.Empty;
        /// <summary>تنبيهات جودة بيانات الافتتاحي/البنود، عربية صريحة.</summary>
        public IReadOnlyList<string> DataQualityWarnings { get; init; }
            = Array.Empty<string>();
    }

    /// <summary>
    /// منطق توقع نقدي نقي 30/60/90 (بند 9): فترات تراكمية،
    /// سيناريوهان (مؤكد فقط / مؤكد+متوقع)، محتمل خارج
    /// الاثنين، مستبعد خارج الكل، تكرار شهري يقف عند الأفق،
    /// وغير مؤرخ/فائت تاريخه ظاهرين لا منزلقين صامتًا.
    /// لا نسب احتمال تحصيل مخترعة.
    /// </summary>
    public static class CashFlowForecastLogic
    {
        public const int HorizonDays = 90;

        private static readonly (int From, int To, string Label)[] Periods =
        {
            (0, 30, "خلال 30 يومًا"),
            (31, 60, "من 31 إلى 60 يومًا"),
            (61, 90, "من 61 إلى 90 يومًا")
        };

        public static bool IncludedInScenario(
            CashFlowCertainty certainty, bool confirmedOnly) =>
            certainty == CashFlowCertainty.Confirmed
            || (!confirmedOnly
                && certainty == CashFlowCertainty.Expected);

        /// <summary>فك تكرار بند داخل [from, to] شاملًا الطرفين.</summary>
        public static IEnumerable<DateTime> ExpandDates(
            DateTime first, int? recurrenceMonths,
            DateTime from, DateTime to)
        {
            if (recurrenceMonths is not > 0)
            {
                if (first.Date >= from.Date && first.Date <= to.Date)
                    yield return first.Date;
                yield break;
            }
            var date = first.Date;
            // حد أمان ضد تكرار لا نهائي بتواريخ شاذة
            for (int i = 0; i < 120 && date <= to.Date; i++)
            {
                if (date >= from.Date)
                    yield return date;
                date = date.AddMonths(recurrenceMonths.Value);
            }
        }

        public static CashFlowForecastResult Build(
            IEnumerable<CashFlowPlanItem> items,
            decimal openingBalance,
            decimal custodyBalance,
            DateTime today,
            bool confirmedOnly,
            decimal? safetyFloor = null)
        {
            var allItems = items.ToList();
            int possibleCount = allItems.Count(i => !i.IsExcluded
                && i.Certainty == CashFlowCertainty.Possible);
            var list = allItems
                .Where(i => !i.IsExcluded
                            && IncludedInScenario(i.Certainty, confirmedOnly))
                .ToList();
            var horizonEnd = today.Date.AddDays(HorizonDays);

            // المقترح غير المثبت لا يدخل أي فترة: يعامل كغير
            // مؤرخ حتى يؤكده المستخدم بنفسه
            var undated = list
                .Where(i => i.ExpectedDate == null || i.IsSuggestedDate)
                .ToList();
            list = list.Where(i => !i.IsSuggestedDate).ToList();

            var occurrences = new List<CashFlowOccurrence>();
            var overdue = new List<CashFlowOccurrence>();
            foreach (var item in list.Where(i => i.ExpectedDate != null))
            {
                var first = item.ExpectedDate!.Value.Date;
                if (first < today.Date
                    && item.RecurrenceMonths is not > 0)
                {
                    // فائت تاريخه يظهر ليُعاد تأريخه صراحة،
                    // لا ينزلق صامتًا للفترة التالية
                    overdue.Add(new CashFlowOccurrence(item, first));
                    continue;
                }
                foreach (var date in ExpandDates(
                             first, item.RecurrenceMonths,
                             today.Date, horizonEnd))
                    occurrences.Add(new CashFlowOccurrence(item, date));
            }

            var buckets = new List<CashFlowBucket>();
            decimal running = openingBalance;
            foreach (var (from, to, label) in Periods)
            {
                var inBucket = occurrences
                    .Where(o =>
                    {
                        int day = (o.Date - today.Date).Days;
                        return day >= from && day <= to;
                    })
                    .OrderBy(o => o.Date)
                    .ToList();
                decimal inflow = inBucket
                    .Where(o => o.Item.Direction == CashFlowDirection.Inflow)
                    .Sum(o => o.Item.Amount);
                decimal outflow = inBucket
                    .Where(o => o.Item.Direction == CashFlowDirection.Outflow)
                    .Sum(o => o.Item.Amount);
                running += inflow - outflow;
                buckets.Add(new CashFlowBucket
                {
                    Label = label,
                    Inflow = inflow,
                    Outflow = outflow,
                    ClosingBalance = running,
                    Items = inBucket
                });
            }

            var lowest = buckets.OrderBy(b => b.ClosingBalance).First();
            var warnings = new List<string>();
            if (openingBalance < 0)
                warnings.Add(
                    "تنبيه جودة بيانات: الرصيد الافتتاحي من الخزينة " +
                    "سالب كما هو مسجل، فقد تكون الحسابات متداخلة قيد " +
                    "مراجعة؛ التوقع مبني عليه كما هو ولم يُصفَّر تجميلًا، " +
                    "فلا تقرأ أرقامه كدقيقة حتى يُحسم الافتتاحي.");
            if (undated.Count > 0)
                warnings.Add(
                    $"يوجد {undated.Count} بندًا غير مؤرخ خارج الفترات؛ " +
                    "التوقع ناقص حتى تُضبط تواريخها.");
            if (overdue.Count > 0)
                warnings.Add(
                    $"يوجد {overdue.Count} بندًا فات تاريخه المتوقع؛ " +
                    "أعد تأريخه صراحة أو استبعده بسبب.");
            if (undated.Any(i => i.IsSuggestedDate))
                warnings.Add(
                    "بعض التواريخ مقترحة من البرنامج وغير مثبتة؛ " +
                    "راجعها وأكّدها قبل الاعتماد على فترتها.");
            if (possibleCount > 0)
                warnings.Add(
                    $"يوجد {possibleCount} بندًا بيقين «محتمل» خارج " +
                    "السيناريوهين معًا؛ لا يدخل التوقع حتى ترفع يقينه " +
                    "إلى متوقع أو مؤكد.");
            if (safetyFloor.HasValue
                && lowest.ClosingBalance < safetyFloor.Value)
                warnings.Add(
                    $"فجوة: أدنى رصيد متوقع ({lowest.ClosingBalance:N2}) " +
                    $"في الفترة {lowest.Label} دون حد الأمان " +
                    $"({safetyFloor.Value:N2}).");

            return new CashFlowForecastResult
            {
                GeneratedAt = today,
                OpeningBalance = openingBalance,
                CustodyBalance = custodyBalance,
                Buckets = buckets,
                Undated = undated,
                Overdue = overdue,
                LowestClosingBalance = lowest.ClosingBalance,
                LowestBucketLabel = lowest.Label,
                DataQualityWarnings = warnings
            };
        }
    }
}
