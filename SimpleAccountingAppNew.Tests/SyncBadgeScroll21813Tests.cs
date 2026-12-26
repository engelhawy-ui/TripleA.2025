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
            string shell = File.ReadAllText(Path.Combine(
                RepoRoot(), "Views", "Shell", "ShellWindow.xaml.cs"));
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
            string code = File.ReadAllText(Path.Combine(
                root, "Views", "BackupRestoreWindow.xaml.cs"));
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
