using System.Windows;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class MaterialReportWindow : Window
    {
        public MaterialReportWindow(string report)
        {
            InitializeComponent();
            ReportTextBox.Text = report;
        }
        private void CopyButton_Click(object sender, RoutedEventArgs e)
            => Clipboard.SetText(ReportTextBox.Text);
        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    }
}
