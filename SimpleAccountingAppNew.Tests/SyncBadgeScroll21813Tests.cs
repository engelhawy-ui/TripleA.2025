using System;
using System.IO;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// شارة المزامنة تفتح صفحة النسخ الاحتياطي (انتقلت إليها
    /// بطاقة المزامنة السحابية من الإعدادات بقرار توحيد النسخ
    /// والمزامنة 2026-12-26) مع هدف تمرير، والصفحة تمرّر
    /// للبطاقة وتبرزها وتركّز زر المصالحة. فحص مصدري بلا ويندوز.
    /// </summary>
    public class SyncBadgeScroll21813Tests
    {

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
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        [Fact]
        public void SyncBadge_OpensBackupPageWithCloudSyncScrollTarget()
        {
            string shell = ReadPartialAware(
                RepoRoot(), "Views", "Shell", "ShellWindow.xaml.cs");
            Assert.Contains("ShellRoutes.Backup", shell);
            Assert.Contains(
                "ShellParameterKeys.Section, \"cloudSync\"", shell);
            Assert.DoesNotContain("new BackupRestoreWindow(", shell);
            Assert.DoesNotContain("new HomePage()", shell);
        }

        [Fact]
        public void BackupPage_ScrollsToAndHighlightsCloudSyncCard()
        {
            string root = RepoRoot();
            string xaml = File.ReadAllText(Path.Combine(
                root, "Views", "BackupRestoreWindowContent.xaml"));
            string code = ReadPartialAware(
                root, "Views", "BackupRestoreWindow.xaml.cs");
            string settingsXaml = File.ReadAllText(
                Path.Combine(root, "SettingsPage.xaml"));

            Assert.Contains("x:Name=\"CloudSyncCard\"", xaml);
            Assert.DoesNotContain("CloudSyncCard", settingsXaml);
            Assert.Contains(
                "BackupRestoreWindowContent(bool scrollToCloudSync = false)",
                code);
            Assert.Contains("CloudSyncCard.BringIntoView()", code);
            Assert.Contains("ReconcileRestoreButton.Focus()", code);
        }
    }
}
