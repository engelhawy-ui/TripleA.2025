// إنشاء الأرشيف الشامل بالمرفقات.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public static partial class BackupFileStore
    {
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

            string stagingDir = Path.Combine(AppProfile.TempRoot,
                "triplea-fullbackup-" + Guid.NewGuid().ToString("N"));
            string tempZip = destFull + ".tmp-" + Guid.NewGuid().ToString("N") + ".zip";
            excluded.Add(tempZip);
            Directory.CreateDirectory(stagingDir);
            try
            {
                // لقطة قاعدة موثّقة بنفس آلية النسخ العادي
                string stagedDb = Path.Combine(stagingDir, AppProfile.DatabaseFileName);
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
                        bool existed = root.IsFile
                            ? File.Exists(rootFull)
                            : Directory.Exists(rootFull);
                        manifest.Roots.Add(new ManifestRoot
                        {
                            Name = root.Name,
                            SourcePath = rootFull,
                            Existed = existed,
                            IsFile = root.IsFile
                        });
                        if (!existed)
                            continue;

                        if (root.IsFile)
                        {
                            // جذر ملف واحد (دفتر الأسعار): يُحفظ باسمه
                            // تحت جذر الأرشيف، ولا يُضم مجلده الأب كله
                            if (excluded.Contains(rootFull) ||
                                IsUnderExcluded(rootFull, excluded))
                            {
                                manifest.Skipped.Add(rootFull + " (مستثنى)");
                                continue;
                            }
                            ManifestFile fileEntry;
                            try
                            {
                                fileEntry = AddFileToZip(zip, rootFull,
                                    AttachmentsPrefix + root.Name + "/" +
                                    Path.GetFileName(rootFull));
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                throw new IOException(
                                    $"تعذرت قراءة ملف جذر أثناء النسخ الشامل، فأُلغيت النسخة كلها بدل نسخة ناقصة: {rootFull}\n{ex.Message}", ex);
                            }
                            manifest.Files.Add(fileEntry);
                            attachmentBytes += fileEntry.Size;
                            continue;
                        }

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

                    // ملفات مرجعية خارجية (سير عمل/أغلفة مشاريع):
                    // تُقرأ قيمها من لقطة القاعدة نفسها فتطابق النسخة
                    attachmentBytes += AddReferencedFilesToZip(
                        zip, stagedDb, roots, excluded, manifest);
                    // جذر اصطناعي لم يوجد على القرص لكن ضُمّت تحته
                    // ملفات مرجعية: موجود في الأرشيف فعليًا، وإلا
                    // صفّت الاستعادة هدفه ولم تركّب ملفاته
                    foreach (ManifestRoot mRoot in manifest.Roots)
                        if (!mRoot.Existed && manifest.ReferencedFiles.Any(r =>
                                r.ArchivePath.StartsWith(
                                    AttachmentsPrefix + mRoot.Name + "/",
                                    StringComparison.OrdinalIgnoreCase)))
                            mRoot.Existed = true;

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
        /// جمع الملفات المرجعية الخارجية من لقطة القاعدة: لكل عمود
        /// معروف، كل قيمة مسار مميزة ملفها موجود وخارج كل الجذور
        /// والمستثنيات تُضم تحت جذرها الاصطناعي باسم مسبوق ببصمة
        /// مسارها (لا تصادم أسماء). قيمة ملفها مفقود أصلًا مرجع
        /// مكسور قبل النسخ: تُسجَّل في Skipped صراحة ولا تُفشل
        /// النسخة، أما ملف موجود غير مقروء فيفشلها كأي مرفق.
        /// عمود جذره الاصطناعي غير ممرر في roots لا يُجمع (لا وجهة
        /// استعادة معروفة له).
        /// </summary>
        private static long AddReferencedFilesToZip(
            ZipArchive zip,
            string stagedDbPath,
            IReadOnlyList<AttachmentRoot> roots,
            HashSet<string> excluded,
            FullBackupManifest manifest)
        {
            var rootNames = new HashSet<string>(
                roots.Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
            var specs = ReferencedPathColumns
                .Where(s => rootNames.Contains(s.RootName)).ToList();
            if (specs.Count == 0)
                return 0;

            var alreadyArchived = new HashSet<string>(
                manifest.Files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
            long bytes = 0;

            using var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadOnlyNoPooling(stagedDbPath));
            connection.Open();

            foreach ((string table, string column, string rootName) in specs)
            {
                if (!TableColumnExists(connection, null, table, column))
                    continue;

                var values = new List<string>();
                using (var select = connection.CreateCommand())
                {
                    select.CommandText =
                        $"SELECT DISTINCT \"{column}\" FROM \"{table}\" " +
                        $"WHERE \"{column}\" IS NOT NULL AND \"{column}\" <> '';";
                    using var reader = select.ExecuteReader();
                    while (reader.Read())
                        values.Add(reader.GetString(0));
                }

                foreach (string value in values)
                {
                    string full;
                    try { full = Path.GetFullPath(value); }
                    catch { manifest.Skipped.Add(value + " (مسار مرجعي غير صالح)"); continue; }

                    // داخل جذر ممرر أصلًا: مغطى بضم الجذر نفسه
                    bool covered = roots.Any(r => !r.IsFile &&
                        IsUnderDirectory(full, Path.GetFullPath(r.Path)));
                    if (covered)
                        continue;
                    if (excluded.Contains(full) || IsUnderExcluded(full, excluded))
                    {
                        manifest.Skipped.Add(full + " (مستثنى)");
                        continue;
                    }
                    if (!File.Exists(full))
                    {
                        manifest.Skipped.Add(
                            $"{full} (ملف مرجعي مفقود على القرص: {table}.{column})");
                        continue;
                    }
                    if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                    {
                        manifest.Skipped.Add(full + " (رابط رمزي)");
                        continue;
                    }

                    string hash8 = Convert.ToHexString(
                        SHA256.HashData(Encoding.UTF8.GetBytes(
                            full.ToLowerInvariant()))).Substring(0, 8).ToLowerInvariant();
                    string archivePath = AttachmentsPrefix + rootName + "/" +
                        hash8 + "_" + Path.GetFileName(full);
                    if (!alreadyArchived.Add(archivePath))
                        continue;

                    ManifestFile entry;
                    try
                    {
                        entry = AddFileToZip(zip, full, archivePath);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        throw new IOException(
                            $"تعذرت قراءة ملف مرجعي أثناء النسخ الشامل، فأُلغيت النسخة كلها بدل نسخة ناقصة: {full}\n{ex.Message}", ex);
                    }
                    manifest.Files.Add(entry);
                    manifest.ReferencedFiles.Add(new ManifestReferencedFile
                    {
                        ArchivePath = archivePath,
                        Table = table,
                        Column = column,
                        OriginalValue = value
                    });
                    bytes += entry.Size;
                }
            }
            return bytes;
        }
    }
}
