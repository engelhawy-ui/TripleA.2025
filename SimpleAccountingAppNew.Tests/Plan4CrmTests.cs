using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Crm;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 4/20: CRM خفيف — فرص ومراحل واحتمال وقيمة
    /// مرجحة ومتابعات متأخرة وتحويل عرض مقبول لبيانات عقد دون
    /// اختراع أرقام. منطق نقي BCL بلا قاعدة ولا واجهة ولا حفظ.
    /// </summary>
    public class Plan4CrmTests
    {
        private static readonly DateOnly Today = new(2026, 12, 27);

        private static CrmOpportunity Opp(
            string id = "O1",
            CrmStage stage = CrmStage.Proposal,
            decimal? value = 200_000m,
            decimal? probability = null,
            DateOnly? followUp = null,
            DateOnly? lastActivity = null,
            DateOnly? expectedClose = null) =>
            new(id, "عميل أ", "ترخيص", stage, value, probability,
                Currency: "EGP",
                ExpectedCloseDate: expectedClose,
                NextFollowUpDate: followUp,
                LastActivityDate: lastActivity);

        // ---------- المراحل والاحتمال والقيمة المرجحة ----------

        [Fact]
        public void DefaultProbabilityPerStage()
        {
            Assert.Equal(10m, CrmPipelineLogic.DefaultProbability(
                CrmStage.New));
            Assert.Equal(25m, CrmPipelineLogic.DefaultProbability(
                CrmStage.Qualified));
            Assert.Equal(50m, CrmPipelineLogic.DefaultProbability(
                CrmStage.Proposal));
            Assert.Equal(75m, CrmPipelineLogic.DefaultProbability(
                CrmStage.Negotiation));
            Assert.Equal(100m, CrmPipelineLogic.DefaultProbability(
                CrmStage.Won));
            Assert.Equal(0m, CrmPipelineLogic.DefaultProbability(
                CrmStage.Lost));
            Assert.Equal("تفاوض",
                CrmPipelineLogic.StageLabel(CrmStage.Negotiation));
        }

        [Fact]
        public void WeightedValueUsesStageDefaultThenManualOverride()
        {
            var proposal = Opp();
            Assert.Equal(50m,
                CrmPipelineLogic.EffectiveProbability(proposal));
            Assert.Equal(CrmProbabilitySource.StageDefault,
                CrmPipelineLogic.ProbabilitySourceOf(proposal));
            Assert.Equal(100_000m,
                CrmPipelineLogic.WeightedValue(proposal));

            var manual = proposal with { ProbabilityPercent = 80m };
            Assert.Equal(CrmProbabilitySource.Manual,
                CrmPipelineLogic.ProbabilitySourceOf(manual));
            Assert.Equal(160_000m,
                CrmPipelineLogic.WeightedValue(manual));
        }

        [Fact]
        public void ClosedStagesIgnoreManualProbability()
        {
            var won = Opp(stage: CrmStage.Won, probability: 10m);
            Assert.Equal(100m,
                CrmPipelineLogic.EffectiveProbability(won));
            Assert.Equal(200_000m, CrmPipelineLogic.WeightedValue(won));
            Assert.Equal(CrmProbabilitySource.ClosedStage,
                CrmPipelineLogic.ProbabilitySourceOf(won));

            var lost = Opp(stage: CrmStage.Lost, probability: 90m);
            Assert.Equal(0m,
                CrmPipelineLogic.EffectiveProbability(lost));
            Assert.Equal(0m, CrmPipelineLogic.WeightedValue(lost));
        }

        [Fact]
        public void UnknownValueStaysUnknownNotZero()
        {
            var unknown = Opp(value: null);
            Assert.Null(CrmPipelineLogic.WeightedValue(unknown));
        }

        [Fact]
        public void CustomStageDefaultsNeverInventProbability()
        {
            var defaults = new Dictionary<CrmStage, decimal>
            {
                [CrmStage.Qualified] = 30m
            };
            var qualified = Opp(stage: CrmStage.Qualified, value: 100_000m);
            Assert.Equal(30m, CrmPipelineLogic.EffectiveProbability(
                qualified, defaults));
            Assert.Equal(30_000m, CrmPipelineLogic.WeightedValue(
                qualified, defaults));

            // مرحلة بلا افتراضي في الجدول وبلا احتمال يدوي: فارغ.
            var proposal = Opp(value: 100_000m);
            Assert.Null(CrmPipelineLogic.EffectiveProbability(
                proposal, defaults));
            Assert.Null(CrmPipelineLogic.WeightedValue(
                proposal, defaults));

            // اليدوي يغلب الجدول، والمغلقة ثابتة.
            var manual = proposal with { ProbabilityPercent = 60m };
            Assert.Equal(60m, CrmPipelineLogic.EffectiveProbability(
                manual, defaults));
            Assert.Equal(100m, CrmPipelineLogic.EffectiveProbability(
                Opp(stage: CrmStage.Won), defaults));
        }

        [Fact]
        public void WeightedValueRoundsHalfAwayFromZero()
        {
            // 100.01 × 50% = 50.005 → 50.01
            var opp = Opp(value: 100.01m);
            Assert.Equal(50.01m, CrmPipelineLogic.WeightedValue(opp));
        }

        // ---------- المتابعات المتأخرة ----------

        [Fact]
        public void FollowUpStates()
        {
            Assert.Equal(CrmFollowUpState.Overdue,
                CrmPipelineLogic.FollowUpStateOn(
                    Opp(followUp: Today.AddDays(-3)), Today));
            Assert.Equal(3, CrmPipelineLogic.FollowUpOverdueDays(
                Opp(followUp: Today.AddDays(-3)), Today));
            Assert.Equal(CrmFollowUpState.DueToday,
                CrmPipelineLogic.FollowUpStateOn(
                    Opp(followUp: Today), Today));
            Assert.Equal(CrmFollowUpState.Upcoming,
                CrmPipelineLogic.FollowUpStateOn(
                    Opp(followUp: Today.AddDays(2)), Today));
            Assert.Equal(CrmFollowUpState.NotScheduled,
                CrmPipelineLogic.FollowUpStateOn(Opp(), Today));
            // المغلقة لا متابعة لها ولو فات موعدها.
            Assert.Equal(CrmFollowUpState.Closed,
                CrmPipelineLogic.FollowUpStateOn(
                    Opp(stage: CrmStage.Won,
                        followUp: Today.AddDays(-9)), Today));
            Assert.Equal(0, CrmPipelineLogic.FollowUpOverdueDays(
                Opp(followUp: Today.AddDays(1)), Today));
        }

        [Fact]
        public void OverdueFollowUpsSortedMostOverdueThenValue()
        {
            var a = Opp("A", value: 50_000m,
                followUp: Today.AddDays(-2));
            var b = Opp("B", value: 10_000m,
                followUp: Today.AddDays(-10));
            var c = Opp("C", value: 90_000m,
                followUp: Today.AddDays(-2));
            var d = Opp("D", value: null,
                followUp: Today.AddDays(-2));
            var notOverdue = Opp("E", followUp: Today.AddDays(1));
            var closed = Opp("F", stage: CrmStage.Lost,
                followUp: Today.AddDays(-30));

            var overdue = CrmPipelineLogic.OverdueFollowUps(
                new[] { a, b, c, d, notOverdue, closed }, Today);
            Assert.Equal(new[] { "B", "C", "A", "D" },
                overdue.Select(o => o.Id).ToArray());
        }

        [Fact]
        public void OverdueFollowUpTasksExcludeCompleted()
        {
            var tasks = new[]
            {
                new CrmFollowUp("T1", "O1", "اتصال",
                    Today.AddDays(-5)),
                new CrmFollowUp("T2", "O1", "زيارة",
                    Today.AddDays(-1),
                    CompletedDate: Today.AddDays(-1)),
                new CrmFollowUp("T3", "O2", "إرسال عرض",
                    Today.AddDays(-12)),
                new CrmFollowUp("T4", "O2", "قادمة",
                    Today.AddDays(3))
            };
            var overdue = CrmPipelineLogic.OverdueFollowUpTasks(
                tasks, Today);
            Assert.Equal(new[] { "T3", "T1" },
                overdue.Select(t => t.Id).ToArray());
            Assert.Equal(12, overdue[0].OverdueDaysOn(Today));
            Assert.False(tasks[1].IsOverdueOn(Today));
        }

        [Fact]
        public void DueWithinWithoutDateStaleAndClosingWithin()
        {
            var dueSoon = Opp("A", followUp: Today.AddDays(3),
                lastActivity: Today.AddDays(-40),
                expectedClose: Today.AddDays(5));
            var noDate = Opp("B");
            var fresh = Opp("C", followUp: Today.AddDays(20),
                lastActivity: Today.AddDays(-2),
                expectedClose: Today.AddDays(30));
            var all = new[] { dueSoon, noDate, fresh };

            Assert.Equal(new[] { "A" },
                CrmPipelineLogic.FollowUpsDueWithin(all, Today, 7)
                    .Select(o => o.Id).ToArray());
            Assert.Equal(new[] { "B" },
                CrmPipelineLogic.WithoutFollowUpDate(all)
                    .Select(o => o.Id).ToArray());
            // بلا تاريخ نشاط لا تُحسب راكدة.
            Assert.Equal(new[] { "A" },
                CrmPipelineLogic.Stale(all, Today, 14)
                    .Select(o => o.Id).ToArray());
            Assert.Equal(new[] { "A" },
                CrmPipelineLogic.ClosingWithin(all, Today, 7)
                    .Select(o => o.Id).ToArray());
        }

        // ---------- الانتقالات والتحقق والملخص ----------

        [Fact]
        public void StageTransitions()
        {
            Assert.True(CrmPipelineLogic.CanTransition(
                CrmStage.New, CrmStage.Proposal));
            Assert.True(CrmPipelineLogic.CanTransition(
                CrmStage.Negotiation, CrmStage.Qualified));
            Assert.True(CrmPipelineLogic.CanTransition(
                CrmStage.New, CrmStage.Won));
            Assert.True(CrmPipelineLogic.CanTransition(
                CrmStage.Won, CrmStage.Won));
            Assert.False(CrmPipelineLogic.CanTransition(
                CrmStage.Won, CrmStage.Negotiation));
            Assert.True(CrmPipelineLogic.CanTransition(
                CrmStage.Lost, CrmStage.New, reopen: true));
            Assert.False(CrmPipelineLogic.CanTransition(
                CrmStage.Lost, CrmStage.Won, reopen: true));

            var moved = CrmPipelineLogic.Transition(
                Opp(), CrmStage.Negotiation, reopen: false,
                out var error);
            Assert.Null(error);
            Assert.Equal(CrmStage.Negotiation, moved!.Stage);
            // الانتقال لا يمس القيمة ولا الاحتمال.
            Assert.Equal(200_000m, moved.EstimatedValue);

            var blocked = CrmPipelineLogic.Transition(
                Opp(stage: CrmStage.Won), CrmStage.New,
                reopen: false, out var blockError);
            Assert.Null(blocked);
            Assert.NotNull(blockError);
        }

        [Fact]
        public void ValidateOpportunity()
        {
            Assert.Empty(CrmPipelineLogic.Validate(Opp()));
            var bad = new CrmOpportunity(
                "", "", "", CrmStage.New,
                EstimatedValue: -1m,
                ProbabilityPercent: 120m,
                NextFollowUpDate: Today.AddDays(-1),
                LastActivityDate: Today,
                ExpectedCloseDate: Today.AddDays(-2));
            var errors = CrmPipelineLogic.Validate(bad);
            Assert.Equal(7, errors.Count);
        }

        [Fact]
        public void PipelineSummaryCountsUnknownSeparately()
        {
            var all = new[]
            {
                Opp("A", CrmStage.Proposal, 200_000m,
                    followUp: Today.AddDays(-4)),
                Opp("B", CrmStage.New, null),
                Opp("C", CrmStage.Won, 300_000m),
                Opp("D", CrmStage.Lost, 100_000m),
                Opp("E", CrmStage.Won, null)
            };
            var summary = CrmPipelineLogic.Summarize(all, Today);
            Assert.Equal(2, summary.OpenCount);
            Assert.Equal(2, summary.WonCount);
            Assert.Equal(1, summary.LostCount);
            Assert.Equal(200_000m, summary.OpenKnownValue);
            Assert.Equal(1, summary.OpenUnknownValueCount);
            Assert.Equal(100_000m, summary.WeightedOpenKnownValue);
            Assert.Equal(300_000m, summary.WonKnownValue);
            Assert.Equal(66.67m, summary.WinRatePercent);
            Assert.Equal(new[] { "A" },
                summary.OverdueFollowUps.Select(o => o.Id).ToArray());
            Assert.Equal(6, summary.ByStage.Count);
            var proposal = summary.ByStage.Single(
                s => s.Stage == CrmStage.Proposal);
            Assert.Equal(1, proposal.Count);
            Assert.Equal(100_000m, proposal.WeightedKnownValue);
            var fresh = summary.ByStage.Single(
                s => s.Stage == CrmStage.New);
            Assert.Equal(1, fresh.UnknownValueCount);
            Assert.Equal(0m, fresh.KnownValue);
        }

        [Fact]
        public void WinRateIsNullWhenNothingClosed()
        {
            var summary = CrmPipelineLogic.Summarize(
                new[] { Opp() }, Today);
            Assert.Null(summary.WinRatePercent);
            var empty = CrmPipelineLogic.Summarize(
                Array.Empty<CrmOpportunity>(), Today);
            Assert.Equal(0, empty.OpenCount);
            Assert.Null(empty.WinRatePercent);
        }

        // ---------- تحويل العرض لبيانات عقد ----------

        private static CrmOffer AcceptedOffer(
            decimal? discountPercent = 10m,
            decimal? discountAmount = null,
            decimal? taxPercent = 14m) =>
            new("Q1", "Q-2026-1", "عميل أ", CrmOfferStatus.Accepted,
                new[]
                {
                    new CrmOfferLine("تصميم معماري", 2m, "مقطوعية",
                        50_000m),
                    new CrmOfferLine("إشراف", 10m, "شهر", 5_000m)
                },
                OpportunityId: "O1",
                Currency: "EGP",
                IssueDate: Today.AddDays(-7),
                ValidUntil: Today.AddDays(7),
                DiscountPercent: discountPercent,
                DiscountAmount: discountAmount,
                TaxPercent: taxPercent,
                Terms: "دفعة مقدمة عند التعاقد");

        [Fact]
        public void ConvertAcceptedOfferCopiesAndComputesExactly()
        {
            var result = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer(), "C-2026-9", Today);
            Assert.True(result.IsComplete);
            Assert.Empty(result.MissingFields);
            Assert.Empty(result.Reasons);
            var draft = result.Draft!;
            Assert.Equal("C-2026-9", draft.ContractNumber);
            Assert.Equal("عميل أ", draft.ClientName);
            Assert.Equal("Q1", draft.SourceOfferId);
            Assert.Equal("Q-2026-1", draft.SourceOfferNumber);
            Assert.Equal("O1", draft.OpportunityId);
            Assert.Equal(Today, draft.StartDate);
            Assert.Equal("EGP", draft.Currency);
            Assert.Equal("دفعة مقدمة عند التعاقد", draft.Terms);
            Assert.Equal(2, draft.Lines.Count);
            Assert.Equal(100_000m, draft.Lines[0].LineTotal);
            Assert.Equal(50_000m, draft.Lines[1].LineTotal);
            // المجموع 150000، خصم 10% = 15000، الصافي 135000،
            // ضريبة 14% = 18900، الإجمالي 153900.
            Assert.Equal(150_000m, draft.Subtotal);
            Assert.Equal(15_000m, draft.DiscountTotal);
            Assert.Equal(135_000m, draft.NetAmount);
            Assert.Equal(18_900m, draft.TaxAmount);
            Assert.Equal(153_900m, draft.TotalAmount);
        }

        [Fact]
        public void ConvertExplicitZeroDiscountAndTaxIsComplete()
        {
            var result = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer(discountPercent: 0m, taxPercent: 0m),
                "C-1", Today);
            Assert.True(result.IsComplete);
            Assert.Equal(0m, result.Draft!.DiscountTotal);
            Assert.Equal(0m, result.Draft.TaxAmount);
            Assert.Equal(150_000m, result.Draft.TotalAmount);
        }

        [Fact]
        public void ConvertUnsetDiscountAndTaxAreMissingNotZero()
        {
            var result = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer(discountPercent: null, taxPercent: null),
                "C-1", Today);
            Assert.False(result.IsComplete);
            Assert.Contains(result.MissingFields,
                m => m.Contains("الخصم"));
            Assert.Contains(result.MissingFields,
                m => m.Contains("الضريبة"));
            var draft = result.Draft!;
            Assert.Equal(150_000m, draft.Subtotal);
            Assert.Null(draft.DiscountTotal);
            Assert.Null(draft.NetAmount);
            Assert.Null(draft.TaxAmount);
            Assert.Null(draft.TotalAmount);
        }

        [Fact]
        public void ConvertNeverGeneratesContractNumberOrStartDate()
        {
            var result = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer());
            Assert.False(result.IsComplete);
            Assert.Contains("رقم العقد", result.MissingFields);
            Assert.Contains("تاريخ بدء العقد", result.MissingFields);
            Assert.Null(result.Draft!.ContractNumber);
            Assert.Null(result.Draft.StartDate);
            // الأرقام المنسوخة من العرض تبقى محسوبة رغم النواقص.
            Assert.Equal(153_900m, result.Draft.TotalAmount);
        }

        [Fact]
        public void ConvertMissingLineNumbersStayNull()
        {
            var offer = AcceptedOffer() with
            {
                Lines = new[]
                {
                    new CrmOfferLine("تصميم", Quantity: null,
                        Unit: null, UnitPrice: 50_000m),
                    new CrmOfferLine("إشراف", 10m, "شهر",
                        UnitPrice: null)
                }
            };
            var result = CrmOfferConverter.ConvertToContractData(
                offer, "C-1", Today);
            Assert.False(result.IsComplete);
            Assert.Contains("البند 1: الكمية", result.MissingFields);
            Assert.Contains("البند 1: الوحدة", result.MissingFields);
            Assert.Contains("البند 2: سعر الوحدة",
                result.MissingFields);
            var draft = result.Draft!;
            Assert.Null(draft.Lines[0].Quantity);
            Assert.Null(draft.Lines[0].LineTotal);
            Assert.Equal(50_000m, draft.Lines[0].UnitPrice);
            Assert.Null(draft.Lines[1].UnitPrice);
            Assert.Null(draft.Subtotal);
            Assert.Null(draft.TotalAmount);
        }

        [Fact]
        public void ConvertMissingClientCurrencyAndLinesAreReported()
        {
            var offer = new CrmOffer(
                "Q2", null, null, CrmOfferStatus.Accepted,
                Array.Empty<CrmOfferLine>(),
                DiscountPercent: 0m, TaxPercent: 0m);
            var result = CrmOfferConverter.ConvertToContractData(
                offer, "C-1", Today);
            Assert.False(result.IsComplete);
            Assert.Contains("اسم العميل", result.MissingFields);
            Assert.Contains("العملة", result.MissingFields);
            Assert.Contains("بنود العرض", result.MissingFields);
            Assert.Null(result.Draft!.ClientName);
            Assert.Null(result.Draft.Currency);
            Assert.Null(result.Draft.Subtotal);
        }

        [Theory]
        [InlineData(CrmOfferStatus.Draft)]
        [InlineData(CrmOfferStatus.Sent)]
        [InlineData(CrmOfferStatus.Rejected)]
        [InlineData(CrmOfferStatus.Expired)]
        [InlineData(CrmOfferStatus.Converted)]
        public void ConvertRejectsNonAcceptedOffers(CrmOfferStatus status)
        {
            var result = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer() with { Status = status },
                "C-1", Today);
            Assert.False(result.IsComplete);
            Assert.Null(result.Draft);
            Assert.NotEmpty(result.Reasons);
        }

        [Fact]
        public void ConvertDiscountAmountAndPercentCombine()
        {
            var result = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer(discountPercent: 10m,
                    discountAmount: 5_000m, taxPercent: 0m),
                "C-1", Today);
            Assert.True(result.IsComplete);
            Assert.Equal(20_000m, result.Draft!.DiscountTotal);
            Assert.Equal(130_000m, result.Draft.TotalAmount);
        }

        [Fact]
        public void ConvertDiscountOverSubtotalIsRefusedNotCapped()
        {
            var result = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer(discountPercent: null,
                    discountAmount: 200_000m, taxPercent: 0m),
                "C-1", Today);
            Assert.False(result.IsComplete);
            Assert.Null(result.Draft);
            Assert.Contains(result.Reasons,
                r => r.Contains("أكبر من مجموع البنود"));
        }

        [Fact]
        public void ConvertRejectsOpportunityMismatch()
        {
            var other = Opp("O9");
            var result = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer(), other, "C-1", Today);
            Assert.Null(result.Draft);
            Assert.Contains(result.Reasons,
                r => r.Contains("فرصة أخرى"));

            var otherClient = Opp("O1") with
            {
                ClientName = "عميل ب"
            };
            var mismatch = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer(), otherClient, "C-1", Today);
            Assert.Null(mismatch.Draft);
            Assert.Contains(mismatch.Reasons,
                r => r.Contains("يختلف"));

            var matching = CrmOfferConverter.ConvertToContractData(
                AcceptedOffer(), Opp("O1"), "C-1", Today);
            Assert.True(matching.IsComplete);
        }

        [Fact]
        public void ValidateOfferStructuralErrorsBlockConversion()
        {
            var offer = AcceptedOffer() with
            {
                IssueDate = Today,
                ValidUntil = Today.AddDays(-1),
                DiscountPercent = 150m,
                TaxPercent = -1m,
                Lines = new[]
                {
                    new CrmOfferLine("بند", 0m, "عدد", -5m)
                }
            };
            Assert.Equal(5, CrmOfferConverter.Validate(offer).Count);
            var result = CrmOfferConverter.ConvertToContractData(
                offer, "C-1", Today);
            Assert.Null(result.Draft);
            Assert.NotEmpty(result.Reasons);
            Assert.Empty(CrmOfferConverter.Validate(AcceptedOffer()));
        }
    }
}
