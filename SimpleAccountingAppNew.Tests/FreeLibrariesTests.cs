using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات بدائل المكتبات غير المجانية (OpenXmlWordService) على بيانات اصطناعية فقط:
    /// ملء قالب DOCX بـplaceholders مقسمة على runs، وإنشاء مستند عربي RTL بصفحات A4.
    /// </summary>
    public class FreeLibrariesTests
    {
        private const string ClientPlaceholder = "{{اسم العميل}}";
        private const string AmountPlaceholder = "{{المبلغ}}";
        private const string UnknownPlaceholder = "{{غير معروف}}";

        [Fact]
        public void FillTemplate_ReplacesSplitPlaceholders_InBodyTableHeaderFooterFootnoteAndComment()
        {
            var path = TempDocxPath();
            try
            {
                CreateSyntheticTemplate(path);

                OpenXmlWordService.FillTemplate(path, new Dictionary<string, string>
                {
                    [ClientPlaceholder] = "عميل تجريبي",
                    [AmountPlaceholder] = "12,500 جنيه",
                });

                var allText = ExtractAllText(path);
                // ظهرت القيم في المتن والجدول والرأس والتذييل والحاشية والتعليق.
                Assert.True(CountOccurrences(allText, "عميل تجريبي") >= 5,
                    $"الاستبدال لم يصل لكل الأجزاء. النص المستخرج: {allText}");
                Assert.Contains("12,500 جنيه", allText);
                Assert.DoesNotContain(ClientPlaceholder, allText);
                Assert.DoesNotContain(AmountPlaceholder, allText);
                // placeholder غير معروف يبقى كما هو وقابلًا للاكتشاف نصيًا.
                Assert.Contains(UnknownPlaceholder, allText);
                // النص المحيط بالـplaceholder لم يُفقد.
                Assert.Contains("الطرف الأول:", allText);
                Assert.Contains("انتهى.", allText);
            }
            finally
            {
                TryDelete(path);
            }
        }

        [Fact]
        public void FillTemplate_PreservesFormattingOfFirstRun()
        {
            var path = TempDocxPath();
            try
            {
                using (var document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document))
                {
                    var mainPart = document.AddMainDocumentPart();
                    var boldRun = new Run(
                        new RunProperties(new Bold(), new FontSize { Val = "36" }),
                        new Text("الاسم: {{اسم"));
                    var plainRun = new Run(new Text(" العميل}} انتهى."));
                    mainPart.Document = new Document(new Body(new Paragraph(boldRun, plainRun)));
                    mainPart.Document.Save();
                }

                OpenXmlWordService.FillTemplate(path, new Dictionary<string, string>
                {
                    [ClientPlaceholder] = "عميل تجريبي",
                });

                using var reopened = WordprocessingDocument.Open(path, isEditable: false);
                var paragraph = reopened.MainDocumentPart!.Document!.Body!
                    .Descendants<Paragraph>().Single();
                var firstRun = paragraph.Elements<Run>().First();
                Assert.Contains("عميل تجريبي", string.Concat(firstRun.Descendants<Text>().Select(t => t.Text)));
                Assert.NotNull(firstRun.RunProperties?.GetFirstChild<Bold>());
                Assert.Equal("36", firstRun.RunProperties?.GetFirstChild<FontSize>()?.Val?.Value);
                Assert.Contains("انتهى.", string.Concat(paragraph.Descendants<Text>().Select(t => t.Text)));
            }
            finally
            {
                TryDelete(path);
            }
        }

        [Fact]
        public void CreateRtlA4Document_ProducesArabicRtlA4Docx_WithRealLineBreaks()
        {
            var path = TempDocxPath();
            try
            {
                OpenXmlWordService.CreateRtlA4Document(path, new[]
                {
                    new WordParagraphSpec("عقد إشراف هندسي", Bold: true, FontSize: 24,
                        Centered: true, SpacingAfterTwips: 200),
                    new WordParagraphSpec("سطر أول\nسطر ثانٍ"),
                    new WordParagraphSpec("  مسافة بادئة محفوظة  "),
                    new WordParagraphSpec(""),
                });

                Assert.True(File.Exists(path));
                using var document = WordprocessingDocument.Open(path, isEditable: false);
                var body = document.MainDocumentPart!.Document!.Body!;
                var xml = body.OuterXml;

                Assert.Contains("عقد إشراف هندسي", xml);
                Assert.Contains("سطر أول", xml);
                Assert.Contains("سطر ثانٍ", xml);
                Assert.Contains("<w:bidi", xml);
                Assert.Contains("<w:rtl", xml);

                var pageSize = body.Descendants<PageSize>().Single();
                Assert.Equal(11906u, pageSize.Width!.Value);   // A4: 210 مم
                Assert.Equal(16838u, pageSize.Height!.Value);  // A4: 297 مم

                // النص متعدد الأسطر صار فاصل سطر حقيقيًا، لا حرف \n خامًا داخل w:t.
                Assert.NotEmpty(body.Descendants<Break>());
                Assert.All(body.Descendants<Text>(),
                    text => Assert.DoesNotContain("\n", text.Text));

                // المسافات البادئة/اللاحقة محفوظة بـxml:space="preserve".
                var spaced = body.Descendants<Text>()
                    .Single(t => t.Text.Contains("مسافة بادئة"));
                Assert.Equal("  مسافة بادئة محفوظة  ", spaced.Text);
                Assert.Equal(SpaceProcessingModeValues.Preserve, spaced.Space!.Value);

                // حجم الخط بنصف نقطة في w:sz وw:szCs (24 نقطة = 48).
                Assert.Contains(body.Descendants<FontSize>(), size => size.Val?.Value == "48");
                Assert.Contains(body.Descendants<FontSizeComplexScript>(), size => size.Val?.Value == "48");
            }
            finally
            {
                TryDelete(path);
            }
        }

        /// <summary>
        /// قالب اصطناعي: placeholder عربي مقسم على runs متعددة في متن وجدول ورأس وتذييل
        /// وحاشية وتعليق، وplaceholder آخر غير معروف، وثالث للمبلغ داخل خلية جدول.
        /// </summary>
        private static void CreateSyntheticTemplate(string path)
        {
            using var document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
            var mainPart = document.AddMainDocumentPart();

            var headerPart = mainPart.AddNewPart<HeaderPart>();
            headerPart.Header = new Header(SplitPlaceholderParagraph("رأس المستند – ", ClientPlaceholder, ""));
            headerPart.Header.Save();

            var footerPart = mainPart.AddNewPart<FooterPart>();
            footerPart.Footer = new Footer(SplitPlaceholderParagraph("تذييل – ", ClientPlaceholder, " – صفحة 1"));
            footerPart.Footer.Save();

            var footnotesPart = mainPart.AddNewPart<FootnotesPart>();
            footnotesPart.Footnotes = new Footnotes(
                new Footnote(SplitPlaceholderParagraph("حاشية: ", ClientPlaceholder, "")) { Id = 2 });
            footnotesPart.Footnotes.Save();

            var commentsPart = mainPart.AddNewPart<WordprocessingCommentsPart>();
            commentsPart.Comments = new Comments(
                new Comment(SplitPlaceholderParagraph("تعليق: ", ClientPlaceholder, ""))
                {
                    Id = "0",
                    Author = "اختبار",
                });
            commentsPart.Comments.Save();

            var table = new Table(
                new TableRow(
                    new TableCell(SplitPlaceholderParagraph("العميل: ", ClientPlaceholder, "")),
                    new TableCell(SplitPlaceholderParagraph("القيمة: ", AmountPlaceholder, ""))));

            var sectionProperties = new SectionProperties(
                new HeaderReference { Type = HeaderFooterValues.Default, Id = mainPart.GetIdOfPart(headerPart) },
                new FooterReference { Type = HeaderFooterValues.Default, Id = mainPart.GetIdOfPart(footerPart) },
                new PageSize { Width = 11906, Height = 16838 });

            mainPart.Document = new Document(new Body(
                SplitPlaceholderParagraph("الطرف الأول: ", ClientPlaceholder, " انتهى."),
                new Paragraph(new Run(new Text($"ملحوظة: {UnknownPlaceholder}"))),
                table,
                sectionProperties));
            mainPart.Document.Save();
        }

        /// <summary>فقرة فيها الـplaceholder مقسمًا على ثلاثة runs، بين نص قبل ونص بعد.</summary>
        private static Paragraph SplitPlaceholderParagraph(string before, string placeholder, string after)
        {
            var third = Math.Max(1, placeholder.Length / 3);
            return new Paragraph(
                new Run(new Text(before) { Space = SpaceProcessingModeValues.Preserve }),
                new Run(new Text(placeholder.Substring(0, third))),
                new Run(new Text(placeholder.Substring(third, third))),
                new Run(new Text(placeholder.Substring(third * 2))),
                new Run(new Text(after) { Space = SpaceProcessingModeValues.Preserve }));
        }

        private static string ExtractAllText(string path)
        {
            using var document = WordprocessingDocument.Open(path, isEditable: false);
            var mainPart = document.MainDocumentPart!;
            var roots = new List<OpenXmlElement>();
            if (mainPart.Document != null) roots.Add(mainPart.Document);
            roots.AddRange(mainPart.HeaderParts.Select(p => (OpenXmlElement)p.Header!));
            roots.AddRange(mainPart.FooterParts.Select(p => (OpenXmlElement)p.Footer!));
            if (mainPart.FootnotesPart?.Footnotes != null) roots.Add(mainPart.FootnotesPart.Footnotes);
            if (mainPart.EndnotesPart?.Endnotes != null) roots.Add(mainPart.EndnotesPart.Endnotes);
            if (mainPart.WordprocessingCommentsPart?.Comments != null) roots.Add(mainPart.WordprocessingCommentsPart.Comments);
            return string.Join("\n", roots.SelectMany(
                root => root.Descendants<Text>().Select(t => t.Text)));
        }

        private static int CountOccurrences(string text, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }

        private static string TempDocxPath() =>
            Path.Combine(Path.GetTempPath(), $"free-libraries-test-{Guid.NewGuid():N}.docx");

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException)
            {
                // ملف مؤقت؛ تجاهل فشل الحذف.
            }
        }
    }
}
