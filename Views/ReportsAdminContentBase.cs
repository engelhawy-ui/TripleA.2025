// ReportsAdminContentBase.cs
// [W6 — Shell conversion, reports/admin/settings lane]
// Shared hosting behaviour for the W6 screens converted from standalone
// Windows/Pages to content that can be hosted inside the Shell. Window
// screens became UserControl content on ReportsAdminContentBase; the
// three screens that were already Pages (settings, AI chat, template
// placeholders) stay Pages — existing hosted-page entry points are
// typed as Page — and delegate to the same behaviour by composition,
// so both shapes expose the identical hosting surface. This is a lane-local
// interim base only: the central route registry, navigation service and
// page lifecycle contract belong to W1 (see docs/shell-w6-inventory.md,
// "عقود مطلوبة من W1"). When W1 freezes those contracts, this base is
// adapted to them; no parallel navigation system is built here.
//
// Behaviour preserved by design:
// - Default (IsShellHosted == false) is the legacy standalone window:
//   home/exit/back chrome stays visible, navigation opens the target
//   window and closes the host exactly as before, permission denial
//   closes the host window, and CloseHost closes the host window.
// - Shell-hosted (IsShellHosted == true): duplicated window chrome is
//   hidden, permission denial replaces the content with the denial
//   message instead of closing the Shell, and window navigation is
//   offered to the host through WindowNavigationRequested first; with
//   no subscriber the target simply opens as its own window and the
//   Shell stays open (interim until W1 routes exist).
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views
{
    internal sealed class ReportsAdminContentBehavior
    {
        private readonly FrameworkElement _owner;
        private readonly Action<object> _setContent;
        private readonly List<FrameworkElement> _shellChrome = new();
        private readonly Dictionary<FrameworkElement, object> _chromeVisibility = new();
        private bool _isShellHosted;
        private bool _permissionGuardChecked;

        public ReportsAdminContentBehavior(
            FrameworkElement owner, Action<object> setContent)
        {
            _owner = owner;
            _setContent = setContent;
        }

        /// <summary>
        /// True when this content lives inside the Shell content host.
        /// The thin standalone Window wrappers never set it, so the
        /// legacy window behaviour is unchanged until W1 hosting lands.
        /// </summary>
        public bool IsShellHosted
        {
            get => _isShellHosted;
            set
            {
                if (_isShellHosted == value)
                    return;
                _isShellHosted = value;
                ApplyChromeVisibility();
            }
        }

        /// <summary>The window currently hosting this content, if any.</summary>
        public Window? HostWindow => Window.GetWindow(_owner);

        /// <summary>
        /// Raised in Shell-hosted mode when the content asks to open
        /// another main window. A subscriber (the Shell, once W1 routes
        /// exist) handles it as a route navigation; with no subscriber
        /// the target opens as a standalone window and the Shell stays.
        /// </summary>
        public event EventHandler<Window>? WindowNavigationRequested;

        /// <summary>
        /// Raised in Shell-hosted mode when the content asks to close
        /// (dialog-style content such as Help/About/conflicts). The
        /// argument is the dialog result when one applies.
        /// </summary>
        public event EventHandler<bool?>? CloseRequested;

        /// <summary>
        /// Dirty state for the host's unsaved-changes guard. Screens
        /// with an existing dirty tracker override this; the default
        /// keeps the previous behaviour (no guard) for read-only
        /// screens. This only exposes state — it never changes when
        /// or how a screen saves.
        /// </summary>
        public bool HasUnsavedChanges => _trackedDirty;

        private bool _trackedDirty;
        private bool _dirtyTrackingEnabled;

        /// <summary>
        /// Opt-in dirty tracking for screens whose edits are only
        /// persisted by an explicit save/generate action and which had
        /// no unsaved-changes signal before (settings, user management,
        /// custom-report filters). It only records that the user typed
        /// or picked something inside this content — search boxes are
        /// ignored — and never saves, blocks, or prompts by itself;
        /// the host guard decides. Call after initial programmatic
        /// fill, and ResetTrackedDirty after save/generate/reload.
        /// </summary>
        public void EnableDirtyTracking(
            Func<DependencyObject, bool>? isOwnSource = null)
        {
            if (_dirtyTrackingEnabled)
                return;
            _dirtyTrackingEnabled = true;
            bool Own(object? source) =>
                source is DependencyObject element &&
                (isOwnSource == null || isOwnSource(element));
            _owner.AddHandler(TextBox.TextChangedEvent,
                new TextChangedEventHandler((_, e) =>
                {
                    if (e.OriginalSource is TextBox box && Own(box) &&
                        !box.IsReadOnly && !IsSearchBox(box.Name))
                        _trackedDirty = true;
                }), handledEventsToo: true);
            _owner.AddHandler(Selector.SelectionChangedEvent,
                new SelectionChangedEventHandler((_, e) =>
                {
                    if (e.OriginalSource is ComboBox combo && Own(combo) &&
                        !IsSearchBox(combo.Name))
                        _trackedDirty = true;
                }), handledEventsToo: true);
            _owner.AddHandler(CheckBox.CheckedEvent,
                new RoutedEventHandler((_, e) =>
                {
                    if (Own(e.OriginalSource)) _trackedDirty = true;
                }), handledEventsToo: true);
            _owner.AddHandler(CheckBox.UncheckedEvent,
                new RoutedEventHandler((_, e) =>
                {
                    if (Own(e.OriginalSource)) _trackedDirty = true;
                }), handledEventsToo: true);
        }

        public void ResetTrackedDirty() => _trackedDirty = false;

        private static bool IsSearchBox(string? name) =>
            name != null &&
            name.Contains("Search", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Registers duplicated window chrome (in-page sidebar,
        /// home/exit/back buttons) to hide only in Shell-hosted mode.
        /// Nothing is removed: the standalone wrapper shows it all,
        /// exactly as before the conversion.
        /// </summary>
        public void RegisterShellChrome(params FrameworkElement?[] chrome)
        {
            foreach (var element in chrome)
            {
                if (element != null && !_shellChrome.Contains(element))
                {
                    _shellChrome.Add(element);
                    // Remember the authored local value (or binding) so
                    // leaving Shell-hosted mode restores it exactly —
                    // e.g. a home button whose visibility is bound to
                    // its page content must keep that binding.
                    _chromeVisibility[element] =
                        element.ReadLocalValue(UIElement.VisibilityProperty);
                }
            }
            ApplyChromeVisibility();
        }

        private void ApplyChromeVisibility()
        {
            foreach (var element in _shellChrome)
            {
                if (_isShellHosted)
                {
                    element.Visibility = Visibility.Collapsed;
                }
                else if (_chromeVisibility.TryGetValue(element, out var original) &&
                         original is BindingExpression binding)
                {
                    // ParentBinding lives on BindingExpression, not on
                    // its base type (CS1061 broke Windows CI
                    // 51879452542); Multi/Priority bindings expose
                    // their parent through their own expression types.
                    // All three parents are BindingBase, which is what
                    // BindingOperations.SetBinding accepts, so the
                    // authored binding is restored exactly as captured
                    // by ReadLocalValue at registration.
                    BindingOperations.SetBinding(
                        element, UIElement.VisibilityProperty, binding.ParentBinding);
                }
                else if (_chromeVisibility.TryGetValue(element, out original) &&
                         original is MultiBindingExpression multiBinding)
                {
                    BindingOperations.SetBinding(
                        element, UIElement.VisibilityProperty,
                        multiBinding.ParentMultiBinding);
                }
                else if (_chromeVisibility.TryGetValue(element, out original) &&
                         original is PriorityBindingExpression priorityBinding)
                {
                    BindingOperations.SetBinding(
                        element, UIElement.VisibilityProperty,
                        priorityBinding.ParentPriorityBinding);
                }
                else if (_chromeVisibility.TryGetValue(element, out original) &&
                         original is BindingExpressionBase)
                {
                    // No other concrete binding-expression type exists
                    // in WPF; never SetValue an expression object into
                    // Visibility — fall back to the inherited/default
                    // value instead of crashing on restore.
                    element.ClearValue(UIElement.VisibilityProperty);
                }
                else if (_chromeVisibility.TryGetValue(element, out original) &&
                         original != DependencyProperty.UnsetValue)
                {
                    element.SetValue(UIElement.VisibilityProperty, original);
                }
                else
                {
                    element.ClearValue(UIElement.VisibilityProperty);
                }
            }
        }

        /// <summary>
        /// Opens another main window from this content. Standalone:
        /// the existing central transition (inherit window state,
        /// close the host unless closeCurrent is false). Shell-hosted:
        /// offered to the host as a navigation request first.
        /// </summary>
        public void NavigateToWindow(Window target, bool closeCurrent = true)
        {
            if (_isShellHosted)
            {
                if (WindowNavigationRequested != null)
                {
                    WindowNavigationRequested.Invoke(_owner, target);
                    return;
                }
                // Interim until W1 routes: open the target on its own
                // and keep the Shell (and this content) alive.
                target.Show();
                return;
            }
            WindowStateService.Navigate(HostWindow, target, closeCurrent);
        }

        /// <summary>
        /// Closes this content. Standalone: closes the host window,
        /// optionally setting its DialogResult first when it is shown
        /// modally. Shell-hosted: asks the host to close/navigate away
        /// through CloseRequested; the Shell itself is never closed.
        /// </summary>
        public void CloseHost(bool? dialogResult = null)
        {
            if (_isShellHosted)
            {
                CloseRequested?.Invoke(_owner, dialogResult);
                return;
            }
            var host = HostWindow;
            if (host == null)
                return;
            if (dialogResult.HasValue)
            {
                try
                {
                    host.DialogResult = dialogResult;
                    return;
                }
                catch (InvalidOperationException)
                {
                    // Not shown modally: fall through to a plain close,
                    // matching a modeless legacy window.
                }
            }
            host.Close();
        }

        /// <summary>
        /// Permission guard equivalent to the legacy
        /// PermissionService.GuardWindowOnLoad for converted windows:
        /// on first load, a denied user sees the Arabic denial message
        /// and the standalone host window closes before any
        /// interaction. Shell-hosted, the content is replaced by the
        /// denial message instead — the Shell is never closed.
        /// </summary>
        public void GuardWindowPermissionOnLoad(AppPermission permission)
        {
            _owner.Loaded += (_, _) =>
            {
                if (_permissionGuardChecked)
                    return;
                _permissionGuardChecked = true;
                if (PermissionService.CanCurrentUser(permission))
                    return;
                if (_isShellHosted)
                {
                    ShowPermissionDeniedContent(permission);
                    return;
                }
                PermissionService.RequireOrWarn(permission, HostWindow);
                HostWindow?.Close();
            };
        }

        /// <summary>
        /// Permission guard equivalent to the legacy
        /// PermissionService.GuardPageOnLoad for converted pages: on
        /// first load, a denied user gets the denial message in place
        /// of the content (nothing interactive) plus the warning once.
        /// Identical in standalone and Shell-hosted modes.
        /// </summary>
        public void GuardPagePermissionOnLoad(AppPermission permission)
        {
            _owner.Loaded += (_, _) =>
            {
                if (_permissionGuardChecked)
                    return;
                _permissionGuardChecked = true;
                if (PermissionService.CanCurrentUser(permission))
                    return;
                ShowPermissionDeniedContent(permission);
            };
        }

        private void ShowPermissionDeniedContent(AppPermission permission)
        {
            var message = PermissionService.DeniedMessage(
                PermissionService.CurrentRole, permission);
            _setContent(new TextBlock
            {
                Text = message,
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(24),
                FlowDirection = FlowDirection.RightToLeft
            });
            MessageBox.Show(message, "صلاحية غير كافية",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        }

    /// <summary>
    /// Base for W6 window screens converted to hostable UserControl
    /// content. All hosting behaviour lives in
    /// ReportsAdminContentBehavior, shared with the Page screens.
    /// </summary>
    public abstract class ReportsAdminContentBase : UserControl
    {
        private readonly ReportsAdminContentBehavior _hosting;

        protected ReportsAdminContentBase()
        {
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
        }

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

        public virtual bool HasUnsavedChanges => _hosting.HasUnsavedChanges;

        protected void EnableDirtyTracking(
            Func<DependencyObject, bool>? isOwnSource = null) =>
            _hosting.EnableDirtyTracking(isOwnSource);

        protected void ResetTrackedDirty() => _hosting.ResetTrackedDirty();

        public virtual void RefreshOnActivate()
        {
        }

        public virtual void OnHostClosing()
        {
        }

        protected void RegisterShellChrome(params FrameworkElement?[] chrome) =>
            _hosting.RegisterShellChrome(chrome);

        protected void NavigateToWindow(Window target, bool closeCurrent = true) =>
            _hosting.NavigateToWindow(target, closeCurrent);

        protected void CloseHost(bool? dialogResult = null) =>
            _hosting.CloseHost(dialogResult);

        protected void GuardWindowPermissionOnLoad(AppPermission permission) =>
            _hosting.GuardWindowPermissionOnLoad(permission);

        protected void GuardPagePermissionOnLoad(AppPermission permission) =>
            _hosting.GuardPagePermissionOnLoad(permission);
    }
}
