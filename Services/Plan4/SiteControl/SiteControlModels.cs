
namespace SimpleAccountingAppNew.Services.Plan4.SiteControl
{
    /// <summary>
    /// خطة 4 — مسار 6/20: RFI وقائمة ملاحظات (Punch list) مصغّرة
    /// للموقع. منطق نقي بـBCL فقط: بلا قاعدة بيانات ولا واجهة ولا
    /// ملفات حقيقية؛ المراجع (مشروع/أشخاص/أدلة) نصوص معتمة يمرّرها
    /// المستدعي، والوقت يمرَّر صراحة في كل عملية حتى يكون السلوك
    /// حتميًا وقابلًا للاختبار.
    /// </summary>
    public enum SiteItemKind
    {
        /// <summary>طلب معلومات/توضيح (Request For Information).</summary>
        Rfi,

        /// <summary>ملاحظة موقع مطلوب تصحيحها قبل الاستلام.</summary>
        Punch
    }

    /// <summary>
    /// دورة حياة موحّدة للنوعين:
    /// مسودة ← مفتوح ← قيد التنفيذ ← بانتظار التحقق ← مغلق،
    /// مع إلغاء بسبب من الحالات غير النهائية الأولى، وإعادة فتح
    /// المغلق بسبب واستحقاق جديد. «بانتظار التحقق» تعني للـRFI أن
    /// الرد قُدّم وبانتظار قبول المحقّق، وللملاحظة أن التصحيح تم
    /// وبانتظار معاينة المحقّق.
    /// </summary>
    public enum SiteItemStatus
    {
        Draft,
        Open,
        InProgress,
        AwaitingVerification,
        Closed,
        Cancelled
    }

    public enum SiteItemPriority
    {
        Low,
        Normal,
        High,
        Critical
    }

    public enum SiteEvidenceKind
    {
        Photo,
        Document,
        Drawing,
        WrittenAnswer,
        InspectionReport
    }

    /// <summary>مستوى تصعيد المتأخر؛ الأعلى يشمل إشعار من قبله في السلسلة.</summary>
    public enum SiteEscalationLevel
    {
        None = 0,
        Reminder = 1,
        Escalated = 2,
        Management = 3
    }

    public enum SiteControlAction
    {
        Created,
        Submitted,
        Started,
        Reassigned,
        DueDateExtended,
        EvidenceAdded,
        SubmittedForVerification,
        VerificationRejected,
        Closed,
        Cancelled,
        Reopened
    }

    public enum SiteControlError
    {
        None,
        NotFound,
        Validation,
        InvalidTransition,
        ActorNotAllowed,
        EvidenceRequired
    }

    /// <summary>
    /// دليل مرفق بالبند: مرجع معتم (مسار/رقم مستند) لا يفتحه هذا
    /// المنطق ولا يتحقق من وجوده على قرص؛ التحقق من النوع والاكتمال
    /// فقط، وحفظ الملف نفسه مسؤولية طبقة لاحقة.
    /// </summary>
    public sealed record SiteEvidence(
        Guid Id,
        SiteEvidenceKind Kind,
        string Reference,
        string? Description,
        string AddedBy,
        DateTimeOffset AddedAt);

    /// <summary>قيد سجلّ تدقيق واحد؛ السجلّ يُضاف إليه ولا يُعدَّل.</summary>
    public sealed record SiteControlHistoryEntry(
        DateTimeOffset At,
        string Actor,
        SiteControlAction Action,
        SiteItemStatus FromStatus,
        SiteItemStatus ToStatus,
        string? Note);

    /// <summary>طلب إنشاء بند؛ الموقع إلزامي للملاحظة واختياري للـRFI.</summary>
    public sealed record SiteControlCreateRequest(
        SiteItemKind Kind,
        string ProjectRef,
        string Title,
        string? Description,
        string? Location,
        string RaisedBy,
        string Responsible,
        string Verifier,
        string? EscalationTo,
        DateOnly DueDate,
        SiteItemPriority Priority = SiteItemPriority.Normal);

    /// <summary>
    /// بند موقع واحد (RFI أو ملاحظة) غير قابل للتعديل في مكانه:
    /// كل عملية تنتج نسخة جديدة بسجلّ أطول، فلا يضيع أثر أي خطوة.
    /// المسؤول منفّذ/مجيب، والمحقّق وحده يغلق أو يرفض أو يعيد الفتح،
    /// ولا يجوز أن يكون هو المسؤول نفسه.
    /// </summary>
    public sealed record SiteControlItem
    {
        public required Guid Id { get; init; }

        /// <summary>رقم تسلسلي لكل نوع على حدة (RFI-0001 / PCH-0001) لا يُعاد استعماله.</summary>
        public required string Code { get; init; }

        public required SiteItemKind Kind { get; init; }
        public required string ProjectRef { get; init; }
        public required string Title { get; init; }
        public string? Description { get; init; }
        public string? Location { get; init; }

        /// <summary>من رفع البند.</summary>
        public required string RaisedBy { get; init; }

        /// <summary>من عليه التنفيذ/الرد قبل الاستحقاق.</summary>
        public required string Responsible { get; init; }

        /// <summary>من يقبل ويغلق بدليل أو يرفض؛ مختلف عن المسؤول دائمًا.</summary>
        public required string Verifier { get; init; }

        /// <summary>جهة التصعيد الإداري (المستوى الثالث) إن حُدّدت.</summary>
        public string? EscalationTo { get; init; }

        public required DateOnly DueDate { get; init; }
        public SiteItemPriority Priority { get; init; } = SiteItemPriority.Normal;
        public SiteItemStatus Status { get; init; } = SiteItemStatus.Draft;
        public required DateTimeOffset CreatedAt { get; init; }

        public IReadOnlyList<SiteEvidence> Evidence { get; init; } =
            Array.Empty<SiteEvidence>();

        public IReadOnlyList<SiteControlHistoryEntry> History { get; init; } =
            Array.Empty<SiteControlHistoryEntry>();

        /// <summary>
        /// عدد الأدلة التي كانت موجودة عند آخر رفض تحقق أو إعادة فتح:
        /// التقديم للتحقق بعدها يشترط دليلًا جديدًا بعد هذا الحد، فلا
        /// يُعاد تقديم الدليل المرفوض نفسه وكأنه تصحيح.
        /// </summary>
        public int EvidenceBaseline { get; init; }

        public int RejectionCount { get; init; }
        public int ReopenCount { get; init; }
        public DateTimeOffset? ClosedAt { get; init; }
        public string? ClosedBy { get; init; }
        public string? ClosureNote { get; init; }
        public string? CancelReason { get; init; }

        public bool IsTerminal =>
            Status is SiteItemStatus.Closed or SiteItemStatus.Cancelled;

        /// <summary>عمل مفتوح فعليًا على مسؤول أو محقّق (المسودة ليست منه).</summary>
        public bool IsOpenWork =>
            Status is SiteItemStatus.Open
                or SiteItemStatus.InProgress
                or SiteItemStatus.AwaitingVerification;

        /// <summary>الكرة في ملعب من الآن؛ null للحالات النهائية.</summary>
        public string? BallInCourt => Status switch
        {
            SiteItemStatus.Draft => RaisedBy,
            SiteItemStatus.Open => Responsible,
            SiteItemStatus.InProgress => Responsible,
            SiteItemStatus.AwaitingVerification => Verifier,
            _ => null
        };

        /// <summary>
        /// أيام التأخير كاملة بعد يوم الاستحقاق نفسه: يوم الاستحقاق
        /// ليس تأخيرًا، والمسودة والمغلق والملغي لا تتأخر أبدًا.
        /// </summary>
        public int DaysOverdue(DateOnly today) =>
            IsOpenWork && today > DueDate
                ? today.DayNumber - DueDate.DayNumber
                : 0;

        public bool IsOverdue(DateOnly today) => DaysOverdue(today) > 0;

        /// <summary>
        /// هل يوجد دليل مؤهّل للإغلاق أُضيف بعد آخر رفض/إعادة فتح؟
        /// RFI: رد مكتوب أو مستند أو رسم. ملاحظة: صورة أو تقرير
        /// معاينة أو مستند. صورة وحدها لا تغلق RFI، ورد مكتوب وحده
        /// لا يغلق ملاحظة.
        /// </summary>
        public bool HasQualifyingEvidence
        {
            get
            {
                for (var i = EvidenceBaseline; i < Evidence.Count; i++)
                {
                    if (IsQualifyingEvidence(Kind, Evidence[i].Kind))
                        return true;
                }
                return false;
            }
        }

        public static bool IsQualifyingEvidence(
            SiteItemKind itemKind, SiteEvidenceKind evidenceKind) =>
            itemKind == SiteItemKind.Rfi
                ? evidenceKind is SiteEvidenceKind.WrittenAnswer
                    or SiteEvidenceKind.Document
                    or SiteEvidenceKind.Drawing
                : evidenceKind is SiteEvidenceKind.Photo
                    or SiteEvidenceKind.InspectionReport
                    or SiteEvidenceKind.Document;
    }

    /// <summary>نتيجة عملية: نجاح بقيمة، أو رفض بسبب مصنّف ورسالة عربية.</summary>
    public sealed record SiteControlResult<T>(
        bool Success, T? Value, SiteControlError Error, string Message)
    {
        public static SiteControlResult<T> Ok(T value) =>
            new(true, value, SiteControlError.None, string.Empty);

        public static SiteControlResult<T> Fail(
            SiteControlError error, string message) =>
            new(false, default, error, message);
    }

    /// <summary>إشعار تصعيد واحد جاهز للإرسال بطبقة لاحقة؛ لا يُرسَل من هنا.</summary>
    public sealed record SiteEscalationNotice(
        Guid ItemId,
        string Code,
        SiteItemKind Kind,
        SiteEscalationLevel Level,
        int DaysOverdue,
        DateOnly DueDate,
        string NotifyPerson,
        string Message);

    /// <summary>عدّادات ملخّصة لحظة الحساب.</summary>
    public sealed record SiteControlSummary(
        int Total,
        int Draft,
        int Open,
        int InProgress,
        int AwaitingVerification,
        int Closed,
        int Cancelled,
        int Overdue,
        int RfiOpenWork,
        int PunchOpenWork);

    /// <summary>أسماء عربية للعرض؛ المنطق نفسه لا يعتمد عليها.</summary>
    public static class SiteControlLabels
    {
        public static string KindArabic(SiteItemKind kind) => kind switch
        {
            SiteItemKind.Rfi => "طلب معلومات",
            SiteItemKind.Punch => "ملاحظة موقع",
            _ => kind.ToString()
        };

        public static string StatusArabic(SiteItemStatus status) => status switch
        {
            SiteItemStatus.Draft => "مسودة",
            SiteItemStatus.Open => "مفتوح",
            SiteItemStatus.InProgress => "قيد التنفيذ",
            SiteItemStatus.AwaitingVerification => "بانتظار التحقق",
            SiteItemStatus.Closed => "مغلق",
            SiteItemStatus.Cancelled => "ملغي",
            _ => status.ToString()
        };

        public static string PriorityArabic(SiteItemPriority priority) => priority switch
        {
            SiteItemPriority.Low => "منخفضة",
            SiteItemPriority.Normal => "عادية",
            SiteItemPriority.High => "عالية",
            SiteItemPriority.Critical => "حرجة",
            _ => priority.ToString()
        };

        public static string EscalationArabic(SiteEscalationLevel level) => level switch
        {
            SiteEscalationLevel.None => "لا تصعيد",
            SiteEscalationLevel.Reminder => "تذكير",
            SiteEscalationLevel.Escalated => "تصعيد للمحقّق",
            SiteEscalationLevel.Management => "تصعيد إداري",
            _ => level.ToString()
        };
    }
}
