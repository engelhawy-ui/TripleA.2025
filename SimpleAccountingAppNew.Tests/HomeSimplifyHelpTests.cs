using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class HomeSimplifyHelpTests
    {
        [Fact]
        public void Catalog_CoversEveryHomeCardOnce()
        {
            // كل بطاقة كتالوج مربوطة بوجهة Shell واحدة عبر
            // HomeKey، ولا بطاقة بلا وجهة ولا تكرار.
            foreach (var destination in HomeNavigationCatalog.All)
                Assert.NotNull(
                    ShellRouteRegistry.ByHomeKey(destination.Key));
            Assert.Equal(
                HomeNavigationCatalog.All.Count,
                HomeNavigationCatalog.All.Select(d => d.Key).Distinct().Count());
            Assert.Equal(
                HomeNavigationCatalog.All.Count,
                ShellRouteRegistry.All.Count(r => r.HomeKey != null));
        }

        [Fact]
        public void Search_FindsAdvancedBySynonym_ThenFiltersPermission()
        {
            var admin = HomeNavigationCatalog.Search(
                UserRole.Admin, "باك اب", showAdvanced: false);
            Assert.Contains(admin, d => d.Key == "BackupButton");

            var viewer = HomeNavigationCatalog.Search(
                UserRole.Viewer, "باك اب", showAdvanced: false);
            Assert.DoesNotContain(viewer, d => d.Key == "BackupButton");
        }

        [Fact]
        public void Search_NormalizesArabicAndUsesSynonyms()
        {
            var result = HomeNavigationCatalog.Search(
                UserRole.Employee, "قطعه", showAdvanced: false);
            Assert.Contains(result, d => d.Key == "SiteManagementButton");
        }

        [Theory]
        [InlineData("عملاء", "ClientsButton")]
        [InlineData("موردين", "SuppliersButton")]
        [InlineData("مشاريع", "SiteManagementButton")]
        [InlineData("مواقع", "SiteManagementButton")]
        [InlineData("فواتير", "PurchaseInvoicesButton")]
        [InlineData("عقود", "ContractsButton")]
        [InlineData("شركاء", "PartnersButton")]
        [InlineData("مستحقات", "TransactionsButton")]
        [InlineData("المستحقات", "TransactionsButton")]
        [InlineData("كشف", "TransactionsButton")]
        [InlineData("كشف", "ReportsButton")]
        [InlineData("تنبيه", "NotificationsMenuButton")]
        [InlineData("تنبيهات", "DashboardButton")]
        [InlineData("عميل جديد", "ClientsButton")]
        [InlineData("شونة", "SuppliersButton")]
        [InlineData("فاتورة", "PurchaseInvoicesButton")]
        [InlineData("سداد", "SupplierPaymentsButton")]
        [InlineData("رصيد مورد", "SupplierAccountStatementButton")]
        [InlineData("نثريات", "OfficeExpensesButton")]
        [InlineData("محفظة", "TreasuryButton")]
        [InlineData("مسحوبات", "PartnersButton")]
        [InlineData("إشراف", "ContractsButton")]
        [InlineData("جهاز", "WorkflowButton")]
        [InlineData("قطعة", "SiteManagementButton")]
        [InlineData("حديد", "MaterialPricesButton")]
        [InlineData("DWG", "AutoCADImportButton")]
        [InlineData("اليوم", "DashboardButton")]
        [InlineData("ديون", "ClientsSummaryButton")]
        [InlineData("تدفق نقدي", "ReportsButton")]
        [InlineData("ذكاء", "AIChatButton")]
        [InlineData("رواتب", "ManageEmployeesButton")]
        [InlineData("قوالب", "SettingsButton")]
        [InlineData("استرجاع", "BackupButton")]
        [InlineData("صلاحيات", "UserManagementSection")]
        [InlineData("تذكير", "TodoListButton")]
        public void Search_QueryFindsExpectedScreen(string query, string key)
        {
            var result = HomeNavigationCatalog.Search(
                UserRole.Admin, query, showAdvanced: false);
            Assert.Contains(result, d => d.Key == key);
        }

        [Fact]
        public void DirectAccess_RefusesRoleWithoutPermission()
        {
            Assert.False(HomeNavigationCatalog.CanAccess(
                UserRole.Viewer, "SettingsButton"));
            Assert.False(HelpCatalog.CanOpen(
                UserRole.Viewer, "SettingsButton"));
            Assert.Contains("صلاحية",
                HomeNavigationCatalog.DeniedReason(
                    UserRole.Viewer, "SettingsButton"));
        }

        [Fact]
        public void Help_CoversCatalogAndLinksOnlyExistingScreens()
        {
            Assert.Equal(
                HomeNavigationCatalog.All.Select(d => d.Key).OrderBy(k => k),
                HelpCatalog.All.Select(t => t.ScreenKey).OrderBy(k => k));
            Assert.All(HelpCatalog.All, topic =>
                Assert.NotNull(HomeNavigationCatalog.Find(topic.ScreenKey)));
        }

        [Fact]
        public void Help_FiltersProtectedTopicsByRole()
        {
            var viewer = HelpCatalog.Search(UserRole.Viewer, "");
            Assert.DoesNotContain(viewer, t => t.ScreenKey == "SettingsButton");
            Assert.Contains(viewer, t => t.ScreenKey == "ReportsButton");
        }

        [Fact]
        public void ShellRegistry_IncludesHelpDestination()
        {
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.Help));
            // 41 وجهة ظاهرة: مجموعات الصورة المعتمدة +
            // خطة 4 (10 ظاهرة، منها إدارة الفترات واعتمادات
            // تجاوز الرصيد، واتحاد الملاك رابط عميق مخفي)
            Assert.Equal(41, ShellRouteRegistry.All.Count(
                r => r.ShowInSidebar));
        }

        [Fact]
        public void ClassicHomeState_RemovedFromSettings()
        {
            string settings = File.ReadAllText(Path.Combine(
                RepoRoot(), "Settings.cs"));
            Assert.DoesNotContain("UseClassicHomeLayout", settings);
            Assert.DoesNotContain("ShowAdvancedHomeTools", settings);
            Assert.DoesNotContain("MorningBoardCollapsed", settings);
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "HomePage.xaml.cs")));
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "Views", "SidebarControl.xaml.cs")));
        }

        [Fact]
        public void EveryCatalogKey_HasShellRouteAndHelpAction()
        {
            // فتح شاشة المساعدة يمر بسجل Shell عبر ByHomeKey،
            // فكل مفتاح كتالوج له وجهة قابلة للفتح.
            string shell = ReadPartialAware(
                RepoRoot(), "Views", "Shell", "ShellWindow.xaml.cs");
            Assert.Contains("ShellRouteRegistry.ByHomeKey", shell);
            Assert.All(HomeNavigationCatalog.All, destination =>
                Assert.NotNull(
                    ShellRouteRegistry.ByHomeKey(destination.Key)));
        }

        [Fact]
        public void HelpWarning_HiddenWhenEmpty_AndTopicsColumnWide()
        {
            string code = File.ReadAllText(Path.Combine(RepoRoot(), "Views", "HelpWindow.xaml.cs"));
            string xaml = File.ReadAllText(Path.Combine(RepoRoot(), "Views", "HelpWindowContent.xaml"));
            Assert.Contains("IsNullOrWhiteSpace(topic?.Warning)", code);
            Assert.Contains("TopicWarningBorder.Visibility", code);
            Assert.Contains("Width=\"400\"", xaml);
            Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", xaml);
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
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            return dir?.FullName
                   ?? throw new DirectoryNotFoundException("Repo root not found");
        }
    }
}
