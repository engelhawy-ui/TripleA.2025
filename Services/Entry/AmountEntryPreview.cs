// AmountEntryPreview.cs
// معاينة مبلغ التسجيل أثناء الكتابة: المستخدم يكتب
// بأي أرقام (عربية مشرقية ٠-٩، فارسية ۰-۹، أو غربية) وبأي فاصل،
// والمعاينة تعرض فورًا ما سيُسجَّل فعلًا: القيمة مجمّعة الآلاف
// برقمين عشريين، وبصورتها العربية، مع تنبيه رتبة مقدار يمسك
// خطأ الصفر الزائد/الناقص قبل الحفظ لا بعده.
//
// منطق نقي بلا WPF وبلا قاعدة بيانات: الشاشة تمرر نص الخانة
// عند كل تغيير وتعرض الناتج، والحفظ نفسه يبقى بمساره الأصلي.
// القراءة نفسها تفوّض MoneyTextParser القائم حتى لا تتفرع قواعد
// قبول المبلغ بين المعاينة والحفظ — ما تراه هو ما يُحفظ حرفيًا.
using System.Globalization;
using System.Text;

namespace SimpleAccountingAppNew.Services.Entry
{
    /// <summary>حالة معاينة مبلغ أثناء الكتابة.</summary>
    public enum AmountPreviewState
    {
        /// <summary>خانة فارغة — لا معاينة ولا خطأ.</summary>
        Empty,

        /// <summary>نص لا يُقرأ مبلغًا بعد (كتابة جارية أو حروف).</summary>
        Unreadable,

        /// <summary>مبلغ مقروء جاهز للعرض.</summary>
        Ready
    }

    /// <summary>
    /// نتيجة المعاينة: القيمة المقروءة، وعرضها المجمّع، وعرضها
    /// بالأرقام العربية المشرقية، وتنبيه رتبة المقدار إن وجد.
    /// </summary>
    public sealed record AmountPreview(
        AmountPreviewState State,
        decimal? Value,
        string GroupedText,
        string ArabicDigitsText,
        string? MagnitudeHint)
    {
        public static readonly AmountPreview Empty =
            new(AmountPreviewState.Empty, null, string.Empty,
                string.Empty, null);

        public static readonly AmountPreview Unreadable =
            new(AmountPreviewState.Unreadable, null, string.Empty,
                string.Empty, "المبلغ غير مقروء بعد — أرقام فقط وفاصلة عشرية واحدة.");
    }

    public static class AmountEntryPreview
    {
        /// <summary>
        /// معاينة نص مبلغ كما كُتب: أرقام عربية/فارسية/غربية
        /// مختلطة، فاصلة آلاف عربية ٬ أو غربية، وعلامة عشرية
        /// ٫ أو نقطة أو فاصلة — بنفس قواعد MoneyTextParser.
        /// </summary>
        public static AmountPreview Preview(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return AmountPreview.Empty;

            decimal? value = MoneyTextParser.TryParse(text);
            if (!value.HasValue)
                return AmountPreview.Unreadable;

            string grouped = FormatGrouped(value.Value);
            return new AmountPreview(
                AmountPreviewState.Ready,
                value.Value,
                grouped,
                ToArabicDigits(grouped),
                MagnitudeHint(value.Value));
        }

        /// <summary>
        /// تحويل أي أرقام عربية/فارسية في نص إلى غربية مع توحيد
        /// الفاصلين العربيين (٫ عشرية، ٬ آلاف) — لخانات المبلغ
        /// التي تريد تطبيع ما كتبه المستخدم عند مغادرة الخانة.
        /// يفوّض ArabicTextNormalizer الموحد، لا نسخة ثانية.
        /// </summary>
        public static string NormalizeTypedDigits(string? text) =>
            string.IsNullOrEmpty(text)
                ? string.Empty
                : ArabicTextNormalizer.NormalizeDigits(
                    text, arabicDecimalSeparators: true);

        /// <summary>عرض مبلغ مجمّع الآلاف برقمين عشريين دائمًا (11,200.50).</summary>
        public static string FormatGrouped(decimal value) =>
            value.ToString("#,##0.00", CultureInfo.InvariantCulture);

        /// <summary>
        /// الصورة العربية المشرقية لنص أرقام غربي: ٠-٩ وفاصلة
        /// آلاف ٬ وعلامة عشرية ٫ — للعرض فقط، لا تُحفظ أبدًا.
        /// </summary>
        public static string ToArabicDigits(string? westernText)
        {
            if (string.IsNullOrEmpty(westernText))
                return string.Empty;
            var builder = new StringBuilder(westernText.Length);
            foreach (char ch in westernText)
            {
                builder.Append(ch switch
                {
                    >= '0' and <= '9' => (char)('٠' + (ch - '0')),
                    ',' => '٬',
                    '.' => '٫',
                    _ => ch
                });
            }
            return builder.ToString();
        }

        /// <summary>
        /// تنبيه رتبة مقدار بلغة بشرية («نحو ١١ ألفًا») يظهر
        /// بجانب المعاينة فيمسك صفرًا زائدًا/ناقصًا بنظرة واحدة.
        /// تحت الألف لا تنبيه — الرقم نفسه واضح.
        /// </summary>
        public static string? MagnitudeHint(decimal value)
        {
            decimal abs = Math.Abs(value);
            if (abs < 1000m)
                return null;
            if (abs < 1_000_000m)
                return $"نحو {Trim(abs / 1000m)} ألف";
            if (abs < 1_000_000_000m)
                return $"نحو {Trim(abs / 1_000_000m)} مليون";
            return $"نحو {Trim(abs / 1_000_000_000m)} مليار";
        }

        private static string Trim(decimal scaled) =>
            scaled.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
