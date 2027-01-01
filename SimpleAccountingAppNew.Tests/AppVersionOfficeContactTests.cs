using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصدار Shell ‏3.5.3 من مصدره الواحد (csproj) ويُعرض منه
    /// في كل مكان، وبيانات التواصل من الإعدادات بلا اختراع
    /// وبلا فتح برنامج بريد إلا عند ضغط زر الرابط.
    /// </summary>
    public class AppVersionOfficeContactTests
    {
        [Fact]
        public void AppVersion_IsThreeOneSix()
        {
            Assert.Equal("3.5.3", AppVersion.Numeric);
            Assert.Equal("v3.5.3", AppVersion.Display);
        }

        [Fact]
        public void LoginScreen_ProgramNameIsTripleA()
        {
            string root = FindRepoRoot();
            string xaml = File.ReadAllText(Path.Combine(root, "LoginPage.xaml"));
            string code = File.ReadAllText(Path.Combine(root, "LoginPage.xaml.cs"));
            Assert.Contains("Title=\"TRIPLE.A - تسجيل الدخول\"", xaml);
            Assert.Contains("Text=\"TRIPLE.A\"", xaml);
            Assert.DoesNotContain("نظام المحاسبة المتقدم", xaml);
            Assert.DoesNotContain("المحاسبي\"", code);
        }

        [Fact]
        public void ShellChrome_LightModeTextAndLogoutButton()
        {
            string root = FindRepoRoot();
            string styles = File.ReadAllText(
                Path.Combine(root, "Styles", "ShellStyles.xaml"));
            // نص قالب الزر يأخذ لون الزر نفسه لا UiText
            // الأسمر في الفاتح فوق الكحلي/الأزرق.
            Assert.Contains(
                "TextElement.Foreground=\"{TemplateBinding Foreground}\"",
                styles);
            string shell = File.ReadAllText(Path.Combine(
                root, "Views", "Shell", "ShellWindow.xaml"));
            // تسجيل الخروج تحت خالص في القائمة الجانبية،
            // لا في الشريط العلوي.
            Assert.DoesNotContain("ShellLogout", shell);
            string sidebar = File.ReadAllText(Path.Combine(
                root, "Views", "Shell", "ShellSidebar.xaml"));
            Assert.Contains("ShellLogout", sidebar);
            Assert.Contains("تسجيل الخروج", sidebar);
            Assert.True(
                sidebar.IndexOf("ShellLogout", StringComparison.Ordinal) >
                sidebar.IndexOf("VersionText", StringComparison.Ordinal),
                "زر تسجيل الخروج لازم يكون تحت خالص في القائمة الجانبية");
            string sidebarCode = File.ReadAllText(Path.Combine(
                root, "Views", "Shell", "ShellSidebar.xaml.cs"));
            Assert.Contains("ShellRoutes.Logout", sidebarCode);
            string code = File.ReadAllText(Path.Combine(
                root, "Views", "Shell",
                "ShellWindow.02DialogsTopMenu.cs"));
            Assert.Contains("wal_checkpoint(TRUNCATE)", code);
            Assert.Contains("TopMenuHeader", code);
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
                "v3.5.3", AppVersion.Numeric));
        }

        [Fact]
        public void VersionSource_IsCsprojOnly_No261AnywhereLive()
        {
            string root = FindRepoRoot();
            string csproj = File.ReadAllText(
                Path.Combine(root, "SimpleAccountingAppNew.csproj"));
            Assert.Contains("<Version>3.5.3</Version>", csproj);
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
            Assert.Contains("AppVersion.Display", ReadPartialAware(
                root, "Views/Shell/ShellWindow.xaml.cs"));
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
                Uri.EscapeDataString(AppVersion.Display), mailto);
        }

        [Fact]
        public void ContactRoute_OpensDialogNotMailClient()
        {
            string root = FindRepoRoot();
            string shell = ReadPartialAware(
                root, "Views/Shell/ShellWindow.xaml.cs");
            Assert.Contains("ContactOfficeDialog.Show(this)", shell);
            Assert.DoesNotContain("mailto:", shell);

            string dialog = File.ReadAllText(Path.Combine(
                root, "Views/Shell/ContactOfficeDialog.cs"));
            Assert.Contains("جارٍ فتح برنامج البريد", dialog);
            Assert.Contains("Clipboard.SetText", dialog);
            Assert.Contains("Task.Run", dialog);
        }

        // صنف مفكك إلى partials مرقمة (موجة الشاشات الكبيرة
        // 2026-12-26/27): مصدره مجموع أجزائه بترتيبها، النواة
        // أولًا ثم الأجزاء المرقمة وبقية partials، لا ملف واحد
        // بعينه. ملف بلا أجزاء مرقمة يُقرأ كما هو حرفيًا.
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? baseName =
                name.EndsWith(".xaml.cs", StringComparison.Ordinal)
                    ? name[..^".xaml.cs".Length]
                : name.EndsWith(".cs", StringComparison.Ordinal)
                    && !name[..^3].Contains('.')
                    ? name[..^3]
                    : null;
            if (baseName == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string? dirName = Path.GetDirectoryName(path);
            string dir = string.IsNullOrEmpty(dirName)
                ? "." : dirName;
            if (!Directory.Exists(dir))
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string[] siblings = Directory.GetFiles(
                dir, baseName + ".*.cs");
            bool split = siblings.Any(f =>
            {
                string rest = Path.GetFileName(f)
                    [(baseName.Length + 1)..];
                return rest.Length > 2
                    && char.IsDigit(rest[0])
                    && char.IsDigit(rest[1]);
            });
            if (!split)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            string fullPath = Path.GetFullPath(path);
            return string.Concat(siblings
                .Concat(File.Exists(path)
                    ? new[] { path }
                    : Array.Empty<string>())
                .GroupBy(f => Path.GetFullPath(f),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(f => string.Equals(
                    Path.GetFullPath(f), fullPath,
                    StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => File.ReadAllText(f)
                    .Replace("\r\n", "\n")));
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
