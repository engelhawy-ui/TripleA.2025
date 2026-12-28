using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى سجل حركات الخزينة
    /// (W5-wire): دورة الحياة الرسمية تضبط IsHostedInShell
    /// من المحتوى نفسه، والتحديث عند التفعيل يعيد التحميل
    /// بفلاتر الشاشة الحالية. زر «رجوع للخزينة» و«رجوع
    /// لمركز التقارير» يبقيان ظاهرين مستضافًا ويطلبان
    /// مساري treasury/reports-center عبر RouteRequested
    /// إن اشترك W1 بدل إغلاق الحامل (الذي كان سيغلق Shell
    /// نفسها)؛ وبلا مشترك ينتقل مركزيًا في Shell.
    /// العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class TreasuryHistoryContent
        : IShellPageLifecycle, IShellDirtySource
    {
        // وجه الاستضافة المشترك؛ كسول لأن FindName
        // يحتاج InitializeComponent منجزًا
        private AccountsShellHostingBehavior? _hostingBacking;
        private AccountsShellHostingBehavior _hosting =>
            _hostingBacking ??= new AccountsShellHostingBehavior(
                this, "HomeButton", "ExitButton");

        private bool _cleanedUp => _hosting.IsCleanedUp;

        /// <summary>طلب انتقال لمسار Shell (routeKey + معاملات).</summary>
        public event EventHandler<HomeRouteRequest>? RouteRequested
        {
            add => _hosting.RouteRequested += value;
            remove => _hosting.RouteRequested -= value;
        }

        internal bool RequestRoute(
            string routeKey,
            IReadOnlyDictionary<string, string>? parameters = null) =>
            _hosting.RequestRoute(routeKey, parameters);

        // أزرار الرجوع لا تُخفى: وجهتها مسار Shell
        // بطلب RouteRequested لا إغلاق الحامل
        public bool IsHostedInShell
        {
            get => _hosting.IsHostedInShell;
            set => _hosting.IsHostedInShell = value;
        }

        /// <summary>
        /// لا أزرار تحرير/حذف في السجل؛ الاعتماد على صلاحية
        /// المسار (ViewReports) عند W1 كما كان.
        /// </summary>
        internal void ApplyPermissionGates()
        {
        }

        public void OnShellInitialize(NavigationParameters parameters)
        {
            IsHostedInShell = true;
            ApplyPermissionGates();
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            IsHostedInShell = true;
            ApplyPermissionGates();
            RefreshData();
        }

        public void OnShellDispose() => Cleanup();

        /// <summary>لا نموذج تحرير في السجل؛ المغادرة لا تُحجب.</summary>
        public bool HasUnsavedChanges => false;

        public string UnsavedChangesTitle => "سجل حركات الخزينة";

        public Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(true);

        public void DiscardUnsavedChanges()
        {
        }

        /// <summary>تحديث الحركات بفلاتر الشاشة الحالية نفسها.</summary>
        public void RefreshData()
        {
            if (!_cleanedUp)
                _ = InitializeAsync();
        }

        public Task<bool> ConfirmLeaveAsync()
            => _hosting.ConfirmLeaveAsync(this);

        /// <summary>
        /// تنظيف عند الإزالة النهائية فقط: إيقاف قبول نتائج
        /// التحميل الجاري والتخلص من السياق مرة واحدة.
        /// </summary>
        public void Cleanup()
        {
            if (!_hosting.TryBeginCleanup())
                return;
            _closed = true;
            _dbContext.Dispose();
        }
    }
}
