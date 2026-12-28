using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// تحويل Shell لمسار W6 (تقارير/إدارة/إعدادات): كل شاشة رئيسية
    /// محتوى مستضاف بلا غلاف نافذة كلاسيكي، والحوارات المركزة
    /// (مساعدة/حول/إعدادات AI/تعارضات) تبقى نوافذ بمحتواها.
    /// فحص مصدري لما لا يُشغَّل دون واجهة ويندوز: الاستضافة والصلاحيات
    /// وحراس الاتساخ وعدم فقدان الأزرار/المعالجات.
    /// </summary>
    public class ShellW6HostingTests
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

        // الشاشة، مجلدها، منشئ الـwrapper كما كان قبل التحويل
        public static TheoryData<string, string, string> WindowScreens => new()
        {
            { "ReportsCenterWindow", "Views", "public ReportsCenterWindow()" },
            { "AdvancedReportsWindow", "Views", "public AdvancedReportsWindow()" },
            { "CustomReportWindow", "Views", "public CustomReportWindow()" },
            { "TreasuryReportsPage", "Views", "public TreasuryReportsPage()" },
            { "ExcelFilesPage", "", "public ExcelFilesPage(int clientId)" },
            { "BackupRestoreWindow", "Views", "public BackupRestoreWindow()" },
            { "MergeConflictsWindow", "Views", "public MergeConflictsWindow(string dbPath)" },
            { "HelpWindow", "Views", "public HelpWindow(Action<string> openScreen)" },
            { "AboutWindow", "", "public AboutWindow()" },
            { "AISettingsWindow", "Views/Settings", "public AISettingsWindow()" },
            { "EmployeesPage", "", "public EmployeesPage(int? preselectedEmployeeId = null)" },
            { "UserManagementPage", "", "public UserManagementPage()" },
            { "CashFlowForecastWindow", "Views", "public CashFlowForecastWindow()" },
            { "ExportAuditWindow", "Views", "public ExportAuditWindow()" },
            { "AuditTrailWindow", "Views", "public AuditTrailWindow()" },
        };

        private static string PathOf(string folder, string file) =>
            string.IsNullOrEmpty(folder) ? file : folder + "/" + file;

        [Theory]
        [MemberData(nameof(WindowScreens))]
        public void WindowScreen_ContentHostable_ClassicWrapperOnlyForDialogs(
            string screen, string folder, string wrapperCtor)
        {
            string contentXaml = Source(
                PathOf(folder, screen + "Content.xaml").Split('/'));
            string code = Source(
                PathOf(folder, screen + ".xaml.cs").Split('/'));

            // المحتوى بهوية أتمتة وRTL، بلا كروم نافذة. جذر XAML هو
            // قاعدة الاستضافة نفسها لا UserControl: الجذر يولّد partial
            // بقاعدته، فلو كان UserControl والكود يرث
            // ReportsAdminContentBase اختلفت القاعدتان (CS0263، كسر
            // Windows CI 51878767889 باثني عشر خطأ).
            Assert.StartsWith("<views:ReportsAdminContentBase",
                contentXaml.TrimStart('﻿', ' ', '\n'));
            Assert.Contains(
                "xmlns:views=\"clr-namespace:SimpleAccountingAppNew.Views\"",
                contentXaml);
            Assert.EndsWith("</views:ReportsAdminContentBase>",
                contentXaml.TrimEnd());
            Assert.DoesNotContain("<UserControl", contentXaml);
            Assert.DoesNotContain("</UserControl>", contentXaml);
            Assert.DoesNotContain("UserControl.Resources", contentXaml);
            if (contentXaml.Contains(".Resources>"))
                Assert.Contains("<views:ReportsAdminContentBase.Resources>",
                    contentXaml);
            Assert.Contains($"AutomationProperties.AutomationId=\"W6.{screen}\"",
                contentXaml);
            Assert.Contains("FlowDirection=\"RightToLeft\"", contentXaml);
            Assert.DoesNotContain("WindowStartupLocation", contentXaml);
            Assert.DoesNotContain("<Window.Resources>", contentXaml);

            bool focusedDialog = screen is "MergeConflictsWindow"
                or "HelpWindow" or "AboutWindow" or "AISettingsWindow";
            if (focusedDialog)
            {
                // الحوار المركز يبقى نافذة بنفس الاسم والمنشئ والعنوان
                string wrapperXaml = Source(
                    PathOf(folder, screen + ".xaml").Split('/'));
                string wrapper = Source(
                    PathOf(folder, screen + ".Wrapper.cs").Split('/'));
                Assert.StartsWith("<Window",
                    wrapperXaml.TrimStart('﻿', ' ', '\n'));
                Assert.Contains("Title=\"", wrapperXaml);
                Assert.Contains(wrapperCtor, wrapper);
                Assert.Contains("Content = HostedContent;", wrapper);
                Assert.Contains("HostedContent.Cleanup()", wrapper);
            }
            else
            {
                // وجهة مستضافة: لا غلاف نافذة كلاسيكي باقيًا
                Assert.False(File.Exists(Path.Combine(RepoRoot(),
                    PathOf(folder, screen + ".xaml"))));
                Assert.False(File.Exists(Path.Combine(RepoRoot(),
                    PathOf(folder, screen + ".Wrapper.cs"))));
            }

            // كود الشاشة نفسه صار محتوى على قاعدة الاستضافة
            Assert.Contains(
                $"public partial class {screen}Content : ReportsAdminContentBase",
                code);
            Assert.DoesNotContain(
                $"public partial class {screen} : Window", code);
        }

        [Theory]
        [MemberData(nameof(WindowScreens))]
        public void ContentXamlRoot_MatchesCodeBehindBase_NoCs0263(
            string screen, string folder, string wrapperCtor)
        {
            // قاعدة الكود وقاعدة الـpartial المولّد من XAML واحدة:
            // الكود يرث ReportsAdminContentBase، وجذر XAML هو النوع
            // نفسه بـxmlns يشير لnamespace القاعدة الفعلي، وx:Class
            // يطابق namespace الكود واسم المحتوى.
            string contentXaml = Source(
                PathOf(folder, screen + "Content.xaml").Split('/'));
            string code = Source(
                PathOf(folder, screen + ".xaml.cs").Split('/'));
            string baseCode = Source("Views", "ReportsAdminContentBase.cs");

            Assert.Contains("namespace SimpleAccountingAppNew.Views", baseCode);
            Assert.Contains(
                "public abstract class ReportsAdminContentBase : UserControl",
                baseCode);
            Assert.Contains(
                $"public partial class {screen}Content : ReportsAdminContentBase",
                code);

            Match root = Regex.Match(contentXaml.TrimStart('﻿', ' ', '\n'),
                @"^<(?<prefix>\w+):(?<type>\w+)\s+x:Class=""(?<cls>[^""]+)""");
            Assert.True(root.Success, $"{screen}: جذر XAML غير مقروء");
            Assert.Equal("ReportsAdminContentBase", root.Groups["type"].Value);
            string prefix = root.Groups["prefix"].Value;
            Assert.Contains(
                $"xmlns:{prefix}=\"clr-namespace:SimpleAccountingAppNew.Views\"",
                contentXaml);
            Assert.EndsWith($"</{prefix}:ReportsAdminContentBase>",
                contentXaml.TrimEnd());
            Assert.DoesNotContain("UserControl", contentXaml);

            Match ns = Regex.Match(code, @"(?m)^namespace\s+(?<ns>[\w.]+)");
            Assert.True(ns.Success, $"{screen}: namespace الكود غير مقروء");
            Assert.Equal(ns.Groups["ns"].Value + "." + screen + "Content",
                root.Groups["cls"].Value);
            _ = wrapperCtor;
        }

        [Theory]
        [InlineData("SettingsPage", "public SettingsPage(bool scrollToCloudSync = false)")]
        [InlineData("AIChatPage", "public AIChatPage()")]
        [InlineData("ManageTemplatePlaceholdersPage",
            "public ManageTemplatePlaceholdersPage()")]
        [InlineData("ManageEngineersPage", "public ManageEngineersPage()")]
        [InlineData("ManageLicenseCostsPage",
            "public ManageLicenseCostsPage()")]
        [InlineData("ManageClientModelsPage",
            "public ManageClientModelsPage()")]
        [InlineData("MaterialPricesPage", "public MaterialPricesPage()")]
        public void PageScreen_StaysPageWithSameHostingSurface(
            string screen, string ctor)
        {
            string xaml = Source(screen + ".xaml");
            string code = Source(screen + ".xaml.cs");
            // تبقى Page (عبر القاعدة): نقاط الدخول المستضافة الحالية
            // مكتوبة النوع Page في ملف W1. سطح الاستضافة موحّد في
            // ShellHostedPage بدل ملف *.Hosting.cs منسوخ لكل شاشة
            // (كانت السبعة متطابقة إلا اسم الصفحة)، فلا ملف منسوخ
            // يرجع، وجذر XAML هو القاعدة نفسها لا Page حتى لا
            // تختلف قاعدة الـpartial المولّد عن قاعدة الكود (CS0263).
            Assert.StartsWith("<views:ShellHostedPage",
                xaml.TrimStart('﻿', ' ', '\n'));
            Assert.Contains(
                "xmlns:views=\"clr-namespace:SimpleAccountingAppNew.Views\"",
                xaml);
            Assert.EndsWith("</views:ShellHostedPage>", xaml.TrimEnd());
            Assert.DoesNotContain("<Page", xaml);
            Assert.DoesNotContain("</Page", xaml);
            if (xaml.Contains(".Resources>"))
                Assert.Contains("<views:ShellHostedPage.Resources>", xaml);
            Assert.Contains($"AutomationProperties.AutomationId=\"W6.{screen}\"", xaml);
            Assert.Contains(
                $"public partial class {screen} : ShellHostedPage", code);
            Assert.False(File.Exists(Path.Combine(RepoRoot(),
                screen + ".Hosting.cs")));
            // حالة الاتساخ تعريف الشاشة نفسها، بـoverride إجباري
            // لأنها مجرّدة في القاعدة: دونها يقرأ حارس المغادرة
            // قيمة القاعدة لا الشاشة عبر إرسال الواجهة.
            Assert.Contains("public override bool HasUnsavedChanges", code);
            string hosting = Source("Views", "ShellHostedPage.cs");
            Assert.Contains(
                "public abstract class ShellHostedPage : Page,", hosting);
            Assert.Contains("IShellPageLifecycle, IShellDirtySource",
                hosting);
            Assert.Contains("ReportsAdminContentBehavior _hosting", hosting);
            Assert.Contains("public bool IsShellHosted", hosting);
            Assert.Contains(
                "public abstract bool HasUnsavedChanges { get; }",
                hosting);
            Assert.DoesNotContain("WindowNavigationRequested", hosting);
            Assert.Contains(ctor, code);
            // صفحات الإعدادات الفرعية ترجع بمسار Shell/إطار الإعدادات
            if (screen is "SettingsPage" or "AIChatPage"
                or "ManageTemplatePlaceholdersPage")
                Assert.DoesNotContain("NavigationService.", code);
        }

        [Fact]
        public void Base_HidesChromeOnlyWhenShellHosted_NeverClosesShellOnDeny()
        {
            string code = Source("Views", "ReportsAdminContentBase.cs");
            Assert.Contains("public bool IsShellHosted", code);
            Assert.Contains("RegisterShellChrome", code);
            Assert.Contains("Visibility.Collapsed", code);
            // رفض الصلاحية داخل Shell يستبدل المحتوى ولا يغلق المضيف
            Assert.Contains("ShowPermissionDeniedContent", code);
            Assert.Contains("GuardWindowPermissionOnLoad", code);
            Assert.Contains("GuardPagePermissionOnLoad", code);
            // تنقّل المحتوى المستضاف بطلب مسار فقط
            Assert.DoesNotContain("WindowNavigationRequested", code);
            Assert.Contains("RouteRequested", code);
            Assert.Contains("CloseRequested", code);
            Assert.Contains("public virtual bool HasUnsavedChanges", code);
            Assert.Contains("public virtual void RefreshOnActivate()", code);
            Assert.Contains("public virtual void OnHostClosing()", code);
        }

        [Fact]
        public void ChromeVisibility_RestoresAuthoredBinding_NotParentBindingOnBase()
        {
            // إخفاء الكروم داخل Shell يكتب Collapsed فوق القيمة
            // المحلية، فالخروج من الاستضافة يجب أن يعيد ما التُقط
            // عند التسجيل حرفيًا: ربطًا كان أو قيمة أو غياب قيمة.
            // ParentBinding على BindingExpression لا على قاعدتها
            // (CS1061 كسر Windows CI 51879452542)، وللربط المتعدد/
            // ذي الأولوية تعبيراهما الخاصان.
            string code = Source("Views", "ReportsAdminContentBase.cs");

            // الالتقاط عند التسجيل من القيمة المحلية كما كُتبت
            Assert.Contains(
                "element.ReadLocalValue(UIElement.VisibilityProperty)", code);
            Assert.Contains("element.Visibility = Visibility.Collapsed;", code);

            // استعادة كل نوع ربط من تعبيره الخاص
            Assert.Contains("original is BindingExpression binding", code);
            Assert.Contains("binding.ParentBinding", code);
            Assert.Contains("original is MultiBindingExpression multiBinding",
                code);
            Assert.Contains("multiBinding.ParentMultiBinding", code);
            Assert.Contains(
                "original is PriorityBindingExpression priorityBinding", code);
            Assert.Contains("priorityBinding.ParentPriorityBinding", code);
            Assert.Contains("BindingOperations.SetBinding(", code);

            // لا رجوع لقراءة ParentBinding من متغير بنوع القاعدة
            Assert.DoesNotContain("is BindingExpressionBase binding", code);
            Assert.False(Regex.IsMatch(code,
                @"BindingExpressionBase\s+\w+\s*\)[^}]*\.ParentBinding",
                RegexOptions.Singleline),
                "ParentBinding must not be read off BindingExpressionBase");

            // القيمة العادية تُعاد كما هي، وغيابها يمسح المحلي
            Assert.Contains("original != DependencyProperty.UnsetValue", code);
            Assert.Contains(
                "element.SetValue(UIElement.VisibilityProperty, original);",
                code);
            Assert.Contains(
                "element.ClearValue(UIElement.VisibilityProperty);", code);
        }

        [Theory]
        // شاشات ذات كروم مكرر: الرئيسية/الخروج تُسجَّل للإخفاء
        // داخل Shell
        [InlineData("Views/AdvancedReportsWindow.xaml.cs", "HomeButton")]
        [InlineData("ExcelFilesPage.xaml.cs", "HomeButton")]
        [InlineData("Views/BackupRestoreWindow.xaml.cs", "HomeButton")]
        [InlineData("ManageTemplatePlaceholdersPage.xaml.cs", "HomeButton")]
        [InlineData("EmployeesPage.xaml.cs", "BottomExitButton")]
        [InlineData("UserManagementPage.xaml.cs", "HomeButton")]
        [InlineData("Views/ReportsCenterWindow.xaml.cs", "HomeButton")]
        [InlineData("SettingsPage.xaml.cs", "HomeButton")]
        [InlineData("AIChatPage.xaml.cs", "ExitButton")]
        public void DuplicatedChrome_RegisteredForShellHiding(
            string relativePath, string chromeName)
        {
            string code = Source(relativePath.Split('/'));
            Assert.Contains("RegisterShellChrome(", code);
            Assert.Contains(chromeName, code);
        }

        [Theory]
        // حراس الصلاحية بقوا على نفس الصلاحيات بعد التحويل
        [InlineData("Views/BackupRestoreWindow.xaml.cs",
            "GuardWindowPermissionOnLoad(AppPermission.Backup)")]
        [InlineData("UserManagementPage.xaml.cs",
            "GuardWindowPermissionOnLoad(AppPermission.ManageUsers)")]
        [InlineData("Views/Settings/AISettingsWindow.xaml.cs",
            "GuardWindowPermissionOnLoad(AppPermission.ManageSettings)")]
        [InlineData("SettingsPage.xaml.cs",
            "GuardPagePermissionOnLoad(AppPermission.ManageSettings)")]
        [InlineData("ManageTemplatePlaceholdersPage.xaml.cs",
            "GuardPagePermissionOnLoad(AppPermission.ManageSettings)")]
        [InlineData("EmployeesPage.xaml.cs",
            "GuardWindowPermissionOnLoad(AppPermission.ManageEmployees)")]
        [InlineData("Views/CustomReportWindow.xaml.cs",
            "AppPermission.ViewReports")]
        [InlineData("ExcelFilesPage.xaml.cs", "AppPermission.Print")]
        public void PermissionGuards_Preserved(string relativePath, string guard)
        {
            Assert.Contains(guard, Source(relativePath.Split('/')));
        }

        [Fact]
        public void DirtyGuards_ExposedWithoutChangingSavePaths()
        {
            // العاملون: حارس اتساخ المحتوى نفسه
            string employees = Source("EmployeesPage.xaml.cs");
            Assert.Contains("public override bool HasUnsavedChanges => _dirty.IsDirty;",
                employees);
            Assert.Contains("AttachStandaloneDirtyGuard", employees);
            Assert.Contains("DirtyTracking.Attach(window, _dirty);", employees);
            Assert.Contains("UnsavedChangesGuard.Register(window, this);", employees);
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "EmployeesPage.Wrapper.cs")));

            // عناصر القوالب: بقيت Page عبر ShellHostedPage؛
            // محررها القائم هو
            // مصدر الاتساخ، وحارسها الداخلي عند الرجوع/الرئيسية كما
            // كان، والكشف للمضيف يقرأ الحالة نفسها
            string placeholders = Source("ManageTemplatePlaceholdersPage.xaml.cs");
            Assert.Contains(
                "public partial class ManageTemplatePlaceholdersPage : ShellHostedPage",
                placeholders);
            Assert.Contains(
                "public override bool HasUnsavedChanges => EditorIsDirty;",
                placeholders);
            Assert.Contains(
                "_editorMode != EditorMode.None && EditorValues() != _editorSnapshot;",
                placeholders);
            Assert.Contains("private bool ConfirmDiscardIfDirty()", placeholders);
            Assert.Contains("if (!ConfirmDiscardIfDirty()) return;", placeholders);
            Assert.Contains(
                "if (!EditorIsDirty)",
                Source("ManageTemplatePlaceholdersPage.xaml.cs"));

            // الإعدادات/المستخدمون/فلاتر التقرير المخصص: كشف فقط
            Assert.Contains("EnableDirtyTracking(", Source("SettingsPage.xaml.cs"));
            Assert.Contains("EnableDirtyTracking();",
                Source("UserManagementPage.xaml.cs"));
            Assert.Contains("EnableDirtyTracking();",
                Source("Views", "CustomReportWindow.xaml.cs"));

            // المساعد: طلب جارٍ أو مسودة أو مرفقات غير مرسلة
            Assert.Contains("_isBusy",
                Source("AIChatPage.xaml.cs"));
            Assert.Contains("_attachedFiles.Count > 0",
                Source("AIChatPage.xaml.cs"));
        }

        [Fact]
        public void Reports_TotalsAndExportPathsUntouched()
        {
            // مصادر الإجماليات ومحركات التصدير/الطباعة كما هي حرفيًا
            Assert.Contains("AdvancedReportsReportBuilder.Compute(snapshot)",
                Source("Views", "AdvancedReportsWindow.xaml.cs"));
            Assert.Contains("CustomReportExportBuilder.Compute(LoadSnapshot(), filters)",
                Source("Views", "CustomReportWindow.xaml.cs"));
            Assert.Contains("FinancialSummaryService.NonCashMirrorTypes",
                Source("Views", "TreasuryReportsPage.xaml.cs"));
            foreach (string file in new[]
                     {
                         "Views/AdvancedReportsWindow.xaml.cs",
                         "Views/CustomReportWindow.xaml.cs",
                         "Views/TreasuryReportsPage.xaml.cs"
                     })
            {
                string code = Source(file.Split('/'));
                Assert.Contains("ExportService.TabularFormats", code);
                Assert.Contains("ReportPrintHelper.ShowPrintWindow(document, HostWindow)",
                    code);
                // السياق المشترك يُقرأ عند كل استعمال ولا يُصرَّف
                // عند إغلاق الشاشة حتى لا يُكسر عمل شاشة تالية
                Assert.Contains(
                    "private AppDbContext _context => DbContextManager.GetSharedContext();",
                    code);
                Assert.DoesNotContain(
                    "DbContextManager.DisposeSharedContext();", code);
            }
            // خطة 4 مهمة 37: مركز التقارير يستضيف نفس
            // الأسطح العشرة تبويبات داخله من كتالوج
            // المحرك، لا بطاقات تفتح صفحات منفصلة.
            string center = Source("Views", "ReportsCenterWindow.xaml.cs");
            Assert.Contains("ReportSurfaceCatalog.VisibleFor", center);
            Assert.Contains("ShellRouteFactory.CreateHostedContent", center);
            string catalog = Source(
                "Services", "Plan4", "Reports",
                "ReportSurfaceCatalog.cs");
            foreach (string target in new[]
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
                         "ShellRoutes.AuditTrail"
                     })
            {
                Assert.Contains(target, catalog);
            }
        }

        [Fact]
        public void StaticApis_LiveOnContent_FocusedDialogWrappersKept()
        {
            Assert.Contains("internal static List<Employee> FilterEmployees(",
                Source("EmployeesPage.xaml.cs"));
            Assert.Contains(
                "MergeConflictsWindowContent.FormatDisplayValue(value, fieldName)",
                Source("Views", "MergeConflictsWindow.Wrapper.cs"));
            Assert.Contains("get => HostedContent.Version;",
                Source("AboutWindow.Wrapper.cs"));
        }

        [Theory]
        [InlineData("Views/ReportsCenterWindow.xaml.cs",
            "NavigateToRoute(ShellRoutes.Home);")]
        [InlineData("Views/CustomReportWindow.xaml.cs",
            "NavigateToRoute(ShellRoutes.ReportsCenter);")]
        [InlineData("Views/CustomReportWindow.xaml.cs",
            "NavigateToRoute(ShellRoutes.Home);")]
        [InlineData("Views/AdvancedReportsWindow.xaml.cs",
            "NavigateToRoute(ShellRoutes.ReportsCenter);")]
        [InlineData("Views/AdvancedReportsWindow.xaml.cs",
            "NavigateToRoute(ShellRoutes.Home);")]
        [InlineData("Views/TreasuryReportsPage.xaml.cs",
            "NavigateToRoute(ShellRoutes.ReportsCenter);")]
        [InlineData("Views/TreasuryReportsPage.xaml.cs",
            "NavigateToRoute(ShellRoutes.Home);")]
        public void ReportNavigationHandlers_RequestHostedRouteOnly(
            string relativePath, string navigation)
        {
            string code = Source(relativePath.Split('/'));
            Assert.Contains(navigation, code);
            Assert.DoesNotContain("new HomePage()", code);
            Assert.DoesNotContain("new ReportsCenterWindow()", code);
        }

        [Fact]
        public void NoW6OwnedSource_UsesExpressionBodiedStatement()
        {
            // كل ملفات إنتاج W6 (المحتوى وأغلفة الحوارات والاستضافة
            // والقاعدة): لا جسم تعبيري يبدأ بجملة (if/for/try/return…)
            // فهي صياغة غير صالحة في C#. التعبيرات السليمة
            // (=> throw/await/new/استدعاء) واللامبدات ذات الكتلة
            // (() => { … }) لا يمسّها هذا الفحص.
            string[] codeFiles =
            {
                "AIChatPage.xaml.cs",
                "AboutWindow.Wrapper.cs", "AboutWindow.xaml.cs",
                "EmployeesPage.xaml.cs",
                "ExcelFilesPage.xaml.cs",
                "ManageTemplatePlaceholdersPage.xaml.cs",
                "ManageEngineersPage.xaml.cs",
                "ManageLicenseCostsPage.xaml.cs",
                "ManageClientModelsPage.xaml.cs",
                "MaterialPricesPage.xaml.cs",
                "SettingsPage.xaml.cs",
                "UserManagementPage.xaml.cs",
                "Views/AdvancedReportsWindow.xaml.cs",
                "Views/BackupRestoreWindow.xaml.cs",
                "Views/CustomReportWindow.xaml.cs",
                "Views/HelpWindow.Wrapper.cs", "Views/HelpWindow.xaml.cs",
                "Views/MergeConflictsWindow.Wrapper.cs",
                "Views/MergeConflictsWindow.xaml.cs",
                "Views/ReportsAdminContentBase.cs",
                "Views/ShellHostedPage.cs",
                "Views/ReportsCenterWindow.xaml.cs",
                "Views/Settings/AISettingsWindow.Wrapper.cs",
                "Views/Settings/AISettingsWindow.xaml.cs",
                "Views/TreasuryReportsPage.xaml.cs",
                "Views/CashFlowForecastWindow.xaml.cs",
                "Views/ExportAuditWindow.xaml.cs",
                "Views/AuditTrailWindow.xaml.cs"
            };
            const string invalidPattern =
                @"=>\s*(if|else|for|foreach|while|do|switch|try|catch|" +
                @"finally|lock|using|return|var|break|continue|goto|" +
                @"yield|fixed|unsafe)\b";
            foreach (string file in codeFiles)
            {
                string code = Source(file.Split('/'));
                Assert.False(Regex.IsMatch(code, invalidPattern),
                    $"{file}: expression-bodied statement (invalid C#)");
            }
        }

        [Fact]
        public void NoOwnedScreen_StillClosesOrNavigatesAsWindow()
        {
            string[] codeFiles =
            {
                "Views/ReportsCenterWindow.xaml.cs",
                "Views/AdvancedReportsWindow.xaml.cs",
                "Views/CustomReportWindow.xaml.cs",
                "Views/TreasuryReportsPage.xaml.cs",
                "ExcelFilesPage.xaml.cs",
                "SettingsPage.xaml.cs",
                "Views/BackupRestoreWindow.xaml.cs",
                "Views/MergeConflictsWindow.xaml.cs",
                "Views/HelpWindow.xaml.cs",
                "AboutWindow.xaml.cs",
                "AIChatPage.xaml.cs",
                "Views/Settings/AISettingsWindow.xaml.cs",
                "ManageTemplatePlaceholdersPage.xaml.cs",
                "EmployeesPage.xaml.cs",
                "UserManagementPage.xaml.cs",
                "ManageEngineersPage.xaml.cs",
                "ManageLicenseCostsPage.xaml.cs",
                "ManageClientModelsPage.xaml.cs",
                "MaterialPricesPage.xaml.cs",
                "Views/CashFlowForecastWindow.xaml.cs",
                "Views/ExportAuditWindow.xaml.cs",
                "Views/AuditTrailWindow.xaml.cs"
            };
            foreach (string file in codeFiles)
            {
                string code = Source(file.Split('/'));
                Assert.DoesNotContain("WindowStateService.Navigate(this,", code);
                Assert.DoesNotContain("ArabicError.Show(this,", code);
                Assert.DoesNotContain("GuardWindowOnLoad(this,", code);
                Assert.DoesNotContain("GuardPageOnLoad(this,", code);
                // إغلاق المحتوى يمر بـCloseHost لا Close() للنافذة
                Assert.DoesNotContain("=> Close();", code);
                // المحتوى ليس Window: مالك الحوارات وحارس الصلاحية
                // يأخذان HostWindow لا this (بقايا تحويل ظهرت بعد
                // إخفاء CS0263 لأخطاء الأعضاء التالية)
                Assert.DoesNotContain("Owner = this", code);
                Assert.False(Regex.IsMatch(code,
                    @"RequireOrWarn\([^;]*?,\s*this\s*\)",
                    RegexOptions.Singleline),
                    $"{file}: RequireOrWarn owner must be HostWindow");
            }

            // عنوانا المحتوى يصلان النافذة الحاملة عند Loaded
            Assert.Contains("HostWindow.Title = \"مرفقات الموظفين\";",
                Source("EmployeesPage.xaml.cs"));
            Assert.Contains("HostWindow.Title = _pendingWindowTitle;",
                Source("ExcelFilesPage.xaml.cs"));
        }

        [Fact]
        public void W6Xaml_XStaticReferences_ResolveToOwningType()
        {
            // استخراج المحتوى نقل الأعضاء الساكنة من اسم الشاشة
            // الأصلي إلى نوع المحتوى،
            // فبقي {x:Static local:TreasuryReportsPage.CurrentDate}
            // يشير لنوع لا يملك العضو وكسر البناء MC3011 (Windows CI
            // 51879886419). كل مرجع x:Static في XAML مملوك لـW6 يجب
            // أن يحلّ لنوع موجود في namespace البادئة ويملك العضو
            // ساكنًا/ثابتًا (أو يرثه من قاعدة) — لا اسم wrapper.
            var xamlFiles = WindowScreens
                .Select(row => PathOf((string)row[1], (string)row[0]))
                .SelectMany(screen => new[]
                    { screen + "Content.xaml" })
                .Concat(new[]
                {
                    "Views/MergeConflictsWindow.xaml",
                    "Views/HelpWindow.xaml", "AboutWindow.xaml",
                    "Views/Settings/AISettingsWindow.xaml"
                })
                .Concat(new[]
                {
                    "SettingsPage.xaml", "AIChatPage.xaml",
                    "ManageTemplatePlaceholdersPage.xaml"
                })
                .ToList();

            // تثبيت الحالة التي كسرت البناء بعينها
            string treasury = Source("Views", "TreasuryReportsPageContent.xaml");
            Assert.Contains(
                "{x:Static local:TreasuryReportsPageContent.CurrentDate}",
                treasury);
            Assert.DoesNotContain(
                "{x:Static local:TreasuryReportsPage.CurrentDate}", treasury);

            foreach (string file in xamlFiles)
            {
                string xaml = Source(file.Split('/'));
                var prefixes = Regex.Matches(xaml,
                        @"xmlns:(?<prefix>\w+)=""clr-namespace:(?<ns>[\w.]+)")
                    .ToDictionary(m => m.Groups["prefix"].Value,
                        m => m.Groups["ns"].Value);
                foreach (Match reference in Regex.Matches(xaml,
                             @"\{x:Static\s+(?<prefix>\w+):" +
                             @"(?<type>\w+)\.(?<member>\w+)\}"))
                {
                    string prefix = reference.Groups["prefix"].Value;
                    string type = reference.Groups["type"].Value;
                    string member = reference.Groups["member"].Value;
                    Assert.True(prefixes.TryGetValue(prefix, out string ns),
                        $"{file}: x:Static prefix '{prefix}' has no " +
                        "clr-namespace mapping");
                    Assert.True(
                        StaticMemberExists(ns, type, member,
                            new System.Collections.Generic.HashSet<string>()),
                        $"{file}: x:Static {prefix}:{type}.{member} does " +
                        $"not resolve to a static/const member of {ns}.{type}");
                }
            }
        }

        // ملفات إعلان النوع (partial) في namespace بعينه، ثم فحص
        // العضو ساكنًا/ثابتًا فيها أو في قواعد النوع تباعًا.
        private static bool StaticMemberExists(
            string ns, string type, string member,
            System.Collections.Generic.HashSet<string> visited)
        {
            if (!visited.Add(ns + "." + type))
                return false;
            bool typeFound = false;
            var bases = new System.Collections.Generic.List<string>();
            foreach (string path in Directory.EnumerateFiles(
                         RepoRoot(), "*.cs", SearchOption.AllDirectories))
            {
                string relative = path.Substring(RepoRoot().Length);
                if (relative.Contains("SimpleAccountingAppNew.Tests") ||
                    relative.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                    relative.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                    continue;
                string code = File.ReadAllText(path);
                if (!Regex.IsMatch(code,
                        @"(?m)^namespace\s+" + Regex.Escape(ns) + @"\b"))
                    continue;
                foreach (Match declaration in Regex.Matches(code,
                             @"\b(?<kind>class|struct|enum)\s+" +
                             Regex.Escape(type) +
                             @"\b(?:\s*:\s*(?<bases>[^{]+))?"))
                {
                    typeFound = true;
                    if (Regex.IsMatch(code,
                            @"\b(?:static|const)\s+[\w<>\[\],?.]+\s+" +
                            Regex.Escape(member) + @"\s*(=|;|\{|\(|=>)"))
                        return true;
                    // عضو enum حقل ساكن ضمنيًا بلا كلمة static
                    if (declaration.Groups["kind"].Value == "enum" &&
                        Regex.IsMatch(code,
                            @"(?m)^\s*" + Regex.Escape(member) +
                            @"\s*(=|,|})"))
                        return true;
                    if (declaration.Groups["bases"].Success)
                        bases.AddRange(declaration.Groups["bases"].Value
                            .Split(',')
                            .Select(b => b.Trim().Split('<')[0]
                                .Split('.').Last())
                            .Where(b => b.Length > 0));
                }
            }
            return typeFound && bases.Any(b =>
                StaticMemberExists(ns, b, member, visited));
        }

        [Fact]
        public void AutomationIds_OnOwnedButtons()
        {
            string[] contentXamls =
            {
                "Views/ReportsCenterWindowContent.xaml",
                "Views/AdvancedReportsWindowContent.xaml",
                "Views/CustomReportWindowContent.xaml",
                "Views/TreasuryReportsPageContent.xaml",
                "ExcelFilesPageContent.xaml",
                "SettingsPage.xaml",
                "Views/BackupRestoreWindowContent.xaml",
                "AIChatPage.xaml",
                "EmployeesPageContent.xaml",
                "UserManagementPageContent.xaml",
                "Views/CashFlowForecastWindowContent.xaml",
                "Views/ExportAuditWindowContent.xaml",
                "Views/AuditTrailWindowContent.xaml"
            };
            foreach (string file in contentXamls)
            {
                string xaml = Source(file.Split('/'));
                int buttons = Regex.Matches(xaml, "<Button\\b").Count;
                int ids = Regex.Matches(xaml,
                    "AutomationProperties.AutomationId=").Count;
                // كل زر بمعالج Click له هوية، إضافة لهوية المحتوى نفسه
                Assert.True(ids >= 2, $"{file}: {ids} automation ids");
                // مركز التقارير: هويات إضافية لشريط
                // التبويبات وتبويب المؤشرات (مهمة 37)
                int extra = file.Contains("ReportsCenter") ? 3 : 1;
                Assert.True(ids <= buttons + extra,
                    $"{file}: {ids} > {buttons}+{extra}");
            }
        }
    }
}
