using System;
using System.IO;
using SimpleAccountingAppNew.Views.Shell;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// شعار المكتب من الإعدادات يظهر بجانب اسم المكتب في رأس
    /// القائمة الجانبية، ويختفي نظيفًا عند غيابه أو فساده.
    /// </summary>
    public class ShellCompanyLogoTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void TryLoadLogo_NoPath_ReturnsNull(string? path) =>
            Assert.Null(ShellSidebar.TryLoadLogo(path));

        [Fact]
        public void TryLoadLogo_MissingOrCorruptFile_ReturnsNull()
        {
            string missing = Path.Combine(
                Path.GetTempPath(),
                "triplea-logo-missing-" + Guid.NewGuid().ToString("N") + ".png");
            Assert.Null(ShellSidebar.TryLoadLogo(missing));

            string corrupt = Path.Combine(
                Path.GetTempPath(),
                "triplea-logo-corrupt-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                File.WriteAllText(corrupt, "not an image");
                Assert.Null(ShellSidebar.TryLoadLogo(corrupt));
            }
            finally
            {
                try { File.Delete(corrupt); } catch { }
            }
        }

        [Fact]
        public void Sidebar_ShowsLogoBesideName_AndRefreshes()
        {
            string root = FindRepoRoot();
            string xaml = File.ReadAllText(Path.Combine(
                    root, "Views", "Shell", "ShellSidebar.xaml"))
                .Replace("\r\n", "\n");
            string code = File.ReadAllText(Path.Combine(
                root, "Views", "Shell", "ShellSidebar.xaml.cs"));

            Assert.Contains("CompanyLogoImage", xaml);
            Assert.Contains("ShellCompanyLogo", xaml);
            // مخفي افتراضيًا: لا فراغ عند غياب الشعار
            Assert.Contains(
                "x:Name=\"CompanyLogoBorder\"\n                            Visibility=\"Collapsed\"",
                xaml);
            Assert.Contains("CompanyInfoService.HasLogo", code);
            Assert.Contains("RefreshCompanyLogo()", code);
            Assert.Contains("BitmapCacheOption.OnLoad", code);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null &&
                   !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }
    }
}
