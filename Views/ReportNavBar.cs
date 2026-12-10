// ReportNavBar.cs
// شريط تنقل موحّد لصفحات التقارير الفرعية: «رجوع لمركز التقارير» + «الرئيسية».
// يُحقن برمجيًا أعلى محتوى النافذة من App.xaml.cs حتى لا نعدّل تخطيط كل صفحة.
// سبب وجوده: صفحات التقارير كانت بلا أي زر رجوع، وزر «إغلاق» فيها كان يغلق
// البرنامج كله لأنها النافذة الوحيدة المفتوحة (شبكة أمان الإغلاق في App).
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SimpleAccountingAppNew.Views
{
    public static class ReportNavBar
    {
        private const string AttachedTag = "ReportNavBarAttached";

        public static void Attach(Window window, bool showBackToReportsCenter)
        {
            if (window.Tag as string == AttachedTag)
                return;
            window.Tag = AttachedTag;

            var originalContent = window.Content as UIElement;
            if (originalContent == null)
                return;

            var bar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x3E, 0x50)),
                Padding = new Thickness(12, 8, 12, 8)
            };

            var panel = new StackPanel { Orientation = Orientation.Horizontal };

            if (showBackToReportsCenter)
            {
                var backButton = CreateButton("⬅ رجوع لمركز التقارير");
                backButton.Click += (_, _) => Navigate(window, new ReportsCenterWindow());
                panel.Children.Add(backButton);
            }

            var homeButton = CreateButton("🏠 الرئيسية");
            homeButton.Click += (_, _) => Navigate(window, new HomePage());
            panel.Children.Add(homeButton);

            bar.Child = panel;

            var dock = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(bar, Dock.Top);
            dock.Children.Add(bar);
            window.Content = null;
            dock.Children.Add(originalContent);
            window.Content = dock;
        }

        private static Button CreateButton(string text)
        {
            return new Button
            {
                Content = text,
                Margin = new Thickness(0, 0, 10, 0),
                Padding = new Thickness(16, 7, 16, 7),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x34, 0x98, 0xDB)),
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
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
