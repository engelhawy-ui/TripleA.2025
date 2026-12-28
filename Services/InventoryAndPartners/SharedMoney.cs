
namespace SimpleAccountingAppNew.Services.InventoryAndPartners
{
    /// <summary>
    /// أدوات نقود مشتركة للمخزن والشركاء واعتماد الحركات: تقريب للقرش
    /// وتوزيع مبلغ على أوزان بحيث يساوي مجموع الأنصبة المبلغ
    /// بالضبط (أكبر باقٍ)، فلا يضيع قرش ولا يُخترع قرش.
    /// منطق نقي: لا قاعدة بيانات ولا واجهة ولا حالة.
    /// </summary>
    public static class SharedMoney
    {
        /// <summary>تقريب لقرشين (نصف بعيدًا عن الصفر، كالمعتاد محاسبيًا).</summary>
        public static decimal Round2(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        /// <summary>
        /// توزيع <paramref name="total"/> على أوزان موجبة. كل نصيب
        /// مقرّب لقرشين ومجموعها يساوي المبلغ تمامًا؛ البواقي
        /// تُمنح قرشًا قرشًا لأصحاب أكبر كسور، والتعادل يُحسم
        /// بترتيب الإدخال (ثابت وقابل لإعادة الإنتاج). مبلغ سالب
        /// (خسارة) يُوزّع بإشارته. أوزان صفرية تأخذ صفرًا.
        /// </summary>
        public static IReadOnlyList<decimal> AllocateByWeights(
            decimal total, IReadOnlyList<decimal> weights)
        {
            if (weights == null) throw new ArgumentNullException(nameof(weights));
            if (weights.Any(w => w < 0m))
                throw new ArgumentException("الأوزان لا تكون سالبة.", nameof(weights));

            var result = new decimal[weights.Count];
            decimal weightSum = weights.Sum();
            if (weights.Count == 0 || weightSum == 0m || total == 0m)
                return result;

            decimal sign = total < 0m ? -1m : 1m;
            decimal magnitude = Math.Abs(Round2(total));
            var fractions = new decimal[weights.Count];
            decimal allocated = 0m;
            for (int i = 0; i < weights.Count; i++)
            {
                decimal exact = magnitude * weights[i] / weightSum;
                decimal floored = Math.Floor(exact * 100m) / 100m;
                result[i] = floored;
                fractions[i] = exact - floored;
                allocated += floored;
            }

            int pennies = (int)Math.Round((magnitude - allocated) * 100m);
            var order = Enumerable.Range(0, weights.Count)
                .Where(i => weights[i] > 0m)
                .OrderByDescending(i => fractions[i])
                .ThenBy(i => i)
                .ToList();
            for (int p = 0; p < pennies && order.Count > 0; p++)
                result[order[p % order.Count]] += 0.01m;

            for (int i = 0; i < result.Length; i++)
                result[i] *= sign;
            return result;
        }
    }

    /// <summary>نتيجة تحقق عربية جاهزة للعرض، بلا استثناءات في المسار الطبيعي.</summary>
    public sealed class SharedValidation
    {
        private SharedValidation(IReadOnlyList<string> errors) => Errors = errors;

        public IReadOnlyList<string> Errors { get; }
        public bool IsValid => Errors.Count == 0;

        public static SharedValidation Ok() => new(Array.Empty<string>());
        public static SharedValidation Fail(params string[] errors) =>
            new(errors.Where(e => !string.IsNullOrWhiteSpace(e)).ToList());
        public static SharedValidation From(List<string> errors) => new(errors);
    }
}
