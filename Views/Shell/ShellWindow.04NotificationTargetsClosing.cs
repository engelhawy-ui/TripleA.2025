// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من ShellWindow.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.Shell
{
    partial class ShellWindow
    {
        private Button NotificationPopupItem(Notification notification)
        {
            var title = new TextBlock
            {
                Text = notification.Title,
                FontWeight = notification.IsRead
                    ? FontWeights.Normal : FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("ShellTextBrush")
            };
            var detail = new TextBlock
            {
                Text = notification.Message,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 42,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground =
                    (Brush)FindResource("ShellTextSecondaryBrush")
            };
            var time = new TextBlock
            {
                Text = notification.CreatedAt.ToString(
                    "yyyy/MM/dd HH:mm"),
                FontSize = 12,
                Foreground =
                    (Brush)FindResource("ShellTextSecondaryBrush")
            };
            var stack = new StackPanel();
            stack.Children.Add(title);
            if (!string.IsNullOrWhiteSpace(notification.Message))
                stack.Children.Add(detail);
            stack.Children.Add(time);
            var button = new Button
            {
                Content = stack,
                Style = (Style)FindResource(
                    "ShellNotificationRowStyle"),
                Background = notification.IsRead
                    ? Brushes.Transparent
                    : (Brush)FindResource("ShellPrimarySoftBrush"),
                ToolTip = notification.Title
            };
            AutomationProperties.SetName(button, notification.Title);
            int id = notification.Id;
            NotificationTarget? target =
                NotificationTarget.FromStored(notification);
            button.Click += async (_, _) =>
            {
                NotificationsPopup.IsOpen = false;
                try
                {
                    await Task.Run(() =>
                    {
                        using var context = new AppDbContext();
                        new NotificationService(context).MarkAsRead(id);
                    });
                }
                catch (Exception ex)
                {
                    App.LogException(ex, "ShellNotificationMarkRead");
                }
                _ = RefreshHeaderBadgesAsync();
                await OpenNotificationTargetAsync(target);
            };
            return button;
        }

        private async Task OpenNotificationTargetAsync(
            NotificationTarget? target)
        {
            if (target == null)
            {
                await NavigateRouteAsync(ShellRoutes.Notifications);
                return;
            }
            bool allowed =
                target.Kind == NotificationTargetKind.Employee
                    ? PermissionService.CanCurrentUser(
                            AppPermission.ManageEmployees)
                        || PermissionService.CanCurrentUser(
                            AppPermission.ViewEmployeeAttachments)
                    : PermissionService.CanCurrentUser(
                        target.RequiredPermission);
            if (!allowed)
            {
                PermissionService.RequireOrWarn(
                    target.Kind == NotificationTargetKind.Employee
                        ? AppPermission.ManageEmployees
                        : target.RequiredPermission, this);
                return;
            }
            (string route, NavigationParameters parameters) =
                target.Kind switch
                {
                    NotificationTargetKind.Client =>
                        (ShellRoutes.ClientAccounts,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.ClientId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    NotificationTargetKind.LicenseContract =>
                        (ShellRoutes.Contracts, ContractParameters(
                            target.Id, "License")),
                    NotificationTargetKind.SupervisionContract =>
                        (ShellRoutes.Contracts, ContractParameters(
                            target.Id, "Supervision")),
                    NotificationTargetKind.LegacyContract =>
                        (ShellRoutes.Contracts,
                            NavigationParameters.Empty),
                    NotificationTargetKind.Employee =>
                        (ShellRoutes.Employees,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.EmployeeId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    NotificationTargetKind.Supplier =>
                        (ShellRoutes.Suppliers,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.SupplierId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    NotificationTargetKind.Treasury =>
                        (ShellRoutes.Treasury,
                            NavigationParameters.Empty),
                    NotificationTargetKind.SiteProject =>
                        (ShellRoutes.SiteProject,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.ProjectId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    NotificationTargetKind.LicenseWorkflow =>
                        (ShellRoutes.WorkflowDetails,
                            target.Id.HasValue
                                ? NavigationParameters.Of(
                                    ShellParameterKeys.WorkflowId,
                                    target.Id.Value)
                                : NavigationParameters.Empty),
                    _ => (ShellRoutes.Workflow,
                        NavigationParameters.Empty)
                };
            await NavigateRouteAsync(route, parameters);
        }

        private static NavigationParameters ContractParameters(
            int? contractId, string source) =>
            contractId.HasValue
                ? NavigationParameters.Of(
                        ShellParameterKeys.ContractId, contractId.Value)
                    .With(ShellParameterKeys.ContractSource, source)
                : NavigationParameters.Empty;

        private void NotificationsViewAllButton_Click(
            object sender, RoutedEventArgs e)
        {
            NotificationsPopup.IsOpen = false;
            _ = NavigateRouteAsync(ShellRoutes.Notifications);
        }

        private async void SyncConflicts_Click(
            object sender, RoutedEventArgs e)
        {
            if (!AppProfile.IsTrial)
            {
                _ = NavigateRouteAsync(ShellRoutes.Plan4Postgres);
                return;
            }
            int conflicts = 0;
            try
            {
                conflicts = await Task.Run(
                    GoogleDriveSyncService.CountUnresolvedMergeConflicts);
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellSyncConflicts");
            }
            if (conflicts > 0)
            {
                _ = NavigateRouteAsync(ShellRoutes.MergeConflicts);
            }
            else
            {
                // المزامنة السحابية في صفحة النسخ الاحتياطي
                _ = NavigateRouteAsync(
                    ShellRoutes.Backup,
                    NavigationParameters.Of(
                        ShellParameterKeys.Section, "cloudSync"));
            }
        }

        private void QuickAddButton_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu
            {
                FlowDirection = FlowDirection.RightToLeft,
                PlacementTarget = QuickAddButton
            };
            foreach (MenuItem item in QuickAddItems())
                menu.Items.Add(item);
            if (menu.Items.Count == 0)
            {
                ShowArabicMessage(
                    "لا إجراءات سريعة متاحة بدورك الحالي.",
                    "إضافة سريعة");
                return;
            }
            menu.IsOpen = true;
        }

        private void OnShellPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Ctrl+K مركزي قائم (KeyboardShortcutService)؛ هنا
            // رجوع/تقدم وEsc فقط، دون كسر اختصارات الصفحات
            if (e.Key == Key.Left
                && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                _ = GoForwardAsync();
                e.Handled = true;
            }
            else if (e.Key == Key.Right
                     && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                _ = GoBackAsync();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && NotificationsPopup.IsOpen)
            {
                NotificationsPopup.IsOpen = false;
                e.Handled = true;
            }
            // Esc يبقى للصفحة/الحوار المركز (إلغاء تحرير أو
            // إغلاق) كما في الاختصارات المركزية القائمة،
            // والرجوع بـAlt+→ أو زر الرجوع
        }

        private async void OnShellClosing(
            object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closingApproved)
                return;
            // إغلاق الـShell بزر النافذة يمر بحارس التغييرات
            // فقط، كإغلاق الرئيسية القائمة تمامًا بلا تأكيد
            // إضافي؛ تأكيد الخروج يبقى لإجراء القائمة الصريح
            e.Cancel = true;
            if (!await _leaveGuard.ConfirmLeaveAsync(
                    this, _navigation.CurrentContent,
                    _navigation.Current?.Title))
                return;
            _closingApproved = true;
            WindowStateService.CaptureAndPersist(this);
            App.ShutdownApplication();
        }

        private void ShowArabicMessage(string message, string title) =>
            AppDialogs.Show(this, message, title,
                MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
