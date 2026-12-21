using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>
    /// باني مستند المعاينة/الطباعة المباشرة (FlowDocument) بنفس هوية
    /// النواة: إيصال A4 يعكس تصميم PDF المعتمد (إطار مزدوج وترويسة
    /// مكتب وعنوان وصندوق مبلغ وتوقيع وختم وتذييل تواصل)، ومستند عام
    /// لأقسام النواة (ملخص/جدول/نص/صورة/مجموعة) لتعميم نافذة الطباعة
    /// لاحقًا على التقارير. الألوان من ReportTheme وحدها، وفي وضع
    /// الأبيض والأسود تمر كلها على PrintOptions.GrayscaleHex فيطابق
    /// المعروض ما سيخرج رماديًا (الشعار أيضًا يُحوَّل رماديًا).
    /// لا قاعدة بيانات ولا ملفات عدا قراءة الشعار إن وُجد مساره.
    /// </summary>
    public static class ReceiptFlowDocumentBuilder
    {
        // A4 بوحدات WPF (DIP = 1/96 بوصة): 210×297 مم.
        public const double A4WidthDip = 210.0 / 25.4 * 96.0;   // ≈ 793.7
        public const double A4HeightDip = 297.0 / 25.4 * 96.0;  // ≈ 1122.5

        private const string BodyTextHex = "#000000";

        /// <summary>مستند معاينة إيصال قبض/دفع A4 RTL بتصميم الإيصال المعتمد.</summary>
        public static FlowDocument Build(ReceiptData data, PrintColorMode colorMode)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            // نفس تحقق باني المستند (مبلغ موجب واسم طرف) قبل أي رسم.
            _ = ReceiptDocumentBuilder.Build(data);

            var palette = new Palette(colorMode);
            var labels = ReceiptLabelCatalog.For(data.Kind);
            var title = labels.Title;
            var copyLabel = labels.CopyLabel;
            var amountText = data.Amount.ToString(ReportTheme.MoneyFormat,
                CultureInfo.InvariantCulture);
            var amountWords =
                ProfessionalContractDocumentBuilder.AmountInWords(data.Amount);
            var contact = ReceiptDocumentBuilder.OfficeContactLines(data).ToList();

            var blocks = new List<Block>();

            var logo = LogoBlock(data.LogoPath, colorMode);
            if (logo != null) blocks.Add(logo);

            // ترويسة المكتب كاملة من اليمين كما في PDF.
            blocks.Add(Para(data.OfficeName ?? string.Empty, 21, bold: true,
                color: palette.Brush(ReportTheme.NavyHex),
                margin: new Thickness(0, 0, 0, 2)));
            foreach (var line in contact)
                blocks.Add(Para(line, 12, color: palette.Brush(ReportTheme.MutedTextHex),
                    margin: new Thickness(0, 0, 0, 1), lineHeight: 16));

            blocks.Add(Para(title, 25, bold: true,
                color: palette.Brush(ReportTheme.NavyHex),
                align: TextAlignment.Center, margin: new Thickness(0, 12, 0, 2)));
            blocks.Add(Para(copyLabel, 12.5,
                color: palette.Brush(ReportTheme.MutedTextHex),
                align: TextAlignment.Center, margin: new Thickness(0, 0, 0, 10)));

            blocks.Add(MakeTable(palette,
                new[] { "رقم الإيصال", "التاريخ", "تاريخ الإصدار" },
                new[] { 1.0, 1.0, 1.0 },
                new List<IReadOnlyList<Cell>>
                {
                    new[]
                    {
                        Cell.Center(OrMissing(data.ReceiptNumber)),
                        Cell.Center(data.Date.ToString(ReportTheme.DateFormat,
                            CultureInfo.InvariantCulture)),
                        Cell.Center(data.IssuedAt.ToString(ReportTheme.DateTimeFormat,
                            CultureInfo.InvariantCulture))
                    }
                }));

            blocks.Add(SectionTitle(palette, labels.PartySection));
            var partyRows = new List<IReadOnlyList<Cell>>
            {
                Row(labels.PartyLabel,
                    data.PartyName.Trim())
            };
            if (!string.IsNullOrWhiteSpace(data.PartyCode))
                partyRows.Add(Row(labels.PartyCodeLabel,
                    data.PartyCode.Trim()));
            if (!string.IsNullOrWhiteSpace(data.PartyPhone))
                partyRows.Add(Row("الهاتف", data.PartyPhone.Trim()));
            if (!string.IsNullOrWhiteSpace(data.PartyAddress))
                partyRows.Add(Row("العنوان", data.PartyAddress.Trim()));
            blocks.Add(MakeTable(palette, new[] { "البند", "البيان" },
                new[] { 1.0, 2.2 }, partyRows));

            // صندوق المبلغ رقمًا وكلمات كما في PDF المعتمد.
            blocks.Add(AmountBox(palette,
                $"{amountText} {ReportTheme.CurrencyLabel}",
                amountWords + " فقط لا غير"));

            blocks.Add(SectionTitle(palette, "تفاصيل الحركة"));
            var detailRows = new List<IReadOnlyList<Cell>>
            {
                Row("وسيلة الدفع", OrMissing(data.PaymentMethod))
            };
            if (!string.IsNullOrWhiteSpace(data.AccountName))
                detailRows.Add(Row("الحساب", data.AccountName.Trim()));
            detailRows.Add(Row("وذلك مقابل", OrMissing(data.Description)));
            if (!string.IsNullOrWhiteSpace(data.Reference))
                detailRows.Add(Row("مرجع مرتبط", data.Reference.Trim()));
            if (!string.IsNullOrWhiteSpace(data.Notes))
                detailRows.Add(Row("ملاحظات", data.Notes.Trim()));
            if (data.RemainingAfter.HasValue)
                detailRows.Add(new[]
                {
                    new Cell(data.RemainingLabel ?? "الرصيد المتبقي بعد هذه الحركة")
                    {
                        Bold = true, FillHex = ReportTheme.TotalFillHex
                    },
                    new Cell(data.RemainingAfter.Value.ToString(
                            ReportTheme.MoneyFormat, CultureInfo.InvariantCulture)
                        + " " + ReportTheme.CurrencyLabel)
                    {
                        Bold = true, FillHex = ReportTheme.TotalFillHex
                    }
                });
            blocks.Add(MakeTable(palette, new[] { "البند", "البيان" },
                new[] { 1.0, 2.2 }, detailRows));

            blocks.Add(SignatureStampTable(palette,
                labels.SignatureLabel, "ختم المكتب"));

            blocks.Add(Para(
                "يُحتفظ بهذا الإيصال لإثبات الحركة المذكورة أعلاه، ولا يُعتد بأي تعديل عليه بعد الإصدار.",
                12, color: palette.Brush(ReportTheme.MutedTextHex),
                margin: new Thickness(0, 8, 0, 0)));

            var footerContact = string.Join(" — ",
                new[] { data.OfficeName, data.OfficePhone, data.OfficeWhatsApp, data.OfficeWebsite }
                    .Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
            if (footerContact.Length > 0)
            {
                var footer = Para(footerContact, 11.5,
                    color: palette.Brush(ReportTheme.MutedTextHex),
                    align: TextAlignment.Center,
                    margin: new Thickness(0, 14, 0, 0));
                footer.BorderBrush = palette.Brush(ReportTheme.BorderHex);
                footer.BorderThickness = new Thickness(0, 1, 0, 0);
                footer.Padding = new Thickness(0, 6, 0, 0);
                blocks.Add(footer);
            }

            return FramedDocument(palette, blocks);
        }

        /// <summary>
        /// مستند معاينة عام من ReportDocument النواة: ترويسة مكتب
        /// وعنوان وبيانات جهة/فترة/فلاتر، ثم الأقسام كما هي (ملخص
        /// وجدول ونص وصورة ومجموعة متداخلة) بنفس ألوان النواة وقواعد
        /// صفوف الإجمالي، وتذييل المستند. أساس تعميم نافذة الطباعة
        /// على التقارير لاحقًا دون تغيير النافذة. المستند المضغوط
        /// الرأسي (CompactPortrait — مستخلص مقاول) بخطوط وحشوة
        /// وهوامش أصغر مقروءة لصفحة A4 عمودية واحدة معتادة؛ غيره
        /// كما كان تمامًا، والإيصال المعتمد لا يمر من هنا أصلًا.
        /// </summary>
        public static FlowDocument BuildGeneric(ReportDocument document,
            PrintColorMode colorMode)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.ThrowIfInvalid();

            var palette = new Palette(colorMode);
            var h = document.Header;
            bool compact = document.CompactPortrait;
            var blocks = new List<Block>();

            var logo = LogoBlock(h.LogoPath, colorMode,
                maxHeight: compact ? 42 : 58);
            if (logo != null) blocks.Add(logo);
            if (!string.IsNullOrWhiteSpace(h.OfficeName))
                blocks.Add(Para(h.OfficeName.Trim(), compact ? 16 : 19, bold: true,
                    color: palette.Brush(ReportTheme.NavyHex),
                    margin: new Thickness(0, 0, 0, 2)));
            blocks.Add(Para(h.Title, compact ? 18 : 21, bold: true,
                color: palette.Brush(ReportTheme.NavyHex),
                align: TextAlignment.Center,
                margin: new Thickness(0, compact ? 4 : 8, 0, compact ? 2 : 4)));

            var meta = new List<string>();
            if (!string.IsNullOrWhiteSpace(h.EntityName))
                meta.Add(h.EntityName.Trim() +
                    (string.IsNullOrWhiteSpace(h.EntityCode)
                        ? string.Empty : $" ({h.EntityCode.Trim()})"));
            if (!string.IsNullOrWhiteSpace(h.PeriodText))
                meta.Add("الفترة: " + h.PeriodText.Trim());
            meta.AddRange(h.AppliedFilters
                .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()));
            if (!string.IsNullOrWhiteSpace(h.OfficeContactLine))
                meta.Add(h.OfficeContactLine!);
            meta.Add("تاريخ الإصدار: " + h.IssuedAt.ToString(
                ReportTheme.DateTimeFormat, CultureInfo.InvariantCulture));
            foreach (var line in meta)
                blocks.Add(Para(line, compact ? 11 : 12,
                    color: palette.Brush(ReportTheme.MutedTextHex),
                    align: TextAlignment.Center,
                    margin: new Thickness(0, 0, 0, 1),
                    lineHeight: compact ? 14.5 : 16));

            foreach (var section in document.Sections)
                AddSection(palette, blocks, section, compact);

            if (!string.IsNullOrWhiteSpace(document.FooterText))
            {
                var footer = Para(document.FooterText.Trim(), compact ? 10.5 : 11.5,
                    color: palette.Brush(ReportTheme.MutedTextHex),
                    align: TextAlignment.Center,
                    margin: new Thickness(0, compact ? 8 : 16, 0, 0));
                footer.BorderBrush = palette.Brush(ReportTheme.BorderHex);
                footer.BorderThickness = new Thickness(0, 1, 0, 0);
                footer.Padding = new Thickness(0, compact ? 4 : 6, 0, 0);
                blocks.Add(footer);
            }

            // المستند العام بلا إطار مزدوج حول كل المحتوى: الإطار
            // تصميم إيصال صفحة واحدة، وحبس جدول طويل داخل Section
            // ذات حدود وحشوة يعيق انكساره عبر الصفحات في محرك
            // FlowDocument (يتمدد الجدول رأسيًا وتختفي صفوفه)،
            // وPDF العام نفسه بلا إطار صفحة. الإيصال وحده مؤطر.
            return PlainDocument(palette, blocks, compact);
        }

        // ---------- أقسام المستند العام ----------

        private static void AddSection(Palette palette, List<Block> blocks,
            ReportSection section, bool compact)
        {
            int firstBlock = blocks.Count;
            switch (section)
            {
                case SummarySection summary:
                    blocks.Add(SectionTitle(palette, summary.Title, compact));
                    var rows = summary.Metrics.Select(m => (IReadOnlyList<Cell>)new[]
                    {
                        new Cell(m.Label)
                        {
                            Bold = m.Emphasis == SummaryEmphasis.Total,
                            FillHex = m.Emphasis == SummaryEmphasis.Total
                                ? ReportTheme.TotalFillHex : null
                        },
                        new Cell(m.Value.FormatForDisplay())
                        {
                            Bold = m.Emphasis != SummaryEmphasis.Neutral,
                            FillHex = m.Emphasis == SummaryEmphasis.Total
                                ? ReportTheme.TotalFillHex : null,
                            ColorHex = m.Emphasis switch
                            {
                                SummaryEmphasis.Income => ReportTheme.IncomeHex,
                                SummaryEmphasis.Expense => ReportTheme.ExpenseHex,
                                _ => null
                            }
                        }
                    }).ToList();
                    blocks.Add(MakeTable(palette, new[] { "البند", "القيمة" },
                        new[] { 1.0, 1.4 }, rows,
                        fontSize: compact ? 12 : 13,
                        cellPaddingX: compact ? 6 : 8,
                        cellPaddingY: compact ? 3 : 5));
                    break;

                case TableSection table:
                    blocks.Add(SectionTitle(palette, table.Title, compact));
                    if (table.Rows.Count == 0)
                    {
                        blocks.Add(Para(table.EmptyText, compact ? 11.5 : 12.5,
                            color: palette.Brush(ReportTheme.MutedTextHex),
                            margin: new Thickness(0, 2, 0, 6)));
                        break;
                    }
                    var tableRows = new List<IReadOnlyList<Cell>>();
                    foreach (var row in table.Rows)
                    {
                        if (row.Kind == ReportRowKind.Note)
                        {
                            tableRows.Add(new[]
                            {
                                new Cell(row.Cells.FirstOrDefault()?.FormatForDisplay()
                                        ?? string.Empty)
                                {
                                    Span = Math.Max(1, table.Columns.Count),
                                    ColorHex = ReportTheme.MutedTextHex
                                }
                            });
                            continue;
                        }
                        var cells = new List<Cell>();
                        for (int c = 0; c < table.Columns.Count; c++)
                        {
                            var column = table.Columns[c];
                            var value = c < row.Cells.Count
                                ? row.Cells[c] : ReportValue.Empty;
                            // إجمالي قابل للجمع فارغ الخلية يُعرض محسوبًا
                            // من صفوف البيانات كما في HTML/PDF.
                            var display = value.Kind == ReportValueKind.Empty
                                && column.IsSummable
                                && row.Kind is ReportRowKind.Total or ReportRowKind.Subtotal
                                ? ReportValue.FromMoney(table.SumDataRows(c))
                                    .FormatForDisplay()
                                : value.FormatForDisplay();
                            cells.Add(new Cell(display)
                            {
                                Bold = row.Kind is ReportRowKind.Total
                                    or ReportRowKind.Subtotal,
                                FillHex = row.Kind switch
                                {
                                    ReportRowKind.Total => ReportTheme.TotalFillHex,
                                    ReportRowKind.Subtotal => ReportTheme.SubtotalFillHex,
                                    ReportRowKind.Reconciliation => ReportTheme.ReconFillHex,
                                    _ => null
                                },
                                Align = column.Alignment switch
                                {
                                    ReportAlignment.Center => TextAlignment.Center,
                                    ReportAlignment.Left => TextAlignment.Left,
                                    _ => TextAlignment.Right
                                }
                            });
                        }
                        tableRows.Add(cells);
                    }
                    // جدول عريض: خط أصغر وحشوة أضيق حتى لا تلتف
                    // الخلايا سطورًا كثيرة فيتمدد كل صف (PDF يصغّر
                    // خط الجدول ويقلبه أفقيًا فوق 6 أعمدة، والنافذة
                    // تفتح أفقيًا افتراضيًا بالمقابل). والترويسة
                    // تتكرر تقديريًا كل صفحة لأن FlowDocument لا
                    // يكرر رأس الجدول ذاتيًا عند كسر الصفحات.
                    int columnCount = table.Columns.Count;
                    double tableFont = compact ? 11.5
                        : columnCount > 6 ? 11.5
                        : columnCount > 4 ? 12.5 : 13;
                    // ارتفاع المحتوى التقديري باتجاه الفتح الافتراضي:
                    // أفقي للعريض (ارتفاعه عرض A4) وعمودي لغيره،
                    // والمضغوط عمودي دائمًا ولو زادت أعمدته.
                    double contentHeight = (!compact && columnCount > 6
                        ? A4WidthDip : A4HeightDip) - (compact ? 52 : 72);
                    int repeatEvery = PrintOptions.EstimateRowsPerPage(
                        contentHeight, tableFont);
                    blocks.Add(MakeTable(palette,
                        table.Columns.Select(c => c.DisplayTitle).ToArray(),
                        table.Columns.Select(c => Math.Max(1.0, c.Width)).ToArray(),
                        tableRows, fontSize: tableFont,
                        cellPaddingX: compact || columnCount > 6 ? 5 : 8,
                        cellPaddingY: compact ? 3 : 5,
                        repeatHeaderEvery: repeatEvery));
                    break;

                case TextSection text:
                    blocks.Add(SectionTitle(palette, text.Title, compact));
                    foreach (var paragraph in text.Paragraphs
                                 .Where(p => !string.IsNullOrWhiteSpace(p)))
                        blocks.Add(Para(paragraph.Trim(), compact ? 11.5 : 12.5,
                            margin: new Thickness(0, 0, 0, compact ? 2 : 4),
                            lineHeight: compact ? 17 : 19));
                    break;

                case SignatureSection signature:
                    blocks.Add(SignatureStampTable(palette,
                        signature.SignatureLabel, signature.StampLabel));
                    break;

                case ImageSection image:
                    var imageTitle = SectionTitle(palette, image.Title, compact,
                        image.TitleFontSizePt.HasValue
                            ? PtToDip(image.TitleFontSizePt.Value)
                            : null);
                    if (image.TitleFontSizePt.HasValue)
                    {
                        // نفس كتلة PDF المضغوطة: تباعد سطر 1.35×
                        // الخط وفراغ قبل/بعد 3/1 نقطة، حتى لا
                        // تختلف صفحات المعاينة عن PDF.
                        imageTitle.LineHeight =
                            PtToDip(image.TitleFontSizePt.Value * 1.35);
                        imageTitle.Margin = new Thickness(0, PtToDip(3), 0, 0);
                    }
                    // عنوان لا يتيتم أسفل صفحة وصورته في التالية
                    imageTitle.KeepWithNext = image.KeepWithNext;
                    blocks.Add(imageTitle);
                    var imageBlock = PngBlock(image.PngBytes, colorModeOf(palette),
                        image.MaxHeightPt);
                    if (imageBlock != null)
                    {
                        blocks.Add(imageBlock);
                        if (!string.IsNullOrWhiteSpace(image.Caption))
                            blocks.Add(Para(image.Caption.Trim(), 11.5,
                                color: palette.Brush(ReportTheme.MutedTextHex),
                                align: TextAlignment.Center,
                                margin: new Thickness(0, 2, 0, 6)));
                    }
                    else
                    {
                        blocks.Add(Para(image.EmptyText, 12.5,
                            color: palette.Brush(ReportTheme.MutedTextHex),
                            margin: new Thickness(0, 2, 0, 6)));
                    }
                    break;

                case GroupSection group when group.Columns > 1
                    && group.Children.All(c => c is ImageSection):
                    blocks.Add(Para(group.Title, compact ? 12.5 : 14, bold: true,
                        color: palette.Brush(ReportTheme.NavyHex),
                        margin: new Thickness(0, PtToDip(3), 0, 0),
                        lineHeight: PtToDip(10.5 * 1.35)));
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                        blocks.Add(Para(group.Subtitle.Trim(), compact ? 11 : 12,
                            color: palette.Brush(ReportTheme.MutedTextHex),
                            margin: new Thickness(0),
                            lineHeight: PtToDip(9 * 1.35)));
                    blocks.Add(PhotoGridTable(palette, group));
                    break;

                case GroupSection group:
                    // مجموعة صور مراحل: عنوانها داخل كتلة الصورة
                    // المضغوطة في PDF، فتُضغط مقاساته هنا بالمثل
                    // (خط 10.5 نقطة وتباعد 1.35 وحشوة نقطتين).
                    bool photoGroup = group.Children.Any(child =>
                        child is ImageSection { TitleFontSizePt: not null }
                        || child is GroupSection nested && nested.Children.Any(
                            c => c is ImageSection { TitleFontSizePt: not null }));
                    var groupTitle = Para(group.Title, compact ? 12.5 : 14, bold: true,
                        color: palette.Brush(ReportTheme.NavyHex),
                        margin: photoGroup
                            ? new Thickness(0, PtToDip(3), 0, 0)
                            : new Thickness(0, compact ? 8 : 14, 0, compact ? 3 : 4),
                        lineHeight: photoGroup ? PtToDip(10.5 * 1.35) : 0);
                    groupTitle.Background = palette.Brush(ReportTheme.GroupFillHex);
                    groupTitle.Padding = photoGroup
                        ? new Thickness(8, PtToDip(2), 8, PtToDip(2))
                        : compact
                            ? new Thickness(7, 3.5, 7, 3.5)
                            : new Thickness(8, 5, 8, 5);
                    groupTitle.KeepWithNext = group.KeepWithNext;
                    blocks.Add(groupTitle);
                    if (!string.IsNullOrWhiteSpace(group.Subtitle))
                    {
                        var subtitle = Para(group.Subtitle.Trim(), compact ? 11 : 12,
                            color: palette.Brush(ReportTheme.MutedTextHex),
                            margin: photoGroup
                                ? new Thickness(0)
                                : new Thickness(0, 0, 0, compact ? 2 : 4),
                            lineHeight: photoGroup ? PtToDip(9 * 1.35) : 0);
                        subtitle.KeepWithNext = group.KeepWithNext;
                        blocks.Add(subtitle);
                    }
                    foreach (var child in group.Children)
                        AddSection(palette, blocks, child, compact);
                    break;
            }
            // كسر صفحة صريح قبل القسم (فصل الأساسي عن الملحق)
            // بنفس موضعه في PDF حتى تتطابق الصفحات قدر الإمكان.
            if (section.PageBreakBefore && blocks.Count > firstBlock)
                blocks[firstBlock].BreakPageBefore = true;
        }

        private static PrintColorMode colorModeOf(Palette palette) => palette.Mode;

        // ---------- لبنات الرسم ----------

        /// <summary>إطار مزدوج داخل هامش آمن حول كل المحتوى، صفحة A4 RTL.</summary>
        private static FlowDocument FramedDocument(Palette palette, List<Block> blocks)
        {
            var inner = new Section
            {
                BorderBrush = palette.Brush(ReportTheme.NavyHex),
                BorderThickness = new Thickness(0.75),
                Padding = new Thickness(20, 14, 20, 14),
                Margin = new Thickness(0)
            };
            inner.Blocks.AddRange(blocks);

            var outer = new Section
            {
                BorderBrush = palette.Brush(ReportTheme.NavyHex),
                BorderThickness = new Thickness(2.5),
                Padding = new Thickness(5),
                Margin = new Thickness(0)
            };
            outer.Blocks.Add(inner);

            var document = new FlowDocument(outer)
            {
                PageWidth = A4WidthDip,
                PageHeight = A4HeightDip,
                PagePadding = new Thickness(30),
                ColumnWidth = A4WidthDip - 60,
                // عمود واحد بعرض المحتوى تمامًا: بلا مرونة قد يعيد
                // المحرك توزيع المحتوى أعمدةً عند تغير مقاس الورقة.
                IsColumnWidthFlexible = false,
                ColumnGap = 0,
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new FontFamily("Segoe UI, Tahoma, Arial"),
                FontSize = 13,
                Foreground = palette.Brush(BodyTextHex),
                Background = palette.Brush(ReportTheme.HeaderTextHex),
                Language = XmlLanguage.GetLanguage("ar-EG")
            };
            return document;
        }

        /// <summary>
        /// مستند عام (تقارير/كشوف/فواتير) بلا إطار حول المحتوى:
        /// الكتل مباشرة في المستند فتنكسر الجداول الطويلة عبر
        /// الصفحات صفًا صفًا، بهوامش قريبة من PDF العام وعمود
        /// واحد ثابت العرض. مقاس الورقة والاتجاه تعيد النافذة
        /// ضبطهما عند المعاينة/الطباعة.
        /// </summary>
        private static FlowDocument PlainDocument(Palette palette, List<Block> blocks,
            bool compact = false)
        {
            var document = new FlowDocument
            {
                PageWidth = A4WidthDip,
                PageHeight = A4HeightDip,
                // هوامش المعاينة بوحدات WPF على قدر هوامش PDF
                // بالنقاط (36 جانبًا و58 أسفل لغير المضغوط)، حتى
                // لا تسع المعاينة محتوى أكثر من PDF فتختلف
                // الصفحات. العلوي أقل من هامش ترويسة PDF الجارية
                // لأن ترويسة المعاينة كتل في أول صفحة لا هامش مكرر.
                PagePadding = compact
                    ? new Thickness(37, 52, 37, 51)
                    : new Thickness(48, 72, 48, 77),
                ColumnWidth = A4WidthDip - (compact ? 74 : 96),
                IsColumnWidthFlexible = false,
                ColumnGap = 0,
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new FontFamily("Segoe UI, Tahoma, Arial"),
                FontSize = compact ? 12 : 13,
                Foreground = palette.Brush(BodyTextHex),
                Background = palette.Brush(ReportTheme.HeaderTextHex),
                Language = XmlLanguage.GetLanguage("ar-EG")
            };
            document.Blocks.AddRange(blocks);
            return document;
        }

        private static Paragraph Para(string text, double size, bool bold = false,
            Brush? color = null, TextAlignment align = TextAlignment.Right,
            Thickness? margin = null, double lineHeight = 0)
        {
            var paragraph = new Paragraph(new Run(text ?? string.Empty))
            {
                FontSize = size,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                TextAlignment = align,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = margin ?? new Thickness(0)
            };
            if (color != null) paragraph.Foreground = color;
            if (lineHeight > 0) paragraph.LineHeight = lineHeight;
            return paragraph;
        }

        /// <summary>شريط عنوان قسم: خلفية كحلية فاتحة ونص أبيض عريض كما في PDF.</summary>
        private static Paragraph SectionTitle(Palette palette, string title,
            bool compact = false, double? fontSize = null)
        {
            var paragraph = Para(title ?? string.Empty,
                fontSize ?? (compact ? 12.5 : 14), bold: true,
                color: palette.Brush(ReportTheme.HeaderTextHex),
                margin: fontSize.HasValue
                    ? new Thickness(0, 3, 0, 1)
                    : new Thickness(0, compact ? 8 : 14, 0, compact ? 4 : 6));
            paragraph.Background = palette.Brush(ReportTheme.NavyLightHex);
            paragraph.Padding = fontSize.HasValue
                ? new Thickness(6, 2, 6, 2)
                : compact
                    ? new Thickness(7, 3.5, 7, 3.5)
                    : new Thickness(8, 5, 8, 5);
            return paragraph;
        }

        private sealed class Cell
        {
            public string Text { get; }
            public bool Bold { get; init; }
            public string? FillHex { get; init; }
            public string? ColorHex { get; init; }
            public TextAlignment Align { get; init; } = TextAlignment.Right;
            public int Span { get; init; } = 1;

            public Cell(string text) => Text = text ?? string.Empty;

            public static Cell Center(string text)
                => new(text) { Align = TextAlignment.Center };
        }

        private static IReadOnlyList<Cell> Row(string label, string value)
            => new[] { new Cell(label), new Cell(value) };

        /// <summary>
        /// جدول RTL برأس كحلي وصفوف متناوبة وحدود موحدة؛ أول عمود
        /// أقصى اليمين. عرض الأعمدة نسبي (نجمي) مطبَّعًا بحد أدنى
        /// لحصة كل عمود (PrintOptions.NormalizeColumnWeights)
        /// فيتأقلم مع مقاس الورقة/الاتجاه عند الطباعة دون انهيار
        /// عمود ضيق.
        /// كل صف — والرأس — في TableRowGroup مستقلة: محرك
        /// FlowDocument يعامل مجموعة الصفوف وحدةَ كسرٍ عند
        /// التصفيح، فحبس الرأس وكل الصفوف في مجموعة واحدة أطول
        /// من الصفحة كان يمدد الجدول رأسيًا بارتفاع مبالغ فيه
        /// ويخفي الصفوف (خلايا داكنة طويلة) في كل مستند جدولي،
        /// بينما جداول الإيصال الصغيرة تسع الصفحة فلا يظهر العيب.
        /// بمجموعة لكل صف ينكسر الجدول عبر الصفحات عند حدود
        /// الصفوف بارتفاعات طبيعية. وإن طال الجدول تكرر الرأس
        /// كل repeatHeaderEvery صفًا (تقدير صفحة) لأن المحرك لا
        /// يكرره ذاتيًا؛ صفر = بلا تكرار (إيصال/ملخص).
        /// </summary>
        private static Table MakeTable(Palette palette, string[] headers,
            double[] widths, List<IReadOnlyList<Cell>> rows, double fontSize = 13,
            double cellPaddingX = 8, int repeatHeaderEvery = 0,
            double cellPaddingY = 5)
        {
            var table = new Table
            {
                CellSpacing = 0,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(0, 0, 0, 4)
            };
            var weights = PrintOptions.NormalizeColumnWeights(
                Enumerable.Range(0, headers.Length)
                    .Select(i => i < widths.Length ? widths[i] : 1.0)
                    .ToArray());
            for (int i = 0; i < headers.Length; i++)
                table.Columns.Add(new TableColumn
                {
                    Width = new GridLength(weights[i], GridUnitType.Star)
                });

            TableRowGroup HeaderGroup()
            {
                var headerRow = new TableRow();
                foreach (var header in headers)
                    headerRow.Cells.Add(MakeCell(palette, new Cell(header)
                    {
                        Bold = true,
                        FillHex = ReportTheme.NavyHex,
                        ColorHex = ReportTheme.HeaderTextHex,
                        Align = TextAlignment.Center
                    }, fontSize, cellPaddingX, cellPaddingY));
                var headerGroup = new TableRowGroup();
                headerGroup.Rows.Add(headerRow);
                return headerGroup;
            }

            table.RowGroups.Add(HeaderGroup());

            var alt = false;
            for (int r = 0; r < rows.Count; r++)
            {
                if (repeatHeaderEvery > 0 && r > 0
                    && r % repeatHeaderEvery == 0)
                    table.RowGroups.Add(HeaderGroup());

                var row = rows[r];
                var tableRow = new TableRow();
                foreach (var cell in row)
                {
                    var effective = cell;
                    if (cell.FillHex == null && alt)
                        effective = new Cell(cell.Text)
                        {
                            Bold = cell.Bold,
                            FillHex = ReportTheme.AltRowHex,
                            ColorHex = cell.ColorHex,
                            Align = cell.Align,
                            Span = cell.Span
                        };
                    tableRow.Cells.Add(MakeCell(palette, effective,
                        fontSize, cellPaddingX, cellPaddingY));
                }
                if (row.All(c => c.FillHex == null)) alt = !alt;
                var rowGroup = new TableRowGroup();
                rowGroup.Rows.Add(tableRow);
                table.RowGroups.Add(rowGroup);
            }
            return table;
        }

        private static TableCell MakeCell(Palette palette, Cell cell,
            double fontSize, double cellPaddingX = 8, double cellPaddingY = 5)
        {
            var tableCell = new TableCell(Para(cell.Text, fontSize, bold: cell.Bold,
                color: palette.Brush(cell.ColorHex ?? BodyTextHex), align: cell.Align,
                lineHeight: fontSize + 6))
            {
                BorderBrush = palette.Brush(ReportTheme.BorderHex),
                BorderThickness = new Thickness(0.75),
                Padding = new Thickness(cellPaddingX, cellPaddingY,
                    cellPaddingX, cellPaddingY),
                FlowDirection = FlowDirection.RightToLeft
            };
            if (cell.FillHex != null)
                tableCell.Background = palette.Brush(cell.FillHex);
            if (cell.Span > 1)
                tableCell.ColumnSpan = cell.Span;
            return tableCell;
        }

        private static Table AmountBox(Palette palette, string mainLine, string subLine)
        {
            var cell = new TableCell
            {
                BorderBrush = palette.Brush(ReportTheme.NavyHex),
                BorderThickness = new Thickness(1.2),
                Background = palette.Brush(ReportTheme.TotalFillHex),
                Padding = new Thickness(12, 10, 12, 10),
                FlowDirection = FlowDirection.RightToLeft
            };
            cell.Blocks.Add(Para(mainLine, 23, bold: true,
                color: palette.Brush(ReportTheme.NavyHex),
                align: TextAlignment.Center, margin: new Thickness(0, 0, 0, 2)));
            cell.Blocks.Add(Para(subLine, 14.5,
                align: TextAlignment.Center));

            var table = new Table
            {
                CellSpacing = 0,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(0, 12, 0, 4)
            };
            table.Columns.Add(new TableColumn
                { Width = new GridLength(1, GridUnitType.Star) });
            var group = new TableRowGroup();
            var row = new TableRow();
            row.Cells.Add(cell);
            group.Rows.Add(row);
            table.RowGroups.Add(group);
            return table;
        }

        private static Table SignatureStampTable(Palette palette,
            string signatureLabel, string stampLabel)
        {
            var table = new Table
            {
                CellSpacing = 0,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(0, 14, 0, 4)
            };
            table.Columns.Add(new TableColumn
                { Width = new GridLength(1, GridUnitType.Star) });
            table.Columns.Add(new TableColumn
                { Width = new GridLength(1, GridUnitType.Star) });
            var group = new TableRowGroup();
            var row = new TableRow();
            foreach (var label in new[] { signatureLabel, stampLabel })
            {
                var cell = new TableCell
                {
                    BorderBrush = palette.Brush(ReportTheme.BorderHex),
                    BorderThickness = new Thickness(0.75),
                    Padding = new Thickness(10, 8, 10, 8),
                    FlowDirection = FlowDirection.RightToLeft
                };
                cell.Blocks.Add(Para(label, 13.5, bold: true,
                    color: palette.Brush(ReportTheme.NavyHex)));
                // ارتفاع يكفي التوقيع/الختم فعليًا على A4.
                cell.Blocks.Add(Para("\u00A0", 30, lineHeight: 46));
                row.Cells.Add(cell);
            }
            group.Rows.Add(row);
            table.RowGroups.Add(group);
            return table;
        }

        /// <summary>شبكة صور بعمودين في المعاينة/الطباعة على قدر PDF.</summary>
        private static Table PhotoGridTable(Palette palette, GroupSection group)
        {
            var columns = Math.Clamp(group.Columns, 1, 3);
            var table = new Table
            {
                CellSpacing = 0,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(0, 0, 0, 4)
            };
            for (var i = 0; i < columns; i++)
                table.Columns.Add(new TableColumn
                    { Width = new GridLength(1, GridUnitType.Star) });
            var images = group.Children.OfType<ImageSection>().ToList();
            for (var start = 0; start < images.Count; start += columns)
            {
                var row = new TableRow();
                foreach (var image in images.Skip(start).Take(columns))
                {
                    var cell = new TableCell
                    {
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(4, 3, 4, 3),
                        FlowDirection = FlowDirection.RightToLeft
                    };
                    cell.Blocks.Add(Para(image.Title, PtToDip(image.TitleFontSizePt ?? 9), bold: true,
                        color: palette.Brush(ReportTheme.NavyHex),
                        align: TextAlignment.Center,
                        margin: new Thickness(0, 0, 0, 2),
                        lineHeight: PtToDip((image.TitleFontSizePt ?? 9) * 1.35)));
                    var block = PngBlock(image.PngBytes, colorModeOf(palette),
                        image.MaxHeightPt, maxWidthPt: 511.0 / columns - 12);
                    if (block != null)
                        cell.Blocks.Add(block);
                    else
                        cell.Blocks.Add(Para(image.EmptyText, 11.5,
                            color: palette.Brush(ReportTheme.MutedTextHex),
                            align: TextAlignment.Center));
                    row.Cells.Add(cell);
                }
                while (row.Cells.Count < columns)
                    row.Cells.Add(new TableCell { BorderThickness = new Thickness(0) });
                var rowGroup = new TableRowGroup();
                rowGroup.Rows.Add(row);
                table.RowGroups.Add(rowGroup);
            }
            return table;
        }

        /// <summary>شعار صغير أعلى المستند من اليمين؛ غيابه/فساده لا يُسقط المعاينة.</summary>
        private static Block? LogoBlock(string? logoPath, PrintColorMode colorMode,
            double maxHeight = 58)
        {
            if (string.IsNullOrWhiteSpace(logoPath) || !File.Exists(logoPath))
                return null;
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(Path.GetFullPath(logoPath));
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 360;
                bitmap.EndInit();
                bitmap.Freeze();
                return ImageBlock(bitmap, colorMode, maxHeight: maxHeight);
            }
            catch
            {
                // شعار تالف لا يمنع الطباعة (نفس قاعدة PDF).
                return null;
            }
        }

        private static Block? PngBlock(byte[]? pngBytes, PrintColorMode colorMode,
            double? maxHeightPt = null, double? maxWidthPt = null)
        {
            if (pngBytes is not { Length: > 0 })
                return null;
            try
            {
                using var stream = new MemoryStream(pngBytes);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = stream;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                // MaxHeightPt بالنقاط (1/72 بوصة) كما في PDF،
                // بينما وحدة FlowDocument هي DIP (1/96 بوصة):
                // بلا تحويل كانت صورة 115 نقطة تظهر 115 DIP
                // أي 86 نقطة فقط، فتقل صفحات المعاينة عن PDF.
                return ImageBlock(bitmap, colorMode,
                    maxHeight: PtToDip(maxHeightPt ?? 320),
                    // عرض PDF المتاح للصورة: A4 ‏595 − هامشين 36
                    // − حشوة خليتين 6 = 511 نقطة.
                    maxWidth: PtToDip(maxWidthPt ?? 511),
                    marginBottom: PtToDip(1));
            }
            catch
            {
                return null;
            }
        }

        /// <summary>تحويل نقاط PDF (1/72 بوصة) إلى DIP ‏(1/96 بوصة).</summary>
        internal static double PtToDip(double points) => points * 96.0 / 72.0;

        private static Block ImageBlock(BitmapSource source, PrintColorMode colorMode,
            double maxHeight, double maxWidth = 640, double marginBottom = 6)
        {
            BitmapSource image = source;
            if (colorMode == PrintColorMode.Grayscale)
            {
                var gray = new FormatConvertedBitmap();
                gray.BeginInit();
                gray.Source = source;
                gray.DestinationFormat = PixelFormats.Gray8;
                gray.EndInit();
                gray.Freeze();
                image = gray;
            }
            var control = new Image
            {
                Source = image,
                Stretch = Stretch.Uniform,
                MaxHeight = maxHeight,
                MaxWidth = maxWidth,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            return new BlockUIContainer(control)
            {
                Margin = new Thickness(0, 0, 0, marginBottom),
                FlowDirection = FlowDirection.RightToLeft
            };
        }

        private static string OrMissing(string? value)
            => string.IsNullOrWhiteSpace(value) ? "غير مسجل" : value.Trim();

        /// <summary>ألوان المستند في الوضع المختار، مجمدة وقابلة للمشاركة.</summary>
        private sealed class Palette
        {
            public PrintColorMode Mode { get; }
            private readonly Dictionary<string, Brush> _cache = new();

            public Palette(PrintColorMode mode) => Mode = mode;

            public Brush Brush(string hex)
            {
                if (_cache.TryGetValue(hex, out var cached))
                    return cached;
                var effective = PrintOptions.ApplyColorMode(hex, Mode);
                var color = (Color)ColorConverter.ConvertFromString(effective);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                _cache[hex] = brush;
                return brush;
            }
        }
    }
}
