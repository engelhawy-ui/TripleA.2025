// أسماء الملفات والعناصر النائبة ومطابقة بنود التكلفة.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using System.IO;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// منطق قوالب ملفات العميل الموحّد (Excel/Word): بناء الاستبدالات مرة واحدة،
    /// تعبئة القالب، والتحقق أن لا عنصر نائب بقي — قبل المعاينة والطباعة والحفظ.
    /// كل مسارات الإخراج (معاينة/طباعة مباشرة/طباعة وحفظ من المعاينة) تمر من هنا،
    /// فلا يوجد مسار يتجاوز التعبئة أو فحص العناصر النائبة.
    /// </summary>
    internal static partial class ClientTemplateFiles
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
    }
}
