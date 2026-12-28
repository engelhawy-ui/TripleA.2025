using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// طلب كلمة سر نسخة مشفرة عند الاستعادة/التنزيل (بند 22):
    /// حوار عربي RTL بكلمة سر مقنّعة، إلغاؤه (Escape/X/زر الإلغاء)
    /// يعني لا استعادة — لا يُستبدل شيء أبدًا بلا كلمة سر صحيحة.
    /// </summary>
    public static class BackupPasswordPrompt
    {
        /// <summary>يعيد كلمة السر المُدخلة أو null عند الإلغاء.</summary>
        public static string? Ask(Window? owner, string message,
            string title = "كلمة سر النسخة المشفرة")
        {
            var passwordBox = new PasswordBox
            {
                FontSize = 15,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(20, 0, 20, 16),
                FlowDirection = FlowDirection.LeftToRight
            };
            var messageText = new TextBlock
            {
                Text = message,
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(20, 20, 20, 12)
            };
            var errorText = new TextBlock
            {
                Text = "أدخل كلمة السر أولًا.",
                FontSize = 13,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush"),
                Margin = new Thickness(20, 0, 20, 12),
                Visibility = Visibility.Collapsed
            };

            var cancelButton = new Button
            {
                Content = "إلغاء",
                FontSize = 14,
                Padding = new Thickness(22, 9, 22, 9),
                Margin = new Thickness(0, 0, 10, 0),
                IsCancel = true
            };
            var okButton = new Button
            {
                Content = "فك التشفير والمتابعة",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(22, 9, 22, 9),
                IsDefault = true
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(20, 0, 20, 20)
            };
            buttons.Children.Add(okButton);
            buttons.Children.Add(cancelButton);

            var panel = new StackPanel();
            panel.Children.Add(messageText);
            panel.Children.Add(passwordBox);
            panel.Children.Add(errorText);
            panel.Children.Add(buttons);

            var window = new Window
            {
                Title = title,
                Content = panel,
                Width = 460,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                FlowDirection = FlowDirection.RightToLeft,
                ShowInTaskbar = false
            };
            if (owner != null)
                window.Owner = owner;

            string? result = null;
            okButton.Click += (_, _) =>
            {
                if (string.IsNullOrEmpty(passwordBox.Password))
                {
                    errorText.Visibility = Visibility.Visible;
                    passwordBox.Focus();
                    return;
                }
                result = passwordBox.Password;
                window.DialogResult = true;
                window.Close();
            };
            cancelButton.Click += (_, _) =>
            {
                result = null;
                window.DialogResult = false;
                window.Close();
            };
            window.Loaded += (_, _) =>
            {
                passwordBox.Focus();
                Keyboard.Focus(passwordBox);
            };

            return window.ShowDialog() == true ? result : null;
        }
    }
}
