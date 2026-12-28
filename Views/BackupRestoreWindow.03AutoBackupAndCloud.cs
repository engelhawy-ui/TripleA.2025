// النسخ التلقائي وتدويره وحالة المزامنة السحابية وتعارضها وزرها.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using System.Windows.Threading;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    partial class BackupRestoreWindowContent
    {

        private void SetupAutoBackupTimer()
        {
            _autoBackupTimer = new DispatcherTimer();
            _autoBackupTimer.Tick += AutoBackupTimer_Tick;

            // Set timer interval based on selection
            UpdateTimerInterval();

            // Start timer if auto backup is enabled
            if (AutoBackupCheckBox.IsChecked == true)
            {
                _autoBackupTimer.Start();
            }
        }

        private void UpdateTimerInterval()
        {
            if (_autoBackupTimer == null) return;

            _autoBackupTimer.Stop();

            switch (BackupIntervalComboBox.SelectedIndex)
            {
                case 0: // كل يوم
                    _autoBackupTimer.Interval = TimeSpan.FromDays(1);
                    break;
                case 1: // كل أسبوع
                    _autoBackupTimer.Interval = TimeSpan.FromDays(7);
                    break;
                case 2: // كل شهر
                    _autoBackupTimer.Interval = TimeSpan.FromDays(30);
                    break;
                case 3: // عند الخروج من البرنامج
                    _autoBackupTimer.Interval = TimeSpan.MaxValue; // Disable timer
                    break;
                default:
                    _autoBackupTimer.Interval = TimeSpan.FromDays(1);
                    break;
            }

            if (AutoBackupCheckBox.IsChecked == true && BackupIntervalComboBox.SelectedIndex != 3)
            {
                _autoBackupTimer.Start();
            }
        }

        private void AutoBackupTimer_Tick(object? sender, EventArgs e)
        {
            if (AutoBackupCheckBox.IsChecked == true)
            {
                PerformAutoBackup();
            }
        }

        private async void PerformAutoBackup()
        {
            try
            {
                UpdateStatus("جاري إنشاء نسخة احتياطية تلقائية...", true);

                var backupSuccess = await _backupService.CreateBackupAsync();

                if (backupSuccess)
                {
                    // Clean up old backups if option is enabled
                    if (KeepLast10BackupsCheckBox.IsChecked == true)
                    {
                        CleanupOldBackups();
                    }

                    LoadBackupFiles();
                    UpdateStatus("تم إنشاء نسخة احتياطية تلقائية بنجاح", false);
                }
                else
                {
                    UpdateStatus("فشل إنشاء النسخة الاحتياطية التلقائية: " +
                                 (_backupService.LastError ?? string.Empty), false);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus(ArabicError.Format("النسخ الاحتياطي التلقائي", ex.InnerException ?? ex), false);
            }
        }

        private void CleanupOldBackups()
        {
            // حدث Checked قد ينطلق أثناء InitializeComponent قبل
            // تهيئة الخدمة؛ التنظيف عندها يُؤجَّل لاستدعاء المنشئ
            if (_backupService == null)
                return;
            // حذف ولو تدويري: لمستخدم مسجل بلا صلاحية نسخ لا يُنفَّذ
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return;
            // مجموع التلقائية (تلقائية/يومية/إغلاق/شاملة مجدولة)
            // آخر 10 فقط؛ اليدوية ونسخ الأمان وملفات المستخدم
            // خارج التدوير بصيغة الاسم الصارمة في BackupFileStore
            BackupFileStore.CleanupAutomaticBackups(
                _backupService.GetBackupPath(), keep: 10);
        }

        private void KeepLast10BackupsCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_backupService == null || _initializing)
                return;
            // التفعيل يحذف نسخًا بالتدوير: صلاحية نسخ صراحة،
            // وحفظ متحقَّق قبل أي حذف، وتراجع عند فشله
            if (!PermissionService.RequireOrWarn(AppPermission.Backup, HostWindow))
            {
                KeepLast10BackupsCheckBox.IsChecked =
                    SettingsManager.CurrentSettings?.KeepLast10AutomaticBackups ?? true;
                return;
            }
            bool wanted = KeepLast10BackupsCheckBox.IsChecked == true;
            bool previous =
                SettingsManager.CurrentSettings?.KeepLast10AutomaticBackups ?? true;
            if (SettingsManager.CurrentSettings != null)
            {
                SettingsManager.CurrentSettings.KeepLast10AutomaticBackups = wanted;
                if (!SettingsManager.TrySaveSettings(out string? saveError))
                {
                    SettingsManager.CurrentSettings.KeepLast10AutomaticBackups =
                        previous;
                    KeepLast10BackupsCheckBox.IsChecked = previous;
                    AppDialogs.Show(
                        "تعذر حفظ خيار الاحتفاظ بالنسخ، فلم يتغير ولم يُحذف شيء: "
                        + saveError,
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            // التفعيل ينفّذ الحد فورًا ويحدّث القائمة المعروضة
            if (wanted)
            {
                CleanupOldBackups();
                LoadBackupFiles();
            }
        }

        // ---------------------------------------------------------------
        // المزامنة السحابية مع Google Drive (إصدار 1.1.1)
        // ---------------------------------------------------------------

        private void RefreshCloudSyncStatus()
        {
            // مؤشر تعارضات الدمج يُحدَّث دائماً (حتى دون اتصال — التعارضات محلية)
            int mergeConflicts = RefreshMergeConflictsIndicator();
            string conflictsNote = mergeConflicts > 0
                ? $" — فيه {mergeConflicts} بيانات محتاجة اختيارك (زر «اختيار القيم الصحيحة»)."
                : string.Empty;

            // زر مصالحة الاستعادة يظهر ما دامت العلامة قائمة، متصلاً كان
            // الحساب أم لا — المصالحة قرار محلي على حالة المزامنة
            bool restorePending = GoogleDriveSyncService.HasRestoreReconciliationPending;
            ReconcileRestoreButton.Visibility = restorePending
                ? Visibility.Visible : Visibility.Collapsed;
            string restoreNote = restorePending
                ? " — توجد استعادة بانتظار المصالحة: المزامنة التلقائية متوقفة حتى تختار " +
                  "«اعتبار المستعادة هي الأساس» أو تزامِن يدوياً."
                : string.Empty;

            try
            {
                var syncService = new GoogleDriveSyncService();
                bool connected = syncService.IsConnected;
                CloudDisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
                AdoptRemoteButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
                AdoptLocalButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;

                // تحذير المزامنة المحفوظ (منع رفع فوق سحابة أحدث/تعارض) يظهر
                // دائماً في البطاقة حتى لو حدث أثناء المزامنة التلقائية الصامتة،
                // ويختفي وحده بعد أول مزامنة نظيفة ناجحة
                var state = GoogleDriveSyncService.GetSavedState();
                // تحذيرات الدمج التقنية وبيانات الاختيار المعلّقة لا تُعرض
                // كنص خام هنا؛ الثانية لها زرها وملاحظتها البسيطة أعلاه
                bool showWarning = !string.IsNullOrEmpty(state?.LastWarningMessage)
                    && state!.LastWarningKind != GoogleDriveSyncService.WarningKindMergeWarnings
                    && state.LastWarningKind != GoogleDriveSyncService.WarningKindMergeConflicts;
                string warningNote = showWarning
                    ? $" — ⚠ تحذير مزامنة{(state!.LastWarningUtc != null ? $" ({state.LastWarningUtc.Value.ToLocalTime():yyyy/MM/dd HH:mm})" : string.Empty)}: {state.LastWarningMessage}"
                    : string.Empty;
                // تكرار مجلد/ملف درايف: تحذير قائم لا تمسحه مزامنة نظيفة،
                // يزول وحده بعد حذف المكرر وتأكيد بحث لاحق
                foreach (string? duplicateWarning in new[]
                         { state?.DuplicateFolderWarning, state?.DuplicateFileWarning })
                {
                    if (!string.IsNullOrEmpty(duplicateWarning))
                        warningNote += " — ⚠ " + duplicateWarning;
                }

                if (!connected)
                {
                    RestartButton.Visibility = GoogleDriveSyncService.HasPendingDownload
                        ? Visibility.Visible : Visibility.Collapsed;
                    CloudSyncStatusText.Text = "غير متصل بحساب جوجل — اضغط «مزامنة الآن» للاتصال والمزامنة." + restoreNote + warningNote + conflictsNote;
                    return;
                }

                string statusText;
                if (state?.LastSyncUtc != null)
                {
                    // UpToDate «محدّثة» لا رفع: الثنائية القديمة
                    // كانت تعرض كل ما ليس تنزيلًا رفعًا إلى السحابة
                    string directionText =
                        SettingsPageLogic.SyncDirectionText(state.LastDirection);
                    string lastSyncLocal = state.LastSyncUtc.Value.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
                    statusText = $"متصل بحساب جوجل — آخر مزامنة: {lastSyncLocal} ({directionText})";
                }
                else
                {
                    statusText = "متصل بحساب جوجل — لم تتم أي مزامنة بعد.";
                }

                if (GoogleDriveSyncService.HasPendingDownload)
                {
                    statusText += " — توجد نسخة أحدث تم تنزيلها: أعد تشغيل البرنامج لتطبيقها.";
                    RestartButton.Visibility = Visibility.Visible;
                }
                else
                {
                    RestartButton.Visibility = Visibility.Collapsed;
                }

                if (state?.LastConflictUtc != null)
                {
                    statusText += $" — آخر تعارض: {state.LastConflictUtc.Value.ToLocalTime():yyyy/MM/dd HH:mm} (محفوظ كملف تعارض).";
                }

                CloudSyncStatusText.Text = statusText + restoreNote + warningNote + conflictsNote;
            }
            catch
            {
                CloudSyncStatusText.Text = "حالة المزامنة غير متاحة حالياً." + conflictsNote;
            }
        }

        /// <summary>
        /// تحديث زر/مؤشر تعارضات الدمج بجانب بطاقة المزامنة: يُنشئ الزر عند أول حاجة
        /// ويُظهره فقط عندما توجد تعارضات غير محسومة في القاعدة الحية. يعيد العدد.
        /// </summary>
        private int RefreshMergeConflictsIndicator()
        {
            int count = 0;
            try
            {
                count = GoogleDriveSyncService.CountUnresolvedMergeConflicts();
            }
            catch
            {
                count = 0;
            }

            if (_mergeConflictsButton == null && CloudSyncButton.Parent is Panel buttonsPanel)
            {
                _mergeConflictsButton = new Button
                {
                    Padding = new Thickness(15, 8, 15, 8),
                    Margin = new Thickness(10, 0, 0, 8),
                    FontSize = 12,
                    Visibility = Visibility.Collapsed
                };
                if (TryFindResource("SecondaryButtonStyle") is Style secondaryStyle)
                {
                    _mergeConflictsButton.Style = secondaryStyle;
                }
                _mergeConflictsButton.Click += MergeConflictsButton_Click;
                buttonsPanel.Children.Add(_mergeConflictsButton);
            }

            if (_mergeConflictsButton != null)
            {
                _mergeConflictsButton.Content = $"اختيار القيم الصحيحة ({count})";
                _mergeConflictsButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            return count;
        }

        private void MergeConflictsButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    HostWindow))
                return;
            var window = new MergeConflictsWindow(GoogleDriveSyncService.GetLiveDatabasePath())
            {
                Owner = HostWindow
            };
            window.ShowDialog();
            RefreshCloudSyncStatus();
        }

        private async void CloudSyncButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings,
                    HostWindow))
                return;
            CloudSyncButton.IsEnabled = false;
            CloudDisconnectButton.IsEnabled = false;
            try
            {
                var syncService = new GoogleDriveSyncService();
                var progress = new Progress<string>(text => CloudSyncStatusText.Text = text);

                // الاتصال أولاً إن لم يوجد اتصال محفوظ — خطوة صريحة بطلب المستخدم (تفتح المتصفح)
                if (!syncService.IsConnected)
                {
                    CloudSyncStatusText.Text = "جارٍ فتح المتصفح لتسجيل الدخول إلى حساب جوجل…";
                    try
                    {
                        await syncService.ConnectAsync(CancellationToken.None);
                    }
                    catch (ClientSecretMissingException ex)
                    {
                        AppDialogs.Show(
                            ArabicError.Format("الاتصال بحساب جوجل", ex),
                            "ملف بيانات اعتماد جوجل مفقود", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    catch (Exception)
                    {
                        AppDialogs.Show("لم يكتمل تسجيل الدخول إلى حساب جوجل. تأكد من اتصال الإنترنت ومن إتمام خطوات الدخول في المتصفح ثم حاول مرة أخرى.", "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }

                var result = await syncService.SyncAsync(progress, CancellationToken.None);

                switch (result.Status)
                {
                    case CloudSyncStatus.Uploaded:
                        CloudSyncStatusText.Text = $"تمت المزامنة {DateTime.Now:HH:mm} — تم رفع قاعدة البيانات إلى جوجل درايف.";
                        break;

                    case CloudSyncStatus.UpToDate:
                        CloudSyncStatusText.Text = $"تمت المزامنة {DateTime.Now:HH:mm} — قاعدة البيانات محدّثة.";
                        break;

                    case CloudSyncStatus.Downloaded:
                        // نجاح المزامنة لا يقاطع المستخدم بنافذة؛ نص الحالة
                        // وزر إعادة التشغيل في البطاقة يكفيان
                        CloudSyncStatusText.Text = result.Message;
                        break;

                    case CloudSyncStatus.Conflict:
                        CloudSyncStatusText.Text = "بيانات هذا الجهاز والسحابة مختلفة ومحتاجة قرارك — راجع الرسالة.";
                        AppDialogs.Show(result.Message, "المزامنة محتاجة قرارك", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.Merged:
                        CloudSyncStatusText.Text = result.Message;
                        break;

                    case CloudSyncStatus.UnrecognizedLocalDatabase:
                        CloudSyncStatusText.Text = result.Message;
                        AppDialogs.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.BlockedRemoteNewer:
                        CloudSyncStatusText.Text = result.Message;
                        AppDialogs.Show(result.Message, "المزامنة محتاجة قرارك", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;

                    case CloudSyncStatus.NotConnected:
                        CloudSyncStatusText.Text = result.Message;
                        break;

                    default:
                        CloudSyncStatusText.Text = result.Message;
                        AppDialogs.Show(result.Message, "المزامنة السحابية", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;
                }
            }
            finally
            {
                CloudSyncButton.IsEnabled = true;
                CloudDisconnectButton.IsEnabled = true;
                RefreshCloudSyncStatus();
            }
        }
    }
}
