// WpfUserNotifier.cs
// تنفيذ WPF لمنفذ إشعار المستخدم (Services/Contracts):
// نفس سلوك ما كان داخل المجدولين حرفيًا قبل فصل الطبقات —
// التحذير حوار MessageBox عبر BeginInvoke (لا يحبس خيط
// المجدول)، والمنبثقة ToastNotificationWindow عبر Invoke.
// التسجيل: App.OnStartup قبل بدء أي مجدول.
using System.Windows;
using SimpleAccountingAppNew.Services.Contracts;

namespace SimpleAccountingAppNew.Views.Ui
{
    public sealed class WpfUserNotifier : IUserNotifier
    {
        public void Warning(string title, string message)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
                MessageBox.Show(message, title,
                    MessageBoxButton.OK, MessageBoxImage.Warning));
        }

        public void Toast(string title, string message)
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                var toast = new ToastNotificationWindow(title, message);
                toast.Show();
            });
        }
    }
}
