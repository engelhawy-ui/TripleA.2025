// نسخة الأمان وتبديل الجذور والتراجع وإعادة كتابة المسارات.
// تفكيك معماري فقط (partial) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace SimpleAccountingAppNew.Services
{
    public static partial class BackupFileStore
    {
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
            IEnumerable<string>? excludedPaths,
            string? safetyEncryptionPassword = null)
        {
            var currentRoots = manifest.Roots
                .Select(r => targetByName[r.Name])
                .ToList();
            bool anyAttachments = currentRoots.Any(r => r.IsFile
                ? File.Exists(r.Path)
                : Directory.Exists(r.Path) &&
                  Directory.EnumerateFileSystemEntries(r.Path).Any());
            if (!File.Exists(targetDbFull) && !anyAttachments)
                return null;

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            if (File.Exists(targetDbFull))
            {
                string safetyZip = UniquePath(Path.Combine(safetyFull,
                    FullPreRestorePrefix + stamp + ".zip"));
                CreateFullBackup(targetDbFull, currentRoots, safetyZip, excludedPaths);
                if (!string.IsNullOrEmpty(safetyEncryptionPassword))
                {
                    string encryptedSafety = BackupFileEncryption.EncryptedPathFor(safetyZip);
                    BackupFileEncryption.EncryptFile(
                        safetyZip, encryptedSafety, safetyEncryptionPassword);
                    File.Delete(safetyZip);
                    return encryptedSafety;
                }
                return safetyZip;
            }

            string safetyFolder = UniquePath(Path.Combine(safetyFull,
                FullPreRestorePrefix + stamp));
            foreach (AttachmentRoot root in currentRoots)
            {
                if (root.IsFile)
                {
                    if (!File.Exists(root.Path))
                        continue;
                    string destDir = Path.Combine(safetyFolder, root.Name);
                    Directory.CreateDirectory(destDir);
                    File.Copy(root.Path,
                        Path.Combine(destDir, Path.GetFileName(root.Path)));
                    continue;
                }
                if (!Directory.Exists(root.Path))
                    continue;
                CopyDirectory(root.Path, Path.Combine(safetyFolder, root.Name));
            }
            // فرع بلا قاعدة: المرفقات في مجلد — إن كان التشفير
            // مفعَّلًا تُضغط وتُشفَّر فلا تبقى صريحة في مجلد النسخ.
            if (!string.IsNullOrEmpty(safetyEncryptionPassword) &&
                Directory.Exists(safetyFolder))
            {
                string tempZip = safetyFolder + ".zip";
                string encryptedSafety = tempZip + BackupFileEncryption.EncryptedExtension;
                try
                {
                    ZipFile.CreateFromDirectory(safetyFolder, tempZip);
                    BackupFileEncryption.EncryptFile(
                        tempZip, encryptedSafety, safetyEncryptionPassword);
                }
                finally
                {
                    DeleteQuietly(tempZip);
                }
                Directory.Delete(safetyFolder, recursive: true);
                return encryptedSafety;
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

        /// <summary>نقل ملف الجذر الحالي جانبًا وتركيب المرحّل مكانه (دفتر الأسعار).</summary>
        private static RootSwap SwapFileRoot(
            string? stagedFile, string targetFile, bool existedInArchive)
        {
            string? aside = null;
            if (File.Exists(targetFile))
            {
                aside = targetFile + ".pre-restore-" +
                        Guid.NewGuid().ToString("N").Substring(0, 8);
                File.Move(targetFile, aside);
            }

            bool installed = false;
            try
            {
                if (existedInArchive)
                {
                    if (stagedFile == null || !File.Exists(stagedFile))
                        throw new InvalidDataException(
                            $"ملف جذر مذكور في البيان غير موجود مرحّلًا ({targetFile})، ولم يتم استبدال أي شيء.");
                    string? parent = Path.GetDirectoryName(targetFile);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);
                    try { File.Move(stagedFile, targetFile); }
                    catch (IOException) { File.Copy(stagedFile, targetFile); }
                    installed = true;
                }
            }
            catch
            {
                if (installed && File.Exists(targetFile))
                    DeleteQuietly(targetFile);
                if (aside != null && File.Exists(aside) && !File.Exists(targetFile))
                    File.Move(aside, targetFile);
                throw;
            }

            return new RootSwap
            {
                TargetRoot = targetFile,
                AsidePath = aside,
                Installed = installed,
                IsFile = true
            };
        }

        private static void RollbackSwaps(List<RootSwap> swaps, List<string> warnings)
        {
            for (int i = swaps.Count - 1; i >= 0; i--)
            {
                RootSwap swap = swaps[i];
                try
                {
                    if (swap.IsFile)
                    {
                        if (File.Exists(swap.TargetRoot))
                            File.Delete(swap.TargetRoot);
                        if (swap.AsidePath != null && File.Exists(swap.AsidePath))
                            File.Move(swap.AsidePath, swap.TargetRoot);
                    }
                    else
                    {
                        if (Directory.Exists(swap.TargetRoot))
                            Directory.Delete(swap.TargetRoot, recursive: true);
                        if (swap.AsidePath != null && Directory.Exists(swap.AsidePath))
                            Directory.Move(swap.AsidePath, swap.TargetRoot);
                    }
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

        // نسخ مجلدات مرفقات/جذور ملفات فقط — قاعدة البيانات
        // لا تمر هنا أبدًا (لها CreateSqliteBackup بواجهة
        // Backup API)، فلا خطر WAL في هذا المسار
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
                ["EmployeePhotos"] = new[] { ("Employees", "PhotoPath") },
                // جذرا الملفات المرجعية: قيم سبق استعادتها داخل
                // الجذر المملوك تُعاد كتابتها بالبادئة عند النقل،
                // والقيم الخارجية الخام تُكتب مطابقةً تامة أدناه
                ["WorkflowAttachments"] = new[] { ("WorkflowAttachments", "FilePath") },
                ["ProjectCovers"] = new[] { ("SiteProjects", "CoverImagePath") }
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
            if (rewrites.Count == 0 && manifest.ReferencedFiles.Count == 0)
                return 0;

            int changed = 0;
            using var connection = new SqliteConnection(
                SqliteConnectionStrings.ReadWriteNoPooling(stagedDbPath));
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

            // ملفات مرجعية خارجية: القيمة الأصلية الخام تُستبدل
            // بمسار الملف المستعاد داخل جذره الاصطناعي المملوك
            foreach (ManifestReferencedFile referenced in manifest.ReferencedFiles)
            {
                string[] parts = referenced.ArchivePath.Split('/');
                if (parts.Length < 3 ||
                    !targetByName.TryGetValue(parts[1], out AttachmentRoot? targetRoot) ||
                    !TableColumnExists(connection, transaction,
                        referenced.Table, referenced.Column))
                    continue;
                string newValue = Path.Combine(
                    Path.GetFullPath(targetRoot.Path),
                    string.Join(Path.DirectorySeparatorChar.ToString(),
                        parts.Skip(2)));
                using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText =
                    $"UPDATE \"{referenced.Table}\" SET \"{referenced.Column}\" = $new " +
                    $"WHERE \"{referenced.Column}\" = $old;";
                update.Parameters.AddWithValue("$new", newValue);
                update.Parameters.AddWithValue("$old", referenced.OriginalValue);
                changed += update.ExecuteNonQuery();
            }
            transaction.Commit();
            return changed;
        }

        private static bool TableColumnExists(
            SqliteConnection connection, SqliteTransaction? transaction, string table, string column)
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
