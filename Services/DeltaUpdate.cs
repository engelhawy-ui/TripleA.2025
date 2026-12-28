using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// التحديث الجزئي (v02.18.00): بدل تنزيل المثبّت الكامل (~253MB)
    /// في كل إصدار، ينشر كل إصدار بجانب المثبّت:
    ///   manifest.json                بيان كل ملفات مجلد التثبيت
    ///                                (مسار نسبي + SHA-256 + حجم)
    ///   triplea.vX.Y.Z.delta.zip     الملفات المتغيرة عن الإصدار
    ///                                السابق فقط، بمساراتها النسبية
    ///   ولكلٍّ منهما أصل بصمة .sha256 مرافق كالمثبّت تمامًا.
    ///
    /// لماذا حزمة zip واحدة لا أصول منفصلة لكل ملف؟ أصول GitHub
    /// مسطحة وعدد الملفات ~559؛ أصل واحد مضغوط أبسط وأسرع تنزيلًا
    /// وفحصًا (بصمة واحدة للحزمة + بصمة كل ملف داخلها من البيان).
    ///
    /// منطق العميل (UpdateService): يقارن بصمات الملفات المحلية
    /// بالبيان فيعرف الملفات المختلفة/الناقصة؛ إن كانت كلها داخل
    /// الحزمة الجزئية نزّلها وحدها، وإلا — تخطّى المستخدم إصدارًا
    /// وسيطًا فاحتاج ملفات ليست فيها، أو غاب البيان/الأصل، أو
    /// فشل أي تحقق بصمة — رجع تلقائيًا للحزمة الكاملة برسالة
    /// عربية واضحة، لا صمت ولا تثبيت جزئي ناقص.
    ///
    /// التطبيق لا يحدث والبرنامج يعمل (ملفاته مقفولة): تُستخرج
    /// الملفات وتُتحقق بصماتها في مجلد مرحلي، ثم عملية منفصلة من
    /// البرنامج نفسه بوضع --apply-delta-update تنتظر إغلاق النسخة
    /// الحالية رشيقًا، تعيد التحقق، تستبدل مع نسخة أمان من كل
    /// مستبدَل (إعادة تسمية الملف المقفول مسموحة في ويندوز حتى
    /// وهو محمَّل، بخلاف الكتابة فوقه)، تتحقق من كل ملف بعد وضعه،
    /// وترجع بكل شيء لأصله عند أي فشل ثم تعيد تشغيل النسخة
    /// القديمة وتترك علامة تجعل المحاولة التالية كاملة مباشرة.
    ///
    /// انتقال: من هم على v02.16.10/v02.17.00 لا يعرفون هذا المسار؛
    /// تحديثهم إلى v02.18.00 يصل بالحزمة الكاملة كالمعتاد، والجزئي
    /// يعمل ابتداءً من التحديث التالي لهذه النسخة.
    /// </summary>
    public static class DeltaUpdate
    {
        public const string ManifestAssetName = "manifest.json";
        public const string ApplyArgument = "--apply-delta-update";

        /// <summary>اسم أصل الحزمة الجزئية لنسخة عرض مثل v3.1.5.</summary>
        public static string DeltaAssetNameFor(string versionDisplay)
            => $"triplea.{versionDisplay.Trim().ToLowerInvariant()}.delta.zip";

        // ---------- نموذج البيان ----------

        public sealed class ManifestFile
        {
            [JsonPropertyName("path")] public string Path { get; set; } = "";
            [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
            [JsonPropertyName("size")] public long Size { get; set; }
        }

        public sealed class UpdateManifest
        {
            [JsonPropertyName("version")] public string Version { get; set; } = "";
            [JsonPropertyName("baseVersion")] public string? BaseVersion { get; set; }
            [JsonPropertyName("deltaAsset")] public string DeltaAsset { get; set; } = "";
            [JsonPropertyName("deltaFiles")] public List<string> DeltaFiles { get; set; } = new();
            [JsonPropertyName("files")] public List<ManifestFile> Files { get; set; } = new();
        }

        private static readonly Regex Sha256Pattern =
            new("^[0-9a-fA-F]{64}$", RegexOptions.Compiled);

        private static readonly HashSet<string> ReservedNames = new(
            StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        /// <summary>
        /// مسار نسبي آمن داخل مجلد التثبيت: فواصل / فقط، بلا قرص
        /// أو جذر أو «..» أو مقاطع فارغة/نقطية أو أسماء محجوزة
        /// لويندوز أو مقطع ينتهي بنقطة/مسافة (يقتطعها ويندوز فيختلف
        /// الملف المقصود عن المكتوب). هذا حارس zip-slip الأول.
        /// </summary>
        internal static bool IsSafeRelativePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.Contains('\\') || path.Contains(':')) return false;
            if (path.StartsWith("/", StringComparison.Ordinal)) return false;
            foreach (string segment in path.Split('/'))
            {
                if (segment.Length == 0 || segment == "." || segment == "..")
                    return false;
                if (segment.EndsWith(".", StringComparison.Ordinal)
                    || segment.EndsWith(" ", StringComparison.Ordinal))
                    return false;
                string stem = segment.Split('.')[0];
                if (ReservedNames.Contains(stem)) return false;
                foreach (char c in segment)
                    if (c < 32 || "<>\"|?*".Contains(c)) return false;
            }
            return true;
        }

        private static bool TryParseVersion(string? text, out Version version)
        {
            version = new Version(0, 0);
            if (string.IsNullOrWhiteSpace(text)) return false;
            return Version.TryParse(text.Trim().TrimStart('v', 'V'), out version!);
        }

        /// <summary>
        /// قراءة بيان والتحقق الكامل منه قبل الوثوق بأي حرف فيه:
        /// النسخة تطابق وسم الإصدار، المسارات آمنة وفريدة، البصمات
        /// كاملة، الأحجام معقولة، ملفا البرنامج والنسخة موجودان،
        /// والحزمة الجزئية اسمها المتوقع وملفاتها جزء من البيان.
        /// </summary>
        internal static bool TryParseManifest(
            string? json, string expectedTag,
            out UpdateManifest? manifest, out string error)
        {
            manifest = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "بيان التحديث الجزئي فارغ.";
                return false;
            }
            if (json.Length > 16 * 1024 * 1024)
            {
                error = "بيان التحديث الجزئي أكبر من الحد المسموح.";
                return false;
            }

            UpdateManifest? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<UpdateManifest>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                error = "بيان التحديث الجزئي غير مقروء: " + ex.Message;
                return false;
            }
            if (parsed == null)
            {
                error = "بيان التحديث الجزئي غير مقروء.";
                return false;
            }

            if (!TryParseVersion(parsed.Version, out Version manifestVersion)
                || !TryParseVersion(expectedTag, out Version tagVersion)
                || manifestVersion != tagVersion)
            {
                error = $"بيان التحديث الجزئي يخص نسخة أخرى ({parsed.Version}) لا الإصدار المنشور ({expectedTag}).";
                return false;
            }
            if (parsed.BaseVersion != null
                && !TryParseVersion(parsed.BaseVersion, out _))
            {
                error = "نسخة أساس الحزمة الجزئية في البيان غير صالحة.";
                return false;
            }
            if (parsed.Files == null || parsed.Files.Count == 0
                || parsed.Files.Count > 5000)
            {
                error = "قائمة ملفات بيان التحديث الجزئي فارغة أو غير معقولة الحجم.";
                return false;
            }

            // مجموع أحجام البيان بسقف قبل أي استخراج: ملفات
            // كثيرة كلٌّ منها تحت سقفه الفردي لا تصنع قنبلة مجموع
            long totalManifestBytes = 0;
            foreach (ManifestFile f in parsed.Files)
            {
                if (f.Size > 0 && totalManifestBytes > 4L * 1024 * 1024 * 1024 - f.Size)
                {
                    error = "مجموع أحجام ملفات بيان التحديث الجزئي يتجاوز الحد المسموح.";
                    return false;
                }
                if (f.Size > 0)
                    totalManifestBytes += f.Size;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ManifestFile file in parsed.Files)
            {
                if (!IsSafeRelativePath(file.Path))
                {
                    error = "مسار غير آمن في بيان التحديث الجزئي: " + file.Path;
                    return false;
                }
                if (!seen.Add(file.Path))
                {
                    error = "مسار مكرر في بيان التحديث الجزئي: " + file.Path;
                    return false;
                }
                if (file.Sha256 == null || !Sha256Pattern.IsMatch(file.Sha256))
                {
                    error = "بصمة غير صالحة في بيان التحديث الجزئي للملف: " + file.Path;
                    return false;
                }
                file.Sha256 = file.Sha256.ToLowerInvariant();
                if (file.Size < 0 || file.Size > 512L * 1024 * 1024)
                {
                    error = "حجم غير معقول في بيان التحديث الجزئي للملف: " + file.Path;
                    return false;
                }
            }
            if (!seen.Contains("TRIPLE.A.exe") || !seen.Contains("version.json"))
            {
                error = "بيان التحديث الجزئي لا يحتوي ملف البرنامج أو ملف النسخة.";
                return false;
            }

            // صيغة العرض الموحدة غير مبطّنة (v3.1.5)؛ الاسم
            // المبطّن القديم (v02.18.61) مقبول بديلًا تاريخيًا
            // فقط حتى تظل إصدارات ما قبل التوحيد قابلة للجزئي.
            string expectedDelta = DeltaAssetNameFor(
                NormalizeDisplayVersion(expectedTag));
            if (!DeltaAssetNameCandidates(expectedTag).Any(candidate =>
                    string.Equals(parsed.DeltaAsset, candidate,
                        StringComparison.OrdinalIgnoreCase)))
            {
                error = $"اسم الحزمة الجزئية في البيان ({parsed.DeltaAsset}) لا يطابق المتوقع ({expectedDelta}).";
                return false;
            }

            parsed.DeltaFiles ??= new List<string>();
            var deltaSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string deltaPath in parsed.DeltaFiles)
            {
                if (!IsSafeRelativePath(deltaPath) || !seen.Contains(deltaPath))
                {
                    error = "ملف في الحزمة الجزئية ليس من ملفات البيان: " + deltaPath;
                    return false;
                }
                if (!deltaSeen.Add(deltaPath))
                {
                    error = "ملف مكرر في قائمة الحزمة الجزئية: " + deltaPath;
                    return false;
                }
            }

            manifest = parsed;
            return true;
        }

        /// <summary>
        /// v3.1.5 أو 03.01.05 ← v3.1.5: صيغة العرض الموحدة
        /// غير المبطّنة (AppVersion.Display ووسم GitHub وأسماء
        /// الأصول وversion.json والمثبّت كلها بها).
        /// </summary>
        internal static string NormalizeDisplayVersion(string tag)
        {
            if (!TryParseVersion(tag, out Version v)) return tag.Trim();
            return $"v{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }

        /// <summary>
        /// الصيغة المبطّنة القديمة (v02.18.61) — بديل تاريخي
        /// مقبول عند القراءة فقط، لا تُنتج في أي إصدار جديد.
        /// </summary>
        internal static string LegacyPaddedDisplayVersion(string tag)
        {
            if (!TryParseVersion(tag, out Version v)) return tag.Trim();
            return $"v{v.Major:00}.{v.Minor:00}.{Math.Max(0, v.Build):00}";
        }

        /// <summary>
        /// أسماء أصل الحزمة الجزئية المقبولة لوسم: الموحد غير
        /// المبطّن أولًا ثم المبطّن القديم إن اختلف.
        /// </summary>
        internal static string[] DeltaAssetNameCandidates(string tag)
        {
            string unified = DeltaAssetNameFor(NormalizeDisplayVersion(tag));
            string legacy = DeltaAssetNameFor(LegacyPaddedDisplayVersion(tag));
            return string.Equals(unified, legacy,
                    StringComparison.OrdinalIgnoreCase)
                ? new[] { unified }
                : new[] { unified, legacy };
        }

        // ---------- اختيار الأصول ----------

        /// <summary>
        /// أصول الجزئي الأربعة (بيان + بصمته + حزمة + بصمتها) أو
        /// سبب عربي لغياب أيٍّ منها يبرر الرجوع للكاملة.
        /// </summary>
        internal static bool TryFindDeltaAssets(
            GitHubRelease? release,
            out GitHubAsset? manifestAsset, out GitHubAsset? manifestShaAsset,
            out GitHubAsset? deltaAsset, out GitHubAsset? deltaShaAsset,
            out string reason)
        {
            manifestAsset = manifestShaAsset = deltaAsset = deltaShaAsset = null;
            reason = string.Empty;
            GitHubAsset[] assets = release?.Assets ?? Array.Empty<GitHubAsset>();

            GitHubAsset? Find(string name) => assets.FirstOrDefault(a =>
                string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.Name, Path.GetFileName(a.Name),
                    StringComparison.Ordinal));

            manifestAsset = Find(ManifestAssetName);
            if (manifestAsset == null)
            {
                reason = "الإصدار المنشور بلا بيان تحديث جزئي (manifest.json).";
                return false;
            }
            manifestShaAsset = Find(ManifestAssetName + UpdateService.ChecksumAssetSuffix);
            if (manifestShaAsset == null)
            {
                reason = "بيان التحديث الجزئي منشور بلا بصمة تحقق مرافقة (manifest.json.sha256).";
                return false;
            }
            string expectedDelta = DeltaAssetNameFor(
                NormalizeDisplayVersion(release!.TagName));
            // الموحد أولًا، والمبطّن القديم بديلًا تاريخيًا فقط
            deltaAsset = DeltaAssetNameCandidates(release.TagName)
                .Select(Find).FirstOrDefault(a => a != null);
            if (deltaAsset == null)
            {
                reason = $"الإصدار المنشور بلا حزمة تحديث جزئي ({expectedDelta}).";
                return false;
            }
            deltaShaAsset = Find(deltaAsset.Name + UpdateService.ChecksumAssetSuffix);
            if (deltaShaAsset == null)
            {
                reason = "حزمة التحديث الجزئي منشورة بلا بصمة تحقق مرافقة.";
                return false;
            }
            return true;
        }

        // ---------- مقارنة المحلي بالبيان ----------

        internal readonly struct LocalFileState
        {
            public LocalFileState(bool exists, long size, string? sha256)
            {
                Exists = exists;
                Size = size;
                Sha256 = sha256;
            }
            public bool Exists { get; }
            public long Size { get; }
            public string? Sha256 { get; }
        }

        /// <summary>
        /// الملفات اللازمة: ناقصة محليًا أو حجمها/بصمتها مختلفة عن
        /// البيان. الفحص ممرر (probe) حتى تُختبر المقارنة بلا قرص،
        /// والإنتاجي لا يحسب بصمة ملف اختلف حجمه أصلًا.
        /// ملفات محلية زائدة ليست في البيان تُترك كما يتركها
        /// المثبّت الكامل (لا حذف لشيء قد يخص المستخدم).
        /// </summary>
        internal static List<ManifestFile> SelectNeededFiles(
            UpdateManifest manifest, Func<ManifestFile, LocalFileState> probe)
        {
            var needed = new List<ManifestFile>();
            foreach (ManifestFile file in manifest.Files)
            {
                LocalFileState local = probe(file);
                if (!local.Exists || local.Size != file.Size
                    || !string.Equals(local.Sha256, file.Sha256,
                        StringComparison.OrdinalIgnoreCase))
                    needed.Add(file);
            }
            return needed;
        }

        internal static Func<ManifestFile, LocalFileState> CreateInstallDirProbe(
            string installDir)
        {
            return file =>
            {
                string path = ToLocalPath(installDir, file.Path);
                var info = new FileInfo(path);
                if (!info.Exists) return new LocalFileState(false, 0, null);
                if (info.Length != file.Size)
                    return new LocalFileState(true, info.Length, null);
                return new LocalFileState(true, info.Length,
                    UpdateService.ComputeSha256Hex(path));
            };
        }

        internal enum DeltaDecision { UseDelta, AlreadyCurrent, FallbackToFull }

        internal static DeltaDecision Decide(
            UpdateManifest manifest, IReadOnlyList<ManifestFile> needed,
            out string reason)
        {
            reason = string.Empty;
            if (needed.Count == 0) return DeltaDecision.AlreadyCurrent;

            var inDelta = new HashSet<string>(
                manifest.DeltaFiles, StringComparer.OrdinalIgnoreCase);
            List<ManifestFile> missing = needed
                .Where(f => !inDelta.Contains(f.Path)).ToList();
            if (missing.Count == 0) return DeltaDecision.UseDelta;

            reason =
                $"يلزم تحديث {needed.Count} ملفًا، والحزمة الجزئية لا تحتوي " +
                $"{missing.Count} منها (غالبًا لأن نسختك أقدم من الإصدار السابق مباشرة " +
                "لهذا الإصدار، والحزمة الجزئية مبنية على الفرق عنه وحده).";
            return DeltaDecision.FallbackToFull;
        }

        // ---------- استخراج الحزمة الجزئية بأمان ----------

        internal static string ToLocalPath(string rootDir, string relativePath)
            => Path.Combine(rootDir,
                relativePath.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>
        /// استخراج الملفات اللازمة فقط من الحزمة الجزئية إلى مجلد
        /// مرحلي، مع رفض أي مدخل: مساره غير آمن (zip-slip)، أو
        /// مكرر، أو ليس من اللازمة، أو حجمه المعلن يخالف البيان
        /// (حارس قنبلة ضغط قبل الكتابة). ثم تحقق بصمة كل مستخرَج.
        /// لا يُمس مجلد التثبيت هنا إطلاقًا.
        /// </summary>
        internal static bool TryExtractNeededFiles(
            string zipPath, string extractedDir,
            IReadOnlyList<ManifestFile> needed, out string error)
        {
            error = string.Empty;
            var neededByPath = needed.ToDictionary(
                f => f.Path, StringComparer.OrdinalIgnoreCase);
            var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Directory.CreateDirectory(extractedDir);
                using var archive = ZipFile.OpenRead(zipPath);
                if (archive.Entries.Count > needed.Count + 1024)
                {
                    error = "عدد مداخل الحزمة الجزئية أكبر بكثير من ملفاتها اللازمة.";
                    return false;
                }
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string name = entry.FullName;
                    if (name.EndsWith("/", StringComparison.Ordinal))
                    {
                        // مدخل مجلد: يُقبل فقط إن كان مساره آمنًا، ولا يُكتب شيء
                        string dirPath = name.TrimEnd('/');
                        if (dirPath.Length > 0 && !IsSafeRelativePath(dirPath))
                        {
                            error = "مسار مجلد غير آمن داخل الحزمة الجزئية: " + name;
                            return false;
                        }
                        continue;
                    }
                    if (!IsSafeRelativePath(name))
                    {
                        error = "مسار غير آمن داخل الحزمة الجزئية (zip-slip): " + name;
                        return false;
                    }
                    if (!neededByPath.TryGetValue(name, out ManifestFile? file))
                    {
                        error = "الحزمة الجزئية تحتوي ملفًا غير مطلوب في هذا التحديث: " + name;
                        return false;
                    }
                    if (!extracted.Add(name))
                    {
                        error = "ملف مكرر داخل الحزمة الجزئية: " + name;
                        return false;
                    }
                    if (entry.Length != file.Size)
                    {
                        error = $"حجم الملف {name} داخل الحزمة الجزئية لا يطابق البيان.";
                        return false;
                    }
                    string destination = ToLocalPath(extractedDir, name);
                    if (!UpdateService.IsPathUnderDirectory(destination, extractedDir))
                    {
                        error = "مسار استخراج خارج المجلد المرحلي: " + name;
                        return false;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    entry.ExtractToFile(destination, overwrite: false);
                }
            }
            catch (Exception ex)
            {
                error = "تعذر استخراج الحزمة الجزئية: " + ex.Message;
                return false;
            }

            if (extracted.Count != needed.Count)
            {
                string missing = string.Join("، ",
                    needed.Where(f => !extracted.Contains(f.Path))
                          .Select(f => f.Path).Take(5));
                error = "الحزمة الجزئية ناقصة ملفات لازمة: " + missing;
                return false;
            }
            return VerifyExtractedFiles(extractedDir, needed, out error);
        }

        /// <summary>بصمة وحجم كل ملف مستخرَج يطابقان البيان قبل أي استبدال.</summary>
        internal static bool VerifyExtractedFiles(
            string extractedDir, IReadOnlyList<ManifestFile> needed,
            out string error)
        {
            error = string.Empty;
            foreach (ManifestFile file in needed)
            {
                string path = ToLocalPath(extractedDir, file.Path);
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    error = "ملف لازم غير موجود بعد الاستخراج: " + file.Path;
                    return false;
                }
                if (info.Length != file.Size
                    || !UpdateService.VerifySha256(path, file.Sha256))
                {
                    error = "بصمة الملف المستخرَج لا تطابق البيان: " + file.Path;
                    return false;
                }
            }
            return true;
        }

        // ---------- التطبيق مع نسخة أمان ورجوع ----------

        /// <summary>
        /// استبدال الملفات اللازمة في مجلد التثبيت: تحقق المستخرَج
        /// أولًا، ثم لكل ملف نقل الحالي إلى نسخة الأمان (إعادة
        /// تسمية تعمل حتى والملف محمَّل في عملية التطبيق نفسها)
        /// ونسخ الجديد والتحقق من بصمته في مكانه. أي فشل في
        /// المنتصف يرجع بكل ما مُسّ لأصله بترتيب عكسي.
        /// نسخة الأمان تبقى بعد النجاح لمسؤولية المستدعي حذفها
        /// بعد التأكد أن النسخة الجديدة بدأت.
        /// </summary>
        internal static bool ApplyDeltaFiles(
            string extractedDir, string installDir, string backupDir,
            IReadOnlyList<ManifestFile> needed, out string error)
        {
            error = string.Empty;
            if (!VerifyExtractedFiles(extractedDir, needed, out error))
                return false;

            var touched = new List<(ManifestFile File, bool ExistedBefore)>();
            try
            {
                foreach (ManifestFile file in needed)
                {
                    string destination = ToLocalPath(installDir, file.Path);
                    if (!UpdateService.IsPathUnderDirectory(destination, installDir))
                        throw new InvalidOperationException(
                            "مسار استبدال خارج مجلد التثبيت: " + file.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

                    bool existed = File.Exists(destination);
                    // يُسجَّل قبل النقل: إن فشل النقل نفسه فالرجوع
                    // يحاول إعادة ما قد يكون انتقل فعلًا.
                    touched.Add((file, existed));
                    if (existed)
                    {
                        string backupPath = ToLocalPath(backupDir, file.Path);
                        Directory.CreateDirectory(
                            Path.GetDirectoryName(backupPath)!);
                        File.Move(destination, backupPath);
                    }
                    File.Copy(ToLocalPath(extractedDir, file.Path), destination);
                    if (new FileInfo(destination).Length != file.Size
                        || !UpdateService.VerifySha256(destination, file.Sha256))
                        throw new InvalidOperationException(
                            "بصمة الملف بعد وضعه في مجلد التثبيت لا تطابق البيان: "
                            + file.Path);
                }
                return true;
            }
            catch (Exception ex)
            {
                var rollbackErrors = new List<string>();
                for (int i = touched.Count - 1; i >= 0; i--)
                {
                    (ManifestFile file, bool existed) = touched[i];
                    string destination = ToLocalPath(installDir, file.Path);
                    string backupPath = ToLocalPath(backupDir, file.Path);
                    try
                    {
                        if (File.Exists(destination)) File.Delete(destination);
                        if (existed && File.Exists(backupPath))
                        {
                            Directory.CreateDirectory(
                                Path.GetDirectoryName(destination)!);
                            File.Move(backupPath, destination);
                        }
                        else if (existed && !File.Exists(destination))
                        {
                            rollbackErrors.Add(file.Path);
                        }
                    }
                    catch { rollbackErrors.Add(file.Path); }
                }
                error = "فشل تطبيق التحديث الجزئي: " + ex.Message
                    + (rollbackErrors.Count == 0
                        ? " أُعيدت كل الملفات المستبدَلة إلى أصلها."
                        : " وتعذّرت إعادة هذه الملفات من نسخة الأمان: "
                          + string.Join("، ", rollbackErrors)
                          + " (نسخة الأمان محفوظة في: " + backupDir + ").");
                return false;
            }
        }

        // ---------- علامة فشل جزئي سابق ----------

        internal static string DeltaFailureMarkerPath(string stagingRoot, string tag)
        {
            string safe = Regex.Replace(
                NormalizeDisplayVersion(tag), "[^0-9A-Za-z.]", "");
            return Path.Combine(stagingRoot, "delta-failed-" + safe + ".marker");
        }

        internal static bool HasDeltaFailureMarker(string stagingRoot, string tag)
        {
            try { return File.Exists(DeltaFailureMarkerPath(stagingRoot, tag)); }
            catch { return false; }
        }

        internal static void WriteDeltaFailureMarker(
            string stagingRoot, string tag, string reason)
        {
            try
            {
                Directory.CreateDirectory(stagingRoot);
                File.WriteAllText(DeltaFailureMarkerPath(stagingRoot, tag),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + reason);
            }
            catch { /* العلامة تحسين مسار، لا شرط سلامة */ }
        }

        // ---------- عملية التطبيق المنفصلة ----------

        internal static ProcessStartInfo BuildDeltaApplierStartInfo(
            string stagingDir, string manifestSha256, int mainProcessId,
            int delaySeconds = UpdateService.InstallerStartDelaySeconds,
            string? launcherExePath = null)
        {
            if (delaySeconds < 0) delaySeconds = 0;
            string exe = launcherExePath
                ?? Environment.ProcessPath
                ?? Process.GetCurrentProcess().MainModule?.FileName
                ?? throw new InvalidOperationException(
                    "تعذر تحديد مسار البرنامج الحالي لإطلاق عملية تطبيق التحديث الجزئي.");
            return new ProcessStartInfo
            {
                FileName = exe,
                Arguments =
                    $"{ApplyArgument} \"{stagingDir}\" " +
                    $"{manifestSha256.Trim().ToLowerInvariant()} " +
                    $"{mainProcessId} {delaySeconds}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }

        /// <summary>
        /// وضع --apply-delta-update: انتظار إغلاق النسخة الحالية،
        /// إعادة تحقق البيان ببصمته الممررة والمستخرَج ببصماته،
        /// التطبيق مع نسخة أمان، إعادة تشغيل البرنامج (الجديد عند
        /// النجاح والقديم بعد الرجوع عند الفشل). لا يفتح قاعدة ولا
        /// إعدادات؛ يعمل قبل قفل النسخة الواحدة كعملية المثبّت.
        /// </summary>
        public static void RunDeltaApplier(string[] args)
        {
            // args[0] البرنامج؛ [1] الوضع؛ [2] المجلد المرحلي؛
            // [3] بصمة البيان؛ [4] رقم عملية النسخة الحالية؛ [5] المهلة
            string stagingDir = args.Length > 2 ? args[2] : string.Empty;
            string manifestSha = args.Length > 3 ? args[3] : string.Empty;
            int mainPid = args.Length > 4
                && int.TryParse(args[4], out int pid) ? pid : 0;
            int delaySeconds = args.Length > 5
                && int.TryParse(args[5], out int parsed)
                ? Math.Clamp(parsed, 0, 120)
                : UpdateService.InstallerStartDelaySeconds;
            string installDir = AppDomain.CurrentDomain.BaseDirectory;
            string versionTag = string.Empty;

            try
            {
                if (!UpdateService.IsPathUnderDirectory(
                        stagingDir, UpdateService.UpdateStagingRoot))
                    throw new InvalidOperationException(
                        "مجلد التحديث الجزئي المرحلي خارج مكانه المحمي، فلن يُطبَّق شيء.");
                if (!Sha256Pattern.IsMatch(manifestSha.Trim()))
                    throw new InvalidOperationException(
                        "بصمة بيان التحديث الجزئي الممررة للتطبيق غير صالحة.");

                if (delaySeconds > 0)
                    Thread.Sleep(TimeSpan.FromSeconds(delaySeconds));
                WaitForProcessExit(mainPid, TimeSpan.FromSeconds(120));
                if (!WaitForNoOtherAppInstance(TimeSpan.FromSeconds(30)))
                {
                    ShowMessage(
                        "لم يُطبَّق التحديث الجزئي لأن نسخة أخرى من البرنامج ما زالت تعمل. " +
                        "أغلق البرنامج ثم اطلب التحديث من داخله مرة أخرى.",
                        "التحديث الجزئي", MessageBoxImage.Warning);
                    TryDeleteDirectory(stagingDir);
                    return;
                }

                string manifestPath = Path.Combine(stagingDir, ManifestAssetName);
                if (!File.Exists(manifestPath)
                    || !UpdateService.VerifySha256(manifestPath, manifestSha))
                    throw new InvalidOperationException(
                        "بيان التحديث الجزئي في المجلد المرحلي مفقود أو بصمته لا تطابق " +
                        "ما تُحقق منه عند التنزيل، فلن يُطبَّق شيء.");

                string manifestJson = File.ReadAllText(manifestPath);
                using (JsonDocument doc = JsonDocument.Parse(manifestJson))
                    versionTag = doc.RootElement
                        .GetProperty("version").GetString() ?? string.Empty;
                if (!TryParseManifest(manifestJson, versionTag,
                        out UpdateManifest? manifest, out string parseError)
                    || manifest == null)
                    throw new InvalidOperationException(parseError);

                // عند تفعيل التوقيع: إعادة فحص بيان الإصدار
                // الموقّع المرحلي لحظة التطبيق، وبصمة بيان
                // الجزئي يجب أن تكون فيه (مرحلة أ)
                if (!UpdateSignature.VerifyStagedDescriptor(
                        stagingDir, versionTag, ManifestAssetName,
                        manifestSha, out string descriptorError))
                    throw new InvalidOperationException(descriptorError);

                // إعادة حساب اللازم لحظة التطبيق: ما تغيّر محليًا
                // بين التنزيل الآن يظهر هنا ولا يُستبدل أعمى.
                List<ManifestFile> needed = SelectNeededFiles(
                    manifest, CreateInstallDirProbe(installDir));
                if (Decide(manifest, needed, out string decideReason)
                    == DeltaDecision.FallbackToFull)
                    throw new InvalidOperationException(decideReason);

                string extractedDir = Path.Combine(stagingDir, "extracted");
                string backupDir = Path.Combine(stagingDir, "backup");
                if (needed.Count > 0
                    && !ApplyDeltaFiles(extractedDir, installDir, backupDir,
                        needed, out string applyError))
                    throw new InvalidOperationException(applyError);

                Log($"Delta update applied: {versionTag}, {needed.Count} files.");
                Process? relaunched = RelaunchApp(installDir);
                if (relaunched != null
                    && relaunched.WaitForExit(8000)
                    && relaunched.ExitCode != 0)
                {
                    // بدأت ثم ماتت فورًا: لا رجوع تلقائي أعمى (قد
                    // يكون السبب قاعدة/إعدادات لا الملفات)، لكن
                    // نسخة الأمان تبقى ويُقال مكانها صراحة.
                    WriteDeltaFailureMarker(UpdateService.UpdateStagingRoot,
                        versionTag, "النسخة الجديدة أُغلقت فور بدئها بعد التحديث الجزئي.");
                    ShowMessage(
                        $"طُبّق التحديث الجزئي إلى {versionTag} لكن البرنامج أُغلق فور بدئه. " +
                        "نسخة أمان من الملفات المستبدَلة محفوظة في:\n" + backupDir +
                        "\nالأضمن تثبيت الحزمة الكاملة من صفحة الإصدارات.",
                        "التحديث الجزئي", MessageBoxImage.Warning);
                    return;
                }
                TryDeleteDirectory(stagingDir);
            }
            catch (Exception ex)
            {
                Log("Delta update failed: " + ex.Message);
                if (versionTag.Length > 0)
                    WriteDeltaFailureMarker(UpdateService.UpdateStagingRoot,
                        versionTag, ex.Message);
                ShowMessage(
                    "لم يكتمل التحديث الجزئي:\n" + ex.Message +
                    "\n\nسيُعاد تشغيل نسختك الحالية كما هي، وعند طلب التحديث " +
                    "مرة أخرى سيُنزَّل التحديث الكامل مباشرة.",
                    "التحديث الجزئي", MessageBoxImage.Warning);
                try { RelaunchApp(installDir); } catch { }
                TryDeleteDirectory(stagingDir);
            }
        }

        private static void WaitForProcessExit(int pid, TimeSpan timeout)
        {
            if (pid <= 0 || pid == Environment.ProcessId) return;
            try
            {
                using Process process = Process.GetProcessById(pid);
                process.WaitForExit((int)timeout.TotalMilliseconds);
            }
            catch (ArgumentException) { /* خرجت أصلًا */ }
        }

        private static bool WaitForNoOtherAppInstance(TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                bool others = Process.GetProcessesByName("TRIPLE.A")
                    .Any(p => p.Id != Environment.ProcessId);
                if (!others) return true;
                if (DateTime.UtcNow >= deadline) return false;
                Thread.Sleep(500);
            }
        }

        private static Process? RelaunchApp(string installDir)
        {
            return Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(installDir, "TRIPLE.A.exe"),
                WorkingDirectory = installDir,
                UseShellExecute = true,
            });
        }

        private static void TryDeleteDirectory(string dir)
        {
            try
            {
                if (UpdateService.IsPathUnderDirectory(
                        dir, UpdateService.UpdateStagingRoot)
                    && Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch { /* ملفات أمان مقفولة بعملية التطبيق نفسها؛ تُنظَّف لاحقًا */ }
        }

        private static void ShowMessage(
            string message, string title, MessageBoxImage icon)
            => UpdateService.ShowMessage(message, title, icon);

        private static void Log(string message)
            => RotatingLogService.WriteInfo("Update", message);
    }
}
