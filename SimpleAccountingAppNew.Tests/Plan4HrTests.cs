using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Hr;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موارد بشرية: إجازات برصيد وسياسة مدخلة، ورواتب
    /// باستقطاعات مدخلة صريحة لا مخترعة، وجداول ساعات واستغلال
    /// مهندس وتكلفة ساعة. منطق نقي decimal بلا قاعدة ولا واجهة.
    /// </summary>
    public class Plan4HrTests
    {
        // عطلة أسبوعية مدخلة صراحة في الاختبار (جمعة وسبت)،
        // لا افتراض داخل المنطق.
        private static readonly IReadOnlySet<DayOfWeek> Weekend =
            new HashSet<DayOfWeek> { DayOfWeek.Friday, DayOfWeek.Saturday };

        // ---------- الإجازات ----------

        [Fact]
        public void Leave_WorkingDaysExcludeEnteredWeekendAndHolidays()
        {
            // الخميس 2026-12-31 إلى الاثنين 2027-01-04:
            // جمعة وسبت عطلة مدخلة، فيتبقى 3 أيام عمل.
            var request = new LeaveRequest(
                "L1", "E1", LeaveType.Annual,
                new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 4));
            Assert.Equal(3m, LeaveLogic.WorkingDays(request, Weekend));

            var halfStart = request with { HalfDayAtStart = true };
            Assert.Equal(2.5m, LeaveLogic.WorkingDays(halfStart, Weekend));

            var holidays = new HashSet<DateOnly> { new(2027, 1, 3) };
            Assert.Equal(2m,
                LeaveLogic.WorkingDays(request, Weekend, holidays));

            // عطلة أسبوعية مختلفة مدخلة تعطي نتيجة مختلفة:
            // الأحد فقط عطلة => 4 أيام.
            var sundayOnly = new HashSet<DayOfWeek> { DayOfWeek.Sunday };
            Assert.Equal(4m,
                LeaveLogic.WorkingDays(request, sundayOnly));
        }

        [Fact]
        public void Leave_SingleDayHalfFlags()
        {
            var monday = new DateOnly(2026, 12, 28);
            var half = new LeaveRequest(
                "L1", "E1", LeaveType.Emergency, monday, monday,
                HalfDayAtStart: true);
            Assert.Equal(0.5m, LeaveLogic.WorkingDays(half, Weekend));

            var bothHalves = half with { HalfDayAtEnd = true };
            Assert.Equal(0m, LeaveLogic.WorkingDays(bothHalves, Weekend));
        }

        [Fact]
        public void Leave_BalanceAppliesCarryOverCapAndSeparatesPending()
        {
            var policy = new LeavePolicy(
                "E1", LeaveType.Annual,
                OpeningBalanceDays: 2m,
                EntitlementDays: 21m,
                CarriedOverDays: 5m,
                CarryOverCapDays: 3m);
            var requests = new[]
            {
                new LeaveRequest("L1", "E1", LeaveType.Annual,
                    new DateOnly(2026, 12, 28), new DateOnly(2026, 12, 30),
                    LeaveStatus.Approved),
                new LeaveRequest("L2", "E1", LeaveType.Annual,
                    new DateOnly(2027, 1, 3), new DateOnly(2027, 1, 4),
                    LeaveStatus.Pending),
                // نوع آخر وموظف آخر لا يؤثران.
                new LeaveRequest("L3", "E1", LeaveType.Sick,
                    new DateOnly(2026, 12, 28), new DateOnly(2026, 12, 29),
                    LeaveStatus.Approved),
                new LeaveRequest("L4", "E2", LeaveType.Annual,
                    new DateOnly(2026, 12, 28), new DateOnly(2026, 12, 30),
                    LeaveStatus.Approved)
            };

            var balance = LeaveLogic.Balance(policy, requests, Weekend);

            Assert.Equal(3m, balance.CarriedOverAppliedDays);
            Assert.Equal(2m, balance.CarriedOverForfeitedDays);
            Assert.Equal(3m, balance.TakenApprovedDays);
            Assert.Equal(2m, balance.PendingDays);
            Assert.Equal(23m, balance.AvailableDays);
            Assert.Equal(21m, balance.AvailableAfterPendingDays);
        }

        [Fact]
        public void Leave_AccrualUsesEnteredRateAndCap()
        {
            var hire = new DateOnly(2026, 1, 15);
            // قبل إتمام الشهر السادس: 5 أشهر × 1.75 مدخلة.
            Assert.Equal(8.75m, LeaveLogic.AccruedDays(
                hire, new DateOnly(2026, 7, 14), 1.75m));
            Assert.Equal(10.50m, LeaveLogic.AccruedDays(
                hire, new DateOnly(2026, 7, 15), 1.75m));
            Assert.Equal(10m, LeaveLogic.AccruedDays(
                hire, new DateOnly(2026, 7, 15), 1.75m, capDays: 10m));
            Assert.Equal(0m, LeaveLogic.AccruedDays(
                hire, hire, 1.75m));
        }

        [Fact]
        public void Leave_ApprovalChecksBalanceOverlapAndStatus()
        {
            var policy = new LeavePolicy(
                "E1", LeaveType.Annual, 0m, EntitlementDays: 5m);
            var approved = new LeaveRequest(
                "L1", "E1", LeaveType.Annual,
                new DateOnly(2026, 12, 28), new DateOnly(2026, 12, 29),
                LeaveStatus.Approved);

            var ok = new LeaveRequest(
                "L2", "E1", LeaveType.Annual,
                new DateOnly(2026, 12, 30), new DateOnly(2026, 12, 31));
            var check = LeaveLogic.CheckApproval(
                policy, ok, new[] { approved }, Weekend);
            Assert.True(check.CanApprove);
            Assert.Equal(2m, check.RequestedWorkingDays);
            Assert.Equal(3m, check.AvailableDays);

            // تداخل مع معتمدة ولو من نوع آخر.
            var overlapping = new LeaveRequest(
                "L3", "E1", LeaveType.Annual,
                new DateOnly(2026, 12, 29), new DateOnly(2026, 12, 30));
            Assert.False(LeaveLogic.CheckApproval(
                policy, overlapping, new[] { approved }, Weekend)
                .CanApprove);

            // رصيد غير كافٍ، إلا بسياسة مدخلة تسمح بالسالب.
            var tooLong = new LeaveRequest(
                "L4", "E1", LeaveType.Annual,
                new DateOnly(2027, 1, 3), new DateOnly(2027, 1, 7));
            Assert.False(LeaveLogic.CheckApproval(
                policy, tooLong, new[] { approved }, Weekend)
                .CanApprove);
            Assert.True(LeaveLogic.CheckApproval(
                policy with { AllowNegativeBalance = true },
                tooLong, new[] { approved }, Weekend).CanApprove);

            // طلب في العطلة الأسبوعية فقط: لا أيام عمل.
            var weekendOnly = new LeaveRequest(
                "L5", "E1", LeaveType.Annual,
                new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 2));
            Assert.False(LeaveLogic.CheckApproval(
                policy, weekendOnly, Array.Empty<LeaveRequest>(), Weekend)
                .CanApprove);

            // لا اعتماد لطلب محسوم أصلًا.
            Assert.False(LeaveLogic.CheckApproval(
                policy, ok with { Status = LeaveStatus.Rejected },
                Array.Empty<LeaveRequest>(), Weekend).CanApprove);
        }

        [Fact]
        public void Leave_ValidateFlagsDuplicatesAndNegatives()
        {
            var errors = LeaveLogic.Validate(
                new[]
                {
                    new LeavePolicy("E1", LeaveType.Annual, 0m, -1m)
                },
                new[]
                {
                    new LeaveRequest("L1", "E1", LeaveType.Annual,
                        new DateOnly(2026, 12, 30),
                        new DateOnly(2026, 12, 28)),
                    new LeaveRequest("L1", "E1", LeaveType.Annual,
                        new DateOnly(2026, 12, 28),
                        new DateOnly(2026, 12, 28))
                });
            Assert.Equal(3, errors.Count);
        }

        // ---------- الرواتب: لا استقطاع مخترع ----------

        [Fact]
        public void Payroll_NoEnteredLinesMeansNoDeductionsInvented()
        {
            var slip = PayrollLogic.Calculate(new PayrollInput(
                "E1", "مهندس أ", "2026-12", 10_000m,
                Array.Empty<PayrollLine>()));

            Assert.Equal(10_000m, slip.GrossPay);
            Assert.Equal(0m, slip.TotalDeductions);
            Assert.Equal(10_000m, slip.NetPay);
            Assert.Equal(0m, slip.TotalEmployerCosts);
            Assert.Equal(10_000m, slip.TotalEmploymentCost);
            Assert.False(slip.HasNegativeNet);
        }

        [Fact]
        public void Payroll_OnlyEnteredLinesAffectNetAndEmployerCost()
        {
            var input = new PayrollInput(
                "E1", "مهندس أ", "2026-12", 10_000m,
                new[]
                {
                    PayrollLogic.Fixed("بدل مدخل",
                        PayrollLineKind.Earning, 1_500m),
                    PayrollLogic.Overtime("إضافي", 10m, 80m),
                    // نسبة وأساسها مدخلان صراحة، لا نسبة نظامية.
                    PayrollLogic.PercentOf("استقطاع مدخل بنسبة",
                        PayrollLineKind.Deduction, 11m, 10_000m),
                    PayrollLogic.Fixed("سلفة",
                        PayrollLineKind.Deduction, 500m),
                    PayrollLogic.PercentOf("تكلفة مكتب مدخلة",
                        PayrollLineKind.EmployerCost, 10m, 10_000m)
                });

            var slip = PayrollLogic.Calculate(input);

            Assert.Equal(2_300m, slip.TotalEarnings);
            Assert.Equal(12_300m, slip.GrossPay);
            Assert.Equal(1_600m, slip.TotalDeductions);
            Assert.Equal(10_700m, slip.NetPay);
            Assert.Equal(1_000m, slip.TotalEmployerCosts);
            Assert.Equal(13_300m, slip.TotalEmploymentCost);
            Assert.Empty(PayrollLogic.Validate(new[] { input }));
        }

        [Fact]
        public void Payroll_ExplicitRateHelpers()
        {
            Assert.Equal(800m,
                PayrollLogic.Overtime("إضافي", 10m, 80m).Amount);
            Assert.Equal(750m, PayrollLogic.OvertimeWithMultiplier(
                "إضافي", 10m, 50m, 1.5m).Amount);
            Assert.Equal(600m,
                PayrollLogic.UnpaidLeave("بدون أجر", 2m, 300m).Amount);
            // المقسّم قرار المكتب المدخل، لا ثابت في النظام.
            Assert.Equal(600m, PayrollLogic.UnpaidLeaveFromMonthly(
                "بدون أجر", 2m, 9_000m, divisorDays: 30m).Amount);
            Assert.Equal(818.18m, PayrollLogic.UnpaidLeaveFromMonthly(
                "بدون أجر", 2m, 9_000m, divisorDays: 22m).Amount);
            Assert.Equal(0m, PayrollLogic.UnpaidLeaveFromMonthly(
                "بدون أجر", 2m, 9_000m, divisorDays: 0m).Amount);
            Assert.Equal(6_000m,
                PayrollLogic.ProratedBaseSalary(12_000m, 15m, 30m));
            Assert.Equal(0m,
                PayrollLogic.ProratedBaseSalary(12_000m, 15m, 0m));
            Assert.Equal(333.30m, PayrollLogic.PercentOf(
                "بند", PayrollLineKind.Deduction, 10m, 3_333m).Amount);
        }

        [Fact]
        public void Payroll_NegativeNetIsShownNotClamped()
        {
            var input = new PayrollInput(
                "E1", "مهندس أ", "2026-12", 1_000m,
                new[]
                {
                    PayrollLogic.Fixed("سلفة كبيرة",
                        PayrollLineKind.Deduction, 1_500m)
                });
            var slip = PayrollLogic.Calculate(input);
            Assert.Equal(-500m, slip.NetPay);
            Assert.True(slip.HasNegativeNet);
            Assert.Contains(PayrollLogic.Validate(new[] { input }),
                e => e.Contains("سالبًا"));
        }

        [Fact]
        public void Payroll_RunSummaryTotalsAndAverage()
        {
            var slips = new[]
            {
                PayrollLogic.Calculate(new PayrollInput(
                    "E1", "أ", "2026-12", 10_000m,
                    new[]
                    {
                        PayrollLogic.Fixed("استقطاع",
                            PayrollLineKind.Deduction, 1_000m)
                    })),
                PayrollLogic.Calculate(new PayrollInput(
                    "E2", "ب", "2026-12", 6_000m,
                    Array.Empty<PayrollLine>()))
            };
            var run = PayrollLogic.SummarizeRun("2026-12", slips);
            Assert.Equal(2, run.EmployeeCount);
            Assert.Equal(16_000m, run.TotalGross);
            Assert.Equal(1_000m, run.TotalDeductions);
            Assert.Equal(15_000m, run.TotalNet);
            Assert.Equal(7_500m, run.AverageNet);
            Assert.Equal(0, run.NegativeNetCount);
            Assert.Null(PayrollLogic
                .SummarizeRun("2026-12", Array.Empty<Payslip>())
                .AverageNet);
        }

        [Fact]
        public void Payroll_ValidateFlagsMalformedLines()
        {
            var input = new PayrollInput(
                "E1", "مهندس أ", "2026-12", -5m,
                new[]
                {
                    // مبلغ ونسبة معًا.
                    new PayrollLine("مزدوج", PayrollLineKind.Deduction,
                        FixedAmount: 10m, Percent: 5m,
                        PercentBaseAmount: 100m),
                    // لا مبلغ ولا نسبة.
                    new PayrollLine("فارغ", PayrollLineKind.Earning),
                    // نسبة بلا أساس.
                    new PayrollLine("نسبة يتيمة",
                        PayrollLineKind.Deduction, Percent: 5m),
                    // نسبة فوق 100.
                    PayrollLogic.PercentOf("نسبة زائدة",
                        PayrollLineKind.Deduction, 120m, 100m),
                    // بند مكرر الاسم والنوع.
                    PayrollLogic.Fixed("بدل", PayrollLineKind.Earning, 1m),
                    PayrollLogic.Fixed("بدل", PayrollLineKind.Earning, 2m)
                });
            var errors = PayrollLogic.Validate(new[] { input, input });
            Assert.Contains(errors, e => e.Contains("مكرر للموظف"));
            Assert.Contains(errors, e => e.Contains("الأساسي"));
            Assert.Contains(errors, e => e.Contains("مزدوج"));
            Assert.Contains(errors, e => e.Contains("فارغ"));
            Assert.Contains(errors, e => e.Contains("نسبة يتيمة"));
            Assert.Contains(errors, e => e.Contains("بين صفر و100"));
            Assert.Contains(errors, e => e.Contains("بند مكرر"));
        }

        // ---------- جداول الساعات والاستغلال وتكلفة الساعة ----------

        private static EngineerCapacity Capacity() =>
            new("E1", "مهندس أ", CapacityHours: 160m,
                EmploymentCost: 16_000m);

        private static HrTimesheetEntry[] Entries() => new[]
        {
            new HrTimesheetEntry("T1", "E1", new DateOnly(2026, 12, 1),
                "P1", HrTimeCategory.Billable, 80m, BillingRate: 250m),
            new HrTimesheetEntry("T2", "E1", new DateOnly(2026, 12, 2),
                "P2", HrTimeCategory.Billable, 40m, BillingRate: 200m),
            new HrTimesheetEntry("T3", "E1", new DateOnly(2026, 12, 3),
                "P1", HrTimeCategory.ProjectNonBillable, 10m),
            new HrTimesheetEntry("T4", "E1", new DateOnly(2026, 12, 4),
                null, HrTimeCategory.Internal, 10m),
            new HrTimesheetEntry("T5", "E1", new DateOnly(2026, 12, 5),
                null, HrTimeCategory.Training, 8m),
            new HrTimesheetEntry("T6", "E1", new DateOnly(2026, 12, 6),
                null, HrTimeCategory.Leave, 8m),
            // مهندس آخر لا يدخل ملخص E1.
            new HrTimesheetEntry("T7", "E2", new DateOnly(2026, 12, 1),
                "P1", HrTimeCategory.Billable, 8m, BillingRate: 250m)
        };

        [Fact]
        public void Timesheet_UtilizationAndHourlyCostFromEnteredCapacity()
        {
            var summary = HrTimesheetLogic.SummarizeEngineer(
                Capacity(), Entries());

            Assert.Equal(156m, summary.LoggedHours);
            Assert.Equal(120m, summary.BillableHours);
            Assert.Equal(10m, summary.ProjectNonBillableHours);
            Assert.Equal(10m, summary.InternalHours);
            Assert.Equal(8m, summary.TrainingHours);
            Assert.Equal(8m, summary.LeaveHours);
            Assert.Equal(4m, summary.IdleHours);
            // الاستغلال مقابل الطاقة المدخلة 160، لا مقابل المسجل.
            Assert.Equal(75m, summary.UtilizationPercent);
            Assert.Equal(97.50m, summary.LoggedPercent);
            Assert.Equal(100m, summary.HourlyCostOnCapacity);
            Assert.Equal(133.33m, summary.CostPerBillableHour);
            Assert.Equal(28_000m, summary.BillableValue);
            Assert.Equal(12_000m, summary.MarginOnBillableValue);
        }

        [Fact]
        public void Timesheet_NoBillingRateMeansNoInventedValueOrMargin()
        {
            var entries = new[]
            {
                new HrTimesheetEntry("T1", "E1",
                    new DateOnly(2026, 12, 1), "P1",
                    HrTimeCategory.Billable, 40m)
            };
            var summary = HrTimesheetLogic.SummarizeEngineer(
                Capacity(), entries);
            Assert.Equal(0m, summary.BillableValue);
            Assert.Null(summary.MarginOnBillableValue);
            Assert.Equal(400m, summary.CostPerBillableHour);

            // بلا ساعات مفوترة: تكلفة الساعة المفوترة فارغة.
            var idle = HrTimesheetLogic.SummarizeEngineer(
                Capacity(), Array.Empty<HrTimesheetEntry>());
            Assert.Null(idle.CostPerBillableHour);
            Assert.Equal(0m, idle.UtilizationPercent);
            Assert.Equal(160m, idle.IdleHours);
        }

        [Fact]
        public void Timesheet_OverCapacityShowsNegativeIdle()
        {
            var entries = new[]
            {
                new HrTimesheetEntry("T1", "E1",
                    new DateOnly(2026, 12, 1), "P1",
                    HrTimeCategory.Billable, 100m),
                new HrTimesheetEntry("T2", "E1",
                    new DateOnly(2026, 12, 2), "P1",
                    HrTimeCategory.Billable, 80m)
            };
            var summary = HrTimesheetLogic.SummarizeEngineer(
                Capacity(), entries);
            Assert.Equal(-20m, summary.IdleHours);
            Assert.Equal(112.50m, summary.UtilizationPercent);
        }

        [Fact]
        public void Timesheet_AllocationSumsExactlyToEmploymentCost()
        {
            var capacity = new EngineerCapacity(
                "E1", "مهندس أ", 160m, EmploymentCost: 10_000m);
            var entries = new[]
            {
                new HrTimesheetEntry("T1", "E1",
                    new DateOnly(2026, 12, 1), "P1",
                    HrTimeCategory.Billable, 1m),
                new HrTimesheetEntry("T2", "E1",
                    new DateOnly(2026, 12, 2), "P2",
                    HrTimeCategory.Billable, 1m),
                new HrTimesheetEntry("T3", "E1",
                    new DateOnly(2026, 12, 3), "P3",
                    HrTimeCategory.Billable, 1m)
            };
            var allocations = HrTimesheetLogic.AllocateEmploymentCost(
                capacity, entries);
            Assert.Equal(3, allocations.Count);
            Assert.Equal(10_000m,
                allocations.Sum(a => a.AllocatedCost));
            // فرق التقريب 0.01 على أكبر حصة (الأولى عند التعادل).
            Assert.Equal(3_333.34m, allocations
                .Single(a => a.ProjectId == "P1").AllocatedCost);
            Assert.Equal(3_333.33m, allocations
                .Single(a => a.ProjectId == "P2").AllocatedCost);

            // ساعات بلا مشروع حصة مستقلة ظاهرة.
            var withInternal = entries.Concat(new[]
            {
                new HrTimesheetEntry("T4", "E1",
                    new DateOnly(2026, 12, 4), null,
                    HrTimeCategory.Internal, 1m)
            }).ToArray();
            var split = HrTimesheetLogic.AllocateEmploymentCost(
                capacity, withInternal);
            Assert.Equal(2_500m, split
                .Single(a => a.ProjectId
                    == HrTimesheetLogic.NoProjectKey).AllocatedCost);
            Assert.Equal(10_000m, split.Sum(a => a.AllocatedCost));

            Assert.Empty(HrTimesheetLogic.AllocateEmploymentCost(
                capacity, Array.Empty<HrTimesheetEntry>()));
        }

        [Fact]
        public void Timesheet_ProjectCostAndPeriodFilterAndOrdering()
        {
            Assert.Equal(9_000m, HrTimesheetLogic.ProjectHoursCost(
                Entries(), "E1", "P1", hourlyCost: 100m));

            var inPeriod = HrTimesheetLogic.InPeriod(
                Entries(), new DateOnly(2026, 12, 2),
                new DateOnly(2026, 12, 3));
            Assert.Equal(new[] { "T2", "T3" },
                inPeriod.Select(e => e.Id).ToArray());

            var all = HrTimesheetLogic.SummarizeAll(
                new[]
                {
                    Capacity(),
                    new EngineerCapacity("E2", "مهندس ب", 160m, 8_000m)
                },
                Entries());
            Assert.Equal("E1", all[0].EmployeeId);
            Assert.Equal("E2", all[1].EmployeeId);
        }

        [Fact]
        public void Timesheet_ValidateFlagsBadEntries()
        {
            var errors = HrTimesheetLogic.Validate(
                new[] { new EngineerCapacity("E1", "أ", 0m, -1m) },
                new[]
                {
                    // قابل للفوترة بلا مشروع.
                    new HrTimesheetEntry("T1", "E1",
                        new DateOnly(2026, 12, 1), null,
                        HrTimeCategory.Billable, 8m),
                    // سعر فوترة على غير المفوتر + يوم يتجاوز 24.
                    new HrTimesheetEntry("T2", "E1",
                        new DateOnly(2026, 12, 1), null,
                        HrTimeCategory.Internal, 20m, BillingRate: 100m),
                    new HrTimesheetEntry("T2", "E1",
                        new DateOnly(2026, 12, 2), "P1",
                        HrTimeCategory.Billable, 25m)
                });
            Assert.Contains(errors, e => e.Contains("طاقة المهندس"));
            Assert.Contains(errors, e => e.Contains("تكلفة التوظيف"));
            Assert.Contains(errors, e => e.Contains("تحتاج مشروعًا"));
            Assert.Contains(errors, e => e.Contains("سعر الفوترة"));
            Assert.Contains(errors, e => e.Contains("مكرر"));
            Assert.Contains(errors, e => e.Contains("بين صفر و24"));
            Assert.Contains(errors, e => e.Contains("تتجاوز 24 ساعة"));

            Assert.Empty(HrTimesheetLogic.Validate(
                new[] { Capacity() }, Entries()));
        }

        [Fact]
        public void Hr_PayrollCostFeedsHourlyCostWithoutInventedRates()
        {
            // ربط المسارين: تكلفة التوظيف من قسيمة باستقطاعات
            // مدخلة فقط، ثم تكلفة ساعة المهندس منها وطاقته المدخلة.
            var slip = PayrollLogic.Calculate(new PayrollInput(
                "E1", "مهندس أ", "2026-12", 12_000m,
                new[]
                {
                    PayrollLogic.Fixed("استقطاع مدخل",
                        PayrollLineKind.Deduction, 1_200m),
                    PayrollLogic.Fixed("تكلفة مكتب مدخلة",
                        PayrollLineKind.EmployerCost, 2_000m)
                }));
            Assert.Equal(10_800m, slip.NetPay);
            Assert.Equal(14_000m, slip.TotalEmploymentCost);

            var summary = HrTimesheetLogic.SummarizeEngineer(
                new EngineerCapacity("E1", "مهندس أ",
                    CapacityHours: 140m,
                    EmploymentCost: slip.TotalEmploymentCost),
                new[]
                {
                    new HrTimesheetEntry("T1", "E1",
                        new DateOnly(2026, 12, 1), "P1",
                        HrTimeCategory.Billable, 70m)
                });
            Assert.Equal(100m, summary.HourlyCostOnCapacity);
            Assert.Equal(200m, summary.CostPerBillableHour);
            Assert.Equal(50m, summary.UtilizationPercent);
        }
    }
}
