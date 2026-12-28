
namespace SimpleAccountingAppNew.Services.InventoryAndPartners
{
    /// <summary>
    /// حالة وعاء استثماري: وحدات قائمة وقيمتها السوقية/الدفترية
    /// الكلية. سعر الوحدة مشتق دائمًا فلا ينفصل عنهما.
    /// </summary>
    public sealed record PoolState(decimal TotalUnits, decimal TotalValue)
    {
        /// <summary>سعر الوحدة الحالي؛ صفر إن لم توجد وحدات بعد.</summary>
        public decimal UnitPrice =>
            TotalUnits == 0m ? 0m : TotalValue / TotalUnits;
    }

    /// <summary>نتيجة اكتتاب/استرداد: الحالة الجديدة وما تحرك فعلًا.</summary>
    public sealed record PoolTransactionResult(
        SharedValidation Validation,
        PoolState State,
        decimal UnitsMoved,
        decimal CashMoved,
        decimal CashResidual)
    {
        public bool IsValid => Validation.IsValid;
    }

    /// <summary>حيازة مشارك في الوعاء: وحداته وما دفعه تاريخيًا.</summary>
    public sealed record PoolHolding(
        int ParticipantId,
        decimal Units,
        decimal ContributedCash);

    /// <summary>
    /// منطق وعاء استثماري نقي (موجة 3) بوحدات وسعر وحدة —
    /// الاكتتاب والاسترداد بسعر الوحدة لحظة الحركة، فالداخل
    /// متأخرًا لا يشارك ربح ما قبل دخوله ولا يتحمل خسارته،
    /// وإعادة التقييم تحرك سعر الوحدة للجميع بنفس النسبة.
    /// الوحدات بست خانات عشرية، والباقي النقدي من تقريبها
    /// يُعاد صراحة لا يبتلعه الوعاء. لا قاعدة ولا واجهة.
    /// </summary>
    public static class InvestmentPoolLogic
    {
        public const int UnitDecimals = 6;

        private static decimal RoundUnits(decimal units) =>
            Math.Round(units, UnitDecimals, MidpointRounding.AwayFromZero);

        /// <summary>
        /// اكتتاب بمبلغ نقدي. أول اكتتاب في وعاء فارغ بسعر بداية
        /// صريح يمرره المستدعي (قرار مكتب، لا افتراض مخفي).
        /// </summary>
        public static PoolTransactionResult Subscribe(
            PoolState state, decimal cashAmount, decimal? initialUnitPrice = null)
        {
            if (cashAmount <= 0m)
            {
                return new PoolTransactionResult(
                    SharedValidation.Fail("مبلغ الاكتتاب يجب أن يكون أكبر من صفر."),
                    state, 0m, 0m, 0m);
            }

            decimal price = state.TotalUnits > 0m
                ? state.UnitPrice
                : initialUnitPrice ?? 0m;
            if (price <= 0m)
            {
                return new PoolTransactionResult(
                    SharedValidation.Fail(
                        "وعاء فارغ بلا سعر وحدة بداية صريح — حدّد سعر البداية أولًا."),
                    state, 0m, 0m, 0m);
            }

            decimal units = RoundUnits(cashAmount / price);
            if (units <= 0m)
            {
                return new PoolTransactionResult(
                    SharedValidation.Fail("المبلغ أصغر من أن يشتري وحدة قابلة للقيد."),
                    state, 0m, 0m, cashAmount);
            }

            decimal cashUsed = SharedMoney.Round2(units * price);
            var next = new PoolState(
                state.TotalUnits + units,
                SharedMoney.Round2(state.TotalValue + cashUsed));
            return new PoolTransactionResult(
                SharedValidation.Ok(), next, units, cashUsed,
                SharedMoney.Round2(cashAmount - cashUsed));
        }

        /// <summary>
        /// استرداد وحدات بسعر الوحدة الحالي. لا استرداد فوق
        /// حيازة المشارك ولا فوق وحدات الوعاء.
        /// </summary>
        public static PoolTransactionResult Redeem(
            PoolState state, decimal units, decimal participantUnits)
        {
            var errors = new List<string>();
            if (units <= 0m)
                errors.Add("وحدات الاسترداد يجب أن تكون أكبر من صفر.");
            if (units > participantUnits)
                errors.Add("الاسترداد أكبر من حيازة المشارك.");
            if (units > state.TotalUnits)
                errors.Add("الاسترداد أكبر من وحدات الوعاء القائمة.");
            if (errors.Count > 0)
            {
                return new PoolTransactionResult(
                    SharedValidation.From(errors), state, 0m, 0m, 0m);
            }

            decimal cash = SharedMoney.Round2(units * state.UnitPrice);
            decimal remainingUnits = state.TotalUnits - units;
            var next = new PoolState(
                remainingUnits,
                remainingUnits == 0m
                    ? 0m
                    : SharedMoney.Round2(state.TotalValue - cash));
            // استرداد آخر وحدة يأخذ القيمة كلها فلا يتبقى كسر يتيم.
            if (remainingUnits == 0m)
                cash = state.TotalValue;
            return new PoolTransactionResult(
                SharedValidation.Ok(), next, units, cash, 0m);
        }

        /// <summary>
        /// إعادة تقييم الوعاء لقيمة كلية جديدة (ربح/خسارة غير
        /// محققة أو محققة): سعر الوحدة يتحرك، الوحدات ثابتة.
        /// يعيد الحالة ونسبة تغير سعر الوحدة.
        /// </summary>
        public static (PoolState State, decimal UnitPriceChangePercent)
            Revalue(PoolState state, decimal newTotalValue)
        {
            decimal oldPrice = state.UnitPrice;
            var next = state with { TotalValue = SharedMoney.Round2(newTotalValue) };
            decimal changePercent = oldPrice == 0m
                ? 0m
                : (next.UnitPrice - oldPrice) / oldPrice * 100m;
            return (next, changePercent);
        }

        /// <summary>
        /// توزيع ربح/خسارة فترة على الحيازات بوحداتها، بمجموع
        /// يساوي المبلغ تمامًا بالقرش.
        /// </summary>
        public static IReadOnlyList<(int ParticipantId, decimal Amount)>
            AllocateProfit(decimal profit, IReadOnlyList<PoolHolding> holdings)
        {
            var shares = SharedMoney.AllocateByWeights(
                profit, holdings.Select(h => h.Units).ToList());
            return holdings
                .Select((h, i) => (h.ParticipantId, shares[i]))
                .ToList();
        }

        /// <summary>قيمة حيازة الآن وعائدها على ما دُفع (نسبة مئوية، null بلا مساهمة).</summary>
        public static (decimal CurrentValue, decimal? ReturnPercent)
            HoldingValuation(PoolState state, PoolHolding holding)
        {
            decimal current = SharedMoney.Round2(
                holding.Units * state.UnitPrice);
            decimal? returnPercent = holding.ContributedCash <= 0m
                ? null
                : (current - holding.ContributedCash)
                    / holding.ContributedCash * 100m;
            return (current, returnPercent);
        }
    }
}
