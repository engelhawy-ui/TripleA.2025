using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// منطق تسعير التراخيص المرن النقي: اختيار صفوف سعر مدينة+نشاط
    /// السارية في تاريخ الحساب، الأنشطة المتاحة لمدينة، الافتراضي
    /// السكني، منع تكرار التركيبة، وخطة نسخ أسعار مدينة لأخرى.
    /// بلا واجهة ولا قاعدة بيانات حتى يُختبر مباشرة.
    /// </summary>
    public static class LicensePricingService
    {
        public const string DefaultCityName = "العاشر من رمضان";
        public const string DefaultActivityName = "سكني";

        public static string NormalizeName(string? name) =>
            ArabicTextNormalizer.Normalize(name,
                ArabicNormalizeOptions.Trim
                | ArabicNormalizeOptions.HamzaAlef
                | ArabicNormalizeOptions.WaslaAlef
                | ArabicNormalizeOptions.TehMarbouta
                | ArabicNormalizeOptions.AlefMaksura
                | ArabicNormalizeOptions.WawHamza
                | ArabicNormalizeOptions.YehHamza
                | ArabicNormalizeOptions.DropTatweel
                | ArabicNormalizeOptions.DropDiacritics
                | ArabicNormalizeOptions.CollapseWhitespace
                | ArabicNormalizeOptions.LowerInvariant);

        public static bool SameName(string? a, string? b) =>
            NormalizeName(a).Length > 0 && NormalizeName(a) == NormalizeName(b);

        /// <summary>
        /// مطابقة اسم مدينة متسامحة مع لاحقة المحافظة: «العاشر من
        /// رمضان» تطابق المدينة المزروعة «العاشر من رمضان،
        /// الشرقية» والعكس، لأن اسم مدينة القطعة عند العميل بلا
        /// محافظة غالبًا بينما اسم مدينة التسعير يحملها. اللاحقة
        /// بعد فاصل (فاصلة/شرطة) فقط — اسم يبدأ بنفس الحروف بلا
        /// فاصل («العاشر من رمضان الجديدة» كمدينة أخرى) لا يطابق.
        /// </summary>
        public static bool SameCityName(string? a, string? b)
        {
            if (SameName(a, b)) return true;
            string na = NormalizeName(a), nb = NormalizeName(b);
            if (na.Length == 0 || nb.Length == 0) return false;
            string shorter = na.Length < nb.Length ? na : nb;
            string longer = na.Length < nb.Length ? nb : na;
            if (!longer.StartsWith(shorter, StringComparison.Ordinal))
                return false;
            char separator = longer[shorter.Length];
            return separator is '،' or ',' or '-' or '–' or '—' or '(';
        }

        /// <summary>مدينة بالاسم مع تسامح لاحقة المحافظة؛ الدقيقة أولًا.</summary>
        public static LicenseCity? FindCityByName(
            IEnumerable<LicenseCity> cities, string? name)
        {
            var list = cities.ToList();
            return list.FirstOrDefault(c => SameName(c.Name, name))
                ?? list.FirstOrDefault(c => SameCityName(c.Name, name));
        }

        /// <summary>
        /// المدينة الافتراضية (العاشر من رمضان) ولو كان اسمها
        /// المزروع بلاحقة المحافظة «، الشرقية» — المطابقة الدقيقة
        /// وحدها كانت ترجع null فلا تُختار مدينة افتراضية أصلًا.
        /// </summary>
        public static LicenseCity? FindDefaultCity(
            IEnumerable<LicenseCity> cities) =>
            FindCityByName(cities, DefaultCityName);

        /// <summary>
        /// صفوف الأسعار السارية لتركيبة مدينة+نشاط في تاريخ الحساب:
        /// لكل بند أحدث صف فعّال بدأ سريانه في التاريخ أو قبله.
        /// صف مستقبلي لا يُستخدم قبل سريانه، والمعطّل لا يُستخدم.
        /// </summary>
        public static List<LicenseCostItem> SelectEffectivePriceRows(
            IEnumerable<LicenseCostItem> rows, int? cityId, int? activityId, DateTime onDate)
        {
            if (!cityId.HasValue || !activityId.HasValue)
                return new List<LicenseCostItem>();
            return rows
                .Where(r => r.IsActiveOrDefault
                    && r.LicenseCityId == cityId.Value
                    && r.LicenseActivityId == activityId.Value
                    && r.EffectiveFromOrDefault.Date <= onDate.Date)
                .GroupBy(r => NormalizeName(r.ItemName))
                .Select(g => g.OrderByDescending(r => r.EffectiveFromOrDefault)
                              .ThenByDescending(r => r.Id).First())
                .OrderBy(r => r.ItemName, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>أنشطة لها أسعار فعّالة سارية في المدينة (المتاحة للعميل).</summary>
        public static List<LicenseActivity> AvailableActivities(
            IEnumerable<LicenseActivity> activities,
            IEnumerable<LicenseCostItem> rows, int? cityId, DateTime onDate)
        {
            if (!cityId.HasValue) return new List<LicenseActivity>();
            var ids = rows
                .Where(r => r.IsActiveOrDefault && r.LicenseCityId == cityId.Value
                    && r.EffectiveFromOrDefault.Date <= onDate.Date)
                .Select(r => r.LicenseActivityId)
                .ToHashSet();
            return activities
                .Where(a => a.IsActive && ids.Contains(a.Id))
                .OrderBy(a => SameName(a.Name, DefaultActivityName) ? 0 : 1)
                .ThenBy(a => a.Name, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>النشاط الافتراضي: سكني إن كان متاحًا، وإلا أول متاح.</summary>
        public static LicenseActivity? DefaultActivity(
            IReadOnlyList<LicenseActivity> available) =>
            available.FirstOrDefault(a => SameName(a.Name, DefaultActivityName))
            ?? available.FirstOrDefault();

        /// <summary>
        /// هل التركيبة (مدينة+نشاط+بند+تاريخ سريان) مكررة؟ صف آخر
        /// بنفس الأربعة ممنوع؛ سعر جديد بتاريخ سريان جديد مسموح
        /// ويحل محل القديم من تاريخه دون مساس بالحسابات السابقة.
        /// </summary>
        public static bool IsDuplicateCombination(
            IEnumerable<LicenseCostItem> rows, LicenseCostItem candidate, int excludeId = 0) =>
            rows.Any(r => r.Id != excludeId
                && r.LicenseCityId == candidate.LicenseCityId
                && r.LicenseActivityId == candidate.LicenseActivityId
                && SameName(r.ItemName, candidate.ItemName)
                && r.EffectiveFromOrDefault.Date == candidate.EffectiveFromOrDefault.Date);

        /// <summary>
        /// خطة نسخ أسعار مدينة مصدر إلى مدينة هدف: أحدث صف سارٍ لكل
        /// نشاط+بند في المصدر، متخطية ما له مقابل بنفس التركيبة
        /// وتاريخ السريان في الهدف. ترجع الصفوف الجديدة الجاهزة للإضافة.
        /// </summary>
        public static List<LicenseCostItem> PlanCopyCityPrices(
            IReadOnlyList<LicenseCostItem> allRows,
            int sourceCityId, int targetCityId, DateTime onDate) =>
            AnalyzeCopyCityPrices(allRows, sourceCityId, targetCityId, onDate)
                .Planned.ToList();

        /// <summary>
        /// نتيجة تحليل نسخ الأسعار مع ما لن يصل الهدف صامتًا:
        /// بنود مصدر أحدث صفوفها مستقبلي السريان (لن تُنسخ حتى
        /// يحل تاريخها)، وصفوف منسوخة مظللة في الهدف بصف أحدث
        /// سريانًا لنفس النشاط+البند فلن تكون هي السارية اليوم.
        /// </summary>
        public sealed record CopyCityPricesReport(
            IReadOnlyList<LicenseCostItem> Planned,
            int FutureSourceItems,
            int ShadowedPlannedItems);

        public static CopyCityPricesReport AnalyzeCopyCityPrices(
            IReadOnlyList<LicenseCostItem> allRows,
            int sourceCityId, int targetCityId, DateTime onDate)
        {
            if (sourceCityId == targetCityId)
                return new CopyCityPricesReport(
                    Array.Empty<LicenseCostItem>(), 0, 0);

            var sourceActive = allRows
                .Where(r => r.IsActiveOrDefault
                    && r.LicenseCityId == sourceCityId)
                .ToList();
            // بنود أحدث صف لها مستقبلي: النسخ يأخذ الساري اليوم
            // فقط، فالسعر المستقبلي لن يصل الهدف بهذا النسخ.
            int futureSourceItems = sourceActive
                .GroupBy(r => (r.LicenseActivityId, Name: NormalizeName(r.ItemName)))
                .Count(g => g.Max(r => r.EffectiveFromOrDefault.Date)
                            > onDate.Date);

            var latest = sourceActive
                .Where(r => r.EffectiveFromOrDefault.Date <= onDate.Date)
                .GroupBy(r => (r.LicenseActivityId, Name: NormalizeName(r.ItemName)))
                .Select(g => g.OrderByDescending(r => r.EffectiveFromOrDefault)
                              .ThenByDescending(r => r.Id).First());
            var planned = new List<LicenseCostItem>();
            foreach (var source in latest)
            {
                var copy = new LicenseCostItem
                {
                    ItemName = source.ItemName,
                    UnitPrice = source.UnitPrice,
                    LicenseCityId = targetCityId,
                    LicenseActivityId = source.LicenseActivityId,
                    EffectiveFrom = source.EffectiveFromOrDefault,
                    IsActive = true,
                    LastUpdated = DateTime.Now
                };
                if (!IsDuplicateCombination(allRows.Concat(planned), copy))
                    planned.Add(copy);
            }

            // مظلل: الهدف عنده أصلًا صف فعّال أحدث سريانًا (سارٍ
            // اليوم) لنفس النشاط+البند، فالمنسوخ الأقدم لن يصبح
            // السعر الساري رغم نجاح النسخ ظاهريًا.
            int shadowed = planned.Count(copy => allRows.Any(r =>
                r.IsActiveOrDefault
                && r.LicenseCityId == targetCityId
                && r.LicenseActivityId == copy.LicenseActivityId
                && SameName(r.ItemName, copy.ItemName)
                && r.EffectiveFromOrDefault.Date
                    > copy.EffectiveFromOrDefault.Date
                && r.EffectiveFromOrDefault.Date <= onDate.Date));

            return new CopyCityPricesReport(planned, futureSourceItems, shadowed);
        }
    }
}
