using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إصلاح تكامل W6: جاهزية المحتوى المستضاف بمعاملاته وintents،
    /// حارس مغادرة كامل، صلاحيات أزرار، طلبات مسار RouteRequested
    /// مع بقاء الكلاسيكي بلا مشترك، استخراج CashFlow/التدقيقين،
    /// ورسائل عربية بدل الخام. فحص مصدري على نمط اختبارات W6.
    /// </summary>
    public class ShellW6WireTests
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

        private static string Source(params string[] parts) =>
            File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts)))
                .Replace("\r\n", "\n");

        private static string S(string relativePath) =>
            Source(relativePath.Split('/'));

        [Fact]
        public void Base_ProvidesRouteRequestLifecycleAndLeaveGuard()
        {
            string code = S("Views/ReportsAdminContentBase.cs");
            Assert.Contains(
                "public abstract class ReportsAdminContentBase : UserControl,",
                code);
            Assert.Contains("IShellPageLifecycle, IShellDirtySource", code);
            Assert.Contains(
                "public event EventHandler<HomeRouteRequest>? RouteRequested",
                code);
            Assert.Contains("public bool TryRequestRoute(", code);
            Assert.Contains("public void NavigateToRoute(", code);
            Assert.Contains("NavigateToRouteOrClassicAction", code);
            Assert.Contains("ConfirmLeaveAsync(Window? owner)", code);
            Assert.Contains("OnShellInitialize(NavigationParameters", code);
            Assert.Contains("OnShellRefresh(NavigationParameters", code);
            Assert.Contains("OnShellDispose()", code);
            // تنظيف نهائي مرة واحدة، لا عند Unloaded
            Assert.Contains("if (_cleanedUp)", code);
            Assert.DoesNotContain("Unloaded +=", code);
        }

        [Theory]
        [InlineData("SettingsPage")]
        [InlineData("AIChatPage")]
        [InlineData("ManageTemplatePlaceholdersPage")]
        [InlineData("ManageEngineersPage")]
        [InlineData("ManageLicenseCostsPage")]
        [InlineData("ManageClientModelsPage")]
        [InlineData("MaterialPricesPage")]
        public void Page_ImplementsLifecycleAndDirtySource(string screen)
        {
            string hosting = S(screen + ".Hosting.cs");
            Assert.Contains(
                $"public partial class {screen} : IShellPageLifecycle, IShellDirtySource",
                hosting);
            Assert.Contains("RouteRequested", hosting);
            Assert.Contains("ConfirmLeaveAsync(Window? owner)", hosting);
            Assert.Contains("SaveUnsavedChangesAsync()", hosting);
            Assert.Contains("DiscardUnsavedChanges()", hosting);
            string code = S(screen + ".xaml.cs");
            Assert.Contains("ConfigureShellHosting(", code);
            Assert.Contains("public bool HasUnsavedChanges", code);
            Assert.Contains("public void RefreshOnActivate()", code);
            // لا تصريف سياق مشترك عند Unloaded تحت الصفحة التالية
            Assert.DoesNotContain("Unloaded +=", code);
            Assert.DoesNotContain("DisposeSharedContext", code);
        }

        [Fact]
        public void Parameters_EmployeeExcelSettingsConflicts()
        {
            string employees = S("EmployeesPage.xaml.cs");
            Assert.Contains("ApplyShellParameters(", employees);
            Assert.Contains("ShellParameterKeys.EmployeeId", employees);
            Assert.Contains("ShellIntents.Add", employees);
            Assert.Contains("_pendingEmployeeId", employees);
            Assert.Contains("_pendingAddIntent", employees);
            // تتبع الاتساخ على المحتوى نفسه داخل Shell
            Assert.Contains(
                "EnableDirtyTracking(onDirty: () => _dirty.MarkDirty());",
                employees);

            string excel = S("ExcelFilesPage.xaml.cs");
            Assert.Contains("ApplyShellParameters(", excel);
            Assert.Contains("ShellParameterKeys.ClientId", excel);
            Assert.Contains("public int SelectedClientId", excel);
            Assert.DoesNotContain("private readonly int _selectedClientId",
                excel);

            string settings = S("SettingsPage.xaml.cs");
            Assert.Contains("ShellParameterKeys.Section", settings);
            Assert.Contains("\"cloudSync\"", settings);
            Assert.Contains("_pendingScrollToCloudSync", settings);
            Assert.Contains("\"manage-engineers\"", settings);
            Assert.Contains("\"manage-template-placeholders\"", settings);

            string conflicts = S("Views/MergeConflictsWindow.xaml.cs");
            Assert.Contains("GetString(\"dbPath\")", conflicts);
            Assert.Contains("public string DbPath", conflicts);
        }

        [Fact]
        public void LeaveGuard_SaveDiscardThroughExistingPaths()
        {
            // الإعدادات تشمل الفرعية المفتوحة
            string settings = S("SettingsPage.xaml.cs");
            Assert.Contains("SaveForLeaveAsync", settings);
            Assert.Contains("DiscardSettingsChanges", settings);
            Assert.Contains("private bool SaveSettings()", settings);

            string placeholders = S("ManageTemplatePlaceholdersPage.xaml.cs");
            Assert.Contains("private bool SaveEditor()", placeholders);
            Assert.Contains("EndEditing(\"أُلغي التعديل دون حفظ.\")",
                placeholders);

            // AI: لا ادعاء حفظ مسودة بلا إرسال
            string ai = S("AIChatPage.xaml.cs");
            Assert.Contains("SaveDraftForLeaveAsync", ai);
            Assert.Contains("DiscardDraft", ai);
            Assert.Contains("CancelRequest()", ai);

            Assert.Contains("private bool SaveUser()",
                S("UserManagementPage.xaml.cs"));
            Assert.Contains("private bool SaveEngineer()",
                S("ManageEngineersPage.xaml.cs"));
            Assert.Contains("private bool SaveClientModel()",
                S("ManageClientModelsPage.xaml.cs"));
            Assert.Contains("SaveForLeave()",
                S("ManageLicenseCostsPage.xaml.cs"));
            Assert.Contains("private bool SaveItem()",
                S("MaterialPricesPage.xaml.cs"));
            Assert.Contains("SaveUnsavedChangesAsync()",
                S("Views/Settings/AISettingsWindow.xaml.cs"));
            Assert.Contains("SaveSelected(exclude: false)",
                S("Views/CashFlowForecastWindow.xaml.cs"));
        }

        [Fact]
        public void PermissionGates_ReportsAndButtons()
        {
            // تقريران بلا بوابة فتح داخلية أُضيفت لهما بوابة المسار
            Assert.Contains(
                "GuardWindowPermissionOnLoad(AppPermission.ViewReports)",
                S("Views/AdvancedReportsWindow.xaml.cs"));
            Assert.Contains(
                "GuardWindowPermissionOnLoad(AppPermission.ViewReports)",
                S("Views/TreasuryReportsPage.xaml.cs"));
            Assert.Contains(
                "GuardWindowPermissionOnLoad(AppPermission.ViewReports)",
                S("Views/ReportsCenterWindow.xaml.cs"));
            Assert.Contains(
                "GuardWindowPermissionOnLoad(\n                AppPermission.ViewFinancialRecords)",
                S("ExcelFilesPage.xaml.cs"));

            // CashFlow مركبة كالخدمة، وأزرار التحرير بـEdit
            string cash = S("Views/CashFlowForecastWindow.xaml.cs");
            Assert.Contains("CashFlowForecastService.CanView(", cash);
            Assert.Contains("CashFlowForecastService.CanEdit(", cash);
            Assert.Contains("AppPermission.Edit", cash);
            Assert.Contains("AppPermission.Export", cash);

            // فرعيات الإعدادات: معالجات وأزرار بـManageSettings
            foreach (string file in new[]
                     {
                         "ManageEngineersPage.xaml.cs",
                         "ManageLicenseCostsPage.xaml.cs",
                         "ManageClientModelsPage.xaml.cs",
                         "MaterialPricesPage.xaml.cs"
                     })
            {
                string code = S(file);
                Assert.Contains("RequireManageSettings()", code);
                Assert.Contains("AppPermission.ManageSettings", code);
            }
            // عناصر القوالب تتحقق مباشرة في معالجاتها القائمة
            Assert.Contains("AppPermission.ManageSettings",
                S("ManageTemplatePlaceholdersPage.xaml.cs"));

            // مستخدمون: أزرار صفوف مربوطة بالصلاحية
            Assert.Contains("CanManageUsers",
                S("UserManagementPage.xaml.cs"));
            Assert.Contains("CanManageUsers",
                S("UserManagementPageContent.xaml"));

            // موظفون: حذف يطابق الزر (إدارة + حذف)
            string employees = S("EmployeesPage.xaml.cs");
            int deleteAt = employees.IndexOf(
                "private void DeleteEmployee_Click", StringComparison.Ordinal);
            string deleteBody = employees.Substring(deleteAt, 400);
            Assert.Contains("RequireManageEmployees()", deleteBody);
            Assert.Contains("AppPermission.Delete", deleteBody);
        }

        [Fact]
        public void RouteRequests_CenterAndInternalTransitions()
        {
            string center = S("Views/ReportsCenterWindow.xaml.cs");
            foreach (string route in new[]
                     {
                         "ShellRoutes.AdvancedReports",
                         "ShellRoutes.CustomReport",
                         "ShellRoutes.TreasuryReports",
                         "ShellRoutes.TreasuryHistory",
                         "ShellRoutes.ClientBalances",
                         "ShellRoutes.SupplierStatement",
                         "ShellRoutes.SiteReports",
                         "ShellRoutes.CashFlowForecast",
                         "ShellRoutes.ExportAudit",
                         "ShellRoutes.AuditTrail",
                         "ShellRoutes.Home"
                     })
            {
                Assert.Contains(route, center);
            }
            // fallback كلاسيكي باقٍ في lambdas
            Assert.Contains("() => new CashFlowForecastWindow()", center);
            Assert.Contains("() => new AuditTrailWindow()", center);

            Assert.Contains("ShellRoutes.TreasuryHistory",
                S("Views/TreasuryReportsPage.xaml.cs"));
            Assert.Contains("ShellRoutes.Clients",
                S("ExcelFilesPage.xaml.cs"));
            Assert.Contains("ShellRoutes.ExportAudit",
                S("Views/AuditTrailWindow.xaml.cs"));

            string settings = S("SettingsPage.xaml.cs");
            foreach (string route in new[]
                     {
                         "ShellRoutes.ManageEngineers",
                         "ShellRoutes.ManageLicenseCosts",
                         "ShellRoutes.MaterialPrices",
                         "ShellRoutes.ManageClientModels",
                         "ShellRoutes.ManageTemplatePlaceholders",
                         "ShellRoutes.Home"
                     })
            {
                Assert.Contains(route, settings);
            }
            // بلا مشترك يبقى إطار الإعدادات الكلاسيكي
            Assert.Contains("OpenSubPageClassic", settings);
            Assert.Contains("SettingsFrame.Navigate(subPage)", settings);
            Assert.Contains("SettingsHomeNavigation.GoHome(this)", settings);

            foreach (string file in new[]
                     {
                         "ManageEngineersPage.xaml.cs",
                         "ManageLicenseCostsPage.xaml.cs",
                         "ManageClientModelsPage.xaml.cs",
                         "ManageTemplatePlaceholdersPage.xaml.cs"
                     })
            {
                Assert.Contains("ShellRoutes.Settings", S(file));
            }
        }

        [Fact]
        public void ExtractedScreens_WrappersAndStaticApis()
        {
            foreach (string screen in new[]
                     {
                         "CashFlowForecastWindow", "ExportAuditWindow",
                         "AuditTrailWindow"
                     })
            {
                string content = S($"Views/{screen}Content.xaml");
                Assert.StartsWith("<views:ReportsAdminContentBase",
                    content.TrimStart('﻿', ' ', '\n'));
                Assert.Contains(
                    $"AutomationProperties.AutomationId=\"W6.{screen}\"",
                    content);
                string wrapper = S($"Views/{screen}.Wrapper.cs");
                Assert.Contains($"public {screen}()", wrapper);
                Assert.Contains("HostedContent.Cleanup()", wrapper);
                string code = S($"Views/{screen}.xaml.cs");
                Assert.Contains(
                    $"public partial class {screen}Content : ReportsAdminContentBase",
                    code);
                Assert.Contains("RefreshOnActivate()", code);
            }
            Assert.Contains("ExportAuditWindowContent.CanViewAuditLog(role)",
                S("Views/ExportAuditWindow.Wrapper.cs"));
            Assert.Contains("AuditTrailWindowContent.CanViewAuditTrail(role)",
                S("Views/AuditTrailWindow.Wrapper.cs"));
            // بوابتا التدقيق برسائل الرفض الدقيقة القائمة
            Assert.Contains(
                "سجل تدقيق التصدير والطباعة متاح للمسؤول والمدير فقط.",
                S("Views/ExportAuditWindow.xaml.cs"));
            Assert.Contains("سجل التدقيق متاح للمسؤول والمدير فقط.",
                S("Views/AuditTrailWindow.xaml.cs"));
        }

        [Fact]
        public void NoRawExceptionMessageShown_InW6Scope()
        {
            string[] files =
            {
                "ExcelFilesPage.xaml.cs", "SettingsPage.xaml.cs",
                "ManageTemplatePlaceholdersPage.xaml.cs",
                "EmployeesPage.xaml.cs", "ManageEngineersPage.xaml.cs",
                "ManageLicenseCostsPage.xaml.cs",
                "ManageClientModelsPage.xaml.cs",
                "Views/CashFlowForecastWindow.xaml.cs",
                "Views/Settings/AISettingsWindow.xaml.cs"
            };
            foreach (string file in files)
            {
                string code = S(file);
                // عرض مباشر لرسالة استثناء خام ممنوع؛ ما يبقى مصنف
                // في العقد (سجل تدقيق/كشف UNIQUE داخلي)
                Assert.DoesNotContain("MessageBox.Show(ex.Message", code);
                Assert.DoesNotContain("MessageBox.Show(\n                    ex.Message",
                    code);
                Assert.False(Regex.IsMatch(code,
                    @"MessageBox\.Show\([^;]*\{\s*ex\.Message\s*\}",
                    RegexOptions.Singleline),
                    $"{file}: raw ex.Message in MessageBox");
                Assert.True(
                    code.Contains("ArabicError.Format(")
                    || code.Contains("ArabicError.Show("),
                    $"{file}: ArabicError expected");
            }
            // جسم رد خدمة AI الخام لا يُعرض
            string aiSettings = S("Views/Settings/AISettingsWindow.xaml.cs");
            Assert.DoesNotContain("{genBody}", aiSettings);
            Assert.DoesNotContain("\\n{body}", aiSettings);
        }

        [Fact]
        public void ContractDoc_DocumentsRouteRequestForW1()
        {
            string doc = S("docs/shell-w6-wire-contract.md");
            Assert.Contains("RouteRequested", doc);
            Assert.Contains("HomeRouteRequest", doc);
            Assert.Contains("RouteKey", doc);
            Assert.Contains("Parameters", doc);
            foreach (string route in new[]
                     {
                         "reports-center", "cashflow-forecast",
                         "export-audit", "audit-trail",
                         "client-excel-files", "employees", "settings",
                         "manage-template-placeholders", "ai-chat",
                         "merge-conflicts", "dbPath", "intent=add",
                         "section=cloudSync"
                     })
            {
                Assert.Contains(route, doc);
            }
            Assert.Contains("dirtySource", doc);
            Assert.Contains("OnShellRefresh(parameters)", doc);
            Assert.Contains("ما بقي مصنفًا", doc);
        }
    }
}
