using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى مصروفات المكتب (W5-wire):
    /// دورة الحياة الرسمية تضبط IsHostedInShell من المحتوى
    /// نفسه، وتطبق expenseId بفتح المصروف نفسه (بنفس حجب
    /// الشخصي/الرواتب القائم في SelectExpenseById) وintent
    /// add ببدء مصروف جديد محروسًا بصلاحية الإضافة، وتغيير
    /// المعامل على نسخة مفتوحة يحدّثها. لا حارس اتساخ هنا
    /// كما كان (إدخال سريع يُحفظ بزرّه؛ لم يُخترع حارس جديد).
    /// العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class OfficeAccountsContent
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
        /// بوابات أزرار التحرير بنفس دلالاتها: التكرار إدخال
        /// جديد (Create كما في المنشئ)، وأزرار الصفوف
        /// تعديل/حذف محروسة في معالجاتها (Edit/Delete).
        /// زر الحفظ يبقى ظاهرًا لأن صلاحيته تتبدل بالوضع
        /// (Create جديدًا وEdit قائمًا) ومعالجه يحسمها.
        /// </summary>
        internal void ApplyPermissionGates()
        {
            AccountsShellHosting.GateButtons(this, AppPermission.Create,
                "RepeatLastMonthButton");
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
            int? expenseId =
                parameters.GetInt(ShellParameterKeys.ExpenseId);
            string? intent =
                parameters.GetString(ShellParameterKeys.Intent);
            if (!expenseId.HasValue && intent == null)
                return;
            AccountsShellHosting.RunWhenLoaded(this, () =>
            {
                if (_cleanedUp)
                    return;
                if (expenseId.HasValue)
                    SelectExpenseById(expenseId.Value);
                else if (intent == ShellIntents.Add)
                    OpenAddExpenseForm();
            });
        }

        // إضافة مصروف: نفس عودة زر «إلغاء» لوضع الإضافة،
        // محروسة بصلاحية الإضافة التي يفحصها الحفظ نفسه
        private void OpenAddExpenseForm()
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Create, Window.GetWindow(this)))
                return;
            CancelButton_Click(this, null);
            DescriptionTextBox.Focus();
        }

        /// <summary>لا نموذج تحرير محمي في هذه الصفحة؛ المغادرة لا تُحجب.</summary>
        public bool HasUnsavedChanges => false;

        public string UnsavedChangesTitle => "مصروفات المكتب";

        public Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(true);

        public void DiscardUnsavedChanges()
        {
        }

        /// <summary>تحديث بفلاتر الشاشة الحالية نفسها.</summary>
        public void RefreshData()
        {
            if (!_cleanedUp)
                ApplyFilter();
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
