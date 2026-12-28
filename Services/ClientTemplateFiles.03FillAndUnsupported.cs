// الاستبدالات وتعبئة Excel/Word وفحص غير المدعوم.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using System.IO;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew
{
    internal static partial class ClientTemplateFiles
    {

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
    }
}
