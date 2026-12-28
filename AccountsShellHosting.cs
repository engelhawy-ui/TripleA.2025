using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using SimpleAccountingAppNew.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// استضافة محتوى صفحات الحسابات (W5) داخل Shell،
    /// دون عقد مشترك جديد: إخفاء chrome
    /// المكرر (قائمة جانبية/رئيسية/خروج) في وضع الاستضافة فقط،
    /// وربط أحداث نافذة الاستضافة مرة واحدة عند التحميل، وحارس
    /// مغادرة بالحوار المركزي نفسه، وتتبع اتساخ محصور في
    /// المحتوى نفسه (لا نافذة Shell كلها) قابل للفك عند
    /// الإزالة النهائية، وبوابات صلاحية على أزرار التحرير،
    /// وطلب مسار RouteRequested بنفس نوع الرئيسية/البحث
    /// الشامل (HomeRouteRequest: routeKey + معاملات) حتى
    /// يترجمه W1 إلى تنقل Shell؛ وبلا مشترك ينتقل مركزيًا
    /// في Shell. العقد موثق في
    /// docs/shell-w5-wire-contract.md.
    /// </summary>
    internal static class AccountsShellHosting
    {
        public static void ApplyChrome(
            FrameworkElement root, bool hostedInShell, params string[] names)
        {
            foreach (string name in names)
            {
                if (root.FindName(name) is UIElement element)
                    element.Visibility = hostedInShell
                        ? Visibility.Collapsed
                        : Visibility.Visible;
            }
        }

        /// <summary>
        /// بوابة صلاحية واجهة: زر تحرير/حذف لا يملك المستخدم
        /// صلاحيته القائمة أصلًا (نفس دلالة معالجه) يُخفى بدل
        /// أن يظهر ثم يرفض عند الضغط. الإخفاء لا التعطيل حتى
        /// لا يتعارض مع ربط IsEnabled القائم في بعض الصفحات،
        /// وحارس المعالج نفسه يبقى خط الدفاع الثاني.
        /// </summary>
        public static void GateButtons(
            FrameworkElement root, AppPermission permission,
            params string[] names)
        {
            bool allowed = PermissionService.CanCurrentUser(permission);
            foreach (string name in names)
            {
                if (root.FindName(name) is UIElement element)
                    element.Visibility = allowed
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }
        }

        /// <summary>
        /// تنفيذ إجراء عند جاهزية المحتوى للعرض فعلًا: دورة
        /// حياة Shell تُستدعى قبل إدخال المحتوى في الشجرة،
        /// فالتركيز والتمرير وفتح نموذج الإضافة تنتظر Loaded،
        /// وعلى نسخة مفتوحة أصلًا تُجدول فورًا بعد التفعيل.
        /// </summary>
        public static void RunWhenLoaded(
            FrameworkElement element, Action action)
        {
            if (element.IsLoaded)
            {
                element.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background, action);
                return;
            }
            RoutedEventHandler? handler = null;
            handler = (_, _) =>
            {
                element.Loaded -= handler;
                action();
            };
            element.Loaded += handler;
        }

        /// <summary>تحذير عربي بمالك هو نافذة الاستضافة إن وُجدت.</summary>
        public static void ShowArabicWarning(
            FrameworkElement element, string message, string title)
        {
            // مالك null = بلا مالك تمامًا كما قبل النقل
            // (فرعا WpfDialogService مطابقان للفرعين القائمين).
            Window? owner = Window.GetWindow(element);
            AppDialogs.Show(owner, message, title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>تمرير صف إلى العرض بعد تحميل الشبكة إن لزم.</summary>
        public static void ScrollIntoViewWhenLoaded(
            DataGrid grid, object row) =>
            RunWhenLoaded(grid, () =>
            {
                grid.SelectedItem = row;
                grid.ScrollIntoView(row);
            });

        /// <summary>
        /// طلب انتقال لمسار Shell من داخل محتوى حسابات:
        /// بمشترك الهيكل إن وُجد، وإلا تنقل مركزي لنفس
        /// الوجهة المستضافة — دائمًا معالَج، فلا نافذة موازية.
        /// </summary>
        public static bool TryRequestRoute(
            EventHandler<HomeRouteRequest>? handler, object sender,
            string routeKey,
            IReadOnlyDictionary<string, string>? parameters = null)
        {
            if (handler != null)
            {
                handler.Invoke(sender,
                    new HomeRouteRequest(routeKey, parameters));
                return true;
            }
            Views.Shell.ShellWindow.GoToRoute(
                routeKey,
                parameters == null
                    ? null
                    : new Services.Navigation.NavigationParameters(
                        new Dictionary<string, string>(parameters)));
            return true;
        }

        /// <summary>
        /// تتبع اتساخ محصور في المحتوى المستضاف نفسه، بنفس
        /// قواعد DirtyTracking المركزي (بحث/فلتر لا يُتتبع،
        /// نص قائمة قابلة للبحث لا يُتتبع، اختيار نفسه ليس
        /// تغييرًا) لكن على عنصر المحتوى لا نافذة Shell: ربط
        /// المركزي بنافذة Shell كان سيعلّم نموذج المورد/
        /// الفاتورة متسخًا من كتابة في أي صفحة أخرى، ولا فك
        /// له. يعيد إجراء فكّ idempotent يُستدعى عند الإزالة
        /// النهائية فقط (Cleanup)، لا عند مجرد الإخفاء.
        /// </summary>
        public static Action AttachDirtyTracking(
            FrameworkElement element, DirtyTracker tracker)
        {
            var textHandler = new TextChangedEventHandler((_, e) =>
            {
                if (e.OriginalSource is TextBox box
                    && !box.IsReadOnly
                    && !IsSearchBox(box.Name)
                    && FindAncestorComboBox(box) == null)
                    tracker.MarkDirty();
            });
            var selectionHandler =
                new SelectionChangedEventHandler((_, e) =>
                {
                    if (e.OriginalSource is ComboBox combo
                        && !IsSearchBox(combo.Name)
                        && !SearchableComboBox
                            .ShouldSuppressDirtyTracking(combo)
                        && !SameSelection(e))
                        tracker.MarkDirty();
                });
            var toggleHandler = new RoutedEventHandler((_, e) =>
            {
                if (e.OriginalSource is CheckBox or RadioButton
                    && e.OriginalSource is FrameworkElement fe
                    && !IsSearchBox(fe.Name))
                    tracker.MarkDirty();
            });
            var dateHandler =
                new EventHandler<SelectionChangedEventArgs>((_, e) =>
                {
                    if (e.OriginalSource is not DatePicker picker
                        || !IsSearchBox(picker.Name))
                        tracker.MarkDirty();
                });
            var passwordHandler =
                new RoutedEventHandler((_, _) => tracker.MarkDirty());

            element.AddHandler(TextBox.TextChangedEvent,
                textHandler, handledEventsToo: true);
            element.AddHandler(Selector.SelectionChangedEvent,
                selectionHandler, handledEventsToo: true);
            element.AddHandler(ToggleButton.CheckedEvent,
                toggleHandler, handledEventsToo: true);
            element.AddHandler(ToggleButton.UncheckedEvent,
                toggleHandler, handledEventsToo: true);
            element.AddHandler(DatePicker.SelectedDateChangedEvent,
                dateHandler, handledEventsToo: true);
            element.AddHandler(PasswordBox.PasswordChangedEvent,
                passwordHandler, handledEventsToo: true);

            bool detached = false;
            return () =>
            {
                if (detached)
                    return;
                detached = true;
                element.RemoveHandler(
                    TextBox.TextChangedEvent, textHandler);
                element.RemoveHandler(
                    Selector.SelectionChangedEvent, selectionHandler);
                element.RemoveHandler(
                    ToggleButton.CheckedEvent, toggleHandler);
                element.RemoveHandler(
                    ToggleButton.UncheckedEvent, toggleHandler);
                element.RemoveHandler(
                    DatePicker.SelectedDateChangedEvent, dateHandler);
                element.RemoveHandler(
                    PasswordBox.PasswordChangedEvent, passwordHandler);
            };
        }

        // نفس تعريف DirtyTracking.IsSearchBox المركزي حرفيًا
        private static bool IsSearchBox(string? name) =>
            !string.IsNullOrEmpty(name)
            && (name.Contains("Search", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Filter", StringComparison.OrdinalIgnoreCase)
                || name.Contains("بحث")
                || name.Contains("فلتر"));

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

        private static bool SameSelection(SelectionChangedEventArgs e) =>
            e.AddedItems.Count == 1 && e.RemovedItems.Count == 1
            && Equals(e.AddedItems[0], e.RemovedItems[0]);

        /// <summary>
        /// تنفيذ ربط نافذة الاستضافة مرة واحدة عند أول Loaded
        /// يجد نافذة حاملة فعلًا: غير مستضاف تُسجَّل أحداث
        /// الإغلاق/الحارس على النافذة الحاملة، ومستضافًا في
        /// Shell يُربط تتبع الاتساخ
        /// المحصور بالمحتوى فقط (حتى لا يستولي محتوى واحد على
        /// حارس إغلاق Shell كلها، وحارس المغادرة يقرأ
        /// IUnsavedChangesSource من المحتوى نفسه). Loaded بلا
        /// نافذة حاملة لا يستهلك الربط الوحيد، فيُعاد الفحص
        /// عند Loaded لاحق.
        /// </summary>
        public static void OnHostWindowLoaded(
            FrameworkElement element,
            Func<bool> isHostedInShell,
            Action<Window> standalone,
            Action<Window>? hosted = null)
        {
            bool done = false;
            element.Loaded += (_, _) =>
            {
                if (done)
                    return;
                if (Window.GetWindow(element) is not Window host)
                    return;
                // قبل callback عمدًا: محاولة ربط واحدة فقط،
                // فلو رمى بعد ربط جزئي (Attach/اشتراكات أحداث
                // غير idempotent عند المستدعين) لا تكرر إعادة
                // محاولة عند Loaded لاحق الاشتراكات نفسها.
                done = true;
                if (isHostedInShell())
                    hosted?.Invoke(host);
                else
                    standalone(host);
            };
        }

        /// <summary>
        /// حارس مغادرة محتوى حسابات: غير مستضاف الحارس المركزي
        /// المسجل على النافذة الحاملة، ومستضافًا حوار الحارس
        /// المركزي نفسه (حفظ/تجاهل/بقاء) بمالك هو نافذة
        /// الاستضافة وبمسارات حفظ/تجاهل المحتوى نفسه — نفس
        /// ما يفعله ShellLeaveGuard مع المحتوى المستضاف،
        /// فلا حواران مختلفان لنفس السؤال.
        /// </summary>
        public static async Task<bool> ConfirmLeaveAsync(
            FrameworkElement element,
            bool hostedInShell,
            IUnsavedChangesSource? source)
        {
            if (source == null || !source.HasUnsavedChanges)
                return true;
            if (!hostedInShell)
                return await UnsavedChangesGuard.ConfirmLeaveAsync(
                    Window.GetWindow(element));

            Window? owner = Window.GetWindow(element);
            if (owner == null)
                return false;
            UnsavedChangesChoice choice =
                UnsavedChangesGuard.ShowChoiceDialog(
                    owner, source.UnsavedChangesTitle);
            return choice switch
            {
                UnsavedChangesChoice.Discard => Discard(source),
                UnsavedChangesChoice.Save =>
                    UnsavedChangesLogic.AllowLeave(
                        choice,
                        await source.SaveUnsavedChangesAsync(),
                        source.HasUnsavedChanges),
                _ => false
            };
        }

        private static bool Discard(IUnsavedChangesSource source)
        {
            source.DiscardUnsavedChanges();
            return UnsavedChangesLogic.AllowLeave(
                UnsavedChangesChoice.Discard,
                saveSucceeded: false,
                source.HasUnsavedChanges);
        }
    }

    /// <summary>
    /// وجه الاستضافة المشترك حرفيًا لمحتويات W5 التسعة
    /// (ثمانية UserControl وصفحة الخزينة Page، فلا قاعدة
    /// واحدة تجمعهما): حالة الاستضافة وإخفاء chrome، وحدث
    /// طلب المسار، وعلم التنظيف مرة واحدة، وحارس المغادرة —
    /// كانت منسوخة بنفس النص في كل *.Shell.cs. كل محتوى
    /// يفوّض إليه ويحتفظ ببواباته ومعاملاته وتحديثه وذيل
    /// تنظيفه؛ السطح العام كما هو بلا تغيير دلالة، والإنشاء
    /// كسول لأن FindName يحتاج InitializeComponent منجزًا.
    /// </summary>
    internal sealed class AccountsShellHostingBehavior
    {
        private readonly FrameworkElement _owner;
        private readonly string[] _chromeNames;
        private bool _isHostedInShell;

        public AccountsShellHostingBehavior(
            FrameworkElement owner, params string[] chromeNames)
        {
            _owner = owner;
            _chromeNames = chromeNames;
        }

        /// <summary>طلب انتقال لمسار Shell (routeKey + معاملات).</summary>
        public event EventHandler<HomeRouteRequest>? RouteRequested;

        internal bool RequestRoute(
            string routeKey,
            IReadOnlyDictionary<string, string>? parameters = null) =>
            AccountsShellHosting.TryRequestRoute(
                RouteRequested, _owner, routeKey, parameters);

        public bool IsHostedInShell
        {
            get => _isHostedInShell;
            set
            {
                _isHostedInShell = value;
                AccountsShellHosting.ApplyChrome(
                    _owner, value, _chromeNames);
            }
        }

        /// <summary>هل نُظّف المحتوى عند إزالته النهائية؟</summary>
        public bool IsCleanedUp { get; private set; }

        /// <summary>بدء التنظيف النهائي مرة واحدة بنفس
        /// ترتيب النسخ القديمة؛ false إن كان قد تم.</summary>
        public bool TryBeginCleanup()
        {
            if (IsCleanedUp)
                return false;
            IsCleanedUp = true;
            RouteRequested = null;
            return true;
        }

        /// <summary>إعادة إحياء نسخة أُعيد تفعيلها
        /// (صفحة الخزينة وحدها).</summary>
        public void ResetCleanedUp() => IsCleanedUp = false;

        public Task<bool> ConfirmLeaveAsync(
            IUnsavedChangesSource source) =>
            AccountsShellHosting.ConfirmLeaveAsync(
                _owner, IsHostedInShell, source);
    }
}
