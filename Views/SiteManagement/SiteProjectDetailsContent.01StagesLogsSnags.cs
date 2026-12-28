// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من SiteProjectDetailsContent.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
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
    partial class SiteProjectDetailsContent
    {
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
                    AppDialogs.Show("تم إنهاء المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
                        AppDialogs.Show("تم تسجيل التوقف بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
                AppDialogs.Show("ابدأ المرحلة أولًا قبل تسجيل نسبة إنجازها", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (stage.Status == "مكتملة")
            {
                AppDialogs.Show("المرحلة مكتملة — أعد فتحها أولًا لتعديل نسبتها", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var input = Microsoft.VisualBasic.Interaction.InputBox(
                $"نسبة إنجاز مرحلة «{stage.StageName}» (0 - 100):", "نسبة الإنجاز",
                stage.ProgressPercentage.ToString("F0"));
            if (string.IsNullOrWhiteSpace(input)) return;
            if (!decimal.TryParse(input, out decimal progress) || progress < 0 || progress > 100)
            {
                AppDialogs.Show("أدخل نسبة صحيحة بين 0 و100", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                AppDialogs.Show("تم استئناف المرحلة بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
                AppDialogs.Show("تم تصدير القالب. املأه ثم استورده بزر «استيراد جدول زمني».",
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
                    AppDialogs.Show("لا توجد قوالب مراحل بعد — أنشئ قالبًا من «إدارة القوالب» في صفحة متابعة المواقع أولًا",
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
                var okButton = new Button { Content = "إضافة المراحل", Width = 130, Height = 35, Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"), Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush"), FontSize = 14 };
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
                // الإزاحة داخل معاملة النسخ نفسها — حفظ ثانٍ
                // بعدها كان فشله يترك مراحل بترتيب مكرر
                var added = await templateService.CopyTemplateStagesToProjectAsync(
                    templateId, _projectId, sortOffset);
                await LoadProjectAsync();
                AppDialogs.Show($"تمت إضافة {added.Count} مرحلة من القالب بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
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
    }
}
