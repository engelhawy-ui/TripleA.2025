
namespace SimpleAccountingAppNew.Services.Plan4.Drawings
{
    /// <summary>نوع المستند المضبوط الإصدارات.</summary>
    public enum ControlledDocumentKind
    {
        Drawing,
        Document
    }

    /// <summary>
    /// حالة إصدار واحد. «معتمد» يعني ضمنًا أنه الإصدار الحالي
    /// الوحيد لمستنده؛ فإذا حلّ محله إصدار أحدث صار «مستبدَلًا»
    /// في اللحظة نفسها، ولا توجد حالة «معتمد لكنه ليس الحالي».
    /// الملغي والمستبدَل حالتان نهائيتان لا رجوع منهما.
    /// </summary>
    public enum ControlledRevisionStatus
    {
        Draft,
        UnderReview,
        Approved,
        Rejected,
        Superseded,
        Cancelled
    }

    /// <summary>سبب رفض عملية على إصدار، لعرضه وتصنيفه برمجيًا.</summary>
    public enum ControlledRevisionError
    {
        None,
        Validation,
        DocumentNotFound,
        RevisionNotFound,
        DocumentMismatch,
        DuplicateLabel,
        DuplicateContent,
        InvalidTransition,
        SelfApproval,
        ReasonRequired,
        InvalidTimestamp
    }

    /// <summary>سبب منع تنفيذ إصدار بعينه.</summary>
    public enum ExecutionBlockReason
    {
        None,
        RevisionNotFound,
        NotApproved,
        NotCurrent,
        Superseded,
        Cancelled,
        FingerprintMismatch
    }

    /// <summary>
    /// لقطة غير قابلة للتعديل من إصدار واحد، وهي وحدة الحفظ
    /// والاسترجاع لاحقًا. لا تحمل محتوى الملف نفسه؛ بصمة
    /// SHA-256 وحجمه يكفيان للتحقق من أي نسخة تُقدَّم للتنفيذ.
    /// </summary>
    public sealed record ControlledRevisionSnapshot(
        Guid Id,
        string DocumentCode,
        string DocumentTitle,
        ControlledDocumentKind Kind,
        int RevisionNumber,
        string RevisionLabel,
        ControlledRevisionStatus Status,
        bool IsCurrent,
        string Sha256,
        long ContentLength,
        string CreatedBy,
        DateTimeOffset CreatedAt,
        string? SubmittedBy = null,
        DateTimeOffset? SubmittedAt = null,
        string? ApprovedBy = null,
        DateTimeOffset? ApprovedAt = null,
        string? RejectedBy = null,
        DateTimeOffset? RejectedAt = null,
        string? RejectionReason = null,
        Guid? SupersededByRevisionId = null,
        DateTimeOffset? SupersededAt = null,
        string? CancelledBy = null,
        DateTimeOffset? CancelledAt = null,
        string? CancellationReason = null);

    /// <summary>نتيجة عملية: نجاح بقيمة، أو رفض بسبب ورسالة عربية.</summary>
    public sealed record ControlledRevisionResult<T>(
        bool Success,
        T? Value,
        ControlledRevisionError Error,
        string Message)
    {
        public static ControlledRevisionResult<T> Ok(T value, string message) =>
            new(true, value, ControlledRevisionError.None, message);

        public static ControlledRevisionResult<T> Fail(
            ControlledRevisionError error, string message) =>
            new(false, default, error, message);
    }

    /// <summary>
    /// قرار تنفيذ إصدار بعينه: لا يُسمح إلا للإصدار الحالي
    /// المعتمد الذي تطابق بصمته النسخة المقدَّمة إن قُدّمت.
    /// </summary>
    public sealed record ControlledExecutionDecision(
        bool Allowed,
        ExecutionBlockReason BlockReason,
        string Message,
        ControlledRevisionSnapshot? Revision);
}
