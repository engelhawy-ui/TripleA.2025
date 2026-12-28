
namespace SimpleAccountingAppNew.Services.Plan4.OwnersUnion
{
    /// <summary>
    /// خطة 4 — مسار 15/20: صناديق اتحاد الملاك وإيصالاته.
    /// طبقة منطق نقية (BCL فقط، decimal فقط، بلا قاعدة بيانات
    /// ولا واجهة ولا اعتماد على نماذج الاتحاد القائمة) تضيف
    /// فوق مطالبات الاتحاد القائمة ما ينقصها ماليًا:
    /// ثلاثة صناديق منفصلة لا تختلط (تشغيل/احتياطي/وديعة)،
    /// إيصال تحصيل مرقّم يوزَّع على أقدم مطالبة أولًا والباقي
    /// دفع مقدم محفوظ لوحدته وصندوقه، عكس إيصال برقم عكس
    /// مستقل لا يعيد استخدام رقم أبدًا، وأعمار متأخرات.
    /// الحفظ والترقيم المتزامن مسؤولية طبقة الحفظ لاحقًا:
    /// يجب أن تفرض قيدًا فريدًا على رقم الإيصال داخل معاملة
    /// واحدة، فهذا المنطق وحده لا يمنع سباق جهازين.
    /// </summary>
    public sealed class OwnersUnionFundException
        : InvalidOperationException
    {
        public OwnersUnionFundException(string message)
            : base(message) { }
    }

    /// <summary>
    /// صندوق الاتحاد. التشغيل للصيانة والخدمات الدورية،
    /// الاحتياطي للإصلاحات الكبيرة المخططة (مقيّد: لا يُصرف
    /// فوق رصيده)، الوديعة أمانة قابلة للرد لصاحبها (مقيّدة،
    /// ولا تُحوَّل لصندوق آخر أبدًا — تخرج ردًّا لصاحبها فقط).
    /// </summary>
    public enum OwnersFundKind
    {
        Operating = 1,
        Reserve = 2,
        Deposit = 3
    }

    public static class OwnersFundKindExtensions
    {
        public static string ArabicName(this OwnersFundKind kind) =>
            kind switch
            {
                OwnersFundKind.Operating => "صندوق التشغيل",
                OwnersFundKind.Reserve => "الصندوق الاحتياطي",
                OwnersFundKind.Deposit => "صندوق الوديعة",
                _ => throw new OwnersUnionFundException(
                    $"صندوق اتحاد ملاك غير معروف: {(int)kind}.")
            };

        /// <summary>
        /// صندوق مقيّد لا يجوز أن يسلب رصيده أبدًا (احتياطي
        /// ووديعة). التشغيل وحده قد يظهر سالبًا إن صُرف قبل
        /// التحصيل، ويُعرض كما هو بلا تجميل.
        /// </summary>
        public static bool IsRestricted(this OwnersFundKind kind) =>
            kind is OwnersFundKind.Reserve or OwnersFundKind.Deposit;
    }

    /// <summary>حالة مطالبة مشتقة من مخصصاتها لا مخزنة يدويًا.</summary>
    public enum OwnersClaimStatus
    {
        Open,
        PartiallyPaid,
        Paid,
        Cancelled
    }

    public enum OwnersReceiptStatus
    {
        Posted,
        Reversed
    }

    /// <summary>
    /// مصدر تخصيص مبلغ لمطالبة: نقد الإيصال مباشرة، أو دفع
    /// مقدم سابق طُبّق عند صدور المطالبة. كلا المصدرين مربوط
    /// برقم الإيصال الأصلي فيعكسه عكسُ ذلك الإيصال.
    /// </summary>
    public enum OwnersAllocationSource
    {
        ReceiptCash,
        Advance
    }

    /// <summary>لقطة مطالبة واحدة على وحدة داخل صندوق بعينه.</summary>
    public sealed record OwnersClaimSnapshot(
        string ClaimId, string UnitId, string? UnitLabel,
        OwnersFundKind FundKind, string Title,
        decimal Amount, decimal Allocated, decimal Remaining,
        DateTime DueDate, DateTime IssuedDate,
        OwnersClaimStatus Status, string? CancelReason)
    {
        public string FundName => FundKind.ArabicName();
    }

    /// <summary>سطر تخصيص واحد داخل إيصال (لمطالبة بعينها).</summary>
    public sealed record OwnersReceiptAllocation(
        string ClaimId, string ClaimTitle, OwnersFundKind FundKind,
        decimal Amount, OwnersAllocationSource Source,
        DateTime AllocationDate, bool IsReversed)
    {
        public string FundName => FundKind.ArabicName();
    }

    /// <summary>
    /// لقطة إيصال تحصيل مرقّم: توزيعه على المطالبات الأقدم،
    /// وباقيه دفعًا مقدمًا (الأصلي والمتبقي منه الآن)، وحالته
    /// وعكسه إن عُكس. الرقم لا يُعاد استخدامه بعد العكس أبدًا.
    /// </summary>
    public sealed record OwnersReceiptSnapshot(
        string Number, int Sequence, string UnitId,
        decimal Amount, DateTime Date, string? Method,
        string? Reference, OwnersFundKind AdvanceFundKind,
        decimal AdvanceOriginalAmount, decimal AdvanceRemaining,
        IReadOnlyList<OwnersReceiptAllocation> Allocations,
        OwnersReceiptStatus Status, string? ReversalNumber,
        DateTime? ReversalDate, string? ReversalReason,
        string? IdempotencyKey)
    {
        public string AdvanceFundName => AdvanceFundKind.ArabicName();
        public bool IsReversed =>
            Status == OwnersReceiptStatus.Reversed;
    }

    /// <summary>
    /// دفع مقدم محفوظ لوحدة وصندوق: أصله من إيصال، وما طُبّق
    /// منه على مطالبات لاحقة، وما رُدّ لصاحبه، والمتبقي.
    /// لا يعبر وحدة أخرى ولا صندوقًا آخر أبدًا.
    /// </summary>
    public sealed record OwnersAdvanceSnapshot(
        string ReceiptNumber, string UnitId, OwnersFundKind FundKind,
        decimal OriginalAmount, decimal AppliedAmount,
        decimal RefundedAmount, decimal Remaining,
        DateTime Date, bool IsReversed)
    {
        public string FundName => FundKind.ArabicName();
    }

    /// <summary>
    /// رصيد صندوق واحد بمكوناته كلها، فيتحقق القارئ بنفسه:
    /// الرصيد = افتتاحي + إيصالات − عكوس + تحويلات واردة
    /// − تحويلات صادرة − مصروفات − ردود دفع مقدم.
    /// </summary>
    public sealed record OwnersFundBalance(
        OwnersFundKind FundKind, decimal OpeningBalance,
        decimal ReceiptsIn, decimal ReversalsOut,
        decimal TransfersIn, decimal TransfersOut,
        decimal ExpensesOut, decimal AdvanceRefundsOut,
        decimal Balance)
    {
        public string FundName => FundKind.ArabicName();
        public bool IsRestricted => FundKind.IsRestricted();
    }

    /// <summary>مصروف من صندوق بعينه برقم صرف متسلسل.</summary>
    public sealed record OwnersFundExpenseSnapshot(
        long Id, OwnersFundKind FundKind, decimal Amount,
        DateTime Date, string Title, string? Reference)
    {
        public string FundName => FundKind.ArabicName();
    }

    /// <summary>تحويل بين صندوقين بسبب مكتوب إلزامي.</summary>
    public sealed record OwnersFundTransferSnapshot(
        long Id, OwnersFundKind FromFund, OwnersFundKind ToFund,
        decimal Amount, DateTime Date, string Reason);

    /// <summary>رد دفع مقدم (أو وديعة) لصاحبه بسبب مكتوب.</summary>
    public sealed record OwnersAdvanceRefundSnapshot(
        long Id, string UnitId, OwnersFundKind FundKind,
        decimal Amount, DateTime Date, string Reason,
        IReadOnlyList<string> SourceReceiptNumbers);

    /// <summary>سجل عكس إيصال برقمه المستقل وسببه.</summary>
    public sealed record OwnersReceiptReversalSnapshot(
        string ReversalNumber, string OriginalNumber,
        decimal Amount, DateTime Date, string Reason);

    /// <summary>
    /// موقف وحدة داخل صندوق واحد: مطالب ومسدد ومتبقٍ ومتأخر
    /// ودفع مقدم محفوظ. لا صافي عبر الصناديق: وديعة الوحدة
    /// لا تسدد متأخرات تشغيلها تلقائيًا.
    /// </summary>
    public sealed record OwnersUnitFundPosition(
        OwnersFundKind FundKind, decimal Charged, decimal Allocated,
        decimal Remaining, decimal Overdue, decimal AdvanceRemaining)
    {
        public string FundName => FundKind.ArabicName();
    }

    /// <summary>موقف وحدة كاملًا: سطر لكل صندوق وإجماليات عرض.</summary>
    public sealed record OwnersUnitPosition(
        string UnitId, DateTime AsOf,
        IReadOnlyList<OwnersUnitFundPosition> Funds,
        decimal TotalCharged, decimal TotalAllocated,
        decimal TotalRemaining, decimal TotalOverdue,
        decimal TotalAdvanceRemaining);
}
