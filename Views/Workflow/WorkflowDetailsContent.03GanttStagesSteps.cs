// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من WorkflowDetailsContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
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
    partial class WorkflowDetailsContent
    {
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
                        Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush"),
                        BorderBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiBorderStrongBrush"),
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
                        Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
                        Margin = new Thickness(0, 0, 0, 10)
                    };
                    stageStack.Children.Add(stageTitle);

                    // عرض تغييرات كل خطوة
                    foreach (var step in stageSteps)
                    {
                        var stepBorder = new Border
                        {
                            Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSurfaceBrush"),
                            BorderBrush = SimpleAccountingAppNew.Services.ThemeService.Brush("UiBorderBrush"),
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
                            Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
                            Margin = new Thickness(0, 0, 0, 5)
                        };
                        textStack.Children.Add(stepName);

                        // الحالة الحالية
                        var statusText = new TextBlock
                        {
                            Text = $"الحالة: {step.Status}",
                            FontSize = 11,
                            Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"),
                            Margin = new Thickness(0, 0, 0, 3)
                        };
                        textStack.Children.Add(statusText);

                        // التواريخ
                        var datesText = new TextBlock
                        {
                            Text = GetStepDatesText(step),
                            FontSize = 10,
                            Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush"),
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
                            Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"),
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
                "مكتملة" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"),
                "قيد التنفيذ" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningBrush"),
                "تم التقديم" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiPrimaryBrush"),
                "قيد المراجعة" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiPurpleBrush"),
                "مطلوب استيفاء" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningBrush"),
                "متوقفة" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerBrush"),
                "ملغاة" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiNeutralButtonBrush"),
                "متخطاة" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiNeutralButtonBrush"),
                "لم تبدأ" => SimpleAccountingAppNew.Services.ThemeService.Brush("UiMutedBackgroundBrush"),
                _ => SimpleAccountingAppNew.Services.ThemeService.Brush("UiMutedBackgroundBrush")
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
                    AppDialogs.Show("تمت إضافة المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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

                        AppDialogs.Show("تم إضافة الخطوة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        AppDialogs.Show("يرجى اختيار مرحلة أولاً", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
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
