using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// W1-wire: ربط تكامل الـShell بعد دمج W1–W6. يثبت أن
    /// الرئيسية هي HomeContentControl الحقيقي، وكل وجهة
    /// محوَّلة مستضافة بمحتواها، والنيات منفذة، ولا انعكاس
    /// لمعاملات العقود، ولا شكل كلاسيكي في السجل أو القائمة،
    /// والأدوار المقيدة لا ترى ولا
    /// تفتح ما لا صلاحية لها.
    /// </summary>
    public class ShellWireTests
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
        private static string LeaveGuard => Read(
            "Services", "Navigation", "ShellLeaveGuard.cs");

        // ---------- الرئيسية الحقيقية ----------

        [Fact]
        public void Home_IsRealHomeContentControlWiredToShell()
        {
            Assert.Contains("new HomeContentControl()", Factory);
            Assert.Contains("home.RefreshAsync()", Factory);
            Assert.Contains("home.RouteRequested", ShellWindow);
            Assert.Contains("home.NotificationBadgeChanged", ShellWindow);
            Assert.Contains("SetHostedHomeNotificationCount", ShellWindow);
            Assert.Contains("NavigateHomeRouteAsync", ShellWindow);
            // لا استخراج رئيسية كلاسيكية داخل Shell بعد اليوم
            Assert.DoesNotContain("ExtractHome", Factory);
            Assert.DoesNotContain("ExtractHome", ShellWindow);
            Assert.DoesNotContain("ExtractHome", LeaveGuard);
            Assert.DoesNotContain("HostedLegacyContent", ShellWindow);
        }

        // ---------- كل وجهة محوَّلة مستضافة بمحتواها ----------

        [Fact]
        public void EveryHostedRoute_HasExplicitFactoryContent()
        {
            foreach (ShellRoute route in ShellRouteRegistry.All.Where(
                         r => r.Kind == ShellRouteKind.Hosted))
            {
                string constant = "ShellRoutes." + ConstantName(route.Key);
                Assert.Contains(constant, Factory);
            }
            // محتوى الكتّاب الحقيقي باسمه، لا بديل ولا استخراج
            foreach (string content in new[]
                     {
                         "ClientsPageContent", "ClientsSummaryPageContent",
                         "ProfessionalContractsPage", "AccountsContent",
                         "SuppliersContent", "PurchaseInvoicesContent",
                         "SupplierPaymentsContent",
                         "SupplierAccountStatementContent",
                         "OfficeAccountsContent", "PartnersContent",
                         "TreasuryHistoryContent", "TreasuryPage",
                         "SiteManagementContent",
                         "SiteProjectDetailsContent",
                         "SiteTemplatesContent", "SiteReportsContent",
                         "WorkflowDashboardContent",
                         "WorkflowDetailsContent", "TodoPage",
                         "ReportsCenterWindowContent",
                         "AdvancedReportsWindowContent",
                         "CustomReportWindowContent",
                         "TreasuryReportsPageContent",
                         "EmployeesPageContent", "UserManagementPageContent",
                         "BackupRestoreWindowContent",
                         "CashFlowForecastWindowContent",
                         "ExportAuditWindowContent",
                         "AuditTrailWindowContent",
                         "ExcelFilesPageContent", "SettingsPage",
                         "AIChatPage", "ManageTemplatePlaceholdersPage",
                         "NotificationsPage", "HomeContentControl"
                     })
                Assert.Contains(content, Factory);
        }

        [Fact]
        public void HostedContracts_SetHostedRefreshCleanupAndGuard()
        {
            // عقد دورة الحياة الرسمي الواحد بأسمائه القائمة:
            // تحديث بالمعاملات وتنظيف نهائي ومصدر اتساخ كامل
            foreach (string contract in new[]
                     {
                         "SetHostedInShell(true)", "IsHostedInShell = true",
                         "IsShellHosted = true", "home.RefreshAsync()",
                         "OnShellRefresh(parameters)",
                         "lifecycle.OnShellDispose",
                         "dirtySource:", "refreshWithParameters:"
                     })
                Assert.Contains(contract, Factory);
            // أحداث الرجوع/التنقل من المحتوى مربوطة بالهيكل
            Assert.Contains("CloseRequested", ShellWindow);
            Assert.DoesNotContain("WindowNavigationRequested", ShellWindow);
            Assert.Contains("EventsWired", ShellWindow);
        }

        [Fact]
        public void DeepLinkParameters_ReachContentConstructors()
        {
            foreach (string parameter in new[]
                     {
                         "ShellParameterKeys.ClientId",
                         "ShellParameterKeys.SupplierId",
                         "ShellParameterKeys.InvoiceId",
                         "ShellParameterKeys.ExpenseId",
                         "ShellParameterKeys.EmployeeId",
                         "ShellParameterKeys.ProjectId",
                         "ShellParameterKeys.WorkflowId",
                         "ShellParameterKeys.ContractId",
                         "ShellParameterKeys.ContractSource",
                         "ShellParameterKeys.Section"
                     })
                Assert.Contains(parameter, Factory);
            // عنصر بعينه يفتح تفاصيله لا قائمته
            Assert.Contains("ShellRoutes.SiteProject", ShellWindow);
            Assert.Contains("ShellRoutes.WorkflowDetails", ShellWindow);
        }

        [Fact]
        public void Intents_ExecutedThroughRoutes()
        {
            // النيات تصل الصفحات بمعاملات OnShellRefresh
            // فتطبقها بمساراتها وصلاحياتها نفسها، لا تركيز
            // حقل/نقر زر بالاسم من المصنع
            Assert.Contains("ShellIntents.Add", Factory);
            Assert.Contains("ShellIntents.AddPayment", ShellWindow);
            Assert.Contains("OnShellRefresh(parameters)", Factory);
            Assert.DoesNotContain("TryNewShortcut()", Factory);
            Assert.DoesNotContain("AmountTextBox", Factory);
            Assert.DoesNotContain("AddNewPaymentButton", Factory);
            // والنية/القسم وأنت في الوجهة نفسها لا يُتجاهلان
            Assert.Contains("RefreshAlreadyThereAsync", ShellWindow);
            Assert.Contains("ExecuteIntentOnCurrent", ShellWindow);
        }

        [Fact]
        public void NoReflectionForContractParameters()
        {
            foreach (string source in new[] { Factory, ShellWindow, LeaveGuard })
            {
                Assert.DoesNotContain("BindingFlags", source);
                Assert.DoesNotContain("GetField(", source);
                Assert.DoesNotContain("EventHandlersStore", source);
            }
            // اعتراض التنقل القائم بمحتوى الحوار الجاهز نفسه
            Assert.Contains("ReadyContentOf", ShellWindow);
            Assert.Contains("WrapExistingContent", Factory);
            Assert.Contains("RouteKeyForContent", Factory);
        }

        // ---------- تنقل كل وجهة + أدوار مقيدة ----------

        private sealed class Harness
        {
            public UserRole? Role = UserRole.Manager;
            public bool AllowLeave = true;
            public int LeaveChecks;
            public readonly List<string> Activated = new();
            public readonly List<NavigationParameters> ActivatedParams = new();
            public bool FailActivation;
            public ShellNavigationService Service = null!;

            public Harness()
            {
                Service = new ShellNavigationService(
                    route => ShellRouteRegistry.CanAccess(Role, route),
                    route => ShellRouteRegistry.DeniedReason(Role, route),
                    () =>
                    {
                        LeaveChecks++;
                        return Task.FromResult(AllowLeave);
                    },
                    (route, parameters, cached) =>
                    {
                        if (FailActivation)
                            throw new InvalidOperationException("boom");
                        Activated.Add(route.Key);
                        ActivatedParams.Add(parameters);
                        return Task.FromResult<object?>(
                            cached ?? new object());
                    },
                    (route, content) => { });
            }
        }

        [Fact]
        public async Task Navigation_EveryDestinationForManager()
        {
            var h = new Harness();
            var hosted = ShellRouteRegistry.All.Where(r =>
                r.Kind == ShellRouteKind.Hosted).ToList();
            // صلاحيات المسؤول وحده (إدارة المستخدمين/الاستعادة)
            // محجوبة عن المدير قصدًا؛ كل وجهة غيرها تفتح.
            var adminOnly = hosted.Where(r =>
                PermissionService.IsAdminOnlyPermission(r.Permission)
                || (r.AdditionalPermission.HasValue
                    && PermissionService.IsAdminOnlyPermission(
                        r.AdditionalPermission.Value))).ToList();
            Assert.NotEmpty(adminOnly);
            foreach (ShellRoute route in hosted.Except(adminOnly))
            {
                NavigationResult result =
                    await h.Service.NavigateAsync(route.Key);
                Assert.True(result.Succeeded,
                    route.Key + ": " + result.Outcome);
                Assert.Equal(route.Key, h.Service.Current!.Key);
            }
            Assert.Equal(hosted.Count - adminOnly.Count,
                h.Activated.Count);
            foreach (ShellRoute route in adminOnly)
            {
                NavigationResult denied =
                    await h.Service.NavigateAsync(route.Key);
                Assert.False(denied.Succeeded,
                    route.Key + ": " + denied.Outcome);
            }
        }

        [Fact]
        public async Task Navigation_RestrictedRolesSeeAndOpenOnlyAllowed()
        {
            foreach (UserRole role in new[]
                     {
                         UserRole.Viewer, UserRole.Employee,
                         UserRole.Accountant
                     })
            {
                var h = new Harness { Role = role };
                foreach (ShellRoute route in ShellRouteRegistry.All.Where(r =>
                             r.Kind == ShellRouteKind.Hosted))
                {
                    bool allowed =
                        ShellRouteRegistry.CanAccess(role, route);
                    // الشريط والبحث من السجل نفسه: لا ظهور بلا صلاحية
                    bool inSidebar = route.ShowInSidebar
                        && ShellRouteRegistry.SidebarRoutes(route.GroupKey)
                            .Any(r => r.Key == route.Key)
                        && allowed;
                    if (!allowed)
                        Assert.False(inSidebar, route.Key);
                    if (!allowed)
                        Assert.DoesNotContain(
                            ShellRouteRegistry.Search(role, route.Title),
                            r => r.Key == route.Key);
                    NavigationResult result =
                        await h.Service.NavigateAsync(route.Key);
                    Assert.Equal(allowed, result.Succeeded);
                    if (!allowed)
                    {
                        Assert.Equal(
                            NavigationOutcome.PermissionDenied,
                            result.Outcome);
                        Assert.DoesNotContain(route.Key, h.Activated);
                    }
                }
            }
            // أمثلة صريحة: مشاهد لا خزينة/عملاء، موظف لا خزينة،
            // محاسب لا إعدادات/شركاء/مستخدمين
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.ClientAccounts));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Employee, ShellRoutes.Treasury));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Users));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Partners));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.Home));
        }

        [Fact]
        public void EveryDestination_HasCentralPermission()
        {
            foreach (ShellRoute route in ShellRouteRegistry.All)
            {
                Assert.True(Enum.IsDefined(
                    typeof(AppPermission), route.Permission), route.Key);
                // بلا دور لا فتح لأي وجهة (فشل مغلق)
                Assert.False(
                    ShellRouteRegistry.CanAccess(null, route), route.Key);
            }
        }

        // ---------- فشل بناء وجهة + حارس مغادرة ----------

        [Fact]
        public async Task Navigation_BuildFailureKeepsCurrentPage()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Clients);
            object? current = h.Service.CurrentContent;
            int history = h.Service.History.Count;
            h.FailActivation = true;
            NavigationResult result =
                await h.Service.NavigateAsync(ShellRoutes.Treasury);
            Assert.Equal(NavigationOutcome.Failed, result.Outcome);
            Assert.Equal(ShellRoutes.Clients, h.Service.Current!.Key);
            Assert.Same(current, h.Service.CurrentContent);
            Assert.Equal(history, h.Service.History.Count);
            // وفي الهيكل: البناء قبل الاستبدال
            int build = ShellWindow.IndexOf(
                "CreateHostedContent(", StringComparison.Ordinal);
            int swap = ShellWindow.IndexOf(
                "ContentHost.Content = host", StringComparison.Ordinal);
            Assert.True(build >= 0 && swap > build);
            Assert.DoesNotContain("_adapter.CloseOpenWindow", ShellWindow);
        }

        [Fact]
        public async Task Navigation_LeaveGuardAskedOnceAndCancels()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Suppliers);
            h.AllowLeave = false;
            int checks = h.LeaveChecks;
            NavigationResult result =
                await h.Service.NavigateAsync(ShellRoutes.Home);
            Assert.Equal(
                NavigationOutcome.CancelledByUnsavedGuard, result.Outcome);
            Assert.Equal(checks + 1, h.LeaveChecks);
            Assert.Equal(ShellRoutes.Suppliers, h.Service.Current!.Key);
            // لا مصدر قديم ولا سؤال مزدوج في حارس المغادرة
            Assert.Contains("_prompting", LeaveGuard);
            Assert.Contains("currentContent is ShellHostedContent", LeaveGuard);
            string guard = Read("Views", "Ui", "UnsavedChangesGuard.cs");
            Assert.Contains("Views.Shell.ShellWindow", guard);
            Assert.Contains("IUnsavedChangesSource source", guard);
        }

        // ---------- لا شكل كلاسيكي (قرار 2026-12-26) ----------

        [Fact]
        public void ClassicView_RemovedFromRegistryMenuAndSwitch()
        {
            // لا مسار ولا بند قائمة ولا دالة تبديل ولا ملف تبديل:
            // كل وجهة تعمل داخل Shell وحده
            Assert.Null(ShellRouteRegistry.Find("classic-view"));
            Assert.DoesNotContain(
                ShellRouteRegistry.All,
                route => route.Title == "الشكل الكلاسيكي");
            Assert.DoesNotContain("ClassicView", ShellWindow);
            Assert.DoesNotContain("SwitchToClassicAsync", ShellWindow);
            Assert.DoesNotContain("ShellClassicSwitch", ShellWindow);
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "Services", "Navigation",
                "ShellClassicSwitch.cs")));
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "HomePage.xaml")));
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "HomePage.xaml.cs")));
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "Views", "SidebarControl.xaml.cs")));
            Assert.False(File.Exists(Path.Combine(
                RepoRoot(), "Services", "Navigation",
                "LegacyWindowAdapter.cs")));
            Assert.DoesNotContain("ReturnFromClassic", ShellWindow);
            Assert.DoesNotContain("الشكل الجديد", ShellWindow);
            // بقية إجراءات قائمة «البرنامج» باقية كما هي
            Assert.Equal(ShellRouteKind.Action,
                ShellRouteRegistry.Find(ShellRoutes.Logout)!.Kind);
            Assert.Equal(ShellRouteKind.Action,
                ShellRouteRegistry.Find(ShellRoutes.Exit)!.Kind);
            Assert.Contains("MenuRoute(ShellRoutes.Logout)", ShellWindow);
            Assert.Contains("MenuRoute(ShellRoutes.Exit)", ShellWindow);
            // الرئيسية المستضافة هي وجهة الرئيسية داخل Shell
            Assert.Equal(ShellRouteKind.Hosted,
                ShellRouteRegistry.Find(ShellRoutes.Home)!.Kind);
        }

        [Fact]
        public void SiteAlertPermission_MatchesSitesRoutePermission()
        {
            // تنبيه موقع صلاحيته صلاحية وجهة المواقع نفسها في
            // السجل المركزي (Create) فلا يُحجب عن الموظف
            var target = new NotificationTarget(
                NotificationTargetKind.SiteProject, 7, "فتح الموقع");
            Assert.Equal(
                ShellRouteRegistry.Find(ShellRoutes.Sites)!.Permission,
                target.RequiredPermission);
            Assert.True(PermissionService.Can(
                UserRole.Employee, target.RequiredPermission));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Employee, ShellRoutes.SiteProject));
        }


        // ---------- إلزاميات مراجعة المشرف ب ----------

        [Fact]
        public void GlobalSearch_RouteRequestedSubscribedShellStaysOpen()
        {
            // اختيار نتيجة بحث يغلق حوار البحث وحده ويتنقل داخل
            // Shell؛ الاشتراك موجود في مسار إنشاء الحوار
            Assert.Contains(
                "request => _ = NavigateHomeRouteAsync(request)",
                ShellWindow);
            Assert.Contains("window.RouteRequested +=", Factory);
            string search = Read("Views", "GlobalSearchWindow.xaml.cs");
            int invoke = search.IndexOf(
                "RouteRequested.Invoke", StringComparison.Ordinal);
            int close = search.LastIndexOf(
                "Close();", invoke, StringComparison.Ordinal);
            Assert.True(close >= 0 && invoke > close,
                "يُغلق البحث ثم يُرفع الطلب للهيكل");
        }

        [Fact]
        public async Task Navigation_SameDestinationNewParametersReachContent()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Clients,
                NavigationParameters.Of(ShellParameterKeys.ClientId, 5));
            NavigationResult again = await h.Service.NavigateAsync(
                ShellRoutes.Clients,
                NavigationParameters.Of(ShellParameterKeys.ClientId, 9));
            Assert.Equal(NavigationOutcome.Navigated, again.Outcome);
            Assert.Equal(9, h.ActivatedParams[^1]
                .GetInt(ShellParameterKeys.ClientId));
            // نفس المعاملات حرفيًا: AlreadyThere بلا إعادة بناء
            NavigationResult same = await h.Service.NavigateAsync(
                ShellRoutes.Clients,
                NavigationParameters.Of(ShellParameterKeys.ClientId, 9));
            Assert.Equal(NavigationOutcome.AlreadyThere, same.Outcome);
        }

        [Fact]
        public async Task Navigation_BackForwardStateTracksHistory()
        {
            var h = new Harness();
            Assert.False(h.Service.CanGoBack);
            await h.Service.NavigateAsync(ShellRoutes.Home);
            await h.Service.NavigateAsync(ShellRoutes.Clients);
            Assert.True(h.Service.CanGoBack);
            Assert.False(h.Service.CanGoForward);
            await h.Service.GoBackAsync();
            Assert.True(h.Service.CanGoForward);
            // أزرار شريط القائمة العلوية تُحدَّث عند كل تنقل
            // لا عند البناء فقط
            Assert.Contains(
                "BackButton.IsEnabled = _navigation.CanGoBack",
                ShellWindow);
            Assert.Contains(
                "ForwardButton.IsEnabled = _navigation.CanGoForward",
                ShellWindow);
        }

        [Fact]
        public void TrialCopy_RequiresManageSettings()
        {
            ShellRoute trial =
                ShellRouteRegistry.Find(ShellRoutes.TrialCopy)!;
            Assert.Equal(AppPermission.ManageSettings, trial.Permission);
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Employee, trial));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, trial));
        }

        [Fact]
        public void Notifications_FilteredByDestinationPermission()
        {
            var financial = new NotificationTarget(
                NotificationTargetKind.Client, 3, "فتح");
            Assert.False(financial.IsVisibleTo(UserRole.Employee));
            Assert.False(financial.IsVisibleTo(UserRole.Viewer));
            var site = new NotificationTarget(
                NotificationTargetKind.SiteProject, 3, "فتح");
            Assert.True(site.IsVisibleTo(UserRole.Employee));
            var employee = new NotificationTarget(
                NotificationTargetKind.Employee, 3, "فتح");
            Assert.False(employee.IsVisibleTo(UserRole.Viewer));
            // الشارة والعرض يفلتران قبل العدّ/العرض
            Assert.Contains("GetUnreadCountForRole", ShellWindow);
            string page = Read("NotificationsPage.xaml.cs");
            Assert.Contains("VisibleNotificationIds", page);
            Assert.Contains("IsVisibleTo(role)", page);
        }

        private static string ConstantName(string routeKey) =>
            string.Concat(routeKey.Split('-').Select(part =>
                char.ToUpperInvariant(part[0]) + part.Substring(1)))
                .Replace("Autocad", "AutoCad")
                .Replace("Cashflow", "CashFlow");
    }
}
