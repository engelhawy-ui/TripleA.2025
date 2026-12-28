// تجربة الاستعادة وإنشاء النسخة والاستعادة منها ومن ملف.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة؛
// التبني الوحيد: AppDialogs بدل النداء المباشر ومصنع السياق حيث وُجدا.
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Services;
using System.IO;
using System.ComponentModel;
using Microsoft.Win32;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views
{
    partial class BackupRestoreWindowContent
    {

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
                    AppDialogs.Show(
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
                    AppDialogs.Show(report.ToDetailedText(),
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
                    AppDialogs.Show(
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
                        AppDialogs.Show(
                            $"تم إنشاء نسخة قاعدة بيانات فقط بنجاح!\nالمسار: {actualPath}\n" +
                            $"حجم الملف: {new FileInfo(actualPath).Length:N0} بايت",
                            "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        UpdateStatus("فشل إنشاء النسخة الاحتياطية", false);
                        AppDialogs.Show(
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
                    AppDialogs.Show("الرجاء اختيار نسخة احتياطية للاستعادتها", "تنبيه",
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
                    AppDialogs.Show("فشل استعادة النسخة الاحتياطية", "خطأ",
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
                        AppDialogs.Show("الملف المحدد غير موجود", "خطأ",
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
                            AppDialogs.Show(
                                "اكتملت الاستعادة مع ملاحظات:\n" + string.Join("\n", info.Warnings),
                                "ملاحظات", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    else if (isDbFile)
                    {
                        // موقع الاستعادة: أزرار MessageBox لا تُسمّى،
                        // فالنص نفسه يربط كل زر بمعناه صراحة حتى لا
                        // يخمّن المستخدم أيّ «نعم/لا» للحالي وأيّها للمخصص
                        var locationResult = AppDialogs.Show(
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
                        AppDialogs.Show("فشل استعادة قاعدة البيانات", "خطأ",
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
    }
}
