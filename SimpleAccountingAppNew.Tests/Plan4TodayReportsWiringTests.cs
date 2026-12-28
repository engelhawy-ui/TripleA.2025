using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;
using SimpleAccountingAppNew.Services.Plan4.Activities;
using SimpleAccountingAppNew.Services.Plan4.Foundations;
using SimpleAccountingAppNew.Services.Plan4.Reports;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مهام 37/38 (الربط الفعلي): بطاقات الرئيسية من
    /// محرك المقاييس الموحد بنفس النصوص المعتمدة، مركز
    /// التقارير يعرض/يطبع اللقطة نفسها بتعريفاتها، بوابات
    /// الصلاحية لا تتسرب عبر أي سطح، وأنشطة اليوم تصل لقطة
    /// الرئيسية. بيانات مصطنعة فقط.
    /// </summary>
    public class Plan4TodayReportsWiringTests
    {
        private static readonly DateTime Today = new(2026, 12, 28);

        private static FoundationContext Foundation() => new(
            new CompanyContext("company-1", "مكتب تجريبي"));

        private static MorningBoardSnapshot Board() => new()
        {
            Date = Today,
            Treasury = new TreasuryBalanceBreakdown
            {
                Cash = 1000m, Bank = 2000m, Wallet = 500m, Custody = 500m
            },
            ClientReceivablesTotal = 7000m,
            ClientReceivablesCount = 3,
            SupplierDueTotal = 4000m,
            SupplierDueCount = 2,
            OpenCustodyCount = 1,
            StalledLicensesCount = 2,
            ExpiringContractsCount = 4,
            ExpiredContractsCount = 1,
            ExpiringDocumentsCount = 5,
            ExpiredDocumentsCount = 2
        };

        private static List<CashFlowPlanItem> DueItems() => new()
        {
            new CashFlowPlanItem
            {
                Title = "دفعة تجريبية",
                Direction = CashFlowDirection.Outflow,
                Amount = 1500m,
                ExpectedDate = Today.AddDays(2),
                Certainty = CashFlowCertainty.Confirmed
            },
            new CashFlowPlanItem
            {
                Title = "متأخرة تجريبية",
                Direction = CashFlowDirection.Outflow,
                Amount = 900m,
                ExpectedDate = Today.AddDays(-3),
                Certainty = CashFlowCertainty.Confirmed
            }
        };

        private static HomeDashboardSnapshot Home(UserRole? role) =>
            HomeDashboardBuilder.Build(Board(), DueItems(),
                licensesInProgress: 1, unreadStoredNotifications: 0,
                role, Today, foundation: Foundation());

        [Fact]
        public void Registry_TwelveDocumentedMetrics()
        {
            var registry = HomeMetricWiring.CreateRegistry();
            Assert.Equal(12, registry.All.Count);
            Assert.All(registry.All, d =>
            {
                Assert.False(string.IsNullOrWhiteSpace(d.Formula));
                Assert.False(string.IsNullOrWhiteSpace(d.Source));
            });
            Assert.Equal(4, HomeMetricWiring.HomeCardMetricKeys.Count);
        }

        [Fact]
        public void HomeCards_FromEngine_SameApprovedTexts()
        {
            var home = Home(UserRole.Manager);
            Assert.NotNull(home.Metrics);
            Assert.Equal(
                new[] { "treasury", "receivables", "due-payments", "licenses" },
                home.Kpis.Select(k => k.Key).ToArray());
            Assert.Equal(
                new[] { "الخزينة والبنوك", "مستحقات العملاء",
                        "دفعات مستحقة هذا الأسبوع", "تراخيص قيد التنفيذ" },
                home.Kpis.Select(k => k.Title).ToArray());
            Assert.Equal("3,500 ج.م", home.Kpis[0].ValueText);
            Assert.Contains("عهد لدى الأفراد 500 ج.م خارج الرقم",
                home.Kpis[0].SupportText);
            Assert.Equal("7,000 ج.م", home.Kpis[1].ValueText);
            Assert.Equal("على 3 عميل", home.Kpis[1].SupportText);
            // المتأخرة خارج الرقم ومذكورة منفصلة كما قبل الربط.
            Assert.Equal("1,500 ج.م", home.Kpis[2].ValueText);
            Assert.Contains("و1 متأخرة مؤرخة", home.Kpis[2].SupportText);
            Assert.Equal("ترخيص واحد", home.Kpis[3].ValueText);
            Assert.Contains("منها 2 متوقفة", home.Kpis[3].SupportText);
            // البطاقة واللقطة رقم واحد لا رقمان.
            Assert.Equal(3500m, home.Metrics!
                .Get(MorningMetricCatalog.TreasuryAvailable).Value);
            Assert.Equal(1500m, home.Metrics
                .Get(HomeMetricWiring.DuePaymentsWeek).Value);
        }

        [Fact]
        public void ReportsSurface_SameSnapshotSameNumbersAndDefinitions()
        {
            var home = Home(UserRole.Manager);
            var registry = HomeMetricWiring.CreateRegistry();
            var document = MetricSurfaces.ToReportDocument(
                home.Metrics!, registry, Foundation(),
                "مؤشرات اليوم", "مؤشرات_اليوم", Today);
            Assert.Empty(document.Validate());
            var summary = Assert.IsType<SummarySection>(
                document.Sections[0]);
            Assert.Equal(12, summary.Metrics.Count);
            // أول مقياس بترتيب السجل: رصيد الخزينة الرسمي الشامل.
            Assert.Equal(4000m, summary.Metrics[0].Value.Number);
            var definitions = Assert.IsType<TableSection>(
                document.Sections[1]);
            Assert.Equal(12, definitions.Rows.Count);
        }

        [Fact]
        public void Employee_AllFinancialMetricsLocked_NoLeak()
        {
            var home = Home(UserRole.Employee);
            Assert.All(home.Kpis, k =>
            {
                Assert.Equal(HomeKpiState.Locked, k.State);
                Assert.Equal("—", k.ValueText);
            });
            // لا قيمة مالية في اللقطة نفسها، فلا سطح يسرّبها.
            Assert.All(home.Metrics!.Values, v =>
            {
                Assert.Equal(MetricState.Locked, v.State);
                Assert.Null(v.Value);
            });
        }

        [Fact]
        public void Viewer_ReceivablesOnly_LikeBeforeWiring()
        {
            var home = Home(UserRole.Viewer);
            Assert.Equal(HomeKpiState.Locked, home.Kpis[0].State);
            Assert.Equal("7,000 ج.م", home.Kpis[1].ValueText);
            Assert.Equal(HomeKpiState.Locked, home.Kpis[2].State);
            Assert.Equal(HomeKpiState.Locked, home.Kpis[3].State);
            Assert.Equal(MetricState.Locked, home.Metrics!
                .Get(MorningMetricCatalog.SuppliersDue).State);
        }

        [Fact]
        public void MissingCashFlowItems_DueMetricLockedNotZero()
        {
            var snapshot = HomeMetricWiring.Evaluate(Board(), null, 0,
                UserRole.Manager, Today, Foundation());
            var due = snapshot.Get(HomeMetricWiring.DuePaymentsWeek);
            Assert.Equal(MetricState.Locked, due.State);
            Assert.Null(due.Value);
        }

        [Fact]
        public void ActivitiesToday_ReachHomeSnapshot()
        {
            var at = new DateTime(2026, 12, 28, 8, 0, 0,
                DateTimeKind.Utc);
            var activity = new RecordActivityEntry("a1",
                new RecordRef("Client", "C-1"),
                RecordActivityKind.Updated, at, "مستخدم تجريبي",
                "تعديل تجريبي", source: RecordActivitySource.AuditTrail);
            var home = HomeDashboardBuilder.Build(Board(), DueItems(),
                0, 0, UserRole.Manager, Today,
                activitiesToday: new[] { activity },
                activitiesTodayTotal: 7, foundation: Foundation());
            Assert.Single(home.ActivitiesToday);
            Assert.Equal(7, home.ActivitiesTodayTotal);
        }

        // ربط الشاشات الفعلي مثبت نصيًا: الرئيسية تعرض أنشطة
        // اليوم، ومركز التقارير يحمّل من مسار الرئيسية نفسه
        // ويطبع من MetricSurfaces — لا حساب موازٍ في أي شاشة.
        [Fact]
        public void Screens_WiredToEngineAndActivities()
        {
            string root = FindRepoRoot();
            string home = File.ReadAllText(Path.Combine(
                root, "HomeContentControl.xaml.cs"));
            Assert.Contains("ActivitiesTodayTotal", home);
            Assert.Contains("TodaySummaryText", home);

            string reports = File.ReadAllText(Path.Combine(
                root, "Views", "ReportsCenterWindow.xaml.cs"));
            Assert.Contains("HomeDashboardService.LoadAsync", reports);
            Assert.Contains("MetricSurfaces.ToReportDocument", reports);
            Assert.Contains("HomeMetricWiring.CreateRegistry", reports);

            string service = File.ReadAllText(Path.Combine(
                root, "Services", "HomeDashboardService.cs"));
            Assert.Contains("HomeMetricWiring.Evaluate", service);
            Assert.Contains("RecordActivityTimeline.Merge", service);
            Assert.DoesNotContain("TreasuryKpi(board", service);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null
                && !File.Exists(Path.Combine(
                    dir.FullName, "HomeContentControl.xaml.cs")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }
    }
}
