using System.Windows;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class TreasuryWindow : Window
    {
        public TreasuryWindow()
        {
            InitializeComponent();
            MainFrame.Navigate(new TreasuryPage());
        }
    }
}
