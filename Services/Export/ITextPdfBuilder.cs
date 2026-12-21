using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using iTextSharp.text;
using iTextSharp.text.pdf;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>صف جدول لمحرك PDF المشترك.</summary>
    public sealed class ITextPdfRow
    {
        public List<string> Cells { get; set; } = new();
        public string? FillHex { get; set; }
        public string? TextColorHex { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }

        /// <summary>صف ملاحظة يمتد بعرض الجدول كله (خلية واحدة).</summary>
        public bool SpanAll { get; set; }
        public List<int>? CellAlignments { get; set; }

        public ITextPdfRow() { }
        public ITextPdfRow(params string[] cells) => Cells = cells.ToList();
    }

    /// <summary>
    /// محرك PDF واحد لكل البرنامج (iTextSharp.LGPLv2.Core — LGPL-2.0-only،
    /// مجاني بلا رسوم ولا شرط إيراد؛ انظر THIRD-PARTY-NOTICES.txt):
    /// عربي RTL، خط نظام Windows مضمّن جزئيًا (subset) حتى لا ينكسر الملف
    /// عند المستلم، ترويسة جارية وتذييل «صفحة X من Y»، رأس جدول مكرر
    /// عبر الصفحات، هوية كحلية موحدة من ReportTheme.
    /// </summary>
    public sealed class ITextPdfBuilder : IDisposable
    {
        private readonly Document _document;
        private readonly PdfWriter _writer;
        private readonly BaseFont _regular;
        private readonly BaseFont _bold;
        private bool _finished;
        // الإيصالات معتمدة كما هي من المستخدم (2026-12-13): نحفظ
        // محاذاتها وبولدها الأصليين ولا نطبق إصلاح الكشوف عليها.
        private readonly bool _preserveReceiptLayout;
        // طباعة بتدرج رمادي: كل لون يمر بـThemedColor فيتحول رماديًا
        // بنفس إضاءته، بما فيه الترويسة والتذييل وإطار الصفحة.
        private readonly bool _grayscale;
        // وضع مضغوط رأسي (مستخلص مقاول): هوامش وخطوط وحشوة أصغر
        // مقروءة حتى يسع المستند المعتاد صفحة A4 عمودية واحدة؛
        // لا يمس الإيصالات المعتمدة ولا التقارير العادية.
        private readonly bool _compactPortrait;
        // مستند صور مراحل مضغوطة (تقرير العميل): حشوة وتباعد
        // خلايا الجداول والعناوين على قدر معاينة WPF، وإلا
        // تمدد المحتوى قبل الصور وانزلقت صورة أخيرة لصفحة
        // زائدة عن المعاينة (278: معاينة 9 وPDF ‏10).
        private readonly bool _compactPhotoDocument;

        /// <summary>
        /// أقسام ما بعد صور المراحل (قرارات/مقارنة/ختام) بفراغات
        /// مضغوطة على قدر المعاينة: بفراغات العناوين والفقرات
        /// العامة انزلق سطرا التوقيع والختم وحدهما لصفحة أخيرة
        /// شبه فارغة في تقرير 278 (معاينة 9 وPDF ‏10)، رغم أن
        /// الصور نفسها أربع بكل صفحة كما هو مطلوب.
        /// </summary>
        public bool CompactTrailingSections { get; set; }

        public ITextPdfBuilder(Stream stream, bool landscape = false,
            string? footerText = null, string? fontFilePath = null, float topMargin = 92,
            bool pageFrame = false, bool preserveReceiptLayout = false,
            bool grayscale = false, bool compactPortrait = false,
            float? bottomMargin = null, bool compactPhotoDocument = false)
        {
            _preserveReceiptLayout = preserveReceiptLayout;
            _grayscale = grayscale;
            _compactPortrait = compactPortrait && !preserveReceiptLayout;
            _compactPhotoDocument = compactPhotoDocument && !preserveReceiptLayout;
            (_regular, _bold) = LoadFonts(fontFilePath, preserveReceiptLayout);
            var pageSize = landscape ? PageSize.A4.Rotate() : PageSize.A4;
            // الهامش يُضبط قبل الفتح؛ تغييره بعده لا يؤثر في الصفحة الأولى.
            // هامش سفلي أوسع لغير الإيصالات حتى لا يركب التذييل على
            // آخر صف عند امتلاء الصفحة (ملاحظة فاتورة شراء 2026-12-14).
            _document = _compactPortrait
                ? new Document(pageSize, 28, 28, topMargin, 38)
                : new Document(pageSize, 36, 36, topMargin,
                    bottomMargin ?? (preserveReceiptLayout ? 48 : 58));
            _writer = PdfWriter.GetInstance(_document, stream);
            _writer.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
            _writer.PageEvent = new HeaderFooterEvent(_regular, _bold,
                footerText ?? ReportTheme.FooterText, pageFrame, preserveReceiptLayout,
                grayscale, _compactPortrait);
            _document.Open();
        }

        /// <summary>
        /// مقاس سطور بيانات الترويسة (خط/ارتفاع سطر) لعدد معين: كل
        /// الأسطر تُرسم مهما كثرت — لا سقف يحذف منها صامتًا (كان
        /// Take(5) يسقط ما زاد). عند الكثرة الشديدة تصغر الأسطر
        /// تدريجيًا حتى لا تتجاوز الترويسة نصف الصفحة فتركب على
        /// المحتوى؛ وفي الأعداد المعتادة يبقى المقاس كما كان تمامًا
        /// (8.5/12). الإيصال المعتمد لا يمر من هنا أصلًا.
        /// </summary>
        internal static (float FontSize, float RowHeight) MetaLayout(
            int count, bool landscape, bool compactPortrait = false)
        {
            if (compactPortrait)
            {
                // ارتفاع السطر فوق Leading الرسم (الخط × 1.35 في
                // المضغوط) حتى لا يعبر آخر سطر خط الفصل تحته.
                if (count <= 0) return (8.25f, 11.5f);
                var maxCompact = PageSize.A4.Height * 0.5f - 70f;
                var compactRow = Math.Min(11.5f, maxCompact / count);
                return (Math.Min(8.25f, compactRow * 0.72f), compactRow);
            }
            if (count <= 0) return (8.5f, 12f);
            // A4 مدوّرة في الأفقي: ارتفاع الصفحة هو عرض A4.
            var pageHeight = landscape ? PageSize.A4.Width : PageSize.A4.Height;
            // المتاح لأسطر البيانات داخل نصف الصفحة بعد بداية
            // الترويسة (42) وسطر المكتب (22) وسطر العنوان (18).
            var maxMetaHeight = pageHeight * 0.5f - 82f;
            var row = Math.Min(12f, maxMetaHeight / count);
            var font = Math.Min(8.5f, row * 0.72f);
            return (font, row);
        }

        /// <summary>
        /// ارتفاع أسطر بيانات الترويسة الكلي، ليضبط المستدعي هامشه
        /// العلوي على قدرها فلا يغطي المحتوى سطرًا منها ولا يتداخل
        /// معها. يجب أن يطابق ما يرسمه حدث الصفحة فعلًا.
        /// </summary>
        public static float MetaHeaderHeight(int count, bool landscape,
            bool compactPortrait = false)
            => count <= 0 ? 0
                : count * MetaLayout(count, landscape, compactPortrait).RowHeight;

        /// <summary>
        /// الهامش العلوي على قدر الترويسة الجارية كلها كما تُرسم
        /// فعلًا (بداية + سطر مكتب + سطر عنوان + أسطر بيانات +
        /// فاصل)، عاديًا ومضغوطًا؛ مصدر واحد للحساب حتى لا يختلف
        /// ما يضبطه المستدعي عمّا يرسمه حدث الصفحة.
        /// </summary>
        public static float HeaderTopMargin(int metaCount, bool landscape,
            bool compactPortrait, bool hasOfficeName, bool hasTitle)
        {
            var (topOffset, officeRow, titleRow, buffer) = compactPortrait
                ? (34f, 17f, 19f, 14f)
                : (42f, 22f, 18f, 16f);
            return topOffset + buffer
                + (hasOfficeName ? officeRow : 0)
                + (hasTitle ? titleRow : 0)
                + MetaHeaderHeight(metaCount, landscape, compactPortrait);
        }

        /// <summary>سطور الترويسة الجارية أعلى كل صفحة (مكتب/عنوان/بيانات).</summary>
        public void SetRunningHeader(string? officeName, string title, IEnumerable<string>? metaLines = null)
        {
            if (_writer.PageEvent is HeaderFooterEvent ev)
            {
                ev.OfficeName = officeName ?? string.Empty;
                ev.Title = title ?? string.Empty;
                ev.MetaLines = metaLines?.Where(l => !string.IsNullOrWhiteSpace(l)).ToList()
                               ?? new List<string>();
            }
        }

        public Font Font(float size, bool bold = false, string? colorHex = null, bool italic = false)
        {
            var style = (bold ? iTextSharp.text.Font.BOLD : iTextSharp.text.Font.NORMAL)
                        | (italic ? iTextSharp.text.Font.ITALIC : 0);
            return new Font(bold ? _bold : _regular, size, style, ThemedColor(colorHex));
        }

        /// <summary>كسر صفحة صريح قبل قسم (فصل الأساسي عن الملحق).</summary>
        public void NewPage() => _document.NewPage();

        public void AddParagraph(string text, float size = 11, bool bold = false,
            string? colorHex = null, int alignment = Element.ALIGN_RIGHT, float spaceAfter = 4)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            // لا RunDirection على Paragraph في هذا المنفذ؛ خلية جدول RTL تحمل الاتجاه
            var table = new PdfPTable(1)
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                WidthPercentage = 100,
                SpacingAfter = CompactTrailingSections
                    ? Math.Min(spaceAfter, 1) : spaceAfter
            };
            var cell = MakeCell(text, Font(size, bold, colorHex), null, alignment);
            cell.Border = Rectangle.NO_BORDER;
            cell.Padding = 0;
            table.AddCell(cell);
            _document.Add(table);
        }

        public void AddSectionTitle(string title, int level = 2,
            float? fontSize = null)
        {
            if (string.IsNullOrWhiteSpace(title)) return;
            if (level <= 2)
            {
                var table = SingleCellTable(title, ReportTheme.NavyLightHex,
                    ReportTheme.HeaderTextHex, bold: true,
                    size: fontSize ?? (_compactPortrait ? 10.5f
                        : _preserveReceiptLayout ? 11.5f : 11f));
                table.SpacingBefore = fontSize.HasValue ? 3
                    : CompactTrailingSections ? 3
                    : _compactPortrait ? 6 : 10;
                table.SpacingAfter = fontSize.HasValue ? 1
                    : CompactTrailingSections ? 2
                    : _compactPortrait ? 3 : 6;
                _document.Add(table);
            }
            else
            {
                AddParagraph(title,
                    fontSize ?? (_compactPortrait ? 10f
                        : _preserveReceiptLayout ? 11.5f : 11f),
                    bold: true, colorHex: ReportTheme.NavyHex,
                    spaceAfter: fontSize.HasValue ? 1
                        : CompactTrailingSections ? 1
                        : _compactPortrait ? 2 : 4);
            }
        }

        public void AddGroupTitle(string title, string? subtitle = null)
        {
            var table = SingleCellTable(title, ReportTheme.GroupFillHex,
                ReportTheme.NavyHex, bold: true,
                size: _compactPortrait ? 10f : 10.5f);
            table.SpacingBefore = CompactTrailingSections ? 2
                : _compactPortrait ? 5 : 8;
            table.SpacingAfter = CompactTrailingSections ? 1
                : _compactPortrait ? 2 : 4;
            _document.Add(table);
            if (!string.IsNullOrWhiteSpace(subtitle))
                AddParagraph(subtitle, _compactPortrait ? 8.5f : 9,
                    colorHex: ReportTheme.MutedTextHex,
                    spaceAfter: _compactPortrait ? 2 : 4);
        }

        /// <summary>صندوق بارز ممركز (مبلغ الإيصال رقمًا وتفقيطًا).</summary>
        public void AddHighlightBox(string mainLine, string? subLine = null)
        {
            var table = new PdfPTable(1)
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                WidthPercentage = 100,
                SpacingBefore = 8,
                SpacingAfter = 8
            };
            var cell = new PdfPCell
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                BackgroundColor = ThemedColor(ReportTheme.TotalFillHex),
                BorderColor = ThemedColor(ReportTheme.NavyHex),
                BorderWidth = 1f,
                PaddingTop = 8,
                PaddingBottom = 8,
                PaddingLeft = 10,
                PaddingRight = 10,
                HorizontalAlignment = Element.ALIGN_CENTER
            };
            cell.AddElement(new Paragraph(FixBidi(mainLine),
                Font(17, bold: true, ReportTheme.NavyHex))
            { Alignment = Element.ALIGN_CENTER, Leading = 26 });
            if (!string.IsNullOrWhiteSpace(subLine))
                cell.AddElement(new Paragraph(FixBidi(subLine), Font(12))
                { Alignment = Element.ALIGN_CENTER, Leading = 20 });
            table.AddCell(cell);
            _document.Add(table);
        }

        /// <summary>
        /// مكانا توقيع وختم مخصصان ومسمّيان أسفل المستند: خليتان
        /// بإطار وارتفاع يكفي التوقيع/الختم فعليًا على A4.
        /// </summary>
        public void AddSignatureStampBoxes(string signatureLabel, string stampLabel)
        {
            var table = new PdfPTable(2)
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                WidthPercentage = 100,
                SpacingBefore = 14,
                SpacingAfter = 6
            };
            table.SetWidths(new float[] { 1, 1 });
            foreach (var label in new[] { signatureLabel, stampLabel })
            {
                var cell = new PdfPCell
                {
                    RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                    BorderColor = ThemedColor(ReportTheme.BorderHex),
                    BorderWidth = 0.8f,
                    MinimumHeight = 92,
                    PaddingTop = 8,
                    PaddingLeft = 10,
                    PaddingRight = 10
                };
                cell.AddElement(new Paragraph(FixBidi(label),
                    Font(11, bold: true, ReportTheme.NavyHex))
                { Alignment = _preserveReceiptLayout ? Element.ALIGN_RIGHT : Element.ALIGN_LEFT, Leading = 18 });
                table.AddCell(cell);
            }
            _document.Add(table);
        }

        public void AddSpacer(float height = 10)
            => _document.Add(new Paragraph(" ", Font(4)) { SpacingAfter = height });

        /// <summary>
        /// جدول RTL برأس مكرر عبر الصفحات. widths نسبية؛ alignments
        /// (Element.ALIGN_*) لكل عمود أو null لليمين.
        /// </summary>
        public void AddTable(IReadOnlyList<string> headers, IReadOnlyList<ITextPdfRow> rows,
            IReadOnlyList<float>? widths = null, IReadOnlyList<int>? alignments = null,
            string headerFillHex = ReportTheme.NavyHex, float fontSize = 9.5f)
        {
            var cols = Math.Max(1, headers.Count);
            var table = new PdfPTable(cols)
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                WidthPercentage = 100,
                // رأس الجدول مكرر عبر الصفحات في كل الأوضاع،
                // ومنها المضغوط عند امتداد المستخلص لصفحة ثانية.
                HeaderRows = 1,
                SpacingBefore = _compactPortrait ? 1 : 2,
                SpacingAfter = CompactTrailingSections ? 2
                    : _compactPortrait ? 4 : 8
            };
            if (widths != null && widths.Count == cols)
                // SetWidths فيزيائية من الشمال، والجدول RTL أول عمود فيه
                // أقصى اليمين — نعكس حتى يأخذ كل عمود عرضه المقصود.
                table.SetWidths(widths.Reverse().ToArray());

            foreach (var header in headers)
                table.AddCell(MakeCell(header, Font(Math.Min(fontSize,
                        _preserveReceiptLayout ? 9.5f : _compactPortrait ? 8.5f : 8.4f),
                    bold: true, ReportTheme.HeaderTextHex),
                    headerFillHex, Element.ALIGN_CENTER));

            var alt = false;
            foreach (var row in rows)
            {
                if (row.SpanAll)
                {
                    var cell = MakeCell(row.Cells.FirstOrDefault() ?? string.Empty,
                        Font(fontSize, row.Bold, row.TextColorHex ?? ReportTheme.MutedTextHex, row.Italic),
                        row.FillHex, Element.ALIGN_RIGHT);
                    cell.Colspan = cols;
                    table.AddCell(cell);
                    continue;
                }

                var fill = row.FillHex ?? (alt ? ReportTheme.AltRowHex : null);
                if (row.FillHex == null) alt = !alt;
                for (var c = 0; c < cols; c++)
                {
                    var text = c < row.Cells.Count ? row.Cells[c] : string.Empty;
                    var align = row.CellAlignments != null && c < row.CellAlignments.Count
                        ? row.CellAlignments[c]
                        : alignments != null && c < alignments.Count
                            ? alignments[c] : Element.ALIGN_RIGHT;
                    table.AddCell(MakeCell(text,
                        Font(fontSize, row.Bold, row.TextColorHex, row.Italic), fill, align));
                }
            }

            _document.Add(table);
        }

        /// <summary>شعار صغير أعلى المستند؛ غيابه/فساده لا يُسقط الإخراج.</summary>
        public void AddLogo(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
            try
            {
                var image = Image.GetInstance(filePath);
                image.ScaleToFit(72, 52);
                image.Alignment = Element.ALIGN_RIGHT;
                _document.Add(image);
            }
            catch { /* شعار تالف لا يمنع الطباعة */ }
        }

        /// <summary>صورة مرفقة بعنوانها؛ غياب/فساد الملف يظهر «غير متوفر» ولا يُسقط التقرير.</summary>
        public void AddImage(string? filePath, string caption, string? subCaption = null)
        {
            if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
            {
                try
                {
                    var image = Image.GetInstance(filePath);
                    image.ScaleToFit(240, 180);
                    image.Alignment = Element.ALIGN_CENTER;
                    _document.Add(image);
                }
                catch
                {
                    AddParagraph("غير متوفر", 10, colorHex: ReportTheme.MutedTextHex,
                        alignment: Element.ALIGN_CENTER);
                }
            }
            else
            {
                AddParagraph("غير متوفر", 10, colorHex: ReportTheme.MutedTextHex,
                    alignment: Element.ALIGN_CENTER);
            }
            AddParagraph(caption, 9, bold: true, alignment: Element.ALIGN_CENTER, spaceAfter: 1);
            if (!string.IsNullOrWhiteSpace(subCaption))
                AddParagraph(subCaption, 8, colorHex: ReportTheme.MutedTextHex,
                    alignment: Element.ALIGN_CENTER, spaceAfter: 8);
        }

        /// <summary>
        /// صورة PNG من بايتات (رسم بياني مولّد من اللقطة) بتعليقها،
        /// تُقاس لتناسب عرض الصفحة. بايتات غائبة/تالفة تظهر نص
        /// emptyText ولا تُسقط التقرير.
        /// </summary>
        public void AddImageBytes(byte[]? pngBytes, string? caption,
            string emptyText = "غير متوفر", float maxHeight = 320)
        {
            if (pngBytes is { Length: > 0 })
            {
                try
                {
                    var image = Image.GetInstance(pngBytes);
                    var maxWidth = _document.PageSize.Width
                        - _document.LeftMargin - _document.RightMargin;
                    image.ScaleToFit(maxWidth, maxHeight);
                    image.Alignment = Element.ALIGN_CENTER;
                    _document.Add(image);
                }
                catch
                {
                    AddParagraph(emptyText, 10, colorHex: ReportTheme.MutedTextHex,
                        alignment: Element.ALIGN_CENTER);
                }
            }
            else
            {
                AddParagraph(emptyText, 10, colorHex: ReportTheme.MutedTextHex,
                    alignment: Element.ALIGN_CENTER);
            }
            if (!string.IsNullOrWhiteSpace(caption))
                AddParagraph(caption, 9, colorHex: ReportTheme.MutedTextHex,
                    alignment: Element.ALIGN_CENTER, spaceAfter: 8);
        }

        /// <summary>
        /// عنوان (ومجموعته اختياريًا) وصورته وتعليقها كتلة واحدة
        /// لا تنكسر عبر الصفحات: لا عنوان «قبل/بعد» أو مرحلة
        /// يتيمًا أسفل صفحة وصورته في التالية. إن لم تسع الكتلة
        /// باقي الصفحة انتقلت كلها للتالية.
        /// </summary>
        public void AddTitledImageKeepTogether(
            string title, int level, byte[]? pngBytes, string? caption,
            string emptyText, float maxHeight = 320,
            string? groupTitle = null, string? groupSubtitle = null,
            string? outerGroupTitle = null, string? outerGroupSubtitle = null,
            float? titleFontSize = null)
        {
            var table = new PdfPTable(1)
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                WidthPercentage = 100,
                KeepTogether = true,
                // كتل صور المراحل المضغوطة: فراغات أصغر حتى
                // تسع الصفحة أربع صور بعناوينها.
                SpacingBefore = titleFontSize.HasValue ? 3 : 8,
                SpacingAfter = titleFontSize.HasValue ? 1 : 4
            };
            void AddTextCell(string text, Font font, string? fill, int alignment,
                bool noVerticalPadding = false)
            {
                // كتلة صورة مرحلة مضغوطة (خط عنوان مضبوط): حشوة
                // وتباعد سطر على قدر معاينة WPF، لا حشوة خلايا
                // الجداول العامة. بالحشوة العامة (7+7 وLeading
                // ‏1.95×الخط) كانت كتلة الصورة 154.5 نقطة فتسع
                // الصفحة 3 صور، بينما المعاينة تسع 4، فاختلف
                // عدد صفحات 278: معاينة 9 وPDF ‏11.
                var cell = MakeCell(text, font, fill, alignment,
                    compactPhoto: titleFontSize.HasValue);
                if (noVerticalPadding)
                {
                    // عنوان فرعي بلا حشوة رأسية كما في المعاينة
                    // (فقرة بهامش صفر)، لا حشوة خلية إضافية.
                    cell.PaddingTop = 0;
                    cell.PaddingBottom = 0;
                }
                if (fill == null)
                    cell.Border = Rectangle.NO_BORDER;
                table.AddCell(cell);
            }

            if (!string.IsNullOrWhiteSpace(outerGroupTitle))
            {
                AddTextCell(outerGroupTitle,
                    Font(_compactPortrait ? 10f : 10.5f, bold: true,
                        ReportTheme.NavyHex),
                    ReportTheme.GroupFillHex, Element.ALIGN_RIGHT);
                if (!string.IsNullOrWhiteSpace(outerGroupSubtitle))
                    AddTextCell(outerGroupSubtitle,
                        Font(9, colorHex: ReportTheme.MutedTextHex),
                        null, Element.ALIGN_RIGHT, noVerticalPadding: true);
            }
            if (!string.IsNullOrWhiteSpace(groupTitle))
            {
                AddTextCell(groupTitle,
                    Font(_compactPortrait ? 10f : 10.5f, bold: true,
                        ReportTheme.NavyHex),
                    ReportTheme.GroupFillHex, Element.ALIGN_RIGHT);
                if (!string.IsNullOrWhiteSpace(groupSubtitle))
                    AddTextCell(groupSubtitle, Font(9, colorHex: ReportTheme.MutedTextHex),
                        null, Element.ALIGN_RIGHT, noVerticalPadding: true);
            }
            if (!string.IsNullOrWhiteSpace(title))
            {
                if (level <= 2)
                {
                    AddTextCell(title, Font(titleFontSize ?? 11f, bold: true, ReportTheme.HeaderTextHex),
                        ReportTheme.NavyLightHex, Element.ALIGN_RIGHT);
                }
                else
                {
                    AddTextCell(title, Font(titleFontSize ?? 11f, bold: true, ReportTheme.NavyHex),
                        null, Element.ALIGN_RIGHT);
                }
            }

            Image? image = null;
            if (pngBytes is { Length: > 0 })
            {
                try
                {
                    image = Image.GetInstance(pngBytes);
                    var maxWidth = _document.PageSize.Width
                        - _document.LeftMargin - _document.RightMargin - 12;
                    image.ScaleToFit(maxWidth, maxHeight);
                    image.Alignment = Element.ALIGN_CENTER;
                }
                catch
                {
                    image = null;
                }
            }
            if (image != null)
            {
                var imageCell = new PdfPCell(image)
                {
                    RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                    HorizontalAlignment = Element.ALIGN_CENTER,
                    Border = Rectangle.NO_BORDER,
                    // كتلة صورة مرحلة مضغوطة: الصورة ملاصقة
                    // لعنوانها وهامش سفلي نقطة واحدة كما في
                    // المعاينة، لا حشوة نقطتين فوقها وتحتها
                    // تنزلق بها صورة أخيرة لصفحة زائدة.
                    PaddingTop = titleFontSize.HasValue ? 0 : 2,
                    PaddingBottom = titleFontSize.HasValue ? 1 : 2,
                    PaddingLeft = 6,
                    PaddingRight = 6
                };
                table.AddCell(imageCell);
            }
            else
            {
                AddTextCell(emptyText, Font(10, colorHex: ReportTheme.MutedTextHex),
                    null, Element.ALIGN_CENTER);
            }
            if (!string.IsNullOrWhiteSpace(caption))
                AddTextCell(caption, Font(9, colorHex: ReportTheme.MutedTextHex),
                    null, Element.ALIGN_CENTER);
            _document.Add(table);
        }

        /// <summary>
        /// شبكة صور بعمودين: كل خلية تعليق قصير فوق صورتها،
        /// والصف لا ينكسر عبر الصفحات. الصورة أكبر من العرض
        /// الرأسي المضغوط وتسع الصفحة ست صور.
        /// </summary>
        public void AddPhotoGrid(
            IReadOnlyList<(string Title, byte[]? Bytes, string EmptyText, float MaxHeight, float TitleSize)> photos,
            int columns = 2)
        {
            columns = Math.Clamp(columns, 1, 3);
            var table = new PdfPTable(columns)
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                WidthPercentage = 100,
                SpacingBefore = 2,
                SpacingAfter = 4
            };
            table.SetWidths(Enumerable.Repeat(1f, columns).ToArray());
            var cellWidth = (_document.PageSize.Width
                - _document.LeftMargin - _document.RightMargin) / columns - 12;
            foreach (var photo in photos)
            {
                var cell = new PdfPCell
                {
                    RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                    Border = Rectangle.NO_BORDER,
                    PaddingTop = 3,
                    PaddingBottom = 3,
                    PaddingLeft = 4,
                    PaddingRight = 4,
                    HorizontalAlignment = Element.ALIGN_CENTER
                };
                cell.AddElement(new Paragraph(FixBidi(photo.Title),
                    Font(photo.TitleSize, bold: true, ReportTheme.NavyHex))
                {
                    Alignment = Element.ALIGN_CENTER,
                    Leading = photo.TitleSize * 1.35f,
                    SpacingAfter = 2
                });
                Image? image = null;
                if (photo.Bytes is { Length: > 0 })
                {
                    try
                    {
                        image = Image.GetInstance(photo.Bytes);
                        image.ScaleToFit(cellWidth, photo.MaxHeight);
                        image.Alignment = Element.ALIGN_CENTER;
                    }
                    catch { image = null; }
                }
                if (image != null)
                    cell.AddElement(image);
                else
                    cell.AddElement(new Paragraph(FixBidi(photo.EmptyText),
                        Font(9, colorHex: ReportTheme.MutedTextHex))
                    { Alignment = Element.ALIGN_CENTER, Leading = 13 });
                table.AddCell(cell);
            }
            var remainder = photos.Count % columns;
            if (remainder != 0)
            {
                for (var i = remainder; i < columns; i++)
                    table.AddCell(new PdfPCell
                    {
                        Border = Rectangle.NO_BORDER,
                        Padding = 0
                    });
            }
            _document.Add(table);
        }

        public void Finish()
        {
            if (_finished) return;
            _finished = true;
            _document.Close();
        }

        public void Dispose()
        {
            try { Finish(); } catch { /* إغلاق فقط */ }
            _document.Dispose();
        }

        private PdfPTable SingleCellTable(string text, string fillHex, string textHex, bool bold, float size)
        {
            var table = new PdfPTable(1)
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                WidthPercentage = 100
            };
            table.AddCell(MakeCell(text, Font(size, bold, textHex), fillHex, Element.ALIGN_RIGHT));
            return table;
        }

        private PdfPCell MakeCell(string text, Font font, string? fillHex, int alignment,
            bool compactPhoto = false)
        {
            // Leading صريح واسع: بدونه تتداخل سطور الرأس الملفوفة
            // وتُقصّ في الخلية (ملاحظة بصرية 2026-12-13).
            // كتلة صورة المرحلة المضغوطة استثناء محسوب: سطر واحد
            // قصير بتباعد 1.35 وحشوة 2، على قدر عنوان المعاينة،
            // حتى تسع الصفحة أربع صور كما في المعاينة.
            var phrase = new Phrase(FixBidi(text), font)
            {
                // مستند صور العميل: تباعد 1.46 = ارتفاع سطر
                // خلية المعاينة (خط+6 DIP) على قدر خط PDF.
                Leading = font.Size * (compactPhoto ? 1.35f
                    : _compactPhotoDocument ? 1.46f
                    : _preserveReceiptLayout ? 1.65f
                    : _compactPortrait ? (font.IsBold() ? 1.45f : 1.4f)
                    : font.IsBold() ? 1.95f : 1.7f)
            };
            var cell = new PdfPCell(phrase)
            {
                RunDirection = PdfWriter.RUN_DIRECTION_RTL,
                // iText يعكس دلالة المحاذاة داخل خلية RTL: ALIGN_RIGHT يظهر
                // شمالًا فعليًا وALIGN_LEFT يظهر يمينًا (مؤكد بصريًا
                // 2026-12-13). نعكس هنا مرة واحدة حتى تبقى دلالة
                // المستدعين فيزيائية: RIGHT تعني بداية من اليمين.
                HorizontalAlignment = _preserveReceiptLayout
                    ? alignment
                    : alignment switch
                    {
                        Element.ALIGN_RIGHT => Element.ALIGN_LEFT,
                        Element.ALIGN_LEFT => Element.ALIGN_RIGHT,
                        _ => alignment
                    },
                VerticalAlignment = Element.ALIGN_MIDDLE,
                // حشوة عنوان الصورة المضغوطة 1.5 نقطة = حشوة
                // فقرة العنوان في المعاينة (2 DIP) تمامًا.
                // حشوة خلية مستند صور العميل 3.75 نقطة = حشوة
                // خلية المعاينة الرأسية (5 DIP) تمامًا.
                PaddingTop = compactPhoto ? 1.5f
                    : _compactPhotoDocument ? 3.75f
                    : _preserveReceiptLayout ? 6 : _compactPortrait ? 3.5f : 7,
                PaddingBottom = compactPhoto ? 1.5f
                    : _compactPhotoDocument ? 3.75f
                    : _preserveReceiptLayout ? 6 : _compactPortrait ? 3.5f : 7,
                PaddingLeft = _compactPortrait ? 4.5f : 6,
                PaddingRight = _compactPortrait ? 4.5f : 6,
                BorderColor = ThemedColor(ReportTheme.BorderHex),
                BorderWidth = 0.5f
            };
            if (fillHex != null)
                cell.BackgroundColor = ThemedColor(fillHex);
            return cell;
        }


        // مقاطع لاتينية/رقمية داخل نص عربي (أكواد فواتير وتواريخ) تُحاط
        // بعلامة LRM حتى لا ينعكس ترتيبها في تشكيل iText.
        private static readonly System.Text.RegularExpressions.Regex LtrToken =
            new("[A-Za-z0-9]+(?:[-/.:,][A-Za-z0-9]+)*",
                System.Text.RegularExpressions.RegexOptions.Compiled);

        internal static string FixBidi(string? text)
            => string.IsNullOrEmpty(text) ? string.Empty
               : LtrToken.Replace(text, m => "\u200E" + m.Value + "\u200E");

        /// <summary>
        /// كل ألوان المستند تمر من هنا: في وضع التدرج الرمادي تتحول
        /// بنفس إضاءتها قبل التحليل، وفي الملون تبقى كما هي تمامًا.
        /// </summary>
        private BaseColor ThemedColor(string? hex)
            => ParseColor(_grayscale && hex != null
                ? PrintOptions.GrayscaleHex(hex) : hex);

        internal static BaseColor ParseColor(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return BaseColor.Black;
            var h = hex.TrimStart('#');
            if (h.Length != 6) return BaseColor.Black;
            return new BaseColor(
                Convert.ToInt32(h.Substring(0, 2), 16),
                Convert.ToInt32(h.Substring(2, 2), 16),
                Convert.ToInt32(h.Substring(4, 2), 16));
        }

        // خط عربي من نظام التشغيل مضمّن جزئيًا: Tahoma/Arial على Windows
        // (خطا نظام يدعمان العربية)، وبدائل لينكس للاختبار فقط لا تُشحن.
        // لا خط مجهول الترخيص يُوزَّع مع البرنامج.
        private static (BaseFont Regular, BaseFont Bold) LoadFonts(string? fontFilePath, bool legacyFontOrder = false)
        {
            var regular = FindFont(fontFilePath, bold: false, legacyFontOrder);
            var bold = FindFont(fontFilePath, bold: true, legacyFontOrder) ?? regular!;
            if (regular == null)
            {
                // آخر ملاذ: خط PDF قياسي — العربية قد لا تتشكل؛ يُوثَّق ولا يُخفى.
                var helvetica = BaseFont.CreateFont(BaseFont.HELVETICA, BaseFont.CP1252, BaseFont.NOT_EMBEDDED);
                return (helvetica, helvetica);
            }
            return (regular, bold);
        }

        private static BaseFont? FindFont(string? fontFilePath, bool bold, bool legacyFontOrder = false)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(fontFilePath))
                candidates.Add(fontFilePath);

            var windowsFonts = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
            candidates.Add(Path.Combine(windowsFonts, bold ? "tahomabd.ttf" : "tahoma.ttf"));
            candidates.Add(Path.Combine(windowsFonts, bold ? "arialbd.ttf" : "arial.ttf"));
            // بديل لينكس للاختبار فقط: DejaVu أولًا لأنه يغطي العربية
            // واللاتينية و«/» معًا — جرّبنا Noto Sans Arabic فاختفت
            // الأكواد والشرطات من التواريخ (تحقق بصري 2026-12-13).
            // ثقل بولد DejaVu يُعالج بأحجام أصغر وصفوف إجمالي بلا بولد.
            // على Windows يبقى Tahoma/Arial كما هو.
            var noto = bold
                ? "/usr/share/fonts/truetype/noto/NotoSansArabic-Bold.ttf"
                : "/usr/share/fonts/truetype/noto/NotoSansArabic-Regular.ttf";
            var dejavu = bold
                ? "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
                : "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf";
            candidates.Add(dejavu);
            candidates.Add(noto);

            foreach (var path in candidates)
            {
                if (!File.Exists(path)) continue;
                try
                {
                    var font = BaseFont.CreateFont(path, BaseFont.IDENTITY_H, BaseFont.EMBEDDED);
                    font.Subset = true;
                    return font;
                }
                catch
                {
                    // جرّب المرشح التالي
                }
            }
            return null;
        }

        private sealed class HeaderFooterEvent : PdfPageEventHelper
        {
            private readonly BaseFont _regular;
            private readonly BaseFont _bold;
            private readonly string _footerText;
            private PdfTemplate? _totalTemplate;

            public string OfficeName = string.Empty;
            public string Title = string.Empty;
            public List<string> MetaLines = new();

            private readonly bool _pageFrame;
            private readonly bool _preserveReceiptLayout;
            private readonly bool _grayscale;
            private readonly bool _compactPortrait;

            public HeaderFooterEvent(BaseFont regular, BaseFont bold, string footerText,
                bool pageFrame = false, bool preserveReceiptLayout = false,
                bool grayscale = false, bool compactPortrait = false)
            {
                _regular = regular;
                _bold = bold;
                _footerText = footerText;
                _pageFrame = pageFrame;
                _preserveReceiptLayout = preserveReceiptLayout;
                _grayscale = grayscale;
                _compactPortrait = compactPortrait;
            }

            // الترويسة والتذييل وإطار الصفحة وخط الفصل ورقم الصفحات:
            // كلها تمر من هنا فتتدرج رماديًا مع باقي المستند.
            private BaseColor ThemedColor(string? hex)
                => ParseColor(_grayscale && hex != null
                    ? PrintOptions.GrayscaleHex(hex) : hex);

            public override void OnOpenDocument(PdfWriter writer, Document document)
                => _totalTemplate = writer.DirectContent.CreateTemplate(40, 14);

            public override void OnEndPage(PdfWriter writer, Document document)
            {
                var cb = writer.DirectContent;
                if (_pageFrame)
                {
                    // برواز مزدوج داخل هامش طباعة آمن (~10مم من الحافة)
                    // حتى لا يُقصّ على أي طابعة A4.
                    var w = document.PageSize.Width;
                    var h = document.PageSize.Height;
                    cb.SetColorStroke(ThemedColor(ReportTheme.NavyHex));
                    cb.SetLineWidth(1.4f);
                    cb.Rectangle(28, 28, w - 56, h - 56);
                    cb.Stroke();
                    cb.SetLineWidth(0.5f);
                    cb.Rectangle(34, 34, w - 68, h - 68);
                    cb.Stroke();
                }
                var right = document.PageSize.Width - document.RightMargin;
                var left = document.LeftMargin;
                // المضغوط: ترويسة أقصر (مكتب أصغر وعنوان رئيسي
                // أبرز)؛ أرقامها هي نفسها في HeaderTopMargin.
                var top = document.PageSize.Height - (_compactPortrait ? 34 : 42);

                var y = top;
                if (!string.IsNullOrWhiteSpace(OfficeName))
                {
                    DrawRtl(cb, OfficeName, _bold, _compactPortrait ? 12 : 14, ReportTheme.NavyHex, right, y, width: _preserveReceiptLayout ? 520 : right - left);
                    y -= _compactPortrait ? 17 : 22;
                }
                if (!string.IsNullOrWhiteSpace(Title))
                {
                    DrawRtl(cb, Title, _bold, _compactPortrait ? 13 : 12, ReportTheme.NavyHex, right, y, width: _preserveReceiptLayout ? 520 : right - left);
                    y -= _compactPortrait ? 19 : 18;
                }
                // كل أسطر البيانات تُرسم؛ كان Take(5) يسقط ما زاد
                // صامتًا. الإيصال المعتمد يبقى كما هو حرفيًا بسقفه
                // ومقاسه الأصليين (وهو لا يعبّئ أسطر بيانات أصلًا).
                var metaLines = _preserveReceiptLayout
                    ? MetaLines.Take(5).ToList()
                    : MetaLines;
                var (metaFont, metaRow) = _preserveReceiptLayout
                    ? (8.5f, 12f)
                    : MetaLayout(metaLines.Count,
                        document.PageSize.Width > document.PageSize.Height,
                        _compactPortrait);
                foreach (var line in metaLines)
                {
                    DrawRtl(cb, line, _regular, metaFont, ReportTheme.MutedTextHex, right, y, width: _preserveReceiptLayout ? 520 : right - left);
                    y -= metaRow;
                }
                cb.SetColorStroke(ThemedColor(ReportTheme.NavyHex));
                cb.SetLineWidth(1);
                cb.MoveTo(left, y + 4);
                cb.LineTo(right, y + 4);
                cb.Stroke();

                // موضع ثابت قرب الحافة؛ اشتقاقه من الهامش كان يرفعه
                // معه فلا تتسع الفجوة بين المحتوى والتذييل.
                var footerY = _pageFrame ? 42 : _compactPortrait ? 20 : 26;
                DrawRtl(cb, _footerText, _regular, 8, ReportTheme.MutedTextHex, right, footerY, width: 320);
                var pageText = $"صفحة {writer.PageNumber} من ";
                DrawRtl(cb, pageText, _regular, 8, ReportTheme.MutedTextHex, left + 84, footerY, width: 84);
                if (_totalTemplate != null)
                {
                    // الإيصال المعتمد كما هو؛ غيره: الرقم ملاصق لنص
                    // «صفحة X من» بدل انفصاله في أقصى الشمال.
                    var templateX = _preserveReceiptLayout
                        ? left
                        : left + 30;
                    // خط أساس القالب أعلى من نص التذييل المرسوم
                    // بعمود؛ خفضه حتى يستوي الرقم مع «صفحة X من»
                    cb.AddTemplate(_totalTemplate, templateX,
                        _preserveReceiptLayout ? footerY : footerY - 6);
                }
            }

            public override void OnCloseDocument(PdfWriter writer, Document document)
            {
                if (_totalTemplate == null) return;
                _totalTemplate.BeginText();
                _totalTemplate.SetFontAndSize(_regular, 8);
                _totalTemplate.SetColorFill(ThemedColor(ReportTheme.MutedTextHex));
                _totalTemplate.ShowText((writer.PageNumber - 1).ToString());
                _totalTemplate.EndText();
            }

            private void DrawRtl(PdfContentByte cb, string text, BaseFont font,
                float size, string colorHex, float rightX, float y, float width = 520)
            {
                var column = new ColumnText(cb);
                column.RunDirection = PdfWriter.RUN_DIRECTION_RTL;
                column.SetSimpleColumn(rightX - width, y - 20, rightX, y + 8);
                var p = new Paragraph(FixBidi(text), new iTextSharp.text.Font(font, size, iTextSharp.text.Font.NORMAL, ThemedColor(colorHex)))
                {
                    Alignment = _preserveReceiptLayout ? Element.ALIGN_RIGHT : Element.ALIGN_LEFT,
                    Leading = size * (_compactPortrait ? 1.35f : 1.5f)
                };
                column.AddElement(p);
                column.Go();
            }
        }
    }
}
