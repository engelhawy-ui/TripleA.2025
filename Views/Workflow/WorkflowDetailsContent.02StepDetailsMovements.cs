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
            var nameLabel = new TextBlock { Text = "الاسم:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush") };
            Grid.SetRow(nameLabel, 0);
            var nameValue = new TextBlock { Text = step.Name, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(nameValue, 0);
            Grid.SetColumn(nameValue, 1);

            // الحالة
            var statusLabel = new TextBlock { Text = "الحالة:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush") };
            Grid.SetRow(statusLabel, 1);
            var statusValue = new TextBlock { Text = step.Status, FontSize = 13, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(statusValue, 1);
            Grid.SetColumn(statusValue, 1);

            // المسؤول
            var assignedLabel = new TextBlock { Text = "المسؤول:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush") };
            Grid.SetRow(assignedLabel, 2);
            var assignedValue = new TextBlock { Text = step.AssignedEngineer?.Name ?? "غير محدد", FontSize = 13, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(assignedValue, 2);
            Grid.SetColumn(assignedValue, 1);

            // المدة المتوقعة
            var daysLabel = new TextBlock { Text = "المدة المتوقعة:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush") };
            Grid.SetRow(daysLabel, 3);
            var daysValue = new TextBlock { Text = step.ExpectedDays.HasValue ? step.ExpectedDays.Value + " يوم" : "غير محدد", FontSize = 13, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(daysValue, 3);
            Grid.SetColumn(daysValue, 1);

            // الرسوم
            var feeLabel = new TextBlock { Text = "الرسوم:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush") };
            Grid.SetRow(feeLabel, 4);
            var feeValue = new TextBlock { Text = step.Fee?.ToString("F2") ?? "غير محدد", FontSize = 13, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(feeValue, 4);
            Grid.SetColumn(feeValue, 1);

            // التاريخ المتوقع
            var dueLabel = new TextBlock { Text = "التاريخ المتوقع:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush") };
            Grid.SetRow(dueLabel, 5);
            var dueValue = new TextBlock { Text = step.DueDate?.ToString("yyyy-MM-dd") ?? "غير محدد", FontSize = 13, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextBrush"), Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(dueValue, 5);
            Grid.SetColumn(dueValue, 1);

            // الملاحظات
            var notesLabel = new TextBlock { Text = "الملاحظات:", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush") };
            Grid.SetRow(notesLabel, 6);
            var notesValue = new TextBlock { Text = step.Notes ?? "لا توجد ملاحظات", FontSize = 12, Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush"), TextWrapping = TextWrapping.Wrap };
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
                        AppDialogs.Show("تم تسجيل الحركة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
                    AppDialogs.Show("لم يتم الإغلاق: سبب الإغلاق مطلوب.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    try
                    {
                        await _workflowService.CloseWorkflowAsync(_workflowId, reason);
                        await LoadWorkflowAsync();
                        AppDialogs.Show("تم إغلاق المعاملة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
                    AppDialogs.Show("لم تتم إعادة الفتح: السبب مطلوب.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    try
                    {
                        await _workflowService.ReopenWorkflowAsync(_workflowId, reason);
                        await LoadWorkflowAsync();
                        AppDialogs.Show("تم إعادة فتح المعاملة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
                        AppDialogs.Show("تم تعديل المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
                        AppDialogs.Show("تم حذف المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
                        AppDialogs.Show("تم حذف/إلغاء الخطوة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "حذف الخطوة", ex.InnerException ?? ex);
            }
        }
    }
}
