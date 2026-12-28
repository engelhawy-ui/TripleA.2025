using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى الموردين (W5-wire):
    /// دورة الحياة الرسمية تضبط IsHostedInShell من المحتوى
    /// نفسه، وتطبق supplierId بتحديد المورد فعلًا وintent
    /// add بفتح نموذج إضافة محروسًا بصلاحية الإضافة، وتغيير
    /// المعامل على نسخة مفتوحة يحدّثها. حارس المغادرة يقرأ
    /// IUnsavedChangesSource القائم من المحتوى نفسه، وتتبع
    /// الاتساخ مستضافًا محصور في المحتوى وقابل للفك عند
    /// الإزالة النهائية فقط. العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class SuppliersContent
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
                "AddNewSupplierButton");
            AccountsShellHosting.GateButtons(this, AppPermission.Edit,
                "EditSupplierButton");
            AccountsShellHosting.GateButtons(this, AppPermission.Delete,
                "DeleteSupplierButton");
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
            string? intent =
                parameters.GetString(ShellParameterKeys.Intent);
            if (!supplierId.HasValue && intent == null)
                return;
            AccountsShellHosting.RunWhenLoaded(this, () =>
            {
                if (_cleanedUp)
                    return;
                if (supplierId.HasValue)
                    SelectSupplierById(supplierId.Value);
                if (intent == ShellIntents.Add)
                    AddNewSupplier_Click(this, new RoutedEventArgs());
            });
        }

        // تحديد مورد الرابط العميق فعلًا بلا فلتر بحث يحجبه؛
        // غيابه يمسح الاختيار القديم بدل عرضه زورًا
        private void SelectSupplierById(int supplierId)
        {
            if (!string.IsNullOrEmpty(SearchTextBox.Text))
                SearchTextBox.Text = string.Empty;
            LoadSuppliers(null);
            var supplier = Suppliers.FirstOrDefault(s => s.ID == supplierId);
            if (supplier == null)
            {
                SelectedSupplier = new SupplierOrContractor();
                AccountsShellHosting.ShowArabicWarning(this,
                    "المورد المطلوب فتحه غير موجود الآن. " +
                    "اختر موردًا من القائمة.",
                    "الموردون والمقاولون");
                return;
            }
            SelectedSupplier = supplier;
            AccountsShellHosting.ScrollIntoViewWhenLoaded(
                SuppliersDataGrid, supplier);
        }

        /// <summary>
        /// تحديث القائمة مع بقاء المحدد؛ نموذج متسخ لا يُمسّ
        /// (إعادة التحديد كانت تسترجع التعديل صامتًا).
        /// </summary>
        public void RefreshData()
        {
            if (_cleanedUp || HasUnsavedChanges)
                return;
            int? selectedId = SelectedSupplier?.ID;
            LoadSuppliers(SearchTextBox.Text);
            if (selectedId.HasValue && selectedId.Value != 0)
                SelectedSupplier = Suppliers.FirstOrDefault(
                    s => s.ID == selectedId.Value)
                    ?? new SupplierOrContractor();
        }

        public Task<bool> ConfirmLeaveAsync()
            => _hosting.ConfirmLeaveAsync(this);

        /// <summary>
        /// تنظيف عند الإزالة النهائية فقط: فك تتبع الاتساخ
        /// واسترجاع أي تعديل معلّق على السياق المشترك حتى لا
        /// يُحفظ لاحقًا بالصدفة؛ السياق المشترك نفسه لا
        /// يُتخلص منه هنا.
        /// </summary>
        public void Cleanup()
        {
            if (!_hosting.TryBeginCleanup())
                return;
            DetachDirtyTracking?.Invoke();
            DetachDirtyTracking = null;
            _dirty.Disarm();
            RevertPendingEdits();
        }
    }
}
