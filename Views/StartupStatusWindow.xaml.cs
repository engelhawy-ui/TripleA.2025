using System.Windows;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// شاشة حالة بدء التشغيل (بند 20): تظهر أثناء الإقلاع الثقيل
    /// (فحص القاعدة والترحيل والتهيئة) بدل صمت طويل، وتُحدَّث
    /// بمرحلة العمل الحالية ثم تُغلق قبل شاشة تسجيل الدخول.
    /// لا إدخال فيها ولا أزرار — إغلاقها لا يغلق البرنامج لأن
    /// علم اكتمال بدء التشغيل لم يُضبط بعد أثناء عرضها.
    /// </summary>
    public partial class StartupStatusWindow : Window
    {
        public StartupStatusWindow()
        {
            InitializeComponent();
        }

        public void SetStatus(string status)
        {
            if (!string.IsNullOrWhiteSpace(status))
                StatusText.Text = status;
        }
    }
}
