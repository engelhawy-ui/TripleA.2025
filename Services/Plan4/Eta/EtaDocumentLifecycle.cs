
namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>حالة مستند الفاتورة الإلكترونية ETA في دورته الداخلية.</summary>
    public enum EtaDocumentStatus
    {
        /// <summary>مسودة: قابلة للتصحيح، لم تُوقَّع بعد.</summary>
        Draft = 0,
        /// <summary>موقعة: سُجّل مرجع توقيع خارجي، لم تُرسَل بعد.</summary>
        Signed = 1,
        /// <summary>مرسلة: سُجّل مرجع إرسال، بانتظار رد المنظومة.</summary>
        Submitted = 2,
        /// <summary>مقبولة: ردّت المنظومة بالقبول ومعها معرّفها.</summary>
        Accepted = 3,
        /// <summary>مرفوضة: ردّت المنظومة بالرفض مع سبب.</summary>
        Rejected = 4
    }

    /// <summary>نوع المستند في منظومة ETA.</summary>
    public enum EtaDocumentKind
    {
        Invoice = 0,
        CreditNote = 1,
        DebitNote = 2
    }

    /// <summary>
    /// نتيجة عملية دورة حياة: نجاح أو رفض بسبب عربي صريح وكود ثابت.
    /// لا استثناءات في مسارات الرفض المتوقعة.
    /// </summary>
    public sealed class EtaLifecycleResult
    {
        private EtaLifecycleResult(bool success, string? errorCode, string? errorMessage)
        {
            Success = success;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }

        public bool Success { get; }
        public string? ErrorCode { get; }
        public string? ErrorMessage { get; }

        public static EtaLifecycleResult Ok() => new EtaLifecycleResult(true, null, null);

        public static EtaLifecycleResult Fail(string errorCode, string errorMessage) =>
            new EtaLifecycleResult(false, errorCode, errorMessage);
    }

    /// <summary>سجل انتقال واحد في تاريخ المستند (تدقيق داخلي).</summary>
    public sealed record EtaTransitionRecord(
        EtaDocumentStatus From,
        EtaDocumentStatus To,
        DateTimeOffset AtUtc,
        string Note);

    /// <summary>تحقق مبالغ ETA: موجبة وبقرشين على الأكثر، بلا تقريب صامت.</summary>
    internal static class EtaMoney
    {
        public static bool IsPositiveTwoDecimals(decimal amount) =>
            amount > 0m && decimal.Round(amount, 2) == amount;
    }

    /// <summary>
    /// مستند ETA في دورته الداخلية. الخصائص للقراءة فقط؛ التغيير حصرًا
    /// عبر <see cref="EtaDocumentLifecycleService"/>.
    /// هذا النموذج لا يوقّع ولا يرسل فعليًا: التوقيع والإرسال يحدثان خارجًا
    /// (أداة التوقيع/بوابة المنظومة) وهنا تُسجَّل مراجعهما وحالتهما فقط.
    /// </summary>
    public sealed class EtaDocument
    {
        private readonly List<EtaTransitionRecord> _history = new List<EtaTransitionRecord>();

        internal EtaDocument(
            string internalId,
            EtaDocumentKind kind,
            decimal totalAmount,
            string payloadHash)
        {
            Id = Guid.NewGuid();
            InternalId = internalId;
            Kind = kind;
            TotalAmount = totalAmount;
            PayloadHash = payloadHash;
            Status = EtaDocumentStatus.Draft;
            Version = 1;
        }

        public Guid Id { get; }
        /// <summary>الرقم الداخلي عند المصدّر (internalID في ETA).</summary>
        public string InternalId { get; }
        public EtaDocumentKind Kind { get; }
        /// <summary>إجمالي المستند بالجنيه شامل الضريبة، بقرشين.</summary>
        public decimal TotalAmount { get; internal set; }
        /// <summary>بصمة حمولة المستند كما ستُرسَل؛ أساس مفتاح عدم التكرار.</summary>
        public string PayloadHash { get; internal set; }
        public EtaDocumentStatus Status { get; internal set; }
        /// <summary>يزيد عند إعادة فتح مستند مرفوض للتصحيح وإعادة الإرسال.</summary>
        public int Version { get; internal set; }
        /// <summary>مرجع التوقيع الخارجي المسجَّل، لا التوقيع نفسه.</summary>
        public string? SignatureReference { get; internal set; }
        /// <summary>مرجع الإرسال المسجَّل من بوابة المنظومة/المستدعي.</summary>
        public string? SubmissionReference { get; internal set; }
        /// <summary>مفتاح عدم التكرار المستخدم في آخر إرسال مسجَّل.</summary>
        public string? SubmissionIdempotencyKey { get; internal set; }
        /// <summary>معرّف المستند عند ETA بعد القبول (uuid).</summary>
        public string? EtaUuid { get; internal set; }
        public string? RejectionReason { get; internal set; }
        /// <summary>عدد مرات تسجيل الإرسال الفعلية (الإعادة بنفس المفتاح لا تُحسب).</summary>
        public int SubmissionAttempts { get; internal set; }
        public IReadOnlyList<EtaTransitionRecord> History => _history;

        internal void AddHistory(EtaTransitionRecord record) => _history.Add(record);
    }

    /// <summary>
    /// دورة حياة مستند ETA: مسودة ← موقعة ← مرسلة ← مقبولة/مرفوضة،
    /// والمرفوض يُعاد فتحه مسودةً للتصحيح ثم توقيع وإرسال من جديد (إعادة).
    /// خدمة نقية بلا أي إرسال أو توقيع فعلي وبلا قاعدة بيانات: تسجّل
    /// المراجع التي يزوّدها المستدعي وتمنع الانتقالات غير المشروعة.
    /// </summary>
    public sealed class EtaDocumentLifecycleService
    {
        private readonly Func<DateTimeOffset> _clock;
        private readonly object _gate = new object();

        public EtaDocumentLifecycleService(Func<DateTimeOffset>? clock = null)
        {
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
        }

        /// <summary>إنشاء مسودة. يرمي فقط عند مدخلات إنشاء فاسدة أصلًا.</summary>
        public EtaDocument CreateDraft(
            string internalId,
            EtaDocumentKind kind,
            decimal totalAmount,
            string payloadHash)
        {
            if (string.IsNullOrWhiteSpace(internalId))
                throw new ArgumentException("الرقم الداخلي للمستند مطلوب.", nameof(internalId));
            if (!EtaMoney.IsPositiveTwoDecimals(totalAmount))
                throw new ArgumentException(
                    "إجمالي المستند يجب أن يكون موجبًا وبقرشين على الأكثر.", nameof(totalAmount));
            if (string.IsNullOrWhiteSpace(payloadHash))
                throw new ArgumentException("بصمة حمولة المستند مطلوبة.", nameof(payloadHash));

            return new EtaDocument(internalId.Trim(), kind, totalAmount, payloadHash.Trim());
        }

        /// <summary>
        /// تحديث حمولة/إجمالي المسودة بعد تصحيح. ممنوع بعد التوقيع لأن
        /// أي تغيير يبطل التوقيع المسجَّل.
        /// </summary>
        public EtaLifecycleResult UpdateDraftPayload(
            EtaDocument document, string newPayloadHash, decimal newTotalAmount)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            lock (_gate)
            {
                if (document.Status != EtaDocumentStatus.Draft)
                    return FailTransition(document, "تعديل الحمولة مسموح في المسودة فقط.");
                if (string.IsNullOrWhiteSpace(newPayloadHash))
                    return EtaLifecycleResult.Fail("eta.payload_hash_required", "بصمة الحمولة مطلوبة.");
                if (!EtaMoney.IsPositiveTwoDecimals(newTotalAmount))
                    return EtaLifecycleResult.Fail(
                        "eta.total_invalid", "الإجمالي يجب أن يكون موجبًا وبقرشين على الأكثر.");

                document.PayloadHash = newPayloadHash.Trim();
                document.TotalAmount = newTotalAmount;
                return EtaLifecycleResult.Ok();
            }
        }

        /// <summary>مسودة ← موقعة، بمرجع توقيع خارجي. لا توقيع فعلي هنا.</summary>
        public EtaLifecycleResult MarkSigned(EtaDocument document, string signatureReference)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            lock (_gate)
            {
                if (document.Status != EtaDocumentStatus.Draft)
                    return FailTransition(document, "التوقيع مسموح من المسودة فقط.");
                if (string.IsNullOrWhiteSpace(signatureReference))
                    return EtaLifecycleResult.Fail(
                        "eta.signature_reference_required", "مرجع التوقيع مطلوب لتسجيل حالة موقعة.");

                document.SignatureReference = signatureReference.Trim();
                Transition(document, EtaDocumentStatus.Signed, "سُجّل مرجع التوقيع.");
                return EtaLifecycleResult.Ok();
            }
        }

        /// <summary>
        /// موقعة ← مرسلة، بمرجع إرسال ومفتاح عدم تكرار. لا إرسال فعلي هنا.
        /// إعادة النداء بنفس المفتاح والمستند مرسل أصلًا: نجاح بلا تغيير
        /// (idempotent). بمفتاح مختلف: رفض، حتى لا يُرسَل المستند مرتين.
        /// </summary>
        public EtaLifecycleResult MarkSubmitted(
            EtaDocument document, string submissionReference, string idempotencyKey)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            lock (_gate)
            {
                if (string.IsNullOrWhiteSpace(idempotencyKey))
                    return EtaLifecycleResult.Fail(
                        "eta.idempotency_key_required", "مفتاح عدم التكرار مطلوب قبل تسجيل الإرسال.");

                if (document.Status == EtaDocumentStatus.Submitted)
                {
                    return string.Equals(
                            document.SubmissionIdempotencyKey,
                            idempotencyKey.Trim(),
                            StringComparison.Ordinal)
                        ? EtaLifecycleResult.Ok()
                        : EtaLifecycleResult.Fail(
                            "eta.already_submitted_other_key",
                            "المستند مرسل أصلًا بمفتاح عدم تكرار مختلف؛ لا يُسجَّل إرسال ثانٍ.");
                }

                if (document.Status != EtaDocumentStatus.Signed)
                    return FailTransition(document, "الإرسال مسموح من حالة موقعة فقط.");
                if (string.IsNullOrWhiteSpace(submissionReference))
                    return EtaLifecycleResult.Fail(
                        "eta.submission_reference_required", "مرجع الإرسال مطلوب.");

                document.SubmissionReference = submissionReference.Trim();
                document.SubmissionIdempotencyKey = idempotencyKey.Trim();
                document.SubmissionAttempts++;
                Transition(document, EtaDocumentStatus.Submitted, "سُجّل الإرسال بانتظار الرد.");
                return EtaLifecycleResult.Ok();
            }
        }

        /// <summary>مرسلة ← مقبولة، بمعرّف ETA (uuid) من رد المنظومة.</summary>
        public EtaLifecycleResult MarkAccepted(EtaDocument document, string etaUuid)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            lock (_gate)
            {
                if (document.Status == EtaDocumentStatus.Accepted)
                {
                    // إعادة تسجيل نفس القبول بنفس المعرّف: نجاح بلا تغيير.
                    return string.Equals(document.EtaUuid, etaUuid?.Trim(), StringComparison.Ordinal)
                        ? EtaLifecycleResult.Ok()
                        : EtaLifecycleResult.Fail(
                            "eta.already_accepted_other_uuid",
                            "المستند مقبول أصلًا بمعرّف ETA مختلف.");
                }
                if (document.Status != EtaDocumentStatus.Submitted)
                    return FailTransition(document, "القبول يُسجَّل لمستند مرسل فقط.");
                if (string.IsNullOrWhiteSpace(etaUuid))
                    return EtaLifecycleResult.Fail(
                        "eta.uuid_required", "معرّف ETA (uuid) مطلوب لتسجيل القبول.");

                document.EtaUuid = etaUuid.Trim();
                document.RejectionReason = null;
                Transition(document, EtaDocumentStatus.Accepted, "قبلت المنظومة المستند.");
                return EtaLifecycleResult.Ok();
            }
        }

        /// <summary>مرسلة ← مرفوضة، بسبب الرفض من رد المنظومة.</summary>
        public EtaLifecycleResult MarkRejected(EtaDocument document, string rejectionReason)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            lock (_gate)
            {
                if (document.Status != EtaDocumentStatus.Submitted)
                    return FailTransition(document, "الرفض يُسجَّل لمستند مرسل فقط.");
                if (string.IsNullOrWhiteSpace(rejectionReason))
                    return EtaLifecycleResult.Fail(
                        "eta.rejection_reason_required", "سبب الرفض مطلوب.");

                document.RejectionReason = rejectionReason.Trim();
                Transition(document, EtaDocumentStatus.Rejected, "رفضت المنظومة المستند.");
                return EtaLifecycleResult.Ok();
            }
        }

        /// <summary>
        /// إعادة: مرفوضة ← مسودة للتصحيح ثم توقيع وإرسال من جديد.
        /// يُمسح مرجعا التوقيع والإرسال لأن الحمولة ستتغير، ويزيد الإصدار،
        /// ويبقى سبب الرفض والتاريخ للتدقيق.
        /// </summary>
        public EtaLifecycleResult ReopenForCorrection(EtaDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            lock (_gate)
            {
                if (document.Status != EtaDocumentStatus.Rejected)
                    return FailTransition(document, "إعادة الفتح للتصحيح مسموحة للمرفوض فقط.");

                document.SignatureReference = null;
                document.SubmissionReference = null;
                document.SubmissionIdempotencyKey = null;
                document.Version++;
                Transition(
                    document,
                    EtaDocumentStatus.Draft,
                    "أُعيد فتح المستند للتصحيح وإعادة الإرسال.");
                return EtaLifecycleResult.Ok();
            }
        }

        private void Transition(EtaDocument document, EtaDocumentStatus to, string note)
        {
            var from = document.Status;
            document.Status = to;
            document.AddHistory(new EtaTransitionRecord(from, to, _clock(), note));
        }

        private static EtaLifecycleResult FailTransition(EtaDocument document, string message) =>
            EtaLifecycleResult.Fail(
                "eta.invalid_transition." + document.Status.ToString().ToLowerInvariant(),
                message + " الحالة الحالية: " + ArabicStatus(document.Status) + ".");

        /// <summary>اسم الحالة بالعربية للعرض.</summary>
        public static string ArabicStatus(EtaDocumentStatus status)
        {
            switch (status)
            {
                case EtaDocumentStatus.Draft: return "مسودة";
                case EtaDocumentStatus.Signed: return "موقعة";
                case EtaDocumentStatus.Submitted: return "مرسلة";
                case EtaDocumentStatus.Accepted: return "مقبولة";
                case EtaDocumentStatus.Rejected: return "مرفوضة";
                default: return status.ToString();
            }
        }
    }
}
