using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using iTextSharp.text;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// إعدادات خط PDF قابلة للحقن. الافتراضي خط نظام Windows العربي
    /// (Tahoma/Arial) مضمّن جزئيًا عبر iTextSharp حتى لا ينكسر الملف عند
    /// المستلم؛ لا خط مجهول الترخيص يُوزَّع مع البرنامج.
    /// </summary>
    public sealed class PdfReportOptions
    {
        public string FontFamily { get; set; } = ReportTheme.PdfFontFamily;

        /// <summary>مسار ملف خط (.ttf/.otf) مرخّص للتضمين، اختياري.</summary>
        public string? FontFilePath { get; set; }

        /// <summary>إخراج بتدرج رمادي (طباعة أبيض وأسود) بدل الألوان.</summary>
        public bool Grayscale { get; set; }
    }

    /// <summary>
    /// مُخرِج PDF الموحد (iTextSharp.LGPLv2.Core — LGPL-2.0-only، مجاني
    /// بلا رسوم ولا شرط إيراد؛ انظر THIRD-PARTY-NOTICES.txt):
    /// RTL عربي، ترويسة وتذييل «صفحة X من Y»، رأس جدول مكرر،
    /// أفقي للجداول العريضة، نفس محتوى Excel/HTML وهويتهما.
    /// المستند المضغوط الرأسي (CompactPortrait — مستخلص مقاول)
    /// استثناء مقصود: A4 عمودي دائمًا ولو زادت الأعمدة عن 6،
    /// بخطوط وهوامش وحشوة مضغوطة مقروءة لصفحة واحدة معتادة.
    /// </summary>
    public sealed class PdfReportWriter : IReportWriter
    {
        public ExportFormat Format => ExportFormat.Pdf;
        public string Extension => "pdf";
        public string DialogFilter => "ملف PDF (*.pdf)|*.pdf";
        public string DisplayName => "PDF";

        private readonly PdfReportOptions _options;

        public PdfReportWriter(PdfReportOptions? options = null)
            => _options = options ?? new PdfReportOptions();

        public void Write(ReportDocument document, Stream stream)
        {
            document.ThrowIfInvalid();
            var metaLines = MetaLines(document).ToList();
            bool compact = document.CompactPortrait;
            var landscape = !compact && MaxColumns(document) > 6;
            // هامش علوي على قدر الترويسة كلها: مكتب + عنوان + كل
            // أسطر البيانات بارتفاعها الفعلي المرسوم — لا سقف
            // 5 أسطر يحذف الباقي أو يركّب المحتوى عليه.
            var topMargin = ITextPdfBuilder.HeaderTopMargin(
                metaLines.Count, landscape, compact,
                !string.IsNullOrWhiteSpace(document.Header.OfficeName),
                !string.IsNullOrWhiteSpace(document.Header.Title));
            // تقرير صور مراحل مضغوطة (تقرير العميل): المعاينة
            // بلا ترويسة جارية مكررة فصفحتها أطول، وبقاء هوامش
            // PDF العامة ينزلق بصورة أخيرة وحدها لصفحة زائدة
            // (278 حيًا: معاينة 9 وPDF ‏10). تقليص فاصل
            // الترويسة والهامش السفلي — دون تصغير الصور —
            // يعيد التطابق، والتذييل عند 26 فيبقى فوقه فراغ.
            bool compactPhotos = HasCompactPhotos(document);
            if (compactPhotos)
                topMargin -= 8;
            using var builder = new ITextPdfBuilder(stream,
                landscape: landscape,
                footerText: document.FooterText,
                fontFilePath: _options.FontFilePath,
                topMargin: topMargin,
                grayscale: _options.Grayscale,
                compactPortrait: compact,
                bottomMargin: compactPhotos ? 38 : null,
                compactPhotoDocument: compactPhotos);
            builder.SetRunningHeader(document.Header.OfficeName,
                document.Header.Title, metaLines);
            var afterCompactPhotos = false;
            foreach (var section in document.Sections)
            {
                // ما بعد مجموعة الصور المضغوطة (قرارات/مقارنة/
                // ختام وتوقيع) بفراغات مضغوطة، وإلا انزلق آخر
                // سطرين لصفحة أخيرة شبه فارغة (278: ‏9 مقابل 10).
                if (section.PageBreakBefore)
                {
                    // كسر صريح يبدأ صفحة مستقلة؛ ضغط ما بعد الصور
                    // كان لإنقاذ صفحة أخيرة قبل هيكل الصفحات
                    // الصريح، وبقاؤه يلصق عناوين الصفحة الجديدة.
                    afterCompactPhotos = false;
                    builder.CompactTrailingSections = false;
                }
                else if (afterCompactPhotos)
                    builder.CompactTrailingSections = true;
                ComposeSection(builder, section, level: 2, compact);
                if (HasCompactPhotos(section))
                    afterCompactPhotos = true;
            }
            builder.Finish();
        }

        private static IEnumerable<string> MetaLines(ReportDocument document)
        {
            var h = document.Header;
            // سطر التواصل أولًا لأنه الأهم للقارئ؛ كل الأسطر تُرسم بلا سقف
            if (h.OfficeContactLine != null)
                yield return h.OfficeContactLine;
            if (!string.IsNullOrWhiteSpace(h.EntityName))
                // بلا كود الجهة بين قوسين: كسر اتجاه السطر
                // العربي المنتهي برقم (حي 33) فأزاح الرقم؛
                // الكود ظاهر في متن التقرير ورقمه على الغلاف
                yield return "الجهة: " + h.EntityName;
            if (!string.IsNullOrWhiteSpace(h.PeriodText))
                yield return "الفترة: " + h.PeriodText;
            foreach (var filter in h.AppliedFilters.Where(f => !string.IsNullOrWhiteSpace(f)))
                yield return filter;
            yield return "تاريخ الإصدار: " + h.IssuedAt.ToString(ReportTheme.DateTimeFormat) +
                (string.IsNullOrWhiteSpace(h.UserName) ? "" : $" — المستخدم: {h.UserName}");
        }

        private static bool HasCompactPhotos(ReportDocument document)
            => document.Sections.Any(HasCompactPhotos);

        private static bool HasCompactPhotos(ReportSection section) => section switch
        {
            ImageSection image => image.TitleFontSizePt.HasValue,
            GroupSection group => group.Children.Any(HasCompactPhotos),
            _ => false
        };

        private static int MaxColumns(ReportDocument document)
        {
            var max = 2;
            void Visit(ReportSection section)
            {
                switch (section)
                {
                    case TableSection table:
                        max = Math.Max(max, table.Columns.Count);
                        break;
                    case GroupSection group:
                        foreach (var child in group.Children) Visit(child);
                        break;
                }
            }
            foreach (var section in document.Sections) Visit(section);
            return max;
        }

        private static void ComposeSection(ITextPdfBuilder builder, ReportSection section,
            int level, bool compact)
        {
            // خط الجداول في المضغوط أصغر قليلًا ومقروء؛ العادي كما كان.
            float tableFont = compact ? 9f : 9.5f;
            if (section.PageBreakBefore)
                builder.NewPage();
            switch (section)
            {
                case SummarySection summary:
                    builder.AddSectionTitle(summary.Title, level);
                    builder.AddTable(
                        new[] { "البند", "القيمة" },
                        summary.Metrics.Select(m => new ITextPdfRow(m.Label, m.Value.FormatForDisplay())
                        {
                            Bold = false,
                            CellAlignments = new List<int>
                            {
                                Element.ALIGN_RIGHT,
                                m.Value.Kind == ReportValueKind.Text
                                    ? Element.ALIGN_RIGHT : Element.ALIGN_CENTER
                            },
                            FillHex = m.Emphasis == SummaryEmphasis.Total ? ReportTheme.TotalFillHex : null,
                            TextColorHex = m.Emphasis switch
                            {
                                SummaryEmphasis.Income => ReportTheme.IncomeHex,
                                SummaryEmphasis.Expense => ReportTheme.ExpenseHex,
                                _ => null
                            }
                        }).ToList(),
                        widths: new float[] { 2, 1 },
                        alignments: new[] { Element.ALIGN_RIGHT, Element.ALIGN_CENTER },
                        fontSize: tableFont);
                    break;

                case TableSection table:
                    builder.AddSectionTitle(table.Title, level);
                    // الفراغ = لا صفوف أصلًا (كالطباعة وWord): جدول فيه
                    // رصيد افتتاحي/تسوية/إجمالي بلا حركات يُرسم كاملًا،
                    // لا يُستبدل بنص «لا توجد بيانات» فيختفي الرصيد.
                    if (table.Rows.Count == 0)
                    {
                        builder.AddParagraph(table.EmptyText, compact ? 9.5f : 10,
                            colorHex: ReportTheme.MutedTextHex);
                        break;
                    }
                    builder.AddTable(
                        table.Columns.Select(c => c.DisplayTitle).ToList(),
                        table.Rows.Select(row => ToPdfRow(table, row)).ToList(),
                        widths: table.Columns.Select(c => (float)Math.Clamp(
                            Math.Max(c.Width, c.Kind switch
                            {
                                ReportValueKind.Date => 22,
                                ReportValueKind.Money => 20,
                                ReportValueKind.Number or ReportValueKind.Quantity => 12,
                                _ => 6
                            }), 6, 42)).ToList(),
                        alignments: table.Columns.Select(c =>
                            c.Kind == ReportValueKind.Text
                                ? Element.ALIGN_RIGHT
                                : c.Alignment == ReportAlignment.Center
                                    ? Element.ALIGN_CENTER
                                    : Element.ALIGN_RIGHT).ToList(),
                        fontSize: tableFont);
                    break;

                case TextSection text:
                    builder.AddSectionTitle(text.Title, level);
                    foreach (var paragraph in text.Paragraphs)
                        builder.AddParagraph(paragraph, compact ? 9.5f : 11,
                            spaceAfter: compact ? 2 : 4);
                    break;

                case SignatureSection signature:
                    builder.AddSignatureStampBoxes(
                        signature.SignatureLabel, signature.StampLabel);
                    break;

                case ImageSection image:
                    if (image.KeepWithNext)
                    {
                        builder.AddTitledImageKeepTogether(
                            image.Title, level, image.PngBytes, image.Caption,
                            image.EmptyText,
                            (float)(image.MaxHeightPt ?? 320),
                            titleFontSize: (float?)image.TitleFontSizePt);
                    }
                    else
                    {
                        builder.AddSectionTitle(image.Title, level,
                            (float?)image.TitleFontSizePt);
                        builder.AddImageBytes(image.PngBytes, image.Caption,
                            image.EmptyText, (float)(image.MaxHeightPt ?? 320));
                    }
                    break;

                case GroupSection group when group.Columns > 1
                    && group.Children.All(c => c is ImageSection):
                    builder.AddGroupTitle(group.Title, group.Subtitle);
                    builder.AddPhotoGrid(
                        group.Children.OfType<ImageSection>()
                            .Select(i => (i.Title, i.PngBytes, i.EmptyText,
                                (float)(i.MaxHeightPt ?? 150),
                                (float)(i.TitleFontSizePt ?? 9))).ToList(),
                        group.Columns);
                    break;

                case GroupSection group:
                    // عنوان مجموعة مرتبط بما يليه وأول أبنائه صورة:
                    // كتلة واحدة حتى لا يتيتم العنوان أسفل الصفحة.
                    if (group.KeepWithNext
                        && group.Children.FirstOrDefault() is ImageSection firstImage)
                    {
                        builder.AddTitledImageKeepTogether(
                            firstImage.Title, level + 1, firstImage.PngBytes,
                            firstImage.Caption, firstImage.EmptyText,
                            (float)(firstImage.MaxHeightPt ?? 320),
                            titleFontSize: (float?)firstImage.TitleFontSizePt,
                            groupTitle: group.Title,
                            groupSubtitle: group.Subtitle);
                        foreach (var child in group.Children.Skip(1))
                            ComposeSection(builder, child, level + 1, compact);
                    }
                    else if (group.KeepWithNext
                             && group.Children.FirstOrDefault() is GroupSection firstGroup
                             && firstGroup.Children.FirstOrDefault() is ImageSection nestedImage)
                    {
                        // مجموعة صور داخلها مجموعات مراحل: العنوانان
                        // وأول صورة كتلة واحدة لا تنكسر عبر الصفحات.
                        builder.AddTitledImageKeepTogether(
                            nestedImage.Title, level + 2, nestedImage.PngBytes,
                            nestedImage.Caption, nestedImage.EmptyText,
                            (float)(nestedImage.MaxHeightPt ?? 320),
                            titleFontSize: (float?)nestedImage.TitleFontSizePt,
                            groupTitle: firstGroup.Title,
                            groupSubtitle: firstGroup.Subtitle,
                            outerGroupTitle: group.Title,
                            outerGroupSubtitle: group.Subtitle);
                        foreach (var child in firstGroup.Children.Skip(1))
                            ComposeSection(builder, child, level + 2, compact);
                        foreach (var child in group.Children.Skip(1))
                            ComposeSection(builder, child, level + 1, compact);
                    }
                    else
                    {
                        builder.AddGroupTitle(group.Title, group.Subtitle);
                        foreach (var child in group.Children)
                            ComposeSection(builder, child, level + 1, compact);
                    }
                    break;
            }
        }

        private static ITextPdfRow ToPdfRow(TableSection table, ReportRow row)
        {
            if (row.Kind == ReportRowKind.Note)
            {
                return new ITextPdfRow(row.Cells.FirstOrDefault()?.FormatForDisplay() ?? string.Empty)
                {
                    SpanAll = true,
                    Italic = true
                };
            }

            var cells = new List<string>();
            for (var c = 0; c < table.Columns.Count; c++)
            {
                var column = table.Columns[c];
                var value = c < row.Cells.Count ? row.Cells[c] : ReportValue.Empty;
                cells.Add(value.Kind == ReportValueKind.Empty
                    && column.IsSummable
                    && row.Kind is ReportRowKind.Total or ReportRowKind.Subtotal
                    ? ReportValue.FromMoney(table.SumDataRows(c)).FormatForDisplay()
                    : value.FormatForDisplay());
            }

            if (row.Kind == ReportRowKind.Reconciliation)
            {
                // نص التسوية الطويل سطر مستقل بعرض الجدول كله، لا خلية
                // ضيقة ملفوفة متداخلة؛ كل الخلايا غير الفارغة محفوظة.
                return new ITextPdfRow(string.Join(" — ",
                    cells.Where(c => !string.IsNullOrWhiteSpace(c))))
                {
                    SpanAll = true,
                    Bold = false,
                    FillHex = ReportTheme.ReconFillHex,
                    TextColorHex = "#1C2733"
                };
            }

            return new ITextPdfRow(cells.ToArray())
            {
                // الإجمالي يتميز بالخلفية لا ببولد أسود ثقيل.
                Bold = row.Kind == ReportRowKind.Subtotal,
                FillHex = row.Kind switch
                {
                    ReportRowKind.Subtotal => ReportTheme.SubtotalFillHex,
                    ReportRowKind.Total => ReportTheme.TotalFillHex,
                    ReportRowKind.Reconciliation => ReportTheme.ReconFillHex,
                    _ => null
                }
            };
        }
    }
}
