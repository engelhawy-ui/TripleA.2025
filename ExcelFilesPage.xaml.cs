using System;
using SimpleAccountingAppNew.Views;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using ClosedXML.Excel;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Collections.Generic;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Models;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// منطق قوالب ملفات العميل الموحّد (Excel/Word): بناء الاستبدالات مرة واحدة،
    /// تعبئة القالب، والتحقق أن لا عنصر نائب بقي — قبل المعاينة والطباعة والحفظ.
    /// كل مسارات الإخراج (معاينة/طباعة مباشرة/طباعة وحفظ من المعاينة) تمر من هنا،
    /// فلا يوجد مسار يتجاوز التعبئة أو فحص العناصر النائبة.
    /// </summary>
    internal static class ClientTemplateFiles
    {
        /// <summary>أقصى عدد نسخ مقبول في طباعة واحدة (الطباعة تُرسل نسخة لكل إرسال).</summary>
        internal const int MaxCopies = 100;

        /// <summary>قراءة عدد النسخ الموحّدة لكل مسارات الطباعة: عدد صحيح بين 1 و<see cref="MaxCopies"/>.</summary>
        internal static bool TryParseCopies(string? text, out int copies)
        {
            copies = 0;
            return int.TryParse((text ?? string.Empty).Trim(), out copies)
                   && copies >= 1 && copies <= MaxCopies;
        }

        /// <summary>
        /// تعقيم جزء من اسم ملف: إزالة الرموز الممنوعة في أسماء ملفات Windows
        /// وتقليص الطول، مع قيمة بديلة عند الفراغ.
        /// </summary>
        internal static string SanitizeFileNamePart(string? value, string fallback)
        {
            string cleaned = new string((value ?? string.Empty)
                .Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? ' ' : ch)
                .ToArray());
            cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim().TrimEnd('.');
            if (cleaned.Length > 60)
                cleaned = cleaned[..60].TrimEnd();
            return cleaned.Length == 0 ? fallback : cleaned;
        }

        /// <summary>اسم عرض المخرج: اسم القالب واسم العميل ظاهران معًا.</summary>
        internal static string BuildDisplayName(string templatePath, string? ownerName)
        {
            string template = Path.GetFileNameWithoutExtension(templatePath);
            string owner = (ownerName ?? string.Empty).Trim();
            return owner.Length == 0 ? template : $"{template} - {owner}";
        }

        /// <summary>
        /// اسم ملف المخرج المؤقت/المحفوظ: اسم القالب واسم العميل ظاهران في الاسم،
        /// مع لاحقة قصيرة فريدة حتى لا تتصادم ملفات مؤقتة متزامنة لنفس العميل.
        /// </summary>
        internal static string BuildOutputFileName(string templatePath, string? ownerName, string extension)
        {
            string template = SanitizeFileNamePart(
                Path.GetFileNameWithoutExtension(templatePath), "قالب");
            string owner = SanitizeFileNamePart(ownerName, "عميل");
            string unique = Guid.NewGuid().ToString("N")[..8];
            return $"{template}_{owner}_{unique}{extension}";
        }

        // عنصر نائب في القالب: نص عربي بين قوسين مربعين مثل [اسم المالك]
        private static readonly Regex PlaceholderRegex =
            new(@"\[(?=[^\[\]]*[\u0600-\u06FF])[^\[\]\r\n]{1,60}\]", RegexOptions.Compiled);

        internal static HashSet<string> CollectPlaceholders(IEnumerable<string> texts)
        {
            var placeholders = new HashSet<string>();
            foreach (string text in texts)
                foreach (Match match in PlaceholderRegex.Matches(text ?? string.Empty))
                    placeholders.Add(match.Value);
            return placeholders;
        }

        /// <summary>
        /// يمنع المعاينة/الطباعة/الحفظ إذا بقي أي عنصر نائب من القالب الأصلي دون
        /// استبدال (عنصر غير معرّف في البرنامج، أو في موضع لا تشمله التعبئة).
        /// </summary>
        internal static void ThrowIfPlaceholdersRemain(
            HashSet<string> originalPlaceholders, IEnumerable<string> finalTexts, string guidance)
        {
            if (originalPlaceholders.Count == 0) return;

            string corpus = string.Join("\n", finalTexts);
            var remaining = originalPlaceholders
                .Where(p => corpus.Contains(p))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
            if (remaining.Count == 0) return;

            string listed = string.Join("\n", remaining.Take(10).Select(p => $"• {p}"));
            if (remaining.Count > 10)
                listed += $"\n• … و{remaining.Count - 10} عناصر أخرى";

            throw new InvalidOperationException(
                $"بقيت عناصر نائبة غير مستبدلة في القالب:\n{listed}\n\n{guidance}");
        }

        /// <summary>
        /// استبدال بمرور واحد من أول النص لآخره: عند كل موضع يفوز
        /// العنصر الأطول، والقيمة المُدخلة لا تُعاد معالجتها فلا
        /// يتحول نص ثابت أو قيمة حقل تحمل [عنصرًا] إلى استبدال
        /// متسلسل غير مقصود. نفس قاعدة تعبئة الوورد
        /// (OpenXmlWordService.FindMatches) حتى يتطابق المساران.
        /// </summary>
        internal static string ApplyReplacements(
            string text, IReadOnlyDictionary<string, string> replacements)
        {
            if (string.IsNullOrEmpty(text) || replacements.Count == 0)
                return text;

            var keys = replacements.Keys
                .Where(k => !string.IsNullOrEmpty(k))
                .ToList();
            if (keys.Count == 0) return text;

            var builder = new System.Text.StringBuilder(text.Length);
            int position = 0;
            while (position < text.Length)
            {
                string? bestKey = null;
                int bestIndex = -1;
                foreach (string key in keys)
                {
                    int index = text.IndexOf(key, position, StringComparison.Ordinal);
                    if (index < 0) continue;
                    if (bestIndex < 0 || index < bestIndex
                        || (index == bestIndex && key.Length > bestKey!.Length))
                    {
                        bestIndex = index;
                        bestKey = key;
                    }
                }
                if (bestKey == null)
                {
                    builder.Append(text, position, text.Length - position);
                    break;
                }
                builder.Append(text, position, bestIndex - position);
                builder.Append(replacements[bestKey] ?? string.Empty);
                position = bestIndex + bestKey.Length;
            }
            return builder.ToString();
        }


        // ---------- مطابقة بنود تكلفة الترخيص (بند 7) ----------
        // كانت المطابقة Contains(keyword) + أول نتيجة: «سطح» تطابق «مسطح
        // البدروم» قبل «غرف السطح» فيُسعَّر السطح بسعر البدروم صامتًا، و«ارضي»
        // تطابق «الخزان الارضي» أيضًا فيتوقف الصواب على ترتيب الصفوف.
        // القاعدة الآن: مطابقة مُطبَّعة دقيقة أولًا (بالاسم الرسمي المزروع أو
        // مرادفاته المعروفة)، ثم احتواء كلمات كاملة وحيد المرشح مع تنبيه
        // تقريبي، والغموض (أكثر من مرشح) يوقف الإخراج ولا يختار صامتًا.

        internal enum CostMatchKind { Exact, Approximate, Ambiguous, Missing }

        internal sealed record CostMatch(
            CostMatchKind Kind,
            LicenseCostItem? Item,
            IReadOnlyList<LicenseCostItem> Candidates);

        // الأسماء الرسمية المزروعة أولًا ثم المرادفات القصيرة الشائعة،
        // من الأخص إلى الأعم — الترتيب جزء من القاعدة.
        internal static readonly string[] BasementCostAliases = { "تكاليف البدروم", "مسطح البدروم", "بدروم" };
        internal static readonly string[] GroundFloorCostAliases = { "تكاليف الدور الأرضي", "مسطح الدور الارضي", "الدور الارضي", "دور ارضي", "ارضي" };
        internal static readonly string[] MezzanineCostAliases = { "تكاليف الميزانين", "مسطح الميزانين", "ميزانين" };
        internal static readonly string[] RepeatedFloorCostAliases = { "تكاليف الدور المتكرر", "مسطح الدور المتكرر", "الدور المتكرر", "دور متكرر", "متكرر" };
        internal static readonly string[] RoofRoomsCostAliases = { "تكاليف غرف السطح", "غرف السطح", "سطح" };
        internal static readonly string[] WaterTankCostAliases = { "تكاليف الخزان السفلي", "الخزان السفلي", "خزان سفلي", "الخزان الارضي", "خزان ارضي", "خزان مياه", "خزان" };
        internal static readonly string[] FenceCostAliases = { "تكاليف السور", "طول السور", "سور" };

        /// <summary>
        /// تطبيع اسم بند للمقارنة فقط (لا يُغيّر الاسم المخزن): إزالة التشكيل
        /// والتطويل، توحيد الهمزات (أإآ←ا، ؤ←و، ئ←ي) والتاء المربوطة (ة←ه)
        /// والألف المقصورة (ى←ي)، الأرقام العربية ← لاتينية، علامات الترقيم
        /// والمسافات المتكررة ← مسافة واحدة، وإسقاط «ال» التعريف من أول كل
        /// كلمة حتى يتساوى «السطح» و«سطح». لا يدمج كلمات مختلفة: «مسطح»
        /// تبقى «مسطح» ولا تصبح «سطح».
        /// </summary>
        internal static string NormalizeCostItemName(string? name) =>
            ArabicTextNormalizer.Normalize(name,
                ArabicNormalizeOptions.Trim
                | ArabicNormalizeOptions.HamzaAlef
                | ArabicNormalizeOptions.WaslaAlef
                | ArabicNormalizeOptions.TehMarbouta
                | ArabicNormalizeOptions.AlefMaksura
                | ArabicNormalizeOptions.WawHamza
                | ArabicNormalizeOptions.YehHamza
                | ArabicNormalizeOptions.DropStandaloneHamza
                | ArabicNormalizeOptions.DropTatweel
                | ArabicNormalizeOptions.DropDiacritics
                | ArabicNormalizeOptions.DropDaggerAlef
                | ArabicNormalizeOptions.ArabicDigits
                | ArabicNormalizeOptions.LowerInvariant
                | ArabicNormalizeOptions.PunctuationToSpace
                | ArabicNormalizeOptions.CollapseWhitespace
                | ArabicNormalizeOptions.StripDefiniteArticle);

        private static bool ContainsTokenSequence(string normalizedName, string normalizedAlias)
        {
            string[] nameTokens = normalizedName.Split(' ');
            string[] aliasTokens = normalizedAlias.Split(' ');
            for (int start = 0; start + aliasTokens.Length <= nameTokens.Length; start++)
            {
                bool all = true;
                for (int i = 0; i < aliasTokens.Length; i++)
                    if (nameTokens[start + i] != aliasTokens[i]) { all = false; break; }
                if (all) return true;
            }
            return false;
        }

        /// <summary>
        /// حسم بند تكلفة من مرادفاته: دقيق مُطبَّع (الأخص أولًا) ← احتواء
        /// كلمات كاملة بأخص مرادف له مرشحون (وحيد = تقريبي مقبول بتنبيه،
        /// متعدد = غامض) ← مفقود. الاحتواء كلمات كاملة لا جزء كلمة، فلا
        /// تطابق «سطح» داخل «مسطح». تكرار نفس الاسم الدقيق غموض أيضًا.
        /// </summary>
        internal static CostMatch ResolveCostItem(
            IReadOnlyList<LicenseCostItem> items, IReadOnlyList<string> aliases)
        {
            var normalizedAliases = aliases
                .Select(NormalizeCostItemName)
                .Where(a => a.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var named = items
                .Select(item => (Item: item, Normalized: NormalizeCostItemName(item.ItemName)))
                .Where(x => x.Normalized.Length > 0)
                .ToList();

            foreach (string alias in normalizedAliases)
            {
                var exact = named.Where(x => x.Normalized == alias)
                    .Select(x => x.Item).ToList();
                if (exact.Count == 1)
                    return new CostMatch(CostMatchKind.Exact, exact[0], exact);
                if (exact.Count > 1)
                    return new CostMatch(CostMatchKind.Ambiguous, null, exact);
            }

            foreach (string alias in normalizedAliases)
            {
                var contained = named
                    .Where(x => ContainsTokenSequence(x.Normalized, alias))
                    .Select(x => x.Item).ToList();
                if (contained.Count == 1)
                    return new CostMatch(CostMatchKind.Approximate, contained[0], contained);
                if (contained.Count > 1)
                    return new CostMatch(CostMatchKind.Ambiguous, null, contained);
            }

            return new CostMatch(CostMatchKind.Missing, null, Array.Empty<LicenseCostItem>());
        }

        /// <summary>
        /// حساب قيم كل حقول كتالوج «عناصر القوالب» بمفاتيحها الثابتة
        /// (TemplatePlaceholderCatalog) لقوالب Excel وWord معًا.
        /// الربط بين نص القالب والحقل لم يعد ثابتًا هنا: يأتي من
        /// خريطة قاعدة البيانات عبر BuildReplacements. التحذيرات
        /// (بند تكلفة مفقود/نموذج غير موجود) تصل عبر
        /// <paramref name="warning"/> مرة واحدة لكل سبب، لا مع كل استخدام.
        /// </summary>
        internal static Dictionary<string, string> BuildFieldValues(
            Client selectedClient,
            ClientModelConfiguration? modelConfiguration,
            List<LicenseCostItem> licenseCostItems,
            AppSettings? settings = null,
            DateTime? today = null,
            Action<string>? warning = null,
            Action<LicenseCostCalculationSnapshot>? snapshot = null)
        {
            DateTime calculationDate = (today ?? DateTime.Today).Date;
            // تسعير مرن: مدينة العميل ونشاطه يختاران صفوف الأسعار
            // السارية؛ صفوف قديمة بلا مدينة/نشاط (قبل الترحيل أو
            // في اختبارات) تبقى كما كانت. تركيبة بلا سعر لبند
            // مطلوب توقف الإخراج بدل رقم صفر صامت.
            bool flexiblePricing = selectedClient.LicenseCityId.HasValue
                || selectedClient.LicenseActivityId.HasValue
                || licenseCostItems.Any(i => i.LicenseCityId.HasValue || i.LicenseActivityId.HasValue);
            List<LicenseCostItem> effectiveCostItems = flexiblePricing
                ? LicensePricingService.SelectEffectivePriceRows(
                    licenseCostItems, selectedClient.LicenseCityId,
                    selectedClient.LicenseActivityId, calculationDate)
                : licenseCostItems;
            var missingCosts = new List<string>();
            var unitPriceCache = new Dictionary<string, decimal>();
            var ambiguousCosts = new List<string>();
            decimal GetUnitPrice(string slotLabel, string[] aliases)
            {
                if (unitPriceCache.TryGetValue(slotLabel, out decimal cached))
                    return cached;
                var match = ResolveCostItem(effectiveCostItems, aliases);
                decimal price = 0;
                switch (match.Kind)
                {
                    case CostMatchKind.Exact:
                        price = match.Item!.UnitPrice;
                        break;
                    case CostMatchKind.Approximate:
                        price = match.Item!.UnitPrice;
                        warning?.Invoke(
                            $"تنبيه: بند '{slotLabel}' لم يوجد بمطابقة دقيقة، فاستُخدم البند " +
                            $"'{match.Item.ItemName}' بمطابقة تقريبية (مرشح احتواء وحيد). " +
                            $"لإلغاء هذا التنبيه سمِّ البند '{aliases[0]}' في إدارة تكاليف الترخيص.");
                        break;
                    case CostMatchKind.Ambiguous:
                        // لا اختيار صامت: يُجمع كل غموض ثم يوقف الإخراج كله
                        // قبل إرجاع الاستبدالات (انظر نهاية الدالة).
                        ambiguousCosts.Add(
                            $"• بند '{slotLabel}': المرشحون " +
                            string.Join("، ", match.Candidates.Select(c =>
                                $"'{c.ItemName}' ({c.UnitPrice.ToString("G", CultureInfo.InvariantCulture)} ج.م)")));
                        break;
                    default:
                        if (flexiblePricing)
                            missingCosts.Add(slotLabel);
                        else
                            warning?.Invoke(
                                $"تحذير: لم يتم العثور على البند '{slotLabel}' في قاعدة البيانات. " +
                                $"أضفه باسم '{aliases[0]}' في إدارة تكاليف الترخيص.");
                        break;
                }
                unitPriceCache[slotLabel] = price;
                return price;
            }

            decimal totalCost = 0;
            var costItems = new List<(string ItemName, decimal Quantity, decimal UnitPrice, decimal Total)>();

            if (modelConfiguration != null)
            {
                if (selectedClient.BasementCount > 0)
                    AddCostItem(costItems, "بدروم", modelConfiguration.DefaultBasementArea * selectedClient.BasementCount.Value, GetUnitPrice("البدروم", BasementCostAliases));

                if (selectedClient.GroundFloor > 0)
                    AddCostItem(costItems, "دور أرضي", modelConfiguration.DefaultGroundFloorArea * selectedClient.GroundFloor, GetUnitPrice("الدور الأرضي", GroundFloorCostAliases));

                if (modelConfiguration.DefaultMezzanineArea > 0 && selectedClient.HasMezzanineFloor)
                    AddCostItem(costItems, "ميزانين", modelConfiguration.DefaultMezzanineArea, GetUnitPrice("الميزانين", MezzanineCostAliases));

                if (modelConfiguration.DefaultRepeatedFloorArea > 0 && selectedClient.RepeatedFloors > 0)
                    AddCostItem(costItems, "دور متكرر", modelConfiguration.DefaultRepeatedFloorArea * selectedClient.RepeatedFloors.Value, GetUnitPrice("الدور المتكرر", RepeatedFloorCostAliases));

                if (selectedClient.RoofRooms > 0)
                    AddCostItem(costItems, "غرف سطح", modelConfiguration.DefaultRoofRoomsArea * selectedClient.RoofRooms.Value, GetUnitPrice("غرف السطح", RoofRoomsCostAliases));

                if (modelConfiguration.DefaultWaterTankArea > 0 && selectedClient.HasWaterTank)
                    AddCostItem(costItems, "خزان مياه", modelConfiguration.DefaultWaterTankArea, GetUnitPrice("خزان المياه", WaterTankCostAliases));

                if (modelConfiguration.DefaultFenceLength > 0)
                {
                    AddCostItem(costItems, "سور", modelConfiguration.DefaultFenceLength, GetUnitPrice("السور", FenceCostAliases));
                }

                totalCost = costItems.Sum(item => item.Total);
            }
            else
            {
                warning?.Invoke($"لم يتم العثور على تكوين النموذج: {selectedClient.Model}");
            }

            string licenseDescription = GetLicenseDescription(selectedClient, modelConfiguration);
            string landAddress = GetLandAddress(selectedClient);

            string projectType = "";
            string modelDetails = "";

            if (selectedClient.Model == "أ" || selectedClient.Model == "ب" || selectedClient.Model == "ج")
            {
                projectType = "مشروع الاسكان الاجتماعي";
                modelDetails = $"نموذج {selectedClient.Model}";
            }
            else if (selectedClient.Model == "متميز" || selectedClient.Model == "مميز")
            {
                projectType = "مشروع الاسكان المتميز";
                decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                modelDetails = $"{landArea.ToString("G", CultureInfo.InvariantCulture)} م2";
            }
            else if (selectedClient.Model == "صناعي")
            {
                projectType = "مشروع صناعي";
                decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                modelDetails = $"{landArea.ToString("G", CultureInfo.InvariantCulture)} م2";
            }

            string basementDepth = "";
            string foundationLevel = "";
            string constructionHeight = "";
            decimal? landAreaTotal = (selectedClient.LandLength.HasValue && selectedClient.LandWidth.HasValue)
                                   ? selectedClient.LandLength.Value * selectedClient.LandWidth.Value
                                   : (decimal?)null;

            if (selectedClient.BasementCount == 1)
            {
                basementDepth = "-2.20 متر";
            }
            else if (selectedClient.BasementCount == 2)
            {
                basementDepth = "-6.20 متر";
            }
            else
            {
                basementDepth = "0";
            }

            if (selectedClient.BasementCount == 1)
            {
                foundationLevel = "-3.20 متر";
            }
            else if (selectedClient.BasementCount == 2)
            {
                foundationLevel = "-7.20 متر";
            }
            else
            {
                foundationLevel = "-1.5 متر";
            }

            if (selectedClient.Model == "أ" || selectedClient.Model == "ب" || selectedClient.Model == "ج")
            {
                constructionHeight = "13.20 متر";
            }
            else
            {
                constructionHeight = "";
            }

            // حساب التكاليف الأصلية مباشرة من جدول LicenseCostItems
            decimal fenceCost = modelConfiguration != null && modelConfiguration.DefaultFenceLength > 0 ? GetUnitPrice("السور", FenceCostAliases) : 0;
            decimal basementCost = modelConfiguration != null && selectedClient.BasementCount > 0 ? GetUnitPrice("البدروم", BasementCostAliases) : 0;
            decimal groundFloorCost = modelConfiguration != null && selectedClient.GroundFloor > 0 ? GetUnitPrice("الدور الأرضي", GroundFloorCostAliases) : 0;
            decimal repeatedFloorCost = modelConfiguration != null && selectedClient.RepeatedFloors > 0 ? GetUnitPrice("الدور المتكرر", RepeatedFloorCostAliases) : 0;
            decimal roofRoomsCost = modelConfiguration != null && selectedClient.RoofRooms > 0 ? GetUnitPrice("غرف السطح", RoofRoomsCostAliases) : 0;
            decimal mezzanineCost = modelConfiguration != null && modelConfiguration.DefaultMezzanineArea > 0 && selectedClient.HasMezzanineFloor ? GetUnitPrice("الميزانين", MezzanineCostAliases) : 0;
            decimal waterTankCost = modelConfiguration != null && modelConfiguration.DefaultWaterTankArea > 0 && selectedClient.HasWaterTank ? GetUnitPrice("خزان المياه", WaterTankCostAliases) : 0;

            // حساب إجمالي التكاليف
            decimal totalFenceCost = modelConfiguration != null && modelConfiguration.DefaultFenceLength > 0 ? modelConfiguration.DefaultFenceLength * GetUnitPrice("السور", FenceCostAliases) : 0;
            decimal totalBasementCost = modelConfiguration != null && selectedClient.BasementCount > 0
                ? modelConfiguration.DefaultBasementArea * selectedClient.BasementCount.Value * GetUnitPrice("البدروم", BasementCostAliases)
                + (selectedClient.HasMezzanineFloor ? modelConfiguration.DefaultMezzanineArea * GetUnitPrice("الميزانين", MezzanineCostAliases) : 0)
                : 0;
            decimal totalGroundFloorCost = modelConfiguration != null && selectedClient.GroundFloor > 0
                ? GetUnitPrice("الدور الأرضي", GroundFloorCostAliases) * modelConfiguration.DefaultGroundFloorArea * selectedClient.GroundFloor
                : 0;
            decimal totalRepeatedFloorCost = modelConfiguration != null && selectedClient.RepeatedFloors > 0
                ? GetUnitPrice("الدور المتكرر", RepeatedFloorCostAliases) * modelConfiguration.DefaultRepeatedFloorArea * selectedClient.RepeatedFloors.Value
                : 0;
            decimal totalRoofRoomsCost = modelConfiguration != null && selectedClient.RoofRooms > 0
                ? modelConfiguration.DefaultRoofRoomsArea * GetUnitPrice("غرف السطح", RoofRoomsCostAliases) * selectedClient.RoofRooms.Value
                : 0;
            decimal totalMezzanineCost = mezzanineCost > 0
                ? modelConfiguration!.DefaultMezzanineArea * mezzanineCost
                : 0;
            decimal totalWaterTankCost = waterTankCost > 0
                ? modelConfiguration!.DefaultWaterTankArea * waterTankCost
                : 0;

            // غموض مطابقة أي بند يوقف إخراج القالب كله: مستند رسمي بسعر
            // مختار صامتًا أخطر من توقف يسمي البند ومرشحيه للمستخدم.
            if (ambiguousCosts.Count > 0)
                throw new InvalidOperationException(
                    "مطابقة غامضة لبنود تكلفة الترخيص — لم يُختر أي سعر تلقائيًا:\n" +
                    string.Join("\n", ambiguousCosts) +
                    "\n\nسمِّ البند المقصود باسمه الدقيق في إدارة تكاليف الترخيص " +
                    "(مثل «غرف السطح» أو «مسطح الدور الارضي») وأعد تسمية بقية " +
                    "المرشحين أو احذف المكرر منها، ثم أعد المحاولة.");

            if (missingCosts.Count > 0)
                throw new InvalidOperationException(
                    "لا يوجد سعر في جدول تكاليف التراخيص لتركيبة مدينة العميل ونشاطه " +
                    $"({selectedClient.LicenseCity?.Name ?? selectedClient.PieceCity ?? "مدينة غير مختارة"} / " +
                    $"{selectedClient.LicenseActivity?.Name ?? "نشاط غير مختار"}) " +
                    "للبنود التالية: " + string.Join("، ", missingCosts.Distinct()) +
                    ".\nأضف أسعارها من الإعدادات ← تكاليف التراخيص، أو اختر مدينة/نشاطًا لهما أسعار " +
                    "من إدارة العملاء، ثم أعد المحاولة. لم يُحسب أي رقم بسعر ناقص.");

            // لقطة الحساب كما استُخدم فعلًا (تُحفظ عند نجاح الإخراج)
            snapshot?.Invoke(new LicenseCostCalculationSnapshot
            {
                ClientId = selectedClient.ID == 0 ? null : selectedClient.ID,
                ClientCode = selectedClient.ClientCode ?? string.Empty,
                OwnerName = selectedClient.OwnerName ?? string.Empty,
                CityName = selectedClient.LicenseCity?.Name ?? selectedClient.PieceCity ?? string.Empty,
                ActivityName = selectedClient.LicenseActivity?.Name ?? string.Empty,
                ModelName = selectedClient.Model ?? string.Empty,
                TotalCost = totalCost,
                LinesJson = System.Text.Json.JsonSerializer.Serialize(new
                {
                    kind = LicenseSnapshotService.TemplateKind,
                    lines = costItems.Select(i => new
                    {
                        item = i.ItemName,
                        quantity = i.Quantity,
                        unitPrice = i.UnitPrice,
                        total = i.Total
                    })
                }),
                CreatedAtUtc = DateTime.UtcNow
            });

            // تحويل تكلفة الترخيص إلى نص عربي لفظي
            string totalCostInWords = ConvertToArabicWords(totalCost);

            // أرقام وتواريخ المستند الرسمي بصيغة ثابتة لاتينية
            // (InvariantCulture) مهما كانت لغة ويندوز/أرقامها،
            // فلا تخرج أرقام عربية مشرقية أو فواصل محلية مختلفة.
            var invariant = CultureInfo.InvariantCulture;
            settings ??= SettingsManager.CurrentSettings;
            DateTime todayValue = (today ?? DateTime.Today).Date;
            string Count(int? value) => value?.ToString(invariant) ?? string.Empty;

            // قيم الكتالوج كلها بمفاتيحها الثابتة — الربط بالنصوص
            // يأتي من خريطة قاعدة البيانات في BuildReplacements.
            // لا سر هنا أبدًا: كلمة سر بوابة العميل خارج الكتالوج قصدًا.
            return new Dictionary<string, string>
            {
                { "client.ownerName", selectedClient.OwnerName ?? "" },
                { "client.code", selectedClient.ClientCode ?? "" },
                { "client.agentName", selectedClient.AgentName ?? "" },
                { "client.profession", selectedClient.Profession ?? "" },
                { "client.idCardNumber", selectedClient.IDCardNumber ?? "" },
                { "client.address", selectedClient.Address ?? "" },
                { "client.cityAndGovernorate", selectedClient.CityAndGovernorate ?? "" },
                { "client.phoneNumber", selectedClient.PhoneNumber ?? "" },
                { "engineer.name", selectedClient.Engineer?.Name ?? "" },
                { "engineer.idCardNumber", selectedClient.Engineer?.IDCardNumber ?? "" },
                { "engineer.address", selectedClient.Engineer?.Address ?? "" },
                { "engineer.cityAndGovernorate", selectedClient.Engineer?.CityAndGovernorate ?? "" },
                { "engineer.syndicateRegistration", selectedClient.Engineer?.SyndicateRegistration ?? "" },
                { "engineer.engineeringRegistry", selectedClient.Engineer?.EngineeringRegistry ?? "" },
                { "engineer.phoneNumber", selectedClient.Engineer?.PhoneNumber ?? "" },
                { "engineer.email", selectedClient.Engineer?.Email ?? "" },
                { "engineer.taxCardNumber", selectedClient.Engineer?.TaxCardNumber ?? "" },
                { "engineer.officeAddress", selectedClient.Engineer?.OfficeAddress ?? "" },
                { "license.description", licenseDescription },
                { "land.address", landAddress },
                { "license.totalCost", totalCost.ToString("N2", invariant) },
                { "license.totalCostInWords", totalCostInWords },
                { "project.type", projectType },
                { "project.modelDetails", modelDetails },
                { "client.modelRaw", selectedClient.Model ?? "" },
                { "land.pieceNumber", selectedClient.PieceNumber ?? "" },
                { "land.neighborhoodNumber", selectedClient.NeighborhoodNumber ?? "" },
                { "land.districtNumber", selectedClient.DistrictNumber ?? "" },
                { "land.city", selectedClient.PieceCity ?? "" },
                { "land.governorate", selectedClient.PieceGovernorate ?? "" },
                { "land.areaComputed", landAreaTotal.HasValue ? landAreaTotal.Value.ToString("G", invariant) + " م2" : "" },
                { "land.storedArea", selectedClient.LandArea.HasValue ? selectedClient.LandArea.Value.ToString("G", invariant) + " م2" : "" },
                { "land.length", selectedClient.LandLength.HasValue ? selectedClient.LandLength.Value.ToString("G", invariant) + " م" : "" },
                { "land.width", selectedClient.LandWidth.HasValue ? selectedClient.LandWidth.Value.ToString("G", invariant) + " م" : "" },
                { "land.northBoundary", selectedClient.NorthBoundary ?? "" },
                { "land.southBoundary", selectedClient.SouthBoundary ?? "" },
                { "land.eastBoundary", selectedClient.EastBoundary ?? "" },
                { "land.westBoundary", selectedClient.WestBoundary ?? "" },
                { "land.handoverReportNumber", selectedClient.HandoverReportNumber ?? "" },
                { "land.handoverReportDate", selectedClient.HandoverReportDate.HasValue ? selectedClient.HandoverReportDate.Value.ToString("d/M/yyyy", invariant) : "" },
                { "soilConsultant.name", selectedClient.SoilConsultantEngineer?.Name ?? "" },
                { "soilConsultant.syndicateRegistration", selectedClient.SoilConsultantEngineer?.SyndicateRegistration ?? "" },
                { "soilConsultant.consultantNumber", selectedClient.SoilConsultantEngineer?.ConsultantNumber ?? "" },
                { "model.groundFloorArea", modelConfiguration != null ? modelConfiguration.DefaultGroundFloorArea.ToString("G", invariant) + " م2" : "" },
                { "building.basementDepth", basementDepth },
                { "building.foundationLevel", foundationLevel },
                { "building.constructionHeight", constructionHeight },
                { "model.fenceLength", modelConfiguration != null ? modelConfiguration.DefaultFenceLength.ToString("G", invariant) + " م" : "" },
                { "model.basementAreaWithMezzanine", modelConfiguration != null ? (selectedClient.HasMezzanineFloor ? (modelConfiguration.DefaultBasementArea + modelConfiguration.DefaultMezzanineArea).ToString("G", invariant) + " م2" : modelConfiguration.DefaultBasementArea.ToString("G", invariant) + " م2") : "" },
                { "model.repeatedFloorArea", modelConfiguration != null ? modelConfiguration.DefaultRepeatedFloorArea.ToString("G", invariant) + " م2" : "" },
                { "model.roofRoomsArea", modelConfiguration != null ? modelConfiguration.DefaultRoofRoomsArea.ToString("G", invariant) + " م2" : "" },
                { "building.basementCount", Count(selectedClient.BasementCount) },
                { "building.groundFloorCount", selectedClient.GroundFloor.ToString(invariant) },
                { "building.repeatedFloorsCount", Count(selectedClient.RepeatedFloors) },
                { "building.roofRoomsCount", Count(selectedClient.RoofRooms) },
                { "cost.fenceUnitPrice", fenceCost.ToString("G", invariant) + " ج.م" },
                { "cost.basementUnitPrice", basementCost.ToString("G", invariant) + " ج.م" },
                { "cost.groundFloorUnitPrice", groundFloorCost.ToString("G", invariant) + " ج.م" },
                { "cost.repeatedFloorUnitPrice", repeatedFloorCost.ToString("G", invariant) + " ج.م" },
                { "cost.roofRoomsUnitPrice", roofRoomsCost.ToString("G", invariant) + " ج.م" },
                { "cost.fenceTotal", totalFenceCost.ToString("G", invariant) + " ج.م" },
                { "cost.basementTotal", totalBasementCost.ToString("G", invariant) + " ج.م" },
                { "cost.groundFloorTotal", totalGroundFloorCost.ToString("G", invariant) + " ج.م" },
                { "cost.repeatedFloorTotal", totalRepeatedFloorCost.ToString("G", invariant) + " ج.م" },
                { "cost.roofRoomsTotal", totalRoofRoomsCost.ToString("G", invariant) + " ج.م" },
                { "cost.mezzanineUnitPrice", mezzanineCost.ToString("G", invariant) + " ج.م" },
                { "cost.mezzanineTotal", totalMezzanineCost.ToString("G", invariant) + " ج.م" },
                { "cost.waterTankUnitPrice", waterTankCost.ToString("G", invariant) + " ج.م" },
                { "cost.waterTankTotal", totalWaterTankCost.ToString("G", invariant) + " ج.م" },
                // بيانات المكتب من الإعدادات: القيم المؤقتة المزروعة
                // (اسم/عنوان افتراضي) تخرج فارغة لا كما هي في المستند
                { "office.name", ContractAutoFillLogic.CleanOfficeValue(settings?.CompanyName) },
                { "office.address", ContractAutoFillLogic.CleanOfficeValue(settings?.CompanyAddress) },
                { "office.phone", ContractAutoFillLogic.CleanOfficeValue(settings?.CompanyPhone) },
                { "office.whatsApp", ContractAutoFillLogic.CleanOfficeValue(settings?.OfficeWhatsApp) },
                { "office.website", ContractAutoFillLogic.CleanOfficeValue(settings?.OfficeWebsite) },
                { "office.email", ContractAutoFillLogic.CleanOfficeValue(settings?.CompanyEmail) },
                { "date.today", todayValue.ToString("yyyy/MM/dd", invariant) },
            };
        }

        /// <summary>
        /// بناء استبدالات القالب من خريطة «عناصر القوالب» في قاعدة
        /// البيانات: الصف المفعَّل فقط يُستبدل، و«نص ثابت» يخرج
        /// حرفيًا، وحقل مجهول المفتاح أو نص مكرر أو صيغة فاسدة في
        /// الخريطة توقف الإخراج برسالة عربية تسمي الصف — لا قيمة
        /// فارغة صامتة في مستند رسمي.
        /// </summary>
        internal static Dictionary<string, string> BuildReplacements(
            Client selectedClient,
            ClientModelConfiguration? modelConfiguration,
            List<LicenseCostItem> licenseCostItems,
            IEnumerable<TemplatePlaceholderMapping> mappings,
            AppSettings? settings = null,
            DateTime? today = null,
            Action<string>? warning = null,
            Action<LicenseCostCalculationSnapshot>? snapshot = null)
        {
            var fieldValues = BuildFieldValues(
                selectedClient, modelConfiguration, licenseCostItems,
                settings, today, warning, snapshot);

            var replacements = new Dictionary<string, string>();
            foreach (var mapping in mappings)
            {
                if (!mapping.IsEnabled) continue;

                string? formatError = TemplatePlaceholderCatalog
                    .ValidatePlaceholderText(mapping.PlaceholderText, out string placeholder);
                if (formatError != null)
                    throw new InvalidOperationException(
                        $"عنصر بصيغة غير صحيحة في خريطة «عناصر القوالب»: " +
                        $"«{mapping.PlaceholderText}»\n{formatError}\n" +
                        "صحّحه من الإعدادات ← عناصر القوالب ثم أعد المحاولة.");

                if (replacements.ContainsKey(placeholder))
                    throw new InvalidOperationException(
                        $"العنصر «{placeholder}» مكرر في خريطة «عناصر القوالب»؛ " +
                        "كل نص في القالب يقابله صف واحد فقط. " +
                        "احذف المكرر من الإعدادات ← عناصر القوالب ثم أعد المحاولة.");

                if (mapping.FieldKey == TemplatePlaceholderCatalog.ConstantFieldKey)
                {
                    replacements[placeholder] = mapping.ConstantValue ?? string.Empty;
                }
                else if (fieldValues.TryGetValue(mapping.FieldKey ?? string.Empty, out string? value))
                {
                    replacements[placeholder] = value;
                }
                else
                {
                    throw new InvalidOperationException(
                        $"العنصر «{placeholder}» مربوط بحقل غير معروف في هذا الإصدار " +
                        $"({mapping.FieldKey}). أعد ربطه بحقل من الكتالوج أو عطّله " +
                        "من الإعدادات ← عناصر القوالب ثم أعد المحاولة.");
                }
            }
            return replacements;
        }

        /// <summary>
        /// التوافق التاريخي: الخريطة الافتراضية الـ52 كما هي الآن
        /// v02.17.00. مسار الإخراج الفعلي يقرأ خريطة قاعدة البيانات.
        /// </summary>
        internal static Dictionary<string, string> BuildReplacements(
            Client selectedClient,
            ClientModelConfiguration? modelConfiguration,
            List<LicenseCostItem> licenseCostItems,
            Action<string>? warning = null) =>
            BuildReplacements(selectedClient, modelConfiguration, licenseCostItems,
                TemplatePlaceholderCatalog.DefaultMappings(), null, null, warning);

        private static void AddCostItem(List<(string, decimal, decimal, decimal)> list, string name, decimal quantity, decimal unitPrice)
        {
            list.Add((name, quantity, unitPrice, quantity * unitPrice));
        }

        private static string GetLicenseDescription(Client client, ClientModelConfiguration? modelConfiguration)
        {
            var parts = new List<string>();
            if (client.BasementCount > 0) parts.Add("البدروم السفلي");
            if (client.GroundFloor > 0) parts.Add("الدور الارضي");
            if (client.RepeatedFloors > 0) parts.Add(string.Create(CultureInfo.InvariantCulture,
                $"{client.RepeatedFloors} أدوار متكررة"));
            if (client.RoofRooms > 0) parts.Add("غرف السطح");
            if (modelConfiguration?.DefaultFenceLength > 0) parts.Add("السور");
            if (client.HasWaterTank) parts.Add("خزان مياه");
            if (client.HasMezzanineFloor) parts.Add("ميزانين");
            return string.Join(" و", parts);
        }

        private static string GetLandAddress(Client client)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(client.PieceNumber)) parts.Add($"قطعة {client.PieceNumber}");
            if (!string.IsNullOrEmpty(client.NeighborhoodNumber)) parts.Add($"المجاورة {client.NeighborhoodNumber}");
            if (!string.IsNullOrEmpty(client.DistrictNumber)) parts.Add($"الحي {client.DistrictNumber}");
            if (!string.IsNullOrEmpty(client.PieceCity)) parts.Add($"مدينة {client.PieceCity}");
            if (!string.IsNullOrEmpty(client.PieceGovernorate)) parts.Add($"محافظة {client.PieceGovernorate}");
            return string.Join(" - ", parts);
        }

        private static string SafeCellText(IXLCell cell)
        {
            // خلية خطأ/غير نصية لا تحمل عنصرًا نائبًا — لا نوقف التعبئة بسببها
            try { return cell.GetValue<string>() ?? string.Empty; }
            catch (Exception) { return string.Empty; }
        }

        /// <summary>
        /// كل نصوص مصنف Excel القابلة للتعبئة: خلايا كل الأوراق
        /// ونصوص الرأس والتذييل بكل حالاتهما (كل الصفحات/الفردية/الزوجية/الأولى).
        /// أسماء الأوراق ليست منها: عنصر فيها موضع غير معبَّأ يُكشف
        /// في FindUnsupportedPlaceholders ويمنع الإخراج، لا يُصنَّف
        /// معروفًا في المسح وكأنه سيُستبدل.
        /// </summary>
        internal static List<string> ExtractExcelTexts(XLWorkbook workbook)
        {
            var texts = new List<string>();
            foreach (var worksheet in workbook.Worksheets)
            {
                texts.AddRange(worksheet.CellsUsed()
                    .Where(c => !c.HasFormula)
                    .Select(SafeCellText));
                foreach (var headerFooter in new[] { worksheet.PageSetup.Header, worksheet.PageSetup.Footer })
                foreach (var item in new[] { headerFooter.Left, headerFooter.Center, headerFooter.Right })
                foreach (var occurrence in Enum.GetValues<XLHFOccurrence>())
                {
                    try
                    {
                        string? text = item.GetText(occurrence);
                        if (!string.IsNullOrEmpty(text)) texts.Add(text);
                    }
                    catch (Exception)
                    {
                        // حالة رأس/تذييل غير مقروءة لا توقف الفحص؛ بقية المواضع تُفحص
                    }
                }
            }
            return texts;
        }

        /// <summary>
        /// تعبئة قالب Excel: الاستبدال في خلايا كل الأوراق وفي الرأس والتذييل،
        /// ثم التحقق أن لا عنصر نائب بقي في أي موضع قبل الحفظ.
        /// </summary>
        internal static void FillExcelTemplate(
            string filePath, IReadOnlyDictionary<string, string> replacements)
        {
            ThrowIfPdfTemplate(filePath);
            try
            {
                ThrowIfUnsupportedPlaceholders(File.ReadAllBytes(filePath), isExcel: true);
                using var workbook = new XLWorkbook(filePath, new LoadOptions { RecalculateAllFormulas = false });
                var originalPlaceholders = CollectPlaceholders(ExtractExcelTexts(workbook));

                foreach (var worksheet in workbook.Worksheets)
                {
                    foreach (var cell in worksheet.CellsUsed().Where(c => !c.HasFormula))
                    {
                        string originalText = SafeCellText(cell);
                        if (originalText.Length == 0) continue;
                        string cellText = ApplyReplacements(originalText, replacements);
                        // لا نلمس الخلية إن لم تتغير حتى لا تتحول القيم الرقمية/التواريخ إلى نص
                        if (cellText != originalText)
                            cell.Value = cellText;
                    }

                    foreach (var headerFooter in new[] { worksheet.PageSetup.Header, worksheet.PageSetup.Footer })
                    foreach (var item in new[] { headerFooter.Left, headerFooter.Center, headerFooter.Right })
                    {
                        // نفس النص قد يظهر في أكثر من حالة (كل الصفحات/الفردية)؛
                        // نعالجه مرة واحدة، والفحص النهائي يلتقط أي بقايا في حالة أخرى
                        var seenTexts = new HashSet<string>();
                        foreach (var occurrence in Enum.GetValues<XLHFOccurrence>())
                        {
                            string? text;
                            try { text = item.GetText(occurrence); }
                            catch (Exception) { continue; }
                            if (string.IsNullOrEmpty(text) || !seenTexts.Add(text)) continue;

                            string replaced = ApplyReplacements(text, replacements);
                            if (replaced == text) continue;
                            item.Clear(occurrence);
                            item.AddText(replaced, occurrence);
                        }
                    }
                }

                ThrowIfPlaceholdersRemain(originalPlaceholders, ExtractExcelTexts(workbook),
                    "أضف العنصر إلى الخريطة أو فعّله من الإعدادات ← عناصر القوالب، " +
                    "أو صحّح كتابته في القالب أو احذفه منه. " +
                    "التعبئة تشمل خلايا كل الأوراق والرأس والتذييل، ولا تشمل أسماء الأوراق أو الصيغ.");

                workbook.Save();
            }
            catch (InvalidOperationException)
            {
                // رسالة العناصر النائبة المتبقية واضحة كما هي — لا نغلّفها
                throw;
            }
            catch (Exception ex)
            {
                // لا ابتلاع للخطأ: يُرفع للمستدعي ليمنع المعاينة/الطباعة ويعرض السبب
                throw new InvalidOperationException("فشلت تعبئة قالب الإكسل.", ex);
            }
        }

        /// <summary>
        /// نصوص أجزاء مستند الوورد القابلة للطباعة (المتن والرؤوس والتذييلات والحواشي)
        /// بعد إزالة وسوم XML، لكشف العناصر النائبة المتبقية بعد التعبئة — بما فيها
        /// مواضع لا تشملها التعبئة كالتعليقات.
        /// </summary>
        internal static List<string> ExtractWordPartTexts(byte[] docxBytes)
        {
            var texts = new List<string>();
            using var archive = new ZipArchive(new MemoryStream(docxBytes), ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                bool isPrintablePart =
                    entry.FullName.Equals("word/document.xml", StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(entry.FullName, @"^word/(header|footer|footnotes|endnotes|comments)\d*\.xml$",
                        RegexOptions.IgnoreCase);
                if (!isPrintablePart) continue;

                using var reader = new StreamReader(entry.Open());
                string xml = reader.ReadToEnd();
                // أكواد الحقول (روابط/مراجع) ليست نصًا مطبوعًا — لا تُحسب عناصر نائبة
                xml = Regex.Replace(xml, @"<w:instrText[^>]*>.*?</w:instrText>", " ", RegexOptions.Singleline);
                // Runs متصلة داخل الفقرة: عنصر مقسم على runs
                // («[اسم » + «المالك]») يجب أن يُرى كاملًا في المسح
                // وحارس البقايا كما تراه التعبئة، فتُحذف الوسوم بلا
                // فواصل داخل الفقرة، ونهاية الفقرة/السطر فاصل حقيقي
                // حتى لا يلتصق نص فقرتين في عنصر وهمي.
                xml = Regex.Replace(xml, @"</w:p\s*>", "\n");
                xml = Regex.Replace(xml, @"<w:(?:br|cr|tab)\b[^>]*/>", " ");
                xml = Regex.Replace(xml, @"<w:tab\b[^>]*>.*?</w:tab>", " ",
                    RegexOptions.Singleline);
                texts.Add(DecodeXmlText(Regex.Replace(xml, "<[^>]+>", string.Empty)));
            }
            return texts;
        }

        /// <summary>عنصر نائب في موضع لا تشمله التعبئة، مع تسمية موضعه عربيًا.</summary>
        internal sealed record UnsupportedPlaceholder(string Placeholder, string Location);

        /// <summary>
        /// كشف العناصر النائبة في مواضع لا تُعبَّأ أصلًا: صيغ خلايا
        /// Excel وتعليقاته وأشكاله ومخططاته، ومخططات Word
        /// (Chart/SmartArt). وجود عنصر هناك كان يمر صامتًا ويخرج
        /// في المستند كما هو؛ الآن يُكشف ويُمنع الإخراج برسالة
        /// تسمي العنصر وموضعه (لا تعبئة لهذه المواضع قصدًا حتى لا
        /// يُكسر تنسيق القالب الأصلي).
        /// </summary>
        // عنصر أطول من حد الخريطة (60 حرفًا داخل القوسين): لا
        // يمكن ربطه بأي حقل، فبقاؤه صامتًا في المخرج أخطر من
        // منعه بتنبيه يسميه ويطلب تقصيره في القالب.
        private static readonly Regex OverlongPlaceholderRegex =
            new(@"\[(?=[^\[\]]*[\u0600-\u06FF])[^\[\]\r\n]{61,}\]",
                RegexOptions.Compiled);

        internal const string OverlongLocation =
            "نص أطول من 60 حرفًا داخل القوسين (لا يقبله ربط عناصر القوالب)";
        internal const string SheetNameLocation = "اسم ورقة في Excel";

        /// <summary>عناصر نائبة أطول من 60 حرفًا في نصوص معطاة.</summary>
        internal static HashSet<string> CollectOverlongPlaceholders(
            IEnumerable<string> texts)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (string text in texts)
                foreach (Match match in OverlongPlaceholderRegex.Matches(text ?? string.Empty))
                    found.Add(match.Value);
            return found;
        }

        internal static List<UnsupportedPlaceholder> FindUnsupportedPlaceholders(
            byte[] fileBytes, bool isExcel)
        {
            var found = new List<UnsupportedPlaceholder>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void AddFound(string placeholder, string location)
            {
                if (seen.Add(placeholder + "|" + location))
                    found.Add(new UnsupportedPlaceholder(placeholder, location));
            }

            // أسماء أوراق Excel وعناصر أطول من 60: مواضع/صيغ لا
            // تُعبَّأ أبدًا فتُكشف هنا لتمنع الإخراج والمسح معًا.
            if (isExcel)
            {
                using var sheetArchive = new ZipArchive(
                    new MemoryStream(fileBytes), ZipArchiveMode.Read);
                var workbookEntry = sheetArchive.Entries.FirstOrDefault(e =>
                    e.FullName.Equals("xl/workbook.xml",
                        StringComparison.OrdinalIgnoreCase));
                if (workbookEntry != null)
                {
                    using var reader = new StreamReader(workbookEntry.Open());
                    string workbookXml = reader.ReadToEnd();
                    foreach (Match sheet in Regex.Matches(workbookXml,
                                 @"<(?:[A-Za-z0-9]+:)?sheet\b[^>]*\bname=""([^""]*)""",
                                 RegexOptions.IgnoreCase))
                    {
                        string sheetName = DecodeXmlText(sheet.Groups[1].Value);
                        foreach (string placeholder in CollectPlaceholders(
                                     new[] { sheetName }))
                            AddFound(placeholder, SheetNameLocation);
                        foreach (string placeholder in CollectOverlongPlaceholders(
                                     new[] { sheetName }))
                            AddFound(placeholder, OverlongLocation);
                    }
                }
                try
                {
                    using var workbook = new XLWorkbook(
                        new MemoryStream(fileBytes),
                        new LoadOptions { RecalculateAllFormulas = false });
                    foreach (string placeholder in CollectOverlongPlaceholders(
                                 ExtractExcelTexts(workbook)))
                        AddFound(placeholder, OverlongLocation);
                }
                catch (Exception)
                {
                    // مصنف لا يُفتح (كاسم ورقة بقوسين): العنصر
                    // الطويل في الخلايا يُكشف من نصوص الحزمة
                    // مباشرة حتى لا يختفي خلف فشل الفتح.
                    using var rawArchive = new ZipArchive(
                        new MemoryStream(fileBytes), ZipArchiveMode.Read);
                    foreach (var entry in rawArchive.Entries.Where(e =>
                                 e.FullName.Equals("xl/sharedStrings.xml",
                                     StringComparison.OrdinalIgnoreCase)
                                 || Regex.IsMatch(e.FullName,
                                     @"^xl/worksheets/[^/]+\.xml$",
                                     RegexOptions.IgnoreCase)))
                    {
                        using var reader = new StreamReader(entry.Open());
                        string xml = reader.ReadToEnd();
                        var nodes = Regex.Matches(xml,
                                @"<(?:[A-Za-z0-9]+:)?t(?:\s[^>]*)?>(.*?)</(?:[A-Za-z0-9]+:)?t>",
                                RegexOptions.Singleline)
                            .Select(m => DecodeXmlText(m.Groups[1].Value));
                        foreach (string placeholder in
                                 CollectOverlongPlaceholders(nodes))
                            AddFound(placeholder, OverlongLocation);
                    }
                }
            }
            else
            {
                foreach (string placeholder in CollectOverlongPlaceholders(
                             ExtractWordPartTexts(fileBytes)))
                    AddFound(placeholder, OverlongLocation);
            }
            using var archive = new ZipArchive(
                new MemoryStream(fileBytes), ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                string? location = UnsupportedPartLocation(entry.FullName, isExcel);
                if (location == null) continue;

                string xml;
                using (var reader = new StreamReader(entry.Open()))
                    xml = reader.ReadToEnd();

                IEnumerable<string> texts;
                if (location == FormulaLocation)
                {
                    // صيغ الخلايا فقط: نص الخلية العادي يُعبَّأ،
                    // وداخل الصيغة لا يُستبدل أبدًا
                    texts = Regex.Matches(xml, @"<(?:[A-Za-z0-9]+:)?f(?:\s[^>]*)?>(.*?)</(?:[A-Za-z0-9]+:)?f>",
                            RegexOptions.Singleline)
                        .Select(m => DecodeXmlText(m.Groups[1].Value));
                }
                else
                {
                    // عقد النص منفردة + متصلة (عنصر مقسم على Runs)
                    var nodes = Regex.Matches(xml,
                            @"<(?:[A-Za-z0-9]+:)?t(?:\s[^>]*)?>(.*?)</(?:[A-Za-z0-9]+:)?t>",
                            RegexOptions.Singleline)
                        .Select(m => DecodeXmlText(m.Groups[1].Value))
                        .ToList();
                    if (nodes.Count == 0)
                        nodes.Add(DecodeXmlText(Regex.Replace(xml, "<[^>]+>", " ")));
                    else
                        nodes.Add(string.Concat(nodes));
                    texts = nodes;
                }

                foreach (string placeholder in CollectPlaceholders(texts)
                             .OrderBy(x => x, StringComparer.Ordinal))
                    AddFound(placeholder, location);
                foreach (string placeholder in CollectOverlongPlaceholders(texts)
                             .OrderBy(x => x, StringComparer.Ordinal))
                    AddFound(placeholder, OverlongLocation);
            }
            return found
                .OrderBy(f => f.Placeholder, StringComparer.Ordinal)
                .ThenBy(f => f.Location, StringComparer.Ordinal)
                .ToList();
        }

        private const string FormulaLocation = "صيغة خلية في Excel";

        private static string? UnsupportedPartLocation(string entryName, bool isExcel)
        {
            string name = entryName.Replace('\\', '/');
            if (isExcel)
            {
                if (Regex.IsMatch(name, @"^xl/worksheets/[^/]+\.xml$",
                        RegexOptions.IgnoreCase))
                    return FormulaLocation;
                if (Regex.IsMatch(name, @"^xl/comments\d*\.xml$",
                        RegexOptions.IgnoreCase)
                    || Regex.IsMatch(name, @"^xl/threadedComments/[^/]+\.xml$",
                        RegexOptions.IgnoreCase))
                    return "تعليق في Excel";
                if (Regex.IsMatch(name, @"^xl/drawings/[^/]+\.(xml|vml)$",
                        RegexOptions.IgnoreCase))
                    return "شكل في Excel";
                if (Regex.IsMatch(name, @"^xl/charts/[^/]+\.xml$",
                        RegexOptions.IgnoreCase))
                    return "مخطط في Excel";
                return null;
            }
            if (Regex.IsMatch(name, @"^word/charts/[^/]+\.xml$",
                    RegexOptions.IgnoreCase))
                return "مخطط في Word";
            if (Regex.IsMatch(name, @"^word/diagrams/[^/]+\.xml$",
                    RegexOptions.IgnoreCase))
                return "مخطط SmartArt في Word";
            return null;
        }

        private static string DecodeXmlText(string text) =>
            System.Net.WebUtility.HtmlDecode(
                Regex.Replace(text, "<[^>]+>", string.Empty));

        /// <summary>منع الإخراج إن وُجد عنصر نائب في موضع لا يُعبَّأ، برسالة تسميه وموضعه.</summary>
        internal static void ThrowIfUnsupportedPlaceholders(
            byte[] fileBytes, bool isExcel)
        {
            var unsupported = FindUnsupportedPlaceholders(fileBytes, isExcel);
            if (unsupported.Count == 0) return;

            string listed = string.Join("\n", unsupported.Take(10)
                .Select(f => $"• {f.Placeholder} — في {f.Location}"));
            if (unsupported.Count > 10)
                listed += $"\n• … و{unsupported.Count - 10} عناصر أخرى";
            throw new InvalidOperationException(
                "يوجد عناصر نائبة في مواضع لا تشملها التعبئة:\n" + listed +
                "\n\nانقل العنصر إلى خلية أو متن المستند حيث يُعبَّأ، " +
                "أو استبدله بقيمة حقيقية، أو احذفه من ذلك الموضع، " +
                "وقصّر أي عنصر أطول من 60 حرفًا داخل قوسيه حتى يقبله الربط، ثم أعد المحاولة. " +
                "لم يُعبَّأ القالب ولم يخرج أي ملف.");
        }

        /// <summary>
        /// تعبئة قالب Word عبر OpenXml (المتن والجداول والرأس والتذييل والحواشي
        /// والتعليقات)، ثم التحقق أن لا عنصر نائب بقي قبل أي إخراج.
        /// </summary>
        internal static void FillWordTemplate(
            string filePath, IReadOnlyDictionary<string, string> replacements)
        {
            ThrowIfPdfTemplate(filePath);
            try
            {
                ThrowIfUnsupportedPlaceholders(File.ReadAllBytes(filePath), isExcel: false);
                var originalPlaceholders = CollectPlaceholders(
                    ExtractWordPartTexts(File.ReadAllBytes(filePath)));

                OpenXmlWordService.FillTemplate(filePath, replacements);

                ThrowIfPlaceholdersRemain(originalPlaceholders,
                    ExtractWordPartTexts(File.ReadAllBytes(filePath)),
                    "أضف العنصر إلى الخريطة أو فعّله من الإعدادات ← عناصر القوالب، " +
                    "أو صحّح كتابته في القالب أو احذفه منه. " +
                    "التعبئة تشمل متن المستند وجداوله والرأس والتذييل والحواشي والتعليقات.");
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("فشلت تعبئة قالب الوورد.", ex);
            }
        }

        /// <summary>
        /// فحص امتداد PDF قبل فتح الملف أصلًا: قالب PDF مرفوض
        /// برسالة الصيغة غير المدعومة نفسها، لا بخطأ قراءة/فك
        /// أرشيف خام ولا بلمس ملف مقفل/غير موجود.
        /// </summary>
        private static void ThrowIfPdfTemplate(string filePath)
        {
            if (Path.GetExtension(filePath)
                    .Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"صيغة الملف غير مدعومة للمسح أو التعبئة: «{Path.GetFileName(filePath)}». " +
                    "المدعوم قوالب Excel بصيغة .xlsx وWord بصيغة .docx فقط؛ " +
                    "ملفات PDF لا تُمسح ولا تُعبَّأ.");
        }

        /// <summary>
        /// العناصر النائبة المعروفة الموجودة فعلًا في ملف مُعبَّأ (بعد تعديل محتمل
        /// من المستخدم في Word/Excel). تُستخدم قبل الطباعة/الحفظ من المعاينة حتى
        /// لا يخرج ملف عاد إليه عنصر نائب غير مستبدل. يرمي استثناءً عند تعذّر
        /// قراءة الملف — والمستدعي يمنع الإخراج عندها بدل التجاوز الصامت.
        /// </summary>
        /// <summary>نصوص قالب xlsx/docx القابلة للطباعة من ملف على القرص (قراءة مشتركة).</summary>
        private static List<string> ExtractTemplateTexts(string filePath)
        {
            ThrowIfPdfTemplate(filePath);
            byte[] bytes;
            using (var stream = new FileStream(
                       filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }

            if (Path.GetExtension(filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase))
                return ExtractWordPartTexts(bytes);
            if (Path.GetExtension(filePath).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                using var workbook = new XLWorkbook(
                    new MemoryStream(bytes), new LoadOptions { RecalculateAllFormulas = false });
                return ExtractExcelTexts(workbook);
            }
            throw new InvalidOperationException(
                $"صيغة الملف غير مدعومة للمسح أو التعبئة: «{Path.GetFileName(filePath)}». " +
                "المدعوم قوالب Excel بصيغة .xlsx وWord بصيغة .docx فقط؛ " +
                "ملفات PDF لا تُمسح ولا تُعبَّأ.");
        }

        /// <summary>
        /// نتيجة مسح قالب: عناصره مصنفة معروفًا مفعَّلًا/معروفًا
        /// معطَّلًا/مجهولًا، وعناصر في مواضع لا تُعبَّأ (صيغ/
        /// تعليقات/أشكال Excel ومخططات Word) تمنع الإخراج.
        /// </summary>
        internal sealed record TemplateScanResult(
            string FilePath,
            IReadOnlyList<string> KnownPlaceholders,
            IReadOnlyList<string> DisabledPlaceholders,
            IReadOnlyList<string> UnknownPlaceholders,
            IReadOnlyList<UnsupportedPlaceholder> UnsupportedPlaceholders);

        /// <summary>
        /// مسح قالب xlsx/docx وتصنيف عناصره النائبة مقابل خريطة
        /// «عناصر القوالب»: معروف مفعَّل سيُستبدل، معروف معطَّل
        /// سيوقف الإخراج حتى يُفعَّل، ومجهول يحتاج إضافة للخريطة.
        /// القراءة من نفس مواضع التعبئة والفحص فلا يفوت المسح
        /// عنصرًا يراه الحارس ولا يخترع عنصرًا لا يراه.
        /// </summary>
        internal static TemplateScanResult ScanTemplateFile(
            string filePath, IEnumerable<TemplatePlaceholderMapping> mappings)
        {
            var byText = new Dictionary<string, TemplatePlaceholderMapping>(StringComparer.Ordinal);
            foreach (var mapping in mappings)
            {
                string text = (mapping.PlaceholderText ?? string.Empty).Trim();
                if (text.Length > 0 && !byText.ContainsKey(text))
                    byText[text] = mapping;
            }

            // المواضع غير المعبأة أولًا: اسم ورقة يحمل عنصرًا
            // بقوسين يجعل ClosedXML يرفض فتح المصنف أصلًا، فلو
            // بدأنا بقراءة النصوص لانهار المسح برسالة خام بدل
            // تصنيف العنصر في موضعه غير القابل للتعبئة.
            var unsupported = FindUnsupportedPlaceholders(filePath);
            HashSet<string> found;
            try
            {
                found = CollectPlaceholders(ExtractTemplateTexts(filePath));
            }
            catch (Exception) when (unsupported.Count > 0)
            {
                return new TemplateScanResult(filePath,
                    Array.Empty<string>(), Array.Empty<string>(),
                    Array.Empty<string>(), unsupported);
            }
            var known = new List<string>();
            var disabled = new List<string>();
            var unknown = new List<string>();
            foreach (string placeholder in found.OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!byText.TryGetValue(placeholder, out var mapping))
                    unknown.Add(placeholder);
                else if (mapping.IsEnabled)
                    known.Add(placeholder);
                else
                    disabled.Add(placeholder);
            }
            return new TemplateScanResult(filePath, known, disabled, unknown,
                unsupported);
        }

        /// <summary>
        /// عناصر في مواضع لا تُعبَّأ داخل ملف على القرص (مسح
        /// القالب وفحص المعاينة قبل الطباعة/الحفظ).
        /// </summary>
        internal static List<UnsupportedPlaceholder> FindUnsupportedPlaceholders(
            string filePath)
        {
            ThrowIfPdfTemplate(filePath);
            byte[] bytes;
            using (var stream = new FileStream(
                       filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }
            if (Path.GetExtension(filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase))
                return FindUnsupportedPlaceholders(bytes, isExcel: false);
            if (Path.GetExtension(filePath).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                return FindUnsupportedPlaceholders(bytes, isExcel: true);
            throw new InvalidOperationException(
                $"صيغة الملف غير مدعومة للمسح أو التعبئة: «{Path.GetFileName(filePath)}». " +
                "المدعوم قوالب Excel بصيغة .xlsx وWord بصيغة .docx فقط؛ " +
                "ملفات PDF لا تُمسح ولا تُعبَّأ.");
        }

        /// <summary>
        /// عناصر موجودة فعلًا في القالب وقيمتها المحسوبة فارغة:
        /// إخراجها يترك فراغًا في المستند، فيُحذَّر المستخدم قبل
        /// الإخراج ويقرر المتابعة أو إكمال البيانات أولًا.
        /// </summary>
        internal static List<string> FindEmptyValuedPlaceholders(
            IEnumerable<string> presentPlaceholders,
            IReadOnlyDictionary<string, string> replacements) =>
            presentPlaceholders
                .Distinct(StringComparer.Ordinal)
                .Where(p => replacements.TryGetValue(p, out string? value)
                            && string.IsNullOrWhiteSpace(value))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();

        /// <summary>
        /// هل وجهة الحفظ محمية (قالب أصلي مضبوط في الإعدادات أو
        /// الملف المؤقت نفسه)؟ الكتابة فوقها تدمر القالب أو
        /// المؤقت الجاري، فتُمنع. المقارنة بمسار كامل مطبّع
        /// وبلا حساسية لحالة الحروف كما في Windows.
        /// </summary>
        internal static bool IsProtectedSaveDestination(
            string? destination, IEnumerable<string?> protectedPaths)
        {
            string? normalizedDestination = NormalizePath(destination);
            if (normalizedDestination == null) return false;
            return protectedPaths.Any(path =>
                string.Equals(NormalizePath(path), normalizedDestination,
                    StringComparison.OrdinalIgnoreCase));
        }

        private static string? NormalizePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                return Path.GetFullPath(path.Trim())
                    .TrimEnd(Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar);
            }
            catch (Exception)
            {
                return path.Trim();
            }
        }

        internal static List<string> FindKnownPlaceholders(
            string filePath, IEnumerable<string> knownPlaceholders)
        {
            var known = knownPlaceholders
                .Where(p => !string.IsNullOrEmpty(p))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (known.Count == 0) return new List<string>();

            var unsupportedKnown = FindUnsupportedPlaceholders(filePath)
                .Select(f => f.Placeholder)
                .Where(p => known.Contains(p))
                .ToList();
            string corpus;
            try
            {
                corpus = string.Join("\n", ExtractTemplateTexts(filePath));
            }
            catch (Exception) when (unsupportedKnown.Count > 0)
            {
                // مصنف لا يُفتح بسبب اسم ورقته: المعروف في الموضع
                // غير المعبأ وحده يكفي لمنع الإخراج
                return unsupportedKnown
                    .OrderBy(p => p, StringComparer.Ordinal).ToList();
            }
            return known.Where(p => corpus.Contains(p))
                .Union(unsupportedKnown)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// تفقيط تكلفة الترخيص لقوالب العميل. كان هنا محوّل مستقل مكسور:
        /// يربط كل جزء بـ«و» بما فيه اسم العملة («عشرة وجنيهات»)، ويستدعي
        /// نفسه للآلاف/الملايين فوق عشرة فيُدخل «جنيهات» داخل العدد
        /// («اثنا عشر وجنيهات آلاف»)، ويقدّم العشرات على الآحاد
        /// («عشرون وخمسة»)، ويكرر الواحد/الاثنين («واحد وجنيه واحد»).
        /// الآن مصدر تفقيط واحد في البرنامج كله
        /// (<see cref="ProfessionalContractDocumentBuilder.AmountInWords"/>،
        /// المستعمل في العقود والإيصالات) وتُحذف منه صفة «مصري» فقط لأن
        /// موضع القالب لا يحملها. السالب يرمي استثناءً كما في العقود —
        /// تكلفة الترخيص مجموع بنود لا يكون سالبًا.
        /// </summary>
        internal static string ConvertToArabicWords(decimal amount) =>
            ProfessionalContractDocumentBuilder.AmountInWords(amount)
                .Replace(" مصريان", string.Empty)
                .Replace(" مصرية", string.Empty)
                .Replace(" مصريًا", string.Empty)
                .Replace(" مصري", string.Empty);
    }

    public partial class ExcelFilesPageContent : ReportsAdminContentBase
    {
        // معامل العميل قابل للتغيير على نسخة معاد استخدامها:
        // رابط عميق لعميل آخر يحدّث الشاشة بدل عرض ملفات العميل
        // السابق بعنوان جديد.
        private int _selectedClientId;
        private string? _pendingWindowTitle;

        /// <summary>العميل الحالي الذي تُعبَّأ ملفاته.</summary>
        public int SelectedClientId => _selectedClientId;

        private enum TemplateKind { Excel, Word }

        public ExcelFilesPageContent(int clientId)
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton, BackToClientManagementButton );
            SetUnsavedChangesTitle("ملفات Excel للعميل");
            // بوابة فتح داخلية مطابقة لصلاحية المسار
            // (ViewFinancialRecords): ملفات عميل بعينه لا تظهر
            // لمن لا صلاحية سجلات مالية له ولو فُتحت مباشرة.
            GuardWindowPermissionOnLoad(
                AppPermission.ViewFinancialRecords);
            _selectedClientId = clientId;
            // عنوان النافذة المستقلة يُكتب عند التحميل مرة واحدة
            // بآخر اسم عميل معروف — لا معالج Loaded جديد مع كل تحديث.
            Loaded += (_, _) =>
            {
                if (!IsShellHosted && HostWindow != null
                    && _pendingWindowTitle != null)
                    HostWindow.Title = _pendingWindowTitle;
            };
            LoadExcelFileNames();
            LoadClientNameHeader();
            LoadPrinters();
        }

        // معامل clientId عند التهيئة وكل تحديث: عميل مختلف يعني
        // إعادة قراءة الاسم والقوالب والطابعات لهذا العميل.
        public override void ApplyShellParameters(
            NavigationParameters parameters)
        {
            int? clientId =
                parameters.GetInt(ShellParameterKeys.ClientId);
            if (clientId.HasValue && clientId.Value != _selectedClientId)
            {
                _selectedClientId = clientId.Value;
                RefreshOnActivate();
            }
        }

        // طابعات النظام لطباعة القوالب: البداية آخر اختيار محفوظ
        // ثم افتراضية النظام، وكل تغيير يُتذكَّر بين الجلسات.
        // غياب الطابعات لا يعطّل الشاشة: الطباعة عندها للافتراضية
        // إن وُجدت، ورسالة الخدمة تشرح إن لم توجد.
        private bool _loadingPrinters;

        // حارس انشغال الطباعة المباشرة: لا إرسال ثانٍ أثناء إرسال
        // جارٍ عبر Office مهما تعددت عناصر القائمة المنقورة
        private bool _printingTemplate;

        private string? SelectedPrinterName =>
            (PrinterComboBox.SelectedItem as TemplatePrinter)?.FullName;

        private void LoadPrinters()
        {
            var (printers, systemDefault) = TemplatePrinterService.ListPrinters();
            _loadingPrinters = true;
            try
            {
                PrinterComboBox.ItemsSource = printers;
                string? chosen = TemplatePrinterService.ChooseInitialPrinter(
                    printers.Select(p => p.FullName).ToList(),
                    TemplatePrinterService.RememberedPrinterName(),
                    systemDefault);
                PrinterComboBox.SelectedItem = chosen == null
                    ? null
                    : printers.FirstOrDefault(p => p.FullName == chosen);
            }
            finally
            {
                _loadingPrinters = false;
            }
            PrinterComboBox.IsEnabled = printers.Count > 0;
            NoPrinterTextBlock.Visibility = printers.Count > 0
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private void PrinterComboBox_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loadingPrinters) return;
            TemplatePrinterService.RememberPrinterName(SelectedPrinterName);
        }

        private static string GetFileNameFromPath(string? filePath, string defaultText) =>
            !string.IsNullOrEmpty(filePath) && File.Exists(filePath) ? Path.GetFileName(filePath) : defaultText;

        /// <summary>
        /// ربط كل زر بإعداده: 12 قالب Excel (ExcelFile1Path..ExcelFile12Path)
        /// و3 قوالب Word (WordFile1Path..WordFile3Path) — كل ما يُضبط في
        /// الإعدادات له زر يقرأه هنا، لا إعدادات صامتة بلا استخدام.
        /// </summary>
        private void LoadExcelFileNames()
        {
            // غياب الإعدادات = كل القوالب غير مضبوطة (أزرار معطلة
            // بتلميح يشرح الضبط)، لا أزرار مفعّلة بلا معنى.

            var buttons = new (Button Button, string SettingName, string DefaultLabel)[]
            {
                (ExcelButton1, "ExcelFile1Path", "ملف إكسل 1"),
                (ExcelButton2, "ExcelFile2Path", "ملف إكسل 2"),
                (ExcelButton3, "ExcelFile3Path", "ملف إكسل 3"),
                (ExcelButton4, "ExcelFile4Path", "ملف إكسل 4"),
                (ExcelButton5, "ExcelFile5Path", "ملف إكسل 5"),
                (ExcelButton6, "ExcelFile6Path", "ملف إكسل 6"),
                (ExcelButton7, "ExcelFile7Path", "ملف إكسل 7"),
                (ExcelButton8, "ExcelFile8Path", "ملف إكسل 8"),
                (ExcelButton9, "ExcelFile9Path", "ملف إكسل 9"),
                (ExcelButton13, "ExcelFile10Path", "ملف إكسل 10"),
                (ExcelButton14, "ExcelFile11Path", "ملف إكسل 11"),
                (ExcelButton15, "ExcelFile12Path", "ملف إكسل 12"),
                (ExcelButton10, "WordFile1Path", "ملف وورد 1"),
                (ExcelButton11, "WordFile2Path", "ملف وورد 2"),
                (ExcelButton12, "WordFile3Path", "ملف وورد 3"),
            };

            foreach (var (button, settingName, defaultLabel) in buttons)
            {
                string? path = GetTemplatePathFromSettings(settingName);
                bool configured = !string.IsNullOrEmpty(path) && File.Exists(path);
                button.Content = GetFileNameFromPath(path, defaultLabel);
                // قالب غير مضبوط: زر معطّل يشرح تلميحه الضبط، بدل
                // زر مفعّل بلا معنى يفشل عند الضغط. الضبط من
                // الإعدادات (مسارات ملفات إكسل/وورد) باختيار ملف
                // .xlsx للقوالب الإكسل و.docx لقوالب الوورد.
                button.IsEnabled = configured;
                if (!configured)
                {
                    button.Content = defaultLabel + " (غير مضبوط)";
                    SimpleAccountingAppNew.Services.DisabledButtonTooltips.SetReason(
                        button,
                        $"«{defaultLabel}» غير مضبوط بعد: افتح الإعدادات واختر ملف القالب " +
                        $"في حقل «مسار {defaultLabel}» ثم احفظ، وسيُفعَّل هذا الزر باسم الملف.");
                }
                else
                {
                    button.ToolTip = path;
                }
            }
        }

        /// <summary>اسم العميل ظاهر في عنوان النافذة وترويستها حتى لا تختلط ملفات العملاء.</summary>
        private void LoadClientNameHeader()
        {
            try
            {
                using var dbContext = new AppDbContext();
                string? ownerName = dbContext.Clients
                    .Where(c => c.ID == _selectedClientId)
                    .Select(c => c.OwnerName)
                    .FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(ownerName))
                {
                    // العنوان على نافذة الـwrapper المستقلة فقط؛
                    // المحتوى يُنشأ قبل الاستضافة فلا HostWindow بعد،
                    // وداخل Shell لا يُمس عنوان الـShell.
                    _pendingWindowTitle = $"إدارة الملفات — {ownerName}";
                    if (IsLoaded && !IsShellHosted && HostWindow != null)
                        HostWindow.Title = _pendingWindowTitle;
                    PageTitleTextBlock.Text = $"اختيار ملف للعمل — {ownerName}";
                }
            }
            catch (Exception)
            {
                // تعذّر قراءة الاسم لا يمنع العمل؛ يبقى العنوان الافتراضي،
                // ومسار الإخراج نفسه يتحقق من العميل قبل أي تعبئة
            }
        }

        private static string? GetTemplatePathFromSettings(string settingName)
        {
            if (SettingsManager.CurrentSettings == null) return null;
            var property = typeof(AppSettings).GetProperty(settingName);
            return property?.GetValue(SettingsManager.CurrentSettings) as string;
        }

        /// <summary>
        /// التعبئة تدعم .xlsx/.docx فقط؛ قالب بصيغة قديمة (.xls/.doc) محفوظ في الإعدادات
        /// يُرفض هنا صراحة بدل نسخه بامتداد جديد وفشل تعبئته بصمت.
        /// </summary>
        private static bool EnsureSupportedTemplate(
            string filePath, string requiredExtension, string kindArabic, string appNameArabic)
        {
            if (string.Equals(Path.GetExtension(filePath), requiredExtension, StringComparison.OrdinalIgnoreCase))
                return true;

            MessageBox.Show(
                $"صيغة قالب {kindArabic} غير مدعومة: «{Path.GetFileName(filePath)}»\n\n" +
                $"البرنامج يعبّئ قوالب {requiredExtension} فقط ببيانات العميل؛ الصيغ القديمة مثل .xls/.doc لا تُعبَّأ.\n" +
                $"افتح الملف في {appNameArabic} واحفظه بصيغة {requiredExtension} ثم اختر النسخة الجديدة من الإعدادات.\n\n" +
                "لم تُفتح المعاينة ولم تتم الطباعة.",
                "صيغة غير مدعومة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        /// <summary>
        /// يحذف ملفًا مؤقتًا لم يُفتح للمستخدم بعد (فشل التعبئة قبل المعاينة/الطباعة).
        /// يعيد ملحوظة تُلحق برسالة الخطأ إذا تعذّر الحذف، حتى لا يضيع مكان الملف بصمت.
        /// </summary>
        private static string DeleteUnopenedTempFileNote(string tempFilePath)
        {
            try
            {
                if (File.Exists(tempFilePath)) File.Delete(tempFilePath);
                return string.Empty;
            }
            catch (Exception)
            {
                return $"\n\nتعذّر حذف الملف المؤقت؛ مكانه:\n{tempFilePath}";
            }
        }

        /// <summary>كل مسارات القوالب المضبوطة في الإعدادات (Excel وWord) لحمايتها من الكتابة فوقها.</summary>
        private static List<string> AllConfiguredTemplatePaths()
        {
            var paths = new List<string>();
            for (int i = 1; i <= 12; i++)
            {
                string? path = GetTemplatePathFromSettings($"ExcelFile{i}Path");
                if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
            }
            for (int i = 1; i <= 3; i++)
            {
                string? path = GetTemplatePathFromSettings($"WordFile{i}Path");
                if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
            }
            return paths;
        }

        /// <summary>
        /// المسار الموحّد الوحيد لإعداد مخرج قالب (Excel أو Word) للمعاينة أو
        /// الطباعة المباشرة: التحقق من القالب وصيغته، جلب العميل، بناء
        /// الاستبدالات، نسخ القالب لملف مؤقت باسمه واسم العميل، التعبئة وفحص
        /// العناصر النائبة. عند أي فشل تُعرض الرسالة ويُحذف المؤقت غير المفتوح
        /// ويُمنع الإخراج تمامًا — لا معاينة ولا طباعة لنسخة قالب غير معدّلة.
        /// </summary>
        private bool TryPrepareFilledTemplate(
            string settingName,
            TemplateKind kind,
            string failureConsequence,
            out string tempFilePath,
            out string displayName,
            out List<string> knownPlaceholders,
            out List<string> protectedSavePaths,
            out LicenseCostCalculationSnapshot? costSnapshot)
        {
            tempFilePath = string.Empty;
            displayName = string.Empty;
            knownPlaceholders = new List<string>();
            protectedSavePaths = new List<string>();
            costSnapshot = null;

            string kindArabic = kind == TemplateKind.Excel ? "الإكسل" : "الوورد";
            string appName = kind == TemplateKind.Excel ? "Excel" : "Word";
            string extension = kind == TemplateKind.Excel ? ".xlsx" : ".docx";

            string? filePath = GetTemplatePathFromSettings(settingName);
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                MessageBox.Show($"لم يتم تحديد أو العثور على ملف {kindArabic}.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            if (!EnsureSupportedTemplate(filePath, extension, kindArabic, appName)) return false;

            using var dbContext = new AppDbContext();

            var selectedClient = dbContext.Clients
                .Include(c => c.Engineer)
                .Include(c => c.SoilConsultantEngineer)
                .Include(c => c.LicenseCity)
                .Include(c => c.LicenseActivity)
                .FirstOrDefault(c => c.ID == _selectedClientId);

            if (selectedClient == null)
            {
                MessageBox.Show("لم يتم العثور على العميل المحدد في قاعدة البيانات.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            var modelConfiguration = !string.IsNullOrEmpty(selectedClient.Model)
                ? dbContext.ClientModelConfigurations.FirstOrDefault(m => m.ModelName == selectedClient.Model)
                : null;

            var licenseCostItems = dbContext.LicenseCostItems.ToList();

            // خريطة «عناصر القوالب» من قاعدة البيانات (تُزرع
            // الافتراضية عند أول قراءة إن كان الجدول فارغًا)
            List<TemplatePlaceholderMapping> placeholderMappings;
            Dictionary<string, string> replacements;
            LicenseCostCalculationSnapshot? preparedSnapshot = null;
            try
            {
                placeholderMappings = TemplatePlaceholderCatalog.LoadMappings(dbContext);
                replacements = ClientTemplateFiles.BuildReplacements(
                    selectedClient, modelConfiguration, licenseCostItems,
                    placeholderMappings,
                    SettingsManager.CurrentSettings, DateTime.Today,
                    warning => MessageBox.Show(warning, "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning),
                    snap => preparedSnapshot = snap);
            }
            catch (InvalidOperationException ex)
            {
                // مطابقة تكلفة غامضة أو خريطة عناصر فاسدة: توقف
                // صريح قبل أي معاينة/طباعة
                MessageBox.Show(
                    $"توقفت تعبئة قالب {kindArabic}، لذلك {failureConsequence}.\n\n" +
                    ArabicError.Format("تعبئة القالب", ex.InnerException ?? ex),
                    "توقفت تعبئة القالب", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            // كل نصوص الخريطة معروفة للحارس، مفعَّلة ومعطَّلة:
            // عنصر معطَّل عاد للملف المعدَّل يوقف الطباعة/الحفظ أيضًا
            knownPlaceholders = placeholderMappings
                .Select(m => m.PlaceholderText)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            // تحذير قيم فارغة قبل أي إخراج: عنصر في القالب قيمته
            // فارغة سيترك فراغًا في المستند — المستخدم يقرر
            // المتابعة أو إكمال البيانات أولًا
            try
            {
                var scan = ClientTemplateFiles.ScanTemplateFile(
                    filePath, placeholderMappings);
                if (scan.UnsupportedPlaceholders.Count > 0)
                {
                    // منع صريح قبل أي تحذير آخر: عنصر في صيغة/
                    // تعليق/شكل/مخطط لا يُعبَّأ أبدًا
                    ClientTemplateFiles.ThrowIfUnsupportedPlaceholders(
                        File.ReadAllBytes(filePath),
                        isExcel: kind == TemplateKind.Excel);
                }
                var emptyValued = ClientTemplateFiles.FindEmptyValuedPlaceholders(
                    scan.KnownPlaceholders, replacements);
                if (emptyValued.Count > 0)
                {
                    string listed = string.Join("\n",
                        emptyValued.Take(10).Select(p => $"• {p}"));
                    if (emptyValued.Count > 10)
                        listed += $"\n• … و{emptyValued.Count - 10} عناصر أخرى";
                    if (!SafeConfirm.Ask(
                            "قيم العناصر الآتية في هذا القالب فارغة، وستخرج فراغات في المستند:\n" +
                            listed +
                            "\n\nأكمل بيانات العميل/المكتب أولًا إن أردتها ممتلئة. متابعة الإخراج كما هي؟",
                            "قيم فارغة في القالب", yesText: "نعم، أكمل الإخراج"))
                        return false;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"تعذّر مسح قالب {kindArabic} قبل تعبئته، لذلك {failureConsequence}.\n\n" +
                    ArabicError.Format("مسح القالب", ex.InnerException ?? ex),
                    "توقفت تعبئة القالب", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            displayName = ClientTemplateFiles.BuildDisplayName(filePath, selectedClient.OwnerName);
            tempFilePath = Path.Combine(
                AppProfile.TempRoot,
                ClientTemplateFiles.BuildOutputFileName(filePath, selectedClient.OwnerName, extension));
            // حفظ المعاينة لا يكتب فوق أي قالب أصلي مضبوط في
            // الإعدادات ولا فوق الملف المؤقت نفسه
            protectedSavePaths = AllConfiguredTemplatePaths()
                .Append(tempFilePath)
                .ToList();

            try
            {
                File.Copy(filePath, tempFilePath, true);
                if (kind == TemplateKind.Excel)
                    ClientTemplateFiles.FillExcelTemplate(tempFilePath, replacements);
                else
                    ClientTemplateFiles.FillWordTemplate(tempFilePath, replacements);
            }
            catch (Exception ex)
            {
                // فشل التعبئة أو بقاء عنصر نائب يمنع الإخراج تمامًا
                string note = DeleteUnopenedTempFileNote(tempFilePath);
                MessageBox.Show(
                    $"تعذّرت تعبئة قالب {kindArabic} ببيانات العميل، لذلك {failureConsequence}.\n\n" +
                    ArabicError.Format("تعبئة القالب", ex.InnerException ?? ex) + note,
                    "خطأ في تعبئة القالب", MessageBoxButton.OK, MessageBoxImage.Error);
                tempFilePath = string.Empty;
                return false;
            }

            // اللقطة لا تُحفظ عند تجهيز المعاينة: إلغاء المعاينة
            // بلا طباعة/حفظ ليس إخراجًا. تُسلَّم للمستدعي ليحفظها
            // عند الإخراج الفعلي فقط (طباعة مباشرة أو طباعة/حفظ
            // من المعاينة) وبلا تكرار إن تطابقت مع آخر لقطة.
            costSnapshot = preparedSnapshot != null
                && preparedSnapshot.TotalCost > 0
                    ? preparedSnapshot : null;
            return true;
        }

        /// <summary>
        /// تثبيت لقطة حساب التكلفة بعد إخراج فعلي ناجح فقط، بلا
        /// تكرار إن تطابقت مع آخر لقطة. فشلها لا يلغي إخراجًا تم
        /// فعلًا، لكنه يُعلن ولا يمر صامتًا.
        /// </summary>
        private static void SaveSnapshotAfterActualOutput(
            LicenseCostCalculationSnapshot? snapshot)
        {
            if (snapshot == null) return;
            try
            {
                using var dbContext = new AppDbContext();
                LicenseSnapshotService.SaveIfChanged(dbContext, snapshot);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "تم الإخراج، لكن تعذّر حفظ لقطة حساب تكلفة الترخيص.\n\n" +
                    ArabicError.Format("حفظ لقطة التكلفة", ex.InnerException ?? ex),
                    "لقطة التكلفة", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>معاينة قالب بعد نفس التعبئة والتحقق الموحّدين.</summary>
        private void OpenTemplatePreview(object sender, TemplateKind kind)
        {
            // sender قد يكون الزر أو عنصر القائمة السياقية (MenuItem) — كلاهما يحمل Tag
            if (sender is not FrameworkElement clicked || clicked.Tag is not string settingName) return;

            if (!TryPrepareFilledTemplate(
                    settingName, kind,
                    "لم تُفتح المعاينة ولم يُطبع أي ملف",
                    out string tempFilePath, out string displayName, out var knownPlaceholders,
                    out var protectedSavePaths, out var costSnapshot))
                return;

            try
            {
                var previewWindow = new PreviewWindow(
                    tempFilePath, displayName, knownPlaceholders,
                    SelectedPrinterName, protectedSavePaths,
                    onActualOutput: () =>
                        SaveSnapshotAfterActualOutput(costSnapshot));
                previewWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                // المعاينة تولّت الملف المؤقت (وقد يكون المستخدم عدّله) — لا نحذفه هنا
                MessageBox.Show(
                    ArabicError.Format("فتح المعاينة", ex.InnerException ?? ex) +
                    $"\n\nلم يُحذف الملف المؤقت؛ مكانه:\n{tempFilePath}",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// طباعة مباشرة بعد نفس التعبئة والتحقق الموحّدين، بعدد نسخ مقروء
        /// ومتحقق منه قبل إنشاء أي ملف مؤقت ويصل كما هو لخدمة الطباعة.
        /// </summary>
        private async void PrintTemplateDirect(object sender, TemplateKind kind)
        {
            if (_printingTemplate) return;
            if (!PermissionService.RequireOrWarn(AppPermission.Print, HostWindow))
                return;
            if (sender is not FrameworkElement clicked || clicked.Tag is not string settingName) return;

            if (!ClientTemplateFiles.TryParseCopies(CopiesTextBox.Text, out int copies))
            {
                MessageBox.Show(
                    $"الرجاء إدخال عدد نسخ صحيح (بين 1 و{ClientTemplateFiles.MaxCopies}).",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!TryPrepareFilledTemplate(
                    settingName, kind,
                    "لم تتم الطباعة",
                    out string tempFilePath, out _, out _, out _,
                    out var costSnapshot))
                return;

            string appName = kind == TemplateKind.Excel ? "Excel" : "Word";
            string? printerName = SelectedPrinterName;
            string printerLabel = printerName == null
                ? "الطابعة الافتراضية" : $"الطابعة «{printerName}»";
            _printingTemplate = true;
            clicked.IsEnabled = false;
            try
            {
                // طباعة نظام: الطابعة المختارة في الشاشة عبر التطبيق
                // المقترن بالملف (Office نفسه يصيّر القالب فلا يُمس
                // تنسيقه)، دون نافذة إعدادات طباعة، وعدد النسخ كما أُدخل.
                // الإرسال على خيط خلفي حتى لا تتجمّد الواجهة أثناء
                // انتظار Office، والحارس يمنع النقر المزدوج
                await Task.Run(() => ShellPrintService.PrintFile(
                    tempFilePath, copies, printerName: printerName));
                SaveSnapshotAfterActualOutput(costSnapshot);
                TemplatePrinterService.RememberPrinterName(printerName);
                MessageBox.Show(
                    $"تم إرسال {copies} نسخة/نسخ إلى {printerLabel} عبر التطبيق المقترن بملفات {appName} في النظام، " +
                    "دون فتح نافذة إعدادات الطباعة.\n\n" +
                    "لم يُحذف الملف المؤقت لأن التطبيق المقترن قد يحتاجه لإتمام الطباعة؛ مكانه:\n" +
                    $"{tempFilePath}\n\n" +
                    "يمكنك حذفه بعد التأكد من انتهاء الطباعة.",
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ArabicError.Format("الطباعة المباشرة", ex.InnerException ?? ex) +
                    $"\n\nلم يُحذف الملف المؤقت؛ مكانه:\n{tempFilePath}\n\n" +
                    "يمكنك حذفه بعد التأكد من انتهاء أي طباعة جارية.",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _printingTemplate = false;
                clicked.IsEnabled = true;
            }
        }

        private void ExcelButton_Click(object sender, RoutedEventArgs e) =>
            OpenTemplatePreview(sender, TemplateKind.Excel);

        private void WordButton_Click(object sender, RoutedEventArgs e) =>
            OpenTemplatePreview(sender, TemplateKind.Word);

        private void ExcelButton_PrintDirect(object sender, RoutedEventArgs e) =>
            PrintTemplateDirect(sender, TemplateKind.Excel);

        private void WordButton_PrintDirect(object sender, RoutedEventArgs e) =>
            PrintTemplateDirect(sender, TemplateKind.Word);

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home);
        }

        private void BackToClientManagementButton_Click(object sender, RoutedEventArgs e)
        {
            // الرجوع للعملاء يحدد العميل نفسه بمعامله.
            NavigateToRoute(ShellRoutes.Clients,
                NavigationParameters.Of(
                    ShellParameterKeys.ClientId, _selectedClientId));
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
                App.ShutdownApplication();
        }
        // إعادة تفعيل داخل Shell: إعادة قراءة أسماء القوالب واسم
        // العميل كما عند الفتح، بلا مساس بأي قالب أو طباعة.
        public override void RefreshOnActivate()
        {
            LoadExcelFileNames();
            LoadClientNameHeader();
            LoadPrinters();
        }
    }
}
