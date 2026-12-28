using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.OwnersGovernance;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// اختبارات حوكمة اتحاد الملاك (خطة 4 — مسار 16/20):
    /// اجتماعات ونصاب وتوكيلات وقرارات وصيانة وقائية وأوامر
    /// شغل. منطق نقي BCL — بلا قاعدة ولا واجهة ولا بيانات
    /// حقيقية؛ كل الأسماء والأرقام أمثلة اختبار.
    /// </summary>
    public class Plan4OwnersGovernanceTests
    {
        private static readonly DateTime MeetingDay =
            new(2026, 12, 27, 19, 0, 0);

        private static List<GovernanceMember> Members(int count,
            decimal weightEach = 1m) =>
            Enumerable.Range(1, count)
                .Select(i => new GovernanceMember(
                    i, $"شقة {i}", $"مالك {i}", weightEach))
                .ToList();

        private static OwnersMeeting Meeting(
            int callNumber = 1,
            OwnersMeetingStatus status = OwnersMeetingStatus.Held,
            DateOnly? noticeSentOn = null) => new(
            Id: 10, AssociationId: 1, Title: "جمعية عمومية",
            Kind: OwnersMeetingKind.Ordinary, CallNumber: callNumber,
            ScheduledAt: MeetingDay,
            NoticeSentOn: noticeSentOn ?? new DateOnly(2026, 12, 1),
            AgendaItems: new[] { "اعتماد الميزانية", "صيانة الأسانسير" },
            Status: status, ChairName: "رئيس الاتحاد",
            SecretaryName: "سكرتير الاتحاد", Location: "قاعة الاتحاد",
            HeldAt: status == OwnersMeetingStatus.Held ? MeetingDay : null);

        private static AttendanceEntry Present(int unitId) =>
            new(unitId, AttendanceMode.InPerson);

        private static OwnersProxyGrant Proxy(
            int id, int grantorUnitId, string holderKey = "holder-1",
            int? holderUnitId = null, int? meetingId = null,
            DateOnly? validTo = null, DateOnly? revokedOn = null) => new(
            id, grantorUnitId, holderKey, "حامل التوكيل", holderUnitId,
            IssuedOn: new DateOnly(2026, 12, 10),
            ValidFrom: new DateOnly(2026, 12, 10),
            ValidTo: validTo, MeetingId: meetingId,
            RevokedOn: revokedOn);

        // ---------- الاجتماع والإخطار ----------

        [Fact]
        public void ValidateMeeting_ShortNotice_AndMissingAgenda_Flagged()
        {
            var meeting = Meeting(
                status: OwnersMeetingStatus.NoticeSent,
                noticeSentOn: new DateOnly(2026, 12, 25)) with
            {
                AgendaItems = Array.Empty<string>()
            };
            var issues = OwnersMeetingLogic.ValidateMeeting(
                meeting, QuorumRule.MajorityThenQuarter(noticeDays: 15));
            Assert.Contains(issues,
                i => i.Code == "MEETING_NOTICE_TOO_SHORT");
            Assert.Contains(issues,
                i => i.Code == "MEETING_AGENDA_REQUIRED");
        }

        [Fact]
        public void ValidateMeeting_CompleteNotice_NoIssues()
        {
            var issues = OwnersMeetingLogic.ValidateMeeting(
                Meeting(status: OwnersMeetingStatus.NoticeSent),
                QuorumRule.MajorityThenQuarter(noticeDays: 15));
            Assert.Empty(issues);
        }

        [Fact]
        public void ValidateRule_BadFraction_Throws()
        {
            Assert.Throws<ArgumentException>(() =>
                OwnersMeetingLogic.ValidateRule(new QuorumRule(
                    1.5m, null, QuorumBasis.Units, 15, 0, true)));
            Assert.Throws<ArgumentException>(() =>
                OwnersMeetingLogic.ValidateRule(new QuorumRule(
                    0m, null, QuorumBasis.Units, 15, 0, true)));
        }

        // ---------- النصاب ----------

        [Fact]
        public void Quorum_FirstCallMajority_ExactHalfOfEvenCount_Met()
        {
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), Members(10),
                new[] { Present(1), Present(2), Present(3),
                        Present(4), Present(5) },
                Array.Empty<OwnersProxyGrant>(),
                QuorumRule.MajorityThenQuarter());
            Assert.True(result.IsQuorumMet);
            Assert.Equal(5, result.RequiredUnits);
            Assert.Equal(0, result.UnitShortfall);
        }

        [Fact]
        public void Quorum_OddCount_RequiredRoundsUp()
        {
            // 9 وحدات × نصف = 4.5 ← المطلوب 5 لا 4.
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), Members(9),
                new[] { Present(1), Present(2), Present(3), Present(4) },
                Array.Empty<OwnersProxyGrant>(),
                QuorumRule.MajorityThenQuarter());
            Assert.False(result.IsQuorumMet);
            Assert.Equal(5, result.RequiredUnits);
            Assert.Equal(1, result.UnitShortfall);
        }

        [Fact]
        public void Quorum_SecondCall_UsesSecondFraction()
        {
            var attendance = new[] { Present(1), Present(2), Present(3) };
            var first = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(callNumber: 1), Members(10), attendance,
                Array.Empty<OwnersProxyGrant>(),
                QuorumRule.MajorityThenQuarter());
            var second = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(callNumber: 2), Members(10), attendance,
                Array.Empty<OwnersProxyGrant>(),
                QuorumRule.MajorityThenQuarter());
            Assert.False(first.IsQuorumMet);
            Assert.True(second.IsQuorumMet);
            Assert.Equal(0.25m, second.AppliedFraction);
        }

        [Fact]
        public void Quorum_ByVotingWeight_UsesWeightsNotHeads()
        {
            var members = new List<GovernanceMember>
            {
                new(1, "محل", "مالك المحل", 60m),
                new(2, "شقة 2", "مالك 2", 20m),
                new(3, "شقة 3", "مالك 3", 20m)
            };
            var rule = new QuorumRule(0.5m, null,
                QuorumBasis.VotingWeight, 15, 0, true);
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), members, new[] { Present(1) },
                Array.Empty<OwnersProxyGrant>(), rule);
            Assert.True(result.IsQuorumMet);
            Assert.Equal(50m, result.RequiredWeight);
            Assert.Equal(60m, result.RepresentedWeight);
        }

        [Fact]
        public void Quorum_UnitsAndWeight_BothMustHold()
        {
            var members = new List<GovernanceMember>
            {
                new(1, "محل", "مالك المحل", 60m),
                new(2, "شقة 2", "مالك 2", 20m),
                new(3, "شقة 3", "مالك 3", 20m)
            };
            var rule = new QuorumRule(0.5m, null,
                QuorumBasis.UnitsAndWeight, 15, 0, true);
            // الوزن مكتمل بالمحل وحده، لكن عدّ الوحدات 1 من 2 مطلوبة.
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), members, new[] { Present(1) },
                Array.Empty<OwnersProxyGrant>(), rule);
            Assert.False(result.IsQuorumMet);
        }

        [Fact]
        public void Quorum_DuplicateAndUnknownAttendance_RejectedWithReasons()
        {
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), Members(4),
                new[] { Present(1), Present(1), Present(99) },
                Array.Empty<OwnersProxyGrant>(),
                QuorumRule.MajorityThenQuarter());
            Assert.Equal(1, result.RepresentedUnits);
            Assert.Contains(result.InvalidAttendances,
                i => i.Code == "ATTENDANCE_DUPLICATE_UNIT");
            Assert.Contains(result.InvalidAttendances,
                i => i.Code == "ATTENDANCE_UNKNOWN_UNIT");
        }

        [Fact]
        public void Quorum_IneligibleCountedInBase_PerRule()
        {
            var members = Members(4);
            members[3] = members[3] with
            {
                IsEligibleToVote = false,
                IneligibilityReason = "متأخرات بحسب اللائحة"
            };
            var counted = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), members, new[] { Present(1), Present(2) },
                Array.Empty<OwnersProxyGrant>(),
                new QuorumRule(0.5m, null, QuorumBasis.Units, 15, 0,
                    CountIneligibleInQuorumBase: true));
            var excluded = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), members, new[] { Present(1), Present(2) },
                Array.Empty<OwnersProxyGrant>(),
                new QuorumRule(0.5m, null, QuorumBasis.Units, 15, 0,
                    CountIneligibleInQuorumBase: false));
            Assert.Equal(4, counted.TotalUnitsInBase);
            Assert.Equal(3, excluded.TotalUnitsInBase);
            Assert.Equal(2, excluded.RequiredUnits);
        }

        // ---------- التوكيلات ----------

        [Fact]
        public void Proxy_ValidGrant_CountsTowardQuorum()
        {
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), Members(4),
                new[]
                {
                    Present(1),
                    new AttendanceEntry(2, AttendanceMode.ByProxy, 100)
                },
                new[] { Proxy(100, grantorUnitId: 2) },
                QuorumRule.MajorityThenQuarter());
            Assert.True(result.IsQuorumMet);
            Assert.Empty(result.InvalidAttendances);
        }

        [Theory]
        [InlineData("revoked")]
        [InlineData("expired")]
        [InlineData("other-meeting")]
        [InlineData("self")]
        [InlineData("wrong-grantor")]
        public void Proxy_InvalidVariants_Rejected(string variant)
        {
            OwnersProxyGrant proxy = variant switch
            {
                "revoked" => Proxy(100, 2,
                    revokedOn: new DateOnly(2026, 12, 20)),
                "expired" => Proxy(100, 2,
                    validTo: new DateOnly(2026, 12, 26)),
                "other-meeting" => Proxy(100, 2, meetingId: 999),
                "self" => Proxy(100, 2, holderUnitId: 2),
                _ => Proxy(100, grantorUnitId: 3)
            };
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), Members(4),
                new[] { new AttendanceEntry(2, AttendanceMode.ByProxy, 100) },
                new[] { proxy },
                QuorumRule.MajorityThenQuarter());
            Assert.Equal(0, result.RepresentedUnits);
            Assert.Single(result.InvalidAttendances);
        }

        [Fact]
        public void Proxy_HolderCap_EnforcedInAttendanceOrder()
        {
            var rule = new QuorumRule(0.5m, null, QuorumBasis.Units,
                15, MaxProxiesPerHolder: 1, true);
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), Members(4),
                new[]
                {
                    new AttendanceEntry(1, AttendanceMode.ByProxy, 100),
                    new AttendanceEntry(2, AttendanceMode.ByProxy, 101)
                },
                new[]
                {
                    Proxy(100, 1, holderKey: "same-holder"),
                    Proxy(101, 2, holderKey: "same-holder")
                },
                rule);
            Assert.Equal(1, result.RepresentedUnits);
            Assert.Contains(result.InvalidAttendances,
                i => i.Message.Contains("سقف"));
        }

        [Fact]
        public void Proxy_RejectedRow_DoesNotBlockLaterValidRow()
        {
            var result = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), Members(4),
                new[]
                {
                    new AttendanceEntry(2, AttendanceMode.ByProxy, 100),
                    Present(2)
                },
                new[]
                {
                    Proxy(100, 2, revokedOn: new DateOnly(2026, 12, 20))
                },
                QuorumRule.MajorityThenQuarter());
            Assert.Equal(new[] { 2 }, result.RepresentedUnitIds);
            Assert.Single(result.InvalidAttendances);
        }

        // ---------- القرارات ----------

        private static (QuorumResult Quorum, List<GovernanceMember> Members)
            QuorumWith(int total, params int[] present)
        {
            var members = Members(total);
            var quorum = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), members,
                present.Select(Present).ToList(),
                Array.Empty<OwnersProxyGrant>(),
                QuorumRule.MajorityThenQuarter());
            return (quorum, members);
        }

        private static OwnersResolution Resolution(ResolutionRule rule) =>
            new(50, 10, "اعتماد الميزانية", "نص القرار", rule,
                OwnersResolutionStatus.Proposed);

        [Fact]
        public void Resolution_SimpleMajority_AdoptedAndTieRejected()
        {
            var (quorum, members) = QuorumWith(6, 1, 2, 3, 4);
            var adopted = OwnersResolutionLogic.Tally(
                Resolution(ResolutionRule.SimpleMajority()), quorum,
                members,
                new[]
                {
                    new OwnersBallot(1, BallotChoice.For),
                    new OwnersBallot(2, BallotChoice.For),
                    new OwnersBallot(3, BallotChoice.Against),
                    new OwnersBallot(4, BallotChoice.Abstain)
                },
                Array.Empty<OwnersProxyGrant>(), Meeting());
            Assert.Equal(ResolutionOutcome.Adopted, adopted.Outcome);
            Assert.Equal(3m, adopted.DenominatorValue); // بلا الممتنع
            Assert.Equal(OwnersResolutionStatus.Adopted,
                OwnersResolutionLogic.StatusAfterTally(adopted));

            var tie = OwnersResolutionLogic.Tally(
                Resolution(ResolutionRule.SimpleMajority()), quorum,
                members,
                new[]
                {
                    new OwnersBallot(1, BallotChoice.For),
                    new OwnersBallot(2, BallotChoice.Against)
                },
                Array.Empty<OwnersProxyGrant>(), Meeting());
            Assert.Equal(ResolutionOutcome.Rejected, tie.Outcome);
        }

        [Fact]
        public void Resolution_NoQuorum_InvalidEvenIfAllFor()
        {
            var (quorum, members) = QuorumWith(10, 1, 2);
            Assert.False(quorum.IsQuorumMet);
            var tally = OwnersResolutionLogic.Tally(
                Resolution(ResolutionRule.SimpleMajority()), quorum,
                members,
                new[]
                {
                    new OwnersBallot(1, BallotChoice.For),
                    new OwnersBallot(2, BallotChoice.For)
                },
                Array.Empty<OwnersProxyGrant>(), Meeting());
            Assert.Equal(ResolutionOutcome.InvalidNoQuorum, tally.Outcome);
            Assert.Null(OwnersResolutionLogic.StatusAfterTally(tally));
        }

        [Fact]
        public void Resolution_TwoThirdsOfRepresented_AbstainInDenominator()
        {
            var (quorum, members) = QuorumWith(6, 1, 2, 3, 4, 5, 6);
            var tally = OwnersResolutionLogic.Tally(
                Resolution(ResolutionRule.TwoThirdsOfRepresented()),
                quorum, members,
                new[]
                {
                    new OwnersBallot(1, BallotChoice.For),
                    new OwnersBallot(2, BallotChoice.For),
                    new OwnersBallot(3, BallotChoice.For),
                    new OwnersBallot(4, BallotChoice.For),
                    new OwnersBallot(5, BallotChoice.Abstain),
                    new OwnersBallot(6, BallotChoice.Against)
                },
                Array.Empty<OwnersProxyGrant>(), Meeting());
            // 4 من 6 ممثَّلين = الثلثان تمامًا ← مقبول بـ«على الأقل».
            Assert.Equal(ResolutionOutcome.Adopted, tally.Outcome);
            Assert.Equal(6m, tally.DenominatorValue);
        }

        [Fact]
        public void Resolution_InvalidBallots_ExcludedWithReasons()
        {
            var members = Members(6);
            members[1] = members[1] with { IsEligibleToVote = false };
            var quorum = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), members,
                new[] { Present(1), Present(2), Present(3), Present(4) },
                Array.Empty<OwnersProxyGrant>(),
                QuorumRule.MajorityThenQuarter());
            var tally = OwnersResolutionLogic.Tally(
                Resolution(ResolutionRule.SimpleMajority()), quorum,
                members,
                new[]
                {
                    new OwnersBallot(1, BallotChoice.For),
                    new OwnersBallot(1, BallotChoice.Against), // مكرر
                    new OwnersBallot(2, BallotChoice.For),     // غير مؤهل
                    new OwnersBallot(5, BallotChoice.For),     // غير ممثَّل
                    new OwnersBallot(3, BallotChoice.Against)
                },
                Array.Empty<OwnersProxyGrant>(), Meeting());
            Assert.Equal(2, tally.ValidBallots);
            Assert.Equal(3, tally.InvalidBallots.Count);
            Assert.Equal(ResolutionOutcome.Rejected, tally.Outcome);
        }

        [Fact]
        public void Resolution_ByWeight_HeavyUnitDecides()
        {
            var members = new List<GovernanceMember>
            {
                new(1, "محل", "مالك المحل", 60m),
                new(2, "شقة 2", "مالك 2", 20m),
                new(3, "شقة 3", "مالك 3", 20m)
            };
            var quorum = OwnersMeetingLogic.EvaluateQuorum(
                Meeting(), members,
                new[] { Present(1), Present(2), Present(3) },
                Array.Empty<OwnersProxyGrant>(),
                new QuorumRule(0.5m, null, QuorumBasis.VotingWeight,
                    15, 0, true));
            var tally = OwnersResolutionLogic.Tally(
                Resolution(ResolutionRule.SimpleMajority(byWeight: true)),
                quorum, members,
                new[]
                {
                    new OwnersBallot(1, BallotChoice.Against),
                    new OwnersBallot(2, BallotChoice.For),
                    new OwnersBallot(3, BallotChoice.For)
                },
                Array.Empty<OwnersProxyGrant>(), Meeting());
            Assert.Equal(40m, tally.ForWeight);
            Assert.Equal(ResolutionOutcome.Rejected, tally.Outcome);
        }

        [Fact]
        public void Minutes_PendingResolutionAndNoChair_Flagged()
        {
            var (quorum, _) = QuorumWith(4, 1, 2);
            var issues = OwnersMeetingLogic.ValidateMinutes(
                Meeting() with { ChairName = null }, quorum,
                new[] { Resolution(ResolutionRule.SimpleMajority()) });
            Assert.Contains(issues, i => i.Code == "MINUTES_CHAIR_MISSING");
            Assert.Contains(issues,
                i => i.Code == "MINUTES_RESOLUTION_PENDING");
        }

        // ---------- الصيانة الوقائية ----------

        private static PreventiveMaintenancePlan Plan(
            MaintenanceReschedulePolicy policy =
                MaintenanceReschedulePolicy.FixedSchedule,
            DateOnly? lastCompleted = null,
            MaintenanceFrequencyUnit unit = MaintenanceFrequencyUnit.Months,
            int interval = 1,
            DateOnly? anchor = null,
            int graceDays = 7, int leadDays = 7) => new(
            Id: 7, AssociationId: 1, AssetName: "أسانسير أ",
            TaskTitle: "فحص شهري", FrequencyUnit: unit,
            IntervalCount: interval,
            AnchorDate: anchor ?? new DateOnly(2026, 1, 31),
            Policy: policy, GraceDays: graceDays,
            LeadAlertDays: leadDays, EstimatedCost: 1500m,
            ResponsibleName: "شركة الصيانة", IsActive: true,
            LastCompletedOn: lastCompleted,
            ChecklistItems: new[] { "فحص الكابلات", "اختبار الفرامل" });

        [Fact]
        public void Maintenance_FixedSchedule_MonthEndDoesNotDrift()
        {
            // إرساء 31 يناير، نُفّذ 28 فبراير ← التالي 31 مارس لا 28.
            var plan = Plan(lastCompleted: new DateOnly(2026, 2, 28));
            Assert.Equal(new DateOnly(2026, 3, 31),
                PreventiveMaintenanceLogic.NextDueOn(plan));
        }

        [Fact]
        public void Maintenance_FromCompletion_AnchorsOnActualDate()
        {
            var plan = Plan(
                MaintenanceReschedulePolicy.FromCompletion,
                lastCompleted: new DateOnly(2026, 2, 10));
            Assert.Equal(new DateOnly(2026, 3, 10),
                PreventiveMaintenanceLogic.NextDueOn(plan));
        }

        [Fact]
        public void Maintenance_NeverCompleted_DueAtAnchor()
        {
            Assert.Equal(new DateOnly(2026, 1, 31),
                PreventiveMaintenanceLogic.NextDueOn(Plan()));
        }

        [Theory]
        [InlineData("2026-01-20", MaintenanceDueStatus.Upcoming)]
        [InlineData("2026-01-25", MaintenanceDueStatus.DueSoon)]
        [InlineData("2026-01-31", MaintenanceDueStatus.DueToday)]
        [InlineData("2026-02-05", MaintenanceDueStatus.InGracePeriod)]
        [InlineData("2026-02-10", MaintenanceDueStatus.Overdue)]
        public void Maintenance_StatusClassification(
            string asOfText, MaintenanceDueStatus expected)
        {
            var asOf = DateOnly.Parse(asOfText);
            var occurrence =
                PreventiveMaintenanceLogic.Evaluate(Plan(), asOf);
            Assert.Equal(expected, occurrence.Status);
        }

        [Fact]
        public void Maintenance_OccurrencesBetween_FixedSchedule()
        {
            var dues = PreventiveMaintenanceLogic.OccurrencesBetween(
                Plan(), new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 30));
            Assert.Equal(
                new[]
                {
                    new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 28),
                    new DateOnly(2026, 3, 31), new DateOnly(2026, 4, 30)
                },
                dues);
        }

        [Fact]
        public void Maintenance_OccurrencesBetween_FromCompletion_OnlyNext()
        {
            var plan = Plan(MaintenanceReschedulePolicy.FromCompletion,
                lastCompleted: new DateOnly(2026, 1, 15));
            var dues = PreventiveMaintenanceLogic.OccurrencesBetween(
                plan, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
            Assert.Equal(new[] { new DateOnly(2026, 2, 15) }, dues);
        }

        [Fact]
        public void Maintenance_CompletionChecklistAndFutureDate_Flagged()
        {
            var completion = new MaintenanceCompletion(
                7, new DateOnly(2026, 2, 1), 1700m, "فني",
                new[] { "فحص الكابلات" });
            var issues = PreventiveMaintenanceLogic.ValidateCompletion(
                Plan(), completion, new DateOnly(2026, 1, 31));
            Assert.Contains(issues,
                i => i.Code == "MAINTENANCE_COMPLETION_FUTURE");
            Assert.Contains(issues,
                i => i.Code == "MAINTENANCE_CHECKLIST_INCOMPLETE" &&
                     i.Message.Contains("اختبار الفرامل"));
        }

        [Fact]
        public void Maintenance_CostVariance_AndMissingDataIsNull()
        {
            var completion = new MaintenanceCompletion(
                7, new DateOnly(2026, 1, 31), 1800m, "فني",
                Array.Empty<string>());
            var variance = PreventiveMaintenanceLogic.CostVariance(
                Plan(), completion);
            Assert.NotNull(variance);
            Assert.Equal(300m, variance!.Value.Difference);
            Assert.Equal(0.2m, variance.Value.Percent);

            Assert.Null(PreventiveMaintenanceLogic.CostVariance(
                Plan() with { EstimatedCost = null }, completion));
        }

        [Fact]
        public void Maintenance_Worklist_MostOverdueFirst()
        {
            var overduePlan = Plan() with { Id = 1 };
            var dueSoonPlan = Plan(anchor: new DateOnly(2026, 2, 12))
                with { Id = 2 };
            var inactivePlan = Plan() with { Id = 3, IsActive = false };
            var worklist = PreventiveMaintenanceLogic.DueWorklist(
                new[] { dueSoonPlan, inactivePlan, overduePlan },
                new DateOnly(2026, 2, 10));
            Assert.Equal(new[] { 1, 2 },
                worklist.Select(o => o.PlanId).ToArray());
        }

        // ---------- أوامر الشغل ----------

        private static OwnersWorkOrder Order(
            WorkOrderStatus status = WorkOrderStatus.New,
            WorkOrderPriority priority = WorkOrderPriority.Normal,
            DateTime? dueAt = null) => new(
            Id: 20, AssociationId: 1, Title: "إصلاح مضخة",
            Description: null, Source: WorkOrderSource.Manual,
            SourceReferenceId: null, Priority: priority,
            Status: status, CreatedAt: new DateTime(2026, 12, 20, 9, 0, 0),
            DueAt: dueAt, AssignedTo: null, EstimatedCost: 5000m,
            ActualCost: null, CompletedAt: null, CompletedBy: null,
            CompletionNote: null, VerifiedBy: null);

        [Fact]
        public void WorkOrder_HappyPathTransitions_Allowed()
        {
            var policy = WorkOrderSlaPolicy.Default;
            var order = Order();
            var assigned = order with { AssignedTo = "مقاول أ" };
            Assert.True(OwnersWorkOrderLogic.CheckTransition(
                order, assigned, WorkOrderStatus.Assigned, policy).Allowed);

            var inProgress = assigned with
            {
                Status = WorkOrderStatus.Assigned
            };
            Assert.True(OwnersWorkOrderLogic.CheckTransition(
                inProgress, inProgress, WorkOrderStatus.InProgress,
                policy).Allowed);

            var completed = inProgress with
            {
                Status = WorkOrderStatus.InProgress,
                CompletedBy = "فني أ",
                CompletionNote = "تم الإصلاح والاختبار",
                CompletedAt = new DateTime(2026, 12, 22, 12, 0, 0),
                ActualCost = 4800m
            };
            Assert.True(OwnersWorkOrderLogic.CheckTransition(
                completed, completed, WorkOrderStatus.Completed,
                policy).Allowed);

            var verified = completed with
            {
                Status = WorkOrderStatus.Completed, VerifiedBy = "مشرف ب"
            };
            Assert.True(OwnersWorkOrderLogic.CheckTransition(
                verified, verified, WorkOrderStatus.Verified,
                policy).Allowed);
            Assert.True(OwnersWorkOrderLogic.CheckTransition(
                verified with { Status = WorkOrderStatus.Verified },
                verified, WorkOrderStatus.Closed, policy).Allowed);
        }

        [Fact]
        public void WorkOrder_SkippingStates_AndTerminalReopen_Rejected()
        {
            var policy = WorkOrderSlaPolicy.Default;
            var order = Order();
            Assert.False(OwnersWorkOrderLogic.CheckTransition(
                order, order, WorkOrderStatus.Completed, policy).Allowed);
            var closed = Order(WorkOrderStatus.Closed);
            Assert.False(OwnersWorkOrderLogic.CheckTransition(
                closed, closed, WorkOrderStatus.InProgress,
                policy).Allowed);
            Assert.Empty(OwnersWorkOrderLogic.AllowedNext(
                WorkOrderStatus.Cancelled));
        }

        [Fact]
        public void WorkOrder_CompletionRequirements_Enforced()
        {
            var policy = WorkOrderSlaPolicy.Default with
            {
                RequireActualCostOnCompletion = true
            };
            var inProgress = Order(WorkOrderStatus.InProgress) with
            {
                AssignedTo = "مقاول أ"
            };
            var check = OwnersWorkOrderLogic.CheckTransition(
                inProgress, inProgress, WorkOrderStatus.Completed, policy);
            Assert.False(check.Allowed);
            Assert.Contains(check.Issues,
                i => i.Code == "WORKORDER_COMPLETED_BY_REQUIRED");
            Assert.Contains(check.Issues,
                i => i.Code == "WORKORDER_COMPLETION_NOTE_REQUIRED");
            Assert.Contains(check.Issues,
                i => i.Code == "WORKORDER_ACTUAL_COST_REQUIRED");
        }

        [Fact]
        public void WorkOrder_VerifierMustDifferFromCompleter_PerPolicy()
        {
            var completed = Order(WorkOrderStatus.Completed) with
            {
                CompletedBy = "فني أ", VerifiedBy = "فني أ",
                CompletionNote = "تم",
                CompletedAt = new DateTime(2026, 12, 22)
            };
            var strict = OwnersWorkOrderLogic.CheckTransition(
                completed, completed, WorkOrderStatus.Verified,
                WorkOrderSlaPolicy.Default);
            Assert.False(strict.Allowed);
            Assert.Contains(strict.Issues,
                i => i.Code == "WORKORDER_VERIFIER_SAME_AS_COMPLETER");

            var relaxed = OwnersWorkOrderLogic.CheckTransition(
                completed, completed, WorkOrderStatus.Verified,
                WorkOrderSlaPolicy.Default with
                {
                    RequireDifferentVerifier = false
                });
            Assert.True(relaxed.Allowed);
        }

        [Fact]
        public void WorkOrder_SlaDueAndEscalationLevels()
        {
            var policy = WorkOrderSlaPolicy.Default;
            var created = new DateTime(2026, 12, 20, 9, 0, 0);
            Assert.Equal(created.AddHours(8),
                OwnersWorkOrderLogic.ComputeDueAt(
                    created, WorkOrderPriority.Urgent, policy));

            var order = Order(priority: WorkOrderPriority.Urgent,
                dueAt: created.AddHours(8));
            Assert.Equal(0, OwnersWorkOrderLogic.EscalationLevel(
                order, created.AddHours(7), policy));
            Assert.Equal(1, OwnersWorkOrderLogic.EscalationLevel(
                order, created.AddHours(9), policy));
            Assert.Equal(2, OwnersWorkOrderLogic.EscalationLevel(
                order, created.AddHours(8 + 8), policy));
            Assert.Equal(3, OwnersWorkOrderLogic.EscalationLevel(
                order, created.AddHours(8 + 16), policy));
            // أمر مغلق لا يتصعّد مهما تأخر موعده.
            Assert.Equal(0, OwnersWorkOrderLogic.EscalationLevel(
                order with { Status = WorkOrderStatus.Closed },
                created.AddDays(30), policy));
        }

        [Fact]
        public void WorkOrder_DraftFromMaintenance_CarriesPlanData()
        {
            var plan = Plan();
            var occurrence = PreventiveMaintenanceLogic.Evaluate(
                plan, new DateOnly(2026, 1, 31));
            var draft = OwnersWorkOrderLogic.DraftFromMaintenance(
                99, plan, occurrence, new DateTime(2026, 1, 31, 8, 0, 0));
            Assert.Equal(WorkOrderSource.PreventiveMaintenance,
                draft.Source);
            Assert.Equal(plan.Id, draft.SourceReferenceId);
            Assert.Equal(1500m, draft.EstimatedCost);
            Assert.Equal("شركة الصيانة", draft.AssignedTo);
            Assert.Equal(new DateTime(2026, 1, 31, 23, 59, 59),
                draft.DueAt);
        }

        [Fact]
        public void WorkOrder_DraftFromResolution_OnlyWhenAdopted()
        {
            var proposed = Resolution(ResolutionRule.SimpleMajority());
            Assert.Throws<OwnersGovernanceException>(() =>
                OwnersWorkOrderLogic.DraftFromResolution(
                    99, 1, proposed, MeetingDay,
                    WorkOrderSlaPolicy.Default));

            var adopted = proposed with
            {
                Status = OwnersResolutionStatus.Adopted
            };
            var draft = OwnersWorkOrderLogic.DraftFromResolution(
                99, 1, adopted, MeetingDay, WorkOrderSlaPolicy.Default,
                assignedTo: "مقاول أ", estimatedCost: 20000m);
            Assert.Equal(WorkOrderStatus.Assigned, draft.Status);
            Assert.Equal(WorkOrderSource.Resolution, draft.Source);
            Assert.Equal(adopted.Id, draft.SourceReferenceId);
        }

        [Fact]
        public void WorkOrder_Summary_CountsAndOverdueOrder()
        {
            var asOf = new DateTime(2026, 12, 27, 12, 0, 0);
            var orders = new[]
            {
                Order(WorkOrderStatus.InProgress,
                    WorkOrderPriority.Urgent,
                    dueAt: new DateTime(2026, 12, 26)) with { Id = 1 },
                Order(WorkOrderStatus.New, WorkOrderPriority.Low,
                    dueAt: new DateTime(2026, 12, 25)) with { Id = 2 },
                Order(WorkOrderStatus.Completed) with
                {
                    Id = 3, ActualCost = 4500m
                },
                Order(WorkOrderStatus.Cancelled) with { Id = 4 },
                Order(WorkOrderStatus.Assigned,
                    dueAt: new DateTime(2027, 1, 5)) with { Id = 5 }
            };
            var summary = OwnersWorkOrderLogic.Summarize(orders, asOf);
            Assert.Equal(5, summary.TotalCount);
            Assert.Equal(3, summary.OpenCount);
            Assert.Equal(2, summary.OverdueOpenCount);
            Assert.Equal(1, summary.UrgentOpenCount);
            Assert.Equal(1, summary.CompletedOrBeyondCount);
            Assert.Equal(5000m, summary.EstimatedCostOfCompleted);
            Assert.Equal(4500m, summary.ActualCostOfCompleted);
            // العاجل المتأخر قبل المنخفض وإن كان أقدم استحقاقًا.
            Assert.Equal(new[] { 1, 2 },
                summary.OverdueSorted.Select(o => o.Id).ToArray());
        }

        // ---------- لوحة الحوكمة ----------

        [Fact]
        public void Dashboard_AggregatesOnlyOwnAssociation()
        {
            var meetings = new[]
            {
                Meeting(status: OwnersMeetingStatus.NoticeSent),
                Meeting(status: OwnersMeetingStatus.NoticeSent) with
                {
                    Id = 11, AssociationId = 2
                },
                Meeting() with { Id = 12 } // منعقد — ليس قادمًا
            };
            var resolutions = new[]
            {
                Resolution(ResolutionRule.SimpleMajority()),
                Resolution(ResolutionRule.SimpleMajority()) with
                {
                    Id = 51,
                    Status = OwnersResolutionStatus.Adopted
                },
                Resolution(ResolutionRule.SimpleMajority()) with
                {
                    Id = 52, MeetingId = 11 // اتحاد آخر
                }
            };
            var plans = new[]
            {
                Plan(),
                Plan() with { Id = 8, AssociationId = 2 }
            };
            var orders = new[]
            {
                Order(WorkOrderStatus.InProgress,
                    dueAt: new DateTime(2026, 12, 26)),
                Order() with { Id = 21, AssociationId = 2 }
            };

            var dashboard = OwnersGovernanceSummaryLogic.BuildDashboard(
                associationId: 1, meetings, resolutions, plans, orders,
                asOf: new DateOnly(2026, 12, 27));

            Assert.Equal(1, dashboard.UpcomingMeetingsCount);
            Assert.Equal(10, dashboard.NextMeeting!.Id);
            Assert.Equal(1, dashboard.PendingResolutionsCount);
            Assert.Equal(1, dashboard.AdoptedResolutionsCount);
            Assert.Single(dashboard.DueOrOverdueMaintenance);
            Assert.Equal(1, dashboard.WorkOrders.TotalCount);
            Assert.Equal(1, dashboard.WorkOrders.OverdueOpenCount);
        }
    }
}
