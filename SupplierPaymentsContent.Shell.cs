using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى مدفوعات الموردين
    /// (W5-wire): دورة الحياة الرسمية تضبط IsHostedInShell
    /// من المحتوى نفسه، وتطبق supplierId/invoiceId بعد
    /// اكتمال التحميل غير المتزامن (تحديد دفعة المورد/
    /// الفاتورة فعلًا، أو بدء دفعة جديدة لفاتورة بلا دفعة)
    /// وintent add/add-payment بفتح نموذج دفعة جديدة
    /// محروسًا بصلاحية الإضافة؛ تغيير المعامل على نسخة
    /// مفتوحة يحدّثها. زر الرئيسية يطلب مسار home عبر
    /// RouteRequested، وعند غياب مشترك ينتقل مركزيًا في Shell.
    /// العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class SupplierPaymentsContent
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

        /// <summary>بوابات أزرار التحرير/الحذف بنفس دلالات معالجاتها.</summary>
        internal void ApplyPermissionGates()
        {
            AccountsShellHosting.GateButtons(this, AppPermission.Create,
                "AddNewPaymentButton");
            AccountsShellHosting.GateButtons(this, AppPermission.Edit,
                "EditPaymentButton");
            AccountsShellHosting.GateButtons(this, AppPermission.Delete,
                "DeletePaymentButton");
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
            int? invoiceId =
                parameters.GetInt(ShellParameterKeys.InvoiceId);
            string? intent =
                parameters.GetString(ShellParameterKeys.Intent);
            if (!supplierId.HasValue && !invoiceId.HasValue
                && intent == null)
                return;
            AccountsShellHosting.RunWhenLoaded(this, () =>
                _ = ApplyShellParametersAsync(supplierId, invoiceId, intent));
        }

        private async Task ApplyShellParametersAsync(
            int? supplierId, int? invoiceId, string? intent)
        {
            // القوائم تُحمَّل غير متزامن في المنشئ/التحديث؛
            // تطبيق المعامل قبل اكتمالها كان يحدد لا شيء
            if (_loadTask != null)
                await _loadTask;
            if (_cleanedUp)
                return;

            if (intent is ShellIntents.Add or ShellIntents.AddPayment)
            {
                if (supplierId.HasValue)
                    _retainedSupplierId = supplierId;
                await TryStartNewPaymentAsync(refreshLists: false);
                if (invoiceId.HasValue && IsEditing)
                    PreselectInvoiceForNewPayment(invoiceId.Value);
                AmountTextBox.Focus();
                return;
            }

            if (invoiceId.HasValue)
            {
                var payment = SupplierPayments
                    .Where(p => p.PurchaseInvoiceId == invoiceId.Value)
                    .OrderByDescending(p => p.PaymentDate)
                    .FirstOrDefault();
                if (payment != null)
                {
                    SelectPayment(payment);
                    return;
                }
                // فاتورة بلا دفعة بعد: بدء دفعة لها محروسًا
                // بصلاحية الإضافة (نموذج فقط، لا حفظ تلقائي)
                await TryStartNewPaymentAsync(refreshLists: false);
                if (IsEditing)
                    PreselectInvoiceForNewPayment(invoiceId.Value);
                return;
            }

            if (supplierId.HasValue)
            {
                _retainedSupplierId = supplierId;
                var payment = SupplierPayments
                    .Where(p => p.SupplierOrContractorId == supplierId.Value)
                    .OrderByDescending(p => p.PaymentDate)
                    .FirstOrDefault();
                if (payment != null)
                    SelectPayment(payment);
                else if (!SuppliersList.Any(s => s.ID == supplierId.Value))
                    AccountsShellHosting.ShowArabicWarning(this,
                        "المورد المطلوب فتح مدفوعاته غير موجود الآن.",
                        "مدفوعات الموردين");
            }
        }

        private void SelectPayment(SupplierPayment payment)
        {
            _isNewEntry = false;
            SelectedSupplierPayment = payment;
            AccountsShellHosting.ScrollIntoViewWhenLoaded(
                SupplierPaymentsDataGrid, payment);
        }

        // ضبط مورد/عميل/فاتورة الدفعة الجديدة من فاتورة
        // بعينها؛ المبلغ يبقى إدخال المستخدم كما هو
        private void PreselectInvoiceForNewPayment(int invoiceId)
        {
            var invoice = _dbContext.PurchaseInvoices
                .FirstOrDefault(pi => pi.ID == invoiceId);
            if (invoice == null || SelectedSupplierPayment == null)
                return;
            SelectedSupplierPayment.SupplierOrContractorId =
                invoice.SupplierOrContractorId;
            SelectedSupplierPayment.SupplierOrContractor =
                SuppliersList.FirstOrDefault(
                    s => s.ID == invoice.SupplierOrContractorId);
            SelectedSupplierPayment.CustomerId = invoice.ClientId;
            SelectedSupplierPayment.Client =
                CustomersList.FirstOrDefault(c => c.ID == invoice.ClientId);
            SyncAppliedSelections(SelectedSupplierPayment);
            LoadFilteredPurchaseInvoices();
            SelectedPurchaseInvoice = PurchaseInvoicesList
                .FirstOrDefault(pi => pi.ID == invoiceId);
        }

        /// <summary>لا نموذج تحرير محمي في هذه الصفحة؛ المغادرة لا تُحجب.</summary>
        public bool HasUnsavedChanges => false;

        public string UnsavedChangesTitle => "مدفوعات الموردين";

        public Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(true);

        public void DiscardUnsavedChanges()
        {
        }

        /// <summary>
        /// تحديث البيانات عند التفعيل/الإضافة. التحديث أثناء
        /// تحميل جارٍ (فتح الصفحة مثلًا) يُسلسَل بعده لا
        /// يوازيه: سياق واحد لا يحتمل عمليتين معًا، وترك
        /// التحميل الجاري وحده قد يفوّت مقاولًا/عميلًا أُضيف
        /// بعد بدئه.
        /// </summary>
        public void RefreshData()
        {
            if (!_cleanedUp)
                _loadTask = LoadAfterCurrentAsync();
        }

        private async Task LoadAfterCurrentAsync()
        {
            var current = _loadTask;
            if (current != null && !current.IsCompleted)
            {
                try { await current; }
                catch { /* LoadDataAsync يعرض خطأه بنفسه */ }
            }
            if (!_cleanedUp)
                await LoadDataAsync();
        }

        public Task<bool> ConfirmLeaveAsync()
            => _hosting.ConfirmLeaveAsync(this);

        /// <summary>تنظيف عند الإزالة النهائية فقط، مرة واحدة.</summary>
        public void Cleanup()
        {
            if (!_hosting.TryBeginCleanup())
                return;
            _dbContext.Dispose();
        }
    }
}
