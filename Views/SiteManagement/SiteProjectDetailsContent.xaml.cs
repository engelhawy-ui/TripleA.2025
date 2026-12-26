using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.SiteManagement;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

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
        /// وغيابه يبقي التنقل/النافذة الكلاسيكيين كما هما.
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
        /// طلب رجوع/إغلاق من المحتوى (مشروع غير موجود): Shell
        /// يترجمه لرجوع في المسار، والغلاف الكلاسيكي يغلق نافذته.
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
                MessageBox.Show(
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
            ProjectPartnersButton.Visibility = PartnersPage.IsManager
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
                    MessageBox.Show("المشروع غير موجود", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                    MessageBox.Show("تم بدء المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    ArabicError.Show(HostWindow, "بدء المرحلة", ex.InnerException ?? ex);
                }
            }
        }

        private async void CompleteStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int stageId)
            {
                try
                {
                    var stage = _project.Stages.FirstOrDefault(st => st.Id == stageId);
                    if (stage != null && stage.ProgressPercentage < 100m)
                    {
                        var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"نسبة إنجاز المرحلة الحالية {stage.ProgressPercentage:F1}% فقط.\nإنهاء المرحلة سيرفعها إلى 100% ويستحق أتعابها كاملة. متابعة؟", "تأكيد إنهاء المرحلة");
                        if (!confirm) return;
                        await _stageService.UpdateStageProgressAsync(stageId, 100m);
                    }
                    await _stageService.CompleteStageAsync(stageId);
                    await LoadProjectAsync();
                    MessageBox.Show("تم إنهاء المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    ArabicError.Show(HostWindow, "إنهاء المرحلة", ex.InnerException ?? ex);
                }
            }
        }

        private async void PauseStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int stageId)
            {
                try
                {
                    var stage = _project.Stages.FirstOrDefault(s => s.Id == stageId);
                    var pauseWindow = new PauseStageWindow(stage?.StageName ?? string.Empty)
                    {
                        Owner = HostWindow
                    };
                    if (pauseWindow.ShowDialog() == true)
                    {
                        await _stageService.PauseStageAsync(stageId, pauseWindow.Reason,
                            showReasonToClient: pauseWindow.ShowReasonToClient);
                        await LoadProjectAsync();
                        MessageBox.Show("تم تسجيل التوقف بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                catch (Exception ex)
                {
                    ArabicError.Show(HostWindow, "تسجيل توقف المرحلة", ex.InnerException ?? ex);
                }
            }
        }

        private async void StageProgressButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not int stageId) return;
            var stage = _project.Stages.FirstOrDefault(st => st.Id == stageId);
            if (stage == null) return;
            if (stage.Status == "لم تبدأ")
            {
                MessageBox.Show("ابدأ المرحلة أولًا قبل تسجيل نسبة إنجازها", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (stage.Status == "مكتملة")
            {
                MessageBox.Show("المرحلة مكتملة — أعد فتحها أولًا لتعديل نسبتها", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var input = Microsoft.VisualBasic.Interaction.InputBox(
                $"نسبة إنجاز مرحلة «{stage.StageName}» (0 - 100):", "نسبة الإنجاز",
                stage.ProgressPercentage.ToString("F0"));
            if (string.IsNullOrWhiteSpace(input)) return;
            if (!decimal.TryParse(input, out decimal progress) || progress < 0 || progress > 100)
            {
                MessageBox.Show("أدخل نسبة صحيحة بين 0 و100", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                await _stageService.UpdateStageProgressAsync(stageId, progress);
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ نسبة إنجاز المرحلة", ex.InnerException ?? ex);
            }
        }

        private async void ResumeStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not int stageId) return;
            try
            {
                await _stageService.ResumeStageAsync(stageId);
                await LoadProjectAsync();
                MessageBox.Show("تم استئناف المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "استئناف المرحلة", ex.InnerException ?? ex);
            }
        }

        private async void ReopenStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not int stageId) return;
            var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask("إعادة فتح مرحلة مكتملة ستعيدها «قيد التنفيذ» دون تغيير نسبتها. متابعة؟", "تأكيد");
            if (!confirm) return;
            try
            {
                await _stageService.ReopenStageAsync(stageId);
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إعادة فتح المرحلة", ex.InnerException ?? ex);
            }
        }

        private async void ImportScheduleButton_Click(object sender, RoutedEventArgs e)
        {
            // استيراد الجدول الزمني إضافة/تعديل: العارض (عرض فقط) ممنوع،
            // والمحاسب/الموظف/المدير مسموحون (لا حذف في الاستيراد أصلًا).
            if (!Services.PermissionService.RequireOrWarn(Services.AppPermission.Edit)) return;
            var window = new ImportScheduleWindow(_projectId) { Owner = HostWindow };
            if (window.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private void ScheduleTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!Services.PermissionService.RequireOrWarn(Services.AppPermission.Export)) return;
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "حفظ قالب الجدول الزمني",
                Filter = "Excel (*.xlsx)|*.xlsx",
                FileName = "قالب-الجدول-الزمني.xlsx"
            };
            if (dialog.ShowDialog(HostWindow) != true) return;
            try
            {
                new SiteScheduleImportService(_context).ExportTemplate(dialog.FileName);
                MessageBox.Show("تم تصدير القالب. املأه ثم استورده بزر «استيراد جدول زمني».",
                    "تم", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تصدير القالب", ex.InnerException ?? ex);
            }
        }

        private async void AddStageButton_Click(object sender, RoutedEventArgs e)
        {
            var addStageWindow = new AddStageWindow(_projectId);
            if (addStageWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void AddFromTemplateButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var templateService = new SiteTemplateService(_context);
                var templates = await templateService.GetAllTemplatesAsync();
                if (templates.Count == 0)
                {
                    MessageBox.Show("لا توجد قوالب مراحل بعد — أنشئ قالبًا من «إدارة القوالب» في صفحة متابعة المواقع أولًا",
                        "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var combo = new ComboBox
                {
                    ItemsSource = templates,
                    DisplayMemberPath = "TemplateName",
                    SelectedValuePath = "Id",
                    SelectedIndex = 0,
                    Margin = new Thickness(0, 0, 0, 10),
                    Height = 35,
                    FontSize = 14
                };
                var okButton = new Button { Content = "إضافة المراحل", Width = 130, Height = 35, Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x27, 0xAE, 0x60)), Foreground = System.Windows.Media.Brushes.White, FontSize = 14 };
                var cancelButton = new Button { Content = "إلغاء", Width = 90, Height = 35, Margin = new Thickness(10, 0, 0, 0), FontSize = 14 };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                buttons.Children.Add(okButton);
                buttons.Children.Add(cancelButton);
                var panel = new StackPanel { Margin = new Thickness(20) };
                panel.Children.Add(new TextBlock
                {
                    Text = "اختر القالب — ستُضاف مراحله بعد مراحل المشروع الحالية (قد تتكرر أسماء مراحل موجودة):",
                    FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
                });
                panel.Children.Add(combo);
                panel.Children.Add(buttons);

                var picker = new Window
                {
                    Title = "إضافة مراحل من قالب",
                    Width = 460,
                    Height = 230,
                    FlowDirection = FlowDirection.RightToLeft,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = HostWindow,
                    ResizeMode = ResizeMode.NoResize,
                    Content = panel
                };
                okButton.Click += (_, _) => { picker.DialogResult = true; picker.Close(); };
                cancelButton.Click += (_, _) => { picker.DialogResult = false; picker.Close(); };

                if (picker.ShowDialog() != true || combo.SelectedValue is not int templateId) return;

                int sortOffset = _project.Stages.Any() ? _project.Stages.Max(st => st.SortOrder) : 0;
                var added = await templateService.CopyTemplateStagesToProjectAsync(templateId, _projectId);
                if (sortOffset > 0)
                {
                    foreach (var stage in added)
                        stage.SortOrder += sortOffset;
                    await _context.SaveChangesAsync();
                }
                await LoadProjectAsync();
                MessageBox.Show($"تمت إضافة {added.Count} مرحلة من القالب بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "الإضافة من القالب", ex.InnerException ?? ex);
            }
        }

        private async void AddDailyLogButton_Click(object sender, RoutedEventArgs e)
        {
            var addDailyLogWindow = new AddDailyLogWindow(_projectId);
            if (addDailyLogWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        // اعتماد اليومية (بند 12): أدمن/مدير بمنع اعتماد الذات،
        // والاعتماد الذاتي عند غياب معتمِد آخر بسبب مكتوب فقط —
        // الخدمة تتحقق من الغياب بنفسها وترفض إن وُجد آخر.
        private async void ApproveDailyLogButton_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is not System.Windows.Controls.Button button
                    || button.Tag is not int logId) return;
                var actor = VoiceDailyLogService.CurrentActor
                    ?? throw new VoiceDailyLogException(
                        "يلزم تسجيل الدخول لاعتماد اليومية.");
                using var context = new AppDbContext();
                var service = new VoiceDailyLogService(context);
                try
                {
                    await service.ApproveAsync(logId, actor);
                }
                catch (VoiceDailyLogException ex)
                    when (ex.Message.Contains("اعتماد ذاتي"))
                {
                    string reason = Microsoft.VisualBasic.Interaction
                        .InputBox(
                            "لا يوجد معتمِد آخر متاح. سبب الاعتماد " +
                            "الذاتي (يظهر في السجل):",
                            "اعتماد ذاتي", "");
                    if (string.IsNullOrWhiteSpace(reason)) return;
                    await service.ApproveAsync(logId, actor, reason);
                }
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "اعتماد اليومية",
                    ex.InnerException ?? ex);
            }
        }

        private async void UnapproveDailyLogButton_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is not System.Windows.Controls.Button button
                    || button.Tag is not int logId) return;
                var actor = VoiceDailyLogService.CurrentActor
                    ?? throw new VoiceDailyLogException(
                        "يلزم تسجيل الدخول لإلغاء اعتماد اليومية.");
                string reason = Microsoft.VisualBasic.Interaction.InputBox(
                    "سبب إلغاء اعتماد اليومية (يُحفظ في السجل):",
                    "إلغاء اعتماد", "");
                if (string.IsNullOrWhiteSpace(reason)) return;
                using var context = new AppDbContext();
                await new VoiceDailyLogService(context)
                    .UnapproveAsync(logId, actor, reason);
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إلغاء اعتماد اليومية",
                    ex.InnerException ?? ex);
            }
        }

        private async void AddAttachmentButton_Click(object sender, RoutedEventArgs e)
        {
            var addAttachmentWindow = new AddAttachmentWindow(_projectId);
            if (addAttachmentWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void AddNoteButton_Click(object sender, RoutedEventArgs e)
        {
            var addNoteWindow = new AddNoteWindow(_projectId);
            if (addNoteWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }


        // ---------- ملاحظات التسليم Snag (بند 10) ----------

        private System.Collections.Generic.List<SnagListItem> _snagItems =
            new();

        private async Task LoadSnagsAsync()
        {
            try
            {
                if (SnagStateFilterComboBox.Items.Count == 0)
                {
                    SnagStateFilterComboBox.ItemsSource =
                        new[] { "كل الحالات" }.Concat(SnagStates.All).ToList();
                    SnagStateFilterComboBox.SelectedIndex = 0;
                }
                using var snagContext = new AppDbContext();
                var service = new SnagService(snagContext);
                _snagItems = await service.ListAsync(_projectId);
                var summary = SnagLogic.Summarize(
                    _snagItems.Select(i => (i.Derived.State,
                        i.Note.SnagSeverity, i.Note.DueDate)).ToList(),
                    DateTime.Today);
                SnagSummaryText.Text = summary.Total == 0
                    ? "لا بنود تسليم بعد. ارصد جولة داخلية أولًا بصور «قبل» ومسؤول وموعد، ثم جولة العميل ببنود ظاهرة له."
                    : $"إجمالي {summary.Total} — مفتوح {summary.Open} " +
                      $"(مانع {summary.BlockersOpen}، متأخر {summary.Overdue}، " +
                      $"بانتظار التحقق {summary.AwaitingVerification}، " +
                      $"مؤجل باتفاق {summary.Deferred}) — " +
                      $"مغلق معتمد {summary.ClosedApproved} — " +
                      $"نسبة الإغلاق {summary.ClosurePercent:0.#}٪" +
                      (summary.BlockersOpen > 0
                          ? "\n⚠ " + SnagLogic.BlockerWarning(summary.BlockersOpen)
                          : string.Empty);
                ApplySnagFilter();
            }
            catch (Exception ex)
            {
                SnagSummaryText.Text = "تعذر تحميل بنود التسليم: " +
                    ArabicError.Format("تحميل بنود التسليم",
                        ex.InnerException ?? ex);
            }
        }

        private void ApplySnagFilter()
        {
            string? filter =
                SnagStateFilterComboBox.SelectedItem as string;
            string search = SnagSearchTextBox?.Text?.Trim() ?? string.Empty;
            SnagItemsControl.ItemsSource = _snagItems
                .Where(i => string.IsNullOrWhiteSpace(filter)
                            || filter == "كل الحالات"
                            || i.Derived.State == filter)
                .Where(i => search.Length == 0
                            || i.SummaryLine.Contains(search)
                            || (i.Note.SnagTrade?.Contains(search) ?? false)
                            || (i.Note.SnagRoundType?.Contains(search) ?? false)
                            || i.ResponsibleText.Contains(search)
                            || i.VisibilityText.Contains(search))
                .ToList();
        }

        private void SnagStateFilter_SelectionChanged(
            object sender, SelectionChangedEventArgs e) => ApplySnagFilter();

        private void SnagSearch_TextChanged(
            object sender, TextChangedEventArgs e) => ApplySnagFilter();

        private async void AddSnagButton_Click(object sender, RoutedEventArgs e)
        {
            var window = new SnagWindow(_projectId) { Owner = HostWindow };
            if (window.ShowDialog() == true)
                await LoadProjectAsync();
        }

        private async void OpenSnagButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int noteId)
            {
                var window = new SnagWindow(_projectId, noteId)
                    { Owner = HostWindow };
                if (window.ShowDialog() == true)
                    await LoadProjectAsync();
            }
        }

        private async void SnagClientReportButton_Click(
            object sender, RoutedEventArgs e) =>
            await GenerateSnagReportAsync(forClient: true);

        private async void SnagInternalReportButton_Click(
            object sender, RoutedEventArgs e) =>
            await GenerateSnagReportAsync(forClient: false);

        private async Task GenerateSnagReportAsync(bool forClient)
        {
            try
            {
                using var snagContext = new AppDbContext();
                var service = new SnagService(snagContext);
                SnagReport report;
                try
                {
                    report = await service.GenerateReportAsync(
                        _projectId, forClient, roundType: null,
                        includePhotos: true, blockerOverrideReason: null,
                        SnagActor.FromSession());
                }
                catch (SnagBlockerOverrideRequiredException ex)
                {
                    // مانع مفتوح: تحذير بتجاوز موثق لا منع صلب
                    string? reason = SnagPrompt.Ask(HostWindow,
                        "تحذير بنود مانعة مفتوحة",
                        SnagLogic.BlockerWarning(ex.BlockersOpen) + "\n\nسبب التجاوز الموثق (يُحفظ في التقرير والتدقيق):",
                        required: true);
                    if (reason == null)
                        return;
                    report = await service.GenerateReportAsync(
                        _projectId, forClient, roundType: null,
                        includePhotos: true, blockerOverrideReason: reason,
                        SnagActor.FromSession());
                }
                MessageBox.Show(HostWindow!,
                    $"وُلّد تقرير التسليم وحُفظ داخل قاعدة البيانات " +
                    $"(يسافر مع المزامنة): {report.ItemCount} بند، " +
                    $"مفتوح {report.OpenCount}، مانع مفتوح " +
                    $"{report.BlockerOpenCount}.\n" +
                    "من «التقارير المحفوظة والتوقيع» صدّر نسخته للطباعة " +
                    "واحفظ مسح توقيع العميل عليه.",
                    "قائمة التسليم", MessageBoxButton.OK,
                    MessageBoxImage.Information);
                await LoadSnagsAsync();
                await LoadChangeOrdersAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "توليد تقرير قائمة التسليم",
                    ex.InnerException ?? ex);
            }
        }

        private void SnagReportsButton_Click(object sender, RoutedEventArgs e)
        {
            new SnagReportsWindow(_projectId) { Owner = HostWindow }
                .ShowDialog();
        }

        // ---------- أوامر التغيير (بند 7) ----------

        private System.Collections.Generic.List<ChangeOrderListItem>
            _changeOrderItems = new();

        private async Task LoadChangeOrdersAsync()
        {
            try
            {
                if (ChangeOrderStateFilterComboBox.Items.Count == 0)
                {
                    ChangeOrderStateFilterComboBox.ItemsSource =
                        new[] { "كل الحالات" }
                            .Concat(ChangeOrderStates.All).ToList();
                    ChangeOrderStateFilterComboBox.SelectedIndex = 0;
                }
                using var coContext = new AppDbContext();
                var service = new ChangeOrderService(coContext);
                _changeOrderItems = await service.ListAsync(_projectId);
                var summary = ChangeOrderLogic.Summarize(
                    _changeOrderItems.Select(i => (
                        i.Derived.State, i.Totals.Net,
                        i.Order.DurationEffectDays,
                        i.Derived.HasConflictingApprovals)).ToList());
                int totalDurationDays = _changeOrderItems
                    .Sum(i => i.Order.DurationEffectDays ?? 0);
                ChangeOrderSummaryText.Text = summary.Total == 0
                    ? "لا أوامر تغيير بعد. أي عمل إضافي أو معدّل يُوثّق هنا بسعر ومدة وأتعاب ويُعتمد من العميل كتابةً قبل التنفيذ."
                    : $"إجمالي الأوامر {summary.Total} | " +
                      $"معلّق بانتظار الاعتماد {summary.Pending} " +
                      $"(صافي {summary.PendingNet:N2} ج.م) | " +
                      $"صافي المعتمد {summary.ApprovedNet:N2} ج.م | " +
                      $"أثر المدة الكلي {totalDurationDays} يوم | " +
                      $"أثر مدة المعتمد {summary.ApprovedDurationDays} يوم" +
                      (summary.ConflictCount > 0
                          ? $"\n⚠ {summary.ConflictCount} أمر باعتمادين متزامنين يحتاج حسمًا"
                          : string.Empty);
                ApplyChangeOrderFilter();
            }
            catch (Exception ex)
            {
                ChangeOrderSummaryText.Text =
                    "تعذر تحميل أوامر التغيير: " +
                    ArabicError.Format("تحميل أوامر التغيير",
                        ex.InnerException ?? ex);
            }
        }

        private void ApplyChangeOrderFilter()
        {
            string? filter =
                ChangeOrderStateFilterComboBox.SelectedItem as string;
            string search =
                ChangeOrderSearchTextBox?.Text?.Trim() ?? string.Empty;
            ChangeOrderItemsControl.ItemsSource = _changeOrderItems
                .Where(i => string.IsNullOrWhiteSpace(filter)
                            || filter == "كل الحالات"
                            || i.Derived.State == filter)
                .Where(i => search.Length == 0
                            || i.SummaryLine.Contains(search)
                            || i.Order.Title.Contains(search))
                .ToList();
        }

        private void ChangeOrderStateFilter_SelectionChanged(
            object sender, SelectionChangedEventArgs e) =>
            ApplyChangeOrderFilter();

        private void ChangeOrderSearch_TextChanged(
            object sender, TextChangedEventArgs e) =>
            ApplyChangeOrderFilter();

        private async void AddChangeOrderButton_Click(
            object sender, RoutedEventArgs e)
        {
            var window = new ChangeOrderWindow(_projectId)
                { Owner = HostWindow };
            window.ShowDialog();
            await LoadProjectAsync();
        }

        private async void OpenChangeOrderButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int orderId)
            {
                var window = new ChangeOrderWindow(
                    _projectId, orderId) { Owner = HostWindow };
                window.ShowDialog();
                await LoadProjectAsync();
            }
        }

        // ---------- مستخلصات مقاولين BOQ (بند 8) ----------

        private System.Collections.Generic.List<BoqAgreementListItem>
            _boqAgreementItems = new();

        private async Task LoadBoqAgreementsAsync()
        {
            try
            {
                using var boqContext = new AppDbContext();
                var service = new ContractorBoqService(boqContext);
                _boqAgreementItems =
                    (await service.ListAgreementsAsync(_projectId))
                    .ToList();
                BoqSummaryText.Text = _boqAgreementItems.Count == 0
                    ? "لا اتفاقات مقاول بجدول كميات بعد. الاتفاق بشروط احتجاز ودفعة صريحة وبنود مسعّرة، والمستخلص قياس تراكمي باعتماد وفاتورة مستقلة بالإجمالي واحتجاز منفصل."
                    : $"اتفاقات {_boqAgreementItems.Count} | " +
                      $"مستحق الآن {_boqAgreementItems.Sum(i => i.Summary.PayableNowBeforePayments):N2} ج.م | " +
                      $"مسدد مربوط {_boqAgreementItems.Sum(i => i.Summary.CertificatePaymentsAllocatedAmount):N2} | " +
                      $"متبقٍّ الآن {_boqAgreementItems.Sum(i => i.Summary.RemainingPayableNowAmount):N2} | " +
                      $"محتجَز باقٍ {_boqAgreementItems.Sum(i => i.Summary.RetentionHeldAmount):N2} ج.م";
                ApplyBoqFilter();
            }
            catch (Exception ex)
            {
                BoqSummaryText.Text =
                    "تعذر تحميل مستخلصات المقاولين: " +
                    ArabicError.Format("تحميل مستخلصات المقاولين",
                        ex.InnerException ?? ex);
            }
        }

        private void ApplyBoqFilter()
        {
            string search =
                BoqSearchTextBox?.Text?.Trim() ?? string.Empty;
            BoqAgreementItemsControl.ItemsSource = _boqAgreementItems
                .Where(i => search.Length == 0
                            || i.SummaryLine.Contains(search)
                            || i.Agreement.Title.Contains(search)
                            || i.ContractorName.Contains(search))
                .ToList();
        }

        private void BoqSearch_TextChanged(
            object sender, TextChangedEventArgs e) =>
            ApplyBoqFilter();

        private async void AddBoqAgreementButton_Click(
            object sender, RoutedEventArgs e)
        {
            var window = new ContractorBoqWindow(_projectId)
                { Owner = HostWindow };
            window.ShowDialog();
            await LoadProjectAsync();
        }

        private async void OpenBoqAgreementButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int agreementId)
            {
                var window = new ContractorBoqWindow(
                    _projectId, agreementId) { Owner = HostWindow };
                window.ShowDialog();
                await LoadProjectAsync();
            }
        }

        private async void EditNoteButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int noteId)
            {
                var editNoteWindow = new AddNoteWindow(_projectId, noteId);
                if (editNoteWindow.ShowDialog() == true)
                {
                    await LoadProjectAsync();
                }
            }
        }

        /// <summary>علامة إظهار الصورة في تقرير العميل — اختيار صريح يحل محل التلقائي.</summary>
        private async void PhotoShowInReportCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox checkBox || checkBox.Tag is not int attachmentId)
                return;
            try
            {
                var attachment = await _context.SiteAttachments
                    .FirstOrDefaultAsync(a => a.Id == attachmentId);
                if (attachment == null) return;
                attachment.ShowInClientReport = checkBox.IsChecked;
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ اختيار الصورة", ex.InnerException ?? ex);
                await LoadProjectAsync();
            }
        }

        private async void EditButton_Click(object sender, RoutedEventArgs e)
        {
            if (!Services.PermissionService.RequireOrWarn(
                    Services.AppPermission.Edit, HostWindow))
                return;
            var editWindow = new CreateSiteProjectWindow(_project);
            if (editWindow.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void ArchiveButton_Click(object sender, RoutedEventArgs e)
        {
            if (!Services.PermissionService.RequireOrWarn(
                    Services.AppPermission.Edit, HostWindow))
                return;
            bool unarchive = _project.IsArchived;
            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask(unarchive ? "إلغاء أرشفة هذا المشروع وإعادته لقائمة المواقع؟" : "هل أنت متأكد من أرشفة هذا المشروع؟ سيختفي من قائمة المواقع (يمكن إظهاره بخيار «إظهار المؤرشفة»).", "تأكيد");
            if (result)
            {
                try
                {
                    if (unarchive)
                    {
                        var project = await _context.SiteProjects.FindAsync(_projectId);
                        if (project != null)
                        {
                            project.IsArchived = false;
                            project.ArchivedAt = null;
                            project.UpdatedAt = DateTime.UtcNow;
                            await _context.SaveChangesAsync();
                        }
                    }
                    else
                    {
                        await _projectService.ArchiveProjectAsync(_projectId);
                    }
                    MessageBox.Show(unarchive ? "تم إلغاء الأرشفة بنجاح" : "تم أرشفة المشروع بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    await LoadProjectAsync();
                }
                catch (Exception ex)
                {
                    ArabicError.Show(HostWindow, "أرشفة المشروع أو إلغاء أرشفته", ex.InnerException ?? ex);
                }
            }
        }

        private void ProjectPartnersButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PartnersPage.RequireManager(HostWindow))
                return;
            if (RequestRoute(W4RouteRequestedEventArgs.ForProject(
                    W4RouteKeys.Partners, _projectId)))
                return;
            // تنقل لصفحة الشركاء مفلترة بالمشروع الحالي (تبويب العضوية)
            Services.WindowStateService.Navigate(HostWindow, new PartnersPage(_projectId));
        }

        private void PrintReportButton_Click(object sender, RoutedEventArgs e)
        {
            if (RequestRoute(W4RouteRequestedEventArgs.ForProject(
                    W4RouteKeys.SiteReports, _projectId)))
                return;
            // فتح نافذة التقارير مع تحديد المشروع الحالي فعلًا (بالمعرّف، حتى قبل اكتمال تحميله)
            var reportsWindow = new SiteReportsWindow(_projectId);
            reportsWindow.Owner = HostWindow;
            reportsWindow.ShowDialog();
        }

        private void OpenAttachmentButton_Click(object sender, RoutedEventArgs e)
        {
            string? filePath = null;

            // محاولة الحصول على مسار الملف من أي عنصر
            if (sender is Button button && button.Tag is string buttonPath)
            {
                filePath = buttonPath;
            }
            else if (sender is Border border && border.Tag is string borderPath)
            {
                filePath = borderPath;
            }
            else if (sender is Image image && image.Tag is string imagePath)
            {
                filePath = imagePath;
            }

            if (string.IsNullOrEmpty(filePath))
                return;

            try
            {
                if (!System.IO.File.Exists(filePath))
                {
                    MessageBox.Show("الملف غير موجود على القرص — قد يكون نُقل أو حُذف. أعد إرفاقه أو تحقق من مكانه.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // مرفق قديم خارج القائمة البيضاء (تنفيذي/سكربت/
                // ماكرو/رابط/أرشيف/HTML/SVG): لا يُفتح ولا
                // يُشغَّل بـUseShellExecute أبدًا — تنزيل فقط
                // (نسخ لملف يختاره المستخدم) بعد تحذير صريح.
                // الفحص على مسار القرص نفسه الذي كان سيُنفَّذ،
                // لا على اسم العرض في القاعدة.
                if (!SiteAttachmentService.IsSafeToOpen(filePath))
                {
                    string displayName = System.IO.Path.GetFileName(filePath);
                    if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask($"المرفق «{displayName}» ليس صورة أو PDF أو مستندًا آمنًا، " + "لذلك لن يفتحه البرنامج أو يشغّله حمايةً للجهاز.\n\n" + "هل تريد تنزيله فقط إلى ملف تختاره؟ لا تشغّله إلا إن كنت " + "متأكدًا تمامًا من مصدره.", "تحذير: مرفق غير آمن للفتح"))
                        return;

                    var saveDialog = new Microsoft.Win32.SaveFileDialog
                    {
                        // اسم مقترح بلا بادئة Guid التخزين إن وُجدت
                        FileName = displayName.Length > 37 &&
                                   displayName[36] == '_' &&
                                   Guid.TryParse(displayName[..36], out _)
                            ? displayName[37..]
                            : displayName,
                        Title = "تنزيل المرفق"
                    };
                    if (saveDialog.ShowDialog() != true)
                        return;
                    System.IO.File.Copy(filePath, saveDialog.FileName, overwrite: true);
                    MessageBox.Show("نُزّل المرفق بنجاح. لم يشغّله البرنامج.",
                        "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح الملف", ex.InnerException ?? ex);
            }
        }

        private async void DeleteAttachmentButton_Click(object sender, RoutedEventArgs e)
        {
            // حارس قبل التأكيد وأي أثر: حذف المرفقات للمدير فقط
            if (!Services.PermissionService.RequireOrWarn(
                    Services.AppPermission.Delete, HostWindow)) return;
            var button = sender as Button;
            if (button != null && button.Tag is int attachmentId)
            {
                var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من حذف هذا المرفق؟", "تأكيد الحذف", yesText: "نعم، احذف");
                if (result)
                {
                    try
                    {
                        // عبر الخدمة حتى يُحذف الملف المصغّر أيضًا لا الملف الأصلي فقط.
                        // المعاينة لا تقفل الملف (محوّل OnLoad)، والخدمة تفحص
                        // القفل قبل أي حذف وتعيد ما بقي على القرص بصدق.
                        var deletion = await _attachmentService.DeleteAttachmentAsync(attachmentId);
                        // تحديث القائمة فورًا قبل أي رسالة: البطاقة تختفي
                        // إن حُذف السجل، وتبقى إن رُفض الحذف لقفل الملف.
                        await LoadProjectAsync();
                        if (deletion.FullyDeleted)
                        {
                            MessageBox.Show("تم حذف المرفق بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                        else
                        {
                            MessageBox.Show(
                                "حُذف سجل المرفق، لكن بقي على القرص:\n" +
                                string.Join("\n", deletion.RemainingFiles.Select(
                                    r => $"{r.Path}\n({r.Reason})")),
                                "حذف جزئي", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                    }
                    catch (Exception ex)
                    {
                        // القائمة تعكس الواقع فورًا حتى عند الرفض/الفشل
                        // (كان الفشل يترك بطاقة لسجل محذوف أو العكس).
                        await LoadProjectAsync();
                        ArabicError.Show(HostWindow, "حذف المرفق", ex.InnerException ?? ex);
                    }
                }
            }
        }

        // ===================== تبويب مصروفات المشروع والأتعاب [W3] =====================

        private async Task LoadExpensesAndFeesAsync()
        {
            try
            {
                // قيم جديدة دائمًا: نوافذ الإدخال تحفظ عبر سياقات أخرى
                _tabContext.ChangeTracker.Clear();

                var expenses = await _expenseService.GetProjectExpensesAsync(_projectId);
                ExpensesDataGrid.ItemsSource = expenses.Select(e => new ProjectExpenseRow
                {
                    Expense = e,
                    Date = e.Date,
                    Description = e.Description,
                    Category = e.Category,
                    KindDisplay = e.ExpenseKind == SiteExpenseKind.PassThrough ? "مبالغ نيابةً عن العميل" : "تكلفة مشروع",
                    PaidByDisplay = e.PaidBy == SiteExpensePaidBy.ClientDirect ? "العميل بنفسه" : "المكتب",
                    Amount = e.Amount,
                    StageName = e.Stage?.StageName ?? "—",
                    IncludeInFeeBase = e.IncludeInFeeBase
                }).ToList();

                ExpensesSummaryText.Text = $"إجمالي مصروفات المشروع: {expenses.Sum(e => e.Amount):N2}  |  عدد المصروفات: {expenses.Count}";

                SupervisionFeeSummary? summary = null;
                System.Collections.Generic.Dictionary<int, decimal> fixedShares = new();
                if (_project.SupervisionContractId.HasValue)
                {
                    try
                    {
                        summary = await _feeService.GetContractFeeSummaryAsync(_project.SupervisionContractId.Value);
                        string kindDisplay = summary.Kind switch
                        {
                            SupervisionContractKind.Percentage => "نسبة مئوية",
                            SupervisionContractKind.FixedAmount => "مبلغ ثابت",
                            SupervisionContractKind.Service => "خدمة",
                            _ => "غير محدد"
                        };
                        FeesSummaryText.Text =
                            $"عقد الإشراف: {kindDisplay}  |  المتفق عليه: {(summary.AgreedFees.HasValue ? summary.AgreedFees.Value.ToString("N2") : "—")}" +
                            $"  |  المستحق حتى الآن: {summary.AccruedFees:N2}  |  المحصّل: {summary.CollectedFees:N2}  |  المتبقي: {summary.RemainingFees:N2}" +
                            $"  |  مدفوع نيابةً عن العميل: {summary.RecoverablePaid:N2}  |  مسترد منه: {summary.RecoverableCollected:N2}  |  متبقٍ للاسترداد: {summary.RecoverableRemaining:N2}";

                        if (summary.Kind == SupervisionContractKind.FixedAmount && summary.AgreedFees.HasValue)
                        {
                            fixedShares = _feeService.ComputeFixedShares(_project, summary.AgreedFees.Value);
                        }
                    }
                    catch (Exception ex)
                    {
                        FeesSummaryText.Text = ArabicError.Format("تحميل ملخص أتعاب عقد الإشراف", ex.InnerException ?? ex);
                    }
                }
                else
                {
                    FeesSummaryText.Text = "لا يوجد عقد إشراف مرتبط بهذا المشروع — المصروفات تُسجَّل دون أي استحقاق أتعاب";
                }

                var leafStages = SupervisionFeeService.GetLeafStages(_project.Stages).OrderBy(s => s.SortOrder).ToList();
                StageFeesDataGrid.ItemsSource = leafStages.Select(s => new StageFeeRow
                {
                    StageId = s.Id,
                    StageName = s.StageName,
                    ProgressPercentage = s.ProgressPercentage,
                    FixedShareDisplay = fixedShares.TryGetValue(s.Id, out var share) ? share.ToString("N2") : "—",
                    Accrued = summary != null && summary.AccruedPerStage.TryGetValue(s.Id, out var accrued) ? accrued : 0m,
                    IsInContractScope = s.IsInContractScope,
                    FixedFeeShareOverrideText = s.FixedFeeShareOverride?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty
                }).ToList();

                // مقارنة التقديري بالفعلي لكل مرحلة (بند 3): الفعلي
                // من مصروفات المشروع المرتبطة بالمراحل كما هي، بلا
                // أي تغيير في البيانات، وتنبيه واضح عند الاقتراب/التجاوز.
                // التقديري المعدل بأوامر التغيير المعتمدة فقط (بند 7)
                System.Collections.Generic.Dictionary<int, decimal>
                    approvedChangeOrders;
                using (var coContext = new AppDbContext())
                {
                    approvedChangeOrders = await new ChangeOrderService(
                        coContext).ApprovedNetByStageAsync(_projectId);
                }
                var budget = StageBudgetLogic.Build(
                    _project.Stages, expenses, approvedChangeOrders);
                StageBudgetDataGrid.ItemsSource = budget.Rows;
                StageBudgetAlertText.Text = budget.AlertText;
                StageBudgetAlertBorder.Background = new System.Windows.Media.SolidColorBrush(
                    budget.OverBudgetCount > 0
                        ? System.Windows.Media.Color.FromRgb(0xFD, 0xEC, 0xEA)
                        : budget.NearLimitCount > 0
                            ? System.Windows.Media.Color.FromRgb(0xFF, 0xF4, 0xE0)
                            : System.Windows.Media.Color.FromRgb(0xF8, 0xF9, 0xFA));
                StageBudgetAlertBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(
                    budget.OverBudgetCount > 0
                        ? System.Windows.Media.Color.FromRgb(0xE7, 0x4C, 0x3C)
                        : budget.NearLimitCount > 0
                            ? System.Windows.Media.Color.FromRgb(0xF3, 0x9C, 0x12)
                            : System.Windows.Media.Color.FromRgb(0xE0, 0xE0, 0xE0));
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحميل مصروفات المشروع", ex.InnerException ?? ex);
            }
        }

        private async void OpenMaterialWindowAsync(MaterialWindowMode mode)
        {
            int? reservationId = null;
            if (mode != MaterialWindowMode.Create)
            {
                if (MaterialsDataGrid.SelectedItem is not MaterialReservationBalance selected)
                {
                    MessageBox.Show("اختر حجز خامة أولًا", "تنبيه",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                reservationId = selected.ReservationId;
            }
            var window = new MaterialReservationWindow(_projectId, mode, reservationId)
                { Owner = HostWindow };
            if (window.ShowDialog() == true)
                await LoadProjectAsync();
        }
        private void AddMaterialReservationButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Create);
        private void MaterialPaymentButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Payment);
        private void MaterialReceiptButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Receipt);
        private void MaterialConsumeButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Consume);
        private void MaterialReceiveConsumeButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.ReceiveAndConsume);
        private void MaterialWasteButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Waste);
        private void MaterialReturnButton_Click(object sender, RoutedEventArgs e)
            => OpenMaterialWindowAsync(MaterialWindowMode.Return);
        private async void MaterialReportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var report = await _materialService.BuildProjectReportAsync(_projectId);
                new MaterialReportWindow(report) { Owner = HostWindow }.ShowDialog();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تقرير حجوزات الخامات", ex.InnerException ?? ex);
            }
        }

        private async void AddExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            var window = new SiteExpenseWindow(_projectId) { Owner = HostWindow };
            if (window.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void EditExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            if (ExpensesDataGrid.SelectedItem is not ProjectExpenseRow selected)
            {
                MessageBox.Show("الرجاء اختيار مصروف للتعديل", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var window = new SiteExpenseWindow(_projectId, selected.Expense) { Owner = HostWindow };
            if (window.ShowDialog() == true)
            {
                await LoadProjectAsync();
            }
        }

        private async void DeleteExpenseButton_Click(object sender, RoutedEventArgs e)
        {
            // حارس قبل التأكيد وعكس الاستحقاق: حذف المصروفات للمدير فقط
            if (!Services.PermissionService.RequireOrWarn(
                    Services.AppPermission.Delete, HostWindow)) return;
            if (ExpensesDataGrid.SelectedItem is not ProjectExpenseRow selected)
            {
                MessageBox.Show("الرجاء اختيار مصروف للحذف", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف المصروف «{selected.Description}» بمبلغ {selected.Amount:N2}؟\nسيتم عكس أي استحقاق أتعاب مترتب عليه تلقائيًا.", "تأكيد الحذف", yesText: "نعم، احذف");
            if (!result) return;

            try
            {
                await _expenseService.DeleteExpenseAsync(selected.Expense.Id);
                MessageBox.Show("تم حذف المصروف بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف المصروف", ex.InnerException ?? ex);
            }
        }

        private async void StageScopeCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (_isSavingStageFee) return;
            if (sender is not CheckBox checkBox || checkBox.Tag is not int stageId) return;

            _isSavingStageFee = true;
            try
            {
                bool inScope = checkBox.IsChecked ?? true;
                var stage = await _tabContext.SiteProjectStages.FirstOrDefaultAsync(s => s.Id == stageId);
                if (stage != null && stage.IsInContractScope != inScope)
                {
                    stage.IsInContractScope = inScope;
                    await _tabContext.SaveChangesAsync();
                    // مصالحة الاستحقاقات: إخراج مرحلة من النطاق يصفّي استحقاقها، وإعادتها تعيد حسابه
                    await _feeService.ReconcileProjectFixedAccrualsAsync(_projectId);
                }
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ نطاق المرحلة", ex.InnerException ?? ex);
                await LoadProjectAsync();
            }
            finally
            {
                _isSavingStageFee = false;
            }
        }

        private async void StageFeesDataGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            _inlineEditInProgress = false;
            if (_isSavingStageFee) return;
            if (e.Column.Header?.ToString() != "نصيب يدوي") return;
            if (e.Row.Item is not StageFeeRow row) return;
            if (e.EditingElement is not TextBox textBox) return;

            string text = textBox.Text?.Trim() ?? string.Empty;
            decimal? newOverride = null;
            if (!string.IsNullOrEmpty(text))
            {
                if (!decimal.TryParse(text, out decimal parsed) || parsed < 0)
                {
                    MessageBox.Show("النصيب اليدوي يجب أن يكون رقمًا صحيحًا (أو فارغًا لإلغائه والعودة للتوزيع بالوزن)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    e.Cancel = true;
                    _inlineEditInProgress = true;
                    return;
                }
                newOverride = parsed;
            }

            _isSavingStageFee = true;
            try
            {
                var stage = await _tabContext.SiteProjectStages.FirstOrDefaultAsync(s => s.Id == row.StageId);
                if (stage != null && stage.FixedFeeShareOverride != newOverride)
                {
                    stage.FixedFeeShareOverride = newOverride;
                    await _tabContext.SaveChangesAsync();
                    // الأنصبة المجمّدة للمراحل المستحقة لا تتغير بأثر رجعي؛ المصالحة تطبّق النطاق والتصفية فقط
                    await _feeService.ReconcileProjectFixedAccrualsAsync(_projectId);
                }
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ النصيب اليدوي", ex.InnerException ?? ex);
                await LoadProjectAsync();
            }
            finally
            {
                _isSavingStageFee = false;
            }
        }

        private async void StageBudgetDataGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            _inlineEditInProgress = false;
            if (_isSavingStageBudget) return;
            if (e.Column.Header?.ToString() != "الميزانية التقديرية") return;
            if (e.Row.Item is not StageBudgetRow row) return;
            if (e.EditingElement is not TextBox textBox) return;

            string text = textBox.Text?.Trim() ?? string.Empty;
            decimal? newBudget = null;
            if (!string.IsNullOrEmpty(text))
            {
                if (!decimal.TryParse(text, out decimal parsed) || parsed < 0)
                {
                    MessageBox.Show("الميزانية التقديرية يجب أن تكون رقمًا صحيحًا غير سالب (أو فارغة لإلغائها)", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    e.Cancel = true;
                    _inlineEditInProgress = true;
                    return;
                }
                newBudget = parsed;
            }

            _isSavingStageBudget = true;
            try
            {
                var stage = await _tabContext.SiteProjectStages.FirstOrDefaultAsync(s => s.Id == row.StageId);
                if (stage != null && stage.EstimatedBudget != newBudget)
                {
                    stage.EstimatedBudget = newBudget;
                    stage.LastUpdatedAt = DateTime.UtcNow;
                    await _tabContext.SaveChangesAsync();
                }
                // إعادة التحميل تعيد حساب الفعلي والانحراف والتنبيه فورًا
                await LoadProjectAsync();
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ الميزانية التقديرية", ex.InnerException ?? ex);
                await LoadProjectAsync();
            }
            finally
            {
                _isSavingStageBudget = false;
            }
        }
    }

    /// <summary>صف عرض مصروف مشروع في تبويب المصروفات والأتعاب.</summary>
    public class ProjectExpenseRow
    {
        public SiteProjectExpense Expense { get; set; } = null!;
        public DateTime Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string KindDisplay { get; set; } = string.Empty;
        public string PaidByDisplay { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string StageName { get; set; } = string.Empty;
        public bool IncludeInFeeBase { get; set; }
    }

    /// <summary>صف عرض أتعاب مرحلة نهائية في تبويب المصروفات والأتعاب.</summary>
    public class StageFeeRow
    {
        public int StageId { get; set; }
        public string StageName { get; set; } = string.Empty;
        public decimal ProgressPercentage { get; set; }
        public string FixedShareDisplay { get; set; } = "—";
        public decimal Accrued { get; set; }
        public bool IsInContractScope { get; set; }
        public string FixedFeeShareOverrideText { get; set; } = string.Empty;
    }
}
