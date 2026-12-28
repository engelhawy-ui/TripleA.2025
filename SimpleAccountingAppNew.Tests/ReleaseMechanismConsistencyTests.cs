using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اتساق آلية التثبيت والإصدار (2026-12-26): آلية واحدة
    /// معتمدة — release.ps1 يبني المثبّت المخصص WPF في
    /// Installer/ + حزمة جزئية وبصمات على TripleA-Releases،
    /// والتحديث GitHub API. Inno Setup (Setup.iss) وVelopack
    /// وسكربتا upload-release* مهجورة/معطَّلة لا تُبنى بها.
    /// رقم الإصدار مصدره الواحد &lt;Version&gt; في csproj
    /// الرئيسي، وصيغة العرض غير مبطّنة vX.Y.Z في كل مكان
    /// مشتق (version.json والمثبّت ووسم/أصول release.ps1).
    /// </summary>
    public class ReleaseMechanismConsistencyTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(
                       Path.Combine(dir.FullName, "release.ps1")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private static string Read(string root, params string[] parts)
            => File.ReadAllText(Path.Combine(
                root, Path.Combine(parts)));

        private static string SourceVersion(string root)
        {
            string csproj = Read(root, "SimpleAccountingAppNew.csproj");
            var m = Regex.Match(csproj,
                @"<Version>(\d+\.\d+\.\d+)</Version>");
            Assert.True(m.Success, "لا <Version> رقمي في csproj الرئيسي");
            return m.Groups[1].Value;
        }

        [Fact]
        public void Version_EveryDerivedPlaceMatchesCsprojSource()
        {
            string root = RepoRoot();
            string version = SourceVersion(root);
            string display = "v" + version;

            using var json = JsonDocument.Parse(
                Read(root, "version.json"));
            Assert.Equal(display,
                json.RootElement.GetProperty("Version").GetString());

            string installerCsproj = Read(
                root, "Installer", "TRIPLE.A-Setup.csproj");
            Assert.Contains($"<Version>{version}</Version>",
                installerCsproj);
            Assert.Contains(
                $"<AssemblyName>TRIPLE.A-Setup-{display}</AssemblyName>",
                installerCsproj);
            Assert.Contains(
                $"<ProductName>TRIPLE.A {display} Setup</ProductName>",
                installerCsproj);

            string installerProgram = Read(
                root, "Installer", "Program.cs");
            Assert.Contains(
                $"VersionDisplay = \"{display}\"", installerProgram);
        }

        [Fact]
        public void ReleaseScript_SolePath_UnpaddedDisplay_LegacyTagFallback()
        {
            string root = RepoRoot();
            string release = Read(root, "release.ps1");

            // عرض غير مبطّن موحد، والمبطّن احتياطي لوسم سابق فقط
            Assert.Contains(
                "$DisplayVersion = \"v$NumericVersion\"", release);
            Assert.Contains("$PreviousPaddedTag", release);
            Assert.DoesNotContain("$PaddedVersion", release);
            Assert.Contains("publish_v$NumericVersion", release);
            Assert.Contains("triplea.$DisplayVersion.exe", release);
            Assert.Contains(
                "triplea.$DisplayVersion.delta.zip", release);
            Assert.Contains("TripleA-Releases", release);

            // المثبّت المخصص WPF وحده: لا Inno ولا Velopack
            Assert.Contains(
                "Installer\\TRIPLE.A-Setup.csproj", release);
            Assert.DoesNotContain("ISCC", release);
            Assert.DoesNotContain("Setup.iss", release);
            Assert.DoesNotContain("vpk", release);

            // تعليق global.json صادق: حد أدنى + rollForward،
            // لا ادعاء غياب ولا تثبيت نسخة SDK بعينها
            Assert.Contains("rollForward=latestFeature", release);
            Assert.DoesNotContain("لا global.json يثبّت", release);
            string globalJson = Read(root, "global.json");
            Assert.Contains("\"rollForward\": \"latestFeature\"",
                globalJson);
        }

        [Fact]
        public void DeprecatedMechanisms_AreMarkedOrDisabled_NotUsable()
        {
            string root = RepoRoot();

            string setup = Read(root, "Setup.iss");
            Assert.Contains("مهجور/مؤرشف", setup);
            Assert.Contains("DEPRECATED/ARCHIVED", setup);

            foreach (string script in new[]
                     { "upload-release.ps1", "upload-release-gh.ps1" })
            {
                string text = Read(root, script);
                Assert.Contains("معطَّل", text);
                Assert.Contains("exit 1", text);
                Assert.DoesNotContain("gh release create", text);
            }

            Assert.Contains("مهجور/مؤرشف",
                Read(root, "README_MIGRATION.md"));
            Assert.Contains("DEPRECATED/ARCHIVED",
                Read(root, "INSTALL_README.txt"));

            // لا حزمة Velopack ولا وصف Inno كآلية حالية
            string csproj = Read(root, "SimpleAccountingAppNew.csproj");
            Assert.DoesNotContain(
                "PackageReference Include=\"Velopack\"", csproj);
            Assert.DoesNotContain("مثبّت Inno Setup (انظر", csproj);

            string agents = Read(root, "AGENTS.md");
            Assert.DoesNotContain("- **التثبيت:** Inno Setup", agents);
            Assert.Contains("المثبّت المخصص WPF", agents);
        }
    }
}
