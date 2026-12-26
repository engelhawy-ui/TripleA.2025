using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.SiteManagement;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class SiteTemplatesContent : UserControl,
        IShellPageLifecycle, IUnsavedChangesSource
    {
        private readonly AppDbContext _context;
        private readonly SiteTemplateService _templateService;
        private bool _initialLoadDone;
        private bool _disposed;
        private bool _closed;
        private string? _pendingIntent;
        private bool _leavePrompting;

        /// <summary>طلب مسار (عقد W4) — لا انتقال رئيسي داخلي هنا حاليًا.</summary>
        public event System.EventHandler<W4RouteRequestedEventArgs>?
            RouteRequested;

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

        public string UnsavedChangesTitle => "قوالب المراحل";

        public System.Threading.Tasks.Task<bool>
            SaveUnsavedChangesAsync() =>
            System.Threading.Tasks.Task.FromResult(true);

        public void DiscardUnsavedChanges()
        {
        }

        public async System.Threading.Tasks.Task<bool>
            ConfirmLeaveAsync()
        {
            if (_leavePrompting)
                return false;
            _leavePrompting = true;
            try
            {
                return await W4LeaveGuard.ConfirmAsync(
                    this, HostWindow);
            }
            finally { _leavePrompting = false; }
        }

        // دورة حياة Shell: تهيئة/تحديث بالنية، وتخلص نهائي فقط
        public void OnShellInitialize(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            _pendingIntent = parameters.GetString(
                ShellParameterKeys.Intent);
            ApplyPermissions();
            if (!_initialLoadDone)
            {
                _initialLoadDone = true;
                _ = LoadThenRunIntentAsync();
            }
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            _pendingIntent = parameters.GetString(
                ShellParameterKeys.Intent);
            _ = RefreshThenRunIntentAsync();
        }

        public void OnShellDispose() => DisposeContent();

        public async System.Threading.Tasks.Task InitializeAsync(
            string? intent)
        {
            _pendingIntent = intent;
            await RefreshThenRunIntentAsync();
        }

        private async System.Threading.Tasks.Task
            LoadThenRunIntentAsync()
        {
            await LoadTemplatesAsync();
            await RunPendingIntentAsync();
        }

        private async System.Threading.Tasks.Task
            RefreshThenRunIntentAsync()
        {
            await RefreshAsync();
            await RunPendingIntentAsync();
        }

        private async System.Threading.Tasks.Task RunPendingIntentAsync()
        {
            string? intent = _pendingIntent;
            _pendingIntent = null;
            if (intent == null || _disposed || _closed)
                return;
            if (!W4IntentLogic.ShouldRunAddIntent(intent,
                    PermissionService.CanCurrentUser(
                        AppPermission.Create)))
            {
                if (intent == W4RouteIntents.Add)
                    PermissionService.RequireOrWarn(
                        AppPermission.Create, HostWindow);
                return;
            }
            await OpenNewTemplateAsync();
        }

        private void ApplyPermissions() =>
            W4PermissionGate.Apply(
                NewTemplateButton, AppPermission.Create);

        // بوابات أزرار الصفوف: تعديل=Edit وتعطيل (حذف)=Delete
        private void GateEditButton_Loaded(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button)
                W4PermissionGate.Apply(button, AppPermission.Edit);
        }

        private void GateDeleteButton_Loaded(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button)
                W4PermissionGate.Apply(button, AppPermission.Delete);
        }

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
            RouteRequested = null;
            _context.Dispose();
        }

        public SiteTemplatesContent(string? intent) : this()
        {
            _pendingIntent = intent;
        }

        public SiteTemplatesContent()
        {
            InitializeComponent();
            _context = new AppDbContext();
            _templateService = new SiteTemplateService(_context);

            ApplyPermissions();
            Loaded += SiteTemplatesWindow_Loaded;
        }

        private async void SiteTemplatesWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_disposed)
                return;
            if (_initialLoadDone)
            {
                await RunPendingIntentAsync();
                return;
            }
            _initialLoadDone = true;
            await LoadThenRunIntentAsync();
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
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Create, HostWindow))
                return;
            await OpenNewTemplateAsync();
        }

        private async System.Threading.Tasks.Task OpenNewTemplateAsync()
        {
            var createWindow = new CreateTemplateWindow();
            if (createWindow.ShowDialog() == true)
            {
                await LoadTemplatesAsync();
            }
        }

        private async void EditTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Edit, HostWindow))
                return;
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
            // التعطيل معروض «حذف» وبوابته Delete كالبوابة المركزية
            // القائمة؛ حارس المعالج هنا وحارس SaveChanges باقيان
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Delete, HostWindow))
                return;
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
