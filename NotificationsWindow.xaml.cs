using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    public partial class NotificationsWindow : Window
    {
        public NotificationsWindow()
        {
            InitializeComponent();
            MainFrame.Content = new NotificationsPage();
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            WindowStateService.Navigate(this, new HomePage());
        }
    }
}
