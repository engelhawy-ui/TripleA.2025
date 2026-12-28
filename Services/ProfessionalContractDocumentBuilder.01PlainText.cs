// النص العادي للمستند وتنسيقه وتحويل المبالغ.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة أو أرقام؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using WpfTextAlignment = System.Windows.TextAlignment;
using WpfParagraph = System.Windows.Documents.Paragraph;

namespace SimpleAccountingAppNew
{
    internal static partial class ProfessionalContractDocumentBuilder
    {

        // ===================== المُخرِجات: نفس الفقرات، تنسيق لكل صيغة =====================

        /// <summary>النص الكامل للمستند — مرجع تطابق الصيغ في الاختبارات.</summary>
        public static string PlainText(IReadOnlyList<ContractParagraph> paragraphs) =>
            string.Join("\n", paragraphs.Select(p => p.Text));

        public static IReadOnlyList<WordParagraphSpec> ToWordSpecs(
            IReadOnlyList<ContractParagraph> paragraphs) =>
            paragraphs.Select(p => p.Kind switch
            {
                ContractParagraphKind.Title =>
                    new WordParagraphSpec(p.Text, Bold: true, FontSize: 18, Centered: true, SpacingAfterTwips: 200),
                ContractParagraphKind.Centered =>
                    new WordParagraphSpec(p.Text, FontSize: 13, Centered: true, SpacingAfterTwips: 200),
                ContractParagraphKind.Heading =>
                    new WordParagraphSpec(p.Text, Bold: true, FontSize: 14, SpacingAfterTwips: 150),
                ContractParagraphKind.Divider =>
                    new WordParagraphSpec(p.Text, FontSize: 12, Centered: true, SpacingAfterTwips: 200),
                ContractParagraphKind.ListItem =>
                    new WordParagraphSpec(p.Text, FontSize: 13, SpacingAfterTwips: 50),
                _ => new WordParagraphSpec(p.Text, FontSize: 13)
            }).ToList();

        public static System.Windows.Documents.FlowDocument ToFlowDocument(
            IReadOnlyList<ContractParagraph> paragraphs)
        {
            var document = new System.Windows.Documents.FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new System.Windows.Media.FontFamily("Times New Roman"),
                FontSize = 14,
                PageWidth = 793.7,   // A4 عند 96 DPI
                PageHeight = 1122.5,
                PagePadding = new Thickness(50),
                ColumnWidth = 693.7,
                IsColumnWidthFlexible = false
            };

            foreach (var p in paragraphs)
            {
                var paragraph = new WpfParagraph(new System.Windows.Documents.Run(p.Text));
                switch (p.Kind)
                {
                    case ContractParagraphKind.Title:
                        paragraph.FontSize = 20;
                        paragraph.FontWeight = FontWeights.Bold;
                        paragraph.TextAlignment = WpfTextAlignment.Center;
                        paragraph.Margin = new Thickness(0, 0, 0, 20);
                        break;
                    case ContractParagraphKind.Centered:
                        paragraph.FontSize = 16;
                        paragraph.TextAlignment = WpfTextAlignment.Center;
                        paragraph.Margin = new Thickness(0, 0, 0, 20);
                        break;
                    case ContractParagraphKind.Heading:
                        paragraph.FontSize = 18;
                        paragraph.FontWeight = FontWeights.Bold;
                        paragraph.TextAlignment = WpfTextAlignment.Right;
                        paragraph.Margin = new Thickness(0, 10, 0, 5);
                        ((System.Windows.Documents.Run)paragraph.Inlines.FirstInline)
                            .TextDecorations = System.Windows.TextDecorations.Underline;
                        break;
                    case ContractParagraphKind.Divider:
                        paragraph.TextAlignment = WpfTextAlignment.Center;
                        paragraph.Margin = new Thickness(0, 15, 0, 15);
                        break;
                    case ContractParagraphKind.ListItem:
                        paragraph.FontSize = 16;
                        paragraph.TextAlignment = WpfTextAlignment.Right;
                        paragraph.Margin = new Thickness(0, 0, 30, 4);
                        break;
                    default:
                        paragraph.FontSize = 16;
                        paragraph.TextAlignment = WpfTextAlignment.Right;
                        paragraph.Margin = new Thickness(0, 0, 0, 8);
                        break;
                }
                document.Blocks.Add(paragraph);
            }

            return document;
        }

        /// <summary>
        /// PDF من الفقرات نفسها عبر محرك التصدير الموحد (iTextSharp).
        /// بلا ترويسة جارية مكررة (العنوان داخل المستند نفسه)؛ التذييل
        /// رقم صفحة فقط. ملحوظة: هامش المحرك العلوي مضبوط للترويسة
        /// الجارية (92pt) فيظهر فراغ علوي أكبر — يحتاج خيار هامش في
        /// النواة إن أُريد تقليصه (خارج نطاق هذا الملف).
        /// </summary>
        public static void WritePdf(IReadOnlyList<ContractParagraph> paragraphs, Stream stream)
        {
            using var builder = new SimpleAccountingAppNew.Services.Export.ITextPdfBuilder(
                stream, footerText: string.Empty);
            foreach (var p in paragraphs)
            {
                switch (p.Kind)
                {
                    case ContractParagraphKind.Title:
                        builder.AddParagraph(p.Text, 16, bold: true,
                            alignment: iTextSharp.text.Element.ALIGN_CENTER, spaceAfter: 10);
                        break;
                    case ContractParagraphKind.Centered:
                        builder.AddParagraph(p.Text, 12,
                            alignment: iTextSharp.text.Element.ALIGN_CENTER, spaceAfter: 10);
                        break;
                    case ContractParagraphKind.Heading:
                        builder.AddParagraph(p.Text, 13, bold: true, spaceAfter: 6);
                        break;
                    case ContractParagraphKind.Divider:
                        builder.AddParagraph(p.Text, 11,
                            alignment: iTextSharp.text.Element.ALIGN_CENTER, spaceAfter: 8);
                        break;
                    case ContractParagraphKind.ListItem:
                        builder.AddParagraph(p.Text, 11.5f, spaceAfter: 2);
                        break;
                    default:
                        builder.AddParagraph(p.Text, 11.5f, spaceAfter: 6);
                        break;
                }
            }
            builder.Finish();
        }

        // ===================== تفقيط المبلغ =====================

        /// <summary>
        /// تفقيط مبلغ بالجنيه المصري بلا مكتبة: «خمسة آلاف جنيه مصري»،
        /// ومع القروش «... وخمسون قرشًا». يدعم حتى مئات المليارات؛
        /// السالب يرمي استثناءً (حارس الأتعاب يمنع الصفر/السالب أصلًا).
        /// </summary>
        public static string AmountInWords(decimal amount)
        {
            if (amount < 0)
                throw new ArgumentOutOfRangeException(nameof(amount), amount, "المبلغ سالب.");
            var rounded = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            if (rounded >= 1_000_000_000_000m)
                throw new ArgumentOutOfRangeException(nameof(amount), amount,
                    "المبلغ أكبر من حد التفقيط المدعوم (أقل من تريليون جنيه).");
            var pounds = (long)Math.Truncate(rounded);
            var piasters = (int)Math.Round((rounded - pounds) * 100m);

            string poundsText = pounds switch
            {
                0 => "صفر جنيه مصري",
                1 => "جنيه مصري واحد",
                2 => "جنيهان مصريان",
                _ => $"{NumberInWords(pounds)} {CurrencyNoun(pounds, "جنيه مصري", "جنيهات مصرية", "جنيهًا مصريًا")}"
            };
            if (piasters == 0) return poundsText;

            string piastersText = piasters switch
            {
                1 => "قرش واحد",
                2 => "قرشان",
                _ => $"{NumberInWords(piasters)} {CurrencyNoun(piasters, "قرش", "قروش", "قرشًا")}"
            };
            return pounds == 0 ? piastersText : $"{poundsText} و{piastersText}";
        }

        private static string CurrencyNoun(long value, string singular, string plural, string accusative)
        {
            var lastTwo = value % 100;
            if (lastTwo is >= 3 and <= 10) return plural;
            if (lastTwo is >= 11 and <= 99) return accusative;
            return singular;
        }

        private static readonly string[] Ones =
            { "", "واحد", "اثنان", "ثلاثة", "أربعة", "خمسة", "ستة", "سبعة", "ثمانية", "تسعة",
              "عشرة", "أحد عشر", "اثنا عشر", "ثلاثة عشر", "أربعة عشر", "خمسة عشر",
              "ستة عشر", "سبعة عشر", "ثمانية عشر", "تسعة عشر" };
        private static readonly string[] Tens =
            { "", "", "عشرون", "ثلاثون", "أربعون", "خمسون", "ستون", "سبعون", "ثمانون", "تسعون" };
        private static readonly string[] Hundreds =
            { "", "مائة", "مائتان", "ثلاثمائة", "أربعمائة", "خمسمائة",
              "ستمائة", "سبعمائة", "ثمانمائة", "تسعمائة" };

        private static string ThreeDigitsInWords(int value)
        {
            var parts = new List<string>();
            if (value >= 100) parts.Add(Hundreds[value / 100]);
            var rest = value % 100;
            if (rest is >= 1 and <= 19) parts.Add(Ones[rest]);
            else if (rest >= 20)
            {
                if (rest % 10 > 0) parts.Add(Ones[rest % 10]);
                parts.Add(Tens[rest / 10]);
            }
            return string.Join(" و", parts);
        }

        private static string NumberInWords(long value)
        {
            if (value == 0) return "صفر";
            var scales = new[]
            {
                (Divisor: 1_000_000_000L, One: "مليار", Two: "ملياران", Few: "مليارات", Many: "مليارًا"),
                (Divisor: 1_000_000L, One: "مليون", Two: "مليونان", Few: "ملايين", Many: "مليونًا"),
                (Divisor: 1_000L, One: "ألف", Two: "ألفان", Few: "آلاف", Many: "ألفًا"),
            };
            var parts = new List<string>();
            var remaining = value;
            foreach (var scale in scales)
            {
                var group = (int)(remaining / scale.Divisor);
                if (group == 0) continue;
                remaining %= scale.Divisor;
                parts.Add(group switch
                {
                    1 => scale.One,
                    2 => scale.Two,
                    >= 3 and <= 10 => $"{ThreeDigitsInWords(group)} {scale.Few}",
                    _ when group % 100 is >= 3 and <= 10 =>
                        $"{ThreeDigitsInWords(group)} {scale.Few}",
                    // 101 ألف = «مائة وألف» لا «مائة وواحد ألفًا»،
                    // و102 ألف = «مائة وألفان» لا «مائة واثنان ألفًا»
                    _ when group % 100 == 1 =>
                        $"{ThreeDigitsInWords(group - 1)} و{scale.One}",
                    _ when group % 100 == 2 =>
                        $"{ThreeDigitsInWords(group - 2)} و{scale.Two}",
                    _ when group % 100 == 0 =>
                        $"{ThreeDigitsInWords(group)} {scale.One}",
                    _ => $"{ThreeDigitsInWords(group)} {scale.Many}"
                });
            }
            if (remaining > 0) parts.Add(ThreeDigitsInWords((int)remaining));
            return string.Join(" و", parts);
        }
    }
}
