using System.Windows;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    /// <summary>نافذة توقف مرحلة: سبب + إظهار السبب للعميل في التقرير.</summary>
    public partial class PauseStageWindow : Window
    {
        public string Reason { get; private set; } = string.Empty;
        public bool ShowReasonToClient { get; private set; } = true;

        public PauseStageWindow(string stageName)
        {
            InitializeComponent();
            Title = $"توقف مرحلة: {stageName}";
            Loaded += (_, _) => ReasonTextBox.Focus();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(ReasonTextBox.Text))
            {
                MessageBox.Show("سبب التوقف مطلوب", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Reason = ReasonTextBox.Text.Trim();
            ShowReasonToClient = ShowReasonCheckBox.IsChecked ?? true;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
