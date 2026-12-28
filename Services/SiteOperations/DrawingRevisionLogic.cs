
namespace SimpleAccountingAppNew.Services.SiteOperations
{
    /// <summary>حالة اعتماد إصدار رسم/لوحة.</summary>
    public enum DrawingApprovalState
    {
        Draft,                 // مسودة داخلية
        IssuedForReview,       // صادرة للمراجعة
        Approved,              // معتمدة
        ApprovedWithComments,  // معتمدة بملاحظات غير مانعة
        Rejected,              // مرفوضة، يلزم إصدار جديد
        IssuedForConstruction, // صادرة للتنفيذ (IFC)
        Superseded             // حلّ محلها إصدار أحدث
    }

    /// <summary>
    /// إصدار واحد من لوحة: رقم اللوحة ثابت، ورقم الإصدار يتزايد،
    /// ومرجع الملف نصي فقط (مسار/معرّف مرفق) بلا فتح ولا تضمين محتوى.
    /// </summary>
    public sealed record DrawingRevision(
        string DrawingNumber,
        string Title,
        string Discipline,
        int RevisionNumber,
        DateOnly IssuedOn,
        string IssuedBy,
        DrawingApprovalState State,
        string? FileRef = null);

    /// <summary>تعليق مراجعة على إصدار بعينه؛ المانع منه يوقف الاعتماد والتنفيذ حتى يُغلق.</summary>
    public sealed record DrawingComment(
        string Id,
        string DrawingNumber,
        int RevisionNumber,
        string Author,
        string Text,
        DateOnly CreatedOn,
        bool IsBlocking,
        bool IsResolved = false,
        string? ResolvedBy = null,
        DateOnly? ResolvedOn = null,
        string? ResolutionNote = null);

    public sealed record DrawingSummary(
        int TotalRevisions, int Drawings, int IssuedForConstruction,
        int AwaitingApproval, int Superseded,
        int OpenComments, int OpenBlockingComments);

    /// <summary>
    /// منطق إصدارات الرسومات النقي: تحقق مجموعة إصدارات لوحة واحدة،
    /// الإصدار الحالي، اعتماد بغير المُصدِر وبشرط إغلاق التعليقات
    /// المانعة، إصدار للتنفيذ، واستبدال القديم بالأحدث. بلا ملفات فعلية.
    /// </summary>
    public static class DrawingRevisionLogic
    {
        public static string StateAr(DrawingApprovalState state) => state switch
        {
            DrawingApprovalState.Draft => "مسودة",
            DrawingApprovalState.IssuedForReview => "صادرة للمراجعة",
            DrawingApprovalState.Approved => "معتمدة",
            DrawingApprovalState.ApprovedWithComments => "معتمدة بملاحظات",
            DrawingApprovalState.Rejected => "مرفوضة",
            DrawingApprovalState.IssuedForConstruction => "صادرة للتنفيذ",
            DrawingApprovalState.Superseded => "مستبدَلة بإصدار أحدث",
            _ => state.ToString()
        };

        public static SiteDecision ValidateRevision(DrawingRevision revision)
        {
            var reasons = new List<string>();
            if (SiteText.IsBlank(revision.DrawingNumber)) reasons.Add("رقم اللوحة مطلوب.");
            if (SiteText.IsBlank(revision.Title)) reasons.Add("عنوان اللوحة مطلوب.");
            if (SiteText.IsBlank(revision.Discipline)) reasons.Add("تخصص اللوحة مطلوب (معماري/إنشائي/كهرباء...).");
            if (SiteText.IsBlank(revision.IssuedBy)) reasons.Add("مُصدِر الإصدار مطلوب.");
            if (revision.RevisionNumber < 0) reasons.Add("رقم إصدار اللوحة لا يكون سالبًا.");
            reasons.AddRange(SitePhotoRefs.Validate(
                revision.FileRef is null ? Array.Empty<string>() : new[] { revision.FileRef },
                "ملف اللوحة", requireAtLeastOne: false));
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>
        /// سلامة مجموعة إصدارات (قد تضم لوحات عدة): لا تكرار لرقم إصدار
        /// اللوحة نفسها، ولا أكثر من إصدار واحد «صادر للتنفيذ» لكل لوحة.
        /// </summary>
        public static SiteDecision ValidateSet(IEnumerable<DrawingRevision> revisions)
        {
            var list = revisions.ToList();
            var reasons = new List<string>();
            foreach (var rev in list)
                reasons.AddRange(ValidateRevision(rev).Reasons);

            foreach (var dup in list.GroupBy(
                         r => (SiteText.Clean(r.DrawingNumber).ToUpperInvariant(), r.RevisionNumber))
                     .Where(g => g.Count() > 1))
                reasons.Add($"تكرار إصدار {dup.Key.RevisionNumber} للوحة {dup.Key.Item1}.");

            foreach (var multi in list
                         .Where(r => r.State == DrawingApprovalState.IssuedForConstruction)
                         .GroupBy(r => SiteText.Clean(r.DrawingNumber), StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Count() > 1))
                reasons.Add($"أكثر من إصدار «صادر للتنفيذ» للوحة {multi.Key}؛ التنفيذ على إصدار واحد فقط.");

            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>الإصدار الحالي للوحة: الأعلى رقمًا ما لم يكن مستبدَلًا؛ null إن لم يوجد.</summary>
        public static DrawingRevision? CurrentRevision(
            IEnumerable<DrawingRevision> revisions, string drawingNumber) =>
            revisions
                .Where(r => string.Equals(SiteText.Clean(r.DrawingNumber),
                            SiteText.Clean(drawingNumber), StringComparison.OrdinalIgnoreCase)
                        && r.State != DrawingApprovalState.Superseded)
                .OrderByDescending(r => r.RevisionNumber)
                .FirstOrDefault();

        public static bool IsTransitionAllowed(
            DrawingApprovalState from, DrawingApprovalState to) => (from, to) switch
        {
            (DrawingApprovalState.Draft, DrawingApprovalState.IssuedForReview) => true,
            (DrawingApprovalState.IssuedForReview, DrawingApprovalState.Approved) => true,
            (DrawingApprovalState.IssuedForReview, DrawingApprovalState.ApprovedWithComments) => true,
            (DrawingApprovalState.IssuedForReview, DrawingApprovalState.Rejected) => true,
            (DrawingApprovalState.Approved, DrawingApprovalState.IssuedForConstruction) => true,
            (DrawingApprovalState.ApprovedWithComments, DrawingApprovalState.IssuedForConstruction) => true,
            // أي إصدار غير مستبدَل يحل محله الأحدث فيصير مستبدَلًا.
            (_, DrawingApprovalState.Superseded) => from != DrawingApprovalState.Superseded,
            _ => false
        };

        /// <summary>تعليقات إصدار بعينه فقط، لا تعليقات إصدارات سابقة للوحة نفسها.</summary>
        public static IReadOnlyList<DrawingComment> CommentsFor(
            IEnumerable<DrawingComment> comments, DrawingRevision revision) =>
            comments.Where(c =>
                    string.Equals(SiteText.Clean(c.DrawingNumber),
                        SiteText.Clean(revision.DrawingNumber), StringComparison.OrdinalIgnoreCase)
                    && c.RevisionNumber == revision.RevisionNumber)
                .ToArray();

        public static int OpenBlockingCount(
            IEnumerable<DrawingComment> comments, DrawingRevision revision) =>
            CommentsFor(comments, revision).Count(c => c.IsBlocking && !c.IsResolved);

        /// <summary>
        /// الاعتماد من «صادرة للمراجعة» فقط، وبغير مُصدِرها، وبشرط ألا
        /// يبقى تعليق مانع مفتوح على هذا الإصدار. الاعتماد بملاحظات
        /// يسمح بتعليقات غير مانعة مفتوحة فقط.
        /// </summary>
        public static SiteDecision CanApprove(
            DrawingRevision revision, IEnumerable<DrawingComment> comments,
            string? approver, bool withComments = false)
        {
            var reasons = new List<string>();
            if (revision.State != DrawingApprovalState.IssuedForReview)
                reasons.Add($"لا تُعتمد لوحة حالتها «{StateAr(revision.State)}»؛ الاعتماد بعد الصدور للمراجعة.");
            if (SiteText.IsBlank(approver)) reasons.Add("المعتمِد مطلوب.");
            else if (SiteText.SamePerson(approver, revision.IssuedBy))
                reasons.Add("لا يعتمد مُصدِر اللوحة إصداره بنفسه.");
            int blocking = OpenBlockingCount(comments, revision);
            if (blocking > 0)
                reasons.Add($"يوجد {blocking} تعليق مانع مفتوح على هذا الإصدار؛ يُغلق قبل الاعتماد.");
            if (!withComments)
            {
                int open = CommentsFor(comments, revision).Count(c => !c.IsResolved);
                if (open > 0)
                    reasons.Add($"يوجد {open} تعليق مفتوح؛ الاعتماد النظيف بعد إغلاقها أو الاعتماد بملاحظات صراحة.");
            }
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>الصدور للتنفيذ بعد اعتماد، وبشرط خلو الإصدار من تعليقات مانعة مفتوحة.</summary>
        public static SiteDecision CanIssueForConstruction(
            DrawingRevision revision, IEnumerable<DrawingComment> comments)
        {
            var reasons = new List<string>();
            if (revision.State is not (DrawingApprovalState.Approved
                    or DrawingApprovalState.ApprovedWithComments))
                reasons.Add($"لا تصدر للتنفيذ لوحة حالتها «{StateAr(revision.State)}»؛ التنفيذ بعد الاعتماد فقط.");
            int blocking = OpenBlockingCount(comments, revision);
            if (blocking > 0)
                reasons.Add($"يوجد {blocking} تعليق مانع مفتوح يمنع الصدور للتنفيذ.");
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>استبدال إصدار بأحدث منه للوحة نفسها؛ الأحدث برقم أعلى حصرًا.</summary>
        public static SiteDecision CanSupersede(DrawingRevision older, DrawingRevision newer)
        {
            var reasons = new List<string>();
            if (!string.Equals(SiteText.Clean(older.DrawingNumber),
                    SiteText.Clean(newer.DrawingNumber), StringComparison.OrdinalIgnoreCase))
                reasons.Add("الاستبدال بين إصدارين للوحة نفسها فقط.");
            if (newer.RevisionNumber <= older.RevisionNumber)
                reasons.Add("الإصدار البديل يجب أن يكون برقم أعلى من المستبدَل.");
            if (older.State == DrawingApprovalState.Superseded)
                reasons.Add("الإصدار مستبدَل أصلًا.");
            return SiteDecision.FromReasons(reasons);
        }

        /// <summary>إغلاق تعليق بملاحظة معالجة مكتوبة؛ لا إغلاق صامتًا لتعليق مانع.</summary>
        public static SiteDecision CanResolveComment(
            DrawingComment comment, string? resolvedBy, string? resolutionNote)
        {
            var reasons = new List<string>();
            if (comment.IsResolved) reasons.Add("التعليق مغلق أصلًا.");
            if (SiteText.IsBlank(resolvedBy)) reasons.Add("من أغلق التعليق مطلوب.");
            if (SiteText.IsBlank(resolutionNote))
                reasons.Add("يلزم تدوين كيفية معالجة التعليق عند إغلاقه.");
            return SiteDecision.FromReasons(reasons);
        }

        public static DrawingSummary Summarize(
            IEnumerable<DrawingRevision> revisions, IEnumerable<DrawingComment> comments)
        {
            var revs = revisions.ToList();
            var coms = comments.ToList();
            return new DrawingSummary(
                TotalRevisions: revs.Count,
                Drawings: revs.Select(r => SiteText.Clean(r.DrawingNumber))
                              .Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                IssuedForConstruction: revs.Count(
                    r => r.State == DrawingApprovalState.IssuedForConstruction),
                AwaitingApproval: revs.Count(
                    r => r.State == DrawingApprovalState.IssuedForReview),
                Superseded: revs.Count(r => r.State == DrawingApprovalState.Superseded),
                OpenComments: coms.Count(c => !c.IsResolved),
                OpenBlockingComments: coms.Count(c => c.IsBlocking && !c.IsResolved));
        }
    }
}
