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
    /// لمعاملات العقود، والكلاسيكي ذهابًا وعودة مرتين بحارس
    /// واحد وبناء قبل الاستبدال، والأدوار المقيدة لا ترى ولا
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

        private static string Read(params string[] parts) =>
            File.ReadAllText(Path.Combine(
                new[] { RepoRoot() }.Concat(parts).ToArray()));

        private static string Factory => Read(
            "Services", "Navigation", "ShellRouteFactory.cs");
        private static string ShellWindow => Read(
            "Views", "Shell", "ShellWindow.xaml.cs");
        private static string Adapter => Read(
            "Services", "Navigation", "LegacyWindowAdapter.cs");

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
            Assert.DoesNotContain("ExtractHome", Adapter);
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
            Assert.Contains("WindowNavigationRequested", ShellWindow);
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
            foreach (string source in new[] { Factory, ShellWindow, Adapter })
            {
                Assert.DoesNotContain("BindingFlags", source);
                Assert.DoesNotContain("GetField(", source);
                Assert.DoesNotContain("EventHandlersStore", source);
            }
            // اعتراض التنقل القائم بمحتوى الغلاف الجاهز نفسه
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
            foreach (ShellRoute route in ShellRouteRegistry.All.Where(r =>
                         r.Kind is ShellRouteKind.Hosted
                             or ShellRouteKind.LegacyWindow))
            {
                NavigationResult result =
                    await h.Service.NavigateAsync(route.Key);
                Assert.True(result.Succeeded,
                    route.Key + ": " + result.Outcome);
                Assert.Equal(route.Key, h.Service.Current!.Key);
            }
            Assert.Equal(
                ShellRouteRegistry.All.Count(r =>
                    r.Kind is ShellRouteKind.Hosted
                        or ShellRouteKind.LegacyWindow),
                h.Activated.Count);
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
                             r.Kind is ShellRouteKind.Hosted
                                 or ShellRouteKind.LegacyWindow))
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
            // وفي الهيكل: البناء قبل الاستبدال/إغلاق الباقية
            int build = ShellWindow.IndexOf(
                "CreateHostedContent(", StringComparison.Ordinal);
            int swap = ShellWindow.IndexOf(
                "ContentHost.Content = host", StringComparison.Ordinal);
            int closeLegacy = ShellWindow.IndexOf(
                "_adapter.CloseOpenWindow();",
                ShellWindow.IndexOf(
                    "ContentHost.Content = host",
                    StringComparison.Ordinal) - 200,
                StringComparison.Ordinal);
            Assert.True(build >= 0 && swap > build);
            Assert.True(closeLegacy > build);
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
            // لا مصدر قديم ولا سؤال مزدوج في المحوّل/الحارس
            Assert.Contains("_prompting", Adapter);
            Assert.Contains("currentContent is ShellHostedContent", Adapter);
            string guard = Read("Services", "UnsavedChangesGuard.cs");
            Assert.Contains("Views.Shell.ShellWindow", guard);
            Assert.Contains("IUnsavedChangesSource source", guard);
        }

        // ---------- كلاسيكي ذهاب وعودة مرتين ----------

        [Fact]
        public async Task ClassicSwitch_RoundTripTwiceGuardedBuildFirst()
        {
            var switcher = new ShellClassicSwitch();
            int guardChecks = 0;
            int builds = 0;
            var shown = new List<object>();
            for (int round = 0; round < 2; round++)
            {
                ShellSwitchResult toClassic = await switcher.SwitchAsync(
                    () => { guardChecks++; return Task.FromResult(true); },
                    () => { builds++; return new object(); },
                    destination => shown.Add(destination));
                Assert.Equal(
                    ShellSwitchOutcome.Switched, toClassic.Outcome);
                Assert.Equal(ShellViewMode.Classic, switcher.Mode);

                ShellSwitchResult toShell = await switcher.SwitchAsync(
                    () => { guardChecks++; return Task.FromResult(true); },
                    () => { builds++; return new object(); },
                    destination => shown.Add(destination));
                Assert.Equal(ShellSwitchOutcome.Switched, toShell.Outcome);
                Assert.Equal(ShellViewMode.Shell, switcher.Mode);
            }
            // حارس واحد وبناء واحد لكل تبديل، وإظهار واحد لكل وجهة
            Assert.Equal(4, guardChecks);
            Assert.Equal(4, builds);
            Assert.Equal(4, shown.Count);
        }

        [Fact]
        public async Task ClassicSwitch_GuardCancelAndBuildFailureStay()
        {
            var switcher = new ShellClassicSwitch();
            bool built = false;
            ShellSwitchResult cancelled = await switcher.SwitchAsync(
                () => Task.FromResult(false),
                () => { built = true; return new object(); },
                _ => { });
            Assert.Equal(
                ShellSwitchOutcome.CancelledByUnsavedGuard,
                cancelled.Outcome);
            Assert.False(built);
            Assert.Equal(ShellViewMode.Shell, switcher.Mode);

            bool shown = false;
            ShellSwitchResult failed = await switcher.SwitchAsync(
                () => Task.FromResult(true),
                () => throw new InvalidOperationException("boom"),
                _ => shown = true);
            Assert.Equal(ShellSwitchOutcome.BuildFailed, failed.Outcome);
            Assert.False(shown);
            Assert.Equal(ShellViewMode.Shell, switcher.Mode);

            // مسار القائمة والعودة موصولان فعليًا
            Assert.Contains("ShellRoutes.ClassicView", ShellWindow);
            Assert.Contains("SwitchToClassicAsync", ShellWindow);
            Assert.Contains("ReturnFromClassic", ShellWindow);
            string sidebar = Read("Views", "SidebarControl.xaml.cs");
            Assert.Contains("ShellReturn_Click", sidebar);
            Assert.Contains("ReturnFromClassic", sidebar);
            // جلسة واحدة: التبديل لا يمس المستخدم المسجل
            Assert.DoesNotContain(
                "CurrentUser.LoggedInUser = null",
                Read("Services", "Navigation", "ShellClassicSwitch.cs"));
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
            int close = search.IndexOf(
                "Close();", search.IndexOf(
                    "RouteRequested != null", StringComparison.Ordinal),
                StringComparison.Ordinal);
            int invoke = search.IndexOf(
                "RouteRequested.Invoke", StringComparison.Ordinal);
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
            // القائمة والأزرار تُحدَّث عند كل تنقل لا عند البناء فقط
            Assert.Contains("_backMenuItem.IsEnabled", ShellWindow);
            Assert.Contains("_forwardMenuItem.IsEnabled", ShellWindow);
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
