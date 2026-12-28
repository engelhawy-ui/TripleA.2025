using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.00 التحديث الجزئي: بيان ببصمات كل الملفات + حزمة
    /// ملفات متغيرة عن الإصدار السابق. تُختبر هنا المقارنة
    /// والاختيار وقرار الرجوع للكاملة وأمان الاستخراج والتطبيق
    /// مع الرجوع — بلا شبكة ولا واجهة.
    /// </summary>
    public class DeltaUpdate21800Tests : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(), "triplea-delta-tests-" + Guid.NewGuid().ToString("N"));

        public DeltaUpdate21800Tests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        private string Dir(string name)
        {
            string path = Path.Combine(_root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        private static string Sha(string content)
            => Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

        private static DeltaUpdate.ManifestFile FileEntry(
            string path, string content) => new()
            {
                Path = path,
                Sha256 = Sha(content),
                Size = Encoding.UTF8.GetByteCount(content),
            };

        private static DeltaUpdate.UpdateManifest Manifest(
            List<DeltaUpdate.ManifestFile> files, List<string> deltaFiles,
            string version = "v02.18.00") => new()
            {
                Version = version,
                BaseVersion = "v02.17.00",
                DeltaAsset = DeltaUpdate.DeltaAssetNameFor(version),
                DeltaFiles = deltaFiles,
                Files = files,
            };

        private static string ToJson(DeltaUpdate.UpdateManifest manifest)
            => JsonSerializer.Serialize(manifest);

        private static List<DeltaUpdate.ManifestFile> BaseFiles() => new()
        {
            FileEntry("TRIPLE.A.exe", "exe-new"),
            FileEntry("TRIPLE.A.dll", "dll-new-content"),
            FileEntry("version.json", "{\"Version\":\"v02.18.00\"}"),
            FileEntry("ar/Some.resources.dll", "resources"),
        };

        // ---------- قراءة البيان والتحقق منه ----------

        [Fact]
        public void Manifest_Valid_Parses()
        {
            var manifest = Manifest(BaseFiles(),
                new() { "TRIPLE.A.dll", "version.json" });
            Assert.True(DeltaUpdate.TryParseManifest(
                ToJson(manifest), "v02.18.00",
                out DeltaUpdate.UpdateManifest? parsed, out string error), error);
            Assert.Equal(4, parsed!.Files.Count);
            Assert.Equal("triplea.v02.18.00.delta.zip", parsed.DeltaAsset);
        }

        [Fact]
        public void Manifest_WrongVersion_Rejected()
        {
            var manifest = Manifest(BaseFiles(), new(), "v02.17.00");
            Assert.False(DeltaUpdate.TryParseManifest(
                ToJson(manifest), "v02.18.00", out _, out string error));
            Assert.Contains("نسخة أخرى", error);
        }

        [Theory]
        [InlineData("../evil.dll")]
        [InlineData("ar/../../evil.dll")]
        [InlineData("/absolute.dll")]
        [InlineData("C:/evil.dll")]
        [InlineData("ar\\evil.dll")]
        [InlineData("CON.dll")]
        [InlineData("trailing./x.dll")]
        public void Manifest_UnsafePath_Rejected(string badPath)
        {
            var files = BaseFiles();
            files.Add(FileEntry(badPath, "x"));
            var manifest = Manifest(files, new());
            Assert.False(DeltaUpdate.TryParseManifest(
                ToJson(manifest), "v02.18.00", out _, out _));
            Assert.False(DeltaUpdate.IsSafeRelativePath(badPath));
        }

        [Fact]
        public void Manifest_DuplicatePathBadHashAndDeltaOutsideFiles_Rejected()
        {
            var dup = BaseFiles();
            dup.Add(FileEntry("triple.a.DLL", "other"));
            Assert.False(DeltaUpdate.TryParseManifest(
                ToJson(Manifest(dup, new())), "v02.18.00", out _, out _));

            var badHash = BaseFiles();
            badHash[1].Sha256 = "not-a-hash";
            Assert.False(DeltaUpdate.TryParseManifest(
                ToJson(Manifest(badHash, new())), "v02.18.00", out _, out _));

            Assert.False(DeltaUpdate.TryParseManifest(
                ToJson(Manifest(BaseFiles(), new() { "NotInManifest.dll" })),
                "v02.18.00", out _, out string error));
            Assert.Contains("ليس من ملفات البيان", error);
        }

        [Fact]
        public void Manifest_MissingAppExe_Rejected()
        {
            var files = BaseFiles().Where(f => f.Path != "TRIPLE.A.exe").ToList();
            Assert.False(DeltaUpdate.TryParseManifest(
                ToJson(Manifest(files, new())), "v02.18.00", out _, out _));
        }

        // ---------- اختيار المختلف وقرار المسار ----------

        [Fact]
        public void SelectNeeded_PicksMissingAndChangedOnly()
        {
            var manifest = Manifest(BaseFiles(), new());
            var local = new Dictionary<string, DeltaUpdate.LocalFileState>
            {
                // مطابق تمامًا
                ["TRIPLE.A.exe"] = new(true, 7, Sha("exe-new")),
                // نفس الحجم، بصمة مختلفة
                ["TRIPLE.A.dll"] = new(true, 15, Sha("dll-old-content")),
                // ناقص
                ["version.json"] = new(false, 0, null),
                // حجم مختلف
                ["ar/Some.resources.dll"] = new(true, 3, null),
            };
            var needed = DeltaUpdate.SelectNeededFiles(
                manifest, f => local[f.Path]);
            Assert.Equal(
                new[] { "TRIPLE.A.dll", "version.json", "ar/Some.resources.dll" },
                needed.Select(f => f.Path).ToArray());
        }

        [Fact]
        public void Decide_AllNeededInDelta_UsesDelta()
        {
            var manifest = Manifest(BaseFiles(),
                new() { "TRIPLE.A.dll", "version.json" });
            var needed = manifest.Files
                .Where(f => f.Path is "TRIPLE.A.dll" or "version.json").ToList();
            Assert.Equal(DeltaUpdate.DeltaDecision.UseDelta,
                DeltaUpdate.Decide(manifest, needed, out _));
        }

        [Fact]
        public void Decide_NeededOutsideDelta_FallsBackToFullWithArabicReason()
        {
            // تخطّي إصدار وسيط: ملف تغيّر قبل السابق فليس في الحزمة
            var manifest = Manifest(BaseFiles(), new() { "version.json" });
            var needed = manifest.Files
                .Where(f => f.Path is "TRIPLE.A.dll" or "version.json").ToList();
            Assert.Equal(DeltaUpdate.DeltaDecision.FallbackToFull,
                DeltaUpdate.Decide(manifest, needed, out string reason));
            Assert.Contains("الحزمة الجزئية لا تحتوي", reason);
        }

        [Fact]
        public void Decide_NothingNeeded_AlreadyCurrent()
        {
            var manifest = Manifest(BaseFiles(), new());
            Assert.Equal(DeltaUpdate.DeltaDecision.AlreadyCurrent,
                DeltaUpdate.Decide(manifest,
                    new List<DeltaUpdate.ManifestFile>(), out _));
        }

        [Fact]
        public void FindDeltaAssets_MissingManifest_FallsBackWithReason()
        {
            var release = new GitHubRelease
            {
                TagName = "v02.18.00",
                Assets = new[]
                {
                    new GitHubAsset { Name = "triplea.v02.18.00.exe", Size = 1 },
                    new GitHubAsset { Name = "triplea.v02.18.00.exe.sha256", Size = 1 },
                },
            };
            Assert.False(DeltaUpdate.TryFindDeltaAssets(release,
                out _, out _, out _, out _, out string reason));
            Assert.Contains("manifest.json", reason);
        }

        [Fact]
        public void FindDeltaAssets_AllFourPresent_Found()
        {
            var release = new GitHubRelease
            {
                TagName = "v02.18.00",
                Assets = new[]
                {
                    new GitHubAsset { Name = "triplea.v02.18.00.exe" },
                    new GitHubAsset { Name = "manifest.json" },
                    new GitHubAsset { Name = "manifest.json.sha256" },
                    new GitHubAsset { Name = "triplea.v02.18.00.delta.zip" },
                    new GitHubAsset { Name = "triplea.v02.18.00.delta.zip.sha256" },
                },
            };
            Assert.True(DeltaUpdate.TryFindDeltaAssets(release,
                out GitHubAsset? manifest, out _, out GitHubAsset? delta,
                out _, out string reason), reason);
            Assert.Equal("manifest.json", manifest!.Name);
            Assert.Equal("triplea.v02.18.00.delta.zip", delta!.Name);
        }

        // ---------- استخراج آمن ----------

        private string MakeZip(string name, params (string Entry, string Content)[] entries)
        {
            string zipPath = Path.Combine(_root, name);
            using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            foreach ((string entryName, string content) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(entryName);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
            return zipPath;
        }

        [Fact]
        public void Extract_ValidDelta_VerifiesHashes()
        {
            var needed = BaseFiles()
                .Where(f => f.Path is "TRIPLE.A.dll" or "version.json").ToList();
            string zip = MakeZip("delta.zip",
                ("TRIPLE.A.dll", "dll-new-content"),
                ("version.json", "{\"Version\":\"v02.18.00\"}"));
            string extracted = Dir("extracted");
            Assert.True(DeltaUpdate.TryExtractNeededFiles(
                zip, extracted, needed, out string error), error);
            Assert.Equal("dll-new-content",
                File.ReadAllText(Path.Combine(extracted, "TRIPLE.A.dll")));
        }

        [Fact]
        public void Extract_ZipSlipEntry_RejectedAndNothingEscapes()
        {
            var needed = BaseFiles()
                .Where(f => f.Path == "TRIPLE.A.dll").ToList();
            string zip = MakeZip("evil.zip",
                ("TRIPLE.A.dll", "dll-new-content"),
                ("../evil.dll", "pwned"));
            string extracted = Dir("extracted-evil");
            Assert.False(DeltaUpdate.TryExtractNeededFiles(
                zip, extracted, needed, out string error));
            Assert.Contains("zip-slip", error);
            Assert.False(File.Exists(Path.Combine(_root, "evil.dll")));
        }

        [Fact]
        public void Extract_HashMismatch_Rejected()
        {
            // نفس الحجم، محتوى مختلف: البصمة وحدها تكشفه
            var needed = BaseFiles()
                .Where(f => f.Path == "TRIPLE.A.dll").ToList();
            string zip = MakeZip("badhash.zip",
                ("TRIPLE.A.dll", "dll-XXX-content"));
            Assert.False(DeltaUpdate.TryExtractNeededFiles(
                zip, Dir("extracted-bad"), needed, out string error));
            Assert.Contains("بصمة", error);
        }

        [Fact]
        public void Extract_MissingNeededFile_Rejected()
        {
            var needed = BaseFiles()
                .Where(f => f.Path is "TRIPLE.A.dll" or "version.json").ToList();
            string zip = MakeZip("partial.zip",
                ("TRIPLE.A.dll", "dll-new-content"));
            Assert.False(DeltaUpdate.TryExtractNeededFiles(
                zip, Dir("extracted-partial"), needed, out string error));
            Assert.Contains("ناقصة", error);
        }

        // ---------- التطبيق والرجوع ----------

        private (string Install, string Extracted, string Backup) SetupApply(
            params (string Path, string Old, string New)[] files)
        {
            string install = Dir("install-" + Guid.NewGuid().ToString("N"));
            string extracted = Dir("extracted-" + Guid.NewGuid().ToString("N"));
            string backup = Path.Combine(_root,
                "backup-" + Guid.NewGuid().ToString("N"));
            foreach ((string path, string oldContent, string newContent) in files)
            {
                string installPath = DeltaUpdate.ToLocalPath(install, path);
                Directory.CreateDirectory(Path.GetDirectoryName(installPath)!);
                if (oldContent.Length > 0)
                    File.WriteAllText(installPath, oldContent);
                string extractedPath = DeltaUpdate.ToLocalPath(extracted, path);
                Directory.CreateDirectory(Path.GetDirectoryName(extractedPath)!);
                File.WriteAllText(extractedPath, newContent);
            }
            return (install, extracted, backup);
        }

        [Fact]
        public void Apply_ReplacesFilesAndKeepsBackup()
        {
            var (install, extracted, backup) = SetupApply(
                ("TRIPLE.A.dll", "dll-old", "dll-new-content"),
                ("ar/Some.resources.dll", "", "resources"));
            var needed = new List<DeltaUpdate.ManifestFile>
            {
                FileEntry("TRIPLE.A.dll", "dll-new-content"),
                FileEntry("ar/Some.resources.dll", "resources"),
            };
            Assert.True(DeltaUpdate.ApplyDeltaFiles(
                extracted, install, backup, needed, out string error), error);
            Assert.Equal("dll-new-content",
                File.ReadAllText(Path.Combine(install, "TRIPLE.A.dll")));
            Assert.Equal("dll-old",
                File.ReadAllText(Path.Combine(backup, "TRIPLE.A.dll")));
            Assert.Equal("resources", File.ReadAllText(
                DeltaUpdate.ToLocalPath(install, "ar/Some.resources.dll")));
        }

        [Fact]
        public void Apply_FailureMidway_RollsBackReplacedFiles()
        {
            var (install, extracted, backup) = SetupApply(
                ("TRIPLE.A.dll", "dll-old", "dll-new-content"),
                ("version.json", "old-version", "{\"Version\":\"v02.18.00\"}"));
            // عائق في المنتصف: وجهة الملف الثاني مجلد قائم، فيفشل
            // النسخ بعد استبدال الأول فعلًا — الرجوع يجب أن يعيده.
            string blocked = Path.Combine(install, "version.json");
            File.Delete(blocked);
            Directory.CreateDirectory(blocked);

            var needed = new List<DeltaUpdate.ManifestFile>
            {
                FileEntry("TRIPLE.A.dll", "dll-new-content"),
                FileEntry("version.json", "{\"Version\":\"v02.18.00\"}"),
            };
            Assert.False(DeltaUpdate.ApplyDeltaFiles(
                extracted, install, backup, needed, out string error));
            Assert.Contains("أُعيدت كل الملفات", error);
            Assert.Equal("dll-old",
                File.ReadAllText(Path.Combine(install, "TRIPLE.A.dll")));
        }

        [Fact]
        public void Apply_ExtractedHashMismatch_TouchesNothing()
        {
            var (install, extracted, backup) = SetupApply(
                ("TRIPLE.A.dll", "dll-old", "dll-XXX-content"));
            var needed = new List<DeltaUpdate.ManifestFile>
            {
                FileEntry("TRIPLE.A.dll", "dll-new-content"),
            };
            Assert.False(DeltaUpdate.ApplyDeltaFiles(
                extracted, install, backup, needed, out _));
            Assert.Equal("dll-old",
                File.ReadAllText(Path.Combine(install, "TRIPLE.A.dll")));
        }

        // ---------- علامات وبقايا وأمر التطبيق ----------

        [Fact]
        public void FailureMarker_RoundTripsPerVersion()
        {
            string root = Dir("staging-root");
            Assert.False(DeltaUpdate.HasDeltaFailureMarker(root, "v02.18.00"));
            DeltaUpdate.WriteDeltaFailureMarker(root, "v02.18.00", "سبب");
            Assert.True(DeltaUpdate.HasDeltaFailureMarker(root, "v02.18.00"));
            Assert.False(DeltaUpdate.HasDeltaFailureMarker(root, "v02.19.00"));
        }

        [Fact]
        public void ApplierStartInfo_CarriesStagingHashAndPid()
        {
            var info = DeltaUpdate.BuildDeltaApplierStartInfo(
                @"C:\Users\x\AppData\Local\TripleA_UserData\Updates\abc",
                new string('a', 64), 4242, delaySeconds: 8,
                launcherExePath: @"C:\App\TRIPLE.A.exe");
            Assert.Contains(DeltaUpdate.ApplyArgument, info.Arguments);
            Assert.Contains(new string('a', 64), info.Arguments);
            Assert.Contains("4242", info.Arguments);
        }

        [Theory]
        [InlineData("TRIPLE.A.dll.old-1a2b3c4d", true)]
        [InlineData("TRIPLE.A.dll.old-XYZ", false)]
        [InlineData("TRIPLE.A.dll", false)]
        [InlineData("notes.old-1a2b3c4d.txt", false)]
        public void StaleOldFileName_OnlyInstallerLeftovers(
            string name, bool expected)
            => Assert.Equal(expected, UpdateService.IsStaleOldFileName(name));

        [Fact]
        public void NormalizeDisplayVersion_UnifiedUnpadded()
        {
            // الصيغة الموحدة v3.1.5 في كل مكان؛ المبطّنة القديمة
            // بديل قراءة تاريخي فقط لا تُنتج
            Assert.Equal("v3.1.5",
                DeltaUpdate.NormalizeDisplayVersion("v3.1.5"));
            Assert.Equal("v3.1.5",
                DeltaUpdate.NormalizeDisplayVersion("03.01.05"));
            Assert.Equal("v2.18.0",
                DeltaUpdate.NormalizeDisplayVersion("v02.18.00"));
            Assert.Equal("v02.18.61",
                DeltaUpdate.LegacyPaddedDisplayVersion("v2.18.61"));
            Assert.Equal(
                new[]
                {
                    "triplea.v3.1.5.delta.zip",
                    "triplea.v03.01.05.delta.zip",
                },
                DeltaUpdate.DeltaAssetNameCandidates("v3.1.5"));
        }

        [Fact]
        public void Manifest_UnifiedDeltaName_Parses_LegacyPaddedStillAccepted()
        {
            var unified = Manifest(BaseFiles(), new(), "v3.1.5");
            Assert.Equal("triplea.v3.1.5.delta.zip", unified.DeltaAsset);
            Assert.True(DeltaUpdate.TryParseManifest(
                ToJson(unified), "v3.1.5", out _, out string error), error);

            // بيان إصدار قديم مبطّن الاسم يظل مقبولًا
            var legacy = Manifest(BaseFiles(), new(), "v02.18.61");
            Assert.True(DeltaUpdate.TryParseManifest(
                ToJson(legacy), "v02.18.61", out _, out error), error);

            // اسم لا يوافق أيًّا من الصيغتين مرفوض
            var wrong = Manifest(BaseFiles(), new(), "v3.1.5");
            wrong.DeltaAsset = "triplea.v3.1.6.delta.zip";
            Assert.False(DeltaUpdate.TryParseManifest(
                ToJson(wrong), "v3.1.5", out _, out _));
        }

        [Fact]
        public void FindDeltaAssets_UnifiedName_Found()
        {
            var release = new GitHubRelease
            {
                TagName = "v3.1.5",
                Assets = new[]
                {
                    new GitHubAsset { Name = "triplea.v3.1.5.exe" },
                    new GitHubAsset { Name = "manifest.json" },
                    new GitHubAsset { Name = "manifest.json.sha256" },
                    new GitHubAsset { Name = "triplea.v3.1.5.delta.zip" },
                    new GitHubAsset { Name = "triplea.v3.1.5.delta.zip.sha256" },
                },
            };
            Assert.True(DeltaUpdate.TryFindDeltaAssets(release,
                out _, out _, out GitHubAsset? delta, out GitHubAsset? deltaSha,
                out string reason), reason);
            Assert.Equal("triplea.v3.1.5.delta.zip", delta!.Name);
            Assert.Equal("triplea.v3.1.5.delta.zip.sha256", deltaSha!.Name);
        }
    }
}
