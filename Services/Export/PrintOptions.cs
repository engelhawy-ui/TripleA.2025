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
    }
}
