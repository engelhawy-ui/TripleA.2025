using System;
using System.IO;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// v02.18.13: شارة «استعادة بانتظار مصالحة المزامنة» كانت تفتح
    /// صفحة الإعدادات من أولها (بيانات الشركة) بينما بطاقة المزامنة
    /// السحابية وزر «اعتبار المستعادة هي الأساس» في آخر الصفحة،
    /// فيضيع المستخدم. الشارة تمرر الآن هدف تمرير، وصفحة الإعدادات
    /// تمرّر للبطاقة وتبرزها وتركّز زر المصالحة. فحص مصدري بلا ويندوز.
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
        public void SyncBadge_OpensSettingsWithCloudSyncScrollTarget()
        {
            string home = File.ReadAllText(Path.Combine(RepoRoot(), "HomePage.xaml.cs"));
            Assert.Contains("OpenSettings(scrollToCloudSync: true)", home);
            Assert.Contains("new SettingsPage(scrollToCloudSync)", home);
            // زر الإعدادات العادي يفتح من أول الصفحة كالمعتاد
            Assert.Contains("OpenSettings(scrollToCloudSync: false)", home);
        }

        [Fact]
        public void SettingsPage_ScrollsToAndHighlightsCloudSyncCard()
        {
            string root = RepoRoot();
            string xaml = File.ReadAllText(Path.Combine(root, "SettingsPage.xaml"));
            string code = File.ReadAllText(Path.Combine(root, "SettingsPage.xaml.cs"));

            Assert.Contains("x:Name=\"CloudSyncCard\"", xaml);
            Assert.Contains("public SettingsPage(bool scrollToCloudSync = false)", code);
            Assert.Contains("CloudSyncCard.BringIntoView()", code);
            Assert.Contains("ReconcileRestoreButton.Focus()", code);
        }
    }
}
