// SettingsHomeNavigation.cs
// زر «الرئيسية» في صفحة الإعدادات وصفحاتها الفرعية الأربع
// (المهندسون/تكاليف التراخيص/نماذج العملاء/عناصر القوالب).
// للإعدادات حالتا استضافة مختلفتان تمامًا:
//  - داخل الرئيسية نفسها: HomePage تفتحها في MainFrame، فالعودة
//    إظهار لوحة الرئيسية القائمة (ShowDashboard) بلا نافذة جديدة
//    وبلا إغلاق الرئيسية التي تحملها.
//  - في نافذة حاملة مستقلة من الشريط الجانبي
//    (SidebarControl.NavigateToHostedPage): لا رئيسية قائمة
//    أصلًا، فالعودة انتقال مركزي ككل الصفحات — تُفتح الرئيسية
//    وتُغلق الحاملة معها، فلا تبقى إعدادات شاردة بجانب رئيسية
//    جديدة ولا زر صامت لا يفعل شيئًا في صفحة فرعية.
// التمييز يكون بنوع النافذة الحاملة الفعلية لا بوجود أي
// HomePage مفتوحة في مكان آخر: رئيسية شاردة من مسار قديم لا
// تجعل زر الحاملة يخفي إطارها ويترك الحاملة نفسها مفتوحة.
// لا حارس تغييرات غير محفوظة هنا: الصفحات الفرعية ذات الحارس
// القائم (نماذج العملاء/عناصر القوالب) تستدعي حارسها قبل
// النداء كما كانت، وWindowStateService.Navigate يمر بحارسه
// المركزي القائم إن سُجّل على الحاملة.
using System.Windows;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>ما يفعله زر «الرئيسية» حسب حالة استضافة الإعدادات.</summary>
    public enum SettingsHomeAction
    {
        /// <summary>الحاملة هي الرئيسية: أظهر لوحتها وأخفِ الإعدادات.</summary>
        ShowHostDashboard,

        /// <summary>حاملة مستقلة: انتقل للرئيسية وأغلق الحاملة.</summary>
        NavigateHomeClosingHost
    }

    public static class SettingsHomeNavigation
    {
        /// <summary>قرار زر «الرئيسية» نقيًا: هل الحاملة هي الرئيسية؟</summary>
        public static SettingsHomeAction Decide(bool hostIsHomePage) =>
            hostIsHomePage
                ? SettingsHomeAction.ShowHostDashboard
                : SettingsHomeAction.NavigateHomeClosingHost;

        /// <summary>
        /// تنفيذ العودة للرئيسية من صفحة الإعدادات أو أي صفحة
        /// فرعية داخل إطارها: الحاملة تُشتق من الصفحة نفسها،
        /// فتعمل الصفحات الفرعية كما تعمل الإعدادات تمامًا.
        /// </summary>
        public static void GoHome(FrameworkElement page)
        {
            Window? host = Window.GetWindow(page);
            if (Decide(host is HomePage) == SettingsHomeAction.ShowHostDashboard)
            {
                ((HomePage)host!).ShowDashboard();
                return;
            }
            // انتقال مركزي بإغلاق الحاملة (الافتراضي في Navigate)
            // كزر الرئيسية في كل الصفحات المستضافة الأخرى.
            WindowStateService.Navigate(host, new HomePage());
        }
    }
}
