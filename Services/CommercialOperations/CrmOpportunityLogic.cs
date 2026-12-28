
namespace SimpleAccountingAppNew.Services.CommercialOperations
{
    /// <summary>مراحل فرصة البيع في إدارة علاقات العملاء.</summary>
    public enum OpportunityStage
    {
        /// <summary>عميل محتمل جديد لم يُقيَّم بعد.</summary>
        New,
        /// <summary>مؤهل: احتياج وقدرة مبدئية مؤكدة.</summary>
        Qualified,
        /// <summary>عرض سعر مُرسل أو قيد الإعداد.</summary>
        Proposal,
        /// <summary>تفاوض على السعر أو الشروط.</summary>
        Negotiation,
        /// <summary>مكسب: أُغلقت لصالح المكتب.</summary>
        Won,
        /// <summary>خسارة: أُغلقت دون تعاقد.</summary>
        Lost
    }

    /// <summary>حالة متابعة الفرصة بالنسبة لليوم.</summary>
    public enum FollowUpState
    {
        /// <summary>مغلقة (مكسب أو خسارة) فلا متابعة.</summary>
        Closed,
        /// <summary>مفتوحة بلا تاريخ متابعة محدد.</summary>
        NotScheduled,
        /// <summary>المتابعة متأخرة عن موعدها.</summary>
        Overdue,
        /// <summary>المتابعة مستحقة اليوم.</summary>
        DueToday,
        /// <summary>المتابعة قادمة في موعدها.</summary>
        Upcoming
    }

    /// <summary>
    /// فرصة بيع (بيانات فقط، بلا قاعدة ولا واجهة).
    /// الاحتمال اختياري: إن تُرك فارغًا استُخدم احتمال المرحلة الافتراضي.
    /// </summary>
    public sealed record CrmOpportunity(
        string Id,
        string ClientName,
        string Title,
        OpportunityStage Stage,
        decimal EstimatedValue,
        decimal? ProbabilityPercent = null,
        DateOnly? ExpectedCloseDate = null,
        DateOnly? NextFollowUpDate = null,
        DateOnly? LastActivityDate = null,
        string? OwnerName = null);

    /// <summary>ملخص مرحلة واحدة داخل خط الفرص.</summary>
    public sealed record OpportunityStageSummary(
        OpportunityStage Stage,
        int Count,
        decimal TotalValue,
        decimal WeightedValue);

    /// <summary>ملخص خط الفرص كاملًا في يوم معين.</summary>
    public sealed record OpportunityPipelineSummary(
        int OpenCount,
        int WonCount,
        int LostCount,
        decimal OpenValue,
        decimal WeightedOpenValue,
        decimal WonValue,
        IReadOnlyList<CrmOpportunity> OverdueFollowUps,
        IReadOnlyList<OpportunityStageSummary> ByStage);

    /// <summary>
    /// منطق فرص CRM النقي: مراحل واحتمال افتراضي لكل مرحلة،
    /// قيمة مرجحة بالاحتمال، وكشف المتابعة المتأخرة وترتيبها
    /// بالأقدم تأخرًا. لا حفظ ولا إرسال هنا.
    /// </summary>
    public static class CrmOpportunityLogic
    {
        /// <summary>الاحتمال الافتراضي لكل مرحلة بالنسبة المئوية.</summary>
        public static decimal DefaultProbability(OpportunityStage stage) =>
            stage switch
            {
                OpportunityStage.New => 10m,
                OpportunityStage.Qualified => 25m,
                OpportunityStage.Proposal => 50m,
                OpportunityStage.Negotiation => 75m,
                OpportunityStage.Won => 100m,
                OpportunityStage.Lost => 0m,
                _ => 0m
            };

        public static string StageLabel(OpportunityStage stage) =>
            stage switch
            {
                OpportunityStage.New => "جديدة",
                OpportunityStage.Qualified => "مؤهلة",
                OpportunityStage.Proposal => "عرض سعر",
                OpportunityStage.Negotiation => "تفاوض",
                OpportunityStage.Won => "مكسب",
                OpportunityStage.Lost => "خسارة",
                _ => "غير معروفة"
            };

        public static string FollowUpLabel(FollowUpState state) =>
            state switch
            {
                FollowUpState.Closed => "مغلقة",
                FollowUpState.NotScheduled => "بلا موعد متابعة",
                FollowUpState.Overdue => "متابعة متأخرة",
                FollowUpState.DueToday => "متابعة اليوم",
                FollowUpState.Upcoming => "متابعة قادمة",
                _ => "غير معروفة"
            };

        public static bool IsOpen(CrmOpportunity opportunity) =>
            opportunity.Stage is not (OpportunityStage.Won
                or OpportunityStage.Lost);

        /// <summary>
        /// الاحتمال الفعلي: المُدخل يدويًا إن وُجد، وإلا افتراضي
        /// المرحلة. المكسب دائمًا 100 والخسارة دائمًا صفر مهما أُدخل.
        /// </summary>
        public static decimal EffectiveProbability(
            CrmOpportunity opportunity) =>
            opportunity.Stage switch
            {
                OpportunityStage.Won => 100m,
                OpportunityStage.Lost => 0m,
                _ => opportunity.ProbabilityPercent
                    ?? DefaultProbability(opportunity.Stage)
            };

        /// <summary>القيمة المرجحة = القيمة التقديرية × الاحتمال.</summary>
        public static decimal WeightedValue(CrmOpportunity opportunity) =>
            CommercialMoney.PercentOf(
                opportunity.EstimatedValue,
                EffectiveProbability(opportunity));

        public static FollowUpState FollowUpStateOn(
            CrmOpportunity opportunity, DateOnly today)
        {
            if (!IsOpen(opportunity)) return FollowUpState.Closed;
            if (opportunity.NextFollowUpDate is not { } due)
                return FollowUpState.NotScheduled;
            if (due < today) return FollowUpState.Overdue;
            if (due == today) return FollowUpState.DueToday;
            return FollowUpState.Upcoming;
        }

        public static bool IsFollowUpOverdue(
            CrmOpportunity opportunity, DateOnly today) =>
            FollowUpStateOn(opportunity, today) == FollowUpState.Overdue;

        /// <summary>أيام تأخر المتابعة، وصفر إن لم تكن متأخرة.</summary>
        public static int FollowUpOverdueDays(
            CrmOpportunity opportunity, DateOnly today) =>
            IsFollowUpOverdue(opportunity, today)
                ? today.DayNumber - opportunity.NextFollowUpDate!.Value.DayNumber
                : 0;

        /// <summary>
        /// انتقال المرحلة: بين المراحل المفتوحة مسموح في الاتجاهين
        /// (تقدم أو تراجع)، والإغلاق مكسبًا أو خسارة مسموح من أي
        /// مرحلة مفتوحة، والخروج من مرحلة مغلقة لا يكون إلا بإعادة
        /// فتح صريحة إلى مرحلة مفتوحة.
        /// </summary>
        public static bool CanTransition(
            OpportunityStage from, OpportunityStage to,
            bool reopen = false)
        {
            if (from == to) return true;
            var fromClosed = from is OpportunityStage.Won
                or OpportunityStage.Lost;
            var toClosed = to is OpportunityStage.Won
                or OpportunityStage.Lost;
            if (!fromClosed) return true;
            return reopen && !toClosed;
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
            if (opportunity.EstimatedValue < 0m)
                errors.Add("القيمة التقديرية لا تكون سالبة.");
            if (opportunity.ProbabilityPercent is { } probability
                && !CommercialMoney.IsPercent(probability))
                errors.Add("احتمال الإغلاق بين صفر و100 بالمئة.");
            if (opportunity.LastActivityDate is { } activity
                && opportunity.NextFollowUpDate is { } followUp
                && followUp < activity)
                errors.Add("موعد المتابعة لا يسبق آخر نشاط.");
            return errors;
        }

        /// <summary>
        /// ملخص خط الفرص: قيم المفتوحة والمرجحة والمكسب،
        /// والمتابعات المتأخرة مرتبة بالأكثر تأخرًا ثم الأعلى قيمة،
        /// وتجميع بكل مرحلة بترتيب المراحل.
        /// </summary>
        public static OpportunityPipelineSummary Summarize(
            IEnumerable<CrmOpportunity> opportunities, DateOnly today)
        {
            var all = opportunities.ToList();
            var open = all.Where(IsOpen).ToList();
            var overdue = open
                .Where(o => IsFollowUpOverdue(o, today))
                .OrderByDescending(o => FollowUpOverdueDays(o, today))
                .ThenByDescending(o => o.EstimatedValue)
                .ToList();
            var byStage = Enum.GetValues<OpportunityStage>()
                .Select(stage =>
                {
                    var inStage = all.Where(o => o.Stage == stage).ToList();
                    return new OpportunityStageSummary(
                        stage,
                        inStage.Count,
                        CommercialMoney.Round(
                            inStage.Sum(o => o.EstimatedValue)),
                        CommercialMoney.Round(
                            inStage.Sum(WeightedValue)));
                })
                .ToList();
            return new OpportunityPipelineSummary(
                open.Count,
                all.Count(o => o.Stage == OpportunityStage.Won),
                all.Count(o => o.Stage == OpportunityStage.Lost),
                CommercialMoney.Round(open.Sum(o => o.EstimatedValue)),
                CommercialMoney.Round(open.Sum(WeightedValue)),
                CommercialMoney.Round(all
                    .Where(o => o.Stage == OpportunityStage.Won)
                    .Sum(o => o.EstimatedValue)),
                overdue,
                byStage);
        }
    }
}
