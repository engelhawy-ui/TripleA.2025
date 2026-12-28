
namespace SimpleAccountingAppNew.Services.FinanceCompliance
{
    /// <summary>نوع مستند الفاتورة الإلكترونية (ETA).</summary>
    public enum EtaDocumentKind
    {
        Invoice,    // فاتورة
        CreditNote, // إشعار دائن (يخفض فاتورة مقبولة)
        DebitNote   // إشعار مدين (يزيد فاتورة مقبولة)
    }

    /// <summary>حالة مستند ETA. المقبولة نهائية لا تُعدَّل ولا تُلغى مباشرة.</summary>
    public enum EtaInvoiceStatus
    {
        Draft,     // مسودة
        Signed,    // موقعة
        Submitted, // مرسلة (بانتظار رد المنظومة)
        Accepted,  // مقبولة
        Rejected   // مرفوضة
    }

    /// <summary>
    /// سبب الرفض يحدد الإعادة: خطأ بيانات يعود مسودة للتصحيح
    /// وإعادة التوقيع، ورفض عابر (اتصال/منظومة) يجوز إعادة
    /// إرساله كما هو موقّعًا.
    /// </summary>
    public enum EtaRejectionKind
    {
        Unknown,
        DataError,
        Transient
    }

    /// <summary>إجراء على آلة حالات مستند ETA.</summary>
    public enum EtaAction
    {
        Sign,          // توقيع
        Submit,        // إرسال
        Accept,        // قبول
        Reject,        // رفض
        ReturnToDraft, // إعادة للتصحيح
        Resubmit       // إعادة إرسال بعد رفض عابر
    }

    /// <summary>سجل انتقال واحد: من/إلى ومتى ومن وبأي مرجع/سبب.</summary>
    public sealed record EtaTransitionRecord(
        EtaAction Action,
        EtaInvoiceStatus From,
        EtaInvoiceStatus To,
        DateTimeOffset At,
        string? Actor,
        string? Reference,
        string? Reason);

    /// <summary>
    /// حالة مستند ETA غير قابلة للتعديل في مكانها: كل انتقال
    /// يرجع نسخة جديدة بسجلها. الإشعار الدائن/المدين يحمل
    /// ربطًا مرجعيًا إلزاميًا بفاتورته المقبولة (معرفها الداخلي
    /// ومعرفها لدى المنظومة). لا إرسال فعلي هنا إطلاقًا:
    /// «مرسلة» تسجيل لمرجع إرسال نفّذه المستدعي خارج هذا الأساس.
    /// </summary>
    public sealed record EtaDocumentState(
        string DocumentId,
        EtaDocumentKind Kind,
        EtaInvoiceStatus Status,
        decimal TotalAmount,
        string? ReferencedDocumentId,
        string? ReferencedEtaUuid,
        string? NoteReason,
        string? SignatureReference,
        string? SubmissionReference,
        string? EtaUuid,
        string? LastRejectionReason,
        EtaRejectionKind? LastRejectionKind,
        int AttemptCount,
        int Revision,
        IReadOnlyList<EtaTransitionRecord> History)
    {
        /// <summary>المسودة وحدها قابلة للتعديل؛ الموقعة فأعلى مقفلة المحتوى.</summary>
        public bool CanEdit => Status == EtaInvoiceStatus.Draft;

        public bool IsAccepted => Status == EtaInvoiceStatus.Accepted;

        /// <summary>إشعار دائن/مدين لا يصدر إلا على فاتورة مقبولة.</summary>
        public bool CanIssueNote =>
            IsAccepted && Kind == EtaDocumentKind.Invoice;
    }

    /// <summary>
    /// نتيجة عملية ETA: عند الفشل ترجع الحالة الأصلية كما هي
    /// (أو null عند فشل إنشاء) مع سبب عربي، بلا استثناءات.
    /// </summary>
    public sealed record EtaTransitionResult(
        bool Success, EtaDocumentState? State, string? ErrorArabic);

    /// <summary>أسماء عربية للحالات والأنواع والإجراءات للعرض.</summary>
    public static class EtaArabicNames
    {
        public static string StatusName(EtaInvoiceStatus status) => status switch
        {
            EtaInvoiceStatus.Draft => "مسودة",
            EtaInvoiceStatus.Signed => "موقعة",
            EtaInvoiceStatus.Submitted => "مرسلة",
            EtaInvoiceStatus.Accepted => "مقبولة",
            EtaInvoiceStatus.Rejected => "مرفوضة",
            _ => status.ToString()
        };

        public static string KindName(EtaDocumentKind kind) => kind switch
        {
            EtaDocumentKind.Invoice => "فاتورة",
            EtaDocumentKind.CreditNote => "إشعار دائن",
            EtaDocumentKind.DebitNote => "إشعار مدين",
            _ => kind.ToString()
        };

        public static string ActionName(EtaAction action) => action switch
        {
            EtaAction.Sign => "توقيع",
            EtaAction.Submit => "إرسال",
            EtaAction.Accept => "قبول",
            EtaAction.Reject => "رفض",
            EtaAction.ReturnToDraft => "إعادة للتصحيح",
            EtaAction.Resubmit => "إعادة إرسال",
            _ => action.ToString()
        };
    }

    /// <summary>
    /// آلة حالات فاتورة ETA النقية:
    /// مسودة ←توقيع→ موقعة ←إرسال→ مرسلة ←قبول→ مقبولة (نهائية)،
    /// ومرسلة ←رفض→ مرفوضة ←إعادة للتصحيح→ مسودة (مراجعة جديدة
    /// وتوقيع جديد) أو ←إعادة إرسال→ مرسلة إن كان الرفض عابرًا.
    /// كل انتقال يشترط مرجعه/سببه، والوقت والفاعل من المستدعي
    /// (لا ساعة خفية)، ولا شبكة ولا توقيع فعلي في هذا الأساس.
    /// </summary>
    public static class EtaInvoiceStateMachine
    {
        /// <summary>انتقالات مسموحة من حيث الحالة وحدها (قبل فحص المرجع/السبب).</summary>
        public static bool IsTransitionAllowed(
            EtaInvoiceStatus from, EtaAction action) => (from, action) switch
        {
            (EtaInvoiceStatus.Draft, EtaAction.Sign) => true,
            (EtaInvoiceStatus.Signed, EtaAction.Submit) => true,
            (EtaInvoiceStatus.Submitted, EtaAction.Accept) => true,
            (EtaInvoiceStatus.Submitted, EtaAction.Reject) => true,
            (EtaInvoiceStatus.Rejected, EtaAction.ReturnToDraft) => true,
            (EtaInvoiceStatus.Rejected, EtaAction.Resubmit) => true,
            _ => false
        };

        /// <summary>
        /// إنشاء مسودة. الفاتورة بلا ربط مرجعي، والإشعار لا يُنشأ
        /// من هنا إلا بربط كامل — والطريق المفضل له
        /// CreateCreditNote/CreateDebitNote من فاتورته المقبولة.
        /// </summary>
        public static EtaTransitionResult CreateDraft(
            string documentId,
            EtaDocumentKind kind,
            decimal totalAmount,
            string? referencedDocumentId = null,
            string? referencedEtaUuid = null,
            string? noteReason = null)
        {
            if (string.IsNullOrWhiteSpace(documentId))
                return Fail(null, "معرف المستند مطلوب.");
            if (totalAmount <= 0m)
                return Fail(null, "إجمالي المستند يجب أن يكون موجبًا.");
            if (!FinanceComplianceMoney.IsExactPiastre(totalAmount))
                return Fail(null, "إجمالي المستند به كسر قرش — قرّبه لقرشين أولًا.");
            if (kind == EtaDocumentKind.Invoice
                && (!string.IsNullOrWhiteSpace(referencedDocumentId)
                    || !string.IsNullOrWhiteSpace(referencedEtaUuid)))
                return Fail(null,
                    "الفاتورة لا تحمل ربطًا مرجعيًا — الربط للإشعار الدائن/المدين فقط.");
            if (kind != EtaDocumentKind.Invoice
                && (string.IsNullOrWhiteSpace(referencedDocumentId)
                    || string.IsNullOrWhiteSpace(referencedEtaUuid)))
                return Fail(null,
                    $"{EtaArabicNames.KindName(kind)} يحتاج ربطًا مرجعيًا كاملًا: " +
                    "معرف الفاتورة الأصلية ومعرفها لدى المنظومة.");
            if (kind != EtaDocumentKind.Invoice
                && string.IsNullOrWhiteSpace(noteReason))
                return Fail(null,
                    $"سبب {EtaArabicNames.KindName(kind)} مطلوب.");

            return Ok(new EtaDocumentState(
                documentId.Trim(), kind, EtaInvoiceStatus.Draft,
                FinanceComplianceMoney.Round2(totalAmount),
                Clean(referencedDocumentId), Clean(referencedEtaUuid),
                Clean(noteReason),
                null, null, null, null, null,
                AttemptCount: 0, Revision: 1,
                Array.Empty<EtaTransitionRecord>()));
        }

        /// <summary>
        /// إشعار دائن على فاتورة مقبولة، بسقف تراكمي: مجموع
        /// الدائن الصادر (alreadyCreditedTotal من المستدعي)
        /// وهذا الإشعار لا يتجاوز إجمالي الفاتورة.
        /// </summary>
        public static EtaTransitionResult CreateCreditNote(
            EtaDocumentState original,
            string newDocumentId,
            decimal amount,
            string reason,
            decimal alreadyCreditedTotal = 0m)
        {
            var guard = GuardNote(original, "إشعار دائن");
            if (guard != null) return guard;
            if (alreadyCreditedTotal < 0m)
                return Fail(null, "مجموع الإشعارات الدائنة السابقة لا يكون سالبًا.");
            if (amount > 0m
                && FinanceComplianceMoney.Round2(alreadyCreditedTotal + amount)
                   > original.TotalAmount)
                return Fail(null,
                    "مجموع الإشعارات الدائنة يتجاوز إجمالي الفاتورة المقبولة.");
            return CreateDraft(newDocumentId, EtaDocumentKind.CreditNote,
                amount, original.DocumentId, original.EtaUuid, reason);
        }

        /// <summary>إشعار مدين على فاتورة مقبولة (زيادة لاحقة بسبب مكتوب).</summary>
        public static EtaTransitionResult CreateDebitNote(
            EtaDocumentState original,
            string newDocumentId,
            decimal amount,
            string reason)
        {
            var guard = GuardNote(original, "إشعار مدين");
            if (guard != null) return guard;
            return CreateDraft(newDocumentId, EtaDocumentKind.DebitNote,
                amount, original.DocumentId, original.EtaUuid, reason);
        }

        private static EtaTransitionResult? GuardNote(
            EtaDocumentState original, string noteName)
        {
            if (original.Kind != EtaDocumentKind.Invoice)
                return Fail(null,
                    $"{noteName} يصدر على فاتورة لا على " +
                    $"{EtaArabicNames.KindName(original.Kind)}.");
            if (!original.IsAccepted)
                return Fail(null,
                    $"{noteName} لا يصدر إلا على فاتورة مقبولة — " +
                    $"حالة الفاتورة الآن «{EtaArabicNames.StatusName(original.Status)}».");
            if (string.IsNullOrWhiteSpace(original.EtaUuid))
                return Fail(null,
                    "الفاتورة المقبولة بلا معرف منظومة مسجل — الربط المرجعي ناقص.");
            return null;
        }

        /// <summary>
        /// تنفيذ انتقال. reference حسب الإجراء: مرجع التوقيع،
        /// أو مرجع الإرسال، أو معرف المنظومة عند القبول.
        /// reason إلزامي عند الرفض والإعادة للتصحيح.
        /// </summary>
        public static EtaTransitionResult Transition(
            EtaDocumentState state,
            EtaAction action,
            DateTimeOffset at,
            string? actor = null,
            string? reference = null,
            string? reason = null,
            EtaRejectionKind rejectionKind = EtaRejectionKind.Unknown)
        {
            if (state.IsAccepted)
                return Fail(state,
                    "الفاتورة المقبولة نهائية — لا تعديل ولا إلغاء مباشر؛ " +
                    "التصحيح بإشعار دائن أو مدين مرتبط بها.");
            if (!IsTransitionAllowed(state.Status, action))
                return Fail(state,
                    $"إجراء «{EtaArabicNames.ActionName(action)}» غير مسموح " +
                    $"من حالة «{EtaArabicNames.StatusName(state.Status)}».");

            string? cleanReference = Clean(reference);
            string? cleanReason = Clean(reason);

            switch (action)
            {
                case EtaAction.Sign:
                    if (cleanReference == null)
                        return Fail(state, "مرجع التوقيع مطلوب قبل اعتماد التوقيع.");
                    return Advance(state, action, EtaInvoiceStatus.Signed,
                        at, actor, cleanReference, cleanReason,
                        s => s with
                        {
                            SignatureReference = cleanReference,
                            SubmissionReference = null,
                            EtaUuid = null,
                            LastRejectionReason = null,
                            LastRejectionKind = null
                        });

                case EtaAction.Submit:
                    if (cleanReference == null)
                        return Fail(state, "مرجع الإرسال مطلوب قبل تسجيل الإرسال.");
                    return Advance(state, action, EtaInvoiceStatus.Submitted,
                        at, actor, cleanReference, cleanReason,
                        s => s with
                        {
                            SubmissionReference = cleanReference,
                            AttemptCount = s.AttemptCount + 1
                        });

                case EtaAction.Accept:
                    if (cleanReference == null)
                        return Fail(state,
                            "معرف المنظومة (UUID) مطلوب قبل تسجيل القبول.");
                    return Advance(state, action, EtaInvoiceStatus.Accepted,
                        at, actor, cleanReference, cleanReason,
                        s => s with { EtaUuid = cleanReference });

                case EtaAction.Reject:
                    if (cleanReason == null)
                        return Fail(state, "سبب الرفض مطلوب كما ورد من المنظومة.");
                    return Advance(state, action, EtaInvoiceStatus.Rejected,
                        at, actor, cleanReference, cleanReason,
                        s => s with
                        {
                            LastRejectionReason = cleanReason,
                            LastRejectionKind = rejectionKind
                        });

                case EtaAction.ReturnToDraft:
                    if (cleanReason == null)
                        return Fail(state, "سبب الإعادة للتصحيح مطلوب.");
                    return Advance(state, action, EtaInvoiceStatus.Draft,
                        at, actor, cleanReference, cleanReason,
                        s => s with
                        {
                            // محتوى سيتغير: التوقيع والإرسال السابقان باطلان.
                            SignatureReference = null,
                            SubmissionReference = null,
                            EtaUuid = null,
                            LastRejectionReason = null,
                            LastRejectionKind = null,
                            Revision = s.Revision + 1
                        });

                case EtaAction.Resubmit:
                    if (state.LastRejectionKind != EtaRejectionKind.Transient)
                        return Fail(state,
                            "إعادة الإرسال كما هو للرفض العابر فقط — " +
                            "خطأ البيانات يعود مسودة للتصحيح وإعادة التوقيع.");
                    if (cleanReference == null)
                        return Fail(state, "مرجع إعادة الإرسال مطلوب.");
                    return Advance(state, action, EtaInvoiceStatus.Submitted,
                        at, actor, cleanReference, cleanReason,
                        s => s with
                        {
                            SubmissionReference = cleanReference,
                            LastRejectionReason = null,
                            LastRejectionKind = null,
                            AttemptCount = s.AttemptCount + 1
                        });

                default:
                    return Fail(state, "إجراء غير معروف.");
            }
        }

        private static EtaTransitionResult Advance(
            EtaDocumentState state,
            EtaAction action,
            EtaInvoiceStatus to,
            DateTimeOffset at,
            string? actor,
            string? reference,
            string? reason,
            Func<EtaDocumentState, EtaDocumentState> mutate)
        {
            var record = new EtaTransitionRecord(
                action, state.Status, to, at,
                Clean(actor), reference, reason);
            var next = mutate(state) with
            {
                Status = to,
                History = state.History.Concat(new[] { record }).ToList()
            };
            return Ok(next);
        }

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static EtaTransitionResult Ok(EtaDocumentState state) =>
            new(true, state, null);

        private static EtaTransitionResult Fail(
            EtaDocumentState? state, string errorArabic) =>
            new(false, state, errorArabic);
    }
}
