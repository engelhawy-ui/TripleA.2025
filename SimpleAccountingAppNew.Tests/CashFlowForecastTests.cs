using System;
using System.IO;
using System.Linq;
using SimpleAccountingAppNew.Models;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// بند 9 تدفق نقدي 30/60/90 بشروط سند 2070: حدود فترات،
    /// سيناريوهان، غير مؤرخ/فائت ظاهر، تكرار، تنبيه جودة
    /// افتتاحي، وصلاحية خدمة (مشاهد لا يرى السيولة).
    /// </summary>
    public class CashFlowForecastTests
    {
        private static readonly DateTime Today =
            new(2026, 12, 23);

        private static CashFlowPlanItem Item(
            decimal amount, int? inDays,
            CashFlowDirection direction = CashFlowDirection.Inflow,
            CashFlowCertainty certainty = CashFlowCertainty.Expected,
            bool excluded = false, int? recurrenceMonths = null,
            bool suggested = false) => new()
            {
                Title = "بند",
                Amount = amount,
                Direction = direction,
                Certainty = certainty,
                IsExcluded = excluded,
                ExcludeReason = excluded ? "نزاع" : null,
                RecurrenceMonths = recurrenceMonths,
                IsSuggestedDate = suggested,
                ExpectedDate = inDays.HasValue
                    ? Today.AddDays(inDays.Value) : null
            };

        [Fact]
        public void Buckets_BoundariesAndCumulative()
        {
            var items = new[]
            {
                Item(100, 0), Item(100, 30), Item(100, 31),
                Item(100, 60), Item(100, 61), Item(100, 90),
                Item(100, 91), // خارج الأفق
                Item(50, 10, CashFlowDirection.Outflow)
            };
            var result = CashFlowForecastLogic.Build(
                items, 1000, 0, Today, confirmedOnly: false);
            Assert.Equal(200, result.Buckets[0].Inflow);
            Assert.Equal(50, result.Buckets[0].Outflow);
            Assert.Equal(1150, result.Buckets[0].ClosingBalance);
            Assert.Equal(200, result.Buckets[1].Inflow);
            Assert.Equal(1350, result.Buckets[1].ClosingBalance);
            Assert.Equal(200, result.Buckets[2].Inflow);
            Assert.Equal(1550, result.Buckets[2].ClosingBalance);
        }

        [Fact]
        public void Scenarios_ConfirmedOnlyVsExpected_PossibleExcludedOut()
        {
            var items = new[]
            {
                Item(100, 5, certainty: CashFlowCertainty.Confirmed),
                Item(200, 5, certainty: CashFlowCertainty.Expected),
                Item(400, 5, certainty: CashFlowCertainty.Possible),
                Item(800, 5, certainty: CashFlowCertainty.Confirmed,
                    excluded: true)
            };
            var confirmed = CashFlowForecastLogic.Build(
                items, 0, 0, Today, confirmedOnly: true);
            Assert.Equal(100, confirmed.Buckets[0].Inflow);
            var expected = CashFlowForecastLogic.Build(
                items, 0, 0, Today, confirmedOnly: false);
            Assert.Equal(300, expected.Buckets[0].Inflow);
        }

        [Fact]
        public void UndatedAndOverdue_SeparateNotSliding()
        {
            var items = new[] { Item(100, null), Item(200, -3) };
            var result = CashFlowForecastLogic.Build(
                items, 500, 0, Today, confirmedOnly: false);
            Assert.Single(result.Undated);
            Assert.Single(result.Overdue);
            Assert.All(result.Buckets,
                b => Assert.Equal(500, b.ClosingBalance));
            Assert.Contains(result.DataQualityWarnings,
                w => w.Contains("غير مؤرخ"));
            Assert.Contains(result.DataQualityWarnings,
                w => w.Contains("فات تاريخه"));
        }

        [Fact]
        public void Recurrence_MonthlyStopsAtHorizon()
        {
            var items = new[]
            {
                Item(1000, 7, CashFlowDirection.Outflow,
                    recurrenceMonths: 1)
            };
            var result = CashFlowForecastLogic.Build(
                items, 10000, 0, Today, confirmedOnly: false);
            // 30 ديسمبر، 30 يناير، 28 فبراير — ثلاثة داخل 90 يومًا
            Assert.Equal(3000,
                result.Buckets.Sum(b => b.Outflow));
        }

        [Fact]
        public void NegativeOpening_DataQualityWarningNotZeroed()
        {
            var result = CashFlowForecastLogic.Build(
                Array.Empty<CashFlowPlanItem>(),
                -76942.99m, 1667.13m, Today, confirmedOnly: false);
            Assert.Equal(-76942.99m, result.OpeningBalance);
            Assert.Equal(1667.13m, result.CustodyBalance);
            Assert.Contains(result.DataQualityWarnings,
                w => w.Contains("جودة بيانات")
                     && w.Contains("لم يُصفَّر"));
        }

        [Fact]
        public void SuggestedDate_DisclosedInWarnings()
        {
            var result = CashFlowForecastLogic.Build(
                new[] { Item(100, 10, suggested: true) },
                0, 0, Today, confirmedOnly: false);
            Assert.Contains(result.DataQualityWarnings,
                w => w.Contains("مقترحة") && w.Contains("غير مثبتة"));
            // المقترح لا يدخل أي فترة حتى يؤكده المستخدم
            Assert.All(result.Buckets, b => Assert.Equal(0, b.Inflow));
            Assert.Single(result.Undated);
        }

        [Fact]
        public void SafetyFloor_GapWarningWithLowestBucket()
        {
            var items = new[]
            {
                Item(900, 40, CashFlowDirection.Outflow)
            };
            var result = CashFlowForecastLogic.Build(
                items, 1000, 0, Today, confirmedOnly: false,
                safetyFloor: 500);
            Assert.Equal(100, result.LowestClosingBalance);
            Assert.Contains(result.DataQualityWarnings,
                w => w.Contains("فجوة"));
        }

        [Fact]
        public void Permission_ViewerCannotSeeLiquidity()
        {
            // المشاهد عنده ViewReports فقط — لا سيولة له
            Assert.False(CashFlowForecastService.CanView(UserRole.Viewer));
            Assert.False(CashFlowForecastService.CanView(UserRole.Employee));
            Assert.True(CashFlowForecastService.CanView(UserRole.Accountant));
            Assert.True(CashFlowForecastService.CanView(UserRole.Manager));
            Assert.True(CashFlowForecastService.CanView(UserRole.Admin));
            Assert.False(CashFlowForecastService.CanView(null));
            Assert.Throws<PermissionDeniedException>(
                () => CashFlowForecastService.RequireView(UserRole.Viewer));
        }

        [Fact]
        public void DeterministicId_SameSourceSameRow()
        {
            string a = CashFlowForecastService.DeterministicId(
                "ClientReceivable", "42");
            string b = CashFlowForecastService.DeterministicId(
                "ClientReceivable", "42");
            Assert.Equal(a, b);
            Assert.NotEqual(a, CashFlowForecastService
                .DeterministicId("SupplierDue", "42"));
            Assert.Equal(36, a.Length);
        }

        [Fact]
        public void SuggestedFlag_SurvivesCertaintyOnlySave()
        {
            string dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            var previous = CurrentUser.LoggedInUser;
            try
            {
                CurrentUser.LoggedInUser = new User
                {
                    Id = 7, Username = "مدير تجريبي",
                    Role = UserRole.Manager, PasswordHash = "x"
                };
                PermissionService.MarkSessionEstablished();
                string path = Path.Combine(dir, "cf.db");
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlite($"Data Source={path};Pooling=False")
                    .Options;
                using var ctx = new AppDbContext(options);
                ctx.Database.EnsureCreated();
                var item = new CashFlowPlanItem
                {
                    SourceKind = "ClientReceivable", SourceKey = "42",
                    Title = "مستحق", Amount = 100,
                    ExpectedDate = Today.AddDays(10),
                    IsSuggestedDate = true,
                    SuggestionBasis = "آخر حركة + 30",
                    Certainty = CashFlowCertainty.Expected
                };
                CashFlowForecastService.SaveItem(ctx, item);
                // تغيير يقين وحده مع إسقاط العلامة من الواجهة:
                // العلامة تبقى لأن التاريخ لم يتغير
                item.Certainty = CashFlowCertainty.Confirmed;
                item.IsSuggestedDate = false;
                var saved = CashFlowForecastService.SaveItem(ctx, item);
                Assert.True(saved.IsSuggestedDate);
                Assert.Equal("آخر حركة + 30", saved.SuggestionBasis);
                // تأكيد صريح يسقطها
                item.ConfirmSuggestedDate = true;
                saved = CashFlowForecastService.SaveItem(ctx, item);
                Assert.False(saved.IsSuggestedDate);
            }
            finally
            {
                CurrentUser.LoggedInUser = previous;
                PermissionService.ResetSessionEstablishedForTests();
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
