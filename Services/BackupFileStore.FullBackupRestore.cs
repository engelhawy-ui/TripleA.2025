// الاستعادة الشاملة وتجربتها وقائمة النسخ.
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
            IEnumerable<string>? excludedPaths = null,
            string? safetyEncryptionPassword = null)
        {
            ValidateRoots(targetRoots);
            string archiveFull = Path.GetFullPath(archivePath);
            string targetDbFull = Path.GetFullPath(targetDbPath);
            string safetyFull = Path.GetFullPath(safetyDirectory);

            // حماية التبديل: لا أرشيف ولا مجلد أمان ولا قاعدة داخل جذر سيُستبدل
            foreach (AttachmentRoot root in targetRoots)
            {
                string rootFull = Path.GetFullPath(root.Path);
                if (root.IsFile)
                {
                    // جذر ملف واحد: الخطر تطابق المسار نفسه لا الاحتواء
                    if (string.Equals(archiveFull, rootFull, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(targetDbFull, rootFull, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(safetyFull, rootFull, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(
                            $"مسار الأرشيف أو القاعدة أو مجلد الأمان يطابق جذر ملف سيُستبدل ({rootFull}). لم يتم استبدال أي شيء.");
                    continue;
                }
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

            string stagingDir = Path.Combine(AppProfile.TempRoot,
                "triplea-fullrestore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDir);
            var warnings = new List<string>();
            try
            {
                // 1) تحقق واستخراج مؤقت — الحالي لم يُلمس بعد
                FullBackupManifest manifest = ExtractAndVerifyArchive(archiveFull, stagingDir);
                string stagedDb = Path.Combine(stagingDir, "database", AppProfile.DatabaseFileName);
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
                    targetDbFull, manifest, targetByName, safetyFull, excludedPaths,
                    safetyEncryptionPassword);

                // 4) تبديل جذور المرفقات (مع تراجع)، ثم القاعدة أخيرًا
                var swaps = new List<RootSwap>();
                try
                {
                    foreach (ManifestRoot mRoot in manifest.Roots)
                    {
                        AttachmentRoot target = targetByName[mRoot.Name];
                        string targetRoot = Path.GetFullPath(target.Path);
                        string stagedRoot = Path.Combine(stagingDir, "attachments", mRoot.Name);
                        if (target.IsFile || mRoot.IsFile)
                        {
                            // ملف الجذر المرحّل باسمه داخل الأرشيف
                            string? stagedFile = manifest.Files
                                .Select(f => f.Path)
                                .FirstOrDefault(p => p.StartsWith(
                                    AttachmentsPrefix + mRoot.Name + "/",
                                    StringComparison.OrdinalIgnoreCase));
                            swaps.Add(SwapFileRoot(
                                stagedFile == null
                                    ? null
                                    : Path.Combine(stagingDir,
                                        stagedFile.Replace('/', Path.DirectorySeparatorChar)),
                                targetRoot, mRoot.Existed));
                        }
                        else
                        {
                            swaps.Add(SwapRoot(stagedRoot, targetRoot, mRoot.Existed));
                        }
                    }

                    RestoreSqliteBackup(stagedDb, targetDbFull, safetyFull,
                        safetyEncryptionPassword);
                }
                catch
                {
                    RollbackSwaps(swaps, warnings);
                    throw;
                }

                // نجاح: حذف النسخ الجانبية القديمة (أفضل جهد؛ نسخة الأمان موجودة)
                foreach (RootSwap swap in swaps)
                {
                    if (swap.AsidePath == null)
                        continue;
                    try
                    {
                        if (swap.IsFile)
                        {
                            if (File.Exists(swap.AsidePath))
                                File.Delete(swap.AsidePath);
                        }
                        else if (Directory.Exists(swap.AsidePath))
                        {
                            Directory.Delete(swap.AsidePath, recursive: true);
                        }
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"تعذر حذف القديم الجانبي {swap.AsidePath}: {ex.Message}");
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

        /// <summary>نتيجة استخراج أرشيف شامل لتجربة استعادة معزولة.</summary>
        public sealed class FullBackupTrialExtraction
        {
            public string DatabasePath { get; init; } = string.Empty;
            public int AttachmentFileCount { get; init; }
            public long AttachmentBytes { get; init; }
            public string AppVersion { get; init; } = string.Empty;
            public DateTime CreatedUtc { get; init; }
            public IReadOnlyList<string> Skipped { get; init; }
                = Array.Empty<string>();
            public IReadOnlyList<string> RootNames { get; init; }
                = Array.Empty<string>();
        }

        /// <summary>
        /// استخراج أرشيف شامل إلى مجلد معزول مع التحقق الكامل
        /// من بصمات كل ملفات البيان (نفس تحقق الاستعادة
        /// الحقيقية) دون لمس أي بيانات حية — أساس تجربة
        /// الاستعادة (بند 6). المستدعي يملك المجلد وينظفه.
        /// </summary>
        public static FullBackupTrialExtraction ExtractFullBackupForTrial(
            string archivePath, string stagingDirectory)
        {
            Directory.CreateDirectory(stagingDirectory);
            FullBackupManifest manifest =
                ExtractAndVerifyArchive(archivePath, stagingDirectory);
            return new FullBackupTrialExtraction
            {
                DatabasePath = Path.Combine(
                    stagingDirectory, "database", AppProfile.DatabaseFileName),
                AttachmentFileCount = manifest.Files.Count,
                AttachmentBytes = manifest.Files.Sum(f => f.Size),
                AppVersion = manifest.AppVersion,
                CreatedUtc = manifest.CreatedUtc,
                Skipped = manifest.Skipped,
                RootNames = manifest.Roots.Select(r => r.Name).ToList()
            };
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
                FullBackupManifest? manifest =
                    JsonSerializer.Deserialize<FullBackupManifest>(
                        ReadManifestTextCapped(entry), ManifestJsonOptions);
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
                // مشفرة: الامتداد الداخلي (.db.enc/.zip.enc) يحدد النوع،
                // والمحتوى (magic) يؤكد التشفير — ملف .enc غريب لا
                // يُعرض كنسخة مشفرة منا.
                bool encrypted = BackupFileEncryption.HasEncryptedExtension(file) &&
                                 BackupFileEncryption.IsEncryptedFile(file);
                string effective = encrypted
                    ? file[..^BackupFileEncryption.EncryptedExtension.Length]
                    : file;
                string ext = Path.GetExtension(effective);
                BackupKind kind;
                if (ext.Equals(".db", StringComparison.OrdinalIgnoreCase))
                    kind = BackupKind.DatabaseOnly;
                else if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    kind = encrypted || IsFullBackupArchive(file, out _)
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
                    IsEncrypted = encrypted,
                    SizeBytes = info.Length,
                    LastWriteTime = info.LastWriteTime
                });
            }
            // مراجعة سند الثانية (4): «الأحدث» الذي يأخذه زر
            // تجربة الاستعادة (أول القائمة) يجب أن يكون
            // الأحدث إنشاءً فعلًا. وقت تعديل الملف وحده
            // يضلّل: نسخ/تنزيل قد يجدّده لنسخة قديمة أو
            // يحفظه قديمًا لنسخة جديدة، والتساوي يترك
            // الترتيب لنظام الملفات. أسماء نسخ البرنامج
            // تحمل طابع إنشائها yyyyMMdd_HHmmss فيُقدَّم،
            // وإلا وقت الملف، والحسم عند التساوي بالاسم
            // تنازليًا حتميًا.
            return entries
                .OrderByDescending(e =>
                    EmbeddedBackupTimestamp(e.Name) ?? e.LastWriteTime)
                .ThenByDescending(e => e.LastWriteTime)
                .ThenByDescending(e => e.Name,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// طابع الإنشاء المضمّن في اسم نسخة البرنامج
        /// (…_yyyyMMdd_HHmmss…) إن كان تاريخًا صالحًا فعلًا.
        /// </summary>
        internal static DateTime? EmbeddedBackupTimestamp(string name)
        {
            var match = Regex.Match(name ?? string.Empty,
                @"_(\d{8})_(\d{6})(?:_|\.|$)");
            if (!match.Success)
                return null;
            return DateTime.TryParseExact(
                match.Groups[1].Value + match.Groups[2].Value,
                "yyyyMMddHHmmss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed)
                ? parsed
                : null;
        }
    }
}
