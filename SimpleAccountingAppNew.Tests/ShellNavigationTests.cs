using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// W1 Foundation: سجل مسارات الـShell المركزي وخدمة التنقل.
    /// تثبت: لا مفاتيح مكررة، كل مجموعة معروفة، صلاحيات الشريط
    /// والرئيسية القائمة ممثلة بلا تباعد، تصنيف مستضاف/قديم/
    /// حوار/إجراء، وحراس التنقل والتاريخ وإعادة الاستخدام.
    /// </summary>
    public class ShellNavigationTests
    {
        // ---------- السجل: سلامة بنيوية ----------

        [Fact]
        public void Registry_KeysAreUniqueAndGroupsKnown()
        {
            Assert.Equal(
                ShellRouteRegistry.All.Count,
                ShellRouteRegistry.All.Select(r => r.Key)
                    .Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(
                ShellRouteRegistry.Groups.Count,
                ShellRouteRegistry.Groups.Select(g => g.Key)
                    .Distinct(StringComparer.Ordinal).Count());
            foreach (ShellRoute route in ShellRouteRegistry.All)
            {
                Assert.NotNull(ShellRouteRegistry.FindGroup(route.GroupKey));
                Assert.False(string.IsNullOrWhiteSpace(route.Title), route.Key);
                Assert.False(string.IsNullOrWhiteSpace(route.Icon), route.Key);
                Assert.False(string.IsNullOrWhiteSpace(route.Keywords), route.Key);
            }
        }

        [Fact]
        public void Registry_SidebarGroupsMatchApprovedImageOrder()
        {
            Assert.Equal(
                new[]
                {
                    "الرئيسية", "العملاء", "المواقع", "الحسابات",
                    "التقارير", "الإدارة", "الإعدادات"
                },
                ShellRouteRegistry.Groups.OrderBy(g => g.Order)
                    .Select(g => g.Title).ToArray());
            // الحسابات مفتوحة افتراضيًا كما في الصورة، وبنودها الأربعة أولًا
            Assert.True(ShellRouteRegistry.FindGroup(ShellGroups.Accounts)!
                .ExpandedByDefault);
            // أربعة فقط في الشريط كما في الصورة وبالترتيب نفسه
            Assert.Equal(
                new[]
                {
                    ShellRoutes.Treasury, ShellRoutes.Suppliers,
                    ShellRoutes.PurchaseInvoices, ShellRoutes.OfficeExpenses
                },
                ShellRouteRegistry.SidebarRoutes(ShellGroups.Accounts)
                    .Select(r => r.Key).ToArray());
            // مدفوعات الموردين وكشف حسابه مسجلتان للبحث والمساعدة
            // والرابط العميق، بلا ظهور في الشريط
            foreach (string key in new[]
                     {
                         ShellRoutes.SupplierPayments,
                         ShellRoutes.SupplierStatement
                     })
            {
                ShellRoute route = ShellRouteRegistry.Find(key)!;
                Assert.False(route.ShowInSidebar, key);
                Assert.NotNull(route.LegacyHomeKey);
                Assert.Contains(
                    ShellRouteRegistry.Search(UserRole.Manager, route.Title),
                    r => r.Key == key);
            }
        }

        [Fact]
        public void Registry_EverySidebarGroupHasVisibleRoutesForManager()
        {
            foreach (ShellRouteGroup group in ShellRouteRegistry.Groups)
            {
                var visible = ShellRouteRegistry.SidebarRoutes(group.Key)
                    .Where(r => ShellRouteRegistry.CanAccess(
                        UserRole.Manager, r))
                    .ToList();
                Assert.NotEmpty(visible);
            }
        }

        // ---------- لا تباعد مع القوائم القائمة ----------

        [Fact]
        public void Registry_LegacySidebarPermissionsMatchExistingSidebar()
        {
            // 27 وجهة شريط قائمة، بصلاحياتها نفسها من السجل وحده
            Assert.Equal(27, SidebarControl.DestinationPermissions.Count);
            Assert.Equal(
                SidebarControl.DestinationPermissions.Count,
                ShellRouteRegistry.LegacySidebarPermissions().Count);
            foreach (var (button, permission) in
                     SidebarControl.DestinationPermissions)
            {
                ShellRoute? route =
                    ShellRouteRegistry.ByLegacySidebarButton(button);
                Assert.NotNull(route);
                Assert.Equal(permission, route!.Permission);
            }
        }

        [Fact]
        public void Registry_LegacyHomeCatalogFullyRepresented()
        {
            // كل وجهة رئيسية قائمة لها مسار بصلاحيتها نفسها حتى
            // يستهلك W2 السجل ويحذف الكتالوج دون فقد وجهة
            foreach (HomeDestination destination in HomeNavigationCatalog.All)
            {
                ShellRoute? route =
                    ShellRouteRegistry.ByLegacyHomeKey(destination.Key);
                Assert.NotNull(route);
                Assert.Equal(destination.Permission, route!.Permission);
            }
        }

        [Fact]
        public void Registry_LegacyWindowTypesAreUnique()
        {
            var types = ShellRouteRegistry.All
                .Where(r => r.LegacyWindowTypeName != null)
                .Select(r => r.LegacyWindowTypeName!)
                .ToList();
            Assert.Equal(types.Count,
                types.Distinct(StringComparer.Ordinal).Count());
            foreach (string type in types)
                Assert.NotNull(ShellRouteRegistry.ByLegacyWindowType(type));
        }

        // ---------- التصنيف والصلاحيات ----------

        [Fact]
        public void Registry_ClassificationHostedLegacyDialogAction()
        {
            // كل وجهة حوّلها كاتبها مستضافة بمحتواها الحقيقي
            foreach (string key in new[]
                     {
                         ShellRoutes.Home, ShellRoutes.Todo,
                         ShellRoutes.Contracts, ShellRoutes.Treasury,
                         ShellRoutes.Settings, ShellRoutes.MaterialPrices,
                         ShellRoutes.AiChat, ShellRoutes.AutoCadImport,
                         ShellRoutes.Notifications, ShellRoutes.Clients,
                         ShellRoutes.ClientAccounts,
                         ShellRoutes.ClientBalances, ShellRoutes.Workflow,
                         ShellRoutes.ClientExcelFiles, ShellRoutes.Sites,
                         ShellRoutes.SiteProject, ShellRoutes.SiteTemplates,
                         ShellRoutes.WorkflowDetails, ShellRoutes.Suppliers,
                         ShellRoutes.PurchaseInvoices,
                         ShellRoutes.SupplierPayments,
                         ShellRoutes.SupplierStatement,
                         ShellRoutes.OfficeExpenses,
                         ShellRoutes.ReportsCenter,
                         ShellRoutes.AdvancedReports,
                         ShellRoutes.CustomReport,
                         ShellRoutes.TreasuryReports,
                         ShellRoutes.TreasuryHistory,
                         ShellRoutes.SiteReports, ShellRoutes.Employees,
                         ShellRoutes.Partners, ShellRoutes.Users,
                         ShellRoutes.Backup, ShellRoutes.ManageEngineers,
                         ShellRoutes.ManageLicenseCosts,
                         ShellRoutes.ManageClientModels,
                         ShellRoutes.ManageTemplatePlaceholders
                     })
                Assert.Equal(ShellRouteKind.Hosted,
                    ShellRouteRegistry.Find(key)!.Kind);

            // الباقي LegacyWindow واحدة فقط (لوحة المعلومات
            // مؤقتًا حتى كاتبها)، بسببها المكتوب؛ التدفق
            // النقدي وسجلا التدقيق مستضافة بمحتوى W6
            var legacy = ShellRouteRegistry.All
                .Where(r => r.Kind == ShellRouteKind.LegacyWindow)
                .ToList();
            Assert.Equal(
                new[] { ShellRoutes.Dashboard },
                legacy.Select(r => r.Key).ToArray());
            foreach (string key in new[]
                     {
                         ShellRoutes.CashFlowForecast,
                         ShellRoutes.ExportAudit,
                         ShellRoutes.AuditTrail
                     })
                Assert.Equal(ShellRouteKind.Hosted,
                    ShellRouteRegistry.Find(key)!.Kind);
            foreach (ShellRoute route in legacy)
            {
                Assert.Equal(ShellReusePolicy.SingleWindow, route.Reuse);
                Assert.NotNull(route.LegacyWindowTypeName);
                Assert.False(
                    string.IsNullOrWhiteSpace(route.LegacyReason),
                    route.Key);
            }

            Assert.Equal(ShellRouteKind.Dialog,
                ShellRouteRegistry.Find(ShellRoutes.GlobalSearch)!.Kind);
            Assert.Equal(ShellRouteKind.Dialog,
                ShellRouteRegistry.Find(ShellRoutes.MergeConflicts)!.Kind);
            Assert.Equal(ShellRouteKind.Action,
                ShellRouteRegistry.Find(ShellRoutes.Logout)!.Kind);
            Assert.Equal(ShellRouteKind.Action,
                ShellRouteRegistry.Find(ShellRoutes.ClassicView)!.Kind);
        }

        [Fact]
        public void Registry_PermissionsFailClosedAndMatchRoles()
        {
            Assert.False(ShellRouteRegistry.CanAccess(null, ShellRoutes.Home));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Manager, "no-such-route"));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.Home));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.ReportsCenter));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.Treasury));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Employee, ShellRoutes.Treasury));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Employee, ShellRoutes.Sites));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Treasury));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Settings));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.Partners));
            // السيولة صلاحيتان معًا: المشاهد تقارير بلا مالية فلا يراها
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.CashFlowForecast));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, ShellRoutes.CashFlowForecast));
            // سبب الرفض عربي ويسمي الدور
            Assert.Contains("المشاهد", ShellRouteRegistry.DeniedReason(
                UserRole.Viewer,
                ShellRouteRegistry.Find(ShellRoutes.Treasury)));
        }

        [Fact]
        public void Registry_SearchFiltersByPermissionAndKeywords()
        {
            var managerHits = ShellRouteRegistry.Search(
                UserRole.Manager, "خزينة");
            Assert.Contains(managerHits, r => r.Key == ShellRoutes.Treasury);

            var viewerHits = ShellRouteRegistry.Search(
                UserRole.Viewer, "خزينة");
            Assert.DoesNotContain(viewerHits,
                r => r.Key == ShellRoutes.Treasury);

            // مرادف من العنوان القديم يصل للوجهة نفسها (باب واحد)
            var legacyTitle = ShellRouteRegistry.Search(
                UserRole.Manager, "مشتريات");
            Assert.Contains(legacyTitle,
                r => r.Key == ShellRoutes.PurchaseInvoices);
        }

        [Fact]
        public void Registry_QuickAndPinnedEligibilityIsExplicit()
        {
            // إجراءات الصورة المثبتة الأربعة مؤهلة للتثبيت والإضافة السريعة
            foreach (string key in new[]
                     {
                         ShellRoutes.Clients, ShellRoutes.ClientAccounts,
                         ShellRoutes.PurchaseInvoices, ShellRoutes.Sites
                     })
            {
                ShellRoute route = ShellRouteRegistry.Find(key)!;
                Assert.True(route.QuickActionEligible, key);
                Assert.True(route.Pinnable, key);
            }
            // الحوارات والإجراءات لا تُثبَّت ولا تدخل الإضافة السريعة؛
            // إعدادات المساعد وحدها حوار ظاهر في مجموعة الإعدادات
            foreach (ShellRoute route in ShellRouteRegistry.All.Where(r =>
                         r.Kind is ShellRouteKind.Dialog
                             or ShellRouteKind.Action))
            {
                Assert.False(route.QuickActionEligible, route.Key);
                Assert.False(route.Pinnable, route.Key);
                if (route.Key != ShellRoutes.AiSettings)
                    Assert.False(route.ShowInSidebar, route.Key);
            }
            Assert.True(ShellRouteRegistry.Find(
                ShellRoutes.AiSettings)!.ShowInSidebar);
        }

        // ---------- خدمة التنقل ----------

        private sealed class Harness
        {
            public UserRole? Role = UserRole.Manager;
            public bool AllowLeave = true;
            public int LeaveChecks;
            public readonly List<string> Activated = new();
            public readonly List<string> Disposed = new();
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
                        return Task.FromResult<object?>(
                            cached ?? new object());
                    },
                    (route, content) => Disposed.Add(route.Key));
            }
        }

        [Fact]
        public async Task Navigation_UnknownAndDeniedLeaveStateUntouched()
        {
            var h = new Harness { Role = UserRole.Viewer };
            NavigationResult unknown =
                await h.Service.NavigateAsync("no-such-route");
            Assert.Equal(NavigationOutcome.UnknownRoute, unknown.Outcome);

            NavigationResult denied =
                await h.Service.NavigateAsync(ShellRoutes.Treasury);
            Assert.Equal(NavigationOutcome.PermissionDenied, denied.Outcome);
            Assert.Contains("المشاهد", denied.ArabicReason);
            Assert.Null(h.Service.Current);
            Assert.Empty(h.Service.History);
            Assert.Empty(h.Activated);
        }

        [Fact]
        public async Task Navigation_DialogAndActionDoNotEnterHistory()
        {
            var h = new Harness();
            NavigationResult dialog =
                await h.Service.NavigateAsync(ShellRoutes.GlobalSearch);
            Assert.Equal(NavigationOutcome.UnknownRoute, dialog.Outcome);
            Assert.Empty(h.Service.History);
        }

        [Fact]
        public async Task Navigation_BackForwardAndTruncation()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Home);
            await h.Service.NavigateAsync(ShellRoutes.Clients);
            await h.Service.NavigateAsync(ShellRoutes.Treasury);
            Assert.True(h.Service.CanGoBack);
            Assert.False(h.Service.CanGoForward);

            NavigationResult back = await h.Service.GoBackAsync();
            Assert.True(back.Succeeded);
            Assert.Equal(ShellRoutes.Clients, h.Service.Current!.Key);
            Assert.True(h.Service.CanGoForward);

            NavigationResult forward = await h.Service.GoForwardAsync();
            Assert.True(forward.Succeeded);
            Assert.Equal(ShellRoutes.Treasury, h.Service.Current!.Key);

            await h.Service.GoBackAsync();
            await h.Service.NavigateAsync(ShellRoutes.Sites);
            Assert.False(h.Service.CanGoForward);
            Assert.Equal(ShellRoutes.Sites, h.Service.Current!.Key);
            Assert.Equal(3, h.Service.History.Count);
        }

        [Fact]
        public async Task Navigation_UnsavedGuardCancelsAndKeepsCurrent()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Clients);
            h.AllowLeave = false;
            NavigationResult result =
                await h.Service.NavigateAsync(ShellRoutes.Treasury);
            Assert.Equal(
                NavigationOutcome.CancelledByUnsavedGuard, result.Outcome);
            Assert.Equal(ShellRoutes.Clients, h.Service.Current!.Key);
            Assert.Single(h.Service.History);
            Assert.DoesNotContain(ShellRoutes.Treasury, h.Activated);
        }

        [Fact]
        public async Task Navigation_AlreadyThereSkipsGuardAndHistory()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Treasury);
            int checks = h.LeaveChecks;
            NavigationResult again =
                await h.Service.NavigateAsync(ShellRoutes.Treasury);
            Assert.Equal(NavigationOutcome.AlreadyThere, again.Outcome);
            Assert.Equal(checks, h.LeaveChecks);
            Assert.Single(h.Service.History);

            // بارامتر مختلف وجهة مختلفة فعلًا (رابط عميق)
            NavigationResult deep = await h.Service.NavigateAsync(
                ShellRoutes.ClientAccounts,
                NavigationParameters.Of(ShellParameterKeys.ClientId, 7));
            Assert.Equal(NavigationOutcome.Navigated, deep.Outcome);
            Assert.Equal(7, h.Service.CurrentParameters.GetInt(
                ShellParameterKeys.ClientId));
        }

        [Fact]
        public async Task Navigation_ReuseKeepsContentRecreateDisposes()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Home); // Reuse
            object? homeContent = h.Service.CurrentContent;
            await h.Service.NavigateAsync(ShellRoutes.Todo); // Recreate
            object? todoContent = h.Service.CurrentContent;
            await h.Service.NavigateAsync(ShellRoutes.Home);
            Assert.Same(homeContent, h.Service.CurrentContent);
            // مغادرة Todo (Recreate) تخلصت من محتواها
            Assert.Contains(ShellRoutes.Todo, h.Disposed);
            Assert.NotSame(todoContent, h.Service.CurrentContent);
            Assert.DoesNotContain(ShellRoutes.Home, h.Disposed);
        }

        [Fact]
        public async Task Navigation_ActivationFailureKeepsCurrentAndHistory()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Home);
            h.FailActivation = true;
            NavigationResult result =
                await h.Service.NavigateAsync(ShellRoutes.Clients);
            Assert.Equal(NavigationOutcome.Failed, result.Outcome);
            Assert.Equal(ShellRoutes.Home, h.Service.Current!.Key);
            Assert.Single(h.Service.History);
            Assert.Empty(h.Disposed);
        }

        [Fact]
        public async Task Navigation_ForgetContentClearsDeadLegacyWindow()
        {
            var h = new Harness();
            await h.Service.NavigateAsync(ShellRoutes.Clients);
            h.Service.ForgetContent(ShellRoutes.Clients);
            Assert.Null(h.Service.Current);
            // الدخول من جديد يفعّل نسخة جديدة ولا يعيد ميتة
            NavigationResult again =
                await h.Service.NavigateAsync(ShellRoutes.Clients);
            Assert.Equal(NavigationOutcome.Navigated, again.Outcome);
        }

        [Fact]
        public void Parameters_EqualityAndTypedAccess()
        {
            var a = NavigationParameters.Of(ShellParameterKeys.ClientId, 5)
                .With(ShellParameterKeys.Intent, ShellIntents.Add);
            var b = new NavigationParameters(new Dictionary<string, string>
            {
                [ShellParameterKeys.Intent] = ShellIntents.Add,
                [ShellParameterKeys.ClientId] = "5"
            });
            Assert.Equal(a, b);
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
            Assert.Equal(5, a.GetInt(ShellParameterKeys.ClientId));
            Assert.Null(a.GetInt("missing"));
            Assert.True(NavigationParameters.Empty.IsEmpty);
        }
        [Fact]
        public void Registry_EveryRouteHasFactoryOrActionHandler()
        {
            // لا وجهة ميتة: كل مستضاف/قديم/حوار له سطر مصنع،
            // وكل إجراء له معالج في نافذة الـShell
            string root = RepoRoot();
            string factory = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Services", "Navigation", "ShellRouteFactory.cs"));
            string shell = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Views", "Shell", "ShellWindow.xaml.cs"));
            foreach (ShellRoute route in ShellRouteRegistry.All)
            {
                string constant = "ShellRoutes." + ConstantName(route.Key);
                if (route.Kind == ShellRouteKind.Action)
                    Assert.Contains(constant, shell);
                else
                    Assert.Contains(constant, factory);
            }
        }

        private static string ConstantName(string routeKey) =>
            string.Concat(routeKey.Split('-').Select(part =>
                char.ToUpperInvariant(part[0]) + part.Substring(1)))
                .Replace("Autocad", "AutoCad")
                .Replace("Cashflow", "CashFlow");

        private static string RepoRoot()
        {
            var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                if (System.IO.File.Exists(System.IO.Path.Combine(
                        dir.FullName, "SimpleAccountingAppNew.csproj")))
                    return dir.FullName;
            }
            throw new InvalidOperationException("لم يُعثر على جذر المشروع");
        }

        [Fact]
        public void QuickAdd_RegisterPaymentCarriesAddPaymentIntent()
        {
            Assert.Equal("add-payment", ShellIntents.AddPayment);
            var definitions = SimpleAccountingAppNew.Views.Shell.ShellWindow
                .QuickAddDefinitions().ToList();
            Assert.Contains(definitions, d =>
                d.RouteKey == ShellRoutes.ClientAccounts
                && d.Intent == ShellIntents.AddPayment);
            Assert.Contains(definitions, d =>
                d.RouteKey == ShellRoutes.Clients
                && d.Intent == ShellIntents.Add);
            Assert.Contains(definitions, d =>
                d.RouteKey == ShellRoutes.PurchaseInvoices
                && d.Intent == ShellIntents.Add);
        }

        [Fact]
        public void ShellWindow_ExposesHostedHomeBadgeContract()
        {
            // عقد W2: عدد نهائي من الرئيسية المستضافة، وطلب تحديث
            var shellType = typeof(
                SimpleAccountingAppNew.Views.Shell.ShellWindow);
            Assert.NotNull(shellType.GetMethod(
                "SetHostedHomeNotificationCount",
                new[] { typeof(int?) }));
            Assert.NotNull(shellType.GetMethod(
                "RefreshNotificationBadgeAsync", Type.EmptyTypes));
        }

        [Fact]
        public void HeaderBadges_ReadOffUiThreadWithSequenceGuard()
        {
            string shell = System.IO.File.ReadAllText(System.IO.Path.Combine(
                RepoRoot(), "Views", "Shell", "ShellWindow.xaml.cs"));
            Assert.Contains("RefreshHeaderBadgesAsync", shell);
            Assert.Contains("Task.Run", shell);
            Assert.Contains("_badgeSequence", shell);
            Assert.Contains("_badgeCancellation", shell);
            Assert.DoesNotContain("private void RefreshHeaderBadges()", shell);
        }

    }
}