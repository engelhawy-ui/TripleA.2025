using System;
using System.IO;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// لوحة صباح المكتب محتوى مستضاف بعقد W6:
    /// DashboardPageContent على ReportsAdminContentBase بلا
    /// غلاف نافذة كلاسيكي. فحص مصدري لما لا يُشغَّل دون واجهة
    /// ويندوز، وفحص نقي لصلاحية الفتح وترجمة وجهات التنبيهات
    /// لمسارات Shell.
    /// </summary>
    public class ShellDashboardHostingTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private static string Source(string file) =>
            File.ReadAllText(Path.Combine(RepoRoot(), file))
                .Replace("\r\n", "\n");

        [Fact]
        public void Content_HostableOnW6Base_NoClassicWrapper()
        {
            string contentXaml = Source("DashboardPageContent.xaml");
            string code = Source("DashboardPage.xaml.cs");

            // جذر XAML هو قاعدة الاستضافة نفسها (لا UserControl)
            // حتى لا تختلف قاعدة الـpartial المولّد عن قاعدة الكود
            Assert.StartsWith("<views:ReportsAdminContentBase",
                contentXaml.TrimStart('﻿', ' ', '\n'));
            Assert.Contains(
                "x:Class=\"SimpleAccountingAppNew.DashboardPageContent\"",
                contentXaml);
            Assert.Contains(
                "xmlns:views=\"clr-namespace:SimpleAccountingAppNew.Views\"",
                contentXaml);
            Assert.EndsWith("</views:ReportsAdminContentBase>",
                contentXaml.TrimEnd());
            Assert.DoesNotContain("<UserControl", contentXaml);
            Assert.Contains("<views:ReportsAdminContentBase.Resources>",
                contentXaml);
            Assert.Contains(
                "AutomationProperties.AutomationId=\"W2.DashboardPage\"",
                contentXaml);
            Assert.Contains("FlowDirection=\"RightToLeft\"", contentXaml);
            Assert.DoesNotContain("WindowStartupLocation", contentXaml);
            Assert.DoesNotContain("<Window.Resources>", contentXaml);

            // لا غلاف نافذة كلاسيكي باقيًا
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "DashboardPage.xaml")));
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "DashboardPage.Wrapper.cs")));

            // كود الشاشة نفسه صار محتوى على قاعدة الاستضافة
            Assert.Contains(
                "public partial class DashboardPageContent : ReportsAdminContentBase",
                code);
            Assert.DoesNotContain(
                "public partial class DashboardPage : Window", code);
        }

        [Fact]
        public void Chrome_HiddenOnlyWhenShellHosted()
        {
            string code = Source("DashboardPage.xaml.cs");
            string contentXaml = Source("DashboardPageContent.xaml");

            // زرا الرئيسية/الخروج كروم مكرر داخل Shell يُخفى
            // مستضافًا، ولا شريط جانبي كلاسيكي داخل المحتوى
            Assert.Contains(
                "RegisterShellChrome(HomeButton, ExitButton);",
                code);
            Assert.DoesNotContain("SidebarControl", contentXaml);
            Assert.Contains("x:Name=\"HomeButton\"", contentXaml);
            Assert.Contains("x:Name=\"ExitButton\"", contentXaml);
            // التحديث والطباعة والتصدير وظائف اللوحة لا كروم
            Assert.Contains("RefreshButton_Click", contentXaml);
            Assert.Contains("PrintButton_Click", contentXaml);
            Assert.Contains("ExportButton_Click", contentXaml);
        }

        [Fact]
        public void Lifecycle_RefreshReloadsBoard_CleanDirty_NoUnloadCleanup()
        {
            string code = Source("DashboardPage.xaml.cs");

            Assert.Contains("public override void RefreshOnActivate()",
                code);
            Assert.Contains(
                "public override bool HasUnsavedChanges => false;", code);
            Assert.Contains("public override void OnHostClosing()", code);
            Assert.Contains(
                "SetUnsavedChangesTitle(\"لوحة صباح المكتب\");", code);
            // لا تنظيف عند Unloaded ولا تسجيل على نافذة Shell
            Assert.DoesNotContain("Unloaded +=", code);
            Assert.DoesNotContain("RegisterStandaloneLeaveGuard", code);
            Assert.DoesNotContain("UnsavedChangesGuard.Register", code);
        }

        [Theory]
        [InlineData(UserRole.Admin, true)]
        [InlineData(UserRole.Manager, true)]
        [InlineData(UserRole.Accountant, true)]
        [InlineData(UserRole.Viewer, true)]
        [InlineData(UserRole.Employee, false)]
        public void Permission_OpenMatchesRegistryViewReports(
            UserRole role, bool expected)
        {
            Assert.Equal(expected,
                DashboardPageContent.CanOpenDashboard(role));
            // نفس صلاحية وجهة dashboard في سجل Shell المركزي
            Assert.Equal(expected, ShellRouteRegistry.CanAccess(
                role, ShellRoutes.Dashboard));
        }

        [Fact]
        public void Permission_NoSessionCannotOpen_GuardWired()
        {
            Assert.False(DashboardPageContent.CanOpenDashboard(null));
            string code = Source("DashboardPage.xaml.cs");
            Assert.Contains(
                "GuardWindowPermissionOnLoad(AppPermission.ViewReports);",
                code);
            // لا تُقرأ أرقام اللوحة لمن لا صلاحية له
            Assert.Contains(
                "if (CanOpenDashboard(PermissionService.CurrentRole))",
                code);
        }

        [Theory]
        [InlineData(NotificationTargetKind.Client, 7,
            "client-accounts", "clientId", "7")]
        [InlineData(NotificationTargetKind.Employee, 3,
            "employees", "employeeId", "3")]
        [InlineData(NotificationTargetKind.Supplier, 9,
            "suppliers", "supplierId", "9")]
        [InlineData(NotificationTargetKind.SiteProject, 11,
            "site-project", "projectId", "11")]
        [InlineData(NotificationTargetKind.LicenseWorkflow, 13,
            "workflow-details", "workflowId", "13")]
        public void AlertRoute_ExactItemWithParameter(
            NotificationTargetKind kind, int id,
            string routeKey, string paramName, string paramValue)
        {
            var request = DashboardPageContent.RouteRequestForAlert(
                new NotificationTarget(kind, id, "فتح"));
            Assert.Equal(routeKey, request.RouteKey);
            Assert.Equal(paramValue, request.Parameter(paramName));
            // الوجهة مسجلة فعلًا في سجل Shell المركزي
            Assert.NotNull(ShellRouteRegistry.Find(routeKey));
        }

        [Theory]
        [InlineData(NotificationTargetKind.LicenseContract, "License")]
        [InlineData(NotificationTargetKind.SupervisionContract,
            "Supervision")]
        public void AlertRoute_ContractCarriesIdAndSource(
            NotificationTargetKind kind, string source)
        {
            var request = DashboardPageContent.RouteRequestForAlert(
                new NotificationTarget(kind, 42, "فتح العقد"));
            Assert.Equal(ShellRoutes.Contracts, request.RouteKey);
            Assert.Equal("42",
                request.Parameter(ShellParameterKeys.ContractId));
            Assert.Equal(source,
                request.Parameter(ShellParameterKeys.ContractSource));
        }

        [Theory]
        [InlineData(NotificationTargetKind.LegacyContract, "contracts")]
        [InlineData(NotificationTargetKind.Treasury, "treasury")]
        [InlineData(NotificationTargetKind.WorkflowDashboard, "workflow")]
        public void AlertRoute_SectionWithoutParameters(
            NotificationTargetKind kind, string routeKey)
        {
            var request = DashboardPageContent.RouteRequestForAlert(
                new NotificationTarget(kind, null, "فتح"));
            Assert.Equal(routeKey, request.RouteKey);
            Assert.Null(request.Parameters);
            Assert.NotNull(ShellRouteRegistry.Find(routeKey));
        }

        [Fact]
        public void Navigation_HostedRoutesOnly_NoClassicFallback()
        {
            string code = Source("DashboardPage.xaml.cs");

            Assert.Contains("NavigateToRoute(ShellRoutes.Treasury);", code);
            Assert.Contains(
                "NavigateToRoute(ShellRoutes.ClientBalances);", code);
            Assert.Contains(
                "NavigateToRoute(ShellRoutes.SupplierStatement);", code);
            Assert.Contains("NavigateToRoute(ShellRoutes.Workflow);", code);
            Assert.Contains(
                "NavigateToRoute(ShellRoutes.ReportsCenter);", code);
            Assert.Contains("NavigateToRoute(ShellRoutes.Home);", code);
            Assert.Contains("NavigateToRoute(ShellRoutes.Contracts);", code);
            Assert.Contains(
                "RaiseRouteRequested(RouteRequestForAlert(target))", code);
            Assert.DoesNotContain("NavigateToRouteOrClassicAction", code);
            Assert.DoesNotContain("new HomePage()", code);
            Assert.DoesNotContain("new SiteProjectDetailsWindow(", code);
            Assert.DoesNotContain("new WorkflowDetailsWindow(", code);
            Assert.DoesNotContain("WindowStateService.Navigate(this", code);
            Assert.DoesNotContain("Owner = this", code);
        }

        [Fact]
        public void Board_DefinitionsAndExportUntouched()
        {
            string code = Source("DashboardPage.xaml.cs");

            // نفس مصدر الأرقام ونفس لقطة العرض/التصدير/الطباعة
            Assert.Contains(
                "MorningBoardService.Load(context, DateTime.Today)", code);
            Assert.Contains("MorningBoardReportBuilder.Build(", code);
            Assert.Contains("CaptureAndApply()", code);
            Assert.Contains("AppPermission.Print", code);
            Assert.Contains("AppPermission.Export", code);
            // صلاحيات البطاقات كما كانت حرفيًا
            Assert.Contains(
                "RequireOrWarn(AppPermission.ViewFinancialRecords, HostWindow)",
                code);
            Assert.Contains(
                "RequireOrWarn(AppPermission.ViewReports, HostWindow)",
                code);
        }
    }
}
