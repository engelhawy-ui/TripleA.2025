using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// خيارات التطبيع العربي. كل واجهة قائمة (بحث شامل، دفتر أسعار،
    /// استيراد جدول مراحل، تعرّف CAD، بنود تكلفة، أسئلة جاهزة…)
    /// تختار تركيبتها التاريخية نفسها حتى لا يتغير سلوكها، لكن
    /// التنفيذ واحد هنا بدل نسخ متباعدة في كل ملف.
    /// </summary>
    [Flags]
    public enum ArabicNormalizeOptions
    {
        None = 0,
        /// <summary>قصّ الطرفين قبل المعالجة.</summary>
        Trim = 1 << 0,
        /// <summary>أ إ آ ← ا (دون ٱ).</summary>
        HamzaAlef = 1 << 1,
        /// <summary>ٱ ← ا أيضًا.</summary>
        WaslaAlef = 1 << 2,
        /// <summary>ة ← ه.</summary>
        TehMarbouta = 1 << 3,
        /// <summary>ى ← ي.</summary>
        AlefMaksura = 1 << 4,
        /// <summary>ؤ ← و.</summary>
        WawHamza = 1 << 5,
        /// <summary>ئ ← ي.</summary>
        YehHamza = 1 << 6,
        /// <summary>حذف الهمزة المفردة ء.</summary>
        DropStandaloneHamza = 1 << 7,
        /// <summary>حذف التطويل ـ.</summary>
        DropTatweel = 1 << 8,
        /// <summary>حذف التشكيل U+064B–U+065F.</summary>
        DropDiacritics = 1 << 9,
        /// <summary>حذف التشكيل U+064B–U+0652 فقط (نطاق دفتر الأسعار التاريخي).</summary>
        DropDiacriticsNarrow = 1 << 10,
        /// <summary>حذف الألف الخنجرية U+0670.</summary>
        DropDaggerAlef = 1 << 11,
        /// <summary>حذف علامات الاتجاه U+200E/U+200F/U+202A–U+202C.</summary>
        DropBidiMarks = 1 << 12,
        /// <summary>أرقام عربية مشرقية ٠-٩ وفارسية ۰-۹ ← لاتينية.</summary>
        ArabicDigits = 1 << 13,
        /// <summary>الفاصلة العشرية العربية ٫ ← . وفاصلة الآلاف ٬ ← ,.</summary>
        ArabicDecimalSeparators = 1 << 14,
        /// <summary>³ ← 3 و² ← 2 (وحدات دفتر الأسعار).</summary>
        SuperscriptDigits = 1 << 15,
        /// <summary>تصغير الحروف بثقافة ثابتة.</summary>
        LowerInvariant = 1 << 16,
        /// <summary>تصغير الحروف بثقافة النظام الحالية (مفتاح كاش AI التاريخي).</summary>
        LowerCurrentCulture = 1 << 17,
        /// <summary>تكبير الحروف بثقافة ثابتة (أسماء ليرات CAD).</summary>
        UpperInvariant = 1 << 18,
        /// <summary>كل ما ليس حرفًا أو رقمًا ← مسافة.</summary>
        PunctuationToSpace = 1 << 19,
        /// <summary>توحيد المسافات المتكررة في مسافة واحدة وقصّ الطرفين.</summary>
        CollapseWhitespace = 1 << 20,
        /// <summary>حذف كل المسافات وعلامتي ؟ و? (مفتاح كاش AI).</summary>
        RemoveSpacesAndQuestionMarks = 1 << 21,
        /// <summary>إسقاط «ال» التعريف من أول كل كلمة أطول من 3 حروف.</summary>
        StripDefiniteArticle = 1 << 22,
        /// <summary>قصّ ؟ ? . ! والمسافات من آخر النص قبل المعالجة (أسئلة جاهزة).</summary>
        TrimTrailingPunctuation = 1 << 23,
        /// <summary>قصّ المسافات والنقطتين الرأسيتين : و： من الطرفين بعد التوحيد.</summary>
        TrimColons = 1 << 24,

        /// <summary>تركيبة البحث الشامل/القوائم: همزات وتاء مقصورة وتشكيل وأرقام.</summary>
        Search = Trim | HamzaAlef | WaslaAlef | TehMarbouta | AlefMaksura
            | WawHamza | YehHamza | DropTatweel | DropDiacritics
            | DropDaggerAlef | ArabicDigits | LowerInvariant
            | CollapseWhitespace,
    }

    /// <summary>
    /// مصدر واحد للتطبيع العربي للمقارنة فقط — لا يُعرض الناتج ولا
    /// يُحفظ أبدًا. الواجهات التاريخية (GlobalSearchService.Normalize
    /// وPriceBookInvoiceLogic.Normalize وغيرها) تبقى بأسمائها وتفوّض
    /// هنا بتركيبة خيارات تطابق سلوكها السابق حرفيًا.
    /// </summary>
    public static class ArabicTextNormalizer
    {
        public static string Normalize(string? text, ArabicNormalizeOptions options)
        {
            if (options.HasFlag(ArabicNormalizeOptions.Trim)
                || options.HasFlag(ArabicNormalizeOptions.CollapseWhitespace)
                || options.HasFlag(ArabicNormalizeOptions.PunctuationToSpace))
            {
                if (string.IsNullOrWhiteSpace(text))
                    return string.Empty;
            }
            string value = text ?? string.Empty;

            if (options.HasFlag(ArabicNormalizeOptions.TrimTrailingPunctuation))
                value = value.Trim().TrimEnd('؟', '?', '.', '!', ' ');
            else if (options.HasFlag(ArabicNormalizeOptions.Trim))
                value = value.Trim();

            if (options.HasFlag(ArabicNormalizeOptions.LowerCurrentCulture))
                value = value.ToLower();
            if (options.HasFlag(ArabicNormalizeOptions.RemoveSpacesAndQuestionMarks))
                value = value.Replace(" ", "").Replace("؟", "").Replace("?", "");

            var sb = new StringBuilder(value.Length);
            foreach (char ch in value)
            {
                char c = ch;
                switch (c)
                {
                    case 'أ':
                    case 'إ':
                    case 'آ':
                        if (options.HasFlag(ArabicNormalizeOptions.HamzaAlef)) c = 'ا';
                        break;
                    case 'ٱ':
                        if (options.HasFlag(ArabicNormalizeOptions.WaslaAlef)) c = 'ا';
                        break;
                    case 'ة':
                        if (options.HasFlag(ArabicNormalizeOptions.TehMarbouta)) c = 'ه';
                        break;
                    case 'ى':
                        if (options.HasFlag(ArabicNormalizeOptions.AlefMaksura)) c = 'ي';
                        break;
                    case 'ؤ':
                        if (options.HasFlag(ArabicNormalizeOptions.WawHamza)) c = 'و';
                        break;
                    case 'ئ':
                        if (options.HasFlag(ArabicNormalizeOptions.YehHamza)) c = 'ي';
                        break;
                    case 'ء':
                        if (options.HasFlag(ArabicNormalizeOptions.DropStandaloneHamza))
                            continue;
                        break;
                    case 'ـ':
                        if (options.HasFlag(ArabicNormalizeOptions.DropTatweel))
                            continue;
                        break;
                    case 'ٰ':
                        if (options.HasFlag(ArabicNormalizeOptions.DropDaggerAlef))
                            continue;
                        break;
                    case '٫':
                        if (options.HasFlag(ArabicNormalizeOptions.ArabicDecimalSeparators))
                            c = '.';
                        break;
                    case '٬':
                        if (options.HasFlag(ArabicNormalizeOptions.ArabicDecimalSeparators))
                            c = ',';
                        break;
                    case '³':
                        if (options.HasFlag(ArabicNormalizeOptions.SuperscriptDigits))
                            c = '3';
                        break;
                    case '²':
                        if (options.HasFlag(ArabicNormalizeOptions.SuperscriptDigits))
                            c = '2';
                        break;
                    default:
                        if (options.HasFlag(ArabicNormalizeOptions.DropDiacritics)
                            && c >= 'ً' && c <= 'ٟ')
                            continue;
                        if (options.HasFlag(ArabicNormalizeOptions.DropDiacriticsNarrow)
                            && c >= 'ً' && c <= 'ْ')
                            continue;
                        if (options.HasFlag(ArabicNormalizeOptions.DropBidiMarks)
                            && c is '‎' or '‏' or '‪' or '‫' or '‬')
                            continue;
                        if (options.HasFlag(ArabicNormalizeOptions.ArabicDigits))
                        {
                            if (c >= '٠' && c <= '٩') c = (char)('0' + (c - '٠'));
                            else if (c >= '۰' && c <= '۹') c = (char)('0' + (c - '۰'));
                        }
                        break;
                }

                if (options.HasFlag(ArabicNormalizeOptions.LowerInvariant))
                    c = char.ToLowerInvariant(c);
                else if (options.HasFlag(ArabicNormalizeOptions.UpperInvariant))
                    c = char.ToUpperInvariant(c);

                if (options.HasFlag(ArabicNormalizeOptions.PunctuationToSpace)
                    && !char.IsLetterOrDigit(c))
                    c = ' ';

                sb.Append(c);
            }

            string result = sb.ToString();
            if (options.HasFlag(ArabicNormalizeOptions.CollapseWhitespace))
            {
                result = string.Join(" ", result
                    .Split(new[] { ' ', '\t', '\r', '\n' },
                        StringSplitOptions.RemoveEmptyEntries));
            }
            if (options.HasFlag(ArabicNormalizeOptions.StripDefiniteArticle))
            {
                result = string.Join(" ", result
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t.Length > 3
                        && t.StartsWith("ال", StringComparison.Ordinal)
                        ? t[2..] : t));
            }
            if (options.HasFlag(ArabicNormalizeOptions.TrimColons))
                result = Regex.Replace(result, @"\s+", " ").Trim(' ', ':', '：');
            return result;
        }

        /// <summary>تطبيع البحث الشامل الموحد (التركيبة الافتراضية).</summary>
        public static string NormalizeForSearch(string? text) =>
            Normalize(text, ArabicNormalizeOptions.Search);

        /// <summary>
        /// توحيد الأرقام العربية/الفارسية فقط، مع فواصل عشرية عربية
        /// اختياريًا — واجهات NormalizeDigits التاريخية تفوّض هنا.
        /// </summary>
        public static string NormalizeDigits(string? text,
            bool arabicDecimalSeparators = false) =>
            Normalize(text, ArabicNormalizeOptions.ArabicDigits
                | (arabicDecimalSeparators
                    ? ArabicNormalizeOptions.ArabicDecimalSeparators
                    : ArabicNormalizeOptions.None));
    }
}
