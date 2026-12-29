using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.AccountingPeriod;
using SimpleAccountingAppNew.Services.Navigation;
using Xunit;
using PeriodEntity = SimpleAccountingAppNew.Models.AccountingPeriod;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// شاشتا نقطتي Claude 1+8: إدارة الفترات المحاسبية
    /// (صفوف سنة وإقرار مطابقة ومسار Shell بصلاحية الإقفال)
    /// وجدول اعتمادات تجاوز الرصيد المستقل الإلحاقي مع
    /// ضبط حدّي التجاوز ومسار Shell بصلاحية الاعتماد.
    /// أرقام وهمية وقاعدة SQLite مؤقتة معزولة من النموذج.
    /// </summary>
    public class PeriodsAndOverrunApprovalsScreenTests
        : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-periods-overrun-" +
            Guid.NewGuid().ToString("N"));

        public PeriodsAndOverrunApprovalsScreenTests()
        {
            Directory.CreateDirectory(_dir);
            CurrentUser.LoggedInUser = null;
            using var context = NewContext();
            context.Database.EnsureCreated();
        }

        public void Dispose()
        {
            CurrentUser.LoggedInUser = null;
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); }
            catch { }
        }

        private AppDbContext NewContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, "test.db")};" +
                    "Pooling=False")
                .Options;
            return new AppDbContext(options);
        }

        // ---------- منطق شاشة الفترات ----------

        [Fact]
        public void YearRows_MissingMonthsOpen_RecordedStatesKept()
        {
            var recorded = new[]
            {
                new PeriodEntity
                {
                    Year = 2026, Month = 1,
                    Status = AccountingPeriodState.Closed,
                    ClosedByUsername = "مدير وهمي",
                    ClosedAtUtc = new DateTime(
                        2026, 2, 3, 10, 0, 0, DateTimeKind.Utc),
                    ReopenCount = 1,
                    LastReopenReason = "سبب وهمي"
                },
                new PeriodEntity
                {
                    Year = 2026, Month = 2,
                    Status = AccountingPeriodState.SoftClosed
                },
                new PeriodEntity
                {
                    Year = 2025, Month = 12,
                    Status = AccountingPeriodState.Closed
                }
            };

            var rows = PeriodScreenLogic.BuildYearRows(
                2026, recorded);

            Assert.Equal(12, rows.Count);
            Assert.Equal(
                AccountingPeriodState.Closed, rows[0].State);
            Assert.Equal("مقفلة نهائيًا", rows[0].StateLabel);
            Assert.True(rows[0].CanReopen);
            Assert.False(rows[0].CanSoftClose);
            Assert.False(rows[0].CanClose);
            Assert.Equal(
                AccountingPeriodState.SoftClosed, rows[1].State);
            Assert.True(rows[1].CanClose);
            Assert.True(rows[1].CanReopen);
            Assert.All(rows.Skip(2), r =>
            {
                Assert.Equal(
                    AccountingPeriodState.Open, r.State);
                Assert.True(r.CanSoftClose);
                Assert.False(r.CanReopen);
            });
        }

        [Fact]
        public void Attestation_AllFourRequired_ReasonNamesThem()
        {
            var partial = new PreCloseAttestation(
                true, true, true, false);
            Assert.False(partial.CanClose);

            var full = new PreCloseAttestation(
                true, true, true, true);
            Assert.True(full.CanClose);
            string reason = full.ReasonText("ملحوظة وهمية");
            Assert.Contains("إقرار مطابقة", reason);
            Assert.Contains("ملحوظة وهمية", reason);
        }

        [Fact]
        public void PeriodsRoute_AdminManagerOnly_InSidebar()
        {
            var route = ShellRouteRegistry.Find(
                ShellRoutes.AccountingPeriods);
            Assert.NotNull(route);
            Assert.True(route!.ShowInSidebar);
            Assert.Equal(
                AppPermission.CloseAccountingPeriod,
                route.Permission);
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Admin, route));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Manager, route));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, route));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Employee, route));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Viewer, route));
            Assert.False(ShellRouteRegistry.CanAccess(
                null, route));
        }

        // ---------- جدول اعتمادات التجاوز ----------

        private static OverrunApprovalData SampleData() =>
            new("دفعة المورد",
                new[]
                {
                    OverrunPolicyService.InvoiceCheck(
                        "INV-وهمية", 10000m, 3000m, 5000m),
                    OverrunPolicyService.TreasuryCheck(
                        "كاش", 20000m, 5000m,
                        OverrunPolicyService
                            .DefaultTreasuryHardFloor)
                },
                "دفعة مقدمة متفق عليها",
                "اتفاق مكتوب مع المورد على دفعة مقدمة هذا الأسبوع",
                "مدير وهمي",
                UserRole.Manager);

        [Fact]
        public void BuildEntity_OnlyOverrunChecks_MaxAndAmount()
        {
            var entity = OverrunApprovalService.BuildEntity(
                SampleData(), "SupplierPayment", 42);

            Assert.Equal(2000m, entity.MaxOverrunAmount);
            Assert.Equal(5000m, entity.MovementAmount);
            Assert.Equal("مدير وهمي", entity.ApproverUsername);
            Assert.Equal("Manager", entity.ApproverRole);
            Assert.Equal(42, entity.RelatedEntityId);
            Assert.Contains("متبقي الفاتورة", entity.ChecksSummary);
            Assert.DoesNotContain(
                "رصيد حساب كاش", entity.ChecksSummary);
        }

        [Fact]
        public void BuildEntity_RejectsNoOverrunHardFloorBadReason()
        {
            var noOverrun = SampleData() with
            {
                OverrunChecks = new[]
                {
                    OverrunPolicyService.TreasuryCheck(
                        "كاش", 20000m, 5000m, -10000m)
                }
            };
            Assert.Throws<InvalidOperationException>(() =>
                OverrunApprovalService.BuildEntity(noOverrun));

            var hardFloor = SampleData() with
            {
                OverrunChecks = new[]
                {
                    OverrunPolicyService.TreasuryCheck(
                        "عهدة موظف وهمي", 1000m, 5000m, 0m)
                }
            };
            Assert.Throws<InvalidOperationException>(() =>
                OverrunApprovalService.BuildEntity(hardFloor));

            var badReason = SampleData() with
            {
                ReasonText = "قصير"
            };
            Assert.Throws<InvalidOperationException>(() =>
                OverrunApprovalService.BuildEntity(badReason));
        }

        [Fact]
        public void Approval_SavedWithMovement_AppendOnlyGuard()
        {
            Guid id;
            using (var context = NewContext())
            {
                var entity = OverrunApprovalService.AddToContext(
                    context, SampleData(), "SupplierPayment", 7);
                Assert.NotNull(entity);
                context.SaveChanges();
                id = entity!.Id;
            }

            using (var context = NewContext())
            {
                var listed =
                    OverrunApprovalService.ListRecent(context);
                Assert.Single(listed);
                Assert.Equal(id, listed[0].Id);

                var row = context.BalanceOverrunApprovals
                    .First(a => a.Id == id);
                row.ReasonText = "تعديل ممنوع وهمي طويل بما يكفي";
                Assert.Throws<InvalidOperationException>(() =>
                    context.SaveChanges());
            }

            using (var context = NewContext())
            {
                var row = context.BalanceOverrunApprovals
                    .First(a => a.Id == id);
                context.BalanceOverrunApprovals.Remove(row);
                Assert.Throws<InvalidOperationException>(() =>
                    context.SaveChanges());
            }
        }

        [Fact]
        public void AddToContext_NullData_AddsNothing()
        {
            using var context = NewContext();
            Assert.Null(OverrunApprovalService.AddToContext(
                context, null));
            context.SaveChanges();
            Assert.Empty(context.BalanceOverrunApprovals.ToList());
        }

        // ---------- ضبط حدّي التجاوز ----------

        [Fact]
        public void ValidateFloors_ZeroOrNegative_CustodyNotLooser()
        {
            Assert.Empty(OverrunApprovalService.ValidateFloors(
                -10000m, 0m));
            Assert.Empty(OverrunApprovalService.ValidateFloors(
                0m, 0m));
            Assert.NotEmpty(OverrunApprovalService.ValidateFloors(
                1m, 0m));
            Assert.NotEmpty(OverrunApprovalService.ValidateFloors(
                -10000m, 1m));
            Assert.NotEmpty(OverrunApprovalService.ValidateFloors(
                -1000m, -5000m));
        }

        [Fact]
        public void ApplyFloors_SetsSettings_RejectsInvalid()
        {
            var settings = new AppSettings();
            OverrunApprovalService.ApplyFloors(
                settings, -5000m, -1000m);
            Assert.Equal(-5000m, settings.OverrunTreasuryHardFloor);
            Assert.Equal(-1000m, settings.OverrunCustodyHardFloor);
            Assert.Throws<InvalidOperationException>(() =>
                OverrunApprovalService.ApplyFloors(
                    settings, 100m, 0m));
            Assert.Equal(-5000m, settings.OverrunTreasuryHardFloor);
        }

        [Fact]
        public void OverrunRoute_AdminManagerOnly_InSidebar()
        {
            var route = ShellRouteRegistry.Find(
                ShellRoutes.OverrunApprovals);
            Assert.NotNull(route);
            Assert.True(route!.ShowInSidebar);
            Assert.Equal(
                AppPermission.ApproveBalanceOverrun,
                route.Permission);
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Admin, route));
            Assert.True(ShellRouteRegistry.CanAccess(
                UserRole.Manager, route));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Accountant, route));
            Assert.False(ShellRouteRegistry.CanAccess(
                UserRole.Employee, route));
            Assert.False(ShellRouteRegistry.CanAccess(
                null, route));
        }
    }
}
