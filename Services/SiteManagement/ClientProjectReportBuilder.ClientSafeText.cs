// ClientProjectReportBuilder.ClientSafeText.cs
// جزء من ClientProjectReportBuilder: تنقية نصوص الأعمال قبل عرضها على العميل — نُقل حرفيًا من ClientProjectReportBuilder.cs بلا تغيير سلوك.

namespace SimpleAccountingAppNew.Services.SiteManagement
{
    public static partial class ClientProjectReportBuilder
    {
        // جذور كلمات تجعل جملة اليومية غير صالحة للنقل الحرفي للعميل:
        // مشاكل وعيوب وخلافات ومبالغ داخلية. الفلترة على الجملة لا
        // اليومية كلها، فتبقى الأعمال السليمة مذكورة كما هي.
        private static readonly string[] SensitiveWorkMarkers =
        {
            "مشكل", "عطل", "تسريب", "تسرب", "شرخ", "شروخ", "كسر", "مكسور",
            "رفض", "مرفوض", "عيب", "تقصير", "اهمال", "متغيب", "غياب العمال",
            "خلاف", "نزاع", "شكوي", "سرقه", "حادث", "اصابه", "انهيار",
            "سقوط", "مخالفه", "غرامه", "ايقاف", "توقف العمل", "متوقف",
            "تاخير", "تأخير", "تكلفه", "جنيه", "ج.م", "مستحقات", "رواتب",
            "اجور", "داخلي"
        };

        /// <summary>
        /// نص أعمال يومية معتمدة بصيغة آمنة للعميل: لا يُطبع حرفيًا
        /// إن حمل مشاكل — تُحذف الجمل الحساسة (مشكلة/عيب/مبلغ/هاتف)
        /// ويبقى السليم، وإن لم يبقَ شيء يُستبدل النص بتلخيص عام
        /// لا يكشف تفاصيل داخلية.
        /// </summary>
        internal static string ClientSafeWorkText(string? text, bool completed)
        {
            var fallback = completed
                ? "أعمال مسجلة في اليومية المعتمدة لهذا اليوم"
                : "أعمال جارية مسجلة في اليومية المعتمدة لهذا اليوم";
            if (string.IsNullOrWhiteSpace(text))
                return fallback;

            var kept = new List<string>();
            var dropped = false;
            foreach (var rawSentence in text.Split(
                         new[] { '.', '؟', '!', '؛', '\n', '\r' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                var sentence = rawSentence.Trim(' ', '،', ',', '-');
                if (sentence.Length == 0)
                    continue;
                var normalized = NormalizeForFilter(sentence);
                if (SensitiveWorkMarkers.Any(m => normalized.Contains(m)))
                {
                    dropped = true;
                    continue;
                }
                // رقم هاتف أو مبلغ طويل داخل الجملة: لا يخرج للعميل
                if (System.Text.RegularExpressions.Regex.IsMatch(
                        sentence, @"\d[\d\s\-]{8,}\d"))
                {
                    dropped = true;
                    continue;
                }
                kept.Add(sentence);
            }
            if (kept.Count == 0)
                return fallback;
            // نص سليم كليًا يبقى كما كُتب حرفيًا
            var result = dropped ? string.Join("؛ ", kept) : text.Trim();
            return result.Length > 400 ? result[..400].TrimEnd() + "…" : result;
        }

        private static string NormalizeForFilter(string text)
        {
            var builder = new System.Text.StringBuilder(text.Length);
            foreach (var ch in text)
            {
                builder.Append(ch switch
                {
                    'إ' or 'أ' or 'آ' => 'ا',
                    'ة' => 'ه',
                    'ى' => 'ي',
                    'ؤ' => 'و',
                    'ئ' => 'ي',
                    'ـ' => '\0',
                    >= 'ً' and <= 'ٟ' => '\0',
                    _ => ch
                });
            }
            return builder.ToString().Replace("\0", string.Empty);
        }
    }
}
