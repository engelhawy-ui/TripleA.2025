
namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// خطة 4 — مهمة 57 (تحصيل اتحاد الملاك): سياسة إنذار
    /// وتصعيد كما قررها الاتحاد نفسه، وجدول تقسيط متأخرات
    /// وتقييمه، ونسبة تحصيل. منطق نقي (BCL وdecimal فقط):
    /// لا قاعدة بيانات ولا واجهة ولا قيم «قانونية» مفترضة —
    /// العتبات والغرامة تأتي من سياسة محفوظة صريحة، وغيابها
    /// يعني لا مرحلة إنذار ولا غرامة، لا أرقامًا مخترعة.
    /// الغرامة المحسوبة عرضٌ للقرار، لا تُقيد على الوحدة
    /// تلقائيًا من هنا أبدًا.
    /// </summary>
    public sealed record OwnersCollectionPolicy(
        int GraceDays,
        int FirstReminderDays,
        int? SecondReminderDays,
        int? EscalationDays,
        int? LegalReferralDays,
        decimal? LateFeePercent,
        decimal? LateFeeCapAmount);

    /// <summary>مرحلة متابعة متأخرات وحدة بحسب سياسة الاتحاد.</summary>
    public enum OwnersCollectionStage
    {
        /// <summary>لا متبقٍ متأخر أصلًا.</summary>
        Current = 0,
        /// <summary>متأخر داخل أيام السماح.</summary>
        WithinGrace = 1,
        /// <summary>بعد السماح وقبل الإنذار الأول.</summary>
        OverdueBeforeReminder = 2,
        FirstReminder = 3,
        SecondReminder = 4,
        Escalated = 5,
        LegalReferral = 6
    }

    public static class OwnersCollectionStageExtensions
    {
        public static string ArabicName(
            this OwnersCollectionStage stage) => stage switch
        {
            OwnersCollectionStage.Current => "لا متأخرات",
            OwnersCollectionStage.WithinGrace =>
                "متأخر داخل السماح",
            OwnersCollectionStage.OverdueBeforeReminder =>
                "متأخر — قبل الإنذار الأول",
            OwnersCollectionStage.FirstReminder => "إنذار أول",
            OwnersCollectionStage.SecondReminder => "إنذار ثانٍ",
            OwnersCollectionStage.Escalated =>
                "مصعَّد لمجلس الاتحاد",
            OwnersCollectionStage.LegalReferral =>
                "مرشح للإحالة القانونية",
            _ => throw new OwnersUnionFundException(
                $"مرحلة تحصيل غير معروفة: {(int)stage}.")
        };
    }

    /// <summary>
    /// تقييم متأخرات وحدة واحدة: المرحلة، وأقصى أيام تأخر،
    /// وإجراء مقترح نصي، وغرامة عرض إن عرّفتها السياسة.
    /// </summary>
    public sealed record OwnersCollectionAssessment(
        string UnitId,
        string? UnitLabel,
        decimal OverdueAmount,
        int MaxDaysOverdue,
        OwnersCollectionStage Stage,
        string SuggestedAction,
        decimal? IndicativeLateFee);

    public static class OwnersCollectionPolicyLogic
    {
        /// <summary>تحقق ترتيب عتبات السياسة تصاعديًا بلا فجوات منطقية.</summary>
        public static OwnersCollectionPolicy Validate(
            OwnersCollectionPolicy policy)
        {
            if (policy == null)
                throw Fail("سياسة التحصيل مطلوبة.");
            if (policy.GraceDays < 0)
                throw Fail("أيام السماح لا تكون سالبة.");
            if (policy.FirstReminderDays < policy.GraceDays)
                throw Fail(
                    "الإنذار الأول لا يسبق نهاية أيام السماح.");
            if (policy.SecondReminderDays is { } second
                && second < policy.FirstReminderDays)
                throw Fail("الإنذار الثاني لا يسبق الأول.");
            if (policy.EscalationDays is { } escalation)
            {
                if (policy.SecondReminderDays == null)
                    throw Fail(
                        "التصعيد يحتاج إنذارًا ثانيًا معرّفًا قبله.");
                if (escalation < policy.SecondReminderDays.Value)
                    throw Fail("التصعيد لا يسبق الإنذار الثاني.");
            }
            if (policy.LegalReferralDays is { } legal)
            {
                if (policy.EscalationDays == null)
                    throw Fail(
                        "الإحالة القانونية تحتاج مرحلة تصعيد قبلها.");
                if (legal < policy.EscalationDays.Value)
                    throw Fail("الإحالة لا تسبق التصعيد.");
            }
            if (policy.LateFeePercent is { } percent
                && (percent < 0m || percent > 100m))
                throw Fail("نسبة غرامة التأخير بين صفر و100.");
            if (policy.LateFeeCapAmount is { } cap && cap < 0m)
                throw Fail("سقف غرامة التأخير لا يكون سالبًا.");
            return policy;
        }

        /// <summary>
        /// مرحلة وحدة من أقصى أيام تأخرها. التأخر يبدأ من
        /// اليوم التالي للاستحقاق (كما في الأعمار): صفر أو
        /// أقل يعني لا متأخرات.
        /// </summary>
        public static OwnersCollectionStage StageFor(
            OwnersCollectionPolicy policy, int maxDaysOverdue)
        {
            Validate(policy);
            if (maxDaysOverdue <= 0)
                return OwnersCollectionStage.Current;
            if (maxDaysOverdue <= policy.GraceDays)
                return OwnersCollectionStage.WithinGrace;
            if (policy.LegalReferralDays is { } legal
                && maxDaysOverdue >= legal)
                return OwnersCollectionStage.LegalReferral;
            if (policy.EscalationDays is { } escalation
                && maxDaysOverdue >= escalation)
                return OwnersCollectionStage.Escalated;
            if (policy.SecondReminderDays is { } second
                && maxDaysOverdue >= second)
                return OwnersCollectionStage.SecondReminder;
            if (maxDaysOverdue >= policy.FirstReminderDays)
                return OwnersCollectionStage.FirstReminder;
            return OwnersCollectionStage.OverdueBeforeReminder;
        }

        /// <summary>
        /// غرامة عرض على المتأخر بعد السماح فقط، بنسبة
        /// السياسة وسقفها إن عُرّفا؛ null إن لا غرامة معرّفة
        /// أو لا تأخر بعد السماح. لا تُقيد تلقائيًا أبدًا.
        /// </summary>
        public static decimal? IndicativeLateFee(
            OwnersCollectionPolicy policy, decimal overdueAmount,
            int maxDaysOverdue)
        {
            Validate(policy);
            if (overdueAmount < 0m)
                throw Fail("مبلغ المتأخرات لا يكون سالبًا.");
            if (policy.LateFeePercent == null
                || overdueAmount == 0m
                || maxDaysOverdue <= policy.GraceDays)
                return null;
            decimal fee = Math.Round(
                overdueAmount * policy.LateFeePercent.Value / 100m,
                2, MidpointRounding.AwayFromZero);
            if (policy.LateFeeCapAmount is { } cap && fee > cap)
                fee = cap;
            return fee;
        }

        /// <summary>
        /// تقييم كل وحدة عليها متبقٍ من لقطات المطالبات
        /// نفسها التي تبني الأعمار، مرتبًا بالأشد تأخرًا ثم
        /// الأكبر متأخرًا. الوحدات بلا متأخر تبقى بمرحلة
        /// «لا متأخرات» إن عليها متبقٍ غير مستحق.
        /// </summary>
        public static IReadOnlyList<OwnersCollectionAssessment>
            Assess(
                OwnersCollectionPolicy policy,
                IReadOnlyList<OwnersClaimSnapshot> claims,
                DateTime asOf)
        {
            Validate(policy);
            var aging = OwnersArrearsAgingBuilder.Build(claims, asOf);
            return aging.Rows
                .Select(row =>
                {
                    var stage = StageFor(policy, row.MaxDaysOverdue);
                    return new OwnersCollectionAssessment(
                        row.UnitId, row.UnitLabel,
                        row.Buckets.OverdueTotal, row.MaxDaysOverdue,
                        stage, SuggestedAction(stage),
                        IndicativeLateFee(policy,
                            row.Buckets.OverdueTotal,
                            row.MaxDaysOverdue));
                })
                .OrderByDescending(a => a.MaxDaysOverdue)
                .ThenByDescending(a => a.OverdueAmount)
                .ThenBy(a => a.UnitId, StringComparer.Ordinal)
                .ToList();
        }

        public static string SuggestedAction(
            OwnersCollectionStage stage) => stage switch
        {
            OwnersCollectionStage.Current =>
                "لا إجراء — لا متأخرات.",
            OwnersCollectionStage.WithinGrace =>
                "متابعة عادية داخل السماح، بلا إنذار.",
            OwnersCollectionStage.OverdueBeforeReminder =>
                "تذكير ودي قبل موعد الإنذار الأول.",
            OwnersCollectionStage.FirstReminder =>
                "إرسال الإنذار الأول وتوثيق تاريخه.",
            OwnersCollectionStage.SecondReminder =>
                "إرسال الإنذار الثاني وعرض تقسيط موثق.",
            OwnersCollectionStage.Escalated =>
                "عرض على مجلس الاتحاد لقرار تصعيد موثق.",
            OwnersCollectionStage.LegalReferral =>
                "قرار مجلس بالإحالة القانونية أو تسوية موثقة.",
            _ => throw new OwnersUnionFundException(
                $"مرحلة تحصيل غير معروفة: {(int)stage}.")
        };

        private static OwnersUnionFundException Fail(string message) =>
            new(message);
    }

    /// <summary>
    /// نسبة تحصيل: محصّل على مطالب غير ملغاة. بلا مطالبات
    /// النسبة غير معرّفة (null) لا صفرًا ولا مئة مخترعة.
    /// </summary>
    public sealed record OwnersCollectionRate(
        decimal TotalCharged,
        decimal TotalCollected,
        decimal TotalRemaining,
        decimal? RatePercent);

    public static class OwnersCollectionRateLogic
    {
        public static OwnersCollectionRate FromClaims(
            IReadOnlyList<OwnersClaimSnapshot> claims)
        {
            if (claims == null)
                throw new OwnersUnionFundException(
                    "قائمة مطالبات نسبة التحصيل مطلوبة.");
            var active = claims
                .Where(c => c.Status != OwnersClaimStatus.Cancelled)
                .ToList();
            decimal charged = active.Sum(c => c.Amount);
            decimal collected = active.Sum(c => c.Allocated);
            return Build(charged, collected);
        }

        public static OwnersCollectionRate Build(
            decimal totalCharged, decimal totalCollected)
        {
            if (totalCharged < 0m || totalCollected < 0m)
                throw new OwnersUnionFundException(
                    "إجماليات التحصيل لا تكون سالبة.");
            decimal remaining = totalCharged - totalCollected;
            decimal? rate = totalCharged == 0m
                ? null
                : Math.Round(totalCollected / totalCharged * 100m,
                    2, MidpointRounding.AwayFromZero);
            return new OwnersCollectionRate(
                totalCharged, totalCollected, remaining, rate);
        }
    }

    /// <summary>قسط واحد مشتق من اتفاق تقسيط.</summary>
    public sealed record OwnersInstallmentDue(
        int Number, DateOnly DueDate, decimal Amount);

    /// <summary>
    /// موقف اتفاق تقسيط في تاريخ: مستحق حتى اليوم، ومسدد
    /// منذ الاتفاق، ومتأخر عن الجدول، والقسط التالي،
    /// وهل اكتمل أو تعثر (متأخر عن الجدول بعد السماح).
    /// </summary>
    public sealed record OwnersInstallmentAssessment(
        IReadOnlyList<OwnersInstallmentDue> Schedule,
        decimal DueToDate,
        decimal PaidSinceAgreement,
        decimal BehindSchedule,
        OwnersInstallmentDue? NextDue,
        bool IsCompleted,
        bool IsInDefault);

    public static class OwnersInstallmentLogic
    {
        /// <summary>
        /// جدول أقساط متساوية بقرشين، والقسط الأخير يمتص
        /// كسر التقريب فيساوي المجموع الإجمالي تمامًا.
        /// مواعيد مشتقة من أول استحقاق بفاصل شهري ثابت
        /// (31 يناير ثم آخر فبراير ثم 31 مارس بلا انحراف).
        /// </summary>
        public static IReadOnlyList<OwnersInstallmentDue> Schedule(
            decimal totalAmount, int installmentCount,
            DateOnly firstDueDate, int intervalMonths)
        {
            if (totalAmount <= 0m)
                throw Fail("إجمالي التقسيط يجب أن يكون موجبًا.");
            if (installmentCount < 1)
                throw Fail("عدد الأقساط واحد على الأقل.");
            if (intervalMonths < 1)
                throw Fail("فاصل الأقساط شهر واحد على الأقل.");
            if (firstDueDate == default)
                throw Fail("أول استحقاق للتقسيط مطلوب.");
            if (Math.Round(totalAmount, 2) != totalAmount)
                throw Fail("إجمالي التقسيط بقرشين على الأكثر.");

            decimal each = Math.Round(
                totalAmount / installmentCount, 2,
                MidpointRounding.AwayFromZero);
            var schedule = new List<OwnersInstallmentDue>();
            decimal assigned = 0m;
            for (int i = 0; i < installmentCount; i++)
            {
                decimal amount = i == installmentCount - 1
                    ? totalAmount - assigned
                    : each;
                if (amount <= 0m)
                    throw Fail(
                        "الإجمالي أصغر من أن يُقسّط على هذا العدد " +
                        "بأقساط موجبة — قلّل عدد الأقساط.");
                assigned += amount;
                schedule.Add(new OwnersInstallmentDue(
                    i + 1,
                    firstDueDate.AddMonths(i * intervalMonths),
                    amount));
            }
            return schedule;
        }

        public static OwnersInstallmentAssessment Assess(
            decimal totalAmount, int installmentCount,
            DateOnly firstDueDate, int intervalMonths,
            int graceDays, decimal paidSinceAgreement,
            DateOnly asOf)
        {
            if (graceDays < 0)
                throw Fail("سماح التقسيط لا يكون سالبًا.");
            if (paidSinceAgreement < 0m)
                throw Fail("المسدد من التقسيط لا يكون سالبًا.");
            if (asOf == default)
                throw Fail("تاريخ تقييم التقسيط مطلوب.");
            var schedule = Schedule(totalAmount, installmentCount,
                firstDueDate, intervalMonths);
            decimal dueToDate = schedule
                .Where(d => d.DueDate <= asOf).Sum(d => d.Amount);
            decimal behind = Math.Max(0m,
                dueToDate - paidSinceAgreement);
            var next = schedule.FirstOrDefault(d =>
                schedule.Where(x => x.Number <= d.Number)
                    .Sum(x => x.Amount) > paidSinceAgreement);
            bool completed = paidSinceAgreement >= totalAmount;
            // التعثر: قسط فات استحقاقه وسماحه ولم يغطِّه المسدد.
            bool inDefault = !completed && schedule.Any(d =>
                d.DueDate.AddDays(graceDays) < asOf
                && schedule.Where(x => x.Number <= d.Number)
                    .Sum(x => x.Amount) > paidSinceAgreement);
            return new OwnersInstallmentAssessment(
                schedule, dueToDate, paidSinceAgreement, behind,
                completed ? null : next, completed, inDefault);
        }

        private static OwnersUnionFundException Fail(string message) =>
            new(message);
    }
}
