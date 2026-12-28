// SiteWordReportWriter.cs
// كاتب Word (docx) لمستند تقرير الموقع: المدخل وكتابة المستند والأقسام. الجداول والصور في SiteWordReportWriter.Tables.cs وأبعاد الصور في SiteWordReportWriter.Images.cs — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    using System.Globalization;
    using DocumentFormat.OpenXml;
    using DocumentFormat.OpenXml.Packaging;
    using DocumentFormat.OpenXml.Wordprocessing;

    /// <summary>
    /// كاتب Word (docx) لمستند التقرير نفسه: جداول حقيقية وصور مضمّنة وRTL،
    /// بمكتبة DocumentFormat.OpenXml المجانية (MIT) الموجودة أصلًا في المشروع.
    /// لم يُستخدم OpenXmlWordService هنا لأن واجهته فقرات فقط ومسار ملف لا
    /// Stream — فلا جداول ولا تسجيل في ExportService؛ هذا الكاتب يتبع عقد
    /// IReportWriter فيُسجَّل في ExportService لتقرير العميل.
    /// </summary>
    public sealed partial class SiteWordReportWriter : IReportWriter
    {
        public ExportFormat Format => ExportFormat.Word;
        public string Extension => "docx";
        public string DialogFilter => "مستند Word (*.docx)|*.docx";
        public string DisplayName => "Word";

        private const string FontName = "Tahoma";
        private uint _nextDrawingId = 1;

        public void Write(ReportDocument document, Stream stream)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.ThrowIfInvalid();

            // OpenXml يشترط مجرى قابلًا للقراءة، وExportService يمرر مجرى
            // كتابة فقط — نبني في ذاكرة ثم ننسخ حتى يعمل أي مجرى إخراج.
            using var buffer = new MemoryStream();
            using (var word = WordprocessingDocument.Create(buffer, WordprocessingDocumentType.Document))
            {
                WriteDocument(word, document);
            }
            buffer.Position = 0;
            buffer.CopyTo(stream);
        }

        private void WriteDocument(WordprocessingDocument word, ReportDocument document)
        {
            var mainPart = word.AddMainDocumentPart();
            var body = new Body();
            mainPart.Document = new Document(body);

            WriteHeader(body, document.Header);
            foreach (var section in document.Sections)
                WriteSection(body, mainPart, section, level: 1);

            if (!string.IsNullOrWhiteSpace(document.FooterText))
                body.AppendChild(Paragraph(document.FooterText, size: 9, centered: true, muted: true));

            // A4 بهوامش 2سم واتجاه RTL للمستند كله (نفس إعداد OpenXmlWordService).
            body.AppendChild(new SectionProperties(
                new PageSize { Width = 11906, Height = 16838 },
                new PageMargin
                {
                    Top = 1134,
                    Bottom = 1134,
                    Left = 1134,
                    Right = 1134,
                    Header = 567,
                    Footer = 567,
                    Gutter = 0
                },
                new BiDi()));

            mainPart.Document.Save();
        }

        private static void WriteHeader(Body body, ReportHeader header)
        {
            if (!string.IsNullOrWhiteSpace(header.OfficeName))
                body.AppendChild(Paragraph(header.OfficeName, size: 15, bold: true));
            // سطر التواصل والفترة كما في باقي الصيغ إن توفرا؛
            // حارس التكرار لأن باني تقرير الموقع يضع سطر عنوان/
            // هاتف المكتب داخل AppliedFilters أصلًا.
            if (header.OfficeContactLine != null
                && !header.AppliedFilters.Contains(header.OfficeContactLine))
                body.AppendChild(Paragraph(header.OfficeContactLine, size: 10.5, muted: true));
            body.AppendChild(Paragraph(header.Title, size: 14, bold: true));
            if (!string.IsNullOrWhiteSpace(header.EntityName))
            {
                var entity = string.IsNullOrWhiteSpace(header.EntityCode)
                    ? header.EntityName
                    : $"{header.EntityName} ({header.EntityCode})";
                body.AppendChild(Paragraph($"المشروع: {entity}", size: 11.5));
            }
            if (!string.IsNullOrWhiteSpace(header.PeriodText)
                && !header.AppliedFilters.Contains("الفترة: " + header.PeriodText))
                body.AppendChild(Paragraph($"الفترة: {header.PeriodText}", size: 10.5, muted: true));
            body.AppendChild(Paragraph(
                $"تاريخ الإصدار: {header.IssuedAt.ToString(ReportTheme.DateTimeFormat, CultureInfo.InvariantCulture)}",
                size: 10.5, muted: true));
            foreach (var filter in header.AppliedFilters.Where(f => !string.IsNullOrWhiteSpace(f)))
                body.AppendChild(Paragraph(filter, size: 10, muted: true));
            body.AppendChild(Paragraph(string.Empty, size: 6));
        }

        private void WriteSection(Body body, MainDocumentPart mainPart, ReportSection section, int level)
        {
            if (section.PageBreakBefore)
            {
                var breakParagraph = new Paragraph();
                breakParagraph.AppendChild(new Run(new Break { Type = BreakValues.Page }));
                body.AppendChild(breakParagraph);
            }
            switch (section)
            {
                case SummarySection summary:
                    body.AppendChild(Heading(summary.Title, level));
                    body.AppendChild(BuildTable(
                        new[] { "البند", "القيمة" },
                        summary.Metrics.Select(m => new[]
                        {
                            m.Label,
                            m.Value.FormatForDisplay()
                        }).ToList(),
                        boldRows: summary.Metrics
                            .Select(m => m.Emphasis == SummaryEmphasis.Total).ToList()));
                    break;

                case TableSection table:
                    body.AppendChild(Heading(table.Title, level));
                    if (table.Rows.Count == 0)
                    {
                        body.AppendChild(Paragraph(table.EmptyText, size: 11, centered: true, muted: true));
                        break;
                    }
                    var rows = new List<string[]>();
                    var bold = new List<bool>();
                    foreach (var row in table.Rows)
                    {
                        if (row.Kind == ReportRowKind.Note)
                        {
                            rows.Add(new[] { row.Cells.FirstOrDefault()?.FormatForDisplay() ?? string.Empty });
                            bold.Add(false);
                            continue;
                        }
                        var cells = new string[table.Columns.Count];
                        for (var c = 0; c < table.Columns.Count; c++)
                        {
                            var column = table.Columns[c];
                            var value = c < row.Cells.Count ? row.Cells[c] : ReportValue.Empty;
                            cells[c] = value.Kind == ReportValueKind.Empty
                                       && column.IsSummable
                                       && row.Kind is ReportRowKind.Total or ReportRowKind.Subtotal
                                ? FormatSum(column, table.SumDataRows(c))
                                : value.FormatForDisplay();
                        }
                        rows.Add(cells);
                        bold.Add(row.Kind == ReportRowKind.Subtotal);
                    }
                    body.AppendChild(BuildTable(
                        table.Columns.Select(c => c.DisplayTitle).ToArray(), rows, bold));
                    break;

                case TextSection text:
                    body.AppendChild(Heading(text.Title, level));
                    foreach (var paragraph in text.Paragraphs)
                        body.AppendChild(Paragraph(paragraph, size: 11));
                    break;

                case SignatureSection signature:
                    body.AppendChild(BuildSignatureTable(signature));
                    break;

                case ImageSection image:
                    // عنوان Word كان 12، فيصغر درجتين إلى 10
                    // (قيمة PDF الأساسية 9 بعد أن كانت 11).
                    body.AppendChild(Heading(image.Title, level, image.KeepWithNext,
                        image.TitleFontSizePt.HasValue
                            ? image.TitleFontSizePt.Value + 1 : null));
                    if (image.HasImage && TryAppendImage(body, mainPart, image.PngBytes!,
                            image.MaxHeightPt))
                    {
                        if (!string.IsNullOrWhiteSpace(image.Caption))
                            body.AppendChild(Paragraph(image.Caption!, size: 9, centered: true, muted: true));
                    }
                    else
                    {
                        body.AppendChild(Paragraph(image.EmptyText, size: 11, centered: true, muted: true));
                    }
                    break;

                case GroupSection group when group.Columns > 1
                    && group.Children.All(c => c is ImageSection):
                    body.AppendChild(Heading(group.Title, level, group.KeepWithNext));
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                        body.AppendChild(Paragraph(group.Subtitle!, size: 11, muted: true,
                            keepNext: group.KeepWithNext));
                    body.AppendChild(BuildPhotoGridTable(mainPart, group));
                    break;

                case GroupSection group:
                    body.AppendChild(Heading(group.Title, level, group.KeepWithNext));
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                        body.AppendChild(Paragraph(group.Subtitle!, size: 11, muted: true,
                            keepNext: group.KeepWithNext));
                    foreach (var child in group.Children)
                        WriteSection(body, mainPart, child, level + 1);
                    break;
            }
        }

        private static string FormatSum(ReportColumn column, decimal sum) => column.Kind switch
        {
            ReportValueKind.Money => ReportValue.FromMoney(sum).FormatForDisplay(),
            ReportValueKind.Percent => ReportValue.FromPercent(sum).FormatForDisplay(),
            ReportValueKind.Quantity => ReportValue.FromQuantity(sum).FormatForDisplay(),
            _ => ReportValue.FromNumber(sum).FormatForDisplay()
        };
    }
}
