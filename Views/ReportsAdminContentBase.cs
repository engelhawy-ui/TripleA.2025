// ReportsAdminContentBase.cs
// [W6 — Shell conversion, reports/admin/settings lane]
// Shared hosting behaviour for the W6 screens converted from standalone
// Windows/Pages to content that can be hosted inside the Shell. Window
// screens became UserControl content on ReportsAdminContentBase; the
// screens that were already Pages (settings and its sub-pages, AI chat,
// template placeholders, material prices) stay Pages — existing
// hosted-page entry points are typed as Page — and delegate to the same
// behaviour by composition, so both shapes expose the identical hosting
// surface. The full contract for W1 is documented in
// docs/shell-w6-wire-contract.md; in short:
//
// - Lifecycle: IShellPageLifecycle (OnShellInitialize / OnShellRefresh
//   with NavigationParameters, OnShellDispose) plus the older
//   RefreshOnActivate / OnHostClosing pair W1 already calls. Parameters
//   and intents are applied on initialize AND on refresh, so a reused
//   instance follows a changed employeeId / clientId / section instead
//   of showing the previous target.
// - Leave guard: every W6 content is an IUnsavedChangesSource
//   (HasUnsavedChanges / UnsavedChangesTitle / SaveUnsavedChangesAsync /
//   DiscardUnsavedChanges) and also offers ConfirmLeaveAsync(owner)
//   running the one central Arabic save/discard/stay dialog. W1 calls
//   exactly one of the two paths, never both. Nothing here registers on
//   the Shell window: registration stays a standalone-wrapper concern,
//   so no stale source can ask about a page that already left.
// - Route requests: internal classic transitions (reports center ->
//   report, back, home, settings -> sub-page) raise RouteRequested
//   (HomeRouteRequest: routeKey + parameters) when hosted with a
//   subscriber. With no subscriber the classic behaviour is preserved
//   exactly: WindowNavigationRequested gets the classic window if W1
//   subscribed to that, otherwise the target opens standalone / the
//   classic frame navigation runs. Dialogs, print and preview stay
//   windows in every mode.
// - Cleanup is final-removal only and runs once: dirty-tracking and
//   Loaded handlers are detached and the screen's OnHostClosing runs.
//   Unloaded never disposes anything — navigating away and back must
//   not dispose the shared DbContext under the next page.
// - Permission denial never closes the Shell: hosted, the content is
//   replaced by the Arabic denial message; standalone, the wrapper
//   window closes exactly as before. The guard re-checks on every
//   Loaded, so a role change is honoured when the screen is re-hosted.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using SimpleAccountingAppNew.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views
{
    internal sealed class ReportsAdminContentBehavior
    {
        private readonly FrameworkElement _owner;
        private readonly Action<object> _setContent;
        private readonly List<FrameworkElement> _shellChrome = new();
        private readonly Dictionary<FrameworkElement, object> _chromeVisibility = new();
        private bool _isShellHosted;
        private bool _cleanedUp;

        // Screen-supplied contract delegates (see ConfigureShellHosting).
        private string _unsavedTitle = "الصفحة الحالية";
        private Func<bool>? _hasUnsavedChanges;
        private Func<Task<bool>>? _saveUnsavedChanges;
        private Action? _discardUnsavedChanges;
        private Action<NavigationParameters>? _applyParameters;
        private Action? _refreshOnActivate;
        private Action? _cleanup;

        // Permission guard state (re-checked on every Loaded).
        private Func<bool>? _canAccess;
        private AppPermission? _guardPermission;
        private string? _deniedMessage;
        private bool _guardPageStyle;
        private bool _deniedHandled;

        public ReportsAdminContentBehavior(
            FrameworkElement owner, Action<object> setContent)
        {
            _owner = owner;
            _setContent = setContent;
            _owner.Loaded += Owner_Loaded;
        }

        /// <summary>
        /// Wires the screen's own save/discard/parameters/refresh/cleanup
        /// paths into the shared hosting surface. Called once from the
        /// screen constructor; every delegate is optional and defaults
        /// keep the previous behaviour (tracked dirty only, save reports
        /// success only when nothing is dirty, discard resets tracking).
        /// </summary>
        public void ConfigureShellHosting(
            string? unsavedTitle = null,
            Func<bool>? hasUnsavedChanges = null,
            Func<Task<bool>>? saveUnsavedChanges = null,
            Action? discardUnsavedChanges = null,
            Action<NavigationParameters>? applyParameters = null,
            Action? refreshOnActivate = null,
            Action? cleanup = null)
        {
            if (!string.IsNullOrWhiteSpace(unsavedTitle))
                _unsavedTitle = unsavedTitle;
            _hasUnsavedChanges = hasUnsavedChanges;
            _saveUnsavedChanges = saveUnsavedChanges;
            _discardUnsavedChanges = discardUnsavedChanges;
            _applyParameters = applyParameters;
            _refreshOnActivate = refreshOnActivate;
            _cleanup = cleanup;
        }

        public void SetUnsavedChangesTitle(string title)
        {
            if (!string.IsNullOrWhiteSpace(title))
                _unsavedTitle = title;
        }

        /// <summary>
        /// True when this content lives inside the Shell content host.
        /// The thin standalone Window wrappers never set it, so the
        /// legacy window behaviour is unchanged until W1 hosting lands.
        /// As a safety net it also turns itself on when the hosting
        /// window actually is the Shell window, so chrome hiding and
        /// route requests work even if the factory forgets the flag.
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

        private void Owner_Loaded(object sender, RoutedEventArgs e)
        {
            if (!_isShellHosted
                && HostWindow?.GetType().FullName
                    == "SimpleAccountingAppNew.Views.Shell.ShellWindow")
            {
                IsShellHosted = true;
            }
            CheckPermissionGuard();
        }

        /// <summary>
        /// Route request from inside hosted content: routeKey plus
        /// deep-link parameters (HomeRouteRequest, the same shape the
        /// home content and global search already raise, so W1 can
        /// translate it with its existing NavigateHomeRouteAsync).
        /// Raised only in Shell-hosted mode with a subscriber; without
        /// one the classic transition runs unchanged.
        /// </summary>
        public event EventHandler<HomeRouteRequest>? RouteRequested;

        /// <summary>
        /// Raised in Shell-hosted mode when the content asks to open
        /// another main window and no RouteRequested subscriber took
        /// it. A subscriber (the Shell) intercepts it as a route
        /// navigation; with no subscriber the target simply opens as
        /// its own window and the Shell stays open.
        /// </summary>
        public event EventHandler<Window>? WindowNavigationRequested;

        /// <summary>
        /// Raised in Shell-hosted mode when the content asks to close
        /// (dialog-style content such as Help/About/conflicts). The
        /// argument is the dialog result when one applies.
        /// </summary>
        public event EventHandler<bool?>? CloseRequested;

        /// <summary>اسم الصفحة في حوار التغييرات غير المحفوظة.</summary>
        public string UnsavedChangesTitle => _unsavedTitle;

        /// <summary>
        /// Dirty state for the host's unsaved-changes guard: the
        /// screen's own signal when it configured one, otherwise the
        /// opt-in tracked typing/picking below.
        /// </summary>
        public bool HasUnsavedChanges =>
            _hasUnsavedChanges?.Invoke() ?? _trackedDirty;

        /// <summary>Tracked typing/picking only (see EnableDirtyTracking).</summary>
        public bool TrackedDirty => _trackedDirty;

        private bool _trackedDirty;
        private bool _dirtyTrackingEnabled;
        private bool _suppressDirtyTracking;
        private Func<DependencyObject, bool>? _dirtySourceFilter;
        private Action? _onDirty;
        private TextChangedEventHandler? _dirtyTextHandler;
        private SelectionChangedEventHandler? _dirtySelectionHandler;
        private RoutedEventHandler? _dirtyCheckedHandler;
        private RoutedEventHandler? _dirtyUncheckedHandler;
        private EventHandler<SelectionChangedEventArgs>? _dirtyDateHandler;
        private RoutedEventHandler? _dirtyPasswordHandler;

        /// <summary>
        /// Opt-in dirty tracking for screens whose edits are only
        /// persisted by an explicit save/generate action. It records
        /// that the user typed or picked something inside this content
        /// — search/filter boxes, read-only fields and combo-box search
        /// text are ignored — and never saves, blocks, or prompts by
        /// itself; the host guard decides. Call after initial
        /// programmatic fill, and ResetTrackedDirty after
        /// save/generate/reload. Handlers attach to the content itself
        /// (routed events bubble up from descendants), so tracking
        /// works hosted exactly as standalone, and they are detached
        /// on final cleanup only.
        /// </summary>
        public void EnableDirtyTracking(
            Func<DependencyObject, bool>? isOwnSource = null,
            Action? onDirty = null)
        {
            if (_dirtyTrackingEnabled)
                return;
            _dirtyTrackingEnabled = true;
            _dirtySourceFilter = isOwnSource;
            _onDirty = onDirty;

            bool Own(object? source) =>
                !_suppressDirtyTracking
                && source is DependencyObject element
                && (_dirtySourceFilter == null
                    || _dirtySourceFilter(element));

            void Mark()
            {
                _trackedDirty = true;
                _onDirty?.Invoke();
            }

            _dirtyTextHandler = (_, e) =>
            {
                if (e.OriginalSource is TextBox box && Own(box)
                    && !box.IsReadOnly
                    && !DirtyTracking.IsSearchBox(box.Name)
                    && FindAncestorComboBox(box) == null
                    // صندوق نص منتقي التاريخ الداخلي يتزامن برمجيًا
                    // عند تحميل القالب، وليس تعديل مستخدم
                    && FindAncestorDatePicker(box) == null)
                    Mark();
            };
            _owner.AddHandler(TextBox.TextChangedEvent,
                _dirtyTextHandler, handledEventsToo: true);

            _dirtySelectionHandler = (_, e) =>
            {
                if (e.OriginalSource is ComboBox combo && Own(combo)
                    && !DirtyTracking.IsSearchBox(combo.Name)
                    // جلسة بحث قائمة قابلة للبحث/استعادة اختيارها
                    // ليست تعديل بيانات، كمسار DirtyTracking الكلاسيكي
                    && !SearchableComboBox.ShouldSuppressDirtyTracking(combo)
                    && !(e.AddedItems.Count == 1
                         && e.RemovedItems.Count == 1
                         && Equals(e.AddedItems[0], e.RemovedItems[0])))
                    Mark();
            };
            _owner.AddHandler(Selector.SelectionChangedEvent,
                _dirtySelectionHandler, handledEventsToo: true);

            _dirtyCheckedHandler = (_, e) =>
            {
                if (e.OriginalSource is CheckBox or RadioButton
                    && e.OriginalSource is FrameworkElement element
                    && Own(element)
                    && !DirtyTracking.IsSearchBox(element.Name))
                    Mark();
            };
            _owner.AddHandler(ToggleButton.CheckedEvent,
                _dirtyCheckedHandler, handledEventsToo: true);
            _dirtyUncheckedHandler = _dirtyCheckedHandler;
            _owner.AddHandler(ToggleButton.UncheckedEvent,
                _dirtyUncheckedHandler, handledEventsToo: true);

            _dirtyDateHandler = (_, e) =>
            {
                if (e.OriginalSource is DatePicker picker && Own(picker)
                    && !DirtyTracking.IsSearchBox(picker.Name))
                    Mark();
            };
            _owner.AddHandler(DatePicker.SelectedDateChangedEvent,
                _dirtyDateHandler, handledEventsToo: true);

            _dirtyPasswordHandler = (_, e) =>
            {
                if (Own(e.OriginalSource))
                    Mark();
            };
            _owner.AddHandler(PasswordBox.PasswordChangedEvent,
                _dirtyPasswordHandler, handledEventsToo: true);
        }

        private static DatePicker? FindAncestorDatePicker(DependencyObject node)
        {
            for (var current = VisualTreeHelper.GetParent(node);
                 current != null;
                 current = VisualTreeHelper.GetParent(current))
            {
                if (current is DatePicker picker)
                    return picker;
            }
            return null;
        }

        private static ComboBox? FindAncestorComboBox(DependencyObject node)
        {
            for (var current = VisualTreeHelper.GetParent(node);
                 current != null;
                 current = VisualTreeHelper.GetParent(current))
            {
                if (current is ComboBox combo)
                    return combo;
            }
            return null;
        }

        /// <summary>Detaches dirty tracking (final cleanup only).</summary>
        public void DisableDirtyTracking()
        {
            if (!_dirtyTrackingEnabled)
                return;
            _dirtyTrackingEnabled = false;
            if (_dirtyTextHandler != null)
                _owner.RemoveHandler(
                    TextBox.TextChangedEvent, _dirtyTextHandler);
            if (_dirtySelectionHandler != null)
                _owner.RemoveHandler(
                    Selector.SelectionChangedEvent, _dirtySelectionHandler);
            if (_dirtyCheckedHandler != null)
                _owner.RemoveHandler(
                    ToggleButton.CheckedEvent, _dirtyCheckedHandler);
            if (_dirtyUncheckedHandler != null)
                _owner.RemoveHandler(
                    ToggleButton.UncheckedEvent, _dirtyUncheckedHandler);
            if (_dirtyDateHandler != null)
                _owner.RemoveHandler(
                    DatePicker.SelectedDateChangedEvent, _dirtyDateHandler);
            if (_dirtyPasswordHandler != null)
                _owner.RemoveHandler(
                    PasswordBox.PasswordChangedEvent, _dirtyPasswordHandler);
            _dirtyTextHandler = null;
            _dirtySelectionHandler = null;
            _dirtyCheckedHandler = null;
            _dirtyUncheckedHandler = null;
            _dirtyDateHandler = null;
            _dirtyPasswordHandler = null;
            _dirtySourceFilter = null;
            _onDirty = null;
        }

        public void ResetTrackedDirty() => _trackedDirty = false;

        public void MarkTrackedDirty()
        {
            _trackedDirty = true;
            _onDirty?.Invoke();
        }

        /// <summary>
        /// Suspends dirty tracking while the screen fills its own
        /// fields programmatically (selection change, reload, discard),
        /// so programmatic fill is never mistaken for a user edit.
        /// </summary>
        public IDisposable SuspendDirtyTracking()
        {
            bool previous = _suppressDirtyTracking;
            _suppressDirtyTracking = true;
            return new DirtyTrackingSuspension(this, previous);
        }

        private sealed class DirtyTrackingSuspension : IDisposable
        {
            private ReportsAdminContentBehavior? _behavior;
            private readonly bool _previous;

            public DirtyTrackingSuspension(
                ReportsAdminContentBehavior behavior, bool previous)
            {
                _behavior = behavior;
                _previous = previous;
            }

            public void Dispose()
            {
                if (_behavior == null)
                    return;
                _behavior._suppressDirtyTracking = _previous;
                _behavior = null;
            }
        }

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
        /// Raises RouteRequested when hosted with a subscriber.
        /// Returns false when the caller must run its classic
        /// transition instead (standalone, or hosted with no route
        /// subscriber yet).
        /// </summary>
        public bool TryRequestRoute(
            string routeKey, NavigationParameters? parameters = null)
        {
            if (!_isShellHosted || RouteRequested == null)
                return false;
            RouteRequested.Invoke(_owner, new HomeRouteRequest(
                routeKey,
                parameters == null || parameters.IsEmpty
                    ? null
                    : new Dictionary<string, string>(parameters.Values)));
            return true;
        }

        /// <summary>تمرير طلب مسار جاهز من صفحة فرعية داخل إطار
        /// كلاسيكي إلى مشترك المضيف؛ false بلا مشترك.</summary>
        public bool RaiseRouteRequested(HomeRouteRequest request)
        {
            if (!_isShellHosted || RouteRequested == null)
                return false;
            RouteRequested.Invoke(_owner, request);
            return true;
        }

        public bool RaiseWindowNavigationRequested(Window window)
        {
            if (!_isShellHosted || WindowNavigationRequested == null)
                return false;
            WindowNavigationRequested.Invoke(_owner, window);
            return true;
        }

        public bool RaiseCloseRequested(bool? dialogResult)
        {
            if (!_isShellHosted || CloseRequested == null)
                return false;
            CloseRequested.Invoke(_owner, dialogResult);
            return true;
        }

        /// <summary>
        /// Internal transition to another main screen, route-first:
        /// hosted with a RouteRequested subscriber the Shell navigates
        /// by routeKey + parameters and the classic window is never
        /// even constructed; otherwise the classic window transition
        /// runs exactly as before (see NavigateToWindow).
        /// </summary>
        public void NavigateToRoute(
            string routeKey,
            NavigationParameters? parameters,
            Func<Window> classicWindow,
            bool closeCurrent = true)
        {
            if (TryRequestRoute(routeKey, parameters))
                return;
            NavigateToWindow(classicWindow(), closeCurrent);
        }

        /// <summary>
        /// Internal transition whose classic form is an action rather
        /// than a window (settings frame sub-page, hosting-aware home):
        /// route-first when hosted with a subscriber; hosted with only
        /// a WindowNavigationRequested subscriber the classic window
        /// form is offered for interception; otherwise the classic
        /// action runs unchanged.
        /// </summary>
        public void NavigateToRouteOrClassicAction(
            string routeKey,
            NavigationParameters? parameters,
            Action classicAction,
            Func<Window>? classicWindowForHost = null)
        {
            if (TryRequestRoute(routeKey, parameters))
                return;
            if (_isShellHosted
                && WindowNavigationRequested != null
                && classicWindowForHost != null)
            {
                WindowNavigationRequested.Invoke(
                    _owner, classicWindowForHost());
                return;
            }
            classicAction();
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
                // Interim until W1 subscribes: open the target on its
                // own and keep the Shell (and this content) alive.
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

        // ---------- lifecycle ----------

        /// <summary>First hosted activation, with deep-link parameters.</summary>
        public void OnShellInitialize(NavigationParameters parameters)
        {
            IsShellHosted = true;
            ApplyShellParameters(parameters);
        }

        /// <summary>
        /// Re-activation (including a changed parameter on a reused
        /// instance): apply the parameters, then refresh. Screens
        /// keep their own dirty edits — refresh implementations must
        /// not overwrite unsaved work.
        /// </summary>
        public void OnShellRefresh(NavigationParameters parameters)
        {
            IsShellHosted = true;
            ApplyShellParameters(parameters);
            RefreshOnActivate();
        }

        public void ApplyShellParameters(NavigationParameters parameters) =>
            _applyParameters?.Invoke(parameters);

        public void RefreshOnActivate() => _refreshOnActivate?.Invoke();

        /// <summary>Final removal: cleanup exactly once.</summary>
        public void OnShellDispose() => Cleanup();

        public bool IsCleanedUp => _cleanedUp;

        /// <summary>
        /// Final-removal cleanup, once only: detach dirty-tracking and
        /// Loaded handlers, drop event subscribers, then run the
        /// screen's own closing path. Never called on Unloaded, so a
        /// screen that is merely navigated away from keeps its state
        /// and the shared DbContext stays alive for the next page.
        /// </summary>
        /// <summary>تسجيل حارس المغادرة على نافذة الغلاف
        /// المستقلة فقط — لا يُستدعى أبدًا على نافذة Shell.</summary>
        public void RegisterStandaloneLeaveGuard(
            Window window, IUnsavedChangesSource source) =>
            UnsavedChangesGuard.Register(window, source);

        public void Cleanup(Action? finalCleanup = null)
        {
            if (_cleanedUp)
                return;
            _cleanedUp = true;
            DisableDirtyTracking();
            _owner.Loaded -= Owner_Loaded;
            RouteRequested = null;
            WindowNavigationRequested = null;
            CloseRequested = null;
            if (finalCleanup != null)
                finalCleanup();
            else
                _cleanup?.Invoke();
        }

        // ---------- unsaved-changes guard ----------

        /// <summary>
        /// Saves through the screen's existing save path; true only
        /// when it actually saved and cleared its dirty state.
        /// </summary>
        public async Task<bool> SaveUnsavedChangesAsync()
        {
            if (_saveUnsavedChanges != null)
                return await _saveUnsavedChanges();
            return !HasUnsavedChanges;
        }

        /// <summary>
        /// Discards through the screen's existing cancel/reload path
        /// and clears tracked dirty state.
        /// </summary>
        public void DiscardUnsavedChanges()
        {
            _discardUnsavedChanges?.Invoke();
            ResetTrackedDirty();
        }

        /// <summary>
        /// Leave confirmation for the host: the one central Arabic
        /// save/discard/stay dialog, owned by the given window (the
        /// Shell when hosted). True means go (nothing dirty, saved,
        /// or discarded); false means stay. W1 either calls this or
        /// UnsavedChangesGuard.ConfirmLeaveAsync(shell, source) with
        /// this content as the source — never both, or the user is
        /// asked twice.
        /// </summary>
        public async Task<bool> ConfirmLeaveAsync(Window? owner)
        {
            if (!UnsavedChangesLogic.ShouldPrompt(
                    HasUnsavedChanges, leaveAlreadyApproved: false))
                return true;
            Window? dialogOwner = owner ?? HostWindow;
            if (dialogOwner == null)
                return false;
            UnsavedChangesChoice choice =
                UnsavedChangesGuard.ShowChoiceDialog(
                    dialogOwner, UnsavedChangesTitle);
            switch (choice)
            {
                case UnsavedChangesChoice.Discard:
                    DiscardUnsavedChanges();
                    return UnsavedChangesLogic.AllowLeave(
                        choice, saveSucceeded: false, HasUnsavedChanges);
                case UnsavedChangesChoice.Save:
                    bool saved = await SaveUnsavedChangesAsync();
                    return UnsavedChangesLogic.AllowLeave(
                        choice, saved, HasUnsavedChanges);
                default:
                    return false;
            }
        }

        /// <summary>
        /// Classic in-frame switch guard (settings sub-pages): discard
        /// or stay, synchronously, discarding through the screen's
        /// own cancel path when the user agrees. Hosted route
        /// navigation does not use this — the Shell guard asks
        /// save/discard/stay through ConfirmLeaveAsync instead.
        /// </summary>
        public bool ConfirmDiscardIfDirtyClassic()
        {
            if (!HasUnsavedChanges)
                return true;
            bool discard = SafeConfirm.Ask(
                HostWindow,
                $"توجد تغييرات غير محفوظة في {UnsavedChangesTitle}. " +
                "تجاهلها والمتابعة؟",
                "تغييرات غير محفوظة",
                yesText: "تجاهل والمتابعة",
                noText: "البقاء هنا");
            if (discard)
                DiscardUnsavedChanges();
            return discard;
        }

        // ---------- permission guards ----------

        /// <summary>
        /// Permission guard equivalent to the legacy
        /// PermissionService.GuardWindowOnLoad for converted windows:
        /// a denied user sees the Arabic denial message and the
        /// standalone host window closes before any interaction.
        /// Shell-hosted, the content is replaced by the denial
        /// message instead — the Shell is never closed. Re-checked
        /// on every Loaded so a role change is honoured on re-host.
        /// </summary>
        public void GuardWindowPermissionOnLoad(AppPermission permission)
        {
            _canAccess = () =>
                PermissionService.CanCurrentUser(permission);
            _deniedMessage = null;
            _deniedMessageFactory = () =>
                PermissionService.DeniedMessage(
                    PermissionService.CurrentRole, permission);
            _guardPermission = permission;
            _guardPageStyle = false;
            _deniedHandled = false;
            if (_owner.IsLoaded)
                CheckPermissionGuard();
        }

        /// <summary>
        /// Permission guard equivalent to the legacy
        /// PermissionService.GuardPageOnLoad for converted pages: a
        /// denied user gets the denial message in place of the
        /// content (nothing interactive) plus the warning once.
        /// Identical in standalone and Shell-hosted modes.
        /// </summary>
        public void GuardPagePermissionOnLoad(AppPermission permission)
        {
            _canAccess = () =>
                PermissionService.CanCurrentUser(permission);
            _deniedMessage = null;
            _deniedMessageFactory = () =>
                PermissionService.DeniedMessage(
                    PermissionService.CurrentRole, permission);
            _guardPermission = permission;
            _guardPageStyle = true;
            _deniedHandled = false;
            if (_owner.IsLoaded)
                CheckPermissionGuard();
        }

        /// <summary>
        /// Guard for screens whose opening permission is a combination
        /// (cash-flow forecast: ViewReports + ViewFinancialRecords) or
        /// a service rule, with its own Arabic denial message. The
        /// message is re-read on each check through the factory so it
        /// always names the current role.
        /// </summary>
        public void GuardPermissionOnLoad(
            Func<bool> canAccess,
            Func<string> deniedMessage,
            bool pageStyle = false)
        {
            _canAccess = canAccess;
            _deniedMessage = null;
            _deniedMessageFactory = deniedMessage;
            _guardPermission = null;
            _guardPageStyle = pageStyle;
            _deniedHandled = false;
            if (_owner.IsLoaded)
                CheckPermissionGuard();
        }

        private Func<string>? _deniedMessageFactory;

        private void CheckPermissionGuard()
        {
            if (_canAccess == null)
                return;
            if (_canAccess())
            {
                _deniedHandled = false;
                return;
            }
            if (_deniedHandled)
                return;
            _deniedHandled = true;
            if (_guardPageStyle || _isShellHosted)
            {
                ShowPermissionDeniedContent(
                    _deniedMessageFactory?.Invoke()
                    ?? _deniedMessage
                    ?? "صلاحية غير كافية لفتح هذه الشاشة.");
                return;
            }
            if (_guardPermission.HasValue)
            {
                PermissionService.RequireOrWarn(
                    _guardPermission.Value, HostWindow);
            }
            else
            {
                MessageBox.Show(
                    _deniedMessageFactory?.Invoke()
                    ?? _deniedMessage
                    ?? "صلاحية غير كافية لفتح هذه الشاشة.",
                    "صلاحية غير كافية",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            HostWindow?.Close();
        }

        private void ShowPermissionDeniedContent(string message)
        {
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
    /// Screens override the virtuals (parameters, refresh, title,
    /// save/discard, closing); the base exposes them as the Shell
    /// lifecycle + dirty-source contracts.
    /// </summary>
    public abstract class ReportsAdminContentBase : UserControl,
        IShellPageLifecycle, IShellDirtySource
    {
        private readonly ReportsAdminContentBehavior _hosting;

        protected ReportsAdminContentBase()
        {
            _hosting = new ReportsAdminContentBehavior(
                this, content => Content = content);
            _hosting.ConfigureShellHosting(
                hasUnsavedChanges: () => HasUnsavedChanges,
                saveUnsavedChanges: () => SaveUnsavedChangesAsync(),
                discardUnsavedChanges: DiscardUnsavedChanges,
                applyParameters: ApplyShellParameters,
                refreshOnActivate: RefreshOnActivate,
                cleanup: OnHostClosing);
        }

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

        /// <summary>Tracked typing/picking dirty state (opt-in).</summary>
        protected bool TrackedDirty => _hosting.TrackedDirty;

        public virtual bool HasUnsavedChanges => _hosting.TrackedDirty;

        public virtual string UnsavedChangesTitle =>
            _hosting.UnsavedChangesTitle;

        protected void SetUnsavedChangesTitle(string title) =>
            _hosting.SetUnsavedChangesTitle(title);

        /// <summary>
        /// Save through the screen's existing save path. Default:
        /// success only when nothing is dirty — screens with a real
        /// save override this and return its actual result.
        /// </summary>
        public virtual Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(!HasUnsavedChanges);

        /// <summary>
        /// Discard through the screen's existing cancel/reload path.
        /// Default resets tracked dirty state only.
        /// </summary>
        public virtual void DiscardUnsavedChanges() =>
            _hosting.ResetTrackedDirty();

        /// <summary>Leave confirmation (see behavior). W1 calls this
        /// or the central guard with this content as source, not both.</summary>
        public Task<bool> ConfirmLeaveAsync(Window? owner) =>
            _hosting.ConfirmLeaveAsync(owner);

        public void OnShellInitialize(NavigationParameters parameters) =>
            _hosting.OnShellInitialize(parameters);

        public void OnShellRefresh(NavigationParameters parameters) =>
            _hosting.OnShellRefresh(parameters);

        public void OnShellDispose() => _hosting.OnShellDispose();

        /// <summary>
        /// Applies deep-link parameters/intents (employeeId, clientId,
        /// section, intent=add...). Called on initialize and on every
        /// refresh, so a changed parameter updates a reused instance.
        /// </summary>
        public virtual void ApplyShellParameters(
            NavigationParameters parameters)
        {
        }

        public virtual void RefreshOnActivate()
        {
        }

        /// <summary>
        /// Final-removal closing path (standalone wrapper Closed, or
        /// Shell cleanup). The default runs the full one-time
        /// Cleanup() — dirty-tracking/Loaded handlers detached and
        /// route subscribers dropped — so a host that calls
        /// OnHostClosing directly as its cleanup (the current W1
        /// factory shape) still unsubscribes everything, exactly
        /// once: Cleanup() re-enters here through its delegate and
        /// the one-time guard returns. Overrides with their own
        /// closing work must call Cleanup() under their own
        /// once-guard for the same guarantee.
        /// </summary>
        public virtual void OnHostClosing() => Cleanup();

        /// <summary>Final-removal cleanup, once only.</summary>
        public void Cleanup() => _hosting.Cleanup();

        /// <summary>حارس إغلاق النافذة المستقلة (X) بمصدر هذا
        /// المحتوى؛ داخل Shell لا يُسجَّل على نافذة الـShell.</summary>
        public void RegisterStandaloneLeaveGuard(Window window) =>
            _hosting.RegisterStandaloneLeaveGuard(window, this);

        protected void EnableDirtyTracking(
            Func<DependencyObject, bool>? isOwnSource = null,
            Action? onDirty = null) =>
            _hosting.EnableDirtyTracking(isOwnSource, onDirty);

        protected void ResetTrackedDirty() => _hosting.ResetTrackedDirty();

        protected void MarkTrackedDirty() => _hosting.MarkTrackedDirty();

        protected IDisposable SuspendDirtyTracking() =>
            _hosting.SuspendDirtyTracking();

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

        protected void GuardWindowPermissionOnLoad(AppPermission permission) =>
            _hosting.GuardWindowPermissionOnLoad(permission);

        protected void GuardPagePermissionOnLoad(AppPermission permission) =>
            _hosting.GuardPagePermissionOnLoad(permission);

        protected void GuardPermissionOnLoad(
            Func<bool> canAccess,
            Func<string> deniedMessage,
            bool pageStyle = false) =>
            _hosting.GuardPermissionOnLoad(
                canAccess, deniedMessage, pageStyle);
    }
}
