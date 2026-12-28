using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Media;
using System.Globalization;
using System.Windows.Data;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.SiteManagement;
using WorkflowEntity = SimpleAccountingAppNew.Models.Workflow.Workflow;

using SimpleAccountingAppNew.Views.Ui;
namespace SimpleAccountingAppNew.Views.Workflow
{
    public class CompletedStatusConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value?.ToString() == "مكتملة" ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public partial class WorkflowDetailsContent : UserControl,
        IUnsavedChangesSource, IShellPageLifecycle
    {
        private readonly AppDbContext _context;

        private readonly WorkflowService _workflowService;

        private readonly WorkflowProgressService _progressService;

        private readonly WorkflowMovementService _movementService;

        private int _workflowId;

        private WorkflowEntity? _workflow;

        private Dictionary<int, string> _originalStatuses = new Dictionary<int, string>();

        private bool _initialLoadDone;

        private bool _disposed;

        private bool _closed;

        private bool _licenseDirty;

        private string _licenseSnapshot = string.Empty;

        private bool _leavePrompting;

        /// <summary>معرف المعاملة المعروضة حاليًا.</summary>
        public int CurrentWorkflowId => _workflowId;

        /// <summary>طلب مسار (عقد W4) — الرجوع عبر CloseRequested.</summary>
        public event EventHandler<W4RouteRequestedEventArgs>?
            RouteRequested;

        /// <summary>هل المحتوى معروض داخل Shell؟</summary>
        public bool IsHostedInShell { get; private set; }

        private Window? HostWindow => Window.GetWindow(this);

        /// <summary>طلب رجوع من المحتوى: Shell يرجع بالمسار، والغلاف يغلق نافذته.</summary>
        public event EventHandler? CloseRequested;

        /// <summary>استضافة Shell: زر الرجوع يبقى ويطلب الرجوع من المضيف بدل إغلاق نافذة.</summary>
        public void SetHostedInShell(bool hosted) => IsHostedInShell = hosted;

        /// <summary>تحديث صريح عند تفعيل المسار.</summary>
        public async System.Threading.Tasks.Task RefreshAsync()
        {
            // تحديث التفعيل لا يدهس مسودة رخصة/خطوة لم تُحفظ؛
            // حارس المغادرة عند المضيف يقرر الحفظ/التجاهل أولًا.
            if (_disposed || HasUnsavedChanges)
                return;
            _initialLoadDone = true;
            await LoadWorkflowAsync();
        }

        /// <summary>
        /// تهيئة نسخة معاد استعمالها على معاملة أخرى: تفتح
        /// المعاملة الصحيحة، ولا تدهس مسودة رخصة/خطوة — حارس
        /// مغادرة أولًا وإن اختار البقاء تبقى الحالية كما هي.
        /// </summary>
        public async System.Threading.Tasks.Task InitializeWorkflowAsync(int workflowId)
        {
            if (workflowId == _workflowId && _initialLoadDone)
            {
                await RefreshAsync();
                return;
            }
            if (HasUnsavedChanges && !await ConfirmLeaveAsync())
                return;
            _workflowId = workflowId;
            _licenseCompletionAsked = false;
            _originalStatuses.Clear();
            _initialLoadDone = true;
            await LoadWorkflowAsync();
        }

        // دورة حياة Shell: workflowId من المعاملات يفتح المعاملة
        // نفسها؛ لا نية إضافة هنا (خطوة/مرحلة بأزرارها داخلها).
        public void OnShellInitialize(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            int? workflowId = parameters.GetInt(
                ShellParameterKeys.WorkflowId);
            if (workflowId.HasValue && workflowId.Value > 0)
                _workflowId = workflowId.Value;
            if (_workflowId <= 0)
            {
                AppDialogs.Show(
                    "لم تُحدَّد معاملة لفتحها — اختر معاملة من قائمة المعاملات.",
                    "تفاصيل المعاملة", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                RequestClose();
                return;
            }
            if (!_initialLoadDone)
            {
                _initialLoadDone = true;
                _ = LoadWorkflowAsync();
            }
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            SetHostedInShell(true);
            int? workflowId = parameters.GetInt(
                ShellParameterKeys.WorkflowId);
            if (workflowId.HasValue && workflowId.Value > 0
                && workflowId.Value != _workflowId)
                _ = InitializeWorkflowAsync(workflowId.Value);
            else
                _ = RefreshAsync();
        }

        public void OnShellDispose() => DisposeContent();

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

        // بوابات واجهة: إضافة=Create، تحرير/إغلاق/ترتيب=Edit، حذف=Delete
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

        // مسودة حقيقية: حقول رخصة لم تُحفظ، أو كيانات خطوة معدّلة
        // لم يصل حفظها الفوري بعد. بقية الإجراءات تحفظ فورًا/بحوارات.
        public bool HasUnsavedChanges =>
            _licenseDirty || _context.ChangeTracker.HasChanges();

        public string UnsavedChangesTitle => "تفاصيل المعاملة";

        public async System.Threading.Tasks.Task<bool> SaveUnsavedChangesAsync()
        {
            try
            {
                if (_licenseDirty
                    && !await SaveIssuedLicenseAsync(showSuccess: false))
                    return false;
                if (_context.ChangeTracker.HasChanges())
                {
                    await _context.SaveChangesAsync();
                    await _progressService.UpdateWorkflowProgressAsync(_workflowId);
                }
                return !HasUnsavedChanges;
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ تغييرات المعاملة",
                    ex.InnerException ?? ex);
                return false;
            }
        }

        public void DiscardUnsavedChanges()
        {
            RefreshIssuedLicenseSection();
            _context.ChangeTracker.Clear();
            _ = LoadWorkflowAsync();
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
            Loaded -= WorkflowDetailsWindow_Loaded;
            LicenseNumberTextBox.TextChanged -= LicenseField_Changed;
            LicenseDurationTextBox.TextChanged -= LicenseField_Changed;
            LicenseIssueDatePicker.SelectedDateChanged -= LicenseField_Changed;
            LicenseExpiryDatePicker.SelectedDateChanged -= LicenseField_Changed;
            RouteRequested = null;
            CloseRequested = null;
            _context.Dispose();
        }

        private void RequestClose()
        {
            if (IsHostedInShell)
                CloseRequested?.Invoke(this, EventArgs.Empty);
            else if (HostWindow != null)
                SafeWindowOps.TryClose(HostWindow);
        }

        private string CurrentLicenseSnapshot() => string.Join("|",
            LicenseNumberTextBox.Text.Trim(),
            LicenseIssueDatePicker.SelectedDate?.ToString("yyyy-MM-dd") ?? "",
            LicenseDurationTextBox.Text.Trim(),
            LicenseExpiryDatePicker.SelectedDate?.ToString("yyyy-MM-dd") ?? "");

        private void LicenseField_Changed(object sender, EventArgs e)
        {
            _licenseDirty = CurrentLicenseSnapshot() != _licenseSnapshot;
        }

        /// <summary>منشئ بلا معرف: يتبعه OnShellInitialize/InitializeWorkflowAsync بالمعرف.</summary>
        public WorkflowDetailsContent() : this(0)
        {
        }

        public WorkflowDetailsContent(int workflowId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _workflowService = new WorkflowService(_context);
            _progressService = new WorkflowProgressService(_context);
            _movementService = new WorkflowMovementService(_context);
            _workflowId = workflowId;

            LicenseNumberTextBox.TextChanged += LicenseField_Changed;
            LicenseDurationTextBox.TextChanged += LicenseField_Changed;
            LicenseIssueDatePicker.SelectedDateChanged += LicenseField_Changed;
            LicenseExpiryDatePicker.SelectedDateChanged += LicenseField_Changed;
            Loaded += WorkflowDetailsWindow_Loaded;
        }

        private async void WorkflowDetailsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_disposed || _initialLoadDone || _workflowId <= 0)
                return;
            _initialLoadDone = true;
            await LoadWorkflowAsync();
        }

        private async System.Threading.Tasks.Task LoadWorkflowAsync()
        {
            try
            {
                _workflow = await _workflowService.GetWorkflowByIdAsync(_workflowId);
                if (_closed)
                    return;

                if (_workflow == null)
                {
                    AppDialogs.Show("المعاملة غير موجودة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    RequestClose();
                    return;
                }

                // عرض معلومات المعاملة
                TitleText.Text = _workflow.Title;
                ClientText.Text = _workflow.Client.OwnerName;
                ProgressBar.Value = (double)_workflow.ProgressPercentage;
                ProgressPercentageText.Text = $"{_workflow.ProgressPercentage:F1}%";

                // حساب عدد الخطوات المكتملة والكل
                var allSteps = _workflow.Stages.SelectMany(s => s.Steps)
                    .Where(s => !s.IsCancelled && s.Status != "متخطاة" && s.Status != "ملغاة").ToList();
                var completedSteps = allSteps.Count(s => s.Status == "مكتملة");
                ProgressCountText.Text = $"{completedSteps}/{allSteps.Count}";

                // حساب أيام المعاملة (من CreatedAt حتى اليوم)
                var workflowDays = (DateTime.Today - _workflow.CreatedAt.Date).Days;
                WorkflowDaysText.Text = $"{workflowDays}";

                // عرض الخطوة الحالية مع شارة الحالة
                var currentStep = _workflow.Stages.OrderBy(st => st.SortOrder)
                    .SelectMany(st => st.Steps.OrderBy(s => s.SortOrder))
                    .FirstOrDefault(s => s.Status == "قيد التنفيذ" || s.Status == "تم التقديم" || s.Status == "قيد المراجعة" || s.Status == "مطلوب استيفاء");

                if (currentStep != null)
                {
                    CurrentStepText.Text = currentStep.Name;
                    CurrentStepStatusText.Text = $"({currentStep.Status})";
                }
                else
                {
                    // عرض أول خطوة لم تبدأ
                    var firstNotStarted = _workflow.Stages.OrderBy(st => st.SortOrder)
                        .SelectMany(st => st.Steps.OrderBy(s => s.SortOrder))
                        .FirstOrDefault(s => s.Status == "لم تبدأ");
                    CurrentStepText.Text = firstNotStarted?.Name ?? "لا توجد خطوات";
                    CurrentStepStatusText.Text = firstNotStarted != null ? "(لم تبدأ)" : "";
                }

                // عرض المراحل والخطوات - ترتيب حسب SortOrder
                foreach (var stage in _workflow.Stages)
                {
                    stage.Steps = stage.Steps.OrderBy(s => s.SortOrder).ToList();
                }
                StagesItemsControl.ItemsSource = _workflow.Stages.OrderBy(s => s.SortOrder).ToList();

                // تحميل المراحل في ComboBox لاختيار المرحلة عند إضافة خطوة جديدة
                StageSelectorComboBox.ItemsSource = _workflow.Stages.OrderBy(s => s.SortOrder).ToList();
                StageSelectorComboBox.DisplayMemberPath = "Name";
                StageSelectorComboBox.SelectedValuePath = "Id";
                if (_workflow.Stages.Any())
                {
                    StageSelectorComboBox.SelectedIndex = 0;
                }

                // تخزين الحالات الأصلية
                _originalStatuses.Clear();
                foreach (var stage in _workflow.Stages)
                {
                    foreach (var step in stage.Steps)
                    {
                        _originalStatuses[step.Id] = step.Status;
                    }
                }

                // تحديث أزرار التحكم
                UpdateControlButtons();

                // قسم الرخصة الصادرة (بند 18)
                RefreshIssuedLicenseSection();

                // تحميل سجل الحركات
                var movements = await _movementService.GetWorkflowMovementsAsync(_workflowId);
                MovementsItemsControl.ItemsSource = movements.OrderByDescending(m => m.OccurredAt).ToList();

                // رسم المخطط الزمني
                var ganttSteps = _workflow.Stages.SelectMany(s => s.Steps).ToList();
                DrawGanttChart(ganttSteps);
            }
            catch (Exception ex)
            {
                if (_closed)
                    App.LogException(ex, "WorkflowDetails.Load");
                else
                    ArabicError.Show(HostWindow, "تحميل المعاملة", ex.InnerException ?? ex);
            }
        }

        private void UpdateControlButtons()
        {
            if (_workflow.Status == "نشطة")
            {
                CloseWorkflowButton.Visibility = Visibility.Visible;
                ReopenWorkflowButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                CloseWorkflowButton.Visibility = Visibility.Collapsed;
                ReopenWorkflowButton.Visibility = Visibility.Visible;
            }
        }

        // ===== الرخصة الصادرة (بند 18) =====
        // حقول LicenseDetail كانت بالنموذج بلا شاشة ولا تنبيه.
        // القسم يظهر لطلب ترخيص فقط (نوعه «ترخيص» أو له تفاصيل
        // رخصة)، والانتهاء يُشتق من الإصدار + المدة (افتراضي
        // المكتب من الإعدادات، وتجاوز لكل رخصة) ما لم يُكتب صراحة.

        private bool _licenseCompletionAsked;

        private bool IsLicenseWorkflow =>
            _workflow != null &&
            (_workflow.WorkflowType?.Name == "ترخيص" || _workflow.LicenseDetail != null);

        private int SettingValidityMonths =>
            LicenseExpiryLogic.NormalizeSettingMonths(
                SettingsManager.CurrentSettings?.LicenseValidityMonths);
    }
}
