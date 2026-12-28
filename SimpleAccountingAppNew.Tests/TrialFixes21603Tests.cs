using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بنود تجربة v02.16.02 (v02.16.03): تنبيه الحسابات
    /// الافتراضية مرة واحدة، إصلاح تعارض قائمة فاتورة الشراء،
    /// وتوحيد أزرار الرئيسية/
    /// الخروج إلى اليمين. فحوص مصدر/XAML لأن الواجهة لا تُشغَّل هنا.
    /// </summary>
    public class TrialFixes21603Tests
    {

        // صنف مفكك إلى partials (موجة الشاشات الكبيرة 2026-12-26):
        // مصدره مجموع أجزائه بترتيبها الأصلي، النواة أولًا،
        // لا ملف واحد بعينه — كما ReadGeminiPartials قبلها
        private static string ReadPartialAware(
            string root, params string[] parts)
        {
            string path = Path.Combine(
                new[] { root }.Concat(parts).ToArray());
            string name = Path.GetFileName(path);
            string? pattern = name switch
            {
                "AccountsContent.xaml.cs" => "AccountsContent*.cs",
                "AIChatPage.xaml.cs" => "AIChatPage*.cs",
                "PurchaseInvoicesContent.xaml.cs" =>
                    "PurchaseInvoicesContent*.cs",
                "BackupRestoreWindow.xaml.cs" =>
                    "BackupRestoreWindow*.cs",
                "App.xaml.cs" => "App.*.cs",
                "AppDbContext.cs" => "AppDbContext*.cs",
                "ExcelFilesPage.xaml.cs" => "ExcelFilesPage*.cs",
                "OfficeAccountsContent.xaml.cs" =>
                    "OfficeAccountsContent*.cs",
                "ProfessionalContractsPage.xaml.cs" =>
                    "ProfessionalContractsPage*.cs",
                _ => null
            };
            if (pattern == null)
                return File.ReadAllText(path).Replace("\r\n", "\n");
            return string.Concat(Directory
                .GetFiles(Path.GetDirectoryName(path)!, pattern)
                .OrderBy(f => f == path ? 0 : 1)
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

        private static string Read(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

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
            string users = Read("UserManagementPageContent.xaml");
            Assert.Contains("DefaultAccountNoticeBanner", users);
            Assert.Contains("RefreshDefaultAccountNotice",
                Read("UserManagementPage.xaml.cs"));
        }

        [Fact]
        public void MorningBoard_IsHostedDashboard_NoClassicHomeState()
        {
            Assert.False(File.Exists(Path.Combine(RepoRoot(), "HomePage.xaml")));
            string settings = Read("Settings.cs");
            Assert.DoesNotContain("MorningBoardCollapsed", settings);
            Assert.Contains("MorningBoardService.Load",
                Read("DashboardPage.xaml.cs"));
        }

        // زر «الرئيسية» نفسه من XML لا من جوار نصي: تعليق أو
        // عنوان يحمل الكلمة قبل الزر كان يضلل البحث النصي.
        private static XElement HomeButton(params string[] parts)
        {
            var doc = XDocument.Parse(Read(parts));
            var button = doc.Descendants()
                .Where(e => e.Name.LocalName == "Button")
                .FirstOrDefault(e =>
                    (e.Attribute("Content")?.Value ?? string.Empty)
                        .Contains("الرئيسية")
                    || e.DescendantsAndSelf().Any(d =>
                        (d.Attribute("Text")?.Value ?? string.Empty)
                            .Contains("الرئيسية")));
            Assert.NotNull(button);
            return button!;
        }

        // الزر وأسلافه من الأقرب للأبعد: موضعه الفعلي يحدده
        // أقرب سلف/ذات يحمل الخاصية المطلوبة.
        private static string? NearestAttribute(
            XElement element, string attributeName) =>
            element.AncestorsAndSelf()
                .Select(e => e.Attribute(attributeName)?.Value)
                .FirstOrDefault(v => v != null);

        [Theory]
        [InlineData("TodoPage.xaml")]
        [InlineData("Views", "Workflow", "WorkflowDashboardContent.xaml")]
        [InlineData("PartnersContent.xaml")]
        public void NavButtons_InRightmostRtlColumn(params string[] parts)
        {
            // في RTL العمود 0 هو الأيمن؛ أزرار التنقل يجب أن تكون فيه:
            // أقرب Grid.Column على الزر أو أحد أسلافه هو 0
            var home = HomeButton(parts);
            Assert.Equal("0", NearestAttribute(home, "Grid.Column"));
        }

        [Theory]
        [InlineData("SettingsPage.xaml")]
        [InlineData("TreasuryHistoryContent.xaml")]
        [InlineData("Views", "CustomReportWindowContent.xaml")]
        // زر رئيسية العقدين في قسمهما المشترك الواحد
        [InlineData("Views", "ContractSections",
            "ContractNotesButtonsSection.xaml")]
        public void NavButtons_NotAlignedLeft(params string[] parts)
        {
            // لا الزر ولا أي سلف له محاذى لليسار
            var home = HomeButton(parts);
            Assert.All(home.AncestorsAndSelf(), e =>
                Assert.NotEqual("Left",
                    e.Attribute("HorizontalAlignment")?.Value));
        }
    }
}
