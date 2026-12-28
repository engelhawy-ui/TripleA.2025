using System.Windows;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.Workflow
{
    public partial class StageEditDialog : Window
    {
        public WorkflowStage? Stage { get; private set; }
        public string StageName { get; private set; } = "";

        public StageEditDialog(string? existingName = null)
        {
            InitializeComponent();
            
            if (!string.IsNullOrEmpty(existingName))
            {
                Title = "تعديل مرحلة";
                StageNameTextBox.Text = existingName;
            }
            else
            {
                Title = "إضافة مرحلة جديدة";
            }

            Loaded += (_, _) => { StageNameTextBox.Focus(); StageNameTextBox.SelectAll(); };
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            var name = StageNameTextBox.Text.Trim();
            
            if (string.IsNullOrEmpty(name))
            {
                AppDialogs.Show("يرجى إدخال اسم المرحلة", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            StageName = name;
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
