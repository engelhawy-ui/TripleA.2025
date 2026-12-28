using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Services.OwnersUnion;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// إدارة اتحاد الملاك كخدمة مستمرة (ci/owners-service، قرار
    /// الباشمهندس: المكتب يدير الاتحاد لا بيع وحدات فقط):
    /// خطط رسوم دورية وأقساط بمواعيد، مسدد ومتأخرات لكل وحدة،
    /// مصروفات الاتحاد ورصيد صندوقه، بيان فترة، تنبيهات
    /// استحقاق حية — على قاعدة مؤقتة وبيانات اصطناعية فقط،
    /// وبلا لمس حسابات العملاء أو الخزينة.
    /// </summary>
    public class OwnersServiceTests : IDisposable
    {
        private readonly string _dir = Path.Combine(
            Path.GetTempPath(),
            "triplea-owners-service-" + Guid.NewGuid().ToString("N"));

        public OwnersServiceTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }

        private AppDbContext NewContext(string name = "test.db")
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(
                    $"Data Source={Path.Combine(_dir, name)};Pooling=False")
                .Options;
            var context = new AppDbContext(options);
            context.Database.Migrate();
            return context;
        }

        private async Task<(OwnersUnionService Service, int AssociationId)>
            SeedAsync(AppDbContext context)
        {
            using var scope = PermissionService.BeginSystemSaveScope(
                "بذر اختبار إدارة اتحاد الملاك");
            var service = new OwnersUnionService(context);
            var association = await service.SaveAssociationAsync(
                new OwnersAssociation
                {
                    Name = "اتحاد تجريبي للإدارة",
                    City = "العاشر من رمضان",
                    DefaultBasis =
                        OwnersUnionConstants.BasisAreaCoefficient
                });
            await service.SaveUnitAsync(new OwnersUnit
            {
                AssociationId = association.Id, UnitCode = "101",
                AreaSqm = 120m, Coefficient = 1m,
                OwnerName = "مالك أول", OwnerPhone = "01000000001",
                Status = OwnersUnionConstants.UnitOwned
            });
            await service.SaveUnitAsync(new OwnersUnit
            {
                AssociationId = association.Id, UnitCode = "102",
                AreaSqm = 80m, Coefficient = 1m,
                OwnerName = "مالك ثانٍ",
                Status = OwnersUnionConstants.UnitOwned
            });
            return (service, association.Id);
        }

        private static OwnersFeePlan MonthlyPlan(
            int associationId, decimal amount = 2000m) => new()
            {
                AssociationId = associationId,
                Title = "صيانة شهرية",
                AmountPerPeriod = amount,
                Basis = OwnersUnionConstants.BasisAreaCoefficient,
                Frequency = OwnersUnionConstants.FrequencyMonthly,
                FirstDueDate = new DateTime(2026, 10, 15),
                IsActive = true
            };

        // ---------- مواعيد الفترات النقية ----------
        [Fact]
        public void Occurrence_AnchoredDay_NoDriftAcrossShortMonths()
        {
            var first = new DateTime(2027, 1, 31);
            Assert.Equal(new DateTime(2027, 2, 28),
                OwnersUnionLogic.OccurrenceDueDate(first,
                    OwnersUnionConstants.FrequencyMonthly, 1));
            Assert.Equal(new DateTime(2027, 3, 31),
                OwnersUnionLogic.OccurrenceDueDate(first,
                    OwnersUnionConstants.FrequencyMonthly, 2));
            Assert.Equal(new DateTime(2027, 4, 30),
                OwnersUnionLogic.OccurrenceDueDate(first,
                    OwnersUnionConstants.FrequencyMonthly, 3));
            Assert.Equal(new DateTime(2027, 7, 31),
                OwnersUnionLogic.OccurrenceDueDate(first,
                    OwnersUnionConstants.FrequencySemiAnnual, 1));
            Assert.Throws<OwnersUnionException>(() =>
                OwnersUnionLogic.FrequencyMonths("أسبوعي"));
            Assert.Equal("يناير 2027",
                OwnersUnionLogic.PeriodLabelOf(first));
        }

        [Fact]
        public void DueOccurrences_CappedPerGeneration()
        {
            var plan = MonthlyPlan(1);
            plan.FirstDueDate = new DateTime(2020, 1, 15);
            var due = OwnersUnionLogic.DueOccurrences(
                plan, new DateTime(2026, 12, 15));
            Assert.Equal(
                OwnersUnionLogic.MaxPeriodsPerGeneration, due.Count);
            Assert.Equal(new DateTime(2020, 1, 15), due[0]);
        }

        // ---------- توليد الرسوم الدورية ----------
        [Fact]
        public async Task FeePlan_GeneratesDuePeriodsOnce_Distributed()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);
            int transactionsBefore =
                await context.Transactions.CountAsync();
            int treasuryBefore =
                await context.TreasuryTransactions.CountAsync();

            var plan = await service.SaveFeePlanAsync(
                MonthlyPlan(associationId));
            var result = await service.GenerateDueChargesAsync(
                plan.Id, new DateTime(2026, 12, 15));
            Assert.Equal(3, result.CreatedCharges.Count);
            Assert.Equal(new DateTime(2027, 1, 15), result.NextDueDate);
            Assert.False(result.HasMoreDue);
            Assert.All(result.CreatedCharges,
                c => Assert.Equal(plan.Id, c.FeePlanId));
            Assert.Equal("أكتوبر 2026",
                result.CreatedCharges[0].PeriodLabel);

            // توزيع مساحة×معامل: 120/200 و80/200 من 2000
            var lines = await service.ChargeLinesAsync(
                result.CreatedCharges[0].Id,
                new DateTime(2026, 12, 20));
            Assert.Equal(1200m,
                lines.Single(l => l.UnitCode == "101").Amount);
            Assert.Equal(800m,
                lines.Single(l => l.UnitCode == "102").Amount);
            Assert.All(lines, l => Assert.Equal("متأخر", l.Status));

            // إعادة التوليد لنفس التاريخ لا تكرر فترة
            var again = await service.GenerateDueChargesAsync(
                plan.Id, new DateTime(2026, 12, 15));
            Assert.Empty(again.CreatedCharges);
            Assert.Equal(3, await context.OwnersCharges.CountAsync());

            // قيد فريد (خطة+استحقاق) حارس أخير على مستوى القاعدة
            context.OwnersCharges.Add(new OwnersCharge
            {
                AssociationId = associationId,
                FeePlanId = plan.Id,
                Title = "مكررة",
                TotalAmount = 1m,
                Basis = OwnersUnionConstants.BasisFixed,
                DueDate = new DateTime(2026, 10, 15),
                Status = OwnersUnionConstants.ChargeIssued
            });
            await Assert.ThrowsAsync<DbUpdateException>(
                () => context.SaveChangesAsync());
            context.ChangeTracker.Clear();

            // وحدة مستقلة: لا قيد عميل ولا حركة خزينة
            Assert.Equal(transactionsBefore,
                await context.Transactions.CountAsync());
            Assert.Equal(treasuryBefore,
                await context.TreasuryTransactions.CountAsync());
        }

        [Fact]
        public async Task FeePlan_EditRules_FutureOnlyAndAnchorFrozen()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);
            var plan = await service.SaveFeePlanAsync(
                MonthlyPlan(associationId));
            await service.GenerateDueChargesAsync(
                plan.Id, new DateTime(2026, 10, 15));

            // تغيير الدورية/المرساة بعد التوليد مرفوض
            var moved = MonthlyPlan(associationId);
            moved.Id = plan.Id;
            moved.Frequency =
                OwnersUnionConstants.FrequencyQuarterly;
            await Assert.ThrowsAsync<OwnersUnionException>(
                () => service.SaveFeePlanAsync(moved));

            // رفع مبلغ الفترة يسري على القادمة فقط
            var raised = MonthlyPlan(associationId, 3000m);
            raised.Id = plan.Id;
            await service.SaveFeePlanAsync(raised);
            var next = await service.GenerateDueChargesAsync(
                plan.Id, new DateTime(2026, 11, 15));
            Assert.Single(next.CreatedCharges);
            Assert.Equal(3000m, next.CreatedCharges[0].TotalAmount);
            var charges = await service.ListChargesAsync(associationId);
            Assert.Equal(2000m, charges
                .Single(c => c.DueDate == new DateTime(2026, 10, 15))
                .TotalAmount);

            // إيقاف الخطة يمنع توليدًا جديدًا وماضيها باقٍ
            var stopped = MonthlyPlan(associationId, 3000m);
            stopped.Id = plan.Id;
            stopped.IsActive = false;
            await service.SaveFeePlanAsync(stopped);
            await Assert.ThrowsAsync<OwnersUnionException>(() =>
                service.GenerateDueChargesAsync(
                    plan.Id, new DateTime(2026, 12, 15)));
            Assert.Equal(2, await context.OwnersCharges.CountAsync());
        }

        [Fact]
        public async Task GenerateAll_BrokenPlanDoesNotStopOthers()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);
            // وحدة مشاركة بمساحة صفر تكسر أساس المساحة وحده
            await service.SaveUnitAsync(new OwnersUnit
            {
                AssociationId = associationId, UnitCode = "103",
                AreaSqm = 0m, Coefficient = 1m,
                OwnerName = "مالك ثالث",
                Status = OwnersUnionConstants.UnitOwned
            });
            await service.SaveFeePlanAsync(new OwnersFeePlan
            {
                AssociationId = associationId, Title = "أ-مساحة",
                AmountPerPeriod = 900m,
                Basis = OwnersUnionConstants.BasisAreaCoefficient,
                Frequency = OwnersUnionConstants.FrequencyMonthly,
                FirstDueDate = new DateTime(2026, 12, 1),
                IsActive = true
            });
            await service.SaveFeePlanAsync(new OwnersFeePlan
            {
                AssociationId = associationId, Title = "ب-ثابت",
                AmountPerPeriod = 900m,
                Basis = OwnersUnionConstants.BasisFixed,
                Frequency = OwnersUnionConstants.FrequencyMonthly,
                FirstDueDate = new DateTime(2026, 12, 1),
                IsActive = true
            });

            var result = await service.GenerateAllDueChargesAsync(
                associationId, new DateTime(2026, 12, 1));
            Assert.Equal(1, result.CreatedCount);
            Assert.Single(result.Errors);
            Assert.Contains("أ-مساحة", result.Errors[0]);
            Assert.Equal(1, await context.OwnersCharges.CountAsync());
        }

        // ---------- مصروفات الصندوق والبيان ----------
        [Fact]
        public async Task Expenses_FundBalanceAndStatement()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);
            var plan = await service.SaveFeePlanAsync(
                MonthlyPlan(associationId));
            var generated = await service.GenerateDueChargesAsync(
                plan.Id, new DateTime(2026, 11, 15));
            Assert.Equal(2, generated.CreatedCharges.Count);

            // تحصيل: 101 سدّدت أكتوبر كاملًا، 102 سدّدت نصفها
            var october = await service.ChargeLinesAsync(
                generated.CreatedCharges[0].Id);
            await service.RecordPaymentAsync(
                october.Single(l => l.UnitCode == "101").LineId,
                1200m, new DateTime(2026, 12, 20), "تحويل", null, null);
            await service.RecordPaymentAsync(
                october.Single(l => l.UnitCode == "102").LineId,
                400m, new DateTime(2026, 12, 20), "نقدي", null, null);

            var expense = await service.RecordExpenseAsync(
                associationId, "أسانسير", "صيانة أسانسير ديسمبر",
                1000m, new DateTime(2026, 12, 10),
                "تحويل", "INV-9", null);
            await service.RecordExpenseAsync(
                associationId, "نظافة", "نظافة نوفمبر",
                300m, new DateTime(2026, 11, 5), "نقدي", null, null);
            // مصروف مستقبلي وبلا سبب مرفوضان
            await Assert.ThrowsAsync<OwnersUnionException>(() =>
                service.RecordExpenseAsync(associationId, "أخرى",
                    "قادم", 10m, DateTime.Today.AddDays(30),
                    null, null, null));
            await Assert.ThrowsAsync<OwnersUnionException>(() =>
                service.RecordExpenseAsync(associationId, "أخرى",
                    " ", 10m, DateTime.Today, null, null, null));

            var summary = await service.SummaryAsync(
                associationId, new DateTime(2026, 12, 20));
            Assert.Equal(4000m, summary.TotalCharged);
            Assert.Equal(1600m, summary.TotalCollected);
            Assert.Equal(2400m, summary.TotalRemaining);
            Assert.Equal(1300m, summary.TotalExpenses);
            Assert.Equal(300m, summary.FundBalance);

            // إلغاء مصروف بسبب: يخرج من الصندوق ويبقى ظاهرًا
            await Assert.ThrowsAsync<OwnersUnionException>(() =>
                service.CancelExpenseAsync(expense.Id, " "));
            await service.CancelExpenseAsync(
                expense.Id, "فاتورة مكررة");
            summary = await service.SummaryAsync(
                associationId, new DateTime(2026, 12, 20));
            Assert.Equal(300m, summary.TotalExpenses);
            Assert.Equal(1300m, summary.FundBalance);
            var expenses = await service.ListExpensesAsync(associationId);
            Assert.Equal(2, expenses.Count);
            Assert.Contains(expenses, e =>
                e.Status == OwnersUnionConstants.ExpenseCancelled
                && e.CancelReason == "فاتورة مكررة");

            // بيان ديسمبر: مصروف الفترة المسجل وحده وسطوره
            var statement = await service.StatementAsync(
                associationId, new DateTime(2026, 12, 1),
                new DateTime(2026, 12, 31), new DateTime(2026, 12, 20));
            Assert.Equal(0m, statement.ExpensesInPeriod);
            Assert.Equal(1600m, statement.PaidInPeriod);
            Assert.Equal(1300m, statement.FundBalance);
            string text = OwnersUnionLogic.StatementText(statement);
            Assert.Contains("مصروفات الاتحاد في الفترة", text);
            Assert.Contains("رصيد صندوق الاتحاد", text);
            Assert.Contains("لا مصروفات مسجلة في هذه الفترة", text);

            var november = await service.StatementAsync(
                associationId, new DateTime(2026, 11, 1),
                new DateTime(2026, 11, 30), new DateTime(2026, 12, 20));
            Assert.Equal(300m, november.ExpensesInPeriod);
            Assert.Single(november.PeriodExpenses);
            Assert.Contains("نظافة نوفمبر",
                OwnersUnionLogic.StatementText(november));
        }

        // ---------- مواقف الوحدات وتنبيهات الاستحقاق ----------
        [Fact]
        public async Task UnitBalancesAndDueAlerts_DerivedLive()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);
            var plan = await service.SaveFeePlanAsync(
                MonthlyPlan(associationId));
            var generated = await service.GenerateDueChargesAsync(
                plan.Id, new DateTime(2026, 12, 15));
            Assert.Equal(3, generated.CreatedCharges.Count);

            // 101 تسدد أكتوبر ونوفمبر؛ 102 لا تسدد شيئًا
            foreach (var charge in generated.CreatedCharges.Take(2))
            {
                var lines = await service.ChargeLinesAsync(charge.Id);
                await service.RecordPaymentAsync(
                    lines.Single(l => l.UnitCode == "101").LineId,
                    1200m, new DateTime(2026, 12, 20),
                    "تحويل", null, null);
            }

            var today = new DateTime(2026, 12, 20);
            var balances = await service.UnitBalancesAsync(
                associationId, today);
            var b101 = balances.Single(b => b.UnitCode == "101");
            Assert.Equal(3600m, b101.TotalCharged);
            Assert.Equal(2400m, b101.TotalPaid);
            Assert.Equal(1200m, b101.Remaining);
            Assert.Equal(1200m, b101.OverdueAmount);
            Assert.Equal(1, b101.OverdueCount);
            Assert.Null(b101.NextDueDate);
            var b102 = balances.Single(b => b.UnitCode == "102");
            Assert.Equal(2400m, b102.OverdueAmount);
            Assert.Equal(3, b102.OverdueCount);

            // تنبيهات: 4 متأخرة (101×1 + 102×3) مرتبة بالأقدم
            var alerts = await service.DueAlertsAsync(
                associationId, today);
            Assert.Equal(4, alerts.Count);
            Assert.All(alerts, a => Assert.True(a.IsOverdue));
            Assert.Equal(new DateTime(2026, 10, 15),
                alerts[0].DueDate);
            Assert.Equal("متأخر منذ 66 يوم", alerts[0].StatusText);

            // مطالبة قريبة الاستحقاق تدخل النافذة، والبعيدة لا
            await service.IssueChargeAsync(associationId,
                "دفعة احتياطي", null, 1000m,
                OwnersUnionConstants.BasisFixed,
                new DateTime(2026, 12, 25));
            await service.IssueChargeAsync(associationId,
                "بعيدة", null, 1000m,
                OwnersUnionConstants.BasisFixed,
                new DateTime(2027, 3, 1));
            alerts = await service.DueAlertsAsync(
                associationId, today, upcomingDays: 7);
            Assert.Equal(6, alerts.Count);
            Assert.Equal(2, alerts.Count(a => !a.IsOverdue));
            Assert.All(alerts.Where(a => !a.IsOverdue),
                a => Assert.Equal("يستحق بعد 5 يوم", a.StatusText));

            // أقرب استحقاق قادم لكل وحدة بمتبقيه
            balances = await service.UnitBalancesAsync(
                associationId, today);
            Assert.Equal(new DateTime(2026, 12, 25),
                balances.Single(b => b.UnitCode == "101").NextDueDate);
            Assert.Equal(500m,
                balances.Single(b => b.UnitCode == "101").NextDueAmount);
        }

        // ---------- تنبيه ذكي حي ووجهته وصلاحيته ----------
        [Fact]
        public void SmartAlert_OwnersDue_TargetAndPermission()
        {
            var alerts = SmartAlertsBuilder.Build(
                Array.Empty<ClientBalanceInput>(),
                Array.Empty<SupervisionReceivableInput>(),
                Array.Empty<ContractExpiryInput>(),
                Array.Empty<LicenseWorkflowInput>(),
                new DateTime(2026, 12, 20),
                ownersUnions: new[]
                {
                    new OwnersUnionDueInput(7, "اتحاد تجريبي",
                        2400m, 3, 1000m, 2,
                        new DateTime(2026, 10, 15)),
                    new OwnersUnionDueInput(8, "اتحاد سليم",
                        0m, 0, 0m, 0, null)
                });
            var alert = Assert.Single(alerts);
            Assert.Equal(SmartAlertKind.OwnersUnionDue, alert.Kind);
            Assert.Equal(NotificationPriority.High, alert.Priority);
            Assert.Equal(2400m, alert.Amount);
            Assert.False(alert.CountsTowardReceivablesTotal);
            Assert.NotNull(alert.Target);
            Assert.Equal(NotificationTargetKind.OwnersAssociation,
                alert.Target!.Kind);
            Assert.Equal(7, alert.Target.Id);
            Assert.Equal(AppPermission.ViewFinancialRecords,
                alert.Target.RequiredPermission);
            Assert.True(alert.Target.IsVisibleTo(UserRole.Manager));
            Assert.True(alert.Target.IsVisibleTo(UserRole.Accountant));
            Assert.False(alert.Target.IsVisibleTo(UserRole.Viewer));
            Assert.False(alert.Target.IsVisibleTo(UserRole.Employee));

            var home = HomeDashboardBuilder.RouteFor(alert.Target);
            Assert.Equal("owners-union", home.RouteKey);
            Assert.Equal("7",
                home.Parameter(HomeRouteKeys.ParamAssociationId));
            var shell = DashboardPageContent.RouteRequestForAlert(
                alert.Target);
            Assert.Equal(ShellRoutes.OwnersUnion, shell.RouteKey);
            Assert.Equal("7",
                shell.Parameter(ShellParameterKeys.AssociationId));

            // إشعار مخزّن بنفس الارتباط يُستنتج وجهته
            var stored = NotificationTarget.FromStored(new Notification
            {
                RelatedEntityType = "OwnersAssociation",
                RelatedEntityId = 7
            });
            Assert.Equal(NotificationTargetKind.OwnersAssociation,
                stored!.Kind);
        }

        [Fact]
        public async Task SmartAlertsLoad_AggregatesPerAssociation()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);
            var plan = await service.SaveFeePlanAsync(
                MonthlyPlan(associationId));
            await service.GenerateDueChargesAsync(
                plan.Id, new DateTime(2026, 11, 15));

            var alerts = SmartAlertsService.Load(
                context, new DateTime(2026, 12, 20), 12, 30)
                .Where(a => a.Kind == SmartAlertKind.OwnersUnionDue)
                .ToList();
            var alert = Assert.Single(alerts);
            Assert.Equal(associationId, alert.Target!.Id);
            Assert.Equal(4000m, alert.Amount);
            Assert.Contains("4 قسط", alert.Detail);
        }

        // ---------- اتساق حالة الوحدة المعتمد ----------
        private static OwnersUnit StatusUnit(int associationId,
            string code, string status, string? name = null,
            decimal? price = null, bool participates = true,
            int id = 0) => new()
            {
                Id = id, AssociationId = associationId,
                UnitCode = code, AreaSqm = 100m, Coefficient = 1m,
                OwnerName = name, SalePrice = price, Status = status,
                ParticipatesInCharges = participates
            };

        [Fact]
        public void UnitStatusRule_LabelsAndParticipationDefaults()
        {
            var available = OwnersUnionLogic.RuleForUnitStatus(
                OwnersUnionConstants.UnitAvailable);
            Assert.Contains("بدون اسم", available.NameLabel);
            Assert.Contains("سعر العرض", available.PriceLabel);
            Assert.False(available.NameAllowed);
            Assert.False(available.PriceRequired);
            // افتراضي المتاحة الجديدة: عدم مشاركة في المطالبات
            Assert.False(available.DefaultParticipatesInCharges);

            var reserved = OwnersUnionLogic.RuleForUnitStatus(
                OwnersUnionConstants.UnitReserved);
            Assert.Contains("الحاجز", reserved.NameLabel);
            Assert.Contains("المتفق عليه", reserved.PriceLabel);
            Assert.True(reserved.NameRequired);
            Assert.False(reserved.PriceRequired);
            Assert.True(reserved.DefaultParticipatesInCharges);

            var sold = OwnersUnionLogic.RuleForUnitStatus(
                OwnersUnionConstants.UnitSold);
            Assert.Contains("المشتري", sold.NameLabel);
            Assert.Contains("سعر البيع", sold.PriceLabel);
            Assert.True(sold.NameRequired);
            Assert.True(sold.PriceRequired);
            Assert.True(sold.DefaultParticipatesInCharges);

            var owned = OwnersUnionLogic.RuleForUnitStatus(
                OwnersUnionConstants.UnitOwned);
            Assert.Contains("المالك", owned.NameLabel);
            Assert.Contains("بدون سعر", owned.PriceLabel);
            Assert.True(owned.NameRequired);
            Assert.False(owned.PriceAllowed);
            Assert.True(owned.DefaultParticipatesInCharges);

            Assert.Throws<OwnersUnionException>(() =>
                OwnersUnionLogic.RuleForUnitStatus("مؤجرة"));
        }

        [Fact]
        public async Task SaveUnit_Available_NoName_OfferPriceOptional()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);

            // بلا اسم وبلا سعر، وبافتراضي عدم المشاركة
            var plain = await service.SaveUnitAsync(StatusUnit(
                associationId, "201",
                OwnersUnionConstants.UnitAvailable,
                participates: OwnersUnionLogic.RuleForUnitStatus(
                    OwnersUnionConstants.UnitAvailable)
                    .DefaultParticipatesInCharges));
            Assert.Null(plain.OwnerName);
            Assert.Null(plain.SalePrice);
            Assert.False(plain.ParticipatesInCharges);

            // سعر عرض اختياري، ومشاركة صريحة تُحفظ كما اختيرت
            var offered = await service.SaveUnitAsync(StatusUnit(
                associationId, "202",
                OwnersUnionConstants.UnitAvailable,
                price: 900000m, participates: true));
            Assert.Equal(900000m, offered.SalePrice);
            Assert.True(offered.ParticipatesInCharges);

            // اسم مع متاحة مرفوض في الخدمة نفسها لا الشاشة فقط
            var named = await Assert.ThrowsAsync<OwnersUnionException>(
                () => service.SaveUnitAsync(StatusUnit(
                    associationId, "203",
                    OwnersUnionConstants.UnitAvailable,
                    name: "اسم لا يصح")));
            Assert.Contains("بدون اسم", named.Message);
            var zero = await Assert.ThrowsAsync<OwnersUnionException>(
                () => service.SaveUnitAsync(StatusUnit(
                    associationId, "204",
                    OwnersUnionConstants.UnitAvailable, price: 0m)));
            Assert.Contains("سعر العرض", zero.Message);
            Assert.Contains("أكبر من صفر", zero.Message);
            // المرفوض لم يُحفظ: وحدتا البذر + المتاحتان فقط
            Assert.Equal(4, await context.OwnersUnits.CountAsync());
        }

        [Fact]
        public async Task SaveUnit_Reserved_ReserverRequired_PriceOptional()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);

            var noReserver =
                await Assert.ThrowsAsync<OwnersUnionException>(
                    () => service.SaveUnitAsync(StatusUnit(
                        associationId, "211",
                        OwnersUnionConstants.UnitReserved)));
            Assert.Contains("اسم الحاجز مطلوب", noReserver.Message);

            // حاجز بلا سعر متفق عليه بعد: يصح
            var reserved = await service.SaveUnitAsync(StatusUnit(
                associationId, "211",
                OwnersUnionConstants.UnitReserved, name: "حاجز أول"));
            Assert.Null(reserved.SalePrice);
            // وسعر متفق عليه إن وُجد يُحفظ
            var agreed = await service.SaveUnitAsync(StatusUnit(
                associationId, "212",
                OwnersUnionConstants.UnitReserved,
                name: "حاجز ثانٍ", price: 850000m));
            Assert.Equal(850000m, agreed.SalePrice);

            var zero = await Assert.ThrowsAsync<OwnersUnionException>(
                () => service.SaveUnitAsync(StatusUnit(
                    associationId, "213",
                    OwnersUnionConstants.UnitReserved,
                    name: "حاجز ثالث", price: 0m)));
            Assert.Contains("السعر المتفق عليه", zero.Message);
        }

        [Fact]
        public async Task SaveUnit_Sold_BuyerAndPriceRequired()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);

            var noBuyer =
                await Assert.ThrowsAsync<OwnersUnionException>(
                    () => service.SaveUnitAsync(StatusUnit(
                        associationId, "221",
                        OwnersUnionConstants.UnitSold,
                        price: 1000000m)));
            Assert.Contains("اسم المشتري مطلوب", noBuyer.Message);

            var noPrice =
                await Assert.ThrowsAsync<OwnersUnionException>(
                    () => service.SaveUnitAsync(StatusUnit(
                        associationId, "221",
                        OwnersUnionConstants.UnitSold,
                        name: "مشتري أول")));
            Assert.Contains("سعر البيع مطلوب", noPrice.Message);

            var zeroPrice =
                await Assert.ThrowsAsync<OwnersUnionException>(
                    () => service.SaveUnitAsync(StatusUnit(
                        associationId, "221",
                        OwnersUnionConstants.UnitSold,
                        name: "مشتري أول", price: 0m)));
            Assert.Contains("سعر البيع", zeroPrice.Message);
            Assert.Contains("أكبر من صفر", zeroPrice.Message);

            // مكتملة تصح، وعدم مشاركة صريح يبقى رغم افتراضي
            // المباعة المشاركة — الاختيار الصريح هو الحاكم
            var sold = await service.SaveUnitAsync(StatusUnit(
                associationId, "221", OwnersUnionConstants.UnitSold,
                name: "مشتري أول", price: 1000000m,
                participates: false));
            Assert.Equal("مشتري أول", sold.OwnerName);
            Assert.Equal(1000000m, sold.SalePrice);
            Assert.False(sold.ParticipatesInCharges);
        }

        [Fact]
        public async Task SaveUnit_Owned_OwnerRequired_NoPrice()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);

            var noOwner =
                await Assert.ThrowsAsync<OwnersUnionException>(
                    () => service.SaveUnitAsync(StatusUnit(
                        associationId, "231",
                        OwnersUnionConstants.UnitOwned)));
            Assert.Contains("اسم المالك مطلوب", noOwner.Message);

            var priced =
                await Assert.ThrowsAsync<OwnersUnionException>(
                    () => service.SaveUnitAsync(StatusUnit(
                        associationId, "231",
                        OwnersUnionConstants.UnitOwned,
                        name: "مالك قائم", price: 700000m)));
            Assert.Contains("بدون سعر", priced.Message);

            var owned = await service.SaveUnitAsync(StatusUnit(
                associationId, "231", OwnersUnionConstants.UnitOwned,
                name: "مالك قائم"));
            Assert.Null(owned.SalePrice);
            Assert.True(owned.ParticipatesInCharges);
        }

        [Fact]
        public async Task SaveUnit_StatusChange_NeverFlipsParticipation()
        {
            using var context = NewContext();
            var (service, associationId) = await SeedAsync(context);
            var unit = await service.SaveUnitAsync(StatusUnit(
                associationId, "301", OwnersUnionConstants.UnitOwned,
                name: "مالك مشارك", participates: true));

            // قائمة مشاركة صارت متاحة: مشاركتها القائمة لا
            // تُقلب لافتراضي المتاحة ما دام الاختيار كما هو
            var available = await service.SaveUnitAsync(StatusUnit(
                associationId, "301",
                OwnersUnionConstants.UnitAvailable,
                price: 950000m, participates: true, id: unit.Id));
            Assert.True(available.ParticipatesInCharges);
            Assert.Null(available.OwnerName);

            // ثم محجوزة ثم مباعة باختيار صريح بعدم المشاركة
            var reserved = await service.SaveUnitAsync(StatusUnit(
                associationId, "301",
                OwnersUnionConstants.UnitReserved,
                name: "حاجز صريح", participates: false,
                id: unit.Id));
            Assert.False(reserved.ParticipatesInCharges);
            var sold = await service.SaveUnitAsync(StatusUnit(
                associationId, "301", OwnersUnionConstants.UnitSold,
                name: "حاجز صريح", price: 940000m,
                participates: false, id: unit.Id));
            Assert.False(sold.ParticipatesInCharges);

            // تعديل مرفوض (ملك قائم بسعر) لا يغيّر المخزّن
            await Assert.ThrowsAsync<OwnersUnionException>(
                () => service.SaveUnitAsync(StatusUnit(
                    associationId, "301",
                    OwnersUnionConstants.UnitOwned,
                    name: "حاجز صريح", price: 940000m,
                    participates: true, id: unit.Id)));
            var stored = (await service.ListUnitsAsync(associationId))
                .Single(u => u.Id == unit.Id);
            Assert.Equal(OwnersUnionConstants.UnitSold, stored.Status);
            Assert.Equal(940000m, stored.SalePrice);
            Assert.False(stored.ParticipatesInCharges);
        }

        // ---------- هجرة وتدقيق ----------
        [Fact]
        public async Task Migration_CreatesServiceTablesAndUniqueIndex()
        {
            using var context = NewContext();
            var tables = await context.Database
                .SqlQueryRaw<string>(
                    "SELECT name FROM sqlite_master WHERE type='table'")
                .ToListAsync();
            Assert.Contains("OwnersFeePlans", tables);
            Assert.Contains("OwnersExpenses", tables);
            var indexes = await context.Database
                .SqlQueryRaw<string>(
                    "SELECT name FROM sqlite_master WHERE type='index'")
                .ToListAsync();
            Assert.Contains(
                "IX_OwnersCharges_FeePlanId_DueDate", indexes);
            var columns = await context.Database
                .SqlQueryRaw<string>(
                    "SELECT name FROM pragma_table_info('OwnersCharges')")
                .ToListAsync();
            Assert.Contains("FeePlanId", columns);
            // لقطة النموذج مطابقة للنموذج الحالي — لا تغيير معلّق
            Assert.False(context.Database.HasPendingModelChanges());
            Assert.Contains(context.Database.GetMigrations(),
                m => m.Contains("OwnersServiceManagement"));
        }

        [Fact]
        public void Audit_CoversOwnersServiceEntities()
        {
            Assert.True(DataAuditService.IsAudited(
                typeof(OwnersAssociation)));
            Assert.True(DataAuditService.IsAudited(typeof(OwnersUnit)));
            Assert.True(DataAuditService.IsAudited(
                typeof(OwnersFeePlan)));
            Assert.True(DataAuditService.IsAudited(typeof(OwnersCharge)));
            Assert.True(DataAuditService.IsAudited(
                typeof(OwnersChargeLine)));
            Assert.True(DataAuditService.IsAudited(
                typeof(OwnersPayment)));
            Assert.True(DataAuditService.IsAudited(
                typeof(OwnersExpense)));
        }
    }
}
