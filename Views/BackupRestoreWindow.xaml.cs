using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using System.ComponentModel;
using Microsoft.Win32;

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

        public BackupRestoreWindowContent()
        {
            InitializeComponent();
            RegisterShellChrome(HomeButton, ExitButton, ShellSidebar);
            SetUnsavedChangesTitle("النسخ الاحتياطي والاستعادة");

            // Initialize services
            _backupService = new BackupService(new AppDbContext());
            _cloudSyncService = new CloudSyncService();
            // مجلد النسخ من الإعدادات الموحدة نفسها التي تحررها صفحة الإعدادات
            _backupPath = _backupService.GetBackupPath();
            _selectedBackupPath = _backupPath;

            // Initialize UI
            BackupPathTextBox.Text = _backupPath;
            AutoBackupCheckBox.IsChecked = SettingsManager.CurrentSettings?.AutoBackup ?? true;
            BackupIntervalComboBox.SelectedIndex =
                Math.Clamp(SettingsManager.CurrentSettings?.BackupIntervalIndex ?? 0, 0, 3);
            KeepLast10BackupsCheckBox.IsChecked =
                SettingsManager.CurrentSettings?.KeepLast10AutomaticBackups ?? true;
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

            // إيقاف المؤقّت انتقل إلى OnHostClosing (Closed عبر
            // الـwrapper؛ داخل Shell عند التخلص الصريح فقط).

            // النسخ والاستعادة Admin/Manager فقط مهما كان مسار الفتح
            GuardWindowPermissionOnLoad(AppPermission.Backup);
            _initializing = false;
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
                        ? " — الجدولة معطلة من الإعدادات"
                        : string.IsNullOrWhiteSpace(settings?.FullBackupDestinationPath)
                            ? " — اختر وجهة النسخة الشاملة المجدولة من الإعدادات"
                            : $" — الوجهة المجدولة: {settings.FullBackupDestinationPath}");
                FullBackupStatusTextBlock.Foreground = decision.WarningMessage != null
                    ? System.Windows.Media.Brushes.DarkOrange
                    : System.Windows.Media.Brushes.Gray;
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
                        ? System.Windows.Media.Brushes.DarkOrange
                        : System.Windows.Media.Brushes.Gray;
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
                    CloudSyncInfoTextBlock.Foreground = System.Windows.Media.Brushes.Green;
                }
                else
                {
                    CloudSyncInfoTextBlock.Text = "المزامنة السحابية غير متاحة";
                    CloudSyncInfoTextBlock.Foreground = System.Windows.Media.Brushes.Orange;
                }
            }
            catch (Exception ex)
            {
                CloudSyncInfoTextBlock.Text = ArabicError.Format("التحقق من المزامنة", ex.InnerException ?? ex);
                CloudSyncInfoTextBlock.Foreground = System.Windows.Media.Brushes.Red;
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

        /// <summary>
        /// تجربة استعادة النسخة المختارة من القائمة (أو أحدث
        /// نسخة إن لم تُختر) في بيئة معزولة لا تمس الحية، مع
        /// تقرير عربي مفصل وتسجيل النتيجة وتاريخها.
        /// </summary>
        private async void TrialRestoreButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Restore, HostWindow))
                return;
            try
            {
                var selected = BackupFilesListBox.SelectedItem
                    as BackupFileStore.BackupListEntry;
                selected ??= _backupService.GetBackupEntries()
                    .FirstOrDefault();
                if (selected == null)
                {
                    MessageBox.Show(
                        "لا توجد نسخة احتياطية لتجربة استعادتها بعد. " +
                        "أنشئ نسخة أولًا ثم جرّب استعادتها.",
                        "تجربة استعادة", MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }
                string? password = AskBackupPasswordIfEncrypted(
                    selected.FullPath);
                if (password == null)
                {
                    UpdateStatus(
                        "أُلغيت تجربة الاستعادة — لم تُدخل كلمة سر النسخة المشفرة",
                        false);
                    return;
                }
                UpdateStatus(
                    $"جاري تجربة استعادة «{selected.Name}» في بيئة معزولة...",
                    true);
                TrialRestoreButton.IsEnabled = false;
                try
                {
                    var report = await _backupService.TrialRestoreAsync(
                        selected.FullPath,
                        string.IsNullOrEmpty(password) ? null : password);
                    UpdateStatus(report.Success
                        ? "نجحت تجربة الاستعادة — النسخة سليمة"
                        : "فشلت تجربة الاستعادة — راجع التقرير", false);
                    MessageBox.Show(report.ToDetailedText(),
                        "تقرير تجربة الاستعادة", MessageBoxButton.OK,
                        report.Success
                            ? MessageBoxImage.Information
                            : MessageBoxImage.Warning);
                }
                finally
                {
                    TrialRestoreButton.IsEnabled = true;
                    RefreshFullBackupStatus();
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في تجربة الاستعادة", false);
                ArabicError.Show(HostWindow, "تجربة الاستعادة",
                    ex.InnerException ?? ex);
            }
        }

        private async void CreateBackupButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Backup, HostWindow))
                return;
            try
            {
                bool full = FullBackupRadio.IsChecked == true;
                UpdateStatus(full
                    ? "جاري إنشاء نسخة شاملة بالمرفقات..."
                    : "جاري إنشاء نسخة قاعدة بيانات فقط...", true);

                // التشفير مفعَّل: الاسم والمرشح .enc صراحة حتى يرى
                // المستخدم أنه يحفظ نسخة مشفرة لا قاعدة صريحة.
                bool encrypt = BackupEncryptionPolicy.IsEnabled;
                string encSuffix = encrypt ? BackupFileEncryption.EncryptedExtension : string.Empty;
                SaveFileDialog saveFileDialog = new SaveFileDialog();
                if (full)
                {
                    saveFileDialog.Filter = encrypt
                        ? "نسخة شاملة مشفرة (*.zip.enc)|*.zip.enc"
                        : "نسخة شاملة بالمرفقات (*.zip)|*.zip";
                    saveFileDialog.DefaultExt = ".zip" + encSuffix;
                    saveFileDialog.FileName =
                        $"{BackupFileStore.FullManualPrefix}{DateTime.Now:yyyyMMdd_HHmmss}.zip{encSuffix}";
                    saveFileDialog.Title = encrypt
                        ? "حفظ النسخة الشاملة المشفرة بالمرفقات"
                        : "حفظ النسخة الشاملة بالمرفقات";
                }
                else
                {
                    saveFileDialog.Filter = encrypt
                        ? "قاعدة بيانات مشفرة (*.db.enc)|*.db.enc"
                        : "قاعدة بيانات فقط (*.db)|*.db";
                    saveFileDialog.DefaultExt = ".db" + encSuffix;
                    saveFileDialog.FileName = $"Backup_{DateTime.Now:yyyyMMdd_HHmmss}.db{encSuffix}";
                    saveFileDialog.Title = encrypt
                        ? "حفظ نسخة قاعدة البيانات المشفرة"
                        : "حفظ نسخة قاعدة البيانات فقط";
                }
                saveFileDialog.InitialDirectory = _selectedBackupPath;

                if (saveFileDialog.ShowDialog() != true)
                {
                    UpdateStatus("أُلغي إنشاء النسخة الاحتياطية", false);
                    return;
                }

                // مسار القاعدة الحية تحلّه الخدمة (DataMigration) لا إعدادات الواجهة
                if (full)
                {
                    BackupFileStore.FullBackupInfo info =
                        await _backupService.CreateFullBackupAsync(saveFileDialog.FileName);
                    UpdateStatus("تم إنشاء النسخة الشاملة بالمرفقات بنجاح", false);
                    LoadBackupFiles();
                    string skippedNote = info.Skipped.Count > 0
                        ? $"\nتُخطي {info.Skipped.Count} عنصر (روابط رمزية/مستثنى) وسُجّل في بيان الأرشيف."
                        : string.Empty;
                    MessageBox.Show(
                        $"تم إنشاء النسخة الشاملة بالمرفقات بنجاح!\nالمسار: {info.ArchivePath}\n" +
                        $"ملفات المرفقات: {info.AttachmentFileCount} ({FormatFileSize(info.AttachmentBytes)})\n" +
                        $"حجم الأرشيف: {FormatFileSize(info.ArchiveBytes)}{skippedNote}",
                        "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    string? actualPath = await _backupService
                        .CreateDirectBackupWithPathAsync(saveFileDialog.FileName);
                    if (actualPath != null)
                    {
                        UpdateStatus("تم إنشاء نسخة قاعدة البيانات بنجاح", false);
                        LoadBackupFiles();
                        MessageBox.Show(
                            $"تم إنشاء نسخة قاعدة بيانات فقط بنجاح!\nالمسار: {actualPath}\n" +
                            $"حجم الملف: {new FileInfo(actualPath).Length:N0} بايت",
                            "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        UpdateStatus("فشل إنشاء النسخة الاحتياطية", false);
                        MessageBox.Show(
                            "فشل إنشاء النسخة الاحتياطية. " +
                            (_backupService.LastError ?? string.Empty), "خطأ",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في إنشاء النسخة الاحتياطية", false);
                ArabicError.Show(HostWindow, "إنشاء النسخة الاحتياطية", ex.InnerException ?? ex);
            }
        }

        private async void RestoreBackupButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Restore, HostWindow))
                return;
            try
            {
                var selected = BackupFilesListBox.SelectedItem as BackupFileStore.BackupListEntry;

                if (selected == null)
                {
                    MessageBox.Show("الرجاء اختيار نسخة احتياطية للاستعادتها", "تنبيه",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                string confirmText = selected.Kind == BackupFileStore.BackupKind.FullWithAttachments
                    ? "هل أنت متأكد من استعادة هذه النسخة الشاملة بالمرفقات؟\n\n" +
                      "سيتم استبدال قاعدة البيانات الحالية وملفات المرفقات (صور الموقع وملفات العملاء والموظفين والعقود) بمحتوى الأرشيف.\n\n" +
                      "قبل الاستبدال تُنشأ تلقائيًا نسخة أمان شاملة من الحالي، ويُتحقق من بصمات الأرشيف وسلامة قاعدته؛ أرشيف تالف يُرفض دون مساس بالحالي."
                    : "هل أنت متأكد من استعادة هذه النسخة (قاعدة بيانات فقط)؟\n\n" +
                      "سيتم استبدال قاعدة البيانات الحالية، وتبقى ملفات المرفقات الحالية كما هي.\n\n" +
                      "قبل الاستبدال تُنشأ تلقائيًا نسخة أمان من القاعدة الحالية.";

                bool result = SimpleAccountingAppNew.Services.SafeConfirm.Ask(confirmText, "تأكيد الاستعادة", yesText: "نعم، استعد");

                if (!result)
                    return;

                string? backupPassword = AskBackupPasswordIfEncrypted(selected.FullPath);
                if (backupPassword == null)
                {
                    UpdateStatus("أُلغيت الاستعادة — لم تُدخل كلمة سر النسخة المشفرة", false);
                    return;
                }

                UpdateStatus("جاري استعادة النسخة الاحتياطية...", true);

                bool success = await _backupService.RestoreBackupAsync(
                    selected.FullPath,
                    string.IsNullOrEmpty(backupPassword) ? null : backupPassword);

                if (success)
                {
                    UpdateStatus("تم استعادة النسخة الاحتياطية بنجاح", false);
                    // بند 7 (تنسيق واجهة الاستعادة، أقل تغيير): فرض إعادة
                    // التشغيل فوراً مع خيار مصالحة المزامنة، بدل رسالة
                    // «يرجى إعادة التشغيل» التي كانت تترك العمل على بيانات
                    // قديمة في الذاكرة فوق المستعادة. BackupService لا يُلمس.
                    App.HandleRestoreCompleted(HostWindow,
                        $"استعادة من قائمة النسخ: {selected.Name}");
                }
                else
                {
                    UpdateStatus("فشل استعادة النسخة الاحتياطية", false);
                    MessageBox.Show("فشل استعادة النسخة الاحتياطية", "خطأ",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في استعادة النسخة الاحتياطية", false);
                ArabicError.Show(HostWindow, "استعادة النسخة الاحتياطية", ex.InnerException ?? ex);
            }
        }

        private async void RestoreFromFileButton_Click(object sender, RoutedEventArgs e)
        {
            if (!PermissionService.RequireOrWarn(AppPermission.Restore, HostWindow))
                return;
            try
            {
                OpenFileDialog openFileDialog = new OpenFileDialog();
                openFileDialog.Filter =
                    "نسخ TRIPLE.A (*.zip;*.db;*.zip.enc;*.db.enc)|*.zip;*.db;*.zip.enc;*.db.enc|" +
                    "شامل بالمرفقات (*.zip;*.zip.enc)|*.zip;*.zip.enc|" +
                    "قاعدة بيانات فقط (*.db;*.db.enc)|*.db;*.db.enc";
                openFileDialog.Title = "اختر نسخة للاستعادة (شاملة بالمرفقات أو قاعدة فقط، مشفرة أو صريحة)";
                openFileDialog.CheckFileExists = true;
                openFileDialog.CheckPathExists = true;

                if (openFileDialog.ShowDialog() == true)
                {
                    string selectedFile = openFileDialog.FileName;

                    // Verify the file exists
                    if (!File.Exists(selectedFile))
                    {
                        MessageBox.Show("الملف المحدد غير موجود", "خطأ",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    // Get file info
                    FileInfo fileInfo = new FileInfo(selectedFile);
                    string fileSize = FormatFileSize(fileInfo.Length);
                    // مشفرة: النوع من الامتداد الداخلي، وكلمة السر تُطلب
                    // قبل أي استعادة؛ أرشيف شامل مشفر لا يُفحص بيانه
                    // إلا بعد الفك داخل الخدمة.
                    bool isEncrypted = BackupFileEncryption.IsEncryptedFile(selectedFile);
                    string innerName = BackupFileEncryption.HasEncryptedExtension(selectedFile)
                        ? selectedFile[..^BackupFileEncryption.EncryptedExtension.Length]
                        : selectedFile;
                    bool isDbFile = innerName.EndsWith(".db", StringComparison.OrdinalIgnoreCase);
                    bool isFullArchive = innerName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                        (isEncrypted || BackupFileStore.IsFullBackupArchive(selectedFile, out _));

                    // Different confirmation based on file type
                    string confirmationMessage;
                    if (isFullArchive)
                    {
                        confirmationMessage = $"هل أنت متأكد من استعادة هذه النسخة الشاملة بالمرفقات؟\n\n" +
                            $"المسار: {selectedFile}\n" +
                            $"الحجم: {fileSize}\n\n" +
                            $"سيتم استبدال قاعدة البيانات الحالية وملفات المرفقات بمحتوى الأرشيف، " +
                            $"بعد التحقق من بصماته وإنشاء نسخة أمان شاملة من الحالي تلقائيًا.";
                    }
                    else if (isDbFile)
                    {
                        confirmationMessage = $"هل أنت متأكد من استعادة قاعدة البيانات من هذا الملف؟\n\n" +
                            $"المسار: {selectedFile}\n" +
                            $"الحجم: {fileSize}\n\n" +
                            $"هذا ملف قاعدة بيانات SQLite مباشر.\n" +
                            $"سيتم نسخ الملف إلى مسار قاعدة البيانات الحالي.\n\n" +
                            "يوصى بإنشاء نسخة احتياطية جديدة قبل الاستعادة.";
                    }
                    else
                    {
                        confirmationMessage = $"هل أنت متأكد من استعادة قاعدة البيانات من هذا الملف؟\n\n" +
                            $"المسار: {selectedFile}\n" +
                            $"الحجم: {fileSize}\n\n" +
                            $"هذا ليس ملف قاعدة .db.\n" +
                            $"لن يُستعاد إلا إن كان محتواه قاعدة SQLite سليمة فعلًا.\n\n" +
                            "يوصى بإنشاء نسخة احتياطية جديدة قبل الاستعادة.";
                    }

                    bool result = SimpleAccountingAppNew.Services.SafeConfirm.Ask(confirmationMessage, "تأكيد الاستعادة", yesText: "نعم، استعد");

                    if (!result)
                        return;

                    string? backupPassword = AskBackupPasswordIfEncrypted(selectedFile);
                    if (backupPassword == null)
                    {
                        UpdateStatus("أُلغيت الاستعادة — لم تُدخل كلمة سر النسخة المشفرة", false);
                        return;
                    }
                    string? restorePassword =
                        string.IsNullOrEmpty(backupPassword) ? null : backupPassword;

                    UpdateStatus("جاري استعادة قاعدة البيانات...", true);

                    bool success;
                    bool restoredToCustomPath = false;

                    if (isFullArchive)
                    {
                        BackupFileStore.FullRestoreInfo info =
                            await _backupService.RestoreFullBackupAsync(selectedFile, restorePassword);
                        success = true;
                        if (info.Warnings.Count > 0)
                            MessageBox.Show(
                                "اكتملت الاستعادة مع ملاحظات:\n" + string.Join("\n", info.Warnings),
                                "ملاحظات", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    else if (isDbFile)
                    {
                        // موقع الاستعادة: أزرار MessageBox لا تُسمّى،
                        // فالنص نفسه يربط كل زر بمعناه صراحة حتى لا
                        // يخمّن المستخدم أيّ «نعم/لا» للحالي وأيّها للمخصص
                        var locationResult = MessageBox.Show(
                            "اختر موقع استعادة قاعدة البيانات:\n\n" +
                            "• نعم: الموقع الحالي (مسار قاعدة البيانات في الإعدادات) — تُستبدل القاعدة الحالية.\n" +
                            "• لا: موقع مخصص — تختار مسارًا جديدًا لحفظ القاعدة المستعادة.\n" +
                            "• إلغاء: عدم الاستعادة.",
                            "اختيار موقع الاستعادة",
                            MessageBoxButton.YesNoCancel,
                            MessageBoxImage.Question, MessageBoxResult.Cancel);

                        if (locationResult == MessageBoxResult.Yes)
                        {
                            // Restore to current location
                            success = await _backupService.RestoreBackupAsync(selectedFile, restorePassword);
                        }
                        else if (locationResult == MessageBoxResult.No)
                        {
                            // Restore to custom location
                            SaveFileDialog saveFileDialog = new SaveFileDialog();
                            saveFileDialog.Filter = "SQLite Database (*.db)|*.db";
                            saveFileDialog.Title = "اختر موقع حفظ قاعدة البيانات";
                            saveFileDialog.FileName = "AccountingApp.db";

                            if (saveFileDialog.ShowDialog() == true)
                            {
                                success = await _backupService.RestoreFromDbFileToCustomPathAsync(selectedFile, saveFileDialog.FileName, restorePassword);
                                // لا رسالة منفصلة: معالج النجاح العام أسفله
                                // يفرض إعادة التشغيل ومصالحة المزامنة (بند 7)
                                restoredToCustomPath = success;
                            }
                            else
                            {
                                success = false;
                            }
                        }
                        else
                        {
                            // Cancel
                            success = false;
                        }
                    }
                    else
                    {
                        // غير .db: الخدمة تحكم بالمحتوى وترفض غير السليم
                        success = await _backupService.RestoreBackupAsync(selectedFile, restorePassword);
                    }

                    if (success)
                    {
                        UpdateStatus("تم استعادة قاعدة البيانات بنجاح", false);
                        // بند 7: فرض إعادة التشغيل + خيار مصالحة المزامنة
                        App.HandleRestoreCompleted(HostWindow, restoredToCustomPath
                            ? $"استعادة من ملف إلى مسار مخصص حُدّث في الإعدادات: {Path.GetFileName(selectedFile)}"
                            : $"استعادة من ملف: {Path.GetFileName(selectedFile)}");
                    }
                    else
                    {
                        UpdateStatus("فشل استعادة قاعدة البيانات", false);
                        MessageBox.Show("فشل استعادة قاعدة البيانات", "خطأ",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في استعادة قاعدة البيانات", false);
                ArabicError.Show(HostWindow, "استعادة قاعدة البيانات", ex.InnerException ?? ex);
            }
        }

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
                    MessageBox.Show("تمت المزامنة مع السحابة بنجاح", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    UpdateStatus("فشلت المزامنة مع السحابة", false);
                    MessageBox.Show(_cloudSyncService.LastError ?? "فشلت المزامنة مع السحابة", "خطأ",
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
                    MessageBox.Show("تمت المزامنة من السحابة بنجاح", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    UpdateStatus("فشلت المزامنة من السحابة", false);
                    MessageBox.Show(_cloudSyncService.LastError ?? "فشلت المزامنة من السحابة", "خطأ",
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
                    MessageBox.Show("الرجاء اختيار مزود خدمة سحابية", "تنبيه",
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
                        MessageBox.Show("مزود الخدمة غير مدعوم", "خطأ",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                }

                if (success)
                {
                    UpdateStatus($"تم إعداد المزامنة مع {selectedProvider} بنجاح", false);
                    CheckCloudSyncStatus();
                    MessageBox.Show($"تم إعداد المزامنة مع {selectedProvider} بنجاح", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    UpdateStatus($"فشل إعداد المزامنة مع {selectedProvider}", false);
                    MessageBox.Show(_cloudSyncService.LastError ?? $"فشل إعداد المزامنة مع {selectedProvider}", "خطأ",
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
                    MessageBox.Show("مجلد النسخ الاحتياطي غير موجود", "معلومات",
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
                    MessageBox.Show("مجلد المزامنة السحابية غير موجود", "معلومات",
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
            MessageBox.Show($"مسار مجلد النسخ الاحتياطي:\n\n{_backupPath}\n\n" +
                          $"يمكنك الوصول إلى جميع النسخ الاحتياطية من هذا المجلد.\n\n" +
                          $"الملفات: FullBackup_YYYYMMDD_HHMMSS.zip (شاملة بالمرفقات)، وBackup_YYYYMMDD_HHMMSS.db (قاعدة فقط يدوية)، وDailyBackup_YYYYMMDD.db (يومية قاعدة فقط)",
                          "مسار النسخ الاحتياطي", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ShowCloudSyncPathButton_Click(object sender, RoutedEventArgs e)
        {
            string cloudSyncPath = AppProfile.DocumentsPath("AccountingAppCloudSync");

            MessageBox.Show($"مسار مجلد المزامنة السحابية:\n\n{cloudSyncPath}\n\n" +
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
                MessageBox.Show("تم نسخ مسار النسخ الاحتياطي إلى الحافظة", "نجاح",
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
                MessageBox.Show("تم نسخ مسار المزامنة السحابية إلى الحافظة", "نجاح",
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
                NavigateToRoute(
                    SimpleAccountingAppNew.Services.Navigation.ShellRoutes.Home,
                    null, () => new HomePage());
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
                                MessageBox.Show(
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

                        MessageBox.Show($"تم تغيير مسار حفظ النسخ الاحتياطية إلى:\n{_selectedBackupPath}",
                            "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                ArabicError.Show(HostWindow, "اختيار المسار", ex.InnerException ?? ex);
            }
        }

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
                    MessageBox.Show(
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

        public override void RefreshOnActivate()
        {
            LoadBackupFiles();
            CheckCloudSyncStatus();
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
                    MessageBox.Show(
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
                    MessageBox.Show(
                        "تعذر حفظ فترة النسخ، فبقيت على قيمتها السابقة: "
                        + saveError,
                        "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            UpdateTimerInterval();
        }
    }
}
