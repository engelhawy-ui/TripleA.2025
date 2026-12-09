using System.Windows;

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
            this.Hide();
            HomePage homePage = new HomePage();
            homePage.Show();
            Close();
        }
    }
}
