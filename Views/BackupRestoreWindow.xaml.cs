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
    public partial class BackupRestoreWindow : Window, INotifyPropertyChanged
    {
        private readonly BackupService _backupService;
        private readonly CloudSyncService _cloudSyncService;
        private readonly string _backupPath;
        private DispatcherTimer? _autoBackupTimer;
        private string _selectedBackupPath;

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

        public BackupRestoreWindow()
        {
            InitializeComponent();

            // Initialize services
            _backupService = new BackupService(new AppDbContext());
            _cloudSyncService = new CloudSyncService();
            _backupPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TripleA_UserData", "Backup");
            _selectedBackupPath = _backupPath;

            // Initialize UI
            BackupPathTextBox.Text = _backupPath;
            BackupIntervalComboBox.SelectedIndex = 0; // Default to "كل يوم"

            // Setup auto backup timer
            SetupAutoBackupTimer();

            // Load backup files
            LoadBackupFiles();

            // Check cloud sync status
            CheckCloudSyncStatus();

            // Setup window closing event for exit backup
            this.Closing += BackupRestoreWindow_Closing;
        }

        private void LoadBackupFiles()
        {
            try
            {
                var backupFiles = _backupService.GetBackupFiles();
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
                MessageBox.Show($"خطأ في تحميل ملفات النسخ الاحتياطي: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                CloudSyncInfoTextBlock.Text = $"خطأ في التحقق من المزامنة: {ex.Message}";
                CloudSyncInfoTextBlock.Foreground = System.Windows.Media.Brushes.Red;
            }
        }

        private async void CreateBackupButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                UpdateStatus("جاري إنشاء نسخة احتياطية...", true);
                
                // Let user choose backup location
                SaveFileDialog saveFileDialog = new SaveFileDialog();
                saveFileDialog.Filter = "SQLite Database (*.db)|*.db|Advanced Backup (*.abk)|*.abk|All files (*.*)|*.*";
                saveFileDialog.FileName = $"Backup_{DateTime.Now:yyyyMMdd_HHmmss}.db";
                saveFileDialog.Title = "حفظ النسخة الاحتياطية";
                saveFileDialog.InitialDirectory = _selectedBackupPath;

                if (saveFileDialog.ShowDialog() == true)
                {
                    // Get the original database path
                    string originalDbPath = SettingsManager.CurrentSettings?.DatabasePath ?? string.Empty;

                    if (string.IsNullOrEmpty(originalDbPath))
                    {
                        MessageBox.Show("مسار قاعدة البيانات الأصلي غير محدد.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        UpdateStatus("فشل إنشاء النسخة الاحتياطية", false);
                        return;
                    }

                    if (!File.Exists(originalDbPath))
                    {
                        MessageBox.Show($"ملف قاعدة البيانات الأصلي غير موجود:\n{originalDbPath}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                        UpdateStatus("فشل إنشاء النسخة الاحتياطية", false);
                        return;
                    }

                    // Ensure target directory exists
                    string? targetDirectory = Path.GetDirectoryName(saveFileDialog.FileName);
                    if (!string.IsNullOrEmpty(targetDirectory) && !Directory.Exists(targetDirectory))
                    {
                        Directory.CreateDirectory(targetDirectory);
                    }

                    // Close database connections and copy
                    bool success = await CreateDirectBackupAsync(originalDbPath, saveFileDialog.FileName);
                    
                    if (success)
                    {
                        UpdateStatus("تم إنشاء النسخة الاحتياطية بنجاح", false);
                        LoadBackupFiles();
                        MessageBox.Show($"تم إنشاء النسخة الاحتياطية بنجاح!\nالمسار: {saveFileDialog.FileName}\nحجم الملف: {new FileInfo(saveFileDialog.FileName).Length:N0} بايت", 
                            "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        UpdateStatus("فشل إنشاء النسخة الاحتياطية", false);
                        MessageBox.Show("فشل إنشاء النسخة الاحتياطية", "خطأ", 
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في إنشاء النسخة الاحتياطية", false);
                MessageBox.Show($"خطأ في إنشاء النسخة الاحتياطية: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task<bool> CreateDirectBackupAsync(string originalDbPath, string backupPath)
        {
            try
            {
                // Method 1: Try using SQLite command line tool
                bool sqliteBackupSuccess = false;
                try
                {
                    string sqliteBackupCmd = $".backup \"{backupPath}\"";
                    var startInfo = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "sqlite3",
                        Arguments = $"\"{originalDbPath}\" {sqliteBackupCmd}",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        WorkingDirectory = Path.GetDirectoryName(originalDbPath) ?? string.Empty
                    };

                    using (var process = System.Diagnostics.Process.Start(startInfo))
                    {
                        if (process != null)
                        {
                            process.WaitForExit(30000); // Wait up to 30 seconds
                            sqliteBackupSuccess = process.ExitCode == 0;
                        }
                    }
                    
                    if (sqliteBackupSuccess && new FileInfo(backupPath).Length > 0)
                    {
                        return true;
                    }
                }
                catch (Exception)
                {
                    // SQLite tool not available, try other methods
                }
                
                // Method 2: Force garbage collection and close connections
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(500);

                // Additional wait to ensure all connections are closed
                await Task.Delay(1000);

                // Now copy the file
                File.Copy(originalDbPath, backupPath, true);

                // Verify the backup was successful
                return new FileInfo(backupPath).Length > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Direct backup failed: {ex.Message}");
                return false;
            }
        }

        private async void RestoreBackupButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? selectedBackup = BackupFilesListBox.SelectedItem as string;

                if (string.IsNullOrEmpty(selectedBackup))
                {
                    MessageBox.Show("الرجاء اختيار نسخة احتياطية للاستعادتها", "تنبيه",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                MessageBoxResult result = MessageBox.Show(
                    "هل أنت متأكد من استعادة هذه النسخة الاحتياطية؟\n\n" +
                    "سيتم استبدال جميع البيانات الحالية بالبيانات من النسخة الاحتياطية المختارة.\n\n" +
                    "يوصى بإنشاء نسخة احتياطية جديدة قبل الاستعادة.",
                    "تأكيد الاستعادة",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result != MessageBoxResult.Yes)
                    return;

                UpdateStatus("جاري استعادة النسخة الاحتياطية...", true);

                string backupPath = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "AccountingAppBackups",
                    selectedBackup);

                bool success = await _backupService.RestoreBackupAsync(backupPath);

                if (success)
                {
                    UpdateStatus("تم استعادة النسخة الاحتياطية بنجاح", false);
                    MessageBox.Show("تم استعادة النسخة الاحتياطية بنجاح\n\nيرجى إعادة تشغيل التطبيق لتحميل البيانات المستعادة", "نجاح",
                        MessageBoxButton.OK, MessageBoxImage.Information);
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
                MessageBox.Show($"خطأ في استعادة النسخة الاحتياطية: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void RestoreFromFileButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                OpenFileDialog openFileDialog = new OpenFileDialog();
                openFileDialog.Filter = "SQLite Database (*.db)|*.db|Backup Files (*.abk)|*.abk|All files (*.*)|*.*";
                openFileDialog.Title = "اختر ملف قاعدة البيانات للاستعادة";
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
                    bool isDbFile = selectedFile.EndsWith(".db", StringComparison.OrdinalIgnoreCase);

                    // Different confirmation based on file type
                    string confirmationMessage;
                    if (isDbFile)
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
                            $"هذا ملف نسخة احتياطية مضغوط (.abk).\n" +
                            $"سيتم استيراد البيانات إلى قاعدة البيانات الحالية.\n\n" +
                            "يوصى بإنشاء نسخة احتياطية جديدة قبل الاستعادة.";
                    }

                    MessageBoxResult result = MessageBox.Show(
                        confirmationMessage,
                        "تأكيد الاستعادة",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (result != MessageBoxResult.Yes)
                        return;

                    UpdateStatus("جاري استعادة قاعدة البيانات...", true);

                    bool success;

                    if (isDbFile)
                    {
                        // For .db files, ask if user wants to restore to current location or custom location
                        var locationResult = MessageBox.Show(
                            "هل تريد استعادة قاعدة البيانات إلى:\n\n" +
                            "- الموقع الحالي (مسار الإعدادات)\n" +
                            "- موقع مخصص (اختيار مسار جديد)",
                            "اختيار موقع الاستعادة",
                            MessageBoxButton.YesNoCancel,
                            MessageBoxImage.Question);

                        if (locationResult == MessageBoxResult.Yes)
                        {
                            // Restore to current location
                            success = await _backupService.RestoreBackupAsync(selectedFile);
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
                                success = await _backupService.RestoreFromDbFileToCustomPathAsync(selectedFile, saveFileDialog.FileName);
                                if (success)
                                {
                                    MessageBox.Show("تم تحديث مسار قاعدة البيانات في الإعدادات.\n\nيرجى إعادة تشغيل التطبيق لاستخدام المسار الجديد.", "معلومات",
                                        MessageBoxButton.OK, MessageBoxImage.Information);
                                }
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
                        // For .abk files, use standard restore
                        success = await _backupService.RestoreBackupAsync(selectedFile);
                    }

                    if (success)
                    {
                        UpdateStatus("تم استعادة قاعدة البيانات بنجاح", false);
                        MessageBox.Show("تم استعادة قاعدة البيانات بنجاح\n\nيرجى إعادة تشغيل التطبيق لتحميل البيانات المستعادة", "نجاح",
                            MessageBoxButton.OK, MessageBoxImage.Information);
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
                MessageBox.Show($"خطأ في استعادة قاعدة البيانات: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void SyncToCloudButton_Click(object sender, RoutedEventArgs e)
        {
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
                    MessageBox.Show("فشلت المزامنة مع السحابة", "خطأ", 
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في المزامنة مع السحابة", false);
                MessageBox.Show($"خطأ في المزامنة مع السحابة: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void SyncFromCloudButton_Click(object sender, RoutedEventArgs e)
        {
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
                    MessageBox.Show("فشلت المزامنة من السحابة", "خطأ", 
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في المزامنة من السحابة", false);
                MessageBox.Show($"خطأ في المزامنة من السحابة: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void SetupCloudSyncButton_Click(object sender, RoutedEventArgs e)
        {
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
                    case "OneDrive":
                        // Similar implementation for OneDrive
                        MessageBox.Show("إعداد OneDrive سيكون متاحراً قريباً", "معلومات", 
                            MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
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
                    MessageBox.Show($"فشل إعداد المزامنة مع {selectedProvider}", "خطأ", 
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus("خطأ في إعداد المزامنة", false);
                MessageBox.Show($"خطأ في إعداد المزامنة: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BackupFilesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                string? selectedBackup = BackupFilesListBox.SelectedItem as string;

                if (!string.IsNullOrEmpty(selectedBackup))
                {
                    // Extract date from filename
                    string datePart = selectedBackup.Replace("Backup_", "").Replace(".abk", "");
                    if (DateTime.TryParseExact(datePart, "yyyyMMdd_HHmmss", null, System.Globalization.DateTimeStyles.None, out DateTime backupDate))
                    {
                        BackupInfoTextBlock.Text = $"تاريخ النسخة: {backupDate:yyyy/MM/dd HH:mm:ss}\n" +
                                              $"حجم الملف: {GetFileSize(selectedBackup)}";
                    }
                    else
                    {
                        BackupInfoTextBlock.Text = $"الملف: {selectedBackup}";
                    }
                }
                else
                {
                    BackupInfoTextBlock.Text = "اختر نسخة احتياطية لعرض التفاصيل";
                }
            }
            catch (Exception ex)
            {
                BackupInfoTextBlock.Text = $"خطأ في عرض التفاصيل: {ex.Message}";
            }
        }

        private string GetFileSize(string fileName)
        {
            try
            {
                string filePath = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), 
                    "AccountingAppBackups", 
                    fileName);
                
                if (System.IO.File.Exists(filePath))
                {
                    FileInfo fileInfo = new FileInfo(filePath);
                    return FormatFileSize(fileInfo.Length);
                }
                return "غير معروف";
            }
            catch
            {
                return "غير معروف";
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
                MessageBox.Show($"خطأ في فتح مجلد النسخ الاحتياطي: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenCloudSyncFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string cloudSyncPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AccountingAppCloudSync");
                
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
                MessageBox.Show($"خطأ في فتح مجلد المزامنة السحابية: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowBackupPathButton_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show($"مسار مجلد النسخ الاحتياطي:\n\n{_backupPath}\n\n" +
                          $"يمكنك الوصول إلى جميع النسخ الاحتياطية من هذا المجلد.\n\n" +
                          $"الملفات تكون بصيغة: Backup_YYYYMMDD_HHMMSS.abk", 
                          "مسار النسخ الاحتياطي", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ShowCloudSyncPathButton_Click(object sender, RoutedEventArgs e)
        {
            string cloudSyncPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AccountingAppCloudSync");
            
            MessageBox.Show($"مسار مجلد المزامنة السحابية:\n\n{cloudSyncPath}\n\n" +
                          $"يمكنك إعداد هذا المجلد للمزامنة مع:\n" +
                          $"- Google Drive\n" +
                          $"- Dropbox\n" +
                          $"- OneDrive\n" +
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
                MessageBox.Show($"خطأ في نسخ المسار: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CopyCloudSyncPathButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string cloudSyncPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AccountingAppCloudSync");
                Clipboard.SetText(cloudSyncPath);
                MessageBox.Show("تم نسخ مسار المزامنة السحابية إلى الحافظة", "نجاح", 
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في نسخ المسار: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void HomeButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Open the main window (HomePage)
                this.Hide();
                HomePage homePage = new HomePage();
                homePage.Show();
                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في فتح الصفحة الرئيسية: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExitButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Show confirmation dialog before exiting
                var result = MessageBox.Show("هل أنت متأكد أنك تريد الخروج من التطبيق؟", 
                    "تأكيد الخروج", MessageBoxButton.YesNo, MessageBoxImage.Question);
                
                if (result == MessageBoxResult.Yes)
                {
                    App.ShutdownApplication();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في الخروج من التطبيق: {ex.Message}", "خطأ", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BrowseBackupPathButton_Click(object sender, RoutedEventArgs e)
        {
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
                MessageBox.Show($"خطأ في اختيار المسار: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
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
                    UpdateStatus("فشل إنشاء النسخة الاحتياطية التلقائية", false);
                }
            }
            catch (Exception ex)
            {
                UpdateStatus($"خطأ في النسخ الاحتياطي التلقائي: {ex.Message}", false);
            }
        }

        private void CleanupOldBackups()
        {
            try
            {
                var backupFiles = _backupService.GetBackupFiles();
                if (backupFiles.Count > 10)
                {
                    var filesToDelete = backupFiles.Skip(10).ToList();
                    foreach (var file in filesToDelete)
                    {
                        var filePath = Path.Combine(_selectedBackupPath, file);
                        if (File.Exists(filePath))
                        {
                            File.Delete(filePath);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error cleaning up old backups: {ex.Message}");
            }
        }

        private void BackupRestoreWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            // Create backup on exit if enabled
            if (AutoBackupCheckBox.IsChecked == true && BackupIntervalComboBox.SelectedIndex == 3)
            {
                try
                {
                    var backupSuccess = _backupService.CreateBackupAsync().GetAwaiter().GetResult();
                    if (backupSuccess && KeepLast10BackupsCheckBox.IsChecked == true)
                    {
                        CleanupOldBackups();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error creating exit backup: {ex.Message}");
                }
            }
        }

        private void AutoBackupCheckBox_CheckedChanged(object sender, RoutedEventArgs e)
        {
            UpdateTimerInterval();
        }

        private void BackupIntervalComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateTimerInterval();
        }
    }
}
