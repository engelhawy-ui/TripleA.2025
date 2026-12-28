// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من ShellWindow.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.Shell
{
    partial class ShellWindow
    {
        private IEnumerable<MenuItem> QuickAddItems()
        {
            // فلترة قبل العرض بصلاحية الإجراء وصلاحية وجهته
            // معًا (HomeRouteAccess.FilterPinned): دور يفتح
            // الوجهة بلا إنشاء لا يرى إجراء إضافة يُرفض عند
            // نقره، ودور ينشئ بلا فتح وجهة لا يراه أصلًا.
            foreach (HomeAction action in VisibleQuickAddActions(
                         PermissionService.CurrentRole))
            {
                ShellRoute route =
                    ShellRouteRegistry.Find(action.RouteKey)!;
                var item = new MenuItem
                {
                    Header = action.Title,
                    ToolTip = action.Title
                };
                AutomationProperties.SetAutomationId(
                    item, "ShellQuickAdd_" + route.Key);
                AutomationProperties.SetName(item, action.Title);
                string? intent = action.IntentParameter;
                item.Click += (_, _) => _ = NavigateRouteAsync(
                    route.Key,
                    intent == null
                        ? null
                        : NavigationParameters.Of(
                            ShellParameterKeys.Intent, intent));
                yield return item;
            }
        }

        /// <summary>
        /// إجراءات «إضافة سريعة» الظاهرة لدور: تعريفاتها
        /// بصلاحية إنشائها مفلترة بـFilterPinned قبل أي عرض
        /// (قائمة الترويسة وقائمة «أدوات» وحالة الزر).
        /// </summary>
        internal static IReadOnlyList<HomeAction> VisibleQuickAddActions(
            UserRole? role) =>
            HomeRouteAccess.FilterPinned(
                QuickAddDefinitions()
                    .Select(d => new HomeAction(
                        d.RouteKey, d.Title, string.Empty,
                        d.RouteKey, AppPermission.Create, d.Intent))
                    .ToList(),
                role);

        // إجراءات الصورة السريعة، كلها وجهات سجل مؤهلة
        internal static IEnumerable<(string Title, string RouteKey, string? Intent)>
            QuickAddDefinitions() => new[]
            {
                ("إضافة عميل", ShellRoutes.Clients, ShellIntents.Add),
                ("تسجيل دفعة", ShellRoutes.ClientAccounts, ShellIntents.AddPayment),
                ("فاتورة شراء", ShellRoutes.PurchaseInvoices, ShellIntents.Add),
                ("متابعة موقع", ShellRoutes.Sites, null),
            };

        private void RefreshUserAndVersion()
        {
            User? user = CurrentUser.LoggedInUser;
            Sidebar.SetUser(
                user?.Username ?? "غير مسجل الدخول",
                PermissionService.RoleDisplayName(user?.Role),
                $"TRIPLE.A {CurrentVersionText()}");
        }

        /// <summary>الإصدار من مصدره الواحد (csproj عبر AppVersion).</summary>
        internal static string CurrentVersionText() => AppVersion.Display;

        /// <summary>
        /// عقد شارة الإشعارات مع الرئيسية المستضافة (W2): تستدعيه
        /// الرئيسية عند تفعيلها وكل تحديث بيانات بعددها النهائي
        /// (تنبيهات حية قابلة للتنفيذ + مخزّن غير مقروء ظاهر)،
        /// فيُعرض كما هو ولا تطغى عليه قراءة المخزّن الاحتياطية.
        /// تمرير null يعيد الاحتياط. آمن من أي خيط، وبلا أثر
        /// بعد إغلاق الـShell.
        /// </summary>
        public void SetHostedHomeNotificationCount(int? totalCount)
        {
            if (_closed)
                return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(
                    () => SetHostedHomeNotificationCount(totalCount));
                return;
            }
            _hostedHomeBadgeCount = totalCount;
            if (totalCount.HasValue)
                ApplyNotificationBadge(totalCount.Value);
            else
                _ = RefreshHeaderBadgesAsync();
        }

        /// <summary>طلب تحديث الشارات من أي مستضيف (W2 وغيره).</summary>
        public Task RefreshNotificationBadgeAsync() =>
            RefreshHeaderBadgesAsync();

        private void ApplyNotificationBadge(int count)
        {
            NotificationBadge.Visibility = count > 0
                ? Visibility.Visible : Visibility.Collapsed;
            NotificationBadgeText.Text = count.ToString();
            NotificationsButton.ToolTip = count > 0
                ? $"الإشعارات ({count} غير مقروء)"
                : "الإشعارات";
        }

        /// <summary>
        /// تحديث شارتَي الترويسة دون قراءة قاعدة أو ملفات مزامنة
        /// على خيط الواجهة: القراءة في الخلفية، وحارس تسلسل
        /// وإلغاء يمنعان نتيجة قديمة أو تحديثًا بعد الإغلاق.
        /// فشل القراءة يخفي الشارة ولا يخترع رقمًا.
        /// </summary>
        private async Task RefreshHeaderBadgesAsync()
        {
            if (_closed)
                return;

            bool hasQuickAdd = QuickAddItems().Any();
            QuickAddButton.IsEnabled = hasQuickAdd;
            QuickAddButton.ToolTip = hasQuickAdd
                ? "إضافة عميل أو تسجيل دفعة أو فاتورة شراء أو متابعة موقع"
                : "لا إجراءات سريعة متاحة بدورك الحالي.";
            ToolTipService.SetShowOnDisabled(QuickAddButton, true);

            // تعارضات المزامنة للمدير وحده كشارة الرئيسية القائمة
            // إنتاجيًا PostgreSQL على سيرفر مُدار: لا مزامنة ملف
            // SQLite ولا تعارضات دمج محلية؛ التجربة المعزولة فقط.
            bool canSync = AppProfile.IsTrial
                && PermissionService.CanCurrentUser(
                    AppPermission.ManageSettings);
            if (_syncConflictsMenuItem != null)
                _syncConflictsMenuItem.Visibility = canSync
                    ? Visibility.Visible : Visibility.Collapsed;

            int sequence = Interlocked.Increment(ref _badgeSequence);
            _badgeCancellation?.Cancel();
            var cancellation = new CancellationTokenSource();
            _badgeCancellation = cancellation;
            CancellationToken token = cancellation.Token;
            int? hostedCount = _hostedHomeBadgeCount;

            int? conflicts = null;
            int? unread = hostedCount;
            try
            {
                (conflicts, unread) = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    int? conflictCount = canSync
                        ? GoogleDriveSyncService
                            .CountUnresolvedMergeConflicts()
                        : null;
                    int? unreadCount = hostedCount;
                    if (unreadCount == null)
                    {
                        using var context = new AppDbContext();
                        // الشارة بعد فلترة صلاحية الدور: ما لا
                        // يملك فتحه لا يُعدّ له ولا يظهر عنوانه
                        unreadCount = new NotificationService(context)
                            .GetUnreadCountForRole(
                                PermissionService.CurrentRole);
                    }
                    return (conflictCount, unreadCount);
                }, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellHeaderBadges");
                conflicts = null;
                unread = hostedCount;
            }

            // نتيجة أقدم من طلب أحدث أو بعد الإغلاق: تُهمل
            if (_closed || sequence != Volatile.Read(ref _badgeSequence))
                return;

            if (canSync && _syncConflictsMenuItem != null)
            {
                if (_syncConflictsMenuItem.Header is TextBlock syncText)
                    syncText.Text = SyncConflictsMenuHeader(conflicts);
                else
                    _syncConflictsMenuItem.Header =
                        TopMenuHeader(SyncConflictsMenuHeader(conflicts));
                _syncConflictsMenuItem.ToolTip = conflicts is > 0
                    ? $"يوجد {conflicts} تعارض مزامنة يحتاج اختيارك"
                    : "لا تعارضات مزامنة الآن؛ يفتح إعدادات المزامنة";
            }

            if (unread.HasValue)
                ApplyNotificationBadge(unread.Value);
            else
                NotificationBadge.Visibility = Visibility.Collapsed;
        }

        // ---------- أحداث الترويسة ولوحة المفاتيح ----------

        private async Task GoBackAsync()
        {
            NavigationResult result = await _navigation.GoBackAsync();
            ReportNavigationFailure(result);
        }

        private async Task GoForwardAsync()
        {
            NavigationResult result = await _navigation.GoForwardAsync();
            ReportNavigationFailure(result);
        }

        private void BackButton_Click(object sender, RoutedEventArgs e) =>
            _ = GoBackAsync();

        private void ForwardButton_Click(object sender, RoutedEventArgs e) =>
            _ = GoForwardAsync();

        private void HomeButton_Click(object sender, RoutedEventArgs e) =>
            _ = NavigateRouteAsync(ShellRoutes.Home);

        private void SearchButton_Click(object sender, RoutedEventArgs e) =>
            _ = NavigateRouteAsync(ShellRoutes.GlobalSearch);

        private async void NotificationsButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (NotificationsPopup.IsOpen)
            {
                NotificationsPopup.IsOpen = false;
                return;
            }
            EnsureNotificationsPopupContent();
            _notificationsPopupItems!.Children.Clear();
            _notificationsPopupStatus!.Text = "جارٍ التحميل…";
            _notificationsPopupStatus!.Visibility = Visibility.Visible;
            NotificationsPopup.IsOpen = true;
            try
            {
                UserRole? role = PermissionService.CurrentRole;
                List<Notification> recent = await Task.Run(() =>
                {
                    using var context = new AppDbContext();
                    return new NotificationService(context)
                        .GetRecentForRole(role, 10);
                });
                if (!NotificationsPopup.IsOpen)
                    return;
                _notificationsPopupItems!.Children.Clear();
                if (recent.Count == 0)
                {
                    _notificationsPopupStatus!.Text =
                        "لا إشعارات بعد.";
                    return;
                }
                _notificationsPopupStatus!.Visibility =
                    Visibility.Collapsed;
                foreach (Notification notification in recent)
                    _notificationsPopupItems!.Children.Add(
                        NotificationPopupItem(notification));
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellNotificationsPopup");
                _notificationsPopupStatus!.Text =
                    "تعذّر تحميل الإشعارات الآن. جرّب «عرض كل الإشعارات».";
                _notificationsPopupStatus!.Visibility =
                    Visibility.Visible;
            }
        }

        private void EnsureNotificationsPopupContent()
        {
            if (NotificationsPopup.Child != null)
                return;
            _notificationsPopupStatus = new TextBlock
            {
                Text = "جارٍ التحميل…",
                Margin = new Thickness(16, 12, 16, 12),
                TextWrapping = TextWrapping.Wrap,
                Foreground =
                    (Brush)FindResource("ShellTextSecondaryBrush")
            };
            _notificationsPopupItems = new StackPanel();
            var viewAll = new Button
            {
                Content = "عرض كل الإشعارات",
                Style = (Style)FindResource(
                    "ShellNotificationFooterStyle")
            };
            AutomationProperties.SetAutomationId(
                viewAll, "ShellNotificationsViewAll");
            AutomationProperties.SetName(viewAll, "عرض كل الإشعارات");
            viewAll.Click += NotificationsViewAllButton_Click;
            var stack = new StackPanel();
            stack.Children.Add(new Border
            {
                BorderBrush =
                    (Brush)FindResource("ShellBorderBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(16, 14, 16, 10),
                Child = new TextBlock
                {
                    Text = "الإشعارات",
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    Foreground =
                        (Brush)FindResource("ShellTextBrush")
                }
            });
            stack.Children.Add(_notificationsPopupStatus);
            stack.Children.Add(new ScrollViewer
            {
                MaxHeight = 420,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
                Content = _notificationsPopupItems
            });
            stack.Children.Add(viewAll);
            NotificationsPopup.Child = new Border
            {
                Background =
                    (Brush)FindResource("ShellSurfaceBrush"),
                BorderBrush =
                    (Brush)FindResource("ShellBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(0),
                Effect = new System.Windows.Media.Effects
                    .DropShadowEffect
                {
                    BlurRadius = 18,
                    ShadowDepth = 4,
                    Opacity = 0.22,
                    Color = (Color)FindResource(
                        "UiShadowBrushColor")
                },
                Width = 380,
                FlowDirection = FlowDirection.RightToLeft,
                Child = stack
            };
        }
    }
}
