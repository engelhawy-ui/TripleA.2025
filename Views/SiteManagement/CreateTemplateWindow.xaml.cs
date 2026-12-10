using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System.Windows;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class CreateTemplateWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteTemplateService _templateService;

        public CreateTemplateWindow()
        {
            InitializeComponent();
            _context = new AppDbContext();
            _templateService = new SiteTemplateService(_context);

            Loaded += CreateTemplateWindow_Loaded;
        }

        private async void CreateTemplateWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadProjectTypesAsync();
        }

        private async System.Threading.Tasks.Task LoadProjectTypesAsync()
        {
            try
            {
                var projectTypes = await _context.SiteProjectTypes.Where(t => t.IsActive).ToListAsync();
                ProjectTypeComboBox.Items.Clear();
                foreach (var type in projectTypes)
                {
                    ProjectTypeComboBox.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = type.TypeName, Tag = type.Id });
                }
                if (ProjectTypeComboBox.Items.Count > 0)
                    ProjectTypeComboBox.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل أنواع المشاريع: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                var template = new SiteWorkflowTemplate
                {
                    TemplateName = TemplateNameTextBox.Text,
                    ProjectTypeId = (int)((System.Windows.Controls.ComboBoxItem)ProjectTypeComboBox.SelectedItem).Tag,
                    Description = DescriptionTextBox.Text,
                    IsActive = true,
                    CreatedAt = System.DateTime.UtcNow
                };

                await _templateService.CreateTemplateAsync(template);

                MessageBox.Show("تم إنشاء القالب بنجاح — أضف مراحله الآن", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                new EditTemplateWindow(template.Id).ShowDialog();
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء القالب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
