using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class EditTemplateWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteTemplateService _templateService;
        private readonly int _templateId;
        private SiteWorkflowTemplate? _template;
        private List<SiteWorkflowTemplateStage> _stages = new List<SiteWorkflowTemplateStage>();

        public EditTemplateWindow(int templateId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _templateService = new SiteTemplateService(_context);
            _templateId = templateId;

            Loaded += EditTemplateWindow_Loaded;
        }

        private async void EditTemplateWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // LoadTemplateDataAsync تحمّل الأنواع وتختار النوع الصحيح — تحميل ثانٍ كان يمسح الاختيار
            await LoadTemplateDataAsync();
        }

        private async System.Threading.Tasks.Task LoadTemplateDataAsync()
        {
            try
            {
                _template = await _context.SiteWorkflowTemplates
                    .Include(t => t.Stages)
                    .Include(t => t.ProjectType)
                    .FirstOrDefaultAsync(t => t.Id == _templateId);

                if (_template != null)
                {
                    TemplateNameTextBox.Text = _template.TemplateName;
                    DescriptionTextBox.Text = _template.Description;

                    // Load project types first
                    await LoadProjectTypesAsync();

                    // Select the correct project type
                    for (int i = 0; i < ProjectTypeComboBox.Items.Count; i++)
                    {
                        if (ProjectTypeComboBox.Items[i] is ComboBoxItem item && item.Tag is int typeId && typeId == _template.ProjectTypeId)
                        {
                            ProjectTypeComboBox.SelectedIndex = i;
                            break;
                        }
                    }

                    // Load stages
                    _stages = _template.Stages.OrderBy(s => s.SortOrder).ToList();
                    StagesItemsControl.ItemsSource = _stages;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل بيانات القالب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async System.Threading.Tasks.Task LoadProjectTypesAsync()
        {
            try
            {
                var projectTypes = await _context.SiteProjectTypes.Where(t => t.IsActive).ToListAsync();
                ProjectTypeComboBox.Items.Clear();
                foreach (var type in projectTypes)
                {
                    ProjectTypeComboBox.Items.Add(new ComboBoxItem { Content = type.TypeName, Tag = type.Id });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل أنواع المشاريع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddStageButton_Click(object sender, RoutedEventArgs e)
        {
            var addStageWindow = new AddTemplateStageWindow();
            if (addStageWindow.ShowDialog() == true)
            {
                var newStage = addStageWindow.GetStage();
                newStage.SortOrder = _stages.Count + 1;
                _stages.Add(newStage);
                StagesItemsControl.ItemsSource = null;
                StagesItemsControl.ItemsSource = _stages;
            }
        }

        private void EditStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is SiteWorkflowTemplateStage stage)
            {
                {
                    var editStageWindow = new AddTemplateStageWindow(stage);
                    if (editStageWindow.ShowDialog() == true)
                    {
                        var updatedStage = editStageWindow.GetStage();
                        stage.StageName = updatedStage.StageName;
                        stage.Description = updatedStage.Description;
                        stage.PlannedDurationDays = updatedStage.PlannedDurationDays;
                        stage.DefaultWeight = updatedStage.DefaultWeight;

                        StagesItemsControl.ItemsSource = null;
                        StagesItemsControl.ItemsSource = _stages;
                    }
                }
            }
        }

        private void DeleteStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is SiteWorkflowTemplateStage stage)
            {
                var result = MessageBox.Show("هل أنت متأكد من حذف هذه المرحلة؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    {

                        _stages.Remove(stage);
                        // Reorder stages
                        for (int i = 0; i < _stages.Count; i++)
                        {
                            _stages[i].SortOrder = i + 1;
                        }
                        StagesItemsControl.ItemsSource = null;
                        StagesItemsControl.ItemsSource = _stages;
                    }
                }
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            // التحقق من الحقول المطلوبة
            if (string.IsNullOrWhiteSpace(TemplateNameTextBox.Text))
            {
                MessageBox.Show("يرجى إدخال اسم القالب", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (ProjectTypeComboBox.SelectedItem == null)
            {
                MessageBox.Show("يرجى اختيار نوع المشروع", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Update template info
                _template.TemplateName = TemplateNameTextBox.Text;
                _template.ProjectTypeId = (int)((ComboBoxItem)ProjectTypeComboBox.SelectedItem).Tag;
                _template.Description = DescriptionTextBox.Text;
                _template.UpdatedAt = DateTime.UtcNow;

                // Update stages in ONE save (حفظان متتاليان كانا يتركان القالب بلا مراحل لو فشل الثاني)
                var oldStages = await _context.SiteWorkflowTemplateStages
                    .Where(s => s.TemplateId == _templateId).ToListAsync();
                _context.SiteWorkflowTemplateStages.RemoveRange(oldStages);
                var copies = new Dictionary<int, SiteWorkflowTemplateStage>();
                foreach (var stage in _stages)
                {
                    var copy = new SiteWorkflowTemplateStage
                    {
                        TemplateId = _templateId,
                        StageName = stage.StageName,
                        Description = stage.Description,
                        SortOrder = stage.SortOrder,
                        PlannedDurationDays = stage.PlannedDurationDays,
                        DefaultWeight = stage.DefaultWeight
                    };
                    if (stage.Id != 0) copies[stage.Id] = copy;
                    _context.SiteWorkflowTemplateStages.Add(copy);
                }
                // ربط المراحل الفرعية بنسخ آبائها الجديدة (المعرفات القديمة تُحذف في نفس الحفظ)
                foreach (var stage in _stages.Where(st => st.ParentStageId.HasValue))
                {
                    if (stage.Id != 0 && copies.TryGetValue(stage.Id, out var copy)
                        && copies.TryGetValue(stage.ParentStageId!.Value, out var parentCopy))
                    {
                        copy.ParentStage = parentCopy;
                    }
                }

                await _context.SaveChangesAsync();

                MessageBox.Show("تم حفظ التعديلات بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حفظ التعديلات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
