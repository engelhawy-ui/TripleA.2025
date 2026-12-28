// ReportNavigation.cs
// تنقل صفحات التقارير: أزرار «رجوع لمركز التقارير» و«الرئيسية» و«الخروج من
// البرنامج» موجودة داخل هيدر كل صفحة تقرير بجانب بعضها (قرار المالك)،
// وهذا المساعد يوحد الانتقال لمسارات Shell المستضافة.
using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    public static class ReportNavigation
    {
        public static void GoReportsCenter(Window current) =>
            Shell.ShellWindow.GoToRoute(ShellRoutes.ReportsCenter);

        public static void GoHome(Window current) =>
            Shell.ShellWindow.GoHome();

        public static void ExitApp()
        {
            // داخل الـShell يمر الخروج بإجراء الخروج المركزي
            // نفسه (حارس التغييرات غير المحفوظة ثم تأكيد
            // الخروج) لا بإغلاق مباشر قد يتجاوز الحارس؛
            // التأكيد هناك فلا تأكيد مكرر هنا.
            if (Shell.ShellWindow.Current != null)
            {
                Shell.ShellWindow.GoToRoute(ShellRoutes.Exit);
                return;
            }
            if (SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                App.ShutdownApplication();
            }
        }
    }
}
