// ReportsAdminContentBase.cs
// [W6 — Shell conversion, reports/admin/settings lane]
// Shared base for the W6 screens converted from standalone Windows/Pages
// to content that can be hosted inside the Shell. This is a lane-local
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
    public abstract class ReportsAdminContentBase : UserControl
    {
        private readonly List<FrameworkElement> _shellChrome = new();
        private readonly Dictionary<FrameworkElement, object> _chromeVisibility = new();
        private bool _isShellHosted;
        private bool _permissionGuardChecked;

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
                OnShellHostedChanged(value);
            }
        }

        /// <summary>The window currently hosting this content, if any.</summary>
        protected Window? HostWindow => Window.GetWindow(this);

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
        public virtual bool HasUnsavedChanges => _trackedDirty;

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
        protected void EnableDirtyTracking(
            Func<DependencyObject, bool>? isOwnSource = null)
        {
            if (_dirtyTrackingEnabled)
                return;
            _dirtyTrackingEnabled = true;
            bool Own(object? source) =>
                source is DependencyObject element &&
                (isOwnSource == null || isOwnSource(element));
            AddHandler(TextBox.TextChangedEvent,
                new TextChangedEventHandler((_, e) =>
                {
                    if (e.OriginalSource is TextBox box && Own(box) &&
                        !box.IsReadOnly && !IsSearchBox(box.Name))
                        _trackedDirty = true;
                }), handledEventsToo: true);
            AddHandler(Selector.SelectionChangedEvent,
                new SelectionChangedEventHandler((_, e) =>
                {
                    if (e.OriginalSource is ComboBox combo && Own(combo) &&
                        !IsSearchBox(combo.Name))
                        _trackedDirty = true;
                }), handledEventsToo: true);
            AddHandler(CheckBox.CheckedEvent,
                new RoutedEventHandler((_, e) =>
                {
                    if (Own(e.OriginalSource)) _trackedDirty = true;
                }), handledEventsToo: true);
            AddHandler(CheckBox.UncheckedEvent,
                new RoutedEventHandler((_, e) =>
                {
                    if (Own(e.OriginalSource)) _trackedDirty = true;
                }), handledEventsToo: true);
        }

        protected void ResetTrackedDirty() => _trackedDirty = false;

        private static bool IsSearchBox(string? name) =>
            name != null &&
            name.Contains("Search", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Called by the host when already-created content becomes
        /// active again and its data may be stale. Screens override
        /// with their existing refresh/load path; the default does
        /// nothing so re-activation never reloads heavy data blindly.
        /// </summary>
        public virtual void RefreshOnActivate()
        {
        }

        /// <summary>
        /// Cleanup that used to run on the standalone window's Closing
        /// event (stop timers, dispose the shared context). The thin
        /// wrapper calls it from Closed, so a cancelled close (unsaved
        /// guard) never runs it early. In Shell-hosted mode the host
        /// calls it only on explicit dispose, never on mere navigation
        /// away, so cached content is not left with a disposed context.
        /// </summary>
        public virtual void OnHostClosing()
        {
        }

        protected virtual void OnShellHostedChanged(bool isShellHosted)
        {
        }

        /// <summary>
        /// Registers duplicated window chrome (in-page sidebar,
        /// home/exit/back buttons) to hide only in Shell-hosted mode.
        /// Nothing is removed: the standalone wrapper shows it all,
        /// exactly as before the conversion.
        /// </summary>
        protected void RegisterShellChrome(params FrameworkElement?[] chrome)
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
                        element.ReadLocalValue(VisibilityProperty);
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
                         original is BindingExpressionBase binding)
                {
                    BindingOperations.SetBinding(
                        element, VisibilityProperty, binding.ParentBinding);
                }
                else if (_chromeVisibility.TryGetValue(element, out original) &&
                         original != DependencyProperty.UnsetValue)
                {
                    element.SetValue(VisibilityProperty, original);
                }
                else
                {
                    element.ClearValue(VisibilityProperty);
                }
            }
        }

        /// <summary>
        /// Opens another main window from this content. Standalone:
        /// the existing central transition (inherit window state,
        /// close the host unless closeCurrent is false). Shell-hosted:
        /// offered to the host as a navigation request first.
        /// </summary>
        protected void NavigateToWindow(Window target, bool closeCurrent = true)
        {
            if (_isShellHosted)
            {
                if (WindowNavigationRequested != null)
                {
                    WindowNavigationRequested.Invoke(this, target);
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
        protected void CloseHost(bool? dialogResult = null)
        {
            if (_isShellHosted)
            {
                CloseRequested?.Invoke(this, dialogResult);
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
        protected void GuardWindowPermissionOnLoad(AppPermission permission)
        {
            Loaded += (_, _) =>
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
        protected void GuardPagePermissionOnLoad(AppPermission permission)
        {
            Loaded += (_, _) =>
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
            Content = new TextBlock
            {
                Text = message,
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(24),
                FlowDirection = FlowDirection.RightToLeft
            };
            MessageBox.Show(message, "صلاحية غير كافية",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
