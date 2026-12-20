using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Linq;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class AddDailyLogWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteDailyLogService _dailyLogService;
        private readonly int _projectId;
        private bool _isSaving;

        public AddDailyLogWindow(int projectId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _dailyLogService = new SiteDailyLogService(_context);
            _projectId = projectId;

            Loaded += AddDailyLogWindow_Loaded;
        }

        private async void AddDailyLogWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // تعيين التاريخ الافتراضي لليوم
                LogDatePicker.SelectedDate = DateTime.Today;

                // تحميل المراحل
                var stages = await _context.SiteProjectStages
                    .Where(s => s.ProjectId == _projectId)
                    .OrderBy(s => s.SortOrder)
                    .ToListAsync();

                StageComboBox.ItemsSource = stages;
                StageComboBox.DisplayMemberPath = "StageName";
                StageComboBox.SelectedValuePath = "Id";
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل مراحل اليومية", ex.InnerException ?? ex);
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isSaving) return;
            _isSaving = true;
            try
            {
                // التحقق من التاريخ
                if (!LogDatePicker.SelectedDate.HasValue)
                {
                    MessageBox.Show("التاريخ مطلوب", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (LogDatePicker.SelectedDate.Value.Date > DateTime.Today)
                {
                    MessageBox.Show("تاريخ اليومية في المستقبل", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (string.IsNullOrWhiteSpace(WorksCompletedTextBox.Text)
                    && string.IsNullOrWhiteSpace(WorksInProgressTextBox.Text)
                    && string.IsNullOrWhiteSpace(ProblemsTextBox.Text)
                    && string.IsNullOrWhiteSpace(TechnicalNotesTextBox.Text))
                {
                    MessageBox.Show("اكتب على الأقل بندًا واحدًا في اليومية (أعمال منجزة/جارية/مشاكل/ملاحظات)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // إنشاء اليومية
                var log = new SiteDailyLog
                {
                    ProjectId = _projectId,
                    StageId = StageComboBox.SelectedValue as int?,
                    LogDate = LogDatePicker.SelectedDate.Value,
                    WorksCompleted = WorksCompletedTextBox.Text,
                    WorksInProgress = WorksInProgressTextBox.Text,
                    LaborTeams = LaborTextBox.Text,
                    Equipment = EquipmentTextBox.Text,
                    Materials = MaterialsTextBox.Text,
                    Problems = ProblemsTextBox.Text,
                    TechnicalNotes = TechnicalNotesTextBox.Text,
                    RequiredActions = RequiredActionsTextBox.Text,
                    LogStatus = "مسودة"
                };

                await _dailyLogService.AddDailyLogAsync(log);

                MessageBox.Show("تم إضافة اليومية بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إضافة اليومية: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isSaving = false;
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
