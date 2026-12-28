// اعتماد حل المزامنة وقطعها والمصالحة وإعادة التشغيل وخصائص الاستضافة وإعدادات النسخ.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using System.IO;
using System.Windows.Threading;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    partial class BackupRestoreWindowContent
    {


        private async void AdoptRemoteButton_Click(object sender, RoutedEventArgs e) =>
            await AdoptSyncResolutionAsync(adoptRemote: true);

        private async void AdoptLocalButton_Click(object sender, RoutedEventArgs e) =>
            await AdoptSyncResolutionAsync(adoptRemote: false);

        /// <summary>حسم تعارض المزامنة من داخل البرنامج بزر واحد، بتأكيد واضح ونسخة أمان قبل الاستبدال.</summary>
        private async System.Threading.Tasks.Task AdoptSyncResolutionAsync(bool adoptRemote)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    HostWindow))
                return;
            string snagRecoveryText = string.Empty;
            if (adoptRemote)
            {
                // عدّ تسليم هذا الجهاز الغائب عن السحابة ظاهر
                // في التأكيد قبل التنفيذ، وملف استرجاعه يُحفظ
                // بجانب نسخة الأمان بلا استيراد تلقائي
                CloudSyncStatusText.Text =
                    "جاري فحص نسخة السحابة قبل الاعتماد...";
                var preview = await new GoogleDriveSyncService()
                    .PreviewAdoptRemoteSnagRecoveryAsync(
                        CancellationToken.None);
                if (!preview.Ok)
                {
                    CloudSyncStatusText.Text = preview.Message;
                    AppDialogs.Show(preview.Message, "اعتماد نسخة السحابة",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (preview.Counts is { Total: > 0 } counts)
                    snagRecoveryText =
                        $"\n\nتنبيه ملاحظات التسليم: على هذا الجهاز " +
                        $"{counts.ArabicText} غير موجودة في نسخة السحابة. " +
                        "قبل الاستبدال سيُحفظ ملف استرجاع بها بجانب " +
                        "نسخة الأمان، ولن تُستورد تلقائيًا بعد الاعتماد.";
            }
            string confirmMessage = adoptRemote
                ? "اعتماد نسخة جوجل درايف؟\n\nستُؤخذ نسخة أمان من قاعدة هذا الجهاز أولاً، ثم تُنزَّل نسخة السحابة وتُطبَّق عند إعادة تشغيل البرنامج، وتحل محل قاعدة هذا الجهاز."
                    + snagRecoveryText + "\n\nهل تريد المتابعة؟"
                : "اعتماد نسخة هذا الجهاز؟\n\nستُؤخذ نسخة أمان من نسخة جوجل درايف الحالية أولاً، ثم تُرفع قاعدة هذا الجهاز فوقها وتحل محلها.\n\nهل تريد المتابعة؟";
            if (!SimpleAccountingAppNew.Services.SafeConfirm.Ask(confirmMessage,
                    adoptRemote ? "اعتماد نسخة السحابة" : "اعتماد النسخة المحلية",
                    yesText: adoptRemote ? "نعم، اعتمد السحابة" : "نعم، اعتمد المحلية"))
                return;

            CloudSyncButton.IsEnabled = false;
            AdoptRemoteButton.IsEnabled = false;
            AdoptLocalButton.IsEnabled = false;
            try
            {
                var syncService = new GoogleDriveSyncService();
                var progress = new Progress<string>(text => CloudSyncStatusText.Text = text);
                var result = adoptRemote
                    ? await syncService.AdoptRemoteAsync(progress, CancellationToken.None)
                    : await syncService.AdoptLocalAsync(progress, CancellationToken.None);
                CloudSyncStatusText.Text = result.Message;
                AppDialogs.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK,
                    result.Status is CloudSyncStatus.Downloaded or CloudSyncStatus.Uploaded
                        ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            finally
            {
                CloudSyncButton.IsEnabled = true;
                AdoptRemoteButton.IsEnabled = true;
                AdoptLocalButton.IsEnabled = true;
                RefreshCloudSyncStatus();
            }
        }

        private async void CloudDisconnectButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    HostWindow))
                return;
            // التأكيد يسمي ما يحذفه DisconnectAsync فعلًا: بيانات
            // الدخول وحالة المزامنة دائمًا، والتنزيل المرحّل غير
            // المطبق إن وجد — لا قطع يفاجئ بحذف لم يُذكر
            var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask(
                SettingsPageLogic.DisconnectConfirmation(
                    GoogleDriveSyncService.HasPendingDownload),
                "قطع الاتصال بحساب جوجل", yesText: "نعم، احذف");

            if (!confirm)
            {
                return;
            }

            CloudSyncButton.IsEnabled = false;
            CloudDisconnectButton.IsEnabled = false;
            try
            {
                var syncService = new GoogleDriveSyncService();
                await syncService.DisconnectAsync();
                CloudSyncStatusText.Text = "تم قطع الاتصال بحساب جوجل.";
                RestartButton.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "قطع الاتصال بحساب جوجل", ex.InnerException ?? ex);
            }
            finally
            {
                CloudSyncButton.IsEnabled = true;
                CloudDisconnectButton.IsEnabled = true;
                RefreshCloudSyncStatus();
            }
        }

        private void ReconcileRestoreButton_Click(object sender, RoutedEventArgs e)
        {
            // المصالحة قرار استعادة لا إعدادات فقط: صلاحية Restore صراحة
            // فوق حارس صفحة الإعدادات (ManageSettings)
            if (!PermissionService.RequireOrWarn(AppPermission.Restore,
                    HostWindow))
                return;

            var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask("اعتبار النسخة المستعادة هي الأساس؟\n\n" + "• تصبح النسخة المستعادة هي المعتمدة، وتُرفع إلى جوجل درايف في المزامنة التالية " + "بدل نسختها الحالية ما دامت نسخة درايف على آخر اتفاق معروف.\n" + "• إن كانت نسخة درايف قد تقدّمت من جهاز آخر بعد آخر اتفاق، فلن تُكتب فوقها: " + "سيمنع حارس الرفع ذلك ويعرض التعارض كالمعتاد.\n" + "• يُلغى أي تنزيل سحابي مرحّل حتى لا يمحو المستعادة عند إعادة التشغيل.\n\n" + "هل تريد المتابعة؟", "مصالحة حالة المزامنة بعد الاستعادة", yesText: "نعم، استعد");

            if (!confirm)
                return;

            try
            {
                RestoreReconciliationResult result =
                    GoogleDriveSyncService.ReconcileRestoredDatabaseAsBaseline();
                AppDialogs.Show(
                    result.Message + (result.Success
                        ? "\n\nاضغط «مزامنة الآن» لرفع النسخة المستعادة إلى جوجل درايف."
                        : string.Empty),
                    "مصالحة حالة المزامنة بعد الاستعادة",
                    MessageBoxButton.OK,
                    result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    "فشلت المصالحة ولم يتغير شيء.\n\n" +
                    ArabicError.Format("مصالحة حالة المزامنة",
                        ex.InnerException ?? ex),
                    "مصالحة حالة المزامنة بعد الاستعادة",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                RefreshCloudSyncStatus();
            }
        }

        private void RestartButton_Click(object sender, RoutedEventArgs e)
        {
            var confirm = SimpleAccountingAppNew.Services.SafeConfirm.Ask("توجد تحديثات سحابية معلقة تحتاج إعادة تشغيل لتطبيقها.\n\nهل تريد إعادة تشغيل البرنامج الآن؟", "إعادة تشغيل البرنامج");

            if (confirm)
            {
                // إعادة تشغيل آمنة مع قفل النسخة الواحدة ومزامنة الإغلاق:
                // النسخة الجديدة تنتظر خروج هذه قبل أن تبدأ (App.RestartApplication)
                App.RestartApplication("تطبيق تنزيل سحابي مرحّل");
            }
        }


        // section=cloudSync (بند تعارضات المزامنة بلا تعارضات):
        // تمرير لبطاقة المزامنة حتى لو الصفحة مفتوحة أصلًا
        public override void ApplyShellParameters(
            Services.Navigation.NavigationParameters parameters)
        {
            if (parameters.GetString(
                    Services.Navigation.ShellParameterKeys.Section)
                == "cloudSync")
                _pendingScrollToCloudSync = true;
        }

        public override void RefreshOnActivate()
        {
            LoadBackupFiles();
            CheckCloudSyncStatus();
            RefreshCloudSyncStatus();
            if (_pendingScrollToCloudSync && IsLoaded)
            {
                _pendingScrollToCloudSync = false;
                Dispatcher.BeginInvoke(
                    new Action(ScrollToCloudSyncCard),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        private void ScrollToCloudSyncCard()
        {
            _pendingScrollToCloudSync = false;
            CloudSyncCard.BringIntoView();
            var originalBrush = CloudSyncCard.BorderBrush;
            var originalThickness = CloudSyncCard.BorderThickness;
            CloudSyncCard.BorderBrush =
                SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningBrush");
            CloudSyncCard.BorderThickness = new Thickness(3);
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                CloudSyncCard.BorderBrush = originalBrush;
                CloudSyncCard.BorderThickness = originalThickness;
            };
            timer.Start();
            if (ReconcileRestoreButton.Visibility == Visibility.Visible)
                ReconcileRestoreButton.Focus();
            else
                CloudSyncButton.Focus();
        }

        public override void OnHostClosing()
        {
            // مسار إغلاق موحد: نسخة «عند الخروج» مسؤولية إغلاق
            // البرنامج وحده (App.OnExit بصيغة ExitBackup_ وتدويرها).
            // إغلاق هذه النافذة كان يصنع نسخة ثانية بصيغة
            // AutoBackup_ وبحظر متزامن على خيط الواجهة، فيتضاعف
            // النسخ وتختلف الصيغة والتدوير بين مسارين.
            _autoBackupTimer?.Stop();
            Cleanup();
        }

        private void AutoBackupCheckBox_CheckedChanged(object sender, RoutedEventArgs e)
        {
            if (_backupService == null || _initializing)
                return;
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, HostWindow))
            {
                AutoBackupCheckBox.IsChecked =
                    SettingsManager.CurrentSettings?.AutoBackup ?? true;
                return;
            }
            bool wanted = AutoBackupCheckBox.IsChecked == true;
            bool previous = SettingsManager.CurrentSettings?.AutoBackup ?? true;
            if (SettingsManager.CurrentSettings != null)
            {
                SettingsManager.CurrentSettings.AutoBackup = wanted;
                if (!SettingsManager.TrySaveSettings(out string? saveError))
                {
                    SettingsManager.CurrentSettings.AutoBackup = previous;
                    AutoBackupCheckBox.IsChecked = previous;
                    AppDialogs.Show(
                        "تعذر حفظ خيار النسخ التلقائي، فبقي على قيمته السابقة: "
                        + saveError,
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            UpdateTimerInterval();
        }

        private void BackupIntervalComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_backupService == null || _initializing
                || BackupIntervalComboBox.SelectedIndex < 0
                || BackupIntervalComboBox.SelectedIndex > 3)
                return;
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, HostWindow))
            {
                BackupIntervalComboBox.SelectedIndex = Math.Clamp(
                    SettingsManager.CurrentSettings?.BackupIntervalIndex ?? 0, 0, 3);
                return;
            }
            int wanted = BackupIntervalComboBox.SelectedIndex;
            int previous = SettingsManager.CurrentSettings?.BackupIntervalIndex ?? 0;
            if (SettingsManager.CurrentSettings != null)
            {
                SettingsManager.CurrentSettings.BackupIntervalIndex = wanted;
                if (!SettingsManager.TrySaveSettings(out string? saveError))
                {
                    SettingsManager.CurrentSettings.BackupIntervalIndex = previous;
                    BackupIntervalComboBox.SelectedIndex =
                        Math.Clamp(previous, 0, 3);
                    AppDialogs.Show(
                        "تعذر حفظ فترة النسخ، فبقيت على قيمتها السابقة: "
                        + saveError,
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            UpdateTimerInterval();
        }
        // ===== إعدادات النسخة الشاملة المجدولة والتشفير =====
        // انتقلت من صفحة الإعدادات بقرار توحيد النسخ هنا، بنفس
        // المنطق والتحقق والرسائل والصلاحيات ومفاتيح الإعدادات.

        private void SelectFullBackupDestinationButton_Click(object sender, RoutedEventArgs e)
        {
            var folderDialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "اختر مجلد وجهة النسخة الشاملة المجدولة (محلي فقط)",
                InitialDirectory = !string.IsNullOrWhiteSpace(FullBackupDestinationTextBox.Text)
                    ? FullBackupDestinationTextBox.Text
                    : AppProfile.InitialDirectory
            };
            if (folderDialog.ShowDialog() != true)
                return;
            try
            {
                // وجهة داخل مجلد مرفقات مرفوضة قبل اعتمادها
                new BackupService(null).ValidateFullBackupDestination(folderDialog.FolderName);
                FullBackupDestinationTextBox.Text = folderDialog.FolderName;
                // الصندوق للقراءة فقط فيتجاهله متتبع الاتساخ
                MarkTrackedDirty();
            }
            catch (Exception ex)
            {
                AppDialogs.Show(
                    ArabicError.Format("اعتماد وجهة النسخة الشاملة",
                        ex.InnerException ?? ex),
                    "وجهة النسخة الشاملة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
