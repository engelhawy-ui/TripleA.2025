
namespace SimpleAccountingAppNew.Services.Plan4.OwnersGovernance
{
    /// <summary>
    /// منطق فرز قرارات اتحاد الملاك النقي.
    ///
    /// - لا قرار صحيح بلا نصاب مكتمل، مهما كانت الأصوات.
    /// - الصوت الصحيح: لوحدة ممثَّلة فعلًا في الاجتماع (من
    ///   نتيجة النصاب)، مؤهلة للتصويت، وصوت واحد لكل وحدة —
    ///   الثاني مرفوض بسبب ولا يقلب الأول.
    /// - صوت التوكيل يجب أن يشير لتوكيل سارٍ صادر من الوحدة
    ///   نفسها؛ وصوت الحضور الشخصي بلا توكيل.
    /// - العتبة والمقام والمقارنة والوزن من قاعدة القرار
    ///   (لائحة الاتحاد)، والتعادل لا يُقرّ أغلبية بسيطة لأن
    ///   مقارنتها «أكبر قطعًا من النصف».
    /// </summary>
    public static class OwnersResolutionLogic
    {
        public static void ValidateRule(ResolutionRule rule)
        {
            ArgumentNullException.ThrowIfNull(rule);
            OwnersMeetingLogic.ValidateFraction(
                rule.RequiredFraction, "نسبة إقرار القرار");
        }

        /// <summary>
        /// فرز أصوات قرار واحد. quorum نتيجة احتساب نصاب
        /// الاجتماع نفسه، وmembers لقطة الأعضاء، وproxies
        /// التوكيلات المتاحة للتحقق من أصوات التوكيل.
        /// </summary>
        public static ResolutionTally Tally(
            OwnersResolution resolution,
            QuorumResult quorum,
            IReadOnlyList<GovernanceMember> members,
            IReadOnlyList<OwnersBallot> ballots,
            IReadOnlyList<OwnersProxyGrant> proxies,
            OwnersMeeting meeting)
        {
            ArgumentNullException.ThrowIfNull(resolution);
            ArgumentNullException.ThrowIfNull(quorum);
            ArgumentNullException.ThrowIfNull(members);
            ArgumentNullException.ThrowIfNull(ballots);
            ArgumentNullException.ThrowIfNull(proxies);
            ArgumentNullException.ThrowIfNull(meeting);
            ValidateRule(resolution.Rule);

            var memberByUnit = members.ToDictionary(m => m.UnitId);
            var represented = new HashSet<int>(quorum.RepresentedUnitIds);
            var proxyById = proxies.ToDictionary(p => p.Id);

            var invalid = new List<GovernanceIssue>();
            var votedUnits = new HashSet<int>();
            int forUnits = 0, againstUnits = 0, abstainUnits = 0;
            decimal forWeight = 0m, againstWeight = 0m, abstainWeight = 0m;

            foreach (var ballot in ballots)
            {
                string? reason = BallotInvalidReason(
                    ballot, memberByUnit, represented, proxyById,
                    meeting, votedUnits);
                if (reason != null)
                {
                    invalid.Add(new("BALLOT_INVALID",
                        reason, ballot.UnitId));
                    continue;
                }

                votedUnits.Add(ballot.UnitId);
                decimal weight = memberByUnit[ballot.UnitId].VotingWeight;
                switch (ballot.Choice)
                {
                    case BallotChoice.For:
                        forUnits++; forWeight += weight; break;
                    case BallotChoice.Against:
                        againstUnits++; againstWeight += weight; break;
                    case BallotChoice.Abstain:
                        abstainUnits++; abstainWeight += weight; break;
                }
            }

            var rule = resolution.Rule;
            decimal Pick(int units, decimal weight) =>
                rule.ByVotingWeight ? weight : units;

            decimal forValue = Pick(forUnits, forWeight);
            decimal denominator = rule.Denominator switch
            {
                ResolutionDenominator.VotesCastExcludingAbstain =>
                    forValue + Pick(againstUnits, againstWeight),
                ResolutionDenominator.Represented =>
                    represented
                        .Where(id => memberByUnit.ContainsKey(id) &&
                                     memberByUnit[id].IsEligibleToVote)
                        .Sum(id => rule.ByVotingWeight
                            ? memberByUnit[id].VotingWeight : 1m),
                ResolutionDenominator.AllEligible =>
                    members.Where(m => m.IsEligibleToVote)
                        .Sum(m => rule.ByVotingWeight
                            ? m.VotingWeight : 1m),
                _ => 0m
            };

            decimal share = denominator > 0m
                ? forValue / denominator : 0m;

            ResolutionOutcome outcome;
            if (!quorum.IsQuorumMet)
            {
                outcome = ResolutionOutcome.InvalidNoQuorum;
            }
            else if (forUnits + againstUnits + abstainUnits == 0 ||
                     denominator <= 0m)
            {
                outcome = ResolutionOutcome.NoValidVotes;
            }
            else
            {
                bool passed = rule.Comparison ==
                        ThresholdComparison.StrictlyGreater
                    ? share > rule.RequiredFraction
                    : share >= rule.RequiredFraction;
                outcome = passed
                    ? ResolutionOutcome.Adopted
                    : ResolutionOutcome.Rejected;
            }

            return new ResolutionTally(
                outcome, forUnits, againstUnits, abstainUnits,
                forWeight, againstWeight, abstainWeight,
                denominator, share, invalid);
        }

        private static string? BallotInvalidReason(
            OwnersBallot ballot,
            IReadOnlyDictionary<int, GovernanceMember> memberByUnit,
            HashSet<int> represented,
            IReadOnlyDictionary<int, OwnersProxyGrant> proxyById,
            OwnersMeeting meeting,
            HashSet<int> votedUnits)
        {
            if (!memberByUnit.TryGetValue(ballot.UnitId, out var member))
                return "صوت لوحدة غير موجودة في أعضاء الاتحاد.";
            if (votedUnits.Contains(ballot.UnitId))
                return $"الوحدة {member.UnitCode} صوّتت أكثر من مرة؛ " +
                       "يُحتسب أول صوت فقط.";
            if (!represented.Contains(ballot.UnitId))
                return $"الوحدة {member.UnitCode} غير ممثَّلة في " +
                       "الاجتماع فلا صوت لها فيه.";
            if (!member.IsEligibleToVote)
                return $"الوحدة {member.UnitCode} غير مؤهلة للتصويت" +
                       (string.IsNullOrWhiteSpace(member.IneligibilityReason)
                           ? "."
                           : $": {member.IneligibilityReason}");
            if (ballot.ProxyId.HasValue)
            {
                if (!proxyById.TryGetValue(ballot.ProxyId.Value, out var proxy))
                    return $"صوت الوحدة {member.UnitCode} بتوكيل غير موجود.";
                if (proxy.GrantorUnitId != ballot.UnitId)
                    return $"توكيل صوت الوحدة {member.UnitCode} " +
                           "صادر من وحدة أخرى.";
                string? reason =
                    OwnersMeetingLogic.ProxyInvalidReason(proxy, meeting);
                if (reason != null)
                    return $"توكيل صوت الوحدة {member.UnitCode} " +
                           $"غير سارٍ: {reason}";
            }
            return null;
        }

        /// <summary>
        /// الحالة الواجب تسجيلها للقرار بعد الفرز، أو null إن
        /// لم يُحسم (لا نصاب/لا أصوات) فلا يجوز ختمه مقبولًا
        /// ولا مرفوضًا.
        /// </summary>
        public static OwnersResolutionStatus? StatusAfterTally(
            ResolutionTally tally)
        {
            ArgumentNullException.ThrowIfNull(tally);
            return tally.Outcome switch
            {
                ResolutionOutcome.Adopted =>
                    OwnersResolutionStatus.Adopted,
                ResolutionOutcome.Rejected =>
                    OwnersResolutionStatus.Rejected,
                _ => null
            };
        }

        /// <summary>
        /// فحص قرار قبل طرحه: نص وعنوان وقاعدة صحيحة، وتاريخ
        /// سريان لا يسبق الاجتماع إن ضُبط.
        /// </summary>
        public static IReadOnlyList<GovernanceIssue> ValidateResolution(
            OwnersResolution resolution, OwnersMeeting meeting)
        {
            ArgumentNullException.ThrowIfNull(resolution);
            ArgumentNullException.ThrowIfNull(meeting);
            var issues = new List<GovernanceIssue>();

            if (resolution.MeetingId != meeting.Id)
                issues.Add(new("RESOLUTION_MEETING_MISMATCH",
                    "القرار مرتبط باجتماع آخر."));
            if (string.IsNullOrWhiteSpace(resolution.Title))
                issues.Add(new("RESOLUTION_TITLE_REQUIRED",
                    "عنوان القرار مطلوب."));
            if (string.IsNullOrWhiteSpace(resolution.Text))
                issues.Add(new("RESOLUTION_TEXT_REQUIRED",
                    "نص القرار مطلوب قبل طرحه للتصويت."));
            try
            {
                ValidateRule(resolution.Rule);
            }
            catch (ArgumentException ex)
            {
                issues.Add(new("RESOLUTION_RULE_INVALID", ex.Message));
            }
            if (resolution.EffectiveOn.HasValue &&
                resolution.EffectiveOn.Value <
                    DateOnly.FromDateTime(meeting.ScheduledAt))
                issues.Add(new("RESOLUTION_EFFECTIVE_BEFORE_MEETING",
                    "تاريخ سريان القرار قبل تاريخ الاجتماع."));
            return issues;
        }
    }
}
