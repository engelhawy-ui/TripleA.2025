// ShellSidebar.xaml.cs — بناء الشريط الجانبي من السجل المركزي.
//
// لا وجهات مكتوبة هنا: المجموعات والعناوين والأيقونات
// والصلاحيات كلها من ShellRouteRegistry. وجهة بلا صلاحية
// تُخفى كسلوك الشريط القائم، ومجموعة بلا وجهة مسموحة تختفي
// معها. الحالة النشطة والمجموعة المفتوحة تتبعان الوجهة الحالية.
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew.Views.Shell
{
    public partial class ShellSidebar : UserControl
    {
        private readonly Dictionary<string, Button> _routeButtons = new();
        private readonly Dictionary<string, StackPanel> _groupPanels = new();
        private readonly Dictionary<string, Button> _groupHeaders = new();
        private readonly HashSet<string> _expandedGroups = new();
        private string? _activeRouteKey;
        private bool _collapsed;
        private string? _logoCacheKey;

        /// <summary>طلب تنقل لوجهة من السجل بمفتاحها الثابت.</summary>
        public event Action<string>? RouteRequested;

        public bool IsCollapsed => _collapsed;

        public ShellSidebar()
        {
            InitializeComponent();
            foreach (ShellRouteGroup group in ShellRouteRegistry.Groups)
            {
                if (group.ExpandedByDefault)
                    _expandedGroups.Add(group.Key);
            }
            TrialBanner.Visibility = AppProfile.IsTrial
                ? Visibility.Visible
                : Visibility.Collapsed;
            RefreshCompanyLogo();
            Loaded += (_, _) => RefreshCompanyLogo();
            BuildGroups();
        }

        /// <summary>المستخدم والدور والإصدار من مصادرها الحقيقية.</summary>
        public void SetUser(string userName, string roleName, string version)
        {
            UserNameText.Text = userName;
            UserRoleText.Text = roleName;
            VersionText.Text = version;
        }

        /// <summary>تمييز الوجهة الحالية وفتح مجموعتها.</summary>
        public void SetActiveRoute(string? routeKey)
        {
            _activeRouteKey = routeKey;
            // تغيير الشعار في الإعدادات يظهر عند أول تنقل بعدها
            RefreshCompanyLogo();
            ShellRoute? active = ShellRouteRegistry.Find(routeKey);
            if (active != null)
                _expandedGroups.Add(active.GroupKey);
            RefreshVisualState();
        }

        /// <summary>طي الشريط إلى أيقونات أو توسيعه (عرض القائمة).</summary>
        public void SetCollapsed(bool collapsed)
        {
            _collapsed = collapsed;
            Width = collapsed ? 68 : 248;
            LogoText.Visibility = collapsed
                ? Visibility.Collapsed : Visibility.Visible;
            LogoSubtitleText.Visibility = LogoText.Visibility;
            LogoHeaderPanel.Margin = collapsed
                ? new Thickness(10, 18, 10, 10)
                : new Thickness(18, 18, 18, 10);
            CompanyLogoBorder.Margin = collapsed
                ? new Thickness(0) : new Thickness(0, 0, 10, 0);
            RefreshCompanyLogo();
            TrialBanner.Visibility = collapsed || !AppProfile.IsTrial
                ? Visibility.Collapsed : Visibility.Visible;
            UserPanel.Visibility = collapsed
                ? Visibility.Collapsed : Visibility.Visible;
            CollapseButton.Content = collapsed ? "›" : "‹";
            LogoutButton.Content = collapsed
                ? "🚪" : "🚪 تسجيل الخروج";
            LogoutButton.Padding = collapsed
                ? new Thickness(6, 9, 6, 9) : new Thickness(12, 9, 12, 9);
            BuildGroups();
        }

        /// <summary>
        /// شعار المكتب من الإعدادات بجانب الاسم. غيابه أو تعذر
        /// تحميله يخفيه نظيفًا بلا مربع مكسور أو فراغ، والتحميل
        /// من ملف بذاكرة (OnLoad) فلا يقفل ملف الشعار.
        /// </summary>
        public void RefreshCompanyLogo()
        {
            string path = CompanyInfoService.HasLogo
                ? CompanyInfoService.LogoPath : string.Empty;
            string cacheKey = string.Empty;
            if (path.Length > 0)
            {
                try
                {
                    cacheKey = path + "|" +
                        File.GetLastWriteTimeUtc(path).Ticks;
                }
                catch { path = string.Empty; }
            }
            if (cacheKey == _logoCacheKey)
            {
                ApplyLogoVisibility();
                return;
            }
            _logoCacheKey = cacheKey;
            CompanyLogoImage.Source = TryLoadLogo(path);
            ApplyLogoVisibility();
        }

        private void ApplyLogoVisibility() =>
            CompanyLogoBorder.Visibility =
                CompanyLogoImage.Source != null
                    ? Visibility.Visible : Visibility.Collapsed;

        internal static BitmapSource? TryLoadLogo(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 160;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        private void CollapseButton_Click(object sender, RoutedEventArgs e) =>
            SetCollapsed(!_collapsed);

        // تسجيل الخروج تحت خالص في القائمة الجانبية: يمر
        // بمسار الإجراء المركزي نفسه (تأكيد وحارس تغييرات
        // وحفظ كامل قبل الخروج) لا بمنطق موازٍ.
        private void LogoutButton_Click(object sender, RoutedEventArgs e) =>
            RouteRequested?.Invoke(ShellRoutes.Logout);

        private void BuildGroups()
        {
            GroupsPanel.Children.Clear();
            _routeButtons.Clear();
            _groupPanels.Clear();
            _groupHeaders.Clear();

            UserRole? role = PermissionService.CurrentRole;
            foreach (ShellRouteGroup group in ShellRouteRegistry.Groups)
            {
                var routes = new List<ShellRoute>();
                foreach (ShellRoute route in
                         ShellRouteRegistry.SidebarRoutes(group.Key))
                {
                    if (ShellRouteRegistry.CanAccess(role, route))
                        routes.Add(route);
                }
                if (routes.Count == 0)
                    continue;

                // الرئيسية وجهة واحدة بلا عنوان مجموعة، كما في الصورة
                if (group.Key == ShellGroups.Home)
                {
                    foreach (ShellRoute route in routes)
                        GroupsPanel.Children.Add(MakeRouteButton(route, indent: false));
                    continue;
                }

                Button header = MakeGroupHeader(group);
                GroupsPanel.Children.Add(header);
                _groupHeaders[group.Key] = header;

                var panel = new StackPanel();
                foreach (ShellRoute route in routes)
                    panel.Children.Add(MakeRouteButton(route, indent: true));
                GroupsPanel.Children.Add(panel);
                _groupPanels[group.Key] = panel;
            }
            RefreshVisualState();
        }

        private Button MakeGroupHeader(ShellRouteGroup group)
        {
            var button = new Button
            {
                Style = (Style)FindResource("ShellSidebarGroupStyle"),
                ToolTip = group.Title
            };
            AutomationProperties.SetAutomationId(
                button, "ShellGroup_" + group.Key);
            AutomationProperties.SetName(button, group.Title);
            button.Click += (_, _) =>
            {
                if (_collapsed)
                {
                    SetCollapsed(false);
                    _expandedGroups.Add(group.Key);
                }
                else if (!_expandedGroups.Remove(group.Key))
                {
                    _expandedGroups.Add(group.Key);
                }
                RefreshVisualState();
            };
            button.Tag = group;
            return button;
        }

        private Button MakeRouteButton(ShellRoute route, bool indent)
        {
            var button = new Button
            {
                Style = (Style)FindResource("ShellSidebarItemStyle"),
                ToolTip = route.Title,
                Tag = route
            };
            if (indent && !_collapsed)
                button.Margin = new Thickness(8, 2, 22, 2);
            AutomationProperties.SetAutomationId(
                button, "ShellRoute_" + route.Key);
            // اسم الوصول كتسمية الشريط القائم: أيقونة + عنوان
            AutomationProperties.SetName(button,
                $"{route.Icon} {route.Title}");
            button.Click += (_, _) => RouteRequested?.Invoke(route.Key);
            _routeButtons[route.Key] = button;
            return button;
        }

        private void RefreshVisualState()
        {
            foreach (var (groupKey, panel) in _groupPanels)
            {
                panel.Visibility = _collapsed
                    || _expandedGroups.Contains(groupKey)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }

            foreach (var (groupKey, header) in _groupHeaders)
            {
                var group = (ShellRouteGroup)header.Tag;
                bool expanded = _expandedGroups.Contains(groupKey);
                header.Content = MakeItemContent(
                    group.Icon, group.Title,
                    _collapsed ? null : (expanded ? "⌃" : "⌄"));
                bool hasActive = _activeRouteKey != null
                    && ShellRouteRegistry.Find(_activeRouteKey)?.GroupKey
                        == groupKey;
                header.Background = hasActive && !expanded
                    ? (Brush)FindResource("ShellNavyHoverBrush")
                    : Brushes.Transparent;
            }

            foreach (var (routeKey, button) in _routeButtons)
            {
                var route = (ShellRoute)button.Tag;
                bool active = routeKey == _activeRouteKey;
                button.Content = MakeItemContent(route.Icon, route.Title, null);
                button.Background = active
                    ? (Brush)FindResource("ShellNavyActiveBrush")
                    : Brushes.Transparent;
                button.SetResourceReference(
                    System.Windows.Controls.Control.ForegroundProperty,
                    active ? "UiOnColorBrush" : "ShellSidebarTextBrush");
                button.FontWeight = active
                    ? FontWeights.Bold : FontWeights.Normal;
                button.ToolTip = active
                    ? route.Title + " (الصفحة الحالية)"
                    : route.Title;
            }
        }

        private FrameworkElement MakeItemContent(
            string icon, string title, string? chevron)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(
                new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(
                new ColumnDefinition { Width = GridLength.Auto });

            var iconText = new TextBlock
            {
                Text = icon,
                FontSize = 16,
                Width = 28,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(iconText, 0);
            grid.Children.Add(iconText);

            if (!_collapsed)
            {
                var titleText = new TextBlock
                {
                    Text = title,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(titleText, 1);
                grid.Children.Add(titleText);
            }

            if (chevron != null)
            {
                var chevronText = new TextBlock
                {
                    Text = chevron,
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("ShellSidebarMutedBrush")
                };
                Grid.SetColumn(chevronText, 2);
                grid.Children.Add(chevronText);
            }
            return grid;
        }
    }
}
