using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 1/20: سجلّ مديولات Modular Monolith.
    /// بيانات اصطناعية بالكامل؛ لا قاعدة بيانات ولا ملفات قائمة.
    /// </summary>
    public class Plan4ModulesTests
    {
        private static ModuleDefinition Core() => new(
            "shell", "الشل", isCore: true,
            routes: new[] { new ModuleRoute("shell.home", "home", "الرئيسية") },
            permissions: new[] { new ModulePermission("shell.admin", "إدارة الشل") });

        private static ModuleDefinition Clients(bool enabledByDefault = true) => new(
            "clients", "العملاء", enabledByDefault: enabledByDefault,
            dependencies: new[] { "shell" },
            routes: new[]
            {
                new ModuleRoute("clients.list", "clients/list", "قائمة العملاء",
                    requiredPermissionKey: "clients.view", order: 10),
            },
            permissions: new[] { new ModulePermission("clients.view", "عرض العملاء") },
            searchProviders: new[]
            {
                new ModuleSearchProvider("clients.global", "بحث العملاء", "clients.list"),
            });

        private static ModuleDefinition Reports() => new(
            "reports", "التقارير", enabledByDefault: false,
            dependencies: new[] { "clients" },
            routes: new[] { new ModuleRoute("reports.home", "reports", "التقارير") });

        private static ModuleRegistry RegistryWith(params ModuleDefinition[] modules)
        {
            var registry = new ModuleRegistry();
            foreach (var module in modules) registry.Register(module);
            return registry;
        }

        [Fact]
        public void EnabledModules_ExposeRoutesPermissionsAndSearch_PerOffice()
        {
            var registry = RegistryWith(Core(), Clients(), Reports());

            // reports معطّل افتراضيًا: لا مساراته لمكتب لم يفعّله
            Assert.True(registry.TryResolveRoute("office-a", "clients.list", out var route));
            Assert.Equal("clients", route!.ModuleKey);
            Assert.False(registry.TryResolveRoute("office-a", "reports.home", out _));
            Assert.True(registry.IsPermissionAvailable("office-a", "clients.view"));
            Assert.Equal(new[] { "clients.global" },
                registry.GetSearchProviders("office-a").Select(s => s.Provider.Key).ToArray());

            // تفعيله لمكتب واحد لا يسرّب لمكتب آخر
            Assert.True(registry.SetEnabled("office-a", "reports", true).Success);
            Assert.True(registry.TryResolveRoute("office-a", "reports.home", out _));
            Assert.False(registry.TryResolveRoute("office-b", "reports.home", out _));
            Assert.False(registry.IsEnabled("office-b", "reports"));

            // تعطيل clients لمكتب ثالث يخفي مساراته وصلاحياته وبحثه عنه وحده
            Assert.True(registry.SetEnabled("office-c", "clients", false).Success);
            Assert.False(registry.TryResolveRoute("office-c", "clients.list", out _));
            Assert.False(registry.IsPermissionAvailable("office-c", "clients.view"));
            Assert.Empty(registry.GetSearchProviders("office-c"));
            Assert.True(registry.IsEnabled("office-a", "clients"));
        }

        [Fact]
        public void Register_ConflictingKeys_RejectedAtomicallyWithAllConflicts()
        {
            var registry = RegistryWith(Core(), Clients());
            var intruder = new ModuleDefinition(
                "clients-copy", "نسخة",
                routes: new[]
                {
                    // مفتاح مسار مكرر (بحالة أحرف مختلفة) + مسار تنقّل مكرر
                    new ModuleRoute("Clients.List", "clients/list", "مكرر"),
                    new ModuleRoute("copy.unique", "copy", "فريد"),
                },
                permissions: new[] { new ModulePermission("clients.view", "مكررة") },
                searchProviders: new[]
                {
                    new ModuleSearchProvider("clients.global", "مكرر", "copy.unique"),
                });

            var result = registry.TryRegister(intruder);

            Assert.False(result.Success);
            Assert.Contains(result.Conflicts, c =>
                c.Kind == ModuleConflictKind.RouteKey && c.OwnerModuleKey == "clients");
            Assert.Contains(result.Conflicts, c => c.Kind == ModuleConflictKind.RoutePath);
            Assert.Contains(result.Conflicts, c => c.Kind == ModuleConflictKind.PermissionKey);
            Assert.Contains(result.Conflicts, c => c.Kind == ModuleConflictKind.SearchKey);

            // ذرّي: المديول المرفوض لم يُسجَّل ولم يحجز حتى مفاتيحه الفريدة
            Assert.False(registry.TryGetModule("clients-copy", out _));
            var fixedModule = new ModuleDefinition(
                "clients-copy", "نسخة مصلحة",
                routes: new[] { new ModuleRoute("copy.unique", "copy", "فريد") });
            Assert.True(registry.TryRegister(fixedModule).Success);

            // مفتاح مديول مكرر وتكرار داخل المديول نفسه وبحث لمسار غريب
            Assert.False(registry.TryRegister(Clients()).Success);
            var selfDuplicated = new ModuleDefinition(
                "dup", "مكرر داخليًا",
                routes: new[]
                {
                    new ModuleRoute("dup.a", "dup/a", "أ"),
                    new ModuleRoute("dup.a", "dup/b", "ب"),
                },
                searchProviders: new[]
                {
                    new ModuleSearchProvider("dup.search", "بحث", "clients.list"),
                });
            var selfResult = registry.TryRegister(selfDuplicated);
            Assert.False(selfResult.Success);
            Assert.Contains(selfResult.Conflicts, c => c.Kind == ModuleConflictKind.RouteKey);
            Assert.Contains(selfResult.Conflicts,
                c => c.Kind == ModuleConflictKind.SearchRouteMissing);
            Assert.Throws<ModuleConflictException>(() => registry.Register(Clients()));
        }

        [Fact]
        public void SetEnabled_EnforcesCoreDependenciesAndDependents()
        {
            var registry = RegistryWith(Core(), Clients(enabledByDefault: false), Reports());

            // الأساسي لا يُعطَّل، والمجهول يُرفض بشرح
            var coreOff = registry.SetEnabled("office-a", "shell", false);
            Assert.False(coreOff.Success);
            Assert.Contains(coreOff.Problems,
                p => p.Error == ModuleEnablementError.CoreModuleCannotBeDisabled);
            Assert.True(registry.IsEnabled("office-a", "shell"));
            Assert.Contains(registry.SetEnabled("office-a", "ghost", true).Problems,
                p => p.Error == ModuleEnablementError.UnknownModule);

            // reports يعتمد على clients المعطّل: التفعيل مرفوض حتى يُفعَّل أولًا
            var blocked = registry.SetEnabled("office-a", "reports", true);
            Assert.False(blocked.Success);
            Assert.Contains(blocked.Problems, p =>
                p.Error == ModuleEnablementError.DependencyNotEnabled
                && p.RelatedModuleKey == "clients");
            Assert.True(registry.SetEnabled("office-a", "clients", true).Success);
            Assert.True(registry.SetEnabled("office-a", "reports", true).Success);

            // تعطيل clients مرفوض ما دام reports مفعّلًا يعتمد عليه
            var disableBlocked = registry.SetEnabled("office-a", "clients", false);
            Assert.False(disableBlocked.Success);
            Assert.Contains(disableBlocked.Problems, p =>
                p.Error == ModuleEnablementError.HasEnabledDependents
                && p.RelatedModuleKey == "reports");
            Assert.True(registry.SetEnabled("office-a", "reports", false).Success);
            Assert.True(registry.SetEnabled("office-a", "clients", false).Success);
        }

        [Fact]
        public void OfficeState_ExportImport_RoundTripsAndRejectsAtomically()
        {
            var registry = RegistryWith(Core(), Clients(), Reports());
            Assert.True(registry.SetEnabled("office-a", "reports", true).Success);
            var exported = registry.ExportOfficeState("office-a");
            Assert.Single(exported);
            Assert.True(exported["reports"]);

            var other = RegistryWith(Core(), Clients(), Reports());
            Assert.True(other.ImportOfficeState("office-b", exported).Success);
            Assert.True(other.IsEnabled("office-b", "reports"));
            Assert.False(other.IsEnabled("office-c", "reports"));

            // استيراد فاسد (مجهول + تعطيل أساسي) يُرفض كله وتبقى الحالة السابقة
            var bad = other.ImportOfficeState("office-b", new Dictionary<string, bool>
            {
                ["ghost"] = true,
                ["shell"] = false,
            });
            Assert.False(bad.Success);
            Assert.True(other.IsEnabled("office-b", "reports"));

            // تفعيل بتبعية معطّلة في نفس الحالة مرفوض أيضًا
            var incoherent = other.ImportOfficeState("office-d", new Dictionary<string, bool>
            {
                ["clients"] = false,
                ["reports"] = true,
            });
            Assert.False(incoherent.Success);
            Assert.Contains(incoherent.Problems,
                p => p.Error == ModuleEnablementError.DependencyNotEnabled);
        }

        [Fact]
        public void Validate_ReportsDanglingDependencyPermissionAndCycle()
        {
            var registry = RegistryWith(
                new ModuleDefinition("alpha", "ألفا",
                    dependencies: new[] { "beta", "missing" },
                    routes: new[]
                    {
                        new ModuleRoute("alpha.home", "alpha", "ألفا",
                            requiredPermissionKey: "alpha.view"),
                    }),
                new ModuleDefinition("beta", "بيتا", dependencies: new[] { "alpha" }));

            var issues = registry.Validate();
            Assert.Contains(issues, i => i.Contains("missing"));
            Assert.Contains(issues, i => i.Contains("alpha.view"));
            Assert.Contains(issues, i => i.Contains("دورة"));

            // دورة التبعيات تمنع التفعيل الصريح حتى لو بدا المديول مفعّلًا افتراضيًا
            var enable = registry.SetEnabled("office-a", "alpha", true);
            Assert.False(enable.Success);
            Assert.Contains(enable.Problems,
                p => p.Error == ModuleEnablementError.DependencyCycle);

            Assert.Empty(RegistryWith(Core(), Clients()).Validate());
        }

        [Fact]
        public void Keys_AreNormalizedAndValidated()
        {
            var module = new ModuleDefinition(" Clients ", "عملاء");
            Assert.Equal("clients", module.Key);
            Assert.Throws<ArgumentException>(() => new ModuleDefinition("bad key", "سيئ"));
            Assert.Throws<ArgumentException>(() => new ModuleDefinition("a.b", "بنقطة"));
            Assert.Throws<ArgumentException>(() =>
                new ModuleRoute("x..y", "x", "نقطتان"));
            Assert.Throws<ArgumentException>(() =>
                new ModuleDefinition("self", "ذاتي", dependencies: new[] { "self" }));
        }
    }
}
