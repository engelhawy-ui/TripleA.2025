// SiteWordReportWriter.Tables.cs
// جزء من SiteWordReportWriter: الفقرات والجداول وشبكة الصور وتضمينها — نُقل حرفيًا من SiteReportService.cs بلا تغيير سلوك.
using System.IO;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    using System.Globalization;
    using DocumentFormat.OpenXml;
    using DocumentFormat.OpenXml.Packaging;
    using DocumentFormat.OpenXml.Wordprocessing;
    using A = DocumentFormat.OpenXml.Drawing;
    using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
    using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

    public sealed partial class SiteWordReportWriter
    {
        private static Paragraph Heading(string text, int level, bool keepNext = false,
            double? size = null)
            => Paragraph(text, size: size ?? (level <= 1 ? 14 : 12), bold: true,
                keepNext: keepNext);

        private static Paragraph Paragraph(
            string text, double size, bool bold = false, bool centered = false, bool muted = false,
            string? colorHex = null, bool keepNext = false)
        {
            var runProperties = new RunProperties(
                new RunFonts
                {
                    Ascii = FontName,
                    HighAnsi = FontName,
                    ComplexScript = FontName,
                    EastAsia = FontName
                });
            if (bold)
            {
                runProperties.AppendChild(new Bold());
                runProperties.AppendChild(new BoldComplexScript());
            }
            if (muted)
                runProperties.AppendChild(new Color { Val = ReportTheme.MutedTextHex.TrimStart('#') });
            else if (colorHex != null)
                runProperties.AppendChild(new Color { Val = colorHex });
            var halfPoints = Math.Max(1, (int)Math.Round(size * 2))
                .ToString(CultureInfo.InvariantCulture);
            runProperties.AppendChild(new FontSize { Val = halfPoints });
            runProperties.AppendChild(new FontSizeComplexScript { Val = halfPoints });
            runProperties.AppendChild(new RightToLeftText());
            runProperties.AppendChild(new ComplexScript());

            var paragraph = new Paragraph();
            var markProperties = new ParagraphMarkRunProperties();
            foreach (var child in runProperties.ChildElements)
                markProperties.AppendChild(child.CloneNode(true));
            var paragraphProperties = new ParagraphProperties();
            // عنوان لا يتيتم أسفل صفحة وصورته في التالية
            if (keepNext)
                paragraphProperties.AppendChild(new KeepNext());
            paragraphProperties.Append(
                new BiDi(),
                new SpacingBetweenLines { After = "100" },
                // Start لا Right: مع w:bidi تنعكس Right في بعض
                // العارضات فتبدأ العربية من الشمال (تحقق بصري 2026-12-13).
                new Justification
                {
                    Val = centered ? JustificationValues.Center : JustificationValues.Start
                },
                markProperties);
            paragraph.AppendChild(paragraphProperties);

            var run = new Run(runProperties);
            var normalized = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            var lines = normalized.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    run.AppendChild(new Break());
                if (lines[i].Length > 0)
                    run.AppendChild(new Text(lines[i]) { Space = SpaceProcessingModeValues.Preserve });
            }
            paragraph.AppendChild(run);
            return paragraph;
        }

        private static Table BuildTable(
            IReadOnlyList<string> headers, IReadOnlyList<string[]> rows, IReadOnlyList<bool>? boldRows)
        {
            var table = new Table();
            table.AppendChild(new TableProperties(
                new BiDiVisual(),
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableBorders(
                    new TopBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new RightBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" })));

            var headerRow = new TableRow();
            // رأس الجدول يتكرر أعلى كل صفحة يمتد إليها الجدول
            // (w:tblHeader) كما في PDF/HTML، لا يظهر مرة واحدة.
            headerRow.AppendChild(new TableRowProperties(new TableHeader()));
            foreach (var header in headers)
                headerRow.AppendChild(Cell(header, bold: true, white: true, fill: "2C3E50", centered: true));
            table.AppendChild(headerRow);

            for (var r = 0; r < rows.Count; r++)
            {
                var row = new TableRow();
                var bold = boldRows != null && r < boldRows.Count && boldRows[r];
                if (rows[r].Length == 1 && headers.Count > 1)
                {
                    // صف ملاحظة يمتد على عرض الجدول.
                    var cell = Cell(rows[r][0], bold: false, white: false, fill: null, centered: false);
                    cell.GetFirstChild<TableCellProperties>()!
                        .AppendChild(new GridSpan { Val = headers.Count });
                    row.AppendChild(cell);
                }
                else
                {
                    foreach (var value in rows[r])
                        row.AppendChild(Cell(value, bold, white: false, fill: null, centered: false));
                }
                table.AppendChild(row);
            }

            return table;
        }

        private static TableCell Cell(string text, bool bold, bool white, string? fill, bool centered)
        {
            var properties = new TableCellProperties();
            if (fill != null)
                properties.AppendChild(new Shading
                {
                    Val = ShadingPatternValues.Clear,
                    Color = "auto",
                    Fill = fill
                });

            var paragraph = Paragraph(text ?? string.Empty, size: 10.5, bold: bold, centered: centered,
                colorHex: white ? "FFFFFF" : null);
            return new TableCell(properties, paragraph);
        }

        /// <summary>مكانا توقيع وختم فارغان بإطار في Word.</summary>
        private static Table BuildSignatureTable(SignatureSection signature)
        {
            var table = new Table();
            table.AppendChild(new TableProperties(
                new BiDiVisual(),
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableBorders(
                    new TopBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new RightBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" },
                    new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "B4C2D1" })));
            var row = new TableRow();
            foreach (var label in new[] { signature.SignatureLabel, signature.StampLabel })
            {
                var cell = new TableCell();
                cell.AppendChild(Paragraph(label, size: 11, bold: true));
                cell.AppendChild(Paragraph("\u00A0", size: 28));
                row.AppendChild(cell);
            }
            table.AppendChild(row);
            return table;
        }

        /// <summary>جدول صور بعمودين في Word على قدر PDF.</summary>
        private Table BuildPhotoGridTable(MainDocumentPart mainPart, GroupSection group)
        {
            var columns = Math.Clamp(group.Columns, 1, 3);
            var table = new Table();
            table.AppendChild(new TableProperties(
                new BiDiVisual(),
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableBorders(
                    new TopBorder { Val = BorderValues.Nil },
                    new LeftBorder { Val = BorderValues.Nil },
                    new BottomBorder { Val = BorderValues.Nil },
                    new RightBorder { Val = BorderValues.Nil },
                    new InsideHorizontalBorder { Val = BorderValues.Nil },
                    new InsideVerticalBorder { Val = BorderValues.Nil })));
            var images = group.Children.OfType<ImageSection>().ToList();
            for (var start = 0; start < images.Count; start += columns)
            {
                var row = new TableRow();
                foreach (var image in images.Skip(start).Take(columns))
                {
                    var cell = new TableCell();
                    cell.AppendChild(Paragraph(image.Title, size: 10, bold: true,
                        centered: true, keepNext: true));
                    if (!image.HasImage || !TryAppendImage(cell, mainPart,
                            image.PngBytes!, image.MaxHeightPt,
                            maxWidthCm: 15.5 / columns))
                        cell.AppendChild(Paragraph(image.EmptyText, size: 10,
                            centered: true, muted: true));
                    row.AppendChild(cell);
                }
                while (row.ChildElements.OfType<TableCell>().Count() < columns)
                    row.AppendChild(new TableCell(Paragraph(string.Empty, size: 10)));
                table.AppendChild(row);
            }
            return table;
        }

        // ----- تضمين الصور -----

        private bool TryAppendImage(OpenXmlCompositeElement body,
            MainDocumentPart mainPart, byte[] bytes,
            double? maxHeightPt = null, double maxWidthCm = 15.5)
        {
            var partType = DetectImagePartType(bytes);
            if (partType == null)
                return false;
            try
            {
                var imagePart = mainPart.AddImagePart(partType.Value);
                using (var imageStream = new MemoryStream(bytes))
                    imagePart.FeedData(imageStream);
                var relationshipId = mainPart.GetIdOfPart(imagePart);

                var (widthPx, heightPx) = ReadImageSize(bytes);
                // عرض أقصى 15.5سم وارتفاع أقصى 20سم مع حفظ النسبة (EMU: 360000/سم).
                long maxWidthEmu = (long)(maxWidthCm * 360000);
                // ارتفاع الصورة المضبوط بالنقطة (EMU: 12700/نقطة)
                long maxHeightEmu = maxHeightPt.HasValue
                    ? (long)(maxHeightPt.Value * 12700)
                    : 7200000;
                long widthEmu = maxWidthEmu;
                long heightEmu = widthPx > 0 && heightPx > 0
                    ? (long)(maxWidthEmu * (double)heightPx / widthPx)
                    : maxWidthEmu * 3 / 4;
                if (heightEmu > maxHeightEmu)
                {
                    widthEmu = (long)(widthEmu * (double)maxHeightEmu / heightEmu);
                    heightEmu = maxHeightEmu;
                }

                var element = new Drawing(
                    new DW.Inline(
                        new DW.Extent { Cx = widthEmu, Cy = heightEmu },
                        new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
                        new DW.DocProperties { Id = _nextDrawingId++, Name = "SitePhoto" },
                        new DW.NonVisualGraphicFrameDrawingProperties(
                            new A.GraphicFrameLocks { NoChangeAspect = true }),
                        new A.Graphic(
                            new A.GraphicData(
                                new PIC.Picture(
                                    new PIC.NonVisualPictureProperties(
                                        new PIC.NonVisualDrawingProperties { Id = 0, Name = "SitePhoto" },
                                        new PIC.NonVisualPictureDrawingProperties()),
                                    new PIC.BlipFill(
                                        new A.Blip { Embed = relationshipId },
                                        new A.Stretch(new A.FillRectangle())),
                                    new PIC.ShapeProperties(
                                        new A.Transform2D(
                                            new A.Offset { X = 0, Y = 0 },
                                            new A.Extents { Cx = widthEmu, Cy = heightEmu }),
                                        new A.PresetGeometry(new A.AdjustValueList())
                                            { Preset = A.ShapeTypeValues.Rectangle })))
                            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
                    {
                        DistanceFromTop = 0,
                        DistanceFromBottom = 0,
                        DistanceFromLeft = 0,
                        DistanceFromRight = 0
                    });

                var paragraph = new Paragraph();
                paragraph.AppendChild(new ParagraphProperties(
                    new Justification { Val = JustificationValues.Center }));
                paragraph.AppendChild(new Run(element));
                body.AppendChild(paragraph);
                return true;
            }
            catch
            {
                return false; // صورة تالفة: يظهر تصريح «غير متوفرة» بدل انهيار التقرير
            }
        }
    }
}
