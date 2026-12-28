using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى حسابات العملاء (W5-wire):
    /// دورة الحياة الرسمية IShellPageLifecycle تضبط
    /// IsHostedInShell من جهة المحتوى نفسه (لا اعتماد على
    /// ضبط W1)، وتطبق clientId بتحديد العميل فعلًا وintent
    /// add/add-payment بفتح نموذج تسجيل الدفعة محروسًا
    /// بصلاحية الإضافة، وتغيير المعامل على نسخة مفتوحة
    /// يحدّثها ولا يعرض عميلًا قديمًا. لا نموذج تحرير محمي
    /// هنا (إدخال سريع يُحفظ بزرّه) فالمغادرة لا تُحجب.
    /// الانتقال الداخلي لفاتورة العميل المباشرة يطلب مسار
    /// purchase-invoices عبر RouteRequested، وعند غياب مشترك
    /// ينتقل مركزيًا في Shell. العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class AccountsContent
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

        /// <summary>بوابات أزرار التحرير بنفس دلالات معالجاتها القائمة.</summary>
        internal void ApplyPermissionGates()
        {
            AccountsShellHosting.GateButtons(this, AppPermission.Create,
                "AddTransactionButton", "SaveAndAddAnotherButton",
                "ClientDirectInvoiceButton", "QuickClientDirectButton");
            AccountsShellHosting.GateButtons(this, AppPermission.Export,
                "ExportStatementButton", "StatementLinkButton",
                "RevokeStatementLinksButton");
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
            int? clientId =
                parameters.GetInt(ShellParameterKeys.ClientId);
            string? intent =
                parameters.GetString(ShellParameterKeys.Intent);
            if (!clientId.HasValue && intent == null)
                return;
            AccountsShellHosting.RunWhenLoaded(this, () =>
            {
                if (_cleanedUp)
                    return;
                if (clientId.HasValue)
                    SelectClientById(clientId.Value);
                if (intent is ShellIntents.Add or ShellIntents.AddPayment)
                    OpenAddPaymentForm();
            });
        }

        // تحديد عميل الرابط العميق فعلًا من قائمة محدثة؛
        // غيابه يمسح أي اختيار قديم بدل عرض بياناته زورًا
        private void SelectClientById(int clientId)
        {
            InitializeDataFromDatabase(clientId);
            if (ClientComboBox.SelectedItem is not Client selected
                || selected.ID != clientId)
            {
                ClientComboBox.SelectedItem = null;
                ClientComboBox.Text = ChooseClientPrompt;
                AccountsShellHosting.ShowArabicWarning(this,
                    "العميل المطلوب فتح حسابه غير موجود الآن. " +
                    "اختر عميلًا من القائمة.",
                    "حسابات العملاء");
            }
        }

        // تسجيل دفعة: النموذج مضمّن في الصفحة، فالفتح هو
        // ضبط نوع «واردات» وتركيز أول خانة ناقصة، محروسًا
        // بصلاحية الإضافة نفسها التي يفحصها زر الإضافة
        private void OpenAddPaymentForm()
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Create, Window.GetWindow(this)))
                return;
            TransactionTypeComboBox.SelectedIndex = 0; // واردات
            if (EnsureClientSelected() == null)
                ClientComboBox.Focus();
            else
                ItemTextBox.Focus();
        }

        /// <summary>لا نموذج تحرير محمي في هذه الصفحة؛ المغادرة لا تُحجب.</summary>
        public bool HasUnsavedChanges => false;

        public string UnsavedChangesTitle => "حسابات العملاء";

        public Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(true);

        public void DiscardUnsavedChanges()
        {
        }

        /// <summary>تحديث البيانات مع بقاء العميل المختار نفسه.</summary>
        public void RefreshData()
        {
            if (_cleanedUp)
                return;
            int? selectedId = (ClientComboBox.SelectedItem as Client)?.ID;
            InitializeDataFromDatabase(selectedId);
        }

        public Task<bool> ConfirmLeaveAsync()
            => _hosting.ConfirmLeaveAsync(this);

        /// <summary>
        /// تنظيف عند الإزالة النهائية فقط (لا الإخفاء): فك
        /// الاشتراكات والتخلص من سياق الصفحة مرة واحدة.
        /// </summary>
        public void Cleanup()
        {
            if (!_hosting.TryBeginCleanup())
                return;
            _context.Dispose();
        }
    }
}
