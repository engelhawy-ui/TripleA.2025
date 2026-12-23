using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Linq;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class AddStageWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteStageService _stageService;
        private readonly int _projectId;
        private bool _isSaving;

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
            try
            {
                // تحميل المهندسين
                var engineers = await _context.Engineers.ToListAsync();
                EngineerComboBox.ItemsSource = engineers;
                EngineerComboBox.DisplayMemberPath = "Name";
                EngineerComboBox.SelectedValuePath = "Id";
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "تحميل المهندسين للمرحلة", ex.InnerException ?? ex);
            }
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isSaving) return;
            _isSaving = true;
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

                // ميزانية تقديرية مكتوبة بقيمة غير رقمية لا تُبتلع بصمت كفارغة
                decimal? estimatedBudget = null;
                if (!string.IsNullOrWhiteSpace(EstimatedBudgetTextBox.Text))
                {
                    if (!decimal.TryParse(EstimatedBudgetTextBox.Text, out decimal budget) || budget < 0)
                    {
                        MessageBox.Show("الميزانية التقديرية يجب أن تكون رقمًا صحيحًا غير سالب (أو اتركها فارغة بلا ميزانية)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    estimatedBudget = budget;
                }

                // أرقام مكتوبة بشكل خاطئ لا تُستبدل بقيم افتراضية بصمت
                int? sortOrder = null;
                if (!string.IsNullOrWhiteSpace(SortOrderTextBox.Text))
                {
                    if (!int.TryParse(SortOrderTextBox.Text, out int so) || so < 1)
                    {
                        MessageBox.Show("ترتيب المرحلة يجب أن يكون رقمًا صحيحًا موجبًا (أو اتركه فارغًا ليُضاف في النهاية)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    sortOrder = so;
                }
                int? duration = null;
                if (!string.IsNullOrWhiteSpace(PlannedDurationTextBox.Text))
                {
                    if (!int.TryParse(PlannedDurationTextBox.Text, out int d) || d < 1)
                    {
                        MessageBox.Show("المدة المخططة يجب أن تكون عدد أيام موجبًا (أو اتركها فارغة)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    duration = d;
                }
                // مسح الوزن خطأ صريح — لا رجوع صامت لوزن افتراضي
                if (string.IsNullOrWhiteSpace(WeightTextBox.Text)
                    || !decimal.TryParse(WeightTextBox.Text, out decimal weight)
                    || weight <= 0)
                {
                    MessageBox.Show("وزن المرحلة مطلوب ويجب أن يكون رقمًا موجبًا — اكتب الوزن صراحة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (sortOrder == null)
                {
                    var maxSort = await _context.SiteProjectStages
                        .Where(st => st.ProjectId == _projectId)
                        .Select(st => (int?)st.SortOrder)
                        .MaxAsync();
                    sortOrder = (maxSort ?? 0) + 1;
                }

                // إنشاء المرحلة
                var stage = new SiteProjectStage
                {
                    ProjectId = _projectId,
                    StageName = StageNameTextBox.Text.Trim(),
                    Description = DescriptionTextBox.Text,
                    SortOrder = sortOrder.Value,
                    PlannedDurationDays = duration,
                    Weight = weight,
                    IsInContractScope = InContractScopeCheckBox.IsChecked ?? true,
                    FixedFeeShareOverride = fixedFeeShareOverride,
                    EstimatedBudget = estimatedBudget,
                    ResponsibleEngineerId = EngineerComboBox.SelectedValue as int?,
                    Contractor = ContractorTextBox.Text,
                    Notes = NotesTextBox.Text,
                    Status = "لم تبدأ",
                    ProgressPercentage = 0m,
                    LastUpdatedAt = DateTime.UtcNow
                };

                _context.SiteProjectStages.Add(stage);
                await _context.SaveChangesAsync();

                // مرحلة جديدة بنسبة 0% تخفّض نسبة إنجاز المشروع —
                // تُعاد حسابها فورًا من المراحل النهائية فقط
                // بالمنطق الموحد الوحيد (بندا 3 و5): إضافة مرحلة
                // لمشروع مكتمل تخرجه من الإكمال وتمسح CompletedAt.
                var project = await _context.SiteProjects
                    .Include(p => p.Stages)
                    .FirstOrDefaultAsync(p => p.Id == _projectId);
                if (project != null)
                {
                    SiteProjectService.ApplyLeafProgressAndStatus(
                        project, project.Stages, DateTime.UtcNow);
                    project.UpdatedAt = DateTime.UtcNow;
                    await _context.SaveChangesAsync();
                }

                MessageBox.Show("تم إضافة المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إضافة المرحلة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
