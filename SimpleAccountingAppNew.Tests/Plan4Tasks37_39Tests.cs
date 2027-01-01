using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.Plan4.Activities;
using SimpleAccountingAppNew.Services.Plan4.Foundations;
using SimpleAccountingAppNew.Services.Plan4.Modules;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.Reports;
using SimpleAccountingAppNew.Services.SiteManagement;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهام 37-39 (إكمال): أسطح التقارير تبويبات
    /// داخل المركز بتعريفات موثقة من كتالوج المحرك،
    /// أنشطة/مهام/إشعارات نواة واحدة على كل سجل وقائمة
    /// يوم واحدة في الرئيسية، وصلاحية سجل مفروضة في
    /// خدمة كل مديول باختبار رفض لكل مديول. بيانات
    /// مصطنعة فقط وبلا قاعدة حقيقية.
    /// </summary>
    [Collection("PermissionService")]
    public class Plan4Tasks37_39Tests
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

        // ---------- مهمة 37: محرك واحد وتبويبات ----------

        [Fact]
        public void ReportTabs_CatalogValid_TenNamedSurfacesPresent()
        {
            var registry = HomeMetricWiring.CreateRegistry();
            Assert.Empty(ReportSurfaceCatalog.Validate(registry));
            Assert.Equal(13, ReportSurfaceCatalog.All.Count);
            var routes = ReportSurfaceCatalog.All
                .Select(t => t.RouteKey).ToHashSet();
            foreach (var route in new[]
                     {
                         ShellRoutes.ClientBalances,
                         ShellRoutes.SupplierPayments,
                         ShellRoutes.SupplierStatement,
                         ShellRoutes.TreasuryReports,
                         ShellRoutes.TreasuryHistory,
                         ShellRoutes.CashFlowForecast,
                         ShellRoutes.AdvancedReports,
                         ShellRoutes.CustomReport,
                         ShellRoutes.ReportsCenter,
                         ShellRoutes.Dashboard
                     })
                Assert.Contains(route, routes);
            Assert.All(ReportSurfaceCatalog.All, tab =>
            {
                Assert.False(string.IsNullOrWhiteSpace(tab.Definition));
                Assert.False(string.IsNullOrWhiteSpace(tab.Source));
            });
        }

        [Fact]
        public void ReportTabs_VisibleForRoleAndModuleGate()
        {
            var office = "tabs37-office";
            var applied = ModuleShellGate.ApplyState(
                office, new Dictionary<string, bool>());
            Assert.True(applied.Success);

            var manager = ReportSurfaceCatalog.VisibleFor(
                UserRole.Manager, office);
            Assert.Equal(13, manager.Count);

            // المشاهد: تقارير بلا مالية/سيولة/تدقيق
            var viewer = ReportSurfaceCatalog.VisibleFor(
                UserRole.Viewer, office)
                .Select(t => t.Key).ToHashSet();
            Assert.Contains("metrics-today", viewer);
            Assert.Contains("client-balances", viewer);
            Assert.DoesNotContain("supplier-payments", viewer);
            Assert.DoesNotContain("cashflow", viewer);
            Assert.DoesNotContain("audit-trail", viewer);
            Assert.DoesNotContain("export-audit", viewer);

            // تعطيل مديول التقارير لمكتب يخفي تبويباته
            // وتبقى تبويبات مديولات أخرى (أرصدة العملاء)
            var disabledOffice = "tabs37-reports-off";
            var disabled = ModuleShellGate.ApplyState(
                disabledOffice,
                new Dictionary<string, bool> { ["reports"] = false });
            Assert.True(disabled.Success);
            var visible = ReportSurfaceCatalog.VisibleFor(
                UserRole.Manager, disabledOffice)
                .Select(t => t.Key).ToHashSet();
            Assert.DoesNotContain("metrics-today", visible);
            Assert.DoesNotContain("advanced", visible);
            Assert.Contains("client-balances", visible);
            Assert.Contains("supplier-payments", visible);
        }

        [Fact]
        public void ReportTabs_CenterHostsSurfacesAsTabs()
        {
            string xaml = Source(
                "Views", "ReportsCenterWindowContent.xaml");
            Assert.Contains("<TabControl x:Name=\"ReportTabs\"", xaml);
            Assert.DoesNotContain("AdvancedReports_Click", xaml);
            string code = Source(
                "Views", "ReportsCenterWindow.xaml.cs");
            Assert.Contains("ReportSurfaceCatalog.VisibleFor", code);
            Assert.Contains(
                "ShellRouteFactory.CreateHostedContent", code);
            Assert.Contains("WireHostedTabEvents", code);
            Assert.Contains("hosted.Cleanup()", code);
        }

        // ---------- مهمة 38: نواة على كل سجل ----------

        private static TodoItem Task(
            int id, DateTime due, bool completed = false,
            int? clientId = 7,
            TodoPriority priority = TodoPriority.Normal) => new()
            {
                Id = id,
                Title = "مهمة تجريبية " + id,
                DueDate = due,
                OriginalDate = due,
                IsCompleted = completed,
                ClientId = clientId,
                Priority = priority,
                CreatedAt = Today,
                UpdatedAt = Today
            };

        private static Notification Stored(
            int id, string title, bool read = false,
            string? additionalData = null) => new()
            {
                Id = id,
                Title = title,
                Message = "نص تجريبي",
                Type = NotificationType.General,
                Priority = NotificationPriority.High,
                IsRead = read,
                CreatedAt = Today,
                RelatedEntityType = "Client",
                RelatedEntityId = 7,
                AdditionalData = additionalData
            };

        [Fact]
        public void Kernel_TaskNotificationActivity_OneRecordLine()
        {
            var task = RecordKernel.FromTodo(Task(1, Today));
            var notification = RecordKernel.FromNotification(
                Stored(2, "إشعار تجريبي"));
            var activity = RecordKernel.FromActivity(
                new RecordActivityEntry(
                    "a1", new RecordRef("Client", "7"),
                    RecordActivityKind.Updated,
                    Today.ToUniversalTime(), "مستخدم تجريبي",
                    "تعديل تجريبي"));
            var other = RecordKernel.FromTodo(
                Task(3, Today, clientId: 8));

            var line = RecordKernel.ForRecord(
                new[] { activity, notification, task, other },
                new RecordRef("Client", "7"));
            Assert.Equal(3, line.Count);
            Assert.All(line, item =>
                Assert.Equal("7", item.Record!.EntityKey));
            // المفتوح قبل النشاط المنجز في خط السجل
            Assert.Equal(
                RecordKernelKind.Activity, line[^1].Kind);
        }

        [Fact]
        public void Kernel_ReminderOfPresentTask_NotDuplicated()
        {
            var task = Task(5, Today);
            var reminder = Stored(6, "تذكير: مهمة تجريبية 5",
                additionalData:
                    TodoReminderLogic.EncodeAdditionalData(5));
            var merged = RecordKernel.Merge(
                new[]
                {
                    RecordKernel.FromTodo(task),
                    RecordKernel.FromNotification(reminder),
                    RecordKernel.FromTodo(task)
                },
                new[] { reminder });
            Assert.Single(merged);
            Assert.Equal(RecordKernelKind.Task, merged[0].Kind);
        }

        [Fact]
        public void Kernel_TodayQueue_OrderAndExclusions()
        {
            var overdue = RecordKernel.FromTodo(Task(
                1, Today.AddDays(-2),
                priority: TodoPriority.Urgent));
            var dueToday = RecordKernel.FromTodo(Task(2, Today));
            var tomorrow = RecordKernel.FromTodo(
                Task(3, Today.AddDays(1)));
            var done = RecordKernel.FromTodo(
                Task(4, Today, completed: true));
            var unread = RecordKernel.FromNotification(
                Stored(5, "غير مقروء تجريبي"));
            var read = RecordKernel.FromNotification(
                Stored(6, "مقروء تجريبي", read: true));
            var activityToday = RecordKernel.FromActivity(
                new RecordActivityEntry(
                    "a9", new RecordRef("Client", "7"),
                    RecordActivityKind.Note,
                    Today.AddHours(9).ToUniversalTime(),
                    "مستخدم تجريبي", "نشاط اليوم التجريبي"));

            var queue = RecordKernel.TodayQueue(
                new[]
                {
                    activityToday, read, done, tomorrow,
                    unread, dueToday, overdue
                },
                Today);
            Assert.Equal(
                new[] { "task:1", "task:2", "notification:5",
                        "activity:a9" },
                queue.Select(i => i.Id).ToArray());
        }

        [Fact]
        public void Kernel_ReachesHomeSnapshotTodayQueue()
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
                foundation: new FoundationContext(
                    new CompanyContext("company-1", "مكتب تجريبي")),
                kernelItems: new[]
                {
                    RecordKernel.FromTodo(Task(1, Today)),
                    RecordKernel.FromNotification(
                        Stored(2, "إشعار اليوم التجريبي"))
                });
            Assert.Equal(2, snapshot.KernelToday.Count);
            Assert.Contains(snapshot.KernelToday,
                i => i.Kind == RecordKernelKind.Task);
            Assert.Contains(snapshot.KernelToday,
                i => i.Kind == RecordKernelKind.Notification);

            string service = Source(
                "Services", "HomeDashboardService.cs");
            Assert.Contains("RecordKernel.FromTodo", service);
            Assert.Contains("RecordKernel.FromNotification", service);
            Assert.Contains("RecordKernel.FromSmartAlert", service);
            Assert.Contains("RecordKernel.Merge", service);
        }

        // ---------- مهمة 39: رفض لكل مديول في الخدمة ----------

        public static IEnumerable<object[]> ModuleRoutes() => new[]
        {
            new object[] { "shell", ShellRoutes.Notifications },
            new object[] { "clients", ShellRoutes.Clients },
            new object[] { "sites", ShellRoutes.Sites },
            new object[] { "accounts", ShellRoutes.Treasury },
            new object[] { "reports", ShellRoutes.ReportsCenter },
            new object[] { "admin", ShellRoutes.Partners },
            new object[] { "settings", ShellRoutes.Settings },
            new object[] { "plan4", ShellRoutes.Plan4OwnersUnion }
        };

        [Theory]
        [MemberData(nameof(ModuleRoutes))]
        public void RecordGate_EveryModule_ViewerEditDenied(
            string module, string route)
        {
            Assert.Equal(module,
                RecordAccessGate.ModuleKeyForRoute(route));
            var viewer = RecordSubject.FromRole(
                "viewer-1", ModuleShellGate.CurrentOfficeId,
                UserRole.Viewer, RecordScope.Office);
            var ex = Assert.Throws<RecordAccessDeniedException>(() =>
                RecordAccessGate.RequireForRoute(
                    viewer, route, "record", "1",
                    RecordAction.Edit));
            Assert.Equal(
                RecordAccessReason.MissingPermission,
                ex.Decision.Reason);

            // ومكتب آخر يُرفض ولو لمدير يملك التعديل
            var foreignManager = RecordSubject.FromRole(
                "manager-1", "another-office",
                UserRole.Manager, RecordScope.Office);
            var foreign = Assert.Throws<
                RecordAccessDeniedException>(() =>
                RecordAccessGate.RequireForRoute(
                    foreignManager, route, "record", "1",
                    RecordAction.Edit));
            Assert.Equal(
                RecordAccessReason.OtherOffice,
                foreign.Decision.Reason);
        }

        [Fact]
        public async Task RecordGate_ServicesDenyViewerPerModule()
        {
            var previous = CurrentUser.LoggedInUser;
            try
            {
                CurrentUser.LoggedInUser = new User
                {
                    Id = 99, Username = "مشاهد تجريبي",
                    Role = UserRole.Viewer, PasswordHash = "x"
                };
                var options = new DbContextOptionsBuilder<
                        AppDbContext>()
                    .UseInMemoryDatabase(Guid.NewGuid().ToString())
                    .Options;
                using var context = new AppDbContext(options);

                // مواقع/مهام: إنشاء مهمة ومشروع بلا Create
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new TodoService(context).AddTaskAsync(
                        Task(0, Today)));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new SiteProjectService(context)
                        .CreateProjectAsync(
                            new Models.SiteManagement.SiteProject()));
                await Assert.ThrowsAsync<
                    RecordAccessDeniedException>(() =>
                    new SiteProjectService(context)
                        .GetProjectByIdAsync(1));

                // نواة: حذف إشعار بلا Delete
                Assert.Throws<RecordAccessDeniedException>(() =>
                    new NotificationService(context)
                        .DeleteNotification(1));

                // تقارير: حفظ/حذف قالب بلا Edit/Delete
                string path = Path.Combine(
                    Path.GetTempPath(),
                    Guid.NewGuid().ToString("N") + ".json");
                var templates = new CustomReportTemplateService(path);
                Assert.Throws<RecordAccessDeniedException>(() =>
                    templates.Save(new CustomReportTemplate
                    {
                        Name = "قالب تجريبي"
                    }));
                Assert.Throws<RecordAccessDeniedException>(() =>
                    templates.Delete("قالب تجريبي"));

                // إعدادات: استعادة عناصر قوالب بلا ManageSettings
                Assert.Throws<RecordAccessDeniedException>(() =>
                    TemplatePlaceholderCatalog.RestoreDefaults(
                        context));

                // إدارة وخطة 4: رفض خدمي قبل الكتابة
                // (صلاحية القسم/الشركاء القائمة تسبق البوابة)
                await Assert.ThrowsAsync<
                    PermissionDeniedException>(() =>
                    new PartnerProfitService(context).AddPartnerAsync(
                        "شريك تجريبي", PartnerKind.Working, 1m,
                        Today, 0m, 0m));
                await Assert.ThrowsAsync<
                    PermissionDeniedException>(() =>
                    new OwnersSectionMoneyService(context)
                        .ReverseReceiptAsync(
                            1, DateOnly.FromDateTime(Today),
                            "سبب تجريبي"));
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
            }
        }

        [Fact]
        public void RecordGate_WiredIntoEveryModuleService()
        {
            // دليل ربط فعلي: كل مديول له خدمة تستدعي
            // البوابة قبل قراءة/كتابة سجلها
            var wiring = new[]
            {
                ("shell", Source("Services", "NotificationService.cs")),
                ("clients", Source("Services", "Plan4", "Crm",
                    "Client360Adapter.cs")),
                ("sites", Source("Services", "SiteManagement",
                    "SiteProjectService.cs")),
                ("accounts", Source("Services",
                    "ClientDirectPurchaseService.cs")),
                ("reports", Source("Services",
                    "CashFlowForecastService.cs")),
                ("admin", Source("Services", "PartnerProfitService.cs")),
                ("settings", Source("Services",
                    "TemplatePlaceholderCatalog.cs")),
                ("plan4", Source("Services", "Plan4", "OwnersUnion",
                    "OwnersSectionMoneyService.cs"))
            };
            foreach (var (module, code) in wiring)
                Assert.True(
                    code.Contains("RecordAccessGate."),
                    "مديول بلا ربط بوابة سجل: " + module);
        }
    }
}
