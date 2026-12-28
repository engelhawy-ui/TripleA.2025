using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    /// <summary>
    /// وجه الاستضافة في Shell لصفحة الخزينة (W5-wire):
    /// دورة الحياة الرسمية تضبط IsHostedInShell من الصفحة
    /// نفسها، والتفعيل يحدّث الأرصدة ويعيد إحياء المؤقت
    /// واشتراك تحديث الحركات إن أُوقفا، والإزالة النهائية
    /// وحدها تفكهما (لا مجرد الإخفاء/Unloaded). الصفحة بلا
    /// بوابة داخلية اعتمادًا على المسار، فأزرارها محروسة
    /// واجهةً بصلاحية المسار نفسها (ViewFinancialRecords)
    /// دون تغيير دلالة أي إجراء؛ الحوارات المركزة
    /// (إيداع/سحب/تحويل/عهدة) تبقى نوافذ، والسجل/التقارير
    /// يطلبان مساريهما عبر RouteRequested إن اشترك W1.
    /// العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class TreasuryPage
        : IShellPageLifecycle, IShellDirtySource
    {
        // وجه الاستضافة المشترك؛ كسول لأن FindName
        // يحتاج InitializeComponent منجزًا
        private AccountsShellHostingBehavior? _hostingBacking;
        private AccountsShellHostingBehavior _hosting =>
            _hostingBacking ??= new AccountsShellHostingBehavior(
                this, "HomeButton", "ExitButton");

        private bool _cleanedUp => _hosting.IsCleanedUp;

        private bool _treasuryEventsSubscribed;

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
        /// بوابة واجهة مطابقة لصلاحية مسار الخزينة
        /// (ViewFinancialRecords): من لا يملكها لا يرى
        /// أزرار الإيداع/السحب/التحويل/السجل/التقارير/
        /// العهدة أصلًا، والمعالجات تفحصها ثانية.
        /// </summary>
        internal void ApplyPermissionGates()
        {
            AccountsShellHosting.GateButtons(
                this, AppPermission.ViewFinancialRecords,
                "DepositButton", "WithdrawButton", "TransferButton",
                "ViewHistoryButton", "ReportsButton",
                "EmployeeCommitmentButton");
        }

        public void OnShellInitialize(NavigationParameters parameters)
        {
            IsHostedInShell = true;
            ApplyPermissionGates();
            EnsureAlive();
            RefreshData();
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            IsHostedInShell = true;
            ApplyPermissionGates();
            EnsureAlive();
            RefreshData();
        }

        public void OnShellDispose() => Cleanup();

        // المؤقت واشتراك تحديث الحركات يعيشان ما عاشت
        // الصفحة مستضافة؛ إيقافهما عند Unloaded كان يترك
        // نسخة معاد استخدامها بلا تحديث حي
        internal void EnsureAlive()
        {
            _hosting.ResetCleanedUp();
            _timer?.Start();
            if (!_treasuryEventsSubscribed)
            {
                SharedServices.TreasuryEvents.TransactionUpdated
                    += RefreshData;
                _treasuryEventsSubscribed = true;
            }
        }

        /// <summary>لا نموذج تحرير في الخزينة؛ المغادرة لا تُحجب.</summary>
        public bool HasUnsavedChanges => false;

        public string UnsavedChangesTitle => "الخزينة";

        public Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(true);

        public void DiscardUnsavedChanges()
        {
        }

        public Task<bool> ConfirmLeaveAsync()
            => _hosting.ConfirmLeaveAsync(this);

        /// <summary>
        /// إيقاف المؤقت وفك الاشتراك عند الإزالة النهائية
        /// من Shell فقط، مرة واحدة؛ السياق مشترك فلا يُمسّ.
        /// </summary>
        public void Cleanup()
        {
            if (!_hosting.TryBeginCleanup())
                return;
            _timer?.Stop();
            if (_treasuryEventsSubscribed)
            {
                SharedServices.TreasuryEvents.TransactionUpdated -= RefreshData;
                _treasuryEventsSubscribed = false;
            }
        }
    }
}
