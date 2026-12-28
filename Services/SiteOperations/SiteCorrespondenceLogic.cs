
namespace SimpleAccountingAppNew.Services.SiteOperations
{
    // ================= طلبات المعلومات RFI =================

    /// <summary>حالة طلب معلومات (RFI) من الإنشاء حتى الإغلاق.</summary>
    public enum RfiState
    {
        Draft,       // مسودة لم تُرسل بعد
        Submitted,   // مُرسل بانتظار الرد
        UnderReview, // قيد الدراسة لدى المسؤول
        Answered,    // تم الرد بانتظار الإغلاق
        Closed,      // مغلق
        Void         // ملغي
    }

    /// <summary>
    /// طلب معلومات موقع: سؤال محدد، مسؤول واحد عن الرد، وموعد استحقاق.
    /// مرجع الرسم اختياري نصي فقط (رقم لوحة/تفصيلة) بلا ربط بجداول قائمة.
    /// </summary>
    public sealed record RfiItem(
        string Number,
        string Subject,
        string Question,
        string RaisedBy,
        string Responsible,
        DateOnly RaisedOn,
        DateOnly DueOn,
        RfiState State,
        string? Answer = null,
        string? AnsweredBy = null,
        DateOnly? AnsweredOn = null,
        string? DrawingRef = null);

    public sealed record RfiSummary(
        int Total, int AwaitingAnswer, int Overdue, int DueSoon,
        int Answered, int Closed,
        IReadOnlyDictionary<string, int> OverdueByResponsible);

    /// <summary>
    /// منطق RFI النقي: تحقق إنشاء، انتقالات حالة، منع الرد الذاتي،
    /// تأخير وقرب استحقاق، وملخص وترتيب أولوية. بلا حفظ ولا واجهة.
    /// </summary>
    public static class RfiLogic
    {
        public static string StateAr(RfiState state) => state switch
        {
            RfiState.Draft => "مسودة",
            RfiState.Submitted => "مُرسل بانتظار الرد",
            RfiState.UnderReview => "قيد الدراسة",
            RfiState.Answered => "تم الرد",
            RfiState.Closed => "مغلق",
            RfiState.Void => "ملغي",
            _ => state.ToString()
        };

        /// <summary>مفتوح بانتظار رد؛ المسودة لم تبدأ بعد فلا تتأخر، والمردود/المغلق/الملغي لا يتأخر.</summary>
        public static bool IsAwaitingAnswer(RfiState state) =>
            state is RfiState.Submitted or RfiState.UnderReview;

        public static SiteDecision ValidateCreate(RfiItem item)
        {
            var reasons = new List<string>();
            if (SiteText.IsBlank(item.Number)) reasons.Add("رقم طلب المعلومات مطلوب.");
            if (SiteText.IsBlank(item.Subject)) reasons.Add("موضوع طلب المعلومات مطلوب.");
            if (SiteText.IsBlank(item.Question)) reasons.Add("نص السؤال مطلوب؛ لا يُرسل طلب بلا سؤال محدد.");
            if (SiteText.IsBlank(item.RaisedBy)) reasons.Add("مُنشئ الطلب مطلوب.");
            if (SiteText.IsBlank(item.Responsible)) reasons.Add("المسؤول عن الرد مطلوب؛ لا طلب بلا مسؤول واحد واضح.");
            if (item.DueOn < item.RaisedOn) reasons.Add("موعد الرد لا يمكن أن يسبق تاريخ إنشاء الطلب.");
            return SiteDecision.FromReasons(reasons);
        }

        public static bool IsTransitionAllowed(RfiState from, RfiState to) => (from, to) switch
        {
            (RfiState.Draft, RfiState.Submitted) => true,
            (RfiState.Draft, RfiState.Void) => true,
            (RfiState.Submitted, RfiState.UnderReview) => true,
            (RfiState.Submitted, RfiState.Answered) => true,
            (RfiState.Submitted, RfiState.Void) => true,
            (RfiState.UnderReview, RfiState.Answered) => true,
            (RfiState.UnderReview, RfiState.Submitted) => true, // إعادة لاستكمال بيانات
            (RfiState.Answered, RfiState.Closed) => true,
            (RfiState.Answered, RfiState.UnderReview) => true,  // إعادة فتح لعدم كفاية الرد
            _ => false
        };

        /// <summary>الرد مشروط بحالة انتظار، ونص رد، ورادٍّ غير مُنشئ الطلب.</summary>
        public static SiteDecision CanAnswer(RfiItem item, string? answer, string? answeredBy)
        {
            var reasons = new List<string>();
            if (!IsAwaitingAnswer(item.State))
                reasons.Add($"لا يمكن الرد على طلب حالته «{StateAr(item.State)}».");
            if (SiteText.IsBlank(answer)) reasons.Add("نص الرد مطلوب.");
            if (SiteText.IsBlank(answeredBy)) reasons.Add("اسم الرادّ مطلوب.");
            else if (SiteText.SamePerson(answeredBy, item.RaisedBy))
                reasons.Add("لا يردّ مُنشئ الطلب على طلبه بنفسه؛ الرد من المسؤول أو من ينوب عنه.");
            return SiteDecision.FromReasons(reasons);
        }

        public static SiteDecision CanClose(RfiItem item)
        {
            var reasons = new List<string>();
            if (item.State != RfiState.Answered)
                reasons.Add($"لا يُغلق الطلب قبل الرد؛ حالته الآن «{StateAr(item.State)}».");
            if (SiteText.IsBlank(item.Answer)) reasons.Add("لا يوجد رد مسجل يبرر الإغلاق.");
            return SiteDecision.FromReasons(reasons);
        }

        public static bool IsOverdue(RfiItem item, DateOnly today) =>
            SiteDates.IsOverdue(item.DueOn, today, IsAwaitingAnswer(item.State));

        public static int DaysOverdue(RfiItem item, DateOnly today) =>
            SiteDates.DaysOverdue(item.DueOn, today, IsAwaitingAnswer(item.State));

        public static bool IsDueSoon(RfiItem item, DateOnly today, int withinDays = 2) =>
            SiteDates.IsDueSoon(item.DueOn, today, IsAwaitingAnswer(item.State), withinDays);

        /// <summary>الأولوية: الأكثر تأخيرًا أولًا، ثم الأقرب استحقاقًا، ثم رقم الطلب.</summary>
        public static IReadOnlyList<RfiItem> SortByUrgency(IEnumerable<RfiItem> items, DateOnly today) =>
            items.OrderByDescending(i => DaysOverdue(i, today))
                 .ThenBy(i => i.DueOn)
                 .ThenBy(i => i.Number, StringComparer.OrdinalIgnoreCase)
                 .ToArray();

        public static RfiSummary Summarize(IEnumerable<RfiItem> items, DateOnly today)
        {
            var list = items.ToList();
            var overdueBy = list.Where(i => IsOverdue(i, today))
                .GroupBy(i => SiteText.Clean(i.Responsible), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            return new RfiSummary(
                Total: list.Count,
                AwaitingAnswer: list.Count(i => IsAwaitingAnswer(i.State)),
                Overdue: list.Count(i => IsOverdue(i, today)),
                DueSoon: list.Count(i => IsDueSoon(i, today)),
                Answered: list.Count(i => i.State == RfiState.Answered),
                Closed: list.Count(i => i.State == RfiState.Closed),
                OverdueByResponsible: overdueBy);
        }
    }

    // ================= الاعتمادات Submittals =================

    /// <summary>نوع اعتماد/تقديم للموقع.</summary>
    public enum SubmittalKind
    {
        Material,        // خامة/منتج
        ShopDrawing,     // رسم تنفيذي
        MethodStatement, // طريقة تنفيذ
        Sample,          // عينة
        Certificate,     // شهادة/اعتماد مورد
        Other
    }

    /// <summary>حالة اعتماد من التقديم حتى القرار وإعادة التقديم عند اللزوم.</summary>
    public enum SubmittalState
    {
        Draft,
        Submitted,
        UnderReview,
        Approved,
        ApprovedWithComments, // معتمد بملاحظات لا تستلزم إعادة تقديم
        ReviseAndResubmit,    // يُعدَّل ويُعاد تقديمه
        Rejected,
        Closed
    }

    /// <summary>
    /// تقديم اعتماد: مقدِّم ومراجع مسؤول مختلف عنه، موعد قرار،
    /// ورقم مراجعة يزيد عند إعادة التقديم. مرجع المواصفة نصي فقط.
    /// </summary>
    public sealed record SubmittalItem(
        string Number,
        string Title,
        SubmittalKind Kind,
        string SubmittedBy,
        string ResponsibleReviewer,
        DateOnly SubmittedOn,
        DateOnly DueOn,
        SubmittalState State,
        int Revision = 0,
        string? SpecRef = null,
        string? DecisionNote = null);

    public sealed record SubmittalSummary(
        int Total, int AwaitingDecision, int Overdue, int DueSoon,
        int Approved, int NeedsResubmission,
        IReadOnlyDictionary<string, int> OverdueByReviewer);

    /// <summary>
    /// منطق الاعتمادات النقي: تحقق، انتقالات، قرار بغير المقدِّم،
    /// إعادة تقديم برقم مراجعة تالٍ، تأخير وملخص. بلا حفظ ولا واجهة.
    /// </summary>
    public static class SubmittalLogic
    {
        public static string KindAr(SubmittalKind kind) => kind switch
        {
            SubmittalKind.Material => "خامة/منتج",
            SubmittalKind.ShopDrawing => "رسم تنفيذي",
            SubmittalKind.MethodStatement => "طريقة تنفيذ",
            SubmittalKind.Sample => "عينة",
            SubmittalKind.Certificate => "شهادة/اعتماد مورد",
            _ => "أخرى"
        };

        public static string StateAr(SubmittalState state) => state switch
        {
            SubmittalState.Draft => "مسودة",
            SubmittalState.Submitted => "مُقدَّم بانتظار المراجعة",
            SubmittalState.UnderReview => "قيد المراجعة",
            SubmittalState.Approved => "معتمد",
            SubmittalState.ApprovedWithComments => "معتمد بملاحظات",
            SubmittalState.ReviseAndResubmit => "يُعدَّل ويُعاد تقديمه",
            SubmittalState.Rejected => "مرفوض",
            SubmittalState.Closed => "مغلق",
            _ => state.ToString()
        };

        public static bool IsAwaitingDecision(SubmittalState state) =>
            state is SubmittalState.Submitted or SubmittalState.UnderReview;

        public static bool IsApproved(SubmittalState state) =>
            state is SubmittalState.Approved or SubmittalState.ApprovedWithComments;

        public static bool NeedsResubmission(SubmittalState state) =>
            state is SubmittalState.ReviseAndResubmit or SubmittalState.Rejected;

        public static SiteDecision ValidateCreate(SubmittalItem item)
        {
            var reasons = new List<string>();
            if (SiteText.IsBlank(item.Number)) reasons.Add("رقم الاعتماد مطلوب.");
            if (SiteText.IsBlank(item.Title)) reasons.Add("عنوان الاعتماد مطلوب.");
            if (SiteText.IsBlank(item.SubmittedBy)) reasons.Add("مقدِّم الاعتماد مطلوب.");
            if (SiteText.IsBlank(item.ResponsibleReviewer))
                reasons.Add("المراجع المسؤول عن القرار مطلوب.");
            else if (SiteText.SamePerson(item.ResponsibleReviewer, item.SubmittedBy))
                reasons.Add("لا يراجع المقدِّم تقديمه بنفسه؛ المراجع شخص مختلف.");
            if (item.DueOn < item.SubmittedOn) reasons.Add("موعد القرار لا يمكن أن يسبق تاريخ التقديم.");
            if (item.Revision < 0) reasons.Add("رقم مراجعة الاعتماد لا يكون سالبًا.");
            return SiteDecision.FromReasons(reasons);
        }

        public static bool IsTransitionAllowed(SubmittalState from, SubmittalState to) => (from, to) switch
        {
            (SubmittalState.Draft, SubmittalState.Submitted) => true,
            (SubmittalState.Submitted, SubmittalState.UnderReview) => true,
            (SubmittalState.Submitted, SubmittalState.Approved) => true,
            (SubmittalState.Submitted, SubmittalState.ApprovedWithComments) => true,
            (SubmittalState.Submitted, SubmittalState.ReviseAndResubmit) => true,
            (SubmittalState.Submitted, SubmittalState.Rejected) => true,
            (SubmittalState.UnderReview, SubmittalState.Approved) => true,
            (SubmittalState.UnderReview, SubmittalState.ApprovedWithComments) => true,
            (SubmittalState.UnderReview, SubmittalState.ReviseAndResubmit) => true,
            (SubmittalState.UnderReview, SubmittalState.Rejected) => true,
            (SubmittalState.Approved, SubmittalState.Closed) => true,
            (SubmittalState.ApprovedWithComments, SubmittalState.Closed) => true,
            (SubmittalState.ReviseAndResubmit, SubmittalState.Submitted) => true, // إعادة تقديم
            (SubmittalState.Rejected, SubmittalState.Submitted) => true,          // تقديم بديل
            _ => false
        };

        /// <summary>
        /// القرار من حالة انتظار فقط، وبغير المقدِّم، وبملاحظة مكتوبة
        /// عند الاعتماد بملاحظات أو طلب التعديل أو الرفض.
        /// </summary>
        public static SiteDecision CanDecide(
            SubmittalItem item, SubmittalState decision, string? decidedBy, string? note)
        {
            var reasons = new List<string>();
            if (!IsAwaitingDecision(item.State))
                reasons.Add($"لا قرار على اعتماد حالته «{StateAr(item.State)}».");
            if (!IsTransitionAllowed(item.State, decision) ||
                decision is SubmittalState.Draft or SubmittalState.Submitted
                    or SubmittalState.UnderReview or SubmittalState.Closed)
                reasons.Add($"«{StateAr(decision)}» ليست نتيجة قرار صالحة من الحالة الحالية.");
            if (SiteText.IsBlank(decidedBy)) reasons.Add("صاحب القرار مطلوب.");
            else if (SiteText.SamePerson(decidedBy, item.SubmittedBy))
                reasons.Add("لا يعتمد المقدِّم تقديمه بنفسه.");
            if (decision is SubmittalState.ApprovedWithComments
                    or SubmittalState.ReviseAndResubmit or SubmittalState.Rejected
                && SiteText.IsBlank(note))
                reasons.Add("يلزم تدوين ملاحظة القرار عند الاعتماد بملاحظات أو طلب التعديل أو الرفض.");
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>رقم مراجعة إعادة التقديم التالية؛ ‎-1 إذا كانت الحالة لا تستلزم إعادة تقديم.</summary>
        public static int NextRevision(SubmittalItem item) =>
            NeedsResubmission(item.State) ? item.Revision + 1 : -1;

        public static bool IsOverdue(SubmittalItem item, DateOnly today) =>
            SiteDates.IsOverdue(item.DueOn, today, IsAwaitingDecision(item.State));

        public static int DaysOverdue(SubmittalItem item, DateOnly today) =>
            SiteDates.DaysOverdue(item.DueOn, today, IsAwaitingDecision(item.State));

        public static bool IsDueSoon(SubmittalItem item, DateOnly today, int withinDays = 2) =>
            SiteDates.IsDueSoon(item.DueOn, today, IsAwaitingDecision(item.State), withinDays);

        public static SubmittalSummary Summarize(IEnumerable<SubmittalItem> items, DateOnly today)
        {
            var list = items.ToList();
            var overdueBy = list.Where(i => IsOverdue(i, today))
                .GroupBy(i => SiteText.Clean(i.ResponsibleReviewer), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            return new SubmittalSummary(
                Total: list.Count,
                AwaitingDecision: list.Count(i => IsAwaitingDecision(i.State)),
                Overdue: list.Count(i => IsOverdue(i, today)),
                DueSoon: list.Count(i => IsDueSoon(i, today)),
                Approved: list.Count(i => IsApproved(i.State)),
                NeedsResubmission: list.Count(i => NeedsResubmission(i.State)),
                OverdueByReviewer: overdueBy);
        }
    }
}
