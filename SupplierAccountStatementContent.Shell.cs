using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى كشف حساب المورد
    /// (W5-wire): دورة الحياة الرسمية تضبط IsHostedInShell
    /// من المحتوى نفسه، وتطبق supplierId بتحديد المورد
    /// وتحميل كشفه فعلًا وclientId بفلتر عميله إن كان من
    /// عملائه؛ تغيير المعامل على نسخة مفتوحة يحدّث الكشف
    /// ولا يعرض موردًا قديمًا. التحديث عند التفعيل يحفظ
    /// المورد/العميل المختارين بدل فقدانهما بإعادة بناء
    /// القوائم. العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class SupplierAccountStatementContent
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

        public bool IsHostedInShell
        {
            get => _hosting.IsHostedInShell;
            set => _hosting.IsHostedInShell = value;
        }

        /// <summary>
        /// لا أزرار تحرير/حذف في الكشف (عرض/طباعة/تصدير
        /// بلا بوابات داخلية قائمة)؛ الاعتماد على صلاحية
        /// المسار (ViewReports) عند W1 كما كان.
        /// </summary>
        internal void ApplyPermissionGates()
        {
        }

        public void OnShellInitialize(NavigationParameters parameters)
        {
            IsHostedInShell = true;
            ApplyPermissionGates();
            ApplyShellParameters(parameters);
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            IsHostedInShell = true;
            ApplyPermissionGates();
            RefreshData();
            ApplyShellParameters(parameters);
        }

        public void OnShellDispose() => Cleanup();

        private void ApplyShellParameters(NavigationParameters parameters)
        {
            int? supplierId =
                parameters.GetInt(ShellParameterKeys.SupplierId);
            int? clientId =
                parameters.GetInt(ShellParameterKeys.ClientId);
            if (!supplierId.HasValue && !clientId.HasValue)
                return;
            AccountsShellHosting.RunWhenLoaded(this, () =>
            {
                if (_cleanedUp)
                    return;
                if (supplierId.HasValue)
                {
                    LoadSuppliers();
                    var supplier = SuppliersList.FirstOrDefault(
                        s => s.ID == supplierId.Value);
                    if (supplier == null)
                    {
                        AccountsShellHosting.ShowArabicWarning(this,
                            "المورد المطلوب فتح كشف حسابه غير موجود الآن. " +
                            "اختر موردًا من القائمة.",
                            "كشف حساب المورد");
                        return;
                    }
                    // المحدد نفسه يحمّل الكشف بفلتر عملائه
                    SelectedSupplier = supplier;
                }
                if (clientId.HasValue)
                {
                    var client = ClientsList.FirstOrDefault(
                        c => c.ID == clientId.Value);
                    if (client != null)
                        SelectedClientFilter = client;
                }
            });
        }

        /// <summary>لا نموذج تحرير في الكشف؛ المغادرة لا تُحجب.</summary>
        public bool HasUnsavedChanges => false;

        public string UnsavedChangesTitle => "كشف حساب المورد";

        public Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(true);

        public void DiscardUnsavedChanges()
        {
        }

        /// <summary>
        /// تحديث القوائم والكشف مع بقاء المورد المختار نفسه
        /// (كائن القائمة الجديد لا القديم المنفصل عنها).
        /// </summary>
        public void RefreshData()
        {
            if (_cleanedUp)
                return;
            int? supplierId = SelectedSupplier?.ID;
            LoadSuppliers();
            if (supplierId.HasValue && supplierId.Value != 0)
            {
                var reselected = SuppliersList.FirstOrDefault(
                    s => s.ID == supplierId.Value);
                if (reselected != null)
                    SelectedSupplier = reselected;
            }
            LoadClients();
            LoadAccountStatement();
        }

        public Task<bool> ConfirmLeaveAsync()
            => _hosting.ConfirmLeaveAsync(this);

        /// <summary>تنظيف عند الإزالة النهائية فقط، مرة واحدة.</summary>
        public void Cleanup()
        {
            if (!_hosting.TryBeginCleanup())
                return;
            _context.Dispose();
        }
    }
}
