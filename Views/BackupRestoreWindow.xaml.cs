using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views.Ui;
using System.IO;
using System.Windows.Threading;
using System.ComponentModel;

namespace SimpleAccountingAppNew.Views
{
    public partial class BackupRestoreWindowContent : ReportsAdminContentBase, INotifyPropertyChanged
    {
        private readonly BackupService _backupService;
        private readonly CloudSyncService _cloudSyncService;
        private readonly string _backupPath;
        private DispatcherTimer? _autoBackupTimer;
        private string _selectedBackupPath;
        // أثناء التهيئة تُضبط القيم من الإعدادات: معالجات
        // التغيير لا تحفظ ولا تطلب صلاحية ولا تحذف عندها
        private bool _initializing = true;
        private Button? _mergeConflictsButton;
        private bool _pendingScrollToCloudSync;

        public string BackupPath
        {
            get { return _selectedBackupPath; }
            set
            {
                _selectedBackupPath = value;
                OnPropertyChanged(nameof(BackupPath));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public BackupRestoreWindowContent(bool scrollToCloudSync = false)
        {
            _pendingScrollToCloudSync = scrollToCloudSync;
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton );
            SetUnsavedChangesTitle("النسخ الاحتياطي والاستعادة");

            // Initialize services
            _backupService = new BackupService(
                AppDbContextFactory.Default.CreateDbContext());
            if (!AppProfile.IsTrial)
            {
                // إنتاجيًا PostgreSQL على سيرفر مُدار: النسخ
                // والاستعادة والمزامنة خادمية (pg_dump/WAL/PITR)،
                // وصفحة ملفات SQLite المحلية معطلة حتى لا توهم
                // بحماية لا تحمي قاعدة السيرفر.
                _cloudSyncService = new CloudSyncService();
                _backupPath = string.Empty;
                _selectedBackupPath = string.Empty;
                IsEnabled = false;
                GuardWindowPermissionOnLoad(AppPermission.Backup);
                _initializing = false;
                Loaded += (_, _) => AppDialogs.Show(
                    "النسخ الاحتياطي والاستعادة إنتاجيًا على السيرفر "
                    + "المُدار لقاعدة PostgreSQL (نسخ خادمية وWAL/PITR)، "
                    + "وليست ملفات SQLite على هذا الجهاز. هذه الصفحة "
                    + "معطلة هنا حتى لا تعطي حماية وهمية؛ حالة النسخ "
                    + "الخادمية من مسؤول السيرفر وصفحة PostgreSQL.",
                    "PostgreSQL — نسخ خادمي");
                return;
            }
            _cloudSyncService = new CloudSyncService();
            // مجلد النسخ من الإعدادات الموحدة نفسها
            _backupPath = _backupService.GetBackupPath();
            _selectedBackupPath = _backupPath;

            // Initialize UI
            BackupPathTextBox.Text = _backupPath;
            AutoBackupCheckBox.IsChecked = SettingsManager.CurrentSettings?.AutoBackup ?? true;
            BackupIntervalComboBox.SelectedIndex =
                Math.Clamp(SettingsManager.CurrentSettings?.BackupIntervalIndex ?? 0, 0, 3);
            KeepLast10BackupsCheckBox.IsChecked =
                SettingsManager.CurrentSettings?.KeepLast10AutomaticBackups ?? true;
            LoadMovedBackupSettings();
            // تنفيذ الحد عند الفتح نفسه: ما تراكم فوق 10 تلقائية
            // قبل هذا الإصلاح يُدوَّر الآن، لا بعد النسخ التالي فقط
            if (KeepLast10BackupsCheckBox.IsChecked == true)
                CleanupOldBackups();

            // Setup auto backup timer
            SetupAutoBackupTimer();

            // Load backup files
            LoadBackupFiles();

            // Check cloud sync status
            CheckCloudSyncStatus();
            RefreshCloudSyncStatus();
            if (_pendingScrollToCloudSync)
                Loaded += (_, _) => Dispatcher.BeginInvoke(
                    new Action(ScrollToCloudSyncCard),
                    System.Windows.Threading.DispatcherPriority.Loaded);

            // إيقاف المؤقّت انتقل إلى OnHostClosing (Closed عبر
            // الـwrapper؛ داخل Shell عند التخلص الصريح فقط).

            // النسخ Admin/Manager مهما كان مسار الفتح؛ الاستعادة
            // نفسها Admin فقط (PermissionService.AdminOnlyPermissions)
            // وتُحرس عند كل زر استعادة داخل الصفحة
            GuardWindowPermissionOnLoad(AppPermission.Backup);
            // تتبع اتساخ مقيد بعناصر إعدادات النسخ المنقولة من
            // الإعدادات وحدها: بقية عناصر الصفحة تحفظ فورًا أو
            // أفعال، فلا مطالبة مغادرة كاذبة بسببها، وتعديل
            // التشفير/الجدولة لا يضيع صامتًا عند المغادرة
            EnableDirtyTracking(source =>
                source is FrameworkElement element
                && MovedBackupSettingsControls.Contains(element.Name));
            ResetTrackedDirty();
            _initializing = false;
        }

        private static readonly HashSet<string>
            MovedBackupSettingsControls = new()
            {
                "FullBackupDestinationTextBox",
                "FullBackupScheduleCheckBox",
                "FullBackupIntervalComboBox",
                "BackupEncryptionCheckBox",
                "BackupEncryptionPasswordBox",
                "BackupEncryptionConfirmBox"
            };

        /// <summary>
        /// إعدادات النسخة الشاملة المجدولة والتشفير: انتقلت من
        /// الإعدادات إلى هنا بقرار توحيد النسخ في هذه الصفحة،
        /// بنفس المفاتيح والقيم الافتراضية تمامًا.
        /// </summary>
        private void LoadMovedBackupSettings()
        {
            FullBackupDestinationTextBox.Text =
                SettingsManager.CurrentSettings?.FullBackupDestinationPath ?? string.Empty;
            FullBackupScheduleCheckBox.IsChecked =
                SettingsManager.CurrentSettings?.FullBackupScheduleEnabled ?? true;
            FullBackupIntervalComboBox.SelectedIndex =
                (SettingsManager.CurrentSettings?.FullBackupIntervalDays ?? 7) switch
                {
                    <= 1 => 0,
                    >= 30 => 2,
                    _ => 1
                };
            BackupEncryptionCheckBox.IsChecked =
                SettingsManager.CurrentSettings?.BackupEncryptionEnabled ?? false;
            BackupEncryptionPasswordBox.Clear();
            BackupEncryptionConfirmBox.Clear();
            RefreshBackupEncryptionStatus();
        }

        // حفظ حارس المغادرة بمسار زر الحفظ نفسه
        public override Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(!HasUnsavedChanges || SaveBackupSettings());

        public override void DiscardUnsavedChanges()
        {
            using (SuspendDirtyTracking())
            {
                LoadMovedBackupSettings();
            }
            ResetTrackedDirty();
        }

        /// <summary>حالة النسخة الشاملة: آخر نسخة وتنبيه القدم إن مرت الفترة بلا نسخة.</summary>
        private void RefreshFullBackupStatus()
        {
            try
            {
                var settings = SettingsManager.CurrentSettings;
                var decision = _backupService.GetFullBackupScheduleDecision();
                string last = settings?.LastFullBackupUtc.HasValue == true
                    ? $"آخر نسخة شاملة: {settings.LastFullBackupUtc!.Value.ToLocalTime():yyyy-MM-dd HH:mm}"
                    : "لا توجد نسخة شاملة بعد";
                FullBackupStatusTextBlock.Text = decision.WarningMessage != null
                    ? "⚠️ " + last + " — " + decision.WarningMessage.Replace("\n", " ")
                    : last + (decision.State == FullBackupScheduleState.Disabled
                        ? " — الجدولة معطلة"
                        : string.IsNullOrWhiteSpace(settings?.FullBackupDestinationPath)
                            ? " — اختر وجهة النسخة الشاملة المجدولة أدناه في هذه الصفحة"
                            : $" — الوجهة المجدولة: {settings.FullBackupDestinationPath}");
                FullBackupStatusTextBlock.Foreground = decision.WarningMessage != null
                    ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningTextBrush")
                    : SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush");
                // تجربة الاستعادة وحالة الحماية الصادقة (بند 6)
                string trialText = RestoreTrialService.TrialStalenessText(
                    settings?.LastSuccessfulRestoreTrialUtc,
                    DateTime.UtcNow,
                    settings?.RestoreTrialIntervalDays ?? 30);
                if (!string.IsNullOrWhiteSpace(
                        settings?.LastRestoreTrialBackupName))
                    trialText += $" آخر نسخة مجرَّبة: {settings!.LastRestoreTrialBackupName}" +
                        (settings.LastRestoreTrialSuccess
                            ? " (ناجحة)." : " (فاشلة).");
                RestoreTrialStatusTextBlock.Text = trialText;
                RestoreTrialStatusTextBlock.Foreground =
                    RestoreTrialService.IsTrialStale(
                        settings?.LastSuccessfulRestoreTrialUtc,
                        DateTime.UtcNow,
                        settings?.RestoreTrialIntervalDays ?? 30)
                        ? SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningTextBrush")
                        : SimpleAccountingAppNew.Services.ThemeService.Brush("UiTextSecondaryBrush");
                ProtectionStatusTextBlock.Text =
                    _backupService.GetProtectionStatus().SummaryText;
            }
            catch
            {
                // سطر حالة لا يعطل نافذة النسخ
            }
        }

        private void LoadBackupFiles()
        {
            RefreshFullBackupStatus();
            try
            {
                var backupFiles = _backupService.GetBackupEntries();
                BackupFilesListBox.ItemsSource = backupFiles;

                if (backupFiles.Count == 0)
                {
                    BackupInfoTextBlock.Text = "لا توجد نسخ احتياطية حالياً";
                }
                else
                {
                    BackupInfoTextBlock.Text = $"تم العثور على {backupFiles.Count} نسخة احتياطية";
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "تحميل ملفات النسخ الاحتياطي", ex.InnerException ?? ex);
            }
        }

        private void CheckCloudSyncStatus()
        {
            try
            {
                if (_cloudSyncService.IsCloudSyncAvailable())
                {
                    int cloudBackupCount = _cloudSyncService.GetCloudBackupCount();
                    CloudSyncInfoTextBlock.Text = $"متوفر {cloudBackupCount} نسخة سحابية";
                    CloudSyncInfoTextBlock.Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiSuccessTextBrush");
                }
                else
                {
                    CloudSyncInfoTextBlock.Text = "المزامنة السحابية غير متاحة";
                    CloudSyncInfoTextBlock.Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiWarningTextBrush");
                }
            }
            catch (Exception ex)
            {
                CloudSyncInfoTextBlock.Text = ArabicError.Format("التحقق من المزامنة", ex.InnerException ?? ex);
                CloudSyncInfoTextBlock.Foreground = SimpleAccountingAppNew.Services.ThemeService.Brush("UiDangerTextBrush");
            }
        }

        /// <summary>
        /// كلمة سر نسخة مشفرة عند الاستعادة: تُطلب من المستخدم دائمًا
        /// (حتى لو محفوظة) تأكيدًا لمعرفته بها؛ الإلغاء = لا استعادة.
        /// </summary>
        private string? AskBackupPasswordIfEncrypted(string path)
        {
            if (!BackupFileEncryption.IsEncryptedFile(path))
                return string.Empty; // ليست مشفرة: لا كلمة سر مطلوبة
            return BackupPasswordPrompt.Ask(HostWindow,
                $"النسخة «{Path.GetFileName(path)}» مشفرة بكلمة سر.\n" +
                "أدخل كلمة سر التشفير لفكها واستعادتها. كلمة خاطئة أو إلغاء " +
                "يعني عدم استبدال أي شيء.");
        }
    }
}
