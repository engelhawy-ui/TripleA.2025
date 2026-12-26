using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.SiteManagement;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class SiteTemplatesContent : UserControl
    {
        private readonly AppDbContext _context;
        private readonly SiteTemplateService _templateService;
        private bool _initialLoadDone;
        private bool _disposed;
        private bool _closed;

        /// <summary>هل المحتوى معروض داخل Shell (لا نافذة كلاسيكية)؟</summary>
        public bool IsHostedInShell { get; private set; }

        private Window? HostWindow => Window.GetWindow(this);

        /// <summary>استضافة Shell: لا كروم تنقل مكرر هنا أصلًا؛ العلم لعقد المضيف فقط.</summary>
        public void SetHostedInShell(bool hosted) => IsHostedInShell = hosted;

        /// <summary>تحديث صريح عند تفعيل المسار.</summary>
        public async System.Threading.Tasks.Task RefreshAsync()
        {
            if (_disposed)
                return;
            _initialLoadDone = true;
            await LoadTemplatesAsync();
        }

        /// <summary>لا مسودة بيانات هنا: التحرير في حوارات مركزة.</summary>
        public bool HasUnsavedChanges => false;

        public void OnHostWindowClosing(
            System.ComponentModel.CancelEventArgs e)
        {
            if (!e.Cancel)
                _closed = true;
        }

        public void DisposeContent()
        {
            if (_disposed)
                return;
            _disposed = true;
            _closed = true;
            Loaded -= SiteTemplatesWindow_Loaded;
            _context.Dispose();
        }

        public SiteTemplatesContent()
        {
            InitializeComponent();
            _context = new AppDbContext();
            _templateService = new SiteTemplateService(_context);

            Loaded += SiteTemplatesWindow_Loaded;
        }

        private async void SiteTemplatesWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_disposed || _initialLoadDone)
                return;
            _initialLoadDone = true;
            await LoadTemplatesAsync();
        }

        private async System.Threading.Tasks.Task LoadTemplatesAsync()
        {
            try
            {
                var templates = await _templateService.GetAllTemplatesAsync();
                if (_closed)
                    return;
                TemplatesItemsControl.ItemsSource = templates;
            }
            catch (Exception ex)
            {
                if (!_closed)
                    ArabicError.Show(HostWindow, "تحميل قوالب المراحل", ex);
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
                var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask(HostWindow, "هل أنت متأكد من تعطيل هذا القالب؟ لن يظهر في قوائم القوالب بعد ذلك.", "تأكيد", yesText: "نعم، عطّل");
                if (result)
                {
                    try
                    {
                        await _templateService.DisableTemplateAsync(templateId);
                        await LoadTemplatesAsync();
                        MessageBox.Show("تم تعطيل القالب بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "تعطيل القالب", ex);
                    }
                }
            }
        }
    }
}
