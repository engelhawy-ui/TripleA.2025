using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// مُخرِج HTML الموحد: قالب واحد RTL عربي بهوية كحلية، CSS طباعة A4
    /// برأس جدول مكرر وألوان مطبوعة، وescaping كامل لكل حقل.
    /// </summary>
    public sealed class HtmlReportWriter : IReportWriter
    {
        public ExportFormat Format => ExportFormat.Html;
        public string Extension => "html";
        public string DialogFilter => "ملف ويب HTML (*.html)|*.html";
        public string DisplayName => "HTML";

        private readonly bool _grayscale;

        /// <param name="grayscale">تدرج رمادي عبر CSS ‏filter على body
        /// (طباعة أبيض وأسود) مع إبقاء print-color-adjust كما هو.</param>
        public HtmlReportWriter(bool grayscale = false)
            => _grayscale = grayscale;

        public void Write(ReportDocument document, Stream stream)
        {
            document.ThrowIfInvalid();
            var html = BuildHtml(document);
            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(html)).ToArray();
            stream.Write(bytes, 0, bytes.Length);
        }

        public string BuildHtml(ReportDocument document)
        {
            document.ThrowIfInvalid();
            var h = document.Header;
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"ar\" dir=\"rtl\">");
            sb.AppendLine("<head><meta charset=\"utf-8\">");
            sb.AppendLine($"<title>{Esc(h.Title)}</title>");
            sb.AppendLine("<style>");
            sb.AppendLine($@"
* {{ box-sizing: border-box; }}
body {{ font-family: {ReportTheme.FontFamilyCss}; margin: 24px; color: #1c2733; background: #fff; direction: rtl; text-align: right; line-height: 1.7; }}
{(_grayscale ? "body { filter: grayscale(1); }" : string.Empty)}
header .office {{ text-align: right; font-size: 19px; font-weight: bold; color: {ReportTheme.NavyHex}; }}
header h1 {{ text-align: right; font-size: 17px; margin: 4px 0; color: {ReportTheme.NavyHex}; }}
.meta {{ color: {ReportTheme.MutedTextHex}; font-size: 13px; margin: 2px 0; text-align: right; }}
.logo {{ max-height: 64px; float: right; }}
h2.section {{ font-size: 15px; text-align: right; color: #fff; background: {ReportTheme.NavyLightHex}; padding: 6px 10px; border-radius: 4px; margin: 22px 0 8px; }}
h3.group {{ font-size: 14px; text-align: right; color: {ReportTheme.NavyHex}; background: {ReportTheme.GroupFillHex}; padding: 6px 10px; border-radius: 4px; margin: 16px 0 6px; }}
.subtitle {{ text-align: right; color: {ReportTheme.MutedTextHex}; font-size: 13px; margin: 2px 0 6px; }}
table {{ width: 100%; border-collapse: collapse; margin: 6px 0 14px; font-size: 13px; }}
th {{ background: {ReportTheme.NavyHex}; color: {ReportTheme.HeaderTextHex}; padding: 7px 8px; border: 1px solid {ReportTheme.BorderHex}; text-align: center; }}
td {{ padding: 6px 8px; border: 1px solid {ReportTheme.BorderHex}; vertical-align: middle; overflow-wrap: anywhere; text-align: right; font-weight: normal; }}
tr.alt td {{ background: {ReportTheme.AltRowHex}; }}
tr.subtotal td {{ background: {ReportTheme.SubtotalFillHex}; font-weight: bold; }}
tr.total td {{ background: {ReportTheme.TotalFillHex}; font-weight: normal; }}
tr.recon td {{ background: {ReportTheme.ReconFillHex}; font-weight: normal; }}
tr.note td {{ color: {ReportTheme.MutedTextHex}; font-style: italic; }}
td.center, th.center {{ text-align: center; }}
td.left {{ text-align: right; }}
td.num {{ direction: ltr; unicode-bidi: embed; text-align: center; }}
.summary td.value {{ font-weight: normal; width: 30%; text-align: center; }}
.summary tr.total td {{ font-weight: normal; }}
.summary td.income {{ color: {ReportTheme.IncomeHex}; }}
.summary td.expense {{ color: {ReportTheme.ExpenseHex}; }}
.summary tr.total td {{ background: {ReportTheme.TotalFillHex}; }}
p.body {{ text-align: right; line-height: 1.8; margin: 4px 0; }}
.empty {{ text-align: right; color: {ReportTheme.MutedTextHex}; font-style: italic; }}
figure.chart {{ margin: 6px 0 14px; text-align: center; }}
figure.chart img {{ max-width: 100%; height: auto; }}
figure.chart figcaption {{ color: {ReportTheme.MutedTextHex}; font-size: 12px; margin-top: 4px; }}
.page-break {{ break-before: page; page-break-before: always; }}
.photo-grid {{ display: grid; gap: 10px; margin: 6px 0 14px; }}
.photo-grid figure {{ margin: 0; text-align: center; break-inside: avoid; }}
.photo-grid img {{ max-width: 100%; height: auto; }}
.photo-grid figcaption {{ color: {ReportTheme.NavyHex}; font-size: 12px; font-weight: bold; margin-bottom: 3px; }}
.signature-stamp {{ display: grid; grid-template-columns: 1fr 1fr; gap: 14px; margin: 18px 0 8px; }}
.signature-stamp div {{ border: 1px solid {ReportTheme.BorderHex}; min-height: 88px; padding: 10px; color: {ReportTheme.NavyHex}; font-weight: bold; }}
footer {{ margin-top: 28px; color: {ReportTheme.MutedTextHex}; font-size: 12px; text-align: center; }}
@page {{ size: A4; margin: 14mm 10mm 16mm;
  @bottom-center {{ content: ""{ReportTheme.FooterText} — صفحة "" counter(page) "" من "" counter(pages); font-size: 11px; color: {ReportTheme.MutedTextHex}; }} }}
@media print {{
  body {{ margin: 0; }}
  * {{ -webkit-print-color-adjust: exact; print-color-adjust: exact; }}
  thead {{ display: table-header-group; }}
  tr {{ break-inside: avoid; }}
  h2.section, h3.group {{ break-after: avoid; }}
  figure.chart {{ break-inside: avoid; }}
}}");
            sb.AppendLine("</style></head><body>");

            sb.AppendLine("<header>");
            if (!string.IsNullOrWhiteSpace(h.LogoPath) && File.Exists(h.LogoPath))
            {
                try
                {
                    var info = new FileInfo(h.LogoPath);
                    if (info.Length <= 2 * 1024 * 1024)
                    {
                        var ext = Path.GetExtension(h.LogoPath).ToLowerInvariant();
                        var mime = ext switch
                        {
                            ".png" => "image/png",
                            ".gif" => "image/gif",
                            ".bmp" => "image/bmp",
                            ".webp" => "image/webp",
                            _ => "image/jpeg"
                        };
                        var data = Convert.ToBase64String(File.ReadAllBytes(h.LogoPath));
                        sb.AppendLine($"<img class=\"logo\" alt=\"\" src=\"data:{mime};base64,{data}\">");
                    }
                }
                catch { /* شعار تالف لا يمنع التصدير */ }
            }
            if (!string.IsNullOrWhiteSpace(h.OfficeName))
                sb.AppendLine($"<div class=\"office\">{Esc(h.OfficeName)}</div>");
            if (h.OfficeContactLine != null)
                sb.AppendLine($"<p class=\"meta\">{Esc(h.OfficeContactLine)}</p>");
            sb.AppendLine($"<h1>{Esc(h.Title)}</h1>");
            if (!string.IsNullOrWhiteSpace(h.EntityName))
                sb.AppendLine($"<p class=\"meta\">الجهة: {Esc(h.EntityName)}" +
                    (string.IsNullOrWhiteSpace(h.EntityCode) ? "" : $" ({Esc(h.EntityCode)})") + "</p>");
            if (!string.IsNullOrWhiteSpace(h.PeriodText))
                sb.AppendLine($"<p class=\"meta\">الفترة: {Esc(h.PeriodText)}</p>");
            foreach (var filter in h.AppliedFilters.Where(f => !string.IsNullOrWhiteSpace(f)))
                sb.AppendLine($"<p class=\"meta\">{Esc(filter)}</p>");
            sb.AppendLine($"<p class=\"meta\">تاريخ الإصدار: {Esc(h.IssuedAt.ToString(ReportTheme.DateTimeFormat))}" +
                (string.IsNullOrWhiteSpace(h.UserName) ? "" : $" — المستخدم: {Esc(h.UserName)}") + "</p>");
            sb.AppendLine("</header>");

            foreach (var section in document.Sections)
                WriteSection(sb, section, level: 2);

            sb.AppendLine($"<footer>{Esc(document.FooterText)}</footer>");
            sb.AppendLine("</body></html>");
            return sb.ToString();
        }

        private static string SniffMime(byte[] bytes)
        {
            if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50) return "image/png";
            if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8) return "image/jpeg";
            if (bytes.Length >= 3 && bytes[0] == 0x47 && bytes[1] == 0x49) return "image/gif";
            if (bytes.Length >= 2 && bytes[0] == 0x42 && bytes[1] == 0x4D) return "image/bmp";
            return "image/png";
        }

        private void WriteSection(StringBuilder sb, ReportSection section, int level)
        {
            if (section.PageBreakBefore)
                sb.AppendLine("<div class=\"page-break\"></div>");
            switch (section)
            {
                case SummarySection summary:
                    WriteTitle(sb, summary.Title, level);
                    sb.AppendLine("<table class=\"summary\"><tbody>");
                    foreach (var metric in summary.Metrics)
                    {
                        var cls = metric.Emphasis switch
                        {
                            SummaryEmphasis.Income => "value income",
                            SummaryEmphasis.Expense => "value expense",
                            _ => "value"
                        };
                        var rowCls = metric.Emphasis == SummaryEmphasis.Total ? " class=\"total\"" : "";
                        var valueCls = metric.Value.Kind == ReportValueKind.Text ? cls : cls + " num";
                        sb.AppendLine($"<tr{rowCls}><td>{Esc(metric.Label)}</td>" +
                            $"<td class=\"{valueCls}\">{Esc(metric.Value.FormatForDisplay())}</td></tr>");
                    }
                    sb.AppendLine("</tbody></table>");
                    break;

                case TableSection table:
                    WriteTitle(sb, table.Title, level);
                    // الفراغ = لا صفوف أصلًا (كالطباعة وWord): جدول فيه
                    // رصيد افتتاحي/تسوية/إجمالي بلا حركات يُرسم كاملًا،
                    // لا يُستبدل بنص «لا توجد بيانات» فيختفي الرصيد.
                    if (table.Rows.Count == 0)
                    {
                        sb.AppendLine($"<p class=\"empty\">{Esc(table.EmptyText)}</p>");
                        break;
                    }
                    sb.AppendLine("<table><thead><tr>");
                    foreach (var column in table.Columns)
                        sb.AppendLine($"<th class=\"{AlignClass(column)}\">{Esc(column.DisplayTitle)}</th>");
                    sb.AppendLine("</tr></thead><tbody>");
                    var alt = false;
                    foreach (var row in table.Rows)
                    {
                        if (row.Kind == ReportRowKind.Note)
                        {
                            sb.AppendLine($"<tr class=\"note\"><td colspan=\"{table.Columns.Count}\">" +
                                $"{Esc(row.Cells.FirstOrDefault()?.FormatForDisplay() ?? string.Empty)}</td></tr>");
                            continue;
                        }
                        var rowCls = row.Kind switch
                        {
                            ReportRowKind.Subtotal => "subtotal",
                            ReportRowKind.Total => "total",
                            ReportRowKind.Reconciliation => "recon",
                            _ => alt ? "alt" : ""
                        };
                        if (row.Kind == ReportRowKind.Data) alt = !alt;
                        sb.AppendLine($"<tr class=\"{rowCls}\">");
                        for (var c = 0; c < table.Columns.Count; c++)
                        {
                            var column = table.Columns[c];
                            var value = c < row.Cells.Count ? row.Cells[c] : ReportValue.Empty;
                            var display = value.Kind == ReportValueKind.Empty
                                && column.IsSummable
                                && row.Kind is ReportRowKind.Total or ReportRowKind.Subtotal
                                ? new ReportValueDisplay(table.SumDataRows(c), column.Kind).Text
                                : value.FormatForDisplay();
                            var cls = AlignClass(column) + (value.IsNumeric || column.IsSummable ? " num" : "");
                            sb.AppendLine($"<td class=\"{cls.Trim()}\">{Esc(display)}</td>");
                        }
                        sb.AppendLine("</tr>");
                    }
                    sb.AppendLine("</tbody></table>");
                    break;

                case TextSection text:
                    WriteTitle(sb, text.Title, level);
                    foreach (var paragraph in text.Paragraphs)
                        sb.AppendLine($"<p class=\"body\">{Esc(paragraph)}</p>");
                    break;

                case SignatureSection signature:
                    sb.AppendLine("<div class=\"signature-stamp\">");
                    sb.AppendLine($"<div>{Esc(signature.SignatureLabel)}</div>");
                    sb.AppendLine($"<div>{Esc(signature.StampLabel)}</div>");
                    sb.AppendLine("</div>");
                    break;

                case ImageSection image:
                    WriteTitle(sb, image.Title, level, image.TitleFontSizePt);
                    if (image.HasImage)
                    {
                        var data = Convert.ToBase64String(image.PngBytes!);
                        var imgStyle = image.MaxHeightPt.HasValue
                            ? $" style=\"max-height:{image.MaxHeightPt.Value:0}pt;width:auto\""
                            : string.Empty;
                        sb.AppendLine("<figure class=\"chart\">" +
                            $"<img alt=\"{Esc(image.Title)}\"{imgStyle} src=\"data:{SniffMime(image.PngBytes)};base64,{data}\">");
                        if (!string.IsNullOrWhiteSpace(image.Caption))
                            sb.AppendLine($"<figcaption>{Esc(image.Caption)}</figcaption>");
                        sb.AppendLine("</figure>");
                    }
                    else
                    {
                        sb.AppendLine($"<p class=\"empty\">{Esc(image.EmptyText)}</p>");
                    }
                    break;

                case GroupSection group when group.Columns > 1
                    && group.Children.All(c => c is ImageSection):
                    sb.AppendLine($"<h3 class=\"group\">{Esc(group.Title)}</h3>");
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                        sb.AppendLine($"<p class=\"subtitle\">{Esc(group.Subtitle)}</p>");
                    sb.AppendLine($"<div class=\"photo-grid\" style=\"grid-template-columns:repeat({Math.Clamp(group.Columns, 1, 3)},1fr)\">");
                    foreach (var image in group.Children.OfType<ImageSection>())
                    {
                        sb.AppendLine("<figure>");
                        sb.AppendLine($"<figcaption>{Esc(image.Title)}</figcaption>");
                        if (image.HasImage)
                        {
                            var data = Convert.ToBase64String(image.PngBytes!);
                            var style = image.MaxHeightPt.HasValue
                                ? $" style=\"max-height:{image.MaxHeightPt.Value:0}pt;width:auto\""
                                : string.Empty;
                            sb.AppendLine($"<img alt=\"{Esc(image.Title)}\"{style} src=\"data:{SniffMime(image.PngBytes)};base64,{data}\">");
                        }
                        else
                            sb.AppendLine($"<p class=\"empty\">{Esc(image.EmptyText)}</p>");
                        sb.AppendLine("</figure>");
                    }
                    sb.AppendLine("</div>");
                    break;

                case GroupSection group:
                    sb.AppendLine($"<h3 class=\"group\">{Esc(group.Title)}</h3>");
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                        sb.AppendLine($"<p class=\"subtitle\">{Esc(group.Subtitle)}</p>");
                    foreach (var child in group.Children)
                        WriteSection(sb, child, level + 1);
                    break;
            }
        }

        private readonly struct ReportValueDisplay
        {
            public string Text { get; }
            public ReportValueDisplay(decimal value, ReportValueKind kind)
            {
                Text = kind switch
                {
                    ReportValueKind.Money => ReportValue.FromMoney(value).FormatForDisplay(),
                    ReportValueKind.Quantity => ReportValue.FromQuantity(value).FormatForDisplay(),
                    ReportValueKind.Percent => ReportValue.FromPercent(value).FormatForDisplay(),
                    _ => ReportValue.FromNumber(value).FormatForDisplay()
                };
            }
        }

        private static void WriteTitle(StringBuilder sb, string title, int level,
            double? fontSizePt = null)
        {
            if (string.IsNullOrWhiteSpace(title)) return;
            var tag = level <= 2 ? "h2" : "h3";
            var cls = level <= 2 ? "section" : "group";
            var style = fontSizePt.HasValue
                ? $" style=\"font-size:{fontSizePt.Value * 96.0 / 72.0:0}px;margin:4px 0 2px;padding:3px 8px\""
                : string.Empty;
            sb.AppendLine($"<{tag} class=\"{cls}\"{style}>{Esc(title)}</{tag}>");
        }

        private static string AlignClass(ReportColumn column) =>
            column.Kind == ReportValueKind.Text
                ? ""
                : column.Alignment == ReportAlignment.Center ? "center" : "";

        private static string Esc(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
    }
}
