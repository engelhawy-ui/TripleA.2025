using System;
using System.Collections.Generic;
using System.Globalization;

namespace SimpleAccountingAppNew.Services.Export
{
    /// <summary>وضع ألوان الطباعة: ملوّن كما هو، أو تدرج رمادي.</summary>
    public enum PrintColorMode
    {
        Color,
        Grayscale
    }

    /// <summary>اتجاه الورقة عند الطباعة.</summary>
    public enum PrintOrientationChoice
    {
        Portrait,
        Landscape
    }

    /// <summary>مقاس الورقة عند الطباعة (الأبعاد في PrintPaperChoiceExtensions).</summary>
    public enum PrintPaperChoice
    {
        A4,
        A5,
        Letter
    }

    /// <summary>
    /// أبعاد مقاسات الورق بالنقاط (نقطة = 1/72 بوصة، وحدة PDF)
    /// وبالبوصة، في الاتجاه العمودي أساسًا؛ الأفقي يبدّل العرض والارتفاع.
    /// A4 = ‏210×297 مم، A5 = ‏148×210 مم، Letter = ‏8.5×11 بوصة.
    /// </summary>
    public static class PrintPaperChoiceExtensions
    {
        /// <summary>عرض الورقة بالنقاط في الاتجاه العمودي.</summary>
        public static double WidthPoints(this PrintPaperChoice paper) => paper switch
        {
            PrintPaperChoice.A4 => 210.0 / 25.4 * 72.0,     // ≈ 595.28
            PrintPaperChoice.A5 => 148.0 / 25.4 * 72.0,     // ≈ 419.53
            PrintPaperChoice.Letter => 8.5 * 72.0,          // 612
            _ => throw new ArgumentOutOfRangeException(nameof(paper), paper,
                "مقاس ورق غير معروف.")
        };

        /// <summary>ارتفاع الورقة بالنقاط في الاتجاه العمودي.</summary>
        public static double HeightPoints(this PrintPaperChoice paper) => paper switch
        {
            PrintPaperChoice.A4 => 297.0 / 25.4 * 72.0,     // ≈ 841.89
            PrintPaperChoice.A5 => 210.0 / 25.4 * 72.0,     // ≈ 595.28
            PrintPaperChoice.Letter => 11.0 * 72.0,         // 792
            _ => throw new ArgumentOutOfRangeException(nameof(paper), paper,
                "مقاس ورق غير معروف.")
        };

        /// <summary>عرض الورقة بالبوصة في الاتجاه العمودي.</summary>
        public static double WidthInches(this PrintPaperChoice paper)
            => paper.WidthPoints() / 72.0;

        /// <summary>ارتفاع الورقة بالبوصة في الاتجاه العمودي.</summary>
        public static double HeightInches(this PrintPaperChoice paper)
            => paper.HeightPoints() / 72.0;

        /// <summary>أبعاد الورقة بالنقاط مع مراعاة الاتجاه المختار.</summary>
        public static (double WidthPoints, double HeightPoints) SizePoints(
            this PrintPaperChoice paper, PrintOrientationChoice orientation)
            => orientation == PrintOrientationChoice.Landscape
                ? (paper.HeightPoints(), paper.WidthPoints())
                : (paper.WidthPoints(), paper.HeightPoints());

        /// <summary>أبعاد الورقة بالبوصة مع مراعاة الاتجاه المختار.</summary>
        public static (double WidthInches, double HeightInches) SizeInches(
            this PrintPaperChoice paper, PrintOrientationChoice orientation)
        {
            var (width, height) = paper.SizePoints(orientation);
            return (width / 72.0, height / 72.0);
        }
    }

    /// <summary>
    /// خيارات مهمة طباعة واحدة كما يختارها المستخدم في نافذة الطباعة:
    /// طابعة وعدد نسخ واتجاه ومقاس ورق وملاءمة للصفحة ووضع ألوان.
    /// كائن قابل للتعديل ليرتبط بعناصر النافذة مباشرة، والتحقق منه
    /// (Validate) نقي بلا أي اتصال بطابعة.
    /// </summary>
    public sealed class PrintJobOptions
    {
        /// <summary>اسم الطابعة كما يعرفه النظام؛ مطلوب عند الطباعة الفعلية.</summary>
        public string? PrinterName { get; set; }

        /// <summary>عدد النسخ (1 إلى 99).</summary>
        public int Copies { get; set; } = 1;

        public PrintOrientationChoice Orientation { get; set; }
            = PrintOrientationChoice.Portrait;

        public PrintPaperChoice Paper { get; set; } = PrintPaperChoice.A4;

        /// <summary>ملاءمة المحتوى لمقاس الورقة المختار.</summary>
        public bool FitToPage { get; set; } = true;

        public PrintColorMode ColorMode { get; set; } = PrintColorMode.Color;

        /// <summary>هل الخيارات صالحة للطباعة؟ (Validate فارغة)</summary>
        public bool IsValid => Validate().Count == 0;

        /// <summary>
        /// التحقق من الخيارات ورسائل عربية جاهزة للعرض؛ قائمة فارغة
        /// تعني صالحة. الطابعة مطلوبة لأن هذه خيارات طباعة فعلية لا
        /// معاينة فقط.
        /// </summary>
        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(PrinterName))
                errors.Add("اختر طابعة أولًا قبل الطباعة.");
            if (Copies < 1 || Copies > 99)
                errors.Add("عدد النسخ يجب أن يكون بين 1 و99.");
            if (!Enum.IsDefined(typeof(PrintOrientationChoice), Orientation))
                errors.Add("اتجاه الورقة غير معروف.");
            if (!Enum.IsDefined(typeof(PrintPaperChoice), Paper))
                errors.Add("مقاس الورقة غير معروف.");
            if (!Enum.IsDefined(typeof(PrintColorMode), ColorMode))
                errors.Add("وضع الألوان غير معروف.");
            return errors;
        }
    }

    /// <summary>
    /// دوال نقية لخيارات الطباعة: تحويل لون لتدرج رمادي، واختيار
    /// الطابعة الافتراضية من قائمة أسماء. لا تلمس نظامًا ولا طابعة،
    /// فتُختبر وحدها.
    /// </summary>
    public static class PrintOptions
    {
        /// <summary>
        /// تحويل لون سداسي (#RRGGBB أو RRGGBB أو #RGB) إلى تدرج رمادي
        /// بنفس الإضاءة المدركة (luminance ‏Rec. 601:
        /// ‏0.299R + 0.587G + 0.114B)، فيبقى الأبيض أبيض والأسود
        /// أسود وتتساوى القنوات الثلاث. الإخراج #RRGGBB بحروف كبيرة.
        /// نص لا يُقرأ كلون يُعاد كما هو دون تغيير، حتى لا تُسقط
        /// الطباعة قيمة غريبة مرت من سمة أو مستدعٍ.
        /// </summary>
        public static string GrayscaleHex(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex))
                return hex;

            var h = hex.Trim().TrimStart('#');
            int r, g, b;
            if (h.Length == 3)
            {
                if (!TryParseChannel(h[0].ToString() + h[0], out r) ||
                    !TryParseChannel(h[1].ToString() + h[1], out g) ||
                    !TryParseChannel(h[2].ToString() + h[2], out b))
                    return hex;
            }
            else if (h.Length == 6)
            {
                if (!TryParseChannel(h.Substring(0, 2), out r) ||
                    !TryParseChannel(h.Substring(2, 2), out g) ||
                    !TryParseChannel(h.Substring(4, 2), out b))
                    return hex;
            }
            else
            {
                return hex;
            }

            var gray = (int)Math.Round(0.299 * r + 0.587 * g + 0.114 * b,
                MidpointRounding.AwayFromZero);
            gray = Math.Clamp(gray, 0, 255);
            return $"#{gray:X2}{gray:X2}{gray:X2}";
        }

        /// <summary>اللون كما سيُطبع في الوضع المختار: رماديًا أو كما هو.</summary>
        public static string ApplyColorMode(string hex, PrintColorMode mode)
            => mode == PrintColorMode.Grayscale ? GrayscaleHex(hex) : hex;

        /// <summary>
        /// اختيار الطابعة الافتراضية من قائمة أسماء النظام: الافتراضية
        /// إن وُجدت في القائمة (مطابقة بلا حساسية لحالة الحروف كما في
        /// Windows، ويُعاد الاسم بصيغته في القائمة)، وإلا أول طابعة
        /// في القائمة، وإلا null عند قائمة فارغة. الأسماء الفارغة في
        /// القائمة تُتخطى.
        /// </summary>
        public static string? ChooseDefaultPrinter(
            IReadOnlyList<string> printers, string? systemDefault)
        {
            if (printers == null || printers.Count == 0)
                return null;

            if (!string.IsNullOrWhiteSpace(systemDefault))
            {
                var wanted = systemDefault.Trim();
                foreach (var printer in printers)
                {
                    if (!string.IsNullOrWhiteSpace(printer) &&
                        string.Equals(printer.Trim(), wanted,
                            StringComparison.OrdinalIgnoreCase))
                        return printer;
                }
            }

            foreach (var printer in printers)
            {
                if (!string.IsNullOrWhiteSpace(printer))
                    return printer;
            }
            return null;
        }

        private static bool TryParseChannel(string text, out int value)
            => int.TryParse(text, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out value);

        // ---------- تخطيط جداول المعاينة/الطباعة (نقي) ----------

        /// <summary>
        /// تطبيع أوزان أعمدة جدول المعاينة: عروض الأعمدة في
        /// ReportDocument بوحدات Excel (6..40) وتُستخدم أوزانًا نجمية
        /// (Star) في FlowDocument. النسب وحدها هي المقصودة، لذا
        /// تُعاد الأوزان بمتوسط 1 (مجموعها = عدد الأعمدة) حتى لا
        /// تعتمد النتيجة على مقياس القيم الخام، ويُفرض حد أدنى لحصة
        /// كل عمود من عرض الجدول حتى لا ينهار عمود ضيق (مثل عمود
        /// «م» بعرض 6 من مجموع 156 = ‏3.8%‎) فيلتف نصه سطرًا فوق
        /// سطر ويتمدد ارتفاع الصف بلا داعٍ. القيم غير الصالحة
        /// (صفر/سالب/NaN) تُعامل كوزن 1. قائمة فارغة تعود فارغة.
        /// </summary>
        public static IReadOnlyList<double> NormalizeColumnWeights(
            IReadOnlyList<double> widths, double minShare = 0.06)
        {
            if (widths == null || widths.Count == 0)
                return Array.Empty<double>();

            int count = widths.Count;
            // حد أدنى لا يمكن أن يبتلع الجدول كله مهما كثرت الأعمدة.
            double floor = Math.Min(Math.Max(minShare, 0), 0.9 / count);
            var shares = new double[count];
            double total = 0;
            for (int i = 0; i < count; i++)
            {
                double w = widths[i];
                if (double.IsNaN(w) || double.IsInfinity(w) || w <= 0)
                    w = 1;
                shares[i] = w;
                total += w;
            }
            for (int i = 0; i < count; i++)
                shares[i] /= total;

            // رفع ما دون الحد الأدنى وإعادة توزيع الفرق على الباقي
            // تناسبيًا، بتكرار حتى تستقر الحصص (ماء يملأ الأوعية).
            for (int pass = 0; pass < count + 2; pass++)
            {
                double deficit = 0, aboveTotal = 0;
                for (int i = 0; i < count; i++)
                {
                    if (shares[i] < floor)
                        deficit += floor - shares[i];
                    else
                        aboveTotal += shares[i] - floor;
                }
                if (deficit <= 1e-12 || aboveTotal <= 0)
                    break;
                for (int i = 0; i < count; i++)
                {
                    if (shares[i] < floor)
                        shares[i] = floor;
                    else
                        shares[i] -= deficit * (shares[i] - floor) / aboveTotal;
                }
            }

            var weights = new double[count];
            for (int i = 0; i < count; i++)
                weights[i] = shares[i] * count;
            return weights;
        }

        /// <summary>
        /// أكبر عدد أعمدة في أي جدول بالمستند (بما فيه جداول
        /// المجموعات المتداخلة)؛ صفر إن لم توجد جداول. يقرر الاتجاه
        /// الافتراضي للمعاينة كما يقرره PDF.
        /// </summary>
        public static int MaxTableColumns(ReportDocument document)
        {
            if (document == null) return 0;
            int max = 0;
            void Visit(IEnumerable<ReportSection> sections)
            {
                foreach (var section in sections)
                {
                    switch (section)
                    {
                        case TableSection table:
                            max = Math.Max(max, table.Columns.Count);
                            break;
                        case GroupSection group:
                            Visit(group.Children);
                            break;
                    }
                }
            }
            Visit(document.Sections);
            return max;
        }

        /// <summary>
        /// الاتجاه الافتراضي للمعاينة/الطباعة: أفقي للجداول العريضة
        /// (أكثر من 6 أعمدة) كما في PdfReportWriter تمامًا، وعمودي
        /// لغيرها (الإيصالات والعقود والكشوف الضيقة). اختيار افتراضي
        /// فقط؛ المستخدم يبدّله في النافذة متى شاء.
        /// </summary>
        public static PrintOrientationChoice PreferredOrientation(int maxTableColumns)
            => maxTableColumns > 6
                ? PrintOrientationChoice.Landscape
                : PrintOrientationChoice.Portrait;

        /// <summary>
        /// الاتجاه الافتراضي لمستند بعينه: الوضع المضغوط الرأسي
        /// (ReportDocument.CompactPortrait — مستخلص مقاول) يفتح
        /// عموديًا دائمًا ولو زادت أعمدته عن 6 كما في PDF تمامًا،
        /// وغيره بقاعدة عدد الأعمدة القائمة. اختيار افتراضي فقط؛
        /// المستخدم يبدّله في نافذة الطباعة متى شاء.
        /// </summary>
        public static PrintOrientationChoice PreferredOrientation(ReportDocument document)
            => document is { CompactPortrait: true }
                ? PrintOrientationChoice.Portrait
                : PreferredOrientation(MaxTableColumns(document));

        /// <summary>
        /// تقدير عدد صفوف الجدول في صفحة واحدة لغرض تكرار ترويسة
        /// الجدول الطويل في المعاينة (FlowDocument لا يكررها ذاتيًا).
        /// ارتفاع الصف التقديري: سطر وثلث تقريبًا (بعض الخلايا
        /// تلتف) بارتفاع خط+6، زائد حشوة رأسية 10 وحدود. النتيجة
        /// مقيدة بين 8 و40 حتى لا يتكرر الرأس بإفراط أو يختفي.
        /// </summary>
        public static int EstimateRowsPerPage(double contentHeightDip,
            double fontSizeDip)
        {
            if (contentHeightDip <= 0 || fontSizeDip <= 0)
                return 25;
            double rowHeight = (fontSizeDip + 6) * 1.35 + 11;
            int rows = (int)Math.Floor(contentHeightDip / rowHeight);
            return Math.Clamp(rows, 8, 40);
        }

        /// <summary>
        /// نص ترقيم الصفحات «صفحة X من Y» بقيم سليمة دائمًا:
        /// الحالية 1 على الأقل، والكلية لا تقل عن الحالية أبدًا
        /// (أثناء اكتمال التصفيح قد يسبق رقم الصفحة العدد الكلي
        /// المعلن لحظيًا، فلا يظهر «3 من 1»).
        /// </summary>
        public static string PageNumberText(int currentPage, int totalPages)
        {
            int current = Math.Max(1, currentPage);
            int total = Math.Max(current, totalPages);
            return $"صفحة {current} من {total}";
        }
    }
}
