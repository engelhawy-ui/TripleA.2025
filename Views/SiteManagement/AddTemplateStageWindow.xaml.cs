using SimpleAccountingAppNew.Models.SiteManagement;
using System.Windows;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class AddTemplateStageWindow : Window
    {
        private SiteWorkflowTemplateStage _stage;

        public AddTemplateStageWindow()
        {
            InitializeComponent();
            _stage = new SiteWorkflowTemplateStage();
        }

        public AddTemplateStageWindow(SiteWorkflowTemplateStage existingStage)
        {
            InitializeComponent();
            // نسخة للتحرير حتى لا يغيّر «إلغاء» المرحلة الأصلية
            _stage = new SiteWorkflowTemplateStage
            {
                Id = existingStage.Id,
                TemplateId = existingStage.TemplateId,
                ParentStageId = existingStage.ParentStageId,
                SortOrder = existingStage.SortOrder,
                StageName = existingStage.StageName,
                Description = existingStage.Description,
                PlannedDurationDays = existingStage.PlannedDurationDays,
                DefaultWeight = existingStage.DefaultWeight
            };

            // Load existing data
            StageNameTextBox.Text = _stage.StageName;
            DescriptionTextBox.Text = _stage.Description;
            DurationTextBox.Text = _stage.PlannedDurationDays?.ToString() ?? "";
            WeightTextBox.Text = _stage.DefaultWeight.ToString();
        }

        public SiteWorkflowTemplateStage GetStage()
        {
            return _stage;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            // التحقق من الحقول المطلوبة
            if (string.IsNullOrWhiteSpace(StageNameTextBox.Text))
            {
                AppDialogs.Show("يرجى إدخال اسم المرحلة", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!int.TryParse(DurationTextBox.Text, out int duration) || duration <= 0)
            {
                AppDialogs.Show("يرجى إدخال مدة صحيحة (عدد أيام)", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(WeightTextBox.Text, out decimal weight) || weight <= 0)
            {
                AppDialogs.Show("يرجى إدخال وزن صحيح", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Update stage
            _stage.StageName = StageNameTextBox.Text;
            _stage.Description = DescriptionTextBox.Text;
            _stage.PlannedDurationDays = duration;
            _stage.DefaultWeight = weight;

            DialogResult = true;
            Close();
        }
    }
}
