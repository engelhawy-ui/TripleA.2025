using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class SiteTemplatesWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly SiteTemplateService _templateService;

        public SiteTemplatesWindow()
        {
            InitializeComponent();
            _context = new AppDbContext();
            _templateService = new SiteTemplateService(_context);

            Loaded += SiteTemplatesWindow_Loaded;
        }

        private async void SiteTemplatesWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadTemplatesAsync();
        }

        private async System.Threading.Tasks.Task LoadTemplatesAsync()
        {
            try
            {
                var templates = await _templateService.GetAllTemplatesAsync();
                TemplatesItemsControl.ItemsSource = templates;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل القوالب: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void NewTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            var createWindow = new CreateTemplateWindow();
            if (createWindow.ShowDialog() == true)
            {
                await LoadTemplatesAsync();
            }
        }

        private async void EditTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int templateId)
            {
                var editWindow = new EditTemplateWindow(templateId);
                if (editWindow.ShowDialog() == true)
                {
                    await LoadTemplatesAsync();
                }
            }
        }

        private async void DeleteTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int templateId)
            {
                var result = MessageBox.Show("هل أنت متأكد من حذف هذا القالب؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        await _templateService.DisableTemplateAsync(templateId);
                        await LoadTemplatesAsync();
                        MessageBox.Show("تم حذف القالب بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"خطأ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }
    }
}
