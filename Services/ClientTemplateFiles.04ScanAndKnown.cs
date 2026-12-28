// مسح القالب والعناصر المعروفة والمسار المحمي.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using System.IO;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace SimpleAccountingAppNew
{
    internal static partial class ClientTemplateFiles
    {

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
}
