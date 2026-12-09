using System.Windows;

namespace SimpleAccountingAppNew
{
    public partial class ProfessionalContractsWindow : Window
    {
        public ProfessionalContractsWindow()
        {
            InitializeComponent();
            Loaded += Window_Loaded;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            ContentHost.Content = new ProfessionalContractsPage(null);
        }
    }
}
