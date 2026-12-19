using System.Collections.Generic;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// تتبّع مستقل لآخر قيمة اختيار طُبّقت فعلًا في نموذج (مورد/عميل/
    /// فاتورة)، لحراسة معالجات SelectionChanged في قوائم مربوطة
    /// ثنائي الاتجاه بخاصية النموذج نفسها.
    ///
    /// لماذا لا تكفي المقارنة بخاصية النموذج؟ الربط ثنائي الاتجاه
    /// يحدّث الخاصية قبل إطلاق SelectionChanged، فتصبح مقارنة
    /// «العنصر المضاف == الخاصية الحالية» صحيحة دائمًا ويبتلع
    /// الحارس كل اختيار حقيقي (لا إعادة تحميل ولا تعبئة). هنا
    /// الأساس آخر قيمة طبّقها المعالج نفسه:
    /// - اختيار جديد مختلف عن المطبق: يُطبَّق مرة واحدة.
    /// - إعادة إطلاق الحدث بالقيمة المطبقة نفسها (استعادة الاختيار
    ///   بعد بحث ملغي في SearchableComboBox، أو تثبيته بعد اختيار
    ///   من جلسة بحث مرّ بالمعالج أصلًا): تُتجاهل فلا تمسح اختيارًا
    ///   مرتبطًا ولا تعيد تعبئة فوق تعديلات المستخدم.
    /// منطق نقي بلا واجهة — قابل للاختبار مباشرة.
    /// </summary>
    public sealed class AppliedSelectionTracker<T>
    {
        private bool _hasApplied;
        private T? _applied;

        /// <summary>هل سُجّلت قيمة مطبقة أصلًا (ولو كانت null مشروعة)؟</summary>
        public bool HasApplied => _hasApplied;

        /// <summary>آخر قيمة طُبّقت فعلًا.</summary>
        public T? Applied => _applied;

        /// <summary>
        /// محاولة تطبيق قيمة وصلت من حدث اختيار: تعيد true وتسجّلها
        /// مطبقة إن اختلفت عن آخر مطبقة (أو لم تُطبق قيمة بعد)،
        /// وتعيد false إن كانت هي المطبقة نفسها (استعادة/إعادة إطلاق).
        /// </summary>
        public bool TryApply(T? value)
        {
            if (_hasApplied
                && EqualityComparer<T?>.Default.Equals(_applied, value))
                return false;
            _applied = value;
            _hasApplied = true;
            return true;
        }

        /// <summary>
        /// مزامنة الأساس مع قيمة فُرضت برمجيًا خارج حدث الاختيار
        /// (فتح دفعة قائمة، بدء دفعة جديدة، مورد/عميل تابعان لفاتورة
        /// مختارة، مسح فاتورة عند تبديل المورد/العميل) حتى لا تُعامل
        /// استعادتها لاحقًا كاختيار جديد ولا يبتلع أساس قديم اختيارًا
        /// حقيقيًا يساوي قيمة سابقة.
        /// </summary>
        public void Sync(T? value)
        {
            _applied = value;
            _hasApplied = true;
        }

        /// <summary>نسيان الأساس (لا نموذج معروض): الاختيار التالي يُطبَّق حتمًا.</summary>
        public void Reset()
        {
            _applied = default;
            _hasApplied = false;
        }
    }
}
