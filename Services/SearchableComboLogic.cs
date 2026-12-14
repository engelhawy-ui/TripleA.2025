using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// منطق نقي لبحث القوائم الطويلة بالكتابة (بند 12): تطبيع عربي
    /// ومطابقة متعددة الكلمات وفلترة مع تثبيت عناصر لا تُطرد أبدًا
    /// (اختيار «الكل» والاختيار المطبق حاليًا). التطبيع نفسه تطبيع
    /// البحث الشامل (بند 10) حتى لا تتفرع قواعد المطابقة في البرنامج:
    /// همزات، تاء مربوطة، ألف مقصورة، تشكيل، أرقام عربية/فارسية.
    /// السلوك البصري في Controls/SearchableComboBox.cs.
    /// </summary>
    public static class SearchableComboLogic
    {
        /// <summary>تطبيع عربي للمقارنة (نفس قواعد البحث الشامل).</summary>
        public static string Normalize(string? text) =>
            GlobalSearchService.Normalize(text);

        /// <summary>
        /// هل يطابق نص البحث أيًّا من حقول العنصر؟ كل كلمات البحث يجب
        /// أن توجد (AND) في مجموع الحقول بعد التطبيع، فبحث «احمد 297»
        /// يطابق عميلًا اسمه أحمد ورقم قطعته 297 ولو في حقلين مختلفين.
        /// كلمة رقمية خالصة تطابق أيضًا بعد حذف فواصل الهاتف/الشرطات
        /// من الحقول («01000843041» يطابق «0100 084-3041»). بحث فارغ
        /// يطابق كل شيء (القائمة كاملة).
        /// </summary>
        public static bool Matches(string? query, params string?[] fields)
        {
            var normalizedQuery = Normalize(query);
            if (normalizedQuery.Length == 0) return true;

            var haystack = Normalize(string.Join(" ",
                fields.Where(f => !string.IsNullOrWhiteSpace(f))));
            if (haystack.Length == 0) return false;

            string? digits = null;
            foreach (var token in normalizedQuery.Split(' '))
            {
                if (haystack.Contains(token, StringComparison.Ordinal))
                    continue;
                // هاتف/كود رقمي: تجاهل الفواصل والمسافات والشرطات
                if (token.All(char.IsDigit))
                {
                    digits ??= new string(haystack.Where(char.IsDigit).ToArray());
                    if (digits.Contains(token, StringComparison.Ordinal))
                        continue;
                }
                return false;
            }
            return true;
        }

        /// <summary>
        /// فلترة قائمة بنص البحث مع إبقاء عنصرين دائمًا مهما كان النص:
        /// <paramref name="pinned"/> (مثل «كل العملاء» أول القائمة) و
        /// <paramref name="keep"/> (الاختيار المطبق حاليًا، حتى لا يُطرد
        /// من العرض أثناء البحث فيُصفَّر الاختيار). الترتيب الأصلي محفوظ.
        /// </summary>
        public static List<T> Filter<T>(
            IEnumerable<T> items,
            string? query,
            Func<T, string?[]> fieldsOf,
            T? pinned = null,
            T? keep = null) where T : class
        {
            return items
                .Where(item => ReferenceEquals(item, pinned)
                    || ReferenceEquals(item, keep)
                    || Matches(query, fieldsOf(item)))
                .ToList();
        }

        /// <summary>
        /// إيجاد العنصر المكافئ لاختيار سابق داخل قائمة حالية: نفس
        /// المرجع أولًا، ثم نفس قيمة المفتاح (SelectedValuePath) لو
        /// أُعيد تحميل القائمة بنسخ جديدة من نفس السجلات أثناء البحث.
        /// لا مكافئ = null (اختيار زال من القائمة فعلًا).
        /// </summary>
        public static T? FindEquivalent<T>(
            IEnumerable<T> items,
            T? chosen,
            Func<T, object?>? keyOf = null) where T : class
        {
            if (chosen == null) return null;
            var list = items as IReadOnlyCollection<T> ?? items.ToList();
            var byReference = list.FirstOrDefault(i => ReferenceEquals(i, chosen));
            if (byReference != null) return byReference;
            var key = keyOf?.Invoke(chosen);
            if (key == null) return null;
            return list.FirstOrDefault(i => Equals(keyOf!(i), key));
        }

        /// <summary>
        /// هل النص المكتوب هو اسم العرض نفسه بعد التطبيع؟ (حدث اختيار
        /// كتب الاسم في الخانة، لا بحث جديد — فلا تُفلتر القائمة به.)
        /// </summary>
        public static bool IsDisplayText(string? text, string? display)
        {
            var normalizedDisplay = Normalize(display);
            return normalizedDisplay.Length > 0
                && Normalize(text) == normalizedDisplay;
        }
    }
}
