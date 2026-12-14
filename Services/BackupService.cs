using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// نسخ احتياطي صادق: ملف SQLite حقيقي بامتداد .db دائمًا، يُنشأ بواجهة
    /// SQLite Backup API ويُفحص قبل اعتماده (انظر BackupFileStore).
    ///
    /// أُلغيت صيغة .abk: إنشاؤها كان يفشل دائمًا (إغلاق التيار قبل أرشيف
    /// Zip) أو يكتب قاعدة خامًا بامتداد مضغوط من الزر اليدوي، واستعادتها
    /// النصية كانت تستورد 4 جداول فقط وتتجاهل الباقي بصمت. ملف .abk قديم
    /// محتواه SQLite فعليًا ما زال قابلًا للاستعادة بالكشف عن المحتوى،
    /// أما المضغوط النصي فيُرفض برسالة صريحة بدل استيراد جزئي خطير.
    ///
    /// مسار القاعدة الحية من DataMigration.GetDatabasePath — نفس محلّل
    /// AppDbContext — فيسري المسار المخصص على النسخ كما يسري على البرنامج.
    /// ومجلد النسخ من إعدادات الواجهة الموحدة (BackupPath).
    /// </summary>
    public class BackupService
    {
        private readonly AppDbContext? _context;
        private string _backupPath;
        private readonly string? _liveDbPathOverride;
        private readonly IReadOnlyList<BackupFileStore.AttachmentRoot>? _attachmentRootsOverride;

        public BackupService(AppDbContext? context)
            : this(context, ResolveBackupPath(), null)
        {
        }

        /// <summary>منشئ قابل للاختبار بمسارات اصطناعية.</summary>
        public BackupService(AppDbContext? context, string backupPath, string? liveDbPathOverride)
            : this(context, backupPath, liveDbPathOverride, null)
        {
        }

        /// <summary>منشئ قابل للاختبار بجذور مرفقات اصطناعية أيضًا.</summary>
        public BackupService(
            AppDbContext? context,
            string backupPath,
            string? liveDbPathOverride,
            IReadOnlyList<BackupFileStore.AttachmentRoot>? attachmentRootsOverride)
        {
            _context = context;
            _backupPath = backupPath;
            _liveDbPathOverride = liveDbPathOverride;
            _attachmentRootsOverride = attachmentRootsOverride;
            Directory.CreateDirectory(_backupPath);
        }

        private static string ResolveBackupPath()
        {
            string? configured = SettingsManager.CurrentSettings?.BackupPath;
            return !string.IsNullOrWhiteSpace(configured)
                ? configured
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TripleA_UserData", "Backup");
        }

        private string LiveDbPath => _liveDbPathOverride ?? DataMigration.GetDatabasePath();

        public string GetBackupPath() => _backupPath;

        public void SetBackupPath(string backupPath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                throw new PermissionDeniedException(AppPermission.Backup,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Backup));
            _backupPath = backupPath;
            Directory.CreateDirectory(_backupPath);
        }

        /// <summary>نسخة تلقائية AutoBackup_*.db؛ يُحتفظ بأحدث 7 منها فقط.</summary>
        public async Task<bool> CreateBackupAsync()
        {
            // مستخدم مسجل بلا صلاحية نسخ لا ينشئ نسخًا؛ غياب الجلسة
            // (نسخ يومي/تلقائي قبل الدخول) يمر — انظر PermissionService
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return false;
            try
            {
                string destination = Path.Combine(_backupPath,
                    BackupFileStore.AutoPrefix + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
                await Task.Run(() => BackupFileStore.CreateSqliteBackup(LiveDbPath, destination));
                BackupFileStore.CleanupPattern(_backupPath, BackupFileStore.AutoPrefix, keep: 7);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Backup failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>نسخة مباشرة إلى مسار يختاره المستخدم (.db فقط، آمنة مع WAL).</summary>
        public async Task<bool> CreateDirectBackupAsync(string destinationPath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return false;
            try
            {
                await Task.Run(() => BackupFileStore.CreateSqliteBackup(LiveDbPath, destinationPath));
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Direct backup failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// نسخة يومية واحدة DailyBackup_yyyyMMdd.db؛ يُحتفظ بأحدث 14 يومية.
        /// اليدوية والتلقائية لا تُمس هنا أبدًا.
        /// </summary>
        public async Task<bool> EnsureDailyBackupAsync()
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return false;
            try
            {
                string dailyPath = Path.Combine(_backupPath,
                    BackupFileStore.DailyPrefix + DateTime.Now.ToString("yyyyMMdd") + ".db");
                if (File.Exists(dailyPath))
                    return true;

                await Task.Run(() => BackupFileStore.CreateSqliteBackup(LiveDbPath, dailyPath));
                BackupFileStore.CleanupPattern(_backupPath, BackupFileStore.DailyPrefix, keep: 14);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Daily backup failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// استعادة فوق القاعدة الحية. المحتوى هو الحكم لا الامتداد:
        /// SQLite سليم يُستعاد، وغيره (ومنها .abk النصية القديمة) يُرفض
        /// دون مساس بالحالية.
        /// </summary>
        public async Task<bool> RestoreBackupAsync(string backupFilePath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Restore))
                throw new PermissionDeniedException(AppPermission.Restore,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Restore));
            // أرشيف شامل (.zip ببيان معروف) يُستعاد شاملًا؛ zip بلا بيان يُرفض صراحة
            if (backupFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                if (!BackupFileStore.IsFullBackupArchive(backupFilePath, out string zipError))
                    throw new InvalidDataException(
                        "الملف ليس نسخة شاملة من TRIPLE.A، ولم يتم استبدال أي شيء: " + zipError);
                await RestoreFullBackupAsync(backupFilePath);
                return true;
            }

            if (!BackupFileStore.ValidateSqliteFile(backupFilePath, out string error))
            {
                throw new InvalidDataException(
                    "ملف النسخة ليس قاعدة SQLite سليمة، ولم يتم استبدال أي شيء: " + error +
                    (backupFilePath.EndsWith(".abk", StringComparison.OrdinalIgnoreCase)
                        ? "\nملفات .abk النصية القديمة كانت جزئية ولا تُستعاد؛ استخدم نسخة .db."
                        : string.Empty));
            }

            string currentDbPath = LiveDbPath;
            DbContextManager.DisposeSharedContext();
            _context?.Dispose();
            await Task.Delay(500).ConfigureAwait(false);

            await Task.Run(() =>
                BackupFileStore.RestoreSqliteBackup(backupFilePath, currentDbPath, _backupPath));
            return true;
        }

        /// <summary>استعادة إلى مسار مخصص واعتماده مسارًا حيًا في الإعدادات الموحدة.</summary>
        public async Task<bool> RestoreFromDbFileToCustomPathAsync(string dbFilePath, string targetPath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Restore))
                throw new PermissionDeniedException(AppPermission.Restore,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Restore));
            if (!BackupFileStore.ValidateSqliteFile(dbFilePath, out string error))
                throw new InvalidDataException("ملف النسخة غير سليم، ولم يتم استبدال أي شيء: " + error);

            DbContextManager.DisposeSharedContext();
            _context?.Dispose();
            await Task.Delay(500).ConfigureAwait(false);

            await Task.Run(() =>
                BackupFileStore.RestoreSqliteBackup(dbFilePath, targetPath, _backupPath));

            // AllowCustomDatabasePath شرط لاحترام المسار في DataMigration؛
            // كان يُكتب المسار وحده فيُتجاهل عند أول تشغيل تالٍ
            SettingsManager.CurrentSettings.DatabasePath = targetPath;
            SettingsManager.CurrentSettings.AllowCustomDatabasePath = true;
            SettingsManager.SaveSettings();
            return true;
        }

        /// <summary>كل النسخ المرئية (.db و.zip الشاملة)، الأحدث أولًا.</summary>
        public List<string> GetBackupFiles() => BackupFileStore.ListBackupFiles(_backupPath);

        /// <summary>كل النسخ مميزة النوع للعرض: قاعدة فقط / شامل بالمرفقات.</summary>
        public List<BackupFileStore.BackupListEntry> GetBackupEntries() =>
            BackupFileStore.ListBackupEntries(_backupPath);

        // ============================================================
        // النسخ الشامل بالمرفقات
        //
        // أماكن المرفقات الفعلية في الكود (مُكتشفة لا مفترضة):
        // - صور/ملفات الموقع: %AppData%\SimpleAccountingApp\Attachments
        //   (SiteAttachmentService) — مسارات مطلقة في SiteAttachments.
        // - صور الموظفين وملفاتهم: %AppData%\SimpleAccountingApp\
        //   EmployeePhotos وEmployeeFiles (EmployeesPage).
        // - ملفات العملاء: إعداد ClientFilesSavePath (ClientsPage).
        // - العقود: إعداد ContractsPath.
        // - شعار الشركة: %AppData%\SimpleAccountingAppNew\Logos
        //   (SettingsPage ينسخه هناك وLogoPath يشير إليه).
        // - بيانات المساعد: %LocalAppData%\TripleA_UserData\AI
        //   (محادثات؛ مرفقات المساعد نفسها مسارات خارجية عابرة لا
        //   ينسخها البرنامج فلا تدخل).
        // - مرفقات فواتير الشراء BLOB داخل القاعدة (AttachmentData)
        //   فتغطيها لقطة القاعدة نفسها.
        // - CoverImagePath وWorkflowAttachment.FilePath ومسارات
        //   الرسومات: مسارات خارجية خام لا ينسخها البرنامج لأي مجلد
        //   يملكه، فلا يمكن ضمّها بصدق — تبقى خارج النسخ الشامل.
        //
        // المزامنة: Google Drive يزامن database.db وحده، وCloudSync
        // ينسخ *.db فقط؛ الأرشيف الشامل .zip خارج المزامنتين أصلًا
        // ولا يدخلهما.
        // ============================================================

        /// <summary>جذور المرفقات الفعلية، مدمجة المتداخل منها في الأب.</summary>
        public IReadOnlyList<BackupFileStore.AttachmentRoot> ResolveAttachmentRoots()
        {
            if (_attachmentRootsOverride != null)
                return _attachmentRootsOverride;

            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var settings = SettingsManager.CurrentSettings;

            var candidates = new List<BackupFileStore.AttachmentRoot>
            {
                new("SiteAttachments", Path.Combine(roaming, "SimpleAccountingApp", "Attachments")),
                new("EmployeePhotos", Path.Combine(roaming, "SimpleAccountingApp", "EmployeePhotos")),
                new("EmployeeFiles", Path.Combine(roaming, "SimpleAccountingApp", "EmployeeFiles")),
                new("ClientFiles", !string.IsNullOrWhiteSpace(settings?.ClientFilesSavePath)
                    ? settings!.ClientFilesSavePath
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                        "SimpleAccountingAppClientFiles")),
                new("Contracts", !string.IsNullOrWhiteSpace(settings?.ContractsPath)
                    ? settings!.ContractsPath
                    : Path.Combine(local, "TripleA_UserData", "Contracts")),
                new("Logos", Path.Combine(roaming, "SimpleAccountingAppNew", "Logos")),
                new("AI", Path.Combine(local, "TripleA_UserData", "AI"))
            };

            // إزالة التكرار والتداخل: الجذر الواقع داخل جذر آخر يغطيه الأب
            var roots = new List<BackupFileStore.AttachmentRoot>();
            foreach (BackupFileStore.AttachmentRoot candidate in
                     candidates.OrderBy(c => Path.GetFullPath(c.Path).Length))
            {
                string full = Path.GetFullPath(candidate.Path);
                bool covered = roots.Any(r =>
                {
                    string existing = Path.GetFullPath(r.Path)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    return string.Equals(full, existing, StringComparison.OrdinalIgnoreCase) ||
                           full.StartsWith(existing + Path.DirectorySeparatorChar,
                               StringComparison.OrdinalIgnoreCase);
                });
                if (!covered)
                    roots.Add(candidate);
            }
            return roots;
        }

        /// <summary>
        /// إنشاء نسخة شاملة بالمرفقات (.zip) إلى مسار يختاره المستخدم.
        /// مجلد النسخ نفسه مستثنى إن وقع داخل جذر مرفقات حتى لا تنسخ
        /// النسخُ نفسَها.
        /// </summary>
        public async Task<BackupFileStore.FullBackupInfo> CreateFullBackupAsync(string destinationZipPath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                throw new PermissionDeniedException(AppPermission.Backup,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Backup));
            string liveDb = LiveDbPath;
            IReadOnlyList<BackupFileStore.AttachmentRoot> roots = ResolveAttachmentRoots();
            string backupDir = _backupPath;
            return await Task.Run(() => BackupFileStore.CreateFullBackup(
                liveDb, roots, destinationZipPath, new[] { backupDir }));
        }

        /// <summary>
        /// استعادة نسخة شاملة فوق القاعدة الحية وجذور المرفقات الحالية،
        /// بنفس إغلاق السياق قبل الاستبدال كاستعادة القاعدة فقط.
        /// </summary>
        public async Task<BackupFileStore.FullRestoreInfo> RestoreFullBackupAsync(string archivePath)
        {
            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Restore))
                throw new PermissionDeniedException(AppPermission.Restore,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Restore));
            if (!BackupFileStore.IsFullBackupArchive(archivePath, out string error))
                throw new InvalidDataException(
                    "الملف ليس نسخة شاملة من TRIPLE.A، ولم يتم استبدال أي شيء: " + error);

            string liveDb = LiveDbPath;
            IReadOnlyList<BackupFileStore.AttachmentRoot> roots = ResolveAttachmentRoots();
            string backupDir = _backupPath;

            DbContextManager.DisposeSharedContext();
            _context?.Dispose();
            await Task.Delay(500).ConfigureAwait(false);

            BackupFileStore.FullRestoreInfo info = await Task.Run(() =>
                BackupFileStore.RestoreFullBackup(
                    archivePath, liveDb, roots, backupDir, new[] { backupDir }));

            FixLogoPathAfterRestore(roots);
            return info;
        }

        /// <summary>
        /// إن كان مسار الشعار في الإعدادات ميتًا بعد النقل لجهاز آخر
        /// ووجد ملف بنفس الاسم في مجلد الشعارات المستعاد، حدّثه.
        /// </summary>
        private static void FixLogoPathAfterRestore(
            IReadOnlyList<BackupFileStore.AttachmentRoot> roots)
        {
            try
            {
                var settings = SettingsManager.CurrentSettings;
                string? logoPath = settings?.LogoPath;
                if (settings == null || string.IsNullOrWhiteSpace(logoPath) || File.Exists(logoPath))
                    return;
                BackupFileStore.AttachmentRoot? logos = roots.FirstOrDefault(
                    r => string.Equals(r.Name, "Logos", StringComparison.OrdinalIgnoreCase));
                if (logos == null)
                    return;
                string candidate = Path.Combine(logos.Path, Path.GetFileName(logoPath));
                if (File.Exists(candidate))
                {
                    settings.LogoPath = candidate;
                    SettingsManager.SaveSettings();
                }
            }
            catch
            {
                // إصلاح الشعار تحسيني؛ فشله لا يبطل استعادة ناجحة
            }
        }
    }
}
