using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// W1-final فوق دمج W1–W6 (d94806b): إلزاميات المشرف ب
    /// بند 2 وعقد W6 §4 حرفيًا — قلب التدفق/التدقيقين إلى
    /// Hosted، RouteRequested لكل محتوى W6،
    /// dirtySource/OnShellDispose للإعدادات وAIChat وعناصر
    /// القوالب والفرعيات، OnShellRefresh عند تغير المعامل،
    /// توحيد أسماء مسارات W4، فلترة «إضافة سريعة» بـ
    /// FilterPinned، cleanup العملاء/الأرصدة بـOnShellDispose،
    /// وتطابق HomeRouteKeys مع السجل. لا وجهة كلاسيكية باقية.
    /// </summary>
    public class ShellFinalW1Tests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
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
        private static string Read(params string[] parts) =>
            ReadPartialAware(RepoRoot(), parts);

        private static string Factory => Read(
            "Services", "Navigation", "ShellRouteFactory.cs");
        private static string ShellWindow => Read(
            "Views", "Shell", "ShellWindow.xaml.cs");

        private static string Section(
            string source, string start, string end)
        {
            int from = source.IndexOf(start, StringComparison.Ordinal);
            int to = source.IndexOf(end, StringComparison.Ordinal);
            Assert.True(from >= 0 && to > from, start);
            return source.Substring(from, to - from);
        }

        // ---------- 1) قلب الثلاثة إلى Hosted ----------

        [Fact]
        public void CashFlowAndAuditsAndDashboard_Hosted_NoClassicWindow()
        {
            foreach (string key in new[]
                     {
                         ShellRoutes.CashFlowForecast,
                         ShellRoutes.ExportAudit,
                         ShellRoutes.AuditTrail
                     })
            {
                ShellRoute route = ShellRouteRegistry.Find(key)!;
                Assert.Equal(ShellRouteKind.Hosted, route.Kind);
            }
            // صلاحياتها كما هي بلا تغيير دلالة
            ShellRoute cash = ShellRouteRegistry.Find(
                ShellRoutes.CashFlowForecast)!;
            Assert.Equal(AppPermission.ViewReports, cash.Permission);
            Assert.Equal(AppPermission.ViewFinancialRecords,
                cash.AdditionalPermission);
            Assert.Equal(AppPermission.ViewExportAudit,
                ShellRouteRegistry.Find(ShellRoutes.ExportAudit)!
                    .Permission);
            Assert.Equal(AppPermission.ViewExportAudit,
                ShellRouteRegistry.Find(ShellRoutes.AuditTrail)!
                    .Permission);

            Assert.Equal(ShellRouteKind.Hosted,
                ShellRouteRegistry.Find(ShellRoutes.Dashboard)!.Kind);

            // تُبنى في المصنع من محتوى W6 المستخرج، وتُغلَّف
            // جاهزة من غلافها، ولها مسار من نوعها
            foreach (string content in new[]
                     {
                         "CashFlowForecastWindowContent",
                         "ExportAuditWindowContent",
                         "AuditTrailWindowContent"
                     })
            {
                Assert.Contains("new " + content + "()", Factory);
                Assert.Contains(content, Factory);
            }
            // نافذة الـShell تفوّض التغليف واشتقاق المسار
            // للمصنع بدل تكرار خريطة الأنواع فيها.
            Assert.Contains(
                "ShellRouteFactory.WrapExistingContent", ShellWindow);
            Assert.Contains(
                "ShellRouteFactory.RouteKeyForContent", ShellWindow);
            Assert.DoesNotContain("CreateLegacyWindow", Factory);
            Assert.DoesNotContain("new DashboardPage()", Factory);

            // الأنواع الجديدة (مساعدة/حول/إعدادات AI/تعارضات)
            // في التغليف والمسار والمحتوى الجاهز، وتبقى
            // حوارات بنافذتها نفسها عند الاعتراض
            foreach (string content in new[]
                     {
                         "HelpWindowContent", "AboutWindowContent",
                         "AISettingsWindowContent",
                         "MergeConflictsWindowContent"
                     })
            {
                Assert.Contains(content, Factory);
            }
            Assert.Contains("ShellRouteKind.Dialog", ShellWindow);
        }

        // ---------- 2) RouteRequested لكل محتوى W6 ----------

        [Fact]
        public void RouteRequested_SubscribedForEveryW6ContentAndPage()
        {
            string wire = Section(ShellWindow,
                "private void WireContentEvents",
                "private void WireW6PageEvents");
            // محتوى W6 المستخرج كله عبر قاعدته المشتركة
            Assert.Contains("case ReportsAdminContentBase reports:", wire);
            Assert.Contains("reports.RouteRequested +=", wire);
            Assert.DoesNotContain("WindowNavigationRequested", wire);
            Assert.Contains("reports.CloseRequested +=", wire);
            // صفحات W6: إعدادات وAIChat وعناصر قوالب وفرعيات
            foreach (string page in new[]
                     {
                         "SettingsPage", "AIChatPage",
                         "ManageTemplatePlaceholdersPage",
                         "MaterialPricesPage", "ManageEngineersPage",
                         "ManageLicenseCostsPage",
                         "ManageClientModelsPage"
                     })
                Assert.Contains("case " + page + " ", wire);
            // كل صفحة تشترك في حدثي المسار والإغلاق بمسار واحد
            string pageWire = Section(ShellWindow,
                "private void WireW6PageEvents",
                "private void OnW4RouteRequested");
            Assert.Contains("subscribeRoute(", pageWire);
            Assert.Contains("NavigateHomeRouteAsync(request)", pageWire);
            Assert.DoesNotContain("subscribeWindow(", pageWire);
            Assert.Contains("subscribeClose(", pageWire);
            Assert.Equal(7, wire.Split(
                new[] { "WireW6PageEvents(" },
                StringSplitOptions.None).Length - 1);

            // وW4/W5 مشترك فيهما أيضًا فلا نافذة موازية
            foreach (string content in new[]
                     {
                         "AccountsContent", "TreasuryPage",
                         "SuppliersContent", "PurchaseInvoicesContent",
                         "SupplierPaymentsContent",
                         "SupplierAccountStatementContent",
                         "OfficeAccountsContent",
                         "TreasuryHistoryContent", "PartnersContent"
                     })
                Assert.Contains("case " + content + " ", wire);
            foreach (string content in new[]
                     {
                         "SiteManagementContent",
                         "SiteProjectDetailsContent",
                         "SiteTemplatesContent", "SiteReportsContent",
                         "WorkflowDashboardContent",
                         "WorkflowDetailsContent", "TodoPage"
                     })
                Assert.Contains("case " + content + " ", wire);
            Assert.Contains("args.Handled = true", ShellWindow);
        }

        // ---------- 3) dirtySource/OnShellDispose لصفحات W6 ----------

        [Fact]
        public void W6Pages_PassDirtySourceAndOnShellDispose()
        {
            // مساعد الصفحات يفرض العقدين بنوعه: مصدر اتساخ
            // كامل ودورة حياة بتنظيف نهائي
            Assert.Contains(
                "where T : Page, IShellPageLifecycle, IShellDirtySource",
                Factory);
            Assert.Contains("return Lifecycle(page, page, page);", Factory);
            // مساعد دورة الحياة يمرر الاثنين حرفيًا
            string lifecycle = Section(Factory,
                "private static ShellHostedContent Lifecycle(",
                "private static ShellHostedContent Todo(");
            Assert.Contains("cleanup: lifecycle.OnShellDispose", lifecycle);
            Assert.Contains("dirtySource: dirtySource", lifecycle);
            Assert.Contains("OnShellRefresh(parameters)", lifecycle);
            // محتوى W6 المستخرج بمصدره الكامل لا حالة اتساخ فقط
            Assert.Contains("return Lifecycle(content, content, content);",
                Factory);
            // الإعدادات وAIChat وعناصر القوالب والفرعيات
            // تُبنى كلها بمساعد الصفحات لا بتغليف عارٍ
            foreach (string page in new[]
                     {
                         "new SettingsPage(", "new AIChatPage()",
                         "new ManageTemplatePlaceholdersPage()",
                         "new MaterialPricesPage()",
                         "new ManageEngineersPage()",
                         "new ManageLicenseCostsPage()",
                         "new ManageClientModelsPage()"
                     })
                Assert.Contains(page, Factory);
            Assert.DoesNotContain("Wrap(new MaterialPricesPage())", Factory);
            Assert.DoesNotContain("hasUnsavedChanges:", Factory);
            Assert.DoesNotContain("OnHostClosing", Factory);
        }

        // ---------- 4) OnShellRefresh عند تغير المعامل ----------

        private sealed class FakeDirtySource : IUnsavedChangesSource
        {
            public bool HasUnsavedChanges => true;
            public string UnsavedChangesTitle => "صفحة اختبار";
            public Task<bool> SaveUnsavedChangesAsync() =>
                Task.FromResult(true);
            public void DiscardUnsavedChanges()
            {
            }
        }

        [Fact]
        public void HostedContent_RefreshWithParametersAndCleanupOnce()
        {
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    NavigationParameters? seen = null;
                    int cleanups = 0;
                    var dirty = new FakeDirtySource();
                    var hosted = new ShellHostedContent(
                        new System.Windows.Controls.UserControl(),
                        cleanup: () => cleanups++,
                        dirtySource: dirty,
                        refreshWithParameters: parameters =>
                        {
                            seen = parameters;
                            return Task.CompletedTask;
                        });
                    Assert.True(hosted.HasParameterRefresh);
                    Assert.Same(dirty, hosted.DirtySource);
                    Assert.True(hosted.HasUnsavedChanges);
                    Assert.Equal("صفحة اختبار", hosted.UnsavedTitle);

                    var parameters = NavigationParameters.Of(
                        ShellParameterKeys.Section, "cloudSync");
                    hosted.RefreshAsync(parameters)
                        .GetAwaiter().GetResult();
                    Assert.Same(parameters, seen);

                    hosted.Cleanup();
                    hosted.Cleanup();
                    Assert.Equal(1, cleanups);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null)
                throw new InvalidOperationException(
                    "فشل عقد المحتوى المستضاف", failure);
        }

        [Fact]
        public async Task ParameterChange_ReachesActivation_AlreadyThereIntentSectionRefresh()
        {
            // تغير المعامل لنفس الوجهة ليس «أنت هنا»: يصل
            // التفعيل بالمعاملات الجديدة
            var activated = new List<NavigationParameters>();
            var service = new ShellNavigationService(
                route => ShellRouteRegistry.CanAccess(
                    UserRole.Manager, route),
                route => ShellRouteRegistry.DeniedReason(
                    UserRole.Manager, route),
                () => Task.FromResult(true),
                (route, parameters, cached) =>
                {
                    activated.Add(parameters);
                    return Task.FromResult<object?>(new object());
                },
                (route, content) => { });
            await service.NavigateAsync(ShellRoutes.Employees,
                NavigationParameters.Of(ShellParameterKeys.EmployeeId, 3));
            NavigationResult changed = await service.NavigateAsync(
                ShellRoutes.Employees,
                NavigationParameters.Of(ShellParameterKeys.EmployeeId, 7));
            Assert.Equal(NavigationOutcome.Navigated, changed.Outcome);
            Assert.Equal(7, activated[1].GetInt(
                ShellParameterKeys.EmployeeId));
            NavigationResult same = await service.NavigateAsync(
                ShellRoutes.Employees,
                NavigationParameters.Of(ShellParameterKeys.EmployeeId, 7));
            Assert.Equal(NavigationOutcome.AlreadyThere, same.Outcome);

            // التفعيل يمرر المعاملات، و«أنت هنا» بنية/قسم
            // يحدّث النسخة الحالية بـOnShellRefresh
            Assert.Contains("hosted.RefreshAsync(parameters)", ShellWindow);
            string already = Section(ShellWindow,
                "private async Task RefreshAlreadyThereAsync",
                "private void ExecuteIntentOnCurrent");
            Assert.Contains("ShellParameterKeys.Intent", already);
            Assert.Contains("ShellParameterKeys.Section", already);
            Assert.Contains("hosted.HasParameterRefresh", already);
            Assert.Contains("hosted.RefreshAsync(", already);
        }

        // ---------- 5) توحيد أسماء مسارات W4 ----------

        [Fact]
        public void W4RouteNames_UnifiedWithRegistryEverywhere()
        {
            Assert.Equal(ShellRoutes.SiteProject, W4RouteKeys.SiteProject);
            Assert.Equal(ShellRoutes.SiteTemplates,
                W4RouteKeys.SiteTemplates);
            Assert.Equal(ShellRoutes.WorkflowDetails,
                W4RouteKeys.WorkflowDetails);
            Assert.Equal("site-project", W4RouteKeys.SiteProject);
            Assert.Equal("site-templates", W4RouteKeys.SiteTemplates);
            Assert.Equal("workflow-details", W4RouteKeys.WorkflowDetails);
            // كل مفتاح W4 وجهة مسجلة فعلًا
            foreach (FieldInfo field in typeof(W4RouteKeys)
                         .GetFields(BindingFlags.Public
                                    | BindingFlags.Static))
            {
                string key = (string)field.GetValue(null)!;
                Assert.NotNull(ShellRouteRegistry.Find(key));
            }
            // لا اسم قديم في أي كود/وثيقة/اختبار (تُبنى
            // الأسماء القديمة ديناميكيًا حتى لا يطابق هذا
            // الملف نفسه)
            string[] oldNames =
            {
                "sites" + "/project", "sites" + "/templates",
                "workflow" + "/details"
            };
            string root = RepoRoot();
            foreach (string file in Directory.EnumerateFiles(
                         root, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".cs", StringComparison.Ordinal)
                                 || f.EndsWith(".md",
                                     StringComparison.Ordinal)
                                 || f.EndsWith(".xaml",
                                     StringComparison.Ordinal))
                     .Where(f => !f.Contains(
                                     Path.DirectorySeparatorChar + "obj"
                                     + Path.DirectorySeparatorChar)
                                 && !f.Contains(
                                     Path.DirectorySeparatorChar + "bin"
                                     + Path.DirectorySeparatorChar)
                                 && !f.Contains(
                                     Path.DirectorySeparatorChar + ".git"
                                     + Path.DirectorySeparatorChar)))
            {
                string text = File.ReadAllText(file);
                foreach (string oldName in oldNames)
                    Assert.DoesNotContain(oldName, text);
            }
        }

        // ---------- 6) فلترة «إضافة سريعة» ----------

        [Fact]
        public void QuickAdd_FilteredByFilterPinnedBeforeDisplay()
        {
            // مدير/محاسب: الأربعة؛ موظف ينشئ بلا فتح وجهات
            // مالية فيرى متابعة الموقع وحدها؛ مشاهد/لا دور: لا شيء
            Assert.Equal(4, SimpleAccountingAppNew.Views.Shell
                .ShellWindow.VisibleQuickAddActions(UserRole.Manager)
                .Count);
            Assert.Equal(4, SimpleAccountingAppNew.Views.Shell
                .ShellWindow.VisibleQuickAddActions(UserRole.Accountant)
                .Count);
            var employee = SimpleAccountingAppNew.Views.Shell
                .ShellWindow.VisibleQuickAddActions(UserRole.Employee);
            Assert.Equal(
                new[] { ShellRoutes.Sites },
                employee.Select(a => a.RouteKey).ToArray());
            Assert.Empty(SimpleAccountingAppNew.Views.Shell
                .ShellWindow.VisibleQuickAddActions(UserRole.Viewer));
            Assert.Empty(SimpleAccountingAppNew.Views.Shell
                .ShellWindow.VisibleQuickAddActions(null));

            // الفلترة بـFilterPinned قبل بناء عناصر القائمة
            string quickAdd = Section(ShellWindow,
                "private IEnumerable<MenuItem> QuickAddItems()",
                "internal static IEnumerable<(string Title");
            Assert.Contains("VisibleQuickAddActions(", quickAdd);
            Assert.Contains("HomeRouteAccess.FilterPinned(", quickAdd);
            Assert.Contains("AppPermission.Create", quickAdd);
        }

        // ---------- 7) cleanup العملاء/الأرصدة ----------

        [Fact]
        public void ClientsAndBalances_CleanupCallsOnShellDispose()
        {
            string clients = Section(Factory,
                "private static ShellHostedContent Clients(",
                "private static ShellHostedContent ClientBalances(");
            Assert.Contains(
                "Lifecycle(content, content, content)", clients);
            string balances = Section(Factory,
                "private static ShellHostedContent ClientBalances(\n            ClientsSummaryPageContent content)",
                "private static ShellHostedContent Sites(");
            Assert.Contains("Lifecycle(content, content)", balances);
            // مساعد دورة الحياة يربط cleanup بـOnShellDispose
            // نفسه، فلا OnHostLeaving وحده ولا ترك بلا تنظيف
            Assert.Contains("cleanup: lifecycle.OnShellDispose", Factory);
            Assert.DoesNotContain("content.OnHostLeaving", Factory);
        }

        // ---------- 8) تطابق HomeRouteKeys مع السجل ----------

        [Fact]
        public void HomeRouteKeys_MatchRegistryAndParameterKeys()
        {
            var parameterValues = typeof(ShellParameterKeys)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(f => (string)f.GetValue(null)!)
                .ToHashSet(StringComparer.Ordinal);
            foreach (FieldInfo field in typeof(HomeRouteKeys)
                         .GetFields(BindingFlags.Public
                                    | BindingFlags.Static))
            {
                string value = (string)field.GetValue(null)!;
                if (field.Name.StartsWith(
                        "Param", StringComparison.Ordinal))
                {
                    Assert.Contains(value, parameterValues);
                }
                else
                {
                    Assert.NotNull(ShellRouteRegistry.Find(value));
                }
            }
            // أسماء مختلفة لمفاتيح واحدة بعينها لا تتباعد
            Assert.Equal(ShellRoutes.ClientBalances,
                HomeRouteKeys.ClientsSummary);
            Assert.Equal(ShellRoutes.CashFlowForecast,
                HomeRouteKeys.CashFlow);
            Assert.Equal(ShellRoutes.Workflow,
                HomeRouteKeys.LicensesWorkflow);
            Assert.Equal(ShellRoutes.ReportsCenter,
                HomeRouteKeys.Reports);
            Assert.Equal(ShellParameterKeys.WorkflowId,
                HomeRouteKeys.ParamWorkflowId);
            Assert.Equal(ShellParameterKeys.Intent,
                HomeRouteKeys.ParamIntent);
        }
    }
}
