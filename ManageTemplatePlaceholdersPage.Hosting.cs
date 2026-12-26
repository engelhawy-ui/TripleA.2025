// ManageTemplatePlaceholdersPage.Hosting.cs
// [W6 — Shell conversion] This screen was already a Page and stays a
// Page (existing hosted-page entry points are typed as Page); it
// delegates to the shared W6 hosting behaviour by composition and
// exposes the same surface as the UserControl contents: shell-hosted
// chrome hiding, permission guard, lifecycle with parameters/intents,
// unsaved-changes source + ConfirmLeaveAsync, route requests, refresh
// and final-removal cleanup. Contract: docs/shell-w6-wire-contract.md.
using System;
using System.Threading.Tasks;
using System.Windows;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class ManageTemplatePlaceholdersPage : IShellPageLifecycle, IShellDirtySource
    {
        private readonly ReportsAdminContentBehavior _hosting;

        public bool IsShellHosted
        {
            get => _hosting.IsShellHosted;
            set => _hosting.IsShellHosted = value;
        }

        protected Window? HostWindow => _hosting.HostWindow;

        public event EventHandler<HomeRouteRequest>? RouteRequested
        {
            add => _hosting.RouteRequested += value;
            remove => _hosting.RouteRequested -= value;
        }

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

        public string UnsavedChangesTitle => _hosting.UnsavedChangesTitle;

        public Task<bool> SaveUnsavedChangesAsync() =>
            _hosting.SaveUnsavedChangesAsync();

        public void DiscardUnsavedChanges() =>
            _hosting.DiscardUnsavedChanges();

        /// <summary>Leave confirmation for the host (central Arabic
        /// save/discard/stay dialog). W1 calls this or the central
        /// guard with this page as source, never both.</summary>
        public Task<bool> ConfirmLeaveAsync(Window? owner) =>
            _hosting.ConfirmLeaveAsync(owner);

        public void OnShellInitialize(NavigationParameters parameters) =>
            _hosting.OnShellInitialize(parameters);

        public void OnShellRefresh(NavigationParameters parameters) =>
            _hosting.OnShellRefresh(parameters);

        public void OnShellDispose() => _hosting.OnShellDispose();

        /// <summary>Final-removal cleanup, once only.</summary>
        public void Cleanup() => _hosting.Cleanup();

        protected void ConfigureShellHosting(
            string? unsavedTitle = null,
            Func<bool>? hasUnsavedChanges = null,
            Func<Task<bool>>? saveUnsavedChanges = null,
            Action? discardUnsavedChanges = null,
            Action<NavigationParameters>? applyParameters = null,
            Action? refreshOnActivate = null,
            Action? cleanup = null) =>
            _hosting.ConfigureShellHosting(
                unsavedTitle, hasUnsavedChanges, saveUnsavedChanges,
                discardUnsavedChanges, applyParameters,
                refreshOnActivate, cleanup);

        protected void RegisterShellChrome(params FrameworkElement?[] chrome) =>
            _hosting.RegisterShellChrome(chrome);

        protected bool TryRequestRoute(
            string routeKey, NavigationParameters? parameters = null) =>
            _hosting.TryRequestRoute(routeKey, parameters);

        protected bool RaiseRouteRequested(HomeRouteRequest request) =>
            _hosting.RaiseRouteRequested(request);

        protected bool RaiseWindowNavigationRequested(Window window) =>
            _hosting.RaiseWindowNavigationRequested(window);

        protected bool RaiseCloseRequested(bool? dialogResult) =>
            _hosting.RaiseCloseRequested(dialogResult);

        protected void NavigateToRoute(
            string routeKey,
            NavigationParameters? parameters,
            Func<Window> classicWindow,
            bool closeCurrent = true) =>
            _hosting.NavigateToRoute(
                routeKey, parameters, classicWindow, closeCurrent);

        protected void NavigateToRouteOrClassicAction(
            string routeKey,
            NavigationParameters? parameters,
            Action classicAction,
            Func<Window>? classicWindowForHost = null) =>
            _hosting.NavigateToRouteOrClassicAction(
                routeKey, parameters, classicAction, classicWindowForHost);

        protected void NavigateToWindow(Window target, bool closeCurrent = true) =>
            _hosting.NavigateToWindow(target, closeCurrent);

        protected void CloseHost(bool? dialogResult = null) =>
            _hosting.CloseHost(dialogResult);

        protected void GuardPagePermissionOnLoad(AppPermission permission) =>
            _hosting.GuardPagePermissionOnLoad(permission);

        protected void EnableDirtyTracking(
            Func<DependencyObject, bool>? isOwnSource = null,
            Action? onDirty = null) =>
            _hosting.EnableDirtyTracking(isOwnSource, onDirty);

        protected void ResetTrackedDirty() => _hosting.ResetTrackedDirty();

        protected void MarkTrackedDirty() => _hosting.MarkTrackedDirty();

        protected IDisposable SuspendDirtyTracking() =>
            _hosting.SuspendDirtyTracking();

        protected bool TrackedDirty => _hosting.TrackedDirty;

        /// <summary>Classic in-frame switch guard (discard/stay).</summary>
        protected bool ConfirmDiscardIfDirtyClassic() =>
            _hosting.ConfirmDiscardIfDirtyClassic();
    }
}
