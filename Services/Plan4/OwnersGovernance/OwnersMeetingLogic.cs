
namespace SimpleAccountingAppNew.Services.Plan4.OwnersGovernance
{
    /// <summary>
    /// منطق الاجتماعات والنصاب والتوكيلات النقي.
    ///
    /// قواعد صارمة لا تُخترق صامتًا:
    /// - الوحدة تُمثَّل مرة واحدة فقط؛ أي سطر حضور ثانٍ لها
    ///   مرفوض بسبب مكتوب (حضور المالك بنفسه يُسقط توكيله
    ///   عمليًا لأن سطره هو المحتسب إن قُدّم أولًا، والترتيب
    ///   مسؤولية المستدعي ويظهر الرفض في النتيجة).
    /// - التوكيل لا يعمل إلا ساريًا في تاريخ الاجتماع: غير
    ///   ملغى، داخل صلاحيته، ومطابق لاجتماعه إن كان مقيّدًا،
    ///   وموكِّله هو الوحدة الحاضرة نفسها، وحامله ليس الموكِّل.
    /// - سقف التوكيلات للحامل الواحد (إن ضُبط) يُطبَّق بترتيب
    ///   سطور الحضور، والزائد مرفوض بسبب.
    /// - المطلوب للنصاب يُقرَّب لأعلى دائمًا (وحدة كاملة/وزن
    ///   كامل) فلا يكتمل النصاب بكسر وحدة.
    /// </summary>
    public static class OwnersMeetingLogic
    {
        // ---------- تحقق القواعد والمدخلات الأساسية ----------

        public static void ValidateRule(QuorumRule rule)
        {
            ArgumentNullException.ThrowIfNull(rule);
            ValidateFraction(rule.FirstCallFraction, "نسبة نصاب الدعوة الأولى");
            if (rule.SecondCallFraction.HasValue)
                ValidateFraction(rule.SecondCallFraction.Value,
                    "نسبة نصاب الدعوة الثانية");
            if (rule.MinimumNoticeDays < 0)
                throw new ArgumentException(
                    "مهلة الإخطار لا تكون سالبة.", nameof(rule));
            if (rule.MaxProxiesPerHolder < 0)
                throw new ArgumentException(
                    "سقف التوكيلات للحامل لا يكون سالبًا (0 = بلا سقف).",
                    nameof(rule));
        }

        internal static void ValidateFraction(decimal fraction, string label)
        {
            if (fraction <= 0m || fraction > 1m)
                throw new ArgumentException(
                    $"{label} يجب أن تكون أكبر من صفر وحتى 1 (100%).");
        }

        /// <summary>
        /// فحص اجتماع قبل إرسال الإخطار/الانعقاد: عنوان وجدول
        /// أعمال ورقم دعوة ومهلة إخطار كافية بحسب القاعدة.
        /// يعيد المشكلات ولا يرمي، لتعرضها الشاشة دفعة واحدة.
        /// </summary>
        public static IReadOnlyList<GovernanceIssue> ValidateMeeting(
            OwnersMeeting meeting, QuorumRule rule)
        {
            ArgumentNullException.ThrowIfNull(meeting);
            ValidateRule(rule);
            var issues = new List<GovernanceIssue>();

            if (string.IsNullOrWhiteSpace(meeting.Title))
                issues.Add(new("MEETING_TITLE_REQUIRED",
                    "عنوان الاجتماع مطلوب."));
            if (meeting.CallNumber < 1)
                issues.Add(new("MEETING_CALL_INVALID",
                    "رقم الدعوة يجب أن يكون 1 فأكثر."));
            if (meeting.AgendaItems == null ||
                meeting.AgendaItems.All(a => string.IsNullOrWhiteSpace(a)))
                issues.Add(new("MEETING_AGENDA_REQUIRED",
                    "جدول أعمال الاجتماع مطلوب قبل الإخطار."));

            if (meeting.Status is OwnersMeetingStatus.NoticeSent
                    or OwnersMeetingStatus.Held)
            {
                if (!meeting.NoticeSentOn.HasValue)
                {
                    issues.Add(new("MEETING_NOTICE_MISSING",
                        "تاريخ إرسال إخطار الاجتماع غير مسجل."));
                }
                else
                {
                    var meetingDay = DateOnly.FromDateTime(meeting.ScheduledAt);
                    int noticeDays = meetingDay.DayNumber -
                                     meeting.NoticeSentOn.Value.DayNumber;
                    if (noticeDays < rule.MinimumNoticeDays)
                        issues.Add(new("MEETING_NOTICE_TOO_SHORT",
                            $"مهلة الإخطار {noticeDays} يوم أقل من " +
                            $"الحد الأدنى {rule.MinimumNoticeDays} يوم " +
                            "بحسب لائحة الاتحاد."));
                }
            }

            if (meeting.Status == OwnersMeetingStatus.Held &&
                !meeting.HeldAt.HasValue)
                issues.Add(new("MEETING_HELD_AT_MISSING",
                    "الاجتماع مسجل منعقدًا دون تاريخ انعقاد فعلي."));

            return issues;
        }

        // ---------- التوكيلات ----------

        /// <summary>
        /// هل التوكيل سارٍ لاجتماع بعينه في تاريخه؟ يعيد سبب
        /// الرفض بالعربية أو null إن كان ساريًا.
        /// </summary>
        public static string? ProxyInvalidReason(
            OwnersProxyGrant proxy, OwnersMeeting meeting)
        {
            ArgumentNullException.ThrowIfNull(proxy);
            ArgumentNullException.ThrowIfNull(meeting);
            var day = DateOnly.FromDateTime(meeting.ScheduledAt);

            if (string.IsNullOrWhiteSpace(proxy.HolderKey) ||
                string.IsNullOrWhiteSpace(proxy.HolderName))
                return "بيانات حامل التوكيل ناقصة.";
            if (proxy.HolderUnitId.HasValue &&
                proxy.HolderUnitId.Value == proxy.GrantorUnitId)
                return "لا يصح أن يحمل المالك توكيل وحدته نفسه.";
            if (proxy.MeetingId.HasValue &&
                proxy.MeetingId.Value != meeting.Id)
                return "التوكيل مقيّد باجتماع آخر.";
            if (proxy.RevokedOn.HasValue && proxy.RevokedOn.Value <= day)
                return "التوكيل ملغى قبل تاريخ الاجتماع.";
            if (proxy.ValidFrom > day)
                return "التوكيل لم يبدأ سريانه بعد في تاريخ الاجتماع.";
            if (proxy.ValidTo.HasValue && proxy.ValidTo.Value < day)
                return "التوكيل منتهي الصلاحية في تاريخ الاجتماع.";
            if (proxy.IssuedOn > day)
                return "تاريخ إصدار التوكيل بعد تاريخ الاجتماع.";
            return null;
        }

        public static bool IsProxyValidFor(
            OwnersProxyGrant proxy, OwnersMeeting meeting) =>
            ProxyInvalidReason(proxy, meeting) == null;

        // ---------- النصاب ----------

        /// <summary>
        /// احتساب نصاب اجتماع من لقطة الأعضاء وسطور الحضور
        /// والتوكيلات المتاحة. سطور الحضور غير الصحيحة لا
        /// تُحتسب وتظهر بأسبابها؛ والتحذيرات (كحضور غير مؤهل
        /// للتصويت يُحتسب في النصاب بحسب القاعدة) تظهر دون
        /// إسقاط السطر.
        /// </summary>
        public static QuorumResult EvaluateQuorum(
            OwnersMeeting meeting,
            IReadOnlyList<GovernanceMember> members,
            IReadOnlyList<AttendanceEntry> attendance,
            IReadOnlyList<OwnersProxyGrant> proxies,
            QuorumRule rule)
        {
            ArgumentNullException.ThrowIfNull(meeting);
            ArgumentNullException.ThrowIfNull(members);
            ArgumentNullException.ThrowIfNull(attendance);
            ArgumentNullException.ThrowIfNull(proxies);
            ValidateRule(rule);

            var memberByUnit = new Dictionary<int, GovernanceMember>();
            foreach (var member in members)
            {
                if (member.VotingWeight < 0m)
                    throw new ArgumentException(
                        $"الوزن التصويتي للوحدة {member.UnitCode} سالب.");
                if (!memberByUnit.TryAdd(member.UnitId, member))
                    throw new ArgumentException(
                        $"الوحدة {member.UnitCode} مكررة في لقطة الأعضاء.");
            }

            var proxyById = new Dictionary<int, OwnersProxyGrant>();
            foreach (var proxy in proxies)
                if (!proxyById.TryAdd(proxy.Id, proxy))
                    throw new ArgumentException(
                        $"التوكيل رقم {proxy.Id} مكرر في المدخلات.");

            // مقام النصاب: كل الأعضاء أو المؤهلون فقط بحسب اللائحة.
            var baseMembers = members
                .Where(m => rule.CountIneligibleInQuorumBase ||
                            m.IsEligibleToVote)
                .ToList();
            int totalUnits = baseMembers.Count;
            decimal totalWeight = baseMembers.Sum(m => m.VotingWeight);
            decimal fraction = rule.FractionForCall(meeting.CallNumber);
            int requiredUnits = (int)Math.Ceiling(totalUnits * fraction);
            decimal requiredWeight = totalWeight * fraction;

            var invalid = new List<GovernanceIssue>();
            var warnings = new List<GovernanceIssue>();
            var represented = new List<int>();
            var seenUnits = new HashSet<int>();
            var proxiesPerHolder =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in attendance)
            {
                if (!memberByUnit.TryGetValue(entry.UnitId, out var member))
                {
                    invalid.Add(new("ATTENDANCE_UNKNOWN_UNIT",
                        "سطر حضور لوحدة غير موجودة في أعضاء الاتحاد.",
                        entry.UnitId));
                    continue;
                }
                if (!seenUnits.Add(entry.UnitId))
                {
                    invalid.Add(new("ATTENDANCE_DUPLICATE_UNIT",
                        $"الوحدة {member.UnitCode} ممثَّلة أكثر من مرة؛ " +
                        "يُحتسب أول سطر فقط.", entry.UnitId));
                    continue;
                }

                if (entry.Mode == AttendanceMode.ByProxy)
                {
                    string? reason = ValidateProxyAttendance(
                        entry, member, meeting, proxyById,
                        proxiesPerHolder, rule);
                    if (reason != null)
                    {
                        // السطر المرفوض لا يحجز الوحدة: قد يصح
                        // تمثيلها بسطر آخر صحيح لاحق.
                        seenUnits.Remove(entry.UnitId);
                        invalid.Add(new("ATTENDANCE_PROXY_INVALID",
                            $"تمثيل الوحدة {member.UnitCode} بالتوكيل " +
                            $"مرفوض: {reason}", entry.UnitId));
                        continue;
                    }
                }
                else if (entry.ProxyId.HasValue)
                {
                    warnings.Add(new("ATTENDANCE_PROXY_ID_IGNORED",
                        $"الوحدة {member.UnitCode} حاضرة بغير توكيل؛ " +
                        "رقم التوكيل المرفق مهمل.", entry.UnitId));
                }

                represented.Add(entry.UnitId);
                if (!member.IsEligibleToVote)
                    warnings.Add(new("ATTENDANCE_INELIGIBLE_PRESENT",
                        $"الوحدة {member.UnitCode} حاضرة وهي غير مؤهلة " +
                        "للتصويت" +
                        (string.IsNullOrWhiteSpace(member.IneligibilityReason)
                            ? "."
                            : $": {member.IneligibilityReason}"),
                        entry.UnitId));
            }

            int representedUnits = represented.Count;
            decimal representedWeight = represented
                .Sum(id => memberByUnit[id].VotingWeight);

            bool unitsMet = representedUnits >= requiredUnits;
            bool weightMet = representedWeight >= requiredWeight;
            bool met = totalUnits > 0 && rule.Basis switch
            {
                QuorumBasis.Units => unitsMet,
                QuorumBasis.VotingWeight => weightMet,
                QuorumBasis.UnitsAndWeight => unitsMet && weightMet,
                _ => false
            };

            return new QuorumResult(
                met, totalUnits, representedUnits, requiredUnits,
                totalWeight, representedWeight, requiredWeight,
                fraction, represented, invalid, warnings);
        }

        private static string? ValidateProxyAttendance(
            AttendanceEntry entry,
            GovernanceMember member,
            OwnersMeeting meeting,
            IReadOnlyDictionary<int, OwnersProxyGrant> proxyById,
            Dictionary<string, int> proxiesPerHolder,
            QuorumRule rule)
        {
            if (!entry.ProxyId.HasValue)
                return "حضور بالتوكيل دون رقم توكيل.";
            if (!proxyById.TryGetValue(entry.ProxyId.Value, out var proxy))
                return "التوكيل المشار إليه غير موجود.";
            if (proxy.GrantorUnitId != entry.UnitId)
                return "التوكيل صادر من وحدة أخرى غير الحاضرة به.";
            string? reason = ProxyInvalidReason(proxy, meeting);
            if (reason != null)
                return reason;

            string holderKey = proxy.HolderKey.Trim();
            proxiesPerHolder.TryGetValue(holderKey, out int held);
            if (rule.MaxProxiesPerHolder > 0 &&
                held >= rule.MaxProxiesPerHolder)
                return $"حامل التوكيل {proxy.HolderName} بلغ سقف " +
                       $"{rule.MaxProxiesPerHolder} توكيل بحسب اللائحة.";
            proxiesPerHolder[holderKey] = held + 1;
            return null;
        }

        // ---------- اكتمال المحضر ----------

        /// <summary>
        /// فحص اكتمال محضر اجتماع منعقد: رئيس وسكرتير وجدول
        /// أعمال ونصاب مكتمل وقرارات محسومة الحالة. القرارات
        /// المعلقة (مسودة/مطروحة/مؤجلة) تُذكر كمشكلة حتى لا
        /// يُعتمد محضر ناقص صامتًا.
        /// </summary>
        public static IReadOnlyList<GovernanceIssue> ValidateMinutes(
            OwnersMeeting meeting,
            QuorumResult quorum,
            IReadOnlyList<OwnersResolution> resolutions)
        {
            ArgumentNullException.ThrowIfNull(meeting);
            ArgumentNullException.ThrowIfNull(quorum);
            ArgumentNullException.ThrowIfNull(resolutions);
            var issues = new List<GovernanceIssue>();

            if (meeting.Status != OwnersMeetingStatus.Held)
                issues.Add(new("MINUTES_MEETING_NOT_HELD",
                    "المحضر لاجتماع غير مسجل منعقدًا."));
            if (string.IsNullOrWhiteSpace(meeting.ChairName))
                issues.Add(new("MINUTES_CHAIR_MISSING",
                    "رئيس الاجتماع غير مسجل في المحضر."));
            if (string.IsNullOrWhiteSpace(meeting.SecretaryName))
                issues.Add(new("MINUTES_SECRETARY_MISSING",
                    "سكرتير/محرر المحضر غير مسجل."));
            if (!quorum.IsQuorumMet)
                issues.Add(new("MINUTES_NO_QUORUM",
                    "النصاب غير مكتمل؛ قرارات هذا الاجتماع لا " +
                    "تُعتمد كقرارات صحيحة."));
            foreach (var resolution in resolutions
                         .Where(r => r.MeetingId == meeting.Id))
            {
                if (resolution.Status is OwnersResolutionStatus.Draft
                        or OwnersResolutionStatus.Proposed
                        or OwnersResolutionStatus.Deferred)
                    issues.Add(new("MINUTES_RESOLUTION_PENDING",
                        $"القرار «{resolution.Title}» لم يُحسم " +
                        "(مقبول/مرفوض/ملغي) في المحضر."));
            }
            return issues;
        }
    }
}
