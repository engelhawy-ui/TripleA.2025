using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Models.OwnersUnion;
using SimpleAccountingAppNew.Services.OwnersUnion;
using SimpleAccountingAppNew.Services.Plan4.OwnersUnion;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 — موجة 4: محوّل بيانات اتحاد الملاك القائمة
    /// لقسم خطة 4 قراءة فقط. بيانات اصطناعية فقط: سداد باقٍ
    /// على سطر مطالبته نفسه بلا إعادة توزيع، كل المبالغ
    /// تشغيلًا لعدم وجود تصنيف صناديق قائم، مطابقة كاملة
    /// لملخص الاتحاد القائم، ورفض صريح لأي بيانات تجعل
    /// التحويل غامضًا أو مشوِّهًا.
    /// </summary>
    public class Plan4OwnersAdapterTests
    {
        private static readonly DateTime AsOf = new(2027, 3, 15);

        private static OwnersAssociation Association() => new()
        {
            Id = 7,
            Name = "اتحاد عمارة النور",
            DefaultBasis = OwnersUnionConstants.BasisAreaCoefficient,
            IsActive = true
        };

        private static List<OwnersUnit> Units() => new()
        {
            new OwnersUnit
            {
                Id = 11, AssociationId = 7, UnitCode = "101",
                Floor = "1", AreaSqm = 100m, Coefficient = 1m,
                OwnerName = "  مالك أول  ",
                Status = OwnersUnionConstants.UnitOwned,
                ParticipatesInCharges = true
            },
            new OwnersUnit
            {
                Id = 12, AssociationId = 7, UnitCode = "102",
                Floor = "1", AreaSqm = 80m, Coefficient = 0.5m,
                OwnerName = "مالك ثانٍ",
                Status = OwnersUnionConstants.UnitOwned,
                ParticipatesInCharges = true
            },
            new OwnersUnit
            {
                Id = 13, AssociationId = 7, UnitCode = "103",
                Floor = "2", AreaSqm = 90m, Coefficient = 1m,
                OwnerName = null, SalePrice = 900000m,
                Status = OwnersUnionConstants.UnitAvailable,
                ParticipatesInCharges = false
            }
        };

        private static OwnersChargeLine Line(
            int id, int chargeId, int unitId, decimal amount,
            params OwnersPayment[] payments) => new()
            {
                Id = id, ChargeId = chargeId, UnitId = unitId,
                WeightSnapshot = 1m, AreaSnapshot = 100m,
                Amount = amount,
                Payments = payments.ToList()
            };

        private static OwnersPayment Payment(
            int id, int lineId, decimal amount, DateTime paidAt,
            string? method = null, string? reference = null) => new()
            {
                Id = id, ChargeLineId = lineId, Amount = amount,
                PaidAt = paidAt, Method = method, Reference = reference
            };

        private static List<OwnersCharge> Charges() => new()
        {
            new OwnersCharge
            {
                Id = 21, AssociationId = 7, Title = "صيانة",
                PeriodLabel = "يناير 2027", TotalAmount = 1400m,
                Basis = OwnersUnionConstants.BasisAreaCoefficient,
                DueDate = new DateTime(2027, 1, 10),
                IssuedAtUtc = new DateTime(2026, 12, 20),
                Status = OwnersUnionConstants.ChargeIssued,
                Lines = new List<OwnersChargeLine>
                {
                    Line(211, 21, 11, 1000m,
                        Payment(311, 211, 400m,
                            new DateTime(2027, 1, 5),
                            "تحويل", "REF-1"),
                        Payment(312, 211, 600m,
                            new DateTime(2027, 1, 9), "نقدي")),
                    Line(212, 21, 12, 400m)
                }
            },
            new OwnersCharge
            {
                Id = 22, AssociationId = 7, Title = "صيانة",
                PeriodLabel = "فبراير 2027", TotalAmount = 700m,
                Basis = OwnersUnionConstants.BasisAreaCoefficient,
                DueDate = new DateTime(2027, 2, 10),
                IssuedAtUtc = new DateTime(2027, 1, 20),
                Status = OwnersUnionConstants.ChargeIssued,
                Lines = new List<OwnersChargeLine>
                {
                    Line(221, 22, 11, 500m,
                        Payment(313, 221, 500m,
                            new DateTime(2027, 2, 1), "تحويل")),
                    // سداد فبراير لوحدة عليها يناير غير مسدد:
                    // يجب أن يبقى على فبراير لا ينتقل ليناير
                    Line(222, 22, 12, 200m,
                        Payment(314, 222, 200m,
                            new DateTime(2027, 2, 2), "نقدي"))
                }
            },
            new OwnersCharge
            {
                Id = 23, AssociationId = 7, Title = "دفعة ملغاة",
                TotalAmount = 300m,
                Basis = OwnersUnionConstants.BasisFixed,
                DueDate = new DateTime(2027, 3, 1),
                IssuedAtUtc = new DateTime(2027, 2, 1),
                Status = OwnersUnionConstants.ChargeCancelled,
                CancelReason = "أُلغيت بقرار",
                Lines = new List<OwnersChargeLine>
                {
                    Line(231, 23, 11, 300m)
                }
            }
        };

        private static List<OwnersFeePlan> FeePlans() => new()
        {
            new OwnersFeePlan
            {
                Id = 51, AssociationId = 7, Title = "صيانة شهرية",
                AmountPerPeriod = 1400m,
                Basis = OwnersUnionConstants.BasisAreaCoefficient,
                Frequency = OwnersUnionConstants.FrequencyMonthly,
                FirstDueDate = new DateTime(2027, 1, 10),
                GeneratedCount = 2, IsActive = true
            },
            new OwnersFeePlan
            {
                Id = 52, AssociationId = 7, Title = "احتياطي سنوي",
                AmountPerPeriod = 12000m,
                Basis = OwnersUnionConstants.BasisFixed,
                Frequency = OwnersUnionConstants.FrequencyAnnual,
                FirstDueDate = new DateTime(2027, 6, 1),
                GeneratedCount = 0, IsActive = false
            }
        };

        private static List<OwnersExpense> Expenses() => new()
        {
            new OwnersExpense
            {
                Id = 41, AssociationId = 7, Category = "نظافة",
                Title = "نظافة شهرية", Amount = 300m,
                ExpenseDate = new DateTime(2027, 1, 15),
                Reference = "EXP-1",
                Status = OwnersUnionConstants.ExpenseRecorded
            },
            new OwnersExpense
            {
                Id = 42, AssociationId = 7, Category = "أسانسير",
                Title = "صيانة أسانسير", Amount = 2000m,
                ExpenseDate = new DateTime(2027, 2, 5),
                Status = OwnersUnionConstants.ExpenseRecorded
            },
            new OwnersExpense
            {
                Id = 43, AssociationId = 7, Category = "إصلاحات",
                Title = "إصلاح مكرر", Amount = 999m,
                ExpenseDate = new DateTime(2027, 1, 20),
                Status = OwnersUnionConstants.ExpenseCancelled,
                CancelReason = "فاتورة مكررة"
            }
        };

        private static OwnersOperationalSectionSnapshot Adapt(
            OwnersAssociation? association = null,
            List<OwnersUnit>? units = null,
            List<OwnersCharge>? charges = null,
            List<OwnersFeePlan>? feePlans = null,
            List<OwnersExpense>? expenses = null,
            DateTime? asOf = null) =>
            OwnersOperationalAdapter.ToSectionSnapshot(
                association ?? Association(),
                units ?? Units(),
                charges ?? Charges(),
                feePlans ?? FeePlans(),
                expenses ?? Expenses(),
                asOf ?? AsOf);

        // ---------- التحويل الكامل الأمين ----------
        [Fact]
        public void Adapt_ConvertsOperationalData_Faithfully()
        {
            var snapshot = Adapt();

            Assert.Equal(7, snapshot.AssociationId);
            Assert.Equal("اتحاد عمارة النور", snapshot.AssociationName);
            Assert.Equal(AsOf, snapshot.AsOf);
            Assert.Equal(new[] { "101", "102", "103" },
                snapshot.Units.Select(u => u.UnitCode).ToArray());
            Assert.Equal("101 — مالك أول", snapshot.UnitLabels["U-11"]);
            Assert.Equal("103", snapshot.UnitLabels["U-13"]);
            Assert.Equal(new[] { 100m, 40m, 90m },
                snapshot.Members.Select(m => m.VotingWeight).ToArray());
            Assert.All(snapshot.Members,
                m => Assert.True(m.IsEligibleToVote));

            // كل سطر مطالبة وحدة، وكلها تشغيل لعدم التصنيف
            Assert.Equal(5, snapshot.Claims.Count);
            Assert.All(snapshot.Claims, c => Assert.Equal(
                OwnersFundKind.Operating, c.FundKind));
            var january102 = snapshot.Claims
                .Single(c => c.ClaimId == "C21-L212");
            Assert.Equal(OwnersClaimStatus.Open, january102.Status);
            Assert.Equal(400m, january102.Remaining);
            // سداد فبراير لم يُعد توزيعه على يناير الأقدم
            var february102 = snapshot.Claims
                .Single(c => c.ClaimId == "C22-L222");
            Assert.Equal(OwnersClaimStatus.Paid, february102.Status);
            Assert.Equal(200m, february102.Allocated);
            var cancelled = snapshot.Claims
                .Single(c => c.ClaimId == "C23-L231");
            Assert.Equal(OwnersClaimStatus.Cancelled, cancelled.Status);
            Assert.Equal("أُلغيت بقرار", cancelled.CancelReason);
            Assert.Equal("صيانة — يناير 2027",
                snapshot.Claims
                    .Single(c => c.ClaimId == "C21-L211").Title);

            // السدادات بمعرّفات مصدرية، بلا دفع مقدم مخترع
            Assert.Equal(4, snapshot.Receipts.Count);
            var first = snapshot.Receipts[0];
            Assert.Equal("PAY-311", first.Number);
            Assert.Equal(311, first.Sequence);
            Assert.Equal("U-11", first.UnitId);
            Assert.Equal(0m, first.AdvanceOriginalAmount);
            Assert.Equal("C21-L211",
                Assert.Single(first.Allocations).ClaimId);
            Assert.Equal(1700m, snapshot.Receipts.Sum(r => r.Amount));

            // المصروف الملغي ظاهر وحده خارج الصندوق
            Assert.Equal(2, snapshot.Expenses.Count);
            Assert.Equal(2300m, snapshot.Expenses.Sum(e => e.Amount));
            var cancelledExpense =
                Assert.Single(snapshot.CancelledExpenses);
            Assert.Equal(999m, cancelledExpense.Amount);
            Assert.Equal("فاتورة مكررة",
                cancelledExpense.CancelReason);

            // رصيد سالب كما هو، والاحتياطي/الوديعة صفر غير مصنّف
            var operating = snapshot.FundBalances
                .Single(b => b.FundKind == OwnersFundKind.Operating);
            Assert.Equal(0m, operating.OpeningBalance);
            Assert.Equal(1700m, operating.ReceiptsIn);
            Assert.Equal(2300m, operating.ExpensesOut);
            Assert.Equal(-600m, operating.Balance);
            Assert.All(snapshot.FundBalances
                    .Where(b => b.FundKind != OwnersFundKind.Operating),
                b => Assert.Equal(0m, b.Balance));

            var position102 = snapshot.UnitPositions
                .Single(p => p.UnitId == "U-12");
            Assert.Equal(600m, position102.TotalCharged);
            Assert.Equal(200m, position102.TotalAllocated);
            Assert.Equal(400m, position102.TotalRemaining);
            Assert.Equal(400m, position102.TotalOverdue);
            Assert.Equal(0m, snapshot.UnitPositions
                .Single(p => p.UnitId == "U-13").TotalCharged);

            // يناير مستحق منذ 64 يومًا في 15 مارس
            Assert.Equal(400m, snapshot.Arrears.TotalRemaining);
            Assert.Equal(400m, snapshot.Arrears.TotalOverdue);
            Assert.Equal(400m, snapshot.Arrears.Totals.Days61To90);
            Assert.Equal("U-12",
                Assert.Single(snapshot.Arrears.Rows).UnitId);

            // خطط الرسوم بمواعيد منطق الاتحاد القائم نفسه
            var monthly = snapshot.FeePlans[0];
            Assert.Equal(51, monthly.FeePlanId);
            Assert.Equal(new DateTime(2027, 3, 10),
                monthly.NextDueDate);
            Assert.Equal(1, monthly.DueOccurrenceCount);
            var annual = snapshot.FeePlans[1];
            Assert.False(annual.IsActive);
            Assert.Equal(0, annual.DueOccurrenceCount);

            Assert.Contains(snapshot.Notes,
                n => n.Contains("صندوق التشغيل"));
            Assert.Contains(snapshot.Notes,
                n => n.Contains("لا اجتماعات"));
            Assert.Contains(snapshot.Notes,
                n => n.Contains("PAY-"));
        }

        [Fact]
        public void Adapt_SummaryMatchesOperationalSummaryExactly()
        {
            var association = Association();
            var units = Units();
            var charges = Charges();
            var expenses = Expenses();
            var expected = OwnersUnionLogic.BuildSummary(
                association, units, charges, expenses, AsOf);

            var snapshot = Adapt(association, units, charges,
                expenses: expenses);

            Assert.Equal(expected, snapshot.Summary);
            Assert.Equal(2100m, snapshot.Summary.TotalCharged);
            Assert.Equal(1700m, snapshot.Summary.TotalCollected);
            Assert.Equal(400m, snapshot.Summary.TotalRemaining);
            Assert.Equal(-600m, snapshot.Summary.FundBalance);
            Assert.Equal(snapshot.Summary.TotalCollected,
                snapshot.Receipts.Sum(r => r.Amount));
            Assert.Equal(snapshot.Summary.TotalExpenses,
                snapshot.Expenses.Sum(e => e.Amount));
        }

        [Fact]
        public void Adapt_EmptyAssociation_IsHonestZeroes()
        {
            var snapshot = Adapt(
                units: new List<OwnersUnit>(),
                charges: new List<OwnersCharge>(),
                feePlans: new List<OwnersFeePlan>(),
                expenses: new List<OwnersExpense>());

            Assert.Empty(snapshot.Units);
            Assert.Empty(snapshot.Members);
            Assert.Empty(snapshot.Claims);
            Assert.Empty(snapshot.Receipts);
            Assert.Equal(3, snapshot.FundBalances.Count);
            Assert.All(snapshot.FundBalances,
                b => Assert.Equal(0m, b.Balance));
            Assert.Equal(0m, snapshot.Arrears.TotalRemaining);
            Assert.Equal(0m, snapshot.Summary.FundBalance);
            Assert.NotEmpty(snapshot.Notes);
        }

        [Fact]
        public void Adapt_DueToday_IsNotOverdueYet()
        {
            var charges = new List<OwnersCharge>
            {
                new()
                {
                    Id = 21, AssociationId = 7, Title = "صيانة",
                    TotalAmount = 100m,
                    Basis = OwnersUnionConstants.BasisFixed,
                    DueDate = AsOf,
                    IssuedAtUtc = AsOf.AddDays(-10),
                    Status = OwnersUnionConstants.ChargeIssued,
                    Lines = new List<OwnersChargeLine>
                    {
                        Line(211, 21, 11, 100m)
                    }
                }
            };

            var snapshot = Adapt(charges: charges,
                feePlans: new List<OwnersFeePlan>(),
                expenses: new List<OwnersExpense>());

            Assert.Equal(0m, snapshot.Summary.TotalOverdue);
            Assert.Equal(100m, snapshot.Arrears.Totals.NotYetDue);
            Assert.Equal(0m, snapshot.UnitPositions
                .Single(p => p.UnitId == "U-11").TotalOverdue);
        }

        // ---------- قراءة فقط وترتيب حتمي ----------
        [Fact]
        public void Adapt_DoesNotMutateInputs_AndSnapshotIsIndependent()
        {
            var units = Units();
            var charges = Charges();
            var expenses = Expenses();
            units.Reverse();
            charges.Reverse();

            var snapshot = Adapt(units: units, charges: charges,
                expenses: expenses);

            // ترتيب القوائم المُمرَّرة وبياناتها كما هي
            Assert.Equal(new[] { 13, 12, 11 },
                units.Select(u => u.Id).ToArray());
            Assert.Equal(new[] { 23, 22, 21 },
                charges.Select(c => c.Id).ToArray());
            Assert.Equal("  مالك أول  ",
                units.Single(u => u.Id == 11).OwnerName);
            // والناتج مرتب حتميًا رغم ترتيب الإدخال
            Assert.Equal(new[] { "101", "102", "103" },
                snapshot.Units.Select(u => u.UnitCode).ToArray());
            Assert.Equal("C21-L211", snapshot.Claims[0].ClaimId);

            units.Clear();
            charges.Clear();
            expenses.Clear();
            Assert.Equal(3, snapshot.Units.Count);
            Assert.Equal(5, snapshot.Claims.Count);
            Assert.IsNotType<List<OwnersClaimSnapshot>>(
                snapshot.Claims);
            Assert.Throws<NotSupportedException>(() =>
                ((IList<OwnersClaimSnapshot>)snapshot.Claims)
                    .Add(snapshot.Claims[0]));
        }

        // ---------- رفض ما يشوّه التحويل ----------
        [Fact]
        public void Adapt_MixedAssociation_Throws()
        {
            var units = Units();
            units[0].AssociationId = 99;
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(units: units));

            var charges = Charges();
            charges[0].AssociationId = 99;
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(charges: charges));

            var expenses = Expenses();
            expenses[0].AssociationId = 99;
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(expenses: expenses));

            var plans = FeePlans();
            plans[0].AssociationId = 99;
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(feePlans: plans));
        }

        [Fact]
        public void Adapt_DuplicateOrMissingUnit_Throws()
        {
            var duplicate = Units();
            duplicate.Add(new OwnersUnit
            {
                Id = 11, AssociationId = 7, UnitCode = "104",
                AreaSqm = 50m, Coefficient = 1m,
                OwnerName = "مالك آخر",
                Status = OwnersUnionConstants.UnitOwned
            });
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(units: duplicate));

            var charges = Charges();
            charges[0].Lines.First().UnitId = 77;
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(charges: charges));
        }

        [Fact]
        public void Adapt_CancelledChargeWithPayment_Throws()
        {
            var charges = Charges();
            charges[2].Lines.First().Payments.Add(
                Payment(399, 231, 100m, new DateTime(2027, 2, 15)));
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(charges: charges));
        }

        [Fact]
        public void Adapt_Overpayment_Throws()
        {
            var charges = Charges();
            charges[0].Lines.First().Payments.Add(
                Payment(399, 211, 1m, new DateTime(2027, 1, 20)));
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(charges: charges));
        }

        [Fact]
        public void Adapt_LinesNotSummingToChargeTotal_Throws()
        {
            var charges = Charges();
            charges[0].TotalAmount = 1401m;
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(charges: charges));
        }

        [Fact]
        public void Adapt_UnknownStatusesAndFrequency_Throw()
        {
            var charges = Charges();
            charges[0].Status = "قيد المراجعة";
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(charges: charges));

            var expenses = Expenses();
            expenses[0].Status = "معلق";
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(expenses: expenses));

            var plans = FeePlans();
            plans[0].Frequency = "أسبوعي";
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(feePlans: plans));
        }

        [Fact]
        public void Adapt_SubCentMoneyAndNegativeArea_Throw()
        {
            var charges = Charges();
            charges[0].Lines.First().Payments.First().Amount = 400.001m;
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(charges: charges));

            var units = Units();
            units[0].AreaSqm = -1m;
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(units: units));
        }

        [Fact]
        public void Adapt_MissingInputsOrDefaultDate_Throw()
        {
            Assert.Throws<OwnersUnionFundException>(() =>
                OwnersOperationalAdapter.ToSectionSnapshot(
                    null!, Units(), Charges(), FeePlans(),
                    Expenses(), AsOf));
            Assert.Throws<OwnersUnionFundException>(
                () => Adapt(asOf: default(DateTime)));
        }
    }
}
