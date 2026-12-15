using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بنود تجربة v02.16.02 الأربعة (v02.16.03): تنبيه الحسابات
    /// الافتراضية مرة واحدة، لوحة صباح قابلة للطي محفوظة الحالة،
    /// إصلاح تعارض قائمة فاتورة الشراء، وتوحيد أزرار الرئيسية/
    /// الخروج إلى اليمين. فحوص مصدر/XAML لأن الواجهة لا تُشغَّل هنا.
    /// </summary>
    public class TrialFixes21603Tests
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

        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

        [Fact]
        public void NoComboBox_CombinesDisplayMemberPathWithItemTemplate()
        {
            // الجمع بينهما يرمي استثناء عند فتح الصفحة (مدفوعات الموردين)
            foreach (string file in Directory.EnumerateFiles(
                         RepoRoot(), "*.xaml", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
            {
                var doc = XDocument.Load(file);
                foreach (var combo in doc.Descendants()
                             .Where(e => e.Name.LocalName == "ComboBox"))
                {
                    bool hasDisplay = combo.Attribute("DisplayMemberPath") != null;
                    bool hasTemplate = combo.Elements()
                        .Any(e => e.Name.LocalName == "ComboBox.ItemTemplate");
                    Assert.False(hasDisplay && hasTemplate,
                        $"تعارض DisplayMemberPath/ItemTemplate في {Path.GetFileName(file)}");
                }
            }
        }

        [Fact]
        public void Settings_NewFlags_DefaultOff()
        {
            var settings = new AppSettings();
            Assert.False(settings.MorningBoardCollapsed);
            Assert.False(settings.DefaultAccountNoticeShown);
        }

        [Fact]
        public void DefaultAccountNotice_ShownOnce_ThenOnlyInUserManagement()
        {
            string app = Read("App.xaml.cs");
            Assert.Contains("DefaultAccountNoticeShown", app);
            // لا تنبيه منبثق ثانٍ عند الدخول
            string login = Read("LoginPage.xaml.cs");
            Assert.DoesNotContain("تنبيه أمان الحسابات", login);
            // ويبقى ظاهرًا داخل إدارة المستخدمين
            string users = Read("UserManagementPage.xaml");
            Assert.Contains("DefaultAccountNoticeBanner", users);
            Assert.Contains("RefreshDefaultAccountNotice",
                Read("UserManagementPage.xaml.cs"));
        }

        [Fact]
        public void MorningBoard_Collapsible_AndStatePersisted()
        {
            string xaml = Read("HomePage.xaml");
            Assert.Contains("MorningBoardToggleButton", xaml);
            Assert.Contains("MorningBoardCards", xaml);
            string code = Read("HomePage.xaml.cs");
            Assert.Contains("MorningBoardCollapsed", code);
            Assert.Contains("UnifiedSettingsStore.Save", code);
        }

        [Theory]
        [InlineData("TodoPage.xaml")]
        [InlineData("Views", "Workflow", "WorkflowDashboard.xaml")]
        [InlineData("PartnersPage.xaml")]
        public void NavButtons_InRightmostRtlColumn(params string[] parts)
        {
            // في RTL العمود 0 هو الأيمن؛ أزرار التنقل يجب أن تكون فيه
            string xaml = Read(parts);
            Assert.Contains("Grid.Column=\"0\"", xaml);
            int home = xaml.IndexOf("الرئيسية", StringComparison.Ordinal);
            Assert.True(home > 0);
            string before = xaml.Substring(Math.Max(0, home - 400), Math.Min(400, home));
            Assert.Contains("Grid.Column=\"0\"", before);
        }

        [Theory]
        [InlineData("SettingsPage.xaml")]
        [InlineData("TreasuryHistoryWindow.xaml")]
        [InlineData("Views", "CustomReportWindow.xaml")]
        [InlineData("LicenseContractForm.xaml")]
        [InlineData("SupervisionContractForm.xaml")]
        public void NavButtons_NotAlignedLeft(params string[] parts)
        {
            string xaml = Read(parts);
            int home = xaml.IndexOf("الرئيسية", StringComparison.Ordinal);
            Assert.True(home > 0);
            string around = xaml.Substring(
                Math.Max(0, home - 300),
                Math.Min(700, xaml.Length - Math.Max(0, home - 300)));
            Assert.DoesNotContain("HorizontalAlignment=\"Left\"", around);
        }
    }
}
