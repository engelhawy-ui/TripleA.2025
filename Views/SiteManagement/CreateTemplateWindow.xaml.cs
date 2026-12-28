using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;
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
            _context = AppDbContextFactory.Default.CreateDbContext();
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
                ArabicError.Show(this, "تحميل أنواع المشاريع", ex.InnerException ?? ex);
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
                AppDialogs.Warning("يرجى إدخال اسم القالب", "تنبيه");
                return;
            }

            if (ProjectTypeComboBox.SelectedItem == null)
            {
                AppDialogs.Warning("يرجى اختيار نوع المشروع", "تنبيه");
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

                AppDialogs.Success("تم إنشاء القالب بنجاح — أضف مراحله الآن", "نجاح");
                new EditTemplateWindow(template.Id).ShowDialog();
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                ArabicError.Show(this, "إنشاء القالب", ex.InnerException ?? ex);
            }
        }
    }
}
