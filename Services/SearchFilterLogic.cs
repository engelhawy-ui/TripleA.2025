using System;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// منطق بحث/فلترة الكتالوجات المشترك (موجة توحيد الطبقات 1):
    /// كان مكررًا حرفيًا في HelpCatalog وHomeNavigationCatalog
    /// وShellRouteRegistry — تطبيع عربي بتركيبة البحث مع إسقاط
    /// «ال» التعريف على الاستعلام والنص معًا، وكل كلمات البحث
    /// يجب أن توجد (AND) باحتواء Ordinal. الفلترة بالصلاحية
    /// والترتيب يبقيان عند كل كتالوج كما هما.
    ///
    /// يختلف دلاليًا عن SearchableComboLogic/GlobalSearchService
    /// (بلا إسقاط «ال» ومع مطابقة هاتف رقمية هناك) فلا يُدمج معهما:
    /// التوحيد للمطابق حرفيًا فقط.
    /// </summary>
    public static class SearchFilterLogic
    {
        private const ArabicNormalizeOptions CatalogOptions =
            ArabicNormalizeOptions.Search
            | ArabicNormalizeOptions.StripDefiniteArticle;

        /// <summary>
        /// كلمات البحث المطبّعة؛ مصفوفة فارغة إن كان الاستعلام
        /// فارغًا بعد التطبيع (حينها لا فلترة — سلوك الكتالوجات
        /// قبل التوحيد حرفيًا).
        /// </summary>
        public static string[] TermsOf(string? query)
        {
            string normalized = ArabicTextNormalizer.Normalize(
                query, CatalogOptions);
            return normalized.Length == 0
                ? Array.Empty<string>()
                : normalized.Split(
                    ' ', StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>
        /// هل توجد كل كلمات البحث في النص بعد تطبيعه بالتركيبة
        /// نفسها؟ بلا كلمات يطابق كل شيء.
        /// </summary>
        public static bool MatchesAllTerms(
            string haystack, string[] terms)
        {
            if (terms.Length == 0) return true;
            string normalizedHaystack = ArabicTextNormalizer.Normalize(
                haystack, CatalogOptions);
            return terms.All(term => normalizedHaystack.Contains(
                term, StringComparison.Ordinal));
        }
    }
}
