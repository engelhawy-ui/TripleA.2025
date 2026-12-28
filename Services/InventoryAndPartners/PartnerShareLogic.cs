
namespace SimpleAccountingAppNew.Services.InventoryAndPartners
{
    /// <summary>
    /// فترة أسهم شريك كما في PartnerSharePeriod القائم: سارية من
    /// From إلى To غير الشاملة، وTo = null حتى نهاية نافذة الحساب.
    /// </summary>
    public sealed record PartnerShareSlice(
        int PartnerId,
        decimal Shares,
        DateTime EffectiveFrom,
        DateTime? EffectiveTo);

    /// <summary>نصيب شريك محسوب: وزنه الزمني ونصيبه بالقرش.</summary>
    public sealed record PartnerAllocation(
        int PartnerId,
        decimal Weight,
        decimal Amount);

    /// <summary>
    /// منطق شركاء نقي مكمّل لخدمة الشركاء القائمة (موجة 3) —
    /// لا يعيد حساب ما تحسبه PartnerProfitService، بل يضيف ما
    /// ينقصها: ترجيح الأسهم بزمن سريانها داخل فترة التوزيع
    /// (شريك دخل/خرج أو تغيّرت أسهمه في منتصف الفترة لا يأخذ
    /// كنصيب فترة كاملة)، وتوزيعًا يساوي مجموعه المبلغ بالقرش،
    /// وفحص مسحوبات مقابل رصيد الحساب الجاري. لا قاعدة ولا واجهة.
    /// </summary>
    public static class PartnerShareLogic
    {
        /// <summary>
        /// وزن كل شريك = مجموع (أسهمه × أيام سريانها) داخل نافذة
        /// [from, to] الشاملة للطرفين. فترات خارج النافذة تُقصّ
        /// عليها، وأسهم صفر/سالبة تُتجاهل. الناتج مرتب برقم الشريك.
        /// </summary>
        public static IReadOnlyList<(int PartnerId, decimal ShareDays)>
            TimeWeightedShares(
                IEnumerable<PartnerShareSlice> slices,
                DateTime from,
                DateTime to)
        {
            DateTime windowFrom = from.Date;
            DateTime windowToExclusive = to.Date.AddDays(1);
            if (windowToExclusive <= windowFrom)
                return Array.Empty<(int, decimal)>();

            var weights = new Dictionary<int, decimal>();
            foreach (var slice in slices)
            {
                if (slice.Shares <= 0m) continue;
                DateTime start = slice.EffectiveFrom.Date > windowFrom
                    ? slice.EffectiveFrom.Date
                    : windowFrom;
                DateTime end = slice.EffectiveTo.HasValue
                    && slice.EffectiveTo.Value.Date < windowToExclusive
                        ? slice.EffectiveTo.Value.Date
                        : windowToExclusive;
                int days = (end - start).Days;
                if (days <= 0) continue;
                weights[slice.PartnerId] =
                    weights.GetValueOrDefault(slice.PartnerId)
                    + slice.Shares * days;
            }

            return weights
                .OrderBy(kv => kv.Key)
                .Select(kv => (kv.Key, kv.Value))
                .ToList();
        }

        /// <summary>
        /// توزيع ربح (أو خسارة بإشارتها) على أوزان — أسهم مرجحة
        /// زمنيًا للربح، أو رأس مال للخسارة إن اختير أساسه — بحيث
        /// يساوي مجموع الأنصبة المبلغ تمامًا بالقرش.
        /// </summary>
        public static IReadOnlyList<PartnerAllocation> Allocate(
            decimal amount,
            IReadOnlyList<(int PartnerId, decimal Weight)> weights)
        {
            var shares = SharedMoney.AllocateByWeights(
                amount, weights.Select(w => w.Weight).ToList());
            return weights
                .Select((w, i) => new PartnerAllocation(
                    w.PartnerId, w.Weight, shares[i]))
                .ToList();
        }

        /// <summary>
        /// مقابل عمل شهري مُجزّأ بأيام الفترة على أيام الشهر الفعلية
        /// (لا على 30 ثابتة)، مقرّبًا لقرشين.
        /// </summary>
        public static decimal ProratedWorkCompensation(
            decimal monthlyAmount, int daysInPeriod, int daysInMonth)
        {
            if (monthlyAmount <= 0m || daysInPeriod <= 0 || daysInMonth <= 0)
                return 0m;
            int cappedDays = Math.Min(daysInPeriod, daysInMonth);
            return SharedMoney.Round2(
                monthlyAmount * cappedDays / daysInMonth);
        }

        /// <summary>رصيد حساب جارٍ من قيود موقّعة (موجب دائن للشريك).</summary>
        public static decimal CurrentBalance(
            IEnumerable<decimal> signedEntries) =>
            SharedMoney.Round2(signedEntries.Sum());

        /// <summary>
        /// فحص مسحوبات قبل قيدها: المبلغ موجب، ولا يتجاوز الرصيد
        /// الدائن إلا بسماح صريح (فيصبح الشريك مدينًا ويُعلن ذلك
        /// في التحذير لا يُمرَّر صامتًا).
        /// </summary>
        public static (SharedValidation Validation, string? Warning, decimal BalanceAfter)
            CheckWithdrawal(
                decimal currentBalance,
                decimal withdrawalAmount,
                bool allowOverdraw = false)
        {
            if (withdrawalAmount <= 0m)
            {
                return (SharedValidation.Fail("مبلغ المسحوبات يجب أن يكون أكبر من صفر."),
                    null, currentBalance);
            }

            decimal after = SharedMoney.Round2(currentBalance - withdrawalAmount);
            if (after < 0m && !allowOverdraw)
            {
                return (SharedValidation.Fail(
                        $"المسحوبات ({withdrawalAmount}) تتجاوز رصيد الشريك الدائن ({currentBalance})."),
                    null, currentBalance);
            }

            string? warning = after < 0m
                ? $"بعد المسحوبات يصبح الشريك مدينًا بمبلغ {-after}."
                : null;
            return (SharedValidation.Ok(), warning, after);
        }
    }
}
