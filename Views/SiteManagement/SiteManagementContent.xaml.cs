using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class SiteManagementContent : UserControl,
        IShellPageLifecycle, IUnsavedChangesSource
    {
        private readonly AppDbContext _context;
        private readonly SiteProjectService _projectService;
        private List<SiteProject> _allProjects = new List<SiteProject>();
        private DispatcherTimer _dateTimeTimer;
        private bool _filtersLoaded;
        private bool _delayedOnly;
        // تغييرات فلاتر برمجية (بطاقات ملخص/تحميل/تصفير الكل)
        // لا تُعامل كتغيير يدوي يلغي فلتر المتأخرة
        private bool _suppressFilterEvents;
        // جيل الفلترة: كل طلب جديد يبطل نتائج الطلبات الأقدم،
        // وبوابة واحدة تسلسل كل عمل على DbContext فلا عمليات
        // متزامنة عليه ولا نتيجة قديمة تكتب فوق الأحدث
        private int _filterGeneration;
        private readonly SemaphoreSlim _contextGate = new SemaphoreSlim(1, 1);
        // مغادرة الصفحة أثناء تحميل/فلترة: النتيجة تُهمَل ولا
        // تلمس واجهة مغلقة ولا تطارد المستخدم برسالة خطأ
        private bool _closed;
        // نقر صريح فقط: رفع زر عابر من نقر التنقل الذي فتح
        // الصفحة لا يفتح مشروعًا ولا يغيّر فلترًا؛ يلزم بدء
        // الضغط على البطاقة نفسها ثم رفعه عليها
        private int? _pressedProjectId;
        private long _pressedProjectAtTicks;
        private string? _pressedSummaryTag;
        private long _pressedSummaryAtTicks;
        private bool _initialLoadDone;
        private bool _disposed;
        private string? _pendingIntent;
        private bool _leavePrompting;

        /// <summary>
        /// طلب مسار من المحتوى (تفاصيل مشروع/قوالب/تقارير/رئيسية/
        /// خروج): مضيف Shell يعالجه ويضبط Handled، وغيابه يبقي
        /// السلوك الكلاسيكي القائم. العقد في
        /// docs/shell-w4-wire-contract.md.
        /// </summary>
        public event EventHandler<W4RouteRequestedEventArgs>?
            RouteRequested;

        private bool RequestRoute(W4RouteRequestedEventArgs args)
        {
            RouteRequested?.Invoke(this, args);
            return args.Handled;
        }

        /// <summary>هل المحتوى معروض داخل Shell (لا نافذة كلاسيكية)؟</summary>
        public bool IsHostedInShell { get; private set; }

        private Window? HostWindow => Window.GetWindow(this);

        /// <summary>
        /// استضافة Shell: إخفاء كروم التنقل/الفوتر المكرر فقط؛
        /// كل وظائف المواقع والفلاتر والأزرار تبقى كما هي.
        /// في الغلاف الكلاسيكي يبقى الكروم ظاهرًا كما كان.
        /// </summary>
        public void SetHostedInShell(bool hosted)
        {
            IsHostedInShell = hosted;
            var visibility = hosted
                ? Visibility.Collapsed : Visibility.Visible;
            NavigationChrome.Visibility = visibility;
            FooterChrome.Visibility = visibility;
            if (hosted)
                _dateTimeTimer?.Stop();
            else if (IsLoaded)
                _dateTimeTimer?.Start();
        }

        /// <summary>تحديث صريح عند تفعيل المسار — لا تحميل ثقيل تلقائي عند إعادة الاستضافة.</summary>
        public async System.Threading.Tasks.Task RefreshAsync()
        {
            if (_disposed)
                return;
            _initialLoadDone = true;
            await LoadDataAsync();
        }

        /// <summary>لا مسودة بيانات هنا: البحث/الفلاتر حالة عرض فقط.</summary>
        public bool HasUnsavedChanges => false;

        public string UnsavedChangesTitle => "متابعة المواقع";

        public System.Threading.Tasks.Task<bool>
            SaveUnsavedChangesAsync() =>
            System.Threading.Tasks.Task.FromResult(true);

        public void DiscardUnsavedChanges()
        {
        }

        /// <summary>حارس مغادرة يقرأه المضيف دون تسجيل على نافذته.</summary>
        public async System.Threading.Tasks.Task<bool>
            ConfirmLeaveAsync()
        {
            if (_leavePrompting)
                return false;
            _leavePrompting = true;
            try
            {
                return await W4LeaveGuard.ConfirmAsync(
                    this, HostWindow);
            }
            finally { _leavePrompting = false; }
        }

        // ---------- دورة حياة Shell (W1) ----------
        // التهيئة قبل العرض: استضافة + معامل نية + تحميل أول.
        // التحديث عند إعادة التفعيل/إعادة الاستعمال بمعاملات جديدة.
        // التخلص عند الإزالة النهائية فقط — الإخفاء/Unloaded لا
        // ينظّف شيئًا سوى مؤقت الساعة (يُستأنف عند Loaded).
        public void OnShellInitialize(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            _pendingIntent = parameters.GetString(
                ShellParameterKeys.Intent);
            ApplyPermissions();
            if (!_initialLoadDone)
            {
                _initialLoadDone = true;
                _ = LoadThenRunIntentAsync();
            }
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            _pendingIntent = parameters.GetString(
                ShellParameterKeys.Intent);
            _ = RefreshThenRunIntentAsync();
        }

        public void OnShellDispose() => DisposeContent();

        /// <summary>تهيئة صريحة بنية إضافة (محروسة بصلاحية الإضافة).</summary>
        public async System.Threading.Tasks.Task InitializeAsync(
            string? intent)
        {
            _pendingIntent = intent;
            await RefreshThenRunIntentAsync();
        }

        private async System.Threading.Tasks.Task
            LoadThenRunIntentAsync()
        {
            await LoadDataAsync();
            await RunPendingIntentAsync();
        }

        private async System.Threading.Tasks.Task
            RefreshThenRunIntentAsync()
        {
            await RefreshAsync();
            await RunPendingIntentAsync();
        }

        private async System.Threading.Tasks.Task RunPendingIntentAsync()
        {
            string? intent = _pendingIntent;
            _pendingIntent = null;
            if (intent == null || _disposed || _closed)
                return;
            if (!W4IntentLogic.ShouldRunAddIntent(intent,
                    PermissionService.CanCurrentUser(
                        AppPermission.Create)))
            {
                if (intent == W4RouteIntents.Add)
                    PermissionService.RequireOrWarn(
                        AppPermission.Create, HostWindow);
                return;
            }
            await OpenNewProjectAsync();
        }

        private void ApplyPermissions() =>
            W4PermissionGate.Apply(
                NewProjectButton, AppPermission.Create);

        /// <summary>إغلاق النافذة الحاملة الكلاسيكية: إهمال نتائج الخلفية وإيقاف المؤقت.</summary>
        public void OnHostWindowClosing(
            System.ComponentModel.CancelEventArgs e)
        {
            if (e.Cancel)
                return; // أُلغي الإغلاق: الصفحة حية كما هي
            _closed = true;
            Interlocked.Increment(ref _filterGeneration);
            _dateTimeTimer?.Stop();
        }

        /// <summary>تنظيف نهائي عند إغلاق الحامل أو تخلّي Shell عن النسخة.</summary>
        public void DisposeContent()
        {
            if (_disposed)
                return;
            _disposed = true;
            _closed = true;
            Interlocked.Increment(ref _filterGeneration);
            Loaded -= SiteManagementPage_Loaded;
            Unloaded -= SiteManagementContent_Unloaded;
            if (_dateTimeTimer != null)
            {
                _dateTimeTimer.Stop();
                _dateTimeTimer.Tick -= UpdateDateTime;
            }
            RouteRequested = null;
            _context.Dispose();
        }

        public SiteManagementContent(string? intent) : this()
        {
            _pendingIntent = intent;
        }

        public SiteManagementContent()
        {
            InitializeComponent();
            _context = new AppDbContext();
            _projectService = new SiteProjectService(_context);

            // Timer for updating date/time
            _dateTimeTimer = new DispatcherTimer();
            _dateTimeTimer.Interval = TimeSpan.FromSeconds(1);
            _dateTimeTimer.Tick += UpdateDateTime;

            ApplyPermissions();
            Loaded += SiteManagementPage_Loaded;
            Unloaded += SiteManagementContent_Unloaded;
        }

        private void UpdateDateTime(object sender, EventArgs e)
        {
            DateTimeTextBlock.Text = ArabicDate.FormatLongWithTime(DateTime.Now);
        }

        private async void SiteManagementPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_disposed)
                return;
            if (!IsHostedInShell)
            {
                UpdateDateTime(this, EventArgs.Empty);
                _dateTimeTimer.Start();
            }
            // إعادة استضافة النسخة نفسها لا تعيد التحميل الثقيل؛
            // التحديث عند التفعيل صريح عبر RefreshAsync من المضيف.
            if (_initialLoadDone)
            {
                await RunPendingIntentAsync();
                return;
            }
            _initialLoadDone = true;
            await LoadThenRunIntentAsync();
        }

        // إخفاء/إلغاء تحميل مؤقت: إيقاف مؤقت الساعة فقط، لا
        // Dispose ولا إغلاق سياق — النسخة تعود كما هي.
        private void SiteManagementContent_Unloaded(object sender, RoutedEventArgs e)
        {
            _dateTimeTimer?.Stop();
        }

        private async System.Threading.Tasks.Task LoadDataAsync()
        {
            int generation = Interlocked.Increment(ref _filterGeneration);
            await _contextGate.WaitAsync();
            try
            {
                // تحميل الإحصائيات
                var stats = await _projectService.GetProjectStatisticsAsync();
                if (_closed) return;
                TotalProjectsText.Text = stats["Total"].ToString();
                InProgressProjectsText.Text = stats["InProgress"].ToString();
                StoppedProjectsText.Text = stats["Stopped"].ToString();
                DelayedProjectsText.Text = stats["Delayed"].ToString();
                CompletedProjectsText.Text = stats["Completed"].ToString();

                // تحميل الفلاتر مرة واحدة فقط حتى لا تُصفَّر اختيارات المستخدم عند كل تحديث
                if (!_filtersLoaded)
                {
                    _suppressFilterEvents = true;
                    try { await LoadFiltersAsync(); }
                    finally { _suppressFilterEvents = false; }
                    _filtersLoaded = true;
                }
                if (_closed) return;

                // إعادة تطبيق الفلاتر الحالية (بحث/حالة/مؤرشفة/متأخرة) بدل عرض الكل
                await ApplyFiltersCoreAsync(generation);
            }
            catch (Exception ex)
            {
                if (_closed || generation != Volatile.Read(ref _filterGeneration))
                    App.LogException(ex, "SiteManagementPage.Load");
                else
                    ArabicError.Show(HostWindow, "تحميل بيانات المواقع", ex);
            }
            finally
            {
                _contextGate.Release();
            }
        }

        private async System.Threading.Tasks.Task LoadFiltersAsync()
        {
            // تحميل أنواع المشاريع
            var projectTypes = await _context.SiteProjectTypes
                .AsNoTracking()
                .Where(t => t.IsActive)
                .Select(t => new { t.Id, t.TypeName })
                .ToListAsync();
            if (_closed) return;
            ProjectTypeFilterComboBox.Items.Clear();
            ProjectTypeFilterComboBox.Items.Add(new ComboBoxItem { Content = "جميع الأنواع", Tag = "" });
            foreach (var type in projectTypes)
            {
                ProjectTypeFilterComboBox.Items.Add(new ComboBoxItem { Content = type.TypeName, Tag = type.Id });
            }
            ProjectTypeFilterComboBox.SelectedIndex = 0;

            // تحميل المهندسين (ItemsSource حتى يعمل بحث الكتابة الموحد، بند 12)
            var engineers = await _context.Engineers
                .AsNoTracking()
                .Select(e => new { e.Id, e.Name })
                .ToListAsync();
            if (_closed) return;
            var engineerItems = new List<ComboBoxItem>
                { new ComboBoxItem { Content = "جميع المهندسين", Tag = "" } };
            engineerItems.AddRange(engineers.Select(engineer =>
                new ComboBoxItem { Content = engineer.Name, Tag = engineer.Id }));
            EngineerFilterComboBox.ItemsSource = engineerItems;
            EngineerFilterComboBox.SelectedIndex = 0;

            // تحميل العملاء (ItemsSource حتى يعمل بحث الكتابة الموحد، بند 12)
            // اسم العرض مميز بالقطعة حتى لا تختلط سجلات الشخص
            // صاحب أكثر من قطعة في فلتر المشاريع
            var clients = await _context.Clients
                .AsNoTracking()
                .Select(c => new
                {
                    c.ID, c.OwnerName, c.PieceNumber,
                    c.DistrictNumber, c.NeighborhoodNumber, c.ClientCode
                })
                .ToListAsync();
            if (_closed) return;
            var clientItems = new List<ComboBoxItem>
                { new ComboBoxItem { Content = "جميع العملاء", Tag = "" } };
            clientItems.AddRange(clients.Select(client =>
                new ComboBoxItem
                {
                    Content = ClientPieceLogic.DisplayName(
                        client.OwnerName, client.PieceNumber,
                        client.DistrictNumber, client.NeighborhoodNumber,
                        client.ClientCode),
                    Tag = client.ID
                }));
            ClientFilterComboBox.ItemsSource = clientItems;
            ClientFilterComboBox.SelectedIndex = 0;
        }

        // أي تغيير فلتر يدوي يلغي فلتر «المتأخرة فقط» فلا
        // يلتصق خفيًا بعد بطاقة المتأخرة، والمؤشر الظاهر
        // يتيح إلغاءه صراحة أيضًا
        private void ClearDelayedOnly()
        {
            _delayedOnly = false;
            UpdateDelayedIndicator();
        }

        private void UpdateDelayedIndicator()
        {
            if (DelayedFilterChip != null)
                DelayedFilterChip.Visibility = _delayedOnly
                    ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void DelayedFilterChip_Click(object sender, RoutedEventArgs e)
        {
            ClearDelayedOnly();
            await ApplyFiltersAsync();
        }

        private async void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressFilterEvents) return;
            ClearDelayedOnly();
            await ApplyFiltersAsync();
        }

        private async void SearchTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !_suppressFilterEvents)
            {
                ClearDelayedOnly();
                await ApplyFiltersAsync();
            }
        }

        private async void FilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressFilterEvents) return;
            ClearDelayedOnly();
            await ApplyFiltersAsync();
        }

        private async void ShowArchivedCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressFilterEvents) return;
            ClearDelayedOnly();
            await ApplyFiltersAsync();
        }

        private async System.Threading.Tasks.Task ApplyFiltersAsync()
        {
            int generation = Interlocked.Increment(ref _filterGeneration);
            await _contextGate.WaitAsync();
            try
            {
                // طلب أحدث وصل أثناء الانتظار: هذا الطلب مهمل،
                // والأحدث المنتظر سيطبق بقيم الفلاتر الأخيرة
                if (_closed || generation != Volatile.Read(ref _filterGeneration))
                    return;
                await ApplyFiltersCoreAsync(generation);
            }
            catch (Exception ex)
            {
                if (_closed || generation != Volatile.Read(ref _filterGeneration))
                    App.LogException(ex, "SiteManagementPage.Filters");
                else
                    ArabicError.Show(HostWindow, "تطبيق فلاتر المواقع", ex);
            }
            finally
            {
                _contextGate.Release();
            }
        }

        // يُستدعى وبوابة DbContext محجوزة فقط (من ApplyFiltersAsync
        // أو LoadDataAsync) فلا تتزامن استعلامات على السياق نفسه
        private async System.Threading.Tasks.Task ApplyFiltersCoreAsync(int generation)
        {
            var searchTerm = SearchTextBox.Text;
            bool delayedOnly = _delayedOnly;
            int? projectTypeId = null;
            int? engineerId = null;
            int? clientId = null;
            string? status = null;

            // الحصول على قيم الفلاتر
            if (ProjectTypeFilterComboBox.SelectedItem is ComboBoxItem typeItem && typeItem.Tag != null && typeItem.Tag.ToString() != "")
                projectTypeId = Convert.ToInt32(typeItem.Tag);

            if (EngineerFilterComboBox.SelectedItem is ComboBoxItem engineerItem && engineerItem.Tag != null && engineerItem.Tag.ToString() != "")
                engineerId = Convert.ToInt32(engineerItem.Tag);

            if (ClientFilterComboBox.SelectedItem is ComboBoxItem clientItem && clientItem.Tag != null && clientItem.Tag.ToString() != "")
                clientId = Convert.ToInt32(clientItem.Tag);

            if (StatusFilterComboBox.SelectedItem is ComboBoxItem statusItem && statusItem.Tag != null && statusItem.Tag.ToString() != "")
                status = statusItem.Tag.ToString();

            // تطبيق الفلاتر: «إظهار المؤرشفة» يُدخل المؤرشفة في
            // نفس البحث (بحث/نوع/مهندس/عميل) ثم تسري عليها
            // فلاتر الحالة والمتأخرة أدناه كبقية الصفوف، بدل
            // إلحاق كل المؤرشفة بلا أي فلتر.
            var filteredProjects = await _projectService.SearchProjectsAsync(
                searchTerm, projectTypeId, engineerId, clientId,
                includeArchived: ShowArchivedCheckBox.IsChecked == true);

            // نتيجة قديمة: طلب فلترة أحدث تجاوز هذا الجيل أثناء
            // الاستعلام — تُهمل ولا تكتب فوق ما سيعرضه الأحدث
            if (_closed || generation != Volatile.Read(ref _filterGeneration))
                return;

            if (!string.IsNullOrEmpty(status))
            {
                filteredProjects = filteredProjects.Where(p => p.Status == status).ToList();
            }

            if (delayedOnly)
            {
                // تعريف المتأخرة الوحيد نفسه كبطاقة الإحصاء:
                // تاريخ محلي PlannedEnd < Today، غير مؤرشف،
                // وحالة العرض المشتقة ليست مكتملة (بنود 2/12/16)
                var today = DateTime.Today;
                filteredProjects = filteredProjects
                    .Where(p => SiteProjectService.IsDelayedProject(p, today))
                    .ToList();
            }

            _allProjects = filteredProjects;
            ProjectsItemsControl.ItemsSource = filteredProjects;
        }

        private void SummaryCard_PreviewMouseLeftButtonDown(
            object sender, MouseButtonEventArgs e)
        {
            if (sender is Border border)
            {
                _pressedSummaryTag = border.Tag?.ToString();
                _pressedSummaryAtTicks = e.Timestamp;
            }
        }

        private void SummaryCard_MouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is Border border
                && string.Equals(_pressedSummaryTag,
                    border.Tag?.ToString(), StringComparison.Ordinal))
                _pressedSummaryTag = null;
        }

        private async void SummaryCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is Border border && border.Tag != null)
            {
                var filterType = border.Tag.ToString();
                bool explicitClick = ExplicitMouseClickLogic.IsExplicit(
                    _pressedSummaryTag, filterType,
                    _pressedSummaryAtTicks, e.Timestamp);
                _pressedSummaryTag = null;
                if (!explicitClick)
                    return;

                _suppressFilterEvents = true;
                try
                {
                    switch (filterType)
                    {
                        case "Total":
                            // بطاقة الإجمالي تصفّر كل الفلاتر:
                            // بحث وحالة ونوع ومهندس وعميل
                            // ومؤرشفة ومتأخرة
                            ClearDelayedOnly();
                            SearchTextBox.Text = string.Empty;
                            StatusFilterComboBox.SelectedIndex = 0;
                            if (ProjectTypeFilterComboBox.Items.Count > 0)
                                ProjectTypeFilterComboBox.SelectedIndex = 0;
                            if (EngineerFilterComboBox.Items.Count > 0)
                                EngineerFilterComboBox.SelectedIndex = 0;
                            if (ClientFilterComboBox.Items.Count > 0)
                                ClientFilterComboBox.SelectedIndex = 0;
                            ShowArchivedCheckBox.IsChecked = false;
                            break;
                        case "InProgress":
                            ClearDelayedOnly();
                            StatusFilterComboBox.SelectedIndex = 2; // قيد التنفيذ
                            break;
                        case "Stopped":
                            ClearDelayedOnly();
                            StatusFilterComboBox.SelectedIndex = 3; // متوقفة
                            break;
                        case "Delayed":
                            _delayedOnly = true;
                            UpdateDelayedIndicator();
                            StatusFilterComboBox.SelectedIndex = 0;
                            break;
                        case "Completed":
                            ClearDelayedOnly();
                            StatusFilterComboBox.SelectedIndex = 4; // مكتملة
                            break;
                    }
                }
                finally
                {
                    _suppressFilterEvents = false;
                }

                await ApplyFiltersAsync();
            }
        }

        private void ProjectCard_PreviewMouseLeftButtonDown(
            object sender, MouseButtonEventArgs e)
        {
            if (sender is Border border && border.Tag is int projectId)
            {
                _pressedProjectId = projectId;
                _pressedProjectAtTicks = e.Timestamp;
            }
        }

        private void ProjectCard_MouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is Border border && border.Tag is int projectId
                && _pressedProjectId == projectId)
                _pressedProjectId = null;
        }

        private async void ProjectCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is Border border && border.Tag is int projectId)
            {
                bool explicitClick = ExplicitMouseClickLogic.IsExplicit(
                    _pressedProjectId, projectId,
                    _pressedProjectAtTicks, e.Timestamp);
                _pressedProjectId = null;
                if (!explicitClick)
                    return;
                // تفاصيل المشروع مسار مستضاف عند وجود مضيف،
                // ونافذة كلاسيكية عند غيابه كما كان تمامًا
                if (RequestRoute(W4RouteRequestedEventArgs.ForProject(
                        W4RouteKeys.SiteProject, projectId)))
                    return;
                var detailsWindow = new SiteProjectDetailsWindow(projectId);
                detailsWindow.ShowDialog();

                // إعادة تحميل البيانات بعد الإغلاق
                await LoadDataAsync();
            }
        }

        private async void NewProjectButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Create, HostWindow))
                return;
            await OpenNewProjectAsync();
        }

        // حوار إنشاء مركز يبقى نافذة في الحالتين
        private async System.Threading.Tasks.Task OpenNewProjectAsync()
        {
            var createWindow = new CreateSiteProjectWindow();
            if (createWindow.ShowDialog() == true)
            {
                await LoadDataAsync();
            }
        }

        private void ManageTemplatesButton_Click(object sender, RoutedEventArgs e)
        {
            if (RequestRoute(new W4RouteRequestedEventArgs(
                    W4RouteKeys.SiteTemplates)))
                return;
            var templatesWindow = new SiteTemplatesWindow();
            templatesWindow.ShowDialog();
        }

        private async void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await LoadDataAsync();
        }

        private void ReportsButton_Click(object sender, RoutedEventArgs e)
        {
            if (RequestRoute(new W4RouteRequestedEventArgs(
                    W4RouteKeys.SiteReports)))
                return;
            var reportsWindow = new SiteReportsWindow();
            reportsWindow.Owner = HostWindow;
            reportsWindow.ShowDialog();
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            if (RequestRoute(new W4RouteRequestedEventArgs(
                    W4RouteKeys.Home)))
                return;
            WindowStateService.Navigate(HostWindow, new HomePage());
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من تسجيل الخروج؟", "تأكيد الخروج", yesText: "نعم، الخروج");

            if (result)
            {
                if (RequestRoute(new W4RouteRequestedEventArgs(
                        W4RouteKeys.Logout)))
                    return;
                WindowStateService.Navigate(HostWindow, new LoginPage(), applyToDestination: false);
            }
        }

    }
}
