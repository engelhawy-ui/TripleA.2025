// Plan4 — موجة 2 مهمة 41: حقن تسعير التراخيص
// (مدينة × نشاط) في معاملة ترخيص عند فتحها، بلا اختراع
// رسم وبلا ازدواج. مصادر المبالغ ثلاثة مصرّحة فقط:
// أتعاب المكتب من عقد الترخيص المهني نفسه (دفعة أولى
// وباقي إجمالي الأتعاب)، ورسم الإصدار الرسمي من حساب
// التكاليف الاسترشادية القائم (قيمة أعمال مدينة×نشاط
// بنفس منطق البنود السبعة) ولا يدخل المعاملة إلا باعتماد
// صريح من المستخدم لأنه استرشادي للشاشة أصلًا، وباقي
// الرسوم (بيان صلاحية/تربة/مراجعة جهة) لا مصدر سعر لها
// في التسعير القائم فتبقى صفرًا معلنة لا مخمّنة.
// التنمية الصناعية لا تدخل إلا إن فعّلها إعدادها القائم،
// فلا ازدواج صامت مع رسوم الجهاز.
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services.Plan4.Licenses
{
    /// <summary>نتيجة حقن تسعير: مبالغ بكود الرسم وملاحظات مصرّحة.</summary>
    public sealed record LicensePricingInjectionResult(
        IReadOnlyDictionary<string, decimal> FeeAmounts,
        IReadOnlyList<string> Notes,
        decimal? CurrentWorksValue,
        decimal? IndicativeOfficialTotal);

    public static class LicensePricingInjection
    {
        /// <summary>أكواد رسم الإصدار الرسمي في القوالب الثلاثة.</summary>
        public static readonly IReadOnlyList<string>
            OfficialIssuanceFeeCodes = new[]
            {
                "license-fees", "amendment-fees", "renewal-fees",
            };

        /// <summary>
        /// بناء مبالغ رسوم معاملة من عميل (بمدينة/نشاط
        /// تسعيره المختارين) وعقده ونموذجه وصفوف أسعار
        /// مدينة×نشاط وإعدادات الاسترشادية. عقد عميل آخر
        /// يُرفض ملاحظةً ولا تُحقن أتعابه. نقص نموذج/سعر/
        /// مساحة يمنع الرسم الرسمي وحده ويُعلن سببه،
        /// وأتعاب العقد تبقى محقونة لأن مصدرها العقد.
        /// </summary>
        public static LicensePricingInjectionResult Build(
            Client? client,
            ProfessionalLicenseContract? contract,
            ClientModelConfiguration? model,
            IReadOnlyList<LicenseCostItem> priceRows,
            IndicativeLicenseCostsService.IndicativeSettings settings,
            DateTime onDate,
            bool adoptIndicativeOfficialFees)
        {
            var amounts = new Dictionary<string, decimal>(
                StringComparer.OrdinalIgnoreCase);
            var notes = new List<string>();

            if (contract is not null)
            {
                if (client is not null
                    && contract.ClientId != client.ID)
                {
                    notes.Add(
                        "العقد المختار لعميل آخر غير عميل "
                        + "المعاملة؛ لم تُحقن أتعابه.");
                }
                else
                {
                    decimal down = Math.Max(
                        0m, contract.DownPaymentAmount);
                    decimal total = Math.Max(
                        0m, contract.TotalFees);
                    if (down > 0m)
                        amounts["office-intake"] = down;
                    decimal balance = total - down;
                    if (balance > 0m)
                        amounts["office-balance"] = balance;
                    if (total <= 0m)
                        notes.Add(
                            "إجمالي أتعاب العقد صفر؛ أتعاب "
                            + "المكتب في المعاملة صفر حتى "
                            + "يُسعَّر العقد.");
                    else
                        notes.Add(
                            "أتعاب المكتب محقونة من العقد: "
                            + $"دفعة أولى {down:N2} وباقٍ "
                            + $"{Math.Max(0m, balance):N2} "
                            + $"من إجمالي {total:N2}.");
                }
            }

            decimal? worksValue = null;
            decimal? officialTotal = null;
            if (client is null)
            {
                notes.Add(
                    "لا عميل مختار؛ تسعير مدينة×نشاط لا "
                    + "يُحقن والرسوم الرسمية صفر معلنة.");
            }
            else if (!client.LicenseCityId.HasValue
                     || !client.LicenseActivityId.HasValue)
            {
                notes.Add(
                    "مدينة/نشاط تسعير العميل غير مختارين؛ "
                    + "اخترهما لحقن تسعير مدينة×نشاط.");
            }
            else
            {
                var works = IndicativeLicenseCostsService
                    .ComputeCurrentWorksValue(
                        client, model, priceRows, onDate);
                worksValue = works.Value;
                var input = IndicativeLicenseCostsService
                    .BuildInput(client, model, works);
                var result = IndicativeLicenseCostsService
                    .Calculate(input, settings);
                if (!result.IsComplete)
                {
                    notes.Add(
                        "تعذر حساب رسم الإصدار الاسترشادي "
                        + "من تسعير مدينة×نشاط: "
                        + string.Join(" ", result.Problems));
                }
                else
                {
                    officialTotal = result.GrandTotal;
                    notes.Add(
                        "قيمة الأعمال الحالية بتسعير "
                        + $"مدينة×نشاط {result.CurrentWorksValue:N2}، "
                        + "ورسم الإصدار الاسترشادي (جهاز + "
                        + "مجمعة تقديرية"
                        + (result.GrandTotalIncludesIndustrial
                            ? " + تنمية صناعية بإعدادها المفعّل"
                            : "، بلا تنمية صناعية")
                        + $") {result.GrandTotal:N2}.");
                    if (adoptIndicativeOfficialFees)
                    {
                        foreach (string code in
                                 OfficialIssuanceFeeCodes)
                            amounts[code] = result.GrandTotal;
                        notes.Add(
                            "اعتُمد الرسم الاسترشادي في "
                            + "المعاملة باعتماد صريح؛ يبقى "
                            + "استرشاديًا لا مطالبة رسمية.");
                    }
                    else
                    {
                        notes.Add(
                            "لم يُعتمد الرسم الاسترشادي في "
                            + "المعاملة؛ رسم الإصدار صفر حتى "
                            + "تعتمده صراحة عند الفتح.");
                    }
                }
            }

            notes.Add(
                "رسوم بيان الصلاحية وتقرير التربة ومراجعة "
                + "الجهة لا مصدر سعر لها في التسعير القائم؛ "
                + "تبقى صفرًا معلنة لا مخمّنة.");
            return new LicensePricingInjectionResult(
                amounts, notes.AsReadOnly(),
                worksValue, officialTotal);
        }
    }
}
