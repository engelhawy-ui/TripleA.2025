using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Crm;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — مهمة 28: مسارات خطة 4 التسعة بتنقّل Shell
    /// وصلاحية مثبتة قبولًا ورفضًا لكل مسار، ومهمة 34:
    /// تعطيل مديول يغيّر فعليًا تنقّل الـShell وصلاحياته
    /// لكل مكتب (ModuleShellGate داخل
    /// ShellRouteRegistry.CanAccess/Search)، ومهمة 39:
    /// سياسة صلاحيات مستوى سجل مربوطة بخدمات عملاء/حسابات/
    /// اتحاد فعلية بنقاط Require/Filter واختبار رفض لكل
    /// خدمة مربوطة، فوق اختبار رفض لكل مديول كتالوج.
    /// كل اختبار بمكتب صريح معزول حتى لا تتلوث حالة بوابة
    /// مشتركة بين اختبارات متوازية، وبلا قاعدة بيانات:
    /// الحفظ الدائم نفسه مغطى في Plan4PersistenceTests.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4ModuleGateRecordAccessTests
    {
        private static string Office(string name) =>
            "gate-test-" + name;

        private static void Apply(
            string office, params (string Module, bool Enabled)[] choices)
        {
            var state = choices.ToDictionary(
                c => c.Module, c => c.Enabled, StringComparer.Ordinal);
            var result = ModuleShellGate.ApplyState(office, state);
            Assert.True(result.Success,
                string.Join("؛ ", result.Problems.Select(
                    ModuleStateStore.DescribeEnablementProblem)));
        }

        // ---------- مهمة 34: إنفاذ التنقّل والصلاحيات ----------

        [Fact]
        public void DisabledModule_RoutesDeniedForThatOfficeOnly()
        {
            var office = Office("clients-off");
            var other = Office("clients-on");
            Apply(office, ("clients", false));
            Apply(other);

            // وجهات العملاء مرفوضة حتى للمسؤول في هذا المكتب
            foreach (var key in new[]
                     {
                         ShellRoutes.Clients, ShellRoutes.ClientAccounts,
                         ShellRoutes.Contracts, ShellRoutes.Workflow,
                         ShellRoutes.WorkflowDetails
                     })
            {
                Assert.False(
                    ShellRouteRegistry.CanAccess(UserRole.Admin, key, office),
                    key);
                Assert.True(
                    ShellRouteRegistry.CanAccess(UserRole.Admin, key, other),
                    key);
            }
            // أقسام أخرى في المكتب نفسه لم تتأثر
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.Treasury, office));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.Home, office));

            var reason = ShellRouteRegistry.DeniedReason(
                UserRole.Admin,
                ShellRouteRegistry.Find(ShellRoutes.Clients), office);
            Assert.Contains("معطّل لهذا المكتب", reason);
            Assert.Contains("العملاء", reason);
        }

        [Fact]
        public void DisabledModule_HiddenFromShellSearch()
        {
            var office = Office("search-off");
            Apply(office, ("clients", false));

            var found = ShellRouteRegistry.Search(
                UserRole.Admin, "عملاء", office);
            Assert.DoesNotContain(found, r =>
                ModuleShellGate.OwnerModuleKeyOf(r.Key) == "clients");
            // بحث بلا كلمة: لا وجهة من المديول المعطّل إطلاقًا
            var all = ShellRouteRegistry.Search(UserRole.Admin, null, office);
            Assert.All(all, r => Assert.NotEqual(
                "clients", ModuleShellGate.OwnerModuleKeyOf(r.Key)));
            Assert.Contains(all, r => r.Key == ShellRoutes.Treasury);
        }

        [Fact]
        public void DisabledModule_PermissionOnlyServingItBecomesUnavailable()
        {
            var office = Office("admin-off");
            Apply(office, ("admin", false));

            // ManagePartners لا تخدم إلا وجهة الشركاء (إدارة)
            Assert.False(ModuleShellGate.IsPermissionEnabled(
                office, AppPermission.ManagePartners));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.Partners, office));
            // صلاحية تخدم أقسامًا مفعّلة أخرى تبقى متاحة
            Assert.True(ModuleShellGate.IsPermissionEnabled(
                office, AppPermission.ViewFinancialRecords));
            // الخروج والإغلاق بملكية النواة: لا تعطيل يحبس المستخدم
            Assert.True(ModuleShellGate.IsRouteEnabled(
                office, ShellRoutes.Logout));
            Assert.True(ModuleShellGate.IsRouteEnabled(
                office, ShellRoutes.Exit));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.Logout, office));
        }

        [Fact]
        public void DisabledPlan4_ManagementRouteStaysReachable()
        {
            var office = Office("plan4-off");
            Apply(office, ("plan4", false));

            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.Plan4Gl, office));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.Plan4Crm, office));
            // طريق العودة لإعادة التفعيل لا يُقفل بتعطيل مديوله،
            // وصلاحية الدور ما زالت تحرسه
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Manager, ShellRoutes.Plan4Modules, office));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.Plan4Modules, office));
        }

        [Fact]
        public void ReEnablingModule_RestoresNavigation()
        {
            var office = Office("toggle");
            Apply(office, ("sites", false));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.Sites, office));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.SiteProject, office));

            Apply(office, ("sites", true));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.Sites, office));
            Assert.Equal(string.Empty, ShellRouteRegistry.DeniedReason(
                UserRole.Admin,
                ShellRouteRegistry.Find(ShellRoutes.Sites), office));
        }

        [Fact]
        public void UnknownRoute_AndCoreDisableAttempt_FailClosed()
        {
            var office = Office("unknown");
            Apply(office);
            Assert.False(ModuleShellGate.IsRouteEnabled(
                office, "no-such-route"));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Admin, "no-such-route", office));
            // تعطيل النواة مرفوض ذرّيًا ولا يغيّر الحالة
            var result = ModuleShellGate.ApplyState(office,
                new Dictionary<string, bool> { ["shell"] = false });
            Assert.False(result.Success);
            Assert.True(ModuleShellGate.IsModuleEnabled(office, "shell"));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Admin, ShellRoutes.Home, office));
        }

        [Fact]
        public void EveryCatalogRoute_HasOwnerModule_AndDefaultsEnabled()
        {
            var office = Office("defaults");
            Apply(office);
            foreach (var route in ShellRouteRegistry.All)
            {
                Assert.NotNull(ModuleShellGate.OwnerModuleKeyOf(route.Key));
                Assert.True(
                    ModuleShellGate.IsRouteEnabled(office, route.Key),
                    route.Key);
            }
        }

        // ---------- مهمة 39: رفض مستوى سجل لكل مديول ----------

        public static IEnumerable<object[]> CatalogModules() =>
            ModuleCatalogSeed.Definitions()
                .Select(m => new object[] { m.Key });

        private static RecordSubject Subject(
            string office, RecordScope scope = RecordScope.Office,
            decimal? limit = null, bool canApproveOwn = false) =>
            RecordSubject.FromRole(
                "user-1", office, UserRole.Manager, scope,
                limit, canApproveOwn);

        private static RecordDescriptor Record(
            string module, string office,
            string? owner = "user-2", string? assignee = null,
            string? creator = "user-2", decimal? amount = null) =>
            new(module, "rec-1", office, owner, assignee, creator, amount);

        [Theory]
        [MemberData(nameof(CatalogModules))]
        public void RecordPolicy_DisabledModule_DeniesEveryModule(
            string module)
        {
            // النواة لا تُعطَّل أصلًا؛ رفضها يُختبر بالحالة
            // الصريحة في التقييم النقي حتى يغطي كل مديول
            var office = Office("rec-disabled-" + module);
            var decision = RecordAccessPolicy.Evaluate(
                Subject(office), Record(module, office),
                RecordAction.View, moduleEnabled: false);
            Assert.False(decision.Allowed);
            Assert.Equal(
                RecordAccessReason.ModuleDisabled, decision.Reason);
        }

        [Theory]
        [MemberData(nameof(CatalogModules))]
        public void RecordPolicy_OtherOffice_DeniesEveryModule(string module)
        {
            var office = Office("rec-office-" + module);
            var decision = RecordAccessPolicy.Evaluate(
                Subject(office), Record(module, "another-office"),
                RecordAction.View, moduleEnabled: true);
            Assert.False(decision.Allowed);
            Assert.Equal(RecordAccessReason.OtherOffice, decision.Reason);
        }

        [Theory]
        [MemberData(nameof(CatalogModules))]
        public void RecordPolicy_OwnScopeStranger_DeniesEveryModule(
            string module)
        {
            var office = Office("rec-scope-" + module);
            var decision = RecordAccessPolicy.Evaluate(
                Subject(office, RecordScope.Own),
                Record(module, office, owner: "someone-else",
                    creator: "someone-else"),
                RecordAction.Edit, moduleEnabled: true);
            Assert.False(decision.Allowed);
            Assert.Equal(RecordAccessReason.OutOfScope, decision.Reason);
        }

        [Theory]
        [MemberData(nameof(CatalogModules))]
        public void RecordPolicy_SelfApproval_DeniesEveryModule(
            string module)
        {
            var office = Office("rec-self-" + module);
            var decision = RecordAccessPolicy.Evaluate(
                Subject(office),
                Record(module, office, owner: "user-1",
                    creator: "user-1"),
                RecordAction.Approve, moduleEnabled: true,
                requiredPermission: AppPermission.Edit);
            Assert.False(decision.Allowed);
            Assert.Equal(RecordAccessReason.SelfApproval, decision.Reason);
        }

        [Theory]
        [MemberData(nameof(CatalogModules))]
        public void RecordPolicy_AmountOverLimit_DeniesEveryModule(
            string module)
        {
            var office = Office("rec-amount-" + module);
            var decision = RecordAccessPolicy.Evaluate(
                Subject(office, limit: 1000m),
                Record(module, office, amount: 1000.01m),
                RecordAction.Approve, moduleEnabled: true,
                requiredPermission: AppPermission.Edit);
            Assert.False(decision.Allowed);
            Assert.Equal(
                RecordAccessReason.AmountLimitExceeded, decision.Reason);
        }

        [Theory]
        [MemberData(nameof(CatalogModules))]
        public void RecordPolicy_AllowedPath_AndRequireThrowsOnDeny(
            string module)
        {
            var office = Office("rec-ok-" + module);
            Apply(office);
            var subject = Subject(office, RecordScope.Assigned);
            var own = Record(module, office, owner: "user-1",
                creator: "user-2", amount: 500m);
            // الصورة الإنتاجية: حالة المديول من البوابة نفسها
            var decision = RecordAccessPolicy.Evaluate(
                subject, own, RecordAction.Edit);
            Assert.True(decision.Allowed, decision.ArabicReason);
            RecordAccessPolicy.Require(subject, own, RecordAction.Edit);

            var stranger = Record(module, office, owner: "user-9",
                creator: "user-9");
            var ex = Assert.Throws<RecordAccessDeniedException>(() =>
                RecordAccessPolicy.Require(
                    subject, stranger, RecordAction.Edit));
            Assert.Equal(
                RecordAccessReason.OutOfScope, ex.Decision.Reason);
            Assert.NotEmpty(ex.Message);

            // ترشيح القوائم لا يسرّب سجل الغير
            var visible = RecordAccessPolicy.Filter(
                subject, new[] { own, stranger });
            Assert.Single(visible);
            Assert.Equal(own, visible[0]);
        }

        [Fact]
        public void RecordPolicy_MissingPermission_AndGateIntegration()
        {
            var office = Office("rec-perm");
            Apply(office, ("clients", false));
            // مديول معطّل في البوابة يرفض سجله في الخدمة
            var manager = Subject(office);
            var denied = RecordAccessPolicy.Evaluate(
                manager, Record("clients", office), RecordAction.View);
            Assert.Equal(
                RecordAccessReason.ModuleDisabled, denied.Reason);

            // مشاهد بلا Edit يُرفض تعديله ولو في نطاق مكتبه
            var viewer = RecordSubject.FromRole(
                "user-3", office, UserRole.Viewer, RecordScope.Office);
            var edit = RecordAccessPolicy.Evaluate(
                viewer, Record("accounts", office),
                RecordAction.Edit, moduleEnabled: true);
            Assert.False(edit.Allowed);
            Assert.Equal(
                RecordAccessReason.MissingPermission, edit.Reason);
            Assert.Contains("التعديل", edit.ArabicReason);
        }

        // ---------- مهمة 28: مسارات خطة 4 (11 بعد نقطتي 1+8) ----------

        public static IEnumerable<object[]> Plan4Routes() => new[]
        {
            new object[] { ShellRoutes.Plan4Gl,
                UserRole.Accountant, UserRole.Employee },
            new object[] { ShellRoutes.Plan4OwnersUnion,
                UserRole.Accountant, UserRole.Viewer },
            new object[] { ShellRoutes.Plan4Crm,
                UserRole.Viewer, null! },
            new object[] { ShellRoutes.Plan4Compliance,
                UserRole.Accountant, UserRole.Viewer },
            new object[] { ShellRoutes.Plan4HrPartners,
                UserRole.Manager, UserRole.Accountant },
            new object[] { ShellRoutes.Plan4SiteControl,
                UserRole.Viewer, null! },
            new object[] { ShellRoutes.Plan4FinanceControl,
                UserRole.Accountant, UserRole.Employee },
            new object[] { ShellRoutes.Plan4Modules,
                UserRole.Manager, UserRole.Accountant },
            new object[] { ShellRoutes.Plan4Postgres,
                UserRole.Manager, UserRole.Accountant },
            new object[] { ShellRoutes.AccountingPeriods,
                UserRole.Manager, UserRole.Accountant },
            new object[] { ShellRoutes.OverrunApprovals,
                UserRole.Manager, UserRole.Accountant },
        };

        [Fact]
        public void Plan4Group_HasExactlyNineHostedSidebarRoutes()
        {
            var routes = ShellRouteRegistry.InGroup(ShellGroups.Plan4);
            Assert.Equal(11, routes.Count);
            Assert.Equal(
                Plan4Routes().Select(r => (string)r[0]).OrderBy(k => k),
                routes.Select(r => r.Key).OrderBy(k => k));
            Assert.Equal(Enumerable.Range(0, 11),
                routes.Select(r => r.Order));
            Assert.All(routes, r =>
            {
                Assert.Equal(ShellRouteKind.Hosted, r.Kind);
                // نقطة 11: اتحاد الملاك مدخل مرئي واحد في
                // الحسابات؛ مسار Plan4 رابط عميق مخفي
                // للشاشة الموحدة، والعشرة الباقية ظاهرة.
                Assert.Equal(
                    r.Key != ShellRoutes.Plan4OwnersUnion,
                    r.ShowInSidebar);
                Assert.Equal("plan4",
                    ModuleShellGate.OwnerModuleKeyOf(r.Key));
            });
        }

        [Theory]
        [MemberData(nameof(Plan4Routes))]
        public async Task Plan4Route_PermissionAcceptAndRejectProven(
            string key, UserRole allowedRole, UserRole? deniedRole)
        {
            var office = Office("plan4-route-" + key);
            Apply(office);
            var route = ShellRouteRegistry.Find(key);
            Assert.NotNull(route);

            // قبول: صلاحية الدور (+ الإضافية إن وُجدت) والبحث
            Assert.True(ShellRouteRegistry.CanAccess(
                allowedRole, key, office), key);
            Assert.Equal(string.Empty, ShellRouteRegistry.DeniedReason(
                allowedRole, route, office));
            Assert.Contains(
                ShellRouteRegistry.Search(allowedRole, null, office),
                r => r.Key == key);

            // رفض: دور بلا الصلاحية (أو بلا جلسة لمسارات
            // العرض العام) — لا تنقّل ولا بحث وسبب عربي صريح
            Assert.False(ShellRouteRegistry.CanAccess(
                deniedRole, key, office), key);
            Assert.NotEmpty(ShellRouteRegistry.DeniedReason(
                deniedRole, route, office));
            Assert.DoesNotContain(
                ShellRouteRegistry.Search(deniedRole, null, office),
                r => r.Key == key);

            // تنقّل Shell نفسه: المقبول يُفعَّل والمرفوض لا
            // يصل للتفعيل أصلًا ويبقى بلا وجهة حالية
            async Task<(NavigationResult Result, int Activated)>
                Navigate(UserRole? role)
            {
                int activated = 0;
                var service = new ShellNavigationService(
                    r => ShellRouteRegistry.CanAccess(role, r, office),
                    r => ShellRouteRegistry.DeniedReason(role, r, office),
                    () => Task.FromResult(true),
                    (r, _, _) =>
                    {
                        activated++;
                        return Task.FromResult<object?>(new object());
                    },
                    (_, _) => { });
                var result = await service.NavigateAsync(key);
                return (result, activated);
            }

            var accepted = await Navigate(allowedRole);
            Assert.Equal(NavigationOutcome.Navigated,
                accepted.Result.Outcome);
            Assert.Equal(1, accepted.Activated);

            var denied = await Navigate(deniedRole);
            Assert.Equal(NavigationOutcome.PermissionDenied,
                denied.Result.Outcome);
            Assert.Equal(0, denied.Activated);
            Assert.NotEmpty(denied.Result.ArabicReason);
        }

        [Fact]
        public void Plan4Disabled_EightRoutesDeniedModulesStaysGuarded()
        {
            var office = Office("plan4-nine-off");
            Apply(office, ("plan4", false));
            foreach (var row in Plan4Routes())
            {
                string key = (string)row[0];
                if (key == ShellRoutes.Plan4Modules) continue;
                Assert.False(ShellRouteRegistry.CanAccess(
                    UserRole.Admin, key, office), key);
                Assert.Contains("معطّل لهذا المكتب",
                    ShellRouteRegistry.DeniedReason(
                        UserRole.Admin,
                        ShellRouteRegistry.Find(key), office));
            }
            // طريق إعادة التفعيل وحده باقٍ، بصلاحية دوره
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Manager, ShellRoutes.Plan4Modules, office));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, ShellRoutes.Plan4Modules, office));

            Apply(office, ("plan4", true));
            Assert.All(Plan4Routes(), row => Assert.True(
                ShellRouteRegistry.CanAccess(
                    UserRole.Admin, (string)row[0], office),
                (string)row[0]));
        }

        // ---------- مهمة 39: ربط الخدمات الفعلية ----------

        private static AppDbContext NewMemoryContext() =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private static RecordSubject ServiceSubject(
            UserRole role, string? office = null,
            decimal? limit = null) =>
            RecordSubject.FromRole(
                "service-user",
                office ?? ModuleShellGate.CurrentOfficeId,
                role, RecordScope.Office, limit);

        [Fact]
        public async Task ClientsService_RequireAndFilterDeny()
        {
            // Filter: بحث شامل — عميل مكتب آخر لا يظهر ولو
            // لدور يملك عرض السجلات المالية، ويظهر لفاعل مكتبنا
            var data = new GlobalSearchData
            {
                Clients = new[]
                {
                    new ClientSearchEntry(7, "C-7", "عميل تجريبي",
                        null, null, null, null)
                }
            };
            var foreign = GlobalSearchService.Search(
                data, "تجريبي", role: UserRole.Manager,
                subject: ServiceSubject(
                    UserRole.Manager, "another-office"));
            Assert.DoesNotContain(foreign.Hits,
                h => h.Kind == GlobalSearchKind.Client);
            var own = GlobalSearchService.Search(
                data, "تجريبي", role: UserRole.Manager,
                subject: ServiceSubject(UserRole.Manager));
            Assert.Contains(own.Hits,
                h => h.Kind == GlobalSearchKind.Client && h.Id == 7);

            // Require: ملف عميل 360 — مشاهد بلا عرض سجلات
            // مالية يُرفض قبل أي استعلام، ومدير يقرأ ملفه
            using var context = NewMemoryContext();
            context.Database.EnsureCreated();
            int clientId;
            using (PermissionService.BeginSystemSaveScope(
                       "بذر اختبار ربط خدمة العملاء"))
            {
                var client = new Client
                {
                    ClientCode = "C-GATE",
                    OwnerName = "عميل بوابة تجريبي"
                };
                context.Clients.Add(client);
                await context.SaveChangesAsync();
                clientId = client.ID;
            }
            var denied = await Assert.ThrowsAsync<
                RecordAccessDeniedException>(() =>
                Client360Adapter.LoadInputAsync(
                    context, clientId,
                    subject: ServiceSubject(UserRole.Viewer)));
            Assert.Equal(RecordAccessReason.MissingPermission,
                denied.Decision.Reason);
            var allowed = await Client360Adapter.LoadInputAsync(
                context, clientId,
                subject: ServiceSubject(UserRole.Manager));
            Assert.NotNull(allowed);
            Assert.Equal(clientId.ToString(), allowed!.Client.Id);
        }

        [Fact]
        public async Task AccountsService_RequireAndFilterDeny()
        {
            // Filter: فاتورة شراء في البحث الشامل لا تظهر
            // لفاعل مكتب آخر وتظهر لفاعل مكتبنا
            var data = new GlobalSearchData
            {
                Invoices = new[]
                {
                    new InvoiceSearchEntry(9, "INV-GATE", "مورد تجريبي",
                        "عميل تجريبي", new DateTime(2026, 12, 27),
                        1000m)
                }
            };
            var foreign = GlobalSearchService.Search(
                data, "تجريبي", role: UserRole.Manager,
                subject: ServiceSubject(
                    UserRole.Manager, "another-office"));
            Assert.DoesNotContain(foreign.Hits,
                h => h.Kind == GlobalSearchKind.PurchaseInvoice);
            var own = GlobalSearchService.Search(
                data, "تجريبي", role: UserRole.Manager,
                subject: ServiceSubject(UserRole.Manager));
            Assert.Contains(own.Hits,
                h => h.Kind == GlobalSearchKind.PurchaseInvoice
                     && h.Id == 9);

            // Require: تسوية فاتورة — مشاهد بلا تعديل يُرفض،
            // ومدير فوق حد مبلغه يُرفض، وتجهيز حذف محاسب بلا
            // حذف يُرفض، ومدير بلا حد يجهّز الحذف بنجاح
            using var context = NewMemoryContext();
            context.Database.EnsureCreated();
            var invoice = new PurchaseInvoice
            {
                ID = 9, TotalAmount = 1000m
            };
            var viewerService = new ClientDirectPurchaseService(
                context, ServiceSubject(UserRole.Viewer));
            var deniedEdit = await Assert.ThrowsAsync<
                RecordAccessDeniedException>(() =>
                viewerService.ReconcileInvoiceAsync(invoice));
            Assert.Equal(RecordAccessReason.MissingPermission,
                deniedEdit.Decision.Reason);

            var limitedService = new ClientDirectPurchaseService(
                context,
                ServiceSubject(UserRole.Manager, limit: 100m));
            var deniedAmount = await Assert.ThrowsAsync<
                RecordAccessDeniedException>(() =>
                limitedService.ReconcileInvoiceAsync(invoice));
            Assert.Equal(RecordAccessReason.AmountLimitExceeded,
                deniedAmount.Decision.Reason);

            var accountantService = new ClientDirectPurchaseService(
                context, ServiceSubject(UserRole.Accountant));
            var deniedDelete = await Assert.ThrowsAsync<
                RecordAccessDeniedException>(() =>
                accountantService.PrepareDeleteAsync(invoice));
            Assert.Equal(RecordAccessReason.MissingPermission,
                deniedDelete.Decision.Reason);

            var managerService = new ClientDirectPurchaseService(
                context, ServiceSubject(UserRole.Manager));
            Assert.Equal(0m,
                await managerService.PrepareDeleteAsync(invoice));
        }

        [Fact]
        public async Task OwnersUnionService_RequireAndFilterDeny()
        {
            using var context = NewMemoryContext();
            context.Database.EnsureCreated();
            int associationId;
            using (PermissionService.BeginSystemSaveScope(
                       "بذر اختبار ربط خدمة الاتحاد"))
            {
                var seed = new OwnersUnionService(
                    context, ServiceSubject(UserRole.Manager));
                var association = await seed.SaveAssociationAsync(
                    new OwnersAssociation
                    {
                        Name = "اتحاد بوابة تجريبي",
                        DefaultBasis =
                            OwnersUnionConstants.BasisFixed
                    });
                associationId = association.Id;
            }

            // Filter: قائمة الاتحادات فارغة لمشاهد بلا عرض
            // سجلات مالية، وفيها الاتحاد لمدير
            var viewerService = new OwnersUnionService(
                context, ServiceSubject(UserRole.Viewer));
            Assert.Empty(
                await viewerService.ListAssociationsAsync());
            var managerService = new OwnersUnionService(
                context, ServiceSubject(UserRole.Manager));
            var listed = await managerService.ListAssociationsAsync();
            Assert.Single(listed);
            Assert.Equal(associationId, listed[0].Id);

            // Require: حفظ اتحاد وسداد بمشاهد يُرفضان قبل
            // الكتابة، وحذف وحدة بمحاسب بلا حذف يُرفض
            var deniedSave = await Assert.ThrowsAsync<
                RecordAccessDeniedException>(() =>
                viewerService.SaveAssociationAsync(
                    new OwnersAssociation
                    {
                        Name = "اتحاد مرفوض تجريبي",
                        DefaultBasis =
                            OwnersUnionConstants.BasisFixed
                    }));
            Assert.Equal(RecordAccessReason.MissingPermission,
                deniedSave.Decision.Reason);
            Assert.Single(
                await managerService.ListAssociationsAsync());

            var deniedPayment = await Assert.ThrowsAsync<
                RecordAccessDeniedException>(() =>
                viewerService.RecordPaymentAsync(
                    1, 100m, DateTime.Today, null, null, null));
            Assert.Equal(RecordAccessReason.MissingPermission,
                deniedPayment.Decision.Reason);

            var accountantService = new OwnersUnionService(
                context, ServiceSubject(UserRole.Accountant));
            var deniedDelete = await Assert.ThrowsAsync<
                RecordAccessDeniedException>(() =>
                accountantService.DeleteUnitAsync(1));
            Assert.Equal(RecordAccessReason.MissingPermission,
                deniedDelete.Decision.Reason);
        }
    }
}
