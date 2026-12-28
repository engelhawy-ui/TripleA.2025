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
                        AppDialogs.Show(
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
                    AppDialogs.Show("تاريخ الانتهاء قبل تاريخ الإصدار — راجع التاريخين.",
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
                    AppDialogs.Show("تم حفظ بيانات الرخصة الصادرة.",
                        "حفظ الرخصة", MessageBoxButton.OK, MessageBoxImage.Information);
                return !_licenseDirty;
            }
            catch (Exception ex)
            {
                AppDialogs.Show(ArabicError.Format("حفظ بيانات الرخصة", ex.InnerException ?? ex),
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
                Background = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessBrush"),
                Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiOnColorBrush")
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
                AppDialogs.Show(ArabicError.Format("حفظ بيانات الرخصة", ex.InnerException ?? ex),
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
    }
}
