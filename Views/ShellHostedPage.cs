// ShellHostedPage.cs
// [توحيد Hosting — بعد حسم الترقية] قاعدة واحدة للصفحات السبع التي
// كانت تكرر ملف *.Hosting.cs حرفيًا (122 سطرًا × 7، لا يختلف إلا اسم
// الصفحة): الإعدادات وفروعها والمساعد الذكي وعناصر القوالب وأسعار
// الخامات. كلها كانت Page أصلًا وتبقى Page — نقاط الدخول المستضافة
// مكتوبة النوع Page — لكنها ترث الآن هذه القاعدة بدل التفويض
// المنسوخ، تمامًا كما ترث شاشات المحتوى ReportsAdminContentBase.
// السلوك نفسه لم يتغير: التفويض إلى ReportsAdminContentBehavior
// المشترك، وسطح الاستضافة ذاته (إخفاء كروم Shell، حارس الصلاحية،
// دورة الحياة بالبارامترات/intents، مصدر التغييرات غير المحفوظة +
// ConfirmLeaveAsync، طلبات المسار، التحديث، وتنظيف الإزالة النهائية).
// العقد: docs/shell-w6-wire-contract.md.
//
// جذر XAML لكل صفحة وارثة يجب أن يكون views:ShellHostedPage لا
// Page: الـpartial المولّد يأخذ قاعدته من الجذر، واختلافها عن قاعدة
// الكود يكسر البناء (CS0263 — الدرس نفسه الموثق في
// ReportsAdminContentBase واختبارات ShellW6HostingTests).
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    public abstract class ShellHostedPage : Page,
        IShellPageLifecycle, IShellDirtySource
    {
        private readonly ReportsAdminContentBehavior _hosting;

        protected ShellHostedPage()
        {
            // كان يُنشأ في منشئ كل صفحة قبل InitializeComponent؛
            // منشئ القاعدة يسبقه دائمًا، والسلوك لا يلمس المحتوى
            // عند الإنشاء (يخزن المالك ويشترك في Loaded فقط).
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
        }

        public bool IsShellHosted
        {
            get => _hosting.IsShellHosted;
            set => _hosting.IsShellHosted = value;
        }

        protected Window? HostWindow => _hosting.HostWindow;

        public event EventHandler<HomeRouteRequest>? RouteRequested
        {
            add => _hosting.RouteRequested += value;
            remove => _hosting.RouteRequested -= value;
        }

        public event EventHandler<bool?>? CloseRequested
        {
            add => _hosting.CloseRequested += value;
            remove => _hosting.CloseRequested -= value;
        }

        public string UnsavedChangesTitle => _hosting.UnsavedChangesTitle;

        /// <summary>حالة الاتساخ كما تعرفها الشاشة نفسها. مجرّدة
        /// عمدًا: لو كانت افتراضية في القاعدة وأعادت الشاشة تعريفها
        /// دون override لاختبأت عن إرسال الواجهة IShellDirtySource
        /// وبقي حارس المغادرة يقرأ قيمة القاعدة صامتًا.</summary>
        public abstract bool HasUnsavedChanges { get; }

        public Task<bool> SaveUnsavedChangesAsync() =>
            _hosting.SaveUnsavedChangesAsync();

        public void DiscardUnsavedChanges() =>
            _hosting.DiscardUnsavedChanges();

        /// <summary>Leave confirmation for the host (central Arabic
        /// save/discard/stay dialog). W1 calls this or the central
        /// guard with this page as source, never both.</summary>
        public Task<bool> ConfirmLeaveAsync(Window? owner) =>
            _hosting.ConfirmLeaveAsync(owner);

        public void OnShellInitialize(NavigationParameters parameters) =>
            _hosting.OnShellInitialize(parameters);

        public void OnShellRefresh(NavigationParameters parameters) =>
            _hosting.OnShellRefresh(parameters);

        public void OnShellDispose() => _hosting.OnShellDispose();

        /// <summary>Final-removal cleanup, once only.</summary>
        public void Cleanup() => _hosting.Cleanup();

        protected void ConfigureShellHosting(
            string? unsavedTitle = null,
            Func<bool>? hasUnsavedChanges = null,
            Func<Task<bool>>? saveUnsavedChanges = null,
            Action? discardUnsavedChanges = null,
            Action<NavigationParameters>? applyParameters = null,
            Action? refreshOnActivate = null,
            Action? cleanup = null) =>
            _hosting.ConfigureShellHosting(
                unsavedTitle, hasUnsavedChanges, saveUnsavedChanges,
                discardUnsavedChanges, applyParameters,
                refreshOnActivate, cleanup);

        protected void RegisterShellChrome(params FrameworkElement?[] chrome) =>
            _hosting.RegisterShellChrome(chrome);

        protected bool TryRequestRoute(
            string routeKey, NavigationParameters? parameters = null) =>
            _hosting.TryRequestRoute(routeKey, parameters);

        protected bool RaiseRouteRequested(HomeRouteRequest request) =>
            _hosting.RaiseRouteRequested(request);

        protected bool RaiseCloseRequested(bool? dialogResult) =>
            _hosting.RaiseCloseRequested(dialogResult);

        protected void NavigateToRoute(
            string routeKey,
            NavigationParameters? parameters = null) =>
            _hosting.NavigateToRoute(routeKey, parameters);

        protected void CloseHost(bool? dialogResult = null) =>
            _hosting.CloseHost(dialogResult);

        protected void GuardPagePermissionOnLoad(AppPermission permission) =>
            _hosting.GuardPagePermissionOnLoad(permission);

        protected void EnableDirtyTracking(
            Func<DependencyObject, bool>? isOwnSource = null,
            Action? onDirty = null) =>
            _hosting.EnableDirtyTracking(isOwnSource, onDirty);

        protected void ResetTrackedDirty() => _hosting.ResetTrackedDirty();

        protected void MarkTrackedDirty() => _hosting.MarkTrackedDirty();

        protected IDisposable SuspendDirtyTracking() =>
            _hosting.SuspendDirtyTracking();

        protected bool TrackedDirty => _hosting.TrackedDirty;

        /// <summary>In-frame switch guard (discard/stay).</summary>
        protected bool ConfirmDiscardIfDirtyForSwitch() =>
            _hosting.ConfirmDiscardIfDirtyForSwitch();

    }
}
