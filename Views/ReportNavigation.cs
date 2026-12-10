// ReportNavigation.cs
// تنقل صفحات التقارير: أزرار «رجوع لمركز التقارير» و«الرئيسية» و«الخروج من
// البرنامج» موجودة داخل هيدر كل صفحة تقرير بجانب بعضها (قرار المالك)،
// وهذا المساعد يوحد منطق الانتقال بين النوافذ.
using System.Windows;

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
            if (MessageBox.Show("هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج", MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                App.ShutdownApplication();
            }
        }

        private static void Navigate(Window current, Window target)
        {
            App.BeginWindowTransition();
            try
            {
                target.Show();
                current.Close();
            }
            finally
            {
                App.EndWindowTransition();
            }
        }
    }
}
