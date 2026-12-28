using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.SiteManagement;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew
{
    public partial class TodoPage : Page, INotifyPropertyChanged,
        IUnsavedChangesSource, IShellPageLifecycle
    {
        private DateTime _selectedDate;
        private ObservableCollection<TodoItem> _tasks;
        private DateTime _lastRolloverCheck;
        private DispatcherTimer? _rolloverTimer;
        private bool _isLoadingTasks;
        private bool _loadedOnce;
        private bool _disposed;
        private string? _pendingIntent;
        private int? _pendingTodoId;
        private bool _leavePrompting;
        private Window? _guardRegisteredHost;

        /// <summary>
        /// طلب مسار (رئيسية/خروج): مضيف Shell يعالجه، وعند
        /// غياب مشترك ينتقل مركزيًا في Shell.
        /// </summary>
        public event EventHandler<W4RouteRequestedEventArgs>?
            RouteRequested;

        private bool RequestRoute(string routeKey)
        {
            var args = new W4RouteRequestedEventArgs(routeKey);
            RouteRequested?.Invoke(this, args);
            if (!args.Handled)
                Views.Shell.ShellWindow.GoToRoute(routeKey);
            return true;
        }

        /// <summary>هل الصفحة معروضة داخل Shell؟</summary>
        public bool IsHostedInShell { get; private set; }

        /// <summary>
        /// استضافة Shell: إخفاء أزرار الرئيسية/الخروج المكررة فقط؛
        /// التقويم والإضافة والتفاصيل والمهام تبقى كما هي.
        /// </summary>
        public void SetHostedInShell(bool hosted)
        {
            IsHostedInShell = hosted;
            NavigationChrome.Visibility = hosted
                ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// تحديث عند تفعيل المسار: ترحيل اليوم ثم مهام التاريخ
        /// المختار، وقوائم الربط إن لم توجد مسودة تُفقد اختياراتها.
        /// </summary>
        public async Task RefreshAsync()
        {
            if (_disposed)
                return;
            ApplyPermissions();
            if (!HasUnsavedChanges)
                LoadLinkOptionsAsync();
            await LoadDataAsync();
            RunPendingIntent();
        }

        // دورة حياة Shell: تاريخ اختياري date=yyyy-MM-dd ونية
        // إضافة محروسة؛ التخلص عند الإزالة النهائية فقط.
        public void OnShellInitialize(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            ApplyShellParameters(parameters);
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            ApplyShellParameters(parameters);
            _ = RefreshAsync();
        }

        public void OnShellDispose() => DisposeContent();

        private void ApplyShellParameters(
            NavigationParameters parameters)
        {
            _pendingIntent = parameters.GetString(
                ShellParameterKeys.Intent);
            // رابط عميق من نواة اليوم (مهمة 38): مهمة
            // بعينها تُبرز في قائمتها بعد التحميل.
            _pendingTodoId = parameters.GetInt(
                ShellParameterKeys.TodoId);
            string? dateText = parameters.GetString("date");
            if (DateTime.TryParseExact(dateText, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None,
                    out DateTime date)
                && date.Date != SelectedDate.Date
                && !HasUnsavedChanges)
                SelectedDate = date.Date;
        }

        /// <summary>تهيئة بنية إضافة (وتاريخ اختياري) لنسخة معاد استعمالها.</summary>
        public async Task InitializeAsync(
            string? intent, DateTime? date = null)
        {
            _pendingIntent = intent;
            if (date.HasValue)
                await InitializeDateAsync(date);
            await RefreshAsync();
        }

        private void RunPendingIntent()
        {
            string? intent = _pendingIntent;
            _pendingIntent = null;
            if (intent == null || _disposed)
                return;
            if (!W4IntentLogic.ShouldRunAddIntent(intent,
                    PermissionService.CanCurrentUser(
                        AppPermission.Create)))
            {
                if (intent == W4RouteIntents.Add)
                    PermissionService.RequireOrWarn(
                        AppPermission.Create, Window.GetWindow(this));
                return;
            }
            DetailsBorder.Visibility = Visibility.Visible;
            QuickAddTextBox.Focus();
        }

        public async Task<bool> ConfirmLeaveAsync()
        {
            if (_leavePrompting)
                return false;
            _leavePrompting = true;
            try
            {
                return await W4LeaveGuard.ConfirmAsync(
                    this, Window.GetWindow(this));
            }
            finally { _leavePrompting = false; }
        }

        /// <summary>تهيئة نسخة معاد استعمالها على تاريخ محدد (أو اليوم).</summary>
        public async Task InitializeDateAsync(DateTime? date)
        {
            var target = (date ?? DateTime.Today).Date;
            if (target == SelectedDate.Date)
                await RefreshAsync();
            else
                SelectedDate = target;
        }

        // مسودة مهمة لم تُضف بعد: عنوان حقيقي أو أي تفاصيل مدخلة.
        public bool HasUnsavedChanges
        {
            get
            {
                if (QuickAddTextBox == null)
                    return false;
                string title = QuickAddTextBox.Text?.Trim() ?? string.Empty;
                return (title.Length > 0 && title != "أضف مهمة جديدة...")
                    || !string.IsNullOrWhiteSpace(ReminderTimeTextBox?.Text)
                    || !string.IsNullOrWhiteSpace(CategoryTextBox?.Text)
                    || SelectedRecurrence() != TodoRecurrence.None
                    || (ClientComboBox?.SelectedItem as LinkOption)?.Id != null
                    || (ProjectComboBox?.SelectedItem as LinkOption)?.Id != null;
            }
        }

        public string UnsavedChangesTitle => "قائمة المهام";

        public async Task<bool> SaveUnsavedChangesAsync()
        {
            await AddTaskAsync();
            return !HasUnsavedChanges;
        }

        public void DiscardUnsavedChanges()
        {
            QuickAddTextBox.Text = "أضف مهمة جديدة...";
            QuickAddTextBox.Foreground =
                ThemeService.Brush("UiTextMutedBrush");
            ReminderTimeTextBox.Text = "";
            CategoryTextBox.Text = "";
            if (ClientComboBox.Items.Count > 0)
                ClientComboBox.SelectedIndex = 0;
            if (ProjectComboBox.Items.Count > 0)
                ProjectComboBox.SelectedIndex = 0;
            RecurrenceComboBox.SelectedIndex = 0;
            DetailsBorder.Visibility = Visibility.Collapsed;
        }

        // تنظيف نهائي فقط عند إزالة المضيف للنسخة أو إغلاق
        // الحامل — لا يُستدعى عند الإخفاء/Unloaded.
        public void DisposeContent()
        {
            if (_disposed)
                return;
            _disposed = true;
            Loaded -= TodoPage_Loaded;
            Unloaded -= TodoPage_Unloaded;
            RouteRequested = null;
            _rolloverTimer?.Stop();
            _rolloverTimer = null;
        }

        public TodoPage(string? intent) : this()
        {
            _pendingIntent = intent;
        }

        public TodoPage()
        {
            try
            {
                InitializeComponent();
                _selectedDate = DateTime.Today;
                _tasks = new ObservableCollection<TodoItem>();
                _lastRolloverCheck = DateTime.Today;

                DataContext = this;
                ApplyPermissions();
                InitializeRolloverTimer();
                Loaded += TodoPage_Loaded;
                Unloaded += TodoPage_Unloaded;
                LoadLinkOptionsAsync();
                _ = LoadDataAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(null, "فتح قائمة المهام", ex);
            }
        }

        private async void TodoPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_disposed)
                return;
            // مؤقت الترحيل يُستأنف عند كل إعادة استضافة (كان يتوقف
            // عند Unloaded ولا يعود).
            _rolloverTimer?.Start();
            // حارس المسودة: في الاستضافة لا نسجّل على نافذة Shell
            // ليست مالكتنا — التسجيل مرة واحدة على الحامل يترك
            // مصدر Todo بائدًا يحجب/يُسأل عن صفحات لاحقة. المضيف
            // يقرأ IUnsavedChangesSource/ConfirmLeaveAsync مباشرة.
            // غير مستضاف وحده التسجيل على النافذة الحاملة،
            // مرة واحدة لكل حامل.
            if (!IsHostedInShell)
            {
                var host = Window.GetWindow(this);
                if (host != null
                    && !ReferenceEquals(host, _guardRegisteredHost))
                {
                    UnsavedChangesGuard.Register(host, this);
                    _guardRegisteredHost = host;
                }
            }
            if (!_loadedOnce)
            {
                _loadedOnce = true;
                RunPendingIntent();
                return;
            }
            await RefreshAsync();
        }

        // إخفاء مؤقت: إيقاف مؤقت الترحيل فقط — لا Dispose ولا
        // مسح مسودة؛ Loaded يستأنف المؤقت والصفحة كما هي.
        private void TodoPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _rolloverTimer?.Stop();
        }

        public DateTime SelectedDate
        {
            get => _selectedDate;
            set
            {
                _selectedDate = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DateDisplayText));
                _ = LoadTasksAsync();
            }
        }

        // تاريخ لا لبس فيه: يوم الأسبوع عربيًا ثم yyyy-MM-dd (بند 15)
        public string DateDisplayText =>
            SelectedDate.ToString("dddd", new System.Globalization.CultureInfo("ar-EG")) +
            " " + ArabicDate.Format(SelectedDate);

        public ObservableCollection<TodoItem> Tasks
        {
            get => _tasks;
            set
            {
                _tasks = value;
                OnPropertyChanged();
            }
        }

        public int TotalCount => Tasks.Count;
        public int CompletedCount => Tasks.Count(t => t.IsCompleted);
        public int RemainingCount => Tasks.Count(t => !t.IsCompleted);
        public double CompletionPercentage => TotalCount > 0 ? (CompletedCount * 100.0 / TotalCount) : 0;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private ITodoService GetTodoService()
        {
            return new TodoService(AppDbContextFactory.Default.CreateDbContext());
        }

        /// <summary>خيار ربط في قائمة (عميل/مشروع) — الرقم اختياري.</summary>
        private sealed record LinkOption(int? Id, string Name);

        /// <summary>
        /// صلاحيات المهام (بند 15/17): الإضافة لمن يملك Create،
        /// والإكمال/إلغاؤه لمن يملك Edit، والحذف لمن يملك Delete
        /// (المحاسب بلا حذف بقرار الأدوار). المعطّل يحمل سببه.
        /// </summary>
        private void ApplyPermissions()
        {
            bool canCreate =
                PermissionService.CanCurrentUser(AppPermission.Create);
            AddTaskButton.IsEnabled = canCreate;
            QuickAddTextBox.IsEnabled = canCreate;
            if (!canCreate)
            {
                DisabledButtonTooltips.SetReason(AddTaskButton,
                    $"غير متاح: إضافة مهمة تحتاج صلاحية الإضافة ودورك الحالي " +
                    $"({PermissionService.RoleDisplayName(PermissionService.CurrentRole)}) لا يملكها.");
            }
        }

        /// <summary>قوائم الربط الاختياري: «بدون ربط» أولًا ثم العملاء/المشاريع.</summary>
        private async void LoadLinkOptionsAsync()
        {
            try
            {
                using var context = AppDbContextFactory.Default.CreateDbContext();
                // اسم العرض مميز بالقطعة حتى لا تختلط سجلات
                // الشخص صاحب أكثر من قطعة عند ربط المهمة
                var clients = (await context.Clients
                    .OrderBy(c => c.OwnerName)
                    .Select(c => new
                    {
                        c.ID, c.OwnerName, c.PieceNumber,
                        c.DistrictNumber, c.NeighborhoodNumber, c.ClientCode
                    })
                    .ToListAsync())
                    .Select(c => new LinkOption(c.ID,
                        ClientPieceLogic.DisplayName(
                            c.OwnerName, c.PieceNumber, c.DistrictNumber,
                            c.NeighborhoodNumber, c.ClientCode)))
                    .ToList();
                clients.Insert(0, new LinkOption(null, "بدون عميل"));
                ClientComboBox.ItemsSource = clients;
                ClientComboBox.SelectedIndex = 0;

                var projects = (await context.SiteProjects
                    .Where(pr => !pr.IsArchived)
                    .OrderBy(pr => pr.ProjectName)
                    .Select(pr => new { pr.Id, pr.ProjectName })
                    .ToListAsync())
                    .Select(pr => new LinkOption(pr.Id, pr.ProjectName))
                    .ToList();
                projects.Insert(0, new LinkOption(null, "بدون مشروع"));
                ProjectComboBox.ItemsSource = projects;
                ProjectComboBox.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                // فشل قوائم الربط لا يعطّل المهام: تبقى بلا ربط
                App.LogException(ex, "TodoPage.LoadLinkOptions");
                ClientComboBox.ItemsSource = new[] { new LinkOption(null, "بدون عميل") };
                ClientComboBox.SelectedIndex = 0;
                ProjectComboBox.ItemsSource = new[] { new LinkOption(null, "بدون مشروع") };
                ProjectComboBox.SelectedIndex = 0;
            }
        }

        private TodoRecurrence SelectedRecurrence() =>
            (RecurrenceComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() switch
            {
                "Daily" => TodoRecurrence.Daily,
                "Weekly" => TodoRecurrence.Weekly,
                "Monthly" => TodoRecurrence.Monthly,
                _ => TodoRecurrence.None
            };

        private void InitializeRolloverTimer()
        {
            _rolloverTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMinutes(1)
            };
            _rolloverTimer.Tick += async (s, e) => _ = CheckRolloverAsync();
            _rolloverTimer.Start();
        }

        private async Task CheckRolloverAsync()
        {
            // مهمة مؤقت لا منتظر لها: تُلاحظ هنا بدل الوصول
            // لمعالج الاستثناءات غير الملاحظة
            try
            {
                if (DateTime.Today != _lastRolloverCheck)
                {
                    var service = GetTodoService();
                    await service.PerformRolloverAsync();
                    _lastRolloverCheck = DateTime.Today;
                    if (IsLoaded)
                        await Dispatcher.InvokeAsync(() => LoadTasksAsync());
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "TodoPage.Rollover");
            }
        }

        private async Task LoadDataAsync()
        {
            try
            {
                var service = GetTodoService();
                await service.PerformRolloverAsync();
                await LoadTasksAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "تحميل المهام", ex);
            }
        }

        private async Task LoadTasksAsync()
        {
            // تُستدعى بلا انتظار من خاصية التاريخ: خطؤها يُلاحظ
            // هنا، ونتيجتها بعد مغادرة الصفحة تُهمَل
            try
            {
            var service = GetTodoService();
            var tasks = await service.GetTasksForDateAsync(SelectedDate);
            if (!IsLoaded && Window.GetWindow(this) == null)
                return;
            _isLoadingTasks = true;
            try { Tasks = new ObservableCollection<TodoItem>(tasks); }
            finally { _isLoadingTasks = false; }
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(CompletedCount));
            OnPropertyChanged(nameof(RemainingCount));
            OnPropertyChanged(nameof(CompletionPercentage));

            UpdateEmptyState();
            BringPendingTodoIntoView();
            }
            catch (Exception ex)
            {
                App.LogException(ex, "TodoPage.LoadTasks");
                if (IsLoaded)
                    ArabicError.Show(Window.GetWindow(this),
                        "تحميل المهام", ex);
            }
        }

        /// <summary>
        /// إبراز مهمة الرابط العميق (نواة اليوم) في
        /// القائمة المحملة: تمريرها للعرض مرة واحدة،
        /// وغيابها (حُذفت/تاريخ آخر) لا يرمي ولا يدّعي.
        /// </summary>
        private void BringPendingTodoIntoView()
        {
            if (_pendingTodoId is not { } todoId)
                return;
            _pendingTodoId = null;
            var task = Tasks.FirstOrDefault(t => t.Id == todoId);
            if (task is null)
                return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (TasksItemsControl.ItemContainerGenerator
                        .ContainerFromItem(task)
                    is FrameworkElement container)
                    container.BringIntoView();
            }), DispatcherPriority.Loaded);
        }

        private void UpdateEmptyState()
        {
            if (EmptyStateBorder != null)
            {
                EmptyStateBorder.Visibility = Tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void QuickAddTextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (QuickAddTextBox.Text == "أضف مهمة جديدة...")
            {
                QuickAddTextBox.Text = "";
                QuickAddTextBox.Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush");
            }
        }

        private void QuickAddTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(QuickAddTextBox.Text))
            {
                QuickAddTextBox.Text = "أضف مهمة جديدة...";
                QuickAddTextBox.Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextMutedBrush");
            }
        }

        private async void QuickAddTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                await AddTaskAsync();
            }
        }

        private async void AddTaskButton_Click(object sender, RoutedEventArgs e)
        {
            await AddTaskAsync();
        }

        private void ToggleDetails_Click(object sender, RoutedEventArgs e)
        {
            if (DetailsBorder.Visibility == Visibility.Collapsed)
            {
                DetailsBorder.Visibility = Visibility.Visible;
            }
            else
            {
                DetailsBorder.Visibility = Visibility.Collapsed;
            }
        }

        private async Task AddTaskAsync()
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Create, Window.GetWindow(this)))
                return;
            var title = QuickAddTextBox.Text.Trim();
            if (title == "أضف مهمة جديدة..." || string.IsNullOrWhiteSpace(title))
            {
                AppDialogs.Show("اكتب عنوان المهمة أولًا ثم اضغط إضافة.",
                    "قائمة المهام", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                QuickAddTextBox.Focus();
                return;
            }
            // وقت تذكير غير صالح أو خارج اليوم (>= 24 ساعة):
            // رسالة وإيقاف الإضافة، لا ابتلاع صامت يضيف
            // المهمة بلا التذكير الذي طلبه المستخدم.
            if (!TodoReminderLogic.TryParseReminderTime(
                    ReminderTimeTextBox.Text, out var reminderTime, out var timeError))
            {
                AppDialogs.Show(timeError, "وقت التذكير",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                ReminderTimeTextBox.Focus();
                ReminderTimeTextBox.SelectAll();
                return;
            }

            try
            {

                var task = new TodoItem
                {
                    Title = title,
                    DueDate = SelectedDate,
                    Priority = TodoPriority.Normal,
                    Category = string.IsNullOrWhiteSpace(CategoryTextBox.Text) ? null : CategoryTextBox.Text.Trim(),
                    ReminderTime = reminderTime,
                    ClientId = (ClientComboBox.SelectedItem as LinkOption)?.Id,
                    SiteProjectId = (ProjectComboBox.SelectedItem as LinkOption)?.Id,
                    Recurrence = SelectedRecurrence()
                };

                var service = GetTodoService();
                await service.AddTaskAsync(task);

                // Create notification if reminder time is set
                if (reminderTime.HasValue)
                {
                    var reminderDateTime = SelectedDate.Date + reminderTime.Value;
                    await CreateReminderNotificationAsync(task, reminderDateTime);
                }

                QuickAddTextBox.Text = "أضف مهمة جديدة...";
                QuickAddTextBox.Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextMutedBrush");
                ReminderTimeTextBox.Text = "";
                CategoryTextBox.Text = "";
                ClientComboBox.SelectedIndex = 0;
                ProjectComboBox.SelectedIndex = 0;
                RecurrenceComboBox.SelectedIndex = 0;
                DetailsBorder.Visibility = Visibility.Collapsed;
                await LoadTasksAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(Window.GetWindow(this), "إضافة المهمة", ex);
            }
        }

        private async Task CreateReminderNotificationAsync(TodoItem task, DateTime reminderDateTime)
        {
            try
            {
                using (var context = AppDbContextFactory.Default.CreateDbContext())
                {
                    // مربوط بمعرف المهمة في AdditionalData لدورة
                    // حياته، ومقروء ما دام موعده في المستقبل
                    // (المجدول يقلبه غير مقروء عند الحلول).
                    var notification = TodoReminderLogic.BuildReminder(
                        task, reminderDateTime, DateTime.Now);

                    context.Notifications.Add(notification);
                    await context.SaveChangesAsync();
                }
            }
            catch (Exception ex)
            {
                // Log error but don't fail the task creation
                App.LogException(ex, "TodoPage.CreateReminderNotification");
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            RequestRoute(W4RouteKeys.Home);
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            if (SafeConfirm.Ask(Window.GetWindow(this),
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟", "تأكيد الخروج",
                    yesText: "نعم، الخروج", noText: "لا، البقاء"))
            {
                RequestRoute(W4RouteKeys.Exit);
            }
        }

        private void PreviousDay_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = SelectedDate.AddDays(-1);
        }

        private void TodayButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = DateTime.Today;
        }

        private void NextDay_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = SelectedDate.AddDays(1);
        }

        private void ToggleCalendar_Click(object sender, RoutedEventArgs e)
        {
            if (CalendarContainer.Visibility == Visibility.Visible)
            {
                CalendarContainer.Visibility = Visibility.Collapsed;
            }
            else
            {
                CalendarContainer.Visibility = Visibility.Visible;
            }
        }

        private void Calendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
        {
            // Only close calendar when a date is actually selected by user clicking on a day
            // Don't close on month navigation
            if (e.AddedItems.Count > 0 && e.AddedItems[0] is DateTime selectedDate)
            {
                // Only proceed if this is a new selection (not just navigation)
                if (TaskCalendar.SelectedDate.HasValue && TaskCalendar.SelectedDate.Value == selectedDate)
                {
                    // خاصية SelectedDate تحمل مهام اليوم بنفسها
                    SelectedDate = selectedDate;
                    CalendarContainer.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void QuickAddToday_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = DateTime.Today;
            DetailsBorder.Visibility = Visibility.Visible;
            QuickAddTextBox.Focus();
        }

        private void ViewTasksForSelectedDate_Click(object sender, RoutedEventArgs e)
        {
            if (TaskCalendar.SelectedDate.HasValue)
            {
                SelectedDate = TaskCalendar.SelectedDate.Value;
                CalendarContainer.Visibility = Visibility.Collapsed;
            }
        }

        private void AddTaskForSelectedDate_Click(object sender, RoutedEventArgs e)
        {
            if (TaskCalendar.SelectedDate.HasValue)
            {
                SelectedDate = TaskCalendar.SelectedDate.Value;
                CalendarContainer.Visibility = Visibility.Collapsed;
                DetailsBorder.Visibility = Visibility.Visible;
                QuickAddTextBox.Focus();
            }
        }

        private void ViewTask_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TodoItem task)
            {
                string reminderTime = task.ReminderTime.HasValue ? $"الوقت: {task.ReminderTime.Value:hh\\:mm}" : "";
                string category = !string.IsNullOrEmpty(task.Category) ? $"التصنيف: {task.Category}" : "";
                string notes = !string.IsNullOrEmpty(task.Notes) ? $"الملاحظات: {task.Notes}" : "";
                string rollover = task.RolloverCount > 0 ? $"تم تأجيلها {task.RolloverCount} مرة" : "";
                string link = task.HasLinkLabel ? $"الربط: {task.LinkLabel}" : "";

                string message = $"العنوان: {task.Title}\n\n" +
                               $"الحالة: {(task.IsCompleted ? "مكتملة" : "غير مكتملة")}\n" +
                               $"الأولوية: {TodoRecurrenceLogic.PriorityLabel(task.Priority)}\n" +
                               $"التاريخ: {ArabicDate.Format(task.DueDate)}\n" +
                               $"{link}\n" +
                               $"{reminderTime}\n" +
                               $"{category}\n" +
                               $"{notes}\n" +
                               $"{rollover}";

                AppDialogs.Show(message, "تفاصيل المهمة", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async void TaskCompleted_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoadingTasks) return; // أحداث التحميل الأولي ليست تعديلاً من المستخدم
            if (sender is CheckBox checkBox && checkBox.Tag is TodoItem task)
            {
                if (!PermissionService.CanCurrentUser(AppPermission.Edit))
                {
                    PermissionService.RequireOrWarn(AppPermission.Edit, Window.GetWindow(this));
                    await LoadTasksAsync();
                    return;
                }
                try
                {
                    var service = GetTodoService();
                    if (checkBox.IsChecked == true)
                        await service.CompleteTaskAsync(task.Id);
                    else
                        await service.UncompleteTaskAsync(task.Id);
                    OnPropertyChanged(nameof(CompletedCount));
                    OnPropertyChanged(nameof(RemainingCount));
                    OnPropertyChanged(nameof(CompletionPercentage));
                }
                catch (Exception ex)
                {
                    ArabicError.Show(Window.GetWindow(this), "حفظ حالة المهمة", ex);
                    await LoadTasksAsync();
                }
            }
        }

        private async void DeleteTask_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TodoItem task)
            {
                if (!PermissionService.RequireOrWarn(AppPermission.Delete, Window.GetWindow(this)))
                    return;
                bool result = SafeConfirm.Ask(Window.GetWindow(this),
                    $"هل أنت متأكد من حذف مهمة «{task.Title}»؟", "تأكيد الحذف",
                    yesText: "نعم، احذف", noText: "لا، إلغاء");

                if (result)
                {
                    try
                    {
                        var service = GetTodoService();
                        await service.DeleteTaskAsync(task.Id);
                        await LoadTasksAsync();
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(Window.GetWindow(this), "حذف المهمة", ex);
                    }
                }
            }
        }
    }
}
