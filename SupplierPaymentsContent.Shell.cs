using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
    /// RouteRequested إن اشترك W1 بدل فتح HomePage موازية،
    /// وبلا مشترك يبقى الكلاسيكي.
    /// العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class SupplierPaymentsContent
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
                AccountsShellHosting.ApplyChrome(
                    this, value, "ShellSidebar", "HomeButton", "ExitButton");
            }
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
                AddNewPaymentButton_Click(this, new RoutedEventArgs());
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
                AddNewPaymentButton_Click(this, new RoutedEventArgs());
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

        /// <summary>تحديث البيانات عند التفعيل.</summary>
        public void RefreshData()
        {
            if (!_cleanedUp)
                _loadTask = LoadDataAsync();
        }

        public Task<bool> ConfirmLeaveAsync()
            => AccountsShellHosting.ConfirmLeaveAsync(
                this, IsHostedInShell, this);

        /// <summary>تنظيف عند الإزالة النهائية فقط، مرة واحدة.</summary>
        public void Cleanup()
        {
            if (_cleanedUp)
                return;
            _cleanedUp = true;
            RouteRequested = null;
            _dbContext.Dispose();
        }
    }
}
