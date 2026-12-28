// ReportsCenterWindow.xaml.cs
// [W5 — Phase 3, plan §C.1 + audit §6.3]
// One entry point («مركز التقارير») listing every report surface in four
// sections: مالي / خزينة / عملاء وموردين / مواقع ومشاريع.
// The hub only requests hosted Shell routes — it changes no computation
// and no print pipeline (audit R2/R5/P-3).
// TreasuryReportsPage keeps its extra roles (deposit entry + history hub,
// audit R1) and stays reachable from TreasuryPage exactly as before.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.Reports;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.SiteManagement;

namespace SimpleAccountingAppNew.Views
{
    public partial class ReportsCenterWindowContent : ReportsAdminContentBase
    {
        // خطة 4 مهمة 37: لقطة محرك المقاييس الموحد كما قيّمها
        // مسار الرئيسية نفسه (HomeDashboardService) — الشاشتان
        // تعرضان الرقم والتعريف ذاتهما، والطباعة من اللقطة نفسها.
        private MetricSnapshot? _metrics;
        private MetricRegistry? _metricRegistry;
        private CancellationTokenSource? _metricsCts;

        // تبويبات الأسطح المستضافة داخل المركز (مهمة 37):
        // محتوى كل سطح يُبنى كسولًا عند أول اختيار ويبقى
        // حيًا ما بقي المركز، ويُنظَّف مرة عند إغلاقه.
        private readonly Dictionary<string, ShellHostedContent>
            _hostedTabs = new(StringComparer.Ordinal);
        private string? _selectedTabKey;

        // معاملات الرابط العميق القادمة مع المركز (مورد/
        // مشروع بعينه لسطح تبويبي) تُمرَّر لمحتوى التبويب
        // عند بنائه وتحديثه فلا تضيع بتحويل السطح لتبويب.
        private NavigationParameters _deepLinkParameters =
            NavigationParameters.Empty;
        private void HomeButton_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            NavigateToRoute(ShellRoutes.Home);
        }

        private void ExitButton_Click(object sender, System.Windows.RoutedEventArgs e) =>
            SimpleAccountingAppNew.Views.ReportNavigation.ExitApp();

        public ReportsCenterWindowContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton);
            SetUnsavedChangesTitle("مركز التقارير");
            GuardWindowPermissionOnLoad(AppPermission.ViewReports);
            BuildReportTabs();
            _ = LoadMetricsAsync();
        }

        // ظهور الأقسام الحساسة يُعاد حسابه عند كل تفعيل: تبديل
        // الدور أو المستخدم لا يترك قسم تدقيق/سيولة ظاهرًا لمن
        // فقد صلاحيته، ولا يخفيه عمن اكتسبها.
        public override void RefreshOnActivate()
        {
            BuildReportTabs();
            _ = LoadMetricsAsync();
        }

        /// <summary>
        /// رابط عميق لتبويب سطح (مهمة 37): reportTab يختار
        /// التبويب إن كان ظاهرًا لدور المستخدم ومديوله،
        /// وبقية المعاملات تصل محتوى التبويب نفسه. تبويب
        /// غير ظاهر لا يُفتح ولا يُستضاف — يبقى المركز على
        /// مؤشراته، والرفض بصلاحية السطح سبق في الـShell.
        /// </summary>
        public override void ApplyShellParameters(
            NavigationParameters parameters)
        {
            _deepLinkParameters = parameters;
            string? tabKey = parameters.GetString(
                ShellParameterKeys.ReportTab);
            if (string.IsNullOrWhiteSpace(tabKey))
                return;
            _selectedTabKey = tabKey;
            BuildReportTabs();
            var item = ReportTabs.Items.Cast<TabItem>()
                .FirstOrDefault(i => i.Tag is ReportTabDefinition t
                    && t.Key == tabKey);
            if (item != null)
                ReportTabs.SelectedItem = item;
            else if (tabKey == ReportSurfaceCatalog.MetricsTabKey)
                ReportTabs.SelectedIndex = 0;
        }

        private async Task LoadMetricsAsync()
        {
            _metricsCts?.Cancel();
            var cts = new CancellationTokenSource();
            _metricsCts = cts;
            try
            {
                var role = PermissionService.CurrentRole;
                var home = await HomeDashboardService.LoadAsync(
                    role, DateTime.Today, cts.Token);
                if (cts.IsCancellationRequested || home.Metrics is null)
                    return;
                _metrics = home.Metrics;
                _metricRegistry = HomeMetricWiring.CreateRegistry();
                ApplyMetrics(_metrics, _metricRegistry);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                RotatingLogService.WriteInfo("ReportsMetrics", ex.Message);
                MetricsStatusText.Text =
                    "تعذر تحميل مؤشرات اليوم. تقاريرك الأخرى كما هي — "
                    + "جرّب إعادة فتح مركز التقارير.";
            }
        }

        private void ApplyMetrics(MetricSnapshot snapshot,
            MetricRegistry registry)
        {
            MetricsPanel.Children.Clear();
            int ready = 0;
            foreach (var definition in registry.All)
            {
                var value = snapshot.Get(definition.Key);
                if (value.State == MetricState.Ready) ready++;
                string valueText = value.State == MetricState.Ready
                    && value.Value is not null
                    ? definition.Kind == MetricKind.Percent
                        ? (value.Value.Value * 100m).ToString("0.0",
                            CultureInfo.InvariantCulture) + "%"
                        : value.Value.Value.ToString("N0",
                            CultureInfo.InvariantCulture)
                          + (definition.Kind == MetricKind.Money
                              ? " ج.م" : string.Empty)
                    : "—";
                string support = value.State == MetricState.Error
                    ? value.ErrorText ?? "تعذر حساب المقياس."
                    : value.SupportText;
                var texts = new StackPanel();
                texts.Children.Add(new TextBlock
                {
                    Text = definition.Title, FontSize = 12,
                    Foreground = ThemeService.Brush(
                        "UiTextSecondaryBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
                texts.Children.Add(new TextBlock
                {
                    Text = valueText, FontSize = 17,
                    FontWeight = FontWeights.Bold,
                    Foreground = ThemeService.Brush(
                        "UiPrimaryTextBrush")
                });
                texts.Children.Add(new TextBlock
                {
                    Text = support, FontSize = 11,
                    Foreground = ThemeService.Brush(
                        "UiTextSecondaryBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
                MetricsPanel.Children.Add(new Border
                {
                    Width = 230, Margin = new Thickness(0, 0, 10, 10),
                    Padding = new Thickness(12, 8, 12, 8),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    BorderBrush = ThemeService.Brush("UiBorderBrush"),
                    Background = ThemeService.Brush("UiSurfaceBrush"),
                    ToolTip = "الصيغة: " + definition.Formula
                        + "\nالمصدر: " + definition.Source
                        + "\nإصدار التعريف: " + definition.Version,
                    Child = texts
                });
            }
            MetricsStatusText.Text =
                $"نفس أرقام الرئيسية وتعريفاتها من محرك واحد — "
                + $"{ready} من {registry.All.Count} مؤشرًا جاهزًا، "
                + "والمقفول بصلاحية يظهر «—» بسبب صريح. "
                + "مرّر فوق أي مؤشر لصيغته ومصدره. "
                // مهمة 40: مصدر أسس الشركة وحسم يتائمها ظاهر
                + HomeMetricWiring
                    .CurrentFoundationResolution().NoteAr;
        }

        private void PrintMetrics_Click(object sender, RoutedEventArgs e)
        {
            if (_metrics is null || _metricRegistry is null)
            {
                MetricsStatusText.Text =
                    "المؤشرات لم تُحمَّل بعد — انتظر لحظة ثم جرّب الطباعة.";
                return;
            }
            try
            {
                var document = MetricSurfaces.ToReportDocument(
                    _metrics, _metricRegistry,
                    HomeMetricWiring.CurrentFoundation(),
                    "مؤشرات اليوم", "مؤشرات_اليوم", DateTime.Now);
                ReportPrintHelper.ShowPrintWindow(document, HostWindow);
            }
            catch (Exception ex)
            {
                RotatingLogService.WriteInfo("ReportsMetricsPrint",
                    ex.Message);
                MetricsStatusText.Text =
                    "تعذرت طباعة المؤشرات. بياناتك لم تتغير — جرّب مرة أخرى.";
            }
        }

        /// <summary>
        /// بناء تبويبات الأسطح من كتالوج المحرك: ما يراه
        /// الدور في مكتب الـShell الحالي وحده (صلاحية
        /// مسار + مديول مفعّل)، فالتدقيق للمسؤول/المدير
        /// والسيولة بصلاحيتيها كما كانا، وتبويب معطّل
        /// المديول لا يظهر ولا يُستضاف. يُعاد البناء عند
        /// كل تفعيل حتى لا يبقى تبويب لمن فقد صلاحيته.
        /// </summary>
        private void BuildReportTabs()
        {
            var role = CurrentUser.LoggedInUser?.Role;
            var visible = ReportSurfaceCatalog.VisibleFor(
                role, ModuleShellGate.CurrentOfficeId);
            var visibleKeys = new HashSet<string>(
                visible.Select(t => t.Key), StringComparer.Ordinal);

            // سطح لم يعد مرئيًا: تنظيف محتواه وإخراجه
            foreach (var key in _hostedTabs.Keys
                         .Where(k => !visibleKeys.Contains(k))
                         .ToArray())
            {
                _hostedTabs[key].Cleanup();
                _hostedTabs.Remove(key);
            }
            while (ReportTabs.Items.Count > 1)
                ReportTabs.Items.RemoveAt(1);

            foreach (var tab in visible.Where(
                         t => t.Key != ReportSurfaceCatalog.MetricsTabKey))
            {
                var item = new TabItem
                {
                    Header = tab.Title,
                    Tag = tab,
                    ToolTip = tab.Definition + "\nالمصدر: " + tab.Source
                };
                System.Windows.Automation.AutomationProperties
                    .SetAutomationId(item,
                        "ReportsCenterWindow.Tab." + tab.Key);
                if (_hostedTabs.TryGetValue(tab.Key, out var hosted))
                    item.Content = hosted.Element;
                ReportTabs.Items.Add(item);
            }
            TabsDefinitionText.Text =
                "كل سطح تقرير تبويب هنا بتعريفه الموثق ومصدره "
                + "(مرّر فوق التبويب) ومقاييسه من المحرك نفسه؛ "
                + $"الظاهر لدورك الآن {visible.Count} تبويبًا.";
            var restore = ReportTabs.Items.Cast<TabItem>()
                .FirstOrDefault(i => i.Tag is ReportTabDefinition t
                    && t.Key == _selectedTabKey);
            ReportTabs.SelectedItem = restore ?? ReportTabs.Items[0];
        }

        private void ReportTabs_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, ReportTabs))
                return;
            if (ReportTabs.SelectedItem is not TabItem item
                || item.Tag is not ReportTabDefinition tab)
            {
                _selectedTabKey = ReportSurfaceCatalog.MetricsTabKey;
                return;
            }
            _selectedTabKey = tab.Key;
            if (!_hostedTabs.TryGetValue(tab.Key, out var hosted))
            {
                var route = ShellRouteRegistry.Find(tab.RouteKey);
                if (route is null)
                    return;
                hosted = ShellRouteFactory.CreateHostedContent(
                    route, _deepLinkParameters);
                WireHostedTabEvents(hosted);
                _hostedTabs[tab.Key] = hosted;
                item.Content = hosted.Element;
            }
            _ = hosted.RefreshAsync(_deepLinkParameters);
        }

        /// <summary>
        /// طلبات تنقّل السطح المستضاف تصعد لطلب المركز
        /// نفسه فيعالجها Shell كما لو كان السطح وجهته —
        /// بعقود مكتوبة النوع كما يربطها هيكل الـShell.
        /// </summary>
        private void WireHostedTabEvents(ShellHostedContent hosted)
        {
            switch (hosted.Element)
            {
                case ReportsAdminContentBase reports:
                    reports.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    reports.CloseRequested += (_, _) =>
                        ReportTabs.SelectedIndex = 0;
                    break;
                case SupplierPaymentsContent payments:
                    payments.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    break;
                case SupplierAccountStatementContent statement:
                    statement.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    break;
                case TreasuryHistoryContent history:
                    history.RouteRequested += (_, request) =>
                        RaiseRouteRequested(request);
                    break;
                case SiteReportsContent siteReports:
                    siteReports.RouteRequested += (_, args) =>
                    {
                        args.Handled = true;
                        RaiseRouteRequested(
                            new HomeRouteRequest(args.RouteKey));
                    };
                    break;
            }
        }

        // حارس مغادرة المركز يشمل السطح المستضاف الظاهر:
        // تغييراته غير المحفوظة لا تضيع بتبديل وجهة.
        public override bool HasUnsavedChanges =>
            base.HasUnsavedChanges
            || _hostedTabs.Values.Any(h => h.HasUnsavedChanges);

        public override string UnsavedChangesTitle =>
            _hostedTabs.Values.FirstOrDefault(
                h => h.HasUnsavedChanges)?.UnsavedTitle
            ?? base.UnsavedChangesTitle;

        public override async Task<bool> SaveUnsavedChangesAsync()
        {
            foreach (var hosted in _hostedTabs.Values
                         .Where(h => h.HasUnsavedChanges))
            {
                if (hosted.DirtySource is null
                    || !await hosted.DirtySource
                        .SaveUnsavedChangesAsync())
                    return false;
            }
            return await base.SaveUnsavedChangesAsync();
        }

        public override void DiscardUnsavedChanges()
        {
            foreach (var hosted in _hostedTabs.Values)
                hosted.DirtySource?.DiscardUnsavedChanges();
            base.DiscardUnsavedChanges();
        }

        public override void OnHostClosing()
        {
            foreach (var hosted in _hostedTabs.Values)
                hosted.Cleanup();
            _hostedTabs.Clear();
            base.OnHostClosing();
        }
    }
}
