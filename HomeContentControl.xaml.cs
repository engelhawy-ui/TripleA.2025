using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    /// <summary>
    /// جسم الرئيسية المستضاف داخل Shell (W2) مطابقًا للصورة
    /// المعتمدة: تحية بالمستخدم والدور الحقيقيين وتاريخ اليوم،
    /// شريط 4 مؤشرات، «يحتاج انتباهك اليوم» بحد أقصى 3 بنود
    /// قابلة للتنفيذ، و4 إجراءات مثبتة قابلة للتعديل، وجدول
    /// «مشروعات وتراخيص قيد التنفيذ» آخر بلوك (4 صفوف كحد
    /// أقصى + عرض الكل)، مضغوط ليبقى الكل بلا سكرول عند
    /// 1429×804 في الحالة الممتلئة.
    ///
    /// عقد الدمج مع W1 (دقيق، بلا لمس ملفاته من هنا):
    ///  - هذا هو محتوى وجهة home الذي يبنيه
    ///    ShellRouteFactory داخل Shell.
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
                    () => HomeRouteAccess.FilterPinned(
                        HomeActionCatalog.ResolvePinned(
                            _pinnedStore.LoadKeys(username), role),
                        role), cts.Token);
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
            // خطة 4 مهمة 38: أنشطة اليوم (نواة + تدقيق مدموجة)
            // في سطر الملخص نفسه بلا كسر ميزانية الارتفاع؛
            // أحدث الأسطر في التلميح، والعدد الكلي ظاهر.
            // نواة اليوم الواحدة (مهام/إشعارات/أنشطة) في
            // سطر الملخص نفسه بلا كسر ميزانية الارتفاع؛
            // أحدث البنود مرتبة في التلميح.
            int kernelTasks = snapshot.KernelToday.Count(k =>
                k.Kind == SimpleAccountingAppNew.Services.Plan4
                    .Activities.RecordKernelKind.Task);
            int kernelNotifications = snapshot.KernelToday.Count(k =>
                k.Kind == SimpleAccountingAppNew.Services.Plan4
                    .Activities.RecordKernelKind.Notification);
            var summaryParts = new List<string>();
            if (kernelTasks > 0)
                summaryParts.Add($"مهام مستحقة: {kernelTasks}");
            if (kernelNotifications > 0)
                summaryParts.Add($"إشعارات مفتوحة: {kernelNotifications}");
            if (snapshot.ActivitiesTodayTotal > 0)
                summaryParts.Add(
                    $"أنشطة اليوم: {snapshot.ActivitiesTodayTotal}");
            TodaySummaryText.Text = summaryParts.Count == 0
                ? "إليك ملخص اليوم في المكتب."
                : "إليك ملخص اليوم في المكتب. "
                    + string.Join("، ", summaryParts) + ".";
            TodaySummaryText.ToolTip = snapshot.KernelToday.Count == 0
                ? null
                : string.Join("\n", snapshot.KernelToday
                    .Take(8)
                    .Select(k => k.KindText + ": " + k.Title));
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

            var table = snapshot.WorkTable;
            WorkList.Items.Clear();
            foreach (var row in table.Rows)
                WorkList.Items.Add(BuildWorkRow(row));
            WorkEmptyText.Text = table.EmptyText ?? string.Empty;
            WorkEmptyText.Visibility = table.EmptyText != null
                ? Visibility.Visible : Visibility.Collapsed;
            WorkViewAllPanel.Children.Clear();
            foreach (var viewAll in table.ViewAll)
            {
                var button = new Button
                {
                    Content = viewAll.Label,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = ThemeService.Brush("UiPrimaryTextBrush"),
                    FontSize = 13.5,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Margin = new Thickness(14, 0, 0, 0),
                    Tag = viewAll
                };
                AutomationProperties.SetName(button,
                    viewAll.Label.Replace(" ‹", string.Empty)
                    + ": مشروعات وتراخيص قيد التنفيذ");
                button.Click += (_, _) => RaiseRoute(viewAll.Route);
                WorkViewAllPanel.Children.Add(button);
            }
        }

        /// <summary>
        /// صف جدول قابل للنقر كاملًا (زر بلوحة المفاتيح أيضًا):
        /// يطلق RouteRequested بمسار عميق ومعرف العنصر نفسه.
        /// </summary>
        private Button BuildWorkRow(HomeWorkRow row)
        {
            TextBlock Cell(string text, bool bold = false) => new()
            {
                Text = text,
                FontSize = 13,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = ThemeService.Brush(bold
                    ? "UiTextBrush" : "UiTextSecondaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };

            var titlePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            titlePanel.Children.Add(new Border
            {
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiInfoSoftBrush"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 1, 7, 1),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = row.Kind == HomeWorkKind.SiteProject
                        ? "مشروع" : "ترخيص",
                    FontSize = 10.5,
                    Foreground = ThemeService.Brush("UiPrimaryTextBrush")
                }
            });
            titlePanel.Children.Add(Cell(row.Title, bold: true));

            var progressPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (row.ProgressPercentage.HasValue)
            {
                progressPanel.Children.Add(new ProgressBar
                {
                    Minimum = 0, Maximum = 100,
                    Value = (double)row.ProgressPercentage.Value,
                    Width = 58, Height = 7,
                    Foreground = ThemeService.Brush("UiPrimaryBrush"),
                    Background = ThemeService.Brush("UiMutedBackgroundBrush"),
                    BorderThickness = new Thickness(0),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            progressPanel.Children.Add(Cell(row.ProgressText));

            var grid = new Grid { Margin = new Thickness(16, 0, 16, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(2.3, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1.4, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1.4, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(110) });
            Grid.SetColumn(titlePanel, 0);
            var client = Cell(row.ClientName);
            Grid.SetColumn(client, 1);
            var stage = Cell(row.StageOrStatus);
            Grid.SetColumn(stage, 2);
            Grid.SetColumn(progressPanel, 3);
            grid.Children.Add(titlePanel);
            grid.Children.Add(client);
            grid.Children.Add(stage);
            grid.Children.Add(progressPanel);

            var button = new Button
            {
                Style = (Style)FindResource("KpiButton"),
                Content = grid,
                Tag = row,
                Padding = new Thickness(0, 4, 0, 4),
                Height = HomeLayoutBudget.WorkRowHeight,
                ToolTip = $"{row.Title} — {row.ClientName} — "
                    + $"{row.StageOrStatus} — التقدم {row.ProgressText}"
            };
            AutomationProperties.SetAutomationId(button,
                "HomeWork_" + row.Kind + "_" + row.Id);
            AutomationProperties.SetName(button,
                "فتح " + row.Title + " للعميل " + row.ClientName);
            button.Click += (_, _) => RaiseRoute(row.Route);
            return button;
        }

        private Button BuildKpiButton(HomeKpi kpi)
        {
            var (glyph, colorToken) = kpi.Key switch
            {
                "treasury" => ("👛", "UiPrimaryBrush"),
                "receivables" => ("👥", "UiTealBrush"),
                "due-payments" => ("🗓️", "UiHeaderBrush"),
                _ => ("📋", "UiPurpleBrush")
            };
            var icon = new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(19),
                Background = ThemeService.Brush(colorToken),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = glyph, FontSize = 17,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock
            {
                Text = kpi.Title, FontSize = 12.5,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush")
            });
            texts.Children.Add(new TextBlock
            {
                Text = kpi.ValueText, FontSize = 20, FontWeight = FontWeights.Bold,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryTextBrush"),
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            texts.Children.Add(new TextBlock
            {
                // سطر واحد دائمًا: الالتفاف كان يكسر ميزانية
                // الارتفاع؛ النص الكامل في تلميح الزر.
                Text = kpi.SupportText, FontSize = 11.5,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush"),
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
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
                Height = HomeLayoutBudget.KpiCellHeight,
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
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningSoftBrush"),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "⚠️", FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock
            {
                Text = item.Title, FontSize = 14, FontWeight = FontWeights.SemiBold,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryTextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            texts.Children.Add(new TextBlock
            {
                // سطر واحد + تلميح كامل (ميزانية الارتفاع).
                Text = item.Detail, FontSize = 12,
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush"),
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = item.Title + " — " + item.Detail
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
                Height = HomeLayoutBudget.AttentionRowHeight,
                Padding = new Thickness(16, 5, 16, 5),
                BorderBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiBorderBrush"),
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
                    Width = 34, Height = 34, CornerRadius = new CornerRadius(17),
                    Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiInfoSoftBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = action.Glyph, FontSize = 16,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
                content.Children.Add(new TextBlock
                {
                    Text = action.Title, FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryTextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                var button = new Button
                {
                    Style = (Style)FindResource("PinnedCardButton"),
                    Content = content,
                    Tag = action,
                    Height = HomeLayoutBudget.PinnedCardHeight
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
            var current = HomeRouteAccess.FilterPinned(
                    HomeActionCatalog.ResolvePinned(
                        _pinnedStore.LoadKeys(username), role), role)
                .Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
            PinnedEditChoices.Children.Clear();
            foreach (var action in HomeRouteAccess.FilterPinned(
                         HomeActionCatalog.All, role))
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
                AppDialogs.Show(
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
                ApplyPinned(HomeRouteAccess.FilterPinned(
                    HomeActionCatalog.ResolvePinned(keys, role), role));
                PinnedEditPanel.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                RotatingLogService.WriteInfo("HomePinnedSave", ex.Message);
                AppDialogs.Show(
                    "تعذر حفظ التثبيت على هذا الجهاز. جرّب مرة أخرى.",
                    "تعديل التثبيت", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void CancelPinnedButton_Click(object sender, RoutedEventArgs e) =>
            PinnedEditPanel.Visibility = Visibility.Collapsed;
    }
}
