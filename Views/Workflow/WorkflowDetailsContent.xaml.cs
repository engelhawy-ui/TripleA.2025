using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>هل المحتوى معروض داخل Shell (لا نافذة كلاسيكية)؟</summary>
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
                MessageBox.Show(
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
                    MessageBox.Show("المعاملة غير موجودة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

        private void RefreshIssuedLicenseSection()
        {
            IssuedLicenseSection.Visibility = IsLicenseWorkflow
                ? Visibility.Visible : Visibility.Collapsed;
            if (!IsLicenseWorkflow)
            {
                _licenseSnapshot = CurrentLicenseSnapshot();
                _licenseDirty = false;
                return;
            }

            var detail = _workflow!.LicenseDetail;
            LicenseNumberTextBox.Text = detail?.LicenseNumber ?? "";
            LicenseIssueDatePicker.SelectedDate = detail?.IssueDate;
            LicenseDurationTextBox.Text = detail?.Duration?.ToString() ?? "";
            LicenseDurationLabel.Text =
                $"مدة الصلاحية (شهر) — فارغة = افتراضي المكتب ({SettingValidityMonths} شهرًا):";
            LicenseExpiryDatePicker.SelectedDate = detail?.ExpiryDate;

            var expiry = LicenseExpiryLogic.DeriveExpiry(
                detail?.IssueDate, detail?.Duration,
                SettingValidityMonths, detail?.ExpiryDate);
            if (expiry == null)
            {
                LicenseExpiryStatusText.Text =
                    "لم تُسجَّل بيانات رخصة صادرة بعد — املأ الرقم وتاريخ الإصدار " +
                    "وسيُشتق الانتهاء ويُراقب بتنبيه قبل 60 ثم 30 يومًا.";
            }
            else
            {
                int days = LicenseExpiryLogic.DaysRemaining(expiry.Value, DateTime.Today);
                string derived = detail?.ExpiryDate == null ? " (مشتق)" : "";
                LicenseExpiryStatusText.Text = days < 0
                    ? $"انتهت الرخصة{derived} في {expiry.Value:yyyy-MM-dd} منذ {-days} يوم."
                    : $"تنتهي الرخصة{derived} في {expiry.Value:yyyy-MM-dd} — يتبقى {days} يوم.";
            }
            _licenseSnapshot = CurrentLicenseSnapshot();
            _licenseDirty = false;
        }

        private async void SaveIssuedLicenseButton_Click(object sender, RoutedEventArgs e)
        {
            await SaveIssuedLicenseAsync(showSuccess: true);
        }

        private async System.Threading.Tasks.Task<bool> SaveIssuedLicenseAsync(
            bool showSuccess)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Edit, HostWindow))
                return false;
            if (_workflow == null)
                return false;
            try
            {
                int? duration = null;
                if (!string.IsNullOrWhiteSpace(LicenseDurationTextBox.Text))
                {
                    if (!int.TryParse(LicenseDurationTextBox.Text.Trim(), out int parsed) ||
                        parsed <= 0 || parsed > LicenseExpiryLogic.MaxValidityMonths)
                    {
                        MessageBox.Show(
                            $"مدة الصلاحية يجب أن تكون عدد أشهر صحيحًا بين 1 و{LicenseExpiryLogic.MaxValidityMonths}، أو فارغة لافتراضي المكتب.",
                            "مدة غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return false;
                    }
                    duration = parsed;
                }
                if (LicenseExpiryDatePicker.SelectedDate.HasValue &&
                    LicenseIssueDatePicker.SelectedDate.HasValue &&
                    LicenseExpiryDatePicker.SelectedDate.Value.Date <
                    LicenseIssueDatePicker.SelectedDate.Value.Date)
                {
                    MessageBox.Show("تاريخ الانتهاء قبل تاريخ الإصدار — راجع التاريخين.",
                        "تواريخ غير صحيحة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }

                var detail = await _context.LicenseDetails
                    .FirstOrDefaultAsync(d => d.WorkflowId == _workflowId);
                if (detail == null)
                {
                    detail = new LicenseDetail { WorkflowId = _workflowId };
                    _context.LicenseDetails.Add(detail);
                }
                detail.LicenseNumber = string.IsNullOrWhiteSpace(LicenseNumberTextBox.Text)
                    ? null : LicenseNumberTextBox.Text.Trim();
                detail.IssueDate = LicenseIssueDatePicker.SelectedDate?.Date;
                detail.Duration = duration;
                detail.ExpiryDate = LicenseExpiryDatePicker.SelectedDate?.Date;
                await _context.SaveChangesAsync();

                await LoadWorkflowAsync();
                if (showSuccess)
                    MessageBox.Show("تم حفظ بيانات الرخصة الصادرة.",
                        "حفظ الرخصة", MessageBoxButton.OK, MessageBoxImage.Information);
                return !_licenseDirty;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ArabicError.Format("حفظ بيانات الرخصة", ex.InnerException ?? ex),
                    "حفظ الرخصة", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        /// <summary>
        /// سؤال اختياري واحد عند إكمال ترخيص (بند 18): إن اكتمل
        /// الطلب (إغلاقه أو بلوغ خطواته 100%) ولا انتهاء مسجلًا
        /// بعد، يُسأل مرة واحدة عن رقم الرخصة وتاريخ إصدارها
        /// (اليوم افتراضيًا) فيُشتق الانتهاء، أو يتخطى بلا أي أثر.
        /// لا سؤال إن كان الانتهاء/الإصدار مسجلًا أصلًا، ولا لمن
        /// لا يملك صلاحية التعديل.
        /// </summary>
        private async System.Threading.Tasks.Task AskIssuedLicenseOnceAsync()
        {
            if (_licenseCompletionAsked || !IsLicenseWorkflow)
                return;
            var detail = _workflow!.LicenseDetail;
            if (detail?.ExpiryDate.HasValue == true || detail?.IssueDate.HasValue == true)
                return;
            if (!PermissionService.CanCurrentUser(AppPermission.Edit))
                return;
            _licenseCompletionAsked = true;

            var numberBox = new TextBox
            {
                Text = detail?.LicenseNumber ?? "",
                FontSize = 14, Padding = new Thickness(6),
                FlowDirection = FlowDirection.LeftToRight,
                TextAlignment = TextAlignment.Right,
                Margin = new Thickness(20, 4, 20, 10)
            };
            var issuePicker = new DatePicker
            {
                SelectedDate = DateTime.Today,
                FontSize = 14,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Thickness(20, 4, 20, 16)
            };
            var skipButton = new Button
            {
                Content = "تخطي الآن", FontSize = 14, FontWeight = FontWeights.Bold,
                Padding = new Thickness(22, 9, 22, 9), Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true, IsCancel = true,
                ToolTip = "التخطي هو الافتراضي — يمكنك تسجيل الرخصة لاحقًا من قسم «الرخصة الصادرة»"
            };
            var saveButton = new Button
            {
                Content = "حفظ الرخصة", FontSize = 14,
                Padding = new Thickness(22, 9, 22, 9),
                Background = System.Windows.Media.Brushes.SeaGreen,
                Foreground = System.Windows.Media.Brushes.White
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(20, 0, 20, 20)
            };
            buttons.Children.Add(skipButton);
            buttons.Children.Add(saveButton);

            var layout = new StackPanel();
            layout.Children.Add(new TextBlock
            {
                Text = $"اكتمل طلب الترخيص. هل صدرت الرخصة؟ سجّل رقمها وتاريخ إصدارها " +
                       $"وسيُشتق انتهاؤها (المدة الافتراضية {SettingValidityMonths} شهرًا، " +
                       "قابلة للتعديل لاحقًا من قسم «الرخصة الصادرة») ويُنبَّه قبل انتهائها " +
                       "بـ60 ثم 30 يومًا. السؤال اختياري تمامًا.",
                FontSize = 14, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(20, 20, 20, 10)
            });
            layout.Children.Add(new TextBlock
            {
                Text = "رقم الرخصة (اختياري):", FontSize = 13,
                Margin = new Thickness(20, 0, 20, 0)
            });
            layout.Children.Add(numberBox);
            layout.Children.Add(new TextBlock
            {
                Text = "تاريخ الإصدار:", FontSize = 13,
                Margin = new Thickness(20, 0, 20, 0)
            });
            layout.Children.Add(issuePicker);
            layout.Children.Add(buttons);

            var dialog = new Window
            {
                Title = "صدرت الرخصة؟",
                Content = layout,
                Width = 500,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                FlowDirection = FlowDirection.RightToLeft,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = HostWindow,
                ShowInTaskbar = false
            };
            bool saveClicked = false;
            skipButton.Click += (_, _) => dialog.DialogResult = false;
            saveButton.Click += (_, _) => { saveClicked = true; dialog.DialogResult = true; };
            dialog.Loaded += (_, _) => skipButton.Focus();

            if (dialog.ShowDialog() != true || !saveClicked)
                return;

            try
            {
                var row = await _context.LicenseDetails
                    .FirstOrDefaultAsync(d => d.WorkflowId == _workflowId);
                if (row == null)
                {
                    row = new LicenseDetail { WorkflowId = _workflowId };
                    _context.LicenseDetails.Add(row);
                }
                if (!string.IsNullOrWhiteSpace(numberBox.Text))
                    row.LicenseNumber = numberBox.Text.Trim();
                row.IssueDate = (issuePicker.SelectedDate ?? DateTime.Today).Date;
                // الانتهاء يبقى فارغًا ليُشتق من الإصدار والمدة السارية
                await _context.SaveChangesAsync();
                await LoadWorkflowAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ArabicError.Format("حفظ بيانات الرخصة", ex.InnerException ?? ex),
                    "حفظ الرخصة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void StepField_LostFocus(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is FrameworkElement element && element.Tag is int stepId)
                {
                    if (!_context.ChangeTracker.HasChanges()) return;
                    // حفظ التغييرات تلقائياً عند فقدان التركيز
                    await _context.SaveChangesAsync();
                    // إعادة حساب نسبة هذه المعاملة فقط
                    await _progressService.UpdateWorkflowProgressAsync(_workflowId);
                    // إعادة تحميل العرض
                    await LoadWorkflowAsync();
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حفظ التغييرات", ex.InnerException ?? ex);
            }
        }

        private async void StatusComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                // تجنب التحديث عند التحميل الأولي
                if (e.RemovedItems.Count == 0) return;

                if (sender is ComboBox comboBox && comboBox.Tag is int stepId)
                {
                    string newStatus = comboBox.SelectedItem?.ToString() ?? "";
                    if (!string.IsNullOrEmpty(newStatus))
                    {
                        // إذا كانت الحالة ملغاة أو متخطاة، طلب سبب
                        string? reason = null;
                        if (newStatus == "ملغاة" || newStatus == "متخطاة")
                        {
                            reason = Microsoft.VisualBasic.Interaction.InputBox($"سبب {newStatus}:", newStatus, "");
                            if (string.IsNullOrWhiteSpace(reason))
                            {
                                // إعادة للحالة الأصلية
                                comboBox.SelectedItem = _originalStatuses[stepId];
                                return;
                            }
                        }

                        // حفظ التغيير فوراً (مع سبب الإلغاء/التخطي)
                        await _workflowService.UpdateStepStatusAsync(stepId, newStatus, reason);

                        // إعادة تحميل المعاملة لتحديث العرض
                        await LoadWorkflowAsync();

                        // إكمال ترخيص ببلوغ 100%: سؤال اختياري واحد (بند 18)
                        if (_workflow != null && _workflow.ProgressPercentage >= 100m)
                            await AskIssuedLicenseOnceAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحديث الخطوة", ex.InnerException ?? ex);
            }
        }

        private void StepCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (sender is Border border && border.Tag is WorkflowStep step)
                {
                    UpdateStepDetailsPanel(step);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "عرض تفاصيل الخطوة", ex.InnerException ?? ex);
            }
        }

        private void UpdateStepDetailsPanel(WorkflowStep step)
        {
            StepDetailsPanel.Children.Clear();

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // الاسم
            var nameLabel = new TextBlock { Text = "الاسم:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 140, 141)) };
            Grid.SetRow(nameLabel, 0);
            var nameValue = new TextBlock { Text = step.Name, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(44, 62, 80)), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(nameValue, 0);
            Grid.SetColumn(nameValue, 1);

            // الحالة
            var statusLabel = new TextBlock { Text = "الحالة:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 140, 141)) };
            Grid.SetRow(statusLabel, 1);
            var statusValue = new TextBlock { Text = step.Status, FontSize = 13, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 73, 94)), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(statusValue, 1);
            Grid.SetColumn(statusValue, 1);

            // المسؤول
            var assignedLabel = new TextBlock { Text = "المسؤول:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 140, 141)) };
            Grid.SetRow(assignedLabel, 2);
            var assignedValue = new TextBlock { Text = step.AssignedEngineer?.Name ?? "غير محدد", FontSize = 13, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 73, 94)), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(assignedValue, 2);
            Grid.SetColumn(assignedValue, 1);

            // المدة المتوقعة
            var daysLabel = new TextBlock { Text = "المدة المتوقعة:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 140, 141)) };
            Grid.SetRow(daysLabel, 3);
            var daysValue = new TextBlock { Text = step.ExpectedDays.HasValue ? step.ExpectedDays.Value + " يوم" : "غير محدد", FontSize = 13, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 73, 94)), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(daysValue, 3);
            Grid.SetColumn(daysValue, 1);

            // الرسوم
            var feeLabel = new TextBlock { Text = "الرسوم:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 140, 141)) };
            Grid.SetRow(feeLabel, 4);
            var feeValue = new TextBlock { Text = step.Fee?.ToString("F2") ?? "غير محدد", FontSize = 13, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 73, 94)), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(feeValue, 4);
            Grid.SetColumn(feeValue, 1);

            // التاريخ المتوقع
            var dueLabel = new TextBlock { Text = "التاريخ المتوقع:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 140, 141)) };
            Grid.SetRow(dueLabel, 5);
            var dueValue = new TextBlock { Text = step.DueDate?.ToString("yyyy-MM-dd") ?? "غير محدد", FontSize = 13, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 73, 94)), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(dueValue, 5);
            Grid.SetColumn(dueValue, 1);

            // الملاحظات
            var notesLabel = new TextBlock { Text = "الملاحظات:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 140, 141)) };
            Grid.SetRow(notesLabel, 6);
            var notesValue = new TextBlock { Text = step.Notes ?? "لا توجد ملاحظات", FontSize = 12, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(149, 165, 166)), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(notesValue, 6);
            Grid.SetColumn(notesValue, 1);

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.Children.Add(nameLabel);
            grid.Children.Add(nameValue);
            grid.Children.Add(statusLabel);
            grid.Children.Add(statusValue);
            grid.Children.Add(assignedLabel);
            grid.Children.Add(assignedValue);
            grid.Children.Add(daysLabel);
            grid.Children.Add(daysValue);
            grid.Children.Add(feeLabel);
            grid.Children.Add(feeValue);
            grid.Children.Add(dueLabel);
            grid.Children.Add(dueValue);
            grid.Children.Add(notesLabel);
            grid.Children.Add(notesValue);

            StepDetailsPanel.Children.Add(grid);
        }

        private async void RecordMovementButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is Button button && button.Tag is int stepId)
                {
                    var dialog = new MovementRecordDialog(_context, _movementService, _workflowId, stepId);
                    if (dialog.ShowDialog() == true)
                    {
                        MessageBox.Show("تم تسجيل الحركة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                        // إعادة تحميل سجل الحركات
                        var movements = await _movementService.GetWorkflowMovementsAsync(_workflowId);
                        MovementsItemsControl.ItemsSource = movements.OrderByDescending(m => m.OccurredAt).ToList();
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تسجيل الحركة", ex.InnerException ?? ex);
            }
        }

        private void StatusComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is ComboBox comboBox)
            {
                // تحميل الحالات من الثوابت
                comboBox.Items.Clear();
                comboBox.Items.Add(StepStatus.NotStarted);
                comboBox.Items.Add(StepStatus.InProgress);
                comboBox.Items.Add(StepStatus.Submitted);
                comboBox.Items.Add(StepStatus.UnderReview);
                comboBox.Items.Add(StepStatus.RequiredCorrection);
                comboBox.Items.Add(StepStatus.Completed);
                comboBox.Items.Add(StepStatus.Stopped);
                comboBox.Items.Add(StepStatus.Cancelled);
                comboBox.Items.Add(StepStatus.Skipped);

                // تحديد الحالة الحالية
                if (comboBox.Tag is int stepId)
                {
                    foreach (var stage in _workflow.Stages)
                    {
                        var step = stage.Steps.FirstOrDefault(s => s.Id == stepId);
                        if (step != null)
                        {
                            comboBox.SelectedItem = step.Status;
                            break;
                        }
                    }
                }
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            RequestClose();
        }

        private async void CloseWorkflowButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Edit, HostWindow))
                return;
            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من إغلاق هذه المعاملة؟", "تأكيد");

            if (result)
            {
                var reason = Microsoft.VisualBasic.Interaction.InputBox("سبب الإغلاق:", "سبب الإغلاق", "");

                if (string.IsNullOrWhiteSpace(reason))
                {
                    MessageBox.Show("لم يتم الإغلاق: سبب الإغلاق مطلوب.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    try
                    {
                        await _workflowService.CloseWorkflowAsync(_workflowId, reason);
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم إغلاق المعاملة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                        // إكمال ترخيص بإغلاقه: سؤال اختياري واحد (بند 18)
                        await AskIssuedLicenseOnceAsync();
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "إغلاق المعاملة", ex.InnerException ?? ex);
                    }
                }
            }
        }

        private async void ReopenWorkflowButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Edit, HostWindow))
                return;
            var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد من إعادة فتح هذه المعاملة؟", "تأكيد");

            if (result)
            {
                var reason = Microsoft.VisualBasic.Interaction.InputBox("سبب إعادة الفتح:", "سبب إعادة الفتح", "");

                if (string.IsNullOrWhiteSpace(reason))
                {
                    MessageBox.Show("لم تتم إعادة الفتح: السبب مطلوب.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    try
                    {
                        await _workflowService.ReopenWorkflowAsync(_workflowId, reason);
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم إعادة فتح المعاملة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        ArabicError.Show(HostWindow, "إعادة فتح المعاملة", ex.InnerException ?? ex);
                    }
                }
            }
        }

        private async void EditStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Edit, HostWindow))
                return;
            try
            {
                if (sender is Button button && button.Tag is WorkflowStage stage)
                {
                    var dialog = new StageEditDialog(stage.Name);
                    if (dialog.ShowDialog() == true)
                    {
                        stage.Name = dialog.StageName;
                        await _context.SaveChangesAsync();
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم تعديل المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تعديل المرحلة", ex.InnerException ?? ex);
            }
        }

        private async void DeleteStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Delete, HostWindow))
                return;
            try
            {
                if (sender is Button button && button.Tag is WorkflowStage stage)
                {
                    var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف المرحلة '{stage.Name}'؟\nسيتم حذف جميع الخطوات المرتبطة بالمرحلة.", "تأكيد الحذف", yesText: "نعم، احذف");

                    if (result)
                    {
                        await _workflowService.DeleteStageAsync(stage.Id);
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم حذف المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف المرحلة", ex.InnerException ?? ex);
            }
        }

        private async void DeleteStepButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Delete, HostWindow))
                return;
            try
            {
                if (sender is Button button && button.Tag is WorkflowStep step)
                {
                    var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask($"هل أنت متأكد من حذف الخطوة '{step.Name}'؟\nملحوظة: إذا كان للخطوة حركات أو مرفقات أو تاريخ، ستُلغى بدل حذفها نهائيًا حفاظًا على السجل.", "تأكيد الحذف", yesText: "نعم، احذف");

                    if (result)
                    {
                        var reason = Microsoft.VisualBasic.Interaction.InputBox("سبب الحذف:", "سبب الحذف", "");
                        await _workflowService.CancelStepAsync(step.Id, reason);
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم حذف/إلغاء الخطوة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف الخطوة", ex.InnerException ?? ex);
            }
        }

        private void DrawGanttChart(List<WorkflowStep> steps)
        {
            try
            {
                GanttStackPanel.Children.Clear();

                if (steps == null || steps.Count == 0)
                    return;

                // تجميع الخطوات حسب المراحل
                var stages = _workflow?.Stages?.OrderBy(s => s.SortOrder).ToList();
                if (stages == null) return;

                foreach (var stage in stages)
                {
                    var stageSteps = steps.Where(s => s.StageId == stage.Id).OrderBy(s => s.SortOrder).ToList();
                    if (stageSteps.Count == 0) continue;

                    // إنشاء بطاقة المرحلة
                    var stageBorder = new Border
                    {
                        Background = new SolidColorBrush(Color.FromRgb(255, 255, 255)),
                        BorderBrush = new SolidColorBrush(Color.FromRgb(224, 224, 224)),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(15),
                        Margin = new Thickness(0, 0, 0, 15)
                    };

                    var stageStack = new StackPanel();
                    stageBorder.Child = stageStack;

                    // عنوان المرحلة
                    var stageTitle = new TextBlock
                    {
                        Text = stage.Name,
                        FontSize = 14,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Color.FromRgb(44, 62, 80)),
                        Margin = new Thickness(0, 0, 0, 10)
                    };
                    stageStack.Children.Add(stageTitle);

                    // عرض تغييرات كل خطوة
                    foreach (var step in stageSteps)
                    {
                        var stepBorder = new Border
                        {
                            Background = new SolidColorBrush(Color.FromRgb(248, 249, 250)),
                            BorderBrush = new SolidColorBrush(Color.FromRgb(236, 240, 241)),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(10),
                            Margin = new Thickness(0, 0, 0, 8)
                        };

                        var stepStack = new StackPanel();

                        // Grid للعرض بالأعمدة
                        var stepGrid = new Grid();
                        stepGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        stepGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                        // StackPanel للنصوص على اليسار
                        var textStack = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };

                        // اسم الخطوة
                        var stepName = new TextBlock
                        {
                            Text = step.Name,
                            FontSize = 12,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = new SolidColorBrush(Color.FromRgb(44, 62, 80)),
                            Margin = new Thickness(0, 0, 0, 5)
                        };
                        textStack.Children.Add(stepName);

                        // الحالة الحالية
                        var statusText = new TextBlock
                        {
                            Text = $"الحالة: {step.Status}",
                            FontSize = 11,
                            Foreground = GetStatusColor(step.Status),
                            Margin = new Thickness(0, 0, 0, 3)
                        };
                        textStack.Children.Add(statusText);

                        // التواريخ
                        var datesText = new TextBlock
                        {
                            Text = GetStepDatesText(step),
                            FontSize = 10,
                            Foreground = new SolidColorBrush(Color.FromRgb(127, 140, 141)),
                            Margin = new Thickness(0, 0, 0, 3)
                        };
                        textStack.Children.Add(datesText);

                        Grid.SetColumn(textStack, 0);
                        stepGrid.Children.Add(textStack);

                        // شارة الحالة على اليمين
                        var statusBadge = new Border
                        {
                            Background = GetStatusColor(step.Status),
                            CornerRadius = new CornerRadius(10),
                            Padding = new Thickness(8, 4, 8, 4),
                            Margin = new Thickness(0, 0, 0, 0),
                            HorizontalAlignment = HorizontalAlignment.Right,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        var badgeText = new TextBlock
                        {
                            Text = step.Status,
                            FontSize = 10,
                            Foreground = new SolidColorBrush(Colors.White),
                            FontWeight = FontWeights.Bold
                        };
                        statusBadge.Child = badgeText;
                        Grid.SetColumn(statusBadge, 1);
                        stepGrid.Children.Add(statusBadge);

                        stepStack.Children.Add(stepGrid);
                        stepBorder.Child = stepStack;
                        stageStack.Children.Add(stepBorder);
                    }

                    GanttStackPanel.Children.Add(stageBorder);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ArabicError.Format("رسم المخطط الزمني", ex.InnerException ?? ex));
            }
        }

        private SolidColorBrush GetStatusColor(string status)
        {
            return status switch
            {
                "مكتملة" => new SolidColorBrush(Color.FromRgb(39, 174, 96)),
                "قيد التنفيذ" => new SolidColorBrush(Color.FromRgb(243, 156, 24)),
                "تم التقديم" => new SolidColorBrush(Color.FromRgb(52, 152, 219)),
                "قيد المراجعة" => new SolidColorBrush(Color.FromRgb(155, 89, 182)),
                "مطلوب استيفاء" => new SolidColorBrush(Color.FromRgb(230, 126, 34)),
                "متوقفة" => new SolidColorBrush(Color.FromRgb(231, 76, 60)),
                "ملغاة" => new SolidColorBrush(Color.FromRgb(149, 165, 166)),
                "متخطاة" => new SolidColorBrush(Color.FromRgb(149, 165, 166)),
                "لم تبدأ" => new SolidColorBrush(Color.FromRgb(189, 195, 200)),
                _ => new SolidColorBrush(Color.FromRgb(189, 195, 200))
            };
        }

        private string GetStepDatesText(WorkflowStep step)
        {
            var dates = new List<string>();

            if (step.StartDate.HasValue)
                dates.Add($"بداية: {step.StartDate.Value:yyyy-MM-dd}");

            if (step.EndDate.HasValue)
                dates.Add($"نهاية: {step.EndDate.Value:yyyy-MM-dd}");
            else if (step.DueDate.HasValue)
                dates.Add($"متوقع: {step.DueDate.Value:yyyy-MM-dd}");

            return dates.Count > 0 ? string.Join(" | ", dates) : "لا توجد تواريخ";
        }

        private async void AddNewStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Create, HostWindow))
                return;
            try
            {
                var dialog = new StageEditDialog();
                if (dialog.ShowDialog() == true)
                {
                    var newStage = new WorkflowStage
                    {
                        Name = dialog.StageName,
                        WorkflowId = _workflowId,
                        SortOrder = (_workflow.Stages.Any() ? _workflow.Stages.Max(s => s.SortOrder) : 0) + 1
                    };

                    _context.WorkflowStages.Add(newStage);
                    await _context.SaveChangesAsync();

                    await LoadWorkflowAsync();
                    MessageBox.Show("تمت إضافة المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "إضافة المرحلة", ex.InnerException ?? ex);
            }
        }

        private async void AddStepButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(
                    AppPermission.Create, HostWindow))
                return;
            var stepName = Microsoft.VisualBasic.Interaction.InputBox("اسم الخطوة الجديدة:", "إضافة خطوة جديدة", "");

            if (!string.IsNullOrEmpty(stepName))
            {
                try
                {
                    // إضافة خطوة جديدة للمرحلة المختارة عبر WorkflowService
                    var selectedStage = StageSelectorComboBox.SelectedItem as WorkflowStage;
                    if (selectedStage != null)
                    {
                        var newStep = new WorkflowStep
                        {
                            WorkflowId = _workflowId,
                            StageId = selectedStage.Id,
                            Name = stepName,
                            SortOrder = (selectedStage.Steps.Any() ? selectedStage.Steps.Max(s => s.SortOrder) : 0) + 1,
                            IsRequired = true,
                            Status = "لم تبدأ",
                            StartDate = null,
                            EndDate = null,
                            Notes = "",
                            IsCustom = true,
                            Weight = 1.0m
                        };

                        _context.WorkflowSteps.Add(newStep);
                        await _context.SaveChangesAsync();

                        // تسجيل في History
                        await _workflowService.AddHistoryAsync(_workflowId, newStep.Id, "إضافة خطوة", $"تم إضافة خطوة مخصصة: {stepName}", null);

                        // إعادة حساب النسبة
                        await _progressService.UpdateWorkflowProgressAsync(_workflowId);

                        // تحديث العرض
                        await LoadWorkflowAsync();

                        MessageBox.Show("تم إضافة الخطوة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        MessageBox.Show("يرجى اختيار مرحلة أولاً", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                catch (Exception ex)
                {
                    ArabicError.Show(HostWindow, "إضافة الخطوة", ex.InnerException ?? ex);
                }
            }
        }

        // تحريك المراحل لأعلى ولأسفل
        private async void MoveStageUpButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            try
            {
                if (sender is Button button && button.Tag is WorkflowStage stage)
                {
                    var stages = _workflow.Stages.OrderBy(s => s.SortOrder).ToList();
                    var index = stages.IndexOf(stage);

                    if (index > 0)
                    {
                        // تبديل مع المرحلة السابقة
                        var temp = stages[index - 1];
                        stages[index - 1] = stages[index];
                        stages[index] = temp;

                        // تحديث SortOrder
                        for (int i = 0; i < stages.Count; i++)
                        {
                            stages[i].SortOrder = i + 1;
                        }

                        // حفظ التغييرات
                        _context.WorkflowStages.UpdateRange(stages);
                        await _context.SaveChangesAsync();

                        // تسجيل في History
                        await _workflowService.AddHistoryAsync(_workflowId, null, "تغيير ترتيب المراحل",
                            $"تم تحريك المرحلة '{stage.Name}' للأعلى", null);

                        // إعادة تحميل
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحريك المرحلة", ex.InnerException ?? ex);
            }
        }

        private async void MoveStageDownButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            try
            {
                if (sender is Button button && button.Tag is WorkflowStage stage)
                {
                    var stages = _workflow.Stages.OrderBy(s => s.SortOrder).ToList();
                    var index = stages.IndexOf(stage);

                    if (index < stages.Count - 1)
                    {
                        // تبديل مع المرحلة التالية
                        var temp = stages[index + 1];
                        stages[index + 1] = stages[index];
                        stages[index] = temp;

                        // تحديث SortOrder
                        for (int i = 0; i < stages.Count; i++)
                        {
                            stages[i].SortOrder = i + 1;
                        }

                        // حفظ التغييرات
                        _context.WorkflowStages.UpdateRange(stages);
                        await _context.SaveChangesAsync();

                        // تسجيل في History
                        await _workflowService.AddHistoryAsync(_workflowId, null, "تغيير ترتيب المراحل",
                            $"تم تحريك المرحلة '{stage.Name}' للأسفل", null);

                        // إعادة تحميل
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحريك المرحلة", ex.InnerException ?? ex);
            }
        }

        // تحريك الخطوات لأعلى ولأسفل
        private async void MoveStepUpButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            try
            {
                if (sender is Button button && button.Tag is WorkflowStep step)
                {
                    // إعادة تحميل الـ Workflow من قاعدة البيانات
                    _workflow = await _workflowService.GetWorkflowByIdAsync(_workflowId);

                    // تحميل الخطوات من قاعدة البيانات
                    var steps = await _context.WorkflowSteps
                        .Where(s => s.StageId == step.StageId)
                        .OrderBy(s => s.SortOrder)
                        .ToListAsync();

                    var index = steps.IndexOf(steps.FirstOrDefault(s => s.Id == step.Id));

                    if (index > 0)
                    {
                        // تبديل مع الخطوة السابقة
                        var temp = steps[index - 1];
                        steps[index - 1] = steps[index];
                        steps[index] = temp;

                        // تحديث SortOrder
                        for (int i = 0; i < steps.Count; i++)
                        {
                            steps[i].SortOrder = i + 1;
                        }

                        // حفظ التغييرات
                        _context.WorkflowSteps.UpdateRange(steps);
                        await _context.SaveChangesAsync();

                        // تحديث المرحلة في الذاكرة
                        var stage = _workflow.Stages.FirstOrDefault(s => s.Id == step.StageId);
                        if (stage != null)
                        {
                            stage.Steps = stage.Steps.OrderBy(s => s.SortOrder).ToList();
                        }

                        // تسجيل في History
                        await _workflowService.AddHistoryAsync(_workflowId, step.Id, "تغيير ترتيب الخطوات",
                            $"تم تحريك الخطوة '{step.Name}' للأعلى", null);

                        // إعادة تحميل
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحريك الخطوة", ex.InnerException ?? ex);
            }
        }

        private async void MoveStepDownButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            try
            {
                if (sender is Button button && button.Tag is WorkflowStep step)
                {
                    // إعادة تحميل الـ Workflow من قاعدة البيانات
                    _workflow = await _workflowService.GetWorkflowByIdAsync(_workflowId);

                    // تحميل الخطوات من قاعدة البيانات
                    var steps = await _context.WorkflowSteps
                        .Where(s => s.StageId == step.StageId)
                        .OrderBy(s => s.SortOrder)
                        .ToListAsync();

                    var index = steps.IndexOf(steps.FirstOrDefault(s => s.Id == step.Id));

                    if (index < steps.Count - 1)
                    {
                        // تبديل مع الخطوة التالية
                        var temp = steps[index + 1];
                        steps[index + 1] = steps[index];
                        steps[index] = temp;

                        // تحديث SortOrder
                        for (int i = 0; i < steps.Count; i++)
                        {
                            steps[i].SortOrder = i + 1;
                        }

                        // حفظ التغييرات
                        _context.WorkflowSteps.UpdateRange(steps);
                        await _context.SaveChangesAsync();

                        // تحديث المرحلة في الذاكرة
                        var stage = _workflow.Stages.FirstOrDefault(s => s.Id == step.StageId);
                        if (stage != null)
                        {
                            stage.Steps = stage.Steps.OrderBy(s => s.SortOrder).ToList();
                        }

                        // تسجيل في History
                        await _workflowService.AddHistoryAsync(_workflowId, step.Id, "تغيير ترتيب الخطوات",
                            $"تم تحريك الخطوة '{step.Name}' للأسفل", null);

                        // إعادة تحميل
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحريك الخطوة", ex.InnerException ?? ex);
            }
        }
    }
}
