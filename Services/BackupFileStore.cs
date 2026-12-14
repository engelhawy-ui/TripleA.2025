using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// عمليات ملفات النسخ الاحتياطي الصادقة والقابلة للاختبار دون واجهة.
    ///
    /// القواعد:
    /// - النسخة ملف SQLite حقيقي بامتداد .db دائمًا (امتداد = محتوى).
    ///   صيغة .abk القديمة أُلغي إنشاؤها: كانت إما تفشل دائمًا أو تكتب
    ///   قاعدة خامًا بامتداد مضغوط، واستعادتها النصية كانت جزئية وخطيرة.
    /// - الإنشاء بواجهة SQLite Backup API (آمنة مع WAL) إلى ملف مؤقت،
    ///   ثم فحص سلامة، ثم نقل ذري — لا ملف ناقص باسم نسخة صالحة أبدًا.
    /// - الاستعادة تتحقق من السلامة قبل لمس الحالية، وتنشئ نسخة أمان
    ///   من الحالية قبل الاستبدال، وتستبدل ذريًا؛ ملف تالف يُرفض دون مساس.
    /// - التنظيف التلقائي يمس أنماطه فقط: AutoBackup_*.db وDailyBackup_*.db.
    ///   النسخ اليدوية Backup_*.db وأي ملف آخر لا تُحذف أبدًا تلقائيًا.
    /// </summary>
    public static class BackupFileStore
    {
        public const string AutoPrefix = "AutoBackup_";
        public const string DailyPrefix = "DailyBackup_";
        public const string ManualPrefix = "Backup_";
        public const string FullManualPrefix = "FullBackup_";
        public const string FullPreRestorePrefix = "PreRestoreFull_";

        /// <summary>إنشاء نسخة SQLite سليمة من المصدر إلى الوجهة (.db فقط).</summary>
        public static void CreateSqliteBackup(string sourceDbPath, string destinationDbPath)
        {
            if (!destinationDbPath.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "امتداد النسخة الاحتياطية يجب أن يكون .db حتى يطابق المحتوى.", nameof(destinationDbPath));
            if (!File.Exists(sourceDbPath))
                throw new FileNotFoundException("ملف قاعدة البيانات المصدر غير موجود.", sourceDbPath);

            string? destDir = Path.GetDirectoryName(Path.GetFullPath(destinationDbPath));
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);

            string tempPath = destinationDbPath + ".tmp-" + Guid.NewGuid().ToString("N") + ".db";
            try
            {
                using (var source = new SqliteConnection($"Data Source={sourceDbPath};Mode=ReadOnly;Pooling=False"))
                using (var dest = new SqliteConnection($"Data Source={tempPath};Pooling=False"))
                {
                    source.Open();
                    dest.Open();
                    source.BackupDatabase(dest);
                }

                if (!ValidateSqliteFile(tempPath, out string error))
                    throw new InvalidDataException("النسخة المنشأة لم تجتز فحص السلامة: " + error);

                File.Move(tempPath, destinationDbPath, overwrite: true);
            }
            finally
            {
                DeleteQuietly(tempPath);
                DeleteQuietly(tempPath + "-wal");
                DeleteQuietly(tempPath + "-shm");
            }
        }

        /// <summary>فحص ترويسة SQLite وسلامة القاعدة (integrity_check).</summary>
        public static bool ValidateSqliteFile(string filePath, out string error)
        {
            error = string.Empty;
            try
            {
                if (!File.Exists(filePath) || new FileInfo(filePath).Length < 100)
                {
                    error = "الملف غير موجود أو أصغر من أن يكون قاعدة بيانات.";
                    return false;
                }

                byte[] header = new byte[16];
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Read(header, 0, header.Length) < header.Length)
                    {
                        error = "تعذرت قراءة ترويسة الملف.";
                        return false;
                    }
                }

                if (System.Text.Encoding.ASCII.GetString(header, 0, 15) != "SQLite format 3" || header[15] != 0)
                {
                    error = "ترويسة الملف ليست ترويسة قاعدة SQLite.";
                    return false;
                }

                using var connection = new SqliteConnection($"Data Source={filePath};Mode=ReadOnly;Pooling=False");
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA integrity_check;";
                string? result = command.ExecuteScalar() as string;
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    error = "فشل فحص السلامة: " + result;
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// استعادة نسخة فوق الهدف بأمان: تحقق أولًا، نسخة أمان من الهدف
        /// الحالي في مجلد الأمان، حذف WAL/SHM البالية، ثم استبدال ذري.
        /// يعيد مسار نسخة الأمان أو null إن لم يوجد هدف سابق.
        /// </summary>
        public static string? RestoreSqliteBackup(string backupDbPath, string targetDbPath, string safetyDirectory)
        {
            if (!ValidateSqliteFile(backupDbPath, out string error))
                throw new InvalidDataException("ملف النسخة غير سليم، ولم يتم استبدال أي شيء: " + error);

            string? targetDir = Path.GetDirectoryName(Path.GetFullPath(targetDbPath));
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);
            Directory.CreateDirectory(safetyDirectory);

            string? safetyPath = null;
            if (File.Exists(targetDbPath))
            {
                safetyPath = Path.Combine(safetyDirectory,
                    "PreRestore_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
                CreateSqliteBackup(targetDbPath, safetyPath);
            }

            string tempPath = targetDbPath + ".restore-" + Guid.NewGuid().ToString("N") + ".db";
            try
            {
                File.Copy(backupDbPath, tempPath, overwrite: false);
                if (!ValidateSqliteFile(tempPath, out error))
                    throw new InvalidDataException("نسخة الاستعادة المؤقتة غير سليمة: " + error);

                DeleteQuietly(targetDbPath + "-wal");
                DeleteQuietly(targetDbPath + "-shm");
                File.Move(tempPath, targetDbPath, overwrite: true);
            }
            finally
            {
                DeleteQuietly(tempPath);
            }

            return safetyPath;
        }

        /// <summary>
        /// كل النسخ المرئية في المجلد: .db (قاعدة فقط) و.zip الشاملة،
        /// الأحدث أولًا. (كانت القائمة تعرض .abk فقط فتختفي النسخ
        /// اليدوية واليومية الحقيقية عن المستخدم.)
        /// </summary>
        public static List<string> ListBackupFiles(string backupDirectory)
        {
            if (!Directory.Exists(backupDirectory))
                return new List<string>();

            return ListBackupEntries(backupDirectory).Select(e => e.Name).ToList();
        }

        /// <summary>تدوير نمط تلقائي واحد فقط؛ لا يمس اليدوية أبدًا.</summary>
        public static int CleanupPattern(string backupDirectory, string prefix, int keep)
        {
            if (!Directory.Exists(backupDirectory) || keep < 0)
                return 0;

            var files = Directory.GetFiles(backupDirectory, prefix + "*.db")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTime)
                .Skip(keep)
                .ToList();

            int deleted = 0;
            foreach (FileInfo file in files)
            {
                try
                {
                    file.Delete();
                    deleted++;
                }
                catch
                {
                    // ملف مقفل يُترك للدورة التالية
                }
            }

            return deleted;
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // تنظيف مؤقت لا يجب أن يفشل العملية الأصلية
            }
        }

        // ================================================================
        // النسخ الشامل بالمرفقات (.zip صادق الامتداد)
        //
        // بنية الأرشيف:
        //   manifest.json            بيان: تاريخ ونسخة وجذور وملفات
        //                            (اسم وحجم وبصمة SHA-256 لكل ملف)
        //   database/database.db     لقطة SQLite موثّقة integrity_check
        //   attachments/<root>/...   ملفات كل جذر مرفقات بمسارها النسبي
        //
        // قواعد الاستعادة: تحقق كامل (بيان + بصمات + سلامة قاعدة +
        // مسارات آمنة) قبل لمس الحالي، نسخة أمان شاملة من الحالي قبل
        // الاستبدال، تراجع عند أي فشل أثناء التبديل. أرشيف تالف أو
        // ناقص أو بمسارات هاربة (zip slip) يُرفض دون أي مساس.
        // التنظيف التلقائي لا يمس .zip أبدًا (أنماطه .db فقط).
        // ================================================================

        public const string FullBackupFormat = "triplea-full-backup";
        public const int FullBackupFormatVersion = 1;
        private const string ManifestEntryName = "manifest.json";
        private const string DatabaseEntryName = "database/database.db";
        private const string AttachmentsPrefix = "attachments/";

        /// <summary>جذر مرفقات: اسم ثابت داخل الأرشيف ومساره الفعلي على القرص.</summary>
        public sealed record AttachmentRoot(string Name, string Path);

        public enum BackupKind
        {
            DatabaseOnly,
            FullWithAttachments,
            UnknownArchive
        }

        /// <summary>عنصر قائمة نسخ مع نوعه مميزًا للعرض والاستعادة.</summary>
        public sealed class BackupListEntry
        {
            public string Name { get; init; } = string.Empty;
            public string FullPath { get; init; } = string.Empty;
            public BackupKind Kind { get; init; }
            public long SizeBytes { get; init; }
            public DateTime LastWriteTime { get; init; }

            public string KindLabel => Kind switch
            {
                BackupKind.FullWithAttachments => "شامل بالمرفقات",
                BackupKind.DatabaseOnly => "قاعدة بيانات فقط",
                _ => "أرشيف غير معروف"
            };

            public override string ToString() => $"{Name}  —  {KindLabel}";
        }

        public sealed class FullBackupInfo
        {
            public string ArchivePath { get; init; } = string.Empty;
            public int AttachmentFileCount { get; init; }
            public long AttachmentBytes { get; init; }
            public long ArchiveBytes { get; init; }
            public IReadOnlyList<string> Skipped { get; init; } = Array.Empty<string>();
            public DateTime CreatedUtc { get; init; }
        }

        public sealed class FullRestoreInfo
        {
            public string? SafetyArchivePath { get; init; }
            public int AttachmentFileCount { get; init; }
            public int RewrittenDbPaths { get; init; }
            public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
        }

        private sealed class ManifestRoot
        {
            public string Name { get; set; } = string.Empty;
            public string SourcePath { get; set; } = string.Empty;
            public bool Existed { get; set; }
        }

        private sealed class ManifestFile
        {
            public string Path { get; set; } = string.Empty;
            public long Size { get; set; }
            public string Sha256 { get; set; } = string.Empty;
        }

        private sealed class FullBackupManifest
        {
            public string Format { get; set; } = string.Empty;
            public int FormatVersion { get; set; }
            public string AppVersion { get; set; } = string.Empty;
            public DateTime CreatedUtc { get; set; }
            public ManifestFile? Database { get; set; }
            public List<ManifestRoot> Roots { get; set; } = new();
            public List<string> Directories { get; set; } = new();
            public List<ManifestFile> Files { get; set; } = new();
            public List<string> Skipped { get; set; } = new();
        }

        private static readonly JsonSerializerOptions ManifestJsonOptions = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        /// <summary>
        /// إنشاء أرشيف شامل: لقطة قاعدة موثّقة + كل ملفات جذور المرفقات
        /// + بيان ببصمات. يُكتب لملف مؤقت ثم يُنقل ذريًا؛ فشل أي ملف
        /// مرفق (غير مقروء) يفشل النسخة كلها صراحة بدل نسخة ناقصة صامتة.
        /// الروابط الرمزية تُتخطى وتُسجَّل في البيان (منع الحلقات والهروب).
        /// </summary>
        public static FullBackupInfo CreateFullBackup(
            string sourceDbPath,
            IReadOnlyList<AttachmentRoot> roots,
            string destinationZipPath,
            IEnumerable<string>? excludedPaths = null)
        {
            if (!destinationZipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "امتداد النسخة الشاملة يجب أن يكون .zip حتى يطابق المحتوى.", nameof(destinationZipPath));
            if (!File.Exists(sourceDbPath))
                throw new FileNotFoundException("ملف قاعدة البيانات المصدر غير موجود.", sourceDbPath);
            ValidateRoots(roots);

            string destFull = Path.GetFullPath(destinationZipPath);
            string? destDir = Path.GetDirectoryName(destFull);
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);

            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { destFull };
            if (excludedPaths != null)
                foreach (string p in excludedPaths)
                    if (!string.IsNullOrWhiteSpace(p))
                        excluded.Add(Path.GetFullPath(p));
            // القاعدة وملحقاتها لا تدخل كمرفقات حتى لو وقعت داخل جذر
            string dbFull = Path.GetFullPath(sourceDbPath);
            excluded.Add(dbFull);
            excluded.Add(dbFull + "-wal");
            excluded.Add(dbFull + "-shm");

            string stagingDir = Path.Combine(Path.GetTempPath(),
                "triplea-fullbackup-" + Guid.NewGuid().ToString("N"));
            string tempZip = destFull + ".tmp-" + Guid.NewGuid().ToString("N") + ".zip";
            excluded.Add(tempZip);
            Directory.CreateDirectory(stagingDir);
            try
            {
                // لقطة قاعدة موثّقة بنفس آلية النسخ العادي
                string stagedDb = Path.Combine(stagingDir, "database.db");
                CreateSqliteBackup(sourceDbPath, stagedDb);

                var manifest = new FullBackupManifest
                {
                    Format = FullBackupFormat,
                    FormatVersion = FullBackupFormatVersion,
                    AppVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? string.Empty,
                    CreatedUtc = DateTime.UtcNow
                };

                long attachmentBytes = 0;
                using (var zipStream = new FileStream(tempZip, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create))
                {
                    manifest.Database = AddFileToZip(zip, stagedDb, DatabaseEntryName);

                    foreach (AttachmentRoot root in roots)
                    {
                        string rootFull = Path.GetFullPath(root.Path);
                        bool existed = Directory.Exists(rootFull);
                        manifest.Roots.Add(new ManifestRoot
                        {
                            Name = root.Name,
                            SourcePath = rootFull,
                            Existed = existed
                        });
                        if (!existed)
                            continue;

                        foreach (string dir in EnumerateDirectoriesSafe(rootFull, excluded, manifest.Skipped))
                        {
                            string rel = ToArchivePath(root.Name, Path.GetRelativePath(rootFull, dir));
                            manifest.Directories.Add(rel);
                        }

                        foreach (string file in EnumerateFilesSafe(rootFull, excluded, manifest.Skipped))
                        {
                            string rel = ToArchivePath(root.Name, Path.GetRelativePath(rootFull, file));
                            ManifestFile entry;
                            try
                            {
                                entry = AddFileToZip(zip, file, AttachmentsPrefix + rel);
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                throw new IOException(
                                    $"تعذرت قراءة ملف مرفق أثناء النسخ الشامل، فأُلغيت النسخة كلها بدل نسخة ناقصة: {file}\n{ex.Message}", ex);
                            }
                            manifest.Files.Add(entry);
                            attachmentBytes += entry.Size;
                        }
                    }

                    manifest.Directories.Sort(StringComparer.Ordinal);
                    manifest.Files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

                    ZipArchiveEntry manifestEntry = zip.CreateEntry(ManifestEntryName, CompressionLevel.Optimal);
                    using Stream manifestStream = manifestEntry.Open();
                    byte[] manifestBytes = Encoding.UTF8.GetBytes(
                        JsonSerializer.Serialize(manifest, ManifestJsonOptions));
                    manifestStream.Write(manifestBytes, 0, manifestBytes.Length);
                }

                // تحقق سريع من الأرشيف المكتوب قبل اعتماده باسم النسخة
                using (var check = ZipFile.OpenRead(tempZip))
                {
                    if (check.GetEntry(ManifestEntryName) == null ||
                        check.Entries.Count != manifest.Files.Count + 2)
                        throw new InvalidDataException("الأرشيف المنشأ ناقص المداخل، ولم يُعتمد.");
                }

                File.Move(tempZip, destFull, overwrite: true);
                return new FullBackupInfo
                {
                    ArchivePath = destFull,
                    AttachmentFileCount = manifest.Files.Count,
                    AttachmentBytes = attachmentBytes,
                    ArchiveBytes = new FileInfo(destFull).Length,
                    Skipped = manifest.Skipped,
                    CreatedUtc = manifest.CreatedUtc
                };
            }
            finally
            {
                DeleteQuietly(tempZip);
                DeleteDirectoryQuietly(stagingDir);
            }
        }

        /// <summary>
        /// استعادة شاملة: تحقق كامل قبل أي مساس، نسخة أمان شاملة من
        /// الحالي، تبديل المرفقات مع تراجع عند الفشل، ثم استبدال
        /// القاعدة بآلية الاستعادة الآمنة نفسها. مسارات المرفقات
        /// المطلقة داخل القاعدة تُعاد كتابتها إن اختلف جذر المصدر عن
        /// جذر الهدف (نقل لجهاز آخر).
        /// </summary>
        public static FullRestoreInfo RestoreFullBackup(
            string archivePath,
            string targetDbPath,
            IReadOnlyList<AttachmentRoot> targetRoots,
            string safetyDirectory,
            IEnumerable<string>? excludedPaths = null)
        {
            ValidateRoots(targetRoots);
            string archiveFull = Path.GetFullPath(archivePath);
            string targetDbFull = Path.GetFullPath(targetDbPath);
            string safetyFull = Path.GetFullPath(safetyDirectory);

            // حماية التبديل: لا أرشيف ولا مجلد أمان ولا قاعدة داخل جذر سيُستبدل
            foreach (AttachmentRoot root in targetRoots)
            {
                string rootFull = Path.GetFullPath(root.Path);
                if (IsUnderDirectory(archiveFull, rootFull))
                    throw new InvalidDataException(
                        $"ملف الأرشيف داخل مجلد مرفقات سيُستبدل ({rootFull})؛ انقله لمكان آخر أولًا. لم يتم استبدال أي شيء.");
                if (IsUnderDirectory(safetyFull, rootFull) ||
                    string.Equals(safetyFull, rootFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(
                        $"مجلد نسخ الأمان داخل مجلد مرفقات سيُستبدل ({rootFull}). لم يتم استبدال أي شيء.");
                if (IsUnderDirectory(targetDbFull, rootFull))
                    throw new InvalidDataException(
                        $"قاعدة البيانات داخل مجلد مرفقات سيُستبدل ({rootFull})؛ الاستعادة الشاملة مرفوضة حمايةً لها. لم يتم استبدال أي شيء.");
            }

            string stagingDir = Path.Combine(Path.GetTempPath(),
                "triplea-fullrestore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDir);
            var warnings = new List<string>();
            try
            {
                // 1) تحقق واستخراج مؤقت — الحالي لم يُلمس بعد
                FullBackupManifest manifest = ExtractAndVerifyArchive(archiveFull, stagingDir);
                string stagedDb = Path.Combine(stagingDir, "database", "database.db");
                if (!ValidateSqliteFile(stagedDb, out string dbError))
                    throw new InvalidDataException(
                        "قاعدة البيانات داخل الأرشيف غير سليمة، ولم يتم استبدال أي شيء: " + dbError);

                var targetByName = targetRoots.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
                foreach (ManifestRoot mRoot in manifest.Roots)
                    if (!targetByName.ContainsKey(mRoot.Name))
                        throw new InvalidDataException(
                            $"الأرشيف يحوي جذر مرفقات لا يعرفه هذا الإصدار ({mRoot.Name})، ولم يتم استبدال أي شيء.");

                // 2) إعادة كتابة مسارات المرفقات داخل القاعدة المرحّلة
                //    قبل تركيبها، إن اختلف جذر المصدر عن جذر الهدف
                int rewritten = RewriteAttachmentPathsInDb(stagedDb, manifest, targetByName);
                if (rewritten > 0 && !ValidateSqliteFile(stagedDb, out dbError))
                    throw new InvalidDataException(
                        "فشل فحص سلامة القاعدة بعد إعادة كتابة المسارات، ولم يتم استبدال أي شيء: " + dbError);

                // 3) نسخة أمان شاملة من الحالي قبل الاستبدال
                Directory.CreateDirectory(safetyFull);
                string? safetyPath = CreateSafetyCopy(
                    targetDbFull, manifest, targetByName, safetyFull, excludedPaths);

                // 4) تبديل جذور المرفقات (مع تراجع)، ثم القاعدة أخيرًا
                var swaps = new List<RootSwap>();
                try
                {
                    foreach (ManifestRoot mRoot in manifest.Roots)
                    {
                        string targetRoot = Path.GetFullPath(targetByName[mRoot.Name].Path);
                        string stagedRoot = Path.Combine(stagingDir, "attachments", mRoot.Name);
                        swaps.Add(SwapRoot(stagedRoot, targetRoot, mRoot.Existed));
                    }

                    RestoreSqliteBackup(stagedDb, targetDbFull, safetyFull);
                }
                catch
                {
                    RollbackSwaps(swaps, warnings);
                    throw;
                }

                // نجاح: حذف النسخ الجانبية القديمة (أفضل جهد؛ نسخة الأمان موجودة)
                foreach (RootSwap swap in swaps)
                {
                    if (swap.AsidePath != null && Directory.Exists(swap.AsidePath))
                    {
                        try { Directory.Delete(swap.AsidePath, recursive: true); }
                        catch (Exception ex)
                        {
                            warnings.Add($"تعذر حذف المجلد القديم الجانبي {swap.AsidePath}: {ex.Message}");
                        }
                    }
                }

                return new FullRestoreInfo
                {
                    SafetyArchivePath = safetyPath,
                    AttachmentFileCount = manifest.Files.Count,
                    RewrittenDbPaths = rewritten,
                    Warnings = warnings
                };
            }
            finally
            {
                DeleteDirectoryQuietly(stagingDir);
            }
        }

        /// <summary>هل الملف أرشيف شامل صالح البنية (بيان معروف)؟ قراءة دليل فقط.</summary>
        public static bool IsFullBackupArchive(string path, out string error)
        {
            error = string.Empty;
            try
            {
                using var zip = ZipFile.OpenRead(path);
                ZipArchiveEntry? entry = zip.GetEntry(ManifestEntryName);
                if (entry == null)
                {
                    error = "لا يوجد manifest.json داخل الأرشيف.";
                    return false;
                }
                using Stream stream = entry.Open();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                FullBackupManifest? manifest =
                    JsonSerializer.Deserialize<FullBackupManifest>(reader.ReadToEnd(), ManifestJsonOptions);
                if (manifest == null || manifest.Format != FullBackupFormat)
                {
                    error = "بيان الأرشيف ليس بيان نسخة شاملة من TRIPLE.A.";
                    return false;
                }
                if (manifest.FormatVersion != FullBackupFormatVersion)
                {
                    error = $"إصدار صيغة الأرشيف ({manifest.FormatVersion}) غير مدعوم في هذا الإصدار.";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>كل النسخ في المجلد مميزة النوع: .db قاعدة فقط، .zip شامل/غير معروف.</summary>
        public static List<BackupListEntry> ListBackupEntries(string backupDirectory)
        {
            if (!Directory.Exists(backupDirectory))
                return new List<BackupListEntry>();

            var entries = new List<BackupListEntry>();
            foreach (string file in Directory.GetFiles(backupDirectory))
            {
                string ext = Path.GetExtension(file);
                BackupKind kind;
                if (ext.Equals(".db", StringComparison.OrdinalIgnoreCase))
                    kind = BackupKind.DatabaseOnly;
                else if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    kind = IsFullBackupArchive(file, out _)
                        ? BackupKind.FullWithAttachments
                        : BackupKind.UnknownArchive;
                else
                    continue;

                var info = new FileInfo(file);
                entries.Add(new BackupListEntry
                {
                    Name = info.Name,
                    FullPath = info.FullName,
                    Kind = kind,
                    SizeBytes = info.Length,
                    LastWriteTime = info.LastWriteTime
                });
            }
            return entries.OrderByDescending(e => e.LastWriteTime).ToList();
        }

        // ---------------- داخليات الأرشيف الشامل ----------------

        private sealed class RootSwap
        {
            public string TargetRoot { get; init; } = string.Empty;
            public string? AsidePath { get; init; }
            public bool Installed { get; init; }
        }

        private static void ValidateRoots(IReadOnlyList<AttachmentRoot> roots)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var paths = new List<string>();
            foreach (AttachmentRoot root in roots)
            {
                if (!Regex.IsMatch(root.Name, "^[A-Za-z0-9_-]+$"))
                    throw new ArgumentException($"اسم جذر مرفقات غير صالح: {root.Name}");
                if (!names.Add(root.Name))
                    throw new ArgumentException($"اسم جذر مرفقات مكرر: {root.Name}");
                string full = Path.GetFullPath(root.Path);
                foreach (string other in paths)
                {
                    if (string.Equals(full, other, StringComparison.OrdinalIgnoreCase) ||
                        IsUnderDirectory(full, other) || IsUnderDirectory(other, full))
                        throw new ArgumentException(
                            $"جذور المرفقات متداخلة ({other} و{full})؛ التداخل يكرر الملفات ويكسر الاستعادة.");
                }
                paths.Add(full);
            }
        }

        private static bool IsUnderDirectory(string path, string directory)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetFullPath(directory).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                   full.StartsWith(dir + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static string ToArchivePath(string rootName, string relativePath) =>
            rootName + "/" + relativePath.Replace('\\', '/');

        private static IEnumerable<string> EnumerateDirectoriesSafe(
            string root, HashSet<string> excluded, List<string> skipped)
        {
            var result = new List<string>();
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string full = Path.GetFullPath(sub);
                    if (excluded.Contains(full) || IsUnderExcluded(full, excluded))
                    {
                        skipped.Add(full + " (مستثنى)");
                        continue;
                    }
                    if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped.Add(full + " (رابط رمزي)");
                        continue;
                    }
                    result.Add(full);
                    stack.Push(full);
                }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private static IEnumerable<string> EnumerateFilesSafe(
            string root, HashSet<string> excluded, List<string> skipped)
        {
            var result = new List<string>();
            foreach (string dir in new[] { root }.Concat(EnumerateDirectoriesSafe(root, excluded, new List<string>())))
            {
                foreach (string file in Directory.GetFiles(dir))
                {
                    string full = Path.GetFullPath(file);
                    if (excluded.Contains(full) || IsUnderExcluded(full, excluded))
                    {
                        skipped.Add(full + " (مستثنى)");
                        continue;
                    }
                    if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped.Add(full + " (رابط رمزي)");
                        continue;
                    }
                    result.Add(full);
                }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private static bool IsUnderExcluded(string path, HashSet<string> excluded)
        {
            foreach (string ex in excluded)
                if (Directory.Exists(ex) && IsUnderDirectory(path, ex))
                    return true;
            return false;
        }

        /// <summary>نسخ ملف لداخل الأرشيف مع بصمته في مرور واحد.</summary>
        private static ManifestFile AddFileToZip(ZipArchive zip, string sourcePath, string entryName)
        {
            ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using Stream output = entry.Open();
            using var sha = SHA256.Create();
            byte[] buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
                sha.TransformBlock(buffer, 0, read, null, 0);
                total += read;
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return new ManifestFile
            {
                Path = entryName,
                Size = total,
                Sha256 = Convert.ToHexString(sha.Hash!).ToLowerInvariant()
            };
        }

        /// <summary>
        /// تحقق الأرشيف كاملًا واستخراجه للمجلد المؤقت: بيان سليم،
        /// مداخل آمنة المسار بلا تكرار ولا زيادة ولا نقصان، وكل ملف
        /// يطابق حجمه وبصمته في البيان. أي خلل = رفض قبل لمس الحالي.
        /// </summary>
        private static FullBackupManifest ExtractAndVerifyArchive(string archivePath, string stagingDir)
        {
            if (!File.Exists(archivePath))
                throw new FileNotFoundException("ملف الأرشيف غير موجود.", archivePath);

            ZipArchive zip;
            try
            {
                zip = ZipFile.OpenRead(archivePath);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(
                    "الملف ليس أرشيف zip سليمًا، ولم يتم استبدال أي شيء: " + ex.Message, ex);
            }

            using (zip)
            {
                var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    string name = entry.FullName;
                    if (name.EndsWith("/", StringComparison.Ordinal))
                    {
                        ValidateArchiveEntryName(name.TrimEnd('/'));
                        continue; // مدخل مجلد: لا محتوى له
                    }
                    ValidateArchiveEntryName(name);
                    if (!entries.TryAdd(name, entry))
                        throw new InvalidDataException(
                            $"مدخل مكرر داخل الأرشيف ({name})، ولم يتم استبدال أي شيء.");
                }

                if (!entries.TryGetValue(ManifestEntryName, out ZipArchiveEntry? manifestEntry))
                    throw new InvalidDataException(
                        "الأرشيف بلا manifest.json فليس نسخة شاملة من TRIPLE.A، ولم يتم استبدال أي شيء.");

                FullBackupManifest manifest;
                try
                {
                    using Stream stream = manifestEntry.Open();
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    manifest = JsonSerializer.Deserialize<FullBackupManifest>(
                        reader.ReadToEnd(), ManifestJsonOptions)
                        ?? throw new InvalidDataException("بيان فارغ");
                }
                catch (Exception ex) when (ex is JsonException or InvalidDataException)
                {
                    throw new InvalidDataException(
                        "بيان الأرشيف تالف، ولم يتم استبدال أي شيء: " + ex.Message, ex);
                }

                if (manifest.Format != FullBackupFormat ||
                    manifest.FormatVersion != FullBackupFormatVersion)
                    throw new InvalidDataException(
                        "بيان الأرشيف ليس بصيغة نسخة شاملة مدعومة، ولم يتم استبدال أي شيء.");
                if (manifest.Database == null || manifest.Database.Path != DatabaseEntryName)
                    throw new InvalidDataException(
                        "بيان الأرشيف بلا قاعدة بيانات معرّفة، ولم يتم استبدال أي شيء.");

                var rootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (ManifestRoot root in manifest.Roots)
                {
                    if (!Regex.IsMatch(root.Name, "^[A-Za-z0-9_-]+$") || !rootNames.Add(root.Name))
                        throw new InvalidDataException(
                            $"جذر مرفقات غير صالح أو مكرر في البيان ({root.Name})، ولم يتم استبدال أي شيء.");
                }

                var expected = new Dictionary<string, ManifestFile>(StringComparer.OrdinalIgnoreCase)
                {
                    [ManifestEntryName] = null!,
                    [manifest.Database.Path] = manifest.Database
                };
                foreach (ManifestFile file in manifest.Files)
                {
                    ValidateArchiveEntryName(file.Path);
                    if (!file.Path.StartsWith(AttachmentsPrefix, StringComparison.Ordinal))
                        throw new InvalidDataException(
                            $"ملف في البيان خارج مجلد المرفقات ({file.Path})، ولم يتم استبدال أي شيء.");
                    string rootName = file.Path.Substring(AttachmentsPrefix.Length).Split('/')[0];
                    if (!rootNames.Contains(rootName))
                        throw new InvalidDataException(
                            $"ملف في البيان لجذر غير معرّف ({file.Path})، ولم يتم استبدال أي شيء.");
                    if (file.Size < 0 || !Regex.IsMatch(file.Sha256 ?? string.Empty, "^[0-9a-fA-F]{64}$"))
                        throw new InvalidDataException(
                            $"حجم أو بصمة غير صالحة في البيان ({file.Path})، ولم يتم استبدال أي شيء.");
                    if (!expected.TryAdd(file.Path, file))
                        throw new InvalidDataException(
                            $"ملف مكرر في البيان ({file.Path})، ولم يتم استبدال أي شيء.");
                }
                foreach (string dir in manifest.Directories)
                {
                    ValidateArchiveEntryName(AttachmentsPrefix + dir);
                    string rootName = dir.Split('/')[0];
                    if (!rootNames.Contains(rootName))
                        throw new InvalidDataException(
                            $"مجلد في البيان لجذر غير معرّف ({dir})، ولم يتم استبدال أي شيء.");
                }

                foreach (string name in entries.Keys)
                    if (!expected.ContainsKey(name))
                        throw new InvalidDataException(
                            $"مدخل زائد غير مذكور في البيان ({name})، ولم يتم استبدال أي شيء.");
                foreach (string name in expected.Keys)
                    if (!entries.ContainsKey(name))
                        throw new InvalidDataException(
                            $"مدخل ناقص مذكور في البيان وغير موجود بالأرشيف ({name})، ولم يتم استبدال أي شيء.");

                // استخراج مع تحقق الحجم والبصمة لكل ملف
                foreach ((string name, ManifestFile? file) in expected)
                {
                    if (name == ManifestEntryName)
                        continue;
                    string destPath = Path.Combine(stagingDir,
                        name.Replace('/', Path.DirectorySeparatorChar));
                    string? destDir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(destDir))
                        Directory.CreateDirectory(destDir);

                    using Stream input = entries[name].Open();
                    using var output = new FileStream(destPath, FileMode.CreateNew,
                        FileAccess.Write, FileShare.None);
                    using var sha = SHA256.Create();
                    byte[] buffer = new byte[81920];
                    long total = 0;
                    int read;
                    try
                    {
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            output.Write(buffer, 0, read);
                            sha.TransformBlock(buffer, 0, read, null, 0);
                            total += read;
                        }
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException)
                    {
                        throw new InvalidDataException(
                            $"مدخل تالف داخل الأرشيف ({name})، ولم يتم استبدال أي شيء: {ex.Message}", ex);
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    string hash = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
                    if (total != file!.Size ||
                        !string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(
                            $"بصمة أو حجم غير مطابق للبيان ({name})؛ الأرشيف تالف أو معدّل، ولم يتم استبدال أي شيء.");
                }

                foreach (string dir in manifest.Directories)
                    Directory.CreateDirectory(Path.Combine(stagingDir, "attachments",
                        dir.Replace('/', Path.DirectorySeparatorChar)));

                return manifest;
            }
        }

        /// <summary>رفض المسارات الهاربة: مطلقة أو .. أو فواصل خلفية أو محرك.</summary>
        private static void ValidateArchiveEntryName(string name)
        {
            bool bad = string.IsNullOrWhiteSpace(name) ||
                       name.Contains('\\') ||
                       name.StartsWith("/", StringComparison.Ordinal) ||
                       Regex.IsMatch(name, "^[A-Za-z]:") ||
                       name.Split('/').Any(seg => seg.Length == 0 || seg == "." || seg == "..");
            if (bad)
                throw new InvalidDataException(
                    $"مسار غير آمن داخل الأرشيف ({name})، ولم يتم استبدال أي شيء.");
        }

        /// <summary>
        /// نسخة أمان من الحالي قبل الاستبدال: أرشيف شامل إن وجدت
        /// القاعدة، وإلا نسخ مجلدات المرفقات الحالية كما هي. فشلها
        /// يوقف الاستعادة قبل أي مساس.
        /// </summary>
        private static string? CreateSafetyCopy(
            string targetDbFull,
            FullBackupManifest manifest,
            Dictionary<string, AttachmentRoot> targetByName,
            string safetyFull,
            IEnumerable<string>? excludedPaths)
        {
            var currentRoots = manifest.Roots
                .Select(r => targetByName[r.Name])
                .ToList();
            bool anyAttachments = currentRoots.Any(r => Directory.Exists(r.Path) &&
                Directory.EnumerateFileSystemEntries(r.Path).Any());
            if (!File.Exists(targetDbFull) && !anyAttachments)
                return null;

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            if (File.Exists(targetDbFull))
            {
                string safetyZip = UniquePath(Path.Combine(safetyFull,
                    FullPreRestorePrefix + stamp + ".zip"));
                CreateFullBackup(targetDbFull, currentRoots, safetyZip, excludedPaths);
                return safetyZip;
            }

            string safetyFolder = UniquePath(Path.Combine(safetyFull,
                FullPreRestorePrefix + stamp));
            foreach (AttachmentRoot root in currentRoots)
            {
                if (!Directory.Exists(root.Path))
                    continue;
                CopyDirectory(root.Path, Path.Combine(safetyFolder, root.Name));
            }
            return safetyFolder;
        }

        private static string UniquePath(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                return path;
            string dir = Path.GetDirectoryName(path) ?? string.Empty;
            string name = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            for (int i = 2; ; i++)
            {
                string candidate = Path.Combine(dir, $"{name}_{i}{ext}");
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    return candidate;
            }
        }

        /// <summary>نقل الجذر الحالي جانبًا وتركيب المرحّل مكانه.</summary>
        private static RootSwap SwapRoot(string stagedRoot, string targetRoot, bool existedInArchive)
        {
            string? aside = null;
            if (Directory.Exists(targetRoot))
            {
                string parent = Path.GetDirectoryName(targetRoot) ?? string.Empty;
                aside = Path.Combine(parent,
                    Path.GetFileName(targetRoot) + ".pre-restore-" +
                    Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.Move(targetRoot, aside);
            }

            bool installed = false;
            try
            {
                if (existedInArchive)
                {
                    if (!Directory.Exists(stagedRoot))
                        Directory.CreateDirectory(stagedRoot);
                    string? parent = Path.GetDirectoryName(targetRoot);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);
                    MoveDirectory(stagedRoot, targetRoot);
                    installed = true;
                }
            }
            catch
            {
                // تراجع فوري لهذا الجذر قبل إعادة رمي الخطأ
                if (installed && Directory.Exists(targetRoot))
                    DeleteDirectoryQuietly(targetRoot);
                if (aside != null && Directory.Exists(aside) && !Directory.Exists(targetRoot))
                    Directory.Move(aside, targetRoot);
                throw;
            }

            return new RootSwap { TargetRoot = targetRoot, AsidePath = aside, Installed = installed };
        }

        private static void RollbackSwaps(List<RootSwap> swaps, List<string> warnings)
        {
            for (int i = swaps.Count - 1; i >= 0; i--)
            {
                RootSwap swap = swaps[i];
                try
                {
                    if (Directory.Exists(swap.TargetRoot))
                        Directory.Delete(swap.TargetRoot, recursive: true);
                    if (swap.AsidePath != null && Directory.Exists(swap.AsidePath))
                        Directory.Move(swap.AsidePath, swap.TargetRoot);
                }
                catch (Exception ex)
                {
                    warnings.Add(
                        $"تعذر التراجع الكامل عن {swap.TargetRoot}؛ النسخة الجانبية في {swap.AsidePath}: {ex.Message}");
                }
            }
        }

        private static void MoveDirectory(string source, string destination)
        {
            try
            {
                Directory.Move(source, destination);
            }
            catch (IOException)
            {
                // وحدة تخزين مختلفة: نسخ ثم حذف
                CopyDirectory(source, destination);
                Directory.Delete(source, recursive: true);
            }
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (string dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                    continue;
                Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, dir)));
            }
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    continue;
                string dest = Path.Combine(destination, Path.GetRelativePath(source, file));
                string? destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destDir))
                    Directory.CreateDirectory(destDir);
                File.Copy(file, dest, overwrite: true);
            }
        }

        /// <summary>
        /// أعمدة المسارات المطلقة المعروفة لكل جذر، لإعادة كتابتها عند
        /// اختلاف جذر المصدر عن الهدف. تُفحص وجود الجدول والعمود أولًا
        /// فلا تنكسر قاعدة أقدم أو أحدث.
        /// </summary>
        private static readonly Dictionary<string, (string Table, string Column)[]> KnownPathColumns =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["SiteAttachments"] = new[]
                {
                    ("SiteAttachments", "FilePath"),
                    ("SiteAttachments", "ThumbnailPath")
                },
                ["EmployeeFiles"] = new[] { ("EmployeeFiles", "FilePath") },
                ["EmployeePhotos"] = new[] { ("Employees", "PhotoPath") }
            };

        private static int RewriteAttachmentPathsInDb(
            string stagedDbPath,
            FullBackupManifest manifest,
            Dictionary<string, AttachmentRoot> targetByName)
        {
            var rewrites = new List<(string OldRoot, string NewRoot, (string, string)[] Columns)>();
            foreach (ManifestRoot mRoot in manifest.Roots)
            {
                if (!KnownPathColumns.TryGetValue(mRoot.Name, out var columns))
                    continue;
                string oldRoot = (mRoot.SourcePath ?? string.Empty).TrimEnd('\\', '/');
                string newRoot = Path.GetFullPath(targetByName[mRoot.Name].Path).TrimEnd('\\', '/');
                if (oldRoot.Length == 0 ||
                    string.Equals(oldRoot.Replace('/', '\\'), newRoot.Replace('/', '\\'),
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                rewrites.Add((oldRoot, newRoot, columns));
            }
            if (rewrites.Count == 0)
                return 0;

            int changed = 0;
            using var connection = new SqliteConnection(
                $"Data Source={stagedDbPath};Pooling=False");
            connection.Open();
            using var transaction = connection.BeginTransaction();
            foreach ((string oldRoot, string newRoot, var columns) in rewrites)
            {
                foreach ((string table, string column) in columns)
                {
                    if (!TableColumnExists(connection, transaction, table, column))
                        continue;

                    var updates = new List<(long RowId, string NewValue)>();
                    using (var select = connection.CreateCommand())
                    {
                        select.Transaction = transaction;
                        select.CommandText =
                            $"SELECT rowid, \"{column}\" FROM \"{table}\" WHERE \"{column}\" IS NOT NULL;";
                        using var reader = select.ExecuteReader();
                        while (reader.Read())
                        {
                            string value = reader.GetString(1);
                            string normalized = value.Replace('/', '\\');
                            string oldNormalized = oldRoot.Replace('/', '\\');
                            if (normalized.StartsWith(oldNormalized + "\\",
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                string suffix = normalized.Substring(oldNormalized.Length);
                                updates.Add((reader.GetInt64(0),
                                    newRoot.Replace('/', '\\') + suffix));
                            }
                        }
                    }

                    foreach ((long rowId, string newValue) in updates)
                    {
                        using var update = connection.CreateCommand();
                        update.Transaction = transaction;
                        update.CommandText =
                            $"UPDATE \"{table}\" SET \"{column}\" = $value WHERE rowid = $rowid;";
                        update.Parameters.AddWithValue("$value", newValue);
                        update.Parameters.AddWithValue("$rowid", rowId);
                        changed += update.ExecuteNonQuery();
                    }
                }
            }
            transaction.Commit();
            return changed;
        }

        private static bool TableColumnExists(
            SqliteConnection connection, SqliteTransaction transaction, string table, string column)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"PRAGMA table_info(\"{table}\");";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static void DeleteDirectoryQuietly(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch
            {
                // تنظيف مؤقت لا يجب أن يفشل العملية الأصلية
            }
        }

    }
}
