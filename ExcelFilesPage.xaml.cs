using System;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using ClosedXML.Excel;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Collections.Generic;
using SimpleAccountingAppNew.Services;
using System.IO.Compression;
using System.Text.RegularExpressions;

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

        internal static string ApplyReplacements(
            string text, IReadOnlyDictionary<string, string> replacements)
        {
            string result = text;
            foreach (var replacement in replacements)
                result = result.Replace(replacement.Key, replacement.Value);
            return result;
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
        internal static readonly string[] BasementCostAliases = { "مسطح البدروم", "بدروم" };
        internal static readonly string[] GroundFloorCostAliases = { "مسطح الدور الارضي", "الدور الارضي", "دور ارضي", "ارضي" };
        internal static readonly string[] MezzanineCostAliases = { "مسطح الميزانين", "ميزانين" };
        internal static readonly string[] RepeatedFloorCostAliases = { "مسطح الدور المتكرر", "الدور المتكرر", "دور متكرر", "متكرر" };
        internal static readonly string[] RoofRoomsCostAliases = { "غرف السطح", "سطح" };
        internal static readonly string[] WaterTankCostAliases = { "الخزان الارضي", "خزان ارضي", "خزان مياه", "خزان" };
        internal static readonly string[] FenceCostAliases = { "طول السور", "سور" };

        /// <summary>
        /// تطبيع اسم بند للمقارنة فقط (لا يُغيّر الاسم المخزن): إزالة التشكيل
        /// والتطويل، توحيد الهمزات (أإآ←ا، ؤ←و، ئ←ي) والتاء المربوطة (ة←ه)
        /// والألف المقصورة (ى←ي)، الأرقام العربية ← لاتينية، علامات الترقيم
        /// والمسافات المتكررة ← مسافة واحدة، وإسقاط «ال» التعريف من أول كل
        /// كلمة حتى يتساوى «السطح» و«سطح». لا يدمج كلمات مختلفة: «مسطح»
        /// تبقى «مسطح» ولا تصبح «سطح».
        /// </summary>
        internal static string NormalizeCostItemName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var chars = new List<char>(name.Length);
            foreach (char ch in name)
            {
                if (ch >= '\u064B' && ch <= '\u065F') continue; // تشكيل
                if (ch == '\u0670' || ch == '\u0640') continue; // ألف خنجرية/تطويل
                char c = ch switch
                {
                    'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                    'ؤ' => 'و',
                    'ئ' or 'ى' => 'ي',
                    'ة' => 'ه',
                    'ء' => '\0',
                    >= '٠' and <= '٩' => (char)('0' + (ch - '٠')),
                    >= '۰' and <= '۹' => (char)('0' + (ch - '۰')),
                    _ => char.ToLowerInvariant(ch),
                };
                if (c == '\0') continue;
                chars.Add(char.IsLetterOrDigit(c) ? c : ' ');
            }
            var tokens = new string(chars.ToArray())
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Length > 3 && t.StartsWith("ال", StringComparison.Ordinal)
                    ? t[2..] : t);
            return string.Join(" ", tokens);
        }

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
        /// بناء خريطة الاستبدالات الموحّدة لقوالب Excel وWord معًا (كانت مكررة
        /// في مسارين منفصلين). التحذيرات (بند تكلفة مفقود/نموذج غير موجود)
        /// تصل عبر <paramref name="warning"/> مرة واحدة لكل سبب، لا مع كل استخدام.
        /// </summary>
        internal static Dictionary<string, string> BuildReplacements(
            Client selectedClient,
            ClientModelConfiguration? modelConfiguration,
            List<LicenseCostItem> licenseCostItems,
            Action<string>? warning = null)
        {
            var unitPriceCache = new Dictionary<string, decimal>();
            var ambiguousCosts = new List<string>();
            decimal GetUnitPrice(string slotLabel, string[] aliases)
            {
                if (unitPriceCache.TryGetValue(slotLabel, out decimal cached))
                    return cached;
                var match = ResolveCostItem(licenseCostItems, aliases);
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
                                $"'{c.ItemName}' ({c.UnitPrice.ToString("G", new CultureInfo("ar-EG"))} ج.م)")));
                        break;
                    default:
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
                modelDetails = $"{landArea.ToString("G", new CultureInfo("ar-EG"))} م2";
            }
            else if (selectedClient.Model == "صناعي")
            {
                projectType = "مشروع صناعي";
                decimal landArea = (selectedClient.LandLength ?? 0) * (selectedClient.LandWidth ?? 0);
                modelDetails = $"{landArea.ToString("G", new CultureInfo("ar-EG"))} م2";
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

            // غموض مطابقة أي بند يوقف إخراج القالب كله: مستند رسمي بسعر
            // مختار صامتًا أخطر من توقف يسمي البند ومرشحيه للمستخدم.
            if (ambiguousCosts.Count > 0)
                throw new InvalidOperationException(
                    "مطابقة غامضة لبنود تكلفة الترخيص — لم يُختر أي سعر تلقائيًا:\n" +
                    string.Join("\n", ambiguousCosts) +
                    "\n\nسمِّ البند المقصود باسمه الدقيق في إدارة تكاليف الترخيص " +
                    "(مثل «غرف السطح» أو «مسطح الدور الارضي») وأعد تسمية بقية " +
                    "المرشحين أو احذف المكرر منها، ثم أعد المحاولة.");

            // تحويل تكلفة الترخيص إلى نص عربي لفظي
            string totalCostInWords = ConvertToArabicWords(totalCost);

            return new Dictionary<string, string>
            {
                { "[اسم المالك]", selectedClient.OwnerName ?? "" },
                { "[رقم بطاقة المالك]", selectedClient.IDCardNumber ?? "" },
                { "[عنوان المالك]", selectedClient.Address ?? "" },
                { "[المدينة و المحافظة للمالك]", selectedClient.CityAndGovernorate ?? "" },
                { "[رقم الهاتف للمالك]", selectedClient.PhoneNumber ?? "" },
                { "[اسم المهندس]", selectedClient.Engineer?.Name ?? "" },
                { "[رقم بطاقة المهندس]", selectedClient.Engineer?.IDCardNumber ?? "" },
                { "[عنوان المهندس]", selectedClient.Engineer?.Address ?? "" },
                { "[المدينة والمحافظة للمهندس]", selectedClient.Engineer?.CityAndGovernorate ?? "" },
                { "[رقم القيد للمهندس]", selectedClient.Engineer?.SyndicateRegistration ?? "" },
                { "[رقم السجل الهندسي للمهندس]", selectedClient.Engineer?.EngineeringRegistry ?? "" },
                { "[رقم الهاتف للمهندس]", selectedClient.Engineer?.PhoneNumber ?? "" },
                { "[منطوق الترخيص]", licenseDescription },
                { "[عنوان قطعة الأرض]", landAddress },
                { "[تكلفة الترخيص]", totalCost.ToString("N2", new CultureInfo("ar-EG")) },
                { "[تكلفة الترخيص بالعربي]", totalCostInWords },
                { "[نوع المشروع]", projectType },
                { "[النموزج]", modelDetails },
                { "[رقم القطعه]", selectedClient.PieceNumber ?? "" },
                { "[المجاوة]", selectedClient.NeighborhoodNumber ?? "" },
                { "[الحي]", selectedClient.DistrictNumber ?? "" },
                { "[المدينة]", selectedClient.PieceCity ?? "" },
                { "[المحافظة]", selectedClient.PieceGovernorate ?? "" },
                { "[مساحة الأرض]", landAreaTotal.HasValue ? landAreaTotal.Value.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                { "[مساحة البناء]", modelConfiguration != null ? modelConfiguration.DefaultGroundFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                { "[عمق البدروم]", basementDepth },
                { "[منسوب ألتأسيس]", foundationLevel },
                { "[ارتفاع ألمنشأ]", constructionHeight },
                { "[طول السور]", modelConfiguration != null ? modelConfiguration.DefaultFenceLength.ToString("G", new CultureInfo("ar-EG")) + " م" : "" },
                { "[مسلحة البدروم]", modelConfiguration != null ? (selectedClient.HasMezzanineFloor ? (modelConfiguration.DefaultBasementArea + modelConfiguration.DefaultMezzanineArea).ToString("G", new CultureInfo("ar-EG")) + " م2" : modelConfiguration.DefaultBasementArea.ToString("G", new CultureInfo("ar-EG")) + " م2") : "" },
                { "[مساحة الدور أرضي]", modelConfiguration != null ? modelConfiguration.DefaultGroundFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                { "[مساحة الدور المتكرر]", modelConfiguration != null ? modelConfiguration.DefaultRepeatedFloorArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                { "[مساحة غرف السطح]", modelConfiguration != null ? modelConfiguration.DefaultRoofRoomsArea.ToString("G", new CultureInfo("ar-EG")) + " م2" : "" },
                { "[تكلفة ألسور]", fenceCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[تكلفة البدروم]", basementCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[تكلفة أرضي]", groundFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[تكلفة الدور المتكرر]", repeatedFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[تكلفة غرف السطح]", roofRoomsCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[اجمالي السور]", totalFenceCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[اجمالي البدروم]", totalBasementCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[اجمالي الأرضي]", totalGroundFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[اجمالي المتكرر]", totalRepeatedFloorCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" },
                { "[اجمالي السطح]", totalRoofRoomsCost.ToString("G", new CultureInfo("ar-EG")) + " ج.م" }
            };
        }

        private static void AddCostItem(List<(string, decimal, decimal, decimal)> list, string name, decimal quantity, decimal unitPrice)
        {
            if (unitPrice > 0)
            {
                list.Add((name, quantity, unitPrice, quantity * unitPrice));
            }
        }

        private static string GetLicenseDescription(Client client, ClientModelConfiguration? modelConfiguration)
        {
            var parts = new List<string>();
            if (client.BasementCount > 0) parts.Add("البدروم السفلي");
            if (client.GroundFloor > 0) parts.Add("الدور الارضي");
            if (client.RepeatedFloors > 0) parts.Add($"{client.RepeatedFloors} أدوار متكررة");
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
        /// كل نصوص مصنف Excel القابلة للطباعة: أسماء الأوراق وخلايا كل الأوراق
        /// ونصوص الرأس والتذييل بكل حالاتهما (كل الصفحات/الفردية/الزوجية/الأولى).
        /// </summary>
        internal static List<string> ExtractExcelTexts(XLWorkbook workbook)
        {
            var texts = new List<string>();
            foreach (var worksheet in workbook.Worksheets)
            {
                texts.Add(worksheet.Name);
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
            try
            {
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
                    "صحّح كتابة العنصر النائب في القالب كما هو معرّف في البرنامج أو احذفه. " +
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
                throw new InvalidOperationException($"فشلت تعبئة قالب الإكسل: {ex.Message}", ex);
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
                texts.Add(Regex.Replace(xml, "<[^>]+>", " "));
            }
            return texts;
        }

        /// <summary>
        /// تعبئة قالب Word عبر OpenXml (المتن والجداول والرأس والتذييل والحواشي
        /// والتعليقات)، ثم التحقق أن لا عنصر نائب بقي قبل أي إخراج.
        /// </summary>
        internal static void FillWordTemplate(
            string filePath, IReadOnlyDictionary<string, string> replacements)
        {
            try
            {
                var originalPlaceholders = CollectPlaceholders(
                    ExtractWordPartTexts(File.ReadAllBytes(filePath)));

                OpenXmlWordService.FillTemplate(filePath, replacements);

                ThrowIfPlaceholdersRemain(originalPlaceholders,
                    ExtractWordPartTexts(File.ReadAllBytes(filePath)),
                    "صحّح كتابة العنصر النائب في القالب كما هو معرّف في البرنامج أو احذفه. " +
                    "التعبئة تشمل متن المستند وجداوله والرأس والتذييل والحواشي والتعليقات.");
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"فشلت تعبئة قالب الوورد: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// العناصر النائبة المعروفة الموجودة فعلًا في ملف مُعبَّأ (بعد تعديل محتمل
        /// من المستخدم في Word/Excel). تُستخدم قبل الطباعة/الحفظ من المعاينة حتى
        /// لا يخرج ملف عاد إليه عنصر نائب غير مستبدل. يرمي استثناءً عند تعذّر
        /// قراءة الملف — والمستدعي يمنع الإخراج عندها بدل التجاوز الصامت.
        /// </summary>
        internal static List<string> FindKnownPlaceholders(
            string filePath, IEnumerable<string> knownPlaceholders)
        {
            var known = knownPlaceholders
                .Where(p => !string.IsNullOrEmpty(p))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (known.Count == 0) return new List<string>();

            byte[] bytes;
            using (var stream = new FileStream(
                       filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }

            List<string> texts;
            if (Path.GetExtension(filePath).Equals(".docx", StringComparison.OrdinalIgnoreCase))
            {
                texts = ExtractWordPartTexts(bytes);
            }
            else
            {
                using var workbook = new XLWorkbook(
                    new MemoryStream(bytes), new LoadOptions { RecalculateAllFormulas = false });
                texts = ExtractExcelTexts(workbook);
            }

            string corpus = string.Join("\n", texts);
            return known.Where(p => corpus.Contains(p))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
        }

        internal static string ConvertToArabicWords(decimal amount)
        {
            if (amount == 0) return "صفر جنيهات";

            // قوائم الأرقام والوحدات
            string[] ones = { "", "واحد", "اثنان", "ثلاثة", "أربعة", "خمسة", "ستة", "سبعة", "ثمانية", "تسعة" };
            string[] teens = { "عشرة", "أحد عشر", "اثنا عشر", "ثلاثة عشر", "أربعة عشر", "خمسة عشر", "ستة عشر", "سبعة عشر", "ثمانية عشر", "تسعة عشر" };
            string[] tens = { "", "", "عشرون", "ثلاثون", "أربعون", "خمسون", "ستون", "سبعون", "ثمانون", "تسعون" };
            string[] hundreds = { "", "مائة", "مائتان", "ثلاثمائة", "أربعمائة", "خمسمائة", "ستمائة", "سبعمائة", "ثمانمائة", "تسعمائة" };
            string[] thousands = { "", "ألف", "ألفان", "ثلاثة آلاف", "أربعة آلاف", "خمسة آلاف", "ستة آلاف", "سبعة آلاف", "ثمانية آلاف", "تسعة آلاف", "آلاف" };
            string[] millions = { "", "مليون", "مليونان", "ثلاثة ملايين", "أربعة ملايين", "خمسة ملايين", "ستة ملايين", "سبعة ملايين", "ثمانية ملايين", "تسعة ملايين", "ملايين" };

            long pounds = (long)Math.Floor(amount);
            int piasters = (int)Math.Round((amount - pounds) * 100);
            if (piasters == 100)
            {
                // تقريب القروش قد يصل 100 (مثل 1.999) — يُرحَّل جنيهًا كاملًا
                pounds += 1;
                piasters = 0;
            }
            long totalPounds = pounds;

            List<string> result = new List<string>();

            // تحويل الجزء الصحيح (الجنيهات)
            if (pounds > 0)
            {
                // ملايين
                if (pounds >= 1000000)
                {
                    long millionsCount = pounds / 1000000;
                    pounds %= 1000000;
                    if (millionsCount == 1)
                        result.Add(millions[1]);
                    else if (millionsCount == 2)
                        result.Add(millions[2]);
                    else if (millionsCount < 10)
                        result.Add($"{ones[millionsCount]} {millions[10]}");
                    else if (millionsCount == 10)
                        result.Add($"عشرة {millions[10]}");
                    else
                        result.Add($"{ConvertToArabicWords(millionsCount)} {millions[10]}");
                }

                // آلاف
                if (pounds >= 1000)
                {
                    long thousandsCount = pounds / 1000;
                    pounds %= 1000;
                    if (thousandsCount == 1)
                        result.Add(thousands[1]);
                    else if (thousandsCount == 2)
                        result.Add(thousands[2]);
                    else if (thousandsCount < 10)
                        result.Add(thousands[thousandsCount]);
                    else if (thousandsCount == 10)
                        result.Add($"عشرة {thousands[10]}");
                    else
                        result.Add($"{ConvertToArabicWords(thousandsCount)} {thousands[10]}");
                }

                // مئات
                if (pounds >= 100)
                {
                    long hundredsCount = pounds / 100;
                    pounds %= 100;
                    result.Add(hundreds[hundredsCount]);
                }

                // عشرات وآحاد
                if (pounds > 0)
                {
                    if (pounds < 10)
                        result.Add(ones[pounds]);
                    else if (pounds <= 19)
                        result.Add(teens[pounds - 10]);
                    else
                    {
                        long ten = pounds / 10;
                        long one = pounds % 10;
                        if (one == 0)
                            result.Add(tens[ten]);
                        else
                            result.Add($"{tens[ten]} و{ones[one]}");
                    }
                }

                // إضافة كلمة "جنيه"
                if (totalPounds == 1)
                    result.Add("جنيه واحد");
                else if (totalPounds == 2)
                    result.Add("جنيهان");
                else
                    result.Add("جنيهات");
            }

            // تحويل القروش
            if (piasters > 0)
            {
                if (piasters < 10)
                {
                    if (piasters == 1)
                        result.Add("قرش واحد");
                    else if (piasters == 2)
                        result.Add("قرشان");
                    else
                        result.Add($"{ones[piasters]} قروش");
                }
                else if (piasters <= 19)
                {
                    result.Add($"{teens[piasters - 10]} قرشًا");
                }
                else
                {
                    int ten = piasters / 10;
                    int one = piasters % 10;
                    if (one == 0)
                        result.Add($"{tens[ten]} قرشًا");
                    else
                        result.Add($"{tens[ten]} و{ones[one]} قرشًا");
                }
            }

            return string.Join(" و", result.Where(s => !string.IsNullOrEmpty(s)));
        }
    }

    public partial class ExcelFilesPage : Window
    {
        private readonly int _selectedClientId;

        private enum TemplateKind { Excel, Word }

        public ExcelFilesPage(int clientId)
        {
            InitializeComponent();
            _selectedClientId = clientId;
            LoadExcelFileNames();
            LoadClientNameHeader();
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
            if (SettingsManager.CurrentSettings is null) return;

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
                button.Content = GetFileNameFromPath(
                    GetTemplatePathFromSettings(settingName), defaultLabel);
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
                    Title = $"إدارة الملفات — {ownerName}";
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
            out List<string> knownPlaceholders)
        {
            tempFilePath = string.Empty;
            displayName = string.Empty;
            knownPlaceholders = new List<string>();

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

            Dictionary<string, string> replacements;
            try
            {
                replacements = ClientTemplateFiles.BuildReplacements(
                    selectedClient, modelConfiguration, licenseCostItems,
                    warning => MessageBox.Show(warning, "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning));
            }
            catch (InvalidOperationException ex)
            {
                // مطابقة تكلفة غامضة: توقف صريح قبل أي معاينة/طباعة
                MessageBox.Show(
                    $"توقفت تعبئة قالب {kindArabic}، لذلك {failureConsequence}:\n\n{ex.Message}",
                    "مطابقة بنود تكلفة غامضة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            knownPlaceholders = replacements.Keys.ToList();
            displayName = ClientTemplateFiles.BuildDisplayName(filePath, selectedClient.OwnerName);
            tempFilePath = Path.Combine(
                Path.GetTempPath(),
                ClientTemplateFiles.BuildOutputFileName(filePath, selectedClient.OwnerName, extension));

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
                    $"تعذّرت تعبئة قالب {kindArabic} ببيانات العميل، لذلك {failureConsequence}:\n\n{ex.Message}{note}",
                    "خطأ في تعبئة القالب", MessageBoxButton.OK, MessageBoxImage.Error);
                tempFilePath = string.Empty;
                return false;
            }

            return true;
        }

        /// <summary>معاينة قالب بعد نفس التعبئة والتحقق الموحّدين.</summary>
        private void OpenTemplatePreview(object sender, TemplateKind kind)
        {
            // sender قد يكون الزر أو عنصر القائمة السياقية (MenuItem) — كلاهما يحمل Tag
            if (sender is not FrameworkElement clicked || clicked.Tag is not string settingName) return;

            if (!TryPrepareFilledTemplate(
                    settingName, kind,
                    "لم تُفتح المعاينة ولم يُطبع أي ملف",
                    out string tempFilePath, out string displayName, out var knownPlaceholders))
                return;

            try
            {
                var previewWindow = new PreviewWindow(tempFilePath, displayName, knownPlaceholders);
                previewWindow.ShowDialog();
            }
            catch (Exception ex)
            {
                // المعاينة تولّت الملف المؤقت (وقد يكون المستخدم عدّله) — لا نحذفه هنا
                MessageBox.Show(
                    $"حدث خطأ أثناء فتح المعاينة: {ex.Message}\n\nلم يُحذف الملف المؤقت؛ مكانه:\n{tempFilePath}",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// طباعة مباشرة بعد نفس التعبئة والتحقق الموحّدين، بعدد نسخ مقروء
        /// ومتحقق منه قبل إنشاء أي ملف مؤقت ويصل كما هو لخدمة الطباعة.
        /// </summary>
        private void PrintTemplateDirect(object sender, TemplateKind kind)
        {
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
                    out string tempFilePath, out _, out _))
                return;

            string appName = kind == TemplateKind.Excel ? "Excel" : "Word";
            try
            {
                // طباعة نظام: الطابعة الافتراضية عبر التطبيق المقترن بالملف،
                // دون نافذة إعدادات طباعة ودون أتمتة COM، وعدد النسخ كما أُدخل
                ShellPrintService.PrintFile(tempFilePath, copies);
                MessageBox.Show(
                    $"تم إرسال {copies} نسخة/نسخ إلى الطابعة الافتراضية عبر التطبيق المقترن بملفات {appName} في النظام، " +
                    "دون فتح نافذة إعدادات الطباعة.\n\n" +
                    "لم يُحذف الملف المؤقت لأن التطبيق المقترن قد يحتاجه لإتمام الطباعة؛ مكانه:\n" +
                    $"{tempFilePath}\n\n" +
                    "يمكنك حذفه بعد التأكد من انتهاء الطباعة.",
                    "طباعة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"حدث خطأ أثناء الطباعة المباشرة: {ex.Message}\n\n" +
                    $"لم يُحذف الملف المؤقت؛ مكانه:\n{tempFilePath}\n\n" +
                    "يمكنك حذفه بعد التأكد من انتهاء أي طباعة جارية.",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
            this.Hide();
            new HomePage().Show();
            Close();
        }

        private void BackToClientManagementButton_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
            new ClientsPage().Show();
            Close();
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                App.ShutdownApplication();
        }
    }
}
