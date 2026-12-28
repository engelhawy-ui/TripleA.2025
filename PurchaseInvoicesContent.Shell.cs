using System.Collections.ObjectModel;
using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى فواتير الشراء (W5-wire):
    /// دورة الحياة الرسمية تضبط IsHostedInShell من المحتوى
    /// نفسه، وتطبق invoiceId بتحديد الفاتورة فعلًا وclientId
    /// (+clientDirect من حسابات العملاء) ببدء فاتورة جديدة
    /// للعميل بنفس حالة الدفع المباشر، وintent add بفتح
    /// نموذج إضافة محروسًا بصلاحية الإضافة؛ تغيير المعامل
    /// على نسخة مفتوحة يحدّثها ولا يعرض فاتورة قديمة.
    /// حارس المغادرة يقرأ IUnsavedChangesSource القائم،
    /// وتتبع الاتساخ مستضافًا محصور في المحتوى وقابل للفك
    /// عند الإزالة النهائية فقط.
    /// العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class PurchaseInvoicesContent
        : IShellPageLifecycle, IShellDirtySource
    {
        // وجه الاستضافة المشترك؛ كسول لأن FindName
        // يحتاج InitializeComponent منجزًا
        private AccountsShellHostingBehavior? _hostingBacking;
        private AccountsShellHostingBehavior _hosting =>
            _hostingBacking ??= new AccountsShellHostingBehavior(
                this, "HomeButton", "ExitButton");

        private bool _cleanedUp => _hosting.IsCleanedUp;

        // فك تتبع الاتساخ المحصور بالمحتوى (وضع Shell فقط)؛
        // يضبطه ربط نافذة الاستضافة في المنشئ
        internal Action? DetachDirtyTracking;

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

        /// <summary>بوابات أزرار التحرير/الحذف بنفس دلالات معالجاتها.</summary>
        internal void ApplyPermissionGates()
        {
            AccountsShellHosting.GateButtons(this, AppPermission.Create,
                "AddNewInvoiceButton", "ImportFromExcelButton");
            AccountsShellHosting.GateButtons(this, AppPermission.Edit,
                "EditInvoiceButton");
            AccountsShellHosting.GateButtons(this, AppPermission.Delete,
                "DeleteInvoiceButton");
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
            int? invoiceId =
                parameters.GetInt(ShellParameterKeys.InvoiceId);
            int? clientId =
                parameters.GetInt(ShellParameterKeys.ClientId);
            bool clientDirect = string.Equals(
                parameters.GetString("clientDirect"), "true",
                StringComparison.OrdinalIgnoreCase);
            string? intent =
                parameters.GetString(ShellParameterKeys.Intent);
            if (!invoiceId.HasValue && !clientId.HasValue
                && !clientDirect && intent == null)
                return;
            AccountsShellHosting.RunWhenLoaded(this, () =>
            {
                if (_cleanedUp)
                    return;
                if (invoiceId.HasValue)
                    SelectInvoiceById(invoiceId.Value);
                else if (clientId.HasValue || clientDirect)
                    StartNewInvoiceForClient(clientId, clientDirect);
                else if (intent == ShellIntents.Add)
                    AddNewInvoice_Click(this, new RoutedEventArgs());
            });
        }

        // تحديد فاتورة الرابط العميق فعلًا بلا فلتر بحث
        // يحجبها؛ غيابها يمسح التحديد القديم بدل عرضه زورًا
        private void SelectInvoiceById(int invoiceId)
        {
            if (!string.IsNullOrEmpty(InvoiceSearchBox.Text))
                InvoiceSearchBox.Text = string.Empty;
            LoadPurchaseInvoices();
            var invoice = PurchaseInvoices.FirstOrDefault(
                i => i.ID == invoiceId);
            if (invoice == null)
            {
                SelectedPurchaseInvoice = null!;
                UpdateControlStates(false);
                AccountsShellHosting.ShowArabicWarning(this,
                    "فاتورة الشراء المطلوب فتحها غير موجودة الآن. " +
                    "اختر فاتورة من القائمة.",
                    "فواتير الشراء");
                return;
            }
            _isAddingNewInvoice = false;
            _isEditMode = false;
            SelectedPurchaseInvoice = invoice;
            UpdateControlStates(false);
            AccountsShellHosting.ScrollIntoViewWhenLoaded(
                PurchaseInvoicesDataGrid, invoice);
        }

        // فاتورة جديدة لعميل بعينه: نفس حالة منشئ
        // clientDirect حرفيًا (حالة الدفع المباشر
        // والربط الخلفي الفوري)، محروسة بصلاحية الإضافة
        private void StartNewInvoiceForClient(
            int? clientId, bool clientDirect)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Create, Window.GetWindow(this)))
                return;
            _pendingLinkNotes.Clear();
            _isAddingNewInvoice = true;
            _isEditMode = false;
            SelectedPurchaseInvoice = new PurchaseInvoice
            {
                InvoiceNumber = GenerateInvoiceNumber(),
                Items = new ObservableCollection<PurchaseInvoiceItem>(),
                InvoiceDate = DateTime.Today,
                ClientId = clientId,
                Payer = clientDirect
                    ? PurchaseInvoicePayer.ClientDirectPaid
                    : PurchaseInvoicePayer.Office,
                IsApproved = true,
                IsPaid = clientDirect
            };
            UpdateControlStates(true);
            if (clientDirect && clientId.HasValue)
                EnsureClientDirectLinks(allowDialog: false, _pendingLinkNotes);
            _dirty.Arm();
        }

        /// <summary>
        /// تحديث القوائم؛ نموذج متسخ لا يُمسّ (إعادة بناء
        /// قوائم المورد/العميل كانت قد تربك اختياراته).
        /// </summary>
        public void RefreshData()
        {
            if (_cleanedUp || HasUnsavedChanges)
                return;
            int? selectedId = SelectedPurchaseInvoice?.ID;
            LoadData();
            if (selectedId.HasValue && selectedId.Value != 0)
            {
                var reselected = PurchaseInvoices.FirstOrDefault(
                    i => i.ID == selectedId.Value);
                if (reselected != null)
                    SelectedPurchaseInvoice = reselected;
            }
        }

        public Task<bool> ConfirmLeaveAsync()
            => _hosting.ConfirmLeaveAsync(this);

        /// <summary>
        /// تنظيف عند الإزالة النهائية فقط: فك تتبع الاتساخ؛
        /// سياق الصفحة static مشترك فلا يُتخلص منه هنا.
        /// </summary>
        public void Cleanup()
        {
            if (!_hosting.TryBeginCleanup())
                return;
            DetachDirtyTracking?.Invoke();
            DetachDirtyTracking = null;
            _dirty.Disarm();
        }
    }
}
