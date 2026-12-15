// ReportNavigation.cs
// تنقل صفحات التقارير: أزرار «رجوع لمركز التقارير» و«الرئيسية» و«الخروج من
// البرنامج» موجودة داخل هيدر كل صفحة تقرير بجانب بعضها (قرار المالك)،
// وهذا المساعد يوحد منطق الانتقال بين النوافذ.
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    public static class ReportNavigation
    {
        public static void GoReportsCenter(Window current) =>
            Navigate(current, new ReportsCenterWindow());

        public static void GoHome(Window current) =>
            Navigate(current, new HomePage());

        public static void ExitApp()
        {
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }

        // عبر خدمة توريث حالة النافذة: الوجهة ترث تكبير/حجم/موضع الحالية
        private static void Navigate(Window current, Window target) =>
            WindowStateService.Navigate(current, target);
    }
}
