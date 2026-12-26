using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class HomeSimplifyHelpTests
    {
        [Fact]
        public void Catalog_CoversEveryHomeCardOnce()
        {
            string xaml = File.ReadAllText(Path.Combine(
                RepoRoot(), "HomePage.xaml"));
            foreach (var destination in HomeNavigationCatalog.All)
                Assert.Contains($"x:Name=\"{destination.Key}\"", xaml);
            Assert.Equal(
                HomeNavigationCatalog.All.Count,
                HomeNavigationCatalog.All.Select(d => d.Key).Distinct().Count());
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
        public void Sidebar_IncludesHelpDestination()
        {
            Assert.True(SidebarControl.CanAccessDestination(
                UserRole.Viewer, "HelpSidebarButton"));
            Assert.Equal(27, SidebarControl.DestinationPermissions.Count);
        }

        [Fact]
        public void ClassicRollbackAndAdvancedState_AreSettingsOnly()
        {
            string settings = File.ReadAllText(Path.Combine(
                RepoRoot(), "Settings.cs"));
            Assert.Contains("ShowAdvancedHomeTools", settings);
            Assert.Contains("UseClassicHomeLayout", settings);
            string home = File.ReadAllText(Path.Combine(
                RepoRoot(), "HomePage.xaml.cs"));
            Assert.Contains("ClassicHomeLayoutToggle", home);
            Assert.Contains("GroupedHomeToolsPanel", home);
        }

        [Fact]
        public void GroupedLayout_UsesElementMapAndCountGuard_NotFindName()
        {
            string home = File.ReadAllText(Path.Combine(RepoRoot(), "HomePage.xaml.cs"));
            Assert.Contains("_homeToolsByKey.TryGetValue", home);
            Assert.DoesNotContain("FindName(destination.Key)", home);
            Assert.Contains("grid.Children.Count != destinations.Count", home);
            Assert.Contains("Columns = 8", home);
        }

        [Fact]
        public void EveryCatalogKey_HasOpenAction()
        {
            string home = File.ReadAllText(Path.Combine(RepoRoot(), "HomePage.xaml.cs"));
            home = home.Substring(home.IndexOf("BuildHomeScreenActions", StringComparison.Ordinal));
            var keys = Regex.Matches(home, "\\[\"(?<k>[A-Za-z]+)\"\\]\\s*=")
                .Select(m => m.Groups["k"].Value).ToHashSet();
            Assert.Equal(HomeNavigationCatalog.All.Select(d => d.Key).OrderBy(k => k),
                keys.OrderBy(k => k));
        }

        [Fact]
        public void EveryCatalogKey_HasSidebarHelpAction()
        {
            string sidebar = File.ReadAllText(Path.Combine(
                RepoRoot(), "Views", "SidebarControl.xaml.cs"));
            string section = sidebar.Substring(
                sidebar.IndexOf("HelpScreenActions", StringComparison.Ordinal));
            var keys = Regex.Matches(section, "\\[\"(?<k>[A-Za-z]+)\"\\]\\s*=")
                .Select(m => m.Groups["k"].Value).ToHashSet();
            Assert.Equal(HomeNavigationCatalog.All.Select(d => d.Key).OrderBy(k => k),
                keys.OrderBy(k => k));
            Assert.Contains("لا إجراء فتح لشاشة المساعدة", sidebar);
            Assert.DoesNotContain("switch (key)", sidebar);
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

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(dir.FullName, "HomePage.xaml")))
                dir = dir.Parent;
            return dir?.FullName
                   ?? throw new DirectoryNotFoundException("Repo root not found");
        }
    }
}
