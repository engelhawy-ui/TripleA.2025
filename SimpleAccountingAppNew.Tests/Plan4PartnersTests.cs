using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Partners;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار الشركاء (18/20): رأس مال وجارٍ ومسحوبات
    /// وتوزيع ربح مرجح زمنيًا بدقة قرش. بيانات اصطناعية فقط،
    /// ومنطق نقي بلا قاعدة بيانات. الأرقام المتوقعة محسوبة
    /// يدويًا من تعريف الوزن (الأساس × الأيام) لا من الكود.
    /// </summary>
    public class Plan4PartnersTests
    {
        private static readonly Plan4Period January =
            new(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));

        private static readonly Plan4Partner[] TwoPartners =
        {
            new(1, "شريك أول"),
            new(2, "شريك ثانٍ")
        };

        private static DateOnly Jan(int day) => new(2026, 1, day);

        // ---------- كشف رأس المال والجاري ----------

        [Fact]
        public void Statement_SeparatesCapitalAndCurrent_AndReconciles()
        {
            var openings = new[]
            {
                new Plan4OpeningBalances(1, 90000m, 5000m)
            };
            var movements = new[]
            {
                // قبل الفترة: تُرحَّل إلى افتتاحي رأس المال.
                new Plan4CapitalMovement(
                    "cap-pre", 1, new DateOnly(2025, 12, 15),
                    Plan4CapitalMovementKind.Contribution, 10000m),
                new Plan4CapitalMovement(
                    "cap-in", 1, Jan(10),
                    Plan4CapitalMovementKind.Contribution, 20000m),
                new Plan4CapitalMovement(
                    "cap-out", 1, Jan(20),
                    Plan4CapitalMovementKind.ReturnOfCapital, 5000m),
                // بعد الفترة: خارج الكشف.
                new Plan4CapitalMovement(
                    "cap-after", 1, new DateOnly(2026, 2, 1),
                    Plan4CapitalMovementKind.Contribution, 777m)
            };
            var entries = new[]
            {
                new Plan4CurrentEntry(
                    "cur-pre", 1, new DateOnly(2025, 12, 31),
                    Plan4CurrentEntryKind.ProfitShare, 1000m),
                new Plan4CurrentEntry(
                    "profit", 1, Jan(31),
                    Plan4CurrentEntryKind.ProfitShare, 3000m),
                new Plan4CurrentEntry(
                    "loss", 1, Jan(31),
                    Plan4CurrentEntryKind.LossShare, 400m),
                new Plan4CurrentEntry(
                    "work", 1, Jan(31),
                    Plan4CurrentEntryKind.WorkCompensation, 1000m),
                new Plan4CurrentEntry(
                    "interest", 1, Jan(31),
                    Plan4CurrentEntryKind.InterestOnCapital, 500m),
                new Plan4CurrentEntry(
                    "draw", 1, Jan(12),
                    Plan4CurrentEntryKind.Drawings, 1200m),
                new Plan4CurrentEntry(
                    "goods", 1, Jan(13),
                    Plan4CurrentEntryKind.GoodsDrawn, 300m),
                new Plan4CurrentEntry(
                    "adj", 1, Jan(14),
                    Plan4CurrentEntryKind.Adjustment, -200m),
                new Plan4CurrentEntry(
                    "cur-after", 1, new DateOnly(2026, 2, 1),
                    Plan4CurrentEntryKind.ProfitShare, 999m)
            };

            var statements = Plan4PartnerLedger.BuildStatements(
                January, TwoPartners, openings, movements, entries);

            var first = statements[0];
            Assert.Equal(100000m, first.OpeningCapital);
            Assert.Equal(20000m, first.CapitalContributed);
            Assert.Equal(5000m, first.CapitalReturned);
            Assert.Equal(115000m, first.ClosingCapital);
            Assert.Equal(6000m, first.OpeningCurrent);
            Assert.Equal(3000m, first.ProfitCredited);
            Assert.Equal(400m, first.LossDebited);
            Assert.Equal(1000m, first.WorkCompensationCredited);
            Assert.Equal(500m, first.InterestOnCapitalCredited);
            Assert.Equal(1500m, first.TotalDrawings);
            Assert.Equal(-200m, first.AdjustmentsNet);
            // 6000+3000-400+1000+500-1200-300-200
            Assert.Equal(8400m, first.ClosingCurrent);
            Assert.Equal(123400m, first.TotalEquity);
            Assert.Equal(8400m, first.AvailableForDrawings);
            Assert.False(first.CurrentIsDebit);
            Assert.Equal(9, first.Lines.Count);
            Assert.Equal(115000m, first.Lines[^1].CapitalBalanceAfter);
            Assert.Equal(8400m, first.Lines[^1].CurrentBalanceAfter);

            var second = statements[1];
            Assert.Equal(0m, second.ClosingCapital);
            Assert.Equal(0m, second.ClosingCurrent);
            Assert.Empty(second.Lines);
        }

        [Fact]
        public void Statement_CapitalNeverNegative_ButSameDayNets()
        {
            var overReturn = new[]
            {
                new Plan4CapitalMovement(
                    "ret", 1, Jan(5),
                    Plan4CapitalMovementKind.ReturnOfCapital, 1500m)
            };
            Assert.Throws<ArgumentException>(() =>
                Plan4PartnerLedger.BuildStatements(
                    January, TwoPartners,
                    new[] { new Plan4OpeningBalances(1, 1000m, 0m) },
                    overReturn));

            var sameDay = new[]
            {
                new Plan4CapitalMovement(
                    "ret", 1, Jan(5),
                    Plan4CapitalMovementKind.ReturnOfCapital, 1500m),
                new Plan4CapitalMovement(
                    "in", 1, Jan(5),
                    Plan4CapitalMovementKind.Contribution, 1000m)
            };
            var statement = Plan4PartnerLedger.BuildStatements(
                January, TwoPartners,
                new[] { new Plan4OpeningBalances(1, 1000m, 0m) },
                sameDay)[0];
            Assert.Equal(500m, statement.ClosingCapital);
        }

        [Fact]
        public void BalancesAsOf_RespectDateAndSign()
        {
            var movements = new[]
            {
                new Plan4CapitalMovement(
                    "in", 1, Jan(10),
                    Plan4CapitalMovementKind.Contribution, 2000m)
            };
            var entries = new[]
            {
                new Plan4CurrentEntry(
                    "draw", 1, Jan(10),
                    Plan4CurrentEntryKind.Drawings, 300m)
            };

            Assert.Equal(1000m, Plan4PartnerLedger.CapitalBalanceAsOf(
                1, 1000m, movements, Jan(9)));
            Assert.Equal(3000m, Plan4PartnerLedger.CapitalBalanceAsOf(
                1, 1000m, movements, Jan(10)));
            Assert.Equal(-100m, Plan4PartnerLedger.CurrentBalanceAsOf(
                1, 200m, entries, Jan(10)));
        }

        [Fact]
        public void Validation_RejectsDuplicatesUnknownAndSubPenny()
        {
            Assert.Throws<ArgumentException>(() =>
                Plan4PartnerLedger.BuildStatements(
                    January,
                    new[] { new Plan4Partner(1, "أ"), new Plan4Partner(1, "ب") }));

            Assert.Throws<ArgumentException>(() =>
                Plan4PartnerLedger.BuildStatements(
                    January, TwoPartners, null,
                    new[]
                    {
                        new Plan4CapitalMovement(
                            "x", 99, Jan(2),
                            Plan4CapitalMovementKind.Contribution, 10m)
                    }));

            Assert.Throws<ArgumentException>(() =>
                Plan4PartnerLedger.BuildStatements(
                    January, TwoPartners, null, null,
                    new[]
                    {
                        new Plan4CurrentEntry(
                            "dup", 1, Jan(2),
                            Plan4CurrentEntryKind.Drawings, 10m),
                        new Plan4CurrentEntry(
                            "dup", 1, Jan(3),
                            Plan4CurrentEntryKind.Drawings, 10m)
                    }));

            // كسر أصغر من قرش لا يُقرَّب صامتًا.
            Assert.Throws<ArgumentException>(() =>
                Plan4PartnerLedger.BuildStatements(
                    January, TwoPartners, null, null,
                    new[]
                    {
                        new Plan4CurrentEntry(
                            "sub", 1, Jan(2),
                            Plan4CurrentEntryKind.Drawings, 10.001m)
                    }));

            // مقدار سالب لنوع إشارته من نوعه يُرفض.
            Assert.Throws<ArgumentException>(() =>
                Plan4PartnerLedger.BuildStatements(
                    January, TwoPartners, null, null,
                    new[]
                    {
                        new Plan4CurrentEntry(
                            "neg", 1, Jan(2),
                            Plan4CurrentEntryKind.Drawings, -10m)
                    }));
        }

        // ---------- المسحوبات ----------

        private static Plan4CurrentEntry[] DrawingsEntries() => new[]
        {
            new Plan4CurrentEntry(
                "d1", 1, Jan(5), Plan4CurrentEntryKind.Drawings, 2000m),
            new Plan4CurrentEntry(
                "g1", 1, Jan(20), Plan4CurrentEntryKind.GoodsDrawn, 500m),
            new Plan4CurrentEntry(
                "p1", 1, Jan(10), Plan4CurrentEntryKind.ProfitShare, 1000m)
        };

        [Fact]
        public void Drawings_WithinBalanceAndLimit_Allowed()
        {
            // الجاري قبل: 10000-2000-500+1000 = 8500،
            // مسحوبات الشهر قبل: 2500، الحد 5000.
            var decision = Plan4PartnerLedger.EvaluateDrawings(
                1, 2500m, Jan(25), Jan(31),
                openingCurrent: 10000m,
                currentEntries: DrawingsEntries(),
                policy: new Plan4DrawingsPolicy(MonthlyLimit: 5000m));

            Assert.True(decision.IsAllowed);
            Assert.Equal(8500m, decision.CurrentBalanceBefore);
            Assert.Equal(6000m, decision.CurrentBalanceAfter);
            Assert.Equal(2500m, decision.DrawnInMonthBefore);
            Assert.Equal(5000m, decision.DrawnInMonthAfter);
            Assert.Equal(0m, decision.MonthlyLimitRemainingAfter);
            Assert.Empty(decision.Errors);
            Assert.Empty(decision.Warnings);
        }

        [Fact]
        public void Drawings_ExceedingMonthlyLimit_BlockedUnlessPolicyAllows()
        {
            var blocked = Plan4PartnerLedger.EvaluateDrawings(
                1, 3000m, Jan(25), Jan(31),
                openingCurrent: 10000m,
                currentEntries: DrawingsEntries(),
                policy: new Plan4DrawingsPolicy(MonthlyLimit: 5000m));
            Assert.False(blocked.IsAllowed);
            Assert.Equal(5500m, blocked.DrawnInMonthAfter);
            Assert.Contains(blocked.Errors, e => e.Contains("الحد الشهري"));

            var allowed = Plan4PartnerLedger.EvaluateDrawings(
                1, 3000m, Jan(25), Jan(31),
                openingCurrent: 10000m,
                currentEntries: DrawingsEntries(),
                policy: new Plan4DrawingsPolicy(
                    MonthlyLimit: 5000m, AllowExceedMonthlyLimit: true));
            Assert.True(allowed.IsAllowed);
            Assert.Contains(allowed.Warnings, w => w.Contains("الحد الشهري"));
        }

        [Fact]
        public void Drawings_OverdrawingCurrent_BlockedUnlessPolicyAllows()
        {
            var blocked = Plan4PartnerLedger.EvaluateDrawings(
                1, 9000m, Jan(25), Jan(31),
                openingCurrent: 10000m,
                currentEntries: DrawingsEntries());
            Assert.False(blocked.IsAllowed);
            Assert.Equal(-500m, blocked.CurrentBalanceAfter);
            Assert.Contains(blocked.Errors, e => e.Contains("مدينًا"));

            var allowed = Plan4PartnerLedger.EvaluateDrawings(
                1, 9000m, Jan(25), Jan(31),
                openingCurrent: 10000m,
                currentEntries: DrawingsEntries(),
                policy: new Plan4DrawingsPolicy(
                    AllowCurrentOverdraw: true));
            Assert.True(allowed.IsAllowed);
            Assert.Contains(allowed.Warnings, w => w.Contains("مدينًا"));
        }

        [Fact]
        public void Drawings_FutureDate_Blocked()
        {
            var decision = Plan4PartnerLedger.EvaluateDrawings(
                1, 100m, new DateOnly(2026, 2, 1), Jan(31),
                openingCurrent: 10000m);
            Assert.False(decision.IsAllowed);
            Assert.Contains(decision.Errors, e => e.Contains("مستقبلي"));
        }

        // ---------- التوزيع المرجح زمنيًا ----------

        [Fact]
        public void Distribute_CapitalTimeWeighted_MidPeriodEntryCountsFromItsDay()
        {
            // شريك 1: 100000 × 31 يومًا = 3,100,000 جنيه-يوم.
            // شريك 2: دخل 60000 في 16 يناير × 16 يومًا = 960,000.
            // ربح 40600 على مجموع 4,060,000 => 31000 و9600 تمامًا.
            var result = Plan4TimeWeightedDistribution.Distribute(
                40600m, January, TwoPartners,
                Plan4ProfitWeightBasis.CapitalTimeWeighted,
                openingBalances: new[]
                {
                    new Plan4OpeningBalances(1, 100000m, 0m)
                },
                capitalMovements: new[]
                {
                    new Plan4CapitalMovement(
                        "in2", 2, Jan(16),
                        Plan4CapitalMovementKind.Contribution, 60000m)
                });

            Assert.True(result.IsFullyAllocated);
            Assert.Equal(4060000m, result.TotalWeight);
            Assert.Equal(40600m, result.TotalAllocated);
            Assert.Equal(3100000m, result.Lines[0].Weight);
            Assert.Equal(960000m, result.Lines[1].Weight);
            Assert.Equal(31000m, result.Lines[0].AllocatedAmount);
            Assert.Equal(9600m, result.Lines[1].AllocatedAmount);
            Assert.Equal(76.354680m, result.Lines[0].WeightPercent);
            Assert.Equal(23.645320m, result.Lines[1].WeightPercent);
            Assert.Equal(960000m / 31m, result.Lines[1].AverageBasisAmount);

            Assert.Equal(2, result.Segments.Count);
            Assert.Equal(15, result.Segments[0].Days);
            Assert.Equal(16, result.Segments[1].Days);
            Assert.Equal(0m, result.Segments[0].Weights[1].BasisAmount);
            Assert.Equal(60000m, result.Segments[1].Weights[1].BasisAmount);
        }

        [Fact]
        public void Distribute_CapitalReturnMidPeriod_ReducesWeightFromItsDay()
        {
            var period = new Plan4Period(Jan(1), Jan(30));
            // شريك 1: 90000×10 + 60000×20 = 2,100,000.
            // شريك 2: 70000×30 = 2,100,000. تساوٍ => نصفان.
            var result = Plan4TimeWeightedDistribution.Distribute(
                1000m, period, TwoPartners,
                Plan4ProfitWeightBasis.CapitalTimeWeighted,
                openingBalances: new[]
                {
                    new Plan4OpeningBalances(1, 90000m, 0m),
                    new Plan4OpeningBalances(2, 70000m, 0m)
                },
                capitalMovements: new[]
                {
                    new Plan4CapitalMovement(
                        "ret1", 1, Jan(11),
                        Plan4CapitalMovementKind.ReturnOfCapital, 30000m)
                });

            Assert.Equal(2100000m, result.Lines[0].Weight);
            Assert.Equal(2100000m, result.Lines[1].Weight);
            Assert.Equal(500m, result.Lines[0].AllocatedAmount);
            Assert.Equal(500m, result.Lines[1].AllocatedAmount);
        }

        [Fact]
        public void Distribute_ShareTimeWeighted_AndPennyByLargestRemainder()
        {
            var period = new Plan4Period(Jan(1), Jan(10));
            // شريك 1: 60 سهمًا × 10 = 600. شريك 2: 40 × 5 = 200.
            // ربح 800.01: الدقيق 600.0075 و200.0025، القرش
            // الباقي لأكبر كسر (شريك 1).
            var result = Plan4TimeWeightedDistribution.Distribute(
                800.01m, period, TwoPartners,
                Plan4ProfitWeightBasis.ShareTimeWeighted,
                shareSlices: new[]
                {
                    new Plan4ShareSlice(1, 60m, Jan(1)),
                    new Plan4ShareSlice(2, 40m, Jan(6))
                });

            Assert.Equal(600m, result.Lines[0].Weight);
            Assert.Equal(200m, result.Lines[1].Weight);
            Assert.Equal(600.01m, result.Lines[0].AllocatedAmount);
            Assert.Equal(200.00m, result.Lines[1].AllocatedAmount);
            Assert.Equal(800.01m, result.TotalAllocated);
        }

        [Fact]
        public void Distribute_PennyTieBreaksBySmallerPartnerId()
        {
            var partners = new[]
            {
                new Plan4Partner(3, "ثالث"),
                new Plan4Partner(1, "أول"),
                new Plan4Partner(2, "ثانٍ")
            };
            var slices = partners
                .Select(p => new Plan4ShareSlice(p.PartnerId, 1m, Jan(1)))
                .ToArray();

            var result = Plan4TimeWeightedDistribution.Distribute(
                100m, January, partners,
                Plan4ProfitWeightBasis.ShareTimeWeighted,
                shareSlices: slices);

            Assert.Equal(new[] { 1, 2, 3 },
                result.Lines.Select(l => l.PartnerId).ToArray());
            Assert.Equal(33.34m, result.Lines[0].AllocatedAmount);
            Assert.Equal(33.33m, result.Lines[1].AllocatedAmount);
            Assert.Equal(33.33m, result.Lines[2].AllocatedAmount);
            Assert.Equal(100m, result.TotalAllocated);
        }

        [Fact]
        public void Distribute_LossAllocatedSignedAndPennyExact()
        {
            var partners = new[]
            {
                new Plan4Partner(1, "أول"),
                new Plan4Partner(2, "ثانٍ"),
                new Plan4Partner(3, "ثالث")
            };
            var slices = partners
                .Select(p => new Plan4ShareSlice(p.PartnerId, 1m, Jan(1)))
                .ToArray();

            var result = Plan4TimeWeightedDistribution.Distribute(
                -100m, January, partners,
                Plan4ProfitWeightBasis.ShareTimeWeighted,
                shareSlices: slices);

            Assert.Equal(-33.34m, result.Lines[0].AllocatedAmount);
            Assert.Equal(-33.33m, result.Lines[1].AllocatedAmount);
            Assert.Equal(-33.33m, result.Lines[2].AllocatedAmount);
            Assert.Equal(-100m, result.TotalAllocated);
            Assert.Contains(result.Warnings, w => w.Contains("خسارة"));
        }

        [Fact]
        public void Distribute_ZeroWeight_LeavesAmountUndistributedDeclared()
        {
            var result = Plan4TimeWeightedDistribution.Distribute(
                5000m, January, TwoPartners,
                Plan4ProfitWeightBasis.CapitalTimeWeighted);

            Assert.False(result.IsFullyAllocated);
            Assert.Equal(0m, result.TotalAllocated);
            Assert.Equal(5000m, result.Undistributed);
            Assert.All(result.Lines,
                l => Assert.Equal(0m, l.AllocatedAmount));
            Assert.NotEmpty(result.Warnings);

            Assert.Throws<InvalidOperationException>(() =>
                Plan4TimeWeightedDistribution.ToCurrentEntries(
                    result, Jan(31), "dist-jan"));
        }

        [Fact]
        public void Distribute_RejectsOverlappingSharesAndSubPennyProfit()
        {
            Assert.Throws<ArgumentException>(() =>
                Plan4TimeWeightedDistribution.Distribute(
                    100m, January, TwoPartners,
                    Plan4ProfitWeightBasis.ShareTimeWeighted,
                    shareSlices: new[]
                    {
                        new Plan4ShareSlice(1, 50m, Jan(1)),
                        new Plan4ShareSlice(1, 60m, Jan(15))
                    }));

            Assert.Throws<ArgumentException>(() =>
                Plan4TimeWeightedDistribution.Distribute(
                    100.001m, January, TwoPartners,
                    Plan4ProfitWeightBasis.ShareTimeWeighted,
                    shareSlices: new[]
                    {
                        new Plan4ShareSlice(1, 50m, Jan(1))
                    }));
        }

        [Fact]
        public void Distribute_PrePeriodCapitalMovement_RollsIntoPeriod()
        {
            // افتتاحي قبل أقدم حركة صفر، مساهمة ديسمبر 31000
            // تبقى يناير كله: وزن 31000×31، ربح 3100 كله له.
            var result = Plan4TimeWeightedDistribution.Distribute(
                3100m, January, TwoPartners,
                Plan4ProfitWeightBasis.CapitalTimeWeighted,
                capitalMovements: new[]
                {
                    new Plan4CapitalMovement(
                        "pre", 1, new DateOnly(2025, 12, 20),
                        Plan4CapitalMovementKind.Contribution, 31000m)
                });

            Assert.Equal(961000m, result.Lines[0].Weight);
            Assert.Equal(3100m, result.Lines[0].AllocatedAmount);
            Assert.Equal(0m, result.Lines[1].AllocatedAmount);
            Assert.Single(result.Segments);
        }

        // ---------- فائدة رأس المال والاعتمادات ----------

        [Fact]
        public void InterestOnCapital_CapitalDaysOver365_RoundedPerLine()
        {
            // 365000 × 31 يومًا × 10% ÷ 36500 = 3100 تمامًا.
            // 100000 × 31 × 7.5% ÷ 36500 = 636.9863... => 636.99
            // في حساب منفصل حتى لا تختلط النسبتان.
            var exact = Plan4TimeWeightedDistribution
                .CalculateInterestOnCapital(
                    January, TwoPartners, 10m,
                    openingBalances: new[]
                    {
                        new Plan4OpeningBalances(1, 365000m, 0m)
                    });
            Assert.Equal(11315000m, exact.Lines[0].CapitalDays);
            Assert.Equal(365000m, exact.Lines[0].AverageCapital);
            Assert.Equal(3100m, exact.Lines[0].InterestAmount);
            Assert.Equal(0m, exact.Lines[1].InterestAmount);
            Assert.Equal(3100m, exact.TotalInterest);

            var rounded = Plan4TimeWeightedDistribution
                .CalculateInterestOnCapital(
                    January, TwoPartners, 7.5m,
                    openingBalances: new[]
                    {
                        new Plan4OpeningBalances(1, 100000m, 0m)
                    });
            Assert.Equal(636.99m, rounded.Lines[0].InterestAmount);
            Assert.Equal(636.99m, rounded.TotalInterest);
        }

        [Fact]
        public void Appropriations_WorkInterestThenResidual_SumsToProfit()
        {
            // ربح 50000، مقابل عمل شريك 1 = 5000، فائدة 10%
            // على رأس ماله 365000 في يناير = 3100، الباقي
            // 41900 بأسهم متساوية => 20950 لكل شريك.
            var result = Plan4TimeWeightedDistribution
                .DistributeWithAppropriations(
                    50000m, January, TwoPartners,
                    Plan4ProfitWeightBasis.ShareTimeWeighted,
                    openingBalances: new[]
                    {
                        new Plan4OpeningBalances(1, 365000m, 0m)
                    },
                    shareSlices: new[]
                    {
                        new Plan4ShareSlice(1, 50m, Jan(1)),
                        new Plan4ShareSlice(2, 50m, Jan(1))
                    },
                    workCompensationByPartner:
                        new Dictionary<int, decimal> { [1] = 5000m },
                    interestOnCapitalRatePercent: 10m);

            Assert.Equal(5000m, result.TotalWorkCompensation);
            Assert.Equal(3100m, result.TotalInterestOnCapital);
            Assert.Equal(41900m, result.ResidualProfit);
            Assert.Equal(29050m, result.Lines[0].TotalCreditedToCurrent);
            Assert.Equal(20950m, result.Lines[1].TotalCreditedToCurrent);
            Assert.Equal(50000m, result.TotalCreditedToCurrent);
        }

        [Fact]
        public void Appropriations_ExceedingProfit_ResidualLossDeclared()
        {
            // ربح 1000 ومقابل عمل 1500 => باقٍ -500 بأسهم
            // متساوية => -250 لكل شريك، والمجموع يبقى 1000.
            var result = Plan4TimeWeightedDistribution
                .DistributeWithAppropriations(
                    1000m, January, TwoPartners,
                    Plan4ProfitWeightBasis.ShareTimeWeighted,
                    shareSlices: new[]
                    {
                        new Plan4ShareSlice(1, 50m, Jan(1)),
                        new Plan4ShareSlice(2, 50m, Jan(1))
                    },
                    workCompensationByPartner:
                        new Dictionary<int, decimal> { [1] = 1500m });

            Assert.Equal(-500m, result.ResidualProfit);
            Assert.Equal(1250m, result.Lines[0].TotalCreditedToCurrent);
            Assert.Equal(-250m, result.Lines[1].TotalCreditedToCurrent);
            Assert.Equal(1000m, result.TotalCreditedToCurrent);
            Assert.Contains(result.Warnings, w => w.Contains("تجاوزت الربح"));
        }

        // ---------- قيود الجاري من التوزيع ----------

        [Fact]
        public void ToCurrentEntries_ProfitLossAndZero_ThenStatementAgrees()
        {
            var distribution = Plan4TimeWeightedDistribution.Distribute(
                -100m, January, TwoPartners,
                Plan4ProfitWeightBasis.ShareTimeWeighted,
                shareSlices: new[]
                {
                    new Plan4ShareSlice(1, 75m, Jan(1)),
                    new Plan4ShareSlice(2, 25m, Jan(1))
                });

            var entries = Plan4TimeWeightedDistribution.ToCurrentEntries(
                distribution, Jan(31), "dist-jan");
            Assert.Equal(2, entries.Count);
            Assert.All(entries, e => Assert.Equal(
                Plan4CurrentEntryKind.LossShare, e.Kind));
            Assert.Equal(75m, entries[0].Amount);
            Assert.Equal(25m, entries[1].Amount);
            Assert.Equal("dist-jan-1-profit", entries[0].Id);

            var statements = Plan4PartnerLedger.BuildStatements(
                January, TwoPartners, currentEntries: entries);
            Assert.Equal(-75m, statements[0].ClosingCurrent);
            Assert.Equal(-25m, statements[1].ClosingCurrent);
            Assert.True(statements[0].CurrentIsDebit);

            Assert.Throws<ArgumentException>(() =>
                Plan4TimeWeightedDistribution.ToCurrentEntries(
                    distribution, Jan(15), "dist-jan"));
        }

        [Fact]
        public void ToCurrentEntries_Appropriation_KeepsKindsSeparate()
        {
            var appropriation = Plan4TimeWeightedDistribution
                .DistributeWithAppropriations(
                    50000m, January, TwoPartners,
                    Plan4ProfitWeightBasis.ShareTimeWeighted,
                    openingBalances: new[]
                    {
                        new Plan4OpeningBalances(1, 365000m, 0m)
                    },
                    shareSlices: new[]
                    {
                        new Plan4ShareSlice(1, 50m, Jan(1)),
                        new Plan4ShareSlice(2, 50m, Jan(1))
                    },
                    workCompensationByPartner:
                        new Dictionary<int, decimal> { [1] = 5000m },
                    interestOnCapitalRatePercent: 10m);

            var entries = Plan4TimeWeightedDistribution.ToCurrentEntries(
                appropriation, Jan(31), "appr-jan");

            // شريك 1: عمل + فائدة + باقٍ، شريك 2: باقٍ فقط.
            Assert.Equal(4, entries.Count);
            Assert.Equal(50000m, entries.Sum(e => e.SignedAmount));
            Assert.Contains(entries, e =>
                e.Kind == Plan4CurrentEntryKind.WorkCompensation
                && e.Amount == 5000m);
            Assert.Contains(entries, e =>
                e.Kind == Plan4CurrentEntryKind.InterestOnCapital
                && e.Amount == 3100m);
        }
    }
}
