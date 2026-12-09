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

    public partial class WorkflowDetailsWindow : Window
    {
        private readonly AppDbContext _context;
        private readonly WorkflowService _workflowService;
        private readonly WorkflowProgressService _progressService;
        private readonly WorkflowMovementService _movementService;
        private readonly int _workflowId;
        private WorkflowEntity? _workflow;
        private Dictionary<int, string> _pendingStatusChanges = new Dictionary<int, string>();
        private Dictionary<int, string> _originalStatuses = new Dictionary<int, string>();
        private Dictionary<int, string> _pendingCancelReasons = new Dictionary<int, string>();

        public WorkflowDetailsWindow(int workflowId)
        {
            InitializeComponent();
            _context = new AppDbContext();
            _workflowService = new WorkflowService(_context);
            _progressService = new WorkflowProgressService(_context);
            _movementService = new WorkflowMovementService(_context);
            _workflowId = workflowId;

            Loaded += WorkflowDetailsWindow_Loaded;
        }

        private async void WorkflowDetailsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadWorkflowAsync();
        }

        private async System.Threading.Tasks.Task LoadWorkflowAsync()
        {
            try
            {
                _workflow = await _workflowService.GetWorkflowByIdAsync(_workflowId);

                if (_workflow == null)
                {
                    MessageBox.Show("المعاملة غير موجودة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    Close();
                    return;
                }

                // عرض معلومات المعاملة
                TitleText.Text = _workflow.Title;
                ClientText.Text = _workflow.Client.OwnerName;
                ProgressBar.Value = (double)_workflow.ProgressPercentage;
                ProgressPercentageText.Text = $"{_workflow.ProgressPercentage:F1}%";

                // حساب عدد الخطوات المكتملة والكل
                var allSteps = _workflow.Stages.SelectMany(s => s.Steps).ToList();
                var completedSteps = allSteps.Count(s => s.Status == "مكتملة");
                ProgressCountText.Text = $"{completedSteps}/{allSteps.Count}";

                // حساب أيام المعاملة (من CreatedAt حتى اليوم)
                var workflowDays = (DateTime.Today - _workflow.CreatedAt.Date).Days;
                WorkflowDaysText.Text = $"{workflowDays}";

                // عرض الخطوة الحالية مع شارة الحالة
                var currentStep = _workflow.Stages
                    .SelectMany(s => s.Steps)
                    .FirstOrDefault(s => s.Status == "قيد التنفيذ" || s.Status == "تم التقديم" || s.Status == "قيد المراجعة" || s.Status == "مطلوب استيفاء");
                
                if (currentStep != null)
                {
                    CurrentStepText.Text = currentStep.Name;
                    CurrentStepStatusText.Text = $"({currentStep.Status})";
                }
                else
                {
                    // عرض أول خطوة لم تبدأ
                    var firstNotStarted = _workflow.Stages
                        .SelectMany(s => s.Steps)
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

                // تحميل سجل الحركات
                var movements = await _movementService.GetWorkflowMovementsAsync(_workflowId);
                MovementsItemsControl.ItemsSource = movements.OrderByDescending(m => m.OccurredAt).ToList();

                // رسم المخطط الزمني
                var ganttSteps = _workflow.Stages.SelectMany(s => s.Steps).ToList();
                DrawGanttChart(ganttSteps);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل المعاملة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

        private async void StepField_LostFocus(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is FrameworkElement element && element.Tag is int stepId)
                {
                    // حفظ التغييرات تلقائياً عند فقدان التركيز
                    await _context.SaveChangesAsync();
                    // إعادة حساب النسبة
                    await _progressService.RecalculateAllWorkflowsProgressAsync();
                    // إعادة تحميل العرض
                    await LoadWorkflowAsync();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حفظ التغييرات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                        if (newStatus == "ملغاة" || newStatus == "متخطاة")
                        {
                            string reason = Microsoft.VisualBasic.Interaction.InputBox($"سبب {newStatus}:", newStatus, "");
                            if (string.IsNullOrEmpty(reason))
                            {
                                // إعادة للحالة الأصلية
                                comboBox.SelectedItem = _originalStatuses[stepId];
                                return;
                            }
                        }

                        // حفظ التغيير فوراً
                        await _workflowService.UpdateStepStatusAsync(stepId, newStatus, null);
                        
                        // إعادة تحميل المعاملة لتحديث العرض
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحديث الخطوة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                MessageBox.Show($"خطأ في عرض تفاصيل الخطوة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
            var daysValue = new TextBlock { Text = step.ExpectedDays?.ToString() + " يوم" ?? "غير محدد", FontSize = 13, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 73, 94)), Margin = new Thickness(0, 0, 0, 10) };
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
                MessageBox.Show($"خطأ في تسجيل الحركة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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

        private async void CloseWorkflowButton_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show("هل أنت متأكد من إغلاق هذه المعاملة؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                var reason = Microsoft.VisualBasic.Interaction.InputBox("سبب الإغلاق:", "سبب الإغلاق", "");

                if (!string.IsNullOrEmpty(reason))
                {
                    try
                    {
                        await _workflowService.CloseWorkflowAsync(_workflowId, reason);
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم إغلاق المعاملة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"خطأ في إغلاق المعاملة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private async void ReopenWorkflowButton_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show("هل أنت متأكد من إعادة فتح هذه المعاملة؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                var reason = Microsoft.VisualBasic.Interaction.InputBox("سبب إعادة الفتح:", "سبب إعادة الفتح", "");

                if (!string.IsNullOrEmpty(reason))
                {
                    try
                    {
                        await _workflowService.ReopenWorkflowAsync(_workflowId, reason);
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم إعادة فتح المعاملة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"خطأ في إعادة فتح المعاملة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private async void SaveAllButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_pendingStatusChanges.Count == 0)
                {
                    MessageBox.Show("لا توجد تغييرات للحفظ", "معلومات", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                int changeCount = _pendingStatusChanges.Count;

                foreach (var change in _pendingStatusChanges)
                {
                    string reason = _pendingCancelReasons.ContainsKey(change.Key) ? _pendingCancelReasons[change.Key] : "";
                    await _workflowService.UpdateStepStatusAsync(change.Key, change.Value, reason);
                }

                // مسح التغييرات المعلقة
                _pendingStatusChanges.Clear();
                _pendingCancelReasons.Clear();

                // تحديث العرض
                await LoadWorkflowAsync();

                MessageBox.Show($"تم حفظ {changeCount} تغيير بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حفظ التغييرات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void EditStageButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is Button button && button.Tag is WorkflowStage stage)
                {
                    var dialog = new StageEditDialog(stage.Name);
                    if (dialog.ShowDialog() == true)
                    {
                        stage.Name = dialog.StageName;
                        _context.SaveChanges();
                        MessageBox.Show("تم تعديل المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تعديل المرحلة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteStageButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is Button button && button.Tag is WorkflowStage stage)
                {
                    var result = MessageBox.Show($"هل أنت متأكد من حذف المرحلة '{stage.Name}'؟\nسيتم حذف جميع الخطوات المرتبطة بالمرحلة.",
                        "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                    if (result == MessageBoxResult.Yes)
                    {
                        await _workflowService.DeleteStageAsync(stage.Id);
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم حذف المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حذف المرحلة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteStepButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is Button button && button.Tag is WorkflowStep step)
                {
                    var result = MessageBox.Show($"هل أنت متأكد من حذف الخطوة '{step.Name}'؟",
                        "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                    if (result == MessageBoxResult.Yes)
                    {
                        var reason = Microsoft.VisualBasic.Interaction.InputBox("سبب الحذف:", "سبب الحذف", "");
                        await _workflowService.CancelStepAsync(step.Id, reason);
                        await LoadWorkflowAsync();
                        MessageBox.Show("تم حذف الخطوة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في حذف الخطوة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                Debug.WriteLine($"خطأ في رسم المخطط الزمني: {ex.Message}");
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
                dates.Add($"بداية: {step.StartDate.Value:dd/MM/yyyy}");
            
            if (step.EndDate.HasValue)
                dates.Add($"نهاية: {step.EndDate.Value:dd/MM/yyyy}");
            else if (step.DueDate.HasValue)
                dates.Add($"متوقع: {step.DueDate.Value:dd/MM/yyyy}");
            
            return dates.Count > 0 ? string.Join(" | ", dates) : "لا توجد تواريخ";
        }

        private async void AddNewStageButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new StageEditDialog();
                if (dialog.ShowDialog() == true)
                {
                    var newStage = new WorkflowStage
                    {
                        Name = dialog.StageName,
                        WorkflowId = _workflowId,
                        SortOrder = _workflow.Stages.Count + 1
                    };

                    _context.WorkflowStages.Add(newStage);
                    await _context.SaveChangesAsync();
                    
                    await LoadWorkflowAsync();
                    MessageBox.Show("تمت إضافة المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إضافة المرحلة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void AddStepButton_Click(object sender, RoutedEventArgs e)
        {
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
                            SortOrder = selectedStage.Steps.Count + 1,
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
                    MessageBox.Show($"خطأ في إضافة الخطوة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // تحريب المراحل لأعلى ولأسفل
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
                            $"تم تحريب المرحلة '{stage.Name}' للأعلى", null);

                        // إعادة تحميل
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحريب المرحلة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                            $"تم تحريب المرحلة '{stage.Name}' للأسفل", null);

                        // إعادة تحميل
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحريب المرحلة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // تحريب الخطوات لأعلى ولأسفل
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
                            $"تم تحريب الخطوة '{step.Name}' للأعلى", null);

                        // إعادة تحميل
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحريب الخطوة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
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
                            $"تم تحريب الخطوة '{step.Name}' للأسفل", null);

                        // إعادة تحميل
                        await LoadWorkflowAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحريب الخطوة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
