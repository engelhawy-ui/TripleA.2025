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
        // - مرفقات سير العمل وصورة غلاف المشروع: مسارات خارجية خام
        //   (WorkflowAttachments.FilePath وSiteProjects.CoverImagePath)
        //   تُجمع ملفاتها عند النسخ تحت جذرين يملكهما البرنامج
        //   (WorkflowAttachments وProjectCovers في TripleA_UserData)
        //   وتُعاد كتابة قيم العمودين عند الاستعادة — انظر
        //   BackupFileStore.ReferencedPathColumns.
        // - دفتر الأسعار: ملف واحد %LocalAppData%\TripleA_UserData\
        //   price-book.json (PriceBookService) — جذر ملف منفرد، لا
        //   يُضم مجلد TripleA_UserData كله (فيه القاعدة والمزامنة).
        // - مسارات الرسومات الخارجية الخام تبقى خارج النسخ الشامل.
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
                new("AI", Path.Combine(local, "TripleA_UserData", "AI")),
                // جذرا استعادة الملفات المرجعية الخارجية (سير عمل/أغلفة)
                new("WorkflowAttachments", Path.Combine(local, "TripleA_UserData", "WorkflowAttachments")),
                new("ProjectCovers", Path.Combine(local, "TripleA_UserData", "ProjectCovers")),
                // دفتر الأسعار ملف منفرد لا مجلد
                new("PriceBook", Path.Combine(local, "TripleA_UserData", "price-book.json"))
                    { IsFile = true },
                // ملف الإعدادات نفسه حتى لا يفقد النقل لجهاز آخر
                // إعدادات المكتب ووجهة النسخة الشاملة (v02.15.03)
                new("AppSettings", Path.Combine(roaming, "SimpleAccountingAppNew", "appsettings.json"))
                    { IsFile = true }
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
            BackupFileStore.FullBackupInfo info = await Task.Run(() =>
                BackupFileStore.CreateFullBackup(
                    liveDb, roots, destinationZipPath, new[] { backupDir }));
            RecordLastFullBackup(info.CreatedUtc);
            return info;
        }

        /// <summary>
        /// تسجيل آخر نسخة شاملة ناجحة في الإعدادات (أساس تنبيه
        /// القدم والجدولة). فشل الحفظ لا يبطل نسخة ناجحة.
        /// </summary>
        private static void RecordLastFullBackup(DateTime createdUtc)
        {
            try
            {
                if (SettingsManager.CurrentSettings == null)
                    return;
                SettingsManager.CurrentSettings.LastFullBackupUtc = createdUtc;
                SettingsManager.SaveSettings();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Recording last full backup failed: {ex.Message}");
            }
        }

        // ============================================================
        // النسخة الشاملة المجدولة لوجهة محلية
        // ============================================================

        public enum ScheduledFullBackupOutcome
        {
            Created,
            NotDue,
            Disabled,
            NoDestination,
            Denied,
            Failed
        }

        public sealed record ScheduledFullBackupResult(
            ScheduledFullBackupOutcome Outcome,
            FullBackupScheduleDecision Decision,
            string? ArchivePath,
            string? Message);

        /// <summary>حالة الجدولة/القدم الحالية للعرض في الإعدادات ونافذة النسخ.</summary>
        public FullBackupScheduleDecision GetFullBackupScheduleDecision(
            DateTime? nowUtc = null)
        {
            var settings = SettingsManager.CurrentSettings;
            return BackupSchedulerService.Evaluate(
                settings?.FullBackupScheduleEnabled ?? true,
                settings?.FullBackupDestinationPath,
                settings?.FullBackupIntervalDays ?? 7,
                settings?.LastFullBackupUtc,
                nowUtc ?? DateTime.UtcNow);
        }

        /// <summary>
        /// التحقق من وجهة النسخ الشامل المجدول قبل اعتمادها: مجلد
        /// محلي لا يقع داخل جذر مرفقات (وإلا رفضت الاستعادة
        /// الأرشيف من داخله) ولا يطابق ملفًا قائمًا.
        /// </summary>
        public void ValidateFullBackupDestination(string destinationPath)
        {
            if (string.IsNullOrWhiteSpace(destinationPath))
                throw new ArgumentException(
                    "اختر مجلد وجهة للنسخة الشاملة المجدولة أولًا.", nameof(destinationPath));
            string full = Path.GetFullPath(destinationPath.Trim());
            if (File.Exists(full))
                throw new ArgumentException(
                    "وجهة النسخة الشاملة يجب أن تكون مجلدًا لا ملفًا: " + full,
                    nameof(destinationPath));
            foreach (BackupFileStore.AttachmentRoot root in ResolveAttachmentRoots())
            {
                if (root.IsFile)
                    continue;
                string rootFull = Path.GetFullPath(root.Path)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase) ||
                    full.StartsWith(rootFull + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException(
                        $"وجهة النسخة الشاملة داخل مجلد مرفقات ({rootFull})؛ " +
                        "اختر مجلدًا خارج مجلدات بيانات البرنامج حتى لا تنسخ النسخة نفسها " +
                        "وحتى تقبل الاستعادة الأرشيف من مكانه.",
                        nameof(destinationPath));
            }
        }

        /// <summary>
        /// إنشاء النسخة الشاملة المجدولة إن استحقت، إلى الوجهة
        /// المحلية المختارة في الإعدادات، مع تدوير المجدولة وحدها
        /// (FullAutoBackup_*.zip) لآخر عدد مضبوط. لا رفع سحابي.
        /// مستخدم مسجل بلا صلاحية نسخ لا ينشئ شيئًا (Denied)؛
        /// غياب الجلسة عند بدء التشغيل يمر كالنسخ اليومي.
        /// </summary>
        public Task<ScheduledFullBackupResult> EnsureScheduledFullBackupAsync(
            DateTime? nowUtc = null)
        {
            var settings = SettingsManager.CurrentSettings ?? new AppSettings();
            return EnsureScheduledFullBackupAsync(
                settings, SettingsManager.SaveSettings, nowUtc ?? DateTime.UtcNow);
        }

        /// <summary>نسخة قابلة للاختبار بإعدادات اصطناعية وحفظ اصطناعي.</summary>
        public async Task<ScheduledFullBackupResult> EnsureScheduledFullBackupAsync(
            AppSettings settings, Action? saveSettings, DateTime nowUtc)
        {
            FullBackupScheduleDecision decision = BackupSchedulerService.Evaluate(
                settings.FullBackupScheduleEnabled,
                settings.FullBackupDestinationPath,
                settings.FullBackupIntervalDays,
                settings.LastFullBackupUtc,
                nowUtc);

            if (PermissionService.IsDeniedForLoggedInUser(AppPermission.Backup))
                return new ScheduledFullBackupResult(
                    ScheduledFullBackupOutcome.Denied, decision, null,
                    PermissionService.DeniedMessage(
                        PermissionService.CurrentRole, AppPermission.Backup));

            switch (decision.State)
            {
                case FullBackupScheduleState.Disabled:
                    return new ScheduledFullBackupResult(
                        ScheduledFullBackupOutcome.Disabled, decision, null, null);
                case FullBackupScheduleState.NoDestination:
                    return new ScheduledFullBackupResult(
                        ScheduledFullBackupOutcome.NoDestination, decision, null,
                        decision.WarningMessage);
                case FullBackupScheduleState.NotDue:
                    return new ScheduledFullBackupResult(
                        ScheduledFullBackupOutcome.NotDue, decision, null, null);
            }

            string destinationDir = Path.GetFullPath(
                settings.FullBackupDestinationPath.Trim());
            try
            {
                ValidateFullBackupDestination(destinationDir);
                Directory.CreateDirectory(destinationDir);
                string archivePath = Path.Combine(destinationDir,
                    BackupFileStore.FullAutoPrefix +
                    nowUtc.ToLocalTime().ToString("yyyyMMdd_HHmmss") + ".zip");

                string liveDb = LiveDbPath;
                IReadOnlyList<BackupFileStore.AttachmentRoot> roots =
                    ResolveAttachmentRoots();
                string backupDir = _backupPath;
                BackupFileStore.FullBackupInfo info = await Task.Run(() =>
                    BackupFileStore.CreateFullBackup(
                        liveDb, roots, archivePath,
                        new[] { backupDir, destinationDir }));

                settings.LastFullBackupUtc = info.CreatedUtc;
                try { saveSettings?.Invoke(); }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"Recording scheduled full backup failed: {ex.Message}");
                }

                int keep = Math.Clamp(settings.FullBackupKeepCount, 1, 100);
                BackupFileStore.CleanupPattern(
                    destinationDir, BackupFileStore.FullAutoPrefix, keep, ".zip");

                return new ScheduledFullBackupResult(
                    ScheduledFullBackupOutcome.Created, decision,
                    info.ArchivePath, null);
            }
            catch (Exception ex)
            {
                return new ScheduledFullBackupResult(
                    ScheduledFullBackupOutcome.Failed, decision, null, ex.Message);
            }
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
