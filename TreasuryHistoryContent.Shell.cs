using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
        private bool _isHostedInShell;
        private bool _cleanedUp;

        /// <summary>طلب انتقال لمسار Shell (routeKey + معاملات).</summary>
        public event EventHandler<HomeRouteRequest>? RouteRequested;

        internal bool RequestRoute(
            string routeKey,
            IReadOnlyDictionary<string, string>? parameters = null) =>
            AccountsShellHosting.TryRequestRoute(
                RouteRequested, this, routeKey, parameters);

        public bool IsHostedInShell
        {
            get => _isHostedInShell;
            set
            {
                _isHostedInShell = value;
                // أزرار الرجوع لا تُخفى: وجهتها مسار Shell
                // بطلب RouteRequested لا إغلاق الحامل
                AccountsShellHosting.ApplyChrome(
                    this, value, "HomeButton", "ExitButton");
            }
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
            => AccountsShellHosting.ConfirmLeaveAsync(
                this, IsHostedInShell, this);

        /// <summary>
        /// تنظيف عند الإزالة النهائية فقط: إيقاف قبول نتائج
        /// التحميل الجاري والتخلص من السياق مرة واحدة.
        /// </summary>
        public void Cleanup()
        {
            if (_cleanedUp)
                return;
            _cleanedUp = true;
            _closed = true;
            RouteRequested = null;
            _dbContext.Dispose();
        }
    }
}
