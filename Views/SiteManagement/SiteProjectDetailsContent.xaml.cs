using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.SiteManagement;
using System.Windows;
using System.Windows.Controls;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew.Views.SiteManagement
{
    public partial class SiteProjectDetailsContent : UserControl,
        IUnsavedChangesSource, IShellPageLifecycle
    {
        private readonly AppDbContext _context;

        private readonly SiteProjectService _projectService;

        private readonly SiteStageService _stageService;

        private readonly SiteDailyLogService _dailyLogService;

        private readonly SiteAttachmentService _attachmentService;

        // [W3] سياق مستقل لتبويب المصروفات والأتعاب حتى لا تتعارض الكيانات المتعقَّبة مع نوافذ الإدخال (لكل نافذة سياقها)
        private readonly AppDbContext _tabContext;

        private readonly SiteProjectExpenseService _expenseService;

        private readonly SupervisionFeeService _feeService;

        private readonly MaterialReservationService _materialService;

        private bool _isSavingStageFee;

        private bool _isSavingStageBudget;

        // مغادرة أثناء التحميل: النتيجة تُهمَل بلا لمس واجهة مغلقة
        private bool _closed;

        private SiteProject _project = null!;

        private int _projectId;

        private bool _initialLoadDone;

        private bool _disposed;

        private bool _inlineEditInProgress;

        private bool _leavePrompting;

        /// <summary>معرف المشروع المعروض حاليًا.</summary>
        public int CurrentProjectId => _projectId;

        /// <summary>
        /// طلب مسار (شركاء/تقارير موقع): مضيف Shell يعالجه،
        /// وعند غياب مشترك ينتقل مركزيًا في Shell.
        /// </summary>
        public event EventHandler<W4RouteRequestedEventArgs>?
            RouteRequested;

        private bool RequestRoute(W4RouteRequestedEventArgs args)
        {
            RouteRequested?.Invoke(this, args);
            if (!args.Handled)
                Views.Shell.ShellWindow.GoToRoute(
                    args.RouteKey,
                    new Services.Navigation.NavigationParameters(
                        new Dictionary<string, string>(args.Parameters)));
            return true;
        }

        /// <summary>هل المحتوى معروض داخل Shell؟</summary>
        public bool IsHostedInShell { get; private set; }

        private Window? HostWindow => Window.GetWindow(this);

        /// <summary>
        /// طلب رجوع/إغلاق من المحتوى (مشروع غير موجود): Shell
        /// يترجمه لرجوع في المسار.
        /// </summary>
        public event EventHandler? CloseRequested;

        /// <summary>استضافة Shell: لا سايدبار/رئيسية مكررة هنا أصلًا؛ العلم لعقد المضيف.</summary>
        public void SetHostedInShell(bool hosted) => IsHostedInShell = hosted;

        /// <summary>تحديث صريح عند تفعيل المسار — التحميل الكامل للتبويبات لا يتكرر تلقائيًا.</summary>
        public async Task RefreshAsync()
        {
            // تحديث التفعيل لا يدهس تحرير خلية جارٍ/حفظًا فوريًا لم ينتهِ
            if (_disposed || HasUnsavedChanges)
                return;
            _initialLoadDone = true;
            await LoadProjectAsync();
        }

        /// <summary>
        /// تهيئة نسخة معاد استعمالها على مشروع آخر: تفتح المشروع
        /// الصحيح دائمًا، ولا تدهس تحرير خلية جارٍ — حارس مغادرة
        /// أولًا وإن اختار البقاء يبقى المشروع الحالي كما هو.
        /// </summary>
        public async Task InitializeProjectAsync(int projectId)
        {
            if (projectId == _projectId && _initialLoadDone)
            {
                await RefreshAsync();
                return;
            }
            if (HasUnsavedChanges && !await ConfirmLeaveAsync())
                return;
            _projectId = projectId;
            _initialLoadDone = true;
            await LoadProjectAsync();
        }

        // دورة حياة Shell: projectId من المعاملات يفتح المشروع
        // نفسه؛ غيابه مع منشئ بلا معرف = رسالة عربية ورجوع.
        // لا نية إضافة هنا (الإضافة داخل التبويبات بأزرارها).
        public void OnShellInitialize(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            int? projectId = parameters.GetInt(
                ShellParameterKeys.ProjectId);
            if (projectId.HasValue && projectId.Value > 0)
                _projectId = projectId.Value;
            if (_projectId <= 0)
            {
                AppDialogs.Show(
                    "لم يُحدَّد مشروع لفتحه — اختر مشروعًا من قائمة المواقع.",
                    "تفاصيل المشروع", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                RequestClose();
                return;
            }
            if (!_initialLoadDone)
            {
                _initialLoadDone = true;
                _ = LoadProjectAsync();
            }
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            int? projectId = parameters.GetInt(
                ShellParameterKeys.ProjectId);
            if (projectId.HasValue && projectId.Value > 0
                && projectId.Value != _projectId)
                _ = InitializeProjectAsync(projectId.Value);
            else
                _ = RefreshAsync();
        }

        public void OnShellDispose() => DisposeContent();

        public async Task<bool> ConfirmLeaveAsync()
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

        // بوابات واجهة أزرار الإضافة/التحرير/الحذف بالتبويبات
        private void GateCreateButton_Loaded(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button)
                W4PermissionGate.Apply(button, AppPermission.Create);
        }

        private void GateEditButton_Loaded(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button)
                W4PermissionGate.Apply(button, AppPermission.Edit);
        }

        private void GateDeleteButton_Loaded(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button)
                W4PermissionGate.Apply(button, AppPermission.Delete);
        }

        // تحرير خلية جارٍ أو حفظ فوري لم ينتهِ هو المسودة الوحيدة:
        // بقية الإجراءات تحفظ فورًا أو في حوارات مركزة.
        public bool HasUnsavedChanges =>
            _inlineEditInProgress || _isSavingStageFee || _isSavingStageBudget;

        public string UnsavedChangesTitle => "تفاصيل مشروع الموقع";

        public async Task<bool> SaveUnsavedChangesAsync()
        {
            StageBudgetDataGrid.CommitEdit(
                DataGridEditingUnit.Cell, true);
            StageFeesDataGrid.CommitEdit(
                DataGridEditingUnit.Cell, true);
            // حفظ الخلية غير متزامن (CellEditEnding): ننتظر انتهاءه
            // فعليًا قبل اعتماد المغادرة، بمهلة حتى لا نعلّق للأبد.
            for (int i = 0; i < 100 && HasUnsavedChanges; i++)
                await Task.Delay(100);
            return !HasUnsavedChanges;
        }

        public void DiscardUnsavedChanges()
        {
            StageBudgetDataGrid.CancelEdit(DataGridEditingUnit.Cell);
            StageFeesDataGrid.CancelEdit(DataGridEditingUnit.Cell);
            _inlineEditInProgress = false;
        }

        private void InlineEdit_BeginningEdit(
            object sender, DataGridBeginningEditEventArgs e)
        {
            _inlineEditInProgress = true;
        }

        public void OnHostWindowClosing(
            System.ComponentModel.CancelEventArgs e)
        {
            if (!e.Cancel)
                _closed = true;
        }

        public void DisposeContent()
        {
            if (_disposed)
                return;
            _disposed = true;
            _closed = true;
            Loaded -= SiteProjectDetailsWindow_Loaded;
            RouteRequested = null;
            CloseRequested = null;
            _context.Dispose();
            _tabContext.Dispose();
        }

        private void RequestClose()
        {
            if (IsHostedInShell)
                CloseRequested?.Invoke(this, EventArgs.Empty);
            else if (HostWindow != null)
                Services.SafeWindowOps.TryClose(HostWindow);
        }

        /// <summary>منشئ بلا معرف: يتبعه OnShellInitialize/InitializeProjectAsync بالمعرف.</summary>
        public SiteProjectDetailsContent() : this(0)
        {
        }

        public SiteProjectDetailsContent(int projectId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _projectService = new SiteProjectService(_context);
            _stageService = new SiteStageService(_context);
            _dailyLogService = new SiteDailyLogService(_context);
            _attachmentService = new SiteAttachmentService(_context);
            _tabContext = new AppDbContext();
            _expenseService = new SiteProjectExpenseService(_tabContext);
            _feeService = new SupervisionFeeService(_tabContext);
            _materialService = new MaterialReservationService(_tabContext);
            _projectId = projectId;

            ImportScheduleButton.IsEnabled =
                Services.PermissionService.CanCurrentUser(Services.AppPermission.Edit);
            ScheduleTemplateButton.IsEnabled =
                Services.PermissionService.CanCurrentUser(Services.AppPermission.Export);
            // شركاء هذا المشروع للمدير وحده: الزر مخفي عن غيره،
            // وحارس الضغط يعيد الفحص قبل التنقل.
            ProjectPartnersButton.Visibility = PartnersContent.IsManager
                ? Visibility.Visible : Visibility.Collapsed;
            Loaded += SiteProjectDetailsWindow_Loaded;
        }

        private async void SiteProjectDetailsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_disposed || _initialLoadDone || _projectId <= 0)
                return;
            _initialLoadDone = true;
            await LoadProjectAsync();
        }

        private async Task LoadProjectAsync()
        {
            try
            {
                // [W3] تفريغ المتعقِّب حتى تنعكس التعديلات المحفوظة عبر سياقات أخرى (نوافذ الإدخال/تبويب الأتعاب)
                _context.ChangeTracker.Clear();
                _project = await _projectService.GetProjectByIdAsync(_projectId);
                if (_closed) return;
                if (_project == null)
                {
                    AppDialogs.Show("المشروع غير موجود", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    RequestClose();
                    return;
                }

                // تحديث معلومات الرأس
                ProjectNameText.Text = _project.ProjectName;
                ProjectCodeText.Text = _project.ProjectCode;
                ClientNameText.Text = _project.Client.OwnerName;
                // حالة العرض والنسبة وعدّادات المراحل من المراحل
                // النهائية (Leaf) فقط كالقائمة والإحصائيات (بند 5):
                // مرحلة أب لا تُحسب في النسبة ولا العدّادات ولا
                // تخفي حالة فروعها. عرض فقط — لا تغيير في البيانات.
                var leafStages = SiteProjectService.LeafStages(_project.Stages);
                var displayStatus = SiteProjectService.DeriveDisplayStatus(
                    _project.Stages, _project.Status);
                StatusText.Text = displayStatus;
                var leafProgress = SiteProjectService.CalculateLeafProgress(
                    _project.Stages);
                ProgressText.Text = $"{leafProgress:F1}%";
                EngineerText.Text = _project.ResponsibleEngineer?.Name ?? "غير محدد";

                // تحديث ملخص المشروع
                SummaryProgressText.Text = $"{leafProgress:F1}%";
                SummaryProgressBar.Value = (double)leafProgress;

                // المدة المخططة تصفر عند مسح التاريخين (بند 16)
                // ولا تبقى قيمة قديمة من تحميل سابق.
                PlannedDurationText.Text =
                    $"{SiteProjectService.PlannedDurationDays(_project.PlannedStartDate, _project.PlannedEndDate)} يوم";

                // نقطة وقوف التأخير والتوقف: الإكمال أو الأرشفة
                // أيهما أسبق (بند 16)، بتواريخ محلية (بند 12).
                DateTime? stopAtUtc = new[] { _project.CompletedAt, _project.ArchivedAt }
                    .Where(d => d.HasValue).Select(d => d!.Value)
                    .OrderBy(d => d).Cast<DateTime?>().FirstOrDefault();
                // مكتمل العرض بلا CompletedAt (بيانات قديمة): يقف
                // التأخير عند آخر انتهاء فعلي لمرحلة نهائية
                if (stopAtUtc == null && displayStatus == "مكتملة")
                    stopAtUtc = leafStages
                        .Where(st => st.ActualEndDate.HasValue)
                        .Select(st => st.ActualEndDate)
                        .OrderByDescending(d => d).FirstOrDefault();
                var stopLocalDate = stopAtUtc?.ToLocalTime().Date;
                var delayAsOf = stopLocalDate.HasValue
                    && stopLocalDate.Value < DateTime.Today
                        ? stopLocalDate.Value : DateTime.Today;

                // تحديث إحصائيات المراحل النهائية
                var completedStages = leafStages.Count(s => s.Status == "مكتملة");
                var inProgressStages = leafStages.Count(s => s.Status == "قيد التنفيذ");
                var delayedStages = leafStages.Count(
                    s => SiteStageService.CalculateStageDelay(s, delayAsOf) > 0);

                CompletedStagesText.Text = completedStages.ToString();
                InProgressStagesText.Text = inProgressStages.ToString();
                DelayedStagesText.Text = delayedStages.ToString();

                // المدة الفعلية وأيام التوقف والتأخير (كانت خانات ثابتة لا تُحسب أبدًا)
                // غياب تاريخ بدء مرحلة مع تقدم فعلي (87.5% مثلًا)
                // لا يعني «لم يبدأ بعد» — المنطق النقي يشتق النص
                // من النسبة وحالة المشروع والمراحل.
                ActualDurationText.Text =
                    SiteProjectDurationLogic.ActualDurationText(
                        leafProgress,
                        displayStatus,
                        _project.Stages,
                        _project.CompletedAt,
                        DateTime.UtcNow);
                // أيام التوقف مدموجة المتداخل وبتواريخ محلية،
                // وتقف عند الإكمال/الأرشفة (بند 16)
                var pauses = leafStages.SelectMany(st => st.Pauses).ToList();
                PausedDaysText.Text =
                    $"{SiteStageService.MergedPauseDays(pauses, DateTime.Today, stopAtUtc)} يوم";
                DelayedDaysText.Text = _project.PlannedEndDate.HasValue
                    ? $"{Math.Max(0, (delayAsOf - _project.PlannedEndDate.Value.Date).Days)} يوم"
                    : "—";
                ArchiveButton.Content = _project.IsArchived ? "إلغاء الأرشفة" : "أرشفة";

                PlannedEndDateText.Text = _project.PlannedEndDate?.ToString("yyyy-MM-dd") ?? "—";
                // آخر تحديث مخزن UTC ويُعرض بالتوقيت المحلي (بند 12)
                LastUpdatedText.Text = _project.UpdatedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "—";

                // تحميل المراحل
                StagesItemsControl.ItemsSource = _project.Stages.OrderBy(s => s.SortOrder).ToList();

                // تحميل اليوميات
                var dailyLogs = await _dailyLogService.GetProjectDailyLogsAsync(_projectId);
                DailyLogsItemsControl.ItemsSource = dailyLogs;

                // تحميل المرفقات
                var attachments = await _attachmentService.GetProjectAttachmentsAsync(_projectId);
                AttachmentsItemsControl.ItemsSource = attachments;

                // تحميل الملاحظات العامة (بنود التسليم في قسمها أعلاه)
                NotesItemsControl.ItemsSource = _project.Notes
                    .Where(n => !n.IsSnag)
                    .OrderByDescending(n => n.CreatedAt).ToList();
                await LoadSnagsAsync();
                await LoadChangeOrdersAsync();
                await LoadBoqAgreementsAsync();

                // تحميل سجل التعديلات (استعلام مباشر: الخدمة لا تُضمّن AuditLogs ولا يوجد تحميل كسول)
                AuditLogsItemsControl.ItemsSource = await _context.SiteAuditLogs
                    .Where(a => a.ProjectId == _projectId)
                    .OrderByDescending(a => a.PerformedAt)
                    .ToListAsync();

                // تحميل تبويب مصروفات المشروع والأتعاب
                await LoadExpensesAndFeesAsync();
                MaterialsDataGrid.ItemsSource =
                    await _materialService.GetProjectBalancesAsync(_projectId);
            }
            catch (Exception ex)
            {
                if (_closed)
                    App.LogException(ex, "SiteProjectDetails.Load");
                else
                    ArabicError.Show(HostWindow, "تحميل المشروع", ex.InnerException ?? ex);
            }
        }

        private async void StartStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int stageId)
            {
                try
                {
                    await _stageService.StartStageAsync(stageId);
                    await LoadProjectAsync();
                    AppDialogs.Show("تم بدء المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    ArabicError.Show(HostWindow, "بدء المرحلة", ex.InnerException ?? ex);
                }
            }
        }
    }
}
