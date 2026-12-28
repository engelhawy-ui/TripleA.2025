using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.SiteManagement;
using SimpleAccountingAppNew.Models.Workflow;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Activities;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Parties;
using SimpleAccountingAppNew.Services.Plan4.Reports;
using SimpleAccountingAppNew.Services.Quantity;
using SimpleAccountingAppNew.Services.ServiceProviders;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهام 37-39 (موجة ثانية): حسم بقاء أسطح
    /// التقارير/الشريط بلا كسر الصورة المعتمدة وتحويل
    /// التبويبي لتبويبه برابط عميق، شاشات اليوم الأربع
    /// مرشحات على نواة واحدة بروابط عميقة لسجلاتها،
    /// وصلاحية سجل مربوطة بطرق كتابة/قراءة حساسة في
    /// خدمات كانت مفتوحة مع اختبارات رفض. بيانات
    /// مصطنعة فقط وبلا قاعدة حقيقية، والاختبارات
    /// مكتوبة غير مشغّلة في هذه الموجة (لا بناء).
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Tasks37_39Wave2Tests
    {
        private static readonly DateTime Today = new(2026, 12, 28);

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                   && !File.Exists(Path.Combine(
                       dir.FullName, "SimpleAccountingAppNew.csproj")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return File.ReadAllText(
                Path.Combine(new[] { dir!.FullName }.Concat(parts)
                    .ToArray()));
        }

        // ---------- مهمة 37: حسم البقاء والشريط ----------

        [Fact]
        public void Placement_EverySurfaceDecided_SidebarMatches()
        {
            var registry = HomeMetricWiring.CreateRegistry();
            Assert.Empty(ReportSurfaceCatalog.Validate(registry));
            Assert.Equal(13,
                ReportSurfaceCatalog.PlacementDecisions.Count);

            var sidebar = ReportSurfaceCatalog.PlacementDecisions
                .Where(d => d.Placement
                    == ReportSurfacePlacement.SidebarAndTab)
                .Select(d => d.RouteKey)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(
                new[]
                {
                    ShellRoutes.ClientBalances,
                    ShellRoutes.Dashboard,
                    ShellRoutes.ReportsCenter,
                    ShellRoutes.SupplierPayments
                },
                sidebar);
            Assert.All(
                ReportSurfaceCatalog.PlacementDecisions,
                d =>
                {
                    Assert.False(
                        string.IsNullOrWhiteSpace(d.Reason));
                    var route = ShellRouteRegistry.Find(d.RouteKey);
                    Assert.NotNull(route);
                    Assert.Equal(
                        d.Placement
                            == ReportSurfacePlacement.SidebarAndTab,
                        route!.ShowInSidebar);
                });
        }

        [Fact]
        public void Placement_TabOnlyRoute_ResolvesToCenterTab()
        {
            var resolved = ReportSurfaceCatalog.ResolveNavigation(
                ShellRoutes.SupplierStatement,
                NavigationParameters.Of(
                    ShellParameterKeys.SupplierId, 42));
            Assert.Equal(ShellRoutes.ReportsCenter, resolved.RouteKey);
            Assert.Equal("supplier-statement",
                resolved.Parameters.GetString(
                    ShellParameterKeys.ReportTab));
            // معامل الرابط العميق الأصلي لا يضيع بالتحويل
            Assert.Equal(42, resolved.Parameters.GetInt(
                ShellParameterKeys.SupplierId));

            var site = ReportSurfaceCatalog.ResolveNavigation(
                ShellRoutes.SiteReports,
                NavigationParameters.Of(
                    ShellParameterKeys.ProjectId, 7));
            Assert.Equal(ShellRoutes.ReportsCenter, site.RouteKey);
            Assert.Equal("site-reports",
                site.Parameters.GetString(
                    ShellParameterKeys.ReportTab));
            Assert.Equal(7, site.Parameters.GetInt(
                ShellParameterKeys.ProjectId));
        }

        [Fact]
        public void Placement_SidebarSurvivor_OpensOwnRoute()
        {
            foreach (var routeKey in new[]
                     {
                         ShellRoutes.ReportsCenter,
                         ShellRoutes.Dashboard,
                         ShellRoutes.ClientBalances,
                         ShellRoutes.SupplierPayments,
                         ShellRoutes.Clients
                     })
            {
                var resolved =
                    ReportSurfaceCatalog.ResolveNavigation(
                        routeKey, NavigationParameters.Empty);
                Assert.Equal(routeKey, resolved.RouteKey);
                Assert.Null(resolved.Parameters.GetString(
                    ShellParameterKeys.ReportTab));
            }
        }

        [Fact]
        public void Placement_ShellAndCenter_WiredToDecision()
        {
            string shell = Source(
                "Views", "Shell", "ShellWindow.xaml.cs");
            Assert.Contains(
                "ReportSurfaceCatalog.ResolveNavigation", shell);
            string center = Source(
                "Views", "ReportsCenterWindow.xaml.cs");
            Assert.Contains("ApplyShellParameters", center);
            Assert.Contains("ShellParameterKeys.ReportTab", center);
            Assert.Contains("_deepLinkParameters", center);
        }

        // ---------- مهمة 38: شاشات اليوم الأربع نواة واحدة ----------

        private static TodoItem Task(int id, DateTime due) => new()
        {
            Id = id,
            Title = "مهمة تجريبية " + id,
            DueDate = due,
            OriginalDate = due,
            ClientId = 7,
            Priority = TodoPriority.Urgent,
            CreatedAt = Today,
            UpdatedAt = Today
        };

        private static Notification Stored(int id) => new()
        {
            Id = id,
            Title = "إشعار تجريبي " + id,
            Message = "نص تجريبي",
            Type = NotificationType.General,
            Priority = NotificationPriority.High,
            IsRead = false,
            CreatedAt = Today,
            RelatedEntityType = "Client",
            RelatedEntityId = 7
        };

        private static RecordKernelItem[] KernelItems() => new[]
        {
            RecordKernel.FromTodo(Task(5, Today)),
            RecordKernel.FromNotification(Stored(9)),
            RecordKernel.FromActivity(new RecordActivityEntry(
                "a1", new RecordRef("SiteProject", "3"),
                RecordActivityKind.Note,
                Today.AddHours(9).ToUniversalTime(),
                "مستخدم تجريبي", "نشاط تجريبي"))
        };

        [Fact]
        public void TodayScreens_FourFiltersOverOneKernel()
        {
            Assert.Equal(4, TodayScreens.All.Count);
            var items = KernelItems();
            var home = TodayScreens.ItemsFor(
                TodayScreens.HomeKey, items, Today);
            var dashboard = TodayScreens.ItemsFor(
                TodayScreens.DashboardKey, items, Today);
            var todo = TodayScreens.ItemsFor(
                TodayScreens.TodoKey, items, Today);
            var notifications = TodayScreens.ItemsFor(
                TodayScreens.NotificationsKey, items, Today);

            // نفس البنود بنفس المعرّفات والترتيب في كل شاشة
            Assert.Equal(
                home.Select(i => i.Id),
                dashboard.Select(i => i.Id));
            Assert.Equal(3, home.Count);
            Assert.Single(todo);
            Assert.Equal(RecordKernelKind.Task, todo[0].Kind);
            Assert.Single(notifications);
            Assert.Equal(
                RecordKernelKind.Notification,
                notifications[0].Kind);
            Assert.All(TodayScreens.All, screen =>
                Assert.NotNull(
                    ShellRouteRegistry.Find(screen.RouteKey)));
        }

        [Fact]
        public void TodayKernel_DeepLinksOpenExactRecord()
        {
            var items = KernelItems();
            var task = RecordKernelDeepLink.For(
                items.Single(i => i.Kind == RecordKernelKind.Task));
            Assert.Equal(ShellRoutes.Todo, task.RouteKey);
            Assert.Equal(5, task.Parameters.GetInt(
                ShellParameterKeys.TodoId));
            Assert.Equal("2026-12-28",
                task.Parameters.GetString("date"));

            var notification = RecordKernelDeepLink.For(items.Single(
                i => i.Kind == RecordKernelKind.Notification));
            Assert.Equal(
                ShellRoutes.ClientAccounts, notification.RouteKey);
            Assert.Equal(7, notification.Parameters.GetInt(
                ShellParameterKeys.ClientId));

            var activity = RecordKernelDeepLink.For(items.Single(
                i => i.Kind == RecordKernelKind.Activity));
            Assert.Equal(
                ShellRoutes.SiteProject, activity.RouteKey);
            Assert.Equal(3, activity.Parameters.GetInt(
                ShellParameterKeys.ProjectId));

            // إشعار عام بلا سجل: شاشة الإشعارات على إشعاره
            var general = RecordKernel.FromNotification(
                new Notification
                {
                    Id = 11,
                    Title = "عام تجريبي",
                    Message = "نص",
                    CreatedAt = Today
                });
            var generalLink = RecordKernelDeepLink.For(general);
            Assert.Equal(
                ShellRoutes.Notifications, generalLink.RouteKey);
            Assert.Equal(11, generalLink.Parameters.GetInt(
                ShellParameterKeys.NotificationId));
        }

        [Fact]
        public void TodayKernel_ReachesHomeAttentionWithDeepLink()
        {
            var board = new MorningBoardSnapshot
            {
                Date = Today,
                Treasury = new TreasuryBalanceBreakdown
                {
                    Cash = 1000m, Bank = 2000m,
                    Wallet = 500m, Custody = 500m
                }
            };
            var snapshot = HomeDashboardBuilder.Build(
                board, null, licensesInProgress: 0,
                unreadStoredNotifications: 0,
                UserRole.Manager, Today,
                kernelItems: KernelItems());
            // مهمة وإشعار مفتوحان في الانتباه، النشاط تاريخ
            // لا انتباه، وبنفس سقف الصفوف الظاهرة القائم
            Assert.Equal(2, snapshot.AttentionTotal);
            Assert.Contains(snapshot.AttentionVisible, a =>
                a.Route.RouteKey == ShellRoutes.Todo
                && a.Route.Parameter(
                    ShellParameterKeys.TodoId) == "5");
            Assert.Contains(snapshot.AttentionVisible, a =>
                a.Route.RouteKey == ShellRoutes.ClientAccounts
                && a.Route.Parameter(
                    ShellParameterKeys.ClientId) == "7");

            // مشاهد: وجهة حسابات العملاء محجوبة فلا يتسرب
            // عنوان إشعارها، والمهمة بصلاحية العرض تبقى
            var viewer = HomeDashboardBuilder.Build(
                board, null, licensesInProgress: 0,
                unreadStoredNotifications: 0,
                UserRole.Viewer, Today,
                kernelItems: KernelItems());
            Assert.DoesNotContain(viewer.AttentionVisible, a =>
                a.Route.RouteKey == ShellRoutes.ClientAccounts);
            Assert.Contains(viewer.AttentionVisible, a =>
                a.Route.RouteKey == ShellRoutes.Todo);
        }

        [Fact]
        public void TodayScreens_DeepLinkTargetsWired()
        {
            Assert.Contains("ShellParameterKeys.TodoId",
                Source("TodoPage.xaml.cs"));
            Assert.Contains("ShellParameterKeys.NotificationId",
                Source("NotificationsPage.xaml.cs"));
            Assert.Contains("page.RefreshAsync(parameters)",
                Source("Services", "Navigation",
                    "ShellRouteFactory.cs"));
        }

        // ---------- مهمة 39: رفض في خدمات كانت مفتوحة ----------

        private static AppDbContext NewContext() =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        private static async Task AsRole(
            UserRole role, Func<Task> body)
        {
            var previous = CurrentUser.LoggedInUser;
            try
            {
                CurrentUser.LoggedInUser = new User
                {
                    Id = 99,
                    Username = "مستخدم تجريبي",
                    Role = role,
                    PasswordHash = "x"
                };
                await body();
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
            }
        }

        [Fact]
        public async Task RecordGate_WritesDeniedForViewer()
        {
            await AsRole(UserRole.Viewer, async () =>
            {
                using var context = NewContext();
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new WorkflowService(context)
                        .CreateWorkflowAsync(new Workflow()));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    ContractDeletionService
                        .DeleteLicenseContractAsync(context, 1));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    ContractArchiveService.SetArchivedAsync(
                        context, ProfessionalContractKind.License,
                        1, archived: true));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new SiteDailyLogService(context)
                        .AddDailyLogAsync(new SiteDailyLog()));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new MaterialReservationService(context)
                        .AddPaymentAsync(
                            new MaterialReservationPayment()));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new SiteStageService(context)
                        .StartStageAsync(1));
                Assert.Throws<RecordAccessDeniedException>(() =>
                    new QuantityTakeoffService(context)
                        .CreateTakeoff(
                            new Models.Quantity.QuantityTakeoff()));
                // حذف جماعي للإشعارات بلا Delete
                Assert.Throws<UnauthorizedAccessException>(() =>
                    new NotificationService(context)
                        .DeleteAllNotifications());
                Assert.Throws<UnauthorizedAccessException>(() =>
                    new NotificationService(context)
                        .MarkAllAsRead());
            });
        }

        [Fact]
        public async Task RecordGate_SensitiveReadsDeniedForViewer()
        {
            await AsRole(UserRole.Viewer, async () =>
            {
                using var context = NewContext();
                // أرصدة مقدم خدمة وكشفها: سجلات مالية
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new ServiceProviderService(context)
                        .ListBalancesAsync());
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new ServiceProviderService(context)
                        .StatementAsync(1));
                // خيارات خامات عميل مباشرة: سجلات مالية
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new QuickClientDirectMaterialService(context)
                        .LoadOptionsAsync(1));
                // دليل الأطراف الموحد: إدارة إعدادات
                Assert.Throws<RecordAccessDeniedException>(() =>
                    PartyDirectoryService.Load(context));
                // بائعو اتحاد ملاك خطة 4: سجلات مالية
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new OwnersSectionBudgetService(context)
                        .ListVendorsAsync(1));
                // حصر هندسي: وجهته استيراد AutoCAD بإنشاء
                Assert.Throws<RecordAccessDeniedException>(() =>
                    new QuantityTakeoffService(context)
                        .GetTakeoff(1));
            });
        }

        [Fact]
        public async Task RecordGate_DeleteDeniedForAccountant()
        {
            // المحاسب يحرّر ولا يحذف: حذف عقد/حصر يُرفض
            // في الخدمة لا بإخفاء زر
            await AsRole(UserRole.Accountant, async () =>
            {
                using var context = NewContext();
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    ContractDeletionService
                        .DeleteSupervisionContractAsync(context, 1));
                Assert.Throws<RecordAccessDeniedException>(() =>
                    new QuantityTakeoffService(context)
                        .DeleteTakeoff(1));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new WorkflowService(context)
                        .DeleteStageAsync(1));
            });
        }

        [Fact]
        public void RecordGate_WiredIntoFormerlyOpenServices()
        {
            // دليل ربط فعلي: كل خدمة كانت مفتوحة تستدعي
            // البوابة قبل قراءة/كتابة سجلها الحساس
            var wiring = new string[][]
            {
                new[] { "Services", "ContractArchiveService.cs" },
                new[] { "Services", "ContractDeletionService.cs" },
                new[] { "Services", "WorkflowService.cs" },
                new[] { "Services", "WorkflowMovementService.cs" },
                new[] { "Services", "WorkflowProgressService.cs" },
                new[] { "Services", "Quantity",
                    "QuantityTakeoffService.cs" },
                new[] { "Services", "SiteManagement",
                    "MaterialReservationService.cs" },
                new[] { "Services", "SiteManagement",
                    "SiteDailyLogService.cs" },
                new[] { "Services", "SiteManagement",
                    "SiteReportService.cs" },
                new[] { "Services", "SiteManagement",
                    "SiteStageService.cs" },
                new[] { "Services", "SiteManagement",
                    "SiteTemplateService.cs" },
                new[] { "Services", "ServiceProviders",
                    "ServiceProviderService.cs" },
                new[] { "Services", "QuickClientDirectMaterialService.cs" },
                new[] { "Services", "Plan4", "Parties",
                    "PartyDirectoryService.cs" },
                new[] { "Services", "Plan4", "Gl",
                    "OperationalShadowAdapter.cs" },
                new[] { "Services", "Plan4", "OwnersUnion",
                    "OwnersPeopleFundsFeePlanService.cs" },
                new[] { "Services", "Plan4", "OwnersUnion",
                    "OwnersSectionBudgetService.cs" }
            };
            foreach (var parts in wiring)
                Assert.True(
                    Source(parts).Contains(
                        "RecordAccessGate.RequireForRoute"),
                    "خدمة بلا ربط بوابة سجل: "
                    + string.Join("/", parts));
        }
    }
}
