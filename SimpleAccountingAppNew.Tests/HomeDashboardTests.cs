using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات جسم الرئيسية الجديد (W2 Shell): تعريفات المؤشرات
    /// الأربعة من مصادرها القائمة، انتباه اليوم، الشارة، التثبيت،
    /// الصلاحيات، والربط العميق للبحث — بيانات اصطناعية فقط.
    /// </summary>
    public class HomeDashboardTests
    {
        private static readonly DateTime Today = new(2026, 12, 26);

        private static MorningBoardSnapshot Board(
            IReadOnlyList<SmartAlert>? alerts = null) => new()
        {
            Date = Today,
            Treasury = new TreasuryBalanceBreakdown
            {
                Cash = 10000m, Bank = 200000m, Wallet = 5000m, Custody = 3000m
            },
            ClientReceivablesTotal = 186400m,
            ClientReceivablesCount = 12,
            StalledLicensesCount = 2,
            Alerts = alerts ?? Array.Empty<SmartAlert>()
        };

        private static CashFlowPlanItem Due(
            decimal amount, DateTime? date,
            CashFlowDirection direction = CashFlowDirection.Outflow,
            CashFlowCertainty certainty = CashFlowCertainty.Confirmed,
            bool suggested = false, bool excluded = false,
            int? recurrenceMonths = null) => new()
        {
            Title = "دفعة",
            Amount = amount,
            ExpectedDate = date,
            Direction = direction,
            Certainty = certainty,
            IsSuggestedDate = suggested,
            IsExcluded = excluded,
            RecurrenceMonths = recurrenceMonths
        };

        private static SmartAlert Alert(
            string title, NotificationTarget? target,
            NotificationPriority priority = NotificationPriority.High,
            SmartAlertKind kind = SmartAlertKind.Receivable) => new(
            kind, priority, title, "تفصيل", 1000m, Today, "آخر حركة")
        { Target = target };

        // ===== المؤشرات الأربعة =====

        [Fact]
        public void Kpis_AreExactlyFourInImageOrder()
        {
            var snap = HomeDashboardBuilder.Build(
                Board(), Array.Empty<CashFlowPlanItem>(), 8, 0,
                UserRole.Manager, Today);
            Assert.Equal(
                new[] { "الخزينة والبنوك", "مستحقات العملاء",
                        "دفعات مستحقة هذا الأسبوع", "تراخيص قيد التنفيذ" },
                snap.Kpis.Select(k => k.Title).ToArray());
        }

        [Fact]
        public void TreasuryKpi_IsCashBankWallet_CustodyOutsideAndStated()
        {
            var snap = HomeDashboardBuilder.Build(
                Board(), Array.Empty<CashFlowPlanItem>(), 0, 0,
                UserRole.Manager, Today);
            var kpi = snap.Kpis[0];
            Assert.Equal("215,000 ج.م", kpi.ValueText);
            Assert.Contains("عهد لدى الأفراد 3,000", kpi.SupportText);
            Assert.Equal(HomeRouteKeys.Treasury, kpi.RouteKey);
        }

        [Fact]
        public void ReceivablesKpi_UsesMorningBoardDefinitionAndCount()
        {
            var snap = HomeDashboardBuilder.Build(
                Board(), Array.Empty<CashFlowPlanItem>(), 0, 0,
                UserRole.Manager, Today);
            Assert.Equal("186,400 ج.م", snap.Kpis[1].ValueText);
            Assert.Equal("على 12 عميل", snap.Kpis[1].SupportText);
            Assert.DoesNotContain("رصيد سالب", snap.Kpis[1].SupportText);
        }

        [Fact]
        public void DuePayments_OnlyConfirmedDatedOutflowWithinWeek()
        {
            var items = new[]
            {
                Due(10000m, Today),                                   // اليوم
                Due(20000m, Today.AddDays(6),
                    certainty: CashFlowCertainty.Expected),           // آخر الأسبوع
                Due(99999m, Today.AddDays(7)),                        // خارج الأسبوع
                Due(88888m, Today.AddDays(1), suggested: true),       // مقترح غير مؤكد
                Due(77777m, Today.AddDays(1), excluded: true),        // مستبعد
                Due(66666m, Today.AddDays(1),
                    certainty: CashFlowCertainty.Possible),           // محتمل
                Due(55555m, Today.AddDays(1),
                    direction: CashFlowDirection.Inflow),             // وارد لا دفعة
                Due(44444m, null),                                    // غير مؤرخ
                Due(5000m, Today.AddDays(-3)),                        // متأخرة مؤرخة
            };
            var (total, count, overdue) =
                HomeDashboardBuilder.DuePayments(items, Today);
            Assert.Equal(30000m, total);
            Assert.Equal(2, count);
            Assert.Equal(1, overdue);

            var snap = HomeDashboardBuilder.Build(
                Board(), items, 0, 0, UserRole.Manager, Today);
            Assert.Equal("30,000 ج.م", snap.Kpis[2].ValueText);
            Assert.Contains("2 دفعة صادرة مؤكدة التاريخ خلال 7 أيام", snap.Kpis[2].SupportText);
            Assert.Contains("1 متأخرة", snap.Kpis[2].SupportText);
        }

        [Fact]
        public void DuePayments_RecurringMonthlyExpandsIntoWeek()
        {
            var items = new[]
            {
                Due(7000m, Today.AddMonths(-1), recurrenceMonths: 1)
            };
            var (total, count, overdue) =
                HomeDashboardBuilder.DuePayments(items, Today);
            Assert.Equal(7000m, total);
            Assert.Equal(1, count);
            Assert.Equal(0, overdue);
        }

        [Fact]
        public void LicensesKpi_CountAndStalledSupport()
        {
            var snap = HomeDashboardBuilder.Build(
                Board(), Array.Empty<CashFlowPlanItem>(), 8, 0,
                UserRole.Manager, Today);
            Assert.Equal("8 تراخيص", snap.Kpis[3].ValueText);
            Assert.Contains("2 متوقفة", snap.Kpis[3].SupportText);
        }

        [Fact]
        public void EmptyState_AllZeroTruthfulSupports()
        {
            var board = new MorningBoardSnapshot { Date = Today };
            var snap = HomeDashboardBuilder.Build(
                board, Array.Empty<CashFlowPlanItem>(), 0, 0,
                UserRole.Manager, Today);
            Assert.Equal("0 ج.م", snap.Kpis[0].ValueText);
            Assert.Contains("لا مستحقات", snap.Kpis[1].SupportText);
            Assert.Contains("لا دفعات صادرة مؤكدة التاريخ خلال 7 أيام", snap.Kpis[2].SupportText);
            Assert.Contains("لا طلبات ترخيص", snap.Kpis[3].SupportText);
            Assert.Equal(0, snap.AttentionTotal);
            Assert.Empty(snap.AttentionVisible);
            Assert.Equal(0, snap.NotificationBadgeCount);
        }

        // ===== الصلاحيات =====

        [Fact]
        public void Viewer_SeesReceivablesOnly_TreasuryLockedLikeItsDestination()
        {
            // الخزينة وجهتها ViewFinancialRecords في السجل،
            // والمشاهد بلا هذه الصلاحية: المؤشر مقفول بلا رقم
            // (كان يرى الرقم بصلاحية التقارير ثم يُرفض عند النقر).
            var snap = HomeDashboardBuilder.Build(
                Board(), new[] { Due(1000m, Today) }, 8, 0,
                UserRole.Viewer, Today);
            Assert.Equal(HomeKpiState.Locked, snap.Kpis[0].State);
            Assert.Equal("—", snap.Kpis[0].ValueText);
            Assert.Equal(HomeKpiState.Ready, snap.Kpis[1].State);
            Assert.Equal(HomeKpiState.Locked, snap.Kpis[2].State);
            Assert.Equal(HomeKpiState.Locked, snap.Kpis[3].State);
            Assert.Equal("—", snap.Kpis[2].ValueText);
        }

        [Fact]
        public void Employee_FinancialKpisLocked_NoNumbersLeak()
        {
            var snap = HomeDashboardBuilder.Build(
                Board(), new[] { Due(1000m, Today) }, 8, 0,
                UserRole.Employee, Today);
            Assert.All(snap.Kpis, k =>
            {
                Assert.Equal(HomeKpiState.Locked, k.State);
                Assert.Equal("—", k.ValueText);
            });
        }

        [Fact]
        public void NoRole_AllLocked()
        {
            var snap = HomeDashboardBuilder.Build(
                Board(), Array.Empty<CashFlowPlanItem>(), 8, 0, null, Today);
            Assert.All(snap.Kpis,
                k => Assert.Equal(HomeKpiState.Locked, k.State));
        }

        // ===== انتباه اليوم والشارة =====

        [Fact]
        public void Attention_MaxThreeVisible_RealTotal_BadgeEqualsActionable()
        {
            var alerts = Enumerable.Range(1, 5).Select(i => Alert(
                $"مستحق {i}",
                new NotificationTarget(NotificationTargetKind.Client, i, "فتح العميل")))
                .ToList();
            var snap = HomeDashboardBuilder.Build(
                Board(alerts), Array.Empty<CashFlowPlanItem>(), 0,
                unreadStoredNotifications: 2, UserRole.Manager, Today);
            Assert.Equal(3, snap.AttentionVisible.Count);
            Assert.Equal(5, snap.AttentionTotal);
            // الشارة = تنبيهات حية قابلة للتنفيذ + مخزّن غير مقروء ظاهر
            Assert.Equal(7, snap.NotificationBadgeCount);
            Assert.All(snap.AttentionVisible, item =>
            {
                Assert.Equal(HomeRouteKeys.ClientAccounts, item.Route.RouteKey);
                Assert.NotNull(item.Route.Parameter(HomeRouteKeys.ParamClientId));
                Assert.False(string.IsNullOrWhiteSpace(item.ActionLabel));
            });
        }

        [Fact]
        public void Attention_DedupesAndDropsTargetlessAndUnauthorized()
        {
            var target = new NotificationTarget(
                NotificationTargetKind.Client, 7, "فتح العميل");
            var alerts = new[]
            {
                Alert("مستحق على العميل س", target),
                Alert("مستحق على العميل س", target),          // مكرر
                Alert("تنبيه بلا وجهة", null),                  // بلا زر صادق
            };
            var manager = HomeDashboardBuilder.BuildAttention(alerts, UserRole.Manager);
            Assert.Single(manager);
            // الموظف لا يملك ViewFinancialRecords: لا بند ولا شارة منه
            var employee = HomeDashboardBuilder.BuildAttention(alerts, UserRole.Employee);
            Assert.Empty(employee);
        }

        [Fact]
        public void AttentionRoute_LicenseWorkflowCarriesDeepLink()
        {
            var route = HomeDashboardBuilder.RouteFor(new NotificationTarget(
                NotificationTargetKind.LicenseWorkflow, 42, "فتح المعاملة"));
            Assert.Equal(HomeRouteKeys.LicensesWorkflow, route.RouteKey);
            Assert.Equal("42", route.Parameter(HomeRouteKeys.ParamWorkflowId));
        }

        // ===== التثبيت والإضافة السريعة =====

        [Fact]
        public void Pinned_DefaultsAreImageFourInOrder()
        {
            var pinned = HomeActionCatalog.ResolvePinned(null, UserRole.Manager);
            Assert.Equal(
                new[] { "إضافة عميل", "تسجيل دفعة", "فاتورة شراء", "متابعة موقع" },
                pinned.Select(a => a.Title).ToArray());
        }

        [Fact]
        public void Pinned_SavedChoiceNormalizedCappedAndPermissionFiltered()
        {
            var pinned = HomeActionCatalog.ResolvePinned(
                new[] { "treasury", "treasury", "unknown-key", "todo",
                        "reports", "contracts", "licenses" },
                UserRole.Manager);
            Assert.Equal(4, pinned.Count);
            Assert.Equal("treasury", pinned[0].Key);

            // المشاهد لا Create عنده: الافتراضي كله محجوب عنه
            Assert.Empty(HomeActionCatalog.ResolvePinned(null, UserRole.Viewer));
            // اختيار تالف يرجع لافتراضي الصورة
            Assert.Equal(4, HomeActionCatalog.ResolvePinned(
                new[] { "nope" }, UserRole.Manager).Count);
        }

        [Fact]
        public void PinnedStore_PerUserRoundTripAndCorruptFileFallback()
        {
            string dir = Path.Combine(Path.GetTempPath(),
                "triplea-home-tests-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "pinned.json");
            try
            {
                var store = new HomePinnedActionsStore(file);
                Assert.Null(store.LoadKeys("manager1"));
                store.SaveKeys("manager1", new[] { "todo", "treasury" });
                store.SaveKeys("accountant1", new[] { "reports" });
                Assert.Equal(new[] { "todo", "treasury" },
                    store.LoadKeys("manager1")!.ToArray());
                Assert.Equal(new[] { "reports" },
                    store.LoadKeys("accountant1")!.ToArray());
                // حفظ إلغاء الكل: قائمة خالية محفوظة لا null
                store.SaveKeys("manager1", Array.Empty<string>());
                Assert.NotNull(store.LoadKeys("manager1"));
                Assert.Empty(store.LoadKeys("manager1")!);
                File.WriteAllText(file, "{corrupt");
                Assert.Null(store.LoadKeys("manager1"));
            }
            finally
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void QuickAdd_CreateOnlyPermissionAwareSingleClientDoor()
        {
            var manager = HomeActionCatalog.QuickAddFor(UserRole.Manager);
            Assert.Contains(manager, a => a.Key == "add-client");
            Assert.Equal(1, manager.Count(
                a => a.RouteKey == HomeRouteKeys.Clients));
            Assert.Empty(HomeActionCatalog.QuickAddFor(UserRole.Viewer));
            Assert.All(manager, a => Assert.NotNull(a.IntentParameter));
        }

        [Fact]
        public void RouteKeys_AreCanonicalW1RegistryKeysAndParams()
        {
            Assert.Equal("client-balances", HomeRouteKeys.ClientsSummary);
            Assert.Equal("cashflow-forecast", HomeRouteKeys.CashFlow);
            Assert.Equal("workflow", HomeRouteKeys.LicensesWorkflow);
            Assert.Equal("reports-center", HomeRouteKeys.Reports);
            Assert.Equal("workflowId", HomeRouteKeys.ParamWorkflowId);
            Assert.Equal("intent", HomeRouteKeys.ParamIntent);
            var addClient = HomeActionCatalog.Find("add-client")!.ToRouteRequest();
            Assert.Equal("add", addClient.Parameter(HomeRouteKeys.ParamIntent));
            var payment = HomeActionCatalog.Find("record-payment")!.ToRouteRequest();
            Assert.Equal("add-payment",
                payment.Parameter(HomeRouteKeys.ParamIntent));
        }

        [Fact]
        public void Pinned_SavedEmptyChoiceRespected_NotSilentDefault()
        {
            // إلغاء الكل عمدًا وحفظه: حالة فراغ محترمة
            Assert.Empty(HomeActionCatalog.ResolvePinned(
                Array.Empty<string>(), UserRole.Manager));
            // لا اختيار (جديد/تالف): افتراضي الصورة
            Assert.Equal(4, HomeActionCatalog.ResolvePinned(
                null, UserRole.Manager).Count);
        }


        // ===== جدول مشروعات وتراخيص قيد التنفيذ =====

        private static HomeWorkInput Work(
            HomeWorkKind kind, int id, int daysAgo,
            decimal? progress = 40m, string? title = null) => new(
            kind, id, title ?? $"عمل {id}", $"عميل {id}",
            "مرحلة جارية", progress, Today.AddDays(-daysAgo));

        [Fact]
        public void WorkTable_ZeroRows_HonestArabicEmpty_NoViewAll()
        {
            var table = HomeDashboardBuilder.BuildWorkTable(
                Array.Empty<HomeWorkInput>(), UserRole.Manager);
            Assert.Empty(table.Rows);
            Assert.Equal(0, table.Total);
            Assert.Contains("لا مشروعات أو تراخيص قيد التنفيذ",
                table.EmptyText);
            Assert.Empty(table.ViewAll);
        }

        [Fact]
        public void WorkTable_OneRow_ProgressAndDeepRoute()
        {
            var table = HomeDashboardBuilder.BuildWorkTable(
                new[] { Work(HomeWorkKind.SiteProject, 9, 0, 45m) },
                UserRole.Manager);
            var row = Assert.Single(table.Rows);
            Assert.Equal(1, table.Total);
            Assert.Null(table.EmptyText);
            Assert.Equal("45٪", row.ProgressText);
            // نقر الصف: مسار المواقع بمعرف المشروع نفسه
            Assert.Equal(HomeRouteKeys.Sites, row.Route.RouteKey);
            Assert.Equal("9", row.Route.Parameter(
                HomeRouteKeys.ParamProjectId));
            var viewAll = Assert.Single(table.ViewAll);
            Assert.Equal("عرض الكل ‹", viewAll.Label);
            Assert.Equal(HomeRouteKeys.Sites, viewAll.Route.RouteKey);
        }

        [Fact]
        public void WorkTable_FourRows_AllVisible()
        {
            var inputs = Enumerable.Range(1, 4)
                .Select(i => Work(HomeWorkKind.LicenseWorkflow, i, i))
                .ToArray();
            var table = HomeDashboardBuilder.BuildWorkTable(
                inputs, UserRole.Manager);
            Assert.Equal(4, table.Rows.Count);
            Assert.Equal(4, table.Total);
            Assert.All(table.Rows, r =>
            {
                Assert.Equal(HomeRouteKeys.LicensesWorkflow,
                    r.Route.RouteKey);
                Assert.Equal(r.Id.ToString(), r.Route.Parameter(
                    HomeRouteKeys.ParamWorkflowId));
            });
        }

        [Fact]
        public void WorkTable_MoreThanFour_CappedAtFour_TotalReal_ViewAllBothKinds()
        {
            var inputs = new[]
            {
                Work(HomeWorkKind.SiteProject, 1, 0),
                Work(HomeWorkKind.LicenseWorkflow, 2, 1),
                Work(HomeWorkKind.SiteProject, 3, 2),
                Work(HomeWorkKind.LicenseWorkflow, 4, 3),
                Work(HomeWorkKind.SiteProject, 5, 4),
                Work(HomeWorkKind.LicenseWorkflow, 6, 5),
            };
            var table = HomeDashboardBuilder.BuildWorkTable(
                inputs, UserRole.Manager);
            Assert.Equal(4, table.Rows.Count);
            Assert.Equal(6, table.Total);
            Assert.Equal(new[] { 1, 2, 3, 4 },
                table.Rows.Select(r => r.Id).ToArray());
            // نوعان ظاهران = رابطان موسومان لا وجهة مجمعة مخترعة
            Assert.Equal(2, table.ViewAll.Count);
            Assert.Contains(table.ViewAll,
                v => v.Label == "كل المشروعات ‹"
                     && v.Route.RouteKey == HomeRouteKeys.Sites);
            Assert.Contains(table.ViewAll,
                v => v.Label == "كل التراخيص ‹"
                     && v.Route.RouteKey
                        == HomeRouteKeys.LicensesWorkflow);
        }

        [Fact]
        public void WorkTable_OrderNewestActivityFirst_TiesByKindThenId()
        {
            var inputs = new[]
            {
                Work(HomeWorkKind.LicenseWorkflow, 7, 2),
                Work(HomeWorkKind.SiteProject, 8, 2),
                Work(HomeWorkKind.LicenseWorkflow, 3, 2),
                Work(HomeWorkKind.SiteProject, 9, 0),
                Work(HomeWorkKind.SiteProject, 1, 5),
            };
            var table = HomeDashboardBuilder.BuildWorkTable(
                inputs, UserRole.Manager);
            // الأحدث أولًا؛ تعادل اليوم نفسه: مشروع قبل ترخيص
            // (ترتيب النوع) ثم المعرف تصاعديًا
            Assert.Equal(new[] { 9, 8, 3, 7 },
                table.Rows.Select(r => r.Id).ToArray());
            Assert.Equal(5, table.Total);
        }

        [Fact]
        public void WorkTable_DedupesSameKindAndId_KeepsNewest()
        {
            var inputs = new[]
            {
                Work(HomeWorkKind.SiteProject, 4, 3, 10m, "قديم"),
                Work(HomeWorkKind.SiteProject, 4, 0, 60m, "محدث"),
                // نفس المعرف بنوع آخر صف مختلف مشروع
                Work(HomeWorkKind.LicenseWorkflow, 4, 1, 20m, "ترخيص"),
            };
            var table = HomeDashboardBuilder.BuildWorkTable(
                inputs, UserRole.Manager);
            Assert.Equal(2, table.Total);
            Assert.Equal(2, table.Rows.Count);
            var site = table.Rows.Single(
                r => r.Kind == HomeWorkKind.SiteProject);
            Assert.Equal("محدث", site.Title);
            Assert.Equal("60٪", site.ProgressText);
        }

        [Fact]
        public void WorkTable_EmployeeSeesSitesOnly_NoLicenseLeak()
        {
            var inputs = new[]
            {
                Work(HomeWorkKind.SiteProject, 1, 0, 30m, "مشروع ظاهر"),
                Work(HomeWorkKind.LicenseWorkflow, 2, 0, 80m, "ترخيص محجوب"),
            };
            var table = HomeDashboardBuilder.BuildWorkTable(
                inputs, UserRole.Employee);
            var row = Assert.Single(table.Rows);
            Assert.Equal(HomeWorkKind.SiteProject, row.Kind);
            Assert.Equal(1, table.Total);
            Assert.DoesNotContain(table.Rows,
                r => r.Title.Contains("محجوب"));
            var viewAll = Assert.Single(table.ViewAll);
            Assert.Equal(HomeRouteKeys.Sites, viewAll.Route.RouteKey);
        }

        [Fact]
        public void WorkTable_ViewerAndNoRole_LockedEmpty_NoNames()
        {
            var inputs = new[]
            {
                Work(HomeWorkKind.SiteProject, 1, 0),
                Work(HomeWorkKind.LicenseWorkflow, 2, 0),
            };
            foreach (var role in new UserRole?[] { UserRole.Viewer, null })
            {
                var table = HomeDashboardBuilder.BuildWorkTable(
                    inputs, role);
                Assert.Empty(table.Rows);
                Assert.Equal(0, table.Total);
                Assert.Contains("لا صلاحية", table.EmptyText);
                Assert.Empty(table.ViewAll);
            }
        }

        [Fact]
        public void WorkTable_NoProgressBasis_ShowsDash_ClampsOutOfRange()
        {
            var inputs = new[]
            {
                Work(HomeWorkKind.SiteProject, 1, 0, null),
                Work(HomeWorkKind.LicenseWorkflow, 2, 1, 140m),
            };
            var table = HomeDashboardBuilder.BuildWorkTable(
                inputs, UserRole.Manager);
            Assert.Equal("—", table.Rows[0].ProgressText);
            Assert.Null(table.Rows[0].ProgressPercentage);
            Assert.Equal("100٪", table.Rows[1].ProgressText);
        }

        [Fact]
        public void Snapshot_WorkTableFlowsThroughBuild()
        {
            var snap = HomeDashboardBuilder.Build(
                Board(), Array.Empty<CashFlowPlanItem>(), 1, 0,
                UserRole.Employee, Today,
                new[]
                {
                    Work(HomeWorkKind.SiteProject, 5, 0),
                    Work(HomeWorkKind.LicenseWorkflow, 6, 0),
                });
            Assert.Single(snap.WorkTable.Rows);
            Assert.Equal(HomeWorkKind.SiteProject,
                snap.WorkTable.Rows[0].Kind);
        }

        // ===== بحث شامل: ربط عميق =====

        [Fact]
        public void SearchHit_RouteRequestCarriesKindAndId()
        {
            var client = new GlobalSearchHit
            {
                Kind = GlobalSearchKind.Client, Id = 58, OpensExactItem = true
            };
            var route = client.ToRouteRequest();
            Assert.Equal(HomeRouteKeys.ClientAccounts, route.RouteKey);
            Assert.Equal("58", route.Parameter(HomeRouteKeys.ParamClientId));

            var license = new GlobalSearchHit
            {
                Kind = GlobalSearchKind.LicenseRequest, Id = 13,
                OpensExactItem = true
            };
            Assert.Equal("13", license.ToRouteRequest()
                .Parameter(HomeRouteKeys.ParamWorkflowId));

            var legacyContract = new GlobalSearchHit
            {
                Kind = GlobalSearchKind.Contract, Id = 12,
                ContractSource = GlobalSearchContractSource.Legacy,
                OpensExactItem = false
            };
            var legacyRoute = legacyContract.ToRouteRequest();
            Assert.Equal(HomeRouteKeys.Contracts, legacyRoute.RouteKey);
            Assert.Null(legacyRoute.Parameter(HomeRouteKeys.ParamContractId));
        }

        // ===== مطابقة صلاحية المؤشر/المثبت لوجهته في السجل =====

        [Fact]
        public void KpiReady_MatchesRegistryDestinationAccess_ForEveryRole()
        {
            var roles = Enum.GetValues<UserRole>()
                .Select(r => (UserRole?)r).Append(null);
            foreach (var role in roles)
            {
                var snap = HomeDashboardBuilder.Build(
                    Board(), new[] { Due(1000m, Today) }, 8, 0,
                    role, Today);
                foreach (var kpi in snap.Kpis)
                    Assert.Equal(
                        ShellRouteRegistry.CanAccess(role, kpi.RouteKey),
                        kpi.State == HomeKpiState.Ready);
            }
        }

        [Fact]
        public void PinnedVisible_MatchesCatalogAndDestination_ForEveryRole()
        {
            var roles = Enum.GetValues<UserRole>()
                .Select(r => (UserRole?)r).Append(null);
            foreach (var role in roles)
            {
                var visible = HomeRouteAccess.FilterPinned(
                    HomeActionCatalog.All, role);
                // لا ظاهر بلا صلاحية إجراء ووجهة معًا، ولا محجوب
                // يملك الشرطين (الفلترة دقيقة لا تقريبية).
                foreach (var action in HomeActionCatalog.All)
                    Assert.Equal(
                        PermissionService.Can(role, action.Permission)
                        && ShellRouteRegistry.CanAccess(
                            role, action.RouteKey),
                        visible.Contains(action));
            }
            // الموظف: افتراضي الصورة لا يبقى منه إلا متابعة موقع
            // (وجهتها Create)؛ الباقي وجهاته سجلات مالية محجوبة.
            var employee = HomeRouteAccess.FilterPinned(
                HomeActionCatalog.ResolvePinned(null, UserRole.Employee),
                UserRole.Employee);
            Assert.Equal(new[] { "site-followup" },
                employee.Select(a => a.Key).ToArray());
            // المشاهد: مهام وإشعارات وتقارير فقط من الكتالوج كله.
            var viewer = HomeRouteAccess.FilterPinned(
                HomeActionCatalog.All, UserRole.Viewer);
            Assert.Equal(new[] { "todo", "notifications", "reports" },
                viewer.Select(a => a.Key).ToArray());
        }

        // ===== ميزانية ارتفاع 1429×804 =====

        [Fact]
        public void LayoutBudget_FullStateFitsAvailableContentHeight()
        {
            Assert.Equal(661, HomeLayoutBudget.AvailableContentHeight);
            Assert.Equal(647, HomeLayoutBudget.FullStateTotal);
            Assert.True(HomeLayoutBudget.FullStateTotal
                        <= HomeLayoutBudget.AvailableContentHeight);
        }

        [Fact]
        public void LayoutMeasure_FullStateFitsWithoutScroll_At1429x804()
        {
            // قياس WPF فعلي للحالة الممتلئة (3 انتباه + 4 مثبتة
            // + جدول 4 صفوف) بعرض محتوى Shell عند نافذة 1429:
            // 1429 − شريط جانبي 248 − حدود نافذة 16 = 1165.
            Exception? failure = null;
            double desiredHeight = double.NaN;
            var thread = new Thread(() =>
            {
                try
                {
                    var alerts = Enumerable.Range(1, 5).Select(i => Alert(
                        $"بند انتباه طويل يحتاج متابعة اليوم {i}",
                        new NotificationTarget(
                            NotificationTargetKind.Client, i, "فتح العميل")))
                        .ToList();
                    var snap = HomeDashboardBuilder.Build(
                        Board(alerts), new[] { Due(32500m, Today) }, 8, 0,
                        UserRole.Manager, Today,
                        new[]
                        {
                            Work(HomeWorkKind.SiteProject, 1, 0),
                            Work(HomeWorkKind.LicenseWorkflow, 2, 1),
                            Work(HomeWorkKind.SiteProject, 3, 2),
                            Work(HomeWorkKind.LicenseWorkflow, 4, 3),
                        });
                    var control = new HomeContentControl();
                    ((TextBlock)control.FindName("GreetingText")).Text =
                        "مرحباً بعودتك، مستخدم (المدير)";
                    ((TextBlock)control.FindName("DateText")).Text =
                        "السبت، 26 ديسمبر 2026";
                    ((TextBlock)control.FindName("LoadingText")).Visibility =
                        Visibility.Collapsed;
                    var applySnapshot = typeof(HomeContentControl).GetMethod(
                        "ApplySnapshot",
                        BindingFlags.NonPublic | BindingFlags.Instance)!;
                    applySnapshot.Invoke(control, new object[] { snap });
                    var applyPinned = typeof(HomeContentControl).GetMethod(
                        "ApplyPinned",
                        BindingFlags.NonPublic | BindingFlags.Instance)!;
                    applyPinned.Invoke(control, new object[]
                    {
                        HomeRouteAccess.FilterPinned(
                            HomeActionCatalog.ResolvePinned(
                                null, UserRole.Manager),
                            UserRole.Manager)
                    });
                    control.Measure(new Size(1165, double.PositiveInfinity));
                    desiredHeight = control.DesiredSize.Height;
                }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null)
                throw new InvalidOperationException(
                    "فشل قياس تخطيط الرئيسية", failure);
            Assert.True(
                desiredHeight <= HomeLayoutBudget.AvailableContentHeight,
                $"ارتفاع الحالة الممتلئة {desiredHeight} يتجاوز المتاح "
                + $"{HomeLayoutBudget.AvailableContentHeight}");
        }

    }
}
