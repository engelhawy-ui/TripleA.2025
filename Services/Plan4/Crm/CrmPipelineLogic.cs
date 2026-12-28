
namespace SimpleAccountingAppNew.Services.Plan4.Crm
{
    /// <summary>
    /// منطق CRM الخفيف النقي (خطة 4، مسار 4/20): مراحل واحتمال
    /// وقيمة مرجحة ومتابعات متأخرة وملخص خط فرص. BCL فقط، بلا
    /// قاعدة ولا واجهة ولا حفظ ولا إرسال، وكل المبالغ decimal.
    /// القيمة المجهولة لا تُعامل صفرًا: تخرج فارغة ويُعدّ أصحابها.
    /// </summary>
    public static class CrmPipelineLogic
    {
        private static decimal Round(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        public static string StageLabel(CrmStage stage) =>
            stage switch
            {
                CrmStage.New => "جديدة",
                CrmStage.Qualified => "مؤهلة",
                CrmStage.Proposal => "عرض سعر",
                CrmStage.Negotiation => "تفاوض",
                CrmStage.Won => "مكسب",
                CrmStage.Lost => "خسارة",
                _ => "غير معروفة"
            };

        public static string FollowUpLabel(CrmFollowUpState state) =>
            state switch
            {
                CrmFollowUpState.Closed => "مغلقة",
                CrmFollowUpState.NotScheduled => "بلا موعد متابعة",
                CrmFollowUpState.Overdue => "متابعة متأخرة",
                CrmFollowUpState.DueToday => "متابعة اليوم",
                CrmFollowUpState.Upcoming => "متابعة قادمة",
                _ => "غير معروفة"
            };

        public static bool IsOpen(CrmOpportunity opportunity) =>
            opportunity.Stage is not (CrmStage.Won or CrmStage.Lost);

        /// <summary>
        /// الاحتمال الافتراضي لكل مرحلة بالنسبة المئوية. هذه قيم
        /// تشغيلية قابلة للتجاوز يدويًا لكل فرصة، وليست بيانات عميل.
        /// </summary>
        public static decimal DefaultProbability(CrmStage stage) =>
            stage switch
            {
                CrmStage.New => 10m,
                CrmStage.Qualified => 25m,
                CrmStage.Proposal => 50m,
                CrmStage.Negotiation => 75m,
                CrmStage.Won => 100m,
                CrmStage.Lost => 0m,
                _ => 0m
            };

        /// <summary>
        /// الاحتمال الفعلي: اليدوي إن وُجد، وإلا افتراضي المرحلة.
        /// المكسب دائمًا 100 والخسارة دائمًا صفر مهما أُدخل يدويًا.
        /// </summary>
        public static decimal EffectiveProbability(
            CrmOpportunity opportunity) =>
            opportunity.Stage switch
            {
                CrmStage.Won => 100m,
                CrmStage.Lost => 0m,
                _ => opportunity.ProbabilityPercent
                    ?? DefaultProbability(opportunity.Stage)
            };

        /// <summary>
        /// الاحتمال الفعلي بجدول افتراضيات مخصص: إن لم يوجد احتمال
        /// يدوي ولا افتراضي للمرحلة في الجدول خرج فارغًا، فلا
        /// يُخترع احتمال من خارج ما أعطاه المستدعي.
        /// </summary>
        public static decimal? EffectiveProbability(
            CrmOpportunity opportunity,
            IReadOnlyDictionary<CrmStage, decimal> stageDefaults)
        {
            if (opportunity.Stage == CrmStage.Won) return 100m;
            if (opportunity.Stage == CrmStage.Lost) return 0m;
            if (opportunity.ProbabilityPercent is { } manual)
                return manual;
            return stageDefaults.TryGetValue(
                opportunity.Stage, out var fallback)
                ? fallback
                : null;
        }

        public static CrmProbabilitySource ProbabilitySourceOf(
            CrmOpportunity opportunity) =>
            opportunity.Stage is CrmStage.Won or CrmStage.Lost
                ? CrmProbabilitySource.ClosedStage
                : opportunity.ProbabilityPercent is not null
                    ? CrmProbabilitySource.Manual
                    : CrmProbabilitySource.StageDefault;

        /// <summary>
        /// القيمة المرجحة = القيمة التقديرية × الاحتمال الفعلي،
        /// مقرّبة لخانتين. فارغة إن كانت القيمة نفسها غير معروفة.
        /// </summary>
        public static decimal? WeightedValue(
            CrmOpportunity opportunity) =>
            opportunity.EstimatedValue is { } value
                ? Round(value * EffectiveProbability(opportunity) / 100m)
                : null;

        /// <summary>القيمة المرجحة بجدول افتراضيات مخصص، وفارغة إن نقص أي مدخل.</summary>
        public static decimal? WeightedValue(
            CrmOpportunity opportunity,
            IReadOnlyDictionary<CrmStage, decimal> stageDefaults) =>
            opportunity.EstimatedValue is { } value
                && EffectiveProbability(opportunity, stageDefaults)
                    is { } probability
                ? Round(value * probability / 100m)
                : null;

        public static CrmFollowUpState FollowUpStateOn(
            CrmOpportunity opportunity, DateOnly today)
        {
            if (!IsOpen(opportunity)) return CrmFollowUpState.Closed;
            if (opportunity.NextFollowUpDate is not { } due)
                return CrmFollowUpState.NotScheduled;
            if (due < today) return CrmFollowUpState.Overdue;
            if (due == today) return CrmFollowUpState.DueToday;
            return CrmFollowUpState.Upcoming;
        }

        public static bool IsFollowUpOverdue(
            CrmOpportunity opportunity, DateOnly today) =>
            FollowUpStateOn(opportunity, today)
                == CrmFollowUpState.Overdue;

        /// <summary>أيام تأخر المتابعة، وصفر إن لم تكن متأخرة.</summary>
        public static int FollowUpOverdueDays(
            CrmOpportunity opportunity, DateOnly today) =>
            IsFollowUpOverdue(opportunity, today)
                ? today.DayNumber
                    - opportunity.NextFollowUpDate!.Value.DayNumber
                : 0;

        /// <summary>
        /// الفرص ذات المتابعة المتأخرة، بالأكثر تأخرًا أولًا ثم
        /// الأعلى قيمة معروفة، ومجهولة القيمة بعد المعروفة.
        /// </summary>
        public static IReadOnlyList<CrmOpportunity> OverdueFollowUps(
            IEnumerable<CrmOpportunity> opportunities, DateOnly today) =>
            opportunities
                .Where(o => IsFollowUpOverdue(o, today))
                .OrderByDescending(o => FollowUpOverdueDays(o, today))
                .ThenByDescending(o => o.EstimatedValue ?? -1m)
                .ThenBy(o => o.Id, StringComparer.Ordinal)
                .ToList();

        /// <summary>مهام المتابعة المتأخرة غير المنجزة، بالأقدم موعدًا أولًا.</summary>
        public static IReadOnlyList<CrmFollowUp> OverdueFollowUpTasks(
            IEnumerable<CrmFollowUp> followUps, DateOnly today) =>
            followUps
                .Where(f => f.IsOverdueOn(today))
                .OrderBy(f => f.DueDate)
                .ThenBy(f => f.Id, StringComparer.Ordinal)
                .ToList();

        /// <summary>فرص مفتوحة متابعتها اليوم أو خلال عدد أيام معطى.</summary>
        public static IReadOnlyList<CrmOpportunity> FollowUpsDueWithin(
            IEnumerable<CrmOpportunity> opportunities,
            DateOnly today, int withinDays) =>
            opportunities
                .Where(o => IsOpen(o)
                    && o.NextFollowUpDate is { } due
                    && due >= today
                    && due.DayNumber - today.DayNumber <= withinDays)
                .OrderBy(o => o.NextFollowUpDate)
                .ThenBy(o => o.Id, StringComparer.Ordinal)
                .ToList();

        /// <summary>فرص مفتوحة بلا موعد متابعة أصلًا.</summary>
        public static IReadOnlyList<CrmOpportunity> WithoutFollowUpDate(
            IEnumerable<CrmOpportunity> opportunities) =>
            opportunities
                .Where(o => IsOpen(o) && o.NextFollowUpDate is null)
                .OrderBy(o => o.Id, StringComparer.Ordinal)
                .ToList();

        /// <summary>
        /// فرص راكدة: مفتوحة وآخر نشاط أقدم من حد أيام يعطيه
        /// المستدعي. من لا تاريخ نشاط لها لا تُحسب راكدة، فالجهل
        /// بالتاريخ ليس دليل ركود.
        /// </summary>
        public static IReadOnlyList<CrmOpportunity> Stale(
            IEnumerable<CrmOpportunity> opportunities,
            DateOnly today, int staleAfterDays) =>
            opportunities
                .Where(o => IsOpen(o)
                    && o.LastActivityDate is { } last
                    && today.DayNumber - last.DayNumber > staleAfterDays)
                .OrderBy(o => o.LastActivityDate)
                .ThenBy(o => o.Id, StringComparer.Ordinal)
                .ToList();

        /// <summary>فرص مفتوحة إغلاقها المتوقع اليوم أو خلال عدد أيام معطى.</summary>
        public static IReadOnlyList<CrmOpportunity> ClosingWithin(
            IEnumerable<CrmOpportunity> opportunities,
            DateOnly today, int withinDays) =>
            opportunities
                .Where(o => IsOpen(o)
                    && o.ExpectedCloseDate is { } close
                    && close >= today
                    && close.DayNumber - today.DayNumber <= withinDays)
                .OrderBy(o => o.ExpectedCloseDate)
                .ThenBy(o => o.Id, StringComparer.Ordinal)
                .ToList();

        /// <summary>
        /// انتقال المرحلة: بين المراحل المفتوحة مسموح في الاتجاهين
        /// (تقدم أو تراجع)، والإغلاق مكسبًا أو خسارة مسموح من أي
        /// مرحلة مفتوحة، والخروج من مرحلة مغلقة لا يكون إلا بإعادة
        /// فتح صريحة إلى مرحلة مفتوحة.
        /// </summary>
        public static bool CanTransition(
            CrmStage from, CrmStage to, bool reopen = false)
        {
            if (from == to) return true;
            var fromClosed = from is CrmStage.Won or CrmStage.Lost;
            var toClosed = to is CrmStage.Won or CrmStage.Lost;
            if (!fromClosed) return true;
            return reopen && !toClosed;
        }

        /// <summary>
        /// نقل فرصة لمرحلة أخرى إن جاز الانتقال، وإلا خرجت فارغة
        /// مع سبب عربي. لا يُغيَّر الاحتمال اليدوي ولا القيمة هنا.
        /// </summary>
        public static CrmOpportunity? Transition(
            CrmOpportunity opportunity, CrmStage to,
            bool reopen, out string? error)
        {
            if (!CanTransition(opportunity.Stage, to, reopen))
            {
                error = "لا يُنقل من مرحلة مغلقة «"
                    + StageLabel(opportunity.Stage)
                    + "» دون إعادة فتح صريحة إلى مرحلة مفتوحة.";
                return null;
            }
            error = null;
            return opportunity with { Stage = to };
        }

        /// <summary>أخطاء التحقق بالعربية، وفارغة إن كانت الفرصة سليمة.</summary>
        public static IReadOnlyList<string> Validate(
            CrmOpportunity opportunity)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(opportunity.Id))
                errors.Add("معرف الفرصة مطلوب.");
            if (string.IsNullOrWhiteSpace(opportunity.ClientName))
                errors.Add("اسم العميل مطلوب.");
            if (string.IsNullOrWhiteSpace(opportunity.Title))
                errors.Add("عنوان الفرصة مطلوب.");
            if (!Enum.IsDefined(opportunity.Stage))
                errors.Add("مرحلة الفرصة غير معروفة.");
            if (opportunity.EstimatedValue is < 0m)
                errors.Add("القيمة التقديرية لا تكون سالبة.");
            if (opportunity.ProbabilityPercent is { } probability
                && (probability < 0m || probability > 100m))
                errors.Add("احتمال الإغلاق بين صفر و100 بالمئة.");
            if (opportunity.LastActivityDate is { } activity
                && opportunity.NextFollowUpDate is { } followUp
                && followUp < activity)
                errors.Add("موعد المتابعة لا يسبق آخر نشاط.");
            if (opportunity.LastActivityDate is { } last
                && opportunity.ExpectedCloseDate is { } close
                && close < last)
                errors.Add("الإغلاق المتوقع لا يسبق آخر نشاط.");
            return errors;
        }

        /// <summary>
        /// ملخص خط الفرص: مجاميع على القيم المعروفة فقط مع عدّ
        /// المجهولة، ونسبة مكسب فارغة إن لم تُغلق فرصة، ومتابعات
        /// متأخرة مرتبة، وتجميع بكل مرحلة بترتيب المراحل.
        /// </summary>
        public static CrmPipelineSummary Summarize(
            IEnumerable<CrmOpportunity> opportunities, DateOnly today)
        {
            var all = opportunities.ToList();
            var open = all.Where(IsOpen).ToList();
            var won = all.Where(o => o.Stage == CrmStage.Won).ToList();
            var lostCount = all.Count(o => o.Stage == CrmStage.Lost);
            var closedCount = won.Count + lostCount;
            var byStage = Enum.GetValues<CrmStage>()
                .Select(stage =>
                {
                    var inStage = all
                        .Where(o => o.Stage == stage).ToList();
                    return new CrmStageSummary(
                        stage,
                        inStage.Count,
                        Round(inStage
                            .Where(o => o.EstimatedValue is not null)
                            .Sum(o => o.EstimatedValue!.Value)),
                        inStage.Count(o => o.EstimatedValue is null),
                        Round(inStage
                            .Select(WeightedValue)
                            .Where(w => w is not null)
                            .Sum(w => w!.Value)));
                })
                .ToList();
            return new CrmPipelineSummary(
                open.Count,
                won.Count,
                lostCount,
                Round(open
                    .Where(o => o.EstimatedValue is not null)
                    .Sum(o => o.EstimatedValue!.Value)),
                open.Count(o => o.EstimatedValue is null),
                Round(open
                    .Select(WeightedValue)
                    .Where(w => w is not null)
                    .Sum(w => w!.Value)),
                Round(won
                    .Where(o => o.EstimatedValue is not null)
                    .Sum(o => o.EstimatedValue!.Value)),
                closedCount == 0
                    ? null
                    : Round(won.Count * 100m / closedCount),
                OverdueFollowUps(all, today),
                byStage);
        }
    }
}
