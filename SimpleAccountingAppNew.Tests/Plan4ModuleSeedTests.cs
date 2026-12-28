using System;
using System.Linq;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 موجة 4 (مديولات): بذر كتالوج المديولات من مسارات
    /// الـShell الحالية وحدودها. البذر مشتق من ShellRouteRegistry
    /// نفسه، فالاختبارات تقارن به مباشرة: أي وجهة/مجموعة تُضاف
    /// للـShell يجب أن تظهر هنا بلا تعديل في البذر.
    /// </summary>
    public class Plan4ModuleSeedTests
    {
        [Fact]
        public void Seed_RegistersClean_OneModulePerShellGroup()
        {
            var registry = ModuleCatalogSeed.CreateRegistry();

            Assert.Empty(registry.Validate());
            Assert.Equal(ShellRouteRegistry.Groups.Count, registry.Modules.Count);
            Assert.Equal(
                ShellRouteRegistry.Groups
                    .Select(g => ModuleCatalogSeed.ModuleKeyForGroup(g.Key))
                    .OrderBy(k => k, StringComparer.Ordinal).ToArray(),
                registry.Modules.Select(m => m.Key).ToArray());

            var core = Assert.Single(registry.Modules, m => m.IsCore);
            Assert.Equal(ModuleCatalogSeed.CoreModuleKey, core.Key);
            Assert.All(registry.Modules.Where(m => !m.IsCore), m =>
            {
                Assert.True(m.EnabledByDefault);
                Assert.Equal(new[] { ModuleCatalogSeed.CoreModuleKey }, m.Dependencies.ToArray());
            });
        }

        [Fact]
        public void Seed_CoversEveryShellRouteExactlyOnce_WithTitleAndPath()
        {
            var registry = ModuleCatalogSeed.CreateRegistry();
            var map = ModuleCatalogSeed.RouteMap();

            Assert.Equal(ShellRouteRegistry.All.Count, map.Count);
            Assert.Equal(
                ShellRouteRegistry.All.Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray(),
                map.Select(r => r.ShellRouteKey).OrderBy(k => k, StringComparer.Ordinal).ToArray());

            // مكتب بلا اختيارات يرى كل وجهات اليوم كما هي
            var routes = registry.GetRoutes("office-a");
            Assert.Equal(ShellRouteRegistry.All.Count, routes.Count);
            foreach (var shellRoute in ShellRouteRegistry.All)
            {
                var seeded = Assert.Single(map, r => r.ShellRouteKey == shellRoute.Key);
                Assert.True(registry.TryResolveRoute("office-a", seeded.ModuleRouteKey, out var resolved));
                Assert.Equal(seeded.ModuleKey, resolved!.ModuleKey);
                Assert.Equal(shellRoute.Key, resolved.Route.Path);
                Assert.Equal(shellRoute.Title, resolved.Route.Title);
                Assert.Equal(
                    ModuleCatalogSeed.PermissionKeyFor(shellRoute.Permission),
                    resolved.Route.RequiredPermissionKey);
                Assert.Equal(shellRoute.GroupKey, seeded.GroupKey);
                Assert.Equal(shellRoute.Kind, seeded.Kind);
                Assert.Equal(shellRoute.AdditionalPermission, seeded.AdditionalPermission);
                Assert.Equal(shellRoute.ShowInSidebar, seeded.ShowInSidebar);
            }
        }

        [Fact]
        public void Seed_NonActionRoutesBelongToTheirGroup_ActionsBelongToCore()
        {
            foreach (var seeded in ModuleCatalogSeed.RouteMap())
            {
                var expected = seeded.Kind == ShellRouteKind.Action
                    ? ModuleCatalogSeed.CoreModuleKey
                    : ModuleCatalogSeed.ModuleKeyForGroup(seeded.GroupKey);
                Assert.Equal(expected, seeded.ModuleKey);
            }

            // الخروج والإغلاق لا يحجبهما تعطيل مديول الإدارة لمكتب
            var registry = ModuleCatalogSeed.CreateRegistry();
            Assert.True(registry.SetEnabled("office-a", ShellGroups.Admin, false).Success);
            foreach (var action in new[] { ShellRoutes.Logout, ShellRoutes.Exit })
            {
                var seeded = Assert.Single(
                    ModuleCatalogSeed.RouteMap(), r => r.ShellRouteKey == action);
                Assert.True(registry.TryResolveRoute("office-a", seeded.ModuleRouteKey, out _));
            }
        }

        [Fact]
        public void Seed_DefinesEveryUsedPermissionOnceOnCore_IncludingAdditional()
        {
            var registry = ModuleCatalogSeed.CreateRegistry();
            var used = ShellRouteRegistry.All
                .SelectMany(r => r.AdditionalPermission is { } extra
                    ? new[] { r.Permission, extra }
                    : new[] { r.Permission })
                .Distinct()
                .ToArray();

            var defined = registry.GetPermissions("office-a");
            Assert.Equal(used.Length, defined.Count);
            Assert.All(defined, p => Assert.Equal(ModuleCatalogSeed.CoreModuleKey, p.ModuleKey));
            foreach (var permission in used)
                Assert.True(registry.IsPermissionAvailable(
                    "office-a", ModuleCatalogSeed.PermissionKeyFor(permission)));

            Assert.Equal("permission.view", ModuleCatalogSeed.PermissionKeyFor(AppPermission.View));
            Assert.Equal(
                "permission.view-financial-records",
                ModuleCatalogSeed.PermissionKeyFor(AppPermission.ViewFinancialRecords));
            Assert.Equal(
                "permission.manage-settings",
                ModuleCatalogSeed.PermissionKeyFor(AppPermission.ManageSettings));
        }

        [Fact]
        public void Seed_DisablingModuleHidesOnlyItsRoutes_ForThatOfficeOnly()
        {
            var registry = ModuleCatalogSeed.CreateRegistry();
            var reports = ModuleCatalogSeed.RouteMap()
                .Where(r => r.ModuleKey == ShellGroups.Reports).ToArray();
            Assert.NotEmpty(reports);

            // النواة لا تُعطَّل، وتعطيل التقارير لمكتب لا يمس غيره
            Assert.False(registry.SetEnabled(
                "office-a", ModuleCatalogSeed.CoreModuleKey, false).Success);
            Assert.True(registry.SetEnabled("office-a", ShellGroups.Reports, false).Success);
            foreach (var seeded in reports)
            {
                Assert.False(registry.TryResolveRoute("office-a", seeded.ModuleRouteKey, out _));
                Assert.True(registry.TryResolveRoute("office-b", seeded.ModuleRouteKey, out _));
            }
            Assert.Equal(
                ShellRouteRegistry.All.Count - reports.Length,
                registry.GetRoutes("office-a").Count);

            Assert.True(registry.SetEnabled("office-a", ShellGroups.Reports, true).Success);
            Assert.Equal(ShellRouteRegistry.All.Count, registry.GetRoutes("office-a").Count);
        }

        [Fact]
        public void Seed_BoundariesMatchModules_NoOverlapNoInventedLegacyOwnership()
        {
            var definitions = ModuleCatalogSeed.Definitions();
            var boundaries = ModuleCatalogSeed.Boundaries();

            Assert.Equal(
                definitions.Select(m => m.Key).ToArray(),
                boundaries.Select(b => b.ModuleKey).ToArray());
            foreach (var boundary in boundaries)
            {
                var module = Assert.Single(definitions, m => m.Key == boundary.ModuleKey);
                Assert.Equal(module.Dependencies.ToArray(), boundary.AllowedDependencies.ToArray());
                Assert.Empty(boundary.ContractTypeNames);
                // كود الأقسام القديم في الجذر لا يدّعيه أي حدّ
                Assert.False(boundary.OwnsType("SimpleAccountingAppNew.ClientsPageContent"));
                Assert.False(boundary.OwnsType("SimpleAccountingAppNew.Services.PermissionService"));
            }

            // لا بادئات متداخلة ولا اعتماد مجهول عند المحلّل
            var report = ModuleBoundaryAnalyzer.Analyze(
                boundaries, Array.Empty<TypeDependencyEdge>());
            Assert.True(report.IsClean, string.Join(" | ", report.Violations));

            // ما هو مملوك فعلًا اليوم: التنقّل للنواة وخطة 4 لمديولها
            var core = Assert.Single(boundaries, b => b.ModuleKey == ModuleCatalogSeed.CoreModuleKey);
            Assert.True(core.OwnsType(
                "SimpleAccountingAppNew.Services.Navigation.ShellRouteRegistry"));
            var plan4 = Assert.Single(boundaries, b => b.ModuleKey == ShellGroups.Plan4);
            Assert.True(plan4.OwnsType(
                "SimpleAccountingAppNew.Services.Plan4.Modules.ModuleRegistry"));
        }

        [Fact]
        public void Seed_EachCallBuildsFreshIndependentRegistry()
        {
            var first = ModuleCatalogSeed.CreateRegistry();
            var second = ModuleCatalogSeed.CreateRegistry();

            Assert.True(first.SetEnabled("office-a", ShellGroups.Reports, false).Success);
            Assert.False(first.IsEnabled("office-a", ShellGroups.Reports));
            Assert.True(second.IsEnabled("office-a", ShellGroups.Reports));
            Assert.Equal(
                ModuleCatalogSeed.Definitions().Select(m => m.Key).ToArray(),
                ModuleCatalogSeed.Definitions().Select(m => m.Key).ToArray());
        }
    }
}
