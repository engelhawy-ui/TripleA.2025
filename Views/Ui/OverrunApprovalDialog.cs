using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.Ui
{
    /// <summary>
    /// بوابة اعتماد تجاوز الرصيد في الواجهة (نقطة 8): تعرض
    /// قرار <see cref="OverrunPolicyService"/> ولا تحكم بنفسها.
    /// لا تجاوز = مرور صامت. حد صلب منكسر أو غياب صلاحية
    /// ApproveBalanceOverrun = رفض بالأرقام وبيانات النموذج
    /// كما هي. صاحب الصلاحية يرى الأرقام ويختار تصنيف السبب
    /// ويكتب نصه، وزر الاعتماد معطّل حتى يكتمل السبب؛
    /// الإلغاء/Escape/X هو الافتراضي الآمن كـSafeConfirm.
    /// النتيجة عند الاعتماد تحمل نص سبب التدقيق ليضعه مسار
    /// الحفظ حول SaveChanges في معاملته نفسها، وبيانات
    /// الاعتماد نفسها (OverrunApprovalData) ليسجّلها مسار
    /// الحفظ في جدول الاعتمادات المستقل داخل المعاملة
    /// ذاتها عبر OverrunApprovalService.AddToContext.
    /// </summary>
    public static class OverrunApprovalDialog
    {
        public sealed record Result(
            bool CanProceed, string? AuditReason,
            OverrunApprovalData? Approval = null);

        public static Result TryApprove(
            Window? owner,
            IReadOnlyList<OverrunCheck> checks,
            string movementLabel)
        {
            var role = PermissionService.CurrentRole;
            string? approverName = CurrentUser.LoggedInUser?.Username;

            // قرار أولي بلا سبب: يفرز اللا-تجاوز والرفض الصلب
            // ورفض الصلاحية قبل فتح أي حوار اعتماد.
            var preliminary = OverrunPolicyService.Evaluate(
                checks, role, approverName, null, null, movementLabel);
            switch (preliminary.Outcome)
            {
                case OverrunOutcome.NoOverrun:
                    return new Result(true, null);
                case OverrunOutcome.RejectedHardLimit:
                case OverrunOutcome.RejectedNoPermission:
                    AppDialogs.Show(preliminary.Message,
                        "تجاوز رصيد مرفوض",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return new Result(false, null);
            }

            // بقي RejectedMissingReason وحده: صاحب صلاحية داخل
            // الحد الصلب، والسبب هو الناقص — يُجمع هنا.
            var overruns = checks.Where(c => c.IsOverrun).ToList();

            var messageText = new TextBlock
            {
                Text = $"حفظ {movementLabel} يتجاوز المتاح. " +
                       "الاعتماد بصلاحيتك ويُسجَّل في التدقيق " +
                       "بالأرقام والسبب، وأنت المُدخل والمعتمد.\n" +
                       OverrunPolicyService.DescribeChecks(overruns),
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(20, 20, 20, 12)
            };
            messageText.SetResourceReference(
                TextBlock.ForegroundProperty, "UiTextBrush");

            var categoryLabel = new TextBlock
            {
                Text = "تصنيف سبب التجاوز:",
                FontSize = 14,
                Margin = new Thickness(20, 0, 20, 4)
            };
            categoryLabel.SetResourceReference(
                TextBlock.ForegroundProperty, "UiTextBrush");

            var categoryBox = new ComboBox
            {
                ItemsSource = OverrunPolicyService.ReasonCategories,
                FontSize = 14,
                Margin = new Thickness(20, 0, 20, 12),
                ToolTip = "اختر تصنيف السبب — إلزامي للاعتماد"
            };

            var reasonLabel = new TextBlock
            {
                Text = "سبب مكتوب يشرح الحالة بعينها " +
                       $"(لا يقل عن {OverrunPolicyService.MinimumReasonLength} أحرف):",
                FontSize = 14,
                Margin = new Thickness(20, 0, 20, 4)
            };
            reasonLabel.SetResourceReference(
                TextBlock.ForegroundProperty, "UiTextBrush");

            var reasonBox = new TextBox
            {
                FontSize = 14,
                MinHeight = 64,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
                Margin = new Thickness(20, 0, 20, 16),
                ToolTip = "سبب الاعتماد — يدخل سجل التدقيق كما هو"
            };

            var cancelButton = new Button
            {
                Content = "لا، إلغاء الحفظ",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(22, 9, 22, 9),
                Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true,   // Enter = إلغاء
                IsCancel = true,    // Escape = إلغاء
                ToolTip = "الإلغاء هو الخيار الافتراضي الآمن"
            };
            var approveButton = new Button
            {
                Content = "اعتماد التجاوز والحفظ",
                FontSize = 14,
                Padding = new Thickness(22, 9, 22, 9),
                IsEnabled = false,
                Background = ThemeService.Brush("UiDangerBrush"),
                Foreground = ThemeService.Brush("UiOnColorBrush"),
                ToolTip = "يُفعَّل بعد اختيار التصنيف وكتابة السبب"
            };

            void RefreshApproveEnabled() =>
                approveButton.IsEnabled =
                    OverrunPolicyService.IsReasonComplete(
                        categoryBox.SelectedItem as string,
                        reasonBox.Text);
            categoryBox.SelectionChanged +=
                (_, _) => RefreshApproveEnabled();
            reasonBox.TextChanged +=
                (_, _) => RefreshApproveEnabled();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(20, 0, 20, 20)
            };
            buttons.Children.Add(cancelButton);
            buttons.Children.Add(approveButton);

            var layout = new StackPanel();
            layout.Children.Add(messageText);
            layout.Children.Add(categoryLabel);
            layout.Children.Add(categoryBox);
            layout.Children.Add(reasonLabel);
            layout.Children.Add(reasonBox);
            layout.Children.Add(buttons);

            var dialog = new Window
            {
                Title = "اعتماد تجاوز رصيد",
                Content = layout,
                Width = 560,
                SizeToContent = SizeToContent.Height,
                MaxHeight = 640,
                ResizeMode = ResizeMode.NoResize,
                FlowDirection = FlowDirection.RightToLeft,
                WindowStartupLocation = owner != null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ShowInTaskbar = false
            };
            dialog.SetResourceReference(
                Window.BackgroundProperty, "UiSurfaceBrush");

            bool approveClicked = false;
            cancelButton.Click +=
                (_, _) => dialog.DialogResult = false;
            approveButton.Click += (_, _) =>
            {
                approveClicked = true;
                dialog.DialogResult = true;
            };
            dialog.Loaded += (_, _) => categoryBox.Focus();

            bool? result = dialog.ShowDialog();
            if (!SafeConfirmLogic.IsAffirmative(result, approveClicked))
                return new Result(false, null);

            // الحكم النهائي في الخدمة لا في الحوار: يعيد فحص
            // الصلاحية والسبب والحد الصلب قبل أي حفظ.
            var decision = OverrunPolicyService.Evaluate(
                checks, role, approverName,
                categoryBox.SelectedItem as string,
                reasonBox.Text, movementLabel);
            if (!decision.CanProceed)
            {
                AppDialogs.Show(decision.Message,
                    "تجاوز رصيد مرفوض",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return new Result(false, null);
            }
            return new Result(true, decision.AuditReason,
                new OverrunApprovalData(
                    movementLabel,
                    decision.Checks
                        .Where(c => c.IsOverrun).ToList(),
                    categoryBox.SelectedItem as string ?? string.Empty,
                    reasonBox.Text,
                    approverName ?? string.Empty,
                    role));
        }
    }
}
