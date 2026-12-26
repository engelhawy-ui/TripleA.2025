using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// جسم الرئيسية المستضاف داخل Shell (W2) مطابقًا للصورة
    /// المعتمدة: تحية بالمستخدم والدور الحقيقيين وتاريخ اليوم،
    /// شريط 4 مؤشرات، «يحتاج انتباهك اليوم» بحد أقصى 3 بنود
    /// قابلة للتنفيذ، و4 إجراءات مثبتة قابلة للتعديل.
    ///
    /// عقد الدمج مع W1 (دقيق، بلا لمس ملفاته من هنا):
    ///  - هذا المحتوى يحل محل استخراج HomePage في
    ///    ShellRouteFactory لوجهة home (لا تُستخرج الرئيسية
    ///    الكلاسيكية داخل Shell).
    ///  - كل نقر يرفع <see cref="RouteRequested"/> بمفتاح وجهة
    ///    قانوني من سجل W1 (HomeRouteKeys موحّدة معه) ومعاملات
    ///    ربط عميق؛ الهيكل يترجمه إلى
    ///    ShellWindow.NavigateRouteAsync بالمفتاح والمعاملات
    ///    نفسها، بما فيها intent=add/add-payment وcontractId.
    ///  - <see cref="NotificationBadgeChanged"/> يغذي شارة جرس
    ///    الترويسة (تنبيهات حية قابلة للتنفيذ + مخزّن غير مقروء
    ///    ظاهر) بدل عدّ الإشعارات المخزّنة وحدها.
    ///  - الهيكل ينادي <see cref="RefreshAsync"/> عند تفعيل
    ///    وجهة home؛ الظهور نفسه يحدّث إن مرّت دقيقة على آخر
    ///    تحميل ناجح، فلا تحميل ثقيل متكرر بلا سبب.
    /// </summary>
    public partial class HomeContentControl : UserControl
    {
        private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(1);

        private readonly HomePinnedActionsStore _pinnedStore = new();
        private CancellationTokenSource? _loadCts;
        private DateTime _lastLoadedAt = DateTime.MinValue;
        private bool _loadedOnce;

        public event EventHandler<HomeRouteRequest>? RouteRequested;
        public event EventHandler<int>? NotificationBadgeChanged;

        public HomeContentControl()
        {
            InitializeComponent();
            Loaded += async (_, _) => await RefreshAsync(force: true);
            IsVisibleChanged += async (_, e) =>
            {
                if (e.NewValue is true && _loadedOnce)
                    await RefreshAsync();
            };
            Unloaded += (_, _) => _loadCts?.Cancel();
        }

        /// <summary>تحديث عند التفعيل؛ بلا إعادة تحميل ثقيلة إن كانت اللقطة حديثة.</summary>
        public async Task RefreshAsync(bool force = false)
        {
            if (!force && _loadedOnce
                && DateTime.Now - _lastLoadedAt < StaleAfter)
                return;

            _loadCts?.Cancel();
            var cts = new CancellationTokenSource();
            _loadCts = cts;
            LoadingText.Visibility = Visibility.Visible;
            ErrorBorder.Visibility = Visibility.Collapsed;
            ApplyGreeting();
            try
            {
                var role = PermissionService.CurrentRole;
                string? username = CurrentUser.LoggedInUser?.Username;
                var snapshotTask = HomeDashboardService.LoadAsync(
                    role, DateTime.Today, cts.Token);
                var pinnedTask = Task.Run(
                    () => HomeActionCatalog.ResolvePinned(
                        _pinnedStore.LoadKeys(username), role), cts.Token);
                var snapshot = await snapshotTask;
                var pinned = await pinnedTask;
                if (cts.IsCancellationRequested)
                    return;
                ApplySnapshot(snapshot);
                ApplyPinned(pinned);
                _lastLoadedAt = DateTime.Now;
                _loadedOnce = true;
                NotificationBadgeChanged?.Invoke(
                    this, snapshot.NotificationBadgeCount);
            }
            catch (OperationCanceledException)
            {
                // إلغاء بسبب مغادرة/تحديث أحدث — لا رسالة للمستخدم.
            }
            catch (Exception ex)
            {
                RotatingLogService.WriteInfo("HomeDashboard", ex.Message);
                ErrorText.Text =
                    "تعذر تحميل ملخص اليوم. بياناتك لم تتغير — جرّب إعادة المحاولة، "
                    + "وإن تكرر الأمر أبلغ المسؤول.";
                ErrorBorder.Visibility = Visibility.Visible;
            }
            finally
            {
                if (!cts.IsCancellationRequested)
                    LoadingText.Visibility = Visibility.Collapsed;
            }
        }

        private void ApplyGreeting()
        {
            var user = CurrentUser.LoggedInUser;
            string name = string.IsNullOrWhiteSpace(user?.Username)
                ? "بك" : user!.Username;
            string role = PermissionService.RoleDisplayName(user?.Role);
            GreetingText.Text = user == null
                ? "مرحباً بعودتك"
                : $"مرحباً بعودتك، {name} ({role})";
            DateText.Text = "📅 " + ArabicDate.FormatLongWithTime(DateTime.Today)[..^9];
        }

        private void ApplySnapshot(HomeDashboardSnapshot snapshot)
        {
            KpiGrid.Children.Clear();
            foreach (var kpi in snapshot.Kpis)
                KpiGrid.Children.Add(BuildKpiButton(kpi));

            AttentionCountText.Text = snapshot.AttentionTotal.ToString();
            AttentionCountBadge.Visibility = snapshot.AttentionTotal > 0
                ? Visibility.Visible : Visibility.Collapsed;
            AttentionList.Items.Clear();
            foreach (var item in snapshot.AttentionVisible)
                AttentionList.Items.Add(BuildAttentionRow(item));
            AttentionEmptyText.Visibility = snapshot.AttentionTotal == 0
                ? Visibility.Visible : Visibility.Collapsed;
            ViewAllAttentionButton.Visibility = snapshot.AttentionTotal > 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private Button BuildKpiButton(HomeKpi kpi)
        {
            var (glyph, color) = kpi.Key switch
            {
                "treasury" => ("👛", "#0B5ED7"),
                "receivables" => ("👥", "#0E9F8A"),
                "due-payments" => ("🗓️", "#2B4BD8"),
                _ => ("📋", "#7B2CBF")
            };
            var icon = new Border
            {
                Width = 52, Height = 52, CornerRadius = new CornerRadius(26),
                Background = new SolidColorBrush(
                    (Color)ColorConverter.ConvertFromString(color)),
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = glyph, FontSize = 22,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock
            {
                Text = kpi.Title, FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5B, 0x6B, 0x7A))
            });
            texts.Children.Add(new TextBlock
            {
                Text = kpi.ValueText, FontSize = 23, FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x2A, 0x5B)),
                Margin = new Thickness(0, 3, 0, 0)
            });
            texts.Children.Add(new TextBlock
            {
                Text = kpi.SupportText, FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5B, 0x6B, 0x7A)),
                Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(icon, 0);
            Grid.SetColumn(texts, 1);
            grid.Children.Add(icon);
            grid.Children.Add(texts);

            var button = new Button
            {
                Style = (Style)FindResource("KpiButton"),
                Content = grid,
                Tag = kpi,
                IsEnabled = kpi.State == HomeKpiState.Ready,
                ToolTip = kpi.State == HomeKpiState.Locked
                    ? kpi.SupportText
                    : $"{kpi.Title}: {kpi.ValueText} — {kpi.SupportText}"
            };
            AutomationProperties.SetAutomationId(button, "HomeKpi_" + kpi.Key);
            AutomationProperties.SetName(button, kpi.Title);
            button.Click += (_, _) => RaiseRoute(new HomeRouteRequest(kpi.RouteKey));
            return button;
        }

        private Border BuildAttentionRow(HomeAttentionItem item)
        {
            var icon = new Border
            {
                Width = 42, Height = 42, CornerRadius = new CornerRadius(21),
                Background = new SolidColorBrush(Color.FromRgb(0xFD, 0xF0, 0xD5)),
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "⚠️", FontSize = 17,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock
            {
                Text = item.Title, FontSize = 14.5, FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x2A, 0x5B)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            texts.Children.Add(new TextBlock
            {
                Text = item.Detail, FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x5B, 0x6B, 0x7A)),
                Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
            var action = new Button
            {
                Style = (Style)FindResource("AttentionActionButton"),
                Content = item.ActionLabel,
                Tag = item
            };
            AutomationProperties.SetName(action, item.ActionLabel + ": " + item.Title);
            action.Click += (_, _) => RaiseRoute(item.Route);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(icon, 0);
            Grid.SetColumn(texts, 1);
            Grid.SetColumn(action, 2);
            grid.Children.Add(icon);
            grid.Children.Add(texts);
            grid.Children.Add(action);
            return new Border
            {
                Padding = new Thickness(18, 12, 18, 12),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE6, 0xED, 0xF5)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = grid
            };
        }

        private void ApplyPinned(IReadOnlyList<HomeAction> pinned)
        {
            PinnedGrid.Children.Clear();
            foreach (var action in pinned)
            {
                var content = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                content.Children.Add(new Border
                {
                    Width = 54, Height = 54, CornerRadius = new CornerRadius(27),
                    Background = new SolidColorBrush(Color.FromRgb(0xE3, 0xED, 0xFB)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = action.Glyph, FontSize = 23,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
                content.Children.Add(new TextBlock
                {
                    Text = action.Title, FontSize = 14.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x0B, 0x2A, 0x5B)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 10, 0, 0)
                });
                var button = new Button
                {
                    Style = (Style)FindResource("PinnedCardButton"),
                    Content = content,
                    Tag = action
                };
                AutomationProperties.SetAutomationId(button, "HomePinned_" + action.Key);
                AutomationProperties.SetName(button, action.Title);
                button.Click += (_, _) => RaiseRoute(action.ToRouteRequest());
                PinnedGrid.Children.Add(button);
            }
            PinnedEmptyText.Visibility = pinned.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RaiseRoute(HomeRouteRequest request) =>
            RouteRequested?.Invoke(this, request);

        private async void RetryButton_Click(object sender, RoutedEventArgs e) =>
            await RefreshAsync(force: true);

        private void ViewAllAttentionButton_Click(object sender, RoutedEventArgs e) =>
            RaiseRoute(new HomeRouteRequest(HomeRouteKeys.Notifications));

        // ===== تعديل التثبيت =====

        private void EditPinnedButton_Click(object sender, RoutedEventArgs e)
        {
            var role = PermissionService.CurrentRole;
            string? username = CurrentUser.LoggedInUser?.Username;
            var current = HomeActionCatalog.ResolvePinned(
                _pinnedStore.LoadKeys(username), role)
                .Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
            PinnedEditChoices.Children.Clear();
            foreach (var action in HomeActionCatalog.All
                         .Where(a => PermissionService.Can(role, a.Permission)))
            {
                var check = new CheckBox
                {
                    Content = action.Title,
                    Tag = action.Key,
                    IsChecked = current.Contains(action.Key),
                    Margin = new Thickness(0, 0, 18, 8),
                    FontSize = 13.5
                };
                check.Checked += PinnedChoice_Changed;
                PinnedEditChoices.Children.Add(check);
            }
            PinnedEditPanel.Visibility = Visibility.Visible;
        }

        private void PinnedChoice_Changed(object sender, RoutedEventArgs e)
        {
            // حد أقصى 4 ظاهرة كما في الصورة: الخامس لا يُقبل صامتًا.
            var checkedBoxes = PinnedEditChoices.Children
                .OfType<CheckBox>().Where(c => c.IsChecked == true).ToList();
            if (checkedBoxes.Count > HomeActionCatalog.PinnedVisibleMax
                && sender is CheckBox box)
            {
                box.IsChecked = false;
                MessageBox.Show(
                    "الإجراءات المثبتة الظاهرة 4 كحد أقصى — ألغِ واحدًا أولًا.",
                    "تعديل التثبيت", MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private async void SavePinnedButton_Click(object sender, RoutedEventArgs e)
        {
            var keys = PinnedEditChoices.Children.OfType<CheckBox>()
                .Where(c => c.IsChecked == true)
                .Select(c => (string)c.Tag)
                .ToList();
            string? username = CurrentUser.LoggedInUser?.Username;
            var role = PermissionService.CurrentRole;
            try
            {
                await Task.Run(() => _pinnedStore.SaveKeys(username, keys));
                ApplyPinned(HomeActionCatalog.ResolvePinned(keys, role));
                PinnedEditPanel.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                RotatingLogService.WriteInfo("HomePinnedSave", ex.Message);
                MessageBox.Show(
                    "تعذر حفظ التثبيت على هذا الجهاز. جرّب مرة أخرى.",
                    "تعديل التثبيت", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void CancelPinnedButton_Click(object sender, RoutedEventArgs e) =>
            PinnedEditPanel.Visibility = Visibility.Collapsed;
    }
}
