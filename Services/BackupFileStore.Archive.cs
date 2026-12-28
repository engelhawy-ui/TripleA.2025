// داخليات الأرشيف: جذور واستخراج وتحقق من البيان.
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
        // ---------------- داخليات الأرشيف الشامل ----------------

        private sealed class RootSwap
        {
            public string TargetRoot { get; init; } = string.Empty;
            public string? AsidePath { get; init; }
            public bool Installed { get; init; }
            public bool IsFile { get; init; }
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
                if (zip.Entries.Count > MaxArchiveEntries)
                    throw new InvalidDataException(
                        $"عدد مداخل الأرشيف ({zip.Entries.Count}) يتجاوز الحد المسموح " +
                        $"({MaxArchiveEntries})، ولم يتم استبدال أي شيء.");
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
                    manifest = JsonSerializer.Deserialize<FullBackupManifest>(
                        ReadManifestTextCapped(manifestEntry), ManifestJsonOptions)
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
                if (manifest.Database.Size < 0
                    || !Regex.IsMatch(manifest.Database.Sha256 ?? string.Empty,
                        "^[0-9a-fA-F]{64}$"))
                    throw new InvalidDataException(
                        "حجم أو بصمة قاعدة البيانات في البيان غير صالحة، ولم يتم استبدال أي شيء.");
                manifest.Roots ??= new List<ManifestRoot>();
                manifest.Directories ??= new List<string>();
                manifest.Files ??= new List<ManifestFile>();
                manifest.Skipped ??= new List<string>();
                if (manifest.Files.Count > MaxArchiveEntries
                    || manifest.Directories.Count > MaxArchiveEntries
                    || manifest.Roots.Count > 1024
                    || (manifest.ReferencedFiles?.Count ?? 0) > MaxArchiveEntries)
                    throw new InvalidDataException(
                        "بيان الأرشيف يعلن عناصر أكثر من الحد المسموح، ولم يتم استبدال أي شيء.");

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
                // ملفات مرجعية: فقط الأعمدة المعروفة، ومسارها ملف
                // مذكور في البيان تحت جذر معروف — بيان معدّل لا يوجه
                // إعادة الكتابة لجدول أو عمود اعتباطي
                manifest.ReferencedFiles ??= new List<ManifestReferencedFile>();
                foreach (ManifestReferencedFile referenced in manifest.ReferencedFiles)
                {
                    bool knownColumn = ReferencedPathColumns.Any(c =>
                        string.Equals(c.Table, referenced.Table, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(c.Column, referenced.Column, StringComparison.OrdinalIgnoreCase) &&
                        referenced.ArchivePath.StartsWith(
                            AttachmentsPrefix + c.RootName + "/",
                            StringComparison.OrdinalIgnoreCase));
                    if (!knownColumn || !expected.ContainsKey(referenced.ArchivePath) ||
                        string.IsNullOrEmpty(referenced.OriginalValue))
                        throw new InvalidDataException(
                            $"ملف مرجعي غير صالح في البيان ({referenced.ArchivePath})، ولم يتم استبدال أي شيء.");
                }

                foreach (string name in entries.Keys)
                    if (!expected.ContainsKey(name))
                        throw new InvalidDataException(
                            $"مدخل زائد غير مذكور في البيان ({name})، ولم يتم استبدال أي شيء.");
                foreach (string name in expected.Keys)
                    if (!entries.ContainsKey(name))
                        throw new InvalidDataException(
                            $"مدخل ناقص مذكور في البيان وغير موجود بالأرشيف ({name})، ولم يتم استبدال أي شيء.");

                // قبل كتابة أي بايت: طول كل مدخل مفكوكًا في دليل
                // الأرشيف يطابق حجمه المعلن في البيان، والمجموع
                // المعلن لا يتجاوز مساحة قرص المجلد المرحلي الحرة
                long declaredTotal = 0;
                foreach ((string name, ManifestFile? file) in expected)
                {
                    if (name == ManifestEntryName)
                        continue;
                    if (entries[name].Length != file!.Size)
                        throw new InvalidDataException(
                            $"حجم مدخل في الأرشيف لا يطابق بيانه قبل الاستخراج ({name})، " +
                            "ولم يتم استبدال أي شيء.");
                    try { declaredTotal = checked(declaredTotal + file.Size); }
                    catch (OverflowException)
                    {
                        throw new InvalidDataException(
                            "مجموع أحجام ملفات البيان يتجاوز الحد الممكن، ولم يتم استبدال أي شيء.");
                    }
                }
                long freeSpace = AvailableFreeSpace(stagingDir);
                if (freeSpace >= 0 && declaredTotal > freeSpace)
                    throw new InvalidDataException(
                        $"الحجم المفكوك المعلن في بيان الأرشيف ({declaredTotal:N0} بايت) " +
                        $"أكبر من المساحة الحرة على قرص الاستخراج ({freeSpace:N0} بايت)، " +
                        "ولم يتم استبدال أي شيء.");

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
                            // مدخل يكذب دليله: لا يُكتب بايت فوق
                            // الحجم المعلن في البيان أبدًا
                            if (total + read > file!.Size)
                                throw new InvalidDataException(
                                    $"مدخل يتجاوز حجمه المعلن أثناء الاستخراج ({name})، " +
                                    "ولم يتم استبدال أي شيء.");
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

        /// <summary>
        /// قراءة بيان الأرشيف بسقف حجم: طول المدخل المعلن يُفحص
        /// قبل القراءة، والبث نفسه يُوقف عند السقف فلا يُحمَّل
        /// بيان قنبلة كاملًا في الذاكرة أبدًا.
        /// </summary>
        private static string ReadManifestTextCapped(ZipArchiveEntry entry)
        {
            if (entry.Length > MaxManifestBytes)
                throw new InvalidDataException(
                    $"بيان الأرشيف أكبر من الحد المسموح ({MaxManifestBytes:N0} بايت).");
            using Stream stream = entry.Open();
            using var memory = new MemoryStream();
            byte[] buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (memory.Length + read > MaxManifestBytes)
                    throw new InvalidDataException(
                        $"بيان الأرشيف أكبر من الحد المسموح ({MaxManifestBytes:N0} بايت).");
                memory.Write(buffer, 0, read);
            }
            return Encoding.UTF8.GetString(memory.ToArray());
        }

        /// <summary>مساحة القرص الحرة لمجلد، أو -1 إن تعذّر تحديدها.</summary>
        private static long AvailableFreeSpace(string directory)
        {
            try
            {
                string? root = Path.GetPathRoot(Path.GetFullPath(directory));
                return string.IsNullOrEmpty(root)
                    ? -1
                    : new DriveInfo(root).AvailableFreeSpace;
            }
            catch
            {
                return -1;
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
    }
}
