using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimpleAccountingAppNew.Services.Plan4.Eta
{
    /// <summary>
    /// إعداد عميل ETA الفعلي. العناوين رسمية لكل بيئة،
    /// وبيانات اعتماد ERP (Client ID/Secret من تسجيل ERP
    /// في بوابة المنظومة) منفصلة لكل بيئة: اعتماد preprod
    /// لا يعمل على production والعكس. السر لا يُضمَّن في
    /// الكود ولا الإعدادات: يُجلب وقت طلب الرمز من مزوّد
    /// يقرأ مخزن أسرار الجهاز (ProtectedData/Registry).
    /// الإنتاج مقفل افتراضيًا: AllowProduction صريح وحده
    /// يفتح العمليات المغيّرة، فلا إرسال حقيقي بالصدفة.
    /// </summary>
    public sealed record EtaActualOptions(
        EtaEnvironment Environment,
        string ClientId,
        Func<string?> ClientSecretProvider,
        string? OnBehalfOfRegistrationNumber = null,
        bool AllowProduction = false,
        string Scope = "InvoicingAPI")
    {
        public string IdentityTokenUrl => Environment switch
        {
            EtaEnvironment.PreProduction =>
                "https://id.preprod.eta.gov.eg/connect/token",
            EtaEnvironment.Production =>
                "https://id.eta.gov.eg/connect/token",
            _ => string.Empty
        };

        public string ApiBaseUrl => Environment switch
        {
            EtaEnvironment.PreProduction =>
                "https://api.preprod.invoicing.eta.gov.eg",
            EtaEnvironment.Production =>
                "https://api.invoicing.eta.gov.eg",
            _ => string.Empty
        };

        public string PortalUrl => Environment switch
        {
            EtaEnvironment.PreProduction =>
                "https://preprod.invoicing.eta.gov.eg",
            EtaEnvironment.Production =>
                "https://invoicing.eta.gov.eg",
            _ => string.Empty
        };

        internal void Validate()
        {
            if (Environment == EtaEnvironment.Simulation)
                throw new ArgumentException(
                    "عميل ETA الفعلي لا يعمل ببيئة المحاكاة؛ "
                    + "اختر ما قبل الإنتاج أو الإنتاج.");
            if (string.IsNullOrWhiteSpace(ClientId))
                throw new ArgumentException(
                    "Client ID لتسجيل ERP في منظومة ETA مطلوب.");
            if (ClientSecretProvider == null)
                throw new ArgumentException(
                    "مزوّد Client Secret مطلوب (من مخزن أسرار "
                    + "الجهاز، لا من الكود).");
        }
    }

    /// <summary>مستند قبلته المنظومة للتحقق بمعرّفها.</summary>
    public sealed record EtaAcceptedDocument(
        string InternalId, string Uuid, string? LongId);

    /// <summary>مستند رفضته المنظومة عند الإرسال مع سببه.</summary>
    public sealed record EtaRejectedDocument(
        string InternalId, string? Code, string Message);

    /// <summary>
    /// نتيجة إرسال: القبول دخول تحقق بمعرّف المنظومة
    /// (202) لا صحة نهائية؛ النهائي valid/invalid يُستعلم
    /// بـGetSubmission/GetDocumentStatus. IsReplay يعني
    /// نتيجة محفوظة بلا نداء شبكة جديد.
    /// </summary>
    public sealed record EtaActualSubmissionResult(
        string? SubmissionUuid,
        IReadOnlyList<EtaAcceptedDocument> Accepted,
        IReadOnlyList<EtaRejectedDocument> Rejected,
        bool IsReplay,
        string? SignedPayloadJson = null);

    /// <summary>حالة دفعة إرسال ومستنداتها من المنظومة.</summary>
    public sealed record EtaSubmissionStatusResult(
        string SubmissionUuid,
        string OverallStatus,
        int DocumentCount,
        IReadOnlyList<EtaSubmissionDocumentSummary> Documents);

    public sealed record EtaSubmissionDocumentSummary(
        string Uuid,
        string InternalId,
        string? LongId,
        string? TypeName,
        EtaRemoteStatus Status,
        string RawStatus);

    /// <summary>حالة مستند واحد ونتائج تحققه من المنظومة.</summary>
    public sealed record EtaActualDocumentStatus(
        string Uuid,
        string? InternalId,
        string? LongId,
        string? TypeName,
        EtaRemoteStatus Status,
        string RawStatus,
        string? ValidationResultsJson);

    /// <summary>
    /// خطأ ETA برسالة عربية ورمز المنظومة الأصلي ومهلة
    /// إعادة المحاولة إن أرسلتها (Retry-After). لا سر ولا
    /// رمز وصول في أي نص هنا.
    /// </summary>
    public sealed class EtaActualException : InvalidOperationException
    {
        public EtaActualException(
            string code, string arabicMessage,
            int? httpStatus = null, TimeSpan? retryAfter = null,
            string? etaCode = null, Exception? inner = null)
            : base(arabicMessage, inner)
        {
            Code = code;
            HttpStatus = httpStatus;
            RetryAfter = retryAfter;
            EtaCode = etaCode;
        }

        public string Code { get; }
        public int? HttpStatus { get; }
        public TimeSpan? RetryAfter { get; }
        public string? EtaCode { get; }
    }

    public enum EtaStoredSubmissionState
    {
        /// <summary>حُجز قبل النداء ولم تُسجل نتيجة بعد.</summary>
        Reserved = 0,
        /// <summary>قبلته المنظومة للتحقق بمعرّفها.</summary>
        Submitted = 1,
        /// <summary>رفضته المنظومة عند الإرسال؛ تصحيح وإعادة مشروعة.</summary>
        Rejected = 2
    }

    /// <summary>
    /// سجل إرسال محفوظ: مفتاح عدم التكرار والرقم الداخلي
    /// وبصمة الحمولة ومعرّفات المنظومة. حفظه الدائم في
    /// قاعدة البيانات مسؤولية تطبيق مخزن فعلي؛ الذاكرة
    /// هنا للاختبار والتشغيل المؤقت فقط.
    /// </summary>
    public sealed record EtaStoredSubmission(
        string IdempotencyKey,
        string InternalId,
        string PayloadHash,
        EtaStoredSubmissionState State,
        string? SubmissionUuid,
        string? EtaUuid,
        string? LongId,
        string? RejectionMessage,
        DateTimeOffset UpdatedAtUtc);

    public interface IEtaSubmissionStore
    {
        Task<EtaStoredSubmission?> FindAsync(
            string idempotencyKey,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// حجز ذري قبل أي شبكة: true إن كان الحجز جديدًا
        /// (على المستدعي الإرسال)، وfalse مع السجل السابق
        /// إن وُجد. سجل مرفوض سابقًا يُستبدل بحجز جديد
        /// (إعادة بعد تصحيح) ويرجع true.
        /// </summary>
        Task<(bool IsNew, EtaStoredSubmission Record)> TryReserveAsync(
            EtaStoredSubmission reservation,
            CancellationToken cancellationToken = default);

        Task SaveOutcomeAsync(
            EtaStoredSubmission outcome,
            CancellationToken cancellationToken = default);
    }

    /// <summary>مخزن عدم تكرار في الذاكرة، آمن للخيوط.</summary>
    public sealed class EtaInMemorySubmissionStore : IEtaSubmissionStore
    {
        private readonly Dictionary<string, EtaStoredSubmission> _byKey =
            new Dictionary<string, EtaStoredSubmission>(
                StringComparer.Ordinal);
        private readonly object _gate = new object();

        public int Count
        {
            get { lock (_gate) { return _byKey.Count; } }
        }

        public Task<EtaStoredSubmission?> FindAsync(
            string idempotencyKey,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _byKey.TryGetValue(idempotencyKey, out var found)
                        ? found
                        : null);
            }
        }

        public Task<(bool, EtaStoredSubmission)> TryReserveAsync(
            EtaStoredSubmission reservation,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                if (_byKey.TryGetValue(
                        reservation.IdempotencyKey, out var existing)
                    && existing.State
                        != EtaStoredSubmissionState.Rejected)
                    return Task.FromResult((false, existing));
                _byKey[reservation.IdempotencyKey] = reservation;
                return Task.FromResult((true, reservation));
            }
        }

        public Task SaveOutcomeAsync(
            EtaStoredSubmission outcome,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                _byKey[outcome.IdempotencyKey] = outcome;
            }
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// خطة 4 — نقطة 3: عميل ETA فعلي جاهز للربط بأسلوب
    /// البرامج العالمية (Odoo l10n_eg_edi_eta وSAP DRC):
    /// HttpClient قابل للحقن، OAuth 2.0 client credentials
    /// بترويسة Basic كما في SDK الرسمي ورمز يُخزَّن حتى
    /// قبل انتهائه، إرسال/حالة دفعة/حالة مستند/إلغاء/رفض/
    /// رفض إلغاء/رفض رفض/إشعار دائن، عدم تكرار بحجز قبل
    /// الشبكة وحفظ UUID، وأخطاء عربية. لا إعادة محاولة
    /// صامتة للإرسال: 429/503/422 ترجع بمهلة Retry-After
    /// للمستدعي، وفشل شبكة بعد الحجز يترك الحجز قائمًا
    /// فيمنع الازدواج حتى يتضح بالاستعلام. الاستثناء
    /// الوحيد 401: الرمز رُفض قبل معالجة الطلب، فيُجدَّد
    /// ويُعاد الطلب مرة واحدة.
    /// </summary>
    public sealed class EtaActualClient
    {
        private static readonly HashSet<string> KnownDocumentTypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "i", "c", "d", "ii", "ei", "ec", "ed" };

        private readonly EtaActualOptions _options;
        private readonly HttpClient _http;
        private readonly IEtaSubmissionStore _store;
        private readonly Func<DateTimeOffset> _clock;
        private readonly SemaphoreSlim _tokenGate = new SemaphoreSlim(1, 1);
        private string? _accessToken;
        private DateTimeOffset _tokenExpiresAt = DateTimeOffset.MinValue;

        public EtaActualClient(
            EtaActualOptions options,
            HttpClient httpClient,
            IEtaSubmissionStore? store = null,
            Func<DateTimeOffset>? clock = null)
        {
            _options = options
                ?? throw new ArgumentNullException(nameof(options));
            _options.Validate();
            _http = httpClient
                ?? throw new ArgumentNullException(nameof(httpClient));
            _store = store ?? new EtaInMemorySubmissionStore();
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
        }

        public EtaEnvironment Environment => _options.Environment;

        /// <summary>
        /// توقيع وإرسال مستند واحد بعدم تكرار: نفس الرقم
        /// الداخلي ونفس الحمولة = النتيجة المحفوظة بلا
        /// شبكة؛ حجز بلا نتيجة = منع صريح حتى الاستعلام؛
        /// رفض سابق = إعادة مشروعة. توقيع المحاكاة مرفوض.
        /// </summary>
        public async Task<EtaActualSubmissionResult> SignAndSubmitAsync(
            string unsignedDocumentJson,
            IEtaSigner signer,
            CancellationToken cancellationToken = default)
        {
            if (signer == null)
                throw new ArgumentNullException(nameof(signer));
            if (signer.IsSimulation)
                throw new EtaActualException(
                    "eta.simulation_signer_refused",
                    "توقيع المحاكاة لا يُرسَل إلى منظومة ETA؛ "
                    + "يلزم ختم إلكتروني فعلي على توكن أو HSM.");
            RequireMutationAllowed("إرسال مستند");
            var internalId = RequireInternalId(unsignedDocumentJson);
            RequireDocumentType(unsignedDocumentJson);
            var payloadHash =
                EtaOfficialCanonicalSerializer.HashHex(unsignedDocumentJson);
            var key = DeriveIdempotencyKey(internalId, payloadHash);

            var reservation = new EtaStoredSubmission(
                key, internalId, payloadHash,
                EtaStoredSubmissionState.Reserved,
                null, null, null, null, _clock().ToUniversalTime());
            var (isNew, existing) = await _store.TryReserveAsync(
                reservation, cancellationToken).ConfigureAwait(false);
            if (!isNew)
            {
                if (existing.State
                        == EtaStoredSubmissionState.Submitted
                    && !string.IsNullOrWhiteSpace(existing.EtaUuid))
                    return new EtaActualSubmissionResult(
                        existing.SubmissionUuid,
                        new[]
                        {
                            new EtaAcceptedDocument(
                                existing.InternalId,
                                existing.EtaUuid!,
                                existing.LongId)
                        },
                        Array.Empty<EtaRejectedDocument>(),
                        IsReplay: true);
                throw new EtaActualException(
                    "eta.outcome_unknown_no_resubmit",
                    "إرسال سابق لنفس المستند والحمولة محجوز بلا "
                    + "نتيجة مؤكدة؛ قد يكون وصل المنظومة، فاستعلم "
                    + "عن الحالة ولا تُعد الإرسال حتى لا يزدوج.");
            }

            string signedPayload;
            try
            {
                var signature = signer.Sign(unsignedDocumentJson);
                signedPayload = EtaCadesActualSigner
                    .InsertIssuerSignature(
                        unsignedDocumentJson, signature.SignatureBase64);
            }
            catch (Exception ex) when (ex is not EtaActualException)
            {
                // فشل التوقيع قبل الشبكة: الحجز يُحرَّر
                // بتسجيله مرفوضًا محليًا حتى تصح إعادة المحاولة.
                await SaveOutcomeQuietlyAsync(reservation with
                {
                    State = EtaStoredSubmissionState.Rejected,
                    RejectionMessage = "فشل توقيع محلي: " + ex.Message,
                    UpdatedAtUtc = _clock().ToUniversalTime()
                }).ConfigureAwait(false);
                throw new EtaActualException(
                    "eta.signing_failed",
                    "فشل توقيع المستند بالختم الإلكتروني: "
                    + ex.Message,
                    inner: ex);
            }

            var result = await SubmitSignedAsync(
                new[] { signedPayload }, cancellationToken)
                .ConfigureAwait(false);
            var accepted = result.Accepted.FirstOrDefault(
                a => string.Equals(
                    a.InternalId, internalId, StringComparison.Ordinal));
            var rejected = result.Rejected.FirstOrDefault(
                r => string.Equals(
                    r.InternalId, internalId, StringComparison.Ordinal));
            if (accepted != null)
            {
                await _store.SaveOutcomeAsync(reservation with
                {
                    State = EtaStoredSubmissionState.Submitted,
                    SubmissionUuid = result.SubmissionUuid,
                    EtaUuid = accepted.Uuid,
                    LongId = accepted.LongId,
                    UpdatedAtUtc = _clock().ToUniversalTime()
                }, cancellationToken).ConfigureAwait(false);
            }
            else if (rejected != null)
            {
                await _store.SaveOutcomeAsync(reservation with
                {
                    State = EtaStoredSubmissionState.Rejected,
                    SubmissionUuid = result.SubmissionUuid,
                    RejectionMessage = rejected.Message,
                    UpdatedAtUtc = _clock().ToUniversalTime()
                }, cancellationToken).ConfigureAwait(false);
            }
            // لا قبول ولا رفض لهذا المستند: الحجز يبقى
            // Reserved عمدًا حاجزًا ضد الإعادة العمياء.
            return result with
            {
                IsReplay = false,
                SignedPayloadJson = signedPayload
            };
        }

        /// <summary>
        /// إشعار دائن: نوع c/ec ومرجع UUID الفاتورة
        /// الأصلية داخل references إلزاميان قبل التوقيع،
        /// ثم نفس مسار عدم التكرار. سقف المبلغ التراكمي
        /// مسؤولية سجل الإشعارات القائم قبل النداء.
        /// </summary>
        public Task<EtaActualSubmissionResult> SubmitCreditNoteAsync(
            string unsignedCreditNoteJson,
            IEtaSigner signer,
            string originalEtaUuid,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(originalEtaUuid))
                throw new EtaActualException(
                    "eta.credit_original_uuid_required",
                    "معرّف ETA للفاتورة الأصلية مطلوب للإشعار الدائن.");
            using var doc = ParseDocument(unsignedCreditNoteJson);
            var type = Text(doc.RootElement, "documentType");
            if (!string.Equals(type, "c", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(
                    type, "ec", StringComparison.OrdinalIgnoreCase))
                throw new EtaActualException(
                    "eta.credit_type_invalid",
                    "الإشعار الدائن يجب أن يكون نوعه c أو ec؛ "
                    + "النوع الحالي: " + (type ?? "غير موجود") + ".");
            var references = ReferencesOf(doc.RootElement);
            if (!references.Contains(
                    originalEtaUuid.Trim(), StringComparer.Ordinal))
                throw new EtaActualException(
                    "eta.credit_reference_missing",
                    "الإشعار الدائن لا يحمل مرجع الفاتورة الأصلية "
                    + "في references؛ أضفه قبل التوقيع والإرسال.");
            return SignAndSubmitAsync(
                unsignedCreditNoteJson, signer, cancellationToken);
        }

        /// <summary>
        /// إرسال دفعة مستندات موقعة أصلًا (POST
        /// documentsubmissions). التحقق المحلي: توقيع
        /// مصدّر حاضر، رقم داخلي فريد داخل الدفعة، نوع
        /// معروف. بلا حجز عدم تكرار: المسار الآمن لمستند
        /// واحد هو SignAndSubmitAsync.
        /// </summary>
        public async Task<EtaActualSubmissionResult> SubmitSignedAsync(
            IReadOnlyList<string> signedDocumentJsons,
            CancellationToken cancellationToken = default)
        {
            RequireMutationAllowed("إرسال مستندات");
            if (signedDocumentJsons == null
                || signedDocumentJsons.Count == 0)
                throw new EtaActualException(
                    "eta.no_documents", "لا مستندات للإرسال.");
            var documents = new JsonArray();
            var seenInternalIds = new HashSet<string>(
                StringComparer.Ordinal);
            foreach (var json in signedDocumentJsons)
            {
                var internalId = RequireInternalId(json);
                RequireDocumentType(json);
                RequireIssuerSignature(json);
                if (!seenInternalIds.Add(internalId))
                    throw new EtaActualException(
                        "eta.duplicate_internal_id_in_batch",
                        "رقم داخلي مكرر داخل الدفعة: " + internalId);
                documents.Add(JsonNode.Parse(json));
            }
            var body = new JsonObject { ["documents"] = documents };
            using var response = await SendAuthorizedAsync(
                HttpMethod.Post,
                "/api/v1.0/documentsubmissions",
                body.ToJsonString(),
                cancellationToken).ConfigureAwait(false);
            var text = await ReadBodyAsync(response, cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, text, "إرسال مستندات ETA");
            return ParseSubmission(text);
        }

        /// <summary>حالة دفعة إرسال (GET documentsubmissions).</summary>
        public async Task<EtaSubmissionStatusResult> GetSubmissionAsync(
            string submissionUuid,
            int? pageNo = null,
            int? pageSize = null,
            CancellationToken cancellationToken = default)
        {
            RequireUuid(submissionUuid, "معرّف دفعة الإرسال");
            var path = "/api/v1.0/documentsubmissions/"
                + Uri.EscapeDataString(submissionUuid.Trim());
            var query = new List<string>();
            if (pageNo.HasValue) query.Add("pageNo=" + pageNo.Value);
            if (pageSize.HasValue) query.Add("pageSize=" + pageSize.Value);
            if (query.Count > 0) path += "?" + string.Join("&", query);
            using var response = await SendAuthorizedAsync(
                HttpMethod.Get, path, null, cancellationToken)
                .ConfigureAwait(false);
            var text = await ReadBodyAsync(response, cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, text, "استعلام حالة دفعة ETA");
            return ParseSubmissionStatus(submissionUuid.Trim(), text);
        }

        /// <summary>حالة مستند ونتائج تحققه (GET documents/{uuid}/details).</summary>
        public async Task<EtaActualDocumentStatus> GetDocumentStatusAsync(
            string etaUuid,
            CancellationToken cancellationToken = default)
        {
            RequireUuid(etaUuid, "معرّف مستند ETA");
            using var response = await SendAuthorizedAsync(
                HttpMethod.Get,
                "/api/v1.0/documents/"
                    + Uri.EscapeDataString(etaUuid.Trim()) + "/details",
                null, cancellationToken).ConfigureAwait(false);
            var text = await ReadBodyAsync(response, cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, text, "استعلام حالة مستند ETA");
            return ParseDocumentStatus(etaUuid.Trim(), text);
        }

        /// <summary>إلغاء المصدّر لمستنده داخل مهلة النوع.</summary>
        public Task CancelAsync(
            string etaUuid, string reason,
            CancellationToken cancellationToken = default) =>
            ChangeStateAsync(etaUuid, "cancelled", reason, cancellationToken);

        /// <summary>رفض المستقبِل لمستند وصله داخل مهلة النوع.</summary>
        public Task RejectAsync(
            string etaUuid, string reason,
            CancellationToken cancellationToken = default) =>
            ChangeStateAsync(etaUuid, "rejected", reason, cancellationToken);

        /// <summary>اعتراض المستقبِل على إلغاء المصدّر.</summary>
        public Task DeclineCancellationAsync(
            string etaUuid,
            CancellationToken cancellationToken = default) =>
            DeclineAsync(etaUuid, "decline/cancelation", cancellationToken);

        /// <summary>اعتراض المصدّر على رفض المستقبِل.</summary>
        public Task DeclineRejectionAsync(
            string etaUuid,
            CancellationToken cancellationToken = default) =>
            DeclineAsync(etaUuid, "decline/rejection", cancellationToken);

        public static string DeriveIdempotencyKey(
            string internalId, string payloadHash)
        {
            var material = "eta-actual|"
                + (internalId ?? string.Empty).Trim() + "|"
                + (payloadHash ?? string.Empty).Trim();
            return Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
        }

        private async Task ChangeStateAsync(
            string etaUuid, string status, string reason,
            CancellationToken cancellationToken)
        {
            RequireMutationAllowed("تغيير حالة مستند");
            RequireUuid(etaUuid, "معرّف مستند ETA");
            if (string.IsNullOrWhiteSpace(reason))
                throw new EtaActualException(
                    "eta.reason_required",
                    "سبب الإلغاء/الرفض مطلوب.");
            var body = new JsonObject
            {
                ["status"] = status,
                ["reason"] = reason.Trim()
            };
            using var response = await SendAuthorizedAsync(
                HttpMethod.Put,
                "/api/v1.0/documents/state/"
                    + Uri.EscapeDataString(etaUuid.Trim()) + "/state",
                body.ToJsonString(), cancellationToken)
                .ConfigureAwait(false);
            var text = await ReadBodyAsync(response, cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, text, "تغيير حالة مستند ETA");
        }

        private async Task DeclineAsync(
            string etaUuid, string suffix,
            CancellationToken cancellationToken)
        {
            RequireMutationAllowed("الاعتراض على حالة مستند");
            RequireUuid(etaUuid, "معرّف مستند ETA");
            using var response = await SendAuthorizedAsync(
                HttpMethod.Put,
                "/api/v1.0/documents/state/"
                    + Uri.EscapeDataString(etaUuid.Trim()) + "/" + suffix,
                null, cancellationToken).ConfigureAwait(false);
            var text = await ReadBodyAsync(response, cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, text, "الاعتراض على حالة مستند ETA");
        }

        private void RequireMutationAllowed(string action)
        {
            if (_options.Environment == EtaEnvironment.Production
                && !_options.AllowProduction)
                throw new EtaActualException(
                    "eta.production_locked",
                    action + " على بيئة إنتاج ETA مقفل؛ فعّل "
                    + "AllowProduction صراحة بعد نجاح ما قبل "
                    + "الإنتاج واعتماد المسؤول عن الإرسال.");
        }

        private async Task<HttpResponseMessage> SendAuthorizedAsync(
            HttpMethod method, string path, string? jsonBody,
            CancellationToken cancellationToken)
        {
            var response = await SendWithTokenAsync(
                method, path, jsonBody, forceRefresh: false,
                cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
                return response;
            response.Dispose();
            return await SendWithTokenAsync(
                method, path, jsonBody, forceRefresh: true,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<HttpResponseMessage> SendWithTokenAsync(
            HttpMethod method, string path, string? jsonBody,
            bool forceRefresh, CancellationToken cancellationToken)
        {
            var token = await AccessTokenAsync(
                forceRefresh, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(
                method, _options.ApiBaseUrl + path);
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            if (jsonBody != null)
                request.Content = new StringContent(
                    jsonBody, Encoding.UTF8, "application/json");
            try
            {
                return await _http.SendAsync(request, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new EtaActualException(
                    "eta.network_unknown_outcome",
                    "تعذر الاتصال بمنظومة ETA ونتيجة الطلب غير "
                    + "مؤكدة؛ لا تُعد الإرسال قبل الاستعلام عن "
                    + "الحالة حتى لا يزدوج المستند.",
                    inner: ex);
            }
            catch (TaskCanceledException ex)
                when (!cancellationToken.IsCancellationRequested)
            {
                throw new EtaActualException(
                    "eta.timeout_unknown_outcome",
                    "انتهت مهلة الاتصال بمنظومة ETA ونتيجة "
                    + "الطلب غير مؤكدة؛ استعلم عن الحالة قبل "
                    + "أي إعادة.",
                    inner: ex);
            }
        }

        private async Task<string> AccessTokenAsync(
            bool forceRefresh, CancellationToken cancellationToken)
        {
            if (!forceRefresh && _accessToken != null
                && _clock() < _tokenExpiresAt)
                return _accessToken;
            await _tokenGate.WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            try
            {
                if (!forceRefresh && _accessToken != null
                    && _clock() < _tokenExpiresAt)
                    return _accessToken;
                if (forceRefresh)
                {
                    _accessToken = null;
                    _tokenExpiresAt = DateTimeOffset.MinValue;
                }
                var secret = _options.ClientSecretProvider();
                if (string.IsNullOrWhiteSpace(secret))
                    throw new EtaActualException(
                        "eta.client_secret_missing",
                        "Client Secret لتسجيل ERP غير متاح من "
                        + "مخزن أسرار الجهاز؛ لن يحدث أي اتصال.");
                using var request = new HttpRequestMessage(
                    HttpMethod.Post, _options.IdentityTokenUrl);
                var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(
                    _options.ClientId.Trim() + ":" + secret));
                request.Headers.Authorization =
                    new AuthenticationHeaderValue("Basic", basic);
                if (!string.IsNullOrWhiteSpace(
                        _options.OnBehalfOfRegistrationNumber))
                    request.Headers.TryAddWithoutValidation(
                        "onbehalfof",
                        _options.OnBehalfOfRegistrationNumber.Trim());
                request.Content = new FormUrlEncodedContent(
                    new Dictionary<string, string>
                    {
                        ["grant_type"] = "client_credentials",
                        ["scope"] = _options.Scope
                    });
                HttpResponseMessage response;
                try
                {
                    response = await _http.SendAsync(
                        request, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException ex)
                {
                    throw new EtaActualException(
                        "eta.identity_unreachable",
                        "تعذر الوصول لخدمة هوية منظومة ETA؛ "
                        + "تحقق من الاتصال ثم أعد المحاولة.",
                        inner: ex);
                }
                using (response)
                {
                    var text = await ReadBodyAsync(
                        response, cancellationToken).ConfigureAwait(false);
                    EnsureSuccess(response, text, "مصادقة ETA");
                    using var doc = JsonDocument.Parse(text);
                    var root = doc.RootElement;
                    _accessToken = Text(root, "access_token");
                    if (string.IsNullOrWhiteSpace(_accessToken))
                        throw new EtaActualException(
                            "eta.token_missing",
                            "رد مصادقة ETA بلا رمز وصول.");
                    var expiresIn = root.TryGetProperty(
                            "expires_in", out var expires)
                        && expires.TryGetInt32(out var seconds)
                        ? seconds
                        : 3600;
                    _tokenExpiresAt = _clock().AddSeconds(
                        Math.Max(30, expiresIn - 60));
                    return _accessToken!;
                }
            }
            finally
            {
                _tokenGate.Release();
            }
        }

        private async Task SaveOutcomeQuietlyAsync(
            EtaStoredSubmission outcome)
        {
            try
            {
                await _store.SaveOutcomeAsync(outcome)
                    .ConfigureAwait(false);
            }
            catch
            {
                // خطأ التوقيع الأصلي هو ما يصل للمستدعي.
            }
        }

        internal static EtaActualSubmissionResult ParseSubmission(
            string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var accepted = new List<EtaAcceptedDocument>();
            if (root.TryGetProperty("acceptedDocuments", out var acc)
                && acc.ValueKind == JsonValueKind.Array)
                foreach (var item in acc.EnumerateArray())
                    accepted.Add(new EtaAcceptedDocument(
                        Text(item, "internalId")
                            ?? Text(item, "internalID") ?? string.Empty,
                        Text(item, "uuid") ?? string.Empty,
                        Text(item, "longId")));
            var rejected = new List<EtaRejectedDocument>();
            if (root.TryGetProperty("rejectedDocuments", out var rej)
                && rej.ValueKind == JsonValueKind.Array)
                foreach (var item in rej.EnumerateArray())
                {
                    var (code, message) = ErrorParts(item);
                    rejected.Add(new EtaRejectedDocument(
                        Text(item, "internalId")
                            ?? Text(item, "internalID") ?? string.Empty,
                        code,
                        ArabicEtaError(code, message)));
                }
            return new EtaActualSubmissionResult(
                Text(root, "submissionUUID"), accepted, rejected,
                IsReplay: false);
        }

        internal static EtaSubmissionStatusResult ParseSubmissionStatus(
            string submissionUuid, string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var documents = new List<EtaSubmissionDocumentSummary>();
            if (root.TryGetProperty("documentSummary", out var summary)
                && summary.ValueKind == JsonValueKind.Array)
                foreach (var item in summary.EnumerateArray())
                {
                    var raw = Text(item, "status") ?? string.Empty;
                    documents.Add(new EtaSubmissionDocumentSummary(
                        Text(item, "uuid") ?? string.Empty,
                        Text(item, "internalId")
                            ?? Text(item, "internalID") ?? string.Empty,
                        Text(item, "longId"),
                        Text(item, "typeName"),
                        MapStatus(raw), raw));
                }
            var count = root.TryGetProperty("documentCount", out var dc)
                && dc.TryGetInt32(out var n) ? n : documents.Count;
            return new EtaSubmissionStatusResult(
                Text(root, "uuid") ?? submissionUuid,
                Text(root, "overallStatus") ?? string.Empty,
                count, documents);
        }

        internal static EtaActualDocumentStatus ParseDocumentStatus(
            string etaUuid, string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var raw = Text(root, "status") ?? string.Empty;
            string? validation = null;
            if (root.TryGetProperty("validationResults", out var results))
                validation = results.GetRawText();
            return new EtaActualDocumentStatus(
                Text(root, "uuid") ?? etaUuid,
                Text(root, "internalId") ?? Text(root, "internalID"),
                Text(root, "longId"),
                Text(root, "typeName"),
                MapStatus(raw), raw, validation);
        }

        internal static EtaRemoteStatus MapStatus(string raw) =>
            (raw ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "submitted" => EtaRemoteStatus.Submitted,
                "valid" => EtaRemoteStatus.Valid,
                "invalid" => EtaRemoteStatus.Invalid,
                "rejected" => EtaRemoteStatus.Rejected,
                "cancelled" => EtaRemoteStatus.Cancelled,
                _ => EtaRemoteStatus.Unknown
            };

        private static void EnsureSuccess(
            HttpResponseMessage response, string body, string action)
        {
            if (response.IsSuccessStatusCode) return;
            var (code, message) = ErrorPartsFromBody(body);
            var retryAfter = RetryAfterOf(response);
            var arabic = ArabicEtaError(code, message);
            if (retryAfter.HasValue)
                arabic += " أعد المحاولة بعد "
                    + Math.Ceiling(retryAfter.Value.TotalSeconds)
                    + " ثانية على الأقل.";
            throw new EtaActualException(
                "eta.http_" + (int)response.StatusCode,
                action + " فشل: " + arabic,
                (int)response.StatusCode, retryAfter, code);
        }

        /// <summary>ترجمة أكواد أخطاء ETA المعروفة لعربية واضحة.</summary>
        internal static string ArabicEtaError(
            string? code, string? etaMessage)
        {
            var known = (code ?? string.Empty).Trim() switch
            {
                "DuplicateSubmission" =>
                    "المنظومة رصدت إرسالًا مطابقًا خلال آخر "
                    + "10 دقائق؛ لا تُعد الإرسال الآن.",
                "MaximumSizeExceeded" =>
                    "حجم الدفعة أكبر من حد المنظومة؛ قسّمها "
                    + "لدفعات أصغر وأرسلها تباعًا.",
                "BadStructure" =>
                    "بنية حمولة الإرسال غير مطابقة لمواصفة المنظومة.",
                "IncorrectSubmitter" =>
                    "المُرسل لا يمثل المصدّر؛ راجع تسجيل ERP "
                    + "وصلاحيات الوسيط إن وُجد.",
                "Forbidden" =>
                    "المنظومة منعت العملية على هذا الحساب/المستند؛ "
                    + "راجع صلاحيات ERP وحالة المستند.",
                "OperationPeriodOver" =>
                    "انتهت مهلة الإلغاء/الرفض لهذا النوع؛ "
                    + "التصحيح يكون بإشعار دائن/مدين.",
                "IncorrectState" =>
                    "حالة المستند الحالية لا تسمح بهذه العملية.",
                "ActiveReferencingDocuments" =>
                    "مستندات أخرى ترجع لهذا المستند (كإشعار "
                    + "دائن)؛ عالجها أولًا.",
                "TryingToCancelFreezedDocument" =>
                    "المستند مجمّد عند المنظومة ولا يُلغى.",
                "TryingToRejectFreezedDocument" =>
                    "المستند مجمّد عند المنظومة ولا يُرفض.",
                "invalid_client" or "unauthorized_client"
                    or "invalid_clientsecret" =>
                    "بيانات اعتماد ERP مرفوضة؛ تحقق من Client "
                    + "ID/Secret لهذه البيئة تحديدًا.",
                "invalid_scope" =>
                    "نطاق الوصول المطلوب غير مسموح لهذا التسجيل.",
                "TooManyRequests" =>
                    "تجاوزت حد نداءات المنظومة لهذا النظام.",
                "ServiceUnavailable" =>
                    "المنظومة مضغوطة مؤقتًا؛ انتظر ثم أعد.",
                _ => null
            };
            var detail = string.IsNullOrWhiteSpace(etaMessage)
                ? null
                : etaMessage.Trim();
            if (detail != null && detail.Length > 300)
                detail = detail[..300];
            if (known != null)
                return detail == null
                    ? known
                    : known + " (رسالة المنظومة: " + detail + ")";
            return detail
                ?? ("رفضت المنظومة الطلب"
                    + (string.IsNullOrWhiteSpace(code)
                        ? "."
                        : " برمز " + code + "."));
        }

        private static TimeSpan? RetryAfterOf(
            HttpResponseMessage response)
        {
            var retry = response.Headers.RetryAfter;
            if (retry?.Delta.HasValue == true) return retry.Delta;
            if (retry?.Date.HasValue == true)
            {
                var delta = retry.Date.Value - DateTimeOffset.UtcNow;
                return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
            }
            return null;
        }

        private static (string? Code, string? Message) ErrorParts(
            JsonElement rejectedItem)
        {
            if (!rejectedItem.TryGetProperty("error", out var error))
                return (null, null);
            return ErrorPartsOfError(error);
        }

        private static (string? Code, string? Message)
            ErrorPartsFromBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return (null, null);
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out var error)
                    && error.ValueKind == JsonValueKind.Object)
                    return ErrorPartsOfError(error);
                var code = Text(root, "error") ?? Text(root, "code");
                var message = Text(root, "message")
                    ?? Text(root, "error_description");
                return (code, message);
            }
            catch (JsonException)
            {
                return (null, null);
            }
        }

        private static (string? Code, string? Message) ErrorPartsOfError(
            JsonElement error)
        {
            var code = Text(error, "code");
            var parts = new List<string>();
            var message = Text(error, "message");
            if (!string.IsNullOrWhiteSpace(message)) parts.Add(message!);
            if (error.TryGetProperty("details", out var details)
                && details.ValueKind == JsonValueKind.Array)
                foreach (var detail in details.EnumerateArray())
                {
                    var joined = string.Join(" ", new[]
                        {
                            Text(detail, "target"),
                            Text(detail, "code"),
                            Text(detail, "message")
                        }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    if (joined.Length > 0) parts.Add(joined);
                }
            return (code,
                parts.Count > 0 ? string.Join("؛ ", parts) : null);
        }

        private static JsonDocument ParseDocument(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new EtaActualException(
                    "eta.document_empty", "حمولة مستند ETA فارغة.");
            try
            {
                var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    doc.Dispose();
                    throw new EtaActualException(
                        "eta.document_not_object",
                        "مستند ETA يجب أن يكون كائن JSON.");
                }
                return doc;
            }
            catch (JsonException ex)
            {
                throw new EtaActualException(
                    "eta.document_invalid_json",
                    "حمولة مستند ETA ليست JSON صالحًا.",
                    inner: ex);
            }
        }

        private static string RequireInternalId(string json)
        {
            using var doc = ParseDocument(json);
            var internalId = Text(doc.RootElement, "internalID")
                ?? Text(doc.RootElement, "internalId");
            if (string.IsNullOrWhiteSpace(internalId))
                throw new EtaActualException(
                    "eta.internal_id_required",
                    "الرقم الداخلي (internalID) مطلوب لربط "
                    + "المستند بسجل البرنامج ومنع التكرار.");
            return internalId.Trim();
        }

        private static void RequireDocumentType(string json)
        {
            using var doc = ParseDocument(json);
            var type = Text(doc.RootElement, "documentType");
            if (string.IsNullOrWhiteSpace(type)
                || !KnownDocumentTypes.Contains(type.Trim()))
                throw new EtaActualException(
                    "eta.document_type_invalid",
                    "نوع مستند ETA غير معروف: "
                    + (type ?? "غير موجود")
                    + " (المعروف: i/c/d/ii/ei/ec/ed).");
        }

        private static void RequireIssuerSignature(string json)
        {
            using var doc = ParseDocument(json);
            if (doc.RootElement.TryGetProperty(
                    "signatures", out var signatures)
                && signatures.ValueKind == JsonValueKind.Array)
                foreach (var signature in signatures.EnumerateArray())
                {
                    var type = Text(signature, "signatureType")
                        ?? Text(signature, "type");
                    var value = Text(signature, "value");
                    if (string.Equals(
                            type, "I", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(value))
                        return;
                }
            throw new EtaActualException(
                "eta.issuer_signature_required",
                "المستند بلا توقيع مصدّر (signatures)؛ "
                + "وقّعه بالختم الإلكتروني قبل الإرسال.");
        }

        private static IReadOnlyList<string> ReferencesOf(
            JsonElement root)
        {
            var references = new List<string>();
            if (root.TryGetProperty("references", out var refs)
                && refs.ValueKind == JsonValueKind.Array)
                foreach (var item in refs.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(item.GetString()))
                        references.Add(item.GetString()!.Trim());
            return references;
        }

        private static void RequireUuid(string uuid, string label)
        {
            if (string.IsNullOrWhiteSpace(uuid))
                throw new EtaActualException(
                    "eta.uuid_required", label + " مطلوب.");
        }

        private static async Task<string> ReadBodyAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken) =>
            response.Content == null
                ? string.Empty
                : await response.Content.ReadAsStringAsync(
                    cancellationToken).ConfigureAwait(false);

        private static string? Text(JsonElement obj, string name) =>
            obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }
}
