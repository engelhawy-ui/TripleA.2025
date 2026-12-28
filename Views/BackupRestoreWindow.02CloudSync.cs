// المزامنة السحابية وإعدادها وقائمة النسخ والمجلدات والمسارات والتنقل.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using System.Diagnostics;
using System.IO;
using System.ComponentModel;
using Microsoft.Win32;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    partial class BackupRestoreWindowContent
    {

        private async void SyncToCloudButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Backup, HostWindow))
                return;
            try
            {
                UpdateStatus("جاري المزامنة مع السحابة...", true);

                bool success = await _cloudSyncService.SyncToCloudAsync();

                if (success)
                {
                    UpdateStatus("تمت المزامنة مع السحابة بنجاح", false);
                    CheckCloudSyncStatus();
                    AppDialogs.Show("تمت المزامنة مع السحابة بنجاح", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    UpdateStatus("فشلت المزامنة مع السحابة", false);
                    AppDialogs.Show(_cloudSyncService.LastError ?? "فشلت المزامنة مع السحابة", "خطأ",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في المزامنة مع السحابة", false);
                ArabicError.Show(HostWindow, "المزامنة مع السحابة", ex.InnerException ?? ex);
            }
        }

        private async void SyncFromCloudButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Restore, HostWindow))
                return;
            try
            {
                UpdateStatus("جاري المزامنة من السحابة...", true);

                bool success = await _cloudSyncService.SyncFromCloudAsync();

                if (success)
                {
                    UpdateStatus("تمت المزامنة من السحابة بنجاح", false);
                    LoadBackupFiles();
                    AppDialogs.Show("تمت المزامنة من السحابة بنجاح", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    UpdateStatus("فشلت المزامنة من السحابة", false);
                    AppDialogs.Show(_cloudSyncService.LastError ?? "فشلت المزامنة من السحابة", "خطأ",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في المزامنة من السحابة", false);
                ArabicError.Show(HostWindow, "المزامنة من السحابة", ex.InnerException ?? ex);
            }
        }

        private async void SetupCloudSyncButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, HostWindow))
                return;
            try
            {
                string? selectedProvider = (CloudProviderComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString();

                if (string.IsNullOrEmpty(selectedProvider))
                {
                    AppDialogs.Show("الرجاء اختيار مزود خدمة سحابية", "تنبيه",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                UpdateStatus($"جاري إعداد المزامنة مع {selectedProvider}...", true);

                bool success = false;

                switch (selectedProvider)
                {
                    case "Google Drive":
                        success = await _cloudSyncService.SetupGoogleDriveSyncAsync();
                        break;
                    case "Dropbox":
                        success = await _cloudSyncService.SetupDropboxSyncAsync();
                        break;
                    case "مجلد محلي":
                        success = await _cloudSyncService.SyncToCloudAsync();
                        break;
                    default:
                        AppDialogs.Show("مزود الخدمة غير مدعوم", "خطأ",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                }

                if (success)
                {
                    UpdateStatus($"تم إعداد المزامنة مع {selectedProvider} بنجاح", false);
                    CheckCloudSyncStatus();
                    AppDialogs.Show($"تم إعداد المزامنة مع {selectedProvider} بنجاح", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    UpdateStatus($"فشل إعداد المزامنة مع {selectedProvider}", false);
                    AppDialogs.Show(_cloudSyncService.LastError ?? $"فشل إعداد المزامنة مع {selectedProvider}", "خطأ",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في إعداد المزامنة", false);
                ArabicError.Show(HostWindow, "إعداد المزامنة", ex.InnerException ?? ex);
            }
        }

        private void BackupFilesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                var selected = BackupFilesListBox.SelectedItem as BackupFileStore.BackupListEntry;

                if (selected != null)
                {
                    BackupInfoTextBlock.Text =
                        $"النوع: {selected.KindLabel}\n" +
                        $"الملف: {selected.Name}\n" +
                        $"تاريخ النسخة: {selected.LastWriteTime:yyyy/MM/dd HH:mm:ss}\n" +
                        $"حجم الملف: {FormatFileSize(selected.SizeBytes)}";
                }
                else
                {
                    BackupInfoTextBlock.Text = "اختر نسخة احتياطية لعرض التفاصيل";
                }
            }
            catch (Exception ex)
            {
                BackupInfoTextBlock.Text = ArabicError.Format("عرض التفاصيل", ex.InnerException ?? ex);
            }
        }

        private string FormatFileSize(long bytes)
        {
            string[] sizes = { "B", "KB", "MB", "GB" };
            double len = bytes;
            int order = 0;
            while (len >= 1024 && order < sizes.Length - 1)
            {
                order++;
                len = len / 1024;
            }
            return $"{len:0.##} {sizes[order]}";
        }

        private void UpdateStatus(string message, bool showProgress)
        {
            StatusTextBlock.Text = message;
            ProgressBar.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;

            if (showProgress)
            {
                // Simulate progress (in real implementation, you'd update based on actual progress)
                ProgressBar.Value = 50;
            }
        }

        private void OpenBackupFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Directory.Exists(_backupPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = _backupPath,
                        UseShellExecute = true
                    });
                }
                else
                {
                    AppDialogs.Show("مجلد النسخ الاحتياطي غير موجود", "معلومات",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح مجلد النسخ الاحتياطي", ex.InnerException ?? ex);
            }
        }

        private void OpenCloudSyncFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string cloudSyncPath = AppProfile.DocumentsPath("AccountingAppCloudSync");

                if (Directory.Exists(cloudSyncPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = cloudSyncPath,
                        UseShellExecute = true
                    });
                }
                else
                {
                    AppDialogs.Show("مجلد المزامنة السحابية غير موجود", "معلومات",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح مجلد المزامنة السحابية", ex.InnerException ?? ex);
            }
        }

        private void ShowBackupPathButton_Click(object sender, RoutedEventArgs e)
        {
            AppDialogs.Show($"مسار مجلد النسخ الاحتياطي:\n\n{_backupPath}\n\n" +
                          $"يمكنك الوصول إلى جميع النسخ الاحتياطية من هذا المجلد.\n\n" +
                          $"الملفات: FullBackup_YYYYMMDD_HHMMSS.zip (شاملة بالمرفقات)، وBackup_YYYYMMDD_HHMMSS.db (قاعدة فقط يدوية)، وDailyBackup_YYYYMMDD.db (يومية قاعدة فقط)",
                          "مسار النسخ الاحتياطي", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ShowCloudSyncPathButton_Click(object sender, RoutedEventArgs e)
        {
            string cloudSyncPath = AppProfile.DocumentsPath("AccountingAppCloudSync");

            AppDialogs.Show($"مسار مجلد المزامنة السحابية:\n\n{cloudSyncPath}\n\n" +
                          $"يمكنك إعداد هذا المجلد للمزامنة مع:\n" +
                          $"- Google Drive\n" +
                          $"- Dropbox\n" +
                          $"- أي خدمة سحابية أخرى",
                          "مسار المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CopyBackupPathButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(_backupPath);
                AppDialogs.Show("تم نسخ مسار النسخ الاحتياطي إلى الحافظة", "نجاح",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "نسخ المسار", ex.InnerException ?? ex);
            }
        }

        private void CopyCloudSyncPathButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string cloudSyncPath = AppProfile.DocumentsPath("AccountingAppCloudSync");
                Clipboard.SetText(cloudSyncPath);
                AppDialogs.Show("تم نسخ مسار المزامنة السحابية إلى الحافظة", "نجاح",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "نسخ المسار", ex.InnerException ?? ex);
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                NavigateToRoute(SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home);
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "فتح الصفحة الرئيسية", ex.InnerException ?? ex);
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Show confirmation dialog before exiting
                var result = SimpleAccountingAppNew.Services.SafeConfirm.Ask("هل أنت متأكد أنك تريد الخروج من التطبيق؟", "تأكيد الخروج", yesText: "نعم، الخروج");

                if (result)
                {
                    App.ShutdownApplication();
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "الخروج من التطبيق", ex.InnerException ?? ex);
            }
        }

        private void BrowseBackupPathButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, HostWindow))
                return;
            try
            {
                // Use OpenFolderDialog instead of FolderBrowserDialog
                var openFolderDialog = new Microsoft.Win32.OpenFileDialog();
                openFolderDialog.Title = "اختر مجلد حفظ النسخ الاحتياطية";
                openFolderDialog.Filter = "Folders|*.none";
                openFolderDialog.CheckFileExists = false;
                openFolderDialog.CheckPathExists = true;
                openFolderDialog.FileName = "Folder Selection";

                if (openFolderDialog.ShowDialog() == true)
                {
                    string? selectedPath = System.IO.Path.GetDirectoryName(openFolderDialog.FileName);
                    if (!string.IsNullOrEmpty(selectedPath))
                    {
                        selectedPath = Path.GetFullPath(selectedPath);
                        if (File.Exists(selectedPath))
                            throw new ArgumentException(
                                "مجلد النسخ يجب أن يكون مجلدًا لا ملفًا: " + selectedPath);
                        Directory.CreateDirectory(selectedPath);

                        // الحفظ المتحقَّق أولًا ثم اعتماد المسار في
                        // الخدمة والواجهة: فشل الحفظ يرجع بكل شيء
                        // للمسار السابق فلا تعمل الجلسة على مجلد
                        // لم يثبت في الإعدادات
                        string previousPath = _selectedBackupPath;
                        string? previousSetting =
                            SettingsManager.CurrentSettings?.BackupPath;
                        if (SettingsManager.CurrentSettings != null)
                        {
                            SettingsManager.CurrentSettings.BackupPath = selectedPath;
                            if (!SettingsManager.TrySaveSettings(out string? saveError))
                            {
                                SettingsManager.CurrentSettings.BackupPath =
                                    previousSetting;
                                AppDialogs.Show(
                                    "تعذر حفظ مجلد النسخ في الإعدادات، فبقي المجلد السابق: "
                                    + saveError,
                                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                                return;
                            }
                        }
                        try
                        {
                            _backupService.SetBackupPath(selectedPath);
                        }
                        catch
                        {
                            if (SettingsManager.CurrentSettings != null)
                            {
                                SettingsManager.CurrentSettings.BackupPath =
                                    previousSetting;
                                SettingsManager.TrySaveSettings(out _);
                            }
                            throw;
                        }
                        _selectedBackupPath = selectedPath;
                        BackupPathTextBox.Text = _selectedBackupPath;
                        OnPropertyChanged(nameof(BackupPath));

                        // Reload backup files from new location
                        LoadBackupFiles();

                        AppDialogs.Show($"تم تغيير مسار حفظ النسخ الاحتياطية إلى:\n{_selectedBackupPath}",
                            "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "اختيار المسار", ex.InnerException ?? ex);
            }
        }
    }
}
