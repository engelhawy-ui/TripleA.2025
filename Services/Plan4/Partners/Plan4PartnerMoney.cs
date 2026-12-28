
namespace SimpleAccountingAppNew.Services.Plan4.Partners
{
    /// <summary>
    /// نقود الشركاء بالقرش: تقريب معلن، ورفض كسور أصغر من
    /// قرش في المدخلات، وتوزيع مبلغ على أوزان بأكبر باقٍ بحيث
    /// يساوي مجموع الأنصبة المبلغ تمامًا — لا قرش يضيع ولا
    /// قرش يُخترع، والتعادل يُحسم برقم الشريك الأصغر ثابتًا.
    /// </summary>
    internal static class Plan4PartnerMoney
    {
        public static decimal RoundPenny(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        public static bool IsPennyExact(decimal value) =>
            value == RoundPenny(value);

        public static void EnsurePennyExact(decimal value, string paramName)
        {
            if (!IsPennyExact(value))
                throw new ArgumentException(
                    "المبلغ يجب أن يكون بالقرش تمامًا (خانتان عشريتان)؛ "
                    + "لا يُقرَّب مبلغ مدخل صامتًا.",
                    paramName);
        }

        public static void EnsurePositivePenny(decimal value, string paramName)
        {
            EnsurePennyExact(value, paramName);
            if (value <= 0m)
                throw new ArgumentException(
                    "المبلغ يجب أن يكون أكبر من صفر.", paramName);
        }

        /// <summary>
        /// توزيع مبلغ موقّع بالقرش على أوزان غير سالبة مرتبة
        /// برقم الشريك. كل نصيب بالقرش، والمجموع يساوي المبلغ
        /// تمامًا. أوزان كلها صفر تعيد أصفارًا (المستدعي يعلن
        /// غير الموزّع). الخسارة تُوزّع بمقدارها ثم تُوقَّع.
        /// </summary>
        public static decimal[] AllocateByWeights(
            decimal amount,
            IReadOnlyList<(int PartnerId, decimal Weight)> weights)
        {
            EnsurePennyExact(amount, nameof(amount));
            var result = new decimal[weights.Count];
            decimal totalWeight = 0m;
            foreach (var w in weights)
            {
                if (w.Weight < 0m)
                    throw new ArgumentException(
                        "أوزان التوزيع لا تكون سالبة.", nameof(weights));
                totalWeight += w.Weight;
            }
            if (weights.Count == 0 || totalWeight == 0m || amount == 0m)
                return result;

            decimal sign = amount < 0m ? -1m : 1m;
            decimal magnitude = Math.Abs(amount);
            var fractions = new decimal[weights.Count];
            decimal allocated = 0m;
            for (int i = 0; i < weights.Count; i++)
            {
                decimal exact = magnitude * weights[i].Weight / totalWeight;
                decimal floored = Math.Floor(exact * 100m) / 100m;
                result[i] = floored;
                fractions[i] = exact - floored;
                allocated += floored;
            }

            // باقي القروش عدد صحيح صغير (أقل من عدد أصحاب الوزن
            // الموجب نظريًا)؛ الحلقة تحتمل أي انحراف قسمة عشري
            // نادر فتضيف أو تسترد قرشًا قرشًا حتى التطابق التام.
            decimal remainingPennies =
                Math.Round((magnitude - allocated) * 100m);
            var largestFirst = Enumerable.Range(0, weights.Count)
                .Where(i => weights[i].Weight > 0m)
                .OrderByDescending(i => fractions[i])
                .ThenBy(i => weights[i].PartnerId)
                .ToList();
            int cursor = 0;
            while (remainingPennies > 0m && largestFirst.Count > 0)
            {
                result[largestFirst[cursor % largestFirst.Count]] += 0.01m;
                remainingPennies -= 1m;
                cursor++;
            }
            var smallestFirst = largestFirst
                .OrderBy(i => fractions[i])
                .ThenByDescending(i => weights[i].PartnerId)
                .ToList();
            cursor = 0;
            while (remainingPennies < 0m && smallestFirst.Count > 0)
            {
                int index = smallestFirst[cursor % smallestFirst.Count];
                if (result[index] >= 0.01m)
                {
                    result[index] -= 0.01m;
                    remainingPennies += 1m;
                }
                cursor++;
                if (cursor > smallestFirst.Count * 1000)
                    break; // لا يحدث عمليًا؛ حماية من حلقة لا نهائية
            }

            for (int i = 0; i < result.Length; i++)
                result[i] *= sign;
            return result;
        }
    }

    /// <summary>
    /// تحقق مشترك لمدخلات الشركاء: شركاء بلا تكرار، أرصدة
    /// افتتاحية لشركاء معروفين، معرفات حركات/قيود غير مكررة،
    /// ومبالغ بالقرش. خطأ البيانات استثناء صريح برسالة عربية،
    /// لا تصحيح صامت يغيّر رقمًا ماليًا.
    /// </summary>
    internal static class Plan4PartnerValidation
    {
        public static List<Plan4Partner> Partners(
            IReadOnlyList<Plan4Partner>? partners)
        {
            if (partners == null || partners.Count == 0)
                throw new ArgumentException(
                    "يلزم شريك واحد على الأقل.", nameof(partners));
            var seen = new HashSet<int>();
            var result = new List<Plan4Partner>(partners.Count);
            foreach (var partner in partners)
            {
                if (partner == null)
                    throw new ArgumentException(
                        "قائمة الشركاء فيها عنصر فارغ.", nameof(partners));
                if (partner.PartnerId <= 0)
                    throw new ArgumentException(
                        "رقم الشريك يجب أن يكون أكبر من صفر.",
                        nameof(partners));
                if (string.IsNullOrWhiteSpace(partner.Name))
                    throw new ArgumentException(
                        "اسم الشريك مطلوب.", nameof(partners));
                if (!seen.Add(partner.PartnerId))
                    throw new ArgumentException(
                        $"رقم الشريك {partner.PartnerId} مكرر.",
                        nameof(partners));
                result.Add(partner with { Name = partner.Name.Trim() });
            }
            return result.OrderBy(p => p.PartnerId).ToList();
        }

        public static void Period(Plan4Period? period)
        {
            if (period == null)
                throw new ArgumentNullException(nameof(period));
            if (period.From == DateOnly.MinValue
                || period.ToInclusive == DateOnly.MinValue)
                throw new ArgumentException(
                    "تواريخ الفترة مطلوبة.", nameof(period));
            if (period.ToInclusive < period.From)
                throw new ArgumentException(
                    "نهاية الفترة قبل بدايتها.", nameof(period));
        }

        public static Dictionary<int, Plan4OpeningBalances> Openings(
            IReadOnlyList<Plan4OpeningBalances>? openings,
            HashSet<int> partnerIds)
        {
            var result = new Dictionary<int, Plan4OpeningBalances>();
            if (openings == null) return result;
            foreach (var opening in openings)
            {
                if (opening == null)
                    throw new ArgumentException(
                        "الأرصدة الافتتاحية فيها عنصر فارغ.",
                        nameof(openings));
                if (!partnerIds.Contains(opening.PartnerId))
                    throw new ArgumentException(
                        $"رصيد افتتاحي لشريك غير معروف {opening.PartnerId}.",
                        nameof(openings));
                Plan4PartnerMoney.EnsurePennyExact(
                    opening.Capital, nameof(openings));
                Plan4PartnerMoney.EnsurePennyExact(
                    opening.Current, nameof(openings));
                if (opening.Capital < 0m)
                    throw new ArgumentException(
                        "رأس المال الافتتاحي لا يكون سالبًا.",
                        nameof(openings));
                if (!result.TryAdd(opening.PartnerId, opening))
                    throw new ArgumentException(
                        $"رصيد افتتاحي مكرر للشريك {opening.PartnerId}.",
                        nameof(openings));
            }
            return result;
        }

        public static List<Plan4CapitalMovement> CapitalMovements(
            IReadOnlyList<Plan4CapitalMovement>? movements,
            HashSet<int> partnerIds)
        {
            var result = new List<Plan4CapitalMovement>();
            if (movements == null) return result;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var movement in movements)
            {
                if (movement == null)
                    throw new ArgumentException(
                        "حركات رأس المال فيها عنصر فارغ.",
                        nameof(movements));
                EnsureId(movement.Id, seen, nameof(movements));
                if (!partnerIds.Contains(movement.PartnerId))
                    throw new ArgumentException(
                        $"حركة رأس مال لشريك غير معروف {movement.PartnerId}.",
                        nameof(movements));
                if (movement.Date == DateOnly.MinValue)
                    throw new ArgumentException(
                        "تاريخ حركة رأس المال مطلوب.", nameof(movements));
                Plan4PartnerMoney.EnsurePositivePenny(
                    movement.Amount, nameof(movements));
                result.Add(movement);
            }
            return result
                .OrderBy(m => m.Date)
                .ThenBy(m => m.PartnerId)
                .ThenBy(m => m.Id, StringComparer.Ordinal)
                .ToList();
        }

        public static List<Plan4CurrentEntry> CurrentEntries(
            IReadOnlyList<Plan4CurrentEntry>? entries,
            HashSet<int> partnerIds)
        {
            var result = new List<Plan4CurrentEntry>();
            if (entries == null) return result;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry == null)
                    throw new ArgumentException(
                        "قيود الحساب الجاري فيها عنصر فارغ.",
                        nameof(entries));
                EnsureId(entry.Id, seen, nameof(entries));
                if (!partnerIds.Contains(entry.PartnerId))
                    throw new ArgumentException(
                        $"قيد جارٍ لشريك غير معروف {entry.PartnerId}.",
                        nameof(entries));
                if (entry.Date == DateOnly.MinValue)
                    throw new ArgumentException(
                        "تاريخ قيد الحساب الجاري مطلوب.", nameof(entries));
                Plan4PartnerMoney.EnsurePennyExact(
                    entry.Amount, nameof(entries));
                if (entry.Kind == Plan4CurrentEntryKind.Adjustment)
                {
                    if (entry.Amount == 0m)
                        throw new ArgumentException(
                            "تسوية الجاري لا تكون صفرًا.", nameof(entries));
                }
                else if (entry.Amount <= 0m)
                {
                    throw new ArgumentException(
                        "مبلغ قيد الجاري مقدار موجب؛ الإشارة من نوعه، "
                        + "والتسوية وحدها موقّعة.",
                        nameof(entries));
                }
                result.Add(entry);
            }
            return result
                .OrderBy(e => e.Date)
                .ThenBy(e => e.PartnerId)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
        }

        public static List<Plan4ShareSlice> ShareSlices(
            IReadOnlyList<Plan4ShareSlice>? slices,
            HashSet<int> partnerIds)
        {
            var result = new List<Plan4ShareSlice>();
            if (slices == null) return result;
            foreach (var slice in slices)
            {
                if (slice == null)
                    throw new ArgumentException(
                        "شرائح الأسهم فيها عنصر فارغ.", nameof(slices));
                if (!partnerIds.Contains(slice.PartnerId))
                    throw new ArgumentException(
                        $"شريحة أسهم لشريك غير معروف {slice.PartnerId}.",
                        nameof(slices));
                if (slice.From == DateOnly.MinValue)
                    throw new ArgumentException(
                        "تاريخ سريان الأسهم مطلوب.", nameof(slices));
                if (slice.Shares < 0m)
                    throw new ArgumentException(
                        "الأسهم لا تكون سالبة.", nameof(slices));
                if (slice.ToExclusive.HasValue
                    && slice.ToExclusive.Value <= slice.From)
                    throw new ArgumentException(
                        "نهاية سريان الأسهم يجب أن تكون بعد بدايتها.",
                        nameof(slices));
                result.Add(slice);
            }

            foreach (var group in result.GroupBy(s => s.PartnerId))
            {
                var ordered = group.OrderBy(s => s.From).ToList();
                for (int i = 1; i < ordered.Count; i++)
                {
                    var previous = ordered[i - 1];
                    if (!previous.ToExclusive.HasValue
                        || ordered[i].From < previous.ToExclusive.Value)
                        throw new ArgumentException(
                            $"شرائح أسهم الشريك {group.Key} متداخلة؛ "
                            + "التداخل يضاعف الوزن فلا يُجمع صامتًا.",
                            nameof(slices));
                }
            }
            return result
                .OrderBy(s => s.PartnerId)
                .ThenBy(s => s.From)
                .ToList();
        }

        private static void EnsureId(
            string? id, HashSet<string> seen, string paramName)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException(
                    "معرف الحركة/القيد مطلوب حتى لا يتكرر القيد.",
                    paramName);
            if (!seen.Add(id.Trim()))
                throw new ArgumentException(
                    $"معرف مكرر «{id.Trim()}»؛ التكرار قد يعني قيدًا مضاعفًا.",
                    paramName);
        }
    }
}
