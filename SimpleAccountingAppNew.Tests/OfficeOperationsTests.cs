using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.OfficeOperations;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// أساس العمليات المكتبية المعزول (OfficeOperations): مشتريات ومطابقة
    /// ثلاثية والتزام ملتزم، أصول ثابتة وإهلاك وبيع، معدات وصيانة
    /// دورية، HR مصري إجازات ورواتب بجداول مُعدّة. كل النسب
    /// والشرائح هنا اصطناعية للتحقق الحسابي فقط وليست نسبًا
    /// رسمية؛ لا قاعدة ولا ترحيل ولا ملف حي.
    /// </summary>
    public class OfficeOperationsTests
    {
        // ================= المشتريات =================

        private static PurchaseOrder Order(
            PurchaseOrderStatus status = PurchaseOrderStatus.Approved,
            decimal qty = 10m, decimal price = 100m, decimal tax = 0m) =>
            new("PO-1", "SUP-1", new DateOnly(2026, 12, 1),
                new[] { new ProcurementLine("ITEM-A", qty, price, 0m, tax) },
                status, "PR-1");

        [Fact]
        public void ProcurementLine_DiscountThenTaxOnNet()
        {
            var line = new ProcurementLine("A", 10m, 100m, 10m, 14m);
            Assert.Equal(1000m, line.Gross);
            Assert.Equal(100m, line.Discount);
            Assert.Equal(900m, line.Net);
            Assert.Equal(126m, line.Tax);
            Assert.Equal(1026m, line.Total);
        }

        [Fact]
        public void Requisition_TransitionsGuarded()
        {
            var req = new PurchaseRequisition("PR-1", "مهندس موقع",
                new DateOnly(2026, 12, 1),
                new[] { new ProcurementLine("A", 5m, 50m) });
            var (v1, approved) = ProcurementLogic.TransitionRequisition(
                req, PurchaseRequisitionStatus.Approved);
            Assert.True(v1.IsValid);
            var (v2, converted) = ProcurementLogic.TransitionRequisition(
                approved, PurchaseRequisitionStatus.ConvertedToOrder);
            Assert.True(v2.IsValid);
            Assert.Equal(PurchaseRequisitionStatus.ConvertedToOrder,
                converted.Status);
            // لا اعتماد بعد التحويل، ولا تحويل من مسودة مباشرة.
            Assert.False(ProcurementLogic.TransitionRequisition(
                converted, PurchaseRequisitionStatus.Approved).Item1.IsValid);
            Assert.False(ProcurementLogic.TransitionRequisition(
                req, PurchaseRequisitionStatus.ConvertedToOrder).Item1.IsValid);
        }

        [Fact]
        public void Order_CancelAfterReceipt_Blocked()
        {
            var order = Order();
            Assert.False(ProcurementLogic.TransitionOrder(
                order, PurchaseOrderStatus.Cancelled,
                hasReceipts: true).Item1.IsValid);
            Assert.True(ProcurementLogic.TransitionOrder(
                order, PurchaseOrderStatus.Cancelled,
                hasReceipts: false).Item1.IsValid);
        }

        [Fact]
        public void CommittedOutstanding_OnlyAfterApproval_ReleasesOnInvoice()
        {
            Assert.Equal(0m, ProcurementLogic.CommittedOutstanding(
                Order(PurchaseOrderStatus.Draft), 0m));
            Assert.Equal(1000m, ProcurementLogic.CommittedOutstanding(
                Order(), 0m));
            Assert.Equal(600m, ProcurementLogic.CommittedOutstanding(
                Order(), 400m));
            // فوترة تتجاوز الأمر لا تنزل بالالتزام تحت الصفر.
            Assert.Equal(0m, ProcurementLogic.CommittedOutstanding(
                Order(), 1500m));
            Assert.Equal(0m, ProcurementLogic.CommittedOutstanding(
                Order(PurchaseOrderStatus.Cancelled), 0m));
        }

        [Fact]
        public void Receipt_OverReceiptAndAcceptedAboveReceived_Blocked()
        {
            var over = new GoodsReceipt("GRN-1", "PO-1",
                new DateOnly(2026, 12, 5),
                new[] { new GoodsReceiptLine("ITEM-A", 11m, 11m) });
            Assert.False(ProcurementLogic.ValidateReceipt(
                Order(), over).IsValid);
            // بسماح تجاوز صريح 10% يمر 11 من 10.
            Assert.True(ProcurementLogic.ValidateReceipt(
                Order(), over, null, 10m).IsValid);

            var bad = new GoodsReceipt("GRN-2", "PO-1",
                new DateOnly(2026, 12, 5),
                new[] { new GoodsReceiptLine("ITEM-A", 5m, 6m) });
            Assert.False(ProcurementLogic.ValidateReceipt(
                Order(), bad).IsValid);
        }

        [Fact]
        public void Receipt_CumulativeAcrossReceipts_Capped()
        {
            var second = new GoodsReceipt("GRN-2", "PO-1",
                new DateOnly(2026, 12, 6),
                new[] { new GoodsReceiptLine("ITEM-A", 5m, 5m) });
            var prev = new Dictionary<string, decimal> { ["ITEM-A"] = 6m };
            Assert.False(ProcurementLogic.ValidateReceipt(
                Order(), second, prev).IsValid);
        }

        [Fact]
        public void DeriveReceiptStatus_PartialThenFull()
        {
            var partial = new Dictionary<string, decimal> { ["ITEM-A"] = 4m };
            var full = new Dictionary<string, decimal> { ["ITEM-A"] = 10m };
            var none = new Dictionary<string, decimal>();
            Assert.Equal(PurchaseOrderStatus.Approved,
                ProcurementLogic.DeriveReceiptStatus(Order(), none));
            Assert.Equal(PurchaseOrderStatus.PartiallyReceived,
                ProcurementLogic.DeriveReceiptStatus(Order(), partial));
            Assert.Equal(PurchaseOrderStatus.FullyReceived,
                ProcurementLogic.DeriveReceiptStatus(Order(), full));
        }

        [Fact]
        public void ReceivedNotInvoiced_Grni()
        {
            var accepted = new Dictionary<string, decimal> { ["ITEM-A"] = 6m };
            Assert.Equal(600m, ProcurementLogic.AcceptedValue(Order(), accepted));
            Assert.Equal(200m, ProcurementLogic.ReceivedNotInvoiced(
                Order(), accepted, 400m));
            Assert.Equal(0m, ProcurementLogic.ReceivedNotInvoiced(
                Order(), accepted, 900m));
        }

        [Fact]
        public void ThreeWay_ExactMatch_PayableIsInvoiceTotal()
        {
            var accepted = new Dictionary<string, decimal> { ["ITEM-A"] = 10m };
            var result = ProcurementLogic.MatchThreeWay(
                Order(tax: 14m), accepted,
                new[] { new SupplierInvoiceLine("ITEM-A", 10m, 100m, 14m) },
                new ThreeWayMatchTolerances(0m, 0m));
            Assert.True(result.IsMatched);
            Assert.Equal(1140m, result.InvoiceTotal);
            Assert.Equal(1140m, result.PayableAmount);
            Assert.Equal(1140m, result.AcceptedValue);
        }

        [Fact]
        public void ThreeWay_PriceBeyondTolerance_BlockedPayableZero()
        {
            var accepted = new Dictionary<string, decimal> { ["ITEM-A"] = 10m };
            var result = ProcurementLogic.MatchThreeWay(
                Order(), accepted,
                new[] { new SupplierInvoiceLine("ITEM-A", 10m, 110m) },
                new ThreeWayMatchTolerances(0m, 5m));
            Assert.False(result.IsMatched);
            Assert.Equal(0m, result.PayableAmount);
            Assert.Equal(100m, result.Lines[0].PriceVarianceAmount);
        }

        [Fact]
        public void ThreeWay_PriceWithinTolerance_MatchedWithVarianceShown()
        {
            var accepted = new Dictionary<string, decimal> { ["ITEM-A"] = 10m };
            var result = ProcurementLogic.MatchThreeWay(
                Order(), accepted,
                new[] { new SupplierInvoiceLine("ITEM-A", 10m, 104m) },
                new ThreeWayMatchTolerances(0m, 5m));
            Assert.True(result.IsMatched);
            Assert.Equal(1040m, result.PayableAmount);
            Assert.Equal(40m, result.Lines[0].PriceVarianceAmount);
        }

        [Fact]
        public void ThreeWay_InvoiceAboveAccepted_Blocked()
        {
            var accepted = new Dictionary<string, decimal> { ["ITEM-A"] = 6m };
            var result = ProcurementLogic.MatchThreeWay(
                Order(), accepted,
                new[] { new SupplierInvoiceLine("ITEM-A", 10m, 100m) },
                new ThreeWayMatchTolerances(0m, 0m));
            Assert.False(result.IsMatched);
            Assert.Contains(result.Lines[0].Issues,
                i => i.Contains("المقبول"));
        }

        [Fact]
        public void ThreeWay_PreviouslyInvoiced_PreventsDoubleBilling()
        {
            var accepted = new Dictionary<string, decimal> { ["ITEM-A"] = 10m };
            var prev = new Dictionary<string, decimal> { ["ITEM-A"] = 6m };
            Assert.False(ProcurementLogic.MatchThreeWay(
                Order(), accepted,
                new[] { new SupplierInvoiceLine("ITEM-A", 5m, 100m) },
                new ThreeWayMatchTolerances(0m, 0m), prev).IsMatched);
            Assert.True(ProcurementLogic.MatchThreeWay(
                Order(), accepted,
                new[] { new SupplierInvoiceLine("ITEM-A", 4m, 100m) },
                new ThreeWayMatchTolerances(0m, 0m), prev).IsMatched);
        }

        [Fact]
        public void ThreeWay_UnknownItem_Blocked()
        {
            var result = ProcurementLogic.MatchThreeWay(
                Order(), new Dictionary<string, decimal>(),
                new[] { new SupplierInvoiceLine("ITEM-X", 1m, 10m) },
                new ThreeWayMatchTolerances(0m, 0m));
            Assert.False(result.IsMatched);
        }

        [Fact]
        public void ThreeWay_DuplicateInvoiceItem_Blocked()
        {
            var accepted = new Dictionary<string, decimal> { ["ITEM-A"] = 10m };
            var result = ProcurementLogic.MatchThreeWay(
                Order(), accepted,
                new[]
                {
                    new SupplierInvoiceLine("ITEM-A", 6m, 100m),
                    new SupplierInvoiceLine("ITEM-A", 6m, 100m)
                },
                new ThreeWayMatchTolerances(0m, 0m));
            Assert.False(result.IsMatched);
            Assert.Equal(0m, result.PayableAmount);
        }

        // ================= الأصول الثابتة =================

        private static FixedAssetInput StraightAsset() => new(
            "FA-1", 120000m, 20000m, 50,
            new DateOnly(2026, 1, 15), DepreciationMethod.StraightLine);

        [Fact]
        public void StraightLine_ScheduleReachesSalvageExactly()
        {
            var schedule = FixedAssetsLogic.BuildSchedule(StraightAsset());
            Assert.True(schedule.IsValid);
            Assert.Equal(50, schedule.Periods.Count);
            Assert.All(schedule.Periods,
                p => Assert.Equal(2000m, p.Depreciation));
            Assert.Equal(100000m, schedule.TotalDepreciation);
            Assert.Equal(20000m, schedule.Periods[^1].BookValue);
            Assert.Equal(96000m,
                FixedAssetsLogic.BookValueAfterMonths(StraightAsset(), 12));
            Assert.Equal(24000m,
                FixedAssetsLogic.AccumulatedAfterMonths(StraightAsset(), 12));
            Assert.Equal(120000m,
                FixedAssetsLogic.BookValueAfterMonths(StraightAsset(), 0));
            Assert.Equal(20000m,
                FixedAssetsLogic.BookValueAfterMonths(StraightAsset(), 999));
        }

        [Fact]
        public void StraightLine_RoundingPlugInLastMonth()
        {
            var asset = new FixedAssetInput("FA-2", 10000m, 0m, 3,
                new DateOnly(2026, 1, 1), DepreciationMethod.StraightLine);
            var s = FixedAssetsLogic.BuildSchedule(asset);
            Assert.Equal(new decimal[] { 3333.33m, 3333.33m, 3333.34m },
                s.Periods.Select(p => p.Depreciation).ToArray());
            Assert.Equal(0m, s.Periods[^1].BookValue);
        }

        [Fact]
        public void StraightLine_FirstMonthFactor_AddsFinalMonth()
        {
            var asset = new FixedAssetInput("FA-3", 12000m, 0m, 12,
                new DateOnly(2026, 1, 20), DepreciationMethod.StraightLine,
                null, 0.5m);
            var s = FixedAssetsLogic.BuildSchedule(asset);
            Assert.Equal(13, s.Periods.Count);
            Assert.Equal(500m, s.Periods[0].Depreciation);
            Assert.Equal(500m, s.Periods[^1].Depreciation);
            Assert.Equal(12000m, s.TotalDepreciation);
            Assert.Equal(11500m, FixedAssetsLogic.BookValueAfterMonths(asset, 1));
        }

        [Fact]
        public void DecliningBalance_ExplicitRateOnBookValue()
        {
            // نسبة اصطناعية للتحقق: 24% سنويًا = 2% شهريًا من الدفترية.
            var asset = new FixedAssetInput("FA-4", 100000m, 10000m, 120,
                new DateOnly(2026, 1, 1),
                DepreciationMethod.DecliningBalance, 24m);
            var s = FixedAssetsLogic.BuildSchedule(asset);
            Assert.True(s.IsValid);
            Assert.Equal(2000m, s.Periods[0].Depreciation);
            Assert.Equal(98000m, s.Periods[0].BookValue);
            Assert.Equal(1960m, s.Periods[1].Depreciation);
            Assert.Equal(96040m, s.Periods[1].BookValue);
        }

        [Fact]
        public void DecliningBalance_NeverBelowSalvage()
        {
            var asset = new FixedAssetInput("FA-5", 100000m, 10000m, 120,
                new DateOnly(2026, 1, 1),
                DepreciationMethod.DecliningBalance, 60m);
            var s = FixedAssetsLogic.BuildSchedule(asset);
            Assert.All(s.Periods, p => Assert.True(p.BookValue >= 10000m));
            Assert.Equal(10000m, s.Periods[^1].BookValue);
        }

        [Fact]
        public void DecliningBalance_WithoutExplicitRate_Invalid()
        {
            var asset = new FixedAssetInput("FA-6", 100000m, 0m, 60,
                new DateOnly(2026, 1, 1),
                DepreciationMethod.DecliningBalance, null);
            Assert.False(FixedAssetsLogic.Validate(asset).IsValid);
            Assert.False(FixedAssetsLogic.BuildSchedule(asset).IsValid);
        }

        [Fact]
        public void Asset_SalvageNotBelowCost_Invalid()
        {
            var asset = new FixedAssetInput("FA-7", 10000m, 10000m, 12,
                new DateOnly(2026, 1, 1), DepreciationMethod.StraightLine);
            Assert.False(FixedAssetsLogic.Validate(asset).IsValid);
        }

        [Fact]
        public void Disposal_GainAndLoss()
        {
            var gain = FixedAssetsLogic.Dispose(
                StraightAsset(), 12, 100000m, 1000m);
            Assert.True(gain.IsValid);
            Assert.Equal(96000m, gain.BookValueAtDisposal);
            Assert.Equal(99000m, gain.NetProceeds);
            Assert.Equal(3000m, gain.GainOrLoss);
            Assert.True(gain.IsGain);

            var loss = FixedAssetsLogic.Dispose(
                StraightAsset(), 12, 90000m);
            Assert.Equal(-6000m, loss.GainOrLoss);
            Assert.False(loss.IsGain);
        }

        // ================= المعدات والصيانة =================

        private static MaintenancePlan DayPlan(int leadDays = 10) => new(
            "EQ-1", "تغيير زيت", 90, null,
            new DateOnly(2026, 1, 1), null, leadDays);

        [Fact]
        public void Maintenance_DueByDays_States()
        {
            var ok = EquipmentMaintenanceLogic.EvaluateDue(
                DayPlan(), new DateOnly(2026, 3, 1));
            Assert.Equal(MaintenanceDueState.Ok, ok.State);
            Assert.Equal(new DateOnly(2026, 4, 1), ok.NextDueDate);
            Assert.Equal(31, ok.DaysRemaining);

            var soon = EquipmentMaintenanceLogic.EvaluateDue(
                DayPlan(), new DateOnly(2026, 3, 25));
            Assert.Equal(MaintenanceDueState.DueSoon, soon.State);
            Assert.Equal(7, soon.DaysRemaining);

            var overdue = EquipmentMaintenanceLogic.EvaluateDue(
                DayPlan(), new DateOnly(2026, 4, 1));
            Assert.Equal(MaintenanceDueState.Overdue, overdue.State);
            Assert.True(overdue.IsDue);
        }

        [Fact]
        public void Maintenance_DueByMeter_WhicheverFirst()
        {
            var plan = new MaintenancePlan(
                "EQ-2", "صيانة دورية", null, 500m,
                new DateOnly(2026, 1, 1), 1000m, 0, 100m);
            var soon = EquipmentMaintenanceLogic.EvaluateDue(
                plan, new DateOnly(2026, 2, 1), 1450m);
            Assert.Equal(MaintenanceDueState.DueSoon, soon.State);
            Assert.Equal(1500m, soon.NextDueMeter);
            Assert.Equal(50m, soon.MeterRemaining);

            var overdue = EquipmentMaintenanceLogic.EvaluateDue(
                plan, new DateOnly(2026, 2, 1), 1500m);
            Assert.Equal(MaintenanceDueState.Overdue, overdue.State);
        }

        [Fact]
        public void Maintenance_PlanWithoutInterval_Invalid()
        {
            var plan = new MaintenancePlan(
                "EQ-3", "فحص", null, null, new DateOnly(2026, 1, 1), null);
            Assert.False(EquipmentMaintenanceLogic.ValidatePlan(plan).IsValid);
        }

        [Fact]
        public void Maintenance_CompleteResets_GuardsMeterAndFuture()
        {
            var plan = new MaintenancePlan(
                "EQ-2", "صيانة دورية", 90, 500m,
                new DateOnly(2026, 1, 1), 1000m);
            var (v, done) = EquipmentMaintenanceLogic.Complete(
                plan, new DateOnly(2026, 3, 30), 1480m,
                new DateOnly(2026, 3, 30));
            Assert.True(v.IsValid);
            Assert.Equal(new DateOnly(2026, 3, 30), done.LastDoneDate);
            Assert.Equal(1480m, done.LastDoneMeter);

            Assert.False(EquipmentMaintenanceLogic.Complete(
                plan, new DateOnly(2026, 3, 30), 900m,
                new DateOnly(2026, 3, 30)).Item1.IsValid);
            Assert.False(EquipmentMaintenanceLogic.Complete(
                plan, new DateOnly(2026, 4, 5), 1480m,
                new DateOnly(2026, 3, 30)).Item1.IsValid);
        }

        [Fact]
        public void Maintenance_NextDueDatesSequence()
        {
            var plan = new MaintenancePlan(
                "EQ-1", "فحص شهري", 30, null, new DateOnly(2026, 1, 1), null);
            Assert.Equal(
                new[]
                {
                    new DateOnly(2026, 1, 31),
                    new DateOnly(2026, 3, 2),
                    new DateOnly(2026, 4, 1)
                },
                EquipmentMaintenanceLogic.NextDueDates(plan, 3).ToArray());
        }

        [Fact]
        public void Maintenance_WorkOrderTransitionsAndSummary()
        {
            Assert.True(EquipmentMaintenanceLogic.TransitionWorkOrder(
                MaintenanceWorkOrderStatus.Open,
                MaintenanceWorkOrderStatus.InProgress).Item1.IsValid);
            Assert.False(EquipmentMaintenanceLogic.TransitionWorkOrder(
                MaintenanceWorkOrderStatus.Completed,
                MaintenanceWorkOrderStatus.Open).Item1.IsValid);

            var records = new[]
            {
                new MaintenanceRecord("EQ-1", new DateOnly(2026, 1, 10), 500m, 4m),
                new MaintenanceRecord("EQ-1", new DateOnly(2026, 2, 10), 700m, 6m),
                new MaintenanceRecord("EQ-9", new DateOnly(2026, 2, 11), 999m, 9m)
            };
            var summary = EquipmentMaintenanceLogic.Summarize("EQ-1", records);
            Assert.Equal(2, summary.RecordCount);
            Assert.Equal(1200m, summary.TotalCost);
            Assert.Equal(10m, summary.TotalDowntimeHours);
            Assert.Equal(new DateOnly(2026, 2, 10), summary.LastDate);
        }

        [Fact]
        public void Maintenance_AvailabilityPercent()
        {
            var (v, pct) = EquipmentMaintenanceLogic.AvailabilityPercent(720m, 36m);
            Assert.True(v.IsValid);
            Assert.Equal(95m, pct);
            Assert.False(EquipmentMaintenanceLogic
                .AvailabilityPercent(0m, 0m).Item1.IsValid);
        }

        // ================= HR: إجازات =================

        private static LeaveTypeConfig AnnualLeave(
            LeaveAccrualMethod method = LeaveAccrualMethod.MonthlyAccrual,
            decimal entitlement = 21m) =>
            new("ANNUAL", "اعتيادية", entitlement, 5m, method);

        [Fact]
        public void Leave_MonthlyAccrualProRata()
        {
            Assert.Equal(10.50m, EgyptianHrLogic.AccruedEntitlement(
                AnnualLeave(), new DateOnly(2026, 7, 1),
                new DateOnly(2026, 12, 31), completedServiceMonthsInYear: 6));
            Assert.Equal(21m, EgyptianHrLogic.AccruedEntitlement(
                AnnualLeave(), new DateOnly(2020, 1, 1),
                new DateOnly(2026, 12, 31), completedServiceMonthsInYear: 12));
        }

        [Fact]
        public void Leave_DailyProRataFromHireDate()
        {
            // استحقاق اصطناعي 73 يومًا: 184 يوم خدمة/365 = 36.8 بالضبط.
            var config = AnnualLeave(LeaveAccrualMethod.DailyProRata, 73m);
            Assert.Equal(36.80m, EgyptianHrLogic.AccruedEntitlement(
                config, new DateOnly(2026, 7, 1),
                new DateOnly(2026, 12, 31)));
        }

        [Fact]
        public void Leave_BalanceCarryOverCapped_NegativeShown()
        {
            var balance = EgyptianHrLogic.LeaveBalance(
                AnnualLeave(), 21m, 9m, 10m);
            Assert.True(balance.IsValid);
            Assert.Equal(5m, balance.CarriedOver);
            Assert.Equal(16m, balance.Balance);

            var over = EgyptianHrLogic.LeaveBalance(
                AnnualLeave(), 21m, 0m, 25m);
            Assert.Equal(-4m, over.Balance);
        }

        [Fact]
        public void Leave_WorkingDaysExcludesExplicitWeekendAndHolidays()
        {
            // 25 ديسمبر 2026 جمعة و26 سبت (ممرّرة صراحة لا مفترضة).
            var weekend = new[] { DayOfWeek.Friday, DayOfWeek.Saturday };
            var (v, days) = EgyptianHrLogic.WorkingDays(
                new DateOnly(2026, 12, 25), new DateOnly(2026, 12, 29),
                weekend);
            Assert.True(v.IsValid);
            Assert.Equal(3, days);

            var (_, withHoliday) = EgyptianHrLogic.WorkingDays(
                new DateOnly(2026, 12, 25), new DateOnly(2026, 12, 29),
                weekend, new[] { new DateOnly(2026, 12, 28) });
            Assert.Equal(2, withHoliday);
            Assert.False(EgyptianHrLogic.WorkingDays(
                new DateOnly(2026, 12, 29), new DateOnly(2026, 12, 25),
                weekend).Item1.IsValid);
        }

        [Fact]
        public void Leave_RequestBeyondBalance_Blocked()
        {
            Assert.False(EgyptianHrLogic
                .ValidateLeaveRequest(3m, 5m).IsValid);
            Assert.True(EgyptianHrLogic
                .ValidateLeaveRequest(3m, 5m, allowNegativeBalance: true)
                .IsValid);
            Assert.True(EgyptianHrLogic
                .ValidateLeaveRequest(5m, 5m).IsValid);
        }

        // ================= HR: رواتب =================

        /// <summary>
        /// إعداد اصطناعي بالكامل للتحقق الحسابي — ليست نسبًا أو
        /// شرائح رسمية ولا يجوز استخدامها كمرجع قانوني.
        /// </summary>
        private static EgyptianPayrollConfig SyntheticConfig() => new(
            SocialInsuranceEmployeeRatePercent: 10m,
            SocialInsuranceEmployerRatePercent: 20m,
            PersonalExemptionAnnual: 12000m,
            IncomeTaxBrackets: new[]
            {
                new IncomeTaxBracket(0m, 40000m, 0m),
                new IncomeTaxBracket(40000m, 80000m, 10m),
                new IncomeTaxBracket(80000m, null, 20m)
            },
            InsuranceWageFloorMonthly: 1000m,
            InsuranceWageCeilingMonthly: 10000m);

        [Fact]
        public void Payroll_FullCalculationSyntheticConfig()
        {
            var result = EgyptianHrLogic.CalculatePayroll(
                SyntheticConfig(),
                new PayrollInput(
                    BasicSalary: 9000m,
                    Allowances: new[] { new PayrollAmountLine("بدل", 1000m) },
                    InsurableWage: 12000m,
                    OtherDeductions: new[]
                        { new PayrollAmountLine("سلفة", 300m) }));
            Assert.True(result.IsValid);
            Assert.Equal(10000m, result.Gross);
            Assert.Equal(10000m, result.InsuranceWageApplied); // سقف مُعدّ
            Assert.Equal(1000m, result.EmployeeInsurance);
            Assert.Equal(2000m, result.EmployerInsurance);
            // وعاء: (10000−1000)×12 − 12000 = 96000
            Assert.Equal(96000m, result.TaxableAnnual);
            // ضريبة: 40000×10% + 16000×20% = 7200 سنويًا
            Assert.Equal(7200m, result.IncomeTaxAnnual);
            Assert.Equal(600m, result.IncomeTaxMonthly);
            Assert.Equal(8100m, result.NetPay);
            Assert.Equal(12000m, result.EmployerTotalCost);
        }

        [Fact]
        public void Payroll_InsuranceWageFloorApplied()
        {
            var result = EgyptianHrLogic.CalculatePayroll(
                SyntheticConfig(),
                new PayrollInput(800m,
                    Array.Empty<PayrollAmountLine>(), 500m,
                    Array.Empty<PayrollAmountLine>()));
            Assert.True(result.IsValid);
            Assert.Equal(1000m, result.InsuranceWageApplied);
            Assert.Equal(100m, result.EmployeeInsurance);
            Assert.Equal(0m, result.IncomeTaxMonthly);
        }

        [Fact]
        public void Payroll_MissingConfig_StopsInsteadOfInventingRates()
        {
            var empty = new EgyptianPayrollConfig(
                null, null, null, Array.Empty<IncomeTaxBracket>());
            var validation = EgyptianHrLogic.ValidatePayrollConfig(empty);
            Assert.False(validation.IsValid);
            Assert.Contains(validation.Errors,
                e => e.Contains("تأمينات الموظف"));
            Assert.Contains(validation.Errors,
                e => e.Contains("شرائح ضريبة"));

            var result = EgyptianHrLogic.CalculatePayroll(
                empty,
                new PayrollInput(5000m,
                    Array.Empty<PayrollAmountLine>(), 5000m,
                    Array.Empty<PayrollAmountLine>()));
            Assert.False(result.IsValid);
            Assert.Equal(0m, result.NetPay);
        }

        [Fact]
        public void Payroll_BracketGapOrOverlap_Invalid()
        {
            var gap = SyntheticConfig() with
            {
                IncomeTaxBrackets = new[]
                {
                    new IncomeTaxBracket(0m, 40000m, 0m),
                    new IncomeTaxBracket(50000m, null, 10m)
                }
            };
            Assert.False(EgyptianHrLogic.ValidatePayrollConfig(gap).IsValid);

            var overlap = SyntheticConfig() with
            {
                IncomeTaxBrackets = new[]
                {
                    new IncomeTaxBracket(0m, 40000m, 0m),
                    new IncomeTaxBracket(30000m, null, 10m)
                }
            };
            Assert.False(EgyptianHrLogic.ValidatePayrollConfig(overlap).IsValid);
            Assert.True(EgyptianHrLogic
                .ValidatePayrollConfig(SyntheticConfig()).IsValid);
        }

        [Fact]
        public void Payroll_AnnualTaxProgressiveDirect()
        {
            var brackets = SyntheticConfig().IncomeTaxBrackets;
            Assert.Equal(0m, EgyptianHrLogic.AnnualIncomeTax(0m, brackets));
            Assert.Equal(0m, EgyptianHrLogic.AnnualIncomeTax(40000m, brackets));
            Assert.Equal(4000m,
                EgyptianHrLogic.AnnualIncomeTax(80000m, brackets));
            Assert.Equal(7200m,
                EgyptianHrLogic.AnnualIncomeTax(96000m, brackets));
        }
    }
}
