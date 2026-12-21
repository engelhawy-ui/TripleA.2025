using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// مُخرِج Excel الموحد (ClosedXML): RTL، هوية كحلية واحدة، خلايا مكتوبة
    /// النوع، إجماليات بصيغ SUM حية، تجميد رأس (إن كان قريبًا من أعلى
    /// الورقة) وفلتر وإعداد طباعة A4.
    /// الأقسام بنفس SheetName تتكدس في ورقة واحدة؛ وإلا ورقة لكل قسم.
    /// </summary>
    public sealed class ExcelReportWriter : IReportWriter
    {
        public ExportFormat Format => ExportFormat.Excel;
        public string Extension => "xlsx";
        public string DialogFilter => "ملف Excel (*.xlsx)|*.xlsx";
        public string DisplayName => "Excel";

        private readonly bool _grayscale;

        public ExcelReportWriter(bool grayscale = false) => _grayscale = grayscale;

        private const double MinColumnWidth = 9;
        private const double MaxColumnWidth = 42;

        /// <summary>
        /// أعمق صف رأس جدول يُجمَّد عنده. التجميد في Excel يثبّت كل
        /// الصفوف من الأول حتى صف الرأس، ففي ورقة مكدسة (ترويسة +
        /// ملخص + جدول، كفاتورة الشراء) كان يثبّت 26 صفًا تأكل
        /// أكثر من نصف الشاشة، ويتحرك محتوى الجزء السفلي مع كل
        /// ضغطة سهم لأسفل فيستحيل تحرير الجدول براحة. فوق هذا
        /// العمق لا تجميد أصلًا وتنقّل طبيعي بالأسهم؛ والجداول
        /// المباشرة قرب أعلى الورقة تحتفظ بتجميد رأسها.
        /// </summary>
        private const int MaxFrozenHeaderRow = 12;

        public void Write(ReportDocument document, Stream stream)
        {
            document.ThrowIfInvalid();

            using var workbook = new XLWorkbook();
            var sheets = new Dictionary<string, SheetState>(StringComparer.OrdinalIgnoreCase);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var section in document.Sections.Where(s => s.IncludeInExcel))
                WriteSection(workbook, sheets, usedNames, document, section, inheritedSheet: null);

            if (workbook.Worksheets.Count == 0)
                workbook.Worksheets.Add("تقرير");

            foreach (var state in sheets.Values)
                FinalizeSheet(state);

            if (_grayscale)
                ApplyGrayscale(workbook);

            workbook.SaveAs(stream);
        }

        /// <summary>تحويل كل ألوان الخلايا المستخدمة لتدرج رمادي قبل الحفظ.</summary>
        private static void ApplyGrayscale(XLWorkbook workbook)
        {
            foreach (var sheet in workbook.Worksheets)
            foreach (var cell in sheet.CellsUsed())
            {
                var fill = cell.Style.Fill.BackgroundColor;
                if (fill.ColorType == XLColorType.Color)
                    cell.Style.Fill.BackgroundColor = XLColor.FromHtml(
                        PrintOptions.GrayscaleHex(fill.Color.ToArgb().ToString("X8")[2..].Insert(0, "#")));
                var font = cell.Style.Font.FontColor;
                if (font.ColorType == XLColorType.Color)
                    cell.Style.Font.FontColor = XLColor.FromHtml(
                        PrintOptions.GrayscaleHex(font.Color.ToArgb().ToString("X8")[2..].Insert(0, "#")));
            }
        }

        private sealed class SheetState
        {
            public required IXLWorksheet Sheet { get; init; }
            public int NextRow { get; set; } = 1;
            public bool HeaderWritten { get; set; }
            public bool AutoFilterSet { get; set; }
            public bool FreezeSet { get; set; }
            public bool RepeatHeaderSet { get; set; }
            public bool FooterSet { get; set; }
            public int MaxColumns { get; set; }
            public List<int> HeaderRows { get; } = new();
            public List<(int Row, string FillHex)> TitleRows { get; } = new();
            public List<int> ExtendableRows { get; } = new();
        }

        private SheetState GetSheet(XLWorkbook workbook, Dictionary<string, SheetState> sheets,
            HashSet<string> usedNames, ReportDocument document, string desiredName)
        {
            var key = string.IsNullOrWhiteSpace(desiredName) ? "تقرير" : desiredName.Trim();
            if (sheets.TryGetValue(key, out var existing))
                return existing;

            var sheet = workbook.Worksheets.Add(UniqueSheetName(key, usedNames));
            sheet.RightToLeft = true;
            var state = new SheetState { Sheet = sheet };
            sheets[key] = state;
            WriteDocumentHeader(state, document);
            return state;
        }

        private static string UniqueSheetName(string desired, HashSet<string> used)
        {
            var cleaned = new string(desired.Select(c => "\\/?*[]:".Contains(c) ? '-' : c).ToArray()).Trim();
            if (cleaned.Length == 0) cleaned = "تقرير";
            if (cleaned.Length > 31) cleaned = cleaned[..31].TrimEnd();
            var candidate = cleaned;
            var suffix = 2;
            while (!used.Add(candidate))
            {
                var tail = $" ({suffix++})";
                candidate = cleaned[..Math.Min(cleaned.Length, 31 - tail.Length)] + tail;
            }
            return candidate;
        }

        private void WriteDocumentHeader(SheetState state, ReportDocument document)
        {
            if (state.HeaderWritten) return;
            state.HeaderWritten = true;
            var sheet = state.Sheet;
            var h = document.Header;
            var row = state.NextRow;

            if (!string.IsNullOrWhiteSpace(h.OfficeName))
            {
                var cell = sheet.Cell(row, 1);
                cell.Value = h.OfficeName;
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontSize = 14;
                StyleHeaderLine(cell);
                state.HeaderRows.Add(row);
                sheet.Row(row).Height = 22;
                cell.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.NavyHex);
                cell.Style.Font.FontName = ReportTheme.ExcelFontName;
                row++;
            }

            var title = sheet.Cell(row, 1);
            title.Value = h.Title;
            title.Style.Font.Bold = true;
            title.Style.Font.FontSize = 13;
            StyleHeaderLine(title);
            state.HeaderRows.Add(row);
            sheet.Row(row).Height = 21;
            title.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.NavyHex);
            title.Style.Font.FontName = ReportTheme.ExcelFontName;
            row++;

            var meta = new List<string>();
            if (h.OfficeContactLine != null)
                meta.Add(h.OfficeContactLine);
            if (!string.IsNullOrWhiteSpace(h.EntityName))
                meta.Add("الجهة: " + h.EntityName + (string.IsNullOrWhiteSpace(h.EntityCode) ? "" : $" ({h.EntityCode})"));
            if (!string.IsNullOrWhiteSpace(h.PeriodText))
                meta.Add("الفترة: " + h.PeriodText);
            foreach (var filter in h.AppliedFilters.Where(f => !string.IsNullOrWhiteSpace(f)))
                meta.Add(filter);
            meta.Add("تاريخ الإصدار: " + h.IssuedAt.ToString(ReportTheme.DateTimeFormat));
            if (!string.IsNullOrWhiteSpace(h.UserName))
                meta.Add("المستخدم: " + h.UserName);

            foreach (var line in meta)
            {
                var cell = sheet.Cell(row, 1);
                cell.Value = line;
                cell.Style.Font.FontSize = 10;
                cell.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.MutedTextHex);
                cell.Style.Font.FontName = ReportTheme.ExcelFontName;
                StyleHeaderLine(cell);
                state.HeaderRows.Add(row);
                sheet.Row(row).Height = 17 * Math.Max(1,
                    (int)Math.Ceiling(line.Length / 55.0));
                row++;
            }

            TryAddLogo(sheet, h.LogoPath);
            state.NextRow = row + 1; // سطر فارغ بعد الترويسة
        }

        private static void TryAddLogo(IXLWorksheet sheet, string? logoPath)
        {
            if (string.IsNullOrWhiteSpace(logoPath) || !File.Exists(logoPath))
                return;
            try
            {
                var picture = sheet.AddPicture(logoPath);
                picture.MoveTo(sheet.Cell(1, 6));
                picture.Width = 90;
                picture.Height = 60;
            }
            catch
            {
                // شعار تالف لا يمنع التصدير.
            }
        }

        private void WriteSection(XLWorkbook workbook, Dictionary<string, SheetState> sheets,
            HashSet<string> usedNames, ReportDocument document, ReportSection section, string? inheritedSheet)
        {
            var sheetName = section.SheetName ?? inheritedSheet ?? DefaultSheetName(section);
            var state = GetSheet(workbook, sheets, usedNames, document, sheetName);

            switch (section)
            {
                case SummarySection summary:
                    WriteSummary(state, summary);
                    break;
                case TableSection table:
                    WriteTable(state, table, sectionTitle: table.Title);
                    break;
                case TextSection text:
                    WriteText(state, text);
                    break;
                case SignatureSection signature:
                    WriteText(state, new TextSection
                    {
                        Title = signature.Title,
                        Paragraphs = new List<string>
                        {
                            signature.SignatureLabel,
                            signature.StampLabel
                        }
                    });
                    break;
                case ImageSection image:
                    WriteImageNote(state, image);
                    break;
                case GroupSection group:
                    WriteGroupTitle(state, group);
                    foreach (var child in group.Children.Where(c => c.IncludeInExcel))
                        WriteSection(workbook, sheets, usedNames, document, child, sheetName);
                    break;
            }
        }

        private static string DefaultSheetName(ReportSection section) => section switch
        {
            SummarySection => "ملخص",
            _ => string.IsNullOrWhiteSpace(section.Title) ? "تقرير" : section.Title
        };

        private void WriteSectionTitle(SheetState state, string title, int columns, string fillHex)
        {
            if (string.IsNullOrWhiteSpace(title)) return;
            var sheet = state.Sheet;
            var row = state.NextRow;
            var cell = sheet.Cell(row, 1);
            cell.Value = title;
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontSize = 11.5;
            cell.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.NavyHex);
            cell.Style.Font.FontName = ReportTheme.ExcelFontName;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.WrapText = true;
            sheet.Row(row).Height = 21;
            state.TitleRows.Add((row, fillHex));
            if (columns > 1)
                sheet.Range(row, 1, row, columns).Merge();
            sheet.Range(row, 1, row, Math.Max(1, columns)).Style.Fill.BackgroundColor =
                XLColor.FromHtml(fillHex);
            state.NextRow = row + 1;
        }

        private void WriteSummary(SheetState state, SummarySection summary)
        {
            WriteSectionTitle(state, summary.Title, 2, ReportTheme.GroupFillHex);
            var sheet = state.Sheet;
            foreach (var metric in summary.Metrics)
            {
                var row = state.NextRow++;
                var label = sheet.Cell(row, 1);
                label.Value = metric.Label;
                label.Style.Font.FontName = ReportTheme.ExcelFontName;
                label.Style.Font.FontSize = 11;
                label.Style.Font.Bold = false;
                label.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                label.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                label.Style.Alignment.WrapText = true;
                ApplyBorders(label);

                var value = sheet.Cell(row, 2);
                SetCellValue(value, metric.Value);
                value.Style.Font.FontName = ReportTheme.ExcelFontName;
                value.Style.Font.FontSize = 11;
                // البولد للإجمالي فقط؛ بقية القيم وزن عادي مقروء.
                value.Style.Font.Bold = false;
                value.Style.Alignment.Horizontal = metric.Value.Kind == ReportValueKind.Text
                    ? XLAlignmentHorizontalValues.Right
                    : XLAlignmentHorizontalValues.Center;
                value.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                value.Style.Alignment.WrapText = true;
                ApplyBorders(value);
                var summaryLines = Math.Max(
                    LinesNeeded(metric.Label, 34),
                    LinesNeeded(metric.Value.FormatForDisplay(), 22));
                sheet.Row(row).Height = Math.Clamp(6 + summaryLines * 15, 20, 64);
                value.Style.Font.FontColor = XLColor.FromHtml(metric.Emphasis switch
                {
                    SummaryEmphasis.Income => ReportTheme.IncomeHex,
                    SummaryEmphasis.Expense => ReportTheme.ExpenseHex,
                    _ => ReportTheme.NavyHex
                });
                if (metric.Emphasis == SummaryEmphasis.Total)
                    sheet.Range(row, 1, row, 2).Style.Fill.BackgroundColor =
                        XLColor.FromHtml(ReportTheme.TotalFillHex);
            }
            var labelWidth = Math.Clamp(
                summary.Metrics.Select(m => m.Label.Length).DefaultIfEmpty(28).Max() + 4, 30, 54);
            sheet.Column(1).Width = Math.Max(sheet.Column(1).Width, labelWidth);
            sheet.Column(2).Width = Math.Max(sheet.Column(2).Width, 22);
            state.MaxColumns = Math.Max(state.MaxColumns, 2);
            state.NextRow++; // فاصل
            FinishSheet(state);
        }

        private void WriteText(SheetState state, TextSection text)
        {
            WriteSectionTitle(state, text.Title, Math.Max(2, state.MaxColumns), ReportTheme.GroupFillHex);
            var sheet = state.Sheet;
            foreach (var paragraph in text.Paragraphs)
            {
                var cell = sheet.Cell(state.NextRow, 1);
                cell.Value = paragraph;
                cell.Style.Font.FontName = ReportTheme.ExcelFontName;
                cell.Style.Font.FontSize = 11;
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Alignment.WrapText = true;
                state.ExtendableRows.Add(state.NextRow);
                sheet.Row(state.NextRow).Height =
                    Math.Clamp(19 + paragraph.Length / 90 * 16, 19, 90);
                state.NextRow++;
            }
            state.NextRow++;
            FinishSheet(state);
        }

        /// <summary>
        /// Excel يحمل جدول بيانات الرسم لا صورته (الرسم صورةً في PDF/HTML):
        /// عنوان القسم وملاحظة إحالة، ويُكدَّس عادةً في ورقة جدوله عبر
        /// SheetName حتى تبقى الملاحظة فوق البيانات نفسها.
        /// </summary>
        private void WriteImageNote(SheetState state, ImageSection image)
        {
            var columns = Math.Max(2, state.MaxColumns);
            WriteSectionTitle(state, image.Title, columns, ReportTheme.GroupFillHex);
            var sheet = state.Sheet;
            var note = image.HasImage
                ? (string.IsNullOrWhiteSpace(image.DataTableNote)
                    ? "رسم بياني — يظهر صورةً في PDF وHTML؛ جدول بياناته في هذا التقرير."
                    : image.DataTableNote)
                : image.EmptyText;
            var cell = sheet.Cell(state.NextRow, 1);
            cell.Value = note;
            cell.Style.Font.Italic = true;
            cell.Style.Font.FontName = ReportTheme.ExcelFontName;
            cell.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.MutedTextHex);
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.WrapText = true;
            state.ExtendableRows.Add(state.NextRow);
            if (columns > 1)
                sheet.Range(state.NextRow, 1, state.NextRow, columns).Merge();
            sheet.Row(state.NextRow).Height = 30;
            state.NextRow++;
            if (!string.IsNullOrWhiteSpace(image.Caption))
            {
                var caption = sheet.Cell(state.NextRow, 1);
                caption.Value = image.Caption;
                caption.Style.Font.FontSize = 10;
                caption.Style.Font.FontName = ReportTheme.ExcelFontName;
                caption.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.MutedTextHex);
                caption.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                caption.Style.Alignment.WrapText = true;
                state.ExtendableRows.Add(state.NextRow);
                if (columns > 1)
                    sheet.Range(state.NextRow, 1, state.NextRow, columns).Merge();
                state.NextRow++;
            }
            FinishSheet(state);
        }

        private void WriteGroupTitle(SheetState state, GroupSection group)
        {
            var columns = Math.Max(2, state.MaxColumns);
            WriteSectionTitle(state, group.Title, columns, ReportTheme.GroupFillHex);
            if (!string.IsNullOrWhiteSpace(group.Subtitle))
            {
                var cell = state.Sheet.Cell(state.NextRow, 1);
                cell.Value = group.Subtitle;
                cell.Style.Font.FontName = ReportTheme.ExcelFontName;
                cell.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.MutedTextHex);
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                cell.Style.Alignment.WrapText = true;
                state.ExtendableRows.Add(state.NextRow);
                if (columns > 1)
                    state.Sheet.Range(state.NextRow, 1, state.NextRow, columns).Merge();
                state.NextRow++;
            }
        }

        private void WriteTable(SheetState state, TableSection table, string sectionTitle)
        {
            var sheet = state.Sheet;
            var colCount = table.Columns.Count;
            state.MaxColumns = Math.Max(state.MaxColumns, colCount);

            // عنوان القسم إن كان مختلفًا عن اسم الورقة أو الورقة مكدسة.
            if (!string.IsNullOrWhiteSpace(sectionTitle))
                WriteSectionTitle(state, sectionTitle, colCount, ReportTheme.GroupFillHex);

            for (var c = 0; c < colCount; c++)
            {
                var column = table.Columns[c];
                // حد أدنى حسب النوع حتى لا ينكسر التاريخ/المبلغ على سطرين.
                var kindMin = column.Kind switch
                {
                    ReportValueKind.Date => 13,
                    ReportValueKind.Money => 15,
                    ReportValueKind.Number or ReportValueKind.Quantity => 12,
                    _ => MinColumnWidth
                };
                var width = Math.Clamp(Math.Max(column.Width, kindMin), MinColumnWidth, MaxColumnWidth);
                if (sheet.Column(c + 1).Width < width)
                    sheet.Column(c + 1).Width = width;
            }

            var headerRow = state.NextRow;
            for (var c = 0; c < colCount; c++)
            {
                var cell = sheet.Cell(headerRow, c + 1);
                cell.Value = table.Columns[c].DisplayTitle;
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontSize = 11;
                cell.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.HeaderTextHex);
                cell.Style.Font.FontName = ReportTheme.ExcelFontName;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml(ReportTheme.NavyHex);
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Alignment.WrapText = true;
                ApplyBorders(cell);
            }
            var headerLines = table.Columns.Select((col, i) =>
                LinesNeeded(col.DisplayTitle, sheet.Column(i + 1).Width)).DefaultIfEmpty(1).Max();
            sheet.Row(headerRow).Height = Math.Clamp(16 + headerLines * 15, 30, 64);
            state.NextRow++;

            if (!state.FreezeSet)
            {
                // يُحسم قرار التجميد عند أول جدول في الورقة: رأس
                // عميق (ملخص مكدس فوق الجدول) لا يُجمَّد أبدًا —
                // انظر MaxFrozenHeaderRow.
                if (headerRow <= MaxFrozenHeaderRow)
                    sheet.SheetView.FreezeRows(headerRow);
                state.FreezeSet = true;
            }

            var dataRowNumbers = new List<int>();
            var alt = false;
            foreach (var row in table.Rows)
            {
                var excelRow = state.NextRow++;
                if (row.Kind == ReportRowKind.Note)
                {
                    var cell = sheet.Cell(excelRow, 1);
                    cell.Value = row.Cells.FirstOrDefault()?.FormatForDisplay() ?? string.Empty;
                    cell.Style.Font.Italic = true;
                    cell.Style.Font.FontName = ReportTheme.ExcelFontName;
                    cell.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.MutedTextHex);
                    cell.Style.Font.FontSize = 10.5;
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    cell.Style.Alignment.WrapText = true;
                    sheet.Row(excelRow).Height = 20;
                    if (colCount > 1)
                        sheet.Range(excelRow, 1, excelRow, colCount).Merge();
                    continue;
                }

                if (row.Kind == ReportRowKind.Data)
                    dataRowNumbers.Add(excelRow);

                var fill = row.Kind switch
                {
                    ReportRowKind.Subtotal => ReportTheme.SubtotalFillHex,
                    ReportRowKind.Total => ReportTheme.TotalFillHex,
                    ReportRowKind.Reconciliation => ReportTheme.ReconFillHex,
                    _ => alt ? ReportTheme.AltRowHex : null
                };
                if (row.Kind == ReportRowKind.Data)
                    alt = !alt;

                for (var c = 0; c < colCount; c++)
                {
                    var cell = sheet.Cell(excelRow, c + 1);
                    var value = c < row.Cells.Count ? row.Cells[c] : ReportValue.Empty;
                    var column = table.Columns[c];

                    var isAutoTotal = value.Kind == ReportValueKind.Empty
                        && column.IsSummable
                        && row.Kind is ReportRowKind.Total or ReportRowKind.Subtotal
                        && dataRowNumbers.Count > 0;
                    if (isAutoTotal)
                    {
                        var letter = XLHelper.GetColumnLetterFromNumber(c + 1);
                        cell.FormulaA1 = dataRowNumbers.Count == 1
                            ? $"{letter}{dataRowNumbers[0]}"
                            : "SUM(" + string.Join(",", dataRowNumbers.Select(r => $"{letter}{r}")) + ")";
                        cell.Style.NumberFormat.Format = FormatFor(column.Kind);
                    }
                    else
                    {
                        SetCellValue(cell, value);
                    }

                    cell.Style.Font.FontName = ReportTheme.ExcelFontName;
                    cell.Style.Font.FontSize = 11;
                    cell.Style.Font.Bold = row.Kind == ReportRowKind.Subtotal;
                    // نص عربي يبدأ من اليمين دائمًا، ولا محاذاة شمال.
                    cell.Style.Alignment.Horizontal =
                        column.Kind == ReportValueKind.Text
                            ? XLAlignmentHorizontalValues.Right
                            : column.Alignment == ReportAlignment.Center
                                ? XLAlignmentHorizontalValues.Center
                                : XLAlignmentHorizontalValues.Right;
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    cell.Style.Alignment.WrapText = true;
                    if (fill != null)
                        cell.Style.Fill.BackgroundColor = XLColor.FromHtml(fill);
                    ApplyBorders(cell);
                }

                var lines = Enumerable.Range(0, colCount).Select(c =>
                    LinesNeeded(c < row.Cells.Count
                        ? row.Cells[c].FormatForDisplay() : string.Empty,
                        sheet.Column(c + 1).Width)).DefaultIfEmpty(1).Max();
                sheet.Row(excelRow).Height = Math.Clamp(8 + lines * 15, 20, 72);
            }

            // الفراغ = لا صفوف أصلًا: تسوية/إجمالي بلا حركات
            // يُكتبان بلا سطر «لا توجد بيانات» المضلّل تحتهما.
            if (table.Rows.Count == 0)
            {
                var cell = sheet.Cell(state.NextRow, 1);
                cell.Value = table.EmptyText;
                cell.Style.Font.Italic = true;
                cell.Style.Font.FontName = ReportTheme.ExcelFontName;
                cell.Style.Font.FontColor = XLColor.FromHtml(ReportTheme.MutedTextHex);
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                cell.Style.Alignment.WrapText = true;
                if (colCount > 1)
                    sheet.Range(state.NextRow, 1, state.NextRow, colCount).Merge();
                state.NextRow++;
            }
            else if (!state.AutoFilterSet && dataRowNumbers.Count > 0)
            {
                // Excel يسمح بفلتر واحد لكل ورقة: لأول جدول بيانات فيها.
                sheet.Range(headerRow, 1, dataRowNumbers.Max(), colCount).SetAutoFilter();
                state.AutoFilterSet = true;
            }

            state.NextRow++; // فاصل بين الجداول المكدسة
            FinishSheet(state, headerRow);
        }

        private static void StyleHeaderLine(IXLCell cell)
        {
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.WrapText = true;
        }

        private static int LinesNeeded(string? text, double columnWidth)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            var charsPerLine = Math.Max(4, (int)(columnWidth * 0.95));
            return Math.Max(1, (int)Math.Ceiling((double)text.Length / charsPerLine));
        }

        /// <summary>
        /// بعد اكتمال الورقة: دمج سطور الترويسة وعناوين الأقسام والنصوص
        /// على عرضها الكلي حتى لا تُقصّ، وضبط منطقة الطباعة.
        /// </summary>
        private static void FinalizeSheet(SheetState state)
        {
            var sheet = state.Sheet;
            var cols = Math.Max(1, state.MaxColumns);
            if (cols > 1)
            {
                foreach (var row in state.HeaderRows.Concat(state.ExtendableRows).Distinct())
                    MergeRow(sheet, row, cols);
                foreach (var (row, fillHex) in state.TitleRows)
                {
                    MergeRow(sheet, row, cols);
                    sheet.Range(row, 1, row, cols).Style.Fill.BackgroundColor =
                        XLColor.FromHtml(fillHex);
                }
            }
            var lastRow = Math.Max(1, state.NextRow - 1);
            sheet.PageSetup.PrintAreas.Clear();
            sheet.PageSetup.PrintAreas.Add(1, 1, lastRow, cols);
            sheet.PageSetup.CenterHorizontally = true;
        }

        private static void MergeRow(IXLWorksheet sheet, int row, int cols)
        {
            var range = sheet.Range(row, 1, row, cols);
            if (!range.IsMerged())
                range.Merge();
        }

        private static void ApplyBorders(IXLCell cell)
        {
            var border = cell.Style.Border;
            border.TopBorder = XLBorderStyleValues.Thin;
            border.BottomBorder = XLBorderStyleValues.Thin;
            border.LeftBorder = XLBorderStyleValues.Thin;
            border.RightBorder = XLBorderStyleValues.Thin;
            border.TopBorderColor = XLColor.FromHtml(ReportTheme.BorderHex);
            border.BottomBorderColor = XLColor.FromHtml(ReportTheme.BorderHex);
            border.LeftBorderColor = XLColor.FromHtml(ReportTheme.BorderHex);
            border.RightBorderColor = XLColor.FromHtml(ReportTheme.BorderHex);
        }

        private static string FormatFor(ReportValueKind kind) => kind switch
        {
            ReportValueKind.Money => ReportTheme.MoneyFormat,
            ReportValueKind.Quantity => ReportTheme.QuantityFormat,
            ReportValueKind.Percent => ReportTheme.PercentFormat,
            ReportValueKind.Date => ReportTheme.DateFormat,
            ReportValueKind.Number => ReportTheme.NumberFormat,
            _ => "General"
        };

        private static void SetCellValue(IXLCell cell, ReportValue value)
        {
            switch (value.Kind)
            {
                case ReportValueKind.Empty:
                    cell.Value = string.Empty;
                    break;
                case ReportValueKind.Text:
                    cell.Value = value.Text ?? string.Empty;
                    break;
                case ReportValueKind.Date:
                    cell.Value = value.Date ?? default;
                    cell.Style.NumberFormat.Format = ReportTheme.DateFormat;
                    break;
                default:
                    cell.Value = (double)(value.Number ?? 0m);
                    cell.Style.NumberFormat.Format = FormatFor(value.Kind);
                    break;
            }
        }

        private void FinishSheet(SheetState state, int? repeatHeaderRow = null)
        {
            var sheet = state.Sheet;
            var setup = sheet.PageSetup;
            setup.PaperSize = XLPaperSize.A4Paper;
            setup.PageOrientation = state.MaxColumns > 6
                ? XLPageOrientation.Landscape
                : XLPageOrientation.Portrait;
            setup.FitToPages(1, 0);
            setup.PagesWide = 1;
            setup.Margins.Left = 0.35;
            setup.Margins.Right = 0.35;
            setup.Margins.Top = 0.5;
            setup.Margins.Bottom = 0.5;
            // مسافة الترويسة/التذييل عن الحافة أصغر من هامش
            // المحتوى، وإلا وقع التذييل داخل منطقة الجدول عند
            // الطباعة (افتراضي ClosedXML: footer=0.75 > bottom).
            setup.Margins.Header = 0.25;
            setup.Margins.Footer = 0.25;
            // صفوف التكرار عند الطباعة لأول رأس جدول في الورقة فقط:
            // FinishSheet تُستدعى بعد كل جدول مكدس، وكانت كل دعوة
            // تستبدل الإعداد فانتهى التكرار لرأس آخر جدول لا الأول.
            if (repeatHeaderRow.HasValue && !state.RepeatHeaderSet)
            {
                state.RepeatHeaderSet = true;
                setup.SetRowsToRepeatAtTop(repeatHeaderRow.Value, repeatHeaderRow.Value);
            }
            // FinishSheet تُستدعى بعد كل قسم، والأقسام المكدسة في ورقة
            // واحدة (بنود فواتير كثيرة) كانت تكرر إضافة التذييل حتى
            // يتجاوز حد Excel/ClosedXML البالغ 255 حرفًا فيفشل الحفظ.
            if (!state.FooterSet)
            {
                state.FooterSet = true;
                sheet.PageSetup.Footer.Center.AddText(
                    $"{ReportTheme.FooterText} — صفحة &P من &N", XLHFOccurrence.AllPages);
            }
        }
    }
}
