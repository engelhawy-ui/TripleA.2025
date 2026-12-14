using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>وصف فقرة واحدة في مستند Word عربي (RTL) يُبنى بـ<see cref="OpenXmlWordService.CreateRtlA4Document"/>.</summary>
    /// <param name="Text">نص الفقرة؛ الأسطر الجديدة (\n) تتحول لفواصل أسطر حقيقية، والمسافات البادئة/اللاحقة محفوظة.</param>
    /// <param name="Bold">خط عريض.</param>
    /// <param name="FontSize">حجم الخط بالنقطة.</param>
    /// <param name="Centered">محاذاة وسط بدل اليمين.</param>
    /// <param name="SpacingAfterTwips">التباعد بعد الفقرة بوحدة twips (1/20 نقطة).</param>
    /// <param name="FontFamily">اسم الخط (يُضبط للاتيني والمعقد/العربي معًا).</param>
    public sealed record WordParagraphSpec(
        string Text,
        bool Bold = false,
        double FontSize = 14,
        bool Centered = false,
        int SpacingAfterTwips = 100,
        string FontFamily = "Times New Roman");

    /// <summary>
    /// أدوات Word بمكتبة مجانية (DocumentFormat.OpenXml — MIT):
    /// إنشاء مستندات عربية RTL بصفحات A4، وملء قوالب DOCX باستبدال placeholders.
    /// </summary>
    public static class OpenXmlWordService
    {
        // أبعاد A4 بوحدة twips: 210×297 مم.
        private const uint A4WidthTwips = 11906;
        private const uint A4HeightTwips = 16838;
        // هوامش 2 سم من كل جهة، ورأس/تذييل على بعد 1 سم.
        private const int MarginTwips = 1134;
        private const uint HeaderFooterTwips = 567;

        /// <summary>ينشئ مستند DOCX جديدًا (A4، RTL) من قائمة فقرات، ويكتب فوق الملف إن وُجد.</summary>
        public static void CreateRtlA4Document(string filePath, IEnumerable<WordParagraphSpec> paragraphs)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("مسار الملف فارغ.", nameof(filePath));
            if (paragraphs == null)
                throw new ArgumentNullException(nameof(paragraphs));

            using var document = WordprocessingDocument.Create(filePath, WordprocessingDocumentType.Document);
            var mainPart = document.AddMainDocumentPart();
            var body = new Body();
            mainPart.Document = new Document(body);

            foreach (var spec in paragraphs)
                body.AppendChild(BuildParagraph(spec ?? new WordParagraphSpec(string.Empty)));

            body.AppendChild(new SectionProperties(
                new PageSize { Width = A4WidthTwips, Height = A4HeightTwips },
                new PageMargin
                {
                    Top = MarginTwips,
                    Bottom = MarginTwips,
                    Left = (uint)MarginTwips,
                    Right = (uint)MarginTwips,
                    Header = HeaderFooterTwips,
                    Footer = HeaderFooterTwips,
                    Gutter = 0
                },
                new BiDi()));

            mainPart.Document.Save();
        }

        /// <summary>
        /// يستبدل placeholders داخل قالب DOCX قائم في موضعه: المتن (بما فيه الجداول)
        /// والرؤوس والتذييلات والحواشي السفلية/الختامية والتعليقات إن وُجدت.
        /// يعمل حتى لو كان الـplaceholder مقسمًا على runs متعددة داخل الفقرة،
        /// ويحافظ على تنسيق أول run يبدأ فيه الاستبدال. لا يحذف أي جزء آخر من المستند،
        /// والـplaceholders غير الموجودة في <paramref name="replacements"/> تبقى كما هي.
        /// </summary>
        public static void FillTemplate(string filePath, IReadOnlyDictionary<string, string> replacements)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("مسار الملف فارغ.", nameof(filePath));
            if (replacements == null)
                throw new ArgumentNullException(nameof(replacements));

            var effective = replacements
                .Where(pair => !string.IsNullOrEmpty(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value ?? string.Empty);
            if (effective.Count == 0)
                return;

            using var document = WordprocessingDocument.Open(filePath, isEditable: true);
            var mainPart = document.MainDocumentPart
                ?? throw new InvalidOperationException("المستند لا يحتوي على جزء رئيسي (MainDocumentPart).");

            foreach (var root in EnumerateTextRoots(mainPart))
            {
                foreach (var paragraph in root.Descendants<Paragraph>().ToList())
                    ReplaceInParagraph(paragraph, effective);
                root.Save();
            }
        }

        private static IEnumerable<OpenXmlPartRootElement> EnumerateTextRoots(MainDocumentPart mainPart)
        {
            if (mainPart.Document != null)
                yield return mainPart.Document;
            foreach (var headerPart in mainPart.HeaderParts)
                if (headerPart.Header != null)
                    yield return headerPart.Header;
            foreach (var footerPart in mainPart.FooterParts)
                if (footerPart.Footer != null)
                    yield return footerPart.Footer;
            if (mainPart.FootnotesPart?.Footnotes != null)
                yield return mainPart.FootnotesPart.Footnotes;
            if (mainPart.EndnotesPart?.Endnotes != null)
                yield return mainPart.EndnotesPart.Endnotes;
            if (mainPart.WordprocessingCommentsPart?.Comments != null)
                yield return mainPart.WordprocessingCommentsPart.Comments;
        }

        /// <summary>موضع حرف داخل عنصر w:t بعينه، أو فاصل (سطر/تاب) بلا عنصر نصي.</summary>
        private sealed class CharSlot
        {
            public Text? Element;
            public int OffsetInElement;
        }

        private static void ReplaceInParagraph(Paragraph paragraph, IReadOnlyDictionary<string, string> replacements)
        {
            // نبني النص الكامل للفقرة مع خريطة كل حرف إلى عنصر w:t الذي جاء منه،
            // حتى نجد placeholders مقسمة على runs متعددة ونعدّل العناصر في مواضعها.
            // الفواصل (Break/TabChar) تدخل كحرف فاصل لا يطابق أي placeholder عادةً.
            var slots = new List<CharSlot>();
            var fullText = new System.Text.StringBuilder();

            foreach (var run in paragraph.Descendants<Run>()
                         .Where(r => ReferenceEquals(r.Ancestors<Paragraph>().FirstOrDefault(), paragraph)))
            {
                foreach (var child in run.ChildElements)
                {
                    switch (child)
                    {
                        case Text text:
                            var value = text.Text ?? string.Empty;
                            for (var i = 0; i < value.Length; i++)
                                slots.Add(new CharSlot { Element = text, OffsetInElement = i });
                            fullText.Append(value);
                            break;
                        case Break:
                        case CarriageReturn:
                            slots.Add(new CharSlot { Element = null });
                            fullText.Append('\n');
                            break;
                        case TabChar:
                            slots.Add(new CharSlot { Element = null });
                            fullText.Append('\t');
                            break;
                    }
                }
            }

            if (fullText.Length == 0)
                return;

            var matches = FindMatches(fullText.ToString(), replacements);
            // من الأخير للأول حتى لا تنزاح مواضع المطابقات السابقة عند التعديل.
            for (var m = matches.Count - 1; m >= 0; m--)
                ApplyMatch(slots, matches[m].Start, matches[m].Length, matches[m].Value);
        }

        private static List<(int Start, int Length, string Value)> FindMatches(
            string text, IReadOnlyDictionary<string, string> replacements)
        {
            var candidates = new List<(int Start, int Length, string Value)>();
            foreach (var pair in replacements)
            {
                var index = 0;
                while (index <= text.Length - pair.Key.Length)
                {
                    var found = text.IndexOf(pair.Key, index, StringComparison.Ordinal);
                    if (found < 0)
                        break;
                    candidates.Add((found, pair.Key.Length, pair.Value));
                    index = found + pair.Key.Length;
                }
            }

            // عند التداخل: الأسبق أولًا، وعند نفس البداية الأطول أولًا.
            candidates.Sort((a, b) => a.Start != b.Start
                ? a.Start.CompareTo(b.Start)
                : b.Length.CompareTo(a.Length));

            var accepted = new List<(int Start, int Length, string Value)>();
            var occupiedUntil = 0;
            foreach (var candidate in candidates)
            {
                if (candidate.Start < occupiedUntil)
                    continue;
                accepted.Add(candidate);
                occupiedUntil = candidate.Start + candidate.Length;
            }
            return accepted;
        }

        private static void ApplyMatch(List<CharSlot> slots, int start, int length, string value)
        {
            var end = start + length; // حصري
            var firstSlot = slots[start];
            var lastSlot = slots[end - 1];
            if (firstSlot.Element == null || lastSlot.Element == null)
                return; // placeholder يبدأ/ينتهي عند فاصل سطر: لا نلمسه.

            var firstElement = firstSlot.Element;
            var lastElement = lastSlot.Element;
            var prefix = (firstElement.Text ?? string.Empty).Substring(0, firstSlot.OffsetInElement);
            var lastText = lastElement.Text ?? string.Empty;
            var suffix = lastText.Substring(lastSlot.OffsetInElement + 1);

            // العناصر الوسيطة بين الأول والأخير: يُحذف منها الجزء المطابق كاملًا.
            var seen = new HashSet<Text>();
            for (var i = start; i < end; i++)
            {
                var element = slots[i].Element;
                if (element == null || ReferenceEquals(element, firstElement) ||
                    ReferenceEquals(element, lastElement) || !seen.Add(element))
                    continue;
                element.Text = string.Empty;
            }

            if (!ReferenceEquals(firstElement, lastElement))
            {
                lastElement.Text = suffix;
                PreserveSpace(lastElement);
            }

            // القيمة توضع في عنصر أول run (فيحتفظ بتنسيقه)، مع تحويل \n و\t
            // إلى فواصل حقيقية داخل نفس الـrun.
            var sameElementSuffix = ReferenceEquals(firstElement, lastElement) ? suffix : string.Empty;
            SetTextWithBreaks(firstElement, prefix, value, sameElementSuffix);
        }

        private static void SetTextWithBreaks(Text element, string prefix, string value, string suffix)
        {
            var normalized = (value ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            if (normalized.IndexOf('\n') < 0 && normalized.IndexOf('\t') < 0)
            {
                element.Text = prefix + normalized + suffix;
                PreserveSpace(element);
                return;
            }

            var run = element.Parent;
            if (run == null)
            {
                element.Text = prefix + normalized.Replace('\n', ' ').Replace('\t', ' ') + suffix;
                PreserveSpace(element);
                return;
            }

            // نبني التسلسل: prefix + أول مقطع في العنصر الأصلي، ثم Break/TabChar
            // وعناصر Text جديدة بعده داخل نفس الـrun، واللاحقة تلتصق بآخر مقطع.
            var segments = SplitKeepingSeparators(normalized);
            element.Text = prefix + segments[0].Text;
            PreserveSpace(element);

            OpenXmlElement anchor = element;
            for (var i = 1; i < segments.Count; i++)
            {
                OpenXmlElement separator = segments[i].Separator == '\n'
                    ? new Break()
                    : new TabChar();
                run.InsertAfter(separator, anchor);
                anchor = separator;

                var segmentText = segments[i].Text + (i == segments.Count - 1 ? suffix : string.Empty);
                var textElement = new Text(segmentText);
                PreserveSpace(textElement);
                run.InsertAfter(textElement, anchor);
                anchor = textElement;
            }
        }

        private static List<(char Separator, string Text)> SplitKeepingSeparators(string value)
        {
            var segments = new List<(char, string)> { ('\0', string.Empty) };
            var current = new System.Text.StringBuilder();
            foreach (var ch in value)
            {
                if (ch == '\n' || ch == '\t')
                {
                    segments[segments.Count - 1] = (segments[segments.Count - 1].Item1, current.ToString());
                    current.Clear();
                    segments.Add((ch, string.Empty));
                }
                else
                {
                    current.Append(ch);
                }
            }
            segments[segments.Count - 1] = (segments[segments.Count - 1].Item1, current.ToString());
            return segments;
        }

        private static void PreserveSpace(Text text)
        {
            var value = text.Text ?? string.Empty;
            if (value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[value.Length - 1])))
                text.Space = SpaceProcessingModeValues.Preserve;
        }

        private static Paragraph BuildParagraph(WordParagraphSpec spec)
        {
            var paragraph = new Paragraph();
            var properties = new ParagraphProperties(
                new BiDi(),
                new SpacingBetweenLines
                {
                    After = Math.Max(0, spec.SpacingAfterTwips)
                        .ToString(CultureInfo.InvariantCulture)
                },
                // Start لا Right: مع w:bidi تنعكس Right في بعض
                // العارضات فتبدأ العربية من الشمال (تحقق بصري 2026-12-13).
                new Justification
                {
                    Val = spec.Centered
                        ? JustificationValues.Center
                        : JustificationValues.Start
                },
                // تنسيق علامة نهاية الفقرة بنفس الخط/الحجم حتى تأخذ الفقرات
                // الفارغة ارتفاعًا متناسقًا.
                BuildRunProperties(spec));
            paragraph.AppendChild(properties);

            var text = (spec.Text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            if (text.Length == 0)
                return paragraph;

            var run = new Run(BuildRunProperties(spec));
            var segments = SplitKeepingSeparators(text);
            AppendTextSegment(run, segments[0].Text);
            for (var i = 1; i < segments.Count; i++)
            {
                run.AppendChild(segments[i].Separator == '\n'
                    ? (OpenXmlElement)new Break()
                    : new TabChar());
                AppendTextSegment(run, segments[i].Text);
            }
            paragraph.AppendChild(run);
            return paragraph;
        }

        private static void AppendTextSegment(Run run, string segment)
        {
            if (segment.Length == 0)
                return;
            var text = new Text(segment) { Space = SpaceProcessingModeValues.Preserve };
            run.AppendChild(text);
        }

        private static RunProperties BuildRunProperties(WordParagraphSpec spec)
        {
            var fontFamily = string.IsNullOrWhiteSpace(spec.FontFamily)
                ? "Times New Roman"
                : spec.FontFamily;
            var halfPoints = Math.Max(1, (int)Math.Round(spec.FontSize * 2))
                .ToString(CultureInfo.InvariantCulture);

            var properties = new RunProperties(
                new RunFonts
                {
                    Ascii = fontFamily,
                    HighAnsi = fontFamily,
                    ComplexScript = fontFamily,
                    EastAsia = fontFamily
                });
            if (spec.Bold)
            {
                properties.AppendChild(new Bold());
                properties.AppendChild(new BoldComplexScript());
            }
            properties.AppendChild(new FontSize { Val = halfPoints });
            properties.AppendChild(new FontSizeComplexScript { Val = halfPoints });
            properties.AppendChild(new RightToLeftText());
            properties.AppendChild(new ComplexScript());
            return properties;
        }
    }
}
