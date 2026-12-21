using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// مُخرِج CSV خام إضافي (لا صيغة وحيدة أبدًا): BOM لفتح العربية في Excel،
    /// معادلة حقن الصيغ، ثقافة ثابتة للأرقام، وescaping قياسي.
    /// </summary>
    public sealed class CsvReportWriter : IReportWriter
    {
        public ExportFormat Format => ExportFormat.Csv;
        public string Extension => "csv";
        public string DialogFilter => "ملف CSV (*.csv)|*.csv";
        public string DisplayName => "CSV";

        public void Write(ReportDocument document, Stream stream)
        {
            document.ThrowIfInvalid();
            var sb = new StringBuilder();
            var h = document.Header;

            Row(sb, h.Title);
            if (h.OfficeContactLine != null)
                Row(sb, h.OfficeContactLine);
            if (!string.IsNullOrWhiteSpace(h.EntityName))
                Row(sb, "الجهة", h.EntityName + (string.IsNullOrWhiteSpace(h.EntityCode) ? "" : $" ({h.EntityCode})"));
            if (!string.IsNullOrWhiteSpace(h.PeriodText))
                Row(sb, "الفترة", h.PeriodText);
            foreach (var filter in h.AppliedFilters.Where(f => !string.IsNullOrWhiteSpace(f)))
                Row(sb, filter);
            Row(sb, "تاريخ الإصدار", h.IssuedAt.ToString(ReportTheme.DateTimeFormat));
            sb.AppendLine();

            foreach (var section in document.Sections.Where(s => s.IncludeInExcel))
                WriteSection(sb, section);

            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(sb.ToString())).ToArray();
            stream.Write(bytes, 0, bytes.Length);
        }

        private void WriteSection(StringBuilder sb, ReportSection section)
        {
            switch (section)
            {
                case SummarySection summary:
                    if (!string.IsNullOrWhiteSpace(summary.Title)) Row(sb, summary.Title);
                    foreach (var metric in summary.Metrics)
                        Row(sb, metric.Label, metric.Value.FormatRaw());
                    sb.AppendLine();
                    break;

                case TableSection table:
                    if (!string.IsNullOrWhiteSpace(table.Title)) Row(sb, table.Title);
                    Row(sb, table.Columns.Select(c => c.DisplayTitle).ToArray());
                    // الفراغ = لا صفوف أصلًا: تسوية/إجمالي بلا حركات
                    // يُكتبان بلا سطر «لا توجد بيانات» المضلّل فوقهما.
                    if (table.Rows.Count == 0)
                    {
                        Row(sb, table.EmptyText);
                    }
                    foreach (var row in table.Rows)
                    {
                        if (row.Kind == ReportRowKind.Note)
                        {
                            Row(sb, row.Cells.FirstOrDefault()?.FormatForDisplay() ?? string.Empty);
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
                                ? table.SumDataRows(c).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                                : value.FormatRaw();
                        }
                        Row(sb, cells);
                    }
                    sb.AppendLine();
                    break;

                case TextSection text:
                    if (!string.IsNullOrWhiteSpace(text.Title)) Row(sb, text.Title);
                    foreach (var paragraph in text.Paragraphs)
                        Row(sb, paragraph);
                    sb.AppendLine();
                    break;

                case SignatureSection signature:
                    Row(sb, signature.SignatureLabel);
                    Row(sb, signature.StampLabel);
                    sb.AppendLine();
                    break;

                case ImageSection image:
                    // CSV لا يحمل صورًا: العنوان وملاحظة الإحالة لجدول البيانات.
                    if (!string.IsNullOrWhiteSpace(image.Title)) Row(sb, image.Title);
                    Row(sb, image.HasImage
                        ? (string.IsNullOrWhiteSpace(image.DataTableNote)
                            ? "رسم بياني — يظهر صورةً في PDF وHTML؛ بياناته في جدول هذا التقرير."
                            : image.DataTableNote)
                        : image.EmptyText);
                    if (!string.IsNullOrWhiteSpace(image.Caption))
                        Row(sb, image.Caption);
                    sb.AppendLine();
                    break;

                case GroupSection group:
                    Row(sb, group.Title);
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                        Row(sb, group.Subtitle);
                    foreach (var child in group.Children.Where(c => c.IncludeInExcel))
                        WriteSection(sb, child);
                    break;
            }
        }

        private static void Row(StringBuilder sb, params string?[] cells)
            => sb.AppendLine(string.Join(",", cells.Select(EscapeCell)));

        /// <summary>
        /// escaping CSV + معادلة حقن الصيغ: خلية نصية تبدأ بـ = + - @ أو Tab/CR
        /// تُسبق بفاصلة عليا حتى لا ينفّذها Excel كصيغة. الاستثناء الوحيد:
        /// رقم سالب كامل (أو نسبة سالبة كاملة) — يقرأه Excel رقمًا لا
        /// صيغة، والفاصلة العليا كانت تحوّله نصًا فيكسر الجمع والفرز.
        /// أي زائد بعد الرقم («-2+3» ونحوه) يبقى محميًا.
        /// </summary>
        public static string EscapeCell(string? cell)
        {
            var value = cell ?? string.Empty;
            if (value.Length > 0 && "=+-@\t\r".Contains(value[0])
                && !IsPlainNegativeNumber(value))
                value = "'" + value;
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
                value = "\"" + value.Replace("\"", "\"\"") + "\"";
            return value;
        }

        /// <summary>
        /// «-1234.56» أو «-12.50%» كاملةً بلا أي حرف زائد: تحليل
        /// صارم بثقافة ثابتة (بلا أسّ ولا مسافات) حتى لا يمرّ
        /// تعبير صيغة متنكّر في صورة رقم.
        /// </summary>
        private static bool IsPlainNegativeNumber(string value)
        {
            if (value.Length < 2 || value[0] != '-')
                return false;
            var number = value.EndsWith("%") ? value[..^1] : value;
            return decimal.TryParse(number,
                NumberStyles.AllowLeadingSign
                | NumberStyles.AllowDecimalPoint
                | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out _);
        }
    }
}
