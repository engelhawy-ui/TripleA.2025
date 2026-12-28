
namespace SimpleAccountingAppNew.Services.Plan4.Partners
{
    /// <summary>
    /// توزيع ربح/خسارة الشركاء مرجحًا بالزمن وبدقة قرش:
    /// الوزن = الأساس (رأس مال فعلي أو أسهم سارية) × أيام
    /// بقائه داخل الفترة، فشريك دخل أو زاد رأس ماله في منتصف
    /// الفترة لا يأخذ كنصيب فترة كاملة. التوزيع على الوزن
    /// الكلي مرة واحدة بأكبر باقٍ (لا تقريب مقطعًا مقطعًا
    /// يسرّب قروشًا)، والمقاطع الزمنية في الناتج للمراجعة.
    /// يشمل فائدة رأس مال على جنيه-يوم، وتوزيعًا باعتمادات
    /// (مقابل عمل + فائدة + متبقٍّ مرجح)، وتحويل الناتج إلى
    /// قيود جارٍ جاهزة للقيد عند المستدعي. منطق نقي BCL فقط.
    /// </summary>
    public static class Plan4TimeWeightedDistribution
    {
        /// <summary>
        /// توزيع netProfit موقّعًا بالقرش (سالب = خسارة توزّع
        /// بالأساس نفسه المعلن) على الشركاء بوزنهم الزمني.
        /// بأساس رأس المال: الافتتاحي قبل أقدم حركة، وحركات ما
        /// قبل الفترة تدخل رصيد أولها، وحركة داخلها تسري من
        /// يومها. بأساس الأسهم: الشرائح تُقصّ على الفترة.
        /// مدخلات الأساس الآخر لا تدخل الوزن (حركات رأس المال
        /// مع أساس الأسهم، والشرائح مع أساس رأس المال).
        /// وزن كلي صفر مع مبلغ غير صفري يعيد المبلغ غير موزّع
        /// معلنًا ولا يخترع أساسًا بديلًا صامتًا.
        /// </summary>
        public static Plan4DistributionResult Distribute(
            decimal netProfit,
            Plan4Period period,
            IReadOnlyList<Plan4Partner> partners,
            Plan4ProfitWeightBasis basis,
            IReadOnlyList<Plan4OpeningBalances>? openingBalances = null,
            IReadOnlyList<Plan4CapitalMovement>? capitalMovements = null,
            IReadOnlyList<Plan4ShareSlice>? shareSlices = null)
        {
            Plan4PartnerMoney.EnsurePennyExact(
                netProfit, nameof(netProfit));
            var weights = ComputeWeights(
                period, partners, basis,
                openingBalances, capitalMovements, shareSlices);

            var allocated = Plan4PartnerMoney.AllocateByWeights(
                netProfit,
                weights.Partners
                    .Select(p => (p.PartnerId,
                        weights.WeightByPartner[p.PartnerId]))
                    .ToList());

            var warnings = new List<string>();
            decimal totalAllocated = allocated.Sum();
            decimal undistributed = netProfit - totalAllocated;
            if (undistributed != 0m)
                warnings.Add(
                    $"الوزن الزمني الكلي صفر؛ بقي مبلغ "
                    + $"{undistributed:0.00} غير موزّع. راجع رأس "
                    + "المال/الأسهم السارية داخل الفترة قبل القيد.");
            if (netProfit < 0m)
                warnings.Add(
                    "المبلغ خسارة؛ وُزّعت بالأساس المعلن نفسه "
                    + "وستُقيَّد مدينًا في جاري كل شريك بنصيبه.");

            var lines = new List<Plan4DistributionLine>();
            for (int i = 0; i < weights.Partners.Count; i++)
            {
                var partner = weights.Partners[i];
                decimal weight = weights.WeightByPartner[partner.PartnerId];
                decimal exact = weights.TotalWeight == 0m
                    ? 0m
                    : netProfit * weight / weights.TotalWeight;
                decimal percent = weights.TotalWeight == 0m
                    ? 0m
                    : Math.Round(
                        weight * 100m / weights.TotalWeight, 6,
                        MidpointRounding.AwayFromZero);
                lines.Add(new Plan4DistributionLine(
                    partner.PartnerId,
                    partner.Name,
                    weight,
                    percent,
                    weight / period.Days,
                    exact,
                    allocated[i]));
            }

            return new Plan4DistributionResult(
                netProfit,
                period,
                basis,
                lines,
                weights.Segments,
                weights.TotalWeight,
                totalAllocated,
                undistributed,
                warnings);
        }

        /// <summary>
        /// فائدة رأس مال سنوية على جنيه-يوم الفعلي داخل الفترة:
        /// فائدة الشريك = (رأس ماله × أيامه) × النسبة ÷ (100 ×
        /// 365). المقام 365 ثابت معلن حتى في السنة الكبيسة.
        /// كل سطر مقرّب للقرش، والمجموع مجموع الأسطر المقرّبة.
        /// </summary>
        public static Plan4InterestResult CalculateInterestOnCapital(
            Plan4Period period,
            IReadOnlyList<Plan4Partner> partners,
            decimal annualRatePercent,
            IReadOnlyList<Plan4OpeningBalances>? openingBalances = null,
            IReadOnlyList<Plan4CapitalMovement>? capitalMovements = null)
        {
            if (annualRatePercent < 0m)
                throw new ArgumentException(
                    "نسبة فائدة رأس المال لا تكون سالبة.",
                    nameof(annualRatePercent));
            var weights = ComputeWeights(
                period, partners,
                Plan4ProfitWeightBasis.CapitalTimeWeighted,
                openingBalances, capitalMovements, null);

            var lines = new List<Plan4InterestLine>();
            foreach (var partner in weights.Partners)
            {
                decimal capitalDays =
                    weights.WeightByPartner[partner.PartnerId];
                decimal exact =
                    capitalDays * annualRatePercent / 36500m;
                lines.Add(new Plan4InterestLine(
                    partner.PartnerId,
                    partner.Name,
                    capitalDays,
                    capitalDays / period.Days,
                    exact,
                    Plan4PartnerMoney.RoundPenny(exact)));
            }

            return new Plan4InterestResult(
                period,
                annualRatePercent,
                lines,
                weights.Segments,
                lines.Sum(l => l.InterestAmount));
        }

        /// <summary>
        /// توزيع باعتمادات: مقابل عمل معلن لكل شريك (مقدار
        /// بالقرش عن الفترة كلها) وفائدة رأس مال بالنسبة
        /// المعلنة يُعتمدان أولًا، والباقي — ربحًا كان أو
        /// خسارة إن غلبت الاعتمادات — يوزّع مرجحًا زمنيًا
        /// بالقرش. مجموع المقيَّد في الجاري يساوي الربح تمامًا
        /// متى وُزّع الباقي كله. مقابل العمل والفائدة هنا
        /// اعتماد من الربح لا مصروف خصم أصلًا للوصول إليه.
        /// </summary>
        public static Plan4AppropriationResult DistributeWithAppropriations(
            decimal netProfitBeforeAppropriations,
            Plan4Period period,
            IReadOnlyList<Plan4Partner> partners,
            Plan4ProfitWeightBasis residualBasis,
            IReadOnlyList<Plan4OpeningBalances>? openingBalances = null,
            IReadOnlyList<Plan4CapitalMovement>? capitalMovements = null,
            IReadOnlyList<Plan4ShareSlice>? shareSlices = null,
            IReadOnlyDictionary<int, decimal>? workCompensationByPartner = null,
            decimal interestOnCapitalRatePercent = 0m)
        {
            Plan4PartnerMoney.EnsurePennyExact(
                netProfitBeforeAppropriations,
                nameof(netProfitBeforeAppropriations));
            var orderedPartners = Plan4PartnerValidation.Partners(partners);
            var partnerIds = orderedPartners
                .Select(p => p.PartnerId).ToHashSet();

            var workByPartner = new Dictionary<int, decimal>();
            if (workCompensationByPartner != null)
            {
                foreach (var pair in workCompensationByPartner)
                {
                    if (!partnerIds.Contains(pair.Key))
                        throw new ArgumentException(
                            $"مقابل عمل لشريك غير معروف {pair.Key}.",
                            nameof(workCompensationByPartner));
                    Plan4PartnerMoney.EnsurePennyExact(
                        pair.Value, nameof(workCompensationByPartner));
                    if (pair.Value < 0m)
                        throw new ArgumentException(
                            "مقابل العمل لا يكون سالبًا.",
                            nameof(workCompensationByPartner));
                    workByPartner[pair.Key] = pair.Value;
                }
            }

            var interest = CalculateInterestOnCapital(
                period, orderedPartners, interestOnCapitalRatePercent,
                openingBalances, capitalMovements);
            var interestByPartner = interest.Lines
                .ToDictionary(l => l.PartnerId, l => l.InterestAmount);

            decimal totalWork = workByPartner.Values.Sum();
            decimal residual = netProfitBeforeAppropriations
                - totalWork - interest.TotalInterest;

            var residualDistribution = Distribute(
                residual, period, orderedPartners, residualBasis,
                openingBalances, capitalMovements, shareSlices);
            var residualByPartner = residualDistribution.Lines
                .ToDictionary(l => l.PartnerId, l => l.AllocatedAmount);

            var warnings = new List<string>(
                residualDistribution.Warnings);
            if (residual < 0m
                && netProfitBeforeAppropriations >= 0m)
                warnings.Add(
                    "الاعتمادات (مقابل العمل + فائدة رأس المال) "
                    + "تجاوزت الربح؛ الباقي السالب وُزّع خسارة "
                    + "على الشركاء بالأساس المعلن.");
            if (totalWork > 0m || interest.TotalInterest > 0m)
                warnings.Add(
                    "مقابل العمل وفائدة رأس المال اعتماد من الربح "
                    + "هنا؛ تأكد أنهما لم يُخصما أصلًا كمصروف "
                    + "للوصول إلى الربح الممرر حتى لا يُحسبا مرتين.");

            var lines = orderedPartners.Select(partner =>
            {
                decimal work = workByPartner
                    .GetValueOrDefault(partner.PartnerId);
                decimal interestAmount = interestByPartner
                    .GetValueOrDefault(partner.PartnerId);
                decimal residualShare = residualByPartner
                    .GetValueOrDefault(partner.PartnerId);
                return new Plan4AppropriationLine(
                    partner.PartnerId,
                    partner.Name,
                    work,
                    interestAmount,
                    residualShare,
                    work + interestAmount + residualShare);
            }).ToList();

            return new Plan4AppropriationResult(
                netProfitBeforeAppropriations,
                period,
                residualBasis,
                totalWork,
                interest.TotalInterest,
                residual,
                lines,
                residualDistribution,
                warnings);
        }

        /// <summary>
        /// قيود جارٍ جاهزة من توزيع: نصيب موجب قيد ربح، وسالب
        /// قيد خسارة بمقداره، وصفر بلا قيد. تاريخ القيد لا يسبق
        /// نهاية الفترة، والمعرفات ثابتة من البادئة ورقم
        /// الشريك حتى يمنع تكرار القيد عند إعادة المحاولة.
        /// لا يُقيَّد شيء فعليًا هنا؛ القيد عند المستدعي.
        /// </summary>
        public static IReadOnlyList<Plan4CurrentEntry> ToCurrentEntries(
            Plan4DistributionResult distribution,
            DateOnly entryDate,
            string idPrefix)
        {
            if (distribution == null)
                throw new ArgumentNullException(nameof(distribution));
            EnsureEntryDateAndPrefix(
                distribution.Period, entryDate, idPrefix);
            if (!distribution.IsFullyAllocated)
                throw new InvalidOperationException(
                    "التوزيع غير مكتمل؛ مبلغ غير موزّع باقٍ فلا "
                    + "تُولَّد قيود جارٍ حتى يُحسم أساس التوزيع.");

            var entries = new List<Plan4CurrentEntry>();
            foreach (var line in distribution.Lines)
            {
                if (line.AllocatedAmount == 0m) continue;
                entries.Add(new Plan4CurrentEntry(
                    $"{idPrefix.Trim()}-{line.PartnerId}-profit",
                    line.PartnerId,
                    entryDate,
                    line.AllocatedAmount > 0m
                        ? Plan4CurrentEntryKind.ProfitShare
                        : Plan4CurrentEntryKind.LossShare,
                    Math.Abs(line.AllocatedAmount),
                    line.AllocatedAmount > 0m
                        ? "نصيب ربح مرجح زمنيًا"
                        : "نصيب خسارة مرجح زمنيًا"));
            }
            return entries;
        }

        /// <summary>
        /// قيود جارٍ جاهزة من توزيع باعتمادات: مقابل عمل وفائدة
        /// ونصيب باقٍ كلٌّ قيدًا مستقلًا بنوعه، والأصفار بلا
        /// قيود، فكشف الجاري يبين مصدر كل مبلغ.
        /// </summary>
        public static IReadOnlyList<Plan4CurrentEntry> ToCurrentEntries(
            Plan4AppropriationResult appropriation,
            DateOnly entryDate,
            string idPrefix)
        {
            if (appropriation == null)
                throw new ArgumentNullException(nameof(appropriation));
            EnsureEntryDateAndPrefix(
                appropriation.Period, entryDate, idPrefix);
            if (!appropriation.ResidualDistribution.IsFullyAllocated)
                throw new InvalidOperationException(
                    "الربح المتبقي غير موزّع كله؛ لا تُولَّد قيود "
                    + "جارٍ حتى يُحسم أساس التوزيع.");

            var entries = new List<Plan4CurrentEntry>();
            foreach (var line in appropriation.Lines)
            {
                string prefix = $"{idPrefix.Trim()}-{line.PartnerId}";
                if (line.WorkCompensation > 0m)
                    entries.Add(new Plan4CurrentEntry(
                        prefix + "-work", line.PartnerId, entryDate,
                        Plan4CurrentEntryKind.WorkCompensation,
                        line.WorkCompensation, "مقابل عمل الشريك"));
                if (line.InterestOnCapital > 0m)
                    entries.Add(new Plan4CurrentEntry(
                        prefix + "-interest", line.PartnerId, entryDate,
                        Plan4CurrentEntryKind.InterestOnCapital,
                        line.InterestOnCapital, "فائدة رأس مال"));
                if (line.ResidualProfitShare != 0m)
                    entries.Add(new Plan4CurrentEntry(
                        prefix + "-residual", line.PartnerId, entryDate,
                        line.ResidualProfitShare > 0m
                            ? Plan4CurrentEntryKind.ProfitShare
                            : Plan4CurrentEntryKind.LossShare,
                        Math.Abs(line.ResidualProfitShare),
                        line.ResidualProfitShare > 0m
                            ? "نصيب الربح المتبقي مرجحًا زمنيًا"
                            : "نصيب خسارة الربح المتبقي مرجحًا زمنيًا"));
            }
            return entries;
        }

        private static void EnsureEntryDateAndPrefix(
            Plan4Period period, DateOnly entryDate, string idPrefix)
        {
            Plan4PartnerValidation.Period(period);
            if (entryDate == DateOnly.MinValue)
                throw new ArgumentException(
                    "تاريخ قيد التوزيع مطلوب.", nameof(entryDate));
            if (entryDate < period.ToInclusive)
                throw new ArgumentException(
                    "قيد التوزيع لا يسبق نهاية فترة التوزيع.",
                    nameof(entryDate));
            if (string.IsNullOrWhiteSpace(idPrefix))
                throw new ArgumentException(
                    "بادئة معرفات قيود التوزيع مطلوبة.",
                    nameof(idPrefix));
        }

        private sealed record WeightComputation(
            List<Plan4Partner> Partners,
            Dictionary<int, decimal> WeightByPartner,
            decimal TotalWeight,
            List<Plan4WeightSegment> Segments);

        /// <summary>
        /// أوزان زمنية ومقاطعها: حدود المقاطع تواريخ تغيّر
        /// الأساس داخل الفترة، وداخل المقطع أساس كل شريك ثابت
        /// فوزنه = الأساس × أيام المقطع.
        /// </summary>
        private static WeightComputation ComputeWeights(
            Plan4Period period,
            IReadOnlyList<Plan4Partner> partners,
            Plan4ProfitWeightBasis basis,
            IReadOnlyList<Plan4OpeningBalances>? openingBalances,
            IReadOnlyList<Plan4CapitalMovement>? capitalMovements,
            IReadOnlyList<Plan4ShareSlice>? shareSlices)
        {
            Plan4PartnerValidation.Period(period);
            var orderedPartners = Plan4PartnerValidation.Partners(partners);
            var partnerIds = orderedPartners
                .Select(p => p.PartnerId).ToHashSet();
            var openings = Plan4PartnerValidation.Openings(
                openingBalances, partnerIds);

            // أساس كل شريك في يوم بعينه، وحدود تغيّره. الحدود
            // أرقام أيام لا تواريخ حتى لا يفيض حد ما بعد نهاية
            // الفترة عند أقصى تاريخ ممكن.
            Func<int, DateOnly, decimal> basisOn;
            var boundaries = new SortedSet<int>
            {
                period.From.DayNumber,
                period.ToInclusive.DayNumber + 1
            };

            if (basis == Plan4ProfitWeightBasis.CapitalTimeWeighted)
            {
                var movements = Plan4PartnerValidation.CapitalMovements(
                    capitalMovements, partnerIds);
                foreach (var partner in orderedPartners)
                {
                    openings.TryGetValue(partner.PartnerId, out var opening);
                    Plan4PartnerLedger.EnsureCapitalNeverNegative(
                        partner.PartnerId, opening?.Capital ?? 0m,
                        movements, period.ToInclusive);
                }
                foreach (var movement in movements)
                {
                    if (movement.Date > period.From
                        && movement.Date <= period.ToInclusive)
                        boundaries.Add(movement.Date.DayNumber);
                }
                basisOn = (partnerId, day) =>
                {
                    openings.TryGetValue(partnerId, out var opening);
                    return (opening?.Capital ?? 0m) + movements
                        .Where(m => m.PartnerId == partnerId
                            && m.Date <= day)
                        .Sum(m => m.SignedAmount);
                };
            }
            else
            {
                var slices = Plan4PartnerValidation.ShareSlices(
                    shareSlices, partnerIds);
                foreach (var slice in slices)
                {
                    if (slice.From > period.From
                        && slice.From <= period.ToInclusive)
                        boundaries.Add(slice.From.DayNumber);
                    if (slice.ToExclusive.HasValue
                        && slice.ToExclusive.Value > period.From
                        && slice.ToExclusive.Value <= period.ToInclusive)
                        boundaries.Add(slice.ToExclusive.Value.DayNumber);
                }
                basisOn = (partnerId, day) => slices
                    .Where(s => s.PartnerId == partnerId
                        && s.From <= day
                        && (!s.ToExclusive.HasValue
                            || day < s.ToExclusive.Value))
                    .Sum(s => s.Shares);
            }

            var boundaryList = boundaries.ToList();
            var segments = new List<Plan4WeightSegment>();
            var weightByPartner = orderedPartners
                .ToDictionary(p => p.PartnerId, _ => 0m);
            for (int i = 0; i + 1 < boundaryList.Count; i++)
            {
                DateOnly from = DateOnly.FromDayNumber(boundaryList[i]);
                DateOnly toInclusive =
                    DateOnly.FromDayNumber(boundaryList[i + 1] - 1);
                int days = boundaryList[i + 1] - boundaryList[i];
                if (days <= 0) continue;
                var segmentWeights = new List<Plan4SegmentWeight>();
                foreach (var partner in orderedPartners)
                {
                    decimal basisAmount = basisOn(partner.PartnerId, from);
                    decimal weight = basisAmount * days;
                    weightByPartner[partner.PartnerId] += weight;
                    segmentWeights.Add(new Plan4SegmentWeight(
                        partner.PartnerId, basisAmount, weight));
                }
                segments.Add(new Plan4WeightSegment(
                    from, toInclusive, days, segmentWeights));
            }

            return new WeightComputation(
                orderedPartners,
                weightByPartner,
                weightByPartner.Values.Sum(),
                segments);
        }
    }
}
