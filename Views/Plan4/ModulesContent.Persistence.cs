// خطة 4 — مهمة 34: حفظ تفعيل المديولات وتطبيقه فعليًا.
// التخزين والترميز في ModuleStateStore (طبقة الخدمة) داخل
// جدول AppMetaEntries القائم بلا Migration جديدة، والإنفاذ
// في ModuleShellGate: بعد حفظ ناجح تُطبَّق الحالة على بوابة
// الـShell في العملية نفسها فيتغير التنقّل والصلاحيات
// فورًا، وعند الفتح تُحمَّل الحالة المحفوظة إلى سجلّ
// الصفحة والبوابة معًا. المعاينة التجريبية لا تُحفظ ولا
// تلمس البوابة أبدًا، وفشل الحفظ/التحميل يُعلن في حالة
// الصفحة ولا يُدّعى نجاحه ولا يُطبَّق على التنقّل.
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Plan4.Modules;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class ModulesContent
    {
        private string? _persistedOfficeLoadedFor;

        /// <summary>
        /// تحميل الحالة الدائمة للمكتب الحالي من قاعدة البيانات
        /// (لا للمعاينة التجريبية) وتطبيقها على بوابة الـShell.
        /// يعيد ملاحظة عربية للحالة، والفشل ملاحظة صريحة لا
        /// انهيار صفحة ولا تغيير تنقّل.
        /// </summary>
        private string LoadPersistedModuleState()
        {
            if (_isSampleModules)
                return "المعاينة التجريبية لا تُحفظ ولا تُحمَّل من القاعدة " +
                       "ولا تغيّر تنقّل البرنامج.";
            try
            {
                ModuleStateLoadResult result;
                using (var db = AppDbContextFactory.Default.CreateDbContext())
                    result = ModuleStateStore.Load(db, OfficeId, _registry);
                _persistedOfficeLoadedFor = OfficeId;
                if (result.Problems.Count > 0)
                    return "تعذر تطبيق الحالة المحفوظة: "
                           + string.Join("؛ ", result.Problems)
                           + " تنقّل البرنامج على افتراضيات الكتالوج.";
                ApplyToShellGate();
                if (!result.Found)
                    return $"لا حالة محفوظة بعد للمكتب «{OfficeId}»؛ " +
                           "الكل مفعّل كما اليوم، وأول تفعيل/تعطيل " +
                           "سيُحفظ دائمًا ويسري على التنقّل فورًا.";
                return $"حُمّلت الحالة المحفوظة للمكتب «{OfficeId}» " +
                       $"({result.Applied} اختيارًا صريحًا"
                       + (result.Ignored > 0
                           ? $"، وتُجاهل {result.Ignored} لم يعد صالحًا"
                           : string.Empty)
                       + ") وسارية على تنقّل الـShell وصلاحياته.";
            }
            catch (Exception ex)
            {
                return "تعذر تحميل حالة المديولات المحفوظة ("
                       + ex.GetType().Name
                       + ")؛ المعروض افتراضيات الكتالوج حتى ينجح التحميل.";
            }
        }

        /// <summary>
        /// حفظ الحالة الحالية دائمًا بعد تغيير ناجح ثم تطبيقها
        /// على بوابة الـShell فورًا. فشل الحفظ يعني لا تطبيق:
        /// لا تنقّل يتغير بحالة لم تُحفظ.
        /// </summary>
        private string PersistModuleState()
        {
            if (_isSampleModules)
                return "المعاينة التجريبية فقط؛ لم يُحفظ شيء " +
                       "ولم يتغير تنقّل البرنامج.";
            try
            {
                using (var db = AppDbContextFactory.Default.CreateDbContext())
                    ModuleStateStore.Save(db, OfficeId, _registry);
                _persistedOfficeLoadedFor = OfficeId;
                ApplyToShellGate();
                return $"حُفظ دائمًا للمكتب «{OfficeId}» في جدول " +
                       "الإعدادات القائم (AppMetaEntries)، وسارٍ الآن " +
                       "على تنقّل الـShell وصلاحياته ويبقى بعد " +
                       "إغلاق البرنامج.";
            }
            catch (Exception ex)
            {
                return "التغيير في ذاكرة الصفحة فقط: تعذر الحفظ الدائم ("
                       + ex.GetType().Name
                       + ")، فلم يُطبَّق على تنقّل البرنامج.";
            }
        }

        /// <summary>
        /// تطبيق حالة مكتب الصفحة على بوابة الإنفاذ وجعله مكتب
        /// الـShell الحالي، حتى يرى الشريط والبحث والروابط
        /// العميقة ما تراه الصفحة تمامًا.
        /// </summary>
        private void ApplyToShellGate()
        {
            ModuleShellGate.ApplyState(
                OfficeId, _registry.ExportOfficeState(OfficeId));
            ModuleShellGate.SetCurrentOffice(OfficeId);
        }
    }
}
