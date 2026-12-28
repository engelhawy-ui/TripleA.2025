using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>نتيجة تنسيق توقيع/إرسال/حالة مستند ETA.</summary>
    public sealed record EtaOrchestrationResult(
        bool Success,
        bool IsReplay,
        bool IsSimulation,
        string? EtaUuid,
        string? SubmissionUuid,
        string? SignedPayloadJson,
        string? ErrorCode,
        string? ErrorMessage)
    {
        internal static EtaOrchestrationResult Fail(
            string code, string message, bool isSimulation = false) =>
            new EtaOrchestrationResult(
                false, false, isSimulation, null, null, null,
                code, message);
    }

    /// <summary>
    /// خطة 4 — مهمة 69: تنسيق ETA الفعلي بلا ازدواج.
    /// الترتيب الحاسم: تحقق الحمولة ضد المستند، توقيع
    /// CAdES-BES، حجز مفتاح عدم التكرار في السجل، ثم نداء
    /// البوابة مرة واحدة. إعادة نفس المستند والحمولة ترجع
    /// الإيصال السابق بلا نداء بوابة ثانٍ، وفشل شبكة بعد
    /// الحجز يترك الإيصال «مسجلًا بلا نتيجة» فيمنع الإعادة
    /// العمياء حتى يُستعلم عن الحالة، لأن الطلب قد يكون وصل.
    /// توقيع محاكاة لا يخرج لبوابة حقيقية أبدًا، وبوابة
    /// محاكاة لا تُقدَّم كإرسال فعلي: الوسم في كل نتيجة.
    /// الحفظ الدائم مسؤولية المستدعي بعد كل نتيجة (الصفحة
    /// تحفظ المستند والإيصال في كيانات Plan4 القائمة).
    /// </summary>
    public sealed class EtaSubmissionService
    {
        private readonly EtaDocumentLifecycleService _lifecycle;
        private readonly EtaSubmissionLedger _ledger;

        public EtaSubmissionService(
            EtaDocumentLifecycleService? lifecycle = null,
            EtaSubmissionLedger? ledger = null)
        {
            _lifecycle = lifecycle ?? new EtaDocumentLifecycleService();
            _ledger = ledger ?? new EtaSubmissionLedger();
        }

        /// <summary>
        /// توقيع وإرسال مستند مسودة/موقعة. مستند مرسل أصلًا
        /// بنفس الحمولة: إعادة بلا نداء. مقبول/مرفوض: رفض
        /// صريح (المرفوض يُعاد فتحه للتصحيح أولًا).
        /// </summary>
        public async Task<EtaOrchestrationResult> SignAndSubmitAsync(
            EtaDocument document,
            string payloadJson,
            IEtaDocumentSigner signer,
            IEtaGateway gateway,
            CancellationToken cancellationToken = default)
        {
            if (document == null)
                throw new ArgumentNullException(nameof(document));
            if (signer == null)
                throw new ArgumentNullException(nameof(signer));
            if (gateway == null)
                throw new ArgumentNullException(nameof(gateway));

            if (signer.IsSimulation && !gateway.IsSimulation)
                return EtaOrchestrationResult.Fail(
                    "eta.simulation_signer_to_real_gateway",
                    "توقيع المحاكاة لا يُرسَل إلى منظومة ETA "
                    + "الحقيقية؛ يلزم ختم إلكتروني فعلي.",
                    isSimulation: true);

            var payloadError = ValidatePayload(document, payloadJson);
            if (payloadError != null)
                return EtaOrchestrationResult.Fail(
                    "eta.payload_mismatch", payloadError,
                    gateway.IsSimulation);

            var key = EtaSubmissionLedger.DeriveKey(
                document.InternalId, document.PayloadHash);

            if (document.Status == EtaDocumentStatus.Accepted)
                return new EtaOrchestrationResult(
                    true, true, gateway.IsSimulation,
                    document.EtaUuid, document.SubmissionReference,
                    null, null,
                    "المستند مقبول أصلًا؛ لا إرسال ثانٍ.");
            if (document.Status == EtaDocumentStatus.Rejected)
                return EtaOrchestrationResult.Fail(
                    "eta.rejected_needs_reopen",
                    "المستند مرفوض؛ أعد فتحه للتصحيح وحدّث "
                    + "حمولته قبل توقيع وإرسال جديدين.",
                    gateway.IsSimulation);
            if (document.Status == EtaDocumentStatus.Submitted)
            {
                var existing = _ledger.Find(key);
                return new EtaOrchestrationResult(
                    existing != null, true, gateway.IsSimulation,
                    document.EtaUuid, document.SubmissionReference,
                    null,
                    existing == null
                        ? "eta.submitted_without_receipt" : null,
                    existing == null
                        ? "المستند مرسل بلا إيصال عدم تكرار معروف؛ "
                          + "استعلم عن حالته ولا تُعد الإرسال."
                        : "المستند مرسل أصلًا بنفس مفتاح عدم "
                          + "التكرار؛ لا إرسال ثانٍ.");
            }

            // التوقيع قبل حجز المفتاح: فشل التوقيع لا يحجز شيئًا.
            EtaSignatureResult signature;
            string signedPayload;
            try
            {
                signature = signer.Sign(payloadJson);
                signedPayload = InsertSignature(
                    payloadJson, signature.SignatureBase64);
            }
            catch (Exception ex)
            {
                return EtaOrchestrationResult.Fail(
                    "eta.signing_failed",
                    "فشل توقيع المستند: " + ex.Message,
                    gateway.IsSimulation);
            }

            if (document.Status == EtaDocumentStatus.Draft)
            {
                var marked = _lifecycle.MarkSigned(
                    document,
                    signature.Reference
                    + (signature.IsSimulation ? " [SIMULATION]" : ""));
                if (!marked.Success)
                    return EtaOrchestrationResult.Fail(
                        marked.ErrorCode ?? "eta.sign_transition",
                        marked.ErrorMessage ?? "تعذر تسجيل التوقيع.",
                        gateway.IsSimulation);
            }

            var begin = _ledger.TryBegin(
                key, document.InternalId, document.PayloadHash);
            if (begin.IsConflict)
                return EtaOrchestrationResult.Fail(
                    "eta.idempotency_conflict",
                    begin.ErrorMessage
                        ?? "تعارض مفتاح عدم تكرار الإرسال.",
                    gateway.IsSimulation);
            if (begin.IsReplay)
            {
                var receipt = begin.Receipt!;
                return new EtaOrchestrationResult(
                    receipt.Status
                        == EtaSubmissionReceiptStatus.Accepted
                        || receipt.Status
                        == EtaSubmissionReceiptStatus.Submitted,
                    true, gateway.IsSimulation,
                    receipt.EtaUuid, document.SubmissionReference,
                    null,
                    receipt.Status
                        == EtaSubmissionReceiptStatus.Recorded
                        ? "eta.outcome_unknown" : null,
                    receipt.Status switch
                    {
                        EtaSubmissionReceiptStatus.Accepted =>
                            "إعادة لنفس الإرسال المقبول؛ لا نداء ثانٍ.",
                        EtaSubmissionReceiptStatus.Submitted =>
                            "إعادة لنفس الإرسال الداخل تحقق "
                            + "المنظومة بمعرّفه؛ لا نداء ثانٍ، "
                            + "واستعلم عن حالته حتى valid/invalid.",
                        EtaSubmissionReceiptStatus.Rejected =>
                            "إعادة لنفس الإرسال المرفوض: "
                            + receipt.RejectionReason,
                        _ =>
                            "إرسال سابق محجوز بلا نتيجة مسجلة؛ "
                            + "قد يكون وصل المنظومة، فاستعلم عن "
                            + "الحالة ولا تُعد الإرسال."
                    });
            }

            EtaSubmissionResult submission;
            try
            {
                submission = await gateway.SubmitAsync(
                    new[] { signedPayload }, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // الإيصال يبقى Recorded عمدًا: حاجز ضد الإعادة
                // العمياء حتى تتضح النتيجة بالاستعلام.
                return EtaOrchestrationResult.Fail(
                    "eta.gateway_failed_outcome_unknown",
                    "تعذر إتمام نداء بوابة ETA ونتيجته غير "
                    + "مؤكدة؛ حُجز مفتاح عدم التكرار فلا تُعد "
                    + "الإرسال قبل الاستعلام. السبب: " + ex.Message,
                    gateway.IsSimulation);
            }

            EtaSubmitOutcome? outcome = null;
            foreach (var candidate in submission.Outcomes)
            {
                if (string.Equals(
                        candidate.InternalId, document.InternalId,
                        StringComparison.Ordinal))
                    outcome = candidate;
            }
            if (outcome == null)
                return EtaOrchestrationResult.Fail(
                    "eta.outcome_missing",
                    "رد بوابة ETA بلا نتيجة لهذا المستند؛ "
                    + "النتيجة غير مؤكدة ولا إعادة عمياء.",
                    gateway.IsSimulation);

            var submissionReference =
                submission.SubmissionUuid
                ?? outcome.EtaUuid
                ?? key;
            var submitted = _lifecycle.MarkSubmitted(
                document, submissionReference, key);
            if (!submitted.Success)
                return EtaOrchestrationResult.Fail(
                    submitted.ErrorCode ?? "eta.submit_transition",
                    submitted.ErrorMessage
                        ?? "تعذر تسجيل الإرسال في دورة الحياة.",
                    gateway.IsSimulation);

            if (outcome.AcceptedForValidation)
            {
                if (string.IsNullOrWhiteSpace(outcome.EtaUuid))
                    // قبول بلا معرّف: لا استعلام ممكن ولا نجاح
                    // يُدّعى؛ الإيصال يبقى Recorded حاجزًا ضد
                    // الإعادة العمياء حتى تتضح النتيجة.
                    return EtaOrchestrationResult.Fail(
                        "eta.accepted_without_uuid",
                        "قبلت المنظومة المستند للتحقق بلا معرّف؛ "
                        + "النتيجة غير مؤكدة ولا إعادة عمياء.",
                        gateway.IsSimulation);
                // معرّف المنظومة يُحفظ فورًا للاستعلام على
                // المستند والإيصال معًا، والقبول النهائي
                // (valid) خطوة حالة لاحقة لا تُدّعى الآن.
                document.EtaUuid = outcome.EtaUuid;
                _ledger.MarkSubmitted(key, outcome.EtaUuid!);
                return new EtaOrchestrationResult(
                    true, false, gateway.IsSimulation,
                    outcome.EtaUuid, submission.SubmissionUuid,
                    signedPayload, null,
                    gateway.IsSimulation
                        ? "محاكاة: دخل المستند تحققًا محليًا "
                          + "بمعرّف محاكاة؛ لم يصل ETA."
                        : "دخل المستند تحقق المنظومة بمعرّفها؛ "
                          + "استعلم عن حالته حتى valid/invalid.");
            }

            var reason = outcome.ErrorText
                ?? "رفضت المنظومة المستند بلا تفاصيل.";
            _ledger.Complete(key, false, reason);
            var rejected = _lifecycle.MarkRejected(document, reason);
            return new EtaOrchestrationResult(
                false, false, gateway.IsSimulation,
                null, submission.SubmissionUuid, signedPayload,
                rejected.Success
                    ? "eta.rejected_by_authority"
                    : rejected.ErrorCode,
                "رفضت المنظومة المستند: " + reason);
        }

        /// <summary>
        /// استعلام حالة مستند مرسل وتطبيقها: valid قبول نهائي،
        /// invalid/rejected رفض بسبب التحقق، submitted بقاء
        /// بانتظار، cancelled إعلان بلا اختراع حالة دورة حياة.
        /// </summary>
        public async Task<EtaOrchestrationResult> RefreshStatusAsync(
            EtaDocument document,
            IEtaGateway gateway,
            CancellationToken cancellationToken = default)
        {
            if (document == null)
                throw new ArgumentNullException(nameof(document));
            if (gateway == null)
                throw new ArgumentNullException(nameof(gateway));
            if (string.IsNullOrWhiteSpace(document.EtaUuid))
                return EtaOrchestrationResult.Fail(
                    "eta.uuid_missing",
                    "لا معرّف ETA محفوظ لهذا المستند للاستعلام عنه.",
                    gateway.IsSimulation);

            EtaDocumentStatusResult status;
            try
            {
                status = await gateway.GetDocumentStatusAsync(
                    document.EtaUuid!, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return EtaOrchestrationResult.Fail(
                    "eta.status_query_failed",
                    "تعذر استعلام حالة المستند: " + ex.Message,
                    gateway.IsSimulation);
            }

            var key = EtaSubmissionLedger.DeriveKey(
                document.InternalId, document.PayloadHash);
            switch (status.Status)
            {
                case EtaRemoteStatus.Valid:
                    if (document.Status == EtaDocumentStatus.Submitted)
                    {
                        var accepted = _lifecycle.MarkAccepted(
                            document, status.EtaUuid);
                        if (!accepted.Success)
                            return EtaOrchestrationResult.Fail(
                                accepted.ErrorCode ?? "eta.accept",
                                accepted.ErrorMessage
                                    ?? "تعذر تسجيل القبول.",
                                gateway.IsSimulation);
                        _ledger.Complete(key, true, status.EtaUuid);
                    }
                    return new EtaOrchestrationResult(
                        true, document.Status
                            == EtaDocumentStatus.Accepted,
                        gateway.IsSimulation, status.EtaUuid,
                        document.SubmissionReference, null, null,
                        gateway.IsSimulation
                            ? "محاكاة: الحالة valid محليًا."
                            : "المستند valid عند المنظومة.");
                case EtaRemoteStatus.Invalid:
                case EtaRemoteStatus.Rejected:
                    var reason = string.IsNullOrWhiteSpace(
                            status.ValidationText)
                        ? "حالة المستند عند المنظومة: "
                            + status.RawStatus
                        : status.ValidationText!;
                    if (document.Status == EtaDocumentStatus.Submitted)
                    {
                        _lifecycle.MarkRejected(document, reason);
                        _ledger.Complete(key, false, reason);
                    }
                    return new EtaOrchestrationResult(
                        false, false, gateway.IsSimulation,
                        status.EtaUuid,
                        document.SubmissionReference, null,
                        "eta.invalid_or_rejected",
                        "المستند " + status.RawStatus
                        + " عند المنظومة: " + reason);
                case EtaRemoteStatus.Cancelled:
                    return new EtaOrchestrationResult(
                        false, false, gateway.IsSimulation,
                        status.EtaUuid,
                        document.SubmissionReference, null,
                        "eta.cancelled_remote",
                        "المستند ملغي عند المنظومة؛ دورة الحياة "
                        + "المحلية لا تخترع حالة إلغاء، راجع "
                        + "المستند وإشعاره الدائن إن وجد.");
                default:
                    return new EtaOrchestrationResult(
                        true, false, gateway.IsSimulation,
                        status.EtaUuid,
                        document.SubmissionReference, null, null,
                        "المستند ما زال "
                        + (string.IsNullOrWhiteSpace(status.RawStatus)
                            ? "قيد التحقق" : status.RawStatus)
                        + "؛ أعد الاستعلام لاحقًا.");
            }
        }

        /// <summary>إلغاء مصدّر أو رفض مستقبِل عبر البوابة بسبب صريح.</summary>
        public async Task<EtaOrchestrationResult> CancelOrRejectAsync(
            EtaDocument document,
            IEtaGateway gateway,
            bool cancel,
            string reason,
            CancellationToken cancellationToken = default)
        {
            if (document == null)
                throw new ArgumentNullException(nameof(document));
            if (gateway == null)
                throw new ArgumentNullException(nameof(gateway));
            if (string.IsNullOrWhiteSpace(document.EtaUuid))
                return EtaOrchestrationResult.Fail(
                    "eta.uuid_missing",
                    "لا معرّف ETA محفوظ للإلغاء/الرفض.",
                    gateway.IsSimulation);
            if (string.IsNullOrWhiteSpace(reason))
                return EtaOrchestrationResult.Fail(
                    "eta.reason_required",
                    "سبب الإلغاء/الرفض مطلوب.",
                    gateway.IsSimulation);
            try
            {
                if (cancel)
                    await gateway.CancelAsync(
                        document.EtaUuid!, reason.Trim(),
                        cancellationToken).ConfigureAwait(false);
                else
                    await gateway.RejectAsync(
                        document.EtaUuid!, reason.Trim(),
                        cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return EtaOrchestrationResult.Fail(
                    "eta.state_change_failed",
                    "تعذر تغيير حالة المستند عند المنظومة: "
                    + ex.Message,
                    gateway.IsSimulation);
            }
            return new EtaOrchestrationResult(
                true, false, gateway.IsSimulation,
                document.EtaUuid, document.SubmissionReference,
                null, null,
                (cancel ? "أُلغي" : "رُفض")
                + " المستند عند "
                + (gateway.IsSimulation ? "المحاكاة." : "المنظومة."));
        }

        /// <summary>
        /// بناء حمولة إشعار دائن من حمولة الفاتورة الأصلية:
        /// documentType=C وreferences بمعرّف الأصلية عند
        /// المنظومة ورقم داخلي جديد وحذف التوقيع القديم.
        /// الأسطر والإجماليات كما في الأصلية؛ تعديل الكميات
        /// والمبالغ لجزء مرتجع مسؤولية المستدعي قبل التوقيع،
        /// وسقف التراكم يفحصه EtaCreditNoteRegistry القائم.
        /// </summary>
        public static string BuildCreditNoteJson(
            string originalPayloadJson,
            string originalEtaUuid,
            string creditInternalId,
            DateTimeOffset? issuedAtUtc = null)
        {
            if (string.IsNullOrWhiteSpace(originalEtaUuid))
                throw new ArgumentException(
                    "معرّف الفاتورة الأصلية عند ETA مطلوب "
                    + "لربط الإشعار الدائن.",
                    nameof(originalEtaUuid));
            if (string.IsNullOrWhiteSpace(creditInternalId))
                throw new ArgumentException(
                    "الرقم الداخلي للإشعار الدائن مطلوب.",
                    nameof(creditInternalId));
            var node = JsonNode.Parse(originalPayloadJson) as JsonObject
                ?? throw new ArgumentException(
                    "حمولة الفاتورة الأصلية ليست كائن JSON.",
                    nameof(originalPayloadJson));
            node["documentType"] = "C";
            node["internalID"] = creditInternalId.Trim();
            node["references"] = new JsonArray
            {
                originalEtaUuid.Trim()
            };
            node.Remove("signatures");
            if (issuedAtUtc.HasValue)
            {
                node["dateTimeIssued"] = issuedAtUtc.Value
                    .ToUniversalTime()
                    .ToString(
                        "yyyy-MM-dd'T'HH:mm:ss'Z'",
                        CultureInfo.InvariantCulture);
            }
            return node.ToJsonString();
        }

        /// <summary>إدخال توقيع المصدّر في حمولة المستند.</summary>
        public static string InsertSignature(
            string payloadJson, string signatureBase64)
        {
            var node = JsonNode.Parse(payloadJson) as JsonObject
                ?? throw new ArgumentException(
                    "حمولة مستند ETA ليست كائن JSON.",
                    nameof(payloadJson));
            node["signatures"] = new JsonArray
            {
                new JsonObject
                {
                    ["signatureType"] = "I",
                    ["value"] = signatureBase64
                }
            };
            return node.ToJsonString();
        }

        private static string? ValidatePayload(
            EtaDocument document, string payloadJson)
        {
            if (string.IsNullOrWhiteSpace(payloadJson))
                return "حمولة مستند ETA فارغة؛ لا توقيع ولا إرسال.";
            JsonDocument parsed;
            try
            {
                parsed = JsonDocument.Parse(payloadJson);
            }
            catch (JsonException ex)
            {
                return "حمولة مستند ETA ليست JSON صالحًا: "
                    + ex.Message;
            }
            using (parsed)
            {
                var root = parsed.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return "حمولة مستند ETA ليست كائن JSON.";
                var internalId = root.TryGetProperty(
                        "internalID", out var idElement)
                    && idElement.ValueKind == JsonValueKind.String
                    ? idElement.GetString()
                    : null;
                if (!string.Equals(
                        internalId, document.InternalId,
                        StringComparison.Ordinal))
                    return "الرقم الداخلي في الحمولة «"
                        + (internalId ?? "غائب")
                        + "» لا يطابق مستند دورة الحياة «"
                        + document.InternalId + "».";
                var type = root.TryGetProperty(
                        "documentType", out var typeElement)
                    && typeElement.ValueKind == JsonValueKind.String
                    ? typeElement.GetString()
                    : null;
                var expected = document.Kind switch
                {
                    EtaDocumentKind.CreditNote => "C",
                    EtaDocumentKind.DebitNote => "D",
                    _ => "I"
                };
                if (!string.Equals(
                        type, expected,
                        StringComparison.OrdinalIgnoreCase))
                    return "نوع المستند في الحمولة «"
                        + (type ?? "غائب") + "» لا يطابق نوعه «"
                        + expected + "».";
                if (root.TryGetProperty(
                        "totalAmount", out var totalElement)
                    && totalElement.ValueKind == JsonValueKind.Number
                    && totalElement.TryGetDecimal(out var total)
                    && total != document.TotalAmount)
                    return "إجمالي الحمولة "
                        + total.ToString(
                            "0.00", CultureInfo.InvariantCulture)
                        + " لا يطابق إجمالي المستند "
                        + document.TotalAmount.ToString(
                            "0.00", CultureInfo.InvariantCulture)
                        + ".";
                if (document.Kind == EtaDocumentKind.CreditNote)
                {
                    var hasReference = root.TryGetProperty(
                            "references", out var references)
                        && references.ValueKind == JsonValueKind.Array
                        && references.GetArrayLength() > 0;
                    if (!hasReference)
                        return "إشعار دائن بلا references لمعرّف "
                            + "الفاتورة الأصلية عند المنظومة.";
                }
            }
            return null;
        }
    }
}
