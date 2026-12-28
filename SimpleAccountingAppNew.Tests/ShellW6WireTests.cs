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
    /// بلا احتياطي كلاسيكي، استخراج CashFlow/التدقيقين،
    /// ورسائل عربية بدل الخام. فحص مصدري على نمط اختبارات W6.
    /// </summary>
    public class ShellW6WireTests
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
                if (File.Exists(Path.Combine(dir.FullName,
                        "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        private static string Source(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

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
            Assert.DoesNotContain("NavigateToRouteOrClassicAction", code);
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
            // سطح الاستضافة موحّد في ShellHostedPage (كانت ملفات
            // *.Hosting.cs السبعة نسخًا حرفية)؛ الشاشة ترثه وتبقى
            // Page عبره، فعقدا دورة الحياة والاتساخ من القاعدة.
            string hosting = S("Views/ShellHostedPage.cs");
            Assert.Contains(
                "public abstract class ShellHostedPage : Page,",
                hosting);
            Assert.Contains("IShellPageLifecycle, IShellDirtySource",
                hosting);
            Assert.Contains("RouteRequested", hosting);
            Assert.Contains("ConfirmLeaveAsync(Window? owner)", hosting);
            Assert.Contains("SaveUnsavedChangesAsync()", hosting);
            Assert.Contains("DiscardUnsavedChanges()", hosting);
            Assert.False(File.Exists(Path.Combine(RepoRoot(),
                screen + ".Hosting.cs")));
            string code = S(screen + ".xaml.cs");
            Assert.Contains(
                $"public partial class {screen} : ShellHostedPage",
                code);
            Assert.Contains("ConfigureShellHosting(", code);
            Assert.Contains("public override bool HasUnsavedChanges", code);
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
                "EnableDirtyTracking(onDirty: MarkDirtyBoth);",
                employees);

            string excel = S("ExcelFilesPage.xaml.cs");
            Assert.Contains("ApplyShellParameters(", excel);
            Assert.Contains("ShellParameterKeys.ClientId", excel);
            Assert.Contains("public int SelectedClientId", excel);
            Assert.DoesNotContain("private readonly int _selectedClientId",
                excel);

            string settings = S("SettingsPage.xaml.cs");
            Assert.Contains("ShellParameterKeys.Section", settings);
            // المزامنة السحابية انتقلت لصفحة النسخ الاحتياطي
            Assert.DoesNotContain("\"cloudSync\"", settings);
            string backup = S("Views/BackupRestoreWindow.xaml.cs");
            Assert.Contains("\"cloudSync\"", backup);
            Assert.Contains("_pendingScrollToCloudSync", backup);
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
            // مهمة 37: مسارات الأسطح في كتالوج التبويبات،
            // والمركز يبني تبويباته منه ويستضيف محتواها.
            string catalog = S(
                "Services/Plan4/Reports/ReportSurfaceCatalog.cs");
            Assert.Contains("ReportSurfaceCatalog.VisibleFor", center);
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
                Assert.Contains(route,
                    route == "ShellRoutes.Home" ? center : catalog);
            }
            Assert.DoesNotContain("new CashFlowForecastWindow()", center);
            Assert.DoesNotContain("new AuditTrailWindow()", center);

            Assert.Contains("ShellRoutes.TreasuryHistory",
                S("Views/TreasuryReportsPage.xaml.cs"));
            Assert.Contains("ShellRoutes.Clients",
                S("ExcelFilesPage.xaml.cs"));
            Assert.Contains("ShellRoutes.ExportAudit",
                S("Views/AuditTrailWindow.xaml.cs"));

            string settings = S("SettingsPage.xaml.cs");
            foreach (string section in new[]
                     {
                         "\"manage-engineers\"",
                         "\"manage-license-costs\"",
                         "\"material-prices\"",
                         "\"manage-client-models\"",
                         "\"manage-template-placeholders\"",
                         "ShellRoutes.Home"
                     })
            {
                Assert.Contains(section, settings);
            }
            // فرعية داخل إطار الإعدادات، ورجوعها يغلق الفرعية
            Assert.Contains("OpenSubPage(subPage)", settings);
            Assert.Contains("SettingsFrame.Navigate(subPage)", settings);
            Assert.Contains("OnSubPageRouteRequested", settings);
            Assert.DoesNotContain("SettingsHomeNavigation", settings);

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
        public void ExtractedScreens_NoWrappers_StaticApisOnContent()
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
                Assert.False(File.Exists(Path.Combine(
                    RepoRoot(), "Views", screen + ".Wrapper.cs")));
                string code = S($"Views/{screen}.xaml.cs");
                Assert.Contains(
                    $"public partial class {screen}Content : ReportsAdminContentBase",
                    code);
                Assert.Contains("RefreshOnActivate()", code);
            }
            Assert.Contains("public static bool CanViewAuditLog(UserRole? role)",
                S("Views/ExportAuditWindow.xaml.cs"));
            Assert.Contains("public static bool CanViewAuditTrail(UserRole? role)",
                S("Views/AuditTrailWindow.xaml.cs"));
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
        public void EmployeesDirtyTracking_UnifiedArmDisarmMark()
        {
            string employees = S("EmployeesPage.xaml.cs");
            // كل مواضع التسليح/التصفير/التعليم عبر الموحّدات،
            // ولا _dirty مباشر خارج تعريفاتها وHasUnsavedChanges
            Assert.Contains("private void ArmDirty()", employees);
            Assert.Contains("private void DisarmDirty()", employees);
            Assert.Contains("private void MarkDirtyBoth()", employees);
            Assert.Equal(1, employees.Split("_dirty.Arm()").Length - 1);
            Assert.Equal(1, employees.Split("_dirty.Disarm()").Length - 1);
            Assert.Equal(1, employees.Split("_dirty.MarkDirty()").Length - 1);
            // حارس إعادة دخول: MarkTrackedDirty يعيد استدعاء onDirty
            Assert.Contains("_syncingDirty", employees);
            // تعبئة برمجية قبل التسليح تصفّر العلم المرافق،
            // ومسح النموذج معلّق التتبع
            Assert.Contains("ResetTrackedDirty();", employees);
            Assert.Contains(
                "using var suspension = SuspendDirtyTracking();",
                employees);
            // البحث/الفلتر مستبعدان بالاسم في تتبع الاتساخ
            string xaml = S("EmployeesPageContent.xaml");
            Assert.Contains("SearchEmployeesTextBox", xaml);
            Assert.Contains("EmployeeFilterComboBox", xaml);
            // إغلاق نهائي مرة واحدة مع فك الاشتراكات، وتمرير
            // للموظف المحدد عند التحميل بلا تراكم معالجات Loaded
            Assert.Contains("_hostClosingDone", employees);
            Assert.Contains("_scrollToOnLoad", employees);
            Assert.DoesNotContain(
                "Loaded += (_, _) => EmployeesListBox.ScrollIntoView",
                employees);
            // كتم جلسة بحث القوائم القابلة للبحث في التتبع المستضاف
            Assert.Contains(
                "SearchableComboBox.ShouldSuppressDirtyTracking(combo)",
                S("Views/ReportsAdminContentBase.cs"));
            // الافتراضي عند الإغلاق المباشر تنظيف كامل مرة واحدة
            Assert.Contains(
                "public virtual void OnHostClosing() => Cleanup();",
                S("Views/ReportsAdminContentBase.cs"));
        }

        [Fact]
        public void SaveDiscardContracts_SettingsUsersCustomAi()
        {
            // الإعدادات: عنوان صريح قبل بوابة الصلاحية، شاملة
            // الفرعية، وتحديث التفعيل لا يدهس متسخًا
            string settings = S("SettingsPage.xaml.cs");
            int configureAt = settings.IndexOf(
                "ConfigureShellHosting(", StringComparison.Ordinal);
            int guardAt = settings.IndexOf(
                "GuardPagePermissionOnLoad(AppPermission.ManageSettings)",
                StringComparison.Ordinal);
            Assert.True(configureAt >= 0 && configureAt < guardAt);
            Assert.Contains("unsavedTitle: \"الإعدادات\"", settings);
            Assert.Contains("await sub.SaveUnsavedChangesAsync()",
                settings);
            Assert.Contains("sub.DiscardUnsavedChanges()", settings);
            Assert.Contains("return !TrackedDirty || SaveSettings();",
                settings);

            // المستخدمون: حفظ بمسار الزر، تجاهل=إلغاء، وتعبئة
            // التحديد/التصفير برمجيًا لا تُوسّخ
            string users = S("UserManagementPage.xaml.cs");
            Assert.Contains("SetUnsavedChangesTitle(\"بيانات المستخدم\")",
                users);
            Assert.Contains("Task.FromResult(SaveUser())", users);
            Assert.Contains("CancelEdit();", users);
            Assert.Contains("using (SuspendDirtyTracking())", users);
            Assert.Contains(
                "public override void OnHostClosing() => Cleanup();",
                users);

            // المخصص: حفظ=إنشاء بالفلاتر، تجاهل=مسح افتراضي كامل
            // (قالب واسم)، وتحميل القوالب لا يُوسّخ التفعيل
            string custom = S("Views/CustomReportWindow.xaml.cs");
            Assert.Contains("SetUnsavedChangesTitle(\"التقرير المخصص\")",
                custom);
            Assert.Contains("bool generated = GenerateReport(showMessage: false);",
                custom);
            Assert.Contains("TemplatesComboBox.SelectedItem = null;",
                custom);
            Assert.Contains("TemplateNameTextBox.Text = string.Empty;",
                custom);

            // المساعد: الحفظ لا يدّعي حفظ مسودة (false وسبب عربي)،
            // التجاهل يلغي الطلب ويمسح المسودة والمرفقات ولا
            // يبقى متسخًا بطلب ملغي قيد فك الارتباط
            string ai = S("AIChatPage.xaml.cs");
            Assert.Contains("unsavedTitle: \"المساعد الذكي\"", ai);
            Assert.Contains("_requestDiscarded", ai);
            Assert.Contains("_aiService.CancelRequest();", ai);
            Assert.Contains("_attachedFiles.Clear();", ai);
            Assert.Contains("QuestionTextBox.Text = string.Empty;", ai);
        }

        [Fact]
        public void CashFlowAndAudits_HostedReadyContentSide()
        {
            string cash = S("Views/CashFlowForecastWindow.xaml.cs");
            // بوابة مركبة عند كل Loaded، عنوان/حفظ بلا استبعاد/
            // تجاهل إعادة تعبئة من القاعدة، تحديث لا يدهس متسخًا
            Assert.Contains("GuardPermissionOnLoad(", cash);
            Assert.Contains(
                "SetUnsavedChangesTitle(\"ضبط بند التدفق النقدي\")",
                cash);
            Assert.Contains("SaveSelected(exclude: false)", cash);
            Assert.Contains("private void FillSelectedItem()", cash);
            Assert.Contains("_suppressSelectionChanged", cash);
            Assert.Contains("if (!HasUnsavedChanges)", cash);
            // لا كروم رئيسية/خروج في المحتوى أصلًا فلا إخفاء لازم،
            // ولا غلاف نافذة كلاسيكي
            Assert.DoesNotContain("HomeButton",
                S("Views/CashFlowForecastWindowContent.xaml"));
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "Views", "CashFlowForecastWindow.Wrapper.cs")));

            foreach (string screen in new[]
                     { "ExportAuditWindow", "AuditTrailWindow" })
            {
                string code = S($"Views/{screen}.xaml.cs");
                // نظيفان: لا تتبع اتساخ، بوابة ViewExportAudit عند
                // كل Loaded، كروم مسجل يخفى مستضافًا، وطلب مسار موحد
                Assert.DoesNotContain("EnableDirtyTracking", code);
                Assert.Contains("AppPermission.ViewExportAudit", code);
                Assert.Contains(
                    "RegisterShellChrome(HomeButton, ExitButton)", code);
                Assert.Contains("NavigateToRoute(ShellRoutes.Home);", code);
                Assert.False(File.Exists(Path.Combine(
                    RepoRoot(), "Views", screen + ".Wrapper.cs")));
            }
            Assert.Contains("ShellRoutes.ExportAudit",
                S("Views/AuditTrailWindow.xaml.cs"));
            Assert.DoesNotContain("new ExportAuditWindow()",
                S("Views/AuditTrailWindow.xaml.cs"));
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
