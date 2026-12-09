using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Linq;
using System.Windows;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class AddStageWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteStageService _stageService;
        private readonly int _projectId;

        public AddStageWindow(int projectId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _stageService = new SiteStageService(_context);
            _projectId = projectId;

            Loaded += AddStageWindow_Loaded;
        }

        private async void AddStageWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // تحميل المهندسين
            var engineers = await _context.Engineers.ToListAsync();
            EngineerComboBox.ItemsSource = engineers;
            EngineerComboBox.DisplayMemberPath = "Name";
            EngineerComboBox.SelectedValuePath = "Id";
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // التحقق من الحقول المطلوبة
                if (string.IsNullOrWhiteSpace(StageNameTextBox.Text))
                {
                    MessageBox.Show("اسم المرحلة مطلوب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // [W3] نصيب يدوي مكتوب بقيمة غير رقمية لا يُبتلع بصمت كنصيب فارغ
                decimal? fixedFeeShareOverride = null;
                if (!string.IsNullOrWhiteSpace(FixedFeeShareTextBox.Text))
                {
                    if (!decimal.TryParse(FixedFeeShareTextBox.Text, out decimal shareOverride) || shareOverride < 0)
                    {
                        MessageBox.Show("نصيب الأتعاب اليدوي يجب أن يكون رقمًا صحيحًا (أو اتركه فارغًا للتوزيع بالوزن)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    fixedFeeShareOverride = shareOverride;
                }

                // إنشاء المرحلة
                var stage = new SiteProjectStage
                {
                    ProjectId = _projectId,
                    StageName = StageNameTextBox.Text,
                    Description = DescriptionTextBox.Text,
                    SortOrder = int.TryParse(SortOrderTextBox.Text, out int sortOrder) ? sortOrder : 1,
                    PlannedDurationDays = int.TryParse(PlannedDurationTextBox.Text, out int duration) ? duration : 1,
                    Weight = decimal.TryParse(WeightTextBox.Text, out decimal weight) ? weight : 10m,
                    IsInContractScope = InContractScopeCheckBox.IsChecked ?? true,
                    FixedFeeShareOverride = fixedFeeShareOverride,
                    ResponsibleEngineerId = EngineerComboBox.SelectedValue as int?,
                    Contractor = ContractorTextBox.Text,
                    Notes = NotesTextBox.Text,
                    Status = "لم تبدأ",
                    ProgressPercentage = 0m,
                    LastUpdatedAt = DateTime.UtcNow
                };

                _context.SiteProjectStages.Add(stage);
                await _context.SaveChangesAsync();

                MessageBox.Show("تم إضافة المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إضافة المرحلة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
