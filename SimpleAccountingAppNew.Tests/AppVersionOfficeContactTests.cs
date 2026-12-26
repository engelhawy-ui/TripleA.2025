using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصدار Shell ‏3.1.0 من مصدره الواحد (csproj) ويُعرض منه
    /// في كل مكان، وبيانات التواصل من الإعدادات بلا اختراع
    /// وبلا فتح برنامج بريد إلا عند ضغط زر الرابط.
    /// </summary>
    public class AppVersionOfficeContactTests
    {
        [Fact]
        public void AppVersion_IsThreeOneZero()
        {
            Assert.Equal("3.1.0", AppVersion.Numeric);
            Assert.Equal("v3.1.0", AppVersion.Display);
        }

        [Theory]
        [InlineData("v3.0.0", 3, 0, 0)]
        [InlineData("3.0.0+abc123", 3, 0, 0)]
        [InlineData("v02.18.61", 2, 18, 61)]
        public void TryParse_ReadsDisplayForms(
            string text, int major, int minor, int build)
        {
            Assert.True(AppVersion.TryParse(text, out Version v));
            Assert.Equal(new Version(major, minor, build), v);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("ليس رقمًا")]
        public void TryParse_RejectsGarbage(string? text) =>
            Assert.False(AppVersion.TryParse(text, out _));

        [Fact]
        public void UpdateComparison_ThreeIsNewerThanPublished261()
        {
            Assert.True(UpdateService.IsNewerVersion(
                "v03.00.00", "2.18.61"));
            Assert.False(UpdateService.IsNewerVersion(
                "v02.18.61", AppVersion.Numeric));
            Assert.False(UpdateService.IsNewerVersion(
                "v3.1.0", AppVersion.Numeric));
        }

        [Fact]
        public void VersionSource_IsCsprojOnly_No261AnywhereLive()
        {
            string root = FindRepoRoot();
            string csproj = File.ReadAllText(
                Path.Combine(root, "SimpleAccountingAppNew.csproj"));
            Assert.Contains("<Version>3.1.0</Version>", csproj);
            Assert.Contains(
                "<AssemblyVersion>$(Version).0</AssemblyVersion>", csproj);
            Assert.Contains(
                "<InformationalVersion>v$(Version)</InformationalVersion>",
                csproj);

            string assemblyInfo = File.ReadAllText(
                Path.Combine(root, "AssemblyInfo.cs"));
            Assert.DoesNotContain("AssemblyVersion(\"", assemblyInfo);
            Assert.DoesNotContain("2.18.61", assemblyInfo);

            foreach (string relative in new[]
            {
                "Views/Shell/ShellWindow.xaml.cs",
                "AboutWindow.xaml.cs",
                "AboutWindowContent.xaml",
                "Services/UpdateService.cs",
                "version.json",
                "Installer/Program.cs",
                "Installer/TRIPLE.A-Setup.csproj",
            })
            {
                string text = File.ReadAllText(
                    Path.Combine(root, relative));
                Assert.DoesNotContain("2.18.61", text);
            }
        }

        [Fact]
        public void Screens_ReadVersionFromAppVersion()
        {
            string root = FindRepoRoot();
            Assert.Contains("AppVersion.Display", File.ReadAllText(
                Path.Combine(root, "Views/Shell/ShellWindow.xaml.cs")));
            Assert.Contains("AppVersion.Display", File.ReadAllText(
                Path.Combine(root, "AboutWindow.xaml.cs")));
            Assert.Contains("AppVersion.Display", File.ReadAllText(
                Path.Combine(root, "Views/Shell/ContactOfficeDialog.cs")));
            Assert.False(File.Exists(
                Path.Combine(root, "HomePage.xaml.cs")));
            Assert.Contains("AppVersion.Numeric", File.ReadAllText(
                Path.Combine(root, "Services/UpdateService.cs")));
        }

        [Fact]
        public void ContactEntries_OnlyConfiguredValues_NoInvention()
        {
            var entries = OfficeContact.Entries(
                "مكتب تريبل إيه", "Default Address", "",
                "", "", "");
            Assert.Equal(2, entries.Count);
            Assert.Equal("المكتب", entries[0].Label);
            Assert.Equal("بريد الدعم والإبلاغ", entries[1].Label);
            Assert.Equal(OfficeContact.SupportEmail, entries[1].Value);
        }

        [Fact]
        public void ContactEntries_FullOfficeDataInOrder()
        {
            var entries = OfficeContact.Entries(
                "مكتب", "العنوان", "0100", "office@example.com",
                "0100", "example.com");
            Assert.Equal(
                new[]
                {
                    "المكتب", "العنوان", "الهاتف", "واتساب",
                    "البريد الإلكتروني", "الموقع"
                },
                entries.Select(e => e.Label).ToArray());
            Assert.Equal(
                "office@example.com",
                OfficeContact.ReportEmail("office@example.com"));
        }

        [Theory]
        [InlineData("01000843041", "201000843041")]
        [InlineData("+20 100 084 3041", "201000843041")]
        [InlineData("00201000843041", "201000843041")]
        [InlineData("", null)]
        [InlineData("123", null)]
        public void WhatsAppNumber_Normalizes(
            string input, string? expected) =>
            Assert.Equal(expected, OfficeContact.WhatsAppNumber(input));

        [Fact]
        public void ContactLinks_BuiltOnlyFromConfiguredValues()
        {
            Assert.Null(OfficeContact.WhatsAppUrl(""));
            Assert.Equal(
                "https://wa.me/201000843041",
                OfficeContact.WhatsAppUrl("01000843041"));
            Assert.Null(OfficeContact.WebsiteUrl(""));
            Assert.StartsWith(
                "https://", OfficeContact.WebsiteUrl("example.com"));
            string mailto = OfficeContact.ReportMailtoUrl("");
            Assert.StartsWith(
                "mailto:" + OfficeContact.SupportEmail, mailto);
            Assert.Contains(
                Uri.EscapeDataString("v3.1.0"), mailto);
        }

        [Fact]
        public void ContactRoute_OpensDialogNotMailClient()
        {
            string root = FindRepoRoot();
            string shell = File.ReadAllText(Path.Combine(
                root, "Views/Shell/ShellWindow.xaml.cs"));
            Assert.Contains("ContactOfficeDialog.Show(this)", shell);
            Assert.DoesNotContain("mailto:", shell);

            string dialog = File.ReadAllText(Path.Combine(
                root, "Views/Shell/ContactOfficeDialog.cs"));
            Assert.Contains("جارٍ فتح برنامج البريد", dialog);
            Assert.Contains("Clipboard.SetText", dialog);
            Assert.Contains("Task.Run", dialog);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                && !File.Exists(Path.Combine(
                    dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }
    }
}
