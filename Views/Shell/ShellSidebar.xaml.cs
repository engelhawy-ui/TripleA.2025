// ShellSidebar.xaml.cs — بناء الشريط الجانبي من السجل المركزي.
//
// لا وجهات مكتوبة هنا: المجموعات والعناوين والأيقونات
// والصلاحيات كلها من ShellRouteRegistry. وجهة بلا صلاحية
// تُخفى كسلوك الشريط القائم، ومجموعة بلا وجهة مسموحة تختفي
// معها. الحالة النشطة والمجموعة المفتوحة تتبعان الوجهة الحالية.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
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
            TrialBanner.Visibility = collapsed || !AppProfile.IsTrial
                ? Visibility.Collapsed : Visibility.Visible;
            UserPanel.Visibility = collapsed
                ? Visibility.Collapsed : Visibility.Visible;
            CollapseButton.Content = collapsed ? "›" : "‹";
            BuildGroups();
        }

        private void CollapseButton_Click(object sender, RoutedEventArgs e) =>
            SetCollapsed(!_collapsed);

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
