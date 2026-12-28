
namespace SimpleAccountingAppNew.Services.OfficeOperations
{
    // ================= الأصول الثابتة والإهلاك =================

    public enum DepreciationMethod
    {
        StraightLine = 0,     // قسط ثابت
        DecliningBalance = 1  // قسط متناقص (نسبة سنوية صريحة)
    }

    /// <summary>
    /// أصل ثابت كما يُدخل. العمر بالشهور، وقيمة الخردة صريحة
    /// (صفر قرار مُدخل). للمتناقص النسبة السنوية إلزامية صريحة —
    /// لا تُشتق «ضعف القسط الثابت» ولا أي نسبة معتادة ضمنيًا.
    /// FirstMonthFactor كسر الشهر الأول عند التشغيل منتصف الشهر
    /// (1 = شهر كامل) ويُعوَّض في شهر إضافي أخير.
    /// </summary>
    public sealed record FixedAssetInput(
        string Code,
        decimal Cost,
        decimal SalvageValue,
        int UsefulLifeMonths,
        DateOnly InServiceDate,
        DepreciationMethod Method,
        decimal? DecliningAnnualRatePercent = null,
        decimal FirstMonthFactor = 1m);

    public sealed record DepreciationPeriod(
        int PeriodIndex,
        int Year,
        int Month,
        decimal Depreciation,
        decimal AccumulatedDepreciation,
        decimal BookValue);

    public sealed record DepreciationScheduleResult(
        OfficeValidation Validation,
        IReadOnlyList<DepreciationPeriod> Periods)
    {
        public bool IsValid => Validation.IsValid;
        public decimal TotalDepreciation => Periods.Sum(p => p.Depreciation);
    }

    public sealed record AssetDisposalResult(
        OfficeValidation Validation,
        decimal BookValueAtDisposal,
        decimal AccumulatedDepreciation,
        decimal NetProceeds,
        decimal GainOrLoss)
    {
        public bool IsValid => Validation.IsValid;
        public bool IsGain => GainOrLoss > 0m;
    }

    /// <summary>
    /// إهلاك نقي: قسط ثابت (تكلفة−خردة)/العمر، ومتناقص بنسبة
    /// سنوية صريحة على القيمة الدفترية. القيمة الدفترية لا تنزل
    /// تحت الخردة أبدًا، والشهر الأخير يُسوّي كسور التقريب فتصل
    /// القيمة للخردة تمامًا في القسط الثابت.
    /// </summary>
    public static class FixedAssetsLogic
    {
        public static OfficeValidation Validate(FixedAssetInput asset)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(asset.Code))
                errors.Add("الأصل: الكود مطلوب.");
            if (asset.Cost <= 0m)
                errors.Add("الأصل: التكلفة يجب أن تكون أكبر من صفر.");
            if (asset.SalvageValue < 0m)
                errors.Add("الأصل: قيمة الخردة لا تكون سالبة.");
            if (asset.SalvageValue >= asset.Cost && asset.Cost > 0m)
                errors.Add("الأصل: قيمة الخردة يجب أن تقل عن التكلفة.");
            if (asset.UsefulLifeMonths <= 0)
                errors.Add("الأصل: العمر الإنتاجي بالشهور يجب أن يكون أكبر من صفر.");
            if (asset.FirstMonthFactor <= 0m || asset.FirstMonthFactor > 1m)
                errors.Add("الأصل: كسر الشهر الأول يجب أن يكون بين صفر (غير شامل) و1.");
            if (asset.Method == DepreciationMethod.DecliningBalance)
            {
                OfficeMoney.RequirePercent(errors,
                    asset.DecliningAnnualRatePercent, "نسبة الإهلاك المتناقص السنوية");
                if (asset.DecliningAnnualRatePercent == 0m)
                    errors.Add("نسبة الإهلاك المتناقص السنوية: صفر لا يُهلك الأصل.");
            }
            return OfficeValidation.From(errors);
        }

        /// <summary>قسط الشهر الكامل في الثابت قبل كسر أول/آخر شهر.</summary>
        public static decimal StraightLineMonthly(FixedAssetInput asset) =>
            asset.UsefulLifeMonths <= 0
                ? 0m
                : (asset.Cost - asset.SalvageValue) / asset.UsefulLifeMonths;

        public static DepreciationScheduleResult BuildSchedule(FixedAssetInput asset)
        {
            var validation = Validate(asset);
            if (!validation.IsValid)
                return new DepreciationScheduleResult(
                    validation, Array.Empty<DepreciationPeriod>());

            var periods = new List<DepreciationPeriod>();
            decimal book = asset.Cost;
            decimal accumulated = 0m;
            // شهر إضافي أخير عند كسر الشهر الأول لاستكمال العمر.
            int periodCount = asset.UsefulLifeMonths
                + (asset.FirstMonthFactor < 1m ? 1 : 0);

            for (int i = 1; i <= periodCount; i++)
            {
                decimal factor = i == 1 ? asset.FirstMonthFactor
                    : i == periodCount && asset.FirstMonthFactor < 1m
                        ? 1m - asset.FirstMonthFactor
                        : 1m;
                decimal charge;
                if (asset.Method == DepreciationMethod.StraightLine)
                {
                    charge = i == periodCount
                        // تسوية أخيرة: تصل القيمة للخردة تمامًا.
                        ? book - asset.SalvageValue
                        : OfficeMoney.Round2(StraightLineMonthly(asset) * factor);
                }
                else
                {
                    decimal monthlyRate =
                        asset.DecliningAnnualRatePercent!.Value / 100m / 12m;
                    charge = OfficeMoney.Round2(book * monthlyRate * factor);
                }
                // سقف الخردة في الطريقتين.
                if (book - charge < asset.SalvageValue)
                    charge = book - asset.SalvageValue;
                if (charge < 0m) charge = 0m;
                charge = OfficeMoney.Round2(charge);

                book = OfficeMoney.Round2(book - charge);
                accumulated = OfficeMoney.Round2(accumulated + charge);
                var date = asset.InServiceDate.AddMonths(i - 1);
                periods.Add(new DepreciationPeriod(
                    i, date.Year, date.Month, charge, accumulated, book));
                if (book <= asset.SalvageValue && i >= asset.UsefulLifeMonths)
                    break;
            }
            return new DepreciationScheduleResult(OfficeValidation.Ok(), periods);
        }

        /// <summary>
        /// القيمة الدفترية بعد عدد شهور منقضية (شهور كاملة من الجدول؛
        /// قبل التشغيل = التكلفة، وبعد نهاية العمر = الخردة/آخر قيمة).
        /// </summary>
        public static decimal BookValueAfterMonths(
            FixedAssetInput asset, int elapsedMonths)
        {
            if (elapsedMonths <= 0) return asset.Cost;
            var schedule = BuildSchedule(asset);
            if (!schedule.IsValid || schedule.Periods.Count == 0)
                return asset.Cost;
            int idx = Math.Min(elapsedMonths, schedule.Periods.Count) - 1;
            return schedule.Periods[idx].BookValue;
        }

        public static decimal AccumulatedAfterMonths(
            FixedAssetInput asset, int elapsedMonths) =>
            OfficeMoney.Round2(asset.Cost - BookValueAfterMonths(asset, elapsedMonths));

        /// <summary>
        /// بيع/استبعاد: الربح أو الخسارة = صافي المتحصل (الثمن ناقص
        /// مصروفات البيع الصريحة) ناقص القيمة الدفترية لحظة البيع.
        /// </summary>
        public static AssetDisposalResult Dispose(
            FixedAssetInput asset,
            int elapsedMonthsAtDisposal,
            decimal saleProceeds,
            decimal disposalCosts = 0m)
        {
            var errors = new List<string>();
            var v = Validate(asset);
            errors.AddRange(v.Errors);
            if (elapsedMonthsAtDisposal < 0)
                errors.Add("البيع: الشهور المنقضية لا تكون سالبة.");
            if (saleProceeds < 0m)
                errors.Add("البيع: ثمن البيع لا يكون سالبًا.");
            if (disposalCosts < 0m)
                errors.Add("البيع: مصروفات البيع لا تكون سالبة.");
            if (errors.Count > 0)
                return new AssetDisposalResult(
                    OfficeValidation.From(errors), 0m, 0m, 0m, 0m);

            decimal book = BookValueAfterMonths(asset, elapsedMonthsAtDisposal);
            decimal net = OfficeMoney.Round2(saleProceeds - disposalCosts);
            return new AssetDisposalResult(
                OfficeValidation.Ok(),
                book,
                OfficeMoney.Round2(asset.Cost - book),
                net,
                OfficeMoney.Round2(net - book));
        }
    }
}
