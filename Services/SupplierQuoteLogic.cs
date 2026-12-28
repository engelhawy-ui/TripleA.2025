using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>نتيجة مقارنة عرض واحد بأساس معلن ونواقصه الصريحة.</summary>
    public sealed record SupplierQuoteComparison(
        SupplierQuote Quote,
        string SupplierName,
        decimal LinesTotal,
        decimal? LandedTotal,
        decimal? LandedUnitPrice,
        bool IsComplete,
        bool IsEligible,
        int? Rank,
        decimal? DifferenceFromBest,
        decimal? DifferencePercentFromBest,
        bool IsFastestDelivery,
        IReadOnlyList<string> Issues)
    {
        public string LandedTotalText => LandedTotal.HasValue
            ? LandedTotal.Value.ToString("N2",
                System.Globalization.CultureInfo.InvariantCulture) + " ج.م"
            : "غير مكتمل — انظر النواقص";

        public string RankText => Rank.HasValue
            ? $"الأفضل رقم {Rank.Value}"
            : "خارج الترتيب";
    }

    /// <summary>
    /// منطق مقارنة عروض الموردين النقي (بند 13) بشروط سند
    /// الملزمة: لا يقرأ دفتر الأسعار المحلي غير المتزامن
    /// إطلاقًا (العرض مكتفٍ بذاته)، ولا تحويل وحدات بأي
    /// معامل — وحدة مختلفة توقف ترتيب العرض برسالة صريحة،
    /// و«غير مذكور» في النقل أو الضريبة أو الخصم تظهر
    /// ناقصًا ولا تُحسب صفرًا فلا إجمالي واصل مكتمل ولا
    /// ترتيب. المنتهي الصلاحية وبلا صلاحية مذكورة خارج
    /// الترتيب. الترتيب للإجمالي الواصل المؤهل فقط، وأسرع
    /// توريد يُعلَّم منفصلًا بلا درجة مركبة مخترعة.
    /// </summary>
    public static class SupplierQuoteLogic
    {
        public const string BasisText =
            "الإجمالي الواصل = سطور العرض + النقل + الضريبة " +
            "(إن لم تكن شاملة) − الخصم، كما وردت في العرض؛ " +
            "وشروط الدفع معروضة نصًا بلا تحويل لقيمة نقدية.";

        public static List<SupplierQuoteComparison> Compare(
            SupplierQuoteRequest request,
            IEnumerable<(SupplierQuote Quote, string SupplierName,
                IReadOnlyList<SupplierQuoteLine> Lines)> offers,
            DateTime today)
        {
            var offerList = offers.ToList();
            // إصدار مستبدَل لا يدخل المقارنة الحالية ويبقى في
            // التاريخ؛ الأحدث وحده يمثل مورده.
            var supersededIds = offerList
                .Select(o => o.Quote.SupersedesQuoteId)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .ToHashSet();

            var results = new List<SupplierQuoteComparison>();
            foreach (var (quote, supplierName, lines) in offerList)
            {
                var issues = new List<string>();
                decimal linesTotal = lines.Sum(
                    l => Math.Round(l.Quantity * l.UnitPrice, 2, MidpointRounding.AwayFromZero));

                if (supersededIds.Contains(quote.Id))
                    issues.Add("إصدار سابق استُبدل بإصدار أحدث — للتاريخ فقط");
                if (lines.Count == 0)
                    issues.Add("بلا سطور أسعار");
                if (lines.Any(l => l.Quantity <= 0 || l.UnitPrice < 0))
                    issues.Add("سطر بكمية أو سعر غير صالح");
                if (lines.Any(l => !SameUnit(l.Unit, request.Unit)))
                    issues.Add(
                        $"وحدة مختلفة عن وحدة الاحتياج ({request.Unit}) — " +
                        "لا تحويل وحدات؛ اطلب العرض بنفس الوحدة");
                else if (lines.Count > 0
                         && lines.Sum(l => l.Quantity) != request.Quantity)
                    issues.Add(
                        $"كمية العرض ({lines.Sum(l => l.Quantity):0.####}) " +
                        $"مختلفة عن كمية الاحتياج ({request.Quantity:0.####})");

                if (!quote.ValidUntil.HasValue)
                    issues.Add("صلاحية العرض غير مذكورة");
                else if (quote.ValidUntil.Value.Date < today.Date)
                    issues.Add(
                        $"انتهت صلاحية العرض في {quote.ValidUntil.Value:yyyy-MM-dd}");

                bool complete = true;
                if (!quote.TransportAmount.HasValue)
                {
                    issues.Add("النقل غير مذكور");
                    complete = false;
                }
                if (quote.TaxBasis == SupplierQuoteTaxBases.NotStated)
                {
                    issues.Add("أساس الضريبة غير مذكور");
                    complete = false;
                }
                else if (quote.TaxBasis == SupplierQuoteTaxBases.Excluded
                         && !quote.TaxAmount.HasValue)
                {
                    issues.Add("مبلغ الضريبة غير مذكور والعرض غير شاملها");
                    complete = false;
                }
                if (!quote.DiscountAmount.HasValue)
                {
                    issues.Add("الخصم غير مذكور");
                    complete = false;
                }
                if (lines.Count == 0)
                    complete = false;

                decimal? landed = null;
                if (complete)
                {
                    landed = Math.Round(
                        linesTotal
                        + quote.TransportAmount!.Value
                        + (quote.TaxBasis == SupplierQuoteTaxBases.Excluded
                            ? quote.TaxAmount!.Value
                            : 0m)
                        - quote.DiscountAmount!.Value, 2,
                        MidpointRounding.AwayFromZero);
                }

                bool eligible = landed.HasValue && issues.Count == 0;
                decimal? landedUnit = eligible && request.Quantity > 0
                    ? Math.Round(landed!.Value / request.Quantity, 2, MidpointRounding.AwayFromZero)
                    : null;

                results.Add(new SupplierQuoteComparison(
                    quote, supplierName, linesTotal, landed, landedUnit,
                    complete, eligible, null, null, null, false, issues));
            }

            var ranked = results
                .Where(r => r.IsEligible)
                .OrderBy(r => r.LandedTotal!.Value)
                .ThenBy(r => r.Quote.DeliveryDays ?? int.MaxValue)
                .ThenBy(r => r.Quote.Id)
                .ToList();
            decimal? best = ranked.FirstOrDefault()?.LandedTotal;
            int? fastest = ranked
                .Where(r => r.Quote.DeliveryDays.HasValue)
                .Select(r => r.Quote.DeliveryDays!.Value)
                .DefaultIfEmpty()
                .Min();
            bool hasFastest = ranked.Any(
                r => r.Quote.DeliveryDays.HasValue);

            return results.Select(r =>
            {
                int index = ranked.FindIndex(x => x.Quote.Id == r.Quote.Id);
                if (index < 0)
                    return r;
                decimal diff = r.LandedTotal!.Value - best!.Value;
                return r with
                {
                    Rank = index + 1,
                    DifferenceFromBest = diff,
                    DifferencePercentFromBest = best.Value > 0
                        ? Math.Round(diff / best.Value * 100m, 2, MidpointRounding.AwayFromZero)
                        : null,
                    IsFastestDelivery = hasFastest
                        && r.Quote.DeliveryDays.HasValue
                        && r.Quote.DeliveryDays.Value == fastest
                };
            })
            .OrderBy(r => r.Rank ?? int.MaxValue)
            .ThenBy(r => r.Quote.QuoteDate)
            .ThenBy(r => r.Quote.Id)
            .ToList();
        }

        /// <summary>مطابقة وحدة نصية محافظة: قصّ وطيّ حالة فقط، بلا مرادفات ولا تحويل.</summary>
        public static bool SameUnit(string? left, string? right) =>
            string.Equals(
                (left ?? string.Empty).Trim(),
                (right ?? string.Empty).Trim(),
                StringComparison.OrdinalIgnoreCase);
    }
}
