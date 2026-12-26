// ManageTemplatePlaceholdersPage.Hosting.cs
// [W6 — Shell conversion] This screen was already a Page and stays a
// Page (existing hosted-page entry points are typed as Page); it
// delegates to the shared W6 hosting behaviour by composition and
// exposes the same surface as the UserControl contents: shell-hosted
// chrome hiding, permission guard, dirty state, refresh, close and
// navigation requests. Behaviour is identical standalone vs hosted
// except duplicated chrome hides and denial never closes the host.
using System;
using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class ManageTemplatePlaceholdersPage
    {
        private readonly ReportsAdminContentBehavior _hosting;

        public bool IsShellHosted
        {
            get => _hosting.IsShellHosted;
            set => _hosting.IsShellHosted = value;
        }

        protected Window? HostWindow => _hosting.HostWindow;

        public event EventHandler<Window>? WindowNavigationRequested
        {
            add => _hosting.WindowNavigationRequested += value;
            remove => _hosting.WindowNavigationRequested -= value;
        }

        public event EventHandler<bool?>? CloseRequested
        {
            add => _hosting.CloseRequested += value;
            remove => _hosting.CloseRequested -= value;
        }

        public void RefreshOnActivate()
        {
            if (!HasUnsavedChanges) LoadData();
        }

        protected void RegisterShellChrome(params FrameworkElement?[] chrome) =>
            _hosting.RegisterShellChrome(chrome);

        protected void NavigateToWindow(Window target, bool closeCurrent = true) =>
            _hosting.NavigateToWindow(target, closeCurrent);

        protected void CloseHost(bool? dialogResult = null) =>
            _hosting.CloseHost(dialogResult);

        protected void GuardPagePermissionOnLoad(AppPermission permission) =>
            _hosting.GuardPagePermissionOnLoad(permission);

        protected void EnableDirtyTracking(
            Func<DependencyObject, bool>? isOwnSource = null) =>
            _hosting.EnableDirtyTracking(isOwnSource);

        protected void ResetTrackedDirty() => _hosting.ResetTrackedDirty();
    }
}
