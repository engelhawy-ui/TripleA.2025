using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// وجه الاستضافة في Shell لمحتوى الشركاء (W5-wire):
    /// دورة الحياة الرسمية تضبط IsHostedInShell من المحتوى
    /// نفسه، وتطبق projectId بفلترة العضوية/التوزيع على
    /// المشروع نفسه وفتح تبويبها، وintent add ببدء نموذج
    /// شريك جديد محروسًا بحارس المدير القائم؛ تغيير
    /// المعامل على نسخة مفتوحة يعيد التحميل بالفلتر الجديد
    /// ولا يعرض مشروعًا قديمًا. حارس المغادرة يقرأ
    /// IUnsavedChangesSource القائم من المحتوى نفسه.
    /// العقد: docs/shell-w5-wire-contract.md.
    /// </summary>
    public partial class PartnersContent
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
                    this, value, "ShellSidebar", "HomeButton");
            }
        }

        /// <summary>
        /// الصفحة كلها للمدير وحده بحارسها القائم (فتحًا وكل
        /// إجراء)؛ لا بوابات أزرار إضافية تغيّر دلالتها.
        /// </summary>
        internal void ApplyPermissionGates()
        {
        }

        public void OnShellInitialize(NavigationParameters parameters)
        {
            IsHostedInShell = true;
            ApplyPermissionGates();
            ApplyShellParameters(parameters, reload: false);
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            IsHostedInShell = true;
            ApplyPermissionGates();
            if (!ApplyShellParameters(parameters, reload: true))
                RefreshData();
        }

        public void OnShellDispose() => Cleanup();

        // true إن طُبّق معامل يستلزم إعادة تحميل بنفسه
        private bool ApplyShellParameters(
            NavigationParameters parameters, bool reload)
        {
            int? projectId =
                parameters.GetInt(ShellParameterKeys.ProjectId);
            string? intent =
                parameters.GetString(ShellParameterKeys.Intent);
            if (!projectId.HasValue && intent == null)
                return false;
            // الفلتر يُضبط متزامنًا قبل Loaded حتى يقرأه
            // التحميل الأول نفسه، لا بعد أن يكون قد بدأ
            if (projectId.HasValue)
                _projectFilterId = projectId;
            AccountsShellHosting.RunWhenLoaded(this, () =>
            {
                if (_cleanedUp || !IsManager)
                    return;
                if (projectId.HasValue)
                {
                    MainTabs.SelectedItem = MembershipTab;
                    // التحميل الأول عند Loaded يقرأ الفلتر
                    // نفسه؛ إعادة التفعيل وحدها تعيد التحميل
                    if (reload)
                        _ = LoadAllAsync();
                }
                if (intent == ShellIntents.Add)
                {
                    if (!RequireManager(Window.GetWindow(this)))
                        return;
                    ClearPartnerForm();
                    PartnerNameBox.Focus();
                }
            });
            return projectId.HasValue && reload;
        }

        /// <summary>
        /// تحديث عند التفعيل للمدير فقط (غيره يرى محتوى
        /// الرفض أصلًا، وإعادة التحميل كانت تعيد تحذيره).
        /// نموذج شريك متسخ لا يُمسّ حقله.
        /// </summary>
        public void RefreshData()
        {
            if (_cleanedUp || !IsManager || HasUnsavedChanges)
                return;
            _ = LoadAllAsync();
        }

        public Task<bool> ConfirmLeaveAsync()
            => AccountsShellHosting.ConfirmLeaveAsync(
                this, IsHostedInShell, this);

        /// <summary>
        /// تنظيف عند الإزالة النهائية فقط: فك الاشتراكات؛
        /// لا سياق محفوظ في الصفحة (using لكل عملية).
        /// </summary>
        public void Cleanup()
        {
            if (_cleanedUp)
                return;
            _cleanedUp = true;
            RouteRequested = null;
            _dirty.Disarm();
        }
    }
}
